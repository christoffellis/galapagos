using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The pool camera: it orbits a target point from above the water and looks down into it at an angle.
    /// Right-drag (or Alt + left-drag) orbits, middle-drag or WASD pans, the wheel zooms. Following a creature, the
    /// target glides after it. Render units (10 a sim metre).</summary>
    public sealed class PondCamera
    {
        public readonly Camera cam;
        public Vector3 target;
        public float yaw = 30f, pitch = 52f, dist = 34f;
        public float minDist = 2.5f, maxDist = 140f;
        public float lo, hi;                            // keep the target over the pool (x and z)
        public Vector3? follow;                         // set each frame while following

        Vector3 smoothTarget;
        bool init;

        public PondCamera(Camera cam, Vector3 centre, float lo, float hi)
        {
            this.cam = cam;
            target = smoothTarget = centre;
            this.lo = lo; this.hi = hi;
            dist = Mathf.Clamp((hi - lo) * 0.45f, minDist, maxDist);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 40f;
        }

        /// <summary>overUi: the mouse is over a panel, so it neither orbits nor zooms.</summary>
        public void Update(float dt, bool overUi)
        {
            var mouse = Mouse.current; var kb = Keyboard.current;
            if (mouse != null && !overUi)
            {
                Vector2 d = mouse.delta.ReadValue();
                bool alt = kb != null && kb.altKey.isPressed;
                if (mouse.rightButton.isPressed || (alt && mouse.leftButton.isPressed))
                {
                    yaw += d.x * 0.25f;
                    pitch = Mathf.Clamp(pitch - d.y * 0.2f, 8f, 89f);
                }
                if (mouse.middleButton.isPressed)
                {
                    Pan(new Vector2(-d.x, -d.y) * dist * 0.0018f);
                    follow = null;
                }
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) dist = Mathf.Clamp(dist * Mathf.Pow(0.9f, Mathf.Sign(wheel)), minDist, maxDist);
            }
            if (kb != null)
            {
                Vector2 m = Vector2.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) m.y += 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) m.y -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) m.x += 1;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) m.x -= 1;
                if (kb.qKey.isPressed) yaw -= 70f * dt;
                if (kb.eKey.isPressed) yaw += 70f * dt;
                if (m != Vector2.zero) { Pan(m * dist * 0.9f * dt); follow = null; }
            }
            Apply(dt);
        }

        /// <summary>Place the camera (no input). dt &lt; 0: jump straight to the target.</summary>
        public void Apply(float dt = -1f)
        {
            if (follow.HasValue) target = follow.Value;
            target.x = Mathf.Clamp(target.x, lo, hi);
            target.z = Mathf.Clamp(target.z, lo, hi);
            smoothTarget = init && dt >= 0 ? Vector3.Lerp(smoothTarget, target, 1f - Mathf.Exp(-dt * 6f)) : target;
            init = true;
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            cam.transform.position = smoothTarget - rot * Vector3.forward * dist;
            cam.transform.rotation = rot;
        }

        float armK = 1f, raise; bool chaseInit;

        /// <summary>Forget the chase camera's state (a new game, a respawn far away).</summary>
        public void ResetChase() { chaseInit = false; armK = 1f; raise = 0f; }

        /// <summary>The survival game's chase view: behind the player at the aim (yaw, pitch in degrees, Unity's
        /// convention: pitch down positive), looking over it a little ahead. What's in the way:
        ///   the sand: the camera slides up (it keeps its distance) until the line to the player clears it;
        ///   the surface (ceiling, render units; +inf above water): the camera slides down under it;
        ///   a boulder (inRock), or sand it can't rise over: the arm comes in to the last clear point.
        /// Changes that clear the view happen at once; easing back is gentle, so it never pops through anything and
        /// never swings round by itself.</summary>
        public void Chase(Vector3 player, float aimYaw, float aimPitch, float chaseDist, float dt,
                          System.Func<Vector3, float> floorY, float ceiling, System.Func<Vector3, bool> inRock)
        {
            yaw = aimYaw; pitch = aimPitch; dist = chaseDist;
            cam.fieldOfView = 55f;
            target = player;
            bool snap = !chaseInit || dt < 0 || (player - smoothTarget).sqrMagnitude > 4f;   // a respawn: no glide across the pool
            smoothTarget = snap ? target : Vector3.Lerp(smoothTarget, target, 1f - Mathf.Exp(-dt * 12f));
            init = true;
            var focus = smoothTarget + Vector3.up * dist * 0.1f;
            var dir = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            var want = focus - dir * dist;
            float margin = dist * 0.06f;

            // the sand: how high must the camera sit for the line from the focus to clear it? (from a quarter of the way
            // out: right by the player the sand is the player's problem)
            float need = want.y;
            const int N = 12;
            for (int q = 3; q <= N; q++)
            {
                float t = q / (float)N;
                var pnt = Vector3.Lerp(focus, want, t);
                float fy = floorY(pnt) + margin;
                if (pnt.y < fy) need = Mathf.Max(need, focus.y + (fy - focus.y) / t);
            }
            need = Mathf.Max(need, floorY(want) + margin);
            float r = Mathf.Max(0f, need - want.y);
            raise = snap || r > raise ? r : Mathf.Lerp(raise, r, 1f - Mathf.Exp(-dt * 3f));
            var pos = want + Vector3.up * raise;
            if (pos.y > ceiling - margin) pos.y = Mathf.Max(ceiling - margin, Mathf.Min(pos.y, focus.y));   // under the surface

            // boulders (and sand the ceiling kept it from rising over): come in
            float clear = 1f;
            for (int q = 3; q <= 16; q++)
            {
                float t = q / 16f;
                var pnt = Vector3.Lerp(focus, pos, t);
                if (inRock(pnt) || pnt.y < floorY(pnt) + margin * 0.3f) { clear = (q - 1.5f) / 16f; break; }
            }
            clear = Mathf.Max(clear, 0.18f);
            armK = snap || clear < armK ? clear : Mathf.Lerp(armK, clear, 1f - Mathf.Exp(-dt * 2.5f));
            pos = Vector3.Lerp(focus, pos, armK);
            chaseInit = true;

            cam.transform.position = pos;
            var look = focus + dir * dist * 0.35f;                 // a little ahead: you see where you're going
            cam.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
        }

        void Pan(Vector2 d)
        {
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            target += right * d.x + fwd * d.y;
        }

        public Vector3 Focus => smoothTarget;
    }
}
