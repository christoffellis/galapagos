using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet: level pads under built things (the player's home and hearth, other kinds' colonies). The ground
    /// is levelled flat out to a pad's radius and blends back into the slope over its fade, and goes back to how it was
    /// when the pad goes. Only the grid corners near the pads and the mesh rows round them change (no full rebuild).
    /// The unlevelled ground is kept (gridBase): every height read (HeightP) is of the levelled one.</summary>
    public sealed partial class EvoWorld
    {
        /// <summary>A level pad: centre (on the planet, Unity space), flat out to r, back to the slope by r + fade.</summary>
        public struct Pad
        {
            public Vector3 p; public float r, fade;
            public Pad(Vector3 p, float r, float fade) { this.p = p; this.r = r; this.fade = fade; }
        }

        float[] gridBase;                                  // the ground before levelling
        readonly List<Pad> padsOn = new List<Pad>();       // the pads the ground (grid and mesh) is levelled for
        readonly List<float> padsH = new List<float>();    // each one's level
        Vector3[] cornerDirs;                              // every grid corner's direction (CornerDir), for finding the pads' corners
        // the corners bucketed by direction (a CB^3 grid over the unit cube): a pad only tests the buckets it can reach,
        // not all 6 x PS x PS corners (the same corners are found: the bucket range covers every one within reach)
        const int CB = 32;
        int[] cbStart, cbItems;
        float[] gridOld;                                   // Level's copy of the grid before it changes (reused, not reallocated)
        static int CBin(float x) => Mathf.Clamp((int)((x + 1f) * 0.5f * CB), 0, CB - 1);
        /// <summary>Bumped whenever the ground's heights change (pads levelled or let go): what caches heights rebuilds.</summary>
        public int groundVersion;

        // the terrain mesh's vertices in two streams: what levelling changes (position, normal, face normal and water
        // distance: uv1), uploaded by the rows it touches; and the rest (colour, ground kind: uv0), uploaded only whole
        [StructLayout(LayoutKind.Sequential)] public struct TerrainV0 { public Vector3 p, n; public Vector4 f; }
        [StructLayout(LayoutKind.Sequential)] public struct TerrainV1 { public Color32 c; public Vector4 g; }
        static readonly VertexAttributeDescriptor[] TerrainLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, 0),
        };
        TerrainV0[] terrainV0;                             // the live mesh's first stream (patched in place)

        /// <summary>Pack the planet terrain's arrays into the two streams (on the build's worker thread).</summary>
        static void PackTerrain(MeshArrays ma, out TerrainV0[] v0, out TerrainV1[] v1)
        {
            int n = ma.v.Count;
            v0 = new TerrainV0[n]; v1 = new TerrainV1[n];
            for (int i = 0; i < n; i++)
            {
                v0[i] = new TerrainV0 { p = ma.v[i], n = ma.n[i], f = ma.uv1[i] };
                v1[i] = new TerrainV1 { c = ma.c[i], g = ma.uv0[i] };
            }
        }

        /// <summary>The planet terrain, whole, from a build; then the pads levelled into it again.</summary>
        void ApplyTerrainP(WaterBuild r)
        {
            long wp = EvoFrameProf.Now;
            var m = terrainMesh;
            int n = r.tv0.Length;
            UploadGroundSmooth(r.smooth);
            m.Clear();
            m.SetVertexBufferParams(n, TerrainLayout);
            const MeshUpdateFlags F = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            m.SetVertexBufferData(r.tv0, 0, 0, n, 0, F);
            m.SetVertexBufferData(r.tv1, 0, 0, n, 1, F);
            m.SetTriangles(r.terrain.t, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * (BaseR * 2.2f));
            terrainV0 = r.tv0;
            gridBase = r.grid;
            smAll = true;                          // a new grid: every texel bakes again
            grid = (float[])r.grid.Clone();
            EvoFrameProf.Lap(EvoFrameProf.W_TMESH, ref wp);
            var want = new List<Pad>(padsOn);
            padsOn.Clear(); padsH.Clear();
            Level(want);
            EvoFrameProf.Lap(EvoFrameProf.W_LEVEL, ref wp);
            BakeGroundNormals();
            EvoFrameProf.Lap(EvoFrameProf.W_BAKE, ref wp);
        }

        /// <summary>Level the ground for these pads (and let go of any not among them). Cheap when nothing changed.</summary>
        public void SetPads(List<Pad> want)
        {
            if (!Planet || terrainV0 == null || gridBase == null) return;
            if (want.Count == padsOn.Count)
            {
                bool same = true;
                for (int i = 0; i < want.Count && same; i++)
                    same = (want[i].p - padsOn[i].p).sqrMagnitude < 0.01f && Mathf.Abs(want[i].r - padsOn[i].r) < 0.05f
                           && Mathf.Abs(want[i].fade - padsOn[i].fade) < 0.05f;
                if (same) return;
            }
            long pp = EvoFrameProf.Now;
            Level(want);
            EvoFrameProf.Lap(EvoFrameProf.PAD_LEVEL, ref pp);
            if (smDirty) BakeGroundNormals();
            EvoFrameProf.Lap(EvoFrameProf.PAD_BAKE, ref pp);
        }

        /// <summary>How much a pad levels the ground at c (on the sphere of BaseR): 1 out to its radius, easing to 0 by r + fade.</summary>
        float PadWeight(in Pad pd, Vector3 c)
        {
            float d = (c - pd.p.normalized * BaseR).magnitude;
            return d <= pd.r ? 1f : d >= pd.r + pd.fade ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (d - pd.r) / pd.fade);
        }

        /// <summary>Every grid corner's direction, bucketed (CornersNear finds the corners round a point without testing all).</summary>
        void EnsureCorners()
        {
            if (cornerDirs != null) return;
            {
                cornerDirs = new Vector3[6 * PS * PS];
                for (int f = 0; f < 6; f++)
                    for (int i = 0; i < PS; i++)
                        for (int j = 0; j < PS; j++)
                            cornerDirs[(f * PS + i) * PS + j] = CornerDir(f, i, j);
                cbStart = new int[CB * CB * CB + 1];
                var bin = new int[cornerDirs.Length];
                for (int k = 0; k < cornerDirs.Length; k++)
                {
                    var d = cornerDirs[k];
                    bin[k] = (CBin(d.x) * CB + CBin(d.y)) * CB + CBin(d.z);
                    cbStart[bin[k] + 1]++;
                }
                for (int q = 0; q < CB * CB * CB; q++) cbStart[q + 1] += cbStart[q];
                cbItems = new int[cornerDirs.Length];
                var fill = (int[])cbStart.Clone();
                for (int k = 0; k < cornerDirs.Length; k++) cbItems[fill[bin[k]]++] = k;
            }
        }

        /// <summary>The grid corners within R of a point on the planet (c on the sphere of BaseR), added to into.</summary>
        void CornersNear(Vector3 c, float R, HashSet<int> into)
        {
            EnsureCorners();
            float R2 = R * R;
            // every corner within R has each direction component within R / BaseR of c's (one bucket of slack for rounding)
            float rr = R / BaseR; var cu = c / BaseR;
            int x0 = Mathf.Max(0, CBin(cu.x - rr) - 1), x1 = Mathf.Min(CB - 1, CBin(cu.x + rr) + 1);
            int y0 = Mathf.Max(0, CBin(cu.y - rr) - 1), y1 = Mathf.Min(CB - 1, CBin(cu.y + rr) + 1);
            int z0 = Mathf.Max(0, CBin(cu.z - rr) - 1), z1 = Mathf.Min(CB - 1, CBin(cu.z + rr) + 1);
            for (int bx = x0; bx <= x1; bx++)
                for (int by = y0; by <= y1; by++)
                    for (int bz = z0; bz <= z1; bz++)
                    {
                        int q = (bx * CB + by) * CB + bz;
                        for (int s = cbStart[q], e = cbStart[q + 1]; s < e; s++)
                        {
                            int k = cbItems[s];
                            var d = cornerDirs[k] * BaseR - c;
                            if (d.sqrMagnitude < R2) into.Add(k);
                        }
                    }
        }

        void Level(List<Pad> want)
        {
            EnsureCorners();
            // each pad's level: the ground at its middle as the bigger pads have levelled it (the biggest first), so a
            // hearth beside the home is levelled onto the home's terrace rather than cutting a step into it
            var pads = new List<Pad>(want);
            var order = new List<int>(); for (int i = 0; i < pads.Count; i++) order.Add(i);
            order.Sort((a, b) => pads[b].r.CompareTo(pads[a].r));
            var hs = new float[pads.Count];
            for (int n = 0; n < order.Count; n++)
            {
                var c = pads[order[n]].p.normalized * BaseR;
                float h = HeightP(gridBase, c);
                for (int m = 0; m < n; m++) h = Mathf.Lerp(h, hs[order[m]], PadWeight(pads[order[m]], c));
                hs[order[n]] = h;
            }
            // the corners the old pads or the new ones reach
            var touched = new HashSet<int>();
            void Reach(Pad pd) => CornersNear(pd.p.normalized * BaseR, pd.r + pd.fade + 0.5f, touched);
            foreach (var pd in padsOn) Reach(pd);
            foreach (var pd in pads) Reach(pd);
            padsOn.Clear(); padsOn.AddRange(pads); padsH.Clear(); padsH.AddRange(hs);
            if (touched.Count == 0) return;
            if (gridOld == null || gridOld.Length != grid.Length) gridOld = new float[grid.Length];
            System.Array.Copy(grid, gridOld, grid.Length);
            var old = gridOld;
            foreach (int k in touched)
            {
                float h = gridBase[k];
                var cp = cornerDirs[k] * BaseR;
                foreach (int q in order) h = Mathf.Lerp(h, hs[q], PadWeight(pads[q], cp));
                grid[k] = h;
                SmMark(k / (PS * PS), (k / PS) % PS, k % PS);
            }
            PatchMesh(touched, old);
            groundVersion++;
            smDirty = true;                        // the spline normals follow (EvoWorld.Smooth)
        }

        /// <summary>The terrain mesh where these grid corners moved (old: the grid before): the cells round them and their
        /// neighbours (whose smooth normals lean on them), patched in place and uploaded by runs of rows.</summary>
        void PatchMesh(HashSet<int> touched, float[] old)
        {
            // the mesh: the cells round every corner that moved, and their neighbours (whose smooth normals lean on them)
            var cells = new HashSet<int>();                // f * PG * PG + i * PG + j
            foreach (int k in touched)
            {
                int f = k / (PS * PS), i = (k / PS) % PS, j = k % PS;
                for (int di = -2; di <= 1; di++)
                    for (int dj = -2; dj <= 1; dj++)
                    {
                        int ci = i + di, cj = j + dj;
                        if (ci < 0 || cj < 0 || ci >= PG || cj >= PG) continue;
                        cells.Add((f * PG + ci) * PG + cj);
                    }
            }
            float R0 = BaseR;
            Vector3 CPn(float[] g, int f, int i, int j) => cornerDirs[(f * PS + Mathf.Clamp(i, 0, PG)) * PS + Mathf.Clamp(j, 0, PG)] * (R0 + GP(g, f, i, j));
            Vector3 CNn(int f, int i, int j)
            {   // as TerrainArraysP: the smooth normal from the corners either side
                var du = CPn(grid, f, Mathf.Min(PG, i + 1), j) - CPn(grid, f, Mathf.Max(0, i - 1), j);
                var dv = CPn(grid, f, i, Mathf.Min(PG, j + 1)) - CPn(grid, f, i, Mathf.Max(0, j - 1));
                var nn = Vector3.Cross(du, dv).normalized;
                if (Vector3.Dot(nn, cornerDirs[(f * PS + i) * PS + j]) < 0) nn = -nn;
                return nn;
            }
            var rows = new List<int>(cells); rows.Sort();
            var v = terrainV0;
            void Set(int vi, int f, int i, int j) { v[vi].p = CPn(grid, f, i, j); v[vi].n = CNn(f, i, j); }
            void Face(int v0)
            {
                var fn = Vector3.Cross(v[v0 + 1].p - v[v0].p, v[v0 + 2].p - v[v0].p).normalized;
                if (Vector3.Dot(fn, (v[v0].p + v[v0 + 1].p + v[v0 + 2].p).normalized) < 0) fn = -fn;
                for (int s = 0; s < 3; s++) v[v0 + s].f = new Vector4(fn.x, fn.y, fn.z, v[v0 + s].f.w);
            }
            foreach (int cell in rows)
            {
                int f = cell / (PG * PG), i = (cell / PG) % PG, j = cell % PG, b = cell * 6;
                // which corner each vertex is (Tri may have swapped the last two to face up): by where they were
                var pb = CPn(old, f, i + 1, j); var pc = CPn(old, f, i, j + 1);
                bool sw1 = (v[b + 1].p - pb).sqrMagnitude > (v[b + 1].p - pc).sqrMagnitude;
                var pd = CPn(old, f, i + 1, j + 1);
                bool sw2 = (v[b + 4].p - pd).sqrMagnitude > (v[b + 4].p - pc).sqrMagnitude;
                Set(b, f, i, j);
                if (!sw1) { Set(b + 1, f, i + 1, j); Set(b + 2, f, i, j + 1); } else { Set(b + 1, f, i, j + 1); Set(b + 2, f, i + 1, j); }
                Set(b + 3, f, i + 1, j);
                if (!sw2) { Set(b + 4, f, i + 1, j + 1); Set(b + 5, f, i, j + 1); } else { Set(b + 4, f, i, j + 1); Set(b + 5, f, i + 1, j + 1); }
                Face(b); Face(b + 3);
            }
            // upload: runs of consecutive cells
            const MeshUpdateFlags F = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices
                                      | MeshUpdateFlags.DontResetBoneBounds | MeshUpdateFlags.DontNotifyMeshUsers;
            for (int a = 0; a < rows.Count;)
            {
                int e = a;
                while (e + 1 < rows.Count && rows[e + 1] == rows[e] + 1) e++;
                int start = rows[a] * 6, count = (rows[e] - rows[a] + 1) * 6;
                terrainMesh.SetVertexBufferData(v, start, start, count, 0, F);
                a = e + 1;
            }
        }
    }
}
