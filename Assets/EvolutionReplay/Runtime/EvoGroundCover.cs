using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Planet: the living floor around the camera when it is near the ground.
    ///
    /// An alien flora that changes with the climate: grass, moss cushions, curled fronds and puffballs in temperate
    /// country; glowing-tipped reed tubes by the water; bladder pods and spiny nubs in the dry belt; frost lichen in the
    /// cold; crystal clusters on the heights; coral in the shallows and glowing algae along the shore. Under the trees,
    /// the litter of a real wood: leaves, sticks, mushrooms, mossy logs. Plants, lichen, algae and crystals glow softly
    /// at night (the plant material's night-only glow).
    ///
    /// And the ground remembers the sim (EvoGroundMemory): worn trails where the herds walk, grazed stubble round
    /// stripped plants, bones and darkened earth at fresh kills and a ring of mushrooms there later, mounds where
    /// diggers burrow, seedlings sprouting along the routes animals carry seeds on.
    ///
    /// Placed on a fine cube-map lattice (fixed on the planet, so nothing pops or shuffles as the camera moves), built in
    /// tiles that are kept while the camera stays near (a few rebuilt each frame, those in view first). What is drawn
    /// reaches out from the camera, not from the point it looks at, so the ground just in front of the lens is never
    /// bare; it thins out and shrinks with distance instead of stopping at a line, and tiles out of view are skipped.</summary>
    public sealed partial class EvoGroundCover
    {
        enum P
        {
            GrassLush, GrassMeadow, GrassDry, Stubble, FlowersLight, FlowersWarm, Frond, Reeds,           // sway
            Moss, Puffballs, Bladders, Nubs, Lichen, Crystals, Coral, Algae,
            Twigs, Leaves, Pebbles, Stone, Log, Mushrooms, MushroomRing, Bones, Trail, Mound, Sprout,
            Shrub, TallGrass, Dandelion, Ore, Branch,                                                      // authored parts only
            Scree, Cushion, Tussock,                                                                       // the heights
            Shells, Driftwood, DuneGrass,                                                                  // beaches
            SnowRock, IceShards, FrostTuft,                                                                // snow
            Bedding, Eggshell, Down,                                                                       // a nesting ground
            Kelp, SeaGrass, SeaFan, Anemone,                                                               // under the water
            Count
        }
        /// <summary>Things that lie on the ground (stones, wood, litter, bones, shells, crystals, bedding): turned to the
        /// slope. Plants and foliage stand up straight.</summary>
        static bool Tilts(P p) => p == P.Crystals || p == P.Twigs || p == P.Leaves || p == P.Pebbles || p == P.Stone || p == P.Log
            || p == P.Bones || p == P.Trail || p == P.Mound || p == P.Ore || p == P.Branch || p == P.Scree || p == P.Shells
            || p == P.Driftwood || p == P.SnowRock || p == P.IceShards || p == P.Bedding || p == P.Eggshell || p == P.Down;
        Quaternion Orient(P kind, Vector3 p, Quaternion upright) => Tilts(kind) ? world.Tilt(p) * upright : upright;

        // trampled ground: nothing grows or lies within these of a nest (laid on the ground) or a home / colony site
        readonly List<(Vector3 p, float r2)> cleared = new List<(Vector3, float)>();
        /// <summary>Homes and colonies (set by EvoReplayDirector): centre and radius. Nothing grows there (no grass, flowers,
        /// moss, shrubs, mushrooms); what lies on the ground (stones, twigs, bedding, eggshell) stays.</summary>
        public readonly List<(Vector3 p, float r)> sites = new List<(Vector3, float)>();
        /// <summary>Where the fallen wood (logs, branches, twigs) was cleared away (the player's camp): none grows back there.</summary>
        public readonly List<(Vector3 p, float r)> woodFree = new List<(Vector3, float)>();
        readonly List<(Vector3 p, float r2)> woodBare = new List<(Vector3, float)>();
        bool WoodBare(Vector3 p) { foreach (var c in woodBare) if ((c.p - p).sqrMagnitude < c.r2) return true; return false; }
        static bool Wood(P p) => p == P.Log || p == P.Branch || p == P.Twigs;
        readonly List<(Vector3 p, float r2)> bare = new List<(Vector3, float)>();
        bool Bare(Vector3 p)
        {
            foreach (var c in bare) if ((c.p - p).sqrMagnitude < c.r2) return true;
            return false;
        }
        bool Cleared(Vector3 p)
        {
            foreach (var c in cleared) if ((c.p - p).sqrMagnitude < c.r2) return true;
            return false;
        }

        static bool Sways(P p) => p <= P.Reeds || p == P.Sprout || p == P.TallGrass || p == P.Dandelion || p == P.Tussock || p == P.DuneGrass
                                  || p == P.Kelp || p == P.SeaGrass || p == P.Anemone;
        static bool Shadows(P p) => p == P.Stone || p == P.Log || p == P.Crystals || p == P.Mound || p == P.Bones || p == P.Ore || p == P.Shrub || p == P.Branch
                                    || p == P.Driftwood || p == P.SnowRock || p == P.IceShards;

        /// <summary>Use the authored parts (EvoParts, made in Blender with the palette) in place of the primitive
        /// protos: grass clumps tinted by climate, flowers, fronds, reeds, bladder pods, mushrooms, stones, logs, twigs,
        /// litter, crystals and coral; scree, cushion moss and tussock on the heights; shells, driftwood and dune grass on
        /// the beaches; snow-capped rocks, ice shards and frozen straw in the snow. Kinds with two variants alternate by position. Puffballs, nubs, lichen, sprouts, bones,
        /// burrow mounds, bedding, eggshell and down are soft-CG parts too; algae and trails stay procedural; dandelions are dropped.</summary>
        public void UseParts(EvoParts parts)
        {
            var rng = new System.Random(99);
            var own = EvoParts.Own; var one = Vector3.one;
            Mesh One(string name, Color col, Vector3 scale)
            {
                var part = parts.Get(name); if (part == null) return null;
                var mb = new EvoWorld.MeshBuilder { contact = 0.5f, topLift = 0.12f };   // the soft CG gradient, darkest where it meets the ground
                mb.Add(part, Matrix4x4.Scale(scale), col, rng, 0.04f);
                return mb.ToMesh("Evo Cover " + name);
            }
            void Set(P kind, Mesh a, Mesh b = null) { if (a == null || CgGrass(kind)) return; protos[(int)kind] = a; protos2[(int)kind] = b; }
            Set(P.GrassLush, One("Grass_A", GrassLushCol, one), One("Grass_B", GrassLushCol, new Vector3(1.1f, 1.15f, 1.1f)));
            Set(P.GrassMeadow, One("Grass_B", GrassMeadowCol, one), One("Grass_A", GrassMeadowCol, new Vector3(1f, 0.8f, 1f)));
            Set(P.GrassDry, One("Grass_C", GrassDryCol, one));
            Set(P.Stubble, One("Grass_B", StubbleCol, new Vector3(1.2f, 0.3f, 1.2f)));                      // grazed short
            Set(P.TallGrass, One("Grass_A", GrassLushCol, new Vector3(1.3f, 1.8f, 1.3f)));
            Set(P.FlowersLight, One("Flowers_A", own, one));
            Set(P.FlowersWarm, One("Flowers_B", own, one));
            Set(P.Frond, One("Fronds", own, one));
            Set(P.Reeds, One("Reeds", own, one));
            Set(P.Bladders, One("BladderPods", own, one));
            Set(P.Crystals, One("Crystals_A", own, one));
            Set(P.Ore, One("Crystals_B", own, one));                                                        // amber ore
            Set(P.Coral, One("Coral_A", own, one), One("Coral_B", own, one));
            Set(P.Twigs, One("Twigs_A", own, one), One("Twigs_B", own, one));
            Set(P.Branch, One("Twigs_B", own, one * 1.6f));
            Set(P.Leaves, One("Litter_A", own, one), One("Litter_B", own, one));
            Set(P.Pebbles, One("Stone_Small", own, one));
            Set(P.Stone, One("Stone_Large", own, one), One("Stone_Medium", own, one * 1.3f));
            Set(P.Log, One("Log_A", own, one), One("Log_B", own, one));
            Set(P.Mushrooms, One("Mushrooms_A", own, one), One("Mushrooms_B", own, one));
            Set(P.Shrub, One("Shrublet", ShrubCol, one * 1.2f) ?? One("Bush_C_Far", ShrubCol, one * 0.3f));
            Set(P.Moss, One("MossMound", own, one), One("MossMound", own, new Vector3(0.75f, 0.85f, 0.75f)));
            Set(P.Puffballs, One("Puffballs", own, one));
            Set(P.Nubs, One("Nubs", own, one));
            Set(P.Lichen, One("LichenPlates", own, one), One("LichenPlates", own, new Vector3(0.8f, 1f, 0.8f)));
            Set(P.Sprout, One("Sprout", own, one));
            Set(P.Bones, One("Bones", own, one));
            Set(P.Mound, One("BurrowMound", own, one));
            Set(P.Bedding, One("Bedding", own, one));
            Set(P.Eggshell, One("Eggshell", own, one));
            Set(P.Down, One("Down", own, one));
            // the heights, the beaches and the snow (EvoGroundBiomes.glb)
            Set(P.Scree, One("Scree", own, one), One("Scree", own, new Vector3(1.3f, 1.1f, 1.3f)));
            Set(P.Cushion, One("AlpineCushion", own, one));
            Set(P.Tussock, One("Tussock", TussockCol, one));
            Set(P.Shells, One("Shells", own, one));
            Set(P.Driftwood, One("Driftwood", own, one));
            Set(P.DuneGrass, One("DuneGrass", DuneCol, one));
            Set(P.SnowRock, One("SnowRock", own, one), One("SnowRock", own, new Vector3(1.4f, 1.2f, 1.4f)));
            Set(P.IceShards, One("IceShards", own, one));
            Set(P.FrostTuft, One("FrostTuft", own, one));
            var ringA = parts.Get("Mushrooms_A"); var ringB = parts.Get("Mushrooms_B");
            if (ringA != null && ringB != null)
            {
                // a fairy ring where something died: clusters round the spot, the odd glowing one
                var mb = new EvoWorld.MeshBuilder();
                for (int q = 0; q < 7; q++)
                {
                    float a = q / 7f * Mathf.PI * 2 + (float)rng.NextDouble() * 0.4f, d = 0.7f * (0.85f + 0.3f * (float)rng.NextDouble());
                    mb.Add(q % 3 == 2 ? ringB : ringA, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * d, 0, Mathf.Sin(a) * d), Quaternion.Euler(0, q * 77f, 0), Vector3.one * (0.9f + 0.4f * (float)rng.NextDouble())), own, rng, 0.04f);
                }
                protos[(int)P.MushroomRing] = mb.ToMesh("Evo Cover Mushroom Ring");
            }
            tiles.Clear(); gatheredR = -1f;                                   // rebuild with them
        }

        // climate tints for grass (palette entries; the parts keep their painted light and shade)
        static readonly Color GrassLushCol = EvoPalette.Get(30), GrassMeadowCol = EvoPalette.Get(36), GrassDryCol = EvoPalette.Get(26),
                              StubbleCol = EvoPalette.Get(25), ShrubCol = EvoPalette.Get(36),   // shrubs: a muted deep green under the yellow-green lawn
                              TussockCol = EvoPalette.Get(37), DuneCol = EvoPalette.Get(38);
        // the CG grass's base colours (sRGB; the shader adds the root-to-tip gradient and leans the hue toward the woods)
        // (the lawn's narrow yellow-green: Inspo/STYLE.md section 6; EvoGrass.hlsl EvoGrassBase matches these)
        static readonly Color CgLushCol = new Color(0.5f, 0.72f, 0.2f), CgMeadowCol = new Color(0.6f, 0.74f, 0.24f),
                              CgDryCol = new Color(0.72f, 0.7f, 0.32f), CgTussockCol = new Color(0.66f, 0.68f, 0.36f);

        /// <summary>Into the tile being built. Two variants of a kind alternate by where they stand.</summary>
        void Add(P kind, Matrix4x4 m)
        {
            int k = (int)kind;
            if (taken.Count > 0 && Pickable(kind) && taken.Contains(SpotKey(m.GetColumn(3)))) return;   // picked up by the player
            bool alt = protos2[k] != null && (Mathf.FloorToInt(m.m03 * 7.3f + m.m13 * 3.1f + m.m23 * 5.7f) & 1) == 1;
            int slot = k * 2 + (alt ? 1 : 0);
            var t = building;
            (t.mats[slot] ??= new List<Matrix4x4>(32)).Add(m);
            (t.ranks[slot] ??= new List<float>(32)).Add(buildRank);
            t.count++;
        }
        bool Has(P kind) => protos[(int)kind] != null;

        readonly ReplayData data;
        readonly EvoWorld world;
        public readonly EvoGroundMemory memory;
        readonly Mesh[] protos = new Mesh[(int)P.Count], protos2 = new Mesh[(int)P.Count];
        readonly Mesh[] protosFar = new Mesh[(int)P.Count], protosFar2 = new Mesh[(int)P.Count];   // CG grass past LodDist: the same in a few broad blades
        /// <summary>CG grass past this from the camera is drawn with its far mesh.</summary>
        public float LodDist = 18f;
        static readonly int PushId = Shader.PropertyToID("_EvoGrassPush"), PushDirId = Shader.PropertyToID("_EvoGrassPushDir"), PushCountId = Shader.PropertyToID("_EvoGrassPushCount");
        readonly Vector4[] pushers = new Vector4[16], pushDirs = new Vector4[16];
        readonly List<(float d2, Vector4 p, Vector3 dir)> pushPick = new List<(float, Vector4, Vector3)>();
        /// <summary>Pushers of its own (stills, tests): at = xyz where, w radius; dir = which way it travels. Always among
        /// those sent.</summary>
        public readonly List<(Vector4 at, Vector3 dir)> extraPushers = new List<(Vector4, Vector3)>();
        /// <summary>The grass bends under the animals nearest the camera (up to 16, within 40 m; the shader's
        /// _EvoGrassPush), always forward, the way each travels (or faces, standing): never back against it. Call
        /// before Draw each frame.</summary>
        /// bodyRadius: each species' body radius (the imprint is twice it; null or 0: `radius`).
        public void SetPushers(List<AnimalState> animals, Vector3 camPos, float radius = 0.75f, System.Func<int, float> bodyRadius = null)
        {
            pushPick.Clear();
            foreach (var x in extraPushers) pushPick.Add((0f, x.at, x.dir));
            foreach (var a in animals)
            {
                if (a.flying || a.burrowed) continue;
                float d2 = (a.p - camPos).sqrMagnitude;
                if (d2 >= 1600f) continue;
                EvoPlanet.Frame(a.p, out var east, out var north, out _);
                var dir = east * Mathf.Cos(a.moveHeading) + north * Mathf.Sin(a.moveHeading);
                float br = bodyRadius != null ? bodyRadius(a.species) : 0f;
                pushPick.Add((d2, new Vector4(a.p.x, a.p.y, a.p.z, br > 0f ? Mathf.Clamp(br * 2f, 0.6f, 4f) : radius), dir));
            }
            pushPick.Sort((x, y) => x.d2.CompareTo(y.d2));
            int n = Mathf.Min(pushers.Length, pushPick.Count);
            for (int i = 0; i < n; i++) { pushers[i] = pushPick[i].p; var dv = pushPick[i].dir; pushDirs[i] = new Vector4(dv.x, dv.y, dv.z, 0f); }
            Shader.SetGlobalVectorArray(PushId, pushers);
            Shader.SetGlobalVectorArray(PushDirId, pushDirs);
            Shader.SetGlobalFloat(PushCountId, n);
        }

        /// <summary>Stills (EvoCoverShots items): kinds laid out by hand (index into KindNames, where), drawn every Draw.</summary>
        public readonly List<(int kind, Matrix4x4 m)> showcase = new List<(int, Matrix4x4)>();
        public static readonly string[] KindNames = System.Enum.GetNames(typeof(P));
        /// <summary>A kind has a mesh, and isn't laid as lawn sheets.</summary>
        public bool Showable(int k) => k < (int)P.Count && protos[k] != null && !(grassMat != null && Lawn((P)k));
        public bool HasVariant(int k) => protos2[k] != null;

        /// <summary>Last frame: instances drawn, and of them grass clumps near / far (for profiling).</summary>
        public int drawnInstances, drawnGrassNear, drawnGrassFar;
        /// <summary>The soft CG grass (Evolution/Grass, EvoGrassMesh clumps); null: the older tufts on the plant material.</summary>
        readonly Material grassMat;
        bool CgGrass(P p) => grassMat != null && (p == P.GrassLush || p == P.GrassMeadow || p == P.GrassDry || p == P.TallGrass || p == P.Tussock
                                                  || p == P.Stubble || p == P.DuneGrass || p == P.FrostTuft);
        /// <summary>Drawn as sheets of tufts (one a ground cell), not lone clumps.</summary>
        static bool Lawn(P p) => p == P.GrassLush || p == P.GrassMeadow || p == P.GrassDry;
        readonly RenderParams[] rps = new RenderParams[(int)P.Count];
        static readonly Matrix4x4[] buf = new Matrix4x4[1023], bufFar = new Matrix4x4[1023];

        public float minReach = 32f;                      // drawn out to this far from the camera at least,
        public float reachPast = 20f;                     // and this far past the point the camera looks at
        public float maxReach = 91f;     // (all three cut 30% for frame rate, 2026-12-21: was 45/28/130)
        public float showBelow = 110f;                    // camera distance (to its target) under which it is drawn; fades out above 3/4 of it
        public float density = 1f;                        // 0..1: share of the lattice cells used (read when a tile is built)
        public float buildBudgetMs = 1.5f;
        readonly bool[] wasBuilt = new bool[64];                // tile building per frame (more when the view is bare)
        /// <summary>Build every tile in view at once (stills: nothing half-built in the picture).</summary>
        public bool synchronous;
        const int N = 560;                                // lattice cells per cube-face edge (about 0.9 units)
        const int TileCells = 16, Tiles = N / TileCells;  // a tile: 16 x 16 cells (about 14 m)
        const float StaleTicks = 400f;                    // the floor changes with the sim (trails, kills, grazing)

        sealed class Tile
        {
            public int key, face, ti, tj, count, used = -1;
            public readonly List<Matrix4x4>[] mats = new List<Matrix4x4>[(int)P.Count * 2];   // [kind * 2 + variant]
            public readonly List<float>[] ranks = new List<float>[(int)P.Count * 2];          // 0..1: thinned away above the keep share
            public Vector3 centre; public float radius;
            public bool built; public float builtTick = float.NegativeInfinity;
            public int ver;                                                                        // bumped by each Build
            // kept for EvoBRG (gpuFade): kinds with no far mesh, the near meshes, the far meshes; built when ver or the kinds change
            public EvoBRG.Block bAlways, bNear, bFar; public int blkVer = -1, blkSig;
            // this frame
            public float dNear, dFar; public bool vis;
        }
        readonly Dictionary<int, Tile> tiles = new Dictionary<int, Tile>();
        readonly List<int> wanted = new List<int>();
        readonly HashSet<int> wantedSet = new HashSet<int>();
        readonly List<Tile> drawList = new List<Tile>(), buildList = new List<Tile>();
        Vector3 wantedFoot; float wantedReach = -1f;
        // the tile being built and its scratch, one per thread: tiles are built side by side (parallelBuild)
        [System.ThreadStatic] static Tile building; [System.ThreadStatic] static float buildRank;
        [System.ThreadStatic] static List<Vector3> tileTreesT, tileGrazedT;
        /// <summary>Stale and missing tiles are built several at once on the worker threads while the frame waits (Build only
        /// reads the world, the ground memory and the gathered lists, which nothing changes meanwhile): the same tiles,
        /// a fraction of the main thread's time.</summary>
        public static bool parallelBuild = true;
        int frameNo;
        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        // what the sim is doing round the camera (Gather), and the part of it near the tile being built
        readonly List<Vector3> trees = new List<Vector3>(), grazed = new List<Vector3>();
        readonly List<(Vector3 p, float age)> kills = new List<(Vector3, float)>();
        Vector3 gatheredAt; float gatheredR = -1f, gatheredTick = float.NegativeInfinity;

        public EvoGroundCover(ReplayData data, EvoWorld world, Material mat, Material grassMat = null)
        {
            this.data = data; this.world = world; this.grassMat = grassMat;
            Shader.SetGlobalFloat("_EvoGrassGround", grassMat != null ? 1f : 0f);   // the ground lays its soil to the grass's patches
            memory = new EvoGroundMemory(data);
            var rng = new System.Random(4242);
            var blade = Prim.Cone(4).Smooth();
            var stalk = Prim.Cylinder(3);
            var bark = Prim.Cylinder(8).Smooth();
            var cap = Prim.Icosphere(1).Smooth();
            var ball = Prim.Icosphere(2).Smooth();
            var gem = Prim.Icosphere(0);
            var spike = Prim.Cone(4);
            float R() => (float)rng.NextDouble();
            EvoWorld.MeshBuilder MB() => new EvoWorld.MeshBuilder();

            Mesh Grass(Color c, int blades, float h0, float h1, string name)
            {
                var mb = MB();
                for (int b = 0; b < blades; b++)
                {
                    float a = b / (float)blades * Mathf.PI * 2 + R(), r = 0.04f + 0.12f * R(), hgt = h0 + (h1 - h0) * R();
                    var tilt = Quaternion.Euler(Mathf.Sin(a) * 22f, 0, -Mathf.Cos(a) * 22f);          // blades lean outwards
                    mb.Add(blade, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r), tilt, new Vector3(0.03f, hgt, 0.03f)), c * (0.88f + 0.24f * R()), rng, 0.05f);
                }
                return mb.ToMesh(name);
            }
            Mesh Flowers(Color a, Color b)
            {
                var mb = MB();
                for (int q = 0; q < 5; q++)
                {
                    var at = new Vector3(R() - 0.5f, 0, R() - 0.5f) * 0.4f;
                    float h = 0.2f + 0.18f * R();
                    mb.Add(stalk, Matrix4x4.TRS(at + Vector3.up * h * 0.5f, Quaternion.identity, new Vector3(0.012f, h * 0.5f, 0.012f)), EvoPalette.Get(30), rng, 0.05f);
                    mb.glow = 0.25f;
                    mb.Add(gem, Matrix4x4.TRS(at + Vector3.up * h, Quaternion.Euler(q * 30, q * 50, 0), Vector3.one * 0.045f), q % 2 == 0 ? a : b, rng, 0.08f);
                    mb.glow = 0f;
                }
                mb.Add(blade, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(0.05f, 0.22f, 0.05f)), EvoPalette.Get(30), rng, 0.05f);
                return mb.ToMesh("Evo Cover Flowers");
            }
            protos[(int)P.GrassLush] = Grass(EvoPalette.Get(25), 10, 0.16f, 0.36f, "Evo Cover Grass");
            protos[(int)P.GrassMeadow] = Grass(EvoPalette.Get(30), 10, 0.16f, 0.36f, "Evo Cover Grass");
            protos[(int)P.GrassDry] = Grass(EvoPalette.Get(4), 10, 0.16f, 0.36f, "Evo Cover Grass Dry");
            protos[(int)P.Stubble] = Grass(EvoPalette.Get(36), 12, 0.04f, 0.09f, "Evo Cover Stubble");   // grazed short
            if (grassMat != null)
            {
                // soft CG grass (EvoGrassMesh): the lawn in sheets of tufts (one a cell), tall grass and tussocks as lone
                // clumps; two variants of each, alternating by where they stand
                void Cg(P kind, EvoGrassMesh.Style st, Color c, int seed)
                {
                    protos[(int)kind] = EvoGrassMesh.Clump(st, c, seed, "Evo Grass " + kind);
                    protos2[(int)kind] = EvoGrassMesh.Clump(st, c, seed + 101, "Evo Grass " + kind + " B");
                    protosFar[(int)kind] = EvoGrassMesh.Clump(EvoGrassMesh.Far(st), c, seed + 202, "Evo Grass " + kind + " Far");
                }
                void Sheet(P kind, EvoGrassMesh.SheetStyle sh, Color c, int seed)
                {
                    protos[(int)kind] = EvoGrassMesh.Sheet(sh, c, seed, "Evo Grass " + kind);
                    protos2[(int)kind] = EvoGrassMesh.Sheet(sh, c, seed + 101, "Evo Grass " + kind + " B");
                    protosFar[(int)kind] = EvoGrassMesh.Sheet(sh, c, seed, "Evo Grass " + kind + " Far", far: true);
                    protosFar2[(int)kind] = EvoGrassMesh.Sheet(sh, c, seed + 101, "Evo Grass " + kind + " B Far", far: true);
                }
                var tall = EvoGrassMesh.Lush; tall.heightMin *= 1.4f; tall.heightMax *= 1.5f; tall.curl *= 1.2f;
                Sheet(P.GrassLush, EvoGrassMesh.LushSheet, CgLushCol, 11);
                Sheet(P.GrassMeadow, EvoGrassMesh.MeadowSheet, CgMeadowCol, 23);
                Sheet(P.GrassDry, EvoGrassMesh.DrySheet, CgDryCol, 37);
                Cg(P.TallGrass, tall, CgLushCol, 41);
                Cg(P.Tussock, EvoGrassMesh.Dry, CgTussockCol, 53);
                // grazed short; beach marram arching over; straw poking out of the snow
                var stub = EvoGrassMesh.Meadow; stub.heightMin = 0.03f; stub.heightMax = 0.07f; stub.bladesMin = 16; stub.bladesMax = 20; stub.spread = 0.22f;
                Cg(P.Stubble, stub, CgDryCol, 61);
                var dune = EvoGrassMesh.Dry; dune.heightMin = 0.25f; dune.heightMax = 0.45f; dune.leanMin = 15f; dune.leanMax = 40f; dune.curl = 30f; dune.fanOut = 0.8f;
                Cg(P.DuneGrass, dune, EvoPalette.Get(38), 67);
                var frost = EvoGrassMesh.Dry; frost.heightMin = 0.08f; frost.heightMax = 0.2f;
                Cg(P.FrostTuft, frost, EvoPalette.Get(4), 71);
            }
            protos[(int)P.FlowersLight] = Flowers(EvoPalette.Get(9), EvoPalette.Get(18));
            protos[(int)P.FlowersWarm] = Flowers(EvoPalette.Get(57), EvoPalette.Get(52));
            {   // curled fronds: stems ending in a spiral of shrinking beads
                var mb = MB();
                for (int q = 0; q < 4; q++)
                {
                    float a = q * 1.57f + R(), h = 0.28f + 0.15f * R();
                    var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    var col = Color.Lerp(EvoPalette.Get(36), EvoPalette.Get(30), R());
                    mb.Add(stalk, Matrix4x4.TRS(dir * 0.05f + Vector3.up * h * 0.5f, Quaternion.Euler(Mathf.Sin(a) * 15, 0, -Mathf.Cos(a) * 15), new Vector3(0.012f, h * 0.5f, 0.012f)), col, rng, 0.05f);
                    for (int k = 0; k < 6; k++)
                    {
                        float t = k / 6f, ang = t * Mathf.PI * 1.6f, rr = 0.07f * (1 - t * 0.6f);
                        var at = dir * (0.08f + Mathf.Sin(ang) * rr) + Vector3.up * (h + (Mathf.Cos(ang) - 1) * rr + 0.06f);
                        mb.Add(ball, Matrix4x4.TRS(at, Quaternion.identity, Vector3.one * (0.028f * (1 - t * 0.6f))), col * 1.1f, rng, 0.05f);
                    }
                }
                protos[(int)P.Frond] = mb.ToMesh("Evo Cover Fronds");
            }
            {   // reed tubes by the water, tips glowing at night
                var mb = MB();
                for (int q = 0; q < 6; q++)
                {
                    var at = new Vector3(R() - 0.5f, 0, R() - 0.5f) * 0.35f;
                    float h = 0.45f + 0.35f * R();
                    mb.Add(stalk, Matrix4x4.TRS(at + Vector3.up * h * 0.5f, Quaternion.Euler((R() - 0.5f) * 10, 0, (R() - 0.5f) * 10), new Vector3(0.02f, h * 0.5f, 0.02f)), EvoPalette.Get(36), rng, 0.05f);
                    mb.glow = 0.7f;
                    mb.Add(ball, Matrix4x4.TRS(at + Vector3.up * (h + 0.02f), Quaternion.identity, new Vector3(0.035f, 0.06f, 0.035f)), EvoPalette.Get(43), rng, 0.05f);
                    mb.glow = 0f;
                }
                protos[(int)P.Reeds] = mb.ToMesh("Evo Cover Reeds");
            }
            {   // moss cushions
                var mb = MB();
                for (int q = 0; q < 5; q++)
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.02f, R() - 0.5f) * 0.45f, Quaternion.identity, new Vector3(0.14f, 0.07f, 0.14f) * (0.7f + 0.6f * R())),
                           Color.Lerp(EvoPalette.Get(25), EvoPalette.Get(30), R()), rng, 0.06f, 0.02f);
                protos[(int)P.Moss] = mb.ToMesh("Evo Cover Moss");
            }
            {   // puffballs: pale round fungi, faint glow
                var mb = MB(); mb.glow = 0.15f;
                for (int q = 0; q < 4; q++)
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.05f, R() - 0.5f) * 0.3f, Quaternion.identity, Vector3.one * (0.05f + 0.04f * R())), EvoPalette.Get(8), rng, 0.05f);
                protos[(int)P.Puffballs] = mb.ToMesh("Evo Cover Puffballs");
            }
            {   // bladder pods: swollen water-storing sacs on short stalks (dry belt)
                var mb = MB();
                for (int q = 0; q < 4; q++)
                {
                    var at = new Vector3(R() - 0.5f, 0, R() - 0.5f) * 0.35f; float h = 0.06f + 0.06f * R(), s = 0.07f + 0.05f * R();
                    mb.Add(stalk, Matrix4x4.TRS(at + Vector3.up * h * 0.5f, Quaternion.identity, new Vector3(0.012f, h * 0.5f, 0.012f)), EvoPalette.Get(25), rng, 0.05f);
                    mb.glow = 0.12f;
                    mb.Add(ball, Matrix4x4.TRS(at + Vector3.up * (h + s * 0.8f), Quaternion.identity, new Vector3(s, s * 1.2f, s)), Color.Lerp(EvoPalette.Get(22), EvoPalette.Get(56), R()), rng, 0.06f);
                    mb.glow = 0f;
                }
                protos[(int)P.Bladders] = mb.ToMesh("Evo Cover Bladders");
            }
            {   // spiny nubs: little domes bristling with spines (dry belt)
                var mb = MB();
                var col = EvoPalette.Get(37);
                mb.Add(ball, Matrix4x4.TRS(new Vector3(0, 0.04f, 0), Quaternion.identity, new Vector3(0.12f, 0.1f, 0.12f)), col, rng, 0.05f);
                for (int q = 0; q < 10; q++)
                {
                    float a = q * 2.4f, el = 0.2f + (q % 3) * 0.35f;
                    var d = new Vector3(Mathf.Cos(a) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(a) * Mathf.Cos(el));
                    mb.Add(spike, Matrix4x4.TRS(new Vector3(0, 0.04f, 0) + d * 0.1f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.008f, 0.06f, 0.008f)), EvoPalette.Get(63), rng, 0.05f);
                }
                protos[(int)P.Nubs] = mb.ToMesh("Evo Cover Nubs");
            }
            {   // frost lichen: pale crusty plates (cold), a faint glow
                var mb = MB(); mb.glow = 0.12f;
                for (int q = 0; q < 6; q++)
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.01f, R() - 0.5f) * 0.5f, Quaternion.Euler(0, R() * 360, 0), new Vector3(0.12f, 0.015f, 0.1f) * (0.7f + 0.6f * R())),
                           Color.Lerp(EvoPalette.Get(38), EvoPalette.Get(8), R()), rng, 0.1f, 0.1f);
                protos[(int)P.Lichen] = mb.ToMesh("Evo Cover Lichen");
            }
            {   // crystal cluster (heights): long faceted points, glowing faintly at night
                var mb = MB(); mb.glow = 0.3f;
                for (int q = 0; q < 6; q++)
                {
                    var d = new Vector3((R() - 0.5f) * 0.9f, 1f, (R() - 0.5f) * 0.9f).normalized; float l = 0.18f + 0.25f * R();
                    mb.Add(gem, Matrix4x4.TRS(d * l * 0.5f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.05f, l * 0.6f, 0.05f)),
                           Color.Lerp(EvoPalette.Get(52), EvoPalette.Get(43), R()), rng, 0.08f);
                }
                protos[(int)P.Crystals] = mb.ToMesh("Evo Cover Crystals");
            }
            {   // coral in the shallows: branching stalks with knobbly tips
                var mb = MB();
                Color[] cc = { EvoPalette.Get(61), EvoPalette.Get(23), EvoPalette.Get(42) };
                for (int q = 0; q < 5; q++)
                {
                    var d = new Vector3((R() - 0.5f) * 1.2f, 1f, (R() - 0.5f) * 1.2f).normalized; float l = 0.2f + 0.2f * R(); var col = cc[q % 3];
                    mb.Add(stalk, Matrix4x4.TRS(d * l * 0.5f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.025f, l * 0.5f, 0.025f)), col * 0.85f, rng, 0.06f);
                    mb.glow = 0.2f;
                    mb.Add(ball, Matrix4x4.TRS(d * l, Quaternion.identity, Vector3.one * 0.05f), col, rng, 0.06f);
                    mb.glow = 0f;
                }
                protos[(int)P.Coral] = mb.ToMesh("Evo Cover Coral");
            }
            {   // glowing algae dotting the sand at the waterline (night)
                var mb = MB(); mb.glow = 0.9f;
                for (int q = 0; q < 8; q++)
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.005f, R() - 0.5f) * 0.6f, Quaternion.identity, new Vector3(0.04f, 0.008f, 0.04f) * (0.6f + 0.8f * R())),
                           EvoPalette.Get(42), rng, 0.05f);
                protos[(int)P.Algae] = mb.ToMesh("Evo Cover Algae");
            }
            // ---- under the water: fixed scenery, not part of the sim (the sim's kelp is a plant like any other)
            {   // kelp: a wavering stipe 1 unit tall with long blades and gas floats up it (scaled up to the water's depth)
                var mb = MB();
                Color st = EvoPalette.Get(25), bl = EvoPalette.Get(26), bl2 = EvoPalette.Get(36), fl = EvoPalette.Get(27);
                for (int s = 0; s < 2; s++)
                {
                    float ox = (s - 0.5f) * 0.12f, ph = R() * 6f;
                    const int Segs = 7;
                    for (int q = 0; q < Segs; q++)
                    {
                        float y = q / (float)Segs, y1 = (q + 1) / (float)Segs;
                        float bend = Mathf.Sin(ph + y * 4f) * 0.06f, bend1 = Mathf.Sin(ph + y1 * 4f) * 0.06f;
                        Vector3 a = new Vector3(ox + bend, y * (1f - s * 0.25f), bend * 0.5f), c = new Vector3(ox + bend1, y1 * (1f - s * 0.25f), bend1 * 0.5f);
                        var d = c - a;
                        mb.Add(stalk, Matrix4x4.TRS((a + c) * 0.5f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.018f, d.magnitude * 0.5f, 0.018f)), st, rng, 0.04f);
                        if (q == 0) continue;
                        float side = (q & 1) == 0 ? 1f : -1f, yaw = side * 70f + R() * 40f;
                        var leaf = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(0, 0, -side * 35f);
                        mb.Add(cap, Matrix4x4.TRS(c, Quaternion.identity, Vector3.one * 0.03f), fl, rng, 0.04f);   // the float
                        mb.Add(ball, Matrix4x4.TRS(c + leaf * new Vector3(0, 0.07f, 0), leaf, new Vector3(0.05f, 0.09f, 0.012f)), (q & 1) == 0 ? bl : bl2, rng, 0.06f);
                    }
                }
                protos[(int)P.Kelp] = mb.ToMesh("Evo Cover Kelp");
            }
            {   // seagrass: a tuft of long ribbon blades in the shallows
                var mb = MB();
                for (int q = 0; q < 12; q++)
                {
                    float a = q / 12f * Mathf.PI * 2 + R(), r = 0.03f + 0.14f * R(), hgt = 0.25f + 0.3f * R();
                    var tilt = Quaternion.Euler(Mathf.Sin(a) * 12f, a * Mathf.Rad2Deg, -Mathf.Cos(a) * 12f);
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, hgt * 0.5f, Mathf.Sin(a) * r), tilt, new Vector3(0.022f, hgt * 0.5f, 0.006f)),
                           EvoPalette.Get(q % 3 == 0 ? 32 : 31) * (0.85f + 0.25f * R()), rng, 0.04f);
                }
                protos[(int)P.SeaGrass] = mb.ToMesh("Evo Cover Seagrass");
            }
            {   // sea fan: a flat lace of branches in one plane, glowing at the tips
                var mb = MB();
                Color fc = EvoPalette.Get(51), tip = EvoPalette.Get(53);
                void Branch(Vector3 at, float ang, float len, int depth)
                {
                    var dir = new Vector3(Mathf.Sin(ang), Mathf.Cos(ang), 0f);
                    var end = at + dir * len;
                    mb.Add(stalk, Matrix4x4.TRS((at + end) * 0.5f, Quaternion.FromToRotation(Vector3.up, dir), new Vector3(0.012f + depth * 0.006f, len * 0.5f, 0.012f + depth * 0.006f)), fc, rng, 0.04f);
                    if (depth == 0) { mb.glow = 0.5f; mb.Add(ball, Matrix4x4.TRS(end, Quaternion.identity, Vector3.one * 0.025f), tip, rng, 0f); mb.glow = 0f; return; }
                    Branch(end, ang - 0.35f - R() * 0.25f, len * 0.72f, depth - 1);
                    Branch(end, ang + 0.35f + R() * 0.25f, len * 0.72f, depth - 1);
                }
                Branch(Vector3.zero, 0f, 0.16f, 3);
                protos[(int)P.SeaFan] = mb.ToMesh("Evo Cover Sea Fan");
            }
            {   // anemones: a squat column crowned with waving tentacles that glow at their tips
                var mb = MB();
                for (int c = 0; c < 3; c++)
                {
                    var at = c == 0 ? Vector3.zero : new Vector3(R() - 0.5f, 0, R() - 0.5f) * 0.35f;
                    float s = c == 0 ? 1f : 0.55f + 0.3f * R();
                    Color col = EvoPalette.Get(c == 1 ? 60 : 57), tipc = EvoPalette.Get(c == 1 ? 62 : 42);
                    mb.Add(stalk, Matrix4x4.TRS(at + Vector3.up * 0.05f * s, Quaternion.identity, new Vector3(0.05f, 0.05f, 0.05f) * s), col * 0.8f, rng, 0.04f);
                    for (int q = 0; q < 10; q++)
                    {
                        float a = q / 10f * Mathf.PI * 2f;
                        var d = new Vector3(Mathf.Cos(a) * 0.8f, 1f, Mathf.Sin(a) * 0.8f).normalized;
                        var b0 = at + new Vector3(Mathf.Cos(a) * 0.035f, 0.1f, Mathf.Sin(a) * 0.035f) * s;
                        mb.Add(blade, Matrix4x4.TRS(b0, Quaternion.FromToRotation(Vector3.up, d), new Vector3(0.014f, 0.09f, 0.014f) * s), col, rng, 0.04f);
                        mb.glow = 0.6f;
                        mb.Add(gem, Matrix4x4.TRS(b0 + d * 0.09f * s, Quaternion.identity, Vector3.one * 0.012f * s), tipc, rng, 0f);
                        mb.glow = 0f;
                    }
                }
                protos[(int)P.Anemone] = mb.ToMesh("Evo Cover Anemone");
            }
            {   // twigs: a few thin sticks lying crossed, one forked
                var mb = MB();
                for (int q = 0; q < 4; q++)
                {
                    float len = 0.14f + 0.16f * R(), th = 0.008f + 0.008f * R();
                    var at = new Vector3(R() - 0.5f, th, R() - 0.5f) * 0.35f;
                    var rot = Quaternion.Euler(0, R() * 180f, 90f);
                    var col = Color.Lerp(EvoPalette.Get(5), EvoPalette.Get(3), R());
                    mb.Add(stalk, Matrix4x4.TRS(at, rot, new Vector3(th, len, th)), col, rng, 0.08f);
                    if (q == 0) mb.Add(stalk, Matrix4x4.TRS(at + rot * new Vector3(0, len * 0.4f, 0) + new Vector3(0.05f, 0, 0.04f), Quaternion.Euler(0, 40f, 90f), new Vector3(th * 0.7f, len * 0.4f, th * 0.7f)), col, rng, 0.08f);
                }
                protos[(int)P.Twigs] = mb.ToMesh("Evo Cover Twigs");
            }
            {   // fallen leaves: flat flakes in autumn and dried colours
                var mb = MB();
                Color[] leaf = { EvoPalette.Get(21), EvoPalette.Get(20), EvoPalette.Get(25), EvoPalette.Get(25), EvoPalette.Get(26) };
                for (int q = 0; q < 12; q++)
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.008f + 0.004f * q / 12f, R() - 0.5f) * 0.6f + Vector3.up * 0.006f, Quaternion.Euler(R() * 8f, R() * 360f, R() * 8f),
                                              new Vector3(0.09f, 0.006f, 0.055f) * (0.8f + 0.4f * R())), leaf[q % leaf.Length], rng, 0.1f);
                protos[(int)P.Leaves] = mb.ToMesh("Evo Cover Leaves");
            }
            {
                var mb = MB();
                for (int q = 0; q < 4; q++)
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.02f, R() - 0.5f) * 0.5f, Quaternion.Euler(q * 40, q * 70, 0),
                                              new Vector3(0.09f, 0.05f, 0.07f) * (0.6f + 0.8f * R())), EvoPalette.Get(4), rng, 0.15f, 0.25f);
                protos[(int)P.Pebbles] = mb.ToMesh("Evo Cover Pebbles");
            }
            {   // a stone with a patch of glowing lichen on its shaded side
                var mb = MB();
                mb.Add(gem, Matrix4x4.TRS(new Vector3(0, 0.12f, 0), Quaternion.Euler(10, 30, 5), new Vector3(0.42f, 0.28f, 0.34f)), EvoPalette.Get(4), rng, 0.12f, 0.22f);
                mb.Add(gem, Matrix4x4.TRS(new Vector3(0.3f, 0.05f, 0.15f), Quaternion.Euler(30, 80, 0), new Vector3(0.16f, 0.1f, 0.13f)), EvoPalette.Get(4), rng, 0.12f, 0.2f);
                mb.glow = 0.35f;
                mb.Add(cap, Matrix4x4.TRS(new Vector3(-0.08f, 0.2f, -0.05f), Quaternion.Euler(-20, 0, 15), new Vector3(0.22f, 0.05f, 0.16f)), EvoPalette.Get(41), rng, 0.08f);
                protos[(int)P.Stone] = mb.ToMesh("Evo Cover Stone");
            }
            {   // a fallen log: rounded bark, pale cut ends, a broken branch stub and a cushion of moss
                var mb = MB();
                var barkCol = EvoPalette.Get(24); var wood = EvoPalette.Get(38);
                mb.Add(bark, Matrix4x4.TRS(new Vector3(0, 0.13f, 0), Quaternion.Euler(0, 0, 90), new Vector3(0.13f, 0.75f, 0.13f)), barkCol, rng, 0.06f, 0.008f);
                mb.Add(cap, Matrix4x4.TRS(new Vector3(0.75f, 0.13f, 0), Quaternion.Euler(0, 0, 90), new Vector3(0.12f, 0.02f, 0.12f)), wood, rng, 0.05f);
                mb.Add(cap, Matrix4x4.TRS(new Vector3(-0.75f, 0.13f, 0), Quaternion.Euler(0, 0, 90), new Vector3(0.12f, 0.02f, 0.12f)), wood, rng, 0.05f);
                mb.Add(stalk, Matrix4x4.TRS(new Vector3(0.25f, 0.27f, 0.04f), Quaternion.Euler(25, 0, -35), new Vector3(0.03f, 0.12f, 0.03f)), barkCol * 0.9f, rng, 0.06f);
                mb.Add(cap, Matrix4x4.TRS(new Vector3(-0.15f, 0.25f, 0), Quaternion.identity, new Vector3(0.38f, 0.05f, 0.11f)), EvoPalette.Get(36), rng, 0.08f, 0.01f);
                protos[(int)P.Log] = mb.ToMesh("Evo Cover Log");
            }
            Mesh Shrooms(int count, float ring)
            {
                var mb = MB();
                for (int q = 0; q < count; q++)
                {
                    float a = q / (float)count * Mathf.PI * 2 + R() * 0.4f;
                    var at = ring > 0 ? new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * ring * (0.85f + 0.3f * R()) : new Vector3(R() - 0.5f, 0, R() - 0.5f) * 0.12f;
                    float h = 0.04f + 0.04f * R(), s = 0.04f + 0.03f * R();
                    mb.glow = 0f;
                    mb.Add(stalk, Matrix4x4.TRS(at + Vector3.up * h * 0.5f, Quaternion.identity, new Vector3(s * 0.3f, h * 0.5f, s * 0.3f)), EvoPalette.Get(8), rng, 0.05f);
                    mb.glow = 0.22f;
                    mb.Add(cap, Matrix4x4.TRS(at + Vector3.up * h, Quaternion.identity, new Vector3(s, s * 0.55f, s)), q % 3 == 2 ? EvoPalette.Get(11) : EvoPalette.Get(3), rng, 0.06f);
                }
                return mb.ToMesh(ring > 0 ? "Evo Cover Mushroom Ring" : "Evo Cover Mushrooms");
            }
            protos[(int)P.Mushrooms] = Shrooms(3, 0f);
            protos[(int)P.MushroomRing] = Shrooms(14, 0.7f);
            {   // what is left of a kill: pale ribs and bones on darkened ground
                var mb = MB();
                mb.Add(cap, Matrix4x4.TRS(new Vector3(0, 0.005f, 0), Quaternion.identity, new Vector3(0.75f, 0.01f, 0.6f)), EvoPalette.Get(24), rng, 0.05f, 0.05f);
                var bone = EvoPalette.Get(8);
                for (int q = 0; q < 5; q++)
                    mb.Add(stalk, Matrix4x4.TRS(new Vector3((q - 2) * 0.09f, 0.06f, 0), Quaternion.Euler(0, 0, 70 + q * 4), new Vector3(0.012f, 0.13f, 0.012f)), bone, rng, 0.05f);
                mb.Add(stalk, Matrix4x4.TRS(new Vector3(0, 0.02f, 0.06f), Quaternion.Euler(0, 0, 90), new Vector3(0.018f, 0.25f, 0.018f)), bone, rng, 0.05f);
                mb.Add(ball, Matrix4x4.TRS(new Vector3(0.32f, 0.05f, 0.08f), Quaternion.identity, new Vector3(0.07f, 0.05f, 0.09f)), bone, rng, 0.05f);
                protos[(int)P.Bones] = mb.ToMesh("Evo Cover Bones");
            }
            {   // a worn patch of trail: trodden chaff and crumbs of stem (the ground itself is worn by the ground shader)
                var mb = MB();
                for (int q = 0; q < 11; q++)
                    mb.Add(stalk, Matrix4x4.TRS(new Vector3((R() - 0.5f) * 1.1f, 0.006f, (R() - 0.5f) * 0.9f), Quaternion.Euler(88f, R() * 360f, 0), new Vector3(0.007f, 0.03f + 0.05f * R(), 0.007f)),
                           Color.Lerp(EvoPalette.Get(4), EvoPalette.Get(24), R() * 0.8f), rng, 0.1f);
                protos[(int)P.Trail] = mb.ToMesh("Evo Cover Trail");
            }
            {   // a burrow mound: heaped earth round a dark hole
                var mb = MB();
                var earth = EvoPalette.Get(25);
                mb.Add(ball, Matrix4x4.TRS(new Vector3(0, 0.02f, 0), Quaternion.identity, new Vector3(0.5f, 0.18f, 0.42f)), earth, rng, 0.06f, 0.04f);
                mb.Add(cap, Matrix4x4.TRS(new Vector3(0.12f, 0.17f, 0), Quaternion.Euler(0, 0, 20), new Vector3(0.12f, 0.03f, 0.1f)), EvoPalette.Get(0), rng, 0.02f);
                for (int q = 0; q < 4; q++)
                    mb.Add(gem, Matrix4x4.TRS(new Vector3(Mathf.Cos(q * 1.6f) * 0.5f, 0.02f, Mathf.Sin(q * 1.6f) * 0.42f), Quaternion.Euler(q * 30, q * 50, 0), Vector3.one * 0.05f), earth * 0.9f, rng, 0.1f, 0.2f);
                protos[(int)P.Mound] = mb.ToMesh("Evo Cover Mound");
            }
            {   // nest bedding: flattened straw and a few sticks pressed into a scrape
                var mb = MB();
                mb.Add(cap, Matrix4x4.TRS(new Vector3(0, 0.004f, 0), Quaternion.identity, new Vector3(0.55f, 0.008f, 0.45f)), EvoPalette.Get(25), rng, 0.06f, 0.08f);
                for (int q = 0; q < 9; q++)
                    mb.Add(stalk, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.012f, R() - 0.5f) * 0.6f, Quaternion.Euler(88f, R() * 360f, 0), new Vector3(0.007f, 0.12f + 0.08f * R(), 0.007f)),
                           q % 3 == 0 ? EvoPalette.Get(38) : EvoPalette.Get(26), rng, 0.08f);
                for (int q = 0; q < 2; q++)
                    mb.Add(stalk, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.018f, R() - 0.5f) * 0.5f, Quaternion.Euler(86f, R() * 360f, 0), new Vector3(0.014f, 0.16f, 0.014f)), EvoPalette.Get(24), rng, 0.06f);
                protos[(int)P.Bedding] = mb.ToMesh("Evo Cover Bedding");
            }
            {   // broken eggshell: a few pale curved fragments
                var mb = MB();
                for (int q = 0; q < 3; q++)
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.01f, R() - 0.5f) * 0.18f, Quaternion.Euler(R() * 60f - 30f, R() * 360f, R() * 60f - 30f),
                           new Vector3(0.035f, 0.016f, 0.028f) * (0.8f + 0.5f * R())), q == 2 ? EvoPalette.Get(8) : EvoPalette.Get(9), rng, 0.04f);
                protos[(int)P.Eggshell] = mb.ToMesh("Evo Cover Eggshell");
            }
            {   // down: soft pale tufts shed round the nests
                var mb = MB();
                for (int q = 0; q < 4; q++)
                    mb.Add(ball, Matrix4x4.TRS(new Vector3(R() - 0.5f, 0.02f, R() - 0.5f) * 0.25f, Quaternion.identity, Vector3.one * (0.018f + 0.014f * R())), EvoPalette.Get(9), rng, 0.15f, 0.3f);
                protos[(int)P.Down] = mb.ToMesh("Evo Cover Down");
            }
            {   // a seedling: two round leaves on a short stem
                var mb = MB();
                mb.Add(stalk, Matrix4x4.TRS(new Vector3(0, 0.05f, 0), Quaternion.identity, new Vector3(0.008f, 0.05f, 0.008f)), EvoPalette.Get(30), rng, 0.05f);
                mb.Add(ball, Matrix4x4.TRS(new Vector3(0.035f, 0.1f, 0), Quaternion.Euler(0, 0, -25), new Vector3(0.04f, 0.008f, 0.025f)), EvoPalette.Get(31), rng, 0.05f);
                mb.Add(ball, Matrix4x4.TRS(new Vector3(-0.035f, 0.1f, 0), Quaternion.Euler(0, 0, 25), new Vector3(0.04f, 0.008f, 0.025f)), EvoPalette.Get(31), rng, 0.05f);
                protos[(int)P.Sprout] = mb.ToMesh("Evo Cover Sprout");
            }
            var bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            plainShader = mat.shader;
            var swayMat = new Material(mat) { name = "Evo Cover (sway)" };
            swayMat.EnableKeyword("_EVO_SWAY");
            for (int p = 0; p < (int)P.Count; p++)
                rps[p] = new RenderParams(CgGrass((P)p) ? grassMat : Sways((P)p) ? swayMat : mat)
                {
                    shadowCastingMode = Shadows((P)p) ? ShadowCastingMode.On : ShadowCastingMode.Off, receiveShadows = true, worldBounds = bounds,
                };
        }

        /// <summary>Shader-style smoothstep: 0 below a, 1 above b (Mathf.SmoothStep eases between values instead).</summary>
        static float Edge(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        static uint Hash(int f, int i, int j)
        {
            unchecked
            {
                uint h = (uint)(f * 73856093) ^ (uint)(i * 19349663) ^ (uint)(j * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return h;
            }
        }
        static float U(uint h, int k) { unchecked { uint x = h * (uint)(2654435761u + (uint)k * 40503u); x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; return (x & 0xffffff) / 16777216f; } }

        /// <summary>Rebuild the floor (something it reads changed: the player's home). Tiles keep showing until each is
        /// built again, nearest in view first.</summary>
        public void Invalidate()
        {
            foreach (var t in tiles.Values) t.builtTick = float.NegativeInfinity;
            gatheredR = -1f;
        }

        /// <summary>Rebuild only the tiles reaching within r of p (a home's nesting ground spreading).</summary>
        public void InvalidateNear(Vector3 p, float r)
        {
            foreach (var t in tiles.Values)
                if ((t.centre - p).sqrMagnitude < (t.radius + r) * (t.radius + r)) t.builtTick = float.NegativeInfinity;
            gatheredR = -1f;
        }

        public void Draw(Vector3 target, Vector3 camPos, float tick, bool draw = true)
        {
            if (!data.IsPlanet) return;
            memory.Update(tick);                                              // keep remembering even when not drawn
            float camDistance = Vector3.Distance(camPos, target);
            float fadeAll = 1f - Edge(showBelow * 0.75f, showBelow, camDistance);   // zooming out: thins away, no pop
            if (fadeAll <= 0f) return;
            frameNo++;
            long gp = EvoFrameProf.Now;
            float reach = Mathf.Clamp(camDistance + reachPast, minReach, maxReach);
            float fadeFrom = reach - Mathf.Max(16f, 0.4f * reach);
            float Rr = world.BaseR, tileSize = Rr * Mathf.PI / 2f / N * TileCells;

            // the tiles round the camera's foot (sampled on the ground, so the ones over a cube edge come too)
            var foot = camPos.normalized * Rr;
            if (wantedReach < 0f || (foot - wantedFoot).sqrMagnitude > 4f || Mathf.Abs(reach + tileSize * 0.75f - wantedReach) > 3f)
                FindWanted(foot, reach + tileSize * 0.75f, tileSize);

            // which are in reach and in view, and which need building
            drawList.Clear(); buildList.Clear();
            bool bareView = false;
            foreach (int key in wanted)
            {
                if (!tiles.TryGetValue(key, out var t)) tiles[key] = t = NewTile(key, tileSize);
                float d = Vector3.Distance(t.centre, camPos);
                t.dNear = Mathf.Max(0f, d - t.radius); t.dFar = d + t.radius;
                if (t.dNear > reach) continue;
                t.used = frameNo;
                t.vis = EvoCull.Visible(t.centre, t.radius);
                bool stale = !t.built || Mathf.Abs(tick - t.builtTick) > StaleTicks;
                if (stale && (t.vis || t.dNear < fadeFrom))                       // out of view: only the near ones, ready for a turn
                {
                    buildList.Add(t);
                    if (!t.built && t.vis && t.dNear < fadeFrom) bareView = true;
                }
                if (t.vis && t.built && t.count > 0) drawList.Add(t);
            }
            EvoFrameProf.Lap(EvoFrameProf.G_TILES, ref gp);
            if (buildList.Count > 0)
            {
                // missing before stale, in view before out of it, near before far
                buildList.Sort((a, b) =>
                {
                    int pa = (a.built ? 2 : 0) + (a.vis ? 0 : 1), pb = (b.built ? 2 : 0) + (b.vis ? 0 : 1);
                    return pa != pb ? pa.CompareTo(pb) : a.dNear.CompareTo(b.dNear);
                });
                if (gatheredR < 0f || (foot - gatheredAt).sqrMagnitude > 16f || Mathf.Abs(tick - gatheredTick) > 40f || reach + tileSize > gatheredR)
                    Gather(foot, reach + tileSize * 1.5f, tick);
                double budget = synchronous ? double.MaxValue : bareView ? buildBudgetMs * 4f : buildBudgetMs;
                watch.Restart();
                int par = parallelBuild ? Mathf.Clamp(System.Environment.ProcessorCount - 2, 1, wasBuilt.Length) : 1;
                for (int i0 = 0; i0 < buildList.Count && watch.Elapsed.TotalMilliseconds <= budget;)
                {
                    int k = Mathf.Min(par, buildList.Count - i0);
                    for (int q = 0; q < k; q++) wasBuilt[q] = buildList[i0 + q].built;
                    if (k == 1) Build(buildList[i0], tick);
                    else { int b0 = i0; float tk = tick; System.Threading.Tasks.Parallel.For(0, k, q => Build(buildList[b0 + q], tk)); }
                    for (int q = 0; q < k; q++) { var t = buildList[i0 + q]; if (!wasBuilt[q] && t.vis && t.count > 0) drawList.Add(t); }
                    i0 += k;
                }
            }
            EvoFrameProf.Lap(EvoFrameProf.G_BUILD, ref gp);
            if (frameNo % 120 == 0) Evict();
            StepFlying(Mathf.Min(Time.deltaTime, 0.05f), draw);
            if (!draw) return;
            DrawDropped();
            EvoFrameProf.Lap(EvoFrameProf.G_PICKUPS, ref gp);

            // thinner and smaller toward the reach, so it fades out instead of ending; CG grass past LodDist in its far mesh
            drawnInstances = drawnGrassNear = drawnGrassFar = 0;
            float lod2 = LodDist * LodDist;
            // on the GPU (gpuFade): each tile's kept blocks, the same every frame; the shaders thin, shrink and pick the detail
            bool gpuCover = gpuFade && EvoBRG.Use && !skipDraw;
            if (gpuCover)
            {
                int sig = 17;
                for (int slot = 0; slot < (int)P.Count * 2; slot++)
                {
                    int p = slot >> 1;
                    gpuSlot[slot] = ((slot & 1) == 0 ? protos[p] : protos2[p]) != null && Brg(p);
                    sig = sig * 31 + (gpuSlot[slot] ? 1 : 0);
                }
                Shader.SetGlobalVector(CoverFadeId, new Vector4(fadeFrom, reach, fadeAll >= 0.999f ? 1f : fadeAll, lod2));
                Shader.SetGlobalVector(CoverCamId, camPos);
                var brg = EvoBRG.Current;
                foreach (var t in drawList)
                {
                    if (t.blkVer != t.ver || t.blkSig != sig) BuildBlocks(t, sig);
                    bool ok = brg.AddBlock(t.bAlways);
                    if (t.dNear <= LodDist) ok &= brg.AddBlock(t.bNear);
                    if (t.dFar > LodDist) ok &= brg.AddBlock(t.bFar);
                    if (!ok) t.blkVer = -1;                                    // (a mesh gone: built again next frame)
                    drawnInstances += t.bAlways.Count + (t.dNear <= LodDist ? t.bNear.Count : 0) + (t.dFar > LodDist ? t.bFar.Count : 0);
                }
            }
            for (int slot = 0; slot < (int)P.Count * 2; slot++)
            {
                int p = slot >> 1;
                var mesh = (slot & 1) == 0 ? protos[p] : protos2[p];
                if (mesh == null) continue;
                if (gpuCover && gpuSlot[slot]) continue;
                var farMesh = (slot & 1) == 1 && protosFar2[p] != null ? protosFar2[p] : protosFar[p];
                bool grass = CgGrass((P)p);
                int n = 0, nf = 0;
                foreach (var t in drawList)
                {
                    var ml = t.mats[slot];
                    if (ml == null || ml.Count == 0) continue;
                    if (t.dFar <= fadeFrom && fadeAll >= 0.999f && (farMesh == null || t.dFar <= LodDist))
                    {
                        for (int o = 0; o < ml.Count;)
                        {
                            int c = Mathf.Min(buf.Length - n, ml.Count - o);
                            ml.CopyTo(o, buf, n, c); n += c; o += c;
                            if (grass) drawnGrassNear += c;
                            if (n == buf.Length) { Flush(p, mesh, n); n = 0; }
                        }
                        continue;
                    }
                    var rl = t.ranks[slot];
                    for (int q = 0; q < ml.Count; q++)
                    {
                        var m = ml[q];
                        float dx = m.m03 - camPos.x, dy = m.m13 - camPos.y, dz = m.m23 - camPos.z;
                        float d2 = dx * dx + dy * dy + dz * dz;
                        float e = Edge(fadeFrom, reach, Mathf.Sqrt(d2));
                        if (rl[q] > fadeAll * (1f - e)) continue;
                        if (e > 0f)
                        {
                            float k = Mathf.Lerp(1f, 0.55f, e);
                            m.m00 *= k; m.m10 *= k; m.m20 *= k; m.m01 *= k; m.m11 *= k; m.m21 *= k; m.m02 *= k; m.m12 *= k; m.m22 *= k;
                        }
                        if (farMesh != null && d2 > lod2)
                        {
                            bufFar[nf++] = m; drawnGrassFar++;
                            if (nf == bufFar.Length) { FlushFar(p, farMesh, nf); nf = 0; }
                            continue;
                        }
                        if (grass) drawnGrassNear++;
                        buf[n++] = m;
                        if (n == buf.Length) { Flush(p, mesh, n); n = 0; }
                    }
                }
                if (n > 0) Flush(p, mesh, n);
                if (nf > 0) FlushFar(p, farMesh, nf);
            }
            foreach (var (k, m) in showcase)
            {
                var mesh = (k & 1) == 0 ? protos[k >> 1] : protos2[k >> 1] ?? protos[k >> 1];
                if (mesh == null) continue;
                buf[0] = m; Flush(k >> 1, mesh, 1);
            }
            EvoFrameProf.Lap(EvoFrameProf.G_DRAW, ref gp);
        }

        public static bool skipDraw;                       // profiling only (EvoFrameProfile -profAlt)
        /// <summary>The distance fade and detail switch done by the shaders (EvoCoverFade.hlsl) on kept per-tile blocks, so the
        /// CPU hands EvoBRG each tile in one copy instead of judging every clump each frame. Off: the CPU does it (as before).</summary>
        public static bool gpuFade = true;
        readonly bool[] gpuSlot = new bool[(int)P.Count * 2];
        static readonly int CoverFadeId = Shader.PropertyToID("_EvoCoverFade"), CoverCamId = Shader.PropertyToID("_EvoCoverCam");
        void BuildBlocks(Tile t, int sig)
        {
            (t.bAlways ??= new EvoBRG.Block()).Clear(); (t.bNear ??= new EvoBRG.Block()).Clear(); (t.bFar ??= new EvoBRG.Block()).Clear();
            for (int slot = 0; slot < (int)P.Count * 2; slot++)
            {
                if (!gpuSlot[slot]) continue;
                var ml = t.mats[slot];
                if (ml == null || ml.Count == 0) continue;
                var rl = t.ranks[slot];
                int p = slot >> 1;
                var mesh = (slot & 1) == 0 ? protos[p] : protos2[p];
                var farMesh = (slot & 1) == 1 && protosFar2[p] != null ? protosFar2[p] : protosFar[p];
                var mat = rps[p].material; bool sh = rps[p].shadowCastingMode != ShadowCastingMode.Off;
                if (farMesh == null)
                {   // 2 + rank: thinned and shrunk only
                    t.bAlways.Begin(mesh, mat, sh, 1.3f, 0.5f);
                    for (int q = 0; q < ml.Count; q++) t.bAlways.Add(ml[q], 2f + Mathf.Clamp01(rl[q]));
                }
                else
                {   // 4 + rank: the near mesh within LodDist; 6 + rank: the far one beyond
                    t.bNear.Begin(mesh, mat, sh, 1.3f, 0.5f);
                    for (int q = 0; q < ml.Count; q++) t.bNear.Add(ml[q], 4f + Mathf.Clamp01(rl[q]));
                    t.bFar.Begin(farMesh, mat, sh, 1.3f, 0.5f);
                    for (int q = 0; q < ml.Count; q++) t.bFar.Add(ml[q], 6f + Mathf.Clamp01(rl[q]));
                }
            }
            t.blkVer = t.ver; t.blkSig = sig;
        }
        /// <summary>A kind drawn with Evolution/VertexLit (EvoBRG can draw it; the grass shader has no DOTS variants).</summary>
        bool Brg(int p) => EvoBRG.Use && (rps[p].material.shader == plainShader || (grassBrg && grassMat != null && rps[p].material.shader == grassMat.shader));
        /// <summary>The CG grass through EvoBRG too (Evolution/Grass has DOTS instancing variants): one draw for all of it.</summary>
        public static bool grassBrg = true;
        Shader plainShader;
        void FlushBrg(int p, Mesh mesh, Matrix4x4[] b, int n)
        {
            var brg = EvoBRG.Current;
            int g = brg.Group(mesh, rps[p].material, rps[p].shadowCastingMode != ShadowCastingMode.Off, 1.3f, 0.5f);
            brg.AddRange(g, b, 0, n);
        }
        void Flush(int p, Mesh mesh, int n) { if (skipDraw) return; if (Brg(p)) { drawnInstances += n; EvoFrameProf.Draw(EvoFrameProf.D_COVER, n); FlushBrg(p, mesh, buf, n); return; } drawnInstances += n; EvoFrameProf.Draw(EvoFrameProf.D_COVER, n); var r = rps[p]; r.worldBounds = EvoCull.InstanceBounds(buf, 0, n, mesh.bounds, 0.5f, 1.3f); Graphics.RenderMeshInstanced(r, mesh, 0, buf, n); }
        void FlushFar(int p, Mesh mesh, int n) { if (skipDraw) return; if (Brg(p)) { drawnInstances += n; EvoFrameProf.Draw(EvoFrameProf.D_COVER, n); FlushBrg(p, mesh, bufFar, n); return; } drawnInstances += n; EvoFrameProf.Draw(EvoFrameProf.D_COVER, n); var r = rps[p]; r.worldBounds = EvoCull.InstanceBounds(bufFar, 0, n, mesh.bounds, 0.5f, 1.3f); Graphics.RenderMeshInstanced(r, mesh, 0, bufFar, n); }

        static int TileKey(int f, int ti, int tj) => (f * Tiles + ti) * Tiles + tj;

        static int TileOf(Vector3 pU)
        {
            int f = EvoPlanet.FaceCoords(EvoPlanet.ToSim(pU), N, out float fi, out float fj);
            int ti = Mathf.Clamp(Mathf.FloorToInt(fi / TileCells), 0, Tiles - 1), tj = Mathf.Clamp(Mathf.FloorToInt(fj / TileCells), 0, Tiles - 1);
            return TileKey(f, ti, tj);
        }

        /// <summary>Every tile with ground within r of the foot: sampled across the tangent plane at half a tile.</summary>
        void FindWanted(Vector3 foot, float r, float tileSize)
        {
            wantedFoot = foot; wantedReach = r;
            wanted.Clear(); wantedSet.Clear();
            var up = foot.normalized;
            var east = Vector3.Cross(Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right, up).normalized;
            var north = Vector3.Cross(up, east);
            float step = tileSize * 0.5f, R = foot.magnitude;
            int n = Mathf.CeilToInt(r / step);
            for (int a = -n; a <= n; a++)
                for (int b = -n; b <= n; b++)
                {
                    float x = a * step, z = b * step;
                    if (x * x + z * z > r * r) continue;
                    int key = TileOf((foot + east * x + north * z).normalized * R);
                    if (wantedSet.Add(key)) wanted.Add(key);
                }
        }

        Tile NewTile(int key, float tileSize)
        {
            int tj = key % Tiles, ti = key / Tiles % Tiles, f = key / (Tiles * Tiles);
            var dir = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, (ti + 0.5f) * TileCells, (tj + 0.5f) * TileCells, N)).normalized;
            float g = world.SpotAt(dir * world.BaseR).terrain;
            // until it's built: a sphere round the whole square, with room for hills
            return new Tile { key = key, face = f, ti = ti, tj = tj, centre = dir * (world.BaseR + g), radius = tileSize * 0.75f + 6f };
        }

        void Evict()
        {
            if (tiles.Count < 400) return;
            var drop = new List<int>();
            foreach (var kv in tiles) if (frameNo - kv.Value.used > 600) drop.Add(kv.Key);
            foreach (int k in drop) tiles.Remove(k);
        }

        /// <summary>What the sim is doing round here: living trees (litter collects under them), stripped plants (grazed
        /// rings), and recent kills (bones now, mushrooms later).</summary>
        void Gather(Vector3 target, float radius, float tick)
        {
            gatheredAt = target; gatheredR = radius; gatheredTick = tick;
            trees.Clear(); grazed.Clear(); kills.Clear(); cleared.Clear(); bare.Clear();
            float r2 = (radius + 6f) * (radius + 6f);
            // nests on the ground trample a ring round them (dens 1.6 m, mounds 1.4 m), while they're there and a while after
            var ns = data.nests;
            for (int i = data.NestIndex(tick); i < ns.Count; i++)
            {
                var n = ns[i];
                if (n.laid > tick) break;
                if (n.type == NestRecord.Tree || n.type == NestRecord.Spawn || tick > n.end + 400f || (n.p - target).sqrMagnitude > r2) continue;
                float cr = n.type == NestRecord.Den ? 1.6f : 1.4f;
                cleared.Add((n.p, cr * cr));
            }
            foreach (var s in sites) if ((s.p - target).sqrMagnitude < r2 + s.r * s.r) bare.Add((s.p, s.r * s.r));
            woodBare.Clear();
            foreach (var s in woodFree) if ((s.p - target).sqrMagnitude < (radius + 6f + s.r) * (radius + 6f + s.r)) woodBare.Add((s.p, s.r * s.r));
            for (int b = 0; b < data.bushes.Count; b++)
            {
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z;
                string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn == "kelp") continue;
                var p = data.BushPosP(b, tick);
                if ((p - target).sqrMagnitude > r2) continue;
                data.BushAt(b, tick, out _, out float full, out _, out bool dead, out _);
                if (dead) continue;
                if (kn == "tree" || kn == "nut") trees.Add(p);
                if (full < 0.15f) grazed.Add(p);
            }
            for (int k = data.StoryIndex(tick - 9000f); k < data.story.Length && data.story[k].tick <= tick; k++)
            {
                var e = data.story[k];
                if (e.type == StoryEvent.Kill && (e.p - target).sqrMagnitude < r2) kills.Add((e.p, tick - e.tick));
            }
        }

        void Put(P kind, Vector3 pU, float size, float yaw, float sink = 0.02f)
        {
            var dir = pU.normalized;
            var spot = world.SpotAt(dir * world.BaseR);
            Add(kind, Matrix4x4.TRS(dir * (world.BaseR + spot.terrain - sink), Orient(kind, dir * world.BaseR, EvoPlanet.FrameRotation(dir * world.BaseR) * Quaternion.Euler(0, yaw, 0)), Vector3.one * size));
        }


        /// <summary>The sea and lake floor (fixed scenery; nothing here evolves): coral, sea fans and anemones on warm salt
        /// shallows, seagrass meadows in the shallows, and kelp standing up toward the surface from deeper beds, thickest in
        /// cool water. Lakes get the grass and the weed, never the reef.</summary>
        void Underwater(uint h, Vector3 p, Vector3 at, Quaternion q, float size, in EvoWorld.Spot spot, float T)
        {
            float depth = spot.surf - spot.terrain;
            if (depth < 0.15f || T < 0.12f) return;                                   // a wet margin, or frozen over
            bool lake = spot.surf > EvoWorld.WaterLevel + 0.15f;
            float r = U(h, 3), w = U(h, 12);
            // beds come in patches: a slow noise over the planet
            float patch = Mathf.PerlinNoise(p.x * 0.045f + p.y * 0.031f + 17f, p.z * 0.045f - p.y * 0.027f + 5f);
            float warm = Edge(0.3f, 0.6f, T), cool = 1f - Edge(0.45f, 0.8f, T);
            if (!lake && depth < 2.4f && warm > 0f)
            {
                float reef = warm * Edge(0.35f, 0.6f, patch);
                if (r < 0.16f * reef) { Add(P.Coral, Matrix4x4.TRS(at, q, Vector3.one * size * (depth > 1f ? 1.4f : 1f))); return; }
                if (r < 0.26f * reef) { Add(w < 0.5f ? P.SeaFan : P.Anemone, Matrix4x4.TRS(at, q, Vector3.one * size * (w < 0.5f ? 1.6f : 1.2f))); return; }
            }
            if (depth < 1.4f && r > 0.7f && U(h, 22) < 0.55f * Edge(0.3f, 0.55f, 1f - patch)) { Add(P.SeaGrass, Matrix4x4.TRS(at, q, Vector3.one * size * 1.3f)); return; }
            if (depth > 0.5f && depth < 8f && U(h, 23) < 0.22f * (0.35f + 0.65f * cool) * Edge(0.3f, 0.5f, patch))
            {
                float tall = Mathf.Min(depth - 0.08f, depth * (0.65f + 0.3f * U(h, 24)));
                Add(P.Kelp, Matrix4x4.TRS(at, q, new Vector3(size * 1.4f, tall, size * 1.4f)));
            }
        }

        /// <summary>Where the grass grows thick (1) or leaves bare earth (0): patches some 4 to 10 m across, bigger and
        /// closer where it is wet, small and scattered in the dry belt and under trees. pb: a point on the base sphere; wd:
        /// signed distance to water (< 0 on land); T: mean temperature; under: tree cover 0..1. The ground shader works
        /// out the same mask (EvoGrass.hlsl EvoGrassPatch) to lay dark grassy soil under the patches: keep them alike.</summary>
        static float GrassPatch(Vector3 pb, float wd, float T, float under) => Edge(GrassCut(pb, wd, T, under) - 0.08f, GrassCut(pb, wd, T, under) + 0.14f, GrassPatchRaw(pb));
        static float GrassPatchRaw(Vector3 pb) => Noise3(pb * 0.17f + new Vector3(31.7f, 31.7f, 31.7f)) * 0.72f + Noise3(pb * 0.45f + new Vector3(3.1f, 3.1f, 3.1f)) * 0.28f;
        /// <summary>The patch noise level the grass starts above: lower (more grass) where it is wet, higher in the dry belt
        /// and under trees. A sheet carries this without the trees' part (its Y scale) and the shader adds that from the
        /// canopy map, as the ground does.</summary>
        static float GrassCut(Vector3 p, float wd, float T, float under) => Mathf.Lerp(0.42f, 0.2f, Edge(-30f, -6f, wd)) + 0.1f * EvoArid.Dry(p, T) + 0.12f * under;

        /// <summary>Where wildflowers gather (0..1): drifts a few metres across with plain lawn between (Inspo/STYLE.md 7).</summary>
        static float FlowerDrift(Vector3 pb) => Edge(0.58f, 0.8f, Noise3(pb * 0.23f + new Vector3(7.3f, 1.9f, 4.4f)));

        static float Frac(float x) => x - Mathf.Floor(x);
        /// <summary>EvoStyle.hlsl's EvoNoise3 (value noise from a sin-free hash), exactly, so CPU and GPU masks agree.</summary>
        static float Hash13(float x, float y, float z)
        {
            x = Frac(x * 0.1031f); y = Frac(y * 0.1031f); z = Frac(z * 0.1031f);
            float d = x * (z + 31.32f) + y * (y + 31.32f) + z * (x + 31.32f);
            x += d; y += d; z += d;
            return Frac((x + y) * z);
        }
        static float Noise3(Vector3 p)
        {
            float ix = Mathf.Floor(p.x), iy = Mathf.Floor(p.y), iz = Mathf.Floor(p.z);
            float fx = p.x - ix, fy = p.y - iy, fz = p.z - iz;
            float ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy), uz = fz * fz * (3 - 2 * fz);
            float a = Hash13(ix, iy, iz), b = Hash13(ix + 1, iy, iz), c = Hash13(ix, iy + 1, iz), d = Hash13(ix + 1, iy + 1, iz);
            float e = Hash13(ix, iy, iz + 1), g = Hash13(ix + 1, iy, iz + 1), h = Hash13(ix, iy + 1, iz + 1), k = Hash13(ix + 1, iy + 1, iz + 1);
            float l0 = Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy), l1 = Mathf.Lerp(Mathf.Lerp(e, g, ux), Mathf.Lerp(h, k, ux), uy);
            return Mathf.Lerp(l0, l1, uz);
        }

        /// <summary>Lay out one tile: every lattice cell in it, all of them (the draw thins them with distance by rank).</summary>
        void Build(Tile tile, float tick)
        {
            building = tile;
            var tileTrees = tileTreesT ??= new List<Vector3>(); var tileGrazed = tileGrazedT ??= new List<Vector3>();
            tile.built = true; tile.builtTick = tick; tile.count = 0; tile.ver++;
            for (int s = 0; s < tile.mats.Length; s++) { tile.mats[s]?.Clear(); tile.ranks[s]?.Clear(); }
            float Rr = world.BaseR, cell = Rr * Mathf.PI / 2f / N, half = cell * TileCells * 0.75f;
            // the trees and grazed plants close enough to reach into this tile
            tileTrees.Clear(); tileGrazed.Clear();
            foreach (var tp in trees) if ((tp - tile.centre).sqrMagnitude < (half + 6f) * (half + 6f)) tileTrees.Add(tp);
            foreach (var gp in grazed) if ((gp - tile.centre).sqrMagnitude < (half + 4f) * (half + 4f)) tileGrazed.Add(gp);
            // kill sites: bones on darkened earth while fresh; a ring of mushrooms comes up there later
            buildRank = 0f;
            foreach (var (kp, age) in kills)
            {
                if (TileOf(kp) != tile.key) continue;
                float yaw = Mathf.Repeat(kp.x * 37f + kp.z * 11f, 360f);
                if (age < 2500f) Put(P.Bones, kp, 1f, yaw, 0.01f);
                else if (age > 3500f) Put(P.MushroomRing, kp, 0.9f + 0.4f * Mathf.Repeat(kp.y, 1f), yaw, 0.01f);
            }
            int f = tile.face, i0 = tile.ti * TileCells, j0 = tile.tj * TileCells;
            for (int i = i0; i < i0 + TileCells; i++)
                for (int j = j0; j < j0 + TileCells; j++)
                {
                    uint h = Hash(f, i, j);
                    buildRank = U(h, 0) / Mathf.Max(1e-3f, density);   // its place in the thinning: kept while rank < share drawn
                    if (buildRank > 1f) continue;
                    var dir = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i + U(h, 1), j + U(h, 2), N)).normalized;
                    var p = dir * Rr;
                    if (cleared.Count > 0 && Cleared(p)) continue;                          // trampled: a nest or a home is here
                    var spot = world.SpotAt(p);
                    float size = 0.75f + 0.6f * U(h, 4);
                    var q = EvoPlanet.FrameRotation(p) * Quaternion.Euler(0, U(h, 8) * 360f, 0);
                    var at = dir * (Rr + spot.terrain - 0.02f);
                    float T = EvoPlanet.MeanTemperature(p, spot.terrain);
                    if (spot.wet)
                    {
                        Underwater(h, p, at, q, size, spot, T);
                        continue;
                    }
                    if (world.UnderRiver(p)) continue;                                      // a river ribbon runs over it
                    if (T < 0.17f)
                    {
                        // snowfields and snowy peaks: mostly bare snow, the odd snow-capped rock or ice pushing through,
                        // and frozen straw poking out of drifts toward the snow line
                        float sr = U(h, 3), edge = Edge(0.08f, 0.17f, T);
                        P sk = sr < 0.03f ? P.SnowRock : sr < 0.05f ? P.IceShards : sr < 0.05f + 0.16f * edge ? P.FrostTuft : P.Count;
                        if (sk != P.Count && Has(sk) && !(bare.Count > 0 && !Tilts(sk) && Bare(p))) Add(sk, Matrix4x4.TRS(at, Orient(sk, p, q), Vector3.one * size));
                        continue;
                    }
                    world.GroundFields(p, out float dirt, out float sand, out float wd);
                    float high = Edge(9f, 13f, spot.terrain);                               // toward the bare heights
                    float under = 0f;                                                       // 1 at a trunk .. 0 past the crown
                    foreach (var t in tileTrees) under = Mathf.Max(under, 1f - (t - p).magnitude / 5f);
                    float graze = 0f;                                                       // round a stripped plant
                    foreach (var g in tileGrazed) graze = Mathf.Max(graze, 1f - (g - p).magnitude / 2.8f);
                    float trail = Edge(5f, 18f, memory.Traffic(p, tick));
                    float digs = memory.Digging(p, tick);
                    float nesty = Edge(0.8f, 4f, memory.Nesting(p, tick));                 // a nesting ground: trampled, bedded, strewn with shell
                    float grassy = (1f - dirt) * (1f - sand) * (1f - 0.55f * under) * (1f - 0.75f * trail) * (1f - 0.85f * high) * (1f - 0.55f * nesty);
                    // the CG grass grows in patches (Savage Planet): thick islands with bare earth between, the islands
                    // bigger and closer where it is wet, small and scattered in the dry
                    float patch = 1f;
                    if (grassMat != null)
                    {
                        patch = GrassPatch(p, wd, T, under);
                        grassy *= Mathf.Lerp(0.12f, 1.25f, patch);
                    }
                    // the lawn: one sheet of tufts a cell, laid as a carpet over everything grassy; the shader shrinks away
                    // the tufts outside the patches (the cut rides in the sheet's Y scale). Cells wholly in a gap get none.
                    if (grassMat != null && graze < 0.25f && !(bare.Count > 0 && Bare(p)))
                    {
                        float lawn = (1f - dirt) * (1f - sand) * (1f - 0.75f * trail) * (1f - 0.85f * high) * (1f - 0.55f * nesty) * (1f - 0.4f * under);
                        float cold = Edge(0.34f, 0.2f, T), dryness = EvoArid.Dry(p, T);
                        float cut0 = GrassCut(p, wd, T, 0f);
                        if (lawn > 0.2f && U(h, 33) < lawn * 1.4f && U(h, 34) >= cold * 0.8f && GrassPatchRaw(p) > cut0 - 0.08f - 0.2f)
                        {
                            P sk = U(h, 35) < dryness * 0.8f ? P.GrassDry : wd > -10f + (U(h, 36) - 0.5f) * 10f ? P.GrassLush : P.GrassMeadow;
                            var cdir = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i + 0.5f, j + 0.5f, N)).normalized;   // the cell's middle: sheets tile
                            var cp = cdir * Rr;
                            float s = 0.95f + 0.15f * U(h, 37);
                            if (world.UnderRiver(cp, 0.6f * s) || world.SpotAt(cp).wet) goto noLawn;   // its tufts would stand in the shallows
                            var sq = world.Tilt(cp) * EvoPlanet.FrameRotation(cp) * Quaternion.Euler(0, U(h, 38) * 360f, 0);
                            Add(sk, Matrix4x4.TRS(cdir * (Rr + world.SpotAt(cp).terrain - 0.03f), sq, new Vector3(s, s * (1f + cut0), s)));
                        }
                    }
                    noLawn:
                    float roll = U(h, 3), lit = U(h, 11), w = U(h, 12);
                    P kind;
                    if (digs > 2f && U(h, 14) < 0.35f) kind = P.Mound;                     // where the diggers dig in
                    else if (U(h, 21) < nesty * 0.6f)                                         // where many nest: the ground shows it
                        kind = w < 0.10f ? P.Trail : w < 0.56f ? P.Stubble : w < 0.71f ? P.Eggshell : w < 0.83f ? P.Down : w < 0.93f ? P.Twigs : P.Trail;
                    else if (U(h, 15) < trail * 0.55f) kind = w < 0.06f ? P.Sprout : P.Trail;   // a worn route (seeds dropped along it sprout)
                    else if (high > 0.3f && U(h, 16) < 0.06f * high) kind = U(h, 18) < 0.3f ? P.Ore : P.Crystals;   // crystals, and veins of gold ore
                    else if (sand > 0.5f && U(h, 17) < 0.12f) kind = P.Algae;              // the glowing waterline
                    else if (sand > 0.35f && U(h, 20) < 0.1f * sand)                         // the beach: shells and driftwood washed up
                        kind = sand > 0.75f ? (w < 0.75f ? P.Shells : P.Driftwood) : (w < 0.7f ? P.DuneGrass : P.Driftwood);   // at the wet edge, dune grass above
                    else if (high > 0.25f && U(h, 19) < 0.22f * high)                         // the heights: scree, cushion moss, wiry tussock
                        kind = w < 0.4f ? P.Scree : w < 0.62f ? P.Cushion : P.Tussock;
                    else if (lit < under * 0.75f * (1f - sand))
                        kind = w < 0.45f ? P.Leaves : w < 0.68f ? P.Twigs : w < 0.74f && Has(P.Branch) ? P.Branch : w < 0.9f ? (wd > -25f || under > 0.5f ? P.Mushrooms : P.Twigs) : w < 0.96f ? P.Log : P.Stone;   // the floor of a wood
                    else if (roll < grassy * 0.8f)
                    {
                        float dry = EvoArid.Dry(p, T) * 0.8f, cold = Edge(0.34f, 0.2f, T);
                        float u = U(h, 9), v = U(h, 5);
                        if (graze > 0.2f && u < graze) kind = P.Stubble;                       // grazed short
                        else if (v < 0.015f + 0.14f * FlowerDrift(p)) kind = U(h, 6) < 0.62f ? P.FlowersLight : P.FlowersWarm;   // in drifts
                        else if (cold > 0.3f) kind = u < 0.45f * cold ? P.Lichen : u < 0.55f ? P.Moss : P.GrassMeadow;
                        else if (u < dry) kind = v < 0.2f ? P.Bladders : v < 0.35f ? P.Nubs : P.GrassDry;
                        else if (wd > -10f) kind = v < 0.3f ? P.Reeds : v < 0.4f ? P.Frond : v < 0.47f ? P.TallGrass : P.GrassLush;
                        else kind = v < 0.1f ? P.Moss : v < 0.17f ? P.Frond : v < 0.2f ? P.Puffballs : v < 0.24f ? P.Shrub : v < 0.255f ? P.Dandelion : P.GrassMeadow;
                    }
                    else if (roll < grassy * 0.8f + 0.05f + 0.3f * dirt + 0.08f * sand + 0.25f * high)
                        kind = w < 0.05f ? P.Stone : w < 0.06f ? P.Log : w < 0.35f && sand < 0.5f && high < 0.5f ? P.Twigs : high > 0.5f && w < 0.6f ? P.Lichen : P.Pebbles;
                    else continue;
                    if (!Has(kind)) continue;                                              // a parts-only kind without its part
                    if (bare.Count > 0 && (!Tilts(kind) || kind == P.Stone || kind == P.Pebbles && U(h, 23) < 0.75f) && Bare(p)) continue;   // a home or colony: nothing grows here, the bigger stones cleared off
                    if (woodBare.Count > 0 && Wood(kind) && WoodBare(p)) continue;          // the camp's wood cleared away
                    if (kind == P.Log) size = Mathf.Max(size, 0.8f) * (0.9f + 0.6f * U(h, 13));
                    if (CgGrass(kind))
                    {
                        if (Lawn(kind)) continue;                                           // the cell's sheet is its lawn
                        size *= Mathf.Lerp(0.6f, 1.15f, patch);                             // a patch's middle grows tall, its edge short
                    }
                    Add(kind, Matrix4x4.TRS(at, Orient(kind, p, q), Vector3.one * size));
                }
            // a sphere round what it holds, for culling (things stand up to a couple of metres; logs lie long)
            if (tile.count == 0) return;
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            foreach (var ml in tile.mats)
                if (ml != null)
                    foreach (var m in ml) { var c = new Vector3(m.m03, m.m13, m.m23); lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c); }
            tile.centre = (lo + hi) * 0.5f;
            tile.radius = (hi - lo).magnitude * 0.5f + 2.5f;
        }
    }
}
