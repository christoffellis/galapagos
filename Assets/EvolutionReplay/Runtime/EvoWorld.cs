using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Terrain, lake, island and plants. Height is for looks only: the sim itself is flat.
    /// The world wraps, so terrain noise is periodic and a 3x3 grid of tiles follows the camera.</summary>
    public sealed partial class EvoWorld
    {
        readonly ReplayData data;
        readonly float W;
        public const float WaterLevel = 0f;
        public GameObject root;
        readonly float[] lattice;
        const int LatticeN = 64;              // periodic noise lattice cells across the world

        public EvoWorld(ReplayData data, int seed)
        {
            this.data = data;
            W = data.worldSize;
            var rng = new System.Random(seed);
            lattice = new float[LatticeN * LatticeN];
            for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)rng.NextDouble();
        }

        // ------------------------------------------------------------ height
        float Lattice(int x, int y) => lattice[((x % LatticeN + LatticeN) % LatticeN) * LatticeN + ((y % LatticeN + LatticeN) % LatticeN)];

        /// <summary>Periodic value noise; cellsAcross must divide LatticeN so the world tiles.</summary>
        float Noise(float x, float y, int cellsAcross)
        {
            float fx = x / W * cellsAcross, fy = y / W * cellsAcross;
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
            float tx = fx - ix, ty = fy - iy;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            int step = LatticeN / cellsAcross;
            int ax = ((ix % cellsAcross) + cellsAcross) % cellsAcross * step, ay = ((iy % cellsAcross) + cellsAcross) % cellsAcross * step;
            int bx = (ax + step) % LatticeN, by = (ay + step) % LatticeN;
            float a = Lattice(ax, ay), b = Lattice(bx, ay), c = Lattice(ax, by), d = Lattice(bx, by);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        float LandNoise(float x, float y) =>
            Noise(x, y, 8) * 1.0f + Noise(x, y, 16) * 0.5f + Noise(x, y, 32) * 0.25f + Noise(x, y, 64) * 0.12f;

        /// <summary>Signed distance to the shore (positive = in water) in the water map the world is built from.</summary>
        public float LakeDepth(float x, float y) => data.WaterSd(builtSd, x, y);
        float LakeDepth(float[] sd, float x, float y) => data.WaterSd(sd, x, y);

        // ------------------------------------------------------------ low-poly grid
        // The ground is a coarse grid of flat triangles. Height() returns the height of those facets,
        // so animals, plants and the camera sit exactly on what is drawn.
        public const float TargetFacet = 3.2f;   // world units per grid cell
        int gn;                                  // cells across (the world wraps, so corner gn == corner 0)
        float gstep;
        float[] grid;
        float[] builtSd;                         // the water map the current terrain was built from
        public int builtFrame = -1;              // which water epoch that is
        int builtVersion;                        // and which version of it (ReplayData.waterVersion: the land was reshaped)

        float[] BuildGrid(float[] sd)
        {
            var g = new float[gn * gn];
            var rng = new System.Random(1234);   // same lift per corner every rebuild: only the banks change
            for (int i = 0; i < gn; i++)
                for (int j = 0; j < gn; j++)
                {
                    float x = i * gstep, y = j * gstep, h = SmoothHeight(sd, x, y);
                    // a little random lift per corner gives the facets their chiselled look (less in the flat shallows)
                    float jit = ((float)rng.NextDouble() - 0.5f) * (h > 0.6f ? 0.55f : h > 0f ? 0.12f : 0.04f);
                    g[i * gn + j] = h + jit;
                }
            return g;
        }

        float G(float[] g, int i, int j) => g[((i % gn + gn) % gn) * gn + ((j % gn + gn) % gn)];

        /// <summary>Ground height at sim position (x, y): the flat-shaded facets as drawn.</summary>
        public float Height(float x, float y)
        {
            var g = grid;
            float fx = x / gstep, fy = y / gstep;
            int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fy);
            float u = fx - i, v = fy - j;
            float a = G(g, i, j), b = G(g, i + 1, j), c = G(g, i, j + 1), d = G(g, i + 1, j + 1);
            // same diagonal as the mesh: triangles (a, b, c) and (b, d, c)
            return u + v <= 1 ? a + u * (b - a) + v * (c - a) : d + (1 - u) * (c - d) + (1 - v) * (b - d);
        }

        /// <summary>The smooth underlying landform (lake basin, shore, hills).</summary>
        public float SmoothHeight(float x, float y) => SmoothHeight(builtSd, x, y);

        float SmoothHeight(float[] sd, float x, float y)
        {
            float d = LakeDepth(sd, x, y);
            float n = LandNoise(x, y);
            if (d > 0)   // lake or stream bed: always at least a little below the waterline, deeper further from shore
                return Mathf.Lerp(-0.05f, -2.8f + n * 0.6f, Mathf.SmoothStep(0, 1, d / 9f)) - 0.45f * Mathf.SmoothStep(0, 1, d / 1.2f);
            float land = 0.35f + Mathf.Pow(n / 1.87f, 1.6f) * 6.5f;
            return Mathf.Lerp(0.3f, land, Mathf.SmoothStep(0, 1, -d / 14f));   // flat sandy shore, rising inland
        }

        /// <summary>Where an animal stands: on the ground, or floating at the surface in water.</summary>
        public float StandHeight(float x, float y)
        {
            float h = Height(x, y);
            return h < WaterLevel + 0.05f ? WaterLevel - 0.45f : h;
        }

        // ------------------------------------------------------------ build
        Mesh terrainMesh, waterMesh;
        public EvoPlants plants;
        public EvoGroundCover cover;
        public EvoNests nests;                  // nests and eggs (planet runs with nests.bin)
        public EvoFire fire;                    // wildfires, lava and volcanoes (planet runs with fire.bin, or live)
        public EvoParts parts;                  // authored parts (Resources/EvoModels) the plants and ground cover are built from

        /// <summary>The slow part of Build, safe on a worker thread (no Unity objects): the ground, water and river
        /// arrays and the shore's pixels for the water as it is at this tick. Hand the result to Build.</summary>
        public WaterBuild Prepare(float tick)
        {
            gn = Mathf.Max(8, Mathf.RoundToInt(W / TargetFacet));
            gstep = W / gn;
            return MakeWaterBuild(data.WaterFrameAt(tick), data.waterVersion);
        }

        WaterBuild MakeWaterBuild(int frame, int version)
        {
            var b = new WaterBuild { frame = frame, version = version, sd = data.WaterFrame(frame) };
            if (Planet)
            {
                b.surf = data.WaterSurfFrame(frame);
                b.still = data.StillFrame(frame);
                b.rivers = MakeRiverIndex(frame);
                b.shore = ShorePixels(b.still ?? b.sd, b.rivers);
                b.grid = BuildGridP(b.sd, b.surf, b.still, b.rivers);
                b.terrain = TerrainArraysP(b.grid, b.still, b.rivers);
                PackTerrain(b.terrain, out b.tv0, out b.tv1);
                b.smooth = SmoothPixelsP(b.terrain);
                if (LevelOn) { if (liveWater == null) b.level = LvFromFrames(b.still, b.surf, b.sd); }    // (live: the sim's own, TakeLiveWater)
                else b.water = WaterArraysP(b.sd, b.surf, b.still, b.rivers, b.grid);
                b.riverArrays = b.rivers != null ? RiverArraysP(b.rivers, b.still, b.grid) : null;
            }
            else
            {
                b.grid = BuildGrid(b.sd);
                b.terrain = TerrainArrays(b.grid);
                b.water = WaterArrays(b.sd);
            }
            return b;
        }

        /// <summary>Make the world's meshes and objects (main thread). prepared: from Prepare (on a worker, so this is
        /// quick); null works it out here.</summary>
        public void Build(Material ground, Material plantMat, Material water, float tick = 0, Material river = null, WaterBuild prepared = null, Material grass = null)
        {
            var r = prepared ?? Prepare(tick);
            builtFrame = r.frame; builtSd = r.sd; builtSurf = r.surf; builtStill = r.still; builtRivers = r.rivers; grid = r.grid;
            builtVersion = r.version;
            data.waterSd = builtSd; data.waterFrame = builtFrame;
            if (Planet) UploadShore(r.shore);
            else Shader.SetGlobalVector(SmId, Vector4.zero);      // (the flat world: no spline ground)
            terrainMesh = new Mesh { name = "Evo Terrain (low poly)", indexFormat = IndexFormat.UInt32 };
            waterMesh = new Mesh { name = "Evo Water", indexFormat = IndexFormat.UInt32 };
            if (Planet) ApplyTerrainP(r); else r.terrain.Apply(terrainMesh, true);
            r.water?.Apply(waterMesh, false);
            if (LevelOn)
            {
                if (liveWater != null && liveWater.stand != null) LvInitLive(r.still);
                else LvApply(r.level, r.still);
            }
            else LvOff();
            if (builtRivers != null)
            {
                riverMesh = new Mesh { name = "Evo Rivers", indexFormat = IndexFormat.UInt32 };
                r.riverArrays.Apply(riverMesh, true);
                if (river == null)
                {
                    var rs = Shader.Find("Evolution/River");
                    river = rs != null ? new Material(rs) { name = "Evo River" } : water;
                }
            }
            root = new GameObject("Evo World");
            var decor = Planet ? BuildDecorMeshP(grass == null) : BuildDecorMesh();
            if (Planet)
            {
                // one planet at the origin (no tiling: it doesn't wrap, it's round)
                AddRenderer("Terrain", terrainMesh, ground, Vector3.zero, true);
                AddRenderer("Scenery", decor, plantMat, Vector3.zero, true);
                AddRenderer("Water", lvMesh != null && LevelOn ? lvMesh : waterMesh, water, Vector3.zero, false);
                if (riverMesh != null) AddRenderer("Rivers", riverMesh, river, Vector3.zero, false);
                foreach (var mr in root.GetComponentsInChildren<MeshFilter>()) mr.sharedMesh.bounds = new Bounds(Vector3.zero, Vector3.one * (BaseR * 2.2f));
            }
            else
            for (int ox = -1; ox <= 1; ox++)
                for (int oz = -1; oz <= 1; oz++)
                {
                    var off = new Vector3(ox * W, 0, oz * W);
                    AddRenderer("Terrain", terrainMesh, ground, off, true);
                    AddRenderer("Scenery", decor, plantMat, off, true);
                    AddRenderer("Water", waterMesh, water, off, false);
                }
            parts = EvoParts.Load();
            plants = new EvoPlants(data, this, plantMat) { parts = parts.Count > 0 ? parts : null };
            if (Planet) cover = new EvoGroundCover(data, this, plantMat, grass);     // grass, flowers and pebbles near the camera
            if (parts.Count > 0) cover?.UseParts(parts);
            if (Planet && parts.Get("Nest_Mound") != null) nests = new EvoNests(data, this, plantMat, parts);
            if (Planet && parts.Get("Fire_Smoke") != null) fire = new EvoFire(data, this, plantMat, parts);
        }

        // ------------------------------------------------------------ moving water
        public sealed class WaterBuild
        {
            public int frame, version;
            public float[] sd, surf, still, grid;
            public ushort[] shore;
            public RiverIndex rivers;
            public MeshArrays terrain, water, riverArrays;
            public TerrainV0[] tv0; public TerrainV1[] tv1;       // planet: the terrain packed for the mesh (EvoWorld.Pads)
            public LevelField level;                              // planet, level water, recorded runs: the water's level (EvoWorld.Level)
            public SmoothPixels smooth;                           // planet: the ground's spline textures (EvoWorld.Smooth)
        }
        System.Threading.Tasks.Task<WaterBuild> pending;
        /// <summary>A rebuild of the ground and water is being worked out (the swap follows when it's done).</summary>
        public bool WaterPending => pending != null || (data.waterVersion != builtVersion);

        /// <summary>Keep the banks in step with the replay: when the streams' epoch changes, rebuild the ground
        /// and water surface on a worker thread and swap them in when ready (wait = finish it now).</summary>
        public void UpdateWater(float tick, bool wait = false)
        {
            if (!data.WaterMoves && data.waterVersion == builtVersion && pending == null) return;
            if (pending != null && (pending.IsCompleted || wait))
            {
                var r = pending.Result; pending = null;
                bool reshaped = r.version != builtVersion;
                grid = r.grid; builtSd = r.sd; builtSurf = r.surf; builtFrame = r.frame; builtVersion = r.version;
                builtStill = r.still; builtRivers = r.rivers;
                data.waterSd = r.sd; data.waterFrame = r.frame;
                long wp = EvoFrameProf.Now;
                if (Planet) UploadShore(r.shore);
                EvoFrameProf.Lap(EvoFrameProf.W_SHORE, ref wp);
                if (Planet) ApplyTerrainP(r); else r.terrain.Apply(terrainMesh, true);
                wp = EvoFrameProf.Now;
                if (LevelOn) { if (liveWater != null) LvReconcileShore(r.still); else LvApply(r.level, r.still); }
                else r.water?.Apply(waterMesh, false);
                EvoFrameProf.Lap(EvoFrameProf.W_WMESH, ref wp);
                if (riverMesh != null && r.riverArrays != null) r.riverArrays.Apply(riverMesh, true);
                EvoFrameProf.Lap(EvoFrameProf.W_RMESH, ref wp);
                if (Planet) { fire?.GroundMoved(); if (reshaped) cover?.Invalidate(); }
            }
            int want = data.WaterFrameAt(tick);
            if ((want != builtFrame || data.waterVersion != builtVersion) && pending == null)
            {
                int ver = data.waterVersion;
                pending = System.Threading.Tasks.Task.Run(() => MakeWaterBuild(want, ver));      // (the shore's pixels too: only its upload waits for the swap)
                if (wait) UpdateWater(tick, true);
            }
        }

        public sealed class MeshArrays
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<int> t = new List<int>();
            public readonly List<Vector4> uv0 = new List<Vector4>(), uv1 = new List<Vector4>();
            // planet terrain: the per-corner values the vertices were made from (EvoWorld.Smooth bakes them)
            public Color[] cornerCol; public Vector4[] cornerKind; public float[] cornerWd;

            public void Apply(Mesh m, bool hasNormals)
            {
                m.Clear();
                m.SetVertices(v);
                if (c.Count == v.Count && c.Count > 0) m.SetColors(c);
                if (uv0.Count == v.Count && v.Count > 0) m.SetUVs(0, uv0);
                if (uv1.Count == v.Count && v.Count > 0) m.SetUVs(1, uv1);
                m.SetTriangles(t, 0);
                if (hasNormals) m.SetNormals(n); else m.RecalculateNormals();
                m.RecalculateBounds();
            }
        }

        void AddRenderer(string name, Mesh mesh, Material mat, Vector3 pos, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        /// <summary>Keep the 3x3 tiles centred on the copy of the world the camera is looking at.</summary>
        public void Follow(Vector3 target)
        {
            if (root == null || Planet) return;
            root.transform.position = new Vector3(Mathf.Floor(target.x / W) * W, 0, Mathf.Floor(target.z / W) * W);
        }

        MeshArrays TerrainArrays(float[] g)
        {
            var ma = new MeshArrays();
            var v = ma.v; var n = ma.n; var c = ma.c; var t = ma.t;
            var rng = new System.Random(99);
            void Tri(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                var nn = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (nn.y < 0) { var tmp = p1; p1 = p2; p2 = tmp; nn = -nn; }
                var mid = (p0 + p1 + p2) / 3f;
                Color col = GroundColour(mid.x, mid.z, mid.y);
                col *= 0.94f + 0.12f * (float)rng.NextDouble();   // facet-to-facet variation
                // steep facets show bare earth / rock
                float steep = Mathf.Clamp01((0.93f - nn.y) * 5f);
                if (mid.y > 0.6f) col = Color.Lerp(col, EarthCol, steep * 0.7f);
                col.a = 0;
                int b0 = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2);
                n.Add(nn); n.Add(nn); n.Add(nn);
                Color32 c32 = col; c.Add(c32); c.Add(c32); c.Add(c32);
                // Unity front faces: cross(p1 - p0, p2 - p0) points at the viewer, i.e. up (ensured above)
                t.Add(b0); t.Add(b0 + 1); t.Add(b0 + 2);
            }
            for (int i = 0; i < gn; i++)
                for (int j = 0; j < gn; j++)
                {
                    Vector3 P(int ii, int jj) => new Vector3(ii * gstep, G(g, ii, jj), jj * gstep);
                    Vector3 a = P(i, j), b = P(i + 1, j), cc = P(i, j + 1), d = P(i + 1, j + 1);
                    Tri(a, b, cc);
                    Tri(b, d, cc);
                }
            return ma;
        }

        Color32 GroundColour(float x, float y, float h)
        {
            float n = Noise(x, y, 32), n2 = Noise(x, y, 64);
            var grass = Color.Lerp(GrassCol, GrassGreenCol, n);
            var dry = DryCol;
            var rock = CliffCol;
            var sand = SandCol;
            var mud = MudCol;
            Color col = Color.Lerp(grass, dry, Mathf.Clamp01((Noise(x, y, 16) - 0.62f) * 4));
            col = Color.Lerp(col, rock, Mathf.Clamp01((h - 4.5f) / 2f));
            col = Color.Lerp(col, sand, Mathf.Clamp01((0.9f - h) / 0.5f));
            if (h < WaterLevel) col = Color.Lerp(sand, mud, Mathf.Clamp01(-h / 2f));
            col *= 0.92f + 0.16f * n2;
            col.a = 0;
            return col;
        }

        MeshArrays WaterArrays(float[] sd)
        {
            var ma = new MeshArrays();
            var v = ma.v; var t = ma.t;
            if (sd == null)
            {
                // old runs: a ring around the lake (with margin under the shore), subdivided so the waves bend it
                int seg = 120, rings = 10;
                float r0 = data.lakeInner - 6, r1 = data.lakeOuter + 6;
                for (int i = 0; i <= rings; i++)
                {
                    float r = Mathf.Lerp(r0, r1, i / (float)rings);
                    for (int j = 0; j < seg; j++)
                    {
                        float a = j / (float)seg * Mathf.PI * 2;
                        v.Add(new Vector3(W / 2 + Mathf.Cos(a) * r, WaterLevel, W / 2 + Mathf.Sin(a) * r));
                    }
                }
                for (int i = 0; i < rings; i++)
                    for (int j = 0; j < seg; j++)
                    {
                        int a = i * seg + j, b = i * seg + (j + 1) % seg, c = (i + 1) * seg + j, d = (i + 1) * seg + (j + 1) % seg;
                        t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c);   // faces up
                    }
                return ma;
            }
            // random lakes and streams: a grid covering every cell near water (the terrain hides it wherever
            // the ground is above the waterline)
            const float step = 3f;
            int n = Mathf.RoundToInt(W / step);
            float st = W / n;
            var id = new Dictionary<long, int>();
            int V(int i, int j)
            {
                long key = (long)i * 100000 + j;
                if (id.TryGetValue(key, out int k)) return k;
                v.Add(new Vector3(i * st, WaterLevel, j * st)); id[key] = v.Count - 1;
                return v.Count - 1;
            }
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float d = Mathf.Max(Mathf.Max(LakeDepth(sd, i * st, j * st), LakeDepth(sd, (i + 1) * st, j * st)),
                                        Mathf.Max(LakeDepth(sd, i * st, (j + 1) * st), LakeDepth(sd, (i + 1) * st, (j + 1) * st)));
                    if (d < -4f) continue;
                    int a = V(i, j), b = V(i + 1, j), c = V(i, j + 1), dd = V(i + 1, j + 1);
                    t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(dd);
                }
            return ma;
        }

        // ============================================================ planet runs
        // The planet: a cube-sphere of flat-shaded facets (PG x PG cells per face), shaped by the water map
        // (lake and stream beds) and 3D hills, coloured by climate (ice caps, tundra, grassland, a dry hot belt).
        public bool Planet => data.IsPlanet;
        public float BaseR => Planet ? data.planet.R : 0f;
        const int PG = 155;
        int PS => PG + 1;

        /// <summary>Where something stands: a local frame (x east, y up, z north on the planet; plain axes on the
        /// flat world) and the ground there. Flat-world placement code works unchanged inside it.</summary>
        public struct Spot { public Vector3 origin, up; public Quaternion q; public float baseR, ground, terrain, surf; public bool wet; }

        public Vector3 At(in Spot s, float h) => s.origin + s.q * new Vector3(0, s.baseR + h, 0);

        public Spot SpotAt(in AnimalState a, Vector3 camTarget) => Planet ? nests != null ? nests.OnDeck(a.id, SpotAt(a.p)) : SpotAt(a.p) : SpotFlat(a.x, a.y, camTarget);

        public Spot SpotFlat(float x, float y, Vector3 camTarget)
        {
            float X = camTarget.x + data.Wrap(x - camTarget.x), Z = camTarget.z + data.Wrap(y - camTarget.z);
            float th = Height(x, y);
            return new Spot { origin = new Vector3(X, 0, Z), up = Vector3.up, q = Quaternion.identity, baseR = 0,
                              ground = StandHeight(x, y), terrain = th, surf = WaterLevel, wet = th < WaterLevel + 0.05f };
        }

        public Spot SpotAt(Vector3 pU)
        {
            float t = HeightP(pU);
            bool wet = WetP(pU);
            float s = wet ? SurfP(pU) : t;
            return new Spot { origin = Vector3.zero, up = pU.normalized, q = EvoPlanet.FrameRotation(pU), baseR = BaseR,
                              terrain = t, surf = s, wet = wet, ground = wet ? Mathf.Max(t, s - 0.45f) : t };
        }

        float[] builtSurf;                       // planet: water surface heights the current terrain was built from

        /// <summary>Planet: the water surface height at a point (lakes and rivers each have their own level).</summary>
        public float SurfP(Vector3 pU)
        {
            float st = StandAt(pU);                 // level water: the standing water as it is now (it follows the sim between rebuilds)
            if (!float.IsNaN(st)) return st;
            return builtSurf == null ? WaterLevel : EvoPlanet.Sample(builtSurf, EvoPlanet.ToSim(pU), data.waterNW);
        }

        /// <summary>Planet: the height a creature stands at, and whether that's in water.</summary>
        public float WaterOrGroundP(Vector3 pU)
        {
            float t = HeightP(pU);
            return WetP(pU) ? Mathf.Max(t, SurfP(pU)) : t;
        }

        /// <summary>Planet: is there water at a point: standing water as it is now (level water, live), or a river, or
        /// (without level water) any water in the map the ground was built from.</summary>
        public bool WetP(Vector3 pU)
        {
            if (lvStand == null) return data.WaterSdP(builtSd, pU) > 0f;
            if (!float.IsNaN(StandAt(pU))) return true;
            return builtStill != null && data.WaterSdP(builtStill, pU) <= 0f && data.WaterSdP(builtSd, pU) > 0f;   // a river
        }

        // ------------------------------------------------------------ 3D noise for hills (no wrapping needed on a sphere)
        static float Hash(int x, int y, int z)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + z * 1274126177;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
            }
        }

        static float Noise3(Vector3 p)
        {
            int ix = Mathf.FloorToInt(p.x), iy = Mathf.FloorToInt(p.y), iz = Mathf.FloorToInt(p.z);
            float fx = p.x - ix, fy = p.y - iy, fz = p.z - iz;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float L(int a, int b, int c) => Hash(ix + a, iy + b, iz + c);
            float x00 = Mathf.Lerp(L(0, 0, 0), L(1, 0, 0), fx), x10 = Mathf.Lerp(L(0, 1, 0), L(1, 1, 0), fx);
            float x01 = Mathf.Lerp(L(0, 0, 1), L(1, 0, 1), fx), x11 = Mathf.Lerp(L(0, 1, 1), L(1, 1, 1), fx);
            return Mathf.Lerp(Mathf.Lerp(x00, x10, fy), Mathf.Lerp(x01, x11, fy), fz);
        }

        static float LandNoise3(Vector3 p) =>
            Noise3(p / 70f) * 1.0f + Noise3(p / 35f + Vector3.one * 17f) * 0.5f + Noise3(p / 17.5f + Vector3.one * 31f) * 0.25f
            + Noise3(p / 8.75f + Vector3.one * 53f) * 0.12f;

        float SmoothHeightP(float[] sd, float[] surf, Vector3 dirU) => SmoothHeightP(sd, surf, dirU, null, null, out _);

        /// <summary>still / rivers (runs with river lines): lakes and the sea shape the ground as before, rivers carve their
        /// own channels along their lines (carved: this corner is in a channel or on its bank).</summary>
        float SmoothHeightP(float[] sd, float[] surf, Vector3 dirU, float[] still, RiverIndex rivers, out bool carved)
        {
            var p = dirU * BaseR;
            float h0 = SmoothHeightP0(still ?? sd, surf, p, out float d);
            carved = false;
            return rivers != null ? CarveRiver(rivers, p, h0, d, out carved) : h0;
        }

        float SmoothHeightP0(float[] sd, float[] surf, Vector3 p, out float d)
        {
            d = data.WaterSdP(sd, p);
            if (data.elevation == null)
            {
                // runs without an elevation map: hills from noise, one sea level
                float n = LandNoise3(p);
                if (d > 0)
                    return Mathf.Lerp(-0.05f, -2.8f + n * 0.6f, Mathf.SmoothStep(0, 1, d / 9f)) - 0.45f * Mathf.SmoothStep(0, 1, d / 1.2f);
                float land = 0.35f + Mathf.Pow(n / 1.87f, 1.6f) * 6.5f;
                return Mathf.Lerp(0.3f, land, Mathf.SmoothStep(0, 1, -d / 14f));
            }
            // the sim's own land: ranges, valleys and basins. Under water, the bed sits below that water's own
            // surface (deeper further from shore), so lakes and rivers each lie at their real height.
            float e = data.ElevationAt(p);
            // level water: the ground is the sim's land as it is (a little texture), not shaped round the
            // water: the water's surface comes down to meet it (EvoWorld.Level), so a change to the water needs no rebuild
            // (the texture only lifts dry land and only sinks a bed: dry ground drawn under its sim height let the flat
            // water spread over the beach)
            if (LevelWater && surf != null)
            {
                float t = LandNoise3(p * 2.3f) - 0.93f;
                float hl = e + Mathf.Lerp(Mathf.Max(0f, t), Mathf.Min(0f, t), Mathf.SmoothStep(0f, 1f, (d + 1f) * 0.5f)) * 0.35f;
                // under standing water the bed drops to 0.45 under it within a metre or so of the shore: a bed a hair
                // under a flat surface pokes through it in the grid's facets (bright straight-edged bits of foam)
                if (d > 0f)
                {
                    float sl = EvoPlanet.Sample(surf, EvoPlanet.ToSim(p), data.waterNW);
                    hl = Mathf.Min(hl, sl - 0.45f * Mathf.SmoothStep(0f, 1f, d / 1.2f));
                }
                return hl;
            }
            float s = surf != null ? EvoPlanet.Sample(surf, EvoPlanet.ToSim(p), data.waterNW) : 0f;   // the nearest water's level
            if (d > 0 && surf != null)
                // (at least 0.45 under: at 0.25 the wave troughs, 0.14, and the wash at the shore bared shallow beds in
                // bright facets)
                return Mathf.Min(e, s - 0.45f - 2.2f * Mathf.SmoothStep(0, 1, d / 8f));
            float h = e + (LandNoise3(p * 2.3f) - 0.93f) * 0.35f;   // a little surface texture
            // banks: the ground at the water's edge stands just above that water, so every lake and river sits in
            // its bed (no water faces showing past the shore)
            if (surf != null && d > -3f) h = Mathf.Max(h, s + 0.15f + 0.1f * -d);
            return h;
        }

        Vector3 CornerDir(int f, int i, int j) => EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i, j, PG));

        float[] BuildGridP(float[] sd) => BuildGridP(sd, null, null, null);

        float[] BuildGridP(float[] sd, float[] surf, float[] still, RiverIndex rivers)
        {
            var g = new float[6 * PS * PS];
            // the faces side by side (each corner's height depends on nothing but its own position and the maps)
            System.Threading.Tasks.Parallel.For(0, 6 * PS, fi =>
            {
                int f = fi / PS, i = fi % PS;
                for (int j = 0; j < PS; j++) g[(f * PS + i) * PS + j] = CornerHeight(CornerDir(f, i, j), sd, surf, still, rivers);
            });
            return g;
        }

        /// <summary>A grid corner's height (BuildGridP; EvoWorld.Terra redoes the corners of reshaped land with it).</summary>
        float CornerHeight(Vector3 dir, float[] sd, float[] surf, float[] still, RiverIndex rivers)
        {
            float h = SmoothHeightP(sd, surf, dir, still, rivers, out bool carved);
            // corners on an edge are shared with the next face: their lift comes from their position
            // (not the running sequence), so both faces agree and no crack opens
            float jitR = Hash(Mathf.RoundToInt(dir.x * 4000), Mathf.RoundToInt(dir.y * 4000), Mathf.RoundToInt(dir.z * 4000));
            // a little irregularity, never spikes: mountains used to get +-0.45 (chiselled shards), which the style has no
            // place for (smooth big forms; the rock's detail is the shader's)
            float jit = (jitR - 0.5f) * (h > 0.6f ? 0.16f : h > 0f ? 0.06f : 0.04f);
            if (carved) jit = (jitR - 0.5f) * 0.05f;     // river beds and banks stay smooth (no rock poking through)
            return h + jit;
        }

        float GP(float[] g, int f, int i, int j) => g[(f * PS + Mathf.Clamp(i, 0, PG)) * PS + Mathf.Clamp(j, 0, PG)];

        /// <summary>Planet: ground height above the sphere's radius at a Unity-space point (the facets as drawn).</summary>
        /// <summary>Planet: the normal of the drawn ground at pU, from its height a little to each side (d metres).</summary>
        public Vector3 GroundNormal(Vector3 pU, float d = 0.6f)
        {
            EvoPlanet.Frame(pU, out var east, out var north, out var up);
            var c = up * BaseR;
            Vector3 G(Vector3 q) { var u = q.normalized; return u * (BaseR + HeightP(u * BaseR)); }
            var de = G(c + east * d) - G(c - east * d);
            var dn = G(c + north * d) - G(c - north * d);
            var n = Vector3.Cross(dn, de).normalized;
            if (Vector3.Dot(n, up) < 0f) n = -n;
            return n.sqrMagnitude > 0.5f ? n : up;
        }

        /// <summary>Planet: the turn from straight up (away from the centre) to the ground's normal at pU, at most maxDeg
        /// (k scales it: 1 lies flat on the slope, 0.5 leans half as much). Put it before an upright rotation.</summary>
        public Quaternion Tilt(Vector3 pU, float maxDeg = 35f, float k = 1f)
        {
            if (!Planet) return Quaternion.identity;
            var up = pU.normalized;
            var n = GroundNormal(pU);
            float a = Vector3.Angle(up, n);
            float want = Mathf.Min(maxDeg, a * k);
            if (a < 0.01f) return Quaternion.identity;
            return Quaternion.FromToRotation(up, Vector3.Slerp(up, n, want / a));
        }

        public float HeightP(Vector3 pU) => HeightP(grid, pU);

        /// <summary>As above, on a given ground grid (one being built).</summary>
        float HeightP(float[] g, Vector3 pU)
        {
            int f = EvoPlanet.FaceCoords(EvoPlanet.ToSim(pU), PG, out float fi, out float fj);
            int i = Mathf.Clamp(Mathf.FloorToInt(fi), 0, PG - 1), j = Mathf.Clamp(Mathf.FloorToInt(fj), 0, PG - 1);
            float u = Mathf.Clamp01(fi - i), v = Mathf.Clamp01(fj - j);
            float a = GP(g, f, i, j), b = GP(g, f, i + 1, j), c = GP(g, f, i, j + 1), d = GP(g, f, i + 1, j + 1);
            return u + v <= 1 ? a + u * (b - a) + v * (c - a) : d + (1 - u) * (c - d) + (1 - v) * (b - d);
        }

        // The art style (shared with creatures and plants, see Shaders/EvoStyle.hlsl): soft, painterly ground with
        // smooth light and colour gradients; rock (steep high ground) smooth too, its layers and moss painted on.
        // the ground's palette (EvoPalette): sage grass greening by water, khaki dry belt, pale sage tundra, blue-grey
        // rock (CliffCol, as the stones on it), tan earth, mauve dirt, peach sand
        static readonly Color GrassCol = EvoPalette.Get(36), GrassGreenCol = EvoPalette.Get(30), LushCol = EvoPalette.Get(29),
                              DryCol = EvoPalette.Get(4), TundraCol = EvoPalette.Get(38), IceCol = EvoPalette.Get(8),
                              RockCol = EvoPalette.Get(6), EarthCol = EvoPalette.Get(4), DirtCol = EvoPalette.Get(3),
                              SandCol = EvoPalette.Get(63), MudCol = EvoPalette.Get(35),
                              PatchLight = EvoPalette.Get(37), PatchDeep = EvoPalette.Get(35);
        // the mountains' rock: the cool blue-grey of the stones lying on it (palette 7), a step down in value (the shader
        // paints it further: layers, moss, streaks; EvoVertexLit _EVO_GROUND)
        static readonly Color CliffCol = EvoPalette.Light(7, 0.78f);

        /// <summary>Planet: what the ground is made of at a point, shared by the terrain colour and the ground cover so
        /// grass grows where the ground is green. dirt: bare-earth patches (0..1); sand: the beach band along any shore
        /// (0..1); wd: signed distance to the water (> 0 in it).</summary>
        public void GroundFields(Vector3 p, out float dirt, out float sand, out float wd)
        {
            var ds = p.normalized * BaseR;
            wd = data.elevation != null ? data.WaterSdP(builtSd, ds) : -100f;
            sand = data.elevation != null ? Mathf.Clamp01((wd + 2.6f) / 1.8f) : 0f;
            float n4 = Noise3(ds / 6f + Vector3.one * 41f), n5 = Noise3(ds / 2.1f + Vector3.one * 77f);
            float nearWater = Mathf.Clamp01(1f + wd / 10f);                    // lush banks are seldom bare
            dirt = Mathf.Clamp01((n4 * 0.8f + n5 * 0.35f - 0.6f) * 6f) * (1f - sand) * (1f - 0.7f * nearWater);
        }

        MeshArrays TerrainArraysP(float[] g, float[] still = null, RiverIndex rivers = null)
        {
            var ma = new MeshArrays();
            var v = ma.v; var n = ma.n; var c = ma.c; var t = ma.t; var gu = ma.uv0; var fu = ma.uv1;
            var rng = new System.Random(99);
            float R0 = BaseR;
            // per corner: position, smooth normal, colour (soft land is shaded and coloured smoothly across facets)
            int nc = 6 * PS * PS;
            var CP = new Vector3[nc]; var CN = new Vector3[nc]; var CC = new Color[nc];
            var CG = new Vector4[nc];           // what the ground is, for the shader: x sand, y rock, z under water, w bare dirt
            // signed distance to the water (> 0 in it), for the shader: on the planet the beach and the wet bed are decided
            // per pixel from it. The corners are ~3 apart and the beach is 1.8 wide, so baking them per corner drew the
            // shore as zigzags of triangles (V shapes along every river).
            var CWD = new float[nc];
            bool shoreInShader = data.elevation != null;
            int Ix(int f, int i, int j) => (f * PS + i) * PS + j;
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PS; i++)
                    for (int j = 0; j < PS; j++)
                        CP[Ix(f, i, j)] = CornerDir(f, i, j) * (R0 + GP(g, f, i, j));
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PS; i++)
                    for (int j = 0; j < PS; j++)
                    {
                        int k = Ix(f, i, j);
                        var du = CP[Ix(f, Mathf.Min(PG, i + 1), j)] - CP[Ix(f, Mathf.Max(0, i - 1), j)];
                        var dv = CP[Ix(f, i, Mathf.Min(PG, j + 1))] - CP[Ix(f, i, Mathf.Max(0, j - 1))];
                        var nn = Vector3.Cross(du, dv).normalized;
                        var up = CP[k].normalized;
                        if (Vector3.Dot(nn, up) < 0) nn = -nn;
                        CN[k] = nn;
                        float hgt = CP[k].magnitude - R0;
                        Color col = GroundColourP(CP[k], hgt, !shoreInShader);
                        bool under = data.elevation != null && data.WaterSdP(builtSd, CP[k]) > 0;
                        // the bed under the water is the shader's on the planet (the lakes' and sea's by the distance to
                        // them, the rivers' as their banks' sand under the ribbon): the rivers' cells, baked as mud, were
                        // blocky beside the ribbons
                        if (under && !shoreInShader) col = Color.Lerp(SandCol, MudCol, 0.55f);
                        // how far from a river's edge: its carved banks are steep at every corner, and the earth, dirt
                        // and rock that slopes get came out along them in a sawtooth, so not within a few units of one
                        float rEdge = shoreInShader ? RiverEdge(rivers, CP[k]) : 20f;
                        float offBank = Mathf.Clamp01((rEdge - 5f) / 5f);
                        // bare warm earth on slopes, blended softly
                        float steepV = Mathf.Clamp01((0.93f - Vector3.Dot(nn, up)) * 4f) * offBank;
                        if (hgt > 0.6f) col = Color.Lerp(col, EarthCol, steepV * 0.5f);
                        col.a = 0;
                        CC[k] = col;
                        GroundFields(CP[k], out float gDirt, out float gSand, out _);
                        // from the standing water only (lakes and the sea): the rivers' cells are blocky and don't follow
                        // the drawn ribbons (which have their own banks), so measured from them the wet bed came out as
                        // dark blobs beside the rivers
                        float gWd = data.WaterSdP(still ?? builtSd, CP[k].normalized * BaseR);
                        CWD[k] = shoreInShader ? Mathf.Clamp(gWd, -20f, 20f) : -20f;
                        // rock: how steep this corner is (it used to be decided per triangle, which left jagged edges and
                        // stray rock triangles in the grass), and high ground; the stone colour blends in by it
                        float steepC = Mathf.Clamp01((0.93f - Vector3.Dot(nn, up)) * 5f) * offBank;
                        float gRock = Mathf.Max(hgt > 0.6f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.8f, steepC)) : 0f,
                                                Mathf.Clamp01((hgt - (data.elevation != null ? 11f : 4.5f)) / 4f));
                        if (!under || shoreInShader) { col = Color.Lerp(col, CliffCol, gRock * 0.85f * (under ? 0f : 1f)); col.a = 0; CC[k] = col; }
                        if (shoreInShader)
                            // z: distance from the nearest river's water's edge (the shader puts sand along the banks
                            // by it: by height it followed the carved banks' sawtooth)
                            CG[k] = new Vector4(0f, under ? 0f : gRock, rEdge,
                                                Mathf.Clamp01(gDirt + (hgt > 0.6f ? steepV * 0.5f : 0f)) * (1f - gRock));
                        else
                        CG[k] = new Vector4(under ? 0f : gSand * (1f - gRock), under ? 0f : gRock, under ? 1f : 0f,
                                            Mathf.Clamp01(gDirt + (hgt > 0.6f ? steepV * 0.5f : 0f)) * (1f - gRock));
                    }
            void Tri(int i0, int i1, int i2)
            {
                Vector3 p0 = CP[i0], p1 = CP[i1], p2 = CP[i2];
                var mid = (p0 + p1 + p2) / 3f;
                var up = mid.normalized;
                var fn = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (Vector3.Dot(fn, up) < 0) { (i1, i2) = (i2, i1); (p1, p2) = (p2, p1); fn = -fn; }
                int b0 = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2);
                // every triangle smooth: rock's chiselled facets are the shader's (EvoVertexLit: flat face normal by the rock amount)
                rng.NextDouble();
                n.Add(CN[i0]); n.Add(CN[i1]); n.Add(CN[i2]);
                c.Add(CC[i0]); c.Add(CC[i1]); c.Add(CC[i2]);
                gu.Add(CG[i0]); gu.Add(CG[i1]); gu.Add(CG[i2]);
                // the face, for rock facets, and w: each corner's distance to the water (CWD)
                fu.Add(new Vector4(fn.x, fn.y, fn.z, CWD[i0])); fu.Add(new Vector4(fn.x, fn.y, fn.z, CWD[i1]));
                fu.Add(new Vector4(fn.x, fn.y, fn.z, CWD[i2]));
                t.Add(b0); t.Add(b0 + 1); t.Add(b0 + 2);
            }
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PG; i++)
                    for (int j = 0; j < PG; j++)
                    {
                        int a = Ix(f, i, j), b = Ix(f, i + 1, j), cc = Ix(f, i, j + 1), d = Ix(f, i + 1, j + 1);
                        Tri(a, b, cc);
                        Tri(b, d, cc);
                    }
            ma.cornerCol = CC; ma.cornerKind = CG; ma.cornerWd = CWD;
            return ma;
        }

        /// <summary>Ground colour from height (sand, grass, rock) and climate (year-round temperature by latitude):
        /// ice and snow at the poles, tundra, grassland, a dry ochre belt at the equator.</summary>
        Color GroundColourP(Vector3 p, float h, bool beach = true)
        {
            var dirScaled = p.normalized * BaseR;
            float n = Noise3(dirScaled / 17.5f), n2 = Noise3(dirScaled / 8.75f + Vector3.one * 9f);
            // a painterly palette: lush yellow-greens in the sun, rich ochre in the dry belt, warm sand and stone
            var grass = Color.Lerp(GrassCol, GrassGreenCol, n * 0.6f);
            var lush = LushCol;
            var dry = DryCol;
            var tundra = TundraCol;
            var ice = IceCol;
            var rock = CliffCol;
            var sand = SandCol;
            var mud = MudCol;
            float T = EvoPlanet.MeanTemperature(p, h) + (n - 0.5f) * 0.06f;
            Color col = grass;
            // greener and deeper near water, a touch sun-bleached far from it
            GroundFields(p, out float dirt, out float sandAmt, out float wd);
            if (data.elevation != null)
            {
                col = Color.Lerp(col, lush, Mathf.Clamp01(1f + wd / 14f) * 0.6f);
                col = Color.Lerp(col, dry, Mathf.Clamp01((-wd - 40f) / 60f) * 0.35f);
            }
            // bare earth showing through the grass in patches, and a beach along every shore
            col = Color.Lerp(col, DirtCol * (0.9f + 0.2f * n), dirt * 0.85f);
            if (beach) col = Color.Lerp(col, sand * (0.95f + 0.1f * n2), sandAmt);   // (else the shader's, per pixel)
            // the climate's tints (dry belt, tundra, ice) are the shader's now (EvoVertexLit, _EVO_GROUND): they follow the
            // seasons and the fronts live instead of being baked from the year's mean
            col = Color.Lerp(col, rock, Mathf.Clamp01((h - (data.elevation != null ? 11f : 4.5f)) / 4f));
            // low ground is sand (ice when cold). On the planet the sand is the shader's, per pixel from the ground's
            // height: baked per corner it ran along the river banks in a sawtooth
            if (beach || T < 0.17f) col = Color.Lerp(col, T < 0.17f ? ice : sand, Mathf.Clamp01((0.9f - h) / 0.5f));
            if (data.elevation == null && h < WaterLevel) col = Color.Lerp(sand, mud, Mathf.Clamp01(-h / 2f));
            col *= 0.92f + 0.16f * n2;
            // painterly patches: clumps of paler and deeper growth a few metres across, drawn toward palette entries
            float n3 = Noise3(dirScaled / 3.2f + Vector3.one * 21f);
            col = Color.Lerp(col, PatchLight, Mathf.Clamp01((n3 - 0.55f) * 3f) * 0.3f);
            col = Color.Lerp(col, PatchDeep, Mathf.Clamp01((0.42f - n3) * 3f) * 0.3f);
            col.a = 0;
            return col;
        }

        /// <summary>Planet: the water surface, a shell at sea level over every facet near water.</summary>
        MeshArrays WaterArraysP(float[] sd) => WaterArraysP(sd, null, null, null, null);

        /// <summary>rivers: where a river's channel meets the water, the surface runs on flat into it (see V).</summary>
        MeshArrays WaterArraysP(float[] sd, float[] surf, float[] still, RiverIndex rivers, float[] ground)
        {
            var ma = new MeshArrays();
            var v = ma.v; var t = ma.t;
            var id = new Dictionary<long, int>();
            float R0 = BaseR + WaterLevel;
            if (still != null) sd = still;      // rivers are drawn as ribbons: this surface covers standing water only
            // per corner: distance to the water and the level of the nearest water
            var cD = new float[6 * PS * PS]; var cS = new float[6 * PS * PS];
            int Ix(int f, int i, int j) => (f * PS + i) * PS + j;
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PS; i++)
                    for (int j = 0; j < PS; j++)
                    {
                        var cd = CornerDir(f, i, j);
                        cD[Ix(f, i, j)] = data.WaterSdP(sd, cd * BaseR);
                        cS[Ix(f, i, j)] = surf != null ? EvoPlanet.Sample(surf, EvoPlanet.ToSim(cd), data.waterNW) : 0f;
                    }
            // how big each body of water is (its deepest distance from shore), so only the sea and big lakes get surf
            var size = new float[cD.Length];
            var queue = new List<int>();
            var seen = new bool[cD.Length];
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PS; i++)
                    for (int j = 0; j < PS; j++)
                    {
                        int k0 = Ix(f, i, j);
                        if (seen[k0] || cD[k0] <= 0f) continue;
                        queue.Clear(); queue.Add(k0); seen[k0] = true;
                        float mx = 0f;
                        for (int q = 0; q < queue.Count; q++)
                        {
                            int k = queue[q]; mx = Mathf.Max(mx, cD[k]);
                            int ci = (k / PS) % PS, cj = k % PS;
                            for (int n = 0; n < 4; n++)
                            {
                                int ii = ci + (n == 0 ? 1 : n == 1 ? -1 : 0), jj = cj + (n == 2 ? 1 : n == 3 ? -1 : 0);
                                if (ii < 0 || jj < 0 || ii > PG || jj > PG) continue;
                                int kn = Ix(f, ii, jj);
                                if (seen[kn] || cD[kn] <= 0f) continue;
                                seen[kn] = true; queue.Add(kn);
                            }
                        }
                        foreach (int k in queue) size[k] = mx;
                    }
            // no spikes: each water corner takes the middle level of the water around it (the sim's surface map has
            // the odd corner far off its neighbours, and the steep facets round it caught the sun in bright diamonds).
            // A level the water around already has, so no beach is bared.
            {
                var nb9 = new float[9];
                var sm = (float[])cS.Clone();
                for (int f = 0; f < 6; f++)
                    for (int i = 0; i < PS; i++)
                        for (int j = 0; j < PS; j++)
                        {
                            if (cD[Ix(f, i, j)] <= 0f) continue;
                            int m = 0;
                            for (int di = -1; di <= 1; di++)
                                for (int dj = -1; dj <= 1; dj++)
                                {
                                    int kk = Ix(f, Mathf.Clamp(i + di, 0, PG), Mathf.Clamp(j + dj, 0, PG));
                                    if (cD[kk] > 0f) nb9[m++] = cS[kk];
                                }
                            if (m >= 5) { System.Array.Sort(nb9, 0, m); sm[Ix(f, i, j)] = nb9[m / 2]; }
                        }
                cS = sm;
            }
            int V(int f, int i, int j)
            {
                long key = ((long)f * 1000 + i) * 1000 + j;
                if (id.TryGetValue(key, out int k)) return k;
                var cd = CornerDir(f, i, j);
                // each lake at its own surface height. A corner past the shore takes the level of the water beside it
                // (the lowest, where two meet), never the level of some other water nearby: the surface used to tilt up
                // toward a stream's higher level near its mouth and spill out over the bank. Corners with no water
                // beside them dip under the bank, so the ground hides the edge.
                float s = cS[Ix(f, i, j)];
                // in the water where a river runs in: the level of the open water around, not the river's (the sim's
                // surface map carries the river's higher level a little way in). (Levelling every lake corner to the
                // lowest around was tried: it bared the beach inside the lake's outline.)
                if (cD[Ix(f, i, j)] > 0f && rivers != null && rivers.Nearest(cd * BaseR, BedPad, out float rd0, out float rr0, out float rl0) && rd0 < rr0 + BedPad)
                {
                    for (int di = -2; di <= 2; di++)
                        for (int dj = -2; dj <= 2; dj++)
                        {
                            int kk = Ix(f, Mathf.Clamp(i + di, 0, PG), Mathf.Clamp(j + dj, 0, PG));
                            if (cD[kk] > 1.5f) s = Mathf.Min(s, cS[kk]);
                        }
                }
                if (cD[Ix(f, i, j)] <= 0f)
                {
                    float lv = float.MaxValue;
                    for (int di = -1; di <= 1; di++)
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            int ii = Mathf.Clamp(i + di, 0, PG), jj = Mathf.Clamp(j + dj, 0, PG);
                            if (cD[Ix(f, ii, jj)] > 0f) lv = Mathf.Min(lv, cS[Ix(f, ii, jj)]);
                        }
                    // (Keeping it level two corners out into a river's carved channel was tried, against grey sloping facets
                    // there: once the bed was widened it spread flat sheets of water over the lower ground beside the
                    // river. It dips again; the shader fades the steep facets out.)
                    s = lv < float.MaxValue ? lv : s - 0.6f;
                    // (Keeping it under the ground there was tried against seeing water from below: it steepened the edge
                    // facets at river mouths, the shader faded them, and the sea showed a dry hole there. What showed from
                    // below was the river's ribbon: EvoRiver draws its top only now.)
                }
                float sz = size[Ix(f, i, j)];
                if (sz <= 0f)
                    for (int di = -1; di <= 1; di++)
                        for (int dj = -1; dj <= 1; dj++)
                            sz = Mathf.Max(sz, size[Ix(f, Mathf.Clamp(i + di, 0, PG), Mathf.Clamp(j + dj, 0, PG))]);
                v.Add(cd * (R0 + s)); id[key] = v.Count - 1;
                // w: a river runs in here (the surf doesn't roll in across a river's mouth)
                float mouthW = rivers != null ? 1f - Mathf.SmoothStep(0f, 1f, (rivers.EdgeDistance(cd * BaseR, 20f) - 3f) / 9f) : 0f;
                ma.uv0.Add(new Vector4(cD[Ix(f, i, j)], sz, 1f, mouthW));   // shore distance, size of the water, valid, river mouth
                return v.Count - 1;
            }
            var quads = new List<(int, int, int, int)>();
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < PG; i++)
                    for (int j = 0; j < PG; j++)
                    {
                        float d = Mathf.Max(Mathf.Max(cD[Ix(f, i, j)], cD[Ix(f, i + 1, j)]), Mathf.Max(cD[Ix(f, i, j + 1)], cD[Ix(f, i + 1, j + 1)]));
                        if (d < (surf != null ? -2.5f : -4f)) continue;
                        int a = V(f, i, j), b = V(f, i + 1, j), c = V(f, i, j + 1), dd = V(f, i + 1, j + 1);
                        quads.Add((a, b, c, dd));
                    }
            // each grid square split WaterSub x WaterSub, so the waves (EvoWater) have finer facets to move than the
            // ground's 3.2-unit grid; level, shore distance and the rest blend across the square from its corners
            var o = new MeshArrays();
            foreach (var (a, b, c, dd) in quads)
            {
                int b0 = o.v.Count;
                for (int y = 0; y <= WaterSub; y++)
                    for (int x = 0; x <= WaterSub; x++)
                    {
                        float u = x / (float)WaterSub, w = y / (float)WaterSub;
                        Vector3 Bl(Vector3 pa, Vector3 pb, Vector3 pc, Vector3 pd) => Vector3.Lerp(Vector3.Lerp(pa, pb, u), Vector3.Lerp(pc, pd, u), w);
                        var dir = Bl(v[a].normalized, v[b].normalized, v[c].normalized, v[dd].normalized).normalized;
                        float lev = Mathf.Lerp(Mathf.Lerp(v[a].magnitude, v[b].magnitude, u), Mathf.Lerp(v[c].magnitude, v[dd].magnitude, u), w);
                        o.v.Add(dir * lev);
                        o.uv0.Add(Vector4.Lerp(Vector4.Lerp(ma.uv0[a], ma.uv0[b], u), Vector4.Lerp(ma.uv0[c], ma.uv0[dd], u), w));
                    }
                bool up = Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), v[a]) >= 0;
                int Q(int x, int y) => b0 + y * (WaterSub + 1) + x;
                for (int y = 0; y < WaterSub; y++)
                    for (int x = 0; x < WaterSub; x++)
                    {
                        int qa = Q(x, y), qb = Q(x + 1, y), qc = Q(x, y + 1), qd = Q(x + 1, y + 1);
                        if (up) { o.t.Add(qa); o.t.Add(qb); o.t.Add(qc); o.t.Add(qb); o.t.Add(qd); o.t.Add(qc); }
                        else { o.t.Add(qa); o.t.Add(qc); o.t.Add(qb); o.t.Add(qb); o.t.Add(qc); o.t.Add(qd); }
                    }
            }
            return o;
        }

        const int WaterSub = 1;          // (3 was tried for finer waves: they seamed where the wave pattern changes plane)

        static Vector3 RandomDir(System.Random rng)
        {
            // uniform on the sphere (normal deviates via Box-Muller)
            double N() { double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble(); return System.Math.Sqrt(-2 * System.Math.Log(u1)) * System.Math.Cos(2 * System.Math.PI * u2); }
            return new Vector3((float)N(), (float)N(), (float)N()).normalized;
        }

        /// <summary>Planet: grass tufts, pebbles and boulders over the whole globe (not on the ice, not on moving banks).</summary>
        /// <summary>tufts: the old 3-blade cone tufts too (off with the CG grass: EvoGroundCover draws the grass then).</summary>
        Mesh BuildDecorMeshP(bool tufts = true)
        {
            var mb = new MeshBuilder();
            var rng = new System.Random(7);
            var gem = Prim.Icosphere(0);
            var blade = Prim.Cone(3);
            var wettest = data.WaterMax();
            for (int q = 0; q < 12000; q++)
            {
                var dir = RandomDir(rng);
                var p = dir * BaseR;
                float g = HeightP(p);
                if ((data.elevation == null && g < 0.5f) || data.WaterSdP(wettest, p) > -3f) continue;
                bool icy = EvoPlanet.MeanTemperature(p, g) < 0.17f || g > 14f;
                var frame = Quaternion.FromToRotation(Vector3.up, dir);
                Vector3 At(float h) => dir * (BaseR + g + h);
                if (q % 40 == 0)
                {
                    float s = 0.6f + 1.4f * (float)rng.NextDouble();
                    mb.Add(gem, Matrix4x4.TRS(At(0.15f * s), frame * Quaternion.Euler(q * 13, q * 7, q * 3), new Vector3(1.1f, 0.7f, 0.9f) * s), RockCol, rng, 0.12f, 0.25f);
                }
                else if (q % 5 == 0 || icy)
                    mb.Add(gem, Matrix4x4.TRS(At(0f), frame * Quaternion.Euler(q, q * 3, 0), new Vector3(0.3f, 0.16f, 0.26f)), EvoPalette.Get(7), rng, 0.15f, 0.2f);
                else if (tufts)
                {
                    var tint = EvoPlanet.MeanTemperature(p) > 0.86f ? EvoPalette.Get(26) : EvoPalette.Get(30);
                    for (int b = 0; b < 3; b++)
                        mb.Add(blade, Matrix4x4.TRS(At(0f) + frame * new Vector3(b * 0.12f, 0, (b % 2) * 0.1f), frame * Quaternion.Euler((b - 1) * 18f, q * 7f, 0), new Vector3(0.08f, 0.45f + 0.2f * b, 0.08f)), tint, rng, 0.2f);
                }
            }
            return mb.ToMesh("Evo Scenery (planet)");
        }

        // ------------------------------------------------------------ plants
        /// <summary>A MeshBuilder's result as arrays (MeshBuilder.Snapshot), built on a worker thread.</summary>
        public sealed class BuiltArrays
        {
            public Vector3[] v, n; public Color32[] c; public int[] t; public Vector4[] uv, uv1, uv2;
            public bool Empty => v.Length == 0;
            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(c);
                if (uv != null) m.SetUVs(0, uv);
                if (uv1 != null) m.SetUVs(1, uv1);
                if (uv2 != null) m.SetUVs(2, uv2);
                m.SetTriangles(t, 0); m.RecalculateBounds();
                return m;
            }
        }

        public sealed class MeshBuilder
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Color32> c = new List<Color32>();
            public readonly List<int> t = new List<int>();
            public float glow;                       // vertex alpha for what is added next: glow (night-only on plants)
            // surface detail for what is added next where a part does not say (TEXCOORD1: kind, grain direction)
            public const byte SurfaceBark = 1, SurfaceWood = 2, SurfaceRock = 3, SurfaceLitter = 4, SurfaceMoss = 5, SurfaceStraw = 6, SurfaceEarth = 7, SurfaceDaub = 8, SurfaceThatch = 9, SurfaceLeafThatch = 10, SurfacePalm = 11, SurfaceWicker = 12, SurfacePole = 13, SurfaceHide = 14;
            public byte surface;
            public List<Vector4> uv1;
            void PadUV1(int to) { uv1 ??= Take(ref spareUv1); while (uv1.Count < to) uv1.Add(Vector4.zero); }

            // pooling (Rent): a builder whose lists keep their capacity from the last build, so building a mesh doesn't
            // grow fresh lists (garbage) each time. The optional uv lists go back to null (a mesh only has the channels
            // its build wrote), their storage kept aside for the next build that writes them.
            [System.ThreadStatic] static MeshBuilder[] pool;
            List<Vector4> spareUv, spareUv1, spareUv2;
            List<Vector4> Take(ref List<Vector4> spare)
            {
                var l = spare ?? new List<Vector4>(v.Count + 1024); spare = null;
                return l;
            }

            /// <summary>This thread's builder number `slot`, emptied: only for a build turned into its mesh (ToMesh) before the
            /// next Rent of the same slot on this thread.</summary>
            public static MeshBuilder Rent(int slot)
            {
                pool ??= new MeshBuilder[4];
                var b = pool[slot] ??= new MeshBuilder();
                b.v.Clear(); b.n.Clear(); b.c.Clear(); b.t.Clear();
                b.glow = 0f; b.surface = 0; b.contact = 0f; b.contactH = 0.12f; b.topLift = 0f; b.tint2 = default;
                if (b.uv != null) { b.uv.Clear(); b.spareUv = b.uv; b.uv = null; }
                if (b.uv1 != null) { b.uv1.Clear(); b.spareUv1 = b.uv1; b.uv1 = null; }
                if (b.uv2 != null) { b.uv2.Clear(); b.spareUv2 = b.uv2; b.uv2 = null; }
                return b;
            }

            /// <summary>Write the surface kind and grain (plant space) of the vertices added since b0 (from prim p).</summary>
            void SurfaceData(Prim p, Matrix4x4 m, int b0)
            {
                bool own = p.IsPart && p.mat != null && v.Count - b0 == p.v.Length;
                if (surface == 0 && !own) return;
                PadUV1(b0);
                var axes = own || (p.IsPart && v.Count - b0 == p.v.Length) ? p.Axes() : null;
                var up = m.MultiplyVector(Vector3.up).normalized;
                for (int i = b0; i < v.Count; i++)
                {
                    int src = i - b0;
                    byte k = own && p.mat[src] != 0 ? p.mat[src] : surface;
                    var a = axes != null ? m.MultiplyVector(axes[src]).normalized : up;
                    if (k == SurfaceThatch || k == SurfaceLeafThatch)
                    {   // thatch is laid down the slope: its grain runs from the ridge to the eave, whatever the piece's shape
                        var nn = n[i]; var d = up - nn * Vector3.Dot(up, nn);
                        a = d.sqrMagnitude > 1e-4f ? d.normalized : a;
                    }
                    uv1.Add(k == 0 ? Vector4.zero : new Vector4(k, a.x, a.y, a.z));
                }
            }

            // authored parts set on the ground (EvoGroundCover): a soft dark band where they meet it (contact: how dark,
            // 0..1; over the lowest contactH metres, or less of a small part) and a lift toward the top (topLift), a
            // smooth gradient in place of stepped colour bands (Inspo/STYLE.md: contact darkening, gradients not fills)
            public float contact, contactH = 0.12f, topLift;
            public Color tint2;                      // parts: the colour for their second tint channel (bark); a = 0: use the main colour

            /// <summary>Add a primitive flat-shaded (low poly): every triangle gets its own vertices,
            /// its face normal and one colour. wobble pushes the corners around so no two copies look alike.</summary>
            public void Add(Prim p, Matrix4x4 m, Color col, System.Random rng, float jitter = 0.06f, float wobble = 0f)
            {
                if (p.IsPart) { AddPart(p, m, col, rng, jitter); return; }
                int sb0 = v.Count;
                AddPrim(p, m, col, rng, jitter, wobble);
                SurfaceData(p, m, sb0);
                EmergeData(p, m, sb0);
            }

            /// <summary>Growth data (TEXCOORD2, EvoVertexLit _EVO_FOLIAGE): xyz the point (object space) a vertex grows
            /// out of, w the share of its plant's growth (_EvoGrow) at which it starts to (0: always there). Null until a
            /// prim with emerge data is added.</summary>
            public List<Vector4> uv2;
            /// <summary>Added to w so the shader knows this is growth data (EvoVertexLit EvoEmerge), not some other mesh's UV2.</summary>
            public const float EmergeTag = 16f;
            void PadUV2(int to) { uv2 ??= Take(ref spareUv2); while (uv2.Count < to) uv2.Add(Vector4.zero); }
            void EmergeData(Prim p, Matrix4x4 m, int b0)
            {
                bool own = p.emerge != null && v.Count - b0 == p.emerge.Length;
                if (!own) { if (uv2 != null) PadUV2(v.Count); return; }
                PadUV2(b0);
                for (int i = 0; i < p.emerge.Length; i++)
                {
                    var e = p.emerge[i];
                    var q = m.MultiplyPoint3x4(new Vector3(e.x, e.y, e.z));
                    uv2.Add(new Vector4(q.x, q.y, q.z, e.w + EmergeTag));
                }
            }

            void AddPrim(Prim p, Matrix4x4 m, Color col, System.Random rng, float jitter, float wobble)
            {
                var w = new Vector3[p.v.Length];
                for (int i = 0; i < p.v.Length; i++)
                {
                    var q = p.v[i];
                    if (wobble > 0) q += new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * (2 * wobble);
                    w[i] = m.MultiplyPoint3x4(q);
                }
                if (p.smooth)
                {
                    // the soft style (foliage clumps, trunks): shared corners, averaged normals, and a painted gradient
                    // from a shaded underside to a sunlit top
                    var nrm = new Vector3[w.Length];
                    for (int i = 0; i < p.t.Length; i += 3)
                    {
                        var fn = Vector3.Cross(w[p.t[i + 1]] - w[p.t[i]], w[p.t[i + 2]] - w[p.t[i]]);
                        nrm[p.t[i]] += fn; nrm[p.t[i + 1]] += fn; nrm[p.t[i + 2]] += fn;
                    }
                    float k0 = 1 + (float)(rng.NextDouble() - 0.5) * 2 * jitter;
                    int b0 = v.Count;
                    for (int i = 0; i < w.Length; i++)
                    {
                        float up01 = Mathf.Clamp01(p.v[i].y * 0.5f + 0.5f);
                        var vc = col * (k0 * (0.8f + 0.26f * up01)); vc.a = glow;
                        v.Add(w[i]); n.Add(nrm[i].normalized); c.Add((Color32)vc);
                    }
                    for (int i = 0; i < p.t.Length; i++) t.Add(b0 + p.t[i]);
                    return;
                }
                for (int i = 0; i < p.t.Length; i += 3)
                {
                    Vector3 a = w[p.t[i]], b = w[p.t[i + 1]], cc = w[p.t[i + 2]];
                    var nn = Vector3.Cross(b - a, cc - a).normalized;
                    float k = 1 + (float)(rng.NextDouble() - 0.5) * 2 * jitter;
                    var fc = col * k; fc.a = glow;
                    Color32 c32 = fc;
                    int b0 = v.Count;
                    v.Add(a); v.Add(b); v.Add(cc);
                    n.Add(nn); n.Add(nn); n.Add(nn);
                    c.Add(c32); c.Add(c32); c.Add(c32);
                    t.Add(b0); t.Add(b0 + 1); t.Add(b0 + 2);
                }
            }

            /// <summary>Add an authored part (EvoParts): its own normals and palette colours. Tinted surfaces (leaves,
            /// grass, bark, fruit) take col (unless col.a is 0: EvoParts.Own) times their painted shade; a gentle
            /// gradient darkens the base so it sits in the ground; glow is the larger of the part's own and the builder's.</summary>
            public void AddPart(Prim p, Matrix4x4 m, Color col, System.Random rng, float jitter = 0.04f)
            {
                var nm = m.inverse.transpose;
                bool tint = col.a > 0f;
                float k0 = 1 + (float)(rng.NextDouble() - 0.5) * 2 * jitter, span = Mathf.Max(1e-4f, p.y1 - p.y0);
                int b0 = v.Count;
                for (int i = 0; i < p.v.Length; i++)
                {
                    float up01 = (p.v[i].y - p.y0) / span;
                    var tc = p.ch != null && p.ch[i] == 1 && tint2.a > 0f ? tint2 : col;
                    Color vc = tint && p.tint[i] >= 0f ? tc * p.tint[i] : p.c[i];
                    vc *= k0 * (0.9f + 0.12f * up01);
                    if (contact > 0f || topLift > 0f)
                    {
                        float y = m.MultiplyPoint3x4(p.v[i]).y - m.MultiplyPoint3x4(new Vector3(0f, p.y0, 0f)).y;
                        float hh = Mathf.Min(contactH, 0.45f * span * m.lossyScale.y), e = Mathf.Clamp01(y / Mathf.Max(1e-4f, hh));
                        vc *= Mathf.Lerp(1f - contact, 1f, e * e * (3f - 2f * e)) * (1f + topLift * up01);
                    }
                    vc.a = Mathf.Max(glow, p.glow[i]);
                    v.Add(m.MultiplyPoint3x4(p.v[i])); n.Add(nm.MultiplyVector(p.n[i]).normalized); c.Add((Color32)vc);
                }
                for (int i = 0; i < p.t.Length; i++) t.Add(b0 + p.t[i]);
                SurfaceData(p, m, b0);
                EmergeData(p, m, b0);
            }

            /// <summary>Per-vertex foliage data (TEXCOORD0, EvoVertexLit _EVO_FOLIAGE): on a leaf card xy its corner (-1..1), z its
            /// size (0: not a card), w a random; elsewhere x 0.3 marks a crown's core. Null until foliage is added;
            /// everything added before or after gets zeros.</summary>
            public List<Vector4> uv;
            void PadUV() { uv ??= Take(ref spareUv); while (uv.Count < v.Count) uv.Add(Vector4.zero); }

            /// <summary>Fill a crown piece (m maps the unit sphere onto it) with painterly leaf cards: the shader turns each
            /// to face the viewer and cuts it into a scalloped, brushed clump of leaves (Inspo/STYLE.md, the painted tree).
            /// They crowd toward the surface, and every card takes the crown's own normal where it sits, so the piece
            /// shades as one soft ball (lime in the sun, deep and cool away from it) with a feathery outline. The cards are
            /// brighter than the piece's colour (bright) and lighter toward its top. sizeK: a card's half-width as a share
            /// of the piece's mean radius.</summary>
            public void AddLeafCards(Matrix4x4 m, Color col, System.Random rng, int cards, float sizeK = 0.42f, float bright = 1.4f, bool cone = false,
                                     float kind = 0f, Color accent = default, float accentShare = 0f, float accentKind = 0f)
            {
                PadUV();
                var nm = m.inverse.transpose;
                Vector3 ax = m.GetColumn(0), ay = m.GetColumn(1), az = m.GetColumn(2);
                float avgR = (ax.magnitude + ay.magnitude + az.magnitude) / 3f;
                var up = ay.normalized;
                float R() => (float)rng.NextDouble();
                for (int q = 0; q < cards; q++)
                {
                    // spread evenly over directions (a golden spiral), crowding toward the surface
                    float y = 1f - 2f * (q + 0.5f) / cards, rr = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)), a = q * 2.39996f;
                    var u = (new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr) + new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * 0.25f).normalized;
                    float depth = 1f - 0.45f * R() * R();
                    var P = m.MultiplyPoint3x4(u * depth * 0.97f);
                    var N = nm.MultiplyVector(u).normalized;
                    if (cone)
                    {   // a conifer tier (unit cone: base ring radius 1 at y 0, tip at y 1): over its sloping side, more
                        // toward the wide base, the normal leaning out and up off the slope
                        float hh = 1f - Mathf.Sqrt((q + 0.5f) / cards);
                        var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        P = m.MultiplyPoint3x4(d * (1f - hh) * depth * 0.95f + Vector3.up * (hh * 0.95f));
                        N = nm.MultiplyVector(d + Vector3.up * 0.7f).normalized;
                    }
                    float size = sizeK * avgR * (0.8f + 0.4f * R()), rnd = R();
                    float lift = 0.78f + 0.36f * (Vector3.Dot(N, up) * 0.5f + 0.5f), val = (0.9f + 0.2f * R()) * (0.85f + 0.15f * depth);
                    // (some of the upper cards are flowers: the accent colour and their own cut)
                    bool flower = accentShare > 0f && u.y > 0.15f && R() < accentShare;
                    var cc = (flower ? accent : col) * (bright * lift * val); cc.a = glow;     // alpha is glow (as on every other prim): not the colour's
                    int i0 = v.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        v.Add(P); n.Add(N); c.Add(cc);
                        uv.Add(new Vector4(k < 2 ? -1f : 1f, k == 1 || k == 2 ? 1f : -1f, size, rnd + (flower ? accentKind : kind)));
                    }
                    t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3);
                }
            }

            /// <summary>Willow withies hung from a crown ellipsoid (m): long thin cards that EvoVertexLit drops straight down
            /// from their point and draws as a stem with narrow leaves (uv w = 4 + random). weep 0..1: how long. None
            /// reaches the ground (the plant's base, y 0).</summary>
            public void AddStrands(Matrix4x4 m, Color col, System.Random rng, int count, float bright, float weep)
            {
                PadUV();
                var nm = m.inverse.transpose;
                float wide = (((Vector3)m.GetColumn(0)).magnitude + ((Vector3)m.GetColumn(2)).magnitude) / 2f;
                float R() => (float)rng.NextDouble();
                for (int q = 0; q < count; q++)
                {
                    // from the crown's sides and shoulders (a golden spiral)
                    float y = 1f - 1.45f * (q + 0.5f) / count, rr = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)), a = q * 2.39996f;
                    var u = new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
                    var P = m.MultiplyPoint3x4(u * (0.8f + 0.25f * R()));
                    var N = nm.MultiplyVector(new Vector3(u.x, 0.25f + 0.5f * Mathf.Max(0f, u.y), u.z)).normalized;
                    float len = Mathf.Min(wide * (0.8f + 0.9f * R()) * (0.5f + 0.7f * weep), P.y - 0.2f);
                    if (len < 0.3f) continue;
                    var cc = col * (bright * (0.86f + 0.3f * R())); cc.a = glow;
                    float size = Mathf.Min(len / 14f, wide * 0.09f), rnd = 4f + R() * 0.99f;
                    float tall = len / (14f * size);                  // its length in the shader's 14 half-widths
                    int i0 = v.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        v.Add(P); n.Add(N); c.Add(cc);
                        uv.Add(new Vector4(k < 2 ? -1f : 1f, (k == 1 || k == 2 ? 1f : 0f) * tall, size, rnd));
                    }
                    t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2);   // (hung downward: wound the other way)
                    // the shader moves the corners, so a point at the strand's end keeps the mesh bounds round it
                    v.Add(P - Vector3.up * len); n.Add(N); c.Add(cc); uv.Add(Vector4.zero);
                    t.Add(i0 + 4); t.Add(i0 + 4); t.Add(i0 + 4);
                }
            }

            /// <summary>One laid leaf card at P on a surface with normal N (EvoVertexLit's laid cards: it lies along the surface,
            /// pointing down its slope, its tip lifted, a few big leaves): for a leaf-thatched roof. size is its half-width.</summary>
            public void AddLaidLeaf(Vector3 P, Vector3 N, Color col, float size, float rnd)
            {
                PadUV();
                var cc = col; cc.a = glow;
                int i0 = v.Count;
                for (int k = 0; k < 4; k++)
                {
                    v.Add(P); n.Add(N); c.Add(cc);
                    uv.Add(new Vector4(k < 2 ? -1f : 1f, k == 1 || k == 2 ? 1f : -1f, size, 2f + rnd));
                }
                t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3);
            }

            /// <summary>Mark the vertices added since index `from` with foliage data (a crown's core: x 0.3).</summary>
            public void MarkUV(int from, Vector4 d) { PadUV(); for (int i = from; i < uv.Count; i++) uv[i] = d; }

            /// <summary>The geometry as plain arrays (any thread), to be made a Mesh on the main thread (BuiltArrays.ToMesh):
            /// the same mesh ToMesh makes.</summary>
            public BuiltArrays Snapshot()
            {
                var a = new BuiltArrays { v = v.ToArray(), n = n.ToArray(), c = c.ToArray(), t = t.ToArray() };
                if (uv != null) { PadUV(); a.uv = uv.ToArray(); }
                if (uv1 != null) { PadUV1(v.Count); a.uv1 = uv1.ToArray(); }
                if (uv2 != null) { PadUV2(v.Count); a.uv2 = uv2.ToArray(); }
                return a;
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetColors(c);
                if (uv != null) { PadUV(); m.SetUVs(0, uv); }
                if (uv1 != null) { PadUV1(v.Count); m.SetUVs(1, uv1); }
                if (uv2 != null) { PadUV2(v.Count); m.SetUVs(2, uv2); }
                m.SetTriangles(t, 0); m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>Static scenery: grass tufts, pebbles and boulders, kept off any ground the streams ever cover.</summary>
        Mesh BuildDecorMesh()
        {
            var mb = new MeshBuilder();
            var rng = new System.Random(7);
            var gem = Prim.Icosphere(0);
            var blade = Prim.Cone(3);
            var wettest = data.WaterMax();
            // scattered grass tufts, pebbles and the odd boulder so the ground isn't bare
            for (int q = 0; q < 6000; q++)
            {
                float x = (float)rng.NextDouble() * W, y = (float)rng.NextDouble() * W, g = Height(x, y);
                if (g < 0.5f || data.WaterSd(wettest, x, y) > -3f) continue;
                if (q % 40 == 0)
                {
                    float s = 0.6f + 1.4f * (float)rng.NextDouble();
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(x, g + 0.15f * s, y), Quaternion.Euler(q * 13, q * 7, q * 3), new Vector3(1.1f, 0.7f, 0.9f) * s), RockCol, rng, 0.12f, 0.25f);
                }
                else if (q % 5 == 0)
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(x, g, y), Quaternion.Euler(q, q * 3, 0), new Vector3(0.3f, 0.16f, 0.26f)), EvoPalette.Get(7), rng, 0.15f, 0.2f);
                else
                    for (int b = 0; b < 3; b++)
                        mb.Add(blade, Matrix4x4.TRS(new Vector3(x + b * 0.12f, g, y + (b % 2) * 0.1f), Quaternion.Euler((b - 1) * 18f, q * 7f, 0), new Vector3(0.08f, 0.45f + 0.2f * b, 0.08f)), EvoPalette.Get(30), rng, 0.2f);
            }
            return mb.ToMesh("Evo Scenery (low poly)");
        }
    }

    /// <summary>Simple procedural shapes (unit size) used to build plants.</summary>
    public sealed class Prim
    {
        /// <summary>A shallow copy: swap one array (say its tint) without touching the shared part.</summary>
        public Prim Clone() => (Prim)MemberwiseClone();
        public Vector3[] v, n;
        public int[] t;
        public bool smooth;          // shade softly (shared corners) instead of as flat facets
        // authored parts (EvoParts): their own palette colour per vertex, the tint shade (>= 0: takes the colour the
        // builder passes, times this; < 0: keeps its own colour), own glow, and the height range for the gradient
        public Color[] c;
        public float[] tint, glow;
        public byte[] ch;            // tint channel per vertex: 0 the builder's colour, 1 its second colour (bark on a leafy part)
        public float y0, y1;
        public Vector3 reach = Vector3.right;   // which way a directional part (leaf, root, runner) points, flat on the ground
        public bool IsPart => c != null;
        // surface detail (EvoVertexLit _EVO_FOLIAGE): what each vertex is (MeshBuilder.Surface* kinds, 0: plain) and the
        // way its grain runs (along a branch, log or twig); null: none / worked out from the mesh (Axes)
        public byte[] mat;
        public Vector3[] ax;
        /// <summary>Per vertex (null: none): xyz the point it grows out of, w the share of the plant's growth at which it
        /// starts to (MeshBuilder.uv2); for features that grow in as an L-tree grows (thorns, aerial roots).</summary>
        public Vector4[] emerge;

        /// <summary>Per vertex, the way the surface's grain runs: the longest direction of the connected piece it belongs to
        /// (a log, a stub, each twig of a bundle: pieces are joined, not welded), laid flat on the surface.</summary>
        public Vector3[] Axes()
        {
            if (ax != null) return ax;
            // pieces: union-find over the triangles, with corners at the same spot counted as one (split normals)
            var parent = new int[v.Length];
            for (int i = 0; i < v.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            for (int k = 0; k + 2 < t.Length; k += 3) { Join(t[k], t[k + 1]); Join(t[k], t[k + 2]); }
            var same = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                var key = new Vector3Int(Mathf.RoundToInt(v[i].x * 2000f), Mathf.RoundToInt(v[i].y * 2000f), Mathf.RoundToInt(v[i].z * 2000f));
                if (same.TryGetValue(key, out int o)) Join(i, o); else same[key] = i;
            }
            // each piece's spread, and its longest direction (power iteration)
            var sums = new Dictionary<int, (Vector3 s, int n)>();
            for (int i = 0; i < v.Length; i++) { int r = Find(i); sums.TryGetValue(r, out var a); sums[r] = (a.s + v[i], a.n + 1); }
            var cov = new Dictionary<int, float[]>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(i); var (ss, nn) = sums[r]; var d = v[i] - ss / nn;
                if (!cov.TryGetValue(r, out var c6)) cov[r] = c6 = new float[6];
                c6[0] += d.x * d.x; c6[1] += d.x * d.y; c6[2] += d.x * d.z; c6[3] += d.y * d.y; c6[4] += d.y * d.z; c6[5] += d.z * d.z;
            }
            var lng = new Dictionary<int, Vector3>();
            foreach (var kv in cov)
            {
                var c6 = kv.Value; var x = new Vector3(0.3f, 1f, 0.2f);
                for (int it = 0; it < 16; it++)
                    x = new Vector3(c6[0] * x.x + c6[1] * x.y + c6[2] * x.z, c6[1] * x.x + c6[3] * x.y + c6[4] * x.z, c6[2] * x.x + c6[4] * x.y + c6[5] * x.z).normalized;
                lng[kv.Key] = x.sqrMagnitude > 0.5f ? x : Vector3.up;
            }
            ax = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var l = lng[Find(i)];
                var d = l - n[i] * Vector3.Dot(l, n[i]);
                ax[i] = d.sqrMagnitude > 1e-4f ? d.normalized : l;
            }
            return ax;
        }

        public Prim Smooth() { smooth = true; return this; }

        public static Prim Icosphere(int subdiv)
        {
            float p = (1 + Mathf.Sqrt(5)) / 2;
            var verts = new List<Vector3>
            {
                new Vector3(-1, p, 0), new Vector3(1, p, 0), new Vector3(-1, -p, 0), new Vector3(1, -p, 0),
                new Vector3(0, -1, p), new Vector3(0, 1, p), new Vector3(0, -1, -p), new Vector3(0, 1, -p),
                new Vector3(p, 0, -1), new Vector3(p, 0, 1), new Vector3(-p, 0, -1), new Vector3(-p, 0, 1),
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
            var tris = new List<int> { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                                       3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            for (int s = 0; s < subdiv; s++)
            {
                var mid = new Dictionary<long, int>();
                var nt = new List<int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int m)) return m;
                    verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                    mid[key] = verts.Count - 1;
                    return verts.Count - 1;
                }
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    nt.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                tris = nt;
            }
            return new Prim { v = verts.ToArray(), n = verts.ToArray(), t = tris.ToArray() };
        }

        public static Prim Cylinder(int seg)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(d + Vector3.down); n.Add(d);
                v.Add(d + Vector3.up); n.Add(d);
            }
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2;
                t.AddRange(new[] { a, a + 1, a + 2, a + 2, a + 1, a + 3 });
            }
            return new Prim { v = v.ToArray(), n = n.ToArray(), t = t.ToArray() };
        }

        public static Prim Cone(int seg)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(d); n.Add((d + Vector3.up * 0.4f).normalized);
            }
            v.Add(Vector3.up); n.Add(Vector3.up);
            for (int i = 0; i < seg; i++) t.AddRange(new[] { i, seg, (i + 1) % seg });
            return new Prim { v = v.ToArray(), n = n.ToArray(), t = t.ToArray() };
        }
    }
}
