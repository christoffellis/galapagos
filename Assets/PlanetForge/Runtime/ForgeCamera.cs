using UnityEngine;
using UnityEngine.InputSystem;

namespace PlanetForge
{
    /// <summary>Orbit camera: drag (left or right button) to orbit, middle drag or Shift+drag to pan, wheel to zoom.
    /// Follows a moving focus point smoothly unless the user has panned away.</summary>
    public sealed class ForgeCamera
    {
        public readonly Camera cam;
        public Vector3 pivot, pivotGoal;
        public float yaw, pitch = 20f, distance = 150f, distanceGoal = 150f;
        public float autoOrbit = 1.5f;     // deg/s while idle
        public bool userPanned;
        float idle;

        public ForgeCamera(Camera c) { cam = c; }

        public void Set(Vector3 anglesPitchYaw, float dist)
        {
            pitch = anglesPitchYaw.x; yaw = anglesPitchYaw.y;
            distance = distanceGoal = dist;
            pivot = pivotGoal = Vector3.zero;
            userPanned = false;
        }

        public void Follow(Vector3 p) { if (!userPanned) pivotGoal = p; }

        /// <param name="pointerFree">false while the pointer is over the UI panel</param>
        public void Tick(float dt, bool pointerFree)
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            bool interacted = false;
            if (mouse != null && pointerFree)
            {
                Vector2 delta = mouse.delta.ReadValue();
                bool shift = kb != null && kb.shiftKey.isPressed;
                bool orbit = (mouse.leftButton.isPressed || mouse.rightButton.isPressed) && !shift;
                bool pan = mouse.middleButton.isPressed || ((mouse.leftButton.isPressed || mouse.rightButton.isPressed) && shift);
                if (orbit && delta.sqrMagnitude > 0)
                {
                    yaw += delta.x * 0.25f;
                    pitch = Mathf.Clamp(pitch - delta.y * 0.25f, -89f, 89f);
                    interacted = true;
                }
                else if (pan && delta.sqrMagnitude > 0)
                {
                    float k = distance * 0.0015f;
                    pivotGoal -= (cam.transform.right * delta.x + cam.transform.up * delta.y) * k;
                    userPanned = true; interacted = true;
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    distanceGoal = Mathf.Clamp(distanceGoal * Mathf.Pow(0.88f, scroll / 120f), 8f, 2500f);
                    interacted = true;
                }
            }
            idle = interacted ? 0f : idle + dt;
            if (idle > 4f) yaw += autoOrbit * dt;

            float s = 1f - Mathf.Exp(-dt * 6f);
            pivot = Vector3.Lerp(pivot, pivotGoal, 1f - Mathf.Exp(-dt * 2.5f));
            distance = Mathf.Lerp(distance, distanceGoal, s);
            Apply();
        }

        public void Apply()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            cam.transform.SetPositionAndRotation(pivot - rot * Vector3.forward * distance, rot);
        }
    }
}
