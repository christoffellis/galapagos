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

        /// <summary>The globe bend this frame (flat runs; 0 = none) and the point it's centred on (EvoBRG culls with it).</summary>
        public static float Curve => frame == Time.frameCount ? curve : 0f;
        public static Vector3 CurveCentre => curveCentre;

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

        /// <summary>Bounds that let Unity cull nothing (the old default for every instanced draw).</summary>
        public static readonly Bounds Huge = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        public static bool tightBounds = true;

        /// <summary>World box round n instances of a mesh (local bounds lb) drawn with m[start..start+n), each a
        /// sphere (scaled by grow) grown by pad (sway, flex, animation) and lowered by the globe bend as the shader does (EvoCurve).
        /// Given as a draw's worldBounds it lets Unity skip the shadow cascades (and the shadow distance) the batch
        /// doesn't reach; with the old huge bounds every batch was drawn into all four cascades.</summary>
        public static Bounds InstanceBounds(Matrix4x4[] m, int start, int n, in Bounds lb, float pad = 0.5f, float grow = 1f)
        {
            if (!tightBounds || n <= 0 || frame != Time.frameCount) return Huge;
            Vector3 lc = lb.center;
            float lr = lb.extents.magnitude * grow;
            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            for (int i = start, e = start + n; i < e; i++)
            {
                ref readonly var t = ref m[i];
                float sx = t.m00 * t.m00 + t.m10 * t.m10 + t.m20 * t.m20, sy = t.m01 * t.m01 + t.m11 * t.m11 + t.m21 * t.m21,
                      sz = t.m02 * t.m02 + t.m12 * t.m12 + t.m22 * t.m22;
                float r = lr * Mathf.Sqrt(Mathf.Max(sx, Mathf.Max(sy, sz))) + pad;
                float cx = t.m00 * lc.x + t.m01 * lc.y + t.m02 * lc.z + t.m03,
                      cy = t.m10 * lc.x + t.m11 * lc.y + t.m12 * lc.z + t.m13,
                      cz = t.m20 * lc.x + t.m21 * lc.y + t.m22 * lc.z + t.m23;
                if (curve > 0f)
                {   // the shader drops each vertex by d^2 * curve: drop the centre, and grow by the slope across the sphere
                    float dx = cx - curveCentre.x, dz = cz - curveCentre.z, d2 = dx * dx + dz * dz;
                    cy -= d2 * curve;
                    r += 2f * Mathf.Sqrt(d2) * curve * r + r * r * curve;
                }
                if (cx - r < x0) x0 = cx - r; if (cx + r > x1) x1 = cx + r;
                if (cy - r < y0) y0 = cy - r; if (cy + r > y1) y1 = cy + r;
                if (cz - r < z0) z0 = cz - r; if (cz + r > z1) z1 = cz + r;
            }
            var b = new Bounds();
            b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
            return b;
        }
    }
}
