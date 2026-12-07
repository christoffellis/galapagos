using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>View culling for the instanced draws (creatures, plants, ground cover). Everything is drawn with
    /// Graphics.RenderMeshInstanced over huge world bounds, so Unity culls nothing: an animal round the back of the
    /// camera still gets its pose, IK and a slot in the batch. Each frame the director calls Begin with the camera
    /// (after the rig has moved it); the draws ask Visible before doing the work.
    ///
    /// Visible tests a sphere against the camera frustum, with the flat world's globe bend applied (the shader lowers
    /// distant things, EvoCurve.hlsl) and the sun's shadow swept along: something just off screen still draws when
    /// its shadow can fall into view. Close to the camera everything is kept (near plane, wide shadows).</summary>
    public static class EvoCull
    {
        public static bool enabled = true;
        public static float margin = 1f;         // added to every radius (animation, swaying, wind)
        public static float keepNear = 6f;       // always drawn within this of the camera
        public static float maxShadow = 30f;     // longest shadow considered (low sun)

        static readonly Plane[] planes = new Plane[6];
        static int frame = int.MinValue;
        static Vector3 cam, toLight, curveCentre;
        static float curve;
        static bool shadows, planet;

        /// <summary>The camera position this frame's culling uses.</summary>
        public static Vector3 CamPos => cam;
        /// <summary>Begin has run this frame (Visible culls; otherwise it lets everything through).</summary>
        public static bool Active => enabled && frame == Time.frameCount;

        /// <summary>Set up this frame's view. curve: the globe bend (1 / 2R, 0 = none) centred on curveAt.</summary>
        public static void Begin(Camera c, Light sun, bool planetRun, float bend, Vector3 curveAt)
        {
            if (c == null) { frame = int.MinValue; return; }
            GeometryUtility.CalculateFrustumPlanes(c, planes);
            cam = c.transform.position;
            planet = planetRun;
            curve = bend; curveCentre = curveAt;
            shadows = sun != null && sun.isActiveAndEnabled && sun.shadows != LightShadows.None && sun.intensity > 0.01f;
            toLight = shadows ? sun.transform.forward : Vector3.down;
            frame = Time.frameCount;
        }

        /// <summary>Could a thing within radius r of c show on screen (itself, or its shadow if it casts one)?</summary>
        public static bool Visible(Vector3 c, float r, bool castsShadow = true)
        {
            if (!enabled || frame != Time.frameCount) return true;
            var up = planet ? c.normalized : Vector3.up;
            if (curve > 0f) { float dx = c.x - curveCentre.x, dz = c.z - curveCentre.z; c.y -= (dx * dx + dz * dz) * curve; }
            float near = keepNear + r;
            if ((c - cam).sqrMagnitude < near * near) return true;
            r += margin;
            // the shadow: from the thing along the light down to the ground, about (height / sin elevation) long
            var e = c;
            if (castsShadow && shadows)
            {
                float s = -Vector3.Dot(up, toLight);              // sine of the sun's height over this spot's horizon
                if (s > 0.02f) e = c + toLight * Mathf.Min(maxShadow, 2f * r / Mathf.Max(s, 0.1f));
            }
            for (int i = 0; i < 6; i++)
            {
                var p = planes[i];
                if (p.GetDistanceToPoint(c) < -r && p.GetDistanceToPoint(e) < -r) return false;
            }
            return true;
        }

        /// <summary>Visible for a mesh drawn with matrix m (its bounds, scaled).</summary>
        public static bool Visible(Mesh mesh, in Matrix4x4 m, bool castsShadow = true)
        {
            if (!enabled || frame != Time.frameCount) return true;
            var b = mesh.bounds;
            float sx = new Vector3(m.m00, m.m10, m.m20).sqrMagnitude, sy = new Vector3(m.m01, m.m11, m.m21).sqrMagnitude,
                  sz = new Vector3(m.m02, m.m12, m.m22).sqrMagnitude;
            float sc = Mathf.Sqrt(Mathf.Max(sx, Mathf.Max(sy, sz)));
            return Visible(m.MultiplyPoint3x4(b.center), b.extents.magnitude * sc, castsShadow);
        }
    }
}
