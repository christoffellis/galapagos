using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>Orbit camera: right-drag (or left-drag) to orbit, middle-drag or WASD to pan, wheel to zoom,
    /// click an animal to follow it. Cinematic mode picks animals by itself and circles them slowly.
    /// On a planet run the orbit is relative to the ground under the target (its local up), panning slides
    /// over the surface, and zooming far out swings the pivot to the planet's centre to frame the whole globe.</summary>
    public sealed class EvoCameraRig
    {
        public Camera cam;
        public Vector3 target;
        public float yaw = 35f, pitch = 28f, distance = 60f;
        public int followId = -1;
        public bool cinematic;
        // the player has taken over the followed animal (EvoPossession): WASD / Q / E and clicking belong to it, and the
        // camera swings round behind chaseDir (its heading) unless the view was dragged in the last moment
        public bool possessed;
        public bool keysBlocked;              // a dialog has the keyboard (typing): no panning or turning
        public Vector3 chaseDir;
        /// <summary>Taken over: a click on the ground (not a drag) this frame, for the animal to go to (the director
        /// passes it on and clears it). Run: Shift was held, or it was a double click.</summary>
        public Vector3? clicked;
        public bool clickRun;
        /// <summary>Someone else is flying the camera (the game's opening): no orbiting, picking or swinging in behind the
        /// animal; yaw, pitch and distance are theirs to set.</summary>
        public bool hold;
        /// <summary>A world tool has the left button (EvoReplayDirector.Terra): it neither orbits nor picks; the right button
        /// still orbits and the wheel zooms.</summary>
        public bool toolMouse;
        float lastClickAt = -10f;
        float lastDrag = -10f;
        Vector3 smoothTarget;
        float smoothDist;
        Vector2 pressPos; bool dragged;
        float subjectTimer;
        readonly System.Random rng = new System.Random(5);
        readonly ReplayData data;
        readonly EvoWorld world;
        Vector3 refFwd = Vector3.forward;       // planet: the "forward" yaw is measured from, carried along the surface

        public float cinematicShotSeconds = 14f;
        /// <summary>The farthest the camera zooms out (planet: the whole globe in view).</summary>
        public float MaxDistance { get; private set; } = 600f;
        bool Planet => data.IsPlanet;
        float R => data.IsPlanet ? data.planet.R : 0f;

        public EvoCameraRig(Camera cam, ReplayData data, EvoWorld world)
        {
            this.cam = cam; this.data = data; this.world = world;
            if (Planet)
            {
                var p = data.bushP.Count > 0 ? data.bushP[0] : new Vector3(0, 0, R);
                target = OnSurface(p);
                distance = 80f;
            }
            else target = new Vector3(data.worldSize / 2 - (data.lakeInner + data.lakeOuter) / 2, 0, data.worldSize / 2);
            smoothTarget = target; smoothDist = distance;
        }

        Vector3 OnSurface(Vector3 p) => p.normalized * (R + world.WaterOrGroundP(p));

        public void LookAt(float x, float z, float dist)
        {
            target = new Vector3(x, world.Height(x, z), z); distance = dist;
            smoothTarget = target; smoothDist = dist;
        }

        /// <summary>Planet: look at a point on the globe.</summary>
        public void LookAt(Vector3 p, float dist)
        {
            target = OnSurface(p); distance = dist;
            smoothTarget = target; smoothDist = dist;
        }

        /// <summary>blockMouse: the pointer is over UI, so don't orbit/pick.</summary>
        public void Update(float dt, List<AnimalState> animals, EvoCreatures creatures, bool blockMouse)
        {
            var mouse = Mouse.current; var kb = Keyboard.current;
            float maxDist = Planet ? R * 4.5f : 600f;
            MaxDistance = maxDist;
            if (mouse != null && !blockMouse && !hold)
            {
                Vector2 d = mouse.delta.ReadValue();
                bool leftDown = mouse.leftButton.wasPressedThisFrame && !toolMouse, leftHeld = mouse.leftButton.isPressed && !toolMouse;
                if (leftDown || mouse.rightButton.wasPressedThisFrame) { pressPos = mouse.position.ReadValue(); dragged = false; }
                if (leftHeld || mouse.rightButton.isPressed)
                {
                    if ((mouse.position.ReadValue() - pressPos).sqrMagnitude > 16) dragged = true;
                    if (dragged) { yaw += d.x * 0.25f; pitch = Mathf.Clamp(pitch - d.y * 0.2f, 3f, 85f); cinematic = false; lastDrag = Time.realtimeSinceStartup; }
                }
                if (mouse.middleButton.isPressed && !possessed) { Pan(new Vector2(-d.x, -d.y) * Mathf.Min(distance, 150f) * 0.0018f); followId = -1; cinematic = false; }
                float s = mouse.scroll.ReadValue().y;
                if (s > 0.01f) distance *= 0.88f; else if (s < -0.01f) distance *= 1.14f;
                distance = Mathf.Clamp(distance, 2.5f, maxDist);
                if (toolMouse) { }
                else if (mouse.leftButton.wasReleasedThisFrame && !dragged && !possessed) Pick(animals, creatures, mouse.position.ReadValue());
                else if (mouse.leftButton.wasReleasedThisFrame && !dragged && possessed && Planet
                         && world.RayToSurface(cam.ScreenPointToRay(mouse.position.ReadValue()), out var hit))
                {
                    float now = Time.realtimeSinceStartup;
                    clickRun = (kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed)) || now - lastClickAt < 0.35f;
                    clicked = hit; lastClickAt = now;
                }
            }
            if (kb != null && !possessed && !keysBlocked)      // taken over: the keys steer the animal (Esc lets go in the director, still following)
            {
                var pan = Vector2.zero;
                if (kb.wKey.isPressed) pan.y += 1; if (kb.sKey.isPressed) pan.y -= 1;
                if (kb.dKey.isPressed) pan.x += 1; if (kb.aKey.isPressed) pan.x -= 1;
                if (pan != Vector2.zero) { Pan(pan * Mathf.Min(distance, 150f) * 0.9f * dt); followId = -1; cinematic = false; }
                if (kb.qKey.isPressed) yaw -= 50 * dt; if (kb.eKey.isPressed) yaw += 50 * dt;
                if (kb.escapeKey.wasPressedThisFrame) { followId = -1; cinematic = false; }
            }

            if (cinematic) Cinematic(dt, animals);

            if (followId >= 0)
            {
                bool found = false;
                foreach (var a in animals)
                    if (a.id == followId) { target = creatures.WorldPos(a, smoothTarget); found = true; break; }
                if (!found && cinematic) subjectTimer = 0;   // subject died: pick another
            }

            float k = 1f - Mathf.Exp(-dt * (possessed ? 14f : followId >= 0 ? 5f : 10f));   // taken over: the camera sits tight on it
            if (Planet)
            {
                // smooth along the surface (a big jump swings round the globe instead of cutting through it)
                var st = Vector3.Slerp(smoothTarget, target, k);
                smoothTarget = st.normalized * Mathf.Lerp(smoothTarget.magnitude, target.magnitude, k);
                smoothDist = Mathf.Lerp(smoothDist, distance, k);
                var up = smoothTarget.normalized;
                refFwd = Vector3.ProjectOnPlane(refFwd, up);
                if (refFwd.sqrMagnitude < 1e-6f) refFwd = Vector3.ProjectOnPlane(Vector3.forward + Vector3.right * 0.3f, up);
                refFwd.Normalize();
                if (possessed && followId >= 0 && !hold && Time.realtimeSinceStartup - lastDrag > 1.5f)
                {
                    var fwd = Vector3.ProjectOnPlane(chaseDir, up);
                    if (fwd.sqrMagnitude > 1e-6f)
                        yaw = Mathf.LerpAngle(yaw, Vector3.SignedAngle(refFwd, fwd, up), 1f - Mathf.Exp(-dt * 5f));
                }
                var rot = Quaternion.LookRotation(refFwd, up) * Quaternion.Euler(pitch, yaw, 0);
                // zoomed far out, orbit the planet's centre so the whole globe stays in frame
                float far = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(R * 0.5f, R * 2.5f, smoothDist));
                var pivot = Vector3.Lerp(smoothTarget, Vector3.zero, far);
                var pos = pivot + rot * new Vector3(0, 0, -(smoothDist + far * R));
                float floorR = R + world.WaterOrGroundP(pos) + 0.6f;
                if (pos.magnitude < floorR) pos = pos.normalized * floorR;
                var look = pivot + up * 0.4f * (1f - far) - pos;
                cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look, Vector3.Slerp(up, rot * Vector3.up, far)));
                return;
            }

            // wrap so numbers stay in one copy of the world
            float W = data.worldSize;
            if (target.x > W) { target.x -= W; smoothTarget.x -= W; } else if (target.x < 0) { target.x += W; smoothTarget.x += W; }
            if (target.z > W) { target.z -= W; smoothTarget.z -= W; } else if (target.z < 0) { target.z += W; smoothTarget.z += W; }

            smoothTarget = Vector3.Lerp(smoothTarget, target, k);
            smoothDist = Mathf.Lerp(smoothDist, distance, k);
            var rotF = Quaternion.Euler(pitch, yaw, 0);
            var posF = smoothTarget + rotF * new Vector3(0, 0, -smoothDist);
            float floor = Mathf.Max(world.Height(posF.x, posF.z), EvoWorld.WaterLevel) + 0.6f;
            if (posF.y < floor) posF.y = floor;
            cam.transform.SetPositionAndRotation(posF, Quaternion.LookRotation(smoothTarget + Vector3.up * 0.4f - posF));
        }

        void Pan(Vector2 v)
        {
            if (Planet)
            {
                var up = target.normalized;
                var fwdBase = Vector3.ProjectOnPlane(refFwd, up).normalized;
                var fwd = Quaternion.AngleAxis(yaw, up) * fwdBase; var right = Vector3.Cross(up, fwd);
                target = OnSurface(target + right * v.x + fwd * v.y);
                return;
            }
            var f = Quaternion.Euler(0, yaw, 0) * Vector3.forward; var r = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            target += r * v.x + f * v.y;
            target.y = world.Height(target.x, target.z);
        }

        void Pick(List<AnimalState> animals, EvoCreatures creatures, Vector2 screen)
        {
            int best = -1; float bd = 45f * 45f;
            foreach (var a in animals)
            {
                var wp = creatures.WorldPos(a, smoothTarget);
                if (Planet && Vector3.Dot(wp.normalized, cam.transform.position - wp) < 0) continue;   // round the back of the globe
                var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp + (Planet ? wp.normalized : Vector3.up) * 0.5f));
                if (sp.z <= 0) continue;
                float d = ((Vector2)sp - screen).sqrMagnitude;
                if (d < bd) { bd = d; best = a.id; }
            }
            followId = best;
            if (best >= 0 && distance > 25f) distance = 12f;
        }

        float Apart(in AnimalState a, in AnimalState b) =>
            Planet ? (a.p - b.p).magnitude : Mathf.Max(Mathf.Abs(data.Wrap(a.x - b.x)), Mathf.Abs(data.Wrap(a.y - b.y)));

        void Cinematic(float dt, List<AnimalState> animals)
        {
            subjectTimer -= dt;
            yaw += dt * 6f;                                   // slow orbit
            if (subjectTimer <= 0 && animals.Count > 0)
            {
                // prefer animals near others (more going on in the shot)
                int bestId = animals[rng.Next(animals.Count)].id; int bestN = -1;
                for (int tries = 0; tries < 12; tries++)
                {
                    var a = animals[rng.Next(animals.Count)];
                    int n = 0;
                    foreach (var b in animals) if (Apart(a, b) < 12f) n++;
                    if (n > bestN) { bestN = n; bestId = a.id; }
                }
                followId = bestId;
                subjectTimer = cinematicShotSeconds;
                distance = 7f + (float)rng.NextDouble() * 9f;
                pitch = 8f + (float)rng.NextDouble() * 18f;
                yaw = (float)rng.NextDouble() * 360f;
            }
        }
    }
}
