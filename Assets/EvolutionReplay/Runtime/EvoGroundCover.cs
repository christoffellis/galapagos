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
    /// Placed on a fine cube-map lattice (fixed on the planet, so nothing pops or shuffles as the camera moves); thins
    /// out and shrinks toward the edge instead of stopping at a line.</summary>
    public sealed class EvoGroundCover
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

        static bool Sways(P p) => p <= P.Reeds || p == P.Sprout || p == P.TallGrass || p == P.Dandelion || p == P.Tussock || p == P.DuneGrass;
        static bool Shadows(P p) => p == P.Stone || p == P.Log || p == P.Crystals || p == P.Mound || p == P.Bones || p == P.Ore || p == P.Shrub || p == P.Branch
                                    || p == P.Driftwood || p == P.SnowRock || p == P.IceShards;

        /// <summary>Use the authored parts (EvoParts, made in Blender with the palette) in place of the primitive
        /// protos: grass clumps tinted by climate, flowers, fronds, reeds, bladder pods, mushrooms, stones, logs, twigs,
        /// litter, crystals and coral; scree, cushion moss and tussock on the heights; shells, driftwood and dune grass on
        /// the beaches; snow-capped rocks, ice shards and frozen straw in the snow. Kinds with two variants alternate by position. Kinds without a part stay
        /// procedural (moss, lichen, puffballs, nubs, algae, bones, trails, mounds, sprouts); dandelions are dropped.</summary>
        public void UseParts(EvoParts parts)
        {
            var rng = new System.Random(99);
            var own = EvoParts.Own; var one = Vector3.one;
            Mesh One(string name, Color col, Vector3 scale)
            {
                var part = parts.Get(name); if (part == null) return null;
                var mb = new EvoWorld.MeshBuilder();
                mb.Add(part, Matrix4x4.Scale(scale), col, rng, 0.04f);
                return mb.ToMesh("Evo Cover " + name);
            }
            void Set(P kind, Mesh a, Mesh b = null) { if (a == null) return; protos[(int)kind] = a; protos2[(int)kind] = b; }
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
            Set(P.Shrub, One("Bush_C_Far", ShrubCol, one * 0.3f));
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
            builtFace = -1;                                                   // rebuild with them
        }

        // climate tints for grass (palette entries; the parts keep their painted light and shade)
        static readonly Color GrassLushCol = EvoPalette.Get(30), GrassMeadowCol = EvoPalette.Get(36), GrassDryCol = EvoPalette.Get(26),
                              StubbleCol = EvoPalette.Get(25), ShrubCol = EvoPalette.Get(30),
                              TussockCol = EvoPalette.Get(37), DuneCol = EvoPalette.Get(38);

        /// <summary>Two variants of a kind alternate by where they stand.</summary>
        void Add(P kind, Matrix4x4 m)
        {
            int k = (int)kind;
            bool alt = protos2[k] != null && (Mathf.FloorToInt(m.m03 * 7.3f + m.m13 * 3.1f + m.m23 * 5.7f) & 1) == 1;
            (alt ? lists2 : lists)[k].Add(m);
        }
        bool Has(P kind) => protos[(int)kind] != null;

        readonly ReplayData data;
        readonly EvoWorld world;
        public readonly EvoGroundMemory memory;
        readonly Mesh[] protos = new Mesh[(int)P.Count], protos2 = new Mesh[(int)P.Count];
        readonly List<Matrix4x4>[] lists = new List<Matrix4x4>[(int)P.Count], lists2 = new List<Matrix4x4>[(int)P.Count];
        readonly RenderParams[] rps = new RenderParams[(int)P.Count];
        static readonly Matrix4x4[] buf = new Matrix4x4[1023];

        public float minRadius = 24f, maxRadius = 42f;   // the patch grows as the camera pulls back
        public float showBelow = 110f;                    // camera distance under which it is drawn
        public float density = 1f;                        // 0..1: share of the lattice cells used
        const int N = 560;                                // lattice cells per cube-face edge (about 0.9 units)
        int builtFace = -1, builtI, builtJ;
        float builtRadius, builtTick = float.NegativeInfinity;
        readonly List<Vector3> trees = new List<Vector3>(), grazed = new List<Vector3>();
        readonly List<(Vector3 p, float age)> kills = new List<(Vector3, float)>();

        public EvoGroundCover(ReplayData data, EvoWorld world, Material mat)
        {
            this.data = data; this.world = world;
            memory = new EvoGroundMemory(data);
            for (int k = 0; k < lists.Length; k++) { lists[k] = new List<Matrix4x4>(1024); lists2[k] = new List<Matrix4x4>(256); }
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
            {   // a worn patch of trail: flattened bare earth
                var mb = MB();
                mb.Add(cap, Matrix4x4.TRS(new Vector3(0, 0.004f, 0), Quaternion.identity, new Vector3(0.65f, 0.008f, 0.5f)), EvoPalette.Get(25), rng, 0.06f, 0.08f);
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
            var swayMat = new Material(mat) { name = "Evo Cover (sway)" };
            swayMat.EnableKeyword("_EVO_SWAY");
            for (int p = 0; p < (int)P.Count; p++)
                rps[p] = new RenderParams(Sways((P)p) ? swayMat : mat)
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

        /// <summary>Rebuild the floor on the next Draw (something it reads changed: the player's home).</summary>
        public void Invalidate() => builtFace = -1;

        public void Draw(Vector3 target, float camDistance, float tick, bool draw = true)
        {
            if (!data.IsPlanet) return;
            memory.Update(tick);                                              // keep remembering even when not drawn
            if (camDistance > showBelow) return;
            float radius = Mathf.Clamp(camDistance * 0.8f, minRadius, maxRadius);
            int f = EvoPlanet.FaceCoords(EvoPlanet.ToSim(target), N, out float fi, out float fj);
            int ci = Mathf.FloorToInt(fi), cj = Mathf.FloorToInt(fj);
            if (f != builtFace || Mathf.Abs(ci - builtI) > 3 || Mathf.Abs(cj - builtJ) > 3 || Mathf.Abs(radius - builtRadius) > builtRadius * 0.2f
                || Mathf.Abs(tick - builtTick) > 400f)                       // the floor changes with the sim (trails, kills, grazing)
                Rebuild(f, ci, cj, radius, target, tick);
            if (!draw) return;
            for (int p = 0; p < (int)P.Count; p++)
            {
                Submit(p, protos[p], lists[p]);
                Submit(p, protos2[p], lists2[p]);
            }
        }

        void Submit(int p, Mesh mesh, List<Matrix4x4> l)
        {
            if (mesh == null) return;
            for (int o = 0; o < l.Count; o += buf.Length)
            {
                int n = Mathf.Min(buf.Length, l.Count - o);
                l.CopyTo(o, buf, 0, n);
                Graphics.RenderMeshInstanced(rps[p], mesh, 0, buf, n);
            }
        }

        /// <summary>What the sim is doing round here: living trees (litter collects under them), stripped plants (grazed
        /// rings), and recent kills (bones now, mushrooms later).</summary>
        void Gather(Vector3 target, float radius, float tick)
        {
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

        void Rebuild(int f, int ci, int cj, float radius, Vector3 target, float tick)
        {
            builtFace = f; builtI = ci; builtJ = cj; builtRadius = radius; builtTick = tick;
            foreach (var l in lists) l.Clear();
            foreach (var l in lists2) l.Clear();
            Gather(target, radius, tick);
            // kill sites: bones on darkened earth while fresh; a ring of mushrooms comes up there later
            foreach (var (kp, age) in kills)
            {
                float yaw = Mathf.Repeat(kp.x * 37f + kp.z * 11f, 360f);
                if (age < 2500f) Put(P.Bones, kp, 1f, yaw, 0.01f);
                else if (age > 3500f) Put(P.MushroomRing, kp, 0.9f + 0.4f * Mathf.Repeat(kp.y, 1f), yaw, 0.01f);
            }
            float Rr = world.BaseR, cell = Rr * Mathf.PI / 2f / N;
            int r = Mathf.CeilToInt(radius / cell);
            for (int di = -r; di <= r; di++)
                for (int dj = -r; dj <= r; dj++)
                {
                    float dn = Mathf.Sqrt(di * di + dj * dj) / r;           // 0 at the centre .. 1 at the edge
                    if (dn > 1f) continue;
                    int i = ci + di, j = cj + dj;
                    if (i < 0 || j < 0 || i >= N || j >= N) continue;
                    uint h = Hash(f, i, j);
                    // progressive culling: thinner and smaller toward the edge, so it fades out instead of ending
                    float keep = density * (1f - Edge(0.6f, 1f, dn));
                    if (U(h, 0) > keep) continue;
                    var dir = EvoPlanet.ToUnity(EvoPlanet.FaceDir(f, i + U(h, 1), j + U(h, 2), N)).normalized;
                    var p = dir * Rr;
                    if (cleared.Count > 0 && Cleared(p)) continue;                          // trampled: a nest or a home is here
                    var spot = world.SpotAt(p);
                    float size = (0.75f + 0.6f * U(h, 4)) * Mathf.Lerp(1f, 0.55f, Edge(0.6f, 1f, dn));
                    var q = EvoPlanet.FrameRotation(p) * Quaternion.Euler(0, U(h, 8) * 360f, 0);
                    var at = dir * (Rr + spot.terrain - 0.02f);
                    float T = EvoPlanet.MeanTemperature(p, spot.terrain);
                    if (spot.wet)
                    {
                        // coral in warm shallows
                        if (T > 0.3f && spot.surf - spot.terrain < 0.9f && U(h, 3) < 0.07f) Add(P.Coral, Matrix4x4.TRS(at, q, Vector3.one * size));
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
                    foreach (var t in trees) under = Mathf.Max(under, 1f - (t - p).magnitude / 5f);
                    float graze = 0f;                                                       // round a stripped plant
                    foreach (var g in grazed) graze = Mathf.Max(graze, 1f - (g - p).magnitude / 2.8f);
                    float trail = Edge(5f, 18f, memory.Traffic(p, tick));
                    float digs = memory.Digging(p, tick);
                    float nesty = Edge(0.8f, 4f, memory.Nesting(p, tick));                 // a nesting ground: trampled, bedded, strewn with shell
                    float grassy = (1f - dirt) * (1f - sand) * (1f - 0.55f * under) * (1f - 0.75f * trail) * (1f - 0.85f * high) * (1f - 0.55f * nesty);
                    float roll = U(h, 3), lit = U(h, 11), w = U(h, 12);
                    P kind;
                    if (digs > 2f && U(h, 14) < 0.35f) kind = P.Mound;                     // where the diggers dig in
                    else if (U(h, 21) < nesty * 0.6f)                                         // where many nest: the ground shows it
                        kind = w < 0.36f ? P.Bedding : w < 0.56f ? P.Stubble : w < 0.71f ? P.Eggshell : w < 0.83f ? P.Down : w < 0.93f ? P.Twigs : P.Trail;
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
                        float dry = Mathf.Clamp01((T - 0.86f) * 6f) * 0.8f, cold = Edge(0.34f, 0.2f, T);
                        float u = U(h, 9), v = U(h, 5);
                        if (graze > 0.2f && u < graze) kind = P.Stubble;                       // grazed short
                        else if (v < 0.04f) kind = U(h, 6) < 0.5f ? P.FlowersLight : P.FlowersWarm;
                        else if (cold > 0.3f) kind = u < 0.45f * cold ? P.Lichen : u < 0.55f ? P.Moss : P.GrassMeadow;
                        else if (u < dry) kind = v < 0.2f ? P.Bladders : v < 0.35f ? P.Nubs : P.GrassDry;
                        else if (wd > -10f) kind = v < 0.3f ? P.Reeds : v < 0.4f ? P.Frond : v < 0.47f ? P.TallGrass : P.GrassLush;
                        else kind = v < 0.1f ? P.Moss : v < 0.17f ? P.Frond : v < 0.2f ? P.Puffballs : v < 0.24f ? P.Shrub : v < 0.255f ? P.Dandelion : P.GrassMeadow;
                    }
                    else if (roll < grassy * 0.8f + 0.05f + 0.3f * dirt + 0.08f * sand + 0.25f * high)
                        kind = w < 0.05f ? P.Stone : w < 0.06f ? P.Log : w < 0.35f && sand < 0.5f && high < 0.5f ? P.Twigs : high > 0.5f && w < 0.6f ? P.Lichen : P.Pebbles;
                    else continue;
                    if (!Has(kind)) continue;                                              // a parts-only kind without its part
                    if (bare.Count > 0 && !Tilts(kind) && Bare(p)) continue;                // a home or colony: nothing grows here
                    if (kind == P.Log) size = Mathf.Max(size, 0.8f) * (0.9f + 0.6f * U(h, 13));
                    Add(kind, Matrix4x4.TRS(at, Orient(kind, p, q), Vector3.one * size));
                }
        }
    }
}
