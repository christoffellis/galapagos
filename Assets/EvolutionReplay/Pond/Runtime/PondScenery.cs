using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Pond
{
    /// <summary>Everything in the pool that isn't a creature: the sand bed and rocky rim (the ground shader), the water
    /// over it (the seen-into toon water), the chalk seeps, the plants' stems (batched by floor chunk, rebuilt when a
    /// plant in the chunk comes or goes) and their leaves (instanced, one per leaf slot: an eaten leaf shrinks away and
    /// grows back; tinted by what it holds: carotene orange, chalk pink), eggs and carcasses.
    /// World = sim metres x PondBody.Scale.</summary>
    public sealed class PondScenery
    {
        const float S = PondBody.Scale;
        readonly PondSim sim;
        readonly Material groundMat, waterMat, underMat, stemMat, leafMat, partMat;
        public Material GroundMaterial => groundMat;
        public bool drawFloor = true;
        readonly EvoParts parts;
        public Mesh floor, water;
        readonly Mesh[] leafMesh = new Mesh[PondLSystems.Kinds * 2];             // near (finely divided), then far
        readonly Quaternion[] leafAlign = new Quaternion[PondLSystems.Kinds];     // turns a leaf part's reach onto +z
        readonly Plane[] frustum = new Plane[6];
        int leafFrame;
        [Tooltip("Render units: plants closer than this get the finely divided leaves")]
        public float leafNearDist = 30f;
        Mesh crust, crustFar, egg;
        PondCorals corals;
        public PondCorals Corals => corals;
        [Tooltip("Draw the corals, anemones, sea fans and sponges")]
        public bool drawCorals = true;
        [Tooltip("Render units: coral patches further than this are not drawn (the haze has them)")]
        public float coralDist = 120f;
        // the boulders (the sim's rocks): three models, near and far
        readonly Mesh[] rockMesh = new Mesh[3], rockFar = new Mesh[3];
        readonly List<Matrix4x4>[] rockNearM = new List<Matrix4x4>[3], rockFarM = new List<Matrix4x4>[3];
        readonly List<Vector4> zeroC = new List<Vector4>();
        Matrix4x4[] rockMat;
        int[] rockKind;
        public float rockNearDist = 45f;
        Vector3 eggReach = Vector3.up;
        // stems: the floor in chunks, each one mesh of every stem rooted in it
        const float ChunkM = 1f;
        readonly int nChunk;
        readonly Mesh[] chunkMesh;
        readonly bool[] chunkDirty;
        readonly HashSet<int> knownPlants = new HashSet<int>();
        // instancing buffers
        readonly List<Matrix4x4>[] leafM = new List<Matrix4x4>[PondLSystems.Kinds * 2];
        readonly List<Vector4>[] leafC = new List<Vector4>[PondLSystems.Kinds * 2];
        readonly List<Matrix4x4> eggM = new List<Matrix4x4>(), crustM = new List<Matrix4x4>();
        readonly List<Vector4> eggC = new List<Vector4>(), crustC = new List<Vector4>();
        static readonly int RecolId = Shader.PropertyToID("_EvoRecol");
        readonly Vector4[] recolBuf = new Vector4[1023];
        readonly Matrix4x4[] matBuf = new Matrix4x4[1023];
        readonly float baseLeafHue;
        readonly float leafH0, leafS0, leafV0;           // the leaf parts' own colour (palette 31), for the recolour

        public PondScenery(PondSim sim, Shader vertexLit, Shader waterShader, Shader underShader = null)
        {
            this.sim = sim;
            groundMat = EvoMaterials.Ground(vertexLit);
            groundMat.EnableKeyword("_EVO_GROUND");
            waterMat = EvoMaterials.Water(waterShader);
            waterMat.SetColor("_Shallow", EvoPalette.Get(41)); waterMat.SetColor("_Deep", EvoPalette.Get(39));
            waterMat.SetFloat("_Opacity", 0.5f); waterMat.SetFloat("_WaveHeight", 0.03f); waterMat.SetFloat("_Surf", 0f);
            waterMat.SetFloat("_Absorb", 0.14f); waterMat.SetFloat("_Bend", 0.05f); waterMat.SetFloat("_Ripple", 0.25f); waterMat.SetFloat("_Rim", 0.08f);
            // the surface from below (the swimmer's ceiling): Snell's window and the mirror round it
            if (underShader == null) underShader = Shader.Find("Hidden/Evolution/PondSurfaceUnder");
            if (underShader != null)
            {
                underMat = new Material(underShader) { renderQueue = 3000 };
                underMat.SetFloat("_WaveHeight", 0.03f);
                underMat.SetColor("_Sky", Color.Lerp(EvoPalette.Get(41), Color.white, 0.7f));
                underMat.SetColor("_Mirror", Color.Lerp(EvoPalette.Get(39), EvoPalette.Get(41), 0.55f));
            }
            stemMat = EvoMaterials.Plants(vertexLit);
            stemMat.DisableKeyword("_EVO_BREATHE");       // (it moves about the mesh's origin: a chunk's, not a plant's)
            leafMat = EvoMaterials.Plants(vertexLit);
            leafMat.DisableKeyword("_EVO_BREATHE");
            leafMat.EnableKeyword("_EVO_RECOLOR");        // each leaf in its own colour (what it holds, how full it is)
            leafMat.enableInstancing = true;
            partMat = EvoMaterials.Plants(vertexLit);
            partMat.DisableKeyword("_EVO_BREATHE");
            partMat.EnableKeyword("_EVO_RECOLOR");

            parts = EvoParts.Load();
            Color.RGBToHSV(EvoPalette.Get(31), out baseLeafHue, out _, out _);
            Color.RGBToHSV(EvoPalette.Get(31), out leafH0, out leafS0, out leafV0);
            string[] names = { "Leaf_Kelp", "Leaf_Fern", "Leaf_Lettuce", "Leaf_Whorl" };
            for (int k = 0; k < PondLSystems.Kinds; k++)
            {
                var p = parts.Get(names[k]);
                var pf = parts.Get(names[k] + "_Far") ?? p;
                leafMesh[k] = p != null ? PartMesh(p, EvoPalette.Get(31), names[k]) : FallbackLeaf();
                leafMesh[k + PondLSystems.Kinds] = pf != null ? PartMesh(pf, EvoPalette.Get(31), names[k] + "_Far") : leafMesh[k];
                leafAlign[k] = Quaternion.Inverse(Quaternion.LookRotation(p != null ? Reach(p) : Vector3.right, Vector3.up));
                leafM[k] = new List<Matrix4x4>(); leafC[k] = new List<Vector4>();
                leafM[k + PondLSystems.Kinds] = new List<Matrix4x4>(); leafC[k + PondLSystems.Kinds] = new List<Vector4>();
            }
            var cp = parts.Get("Seep_Crust");
            crust = cp != null ? PartMesh(cp, EvoParts.Own, "Seep_Crust") : null;
            var cf = parts.Get("Seep_Crust_Far");
            crustFar = cf != null ? PartMesh(cf, EvoParts.Own, "Seep_Crust_Far") : crust;
            var ep = parts.Get("Spawn_Eggs") ?? parts.Get("Egg");
            egg = ep != null ? PartMesh(ep, EvoPalette.Get(23), "Pond Egg") : FallbackLeaf();

            string[] rn = { "Pool_Boulder_A", "Pool_Boulder_B", "Pool_Boulder_C" };
            for (int k = 0; k < 3; k++)
            {
                var rp = parts.Get(rn[k]); var rf = parts.Get(rn[k] + "_Far");
                rockMesh[k] = rp != null ? SoftenRock(PartMesh(rp, EvoParts.Own, rn[k]), k) : null;
                rockFar[k] = rf != null ? SoftenRock(PartMesh(rf, EvoParts.Own, rn[k] + "_Far"), k) : rockMesh[k];
                rockNearM[k] = new List<Matrix4x4>(); rockFarM[k] = new List<Matrix4x4>();
            }
            PlaceRocks();

            floor = BuildFloor();
            water = BuildWater();
            nChunk = Mathf.CeilToInt(sim.cfg.width / ChunkM);
            chunkMesh = new Mesh[nChunk * nChunk];
            chunkDirty = new bool[nChunk * nChunk];
            foreach (var s in sim.world.seeps)
                crustM.Add(Matrix4x4.TRS(new Vector3(s.x, s.y, s.z) * S, Quaternion.Euler(0, (s.x * 97f) % 360f, 0), Vector3.one * 1.6f));
            corals = new PondCorals(sim, CoralSpots());
        }

        /// <summary>Where the corals grow: a few on each boulder's upward faces (its mesh's own vertices, so they sit on
        /// the rock as drawn) and patches on the open sand; all under the water, none crowding another.</summary>
        List<PondCorals.Spot> CoralSpots()
        {
            var cfg = sim.cfg;
            var rng = new System.Random(cfg.seed * 31 + 5);
            var spots = new List<PondCorals.Spot>();
            // under the water at all but the lowest tides (else they stand out of it, ghosts through the surface)
            float maxY = (cfg.TideOn ? cfg.depth * (cfg.tideLow + 0.3f * (1 - cfg.tideLow)) : cfg.depth * 0.8f) * S, minGap = 1.1f;
            bool Free(Vector3 p) { foreach (var o in spots) if ((o.p - p).sqrMagnitude < minGap * minGap) return false; return true; }
            for (int i = 0; i < rockMat.Length; i++)
            {
                var m = rockMesh[rockKind[i]];
                if (m == null) continue;
                var vs = m.vertices; var ns = m.normals;
                if (vs.Length == 0 || ns.Length != vs.Length) continue;
                var M = rockMat[i]; var Mn = M.inverse.transpose;
                var r = sim.world.rocks[i];
                int want = Mathf.Clamp(Mathf.RoundToInt(1 + r.r * S * 0.7f), 1, 8), got = 0;
                for (int a = 0; a < 60 && got < want; a++)
                {
                    int vi = rng.Next(vs.Length);
                    var p = M.MultiplyPoint3x4(vs[vi]); var n = Mn.MultiplyVector(ns[vi]).normalized;
                    if (n.y < 0.3f || p.y > maxY || p.x < 0 || p.z < 0 || p.x > cfg.width * S || p.z > cfg.width * S || !Free(p)) continue;
                    spots.Add(new PondCorals.Spot { p = p, n = n, rock = true }); got++;
                }
            }
            int patches = Mathf.RoundToInt(cfg.width * cfg.width * 0.5f), cap = 150;
            for (int q = 0; q < patches; q++)
            {
                float cx = (float)rng.NextDouble() * cfg.width, cz = (float)rng.NextDouble() * cfg.width;
                int n = rng.Next(3, 7);
                for (int k = 0; k < n; k++)
                {
                    float x = cx + ((float)rng.NextDouble() - 0.5f) * 0.5f, z = cz + ((float)rng.NextDouble() - 0.5f) * 0.5f;
                    if (x < 0.1f || z < 0.1f || x > cfg.width - 0.1f || z > cfg.width - 0.1f) continue;
                    float y = DrawnFloor(x, z, out float rk) * S;
                    var p = new Vector3(x * S, y, z * S);
                    if (rk > 0.2f || y > maxY || !Free(p) || spots.Count >= cap) continue;
                    spots.Add(new PondCorals.Spot { p = p, n = Vector3.up, rock = false });
                }
            }
            return spots;
        }

        static Mesh PartMesh(Prim p, Color col, string name)
        {
            var mb = new EvoWorld.MeshBuilder();
            mb.Add(p, Matrix4x4.identity, col, new System.Random(1), 0f);
            var m = mb.ToMesh(name);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The boulders' paint, made less blocky: the coralline band (flat pink faces that read as maroon shards
        /// under water) becomes a dappled rose crust over wet slate, and every colour is averaged where faces meet, so the
        /// bands blend into each other instead of stepping facet by facet.</summary>
        static Mesh SoftenRock(Mesh m, int seed)
        {
            var vs = m.vertices; var cs = m.colors;
            if (cs == null || cs.Length != vs.Length) return m;
            var slate = EvoPalette.Get(35); var rose = EvoPalette.Get(57);
            for (int i = 0; i < cs.Length; i++)
            {
                var c = cs[i];
                if (c.r - c.g < 0.15f || c.r - c.b < 0.05f) continue;            // (the pink band: red well over green)
                var p = vs[i] * 3.1f + new Vector3(seed * 7.3f, 0, seed * 3.1f);
                float d = Mathf.PerlinNoise(p.x + p.y * 0.7f, p.z - p.y * 0.4f);
                var nc = Color.Lerp(Color.Lerp(slate, EvoPalette.Get(7), 0.35f), rose, Mathf.SmoothStep(0.3f, 0.8f, d) * 0.55f);
                nc.a = c.a; cs[i] = nc;
            }
            // a film of green algae over the sunlit tops, patchy
            var ns = m.normals; var algae = Color.Lerp(EvoPalette.Get(37), EvoPalette.Get(30), 0.4f);
            if (ns != null && ns.Length == vs.Length)
                for (int i = 0; i < cs.Length; i++)
                {
                    if (ns[i].y < 0.45f) continue;
                    var p = vs[i] * 2.3f + new Vector3(seed * 5.1f, 0, seed * 1.7f);
                    float d = Mathf.PerlinNoise(p.x + 11f, p.z + p.y * 0.5f);
                    float k = Mathf.SmoothStep(0.4f, 0.75f, d) * Mathf.Clamp01((ns[i].y - 0.45f) * 3f) * 0.55f;
                    var a = cs[i].a; cs[i] = Color.Lerp(cs[i], algae, k); cs[i].a = a;
                }
            // weld by position: the average colour of every corner at a point
            var sum = new Dictionary<Vector3Int, (Color c, int n)>();
            Vector3Int Key(Vector3 v) => new Vector3Int(Mathf.RoundToInt(v.x * 2000f), Mathf.RoundToInt(v.y * 2000f), Mathf.RoundToInt(v.z * 2000f));
            for (int i = 0; i < vs.Length; i++)
            {
                var k = Key(vs[i]);
                sum[k] = sum.TryGetValue(k, out var e) ? (e.c + cs[i], e.n + 1) : (cs[i], 1);
            }
            for (int i = 0; i < vs.Length; i++) { var e = sum[Key(vs[i])]; var a = cs[i].a; cs[i] = e.c / e.n; cs[i].a = a; }
            m.colors = cs;
            return m;
        }

        /// <summary>Which way a leaf part reaches from its stalk end (it was authored along +x; read it off the mesh).</summary>
        static Vector3 Reach(Prim p)
        {
            Vector3 s = Vector3.zero;
            foreach (var v in p.v) s += v;
            s.y = 0;
            return s.sqrMagnitude > 1e-8f ? s.normalized : Vector3.right;
        }

        static Mesh FallbackLeaf()
        {
            var m = new Mesh { name = "Pond Leaf (fallback)" };
            m.vertices = new[] { new Vector3(0, 0, 0), new Vector3(0.5f, 0, 0.15f), new Vector3(1, 0, 0), new Vector3(0.5f, 0, -0.15f) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
            var gc = Color.green; gc.a = 0f; m.colors = new[] { gc, gc, gc, gc };
            m.RecalculateNormals();
            return m;
        }

        // ------------------------------------------------------------------ floor and water

        /// <summary>Each sim rock as a boulder model: its footprint (2r) and height, turned, sat on the sand.</summary>
        void PlaceRocks()
        {
            var rocks = sim.world.rocks;
            rockMat = new Matrix4x4[rocks.Length]; rockKind = new int[rocks.Length];
            for (int i = 0; i < rocks.Length; i++)
            {
                var r = rocks[i]; var m = rockMesh[r.kind];
                rockKind[i] = r.kind;
                if (m == null) continue;
                var b = m.bounds;
                // a touch bigger than the sim's dome (the floor under it is drawn lower), so the dome never shows through
                var scale = new Vector3(2.2f * r.r * S / Mathf.Max(b.size.x, 1e-3f), 1.1f * r.h * S / Mathf.Max(b.size.y, 1e-3f),
                                        2.2f * r.r * S / Mathf.Max(b.size.z, 1e-3f));
                float baseY = sim.world.SandY(r.x, r.z) - 0.15f * r.h;              // set into the sand
                rockMat[i] = Matrix4x4.TRS(new Vector3(r.x * S, baseY * S, r.z * S), Quaternion.Euler(0, r.yaw, 0), Vector3.one)
                             * Matrix4x4.Scale(scale) * Matrix4x4.Translate(new Vector3(-b.center.x, -b.min.y, -b.center.z));
            }
        }

        /// <summary>The floor as drawn: the sand, the rocks' domes a little lower than the sim's (the boulder models
        /// cover them), and past the edge a rocky shore at about the waterline.</summary>
        float DrawnFloor(float x, float z, out float rockK)
        {
            var cfg = sim.cfg; var world = sim.world;
            float h = world.SandY(Mathf.Clamp(x, 0, cfg.width), Mathf.Clamp(z, 0, cfg.width));
            float d = Mathf.Max(Mathf.Max(-x, x - cfg.width), Mathf.Max(-z, z - cfg.width));     // > 0 past the edge
            rockK = 0;
            if (cfg.bankWidth > 0 && x > cfg.width && z > 0.4f && z < cfg.width - 0.4f)
            {
                // past the bank's crest: open sand falling away to the sea (below low water a little way out)
                float fall = x - cfg.width;
                h = Mathf.Lerp(h, -0.4f * cfg.depth, Mathf.SmoothStep(0, 1, fall / 0.8f));
                float side = Mathf.Min(z, cfg.width - z);
                rockK = Mathf.Clamp01(1 - (side - 0.4f) / 0.3f) * 0.8f;     // the rim's shoulders either side
            }
            else if (d > 0)
            {
                float shore = cfg.depth * (0.9f + 0.35f * Mathf.PerlinNoise(x * 1.3f + 7, z * 1.3f + 3)) + 0.05f * Mathf.PerlinNoise(x * 6f, z * 6f);
                h = Mathf.Lerp(h, shore, Mathf.SmoothStep(0, 1, d / 0.3f));
                rockK = Mathf.Clamp01(d / 0.15f);
            }
            else
            {
                float e = Mathf.Min(Mathf.Min(x, cfg.bankWidth > 0 ? 99f : cfg.width - x), Mathf.Min(z, cfg.width - z));   // the bank side is sand, not rim
                rockK = Mathf.Clamp01(1 - e / 0.3f) * 0.6f;
            }
            foreach (var r in world.rocks)
            {
                float dome = PondWorld.RockDome(r, x, z) * 0.4f;     // kept under the drawn boulder's skirt
                if (dome > h) { h = dome; rockK = 1; }
                else if (dome > 0) rockK = Mathf.Max(rockK, 0.7f);
            }
            return h;
        }

        Mesh BuildFloor()
        {
            var cfg = sim.cfg; var world = sim.world;
            float margin = 1.0f, step = 0.05f;
            int n = Mathf.CeilToInt((cfg.width + 2 * margin) / step) + 1;
            while (n * n > 65000) { step *= 1.25f; n = Mathf.CeilToInt((cfg.width + 2 * margin) / step) + 1; }
            var v = new Vector3[n * n]; var c = new Color32[n * n]; var g = new Vector4[n * n];
            var sand = EvoPalette.Get(63); var wetSand = EvoPalette.Get(62); var chalk = EvoPalette.Get(8);
            Color rock = EvoPalette.Get(7), wetRock = EvoPalette.Get(35);       // the boulders' blue-grey, wet slate low down
            var coralline = EvoPalette.Get(56);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = -margin + i * step, z = -margin + j * step;
                    float h = DrawnFloor(x, z, out float rockK);
                    // chalk round the seeps, damp darker sand in the hollows, pink crust on rock under water
                    float seep = 0;
                    foreach (var sp in world.seeps) { float dx = x - sp.x, dz = z - sp.z; seep = Mathf.Max(seep, Mathf.Exp(-(dx * dx + dz * dz) / (0.09f))); }
                    float hollow = Mathf.Clamp01(0.5f - (h - 0.5f * cfg.floorBump) / cfg.floorBump);
                    var col = Color.Lerp(sand, wetSand, 0.35f * hollow + 0.1f * Mathf.PerlinNoise(x * 1.7f + 3, z * 1.7f));
                    col = Color.Lerp(col, chalk, 0.75f * seep);
                    var rk = Color.Lerp(wetRock, rock, Mathf.Clamp01((h - cfg.depth * 0.7f) / (cfg.depth * 0.5f)));
                    if (h < cfg.depth * 0.7f && rockK < 0.99f) rk = Color.Lerp(rk, coralline, 0.25f * Mathf.PerlinNoise(x * 4f, z * 4f));   // not on the domes: their facets read as pink shards
                    col = Color.Lerp(col, rk, rockK);
                    col.a = 0f;                                  // vertex alpha is glow (EvoVertexLit): none
                    v[j * n + i] = new Vector3(x, h, z) * S;
                    c[j * n + i] = col;
                    bool under = h < cfg.depth;
                    g[j * n + i] = new Vector4(1 - rockK, rockK, under ? 1 : 0, 0);
                }
            var t = new int[(n - 1) * (n - 1) * 6]; int k = 0;
            for (int j = 0; j < n - 1; j++)
                for (int i = 0; i < n - 1; i++)
                {
                    int a = j * n + i, b = a + 1, d = a + n, e = d + 1;
                    t[k++] = a; t[k++] = d; t[k++] = b; t[k++] = b; t[k++] = d; t[k++] = e;
                }
            var m = new Mesh { name = "Pond Floor", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.colors32 = c; m.triangles = t;
            m.RecalculateNormals();
            var nrm = m.normals; var face = new Vector4[v.Length];
            for (int i = 0; i < v.Length; i++) face[i] = new Vector4(nrm[i].x, nrm[i].y, nrm[i].z, 0);
            m.SetUVs(0, g); m.SetUVs(1, face);
            m.RecalculateBounds();
            return m;
        }

        Mesh BuildWater()
        {
            var cfg = sim.cfg;
            float margin = 0.8f; int n = 81;
            float span = cfg.width + 2 * margin, step = span / (n - 1);
            var v = new Vector3[n * n]; var nr = new Vector3[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) { v[j * n + i] = new Vector3(-margin + i * step, cfg.depth, -margin + j * step) * S; nr[j * n + i] = Vector3.up; }
            var t = new int[(n - 1) * (n - 1) * 6]; int k = 0;
            for (int j = 0; j < n - 1; j++)
                for (int i = 0; i < n - 1; i++)
                {
                    int a = j * n + i, b = a + 1, d = a + n, e = d + 1;
                    t[k++] = a; t[k++] = d; t[k++] = b; t[k++] = b; t[k++] = d; t[k++] = e;
                }
            var m = new Mesh { name = "Pond Water", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.normals = nr; m.triangles = t;
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ stems

        int ChunkOf(V3 p) => Mathf.Clamp((int)(p.z / ChunkM), 0, nChunk - 1) * nChunk + Mathf.Clamp((int)(p.x / ChunkM), 0, nChunk - 1);

        static readonly Color[] StemCol = { EvoPalette.Get(25), EvoPalette.Get(36), EvoPalette.Get(37), EvoPalette.Get(35) };

        void UpdateStems(int maxRebuilds)
        {
            // which chunks gained or lost a plant
            var alive = new HashSet<int>();
            foreach (var p in sim.plants)
            {
                alive.Add(p.id);
                if (knownPlants.Add(p.id)) chunkDirty[ChunkOf(p.root)] = true;
            }
            if (alive.Count != knownPlants.Count)
            {
                var gone = new List<int>();
                foreach (int id in knownPlants) if (!alive.Contains(id)) gone.Add(id);
                foreach (int id in gone) knownPlants.Remove(id);
                if (gone.Count > 0) for (int i = 0; i < chunkDirty.Length; i++) chunkDirty[i] |= chunkMesh[i] != null && ChunkHasDead(i);
            }
            int built = 0;
            for (int i = 0; i < chunkDirty.Length && built < maxRebuilds; i++)
            {
                if (!chunkDirty[i]) continue;
                chunkDirty[i] = false; built++;
                BuildChunk(i);
            }
        }

        /// <summary>The stem chunk meshes (null where a chunk has no plant): the perf tool reads their size.</summary>
        public IReadOnlyList<Mesh> StemMeshes => chunkMesh;

        /// <summary>Rebuild every stem chunk now (the perf tool times it).</summary>
        public void RebuildAllStems() { for (int i = 0; i < chunkMesh.Length; i++) BuildChunk(i); }

        static void Kill(Object o) { if (o == null) return; if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }

        readonly Dictionary<int, List<int>> chunkPlants = new Dictionary<int, List<int>>();
        bool ChunkHasDead(int chunk) => chunkPlants.TryGetValue(chunk, out var l) && l.Exists(id => !knownPlants.Contains(id));

        void BuildChunk(int chunk)
        {
            var sb = new StemBuilder();
            var ids = new List<int>();
            foreach (var p in sim.plants)
            {
                if (ChunkOf(p.root) != chunk) continue;
                ids.Add(p.id);
                sb.Plant(p, StemCol[p.kind], Phase(p), p.height * S, DrawnFloor(p.root.x, p.root.z, out _) * S);
            }
            chunkPlants[chunk] = ids;
            Kill(chunkMesh[chunk]);
            chunkMesh[chunk] = sb.v.Count > 0 ? sb.ToMesh("Pond Stems " + chunk) : null;
        }

        public static float Phase(Plant p) => PondLSystems.Phase(p);

        /// <summary>A stem's plant height and root height in one uv: floor(rootY x 256) x 16 + H (render units, H &lt; 16),
        /// unpacked by EvoVertexLit's EvoPondSway for the tide's fold.</summary>
        static float PackRootH(float rootY, float H) => Mathf.Floor(Mathf.Max(0, rootY) * 256f) * 16f + Mathf.Clamp(H, 0.01f, 15.99f);
        static readonly int PondWaterId = Shader.PropertyToID("_EvoPondWater");

        /// <summary>Where the current carries a point h (render units) up a plant H tall: PondLSystems.Sway (the sim's,
        /// so leaves are bitten where they are drawn), mirrored by EvoVertexLit's EvoPondSway.</summary>
        public static Vector3 Sway(float h, float ph, float H, Vector4 current)
        {
            var o = PondLSystems.Sway(h, ph, H, current.w);
            return new Vector3(o.x, o.y, o.z);
        }

        /// <summary>Stems as smooth tubes: each branch (a chain of the turtle's segments) one continuous tube through a
        /// spline of its joints, tapering, with no seams or kinks between segments. uv0 carries what the shader's
        /// current needs (height up the plant, its phase, its height); uv1 the bark surface and the grain.</summary>
        sealed class StemBuilder
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<Vector4> uv0 = new List<Vector4>(), uv1 = new List<Vector4>();
            public readonly List<int> t = new List<int>();
            const int Sub = 3;
            readonly List<Vector3> pts = new List<Vector3>(); readonly List<float> rad = new List<float>();
            readonly List<Vector3> sp = new List<Vector3>(); readonly List<float> sr = new List<float>();
            readonly Dictionary<int, List<int>> byChain = new Dictionary<int, List<int>>();
            readonly Dictionary<long, float> nodeR = new Dictionary<long, float>();
            readonly Dictionary<long, Vector3> nodePrev = new Dictionary<long, Vector3>();   // the point before each node on its parent
            readonly Dictionary<long, float> drawnR = new Dictionary<long, float>();     // the tube's radius as drawn at each node
            readonly HashSet<long> forks = new HashSet<long>();                          // nodes a branch leaves from
            Vector3? lead;
            readonly List<long> keys = new List<long>();                                   // a branch's spline lead-in: it curves out of its parent

            static long Key(V3 p) => ((long)Mathf.RoundToInt(p.x * 4000f) * 73856093) ^ ((long)Mathf.RoundToInt(p.y * 4000f) * 19349663) ^ ((long)Mathf.RoundToInt(p.z * 4000f) * 83492791);

            public void Plant(Plant p, Color col, float phase, float H, float floorY)
            {
                float rootY = p.root.y * S;
                // each chain (a branch, continuing through any side branches it carries) in drawing order
                byChain.Clear(); nodeR.Clear(); nodePrev.Clear(); drawnR.Clear(); forks.Clear();
                var order = new List<int>();
                for (int i = 0; i < p.stems.Count; i++)
                {
                    var st = p.stems[i];
                    if (!byChain.TryGetValue(st.chain, out var l)) { byChain[st.chain] = l = new List<int>(); order.Add(st.chain); if ((st.a - p.root).Len2 > 1e-8f) forks.Add(Key(st.a)); }
                    l.Add(i);
                    // how thick the stem is at each node: a branch leaving it starts that thick and narrows
                    long ka = Key(st.a), kb = Key(st.b);
                    nodeR[ka] = Mathf.Max(nodeR.TryGetValue(ka, out float ra) ? ra : 0f, st.r1);
                    nodeR[kb] = Mathf.Max(nodeR.TryGetValue(kb, out float rb) ? rb : 0f, st.r2);
                    if (!nodePrev.ContainsKey(kb)) nodePrev[kb] = V(st.a);
                }
                foreach (int ch in order)
                {
                    var l = byChain[ch];
                    int j = 0;
                    while (j < l.Count)
                    {
                        pts.Clear(); rad.Clear();
                        var st = p.stems[l[j]];
                        bool fromRoot = (st.a - p.root).Len2 < 1e-8f;
                        float r0 = st.r1;
                        if (!fromRoot && drawnR.TryGetValue(Key(st.a), out float pr) && pr > r0 * S) r0 = Mathf.Lerp(r0, pr / S, 0.85f);   // flare out of the parent, as drawn
                        if (fromRoot)                                // rooted in the sand: down through the drawn floor (lower than the sim's on rock)
                        { var a0 = V(st.a); a0.y = Mathf.Min(a0.y, floorY) - st.r1 * S * 3f; pts.Add(a0); rad.Add(st.r1 * S * 1.35f); }
                        lead = !fromRoot && nodePrev.TryGetValue(Key(st.a), out var lp) ? lp : (Vector3?)null;
                        pts.Add(V(st.a)); rad.Add(r0 * S * (fromRoot ? 1.2f : 1f));
                        keys.Clear(); keys.Add(Key(st.a));
                        while (j < l.Count && (V(p.stems[l[j]].a) - pts[pts.Count - 1]).sqrMagnitude < 1e-6f)
                        {
                            pts.Add(V(p.stems[l[j]].b)); rad.Add(p.stems[l[j]].r2 * S); keys.Add(Key(p.stems[l[j]].b)); j++;
                        }
                        if (pts.Count < 2) { j++; continue; }
                        // taper along the branch toward its tip (the first ring keeps the flare)
                        int first = fromRoot ? 2 : 1;
                        // to a slim tip where it ends in a leaf; only a little where it ends in a fork (its branches flare
                        // out of it, so it must stay as thick as they start)
                        float tipK = forks.Contains(keys[keys.Count - 1]) ? 0.85f : 0.45f;
                        for (int q = first; q < rad.Count; q++) rad[q] *= Mathf.Lerp(1f, tipK, (q - first + 1) / (float)(rad.Count - first));
                        for (int q = 0; q < keys.Count; q++) { int ri = q + (fromRoot ? 1 : 0); if (!drawnR.ContainsKey(keys[q])) drawnR[keys[q]] = rad[ri]; }
                        Tube(col, phase, H, rootY);
                    }
                }
            }

            static Vector3 V(V3 p) => new Vector3(p.x, p.y, p.z) * S;

            void Tube(Color col, float phase, float H, float rootY)
            {
                // Catmull-Rom through the joints
                sp.Clear(); sr.Clear();
                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Vector3 p0 = k == 0 && lead.HasValue ? Vector3.Lerp(pts[0], lead.Value, 0.6f) : pts[Mathf.Max(0, k - 1)], p1 = pts[k], p2 = pts[k + 1], p3 = pts[Mathf.Min(pts.Count - 1, k + 2)];
                    for (int q = 0; q < Sub; q++)
                    {
                        float u = q / (float)Sub;
                        sp.Add(0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u));
                        // radius eases between joints (smoothstep), so a flare blends instead of stepping
                        float e = u * u * (3 - 2 * u);
                        sr.Add(Mathf.Lerp(rad[k], rad[k + 1], e));
                    }
                }
                sp.Add(pts[pts.Count - 1]); sr.Add(rad[rad.Count - 1]);
                // thick stems get more sides (their outline is what reads as faceted); twigs stay light
                float rMax = 0; foreach (float r in sr) rMax = Mathf.Max(rMax, r);
                int sides = rMax > 0.075f ? 8 : rMax > 0.04f ? 7 : rMax > 0.022f ? 6 : 5;
                // rings along it, carried round the curve without twisting (parallel transport)
                Vector3 ax = (sp[1] - sp[0]).normalized;
                Vector3 side = Vector3.Cross(ax, Mathf.Abs(ax.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
                var cc = (Color32)new Color(col.r, col.g, col.b, 0f);                // (alpha is glow in EvoVertexLit)
                int b0 = v.Count, rings = 0;
                void Ring(Vector3 centre, Vector3 axis, Vector3 sd, float r, float shade, float nTilt)
                {
                    var up2 = Vector3.Cross(sd, axis);
                    float hk = Mathf.Clamp01((centre.y - rootY) / Mathf.Max(H, 0.01f));
                    var rampC = Color.Lerp(Color.Lerp(col, new Color(0.36f, 0.27f, 0.16f), 0.35f) * 0.85f, Color.Lerp(col, new Color(0.78f, 0.86f, 0.35f), 0.3f), hk);
                    var cs = new Color32((byte)(Mathf.Clamp01(rampC.r * shade) * 255), (byte)(Mathf.Clamp01(rampC.g * shade) * 255), (byte)(Mathf.Clamp01(rampC.b * shade) * 255), 0);
                    var uvA = new Vector4(Mathf.Max(0, centre.y - rootY), phase, 0f, PackRootH(rootY, H));
                    var uvB = new Vector4(0f, axis.x, axis.y, axis.z);          // no surface detail: algae stalks are smooth (the land's bark
                    //  cracks and moss stretched into zebra stripes over the flares)
                    for (int s = 0; s < sides; s++)
                    {
                        float ang = s * Mathf.PI * 2f / sides;
                        var nn = sd * Mathf.Cos(ang) + up2 * Mathf.Sin(ang);
                        v.Add(centre + nn * r);
                        n.Add((nn * Mathf.Cos(nTilt) + axis * Mathf.Sin(nTilt)).normalized);
                        c.Add(cs); uv0.Add(uvA); uv1.Add(uvB);
                    }
                    rings++;
                }
                for (int k = 0; k < sp.Count; k++)
                {
                    var nax = (k < sp.Count - 1 ? sp[k + 1] - sp[k] : sp[k] - sp[k - 1]).normalized;
                    if (k > 0) { side = Quaternion.FromToRotation(ax, nax) * side; side = (side - nax * Vector3.Dot(side, nax)).normalized; }
                    ax = nax;
                    Ring(sp[k], ax, side, Mathf.Max(0.006f, sr[k]), 0.82f + 0.18f * Mathf.Clamp01((sp[k].y - rootY) / Mathf.Max(H, 0.01f)), 0f);   // darker toward the plant's base (by height: continuous across forks)
                }
                // a rounded tip: two shrinking rings and a point, so no branch ends open (and a fork reads as a knuckle)
                float rt = Mathf.Max(0.006f, sr[sr.Count - 1]);
                var end = sp[sp.Count - 1];
                float shTip = 0.82f + 0.18f * Mathf.Clamp01((end.y - rootY) / Mathf.Max(H, 0.01f));
                Ring(end + ax * (rt * 0.3f), ax, side, rt * 0.8f, shTip, 0.6f);         // a small bud, not a full dome: the
                Ring(end + ax * (rt * 0.5f), ax, side, rt * 0.45f, shTip, 1.1f);        //  leaf at the node is the visual end
                for (int k = 0; k < rings - 1; k++)
                    for (int s = 0; s < sides; s++)
                    {
                        int i0 = b0 + k * sides + s, i1 = b0 + k * sides + (s + 1) % sides, j0 = i0 + sides, j1 = i1 + sides;
                        t.Add(i0); t.Add(j0); t.Add(i1); t.Add(i1); t.Add(j0); t.Add(j1);
                    }
                int apex = v.Count, last = b0 + (rings - 1) * sides;
                v.Add(end + ax * (rt * 0.6f)); n.Add(ax); c.Add(c[last]); uv0.Add(uv0[last]); uv1.Add(uv1[last]);
                for (int s = 0; s < sides; s++) { t.Add(last + s); t.Add(apex); t.Add(last + (s + 1) % sides); }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetTriangles(t, 0);
                m.RecalculateBounds();
                var b = m.bounds; b.Expand(4f); m.bounds = b;                      // (the current moves the tips)
                return m;
            }
        }

        // ------------------------------------------------------------------ leaves, eggs, carcasses

        static readonly float[] KindHue = { 0.13f, 0.30f, 0.27f, 0.40f };     // kelp olive-brown, fern and lettuce greens, whorl teal-green

        /// <summary>A leaf's colour from what it holds: carotene (retinol) turns it orange, chalk (calcium, from the sediment
        /// at its root) pink like coralline algae; a part-eaten leaf is paler.</summary>
        public Color LeafColour(Leaf l)
        {
            float car = Mathf.Clamp01(l.ret / sim.cfg.leafRetinol);
            float ca = Mathf.Clamp01((sim.world.sedCa[l.plant.sed] - sim.cfg.sedimentCa) / 0.8f);
            var c = Color.HSVToRGB(KindHue[l.plant.kind], 0.6f, 0.55f + 0.25f * l.full);
            c = Color.Lerp(c, EvoPalette.Get(21), 0.5f * car * car);     // carotene: orange
            c = Color.Lerp(c, EvoPalette.Get(57), 0.45f * ca);           // chalk: coralline pink
            return c;
        }

        Vector4 Recol(Color want)
        {
            Color.RGBToHSV(want, out float h, out float s, out float v);
            float dh = h - leafH0;
            return new Vector4(dh, s / Mathf.Max(0.05f, leafS0), v / Mathf.Max(0.05f, leafV0), 1f);
        }

        static readonly int PondCausId = Shader.PropertyToID("_EvoPondCaus");
        [Tooltip("How bright the rippling light (caustics) is on everything under the water (0 = off)")]
        public float caustics = 0.9f;
        static readonly int PondSwayId = Shader.PropertyToID("_EvoPondSway"), PondCurrentId = Shader.PropertyToID("_EvoPondCurrent");
        [Tooltip("How strongly the current sways the plants (0 = still)")]
        public float sway = 1f;
        public Vector4 Current(float t) { var c = PondLSystems.Current(t); return new Vector4(c.x, c.y, c.z, c.t); }   // a slow drift, veering (t: sim seconds)

        public void Draw(Camera cam, float t, float frac)
        {
            UpdateStems(3);
            mpbUsed = 0;
            var current = Current(t);
            Shader.SetGlobalFloat(PondSwayId, sway);
            Shader.SetGlobalVector(PondCurrentId, current);
            float waterR = sim.cfg.TideOn ? sim.world.water * S : 1e6f;
            Shader.SetGlobalFloat(PondWaterId, waterR);
            Shader.SetGlobalVector(PondCausId, new Vector4(caustics * Mathf.Clamp01(sim.sun * 2f), sim.world.water * S, t, 0));
            var rp = new RenderParams(groundMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, worldBounds = floor.bounds };
            if (drawFloor && !PondStats.Hidden(PondStats.Layer.Floor)) { Graphics.RenderMesh(rp, floor, 0, Matrix4x4.identity); PondStats.Add(PondStats.Layer.Floor, floor, 1); }
            // the tide: the surface mesh is built at high water and slid down to where the water is now
            var tideM = Matrix4x4.Translate(new Vector3(0, (sim.world.water - sim.cfg.depth) * S, 0));
            var wb = water.bounds; wb.center += new Vector3(0, (sim.world.water - sim.cfg.depth) * S, 0);
            var rw = new RenderParams(waterMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.Off, worldBounds = wb };
            if (!PondStats.Hidden(PondStats.Layer.Water)) Graphics.RenderMesh(rw, water, 0, tideM); PondStats.Add(PondStats.Layer.Water, water, 1);
            if (sim.cfg.bankWidth > 0 && !PondStats.Hidden(PondStats.Layer.Water))
            {   // the open sea past the bank's crest (the way out): the pool's surface stretched out beyond the +x edge,
                // rising and falling with the same tide; nothing under it, so it reads deep
                // the mesh spans -0.8 .. width + 0.8 m (BuildWater): scaled k times about the origin, then moved so it starts
                // where the pool's own surface ends and is centred along z
                const float k = 8f, margin = 0.8f;
                float x0 = (sim.cfg.width + margin) * S, x1 = -margin * S * k;
                float zc = 0.5f * sim.cfg.width * S, zMid = 0.5f * sim.cfg.width * S * k;
                var seaM = tideM * Matrix4x4.TRS(new Vector3(x0 - x1, 0f, zc - zMid), Quaternion.identity, new Vector3(k, 1f, k));
                var seaB = new Bounds(new Vector3(x0 + 0.5f * (sim.cfg.width + 2 * margin) * S * k, wb.center.y, zc), new Vector3((sim.cfg.width + 2 * margin) * S * k, 10f, (sim.cfg.width + 2 * margin) * S * k));
                Graphics.RenderMesh(new RenderParams(waterMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.Off, worldBounds = seaB }, water, 0, seaM);
            }
            if (underMat != null && !PondStats.Hidden(PondStats.Layer.Water))
                Graphics.RenderMesh(new RenderParams(underMat) { shadowCastingMode = ShadowCastingMode.Off, worldBounds = wb }, water, 0, tideM);
            var rs = new RenderParams(stemMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On };
            for (int i = 0; i < chunkMesh.Length; i++)
                if (chunkMesh[i] != null && !PondStats.Hidden(PondStats.Layer.Stems)) { rs.worldBounds = chunkMesh[i].bounds; Graphics.RenderMesh(rs, chunkMesh[i], 0, Matrix4x4.identity); PondStats.Add(PondStats.Layer.Stems, chunkMesh[i], 1); }
            if (corals != null && drawCorals && !PondStats.Hidden(PondStats.Layer.Crusts))
            {
                GeometryUtility.CalculateFrustumPlanes(cam, frustum);
                corals.Draw(stemMat, frustum, cam.transform.position, coralDist);
            }
            if (crust != null)
            {
                var rc = new RenderParams(partMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
                if (crustC.Count != crustM.Count) { crustC.Clear(); foreach (var _ in crustM) crustC.Add(Vector4.zero); }
                DrawInstanced(PondStats.Layer.Crusts, rc, crust, crustM, crustC);
            }

            // the boulders: near ones in detail
            var camPos = cam.transform.position;
            for (int k = 0; k < 3; k++) { rockNearM[k].Clear(); rockFarM[k].Clear(); }
            for (int i = 0; i < rockMat.Length; i++)
            {
                if (rockMesh[rockKind[i]] == null) continue;
                var pos = (Vector3)rockMat[i].GetColumn(3);
                ((pos - camPos).sqrMagnitude < rockNearDist * rockNearDist ? rockNearM : rockFarM)[rockKind[i]].Add(rockMat[i]);
            }
            var rr = new RenderParams(partMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            for (int k = 0; k < 3; k++)
            {
                if (rockMesh[k] == null) continue;
                while (zeroC.Count < Mathf.Max(rockNearM[k].Count, rockFarM[k].Count)) zeroC.Add(Vector4.zero);
                DrawInstanced(PondStats.Layer.Rocks, rr, rockMesh[k], rockNearM[k], zeroC);
                DrawInstanced(PondStats.Layer.Rocks, rr, rockFar[k], rockFarM[k], zeroC);
            }

            // leaves: each slot, scaled by how full it is, fluttering about where it's attached. Finely divided blades
            // near the camera, the coarse ones further off; plants out of view skipped whole
            for (int k = 0; k < leafM.Length; k++) { leafM[k].Clear(); leafC[k].Clear(); }
            GeometryUtility.CalculateFrustumPlanes(cam, frustum);
            float near2 = leafNearDist * leafNearDist;
            leafFrame++;
            foreach (var p in sim.plants)
            {
                float H = Mathf.Max(p.height * S, 0.01f), rootY = p.root.y * S;
                var rootP = new Vector3(p.root.x * S, rootY, p.root.z * S);
                if (!GeometryUtility.TestPlanesAABB(frustum, new Bounds(rootP + Vector3.up * (H * 0.5f), new Vector3(H * 1.6f, H * 1.3f, H * 1.6f)))) continue;
                float age = Mathf.Clamp01((sim.tick - p.born) / 1500f);            // a new plant grows in
                float ph0 = Phase(p);
                int lodOff = (rootP - camPos).sqrMagnitude < near2 ? 0 : PondLSystems.Kinds;
                foreach (var l in p.leaves)
                {
                    if (l.full < 0.04f) continue;
                    var pos = new Vector3(l.pos.x, l.pos.y, l.pos.z) * S;
                    var tide = sim.cfg.TideOn ? PondLSystems.Tide(pos.y - rootY, ph0, H, rootY, waterR) : default;
                    pos += Sway(pos.y - rootY, ph0, H, current) * sway + new Vector3(tide.x, tide.y, tide.z);   // carried with its stem, folded by the tide
                    var dir = new Vector3(l.dir.x, l.dir.y, l.dir.z);
                    var nrm = new Vector3(l.side.x, l.side.y, l.side.z);
                    // flutter in the current: a slow wave across the pool, more for the long kelp blades
                    float ph = t * 1.3f + pos.x * 0.35f + pos.z * 0.27f + l.size * 40f;
                    float flutter = (l.plant.kind == PondLSystems.Kelp ? 0.35f : 0.18f) * Mathf.Sin(ph);
                    dir = Quaternion.AngleAxis(flutter * Mathf.Rad2Deg, nrm) * dir;
                    if (Mathf.Abs(Vector3.Dot(dir, nrm)) > 0.98f) nrm = Vector3.up;
                    var q = Quaternion.LookRotation(dir, nrm) * leafAlign[l.shape];
                    float sc = l.size * S * (0.35f + 0.65f * l.full) * (0.3f + 0.7f * age);
                    int slot = l.shape + lodOff;
                    leafM[slot].Add(Matrix4x4.TRS(pos, q, Vector3.one * sc));
                    // its colour changes slowly (what it holds, how full it is): refreshed an eighth of the leaves a frame
                    if (l.viewStamp < 0 || ((leafFrame + l.index) & 7) == 0) { var rc = Recol(LeafColour(l)); l.viewH = rc.x; l.viewS = rc.y; l.viewV = rc.z; l.viewStamp = 1; }
                    leafC[slot].Add(new Vector4(l.viewH, l.viewS, l.viewV, 1f));
                }
            }
            var rl = new RenderParams(leafMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            for (int k = 0; k < leafM.Length; k++) DrawInstanced(PondStats.Layer.Leaves, rl, leafMesh[k], leafM[k], leafC[k]);

            // eggs: small clutches tinted by the parents' colour, sinking to the floor
            eggM.Clear(); eggC.Clear();
            foreach (var m in sim.meat)
            {
                if (m.plankton)
                {
                    // high-tide plankton: tiny pale-green specks, twinkling as they drift
                    float tw = 0.75f + 0.25f * Mathf.Sin(Time.time * 3f + m.id * 1.7f);
                    eggM.Add(Matrix4x4.TRS(new Vector3(m.pos.x, m.pos.y, m.pos.z) * S, Quaternion.Euler(m.id * 31f, m.id * 47f, 0), Vector3.one * 0.0055f * S * tw));
                    Color.RGBToHSV(EvoPalette.Get(23), out float ph0, out float ps0, out float pv0);
                    eggC.Add(new Vector4(0.33f - ph0, 0.55f / Mathf.Max(0.05f, ps0), 1.1f / Mathf.Max(0.05f, pv0), 1f));
                    continue;
                }
                if (!m.egg) continue;
                var pos = new Vector3(m.pos.x, m.pos.y, m.pos.z) * S;
                eggM.Add(Matrix4x4.TRS(pos, Quaternion.Euler(0, m.id * 47f, 0), Vector3.one * m.size * S * 2.2f));
                var col = Color.HSVToRGB(m.hue, 0.35f, 0.95f);
                Color.RGBToHSV(col, out float h, out float s, out float v);
                Color.RGBToHSV(EvoPalette.Get(23), out float h0, out float s0, out float v0);
                eggC.Add(new Vector4(h - h0, s / Mathf.Max(0.05f, s0), v / Mathf.Max(0.05f, v0), 1f));
            }
            var re = new RenderParams(partMat) { receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            DrawInstanced(PondStats.Layer.Eggs, re, egg, eggM, eggC);
        }

        readonly List<MaterialPropertyBlock> mpbs = new List<MaterialPropertyBlock>();   // reused each frame (no garbage)
        int mpbUsed;

        void DrawInstanced(PondStats.Layer layer, RenderParams r, Mesh mesh, List<Matrix4x4> ms, List<Vector4> cs)
        {
            if (PondStats.Hidden(layer)) return;
            for (int start = 0; start < ms.Count; start += 1023)
            {
                int n = Mathf.Min(1023, ms.Count - start);
                for (int i = 0; i < n; i++) { matBuf[i] = ms[start + i]; recolBuf[i] = cs[start + i]; }
                if (mpbUsed == mpbs.Count) mpbs.Add(new MaterialPropertyBlock());
                var block = mpbs[mpbUsed++];
                block.SetVectorArray(RecolId, recolBuf);
                r.matProps = block;
                Graphics.RenderMeshInstanced(r, mesh, 0, matBuf, n);
                PondStats.Add(layer, mesh, n);
            }
        }

        public void Dispose()
        {
            Shader.SetGlobalFloat(PondSwayId, 0f);            // (the land's plants never sway this way)
            Shader.SetGlobalVector(PondCausId, Vector4.zero);
            Object.Destroy(floor); Object.Destroy(water); Kill(underMat);
            foreach (var m in chunkMesh) if (m != null) Object.Destroy(m);
            corals?.Dispose();
        }
    }
}
