using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay.Pond
{
    /// <summary>A pond creature's fins as real thin sheets, not distance-field slabs (surface nets can't mesh a membrane
    /// thinner than its grid: they came out boxy, stepped and torn). Each fin is a fan: a root curve inside the body, a
    /// direction and a length per root point, and a grid of rows out to the edge, which is scalloped between the rays and
    /// ruffled like cloth (a betta's veil). Built with the body (PondBody.Build, in body space, bent by the design's spine
    /// like the rest), handed along on CreatureShape.attach and merged into the forge's meshes by PondCreatures, so the
    /// fins ride the body's swim wave (EvoFlex mode 3) and the side fins their ripple (mode 4).
    /// Every vertex is pattern 5 (membrane): the opaque body draw cuts them, the veil material draws them see-through.
    /// surf.w = 1 + how far out (0 root .. 1 edge) + 2 x (tenths of the length kept opaque, over the body): the shader
    /// keeps the fin solid there and fades it out to a see-through veil beyond, toward the edge, and rims it.</summary>
    public sealed class PondFins
    {
        public sealed class Sheet
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<Vector4> surf = new List<Vector4>(), rayUV = new List<Vector4>();
            public readonly List<int> tris = new List<int>();
        }

        /// <summary>Sheets by group index (CreatureShape.groups).</summary>
        public readonly Dictionary<int, Sheet> byGroup = new Dictionary<int, Sheet>();

        /// <summary>One fan. at(s) gives the root point, the outward direction and the length at s (0..1 along the root);
        /// plane: the sheet's normal (what the ruffle moves along). rays: how many fin rays; scallop: how deep the edge dips
        /// between them (x length); ruffle: the edge's wave (x length); waves: how many along the edge.
        /// colours: root, edge, rim (linear), detail: rows across per ray, rows out.</summary>
        public void Fan(int group, Func<float, (float3 root, float3 dir, float len)> at, Func<float, float3> plane,
                        int rays, float scallop, float ruffle, float waves, float3 rootCol, float3 edgeCol, float3 rimCol,
                        int perRay, int nt, Func<float3, float3> warp = null, float pleat = 0.035f, float solid = 0.3f)
        {
            if (!byGroup.TryGetValue(group, out var sh)) byGroup[group] = sh = new Sheet();
            int ns = math.max(4, rays * perRay) + 1;
            var P = new float3[ns * nt];
            var U = new float[ns * nt];
            for (int i = 0; i < ns; i++)
            {
                float s = i / (float)(ns - 1);
                var (root, dir, len) = at(s);
                var nrm = math.normalize(plane(s));
                // soft round lobes between notches at... no: a lobe on each ray, a soft notch between, and a slow billow
                // a few rays wide so the outline undulates rather than repeats
                float lobe = math.sqrt(math.abs(math.cos(math.PI * s * rays)));
                float edge = len * (1f - scallop * (1f - lobe)) * (1f + 0.05f * math.sin(2f * math.PI * s * rays / 2.6f + 1.3f));
                int ri = (int)math.round(s * rays);
                float hash = math.frac(math.sin(ri * 12.9898f + rays * 3.1f) * 43758.55f);   // each ray its own pleat depth
                for (int j = 0; j < nt; j++)
                {
                    float t = j / (float)(nt - 1);
                    float tt = t * t;
                    // a slight cup (the fin bellies out as it pushes water), then the ruffle growing toward the edge
                    // and accordion pleats: the membrane folds between the rays, more toward the edge
                    float curl = math.smoothstep(0.65f, 1f, t);
                    float off = len * (0.05f * math.sin(math.PI * t) + ruffle * tt * math.sin(2f * math.PI * waves * s + 2.2f * t)
                                       + pleat * tt * t * (0.6f + 0.8f * hash) * math.cos(2f * math.PI * s * rays)
                                       + 0.06f * curl * curl);                                 // the outer edge rolls over a little
                    var p = root + dir * edge * t + nrm * off;
                    if (warp != null) p = warp(p);
                    P[i * nt + j] = p; U[i * nt + j] = t;
                }
            }
            // normals from the grid
            var N = new float3[ns * nt];
            for (int i = 0; i < ns; i++)
                for (int j = 0; j < nt; j++)
                {
                    var ds = P[math.min(i + 1, ns - 1) * nt + j] - P[math.max(i - 1, 0) * nt + j];
                    var dt = P[i * nt + math.min(j + 1, nt - 1)] - P[i * nt + math.max(j - 1, 0)];
                    var nn = math.cross(ds, dt);
                    N[i * nt + j] = math.lengthsq(nn) > 1e-20f ? math.normalize(nn) : new float3(0, 0, 1);
                }
            // both faces: a copy with the normal flipped and the winding turned, so each side lights as itself
            // solid: how far out (0..1) the fin stays opaque, where it lies over the body; packed in surf.w's whole part
            int lvl = (int)math.round(math.saturate(solid) * 10f);
            for (int face = 0; face < 2; face++)
            {
                int b = sh.v.Count;
                float sg = face == 0 ? 1f : -1f;
                for (int i = 0; i < ns; i++)
                {
                    float s = i / (float)(ns - 1);
                    for (int j = 0; j < nt; j++)
                    {
                        int k = i * nt + j; float t = U[k];
                        var col = math.lerp(rootCol, edgeCol, math.smoothstep(0.1f, 0.9f, t));
                        var sr = math.pow(math.saturate(col), 1f / 2.2f);
                        sh.v.Add(P[k]); sh.n.Add(N[k] * sg);
                        sh.c.Add(new Color32((byte)(sr.x * 255f), (byte)(sr.y * 255f), (byte)(sr.z * 255f), 0));
                        sh.surf.Add(new Vector4(1f, 0.45f, 5f, 1f + t + 2f * lvl));
                        sh.rayUV.Add(new Vector4(0f, 0f, 0f, s * rays));      // the rays are drawn per pixel (shader: a ray at each whole number)
                    }
                }
                for (int i = 0; i < ns - 1; i++)
                    for (int j = 0; j < nt - 1; j++)
                    {
                        int a = b + i * nt + j, c = a + nt, d = c + 1, e = a + 1;
                        if (face == 0) { sh.tris.Add(a); sh.tris.Add(c); sh.tris.Add(d); sh.tris.Add(a); sh.tris.Add(d); sh.tris.Add(e); }
                        else { sh.tris.Add(a); sh.tris.Add(d); sh.tris.Add(c); sh.tris.Add(a); sh.tris.Add(e); sh.tris.Add(d); }
                    }
            }
        }

        /// <summary>Append a group's sheets to its forged mesh (the same vertex streams the forge writes).</summary>
        public static void Merge(Mesh m, Sheet sh, Vector4 skinStyle)
        {
            if (sh == null || sh.v.Count == 0) return;
            var v = new List<Vector3>(); m.GetVertices(v);
            var n = new List<Vector3>(); m.GetNormals(n);
            var c = new List<Color32>(); m.GetColors(c);
            var u0 = new List<Vector4>(); m.GetUVs(0, u0);
            var u1 = new List<Vector4>(); m.GetUVs(1, u1);
            var u2 = new List<Vector4>(); m.GetUVs(2, u2);
            var u3 = new List<Vector4>(); m.GetUVs(3, u3);
            var t = new List<int>(); m.GetTriangles(t, 0);
            int b = v.Count;
            v.AddRange(sh.v); n.AddRange(sh.n); c.AddRange(sh.c); u2.AddRange(sh.surf);
            for (int i = 0; i < sh.v.Count; i++) { u0.Add(Vector4.zero); u1.Add(skinStyle); }
            u3.AddRange(sh.rayUV);
            foreach (int i in sh.tris) t.Add(b + i);
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c);
            m.SetUVs(0, u0); m.SetUVs(1, u1); m.SetUVs(2, u2); m.SetUVs(3, u3);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
        }
    }
}
