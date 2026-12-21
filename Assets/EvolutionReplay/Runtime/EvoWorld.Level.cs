using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet: the standing water drawn from its level per water cell (Shaders/EvoLevel.hlsl, EvoWater).
    ///
    /// The surface is a fixed shell over the ground's grid, built once. Its vertices are lifted in the shader to the level
    /// in a texture: the water's own level where there is standing water, and just under the ground (min(level of the
    /// water beside it, ground - 1)) where there isn't, so the surface dips under the bank between the two and the
    /// ground cuts the shoreline wherever they meet. No surface can hang over dry land, and nothing about the water is
    /// baked into the ground: a change to the water is a change to the texture (a few faces re-uploaded), not a rebuild.
    ///
    /// Live play reads the sim's standing water (PlanetWater.stand) as it changes, between ticks (TakeLiveWater): the
    /// water follows the world tools at once, and holes fill as the sim fills them. Recorded runs work the level out
    /// from each epoch's maps (still water's distance and surface heights) with the rest of the rebuild.
    /// The quads drawn are the ones near standing water (lvNear), in one index buffer.</summary>
    public sealed partial class EvoWorld
    {
        /// <summary>Off: the water surface as before (a mesh baked from the epoch's maps, rebuilt with the ground).</summary>
        public static bool LevelWater = true;
        /// <summary>Live play: the sim's water (EvoReplayDirector sets it), read only between ticks.</summary>
        public static PlanetWater liveWater;

        const int LvB = 2;                   // border texels round each face
        const int LvRings = 3;               // dry cells this near standing water take its level (capped under the ground)
        // how far under the sim's ground the surface dips where there's no water: just past the drawn ground's lowest
        // (e - 0.33: EvoWorld.SmoothHeightP0), so the ground cuts the surface just beyond the shore and the water shader's
        // fade along the smooth shore field draws the waterline itself (the cut alone zigzags along the 3.2 m facets)
        const float LvUnder = 0.6f;
        static readonly int LvTexId = Shader.PropertyToID("_EvoLevelTex"), LvId = Shader.PropertyToID("_EvoLevel");

        /// <summary>The level field worked out whole (a recorded run's rebuild, on its worker; live play's first build).</summary>
        public sealed class LevelField { public float[] stand, ext, size; public bool[] near; }

        int lvN, lvT;
        int[] lvNb;                          // the water cells' 3x3 neighbours (PlanetWater's table, live)
        int[] lvSrc;                         // per texel: the cell it shows
        float[] lvStand, lvExt, lvSize, lvStill;
        bool[] lvNear;
        ushort[] lvPx;
        readonly bool[] lvFaceDirty = new bool[6];
        Texture2DArray lvTex;
        Mesh lvMesh;
        int[] lvQuadTris, lvQuadCell;
        bool[] lvQuadOn;
        bool lvIbDirty;
        ushort[] shorePx;                    // the shore field's pixels as last uploaded (patched in place, live)
        readonly bool[] shoreFaceDirty = new bool[6];
        readonly List<int> lvChanged = new List<int>(), lvFlip = new List<int>(), lvRegion = new List<int>();
        int[] lvStamp; int lvGen;
        bool[] lvFlipMark;                   // (TakeLiveWater: the cells whose water came or went this time)
        int lvSeen = -1;
        /// <summary>Profiling: cells patched and the time it took (ms) at the last TakeLiveWater with changes.</summary>
        public int lvLastCells; public float lvLastMs;

        bool LevelOn => Planet && LevelWater && data.waterNW > 0 && data.elevation != null;

        // ------------------------------------------------------------ the field, whole
        /// <summary>The 3x3 neighbour table of the water cells (the sim's own, live).</summary>
        int[] LvNeighbours() => liveWater != null && liveWater.T != null ? liveWater.T : (lvNb ??= SimPlanet.NeighbourTable(data.waterNW, 1));

        /// <summary>The level field from standing water levels (NaN: none) and the shore's distance (any thread).</summary>
        static LevelField LvCompute(float[] stand, float[] elev, float[] still, float[] allSd, int[] nb)
        {
            int nc = stand.Length;
            var f = new LevelField { stand = stand, ext = new float[nc], size = new float[nc], near = new bool[nc] };
            // the level of the standing water beside each cell, out to LvRings (the lowest, where two meet)
            var cur = (float[])stand.Clone(); var nxt = new float[nc];
            for (int r = 0; r < LvRings; r++)
            {
                System.Threading.Tasks.Parallel.For(0, 6, face =>
                {
                    int n0 = face * (nc / 6), n1 = n0 + nc / 6;
                    for (int c = n0; c < n1; c++)
                    {
                        float v = cur[c];
                        if (float.IsNaN(v))
                            for (int q = 0; q < 9; q++)
                            {
                                int j = nb[c * 9 + q];
                                if (j >= 0 && !float.IsNaN(cur[j]) && !(cur[j] >= v)) v = cur[j];
                            }
                        nxt[c] = v;
                    }
                });
                var t = cur; cur = nxt; nxt = t;
            }
            for (int c = 0; c < nc; c++)
            {
                f.near[c] = !float.IsNaN(cur[c]);
                f.ext[c] = LvExt(stand[c], cur[c], elev[c], allSd != null && allSd[c] > 0f);
            }
            LvSizes(f, still, nb);
            return f;
        }

        /// <summary>A cell's level for the texture: its own water's; else the water beside it's, flat, where the ground
        /// stands over it; else under the ground.</summary>
        static float LvExt(float stand, float near, float elev, bool river)
        {
            if (!float.IsNaN(stand)) return stand;
            float under = elev - LvUnder;
            if (float.IsNaN(near)) return under;
            // ground at or over the water beside it: the surface runs on flat and the ground's own depth cuts it
            // (sloping it down under the bank drew gaps of dry sand wherever the drawn ground sits a little low)
            if (elev >= near) return near;   // (a river's cells too: its ribbon is its own water; lake level over a channel
                                             // under it spread a pale sheet over the banks at the mouth)
            return under;                    // dry ground under the level (a basin past a ridge): keep it dry
        }

        /// <summary>How big each body of standing water is (its deepest distance from shore), and the dry cells beside it
        /// the most of their neighbours' (so the surf reaches the shore).</summary>
        static void LvSizes(LevelField f, float[] still, int[] nb)
        {
            int nc = f.stand.Length;
            var size = f.size; var seen = new bool[nc]; var q = new List<int>();
            for (int c0 = 0; c0 < nc; c0++)
            {
                if (seen[c0] || float.IsNaN(f.stand[c0])) continue;
                q.Clear(); q.Add(c0); seen[c0] = true;
                float mx = 0f;
                for (int h = 0; h < q.Count; h++)
                {
                    int c = q[h];
                    if (still != null) mx = Mathf.Max(mx, still[c]);
                    for (int k = 0; k < 9; k++)
                    {
                        int j = nb[c * 9 + k];
                        if (j >= 0 && !seen[j] && !float.IsNaN(f.stand[j])) { seen[j] = true; q.Add(j); }
                    }
                }
                if (still == null) mx = 30f;
                foreach (int c in q) size[c] = mx;
            }
            for (int r = 0; r < 2; r++)
            {
                var s2 = (float[])size.Clone();
                for (int c = 0; c < nc; c++)
                {
                    if (!float.IsNaN(f.stand[c])) continue;
                    float m = size[c];
                    for (int k = 0; k < 9; k++) { int j = nb[c * 9 + k]; if (j >= 0) m = Mathf.Max(m, size[j]); }
                    s2[c] = m;
                }
                System.Array.Copy(s2, size, nc);
            }
        }

        /// <summary>A recorded run's level field for an epoch (worker): standing water where the still water's distance
        /// is positive, at the epoch's surface height.</summary>
        LevelField LvFromFrames(float[] still, float[] surf, float[] allSd)
        {
            if (still == null || surf == null || data.elevation == null) return null;
            int nc = still.Length;
            var stand = new float[nc];
            for (int c = 0; c < nc; c++) stand[c] = still[c] > 0f ? surf[c] : float.NaN;
            return LvCompute(stand, data.elevation, still, allSd, LvNeighbours());
        }

        // ------------------------------------------------------------ the texture and the shell
        void LvSetup()
        {
            int N = data.waterNW;
            if (lvN == N && lvSrc != null) return;
            lvN = N; lvT = N + 2 * LvB;
            int T = lvT;
            lvSrc = new int[6 * T * T];
            for (int f = 0; f < 6; f++)
                for (int a = 0; a < T; a++)
                    for (int b = 0; b < T; b++)
                    {
                        int i = a - LvB, j = b - LvB;
                        lvSrc[(f * T + a) * T + b] = i >= 0 && i < N && j >= 0 && j < N ? f * N * N + i * N + j
                            : EvoPlanet.CellOf(EvoPlanet.FaceDir(f, i + 0.5f, j + 0.5f, N), N);
                    }
            lvPx = new ushort[6 * T * T * 2];
            lvTex = new Texture2DArray(T, T, 6, TextureFormat.RGHalf, false, true)
                    { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "Evo Water Level" };
            lvStamp = new int[6 * N * N]; lvFlipMark = new bool[6 * N * N];
            for (int f = 0; f < 6; f++) lvFaceDirty[f] = true;
        }

        /// <summary>The shell: a vertex on every ground grid corner (at the radius: the shader lifts it), two triangles a
        /// quad as the old surface had, each quad listed against the water cell under its middle.</summary>
        void LvBuildMesh()
        {
            if (lvMesh != null) return;
            int nv = 6 * PS * PS, nq = 6 * PG * PG, N = data.waterNW;
            var v = new Vector3[nv];
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PS; i++)
                    for (int j = 0; j < PS; j++)
                        v[(f * PS + i) * PS + j] = CornerDir(f, i, j) * (BaseR + WaterLevel);
            lvQuadTris = new int[nq * 6]; lvQuadCell = new int[nq]; lvQuadOn = new bool[nq];
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PG; i++)
                    for (int j = 0; j < PG; j++)
                    {
                        int q = (f * PG + i) * PG + j;
                        int a = (f * PS + i) * PS + j, b = (f * PS + i + 1) * PS + j, c = (f * PS + i) * PS + j + 1, d = (f * PS + i + 1) * PS + j + 1;
                        bool up = Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), v[a]) >= 0;
                        int o = q * 6;
                        if (up) { lvQuadTris[o] = a; lvQuadTris[o + 1] = b; lvQuadTris[o + 2] = c; lvQuadTris[o + 3] = b; lvQuadTris[o + 4] = d; lvQuadTris[o + 5] = c; }
                        else { lvQuadTris[o] = a; lvQuadTris[o + 1] = c; lvQuadTris[o + 2] = b; lvQuadTris[o + 3] = b; lvQuadTris[o + 4] = c; lvQuadTris[o + 5] = d; }
                        int ci = Mathf.Min(N - 1, (int)((i + 0.5f) / PG * N)), cj = Mathf.Min(N - 1, (int)((j + 0.5f) / PG * N));
                        lvQuadCell[q] = f * N * N + ci * N + cj;
                    }
            lvMesh = new Mesh { name = "Evo Water (level)", indexFormat = IndexFormat.UInt32 };
            lvMesh.SetVertices(v);
            lvMesh.bounds = new Bounds(Vector3.zero, Vector3.one * (BaseR * 2.2f));
        }

        void LvApplyIb()
        {
            lvIbDirty = false;
            int nq = lvQuadOn.Length, on = 0;
            for (int q = 0; q < nq; q++) if (lvQuadOn[q]) on++;
            var idx = new int[on * 6]; int k = 0;
            for (int q = 0; q < nq; q++)
                if (lvQuadOn[q]) { System.Array.Copy(lvQuadTris, q * 6, idx, k, 6); k += 6; }
            lvMesh.SetIndices(idx, MeshTopology.Triangles, 0, false);
            lvMesh.bounds = new Bounds(Vector3.zero, Vector3.one * (BaseR * 2.2f));
        }

        void LvUpload()
        {
            int T = lvT, TT = T * T; bool any = false;
            for (int f = 0; f < 6; f++)
            {
                if (!lvFaceDirty[f]) continue;
                lvFaceDirty[f] = false; any = true;
                for (int q = f * TT; q < (f + 1) * TT; q++)
                {
                    int c = lvSrc[q];
                    lvPx[q * 2] = Mathf.FloatToHalf(lvExt[c]); lvPx[q * 2 + 1] = Mathf.FloatToHalf(lvSize[c]);
                }
                lvTex.SetPixelData(lvPx, 0, f, f * TT * 2);
            }
            if (any) lvTex.Apply(false, false);
            Shader.SetGlobalTexture(LvTexId, lvTex);
            Shader.SetGlobalVector(LvId, new Vector4(1f, lvN, lvT, LvB));
        }

        /// <summary>Put a whole level field up (main thread): the texture, and the quads near water.</summary>
        void LvApply(LevelField lf, float[] still)
        {
            if (lf == null) return;
            LvSetup(); LvBuildMesh();
            lvStand = lf.stand; lvExt = lf.ext; lvSize = lf.size; lvNear = lf.near;
            lvStill = still != null ? (float[])still.Clone() : null;
            for (int f = 0; f < 6; f++) lvFaceDirty[f] = true;
            for (int q = 0; q < lvQuadOn.Length; q++) lvQuadOn[q] = lvNear[lvQuadCell[q]];
            LvApplyIb();
            LvUpload();
        }

        /// <summary>Off (a flat run, or level water switched off): the water shader uses its baked mesh.</summary>
        static void LvOff() => Shader.SetGlobalVector(LvId, Vector4.zero);

        // ------------------------------------------------------------ live: following the sim
        /// <summary>Live play, between ticks: the cells whose standing water changed (PlanetWater.TakeStandChanges) into
        /// the level texture (the faces they're on re-uploaded), the quads near new water switched on, and where water came
        /// or went, the shore's distance worked out again round it (the surf and colour follow).</summary>
        /// <summary>Live play: the land at these cells was reshaped (data.elevation already holds the new heights). Their
        /// levels for the texture lean on their own ground: worked out again (land raised out of a lake held its old
        /// under-the-ground level otherwise, and drew walled pits of water in the new land).</summary>
        /// <summary>A cell's ground height (live: the sim's own, as it is now; data.elevation can lag behind a reshape).</summary>
        float LvElev(int c) => liveWater != null && liveWater.E != null ? (float)liveWater.E[c] : data.elevation[c];

        public void LvElevChanged(List<int> cells)
        {
            if (lvStand == null || !LevelOn || cells.Count == 0) return;
            var nb = LvNeighbours(); int N = lvN, NN = N * N;
            var allSd = builtSd;
            foreach (int c in cells)
            {
                if (c >= lvExt.Length) continue;
                lvExt[c] = LvExt(lvStand[c], LvNearLevel(c, nb), LvElev(c), allSd != null && allSd[c] > 0f);
                int f = c / NN, i = (c / N) % N, jj = c % N;
                lvFaceDirty[f] = true;
                if (i < LvB + 1 || jj < LvB + 1 || i >= N - LvB - 1 || jj >= N - LvB - 1) for (int ff = 0; ff < 6; ff++) lvFaceDirty[ff] = true;
            }
            LvUpload();
        }

        public void TakeLiveWater(PlanetWater w)
        {
            if (w == null || w.stand == null || lvStand == null || !LevelOn) return;
            FlushCover();
            if (w.standVersion == lvSeen) return;
            lvSeen = w.standVersion;
            w.TakeStandChanges(lvChanged);
            if (lvChanged.Count == 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var nb = LvNeighbours(); int N = lvN, NN = N * N;
            lvFlip.Clear();
            foreach (int c in lvChanged)
            {
                float v = w.stand[c];
                if (float.IsNaN(lvStand[c]) != float.IsNaN(v)) { lvFlip.Add(c); lvFlipMark[c] = true; }
                lvStand[c] = v;
            }
            // every cell whose level for the texture leans on these: out to LvRings
            LvGrow(lvChanged, LvRings, nb, lvRegion);
            var allSd = builtSd;
            foreach (int c in lvRegion)
            {
                float near = LvNearLevel(c, nb);
                lvExt[c] = LvExt(lvStand[c], near, LvElev(c), allSd != null && allSd[c] > 0f);
                bool nr = !float.IsNaN(near);
                if (nr && !lvNear[c]) { lvNear[c] = true; LvQuadsOn(c); }
                if (float.IsNaN(lvStand[c])) { if (lvSize[c] > 0f && near != near) lvSize[c] = 0f; }
                else if (w.InFill(c)) lvSize[c] = 0f;                // a hole filling: no surf rolling in yet
                else
                {   // new water takes the size of the water it has joined (the same level): a hole still filling, none (no surf)
                    float sz = 0f;
                    for (int q = 0; q < 9; q++)
                    {
                        int j = nb[c * 9 + q];
                        if (j >= 0 && j != c && !float.IsNaN(lvStand[j]) && Mathf.Abs(lvStand[j] - lvStand[c]) < 0.05f) sz = Mathf.Max(sz, lvSize[j]);
                    }
                    if (sz > lvSize[c] || lvFlipMark[c]) lvSize[c] = sz;
                }
                int f = c / NN, i = (c / N) % N, jj = c % N;
                lvFaceDirty[f] = true;
                if (i < LvB + 1 || jj < LvB + 1 || i >= N - LvB - 1 || jj >= N - LvB - 1) for (int ff = 0; ff < 6; ff++) lvFaceDirty[ff] = true;
            }
            for (int pass = 0; pass < 3; pass++)          // a joined hole takes its body's size across (from the edge in)
                foreach (int c in lvRegion)
                {
                    if (float.IsNaN(lvStand[c]) || w.InFill(c) || lvSize[c] > 0f) continue;
                    for (int q = 0; q < 9; q++)
                    {
                        int j = nb[c * 9 + q];
                        if (j >= 0 && !float.IsNaN(lvStand[j]) && Mathf.Abs(lvStand[j] - lvStand[c]) < 0.05f) lvSize[c] = Mathf.Max(lvSize[c], lvSize[j]);
                    }
                }
            foreach (int c in lvFlip) lvFlipMark[c] = false;
            if (lvIbDirty) LvApplyIb();
            LvUpload();
            if (lvFlip.Count > 0)
            {
                LvShorePatch(lvFlip, nb, w.C);
                foreach (int c in lvFlip)
                {   // the grass and pebbles there are worked out again (no tufts standing in new water)
                    var pc = EvoPlanet.ToUnity(new Vector3((float)w.C[c * 3], (float)w.C[c * 3 + 1], (float)w.C[c * 3 + 2]));
                    bool inside = false;
                    for (int q = coverDirty.Count - 1; q >= 0 && !inside; q--) if ((pc - (Vector3)coverDirty[q]).sqrMagnitude < 64f) inside = true;
                    if (!inside) coverDirty.Add(new Vector4(pc.x, pc.y, pc.z, 10f));
                }
            }
            lvLastCells = lvChanged.Count; lvLastMs = (float)sw.Elapsed.TotalMilliseconds;
        }

        readonly List<Vector4> coverDirty = new List<Vector4>();
        float coverFlushAt;

        /// <summary>The ground cover where water came or went, rebuilt at most a couple of times a second (a hole filling
        /// moves its edge every frame).</summary>
        /// <summary>The ground cover where water came or went, rebuilt now (stills: no frames go by to throttle over).</summary>
        public void FlushCoverNow() { coverFlushAt = 0f; FlushCover(); }

        void FlushCover()
        {
            if (coverDirty.Count == 0 || Time.realtimeSinceStartup < coverFlushAt) return;
            coverFlushAt = Time.realtimeSinceStartup + 0.4f;
            foreach (var s in coverDirty) cover?.InvalidateNear((Vector3)s, s.w);
            coverDirty.Clear();
        }

        /// <summary>The cells within rings of these (each once), via the neighbour table.</summary>
        void LvGrow(List<int> seeds, int rings, int[] nb, List<int> into)
        {
            into.Clear();
            if (++lvGen == int.MaxValue) { System.Array.Clear(lvStamp, 0, lvStamp.Length); lvGen = 1; }
            foreach (int c in seeds) if (lvStamp[c] != lvGen) { lvStamp[c] = lvGen; into.Add(c); }
            int from = 0;
            for (int r = 0; r < rings; r++)
            {
                int to = into.Count;
                for (int h = from; h < to; h++)
                {
                    int c = into[h];
                    for (int q = 0; q < 9; q++)
                    {
                        int j = nb[c * 9 + q];
                        if (j >= 0 && lvStamp[j] != lvGen) { lvStamp[j] = lvGen; into.Add(j); }
                    }
                }
                from = to;
            }
        }

        readonly List<int> lvNearQ = new List<int>();
        int[] lvStamp2; int lvGen2;

        /// <summary>The lowest standing water level within LvRings of a cell (NaN: none); its own if it has some.</summary>
        float LvNearLevel(int c, int[] nb)
        {
            if (!float.IsNaN(lvStand[c])) return lvStand[c];
            lvStamp2 ??= new int[lvStamp.Length];
            if (++lvGen2 == int.MaxValue) { System.Array.Clear(lvStamp2, 0, lvStamp2.Length); lvGen2 = 1; }
            var q = lvNearQ; q.Clear(); q.Add(c); lvStamp2[c] = lvGen2;
            float best = float.NaN; int from = 0;
            for (int r = 0; r < LvRings; r++)
            {
                int to = q.Count;
                for (int h = from; h < to; h++)
                {
                    int x = q[h];
                    for (int k = 0; k < 9; k++)
                    {
                        int j = nb[x * 9 + k];
                        if (j < 0 || lvStamp2[j] == lvGen2) continue;
                        lvStamp2[j] = lvGen2; q.Add(j);
                        float s = lvStand[j];
                        if (!float.IsNaN(s) && !(s >= best)) best = s;
                    }
                }
                from = to;
            }
            return best;
        }

        /// <summary>The quads round a water cell drawn (it's near water now).</summary>
        void LvQuadsOn(int c)
        {
            int N = lvN, NN = N * N, f = c / NN, i = (c / N) % N, j = c % N;
            int qi = (int)((i + 0.5f) / N * PG), qj = (int)((j + 0.5f) / N * PG);
            for (int a = Mathf.Max(0, qi - 1); a <= Mathf.Min(PG - 1, qi + 1); a++)
                for (int b = Mathf.Max(0, qj - 1); b <= Mathf.Min(PG - 1, qj + 1); b++)
                {
                    int q = (f * PG + a) * PG + b;
                    if (!lvQuadOn[q]) { lvQuadOn[q] = true; lvIbDirty = true; }
                }
        }

        const int ShoreRings = 8;            // the shore's distance is worked out again this far round water that came or went

        /// <summary>Water came or went at these cells: the standing water's signed distance (the shore field's x) worked out
        /// again round them, as the sim works it (the distance to the nearest cell of the other kind, > 0 in water), out
        /// to ShoreRings; further than that it keeps what it had, if that's further still.</summary>
        void LvShorePatch(List<int> flips, int[] nb, double[] C)
        {
            if (shorePx == null || lvStill == null || C == null) return;
            var region = new List<int>();
            LvGrow(flips, ShoreRings, nb, region);
            int N = lvN, NN = N * N;
            float reach = ShoreRings * (float)PlanetWater.WRES;
            var ring = new List<int>();
            var stamp = lvStamp2 ??= new int[lvStamp.Length];
            foreach (int c in region)
            {
                bool wet = !float.IsNaN(lvStand[c]);
                double cx = C[c * 3], cy = C[c * 3 + 1], cz = C[c * 3 + 2];
                double best = double.MaxValue;
                if (++lvGen2 == int.MaxValue) { System.Array.Clear(stamp, 0, stamp.Length); lvGen2 = 1; }
                ring.Clear(); ring.Add(c); stamp[c] = lvGen2;
                int from = 0;
                for (int r = 0; r < ShoreRings; r++)
                {
                    int to = ring.Count;
                    for (int h = from; h < to; h++)
                    {
                        int x = ring[h];
                        for (int k = 0; k < 9; k++)
                        {
                            int j = nb[x * 9 + k];
                            if (j < 0 || stamp[j] == lvGen2) continue;
                            stamp[j] = lvGen2; ring.Add(j);
                            if (float.IsNaN(lvStand[j]) == wet)
                            {
                                double dx = C[j * 3] - cx, dy = C[j * 3 + 1] - cy, dz = C[j * 3 + 2] - cz;
                                double d2 = dx * dx + dy * dy + dz * dz;
                                if (d2 < best) best = d2;
                            }
                        }
                    }
                    from = to;
                }
                float d = best < double.MaxValue ? (float)System.Math.Sqrt(best) : float.MaxValue;
                float old = lvStill[c];
                float v = d < float.MaxValue ? (wet ? d : -d)
                        : (wet ? (old > reach ? old : reach) : (old < -reach ? old : -reach));
                lvStill[c] = v;
                shorePx[c * 4] = Mathf.FloatToHalf(Mathf.Clamp(v, -30f, 30f));
                shoreFaceDirty[c / NN] = true;
            }
            if (shoreTex == null) return;
            bool any = false;
            for (int f = 0; f < 6; f++)
            {
                if (!shoreFaceDirty[f]) continue;
                shoreFaceDirty[f] = false; any = true;
                shoreTex.SetPixelData(shorePx, 0, f, f * NN * 4);
            }
            if (any) shoreTex.Apply(false, false);
        }

        /// <summary>Live: the first build's level field, from the sim's standing water as it is (main thread).</summary>
        void LvInitLive(float[] still)
        {
            var w = liveWater;
            var stand = (float[])w.stand.Clone();
            lvSeen = w.standVersion;
            w.TakeStandChanges(lvChanged);            // (all of them are in the copy)
            LvApply(LvCompute(stand, data.elevation, still, builtSd, LvNeighbours()), still);
        }

        /// <summary>Live, after a rebuild swapped in a new shore field (from the epoch's maps): where the water the sim
        /// has now differs from the epoch's, the shore's distance worked out again round it.</summary>
        void LvReconcileShore(float[] still)
        {
            if (still == null || lvStand == null) return;
            lvStill = (float[])still.Clone();
            var diff = new List<int>();
            for (int c = 0; c < still.Length; c++)
                if ((still[c] > 0f) == float.IsNaN(lvStand[c])) diff.Add(c);
            if (diff.Count > 0 && liveWater != null) LvShorePatch(diff, LvNeighbours(), liveWater.C);
        }

        /// <summary>Level water: the standing water's level at a point (its cell's; NaN: none there).</summary>
        public float StandAt(Vector3 pU)
        {
            if (lvStand == null) return float.NaN;
            return lvStand[EvoPlanet.CellOf(EvoPlanet.ToSim(pU), lvN)];
        }
    }
}
