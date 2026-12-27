using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>The sim's food plants, drawn instanced so each one can change as the replay plays:
    /// fruit comes and goes as it is eaten and regrows, a trampled plant withers, a worn-out one dies back
    /// to a bare stump, and a new one sprouts and grows in.
    /// Kinds: bush, tree (tall: needs reach or wings), island, kelp, thorn (dry country), nut (hard shells).
    /// On runs where plants evolve, every plant's genes set how it looks: height, leaf colour (lineages drift
    /// apart), cold-hardy plants turn dark and needle-leaved, thorns bristle, wind-seeded plants carry pale
    /// seed puffs, and the fruit's colour and size follow its sweetness. Plants flower before they fruit.
    /// Habitat forms: wetroot plants stand on stilt roots ringed by reeds (mangroves), broad-leaved jungle plants
    /// spread huge drooping leaves (trees trail vines), succulents turn waxy blue-green and become cactus
    /// columns, baobab-like bottle trunks or prickly-pear pads.
    /// Meshes are built lazily for each look in use and cached.</summary>
    public sealed class EvoPlants
    {
        readonly ReplayData data;
        readonly EvoWorld world;
        RenderParams rp;
        const int Variants = 3, HueBins = 16;
        enum Style { Bush, Tree, Island, Kelp, Thorn, Nut }
        readonly Style[] styleOf;                          // per bush kind index
        readonly Dictionary<int, Mesh> bodyCache = new Dictionary<int, Mesh>(), fruitCache = new Dictionary<int, Mesh>();
        /// <summary>Authored parts (crowns, trunks, bush bodies, fruit) the plants are assembled from; null: primitives only.</summary>
        public EvoParts parts;
        readonly Dictionary<Mesh, List<Matrix4x4>> batch = new Dictionary<Mesh, List<Matrix4x4>>(), batchFar = new Dictionary<Mesh, List<Matrix4x4>>();
        RenderParams rpFar;
        // performance (planet): plants past the horizon or far away aren't drawn; beyond NearDist they use a simpler
        // shared look (no thorns, puffs, roots, big leaves or fruit) and cast no shadow; new looks are built a few per frame
        public float NearDist = 70f, MaxDist = 180f;     // (MaxDist was 240: cut for frame rate)
        /// <summary>Within this, fruit, nuts and seed pods use their detailed models (beyond, the cheap "_Far" ones).</summary>
        public float FruitCloseDist = 18f;
        const int BuildsPerFrame = 6;
        int builds;
        // the plant being drawn is in view (EvoCull): only those spend the build budget, so a tree coming into view
        // isn't kept waiting behind ones round the back of the camera
        bool inView = true;
        readonly Matrix4x4[] chunk = new Matrix4x4[1023];
        // L-tree bodies with how grown each is (_EvoGrow: its thorns and aerial roots grow in with it, EvoVertexLit EvoEmerge)
        readonly Dictionary<Mesh, (List<Matrix4x4> m, List<float> g)> growBatch = new Dictionary<Mesh, (List<Matrix4x4>, List<float>)>(),
                                                                       growBatchFar = new Dictionary<Mesh, (List<Matrix4x4>, List<float>)>();
        readonly float[] growChunk = new float[1023];
        MaterialPropertyBlock growProps;
        static readonly int GrowId = Shader.PropertyToID("_EvoGrow");
        public int drawn, deadCount;
        /// <summary>Ground kept bare (the player's home, SimRun.HOME_CLEAR): no plant is drawn inside, dead or alive.</summary>
        public readonly List<(Vector3 p, float r2)> clearings = new List<(Vector3, float)>();
        readonly Mesh damMesh = DamMesh();
        readonly int giH, giTh, giSu, giCo, giWi, giLh, giFh, giWr, giBl, giSc, giRu;

        // each style's starting genes (as in sim.py): height, leaf hue, fruit hue, thorns
        static readonly float[] DefH = { 0.6f, 2.0f, 0.6f, 0.6f, 0.7f, 1.0f };
        static readonly float[] DefLeaf = { 0.31f, 0.33f, 0.30f, 0.38f, 0.24f, 0.27f };
        static readonly float[] DefFruit = { 0.97f, 0.08f, 0.90f, 0.15f, 0.78f, 0.07f };
        static readonly float[] DefThorn = { 0.05f, 0f, 0f, 0f, 1f, 0f };

        /// <summary>The visible traits of a plant, binned so plants that look alike share a mesh.</summary>
        struct Look
        {
            public int leaf, cold, thorn, wind, fruit, sugar, wet, broad, succ, run;
            public float hRel;                     // height relative to its kind's start
            public int BodyKey(int s, int v, int state) => ((((((((((s * Variants + v) * 3 + state) * HueBins + leaf) * 3 + cold) * 3 + thorn) * 2 + wind) * 2 + wet) * 2 + broad) * 2 + succ) * 2 + run);
            // fruit sits on the canopy, so everything that changes the canopy's shape is in its key
            public int FruitKey(int s, int v, int level) => (((((s * Variants + v) * 5 + level) * HueBins + fruit) * 3 + sugar) * 3 + cold) * 4 + succ * 2 + broad;
        }

        /// <summary>The leaf hue this world's light favours (Sim.LeafLight; the director sets it before the world is built).
        /// Earth's green, 0.31, for runs made before stars and air could be chosen.</summary>
        public static float LeafCentre = 0.31f;
        // leaf hue differences are exaggerated so lineages that have drifted apart are easy to tell apart: round the hue
        // the light favours (so a plant at the best hue shows its true colour), the short way round the hue circle
        static int LeafBin(float hue)
        {
            float d = Mathf.Repeat(hue - LeafCentre + 0.5f, 1f) - 0.5f;
            return Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(LeafCentre + d * 2.2f, 1f) * HueBins), 0, HueBins - 1);
        }
        static int HueBin(float hue) => Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(hue, 1f) * HueBins), 0, HueBins - 1);

        static Look DefaultLook(Style st)
        {
            int s = (int)st;
            return new Look { leaf = LeafBin(DefLeaf[s] - 0.31f + LeafCentre), cold = 0, thorn = DefThorn[s] > 0.6f ? 2 : 0, wind = 0,
                              fruit = HueBin(DefFruit[s]), sugar = 1, hRel = 1f };
        }

        Look LookOf(in ReplayData.PlantLife l, Style st)
        {
            float h = data.PlantGene(l, giH), th = data.PlantGene(l, giTh), su = data.PlantGene(l, giSu);
            float co = data.PlantGene(l, giCo), wi = data.PlantGene(l, giWi);
            return new Look
            {
                leaf = LeafBin(data.PlantGene(l, giLh)), fruit = HueBin(data.PlantGene(l, giFh)),
                cold = co < 0.33f ? 0 : co < 0.66f ? 1 : 2,
                thorn = th < 0.25f ? 0 : th < 0.65f ? 1 : 2,
                wind = wi > 0.55f && st != Style.Kelp ? 1 : 0,
                sugar = su < 0.8f ? 0 : su < 1.35f ? 1 : 2,
                hRel = Mathf.Clamp(h / DefH[(int)st], 0.4f, 3f),
                wet = giWr >= 0 && st != Style.Kelp && data.PlantGene(l, giWr) > 0.5f ? 1 : 0,
                broad = giBl >= 0 && data.PlantGene(l, giBl) > 0.5f ? 1 : 0,
                succ = giSc >= 0 && st != Style.Kelp && data.PlantGene(l, giSc) > (st == Style.Thorn ? 0.85f : 0.5f) ? 1 : 0,
                run = giRu >= 0 && st != Style.Kelp && data.PlantGene(l, giRu) > 0.5f ? 1 : 0,
            };
        }

        /// <summary>A beaver-style dam: logs and sticks heaped across the stream (local x along the stream).</summary>
        static Mesh DamMesh()
        {
            var mb = new EvoWorld.MeshBuilder();
            var rng = new System.Random(77);
            var log = Prim.Cylinder(5); var stone = Prim.Icosphere(0);
            Color bark = EvoPalette.Bark, pale = EvoPalette.BarkDead;
            for (int q = 0; q < 9; q++)
            {
                float z = (q - 4) * 0.55f, y = 0.25f + (q % 3) * 0.22f;
                float len = 2.2f + (float)rng.NextDouble() * 1.4f;
                mb.Add(log, Matrix4x4.TRS(new Vector3((float)(rng.NextDouble() - 0.5) * 0.8f, y, z * 0.6f),
                                          Quaternion.Euler(0, 75 + (float)rng.NextDouble() * 30, 90 + (float)(rng.NextDouble() - 0.5) * 20),
                                          new Vector3(0.16f, len, 0.16f)), q % 4 == 0 ? pale : bark, rng, 0.1f);
            }
            for (int q = 0; q < 6; q++)
                mb.Add(stone, Matrix4x4.TRS(new Vector3((float)(rng.NextDouble() - 0.5) * 1.4f, 0.1f, (q - 2.5f) * 0.7f), Quaternion.Euler(q * 30, q * 50, 0), new Vector3(0.4f, 0.25f, 0.35f)),
                       EvoPalette.Stone, rng, 0.12f, 0.1f);
            return mb.ToMesh("Dam");
        }

        public EvoPlants(ReplayData data, EvoWorld world, Material mat)
        {
            this.data = data; this.world = world;
            mat.enableInstancing = true;
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            rpFar = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true,
                                            worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            styleOf = new Style[data.bushKinds.Count];
            for (int k = 0; k < styleOf.Length; k++)
                styleOf[k] = data.bushKinds[k] switch
                {
                    "tree" => Style.Tree, "island" => Style.Island, "kelp" => Style.Kelp,
                    "thorn" => Style.Thorn, "nut" => Style.Nut, _ => Style.Bush,
                };
            var gn = data.plantGeneNames;
            giH = gn.IndexOf("height"); giTh = gn.IndexOf("thorns"); giSu = gn.IndexOf("sugar"); giCo = gn.IndexOf("cold");
            giWi = gn.IndexOf("wind"); giLh = gn.IndexOf("leaf_hue"); giFh = gn.IndexOf("fruit_hue");
            giWr = gn.IndexOf("wetroot"); giBl = gn.IndexOf("broadleaf"); giSc = gn.IndexOf("succulent"); giRu = gn.IndexOf("runners");
            if (giH < 0 || giTh < 0 || giSu < 0 || giCo < 0 || giWi < 0 || giLh < 0 || giFh < 0) giH = -1;
        }

        Mesh BodyMesh(Style st, int v, int state, in Look lk, bool far)
        {
            int key = lk.BodyKey((int)st, v, state) * 2 + (far ? 1 : 0);
            if (bodyCache.TryGetValue(key, out var m)) return m;
            if (builds >= BuildsPerFrame || !inView)         // out of build budget this frame (or out of view): the kind's plain look for now
            {
                Prov(0);
                var dl = DefaultLook(st); int dk = dl.BodyKey((int)st, v, state) * 2 + (far ? 1 : 0);
                if (!bodyCache.TryGetValue(dk, out m)) bodyCache[dk] = m = Body(st, v, state, dl, far);
                return m;
            }
            builds++;
            return bodyCache[key] = Body(st, v, state, lk, far);
        }

        Mesh FruitMesh(Style st, int v, int level, in Look lk, bool close)
        {
            int key = lk.FruitKey((int)st, v, level) * 2 + (close ? 1 : 0);
            if (fruitCache.TryGetValue(key, out var m)) return m;
            if (builds >= BuildsPerFrame || !inView) { Prov(1); return close ? FruitMesh(st, v, level, lk, false) : null; }   // the cheap one meanwhile
            builds++;
            return fruitCache[key] = Fruit(st, v, level, lk, close);
        }

        /// <summary>Plant b's leaf colour as it is drawn (its kind and its genes now), for the grass round it (EvoCanopy).</summary>
        public Color LeafColourOf(int b, float tick)
        {
            // as drawn: a withered plant (vigour under 0.4) wears its leaves wilted, olive-brown
            data.BushAt(b, tick, out _, out _, out float vig, out bool dead, out _);
            int state = dead ? 2 : vig < 0.4f ? 1 : 0;
            if (data.HasPlantGenes)
            {
                var life = data.PlantAt(b, tick);
                var st = styleOf[Mathf.Clamp(life.kind, 0, styleOf.Length - 1)];
                return Wilt(LeafColour(st, giH >= 0 ? LookOf(life, st) : DefaultLook(st)), state);
            }
            var s = styleOf[Mathf.Clamp(Mathf.RoundToInt(data.bushes[b].z), 0, styleOf.Length - 1)];
            return Wilt(LeafColour(s, DefaultLook(s)), state);
        }

        // ------------------------------------------------------------ colours
        static Color LeafColour(Style st, in Look lk)
        {
            float sat, val;
            switch (st)
            {
                case Style.Tree: sat = 0.62f; val = 0.44f; break;
                case Style.Island: sat = 0.58f; val = 0.62f; break;
                case Style.Kelp: sat = 0.6f; val = 0.48f; break;
                case Style.Thorn: sat = 0.45f; val = 0.38f; break;
                case Style.Nut: sat = 0.58f; val = 0.5f; break;
                default: sat = 0.62f; val = 0.56f; break;
            }
            float hue = (lk.leaf + 0.5f) / HueBins;
            hue = Mathf.Repeat(hue + (0.45f - hue) * 0.12f * lk.cold, 1f);            // hardy: toward blue-green...
            val *= 1f - 0.13f * lk.cold; sat *= 1f - 0.08f * lk.cold;                    // ...and darker
            if (lk.succ == 1) { hue = Mathf.Repeat(hue + (0.43f - hue) * 0.5f, 1f); sat *= 0.55f; val = Mathf.Min(1f, val * 1.2f); }   // waxy
            if (lk.broad == 1) { sat = Mathf.Min(1f, sat * 1.15f); val *= 0.9f; }                                                      // lush, glossy
            return EvoPalette.SnapHue(hue, sat, val);
        }

        static Color FruitColour(Style st, in Look lk)
        {
            float hue = (lk.fruit + 0.5f) / HueBins;
            if (st == Style.Nut) return EvoPalette.Snap(Color.HSVToRGB(hue, 0.55f + 0.05f * lk.sugar, 0.45f + 0.06f * lk.sugar));
            return EvoPalette.Snap(Color.HSVToRGB(hue, 0.72f + 0.06f * lk.sugar, 0.78f + 0.08f * lk.sugar));   // sweeter: richer, glossier
        }

        static Color FlowerColour(in Look lk)
        {
            float hue = Mathf.Repeat((lk.fruit + 0.5f) / HueBins + 0.06f, 1f);
            return EvoPalette.Snap(Color.HSVToRGB(hue, 0.42f, 1f));
        }

        static readonly Color Bark = EvoPalette.Bark, ThornCol = EvoPalette.Thorn, Fluff = EvoPalette.Mist;

        static Color Wilt(Color c, int state) =>
            state == 0 ? c : state == 1 ? EvoPalette.Snap(Color.Lerp(c, EvoPalette.Wilted, 0.6f)) : EvoPalette.Dead;

        // ------------------------------------------------------------ shapes (local: ground at y = 0)
        // the art style (Shaders/EvoStyle.hlsl): canopies, trunks and conifer tiers are soft rounded clumps like the
        // creatures; leaves, thorns and blades stay crisp
        static readonly Prim Blob = Prim.Icosphere(2).Smooth(), Gem = Prim.Icosphere(0), Trunk = Prim.Cylinder(7).Smooth(),
                             Blade = Prim.Cone(3), Spire = Prim.Cone(8).Smooth(), Spike = Prim.Cone(4), Stalk = Prim.Cylinder(3);

        /// <summary>An authored part by name (its far version when far), or the primitive it stands in for.</summary>
        Prim Part(string name, bool far, Prim fallback) => parts != null ? parts.Get(name, far, fallback) : fallback;

        // ------------------------------------------------------------ form: what a plant is made of, and where its canopy is
        /// <summary>How a piece of the body is coloured.</summary>
        enum Tone { Leaf, Bark, Dead, Thorn, Pale }

        struct Piece
        {
            public string part; public Prim fallback; public Matrix4x4 m; public Tone tone;
            public float shade, jitter, wobble;
            public bool nearOnly;                        // left off the far copy (an L-tree's thorns, hanging roots)
        }

        /// <summary>A leafy mass of the canopy as an ellipsoid (plant space, y up).</summary>
        struct Mass { public Vector3 c, r; }

        /// <summary>A plant's structure for one look: the pieces its body is built from, its canopy masses, its trunk and
        /// how far it spreads. The body, every mod (thorns, seed puffs, jungle leaves, vines, stilt roots, runners) and the
        /// fruit and flowers all come from the same Form, so they sit on the canopy that is actually drawn.</summary>
        sealed class Form
        {
            public readonly List<Piece> pieces = new List<Piece>();
            public readonly List<Mass> canopy = new List<Mass>();
            public float trunkTop, trunkR = 0.12f;      // height the trunk reaches (0: none) and its radius at the base
            public float foot = 0.6f;                    // how far the plant spreads over the ground
            public Vector3 centre;
            public float size = 1f;                      // a typical canopy radius (mods scale with it)
            public float unit = 1f;                      // L-trees: Form units per planet unit (EvoPlants.LTreeUnit)
            public bool broad;                             // L-trees: drawn leaf by leaf, not as crown pieces (large-leaved rosettes, agaves, palms)
            public Habit habit;                            // L-trees: the local look it has where it stands
            public Vector3 crownAt;                        // palms: the top of the trunk
            public float weep;                             // L-trees: 0..1, down-bending branches hang their leaves in strands
            public float leafCard = 1f;                  // L-trees: leaf card size (its leaf genes: bigger, broader leaves)
            public float fluff;                          // L-trees: its fruit's seed fluff (the fruit cells' spikiness)
            public float luminous;                       // L-trees: how much its leaves glow at night (its leaf colour gene)
            public bool lsys;                            // an L-tree: its features are its own (no gene mods)

            /// <summary>A piece that carries its own colours (and growth data): placed as it is.</summary>
            public void Own(Prim prim, Tone tone, bool nearOnly = false)
                => pieces.Add(new Piece { fallback = prim, m = Matrix4x4.identity, tone = tone, shade = 1f, jitter = 0.04f, nearOnly = nearOnly });

            public void Add(string part, Prim fallback, Vector3 at, Quaternion q, Vector3 s, Tone tone, float shade = 1f, float jitter = 0.1f, float wobble = 0f)
                => pieces.Add(new Piece { part = part, fallback = fallback, m = Matrix4x4.TRS(at, q, s), tone = tone, shade = shade, jitter = jitter, wobble = wobble });

            /// <summary>A leafy piece in the unit sphere (crowns, lobes): it is also a canopy mass.</summary>
            public void Leafy(string part, Prim fallback, Vector3 at, float yaw, Vector3 s, float shade = 1f, float jitter = 0.1f, float wobble = 0.1f)
            {
                Add(part, fallback, at, Quaternion.Euler(0, yaw, 0), s, Tone.Leaf, shade, jitter, wobble);
                canopy.Add(new Mass { c = at, r = s });
            }

            public void Mass(Vector3 c, Vector3 r) => canopy.Add(new Mass { c = c, r = r });

            public void Done()
            {
                if (canopy.Count == 0) { centre = new Vector3(0, Mathf.Max(0.3f, trunkTop), 0); size = 0.5f; return; }
                Vector3 sum = Vector3.zero; float w = 0f, reach = 0f, rad = 0f;
                foreach (var m in canopy)
                {
                    float vol = m.r.x * m.r.y * m.r.z;
                    sum += m.c * vol; w += vol;
                    reach = Mathf.Max(reach, new Vector2(m.c.x, m.c.z).magnitude + Mathf.Max(m.r.x, m.r.z));
                    rad = Mathf.Max(rad, Mathf.Max(m.r.x, m.r.z));
                }
                centre = sum / Mathf.Max(1e-5f, w);
                foot = Mathf.Max(foot, reach);
                size = Mathf.Max(0.3f, Mathf.Max(rad, reach * 0.7f));
            }

            /// <summary>The outer surface of the canopy seen from its centre along dir, and its normal there.</summary>
            public Vector3 Surface(Vector3 dir, out Vector3 nrm)
            {
                dir.Normalize();
                float best = -1f; nrm = dir;
                foreach (var m in canopy)
                {
                    // ray against the ellipsoid, in the space where it is a unit sphere: take the far hit
                    var o = Div(centre - m.c, m.r); var d = Div(dir, m.r);
                    float a = Vector3.Dot(d, d), b = 2f * Vector3.Dot(o, d), c = Vector3.Dot(o, o) - 1f, disc = b * b - 4f * a * c;
                    if (disc < 0f) continue;
                    float t = (-b + Mathf.Sqrt(disc)) / (2f * a);
                    if (t <= best) continue;
                    best = t;
                    var p = centre + dir * t;
                    nrm = Div(Div(p - m.c, m.r), m.r).normalized;
                }
                return best > 0f ? centre + dir * best : centre + dir * size * 0.5f;
            }

            static Vector3 Div(Vector3 a, Vector3 b) => new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);
        }

        /// <summary>Directions spread evenly round a band of the sphere (y from yMin to yMax), a golden-angle spiral.</summary>
        static Vector3 Spread(int q, int n, float yMin, float yMax, float phase)
        {
            float y = Mathf.Lerp(yMin, yMax, (q + 0.5f) / n), a = q * 2.39996f + phase, rr = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
            return new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
        }

        bool Has(string part) => parts != null && parts.Get(part) != null;

        /// <summary>Turn a directional part (authored reaching along the ground) to reach along `toward`.</summary>
        static Quaternion Reach(Prim p, Vector3 toward)
        {
            toward.y = 0f;
            if (toward.sqrMagnitude < 1e-6f) toward = Vector3.right;
            return Quaternion.FromToRotation(p.reach, toward.normalized);
        }

        Vector3 ThornScale(float len) => Has("Thorn") ? new Vector3(len * 0.8f, len, len * 0.8f) : new Vector3(0.06f, len, 0.06f);

        Form FormOf(Style st, int variant, int state, in Look lk)
        {
            var f = new Form();
            float r = variant / (float)Variants + 0.1f, shrink = state == 1 ? 0.82f : 1f;
            bool dead = state == 2;
            switch (st)
            {
                case Style.Kelp:
                {
                    if (dead) break;   // dead kelp is just gone
                    var rng = new System.Random(1000 + variant * 7);
                    for (int q = 0; q < 4; q++)
                    {
                        float ox = (float)(rng.NextDouble() - 0.5) * 1.6f, oz = (float)(rng.NextDouble() - 0.5) * 1.6f;
                        f.Add(null, Blade, new Vector3(ox, 0, oz), Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 20, (float)rng.NextDouble() * 360, 0),
                              new Vector3(0.22f, shrink, 0.22f), Tone.Leaf, 1f, 0.06f);
                    }
                    f.Mass(new Vector3(0, 0.55f, 0), new Vector3(0.9f, 0.5f, 0.9f));
                    break;
                }
                case Style.Tree:
                {
                    float s = 1.6f + r * 0.6f;
                    bool conifer = lk.cold == 2 || (lk.cold == 1 && variant == 0);
                    string trunk = !dead && conifer ? "Trunk_Conifer" : !dead && lk.broad == 1 ? "Trunk_Parasol" : "Trunk_Broadleaf";
                    float tw = trunk == "Trunk_Parasol" ? 0.21f : trunk == "Trunk_Conifer" ? 0.23f : 0.26f;
                    f.Add(trunk, Trunk, new Vector3(0, 1.1f * s, 0), Quaternion.Euler(0, r * 120f, 0), new Vector3(tw, 1.1f * s, tw), dead ? Tone.Dead : Tone.Bark);
                    f.trunkTop = 2.2f * s; f.trunkR = tw * 1.3f;
                    if (lk.succ == 1 && !dead)      // bottle trunk (baobab): the trunk swells to store water
                    {
                        float h = 1.1f * s;
                        f.Add("Trunk_Bottle", Blob, new Vector3(0, h * 0.9f, 0), Quaternion.Euler(0, variant * 70f, 0), new Vector3(0.7f, h * 0.95f, 0.7f), Tone.Pale, 1f, 0.08f, 0.04f);
                        f.trunkR = 0.7f;
                    }
                    if (dead)
                    {
                        for (int q = 0; q < 3; q++)   // bare branches
                            f.Add(null, Spike, new Vector3(0, (1.5f + q * 0.35f) * s, 0), Quaternion.Euler(50, q * 120, 0), new Vector3(0.07f, 0.9f * s, 0.07f), Tone.Dead);
                        f.Mass(new Vector3(0, 2.2f * s, 0), new Vector3(0.8f, 0.6f, 0.8f) * s);
                        break;
                    }
                    if (conifer)
                        for (int q = 0; q < 3; q++)      // stacked scalloped tiers (unit cone: base at its origin)
                        {
                            float w = (1.25f - q * 0.3f) * s * shrink, h = 1.3f * s * shrink;
                            var at = new Vector3(0, (1.4f + q * 0.85f) * s, 0);
                            f.Add("Crown_Conifer", Spire, at, Quaternion.Euler(0, q * 37, 0), new Vector3(w, h, w), Tone.Leaf, 1f, 0.12f, 0.06f);
                            f.Mass(at + Vector3.up * h * 0.38f, new Vector3(w * 0.72f, h * 0.48f, w * 0.72f));
                        }
                    else if (lk.broad == 1)
                    {
                        // parasol: a wide flat canopy on a tall stem, clumps round the rim
                        f.Leafy("Crown_Flat", Blob, new Vector3(0, 2.75f * s, 0), r * 90f, new Vector3(1.9f, 0.42f, 1.9f) * s * shrink, 1f, 0.1f, 0.06f);
                        for (int q = 0; q < 6; q++)
                        {
                            float a = q * 1.047f + r * 3;
                            f.Leafy("Crown_Lobe", Blob, new Vector3(Mathf.Cos(a) * 1.55f * s, 2.62f * s, Mathf.Sin(a) * 1.55f * s), a * 57f,
                                    new Vector3(0.8f, 0.34f, 0.8f) * s * shrink, 0.94f + 0.12f * ((q * 0.618f) % 1f), 0.1f, 0.08f);
                        }
                    }
                    else
                    {
                        // a crown of clumps: one big heart and smaller lobes of different sizes and shades
                        f.Leafy("Crown_Round", Blob, new Vector3(0, 2.55f * s, 0), r * 90, Vector3.one * (1.0f * s * shrink));
                        for (int q = 0; q < 6; q++)
                        {
                            float a = q * 2.399f + r * 6, el = (q % 3) * 0.35f - 0.25f, o = 0.85f * s;
                            float sz = (0.5f + 0.25f * ((q * 0.618f + r) % 1f)) * s * shrink;
                            var at = new Vector3(Mathf.Cos(a) * Mathf.Cos(el) * o, 2.55f * s + Mathf.Sin(el) * o, Mathf.Sin(a) * Mathf.Cos(el) * o);
                            f.Leafy("Crown_Lobe", Blob, at, a * 57f, Vector3.one * sz, 0.9f + 0.18f * ((q * 0.37f) % 1f), 0.1f, 0.12f);
                        }
                    }
                    break;
                }
                case Style.Nut:
                {
                    // short thick trunk, broad flat umbrella crown (narrower and taller in hardy lineages)
                    f.Add("Trunk_Broadleaf", Trunk, new Vector3(0, 0.75f, 0), Quaternion.Euler(0, r * 90, 0), new Vector3(0.38f, 0.75f, 0.38f), dead ? Tone.Dead : Tone.Bark);
                    f.trunkTop = 1.5f; f.trunkR = 0.48f;
                    if (lk.succ == 1 && !dead)
                    {
                        f.Add("Trunk_Bottle", Blob, new Vector3(0, 0.68f, 0), Quaternion.Euler(0, variant * 70f, 0), new Vector3(0.75f, 0.71f, 0.75f), Tone.Pale, 1f, 0.08f, 0.04f);
                        f.trunkR = 0.75f;
                    }
                    if (dead)
                    {
                        for (int q = 0; q < 4; q++)
                            f.Add(null, Spike, new Vector3(0, 1.4f, 0), Quaternion.Euler(65, q * 90 + 20, 0), new Vector3(0.08f, 1.1f, 0.08f), Tone.Dead);
                        f.Mass(new Vector3(0, 1.8f, 0), new Vector3(1f, 0.5f, 1f));
                        break;
                    }
                    float wide = lk.cold == 2 ? 0.75f : 1f, tall = lk.cold == 2 ? 1.5f : 1f;
                    for (int q = 0; q < 4; q++)
                    {
                        float a = q * 1.57f + r * 3;
                        f.Leafy("Crown_Lobe", Blob, new Vector3(Mathf.Cos(a) * 0.9f * wide, 1.85f, Mathf.Sin(a) * 0.9f * wide), a * 57f,
                                new Vector3(1.35f * wide, 0.55f * tall, 1.35f * wide) * shrink, 1f, 0.12f, 0.1f);
                    }
                    f.Leafy("Crown_Flat", Blob, new Vector3(0, 2.15f, 0), r * 90f, new Vector3(1.4f * wide, 0.6f * tall, 1.4f * wide) * shrink, 1.05f, 0.12f, 0.1f);
                    break;
                }
                case Style.Thorn:
                {
                    // low dark shrub bristling with long thorns (how many: its thorn gene)
                    if (!dead && lk.succ == 1)
                        for (int q = 0; q < 6; q++)      // prickly pear: flat paddle pads growing from each other
                        {
                            float a = q * 2.3f + r * 4, y = 0.45f + (q % 3) * 0.42f, o = q == 0 ? 0f : 0.45f;
                            var at = new Vector3(Mathf.Cos(a) * o, y, Mathf.Sin(a) * o);
                            var rot = Quaternion.Euler(0, -a * Mathf.Rad2Deg, (q % 2 == 0 ? 1 : -1) * 18f) * Quaternion.Euler(0, 90f, 0);
                            if (Has("PricklyPad")) f.Add("PricklyPad", Blob, at, rot, Vector3.one * shrink, Tone.Leaf, 1f, 0.08f);
                            else f.Add(null, Blob, at, rot, new Vector3(0.4f, 0.5f, 0.14f) * shrink, Tone.Leaf, 1f, 0.1f, 0.03f);
                            f.Mass(at, new Vector3(0.38f, 0.5f, 0.38f) * shrink);
                        }
                    else if (!dead)
                        f.Leafy("Crown_Lobe", Blob, new Vector3(0, 0.5f, 0), r * 90, new Vector3(1.0f, 0.65f, 1.0f) * shrink, 1f, 0.12f, 0.15f);
                    else f.Mass(new Vector3(0, 0.5f, 0), new Vector3(0.7f, 0.5f, 0.7f));
                    int spikes = dead ? 9 : 5 + 5 * lk.thorn;
                    for (int q = 0; q < spikes; q++)
                    {
                        float a = q * 2.4f + r * 5, tilt = 35 + (q % 3) * 22;
                        f.Add("Thorn", Spike, new Vector3(Mathf.Cos(a) * 0.3f, 0.45f + (q % 3) * 0.12f, Mathf.Sin(a) * 0.3f),
                              Quaternion.Euler(0, -a * Mathf.Rad2Deg + 90, 0) * Quaternion.Euler(tilt, 0, 0), ThornScale(0.95f + 0.25f * (q % 2)), dead ? Tone.Dead : Tone.Thorn);
                    }
                    f.foot = 1.0f;
                    break;
                }
                default:   // bush, island
                {
                    bool isl = st == Style.Island;
                    float sc = isl ? 1.2f : 1f;
                    if (dead)
                    {
                        for (int q = 0; q < 6; q++)
                            f.Add(null, Spike, new Vector3(0, 0.05f, 0), Quaternion.Euler(30 + (q % 2) * 20, q * 60 + r * 40, 0), new Vector3(0.05f, 0.75f, 0.05f), Tone.Dead, 1f, 0.12f);
                        f.Mass(new Vector3(0, 0.45f, 0), new Vector3(0.6f, 0.4f, 0.6f));
                        break;
                    }
                    if (lk.succ == 1)
                    {
                        // a cactus: a ribbed column with arms
                        var yaw = Quaternion.Euler(0, variant * 70f, 0);
                        if (Has("Cactus")) f.Add("Cactus", Trunk, Vector3.zero, yaw, new Vector3(sc, sc * shrink, sc), Tone.Leaf, 1f, 0.06f);
                        else CactusPieces(f, variant, sc, shrink);
                        f.Mass(new Vector3(0, 1.1f * sc * shrink, 0), new Vector3(0.36f, 1.1f * shrink, 0.36f) * sc);
                        foreach (int side in new[] { 1, -1 })
                            f.Mass(yaw * new Vector3(side * 0.5f * sc, (side > 0 ? 1.15f : 1.4f) * sc * shrink, 0), new Vector3(0.2f, 0.4f * shrink, 0.2f) * sc);
                        f.foot = 0.6f * sc;
                    }
                    else if (lk.cold == 2)
                        for (int q = 0; q < 4; q++)      // hardy: a huddle of little dark spires, like juniper
                        {
                            float a = q * 1.7f + r * 6, o = q == 0 ? 0f : 0.42f, h = (q == 0 ? 1.35f : 0.95f) * sc * shrink, w = 0.42f * sc * shrink;
                            var at = new Vector3(Mathf.Cos(a) * o * sc, 0, Mathf.Sin(a) * o * sc);
                            f.Add("Crown_Conifer", Spire, at, Quaternion.Euler(0, a * 57f, 0), new Vector3(w, h, w), Tone.Leaf, 1f, 0.12f, 0.05f);
                            f.Mass(at + Vector3.up * h * 0.38f, new Vector3(w * 0.72f, h * 0.48f, w * 0.72f));
                        }
                    else
                    {
                        // one authored bush body per variant (dome, upright, spreading), squatter in cool country
                        float flat = lk.cold == 1 ? 0.8f : 1f;
                        var dims = variant == 0 ? new Vector4(0.7f, 1.2f, 0.7f, 1.2f) : variant == 1 ? new Vector4(0.8f, 0.95f, 0.85f, 0.95f) : new Vector4(0.45f, 1.35f, 0.5f, 1.25f);
                        if (Has("Bush_A"))
                            f.Add(variant == 0 ? "Bush_A" : variant == 1 ? "Bush_B" : "Bush_C", Blob, Vector3.zero, Quaternion.Euler(0, r * 140f, 0),
                                  new Vector3(sc, sc * flat, sc) * shrink, Tone.Leaf);
                        else
                            f.Add(null, Blob, new Vector3(0, dims.x * sc * flat * shrink, 0), Quaternion.identity, new Vector3(dims.y, dims.z * flat, dims.w) * sc * shrink, Tone.Leaf, 1f, 0.12f, 0.12f);
                        f.Mass(new Vector3(0, dims.x * sc * flat * shrink, 0), new Vector3(dims.y, dims.z * flat, dims.w) * sc * shrink);
                    }
                    break;
                }
            }
            f.Done();
            return f;
        }

        /// <summary>The primitive cactus, for runs without the authored parts.</summary>
        static void CactusPieces(Form f, int variant, float sc, float shrink)
        {
            float h = 1.05f * sc * shrink, w = 0.3f * sc;
            f.Add(null, Trunk, new Vector3(0, h, 0), Quaternion.Euler(0, variant * 20f, 0), new Vector3(w, h, w), Tone.Leaf, 1f, 0.12f);
            f.Add(null, Blob, new Vector3(0, 2 * h, 0), Quaternion.identity, new Vector3(w, w * 0.8f, w), Tone.Leaf);
            for (int q = 0; q < 2; q++)
            {
                float a = q * 3.1416f + variant * 0.7f, side = 0.45f * sc, y0 = h * (0.7f + 0.35f * q), up = h * 0.45f;
                var o = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                f.Add(null, Trunk, o * side * 0.5f + Vector3.up * y0, Quaternion.FromToRotation(Vector3.up, o), new Vector3(w * 0.6f, side * 0.5f, w * 0.6f), Tone.Leaf, 1f, 0.12f);
                f.Add(null, Trunk, o * side + Vector3.up * (y0 + up), Quaternion.identity, new Vector3(w * 0.65f, up, w * 0.65f), Tone.Leaf, 1f, 0.12f);
                f.Add(null, Blob, o * side + Vector3.up * (y0 + 2 * up), Quaternion.identity, new Vector3(w * 0.65f, w * 0.5f, w * 0.65f), Tone.Leaf);
            }
        }

        // ------------------------------------------------------------ body and mods
        /// <summary>state 0 healthy, 1 withered (trampled), 2 dead (bare stump/twigs).</summary>
        Mesh Body(Style st, int variant, int state, Look lk, bool far)
        {
            var mb = BuildBody(st, variant, state, lk, far);
            return mb.v.Count == 0 ? null : mb.ToMesh($"Plant {st} {variant} {state}");
        }

        /// <summary>Check (EvoFrameProfile): every body and fruit built twice, in opposite orders, from the pooled builder
        /// (MeshBuilder.Rent); any difference means a build leaks state into the next. Returns how many differ.</summary>
        public int CheckPooledBuilds()
        {
            var keys = new List<(Style st, int v, int s, bool far, int fruit)>();
            foreach (Style st in System.Enum.GetValues(typeof(Style)))
                for (int v = 0; v < Variants; v++)
                {
                    for (int s = 0; s < 3; s++) { keys.Add((st, v, s, false, -1)); keys.Add((st, v, s, true, -1)); }
                    for (int lv = 0; lv < 5; lv++) keys.Add((st, v, 0, false, lv));
                }
            string Sig(EvoWorld.MeshBuilder mb)
            {
                var h = new System.Text.StringBuilder();
                h.Append(mb.v.Count).Append('/').Append(mb.t.Count).Append(mb.uv != null ? "u" : "-").Append(mb.uv1 != null ? "u1" : "-").Append(mb.uv2 != null ? "u2" : "-");
                unchecked
                {
                    int x = 17;
                    foreach (var q in mb.v) x = x * 31 + q.GetHashCode();
                    foreach (var q in mb.n) x = x * 31 + q.GetHashCode();
                    foreach (var q in mb.c) x = x * 31 + q.GetHashCode();
                    foreach (var q in mb.t) x = x * 31 + q;
                    if (mb.uv != null) foreach (var q in mb.uv) x = x * 31 + q.GetHashCode();
                    if (mb.uv1 != null) foreach (var q in mb.uv1) x = x * 31 + q.GetHashCode();
                    if (mb.uv2 != null) foreach (var q in mb.uv2) x = x * 31 + q.GetHashCode();
                    h.Append(':').Append(x);
                }
                return h.ToString();
            }
            string Build((Style st, int v, int s, bool far, int fruit) k) =>
                Sig(k.fruit < 0 ? BuildBody(k.st, k.v, k.s, DefaultLook(k.st), k.far) : BuildFruit(k.st, k.v, k.fruit, DefaultLook(k.st)));
            var first = new string[keys.Count];
            for (int i = 0; i < keys.Count; i++) first[i] = Build(keys[i]);
            int bad = 0;
            for (int i = keys.Count - 1; i >= 0; i--) if (Build(keys[i]) != first[i]) bad++;
            building = null;
            return bad;
        }

        /// <summary>The body's geometry (no Unity objects, so it can be built and checked anywhere).</summary>
        EvoWorld.MeshBuilder BuildBody(Style st, int variant, int state, Look lk, bool far, Form given = null)
        {
            // soft-CG parts are one flat colour per role: the gradient is painted here, darker where each part meets
            // the ground or the piece below, lighter toward its top (Inspo/STYLE.md)
            var mb = EvoWorld.MeshBuilder.Rent(0); mb.contact = 0.35f; mb.topLift = 0.1f;     // (every caller makes its mesh at once)
            var rng = new System.Random(1000 + (int)st * 31 + variant * 7);
            var form = given ?? FormOf(st, variant, state, lk);
            var leaf = Wilt(LeafColour(st, lk), state);
            // the local looks' own cast over the plant's colour, what their cards are cut as, and the heather's flowers
            var habit = form.habit;
            if (state == 0 && habit == Habit.Needle) leaf = Color.Lerp(leaf, EvoPalette.Get(29), 0.3f);
            else if (state == 0 && habit == Habit.Acacia) leaf = Color.Lerp(leaf, EvoPalette.Get(26), 0.4f);
            else if (state == 0 && habit == Habit.Heath) leaf = Color.Lerp(leaf, EvoPalette.Get(30), 0.3f);
            float cardKind = habit == Habit.Needle ? NeedleCard : habit == Habit.Acacia ? FeatherCard : habit == Habit.Heath ? HeathCard : 0f;
            var bloom = Color.Lerp(EvoPalette.Get(51), EvoPalette.Get(14), variant % 3 == 0 ? 0.45f : 0.25f) * 0.82f;
            float blooms = habit == Habit.Heath && state == 0 ? 0.3f : 0f;
            foreach (var p in form.pieces)
            {
                if (far && p.nearOnly) continue;
                Color col;
                switch (p.tone)
                {
                    case Tone.Leaf: col = leaf * p.shade; break;
                    case Tone.Dead: col = Wilt(Bark, 2); break;
                    case Tone.Thorn: col = state == 0 ? ThornCol : Wilt(ThornCol, 1); break;
                    case Tone.Pale: col = EvoPalette.BarkPale; break;
                    default: col = st == Style.Nut ? EvoPalette.Shadow : Bark; break;
                }
                mb.surface = p.tone == Tone.Bark || p.tone == Tone.Dead ? (form.habit == Habit.Palm ? EvoWorld.MeshBuilder.SurfacePalm : EvoWorld.MeshBuilder.SurfaceBark) : (byte)0;   // bark detail (shader)
                var prim = p.part != null ? Part(p.part, far, p.fallback) : p.fallback;
                int shell = p.tone == Tone.Leaf && state != 2 ? LeafClusters(p.part) : 0;
                if (shell > 0)
                {
                    // a leafy crown: the piece itself, darker and smaller, fills the inside; painterly leaf cards over and
                    // through it make the soft ball and its feathery outline (fewer, bigger cards on the far copy)
                    var core = col * 0.7f; core.a = col.a;
                    int v0 = mb.v.Count, tq = mb.t.Count;
                    float weep = form.lsys && p.part != "Crown_Conifer" ? form.weep : 0f;
                    mb.Add(prim, p.m * Matrix4x4.Scale(Vector3.one * (habit == Habit.Needle ? 0.66f : Mathf.Lerp(0.78f, 0.62f, weep))), core, rng, p.jitter, p.wobble);
                    mb.MarkUV(v0, new Vector4(0.3f, 0f, 0f, 0f));
                    TriStat(form, far, 1, mb.t.Count - tq); tq = mb.t.Count;
                    // an L-tree's leaf genes set the card size: big broad leaves make fewer, bigger cards
                    float lc = form.leafCard;
                    int cards = Mathf.Max(12, Mathf.RoundToInt((far ? shell / 2 : shell) / (lc * lc)));
                    float gl0 = mb.glow;
                    mb.glow = form.luminous * LTreeGlow;                                     // luminous leaves glow at night
                    // a weeping crown keeps a thinner dome of cards and hangs strands from it
                    int strands = Mathf.RoundToInt(cards * 0.65f * weep);
                    mb.AddLeafCards(p.m, col, rng, cards - Mathf.RoundToInt(cards * 0.4f * weep), (far ? 0.5f : 0.36f) * lc * (habit == Habit.Heath ? 1.2f : habit == Habit.Acacia ? 0.7f : 1f), LeafBright, p.part == "Crown_Conifer", cardKind, bloom, blooms, BloomCard);
                    if (strands > 0) mb.AddStrands(p.m, col, rng, strands, LeafBright, weep);
                    TriStat(form, far, 0, mb.t.Count - tq);
                    mb.glow = gl0;
                    continue;
                }
                bool bushBody = p.tone == Tone.Leaf && state != 2 && p.part != null && p.part.StartsWith("Bush_");
                if (bushBody && form.canopy.Count > 0)
                {
                    // a bush body (authored from the ground up): itself the darker inside, cards over its canopy ellipsoid
                    var core = col * 0.7f; core.a = col.a;
                    int v0 = mb.v.Count;
                    mb.Add(prim, p.m, core, rng, p.jitter, p.wobble);
                    mb.MarkUV(v0, new Vector4(0.3f, 0f, 0f, 0f));
                    var cm = form.canopy[form.canopy.Count - 1];
                    mb.AddLeafCards(Matrix4x4.TRS(cm.c, Quaternion.identity, cm.r * 1.02f), col, rng, far ? 40 : 90, far ? 0.5f : 0.36f, LeafBright);
                    continue;
                }
                int tw = mb.t.Count;
                mb.Add(prim, p.m, col, rng, p.jitter, p.wobble);
                TriStat(form, far, p.tone == Tone.Bark || p.tone == Tone.Dead ? 2 : 3, mb.t.Count - tw);
            }
            mb.surface = 0;
            // the old gene mods (thorns, seed puffs, big leaves, vines, stilt roots, runners) only on plants without an
            // L-system: an L-tree grows its own (LTreeFeatures)
            if (state != 2 && !form.lsys) Mods(mb, form, st, variant, state, lk, leaf, rng);
            return mb;
        }

        /// <summary>How much lighter the leaf cards are than the plant's leaf colour (the core under them keeps 0.7).</summary>
        const float LeafBright = 1.1f;

        /// <summary>Leaf cards in a crown piece (0: not a leafy crown: cactus, pads keep their shape).</summary>
        static int LeafClusters(string part) => part == "Crown_Round" || part == "Crown_Flat" ? 110 : part == "Crown_Lobe" ? 64 : part == "Crown_Conifer" ? 70 : 0;

        /// <summary>The genes' visible extras, each attached to the canopy and trunk that are actually drawn:
        /// thorns bristling from the canopy surface, seed puffs standing on top, jungle leaves drooping from the rim and
        /// vines hanging from the underside, mangrove stilt roots round the trunk with reeds at the water's edge, and
        /// runners creeping out over the ground with plantlets rooting along them.</summary>
        void Mods(EvoWorld.MeshBuilder mb, Form f, Style st, int variant, int state, in Look lk, Color leaf, System.Random rng)
        {
            float phase = variant * 1.7f;
            bool kelp = st == Style.Kelp;
            if (lk.thorn > 0 && st != Style.Thorn && !kelp)
            {
                // thorns: out of the canopy surface along its normal, leaning a little outward
                int n = lk.thorn == 1 ? 8 : 18;
                float len = f.size * (lk.thorn == 2 ? 0.42f : 0.34f);
                var thorn = Part("Thorn", false, Spike);
                var col = state == 0 ? ThornCol : Wilt(ThornCol, 1);
                for (int q = 0; q < n; q++)
                {
                    var p = f.Surface(Spread(q, n, -0.35f, 0.92f, phase), out var nrm);
                    mb.Add(thorn, Matrix4x4.TRS(p - nrm * len * 0.12f, Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0, q * 67f, 0), ThornScale(len)), col, rng, 0.08f);
                }
            }
            if (state == 0 && lk.wind == 1 && !kelp)
            {
                // seed puffs: standing on the top of the canopy, ready to blow away
                var puff = Part("SeedPuff", false, Blob);
                bool authored = puff != Blob;
                for (int q = 0; q < 5; q++)
                {
                    var p = f.Surface(Spread(q, 5, 0.55f, 0.98f, phase + 0.8f), out var nrm);
                    var up = Vector3.Slerp(Vector3.up, nrm, 0.35f);
                    float s = 0.42f + 0.1f * (q % 2);
                    if (authored) mb.Add(puff, Matrix4x4.TRS(p - nrm * 0.05f, Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, q * 50f, 0), Vector3.one * s), EvoParts.Own, rng, 0.04f);
                    else mb.Add(Blob, Matrix4x4.TRS(p + up * 0.15f, Quaternion.identity, Vector3.one * 0.13f), Fluff, rng, 0.05f, 0.03f);
                }
            }
            if (lk.broad == 1)
            {
                // jungle: huge drooping leaves round the rim of the canopy (kelp: broad fronds half way up)
                var bl = Part("BroadLeaf", false, Gem);
                bool authored = bl != Gem;
                int n = kelp ? 3 : 7;
                float len = kelp ? 0.7f : 0.55f * f.size + 0.45f;
                for (int q = 0; q < n; q++)
                {
                    float a = q * 6.2832f / n + phase;
                    var outv = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var p = kelp ? new Vector3(outv.x * 0.35f, 0.55f, outv.z * 0.35f) : f.Surface(outv + Vector3.up * (0.2f + 0.15f * (q % 2)), out _);
                    var tilt = Quaternion.AngleAxis(kelp ? -40f : (q % 2) * 12f - 6f, Vector3.Cross(Vector3.up, outv));
                    if (authored) mb.Add(bl, Matrix4x4.TRS(p - outv * len * 0.08f, tilt * Reach(bl, outv), Vector3.one * len), leaf * 1.06f, rng, 0.08f);
                    else
                    {
                        var rot = Quaternion.LookRotation(Vector3.Cross(outv, Vector3.up), Vector3.up);
                        mb.Add(Gem, Matrix4x4.TRS(p + outv * len * 0.5f, tilt * rot, new Vector3(len * 0.55f, 0.035f, len * 0.22f)), leaf * 1.08f, rng, 0.1f);
                    }
                }
                if (st == Style.Tree || st == Style.Nut)
                {
                    // vines hanging from the underside of the canopy
                    var vine = Part("Vine", false, Stalk);
                    for (int q = 0; q < 5; q++)
                    {
                        var p = f.Surface(Spread(q, 5, -0.75f, -0.35f, phase + 0.3f), out _);
                        float l = Mathf.Min(p.y - 0.3f, (0.6f + (q % 3) * 0.35f) * f.size * 0.6f);
                        if (l < 0.2f) continue;
                        if (vine != Stalk) mb.Add(vine, Matrix4x4.TRS(p + Vector3.up * 0.05f, Quaternion.Euler(0, q * 71f, 0), new Vector3(2.2f, l, 2.2f)), leaf * 0.9f, rng, 0.08f);
                        else mb.Add(Stalk, Matrix4x4.TRS(p - Vector3.up * l * 0.5f, Quaternion.identity, new Vector3(0.025f, l * 0.5f, 0.025f)), leaf * 0.8f, rng, 0.1f);
                    }
                }
            }
            if (lk.wet == 1 && !kelp)
            {
                // mangrove: stilt roots arching out from the trunk to the mud, reeds standing round it
                var root = Part("StiltRoot", false, Stalk);
                int n = f.trunkTop > 0f ? 7 : 5;
                float h = f.trunkTop > 0f ? Mathf.Min(f.trunkTop * 0.33f, 1.3f) : 0.55f, spread = Mathf.Max(f.trunkR * 2.6f, 0.7f) + 0.25f * f.size;
                for (int q = 0; q < n; q++)
                {
                    float a = q * 6.2832f / n + phase;
                    var outv = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    float k = 0.85f + 0.3f * ((q * 0.618f) % 1f);
                    if (root != Stalk) mb.Add(root, Matrix4x4.TRS(outv * f.trunkR * 0.2f, Reach(root, outv), new Vector3(spread * k, h * k, (spread + h) * 0.5f * k)), Bark * 0.9f, rng, 0.08f);
                    else
                    {
                        var top = outv * spread * 0.1f + Vector3.up * h; var foot = outv * spread;
                        var dir = top - foot;
                        mb.Add(Stalk, Matrix4x4.TRS((top + foot) * 0.5f, Quaternion.FromToRotation(Vector3.up, dir), new Vector3(0.07f, dir.magnitude * 0.5f, 0.07f)), Bark * 0.9f, rng, 0.08f);
                    }
                }
                var reeds = Part("Reeds", false, null);
                for (int q = 0; q < 4; q++)
                {
                    float a = q * 1.9f + phase, d = f.foot * 1.1f + 0.3f * (q % 2);
                    var at = new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                    if (reeds != null) mb.Add(reeds, Matrix4x4.TRS(at, Quaternion.Euler(0, q * 83f, 0), Vector3.one * (1.4f + 0.3f * (q % 2))), EvoParts.Own, rng, 0.05f);
                    else mb.Add(Blade, Matrix4x4.TRS(at, Quaternion.Euler(0, q * 40f, 0), new Vector3(0.05f, 1.2f, 0.05f)), EvoPalette.GrassDry, rng, 0.1f);
                }
            }
            if (lk.run == 1 && !kelp)
            {
                // runners: creeping stems out over the ground, plantlets rooting along them
                var run = Part("Runner", false, null);
                for (int q = 0; q < 3; q++)
                {
                    float a = q * 2.09f + phase, len = (f.trunkTop > 0f ? 2.0f : 1.3f) * (0.8f + 0.3f * (q % 2));
                    var outv = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var at = outv * (f.trunkTop > 0f ? Mathf.Max(0.2f, f.trunkR * 0.8f) : f.foot * 0.75f);   // from the trunk, or out from under a bush
                    if (run != null)
                    {
                        mb.tint2 = Bark * 1.1f;
                        mb.Add(run, Matrix4x4.TRS(at, Reach(run, outv), Vector3.one * len), leaf * 1.08f, rng, 0.06f);
                        mb.tint2 = default;
                    }
                    else
                    {
                        mb.Add(Stalk, Matrix4x4.TRS(at + outv * len * 0.5f + Vector3.up * 0.04f, Quaternion.FromToRotation(Vector3.up, outv), new Vector3(0.035f, len * 0.5f, 0.035f)), Bark * 1.1f, rng, 0.08f);
                        mb.Add(Blob, Matrix4x4.TRS(at + outv * len + Vector3.up * 0.12f, Quaternion.identity, new Vector3(0.22f, 0.16f, 0.22f)), leaf * 1.08f, rng, 0.1f, 0.04f);
                    }
                }
            }
        }

        /// <summary>Fruit on a plant: level 0 a few, 1 some, 2 laden; level 3 is flowers instead; 4 fallen under it.
        /// Everything sits on the canopy (or the ground under it) of the plant's Form.</summary>
        Mesh Fruit(Style st, int variant, int level, Look lk, bool close) =>
            Register(BuildFruit(st, variant, level, lk, close).ToMesh(level == 3 ? $"Flowers {st} {variant}" : level == 4 ? $"Fallen fruit {st} {variant}" : $"Fruit {st} {variant} {level}"));

        // ------------------------------------------------------------ single fruit
        // Every fruit mesh remembers where each of its fruit sits (plant space) and which triangles are that fruit, so an
        // animal can go for one real fruit: PickFruit finds it, Hide takes it off the plant while it's being eaten, and
        // Loose is that fruit alone (centred on itself) to draw in a mouth or a hand (DrawLoose).
        sealed class FruitSet
        {
            public readonly List<Vector4> at = new List<Vector4>();     // centre (plant space) and radius
            public readonly List<FruitRange> range = new List<FruitRange>(); // first vertex, vertex count, first index, index count
            public Dictionary<int, Mesh> without;                       // by mask of fruit taken off
            public Mesh[] loose;
        }
        struct FruitRange { public int v0, vn, t0, tn; }
        readonly Dictionary<Mesh, FruitSet> fruitSets = new Dictionary<Mesh, FruitSet>();
        FruitSet building;                                  // the set BuildFruit is filling (registered with its mesh)

        Mesh Register(Mesh m)
        {
            if (m != null && building != null && building.at.Count > 0) fruitSets[m] = building;
            building = null;
            return m;
        }

        void AddFruit(EvoWorld.MeshBuilder mb, Prim part, Matrix4x4 m, Color col, System.Random rng, float radius, Matrix4x4? puff = null)
        {
            int v0 = mb.v.Count, t0 = mb.t.Count;
            mb.Add(part, m, col, rng, 0.1f);
            if (puff.HasValue)
            {
                // an L-tree's seed fluff (Form.fluff): a soft pale puff on the fruit, part of it (eaten with it)
                float gl = mb.glow; mb.glow = 0f;
                mb.Add(Blob, puff.Value, Fluff, rng, 0.06f, 0.04f);
                mb.glow = gl;
            }
            building.at.Add(new Vector4(m.m03, m.m13, m.m23, radius));
            building.range.Add(new FruitRange { v0 = v0, vn = mb.v.Count - v0, t0 = t0, tn = mb.t.Count - t0 });
        }

        public struct FruitPick
        {
            public Vector3 p;            // world centre
            public float r;              // world radius
            public int plant, idx;
            public bool fallen;
            public Matrix4x4 m;          // the plant's matrix
            public Mesh src;             // the fruit mesh it's on (for Hide)
        }

        /// <summary>The real fruit nearest a point (a mouth): on one plant (plant >= 0), or on any plant in fruit whose
        /// crown comes within maxD. Fruit higher than the point costs upCost per unit above it (low fruit first).
        /// Skips the one being eaten (Hide).</summary>
        public bool PickFruit(Vector3 near, float maxD, int plant, Vector3 up, float upCost, out FruitPick pick)
        {
            pick = default;
            float best = float.MaxValue; bool found = false;
            foreach (var f in fruitSpots)
            {
                if (plant >= 0) { if (f.b != plant) continue; }
                else
                {
                    var v = near - f.p;
                    var hz = v - f.up * Vector3.Dot(v, f.up);
                    if (hz.magnitude - f.r > maxD) continue;
                }
                for (int w = 0; w < 2; w++)
                {
                    var mesh = w == 0 ? f.fm : f.fall;
                    if (mesh == null || !fruitSets.TryGetValue(mesh, out var set)) continue;
                    float sc = (f.m.lossyScale.x + f.m.lossyScale.y + f.m.lossyScale.z) / 3f;
                    int hidden = w == 0 ? f.offA : f.offB;
                    for (int q = 0; q < set.at.Count; q++)
                    {
                        if ((hidden >> q & 1) != 0) continue;
                        var wp = f.m.MultiplyPoint3x4(set.at[q]);
                        var d = wp - near;
                        float s = d.magnitude + upCost * Mathf.Max(0f, Vector3.Dot(d, up));
                        if (s >= best) continue;
                        best = s; found = true;
                        pick = new FruitPick { p = wp, r = set.at[q].w * sc, plant = f.b, idx = q, fallen = w == 1, m = f.m, src = mesh };
                    }
                }
            }
            return found;
        }

        // ---- fruit stays where it is. Every plant hangs its fruit in the same HangSlots places at every fruit level (and
        // near or far): the level only says how many show, in SlotOrder, so fruit never jumps when the amount changes.
        // A slot eaten (by the player, Hide) stays empty for that plant life until the fruit regrows past what the rest
        // can hold, so taking one fruit takes that fruit and no other moves or reappears.
        public const int HangSlots = 7;
        static readonly int[] SlotOrder = { 1, 5, 3, 0, 6, 2, 4 };      // the first two low and high, then filling in
        static int HangCount(int level) => level <= 0 ? 2 : level == 1 ? 4 : HangSlots;
        readonly Dictionary<int, (int life, int a, int b)> eatenSlots = new Dictionary<int, (int, int, int)>();

        /// <summary>Take fruit off one plant: those eaten (or being eaten) from it, as bit masks over the slots of its
        /// hanging fruit (a) and windfall (b) (plant -1: none). They stay off for that plant life (eatenSlots); the meshes
        /// passed are no longer needed (every mesh of a plant shares its slots).</summary>
        public void Hide(int plant, Mesh a, int ma, Mesh b, int mb)
        {
            Invalidate(hidePlant); Invalidate(plant);
            hidePlant = plant; maskA = ma; maskB = mb;
            if (plant < 0 || (ma | mb) == 0) return;
            eatenSlots.TryGetValue(plant, out var e);
            int life = lifeTickOf.TryGetValue(plant, out int lt) ? lt : e.life;
            if (e.life != life) e = (life, 0, 0);
            eatenSlots[plant] = (life, e.a | ma, e.b | mb);
        }
        int hidePlant = -1, maskA, maskB;
        readonly Dictionary<int, int> lifeTickOf = new Dictionary<int, int>();   // the plant life each drawn plant shows

        /// <summary>Which hanging-fruit slots of plant b (this life) are empty when count fruit show: the eaten ones, and
        /// those past count in SlotOrder. Fallen: the eaten windfall.</summary>
        int OffSlots(int b, int life, bool fallen, int count, bool windfall)
        {
            lifeTickOf[b] = life;
            eatenSlots.TryGetValue(b, out var e);
            if (e.life != life) { e = (life, 0, 0); if (eatenSlots.ContainsKey(b)) eatenSlots.Remove(b); }
            if (fallen) return e.b;
            int eaten = e.a | (b == hidePlant ? maskA : 0);
            if (!windfall && e.b != 0) { e.b = 0; eatenSlots[b] = e; }                  // the windfall is gone: it can fall again
            int free = 0; for (int q = 0; q < HangSlots; q++) if ((eaten >> q & 1) == 0) free++;
            if (count > free && e.a != 0) { e.a = 0; eatenSlots[b] = e; eaten = b == hidePlant ? maskA : 0; }   // regrown
            int on = 0, n = 0;
            foreach (int q in SlotOrder)
            {
                if (n >= count) break;
                if ((eaten >> q & 1) != 0) continue;
                on |= 1 << q; n++;
            }
            return ((1 << HangSlots) - 1) & ~on;
        }

        /// <summary>The fruit mesh m without the fruit in off (bit per fruit), cached per mask.</summary>
        Mesh Without(Mesh m, int off)
        {
            if (m == null || off == 0 || !fruitSets.TryGetValue(m, out var set)) return m;
            off &= (1 << set.at.Count) - 1;
            if (off == 0) return m;
            if (off == (1 << set.at.Count) - 1) return null;
            set.without ??= new Dictionary<int, Mesh>();
            if (set.without.TryGetValue(off, out var done)) return done;
            statWithout++;
            var tris = m.triangles;
            var keep = new List<int>(tris.Length);
            int at = 0;
            for (int q = 0; q < set.range.Count; q++)
            {
                var r = set.range[q];
                for (int i = at; i < r.t0; i++) keep.Add(tris[i]);        // anything between fruit (none today)
                if ((off >> q & 1) == 0) for (int i = r.t0; i < r.t0 + r.tn; i++) keep.Add(tris[i]);
                at = r.t0 + r.tn;
            }
            for (int i = at; i < tris.Length; i++) keep.Add(tris[i]);
            var o = new Mesh { name = m.name + " eaten", indexFormat = IndexFormat.UInt32 };
            o.vertices = m.vertices; o.normals = m.normals; o.colors32 = m.colors32; var euv = new List<Vector4>(); m.GetUVs(0, euv); if (euv.Count > 0) o.SetUVs(0, euv); m.GetUVs(1, euv); if (euv.Count > 0) o.SetUVs(1, euv);
            o.SetTriangles(keep, 0); o.RecalculateBounds();
            if (set.without.Count > 80) { foreach (var x in set.without.Values) { EvoBRG.Current?.Forget(x); Object.Destroy(x); } set.without.Clear(); plantEpoch++; }
            return set.without[off] = o;
        }

        /// <summary>The picked fruit alone, centred on itself (plant-space size: draw it with the plant's scale).</summary>
        public Mesh Loose(in FruitPick pick)
        {
            if (pick.src == null || !fruitSets.TryGetValue(pick.src, out var set) || pick.idx >= set.at.Count) return null;
            set.loose ??= new Mesh[set.at.Count];
            if (set.loose[pick.idx] != null) return set.loose[pick.idx];
            var r = set.range[pick.idx];
            Vector3 c = set.at[pick.idx];
            var vs = pick.src.vertices; var ns = pick.src.normals; var cs = pick.src.colors32; var ts = pick.src.triangles;
            var v = new Vector3[r.vn]; var n = new Vector3[r.vn]; var col = new Color32[r.vn]; var t = new int[r.tn];
            for (int i = 0; i < r.vn; i++) { v[i] = vs[r.v0 + i] - c; n[i] = ns[r.v0 + i]; col[i] = cs[r.v0 + i]; }
            for (int i = 0; i < r.tn; i++) t[i] = ts[r.t0 + i] - r.v0;
            var o = new Mesh { name = "Loose fruit" };
            o.vertices = v; o.normals = n; o.colors32 = col; o.triangles = t; o.RecalculateBounds();
            return set.loose[pick.idx] = o;
        }

        /// <summary>Draw a loose fruit this frame (world matrix).</summary>
        public void DrawLoose(Mesh m, in Matrix4x4 w) { if (m != null) Graphics.RenderMesh(rp, m, 0, w); }

        EvoWorld.MeshBuilder BuildFruit(Style st, int variant, int level, Look lk, bool close = false, Form given = null)
        {
            var mb = EvoWorld.MeshBuilder.Rent(1);                 // (every caller makes its mesh at once)
            building = new FruitSet();
            var rng = new System.Random(5000 + (int)st * 31 + variant * 7 + level);
            float r = variant / (float)Variants + 0.1f, phase = r * 6f;
            bool flowers = level == 3, fallen = level == 4;
            int count = flowers ? 8 : fallen ? 5 : HangSlots;              // hanging fruit: every slot (OffSlots picks those shown)
            mb.glow = st == Style.Nut || flowers ? 0f : 0.22f + 0.14f * lk.sugar;   // fruit glows at night (sweeter brighter); flowers don't, so only food shines
            float size = lk.sugar == 0 ? 0.75f : lk.sugar == 1 ? 1f : 1.3f;
            // L-trees: one real fruit size on every plant, bush or giant (its Form is drawn shrunk by 1 / unit)
            float uk = given != null ? given.unit / LTreeFruitRefUnit : 1f;
            if (given != null) size *= LTreeFruitScale * uk;
            Color col = flowers ? FlowerColour(lk) : FruitColour(st, lk);
            var form = given ?? FormOf(st, variant, 0, lk);
            // the authored fruit, nut or seed pod (unit size like the gem it replaces, a touch bigger for its stem)
            var fruit = Part(st == Style.Nut ? "Nut" : st == Style.Kelp ? "SeedPod" : "Fruit", !close, Gem);
            float fk = fruit == Gem ? 1f : 1.15f;
            var blossom = flowers ? Part("Blossom", !close, null) : null;
            Quaternion Hang(int q) => fruit == Gem ? Quaternion.Euler(q * 30, q * 50, 0) : Quaternion.Euler((q % 3 - 1) * 12f, q * 70f, 0);
            float fr = (st == Style.Tree ? 0.24f : st == Style.Nut ? 0.24f : st == Style.Thorn ? 0.17f : lk.succ == 1 ? 0.15f : 0.18f) * size * fk;
            for (int q = 0; q < count; q++)
            {
                if (fallen)
                {
                    // ripe fruit dropped round the foot of the plant
                    float a = q * 2.4f + phase, d = form.foot * (0.45f + 0.5f * ((q * 0.618f + r) % 1f)) + 0.2f;
                    AddFruit(mb, fruit, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * d, 0.05f * size, Mathf.Sin(a) * d), Quaternion.Euler(q * 40 + 70, q * 70, 0), Vector3.one * 0.09f * size * fk),
                             q % 2 == 1 ? EvoPalette.Snap(Color.Lerp(col, EvoPalette.Earth, 0.35f)) : col, rng, 0.09f * size * fk);
                    continue;
                }
                if (flowers)
                {
                    // small open blossoms over the outside of the canopy, facing out: the authored soft-CG flower
                    // (EvoFruit.glb Blossom: its petals take the flower colour, the centre keeps its pollen yellow)
                    Vector3 p, nrm;
                    if (st == Style.Kelp) { nrm = Spread(q, count, 0.1f, 0.4f, phase); p = form.centre + nrm * 0.8f; }
                    else p = form.Surface(Spread(q, count, -0.15f, 0.95f, phase), out nrm);
                    var rot = Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0f, q * 47f, 0f);
                    if (blossom != null)
                        mb.Add(blossom, Matrix4x4.TRS(p + nrm * 0.03f * uk, rot, Vector3.one * 0.17f * uk * (0.85f + 0.3f * ((q * 0.618f) % 1f))), col, rng, 0.06f);
                    else
                    {
                        mb.Add(Gem, Matrix4x4.TRS(p + nrm * 0.02f * uk, rot, new Vector3(0.16f, 0.05f, 0.16f) * uk), col, rng, 0.08f);
                        mb.Add(Gem, Matrix4x4.TRS(p + nrm * 0.05f * uk, rot, Vector3.one * 0.05f * uk), EvoPalette.Get(18), rng, 0.05f);
                    }
                    continue;
                }
                if (st == Style.Kelp)
                {
                    // floating bladder pods at the top of the fronds
                    float a = q * 2.4f + phase;
                    AddFruit(mb, fruit, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * 0.6f, 0.95f, Mathf.Sin(a) * 0.6f), Quaternion.identity, new Vector3(0.16f, 0.06f, 0.16f) * size * fk), col, rng, 0.16f * size * fk);
                    continue;
                }
                if (st == Style.Nut)
                {
                    // pods hanging from the underside of the canopy
                    var p = form.Surface(Spread(q, count, -0.8f, -0.45f, phase), out _);
                    AddFruit(mb, fruit, Matrix4x4.TRS(p - Vector3.up * fr * 0.6f, Hang(q), new Vector3(0.2f, 0.28f, 0.2f) * size * fk), col, rng, 0.24f * size * fk);
                    continue;
                }
                // round the outside of the canopy (on top of a cactus), half out of the leaves
                var dir = lk.succ == 1 && st != Style.Tree ? Spread(q, count, 0.55f, 0.98f, phase) : Spread(q, count, -0.45f, 0.5f, phase);
                var at = form.Surface(dir, out var n);
                var fc = at + n * fr * (form.pieces.Count > 2 ? 0.25f : 0f);
                Matrix4x4? puff = null;
                if (form.fluff > 0.3f)
                {
                    float pk = fr * Mathf.Lerp(0.55f, 1.1f, Mathf.InverseLerp(0.3f, 1f, form.fluff));
                    puff = Matrix4x4.TRS(fc + n * fr * 0.85f, Quaternion.FromToRotation(Vector3.up, n), new Vector3(pk, pk * 0.8f, pk));
                }
                AddFruit(mb, fruit, Matrix4x4.TRS(fc, Hang(q), Vector3.one * fr), col, rng, fr, puff);   // one-piece bodies are approximated: seat deeper
            }
            return mb;
        }

        // ------------------------------------------------------------ draw
        void AddGrow(Mesh m, in Matrix4x4 mat, bool far, float grow)
        {
            if (m == null) return;
            if (cur != null && !Record(m, mat, far ? 3 : 2, grow, !far)) return;
            if (!EvoCull.Visible(m, mat, !far)) return;
            AddGrowNow(m, mat, far, grow);
        }
        void AddGrowNow(Mesh m, in Matrix4x4 mat, bool far, float grow)
        {
            var bt = far ? growBatchFar : growBatch;
            if (!bt.TryGetValue(m, out var l)) bt[m] = l = (new List<Matrix4x4>(4), new List<float>(4));
            l.m.Add(mat); l.g.Add(Mathf.Clamp01(grow));
        }

        // ---- the plants' draws, kept a few frames (cachePlants): a plant's look changes with the sim's ticks, not each frame
        /// <summary>Each plant's draws (meshes, matrices), crown and fruit spot are worked out every CacheFrames frames (or
        /// CacheTicks sim ticks) and replayed, still culled each frame, in between. Anything that changes how it's drawn now
        /// (its detail level, eaten fruit, a mesh not built yet, its ground moving) works it out again at once.</summary>
        public static bool cachePlants = true;
        public static int CacheFrames = 8; public static float CacheTicks = 6f;
        public static long statReplayedPlants;
        public static readonly long[] statMiss = new long[8];   // why a plant was worked out: none, provisional, epoch, frames, ticks, life, view band, ground
        struct DrawRec { public Mesh mesh; public Matrix4x4 m; public Vector3 c; public float r, grow; public byte kind; public bool shadow; }
        sealed class PlantRec
        {
            public DrawRec[] draws = new DrawRec[4]; public int n;
            public int frame = int.MinValue, epoch, life; public float tick, g;
            public bool far, n90, n200, fclose, prov, isTree, hasSpot, hasCrown, setLife;
            public FruitSpot spot, crown;
            public LTree tree; public LSlot slot;
        }
        PlantRec[] recs = new PlantRec[0];
        PlantRec cur;                                   // the plant being worked out (its draws recorded)
        int plantEpoch, curFs0, curCr0, curLt0;
        float lastShare = -1f;
        void Prov(int site) { if (cur != null) { cur.prov = true; if (EvoFrameProf.on) statProv[site]++; } }
        public static readonly long[] statProv = new long[12];   // bodyFallback, fruitFallback, lfruit, noTree, notReady, noBody, eaten
        void Invalidate(int b) { if (b >= 0 && b < recs.Length && recs[b] != null) recs[b].frame = int.MinValue; }

        bool Record(Mesh m, in Matrix4x4 mat, int kind, float grow, bool shadow)
        {
            if (cur.n == cur.draws.Length) System.Array.Resize(ref cur.draws, cur.n * 2);
            var bd = m.bounds;
            float sx = new Vector3(mat.m00, mat.m10, mat.m20).sqrMagnitude, sy = new Vector3(mat.m01, mat.m11, mat.m21).sqrMagnitude,
                  sz = new Vector3(mat.m02, mat.m12, mat.m22).sqrMagnitude;
            cur.draws[cur.n++] = new DrawRec { mesh = m, m = mat, c = mat.MultiplyPoint3x4(bd.center), r = bd.extents.magnitude * Mathf.Sqrt(Mathf.Max(sx, Mathf.Max(sy, sz))),
                                               grow = grow, kind = (byte)kind, shadow = shadow };
            return true;
        }

        void BeginRecord(int b, int life, float tick, float g, bool far, bool n90, bool n200, bool fclose)
        {
            if (recs.Length <= b) System.Array.Resize(ref recs, Mathf.Max(b + 1, data.bushes.Count));
            var r = recs[b] ??= new PlantRec();
            r.n = 0; r.frame = frameNo; r.epoch = plantEpoch; r.life = life; r.tick = tick; r.g = g;
            r.far = far; r.n90 = n90; r.n200 = n200; r.fclose = fclose;
            r.prov = r.isTree = r.hasSpot = r.hasCrown = r.setLife = false; r.tree = null; r.slot = null;
            cur = r; curFs0 = fruitSpots.Count; curCr0 = crowns.Count; curLt0 = LTreesDrawn;
        }

        void EndRecord(int b)
        {
            if (cur == null) return;
            if (fruitSpots.Count > curFs0) { cur.hasSpot = true; cur.spot = fruitSpots[curFs0]; }
            if (crowns.Count > curCr0) { cur.hasCrown = true; cur.crown = crowns[curCr0]; }
            cur.isTree = LTreesDrawn > curLt0;
            cur.setLife = lifeTickOf.TryGetValue(b, out int lt) && lt == cur.life;
            if (b == hidePlant) Prov(6);           // (being eaten: its fruit changes as it goes)
            cur = null;
        }

        bool Replay(int b, int life, float tick, float g, bool far, bool n90, bool n200, bool fclose)
        {
            if (b >= recs.Length) return false;
            var r = recs[b];
            if (r == null || r.prov || r.epoch != plantEpoch || frameNo - r.frame >= CacheFrames || Mathf.Abs(tick - r.tick) >= CacheTicks
                || r.life != life || r.far != far || r.n90 != n90 || r.n200 != n200 || r.fclose != fclose || b == hidePlant || Mathf.Abs(r.g - g) > 0.005f)
            {
                if (EvoFrameProf.on)
                    statMiss[r == null ? 0 : r.prov ? 1 : r.epoch != plantEpoch ? 2 : frameNo - r.frame >= CacheFrames ? 3 : Mathf.Abs(tick - r.tick) >= CacheTicks ? 4
                             : r.life != life ? 5 : Mathf.Abs(r.g - g) > 0.005f ? 7 : 6]++;
                return false;
            }
            for (int i = 0; i < r.n; i++)
            {
                ref var d = ref r.draws[i];
                if (!EvoCull.Visible(d.c, d.r, d.shadow)) continue;
                if (d.kind < 2) AddNow(d.mesh, d.m, d.kind == 1); else AddGrowNow(d.mesh, d.m, d.kind == 3, d.grow);
            }
            if (r.hasSpot) fruitSpots.Add(r.spot);
            if (r.hasCrown) crowns.Add(r.crown);
            if (r.tree != null) r.tree.used = frameNo;
            if (r.slot != null) r.slot.used = frameNo;
            if (r.isTree) LTreesDrawn++;
            if (r.setLife) lifeTickOf[b] = life;
            drawn++; statReplayedPlants++;
            return true;
        }

        public static bool skipLTrees, skipPlants;            // profiling only: leave these draws out (EvoFrameProfile -profAlt)

        // meshes drawn alone (L-trees, their fruit, most plant bodies) go through pooled renderers on the planet: an
        // instanced call per single mesh was half the frame's render cost (EvoMeshPool). Small groups go too.
        const int PoolMax = 4;
        EvoMeshPool pool;
        bool Pooling => EvoMeshPool.enabled && data.IsPlanet && world.root != null;
        void PoolBegin()
        {
            if (!Pooling || EvoBRG.Use) { pool?.HideAll(); return; }      // (EvoBRG draws single meshes as cheaply)
            pool ??= new EvoMeshPool(rp.material, world.root.transform, "Evo plant");
            Shader.SetGlobalFloat(GrowId, 1f);
            pool.Begin();
        }
        /// <summary>The pooled renderers, for whoever tears the world down.</summary>
        public void DisposePool() { pool?.Dispose(); pool = null; }

        void SubmitGrow(Dictionary<Mesh, (List<Matrix4x4> m, List<float> g)> bt, RenderParams p)
        {
            if (skipLTrees) return;
            if (EvoBRG.Use)
            {   // one BatchRendererGroup for every mesh (EvoBRG): each instance with its own growth
                var brg = EvoBRG.Current; bool sh = p.shadowCastingMode != ShadowCastingMode.Off;
                foreach (var kv in bt)
                {
                    var (l, gl) = kv.Value;
                    if (l.Count == 0) continue;
                    int g = brg.Group(kv.Key, p.material, sh, 1f, 1f);
                    brg.AddRange(g, l, gl);
                    EvoFrameProf.Draw(EvoFrameProf.D_LTREES, l.Count);
                }
                return;
            }
            bool pooling = Pooling && pool != null;
            growProps ??= new MaterialPropertyBlock();
            foreach (var kv in bt)
            {
                var (l, gl) = kv.Value;
                if (pooling && l.Count > 0 && l.Count <= PoolMax)
                {   // a full-grown tree reads _EvoGrow 1: the renderers' value (a global; instanced draws carry their own)
                    bool grown = true;
                    for (int i = 0; i < gl.Count; i++) if (gl[i] != 1f) { grown = false; break; }
                    if (grown) { for (int i = 0; i < l.Count; i++) pool.Draw(kv.Key, l[i], p.shadowCastingMode, 1f); continue; }
                }
                for (int s0 = 0; s0 < l.Count; s0 += chunk.Length)
                {
                    int n = Mathf.Min(chunk.Length, l.Count - s0);
                    l.CopyTo(s0, chunk, 0, n); gl.CopyTo(s0, growChunk, 0, n);
                    growProps.SetFloatArray(GrowId, growChunk);
                    var r = p; r.matProps = growProps; r.worldBounds = EvoCull.InstanceBounds(chunk, 0, n, kv.Key.bounds, 1f);
                    Graphics.RenderMeshInstanced(r, kv.Key, 0, chunk, n); EvoFrameProf.Draw(EvoFrameProf.D_LTREES, n);
                }
            }
        }

        void Add(Mesh m, in Matrix4x4 mat, bool far = false)
        {
            if (m == null) return;
            if (cur != null && !Record(m, mat, far ? 1 : 0, 1f, !far)) return;
            if (!EvoCull.Visible(m, mat, !far)) return;          // off screen (far ones cast no shadow)
            AddNow(m, mat, far);
        }
        void AddNow(Mesh m, in Matrix4x4 mat, bool far)
        {
            var bt = far ? batchFar : batch;
            if (!bt.TryGetValue(m, out var l)) bt[m] = l = new List<Matrix4x4>(256);
            l.Add(mat);
        }

        public struct FruitSpot
        {
            public Vector3 p, up; public float h, r;
            internal int b; internal Matrix4x4 m; internal Mesh fm, fall;   // fruit spots: the plant, its matrix, fruit and windfall meshes
            internal int offA, offB;                                        // the fruit slots not on it now (eaten, or not grown)
        }
        readonly List<FruitSpot> fruitSpots = new List<FruitSpot>();
        /// <summary>Living tall plants drawn this frame near the camera (where tree nests sit): base, up, height, crown radius.</summary>
        public readonly List<FruitSpot> crowns = new List<FruitSpot>();

        /// <summary>Planet: the fruit on the nearest plant in fruit (drawn last frame near the camera) whose crown comes
        /// within maxD of a point; t = a spot on the near side of its crown, about halfway up.</summary>
        public bool NearestFruit(Vector3 from, float maxD, out Vector3 t)
        {
            t = Vector3.zero;
            float best = maxD;
            bool found = false;
            foreach (var f in fruitSpots)
            {
                var v = from - f.p;
                var hz = v - f.up * Vector3.Dot(v, f.up);
                float d = hz.magnitude - f.r;
                if (d >= best) continue;
                best = d; found = true;
                var toward = hz.sqrMagnitude > 1e-6f ? hz.normalized : Vector3.zero;
                t = f.p + f.up * Mathf.Clamp(f.h * 0.5f, 0.15f, Mathf.Max(0.15f, f.h * 0.85f)) + toward * f.r * 0.8f;
            }
            return found;
        }

        // ---------------------------------------------------------------- L-system trees (SimRun.Trees)
        // A tree-kind plant with a genome is drawn in the plants' own soft style from its grown body (Runtime/Trees):
        // the L-system decides the shape, the old pipeline the look. Its main wood (the thickest segments: by the pipe
        // model a connected skeleton from the base) becomes chunky trunk pieces with rounded joints, and its leaves,
        // gathered into a few clusters, become crown blobs sized to each cluster. Twigs, single leaves and fruit cells
        // aren't drawn: at TreeForest.Scale they were noise. That Form then goes through BuildBody / BuildFruit like any
        // other plant: palette colours from the plant genes, wilting, the gene mods (thorns, seed puffs, jungle leaves,
        // stilt roots, runners) and fruit sitting on the blobs. The Form is built at an old tree's size (LTreeRefHeight
        // tall) and drawn scaled back to the tree's true size, so the fruit and mods (sized for the old plants) keep the
        // same proportion to the tree. A tree not built yet isn't drawn (never the old stand-in). Built lazily (a few
        // a frame), cached per plant life and state, and dropped when unseen.
        sealed class LTree
        {
            public Trees.TreeBody body; public Form live, dead, liveFar, deadFar; public Look lk; public Style st; public Vector2 crown;
            public float[] genes; public string group; public Trees.TreeGenome g; public Land land; public float variety;   // g: the genome it was grown from          // sharing: its shape genes (in mutation steps) and group
            public bool gone;                                   // evicted: whoever still points at it looks again
            public float heightU;                               // grown height (planet units): how long it takes to grow
            public float unit = 1f;                            // Form units per planet unit (see LTreeUnit)
            public readonly Mesh[] bodies = new Mesh[6];      // state * 2 + far
            public readonly Mesh[] fruit = new Mesh[10];      // level * 2 + close
            public int used; public float trunkR;               // (trunkR: its trunk's radius at the base, Form units)
            // built on worker threads (asyncBuilds): growing (body, unit, height), then each body's form and mesh data
            public System.Threading.Tasks.Task<LPrep> prep;
            public readonly System.Threading.Tasks.Task<(Form form, EvoWorld.BuiltArrays mesh)>[] bodyJobs = new System.Threading.Tasks.Task<(Form, EvoWorld.BuiltArrays)>[6];
            public bool Ready => body != null;
        }
        sealed class LPrep { public Trees.TreeBody body; public float unit, heightU; }

        /// <summary>L-trees are grown, and their bodies' forms and mesh data built, on worker threads; only the Mesh is made
        /// here. A tree shows when it is ready, a frame or few after it is wanted (the budget made it wait before too).
        /// Batch tools (stills) build at once unless forceAsync (the frame profiler).</summary>
        public static bool asyncBuilds = true, forceAsync;
        static bool AsyncBuilds => asyncBuilds && (forceAsync || !Application.isBatchMode);
        static int buildsInFlight;
        static readonly int MaxInFlight = Mathf.Max(2, System.Environment.ProcessorCount / 2);

        LPrep Prep(Trees.TreeGenome g)
        {
            var body = Trees.TreeGrowth.Grow(g, Trees.TreeForest.Model());
            double topM = 0; for (int i = 0; i < body.count; i++) topM = System.Math.Max(topM, body.end[i].y);
            return new LPrep { body = body, unit = LTreeUnit(body), heightU = Mathf.Max(0.3f, (float)(topM * Trees.TreeForest.Scale)) };
        }

        void Adopt(LTree t, LPrep p)
        {
            t.body = p.body; t.unit = p.unit; t.heightU = p.heightU; t.prep = null;
            if (t.group != null && !t.gone)
            {   // others alike may be drawn from it afar
                if (!ltreeGroups.TryGetValue(t.group, out var grp)) ltreeGroups[t.group] = grp = new List<LTree>();
                grp.Add(t);
            }
        }

        /// <summary>A worker's result, or (failed) the same built here.</summary>
        static T Result<T>(System.Threading.Tasks.Task<T> job, System.Func<T> again)
        {
            if (job.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) return job.Result;
            Debug.LogException(job.Exception);
            return again();
        }

        (Form, EvoWorld.BuiltArrays) BodyData(LTree t, int v, int state, bool far, Form given)
        {
            var form = given ?? LTreeForm(t.g, t.body, state == 2, t.unit, t.crown.x, t.crown.y, LTreeLod && far, t.land, t.variety);
            return (form, BuildBody(t.st, v, state, t.lk, far, form).Snapshot());
        }

        /// <summary>Far L-tree bodies (past NearDist) get lighter wood: 5-sided tubes with every other ring (the wood was ~60%
        /// of a far tree's tris); the crown pieces and leaf cards are as before, so the silhouette and crown stay.</summary>
        public static bool LTreeLod = true;
        /// <summary>(profiling) Forget every far L-tree body, so the next frames build them again (after LTreeLod flips).</summary>
        public void DropFarLTrees()
        {
            foreach (var t in lbuilt)
            {
                for (int i = 1; i < t.bodies.Length; i += 2)
                {
                    var mm = t.bodies[i];
                    if (mm != null) { batchFar.Remove(mm); growBatchFar.Remove(mm); batch.Remove(mm); growBatch.Remove(mm); EvoBRG.Current?.Forget(mm); UnityEngine.Object.Destroy(mm); }
                    t.bodies[i] = null; t.bodyJobs[i] = null;
                }
                t.liveFar = t.deadFar = null;
            }
            plantEpoch++;
        }
        static ref Form FormSlot(LTree t, int state, bool far)
        {
            if (state == 2) { if (far && LTreeLod) return ref t.deadFar; return ref t.dead; }
            if (far && LTreeLod) return ref t.liveFar; return ref t.live;
        }
        // a plant life: its own tree (exact, built from its genome) and the one it is drawn as from afar (another's, alike)
        sealed class LSlot { public LTree own, far; public int used; }
        // [0] every tree its own (LTreeShare 0), [1] sharing: both kept, so a profiling A/B can flip between them each frame
        readonly Dictionary<long, LSlot>[] lslots = { new Dictionary<long, LSlot>(), new Dictionary<long, LSlot>() };
        Dictionary<long, LSlot> ltrees => lslots[LTreeShare > 0f ? 1 : 0];
        readonly List<LTree> lbuilt = new List<LTree>();            // every tree built (with meshes)
        /// <summary>Plant lives drawn as L-trees (in the current mode); LTreeMeshes is how many distinct trees they use.</summary>
        public int LTreeCount => ltrees.Count;

        // ---- sharing, far off: trees that look alike there are drawn from the same meshes. Almost every tree's genome is
        // its own (the genes drift with each seed), and an L-tree's growth is touchy: genomes a couple of mutation steps
        // apart can grow visibly different trees, which shows up close. So within NearDist every tree is its own, exactly
        // as its genes grow it. Beyond it (the far meshes: fewer leaves and sides), a tree with no meshes of its own takes
        // an already built tree's (the nearest in its group) when they have the same rules and growth passes, the same
        // look (leaf colour, thorns, cold, wet, broad, succulent, runners: Look), the same crown mix (to a fifth), the
        // same mesher switches (bark tone, thorns: GroupKey) and every shape gene within LTreeShare mutation steps of it
        // (not RMS: that lets one gene stray several steps). It skips growing, forming and meshing and is drawn at its
        // own place, turn, growth and state from those meshes (built at a reference height, so it stands at that tree's
        // height), so far draws batch into instanced calls. Coming near, it gets its own tree (built then), at the
        // near/far switch where the meshes change anyway.
        /// <summary>How alike (largest difference of any shape gene, in mutation steps) a far tree must be to an already
        /// built one to be drawn with its meshes. 0: every tree its own, near and far (as before).</summary>
        public static float LTreeShare = 3.0f;
        readonly Dictionary<string, List<LTree>> ltreeGroups = new Dictionary<string, List<LTree>>();
        /// <summary>Distinct trees built (prototypes); LTreeCount is how many plant lives are drawn from them.</summary>
        public int LTreeMeshes => lbuilt.Count;
        /// <summary>Per mode (own meshes | shared): plant lives drawn, distinct trees they use, and those trees' vertices.</summary>
        public string LTreeArms()
        {
            string Arm(int a)
            {
                var ts = new HashSet<LTree>();
                foreach (var kv in lslots[a]) foreach (var t in new[] { kv.Value.own, kv.Value.far }) if (t != null && !t.gone) ts.Add(t);
                long n = 0; foreach (var t in ts) { foreach (var m in t.bodies) if (m != null) n += m.vertexCount; foreach (var m in t.fruit) if (m != null) n += m.vertexCount; }
                return $"{lslots[a].Count} lives from {ts.Count} trees ({n / 1000}k verts)";
            }
            return $"own: {Arm(0)} | shared: {Arm(1)}";
        }
        /// <summary>Vertices in every built tree's meshes (bodies and fruit): what the sharing saves in memory.</summary>
        public long LTreeVerts()
        {
            long n = 0;
            foreach (var t in lbuilt) { foreach (var m in t.bodies) if (m != null) n += m.vertexCount; foreach (var m in t.fruit) if (m != null) n += m.vertexCount; }
            return n;
        }
        public static int statShared;
        // each shape gene's mutation step (TreeGenome.Mutate): the traits of T, B, L, F (6 x 0.1, 3 x 0.2), spread,
        // decay, azimuth, then the leaf and root blocks
        static readonly float[] GeneStep = BuildGeneStep();
        static float[] BuildGeneStep()
        {
            var st = new List<float>();
            for (int c = 0; c < 4; c++) { for (int q = 0; q < 6; q++) st.Add(0.1f); for (int q = 0; q < 3; q++) st.Add(0.2f); }
            st.Add(0.12f); st.Add(0.03f); st.Add(0.15f);
            for (int q = 0; q < 9; q++) st.Add(0.12f);
            return st.ToArray();
        }

        static float[] ShapeGenes(Trees.TreeGenome g)
        {
            var v = new float[GeneStep.Length]; int k = 0;
            foreach (var t in g.traits)
            {
                v[k++] = (float)t.thickness; v[k++] = (float)t.length; v[k++] = (float)t.woodiness; v[k++] = (float)t.spikiness;
                v[k++] = (float)t.discolour; v[k++] = (float)t.size; v[k++] = (float)t.turn; v[k++] = (float)t.tropism; v[k++] = (float)t.twist;
            }
            v[k++] = (float)g.spread; v[k++] = (float)g.decay; v[k++] = (float)g.azimuth;
            v[k++] = (float)g.leafLen; v[k++] = (float)g.leafAspect; v[k++] = (float)g.leafLobes; v[k++] = (float)g.leafPoint; v[k++] = (float)g.leafCluster;
            v[k++] = (float)g.rootRate; v[k++] = (float)g.rootReach; v[k++] = (float)g.rootGrip; v[k++] = (float)g.rootThick;
            for (int i = 0; i < v.Length; i++) v[i] /= GeneStep[i];
            return v;
        }

        static string GroupKey(Trees.TreeGenome g, Style st, in Look lk, Vector2 crown)
        {
            var sb = new System.Text.StringBuilder(32);
            sb.Append((int)st).Append(':');
            foreach (var c in g.ruleT) sb.Append((char)('0' + (int)c));
            sb.Append('|');
            foreach (var c in g.ruleB) sb.Append((char)('0' + (int)c));
            sb.Append('|').Append(g.passes).Append('|').Append(lk.BodyKey(0, 0, 0)).Append('|')
              .Append(Mathf.RoundToInt(crown.x * 5f)).Append(Mathf.RoundToInt(crown.y * 5f));
            // the mesher's switches (a tree near one would flip across it): the bark tone bin (LTreeForm) and thorns on the
            // trunk and branch wood (spikiness >= 0.12)
            var tT = g.traits[(int)Trees.Cell.T]; var tB = g.traits[(int)Trees.Cell.B];
            sb.Append('|').Append(Mathf.Clamp((int)(tT.discolour * 4), 0, 3)).Append(tT.spikiness >= 0.12 ? 't' : '-').Append(tB.spikiness >= 0.12 ? 'b' : '-');
            return sb.ToString();
        }

        /// <summary>The prototype in a group nearest these genes (largest gene difference), if every gene is within
        /// LTreeShare steps (null if none).</summary>
        static LTree Nearest(List<LTree> grp, float[] v)
        {
            LTree best = null; float bd = LTreeShare;
            foreach (var t in grp)
            {
                float d = 0f; var u = t.genes;
                for (int i = 0; i < v.Length && d <= bd; i++) d = Mathf.Max(d, Mathf.Abs(u[i] - v[i]));
                if (d <= bd) { bd = d; best = t; }
            }
            return best;
        }
        /// <summary>Live play: each plant's fruit straight from the sim (0..1; below 0: the slot is empty), every frame,
        /// instead of the track's 500-tick samples, so a plant you eat from empties as you eat. Null: from the track.</summary>
        public System.Func<int, float> liveFruit;
        /// <summary>Where the crowns turn narrow (taiga): the conifer weight rises from 0 at this climate
        /// (EvoPlanet.MeanTemperature) + 0.18 to 1 at this - 0.10; cold-hardy lineages get +0.25 per step of their cold gene.</summary>
        public float LTreeTaigaTemp = 0.38f;
        /// <summary>Where the crowns turn flat (savanna): the weight rises from 0 at this - 0.10 to 1 at this + 0.06
        /// (the dry belt); a third as much for broadleaf or wetroot lineages (rainforest), none once narrow.</summary>
        public float LTreeSavannaTemp = 0.86f;

        static float Ramp(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        /// <summary>How flat (savanna) and how narrow (taiga) a plant's crown is, 0..1 each, from where it grows and its
        /// own genes; in between, bushy clumps (rainforest, oak). Both change smoothly with latitude.</summary>
        Vector2 CrownMix(in Look lk, Vector3 pp)
        {
            float T = EvoPlanet.MeanTemperature(pp);
            float narrow = Mathf.Clamp01(Ramp(LTreeTaigaTemp + 0.18f, LTreeTaigaTemp - 0.10f, T) + 0.25f * lk.cold);
            // savanna: the dry country (with a rain map, EvoArid), else the hottest ground
            float sav = EvoArid.On ? EvoArid.Dry(pp, T) : Ramp(LTreeSavannaTemp - 0.10f, LTreeSavannaTemp + 0.06f, T);
            float flat = sav * (lk.broad == 1 || lk.wet == 1 ? 0.35f : 1f) * (1f - narrow);
            return new Vector2(flat, narrow);
        }
        /// <summary>The kinds of country that have leaves of their own (drawing only; 0: none, the plant's genes alone).</summary>
        enum Land { Temperate, Tundra, Boreal, Savanna, Desert, Coast }

        /// <summary>Which of them a spot is, by its mean temperature (latitude), rain and how near the water is; the borders
        /// wander a little so no line shows. variety: a fixed 0..1 for the spot, for countries where only some plants are
        /// the local kind.</summary>
        Land LandAt(Vector3 pp, out float variety)
        {
            var u = pp.normalized;
            float Hash(float k) => Mathf.Repeat(Mathf.Sin(Mathf.Round(u.x * 997f) * 12.9898f + Mathf.Round(u.y * 997f) * 78.233f + Mathf.Round(u.z * 997f) * 37.719f + k) * 43758.55f, 1f);
            variety = Hash(1f);
            float T = EvoPlanet.MeanTemperature(pp) + (Hash(2f) - 0.5f) * 0.05f;
            if (T < 0.30f) return Land.Tundra;
            if (T < 0.48f) return Land.Boreal;
            float dry = EvoArid.Dry(pp, T), arid = EvoArid.Aridity(pp);
            if (dry > 0.55f) return Land.Desert;
            if (T > 0.62f && (dry > 0.08f || arid > 0.38f)) return Land.Savanna;
            if (T > 0.72f) { world.GroundFields(pp, out _, out _, out float wd); if (wd > -16f) return Land.Coast; }
            return Land.Temperate;
        }

        /// <summary>A plant's local look: what its leaf cards are cut as (the card's w, EvoVertexLit EvoCardMask) or the body it
        /// is drawn with instead of crowns.</summary>
        enum Habit { Own, Needle, Acacia, Heath, Agave, Palm }
        const float NeedleCard = 6f, FeatherCard = 8f, HeathCard = 10f, BloomCard = 12f;

        /// <summary>Extra L-trees to draw (editor previews): a plant life (its genome in tree, its spot in p) and a yaw.</summary>
        public readonly List<(ReplayData.PlantLife life, float rot)> previewTrees = new List<(ReplayData.PlantLife, float)>();
        /// <summary>How grown the preview trees are drawn (their features grow in with it; the trees stand full size).</summary>
        public float previewGrow = 1f;
        /// <summary>How full of fruit the preview trees are (0: in flower; 0.5 some fruit).</summary>
        public float previewFull = 0.5f;
        /// <summary>Ground kept bare round the preview trees (r2 0: none).</summary>
        public (Vector3 p, float r2) previewClear;
        /// <summary>Most wood pieces an L-tree is drawn with (its thickest segments).</summary>
        public int LTreeWoodPieces = 28;
        /// <summary>Most crown blobs an L-tree's leaves are gathered into.</summary>
        public int LTreeBlobs = 8;
        /// <summary>A branch is drawn only if it carries at least this share of the tree's leaves beyond it (no bare
        /// stubs); fewer, leafier branches mean fewer, bigger crown pieces.</summary>
        public float LTreeBranchShare = 0.025f;
        /// <summary>Crown pieces an L-tree aims for: a bush the fewest, a 17.5 m tree the most.</summary>
        public int LTreePiecesMin = 3, LTreePiecesMax = 9;
        /// <summary>Largest a crown piece may be (radius), as a share of its tree's height: wider leaf spreads split into
        /// more pieces instead of one giant lump.</summary>
        public float LTreePieceMaxFrac = 0.3f;
        /// <summary>A small plant's wood is drawn this much thicker than its real radius, so it reads; it fades to the
        /// true thickness for trees of 20 m and more.</summary>
        public float LTreeWoodThick = 1.6f;
        /// <summary>The height (Form units) an L-tree's Form is built at: an old tree's.</summary>
        public float LTreeRefHeight = 4.5f;
        /// <summary>Fruit on the L-trees, relative to the old plants' (proportion to the tree).</summary>
        public float LTreeFruitScale = 0.6f;
        /// <summary>Most an L-tree's crown pieces tilt from level (degrees).</summary>
        public float LTreeMaxTilt = 25f;
        /// <summary>The Form unit at which L-tree fruit is LTreeFruitScale of the old plants' (a small tree's): every
        /// L-tree's fruit has that same real size.</summary>
        public float LTreeFruitRefUnit = 1.1f;
        /// <summary>L-tree builds a frame (trees, bodies, fruit); stills raise it so the view is built out before the shot.</summary>
        public static int LBuildsPerFrame = 8;
        /// <summary>Build counts (profiling, EvoFrameProfile): L-trees grown, their bodies and fruit made, eaten-fruit copies, trees evicted.</summary>
        public static int statGrow, statBody, statFruit, statWithout, statEvict;
        /// <summary>(profiling) plants past the distance and horizon culls, those of them in view, and L-tree builds
        /// (trees, bodies) for a tree under 4 px tall on screen.</summary>
        public static long statPassed, statInView, statTinyGrow, statTinyBody, statSkipped;
        /// <summary>Plants out of view whose shadow can't reach the view either are skipped whole (EvoBRG would cull
        /// their instances anyway). ShadowReach: past the shadow distance (100 m) nothing casts.</summary>
        public static bool skipUnseen = true;
        public static readonly long[] statLtParts = new long[8];
        public static readonly long[] statFormTris = new long[6];   // profiling: forms' tube tris (full, lod), ground roots, hanging roots, forms (full, lod)   // profiling: L-tree body tris built: [far*4 + cards/cores/wood/other]
        static void TriStat(Form f, bool far, int kind, int idx) { if (EvoFrameProf.on && f.lsys) System.Threading.Interlocked.Add(ref statLtParts[(far ? 4 : 0) + kind], idx / 3); }
        public static readonly long[] statLtDist = new long[6], statLtTris = new long[6];   // profiling: L-trees in view by distance (0-30-50-70-100-150-)
        public static float ShadowReach = 110f;
        public static long statTCull, statTState, statTRest;
        public static long statTGrow, statTForm, statTBuild, statTMesh, statTFruit;   // (profiling) L-tree build stages
        static long BT => EvoFrameProf.on ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;           // (profiling) stopwatch ticks: culls, PlantState, the rest
        float pxPerUnit;                                  // pixels per metre at 1 m from the camera (this frame)
        int lBuilds, frameNo;
        public int LTreesDrawn { get; private set; }

        /// <summary>Form units per planet unit for a grown tree: its Form stands LTreeRefHeight tall.</summary>
        float LTreeUnit(Trees.TreeBody b)
        {
            double top = 0;
            for (int i = 0; i < b.count; i++) top = System.Math.Max(top, b.end[i].y);
            return Mathf.Clamp(LTreeRefHeight / Mathf.Max(0.05f, (float)(top * Trees.TreeForest.Scale)), 0.5f, 40f);
        }

        /// <summary>The Form of a grown L-system tree, ground at y = 0, in Form units (planet units × unit, so it stands
        /// about LTreeRefHeight tall). dead: the bare wood only (the canopy masses are still recorded, for the mods and
        /// the fruit). flat and narrow (0..1, CrownMix) blend the crown between bushy clumps, flat savanna plates and a
        /// narrow conifer: every setting moves smoothly with them, so crowns change gradually across latitudes.
        /// <para>Foliage sits on the wood, never beside it: only branches that carry leaves are drawn; every leaf belongs
        /// to the drawn branch it grows from; each branch's leaves make one to three crown pieces, the outermost holding
        /// the branch's end and the others touching the branch. Drawing only: the genome and the sim are untouched.</para></summary>
        Form LTreeForm(Trees.TreeGenome g, Trees.TreeBody b, bool dead, float unit, float flat = 0f, float narrow = 0f, bool lod = false,
                       Land land = Land.Temperate, float variety = 0f)
        {
            var f = new Form { unit = unit, lsys = true };
            float S = (float)Trees.TreeForest.Scale * unit;
            Vector3 P(Trees.V3 q) => new Vector3((float)q.x, (float)q.y, (float)q.z) * S;
            int nc = b.count;
            double rBase = nc > 0 ? b.radius[0] : 0, topY = 0;
            for (int i = 0; i < nc; i++) topY = System.Math.Max(topY, b.end[i].y);
            bool IsWood(int i) => b.type[i] == Trees.Cell.T || b.type[i] == Trees.Cell.B;
            bool IsLeaf(int i) => b.type[i] == Trees.Cell.L || b.type[i] == Trees.Cell.F;

            // ---- what it looks like where it stands: low large-leaved plants and weeping trees stay themselves anywhere
            double highest = 0;
            for (int q = 0; q < nc; q++) highest = System.Math.Max(highest, b.end[q].y);
            bool low = highest < BroadMaxHeight, rosette = low && g.leafLen > BroadMinLeaf;
            bool weeping = g.traits[(int)Trees.Cell.B].tropism < -0.2;
            if (!dead && !rosette && !weeping)
                f.habit = land == Land.Tundra ? (low ? Habit.Heath : Habit.Needle)
                        : land == Land.Boreal ? Habit.Needle
                        : land == Land.Savanna ? (variety < 0.8f ? Habit.Acacia : Habit.Own)
                        : land == Land.Desert ? (low ? (variety < 0.7f ? Habit.Agave : Habit.Own) : Habit.Acacia)
                        : land == Land.Coast && highest > 3.5 && highest < 15.0 && variety < 0.6f ? Habit.Palm : Habit.Own;
            if (f.habit == Habit.Needle && !low) narrow = Mathf.Max(narrow, 0.7f);
            if (f.habit == Habit.Acacia) { flat = 1f; narrow = 0f; }

            // ---- leaves beyond each cell (children always come after their parents)
            var leafSub = new int[nc]; int leaves = 0;
            for (int i = nc - 1; i >= 0; i--)
            {
                if (IsLeaf(i)) { leafSub[i]++; leaves++; }
                if (b.parent[i] >= 0) leafSub[b.parent[i]] += leafSub[i];
            }

            // ---- the drawn wood: the thickest segments that carry a fair share of the leaves (no bare stubs or leaders);
            // a parent always carries at least its child's leaves and is at least as thick, so what's kept stays connected
            var wood = new List<int>();
            for (int i = 0; i < nc; i++) if (IsWood(i)) wood.Add(i);
            wood.Sort((x, y) => b.radius[y].CompareTo(b.radius[x]));
            int pieces = Mathf.RoundToInt(LTreeWoodPieces * Mathf.Lerp(1f, 2.5f, Mathf.InverseLerp(5f, 20f, (float)topY)) * (1f + 0.6f * flat));
            double rMin = rBase * 0.08;
            if (wood.Count > pieces) rMin = System.Math.Max(rMin, b.radius[wood[pieces - 1]]);
            // a budget of crown pieces by size (a bush ~3, a small tree ~4-5, a jungle giant ~9): the leaf share a drawn
            // branch needs rises until the leafy branches fit it; the leaves of branches left out go to the branch they
            // grow from, so each piece covers more and grows bigger
            int budget = Mathf.Clamp(Mathf.RoundToInt(LTreePiecesMin + (LTreePiecesMax - LTreePiecesMin) * (float)topY / 17.5f), LTreePiecesMin, LTreePiecesMax);
            var kept = new bool[nc]; var kids = new int[nc];
            float share = LTreeBranchShare;
            for (int round = 0; round < 10; round++, share *= 1.45f)
            {
                int minLeaves = Mathf.Max(1, Mathf.CeilToInt(leaves * share));
                System.Array.Clear(kept, 0, nc); System.Array.Clear(kids, 0, nc);
                foreach (int i in wood) if (b.radius[i] >= rMin && (i == 0 || leafSub[i] >= minLeaves)) kept[i] = true;
                for (int i = 1; i < nc; i++) if (kept[i] && !kept[b.parent[i]]) kept[i] = false;   // (children follow parents)
                int branches = 0;                                          // chains: the trunk, plus every extra kept child
                for (int i = 0; i < nc; i++) if (kept[i]) { if (b.parent[i] < 0) branches++; else if (kids[b.parent[i]]++ > 0) branches++; }
                if (branches <= budget) break;
            }

            const float minR = 0.09f;
            var tone = dead ? Tone.Dead : Tone.Bark;
            float thick = Mathf.Lerp(LTreeWoodThick, 1f, Mathf.InverseLerp(3f, 20f, (float)topY));
            float R(int i) => Mathf.Max(minR, (float)b.radius[i] * S * thick);
            // chains: each kept segment carries on into its thickest kept child; one smooth tapered tube per chain
            var next = new int[nc];
            for (int i = 0; i < nc; i++) next[i] = -1;
            for (int i = 1; i < nc; i++)
            {
                int pa = b.parent[i];
                if (!kept[i] || !kept[pa]) continue;
                if (next[pa] < 0 || b.radius[i] > b.radius[next[pa]]) next[pa] = i;
            }
            float dis = (float)g.traits[(int)Trees.Cell.T].discolour;
            int[] tones = { 5, 3, 22, 20 };
            Color brown = f.habit == Habit.Acacia ? Color.Lerp(Color.Lerp(EvoPalette.Get(3), EvoPalette.Get(4), 0.6f), EvoPalette.Get(21), 0.2f)
                        : weeping ? Color.Lerp(EvoPalette.Get(24), EvoPalette.Get(4), 0.45f)
                        : Color.Lerp(Color.Lerp(EvoPalette.Get(20), EvoPalette.Get(24), 0.35f), EvoPalette.Get(4), 0.3f);
            brown = Color.Lerp(brown, EvoPalette.Get(5), 0.3f);             // (a quieter brown than the sum of the palette's)
            Color bark = dead ? EvoPalette.BarkDead : Color.Lerp(brown, EvoPalette.Get(tones[Mathf.Clamp((int)(dis * tones.Length), 0, tones.Length - 1)]), 0.18f);
            Color branchBark = dead ? bark : Color.Lerp(bark, EvoPalette.BarkPale, 0.18f);
            float top = Mathf.Max(0.5f, (float)topY * S);
            var chainOf = new int[nc]; for (int i = 0; i < nc; i++) chainOf[i] = -1;
            // drawn leaf by leaf, with no crown pieces: low large-leaved plants whatever bred them, agaves and palms
            f.broad = !dead && (rosette || f.habit == Habit.Agave || f.habit == Habit.Palm);
            var chains = new List<List<Vector3>>();                       // each chain's centreline
            var rad = new List<float>();
            for (int i0 = 0; i0 < nc; i0++)
            {
                if (!kept[i0]) continue;
                int pa = b.parent[i0];
                if (pa >= 0 && kept[pa] && next[pa] == i0) continue;          // not a chain start
                var line = new List<Vector3> { P(b.start[i0]) }; rad.Clear(); rad.Add(R(i0) * (pa < 0 ? 1.1f : 1f));
                int id = chains.Count;
                for (int i = i0; i >= 0; i = next[i])
                {
                    line.Add(P(b.end[i])); rad.Add(R(i)); chainOf[i] = id;
                    if (b.type[i] == Trees.Cell.T) f.trunkTop = Mathf.Max(f.trunkTop, P(b.end[i]).y);
                }
                chains.Add(line);
                if (f.broad) { }
                else if (lod)
                {   // far: 5 sides (twigs 4), every other ring on longer chains (the ends kept)
                    var ln = new List<Vector3>(); var rd = new List<float>();
                    for (int q = 0; q < line.Count; q++) if (line.Count <= 3 || q == 0 || q == line.Count - 1 || q % 2 == 0) { ln.Add(line[q]); rd.Add(rad[q]); }
                    f.Add(null, WoodTube(ln, rd, pa < 0 ? bark : branchBark, !dead && pa < 0, top, rad[0] < 0.15f ? 4 : 5, pa < 0), Vector3.zero, Quaternion.identity, Vector3.one, tone, 1f, 0.05f);
                }
                else f.Add(null, WoodTube(line, rad, pa < 0 ? bark : branchBark, !dead && pa < 0, top, 7, pa < 0), Vector3.zero, Quaternion.identity, Vector3.one, tone, 1f, 0.05f);
            }
            if (nc > 0) f.trunkR = R(0);
            if (EvoFrameProf.on) { int wt = 0; foreach (var pc in f.pieces) if (pc.fallback != null && pc.part == null) wt += pc.fallback.t.Length / 3; System.Threading.Interlocked.Add(ref statFormTris[lod ? 1 : 0], wt); System.Threading.Interlocked.Increment(ref statFormTris[lod ? 5 : 4]); }

            // ---- each leaf belongs to the drawn branch it grows from (its nearest kept ancestor's chain)
            var own = new int[nc];
            for (int i = 0; i < nc; i++)
            {
                own[i] = kept[i] ? chainOf[i] : (b.parent[i] >= 0 ? own[b.parent[i]] : -1);
            }
            LTreeFeatures(f, g, b, dead, S, thick, top, bark, chains, own, kept, R, lod);

            var byChain = new List<Vector3>[chains.Count];
            for (int c = 0; c < chains.Count; c++) byChain[c] = new List<Vector3>();
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < nc; i++)
            {
                if (!IsLeaf(i) || own[i] < 0) continue;
                var p = P(b.end[i]);
                byChain[own[i]].Add(p);
                lo = Mathf.Min(lo, p.y); hi = Mathf.Max(hi, p.y);
            }

            // ---- crown pieces, one to three per branch, shaped by the crown mix, then seated on their branch
            float pad = (0.15f + 0.4f * (float)g.leafLen) * S * (0.8f + 0.25f * g.LeafK) * 0.6f, minBlob = Mathf.Max(0.3f, pad);
            var axis = nc > 0 ? P(b.start[0]) : Vector3.zero; axis.y = 0f;
            float maxTilt = Mathf.Lerp(LTreeMaxTilt, 6f, flat);
            float maxPiece = Mathf.Max(minBlob, LTreePieceMaxFrac * top);
            var blobs = new List<(Vector3 c, Quaternion rot, Vector3 r, bool flat, bool cone)>();
            var anchors = new List<List<Vector3>>();
            var cov = new float[3, 3];
            int pieceNo = 0;
            for (int ch = 0; ch < chains.Count; ch++)
            {
                var pts = byChain[ch];
                if (pts.Count == 0) continue;
                var line = chains[ch];
                var tip = line[line.Count - 1];
                float ext = 0f;
                { Vector3 mn = pts[0], mx = pts[0]; foreach (var p in pts) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); } ext = Mathf.Max(mx.x - mn.x, mx.z - mn.z); }
                int k = Mathf.Clamp(Mathf.CeilToInt(ext / (2f * maxPiece)), pts.Count >= 12 && pts.Count > leaves * 0.35f ? 2 : 1, 3);
                if (pts.Count < 6) k = 1;
                float ys = 1f + 2f * narrow;
                var q3 = new List<Vector3>(pts.Count);
                foreach (var p in pts) q3.Add(new Vector3(p.x, p.y * ys, p.z));
                Cluster(q3, k, out var of);
                // which piece is outermost on this branch (holds its end): the one whose leaves are nearest the tip
                int outer = 0; float bestTip = float.MaxValue;
                var centres = new Vector3[k]; var counts = new int[k];
                for (int i = 0; i < pts.Count; i++) { centres[of[i]] += pts[i]; counts[of[i]]++; }
                for (int c = 0; c < k; c++)
                {
                    if (counts[c] == 0) continue;
                    centres[c] /= counts[c];
                    float d = (centres[c] - tip).sqrMagnitude;
                    if (d < bestTip) { bestTip = d; outer = c; }
                }
                for (int c = 0; c < k; c++)
                {
                    int n = counts[c];
                    if (n == 0) continue;
                    var mid = centres[c];
                    System.Array.Clear(cov, 0, 9);
                    for (int q = 0; q < pts.Count; q++)
                    {
                        if (of[q] != c) continue;
                        var dq = pts[q] - mid;
                        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) cov[i, j] += dq[i] * dq[j] / n;
                    }
                    Eigen3(cov, out _, out var ax);
                    var nUp = ax[0].y < 0f ? -ax[0] : ax[0];
                    nUp = Vector3.RotateTowards(Vector3.up, nUp, maxTilt * Mathf.Deg2Rad, 0f).normalized;
                    var xa = Vector3.ProjectOnPlane(ax[2], nUp);
                    if (xa.sqrMagnitude < 1e-6f) xa = Vector3.ProjectOnPlane(ax[1], nUp);
                    xa.Normalize();
                    var za = Vector3.Cross(xa, nUp);
                    float sx = 0f, sy = 0f, sz = 0f;
                    for (int q = 0; q < pts.Count; q++)
                    {
                        if (of[q] != c) continue;
                        var dq = pts[q] - mid;
                        sx += Sq(Vector3.Dot(dq, xa)); sy += Sq(Vector3.Dot(dq, nUp)); sz += Sq(Vector3.Dot(dq, za));
                    }
                    sx = Mathf.Sqrt(sx / n); sy = Mathf.Sqrt(sy / n); sz = Mathf.Sqrt(sz / n);
                    float wide = Mathf.Clamp(sx * 1.9f + pad, minBlob, maxPiece), depth = Mathf.Clamp(sz * 1.9f + pad, minBlob * 0.8f, maxPiece);
                    float tall = Mathf.Min(sy * 1.9f + pad * 0.35f, maxPiece * 1.2f);
                    float h01 = Mathf.InverseLerp(lo, hi, mid.y);
                    float taper = Mathf.Lerp(1f, Mathf.Lerp(1.15f, 0.45f, h01), narrow);
                    var off = new Vector3(mid.x - axis.x, 0f, mid.z - axis.z) * (1f - 0.45f * narrow);
                    mid = new Vector3(axis.x + off.x, mid.y, axis.z + off.z);
                    wide *= taper * (1f + 0.15f * flat); depth *= taper * (1f + 0.15f * flat);
                    mid += nUp * sy * flat;
                    float w = Mathf.Max(wide, depth);
                    float thin = Mathf.Lerp(Mathf.Clamp(tall, w * 0.28f, w * 0.6f), w * 0.24f, flat);
                    var rot = Quaternion.LookRotation(za, nUp);
                    bool cone = Mathf.Repeat(pieceNo++ * 0.6180339f + 0.31f, 1f) < narrow * 1.1f - 0.05f;
                    var r = cone ? new Vector3(w * 0.95f, Mathf.Max(tall * 1.4f, w * 1.5f) * (0.8f + 0.6f * narrow), w * 0.95f)
                                 : new Vector3(wide, thin, depth);
                    // seated on its branch: the outermost piece holds the branch's end, the others the nearest point of
                    // the branch; a piece the shaping moved off its wood slides back until the wood is well inside it
                    var anchor = c == outer ? tip : NearestOn(line, mid);
                    if (cone)
                    {
                        var at = mid - Vector3.up * r.y * 0.4f;
                        float y01 = Mathf.Clamp01((anchor.y - at.y) / r.y);
                        if (anchor.y < at.y + 0.05f * r.y || y01 > 0.7f) { at.y = anchor.y - 0.3f * r.y; y01 = 0.3f; }
                        float allow = r.x * (1f - y01) * 0.6f;
                        var hz = new Vector3(at.x - anchor.x, 0f, at.z - anchor.z);
                        if (hz.magnitude > allow) { hz = hz.normalized * allow; at.x = anchor.x + hz.x; at.z = anchor.z + hz.z; }
                        blobs.Add((at + Vector3.up * r.y * 0.4f, rot, r, false, true)); anchors.Add(new List<Vector3> { anchor });
                    }
                    else
                    {
                        var local = Quaternion.Inverse(rot) * (anchor - mid);
                        float qd = Sq(local.x / r.x) + Sq(local.y / r.y) + Sq(local.z / r.z);
                        if (qd > 0.5f) mid = anchor - rot * (local * Mathf.Sqrt(0.5f / qd));
                        blobs.Add((mid, rot, r, thin / w < 0.5f, false)); anchors.Add(new List<Vector3> { anchor });
                    }
                }
            }
            // pieces that mostly overlap become one bigger piece, still holding both branches' wood
            for (bool merged = true; merged;)
            {
                merged = false;
                for (int a = 0; a < blobs.Count && !merged; a++)
                    for (int e = a + 1; e < blobs.Count && !merged; e++)
                    {
                        var A = blobs[a]; var E = blobs[e];
                        if (A.cone != E.cone || anchors[a].Count + anchors[e].Count > 2) continue;
                        float ra = Mathf.Max(A.r.x, A.r.z), re = Mathf.Max(E.r.x, E.r.z), d = (A.c - E.c).magnitude;
                        if (d > 0.35f * (ra + re)) continue;
                        float va = A.r.x * A.r.y * A.r.z, ve = E.r.x * E.r.y * E.r.z;
                        var big = va >= ve ? A : E;
                        var c = (A.c * va + E.c * ve) / (va + ve);
                        var r = Vector3.Min(Vector3.Max(A.r, E.r), Vector3.one * maxPiece * 1.2f);
                        var anc = new List<Vector3>(anchors[a]); anc.AddRange(anchors[e]);
                        if (!A.cone)
                        {
                            // grow (a little) and then slide so every anchor is inside
                            float worst = 0f;
                            foreach (var an in anc) { var l = Quaternion.Inverse(big.rot) * (an - c); worst = Mathf.Max(worst, Sq(l.x / r.x) + Sq(l.y / r.y) + Sq(l.z / r.z)); }
                            if (worst > 0.5f) r *= Mathf.Min(1.15f, Mathf.Sqrt(worst / 0.5f));
                            foreach (var an in anc)
                            {
                                var l = Quaternion.Inverse(big.rot) * (an - c);
                                float qd = Sq(l.x / r.x) + Sq(l.y / r.y) + Sq(l.z / r.z);
                                if (qd > 0.6f) c = an - big.rot * (l * Mathf.Sqrt(0.6f / qd));
                            }
                        }
                        blobs[a] = (c, big.rot, r, A.flat && E.flat, A.cone);
                        anchors[a] = anc;
                        blobs.RemoveAt(e); anchors.RemoveAt(e);
                        merged = true;
                    }
            }
            blobs.Sort((x, y) => (y.r.x * y.r.z).CompareTo(x.r.x * x.r.z));      // the biggest is the crown's heart
            if (f.habit == Habit.Heath)
                for (int q = 0; q < blobs.Count; q++)
                {
                    var bq = blobs[q]; float wd = Mathf.Max(bq.r.x, bq.r.z) * 1.15f;
                    blobs[q] = (bq.c, Quaternion.identity, new Vector3(wd, Mathf.Min(bq.r.y, wd * 0.62f), wd), false, false);
                }
            if (f.habit == Habit.Acacia && blobs.Count > 0)
            {   // at most three flat pads, the upper ones (bare limbs show under them), the highest the widest
                float high = float.MinValue; foreach (var bq in blobs) high = Mathf.Max(high, bq.c.y);
                if (!low) blobs.RemoveAll(bq => bq.c.y < high - top * 0.28f);
                if (!low && blobs.Count > 3) blobs.RemoveRange(3, blobs.Count - 3);
                for (int q = 0; q < blobs.Count; q++)
                {
                    var bq = blobs[q];
                    float wd = Mathf.Max(bq.r.x, bq.r.z) * (bq.c.y >= high - 0.01f ? 1.55f : 1.2f);
                    blobs[q] = (bq.c, Quaternion.identity, new Vector3(wd, wd * 0.34f, wd), true, false);
                }
            }
            bool tiers = f.habit == Habit.Needle && !low && blobs.Count > 0 && chains.Count > 0;
            if (tiers)
            {   // a fir: four tiers up the trunk, each narrower than the one under it
                float bottom = float.MaxValue, wide = 0f;
                foreach (var bq in blobs)
                {
                    bottom = Mathf.Min(bottom, bq.c.y - bq.r.y * (bq.cone ? 0.4f : 0.8f));
                    wide = Mathf.Max(wide, new Vector2(bq.c.x - axis.x, bq.c.z - axis.z).magnitude * 0.5f + Mathf.Max(bq.r.x, bq.r.z));
                }
                bottom = Mathf.Clamp(bottom, top * 0.15f, top * 0.45f);
                wide = Mathf.Clamp(wide, top * 0.22f, top * 0.36f);
                var trunk = chains[0];
                Vector3 OnTrunk(float y)
                {
                    for (int i = 1; i < trunk.Count; i++)
                        if (trunk[i].y >= y) return Vector3.Lerp(trunk[i - 1], trunk[i], Mathf.InverseLerp(trunk[i - 1].y, trunk[i].y, y));
                    return new Vector3(trunk[trunk.Count - 1].x, y, trunk[trunk.Count - 1].z);
                }
                float step = (top * 1.08f - bottom) / 4.3f;
                for (int q = 0; q < 4; q++)
                {
                    float rr = wide * (q == 0 ? 1f : q == 1 ? 0.78f : q == 2 ? 0.56f : 0.36f);
                    var at = OnTrunk(bottom + step * q);
                    var size = new Vector3(rr, step * (q == 3 ? 2.1f : 1.75f), rr);
                    f.Mass(at + Vector3.up * size.y * 0.38f, new Vector3(rr * 0.72f, size.y * 0.48f, rr * 0.72f));
                    f.Add("Crown_Conifer", Spire, at, Quaternion.Euler(0, q * 37f, 0), size, Tone.Leaf, 0.86f + 0.07f * q, 0.1f, 0.05f);
                }
                blobs.Clear();
            }
            for (int q = 0; q < blobs.Count; q++)
            {
                var (c, rot, r, isFlat, cone) = blobs[q];
                if (cone)
                {
                    var at = c - Vector3.up * r.y * 0.4f;                         // an upright cone, base at its origin
                    f.Mass(at + Vector3.up * r.y * 0.38f, new Vector3(r.x * 0.72f, r.y * 0.48f, r.z * 0.72f));
                    if (!dead && !f.broad) f.Add("Crown_Conifer", Spire, at, Quaternion.Euler(0, q * 37f, 0), r, Tone.Leaf, 0.92f + 0.05f * (q % 3), 0.12f, 0.06f);
                    continue;
                }
                var m3 = Matrix4x4.Rotate(rot);
                var box = new Vector3(
                    Mathf.Sqrt(Sq(m3.m00 * r.x) + Sq(m3.m01 * r.y) + Sq(m3.m02 * r.z)),
                    Mathf.Sqrt(Sq(m3.m10 * r.x) + Sq(m3.m11 * r.y) + Sq(m3.m12 * r.z)),
                    Mathf.Sqrt(Sq(m3.m20 * r.x) + Sq(m3.m21 * r.y) + Sq(m3.m22 * r.z)));
                f.Mass(c, box);
                if (dead || f.broad) continue;
                string part = isFlat ? "Crown_Flat" : q == 0 ? "Crown_Round" : "Crown_Lobe";
                f.Add(part, Blob, c, rot, r, Tone.Leaf, 0.9f + 0.18f * ((q * 0.37f) % 1f), 0.1f, 0.1f);
            }
            // a strongly narrow crown ends in a spire, seated on its highest crown piece (over the trunk's top when that
            // is within the piece): never floating above the crown
            float spire = Mathf.InverseLerp(0.6f, 1f, narrow);
            if (spire > 0f && !dead && !f.broad && !tiers && blobs.Count > 0)
            {
                int hiQ = 0; float hiTop = float.MinValue;
                for (int q = 0; q < blobs.Count; q++)
                {
                    var bq = blobs[q];
                    float t = bq.cone ? bq.c.y - bq.r.y * 0.4f + bq.r.y : bq.c.y + bq.r.y * 0.8f;   // a cone's apex, a blob's crown
                    if (t > hiTop) { hiTop = t; hiQ = q; }
                }
                var hb = blobs[hiQ];
                float rt = Mathf.Max(hb.r.x, hb.r.z) * 0.45f * spire, ht = Mathf.Max(hb.r.x, hb.r.z) * 1.4f * spire;
                var at = new Vector3(hb.c.x, hiTop - ht * 0.55f, hb.c.z);
                if (chains.Count > 0)
                {
                    var tl = chains[0][chains[0].Count - 1];
                    if (new Vector2(tl.x - hb.c.x, tl.z - hb.c.z).magnitude < Mathf.Max(hb.r.x, hb.r.z) * 0.5f) { at.x = tl.x; at.z = tl.z; }
                }
                f.Add("Crown_Conifer", Spire, at, Quaternion.identity, new Vector3(rt, ht, rt), Tone.Leaf, 1.02f, 0.12f, 0.05f);
            }
            if (f.habit == Habit.Palm || f.habit == Habit.Agave)
            {   // its one canopy is where its own leaves are (fruit and flowers sit on it)
                f.canopy.Clear();
                if (f.habit == Habit.Palm) { f.Mass(f.crownAt - Vector3.up * top * 0.04f, new Vector3(top * 0.09f, top * 0.07f, top * 0.09f)); f.trunkTop = f.crownAt.y; }
                else f.Mass(Vector3.up * top * 0.35f, new Vector3(top * 0.3f, top * 0.25f, top * 0.3f));
            }
            f.Done();
            return f;
        }

        /// <summary>Thorn length on the thorniest wood (real size: Form units at the fruit's reference unit).</summary>
        public float LTreeThornLen = 0.26f;
        /// <summary>Luminous leaves: they start to glow below this leaf discolour gene and glow fully at LTreeGlowFull.</summary>
        public float LTreeGlowFrom = 0.22f, LTreeGlowFull = 0.05f;
        /// <summary>Glow (vertex alpha, times the material's _GlowBoost at night) of a fully luminous crown's leaves.</summary>
        public float LTreeGlow = 0.4f;
        /// <summary>Most aerial roots an L-tree is drawn with.</summary>
        public int LTreeRootsMax = 28;

        /// <summary>The features an L-tree's genome grows, drawn on the wood that is actually drawn, each growing in with the
        /// tree (Prim.emerge: _EvoGrow in EvoVertexLit) instead of the old gene mods:
        /// <para>thorns: the trunk and branch cells' spikiness (what the sim's thorns gene reads), prickles along every
        /// drawn chain, leaning toward its tip; they sprout from the bark once the tree is about a third grown, the lowest
        /// first.</para>
        /// <para>aerial roots: the genome's root block (TreeGrowth: where they hang, how long and thick). Each hangs from the
        /// drawn branch it belongs to; one long enough reaches the ground and props the tree (a stilt root, splayed out at
        /// its foot), the rest hang free like vines. They reach down as the tree grows, the tips last.</para>
        /// <para>leaves: the leaf block's blade size sets the crown's leaf-card size (Form.leafCard); seed fluff: the fruit
        /// cells' spikiness (what the sim's wind gene reads) puts a seed puff on each fruit (BuildFruit).</para></summary>
        void LTreeFeatures(Form f, Trees.TreeGenome g, Trees.TreeBody b, bool dead, float S, float thick, float top, Color bark,
                           List<List<Vector3>> chains, int[] own, bool[] kept, System.Func<int, float> R, bool lod = false)
        {
            float uk = Mathf.Clamp(f.unit / LTreeFruitRefUnit, 0.35f, 3f);
            // leaves: blade length x breadth, from a small narrow leaf (0.85x cards) to a big broad one (1.45x)
            float blade = (float)(g.leafLen * (0.4 + 0.6 * g.leafAspect));
            f.leafCard = Mathf.Lerp(0.85f, 1.45f, Mathf.Clamp01(blade));
            // weeping: the branch cells' tropism gene (below 0 the growth bends them down; TreeGenome.Willow)
            f.weep = Ramp(-0.05f, -0.5f, (float)g.traits[(int)Trees.Cell.B].tropism);
            f.fluff = Mathf.Clamp01((float)g.traits[(int)Trees.Cell.F].spikiness);
            // a low large-leaved plant is a rosette of its leaves (BroadLeaves): no wood, roots or thorns to show
            if (f.habit == Habit.Palm) { PalmTree(f, b, top, bark, lod); return; }
            if (f.habit == Habit.Agave) { AgaveLeaves(f, b, S, top, lod); return; }
            if (f.broad) { BroadLeaves(f, g, b, S, top, lod); return; }
            // luminous leaves: the leaf cells' discolour gene (inherited and mutated, but no cost or use in the sim). The
            // base plants sit at 0.43-0.98, so no founder glows; a lineage that drifts low enough lights up at night
            f.luminous = Ramp(LTreeGlowFrom, LTreeGlowFull, (float)g.traits[(int)Trees.Cell.L].discolour);

            // ---- thorns along the drawn wood
            {
                var v = new List<Vector3>(); var nr = new List<Vector3>(); var t = new List<int>(); var cs = new List<Color>(); var em = new List<Vector4>();
                var rng = new System.Random(b.count * 31 + 7);
                Color baseC = dead ? EvoPalette.BarkDead : Color.Lerp(bark, ThornCol, 0.35f);
                Color tipC = dead ? EvoPalette.BarkDead * 1.15f : Color.Lerp(ThornCol, EvoPalette.BarkPale, 0.45f);
                for (int i = 0; i < b.count; i++)
                {
                    if (!kept[i]) continue;
                    var ty = b.type[i];
                    if (ty != Trees.Cell.T && ty != Trees.Cell.B) continue;
                    float spike = (float)g.traits[(int)ty].spikiness;
                    if (spike < 0.12f) continue;
                    var s0 = new Vector3((float)b.start[i].x, (float)b.start[i].y, (float)b.start[i].z) * S;
                    var e0 = new Vector3((float)b.end[i].x, (float)b.end[i].y, (float)b.end[i].z) * S;
                    var ax = e0 - s0; float len = ax.magnitude;
                    if (len < 1e-4f) continue;
                    ax /= len;
                    float r = R(i);
                    float tl = LTreeThornLen * uk * (0.35f + 0.65f * spike) + r * 0.25f;
                    int n = Mathf.Min(24, Mathf.FloorToInt(len / (tl * Mathf.Lerp(2.6f, 0.9f, spike)) + (float)rng.NextDouble()));
                    var u0 = Vector3.Cross(ax, Mathf.Abs(ax.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    var w0 = Vector3.Cross(ax, u0);
                    for (int q = 0; q < n; q++)
                    {
                        float along = (q + 0.5f + 0.3f * ((float)rng.NextDouble() - 0.5f)) / n, a = (float)rng.NextDouble() * 6.2832f;
                        var d = u0 * Mathf.Cos(a) + w0 * Mathf.Sin(a);
                        var basePt = s0 + ax * (len * along) + d * r * 0.8f;
                        var dir = (d * 0.8f + ax * 0.6f).normalized;                       // leaning toward the branch's tip
                        float L = tl * (0.75f + 0.5f * (float)rng.NextDouble()), br = L * 0.28f;
                        var tip = basePt + dir * L;
                        var bu = Vector3.Cross(dir, ax).normalized; var bw = Vector3.Cross(dir, bu);
                        float start = 0.3f + 0.3f * Mathf.Clamp01(basePt.y / top) + 0.06f * (float)rng.NextDouble();
                        var pv = new Vector4(basePt.x, basePt.y, basePt.z, start);
                        int v0 = v.Count;
                        for (int k = 0; k < 4; k++)
                        {
                            float ang = k * 1.5708f;
                            var o = bu * Mathf.Cos(ang) + bw * Mathf.Sin(ang);
                            v.Add(basePt + o * br - dir * br * 0.6f); nr.Add((o * 0.8f + dir * 0.3f).normalized); cs.Add(baseC); em.Add(pv);
                        }
                        v.Add(tip); nr.Add(dir); cs.Add(tipC); em.Add(pv);
                        for (int k = 0; k < 4; k++) { t.Add(v0 + k); t.Add(v0 + 4); t.Add(v0 + (k + 1) % 4); }
                    }
                }
                if (v.Count > 0) f.Own(OwnPrim(v, nr, t, cs, em, top, null, null), Tone.Thorn, true);
            }

            // ---- aerial roots, from the drawn branches: to the ground (stilt roots) or hanging free
            if (b.roots.Count > 0)
            {
                var v = new List<Vector3>(); var nr = new List<Vector3>(); var t = new List<int>(); var cs = new List<Color>(); var em = new List<Vector4>(); var axl = new List<Vector3>();
                var vH = new List<Vector3>(); var nrH = new List<Vector3>(); var tH = new List<int>(); var csH = new List<Color>(); var emH = new List<Vector4>(); var axH = new List<Vector3>();
                Color rootC = dead ? EvoPalette.BarkDead : Color.Lerp(bark, EvoPalette.BarkPale, 0.3f);
                var trunkAt = chains.Count > 0 ? chains[0][0] : Vector3.zero; trunkAt.y = 0f;
                int drawn = 0;
                for (int k = 0; k < b.roots.Count && drawn < LTreeRootsMax; k++)
                {
                    var rt = b.roots[k];
                    int ch = rt.cell < own.Length ? own[rt.cell] : -1;
                    if (ch < 0) continue;
                    var at0 = new Vector3((float)rt.start.x, (float)rt.start.y, (float)rt.start.z) * S;
                    var a = NearestOn(chains[ch], at0);
                    if (a.y < 0.25f) continue;
                    bool ground = rt.ground;
                    float L = ground ? a.y + 0.06f : Mathf.Min((float)rt.length * S, a.y - 0.2f);
                    if (L < 0.15f) continue;
                    drawn++;
                    float rr = Mathf.Max(0.03f * uk, (float)rt.radius * S * thick * 2.5f) * (ground ? 1.2f : 1f);
                    rr = Mathf.Min(rr, R(rt.cell) * 0.55f + 0.02f);                       // never thicker than its branch
                    // a gentle sway down its length; a stilt root splays out from the trunk as it nears the ground
                    var outv = new Vector3(a.x - trunkAt.x, 0f, a.z - trunkAt.z);
                    outv = outv.sqrMagnitude > 1e-4f ? outv.normalized : new Vector3(Mathf.Cos(k), 0f, Mathf.Sin(k));
                    float ph = k * 2.39996f;
                    int segs = lod ? 3 : 7;                                                   // (far: roots in 3 segments, 4 sides)
                    var line = new List<Vector3>(segs + 1); var rad = new List<float>(segs + 1); var st = new List<float>(segs + 1);
                    for (int q = 0; q <= segs; q++)
                    {
                        float s01 = q / (float)segs;
                        var p = a - Vector3.up * (L * s01);
                        p += new Vector3(Mathf.Sin(ph + s01 * 3f), 0f, Mathf.Cos(ph * 1.3f + s01 * 2.5f)) * (0.04f * L * s01);
                        if (ground) p += outv * (0.22f * L * s01 * s01);
                        line.Add(p);
                        rad.Add(rr * (ground ? Mathf.Lerp(0.8f, 1.25f, s01 * s01) : Mathf.Lerp(1f, 0.45f, s01)));
                        st.Add(0.42f + 0.38f * s01);                                        // reaches down: the tip last
                    }
                    if (ground) AddTube(v, nr, t, cs, em, axl, line, rad, st, a, rootC, top, lod ? 4 : 5);
                    else AddTube(vH, nrH, tH, csH, emH, axH, line, rad, st, a, rootC, top, lod ? 4 : 5);
                }
                if (v.Count > 0) f.Own(OwnPrim(v, nr, t, cs, em, top, axl, EvoWorld.MeshBuilder.SurfaceBark), Tone.Bark);
                if (EvoFrameProf.on) { System.Threading.Interlocked.Add(ref statFormTris[2], t.Count / 3); System.Threading.Interlocked.Add(ref statFormTris[3], tH.Count / 3); }
                if (vH.Count > 0) f.Own(OwnPrim(vH, nrH, tH, csH, emH, top, axH, EvoWorld.MeshBuilder.SurfaceBark), Tone.Bark, true);
            }
        }

        /// <summary>Plants under this height (metres) whose leaf-length gene is over BroadMinLeaf are drawn leaf by leaf.</summary>
        const double BroadMaxHeight = 3.2, BroadMinLeaf = 0.65;

        /// <summary>A low large-leaved plant: a rosette of leaves on stalks from its base, as many as its leaf cells (within limits),
        /// as far out as the grown plant reaches, shaped by its leaf genes:
        /// narrow and lobed, a frond of leaflets (ferns); broad and lobed, cut into fingers (monsteras); else a smooth paddle.
        /// Real two-sided geometry that takes the plant's leaf colour (tint), arching out from the plant and unfurling as it
        /// grows.</summary>
        void BroadLeaves(Form f, Trees.TreeGenome g, Trees.TreeBody b, float S, float top, bool lod)
        {
            int cells = 0; float high = 0f, reach = 0f;
            for (int i = 0; i < b.count; i++)
            {
                if (b.type[i] == Trees.Cell.L) cells++;
                var e = new Vector3((float)b.end[i].x, (float)b.end[i].y, (float)b.end[i].z) * S;
                high = Mathf.Max(high, e.y); reach = Mathf.Max(reach, Mathf.Sqrt(e.x * e.x + e.z * e.z));
            }
            if (cells == 0) return;
            bool lobed = g.leafLobes >= 0.45, fern = lobed && g.leafAspect <= 0.35;
            int count = Mathf.Min(Mathf.Clamp(cells, 7, fern ? 16 : 10), lod ? 8 : 16);
            float spread = Mathf.Max(reach, high * 0.75f);
            float len = spread * (fern ? 1.25f : lobed ? 1.15f : 1.2f) * (0.75f + 0.25f * (float)g.leafLen);
            float wide = len * (fern ? 0.26f : lobed ? 0.22f + 0.3f * (float)g.leafAspect : 0.1f + 0.2f * (float)g.leafAspect);
            var m = new Blades();
            var rng = new System.Random(b.count * 17 + 3);
            float Rnd() => (float)rng.NextDouble();
            void Tri(Vector3 p0, Vector3 p1, Vector3 p2, float s0, float s1, float s2) => m.Tri(p0, p1, p2, s0, s1, s2);
            void Quad(Vector3 a, Vector3 c, Vector3 d, Vector3 e, float sa, float sc, float sd, float se) => m.Quad(a, c, d, e, sa, sc, sd, se);

            for (int q = 0; q < count; q++)
            {
                float ang = q * 2.39996f + (Rnd() - 0.5f) * 0.5f, age = (q * 0.618f) % 1f;    // age 0: old, low and spread; 1: young, upright
                var d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                var sd = new Vector3(-d.z, 0f, d.x);
                var from = d * (spread * 0.03f);
                // a fern's fronds arch from the crown itself; the others stand their blades out on long stalks
                var at = fern ? d * (spread * 0.08f) + Vector3.up * (high * (0.1f + 0.25f * age))
                              : d * (spread * (0.3f - 0.18f * age)) + Vector3.up * (high * (0.25f + 0.7f * age));
                float L = len * (0.8f + 0.35f * Rnd()) * (1f - 0.25f * age), W = wide * L / len;
                float rise = fern ? 0.7f + 0.8f * age : 0.25f + 0.45f * age, fall = fern ? 0.85f : 0.55f;
                m.grow = new Vector4(from.x, from.y, from.z, 0.1f + 0.35f * Rnd());           // unfurls from the base as the plant grows
                Vector3 Rib(float u) => at + d * (L * u * 0.9f) + Vector3.up * (L * (rise * u - fall * u * u));
                Vector3 Edge(float u, float side, float w) => Rib(u) + sd * (side * w) + Vector3.up * (w * 0.28f);
                // its stalk, from the plant's base, bowed out a little
                var st = sd * Mathf.Max(0.015f, spread * 0.022f);
                var bow = Vector3.Lerp(from, at, 0.5f) + Vector3.up * (at.y * 0.18f) - d * (spread * 0.03f);
                Quad(from - st, from + st, bow + st * 0.8f, bow - st * 0.8f, 0.55f, 0.55f, 0.65f, 0.65f);
                Quad(bow - st * 0.8f, bow + st * 0.8f, at + st * 0.55f, at - st * 0.55f, 0.65f, 0.65f, 0.75f, 0.75f);
                if (fern) { Frond(m, Rib, sd, st, W, lod ? 5 : 9, lod ? 0.6f : 0.55f, 0.18f); continue; }
                float Profile(float u) => lobed ? Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Min(1f, 0.16f + 0.84f * u), 0.8f)) * (1f - 0.15f * u)
                                                 : Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Min(1f, 0.04f + 0.96f * u), 0.9f));
                int segs = lod ? 3 : 6;
                float inner = lobed && !lod ? 0.64f : 1f;
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int k = 0; k < segs; k++)
                    {
                        float u0 = k / (float)segs, u1 = (k + 1f) / segs;
                        Quad(Rib(u0), Rib(u1), Edge(u1, side, W * Profile(u1) * inner), Edge(u0, side, W * Profile(u0) * inner), 1.18f, 1.18f, 0.92f, 0.92f);
                    }
                    if (inner >= 1f) continue;
                    const int slits = 3;
                    for (int k = 0; k < slits; k++)
                    {
                        float step = 0.94f / slits, u0 = k * step, u1 = u0 + step, gap = step * 0.12f, lean = step * 0.45f;
                        float o0 = Mathf.Min(u0 + gap + lean, 0.99f), o1 = Mathf.Min(u1 - gap + lean, 1f), mid = (o0 + o1) * 0.5f;
                        Vector3 i0 = Edge(u0, side, W * Profile(u0) * inner), i1 = Edge(u1, side, W * Profile(u1) * inner);
                        Vector3 c0 = Edge(o0, side, W * Profile(o0) * 0.92f), c1 = Edge(o1, side, W * Profile(o1) * 0.92f);
                        Quad(i0, i1, c1, c0, 0.92f, 0.92f, 1f, 1f);
                        Tri(c0, c1, Edge(mid, side, W * Profile(mid) * 1.08f), 1f, 1f, 1.05f);
                    }
                }
            }
            f.Own(m.Tinted(top), Tone.Leaf);
        }

        /// <summary>Leaves built triangle by triangle, two-sided: each vertex has a shade (of the plant's leaf colour, or of
        /// its own colour) and grows out of the point in grow.</summary>
        sealed class Blades
        {
            readonly List<Vector3> v = new List<Vector3>(), nr = new List<Vector3>(); readonly List<int> t = new List<int>();
            readonly List<float> shade = new List<float>(); readonly List<Vector4> em = new List<Vector4>(); readonly List<Color> cs = new List<Color>();
            public Vector4 grow; public Color colour = Color.white; public float k = 1f, under = 0.72f;

            public void Tri(Vector3 p0, Vector3 p1, Vector3 p2, float s0, float s1, float s2)
            {
                var n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (n.y < 0f) { n = -n; (p1, p2) = (p2, p1); (s1, s2) = (s2, s1); }
                for (int side = 0; side < 2; side++)                        // the upper face, then the darker underside
                {
                    int i0 = v.Count; float k = (side == 0 ? 1f : under) * this.k;
                    v.Add(p0); v.Add(side == 0 ? p1 : p2); v.Add(side == 0 ? p2 : p1);
                    shade.Add(s0 * k); shade.Add((side == 0 ? s1 : s2) * k); shade.Add((side == 0 ? s2 : s1) * k);
                    for (int q = 0; q < 3; q++) { nr.Add(side == 0 ? n : -n); em.Add(grow); cs.Add(colour); }
                    t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2);
                }
            }
            public void Quad(Vector3 a, Vector3 c, Vector3 d, Vector3 e, float sa, float sc, float sd, float se) { Tri(a, c, d, sa, sc, sd); Tri(a, d, e, sa, sd, se); }
            /// <summary>Colour the vertices added since from by where they are (a leaf's gradient and tip).</summary>
            public void Paint(int from, System.Func<Vector3, Color> at) { for (int i = from; i < v.Count; i++) cs[i] = at(v[i]); }
            public int Count => v.Count;

            /// <summary>Tinted with the plant's leaf colour.</summary>
            public Prim Tinted(float top)
            {
                var p = OwnPrim(v, nr, t, cs, em, top, null, null);
                for (int i = 0; i < p.tint.Length; i++) p.tint[i] = shade[i];
                return p;
            }

            /// <summary>In its own colours, shaded.</summary>
            public Prim Coloured(float top)
            {
                for (int i = 0; i < cs.Count; i++) cs[i] = cs[i] * shade[i];
                return OwnPrim(v, nr, t, cs, em, top, null, null);
            }
            public bool Empty => v.Count == 0;
        }

        /// <summary>A feather-shaped leaf along rib (0 its base .. 1 its tip): a midrib and pairs of leaflets (ferns, palms).</summary>
        static void Frond(Blades m, System.Func<float, Vector3> rib, Vector3 sd, Vector3 st, float W, int pairs, float fill, float droop, bool broad = false)
        {
            m.Quad(rib(0f) - st * 0.5f, rib(0f) + st * 0.5f, rib(0.5f) + st * 0.35f, rib(0.5f) - st * 0.35f, 0.75f, 0.75f, 0.85f, 0.85f);
            m.Quad(rib(0.5f) - st * 0.35f, rib(0.5f) + st * 0.35f, rib(1f), rib(1f), 0.85f, 0.85f, 1f, 1f);
            for (int k = 0; k < pairs; k++)
            {
                float u = 0.08f + 0.86f * k / (pairs - 1f), half = 0.9f / pairs * fill;
                float w = W * Mathf.Sin(Mathf.PI * (0.14f + 0.8f * u));
                for (int side = -1; side <= 1; side += 2)
                {
                    var tip = rib(Mathf.Min(1.08f, u + 0.09f)) + sd * (side * w) + Vector3.down * (w * droop);
                    if (!broad) m.Tri(rib(u - half), tip, rib(u + half), 0.85f, 1.12f, 0.95f);
                    else
                    {   // a full leaflet: a shoulder out toward its front before the point, lapping over the next
                        var mid = Vector3.Lerp(rib(u + half), tip, 0.62f) + (rib(u + half) - rib(u)) * 0.45f;
                        m.Quad(rib(u - half), Vector3.Lerp(rib(u - half), tip, 0.6f), tip, mid, 0.85f, 1f, 1.14f, 1.05f);
                        m.Tri(rib(u - half), mid, rib(u + half), 0.85f, 1.05f, 0.92f);
                    }
                }
            }
            m.Tri(rib(0.94f) - sd * (W * 0.09f), rib(1.12f), rib(0.94f) + sd * (W * 0.09f), 1f, 1.15f, 1f);
        }

        /// <summary>A palm: one leaning, ringed trunk as high as the plant it grew as, a tuft of long fronds on top.</summary>
        void PalmTree(Form f, Trees.TreeBody b, float top, Color bark, bool lod)
        {
            var rng = new System.Random(b.count * 29 + 5);
            float Rnd() => (float)rng.NextDouble();
            float yaw = Rnd() * 6.2832f, lean = top * (0.08f + 0.14f * Rnd()), high = top * 0.84f, r0 = Mathf.Max(0.14f, top * 0.05f);
            var bend = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            int segs = lod ? 4 : 12;
            var line = new List<Vector3>(); var rad = new List<float>();
            for (int q = 0; q <= segs; q++)
            {
                float u = q / (float)segs;
                line.Add(Vector3.up * (high * u) + bend * (lean * u * u));
                rad.Add(r0 * Mathf.Lerp(1.3f, 0.55f, u) * (q % 2 == 1 ? 1.28f : 0.95f));     // (the old fronds' rings)
            }
            var tube = WoodTube(line, rad, Color.Lerp(Color.Lerp(EvoPalette.Get(20), EvoPalette.Get(4), 0.55f), EvoPalette.Get(5), 0.25f) * 0.92f, false, top, lod ? 5 : 7);
            if (tube.mat != null) for (int k = 0; k < tube.mat.Length; k++) tube.mat[k] = EvoWorld.MeshBuilder.SurfacePalm;   // (ringed bark)
            f.Add(null, tube, Vector3.zero, Quaternion.identity, Vector3.one, Tone.Bark, 1f, 0.05f);
            f.trunkR = r0;
            var crown = f.crownAt = line[segs];
            var m = new Blades();
            int count = lod ? 7 : 9;
            for (int q = 0; q < count; q++)
            {   // the lower ring hangs, darker; the upper one stands up in the light
                bool upper = q % 2 == 1;
                float a = q * 6.2832f / count + yaw + (Rnd() - 0.5f) * 0.4f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); var sd = new Vector3(-d.z, 0f, d.x);
                float L = top * (upper ? 0.5f : 0.56f) * (0.93f + 0.14f * Rnd()), rise = upper ? 1.05f : 0.65f, fall = upper ? 0.85f : 0.82f;
                m.grow = new Vector4(crown.x, crown.y, crown.z, 0.15f + 0.35f * Rnd());
                m.k = upper ? 1.12f : 0.9f; m.under = 0.92f;
                Vector3 Rib(float u) => crown + d * (L * u * 0.88f) + Vector3.up * (L * (rise * u - fall * u * u));
                Frond(m, Rib, sd, sd * (top * 0.016f), L * 0.2f, lod ? 4 : 6, 1.15f, 0.22f, true);
            }
            for (int q = 0; q < 3; q++)
            {   // the young fronds standing in the middle close the top
                float a = q * 2.0944f + yaw + 0.5f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); var sd = new Vector3(-d.z, 0f, d.x);
                float L = top * 0.36f;
                m.k = 1.18f;
                Vector3 Rib(float u) => crown + d * (L * u * 0.5f) + Vector3.up * (L * (1.55f * u - 0.6f * u * u));
                Frond(m, Rib, sd, sd * (top * 0.012f), L * 0.22f, lod ? 3 : 4, 1.15f, 0.15f, true);
            }
            f.Own(m.Tinted(top), Tone.Leaf);
        }

        /// <summary>An agave: a rosette of thick pointed blue-green blades with dark tips, some with a flower spike.</summary>
        void AgaveLeaves(Form f, Trees.TreeBody b, float S, float top, bool lod)
        {
            float reach = 0f;
            for (int i = 0; i < b.count; i++) reach = Mathf.Max(reach, Mathf.Sqrt((float)(b.end[i].x * b.end[i].x + b.end[i].z * b.end[i].z)) * S);
            float len = Mathf.Max(reach, top * 0.6f) * 1.1f;
            var rng = new System.Random(b.count * 23 + 11);
            float Rnd() => (float)rng.NextDouble();
            var m = new Blades();
            var deep = Color.Lerp(EvoPalette.Get(29), EvoPalette.Get(40), 0.5f);
            var pale = Rnd() < 0.3f ? EvoPalette.Get(37) : Color.Lerp(EvoPalette.Get(31), EvoPalette.Get(41), 0.5f);
            var tipC = EvoPalette.Get(20);
            int count = lod ? 9 : 16;
            m.under = 0.9f;
            for (int q = 0; q < count; q++)
            {
                float a = q * 2.39996f, age = q / (count - 1f);                    // the first low and spread, the last upright
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); var sd = new Vector3(-d.z, 0f, d.x);
                float L = len * (0.86f - 0.12f * age) * (0.9f + 0.2f * Rnd()), W = L * Mathf.Lerp(0.22f, 0.16f, age), up = Mathf.Lerp(0.22f, 1.3f, age);
                var axis = d * Mathf.Cos(up) + Vector3.up * Mathf.Sin(up);
                var from = d * (len * 0.04f) + Vector3.up * (len * 0.04f);
                m.grow = new Vector4(0f, 0f, 0f, 0.1f + 0.4f * Rnd());
                // along the leaf: narrow at the foot, widest a third up, curving upward to the point
                Vector3 Mid(float u) => from + axis * (L * u) + Vector3.up * (L * 0.22f * u * u);
                float Half(float u) => u < 0.35f ? Mathf.Lerp(0.55f, 1f, u / 0.35f) * W : W * Mathf.Sqrt(Mathf.Max(0f, (1f - u) / 0.65f));
                Vector3 Edge(float u, float side) => Mid(u) + sd * (side * Half(u)) + Vector3.up * (Half(u) * 0.35f);
                int v0 = m.Count;
                float[] us = { 0f, 0.35f, 0.66f, 0.9f, 1f };
                for (int k = 0; k + 1 < us.Length; k++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float u0 = us[k], u1 = us[k + 1], s0 = side < 0 ? 1f : 1.1f;
                        if (k + 2 < us.Length) m.Quad(Mid(u0), Mid(u1), Edge(u1, side), Edge(u0, side), s0, s0, s0, s0);
                        else m.Tri(Mid(u0), Mid(u1), Edge(u0, side), s0, s0, s0);      // (the point)
                    }
                var point = Mid(1f);                                              // (only the point itself is rust: it fades in)
                m.Paint(v0, x => (x - point).sqrMagnitude < L * L * 0.002f ? tipC : Color.Lerp(deep, pale, Mathf.Clamp01((x - from).magnitude / L)));
            }
            if (Rnd() < 0.18f)
            {   // the flower spike
                float h = len * (2f + Rnd());
                m.grow = new Vector4(0f, 0f, 0f, 0.55f);
                var side = new Vector3(len * 0.035f, 0f, 0f);
                m.colour = EvoPalette.Get(26);
                m.Quad(-side, side, Vector3.up * h + side * 0.5f, Vector3.up * h - side * 0.5f, 0.8f, 0.8f, 1f, 1f);
                m.colour = EvoPalette.Get(18);
                for (int k = 0; k < 6; k++)
                {
                    float a = k * 2.39996f; var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var at = Vector3.up * (h * (0.72f + 0.055f * k));
                    var c = at + d * (len * (0.3f - 0.03f * k)) + Vector3.up * (len * 0.14f);
                    var w = new Vector3(-d.z, 0f, d.x) * (len * 0.015f);
                    m.Tri(at - w, c, at + w, 0.8f, 1f, 0.8f);                      // its arm, and a tuft of flowers at the end
                    for (int j = 0; j < 3; j++)
                    {
                        var o = new Vector3(Mathf.Cos(j * 2.094f), 0f, Mathf.Sin(j * 2.094f)) * (len * 0.06f);
                        m.Tri(c - o * 0.4f, c + o + Vector3.up * (len * 0.07f), c + o * 0.4f + Vector3.up * (len * 0.1f), 0.9f, 1.1f, 1.05f);
                    }
                }
            }
            f.Own(m.Coloured(top), Tone.Leaf);
        }

        /// <summary>A soft prim that carries its own colours (never the builder's), growth data, and optionally a surface
        /// kind with its grain.</summary>
        static Prim OwnPrim(List<Vector3> v, List<Vector3> n, List<int> t, List<Color> c, List<Vector4> em, float top, List<Vector3> ax, byte? kind)
        {
            int nv = v.Count;
            var tint = new float[nv]; var glow = new float[nv];
            for (int i = 0; i < nv; i++) tint[i] = -1f;
            var cols = c.ToArray(); for (int i = 0; i < nv; i++) cols[i].a = 0f;
            byte[] mat = null;
            if (kind.HasValue) { mat = new byte[nv]; for (int i = 0; i < nv; i++) mat[i] = kind.Value; }
            return new Prim { v = v.ToArray(), n = n.ToArray(), t = t.ToArray(), c = cols, tint = tint, glow = glow, y0 = 0f, y1 = top, smooth = true,
                              mat = mat, ax = ax?.ToArray(), emerge = em.ToArray() };
        }

        /// <summary>Append a thin tube along a polyline (5 sides, a pointed tip), every vertex growing out of pivot from its
        /// ring's start share of the plant's growth.</summary>
        static void AddTube(List<Vector3> v, List<Vector3> nr, List<int> t, List<Color> cs, List<Vector4> em, List<Vector3> axl,
                            List<Vector3> pts, List<float> rad, List<float> start, Vector3 pivot, Color col, float top, int sides = 5)
        {
            int n = pts.Count, b0 = v.Count;
            Vector3 tan0 = (pts[1] - pts[0]).normalized;
            Vector3 u = Vector3.Cross(tan0, Mathf.Abs(tan0.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            for (int i = 0; i < n; i++)
            {
                Vector3 tan = (pts[Mathf.Min(n - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]).normalized;
                u = (u - tan * Vector3.Dot(u, tan)).normalized;
                Vector3 w = Vector3.Cross(u, tan);
                var pv = new Vector4(pivot.x, pivot.y, pivot.z, start[i]);
                for (int k = 0; k < sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides;
                    var d = u * Mathf.Cos(a) + w * Mathf.Sin(a);
                    var p = pts[i] + d * rad[i];
                    float shade = (0.78f + 0.3f * Mathf.Clamp01(p.y / top)) * (k % 2 == 0 ? 1.04f : 0.95f);
                    v.Add(p); nr.Add(d); axl.Add(tan); cs.Add(col * shade); em.Add(pv);
                }
            }
            for (int i = 0; i < n - 1; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a0 = b0 + i * sides + k, a1 = b0 + i * sides + (k + 1) % sides, c0 = a0 + sides, c1 = a1 + sides;
                    t.Add(a0); t.Add(c0); t.Add(a1);
                    t.Add(a1); t.Add(c0); t.Add(c1);
                }
            Vector3 tipTan = (pts[n - 1] - pts[n - 2]).normalized;
            int tip = v.Count; v.Add(pts[n - 1] + tipTan * rad[n - 1] * 1.2f); nr.Add(tipTan); axl.Add(tipTan); cs.Add(col * 0.85f);
            em.Add(new Vector4(pivot.x, pivot.y, pivot.z, start[n - 1]));
            int last = b0 + (n - 1) * sides;
            for (int k = 0; k < sides; k++) { t.Add(last + k); t.Add(tip); t.Add(last + (k + 1) % sides); }
        }

        /// <summary>The point of a polyline nearest p.</summary>
        static Vector3 NearestOn(List<Vector3> line, Vector3 p)
        {
            Vector3 best = line[0]; float bd = float.MaxValue;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Vector3 a = line[i], d = line[i + 1] - a;
                float t = d.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude) : 0f;
                var q = a + d * t; float dd = (q - p).sqrMagnitude;
                if (dd < bd) { bd = dd; best = q; }
            }
            return best;
        }

        static float Sq(float x) => x * x;

        /// <summary>Eigenvalues (ascending) and unit eigenvectors of a symmetric 3x3 (Jacobi), as a right-handed frame.</summary>
        static void Eigen3(float[,] a0, out float[] val, out Vector3[] vec)
        {
            var a = (float[,])a0.Clone();
            var v = new float[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 24; sweep++)
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (Mathf.Abs(a[p, q]) < 1e-9f) continue;
                        float th = 0.5f * Mathf.Atan2(2 * a[p, q], a[q, q] - a[p, p]), c = Mathf.Cos(th), sn = Mathf.Sin(th);
                        for (int k = 0; k < 3; k++) { float akp = a[k, p], akq = a[k, q]; a[k, p] = c * akp - sn * akq; a[k, q] = sn * akp + c * akq; }
                        for (int k = 0; k < 3; k++) { float apk = a[p, k], aqk = a[q, k]; a[p, k] = c * apk - sn * aqk; a[q, k] = sn * apk + c * aqk; }
                        for (int k = 0; k < 3; k++) { float vkp = v[k, p], vkq = v[k, q]; v[k, p] = c * vkp - sn * vkq; v[k, q] = sn * vkp + c * vkq; }
                    }
            var idx = new[] { 0, 1, 2 };
            System.Array.Sort(idx, (x, y) => a[x, x].CompareTo(a[y, y]));
            val = new float[3]; vec = new Vector3[3];
            for (int i = 0; i < 3; i++) { int j = idx[i]; val[i] = a[j, j]; vec[i] = new Vector3(v[0, j], v[1, j], v[2, j]).normalized; }
        }

        /// <summary>A smooth tapered tube along a polyline (Form space): the centreline softened once, rings carried along
        /// it (parallel transport, so it doesn't twist), a rounded cap at the tip. It carries its own colours (as an
        /// authored part does): bark shaded from a dark root collar up to the sunlit top (over the tree's height, top),
        /// fluted ridges round it, and on a trunk (moss) a mossy side low down.</summary>
        static Prim WoodTube(List<Vector3> pts0, List<float> rad, Color bark, bool moss, float top, int sides = 7, bool rooted = false)
        {
            // (moss marks an upright living trunk) its foot spreads: one more ring where the flare ends
            float flare = moss && pts0.Count > 1 ? Mathf.Max(0.07f * top, rad[0] * 2f) : 0f;
            if (flare > 0f && pts0[1].y - pts0[0].y > flare * 1.2f)
            {
                float u0 = flare / (pts0[1].y - pts0[0].y);
                pts0 = new List<Vector3>(pts0); rad = new List<float>(rad);
                pts0.Insert(1, Vector3.Lerp(pts0[0], pts0[1], u0)); rad.Insert(1, Mathf.Lerp(rad[0], rad[1], u0));
            }
            int n = pts0.Count;
            var pts = new Vector3[n];
            for (int i = 0; i < n; i++)
                pts[i] = i == 0 || i == n - 1 ? pts0[i] : pts0[i] * 0.5f + (pts0[i - 1] + pts0[i + 1]) * 0.25f;
            var v = new List<Vector3>(); var nr = new List<Vector3>(); var t = new List<int>(); var cs = new List<Color>(); var axl = new List<Vector3>();
            Vector3 tan0 = (pts[1] - pts[0]).normalized;
            Vector3 u = Vector3.Cross(tan0, Mathf.Abs(tan0.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            for (int i = 0; i < n; i++)
            {
                Vector3 tan = (pts[Mathf.Min(n - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]).normalized;
                u = (u - tan * Vector3.Dot(u, tan)).normalized;
                Vector3 w = Vector3.Cross(u, tan);
                for (int k = 0; k < sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides + (moss ? i * 0.06f : 0f);       // (the flutes spiral)
                    var d = u * Mathf.Cos(a) + w * Mathf.Sin(a);
                    float rr = rad[i] * (moss ? (k % 2 == 0 ? 1.1f : 0.9f) : 1f);
                    if (flare > 0f) { float low = Mathf.Clamp01(1f - (pts[i].y - pts[0].y) / flare); rr *= 1f + (k % 2 == 0 ? 0.65f : 0.25f) * low * low; }
                    var p = pts[i] + d * rr;
                    v.Add(p); nr.Add(d); axl.Add(tan);
                    float h01 = Mathf.Clamp01(p.y / top);
                    float shade = (0.75f + 0.35f * h01) * (0.9f + 0.2f * Mathf.Repeat(k * 0.618f, 1f));   // root collar to top; sides
                    if (p.y < 0.04f * top) shade *= 0.85f;
                    var col = bark * shade;
                    col.a = 0f; cs.Add(col);
                }
            }
            for (int i = 0; i < n - 1; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a0 = i * sides + k, a1 = i * sides + (k + 1) % sides, b0 = a0 + sides, b1 = a1 + sides;
                    t.Add(a0); t.Add(b0); t.Add(a1);
                    t.Add(a1); t.Add(b0); t.Add(b1);
                }
            if (rooted)
            {   // its foot goes on down into the ground, spreading as it was: on a slope the low side still meets it
                int b0 = v.Count; var mid = pts[0]; float foot = 0f, low = mid.y; for (int k = 0; k < sides; k++) { foot = Mathf.Max(foot, (v[k] - mid).magnitude); low = Mathf.Min(low, v[k].y); } low -= foot * 1.1f + 0.01f * top;
                for (int k = 0; k < sides; k++) { var q = mid + (v[k] - mid) * 1.12f; q.y = low; v.Add(q); nr.Add(nr[k]); axl.Add(axl[k]); cs.Add(cs[k]); }
                for (int k = 0; k < sides; k++) { int a0 = b0 + k, a1 = b0 + (k + 1) % sides, c0 = k, c1 = (k + 1) % sides; t.Add(a0); t.Add(c0); t.Add(a1); t.Add(a1); t.Add(c0); t.Add(c1); }
            }
            // tip: a short dome
            Vector3 tipTan = (pts[n - 1] - pts[n - 2]).normalized;
            int tip = v.Count; v.Add(pts[n - 1] + tipTan * rad[n - 1] * 1.4f); nr.Add(tipTan); axl.Add(tipTan);
            var tc = bark * (0.72f + 0.36f * Mathf.Clamp01(v[tip].y / top)); tc.a = 0f; cs.Add(tc);
            int last = (n - 1) * sides;
            for (int k = 0; k < sides; k++) { t.Add(last + k); t.Add(tip); t.Add(last + (k + 1) % sides); }
            int nv = v.Count;
            var tint = new float[nv]; var glow = new float[nv];
            for (int i = 0; i < nv; i++) tint[i] = -1f;                    // own colours (never the builder's)
            var kinds = new byte[nv]; for (int i = 0; i < nv; i++) kinds[i] = EvoWorld.MeshBuilder.SurfaceBark;
            return new Prim { v = v.ToArray(), n = nr.ToArray(), t = t.ToArray(), c = cs.ToArray(), tint = tint, glow = glow, y0 = 0f, y1 = top, smooth = true,
                              mat = kinds, ax = axl.ToArray() };
        }

        /// <summary>k-means on points (deterministic: farthest-point start from the highest point). of: each point's cluster.</summary>
        static Vector3[] Cluster(List<Vector3> pts, int k, out int[] of)
        {
            int n = pts.Count;
            of = new int[n];
            k = Mathf.Clamp(k, 1, n);
            var c = new Vector3[k];
            int top = 0;
            for (int i = 1; i < n; i++) if (pts[i].y > pts[top].y) top = i;
            c[0] = pts[top];
            var dmin = new float[n];
            for (int i = 0; i < n; i++) dmin[i] = (pts[i] - c[0]).sqrMagnitude;
            for (int j = 1; j < k; j++)
            {
                int far = 0;
                for (int i = 1; i < n; i++) if (dmin[i] > dmin[far]) far = i;
                c[j] = pts[far];
                for (int i = 0; i < n; i++) dmin[i] = Mathf.Min(dmin[i], (pts[i] - c[j]).sqrMagnitude);
            }
            var sum = new Vector3[k]; var cnt = new int[k];
            for (int it = 0; it < 8; it++)
            {
                for (int i = 0; i < n; i++)
                {
                    int best = 0; float bd = float.MaxValue;
                    for (int j = 0; j < k; j++) { float d = (pts[i] - c[j]).sqrMagnitude; if (d < bd) { bd = d; best = j; } }
                    of[i] = best;
                }
                System.Array.Clear(sum, 0, k); System.Array.Clear(cnt, 0, k);
                for (int i = 0; i < n; i++) { sum[of[i]] += pts[i]; cnt[of[i]]++; }
                for (int j = 0; j < k; j++) if (cnt[j] > 0) c[j] = sum[j] / cnt[j];
            }
            return c;
        }

        readonly Dictionary<int, (int ground, Vector3 p, float r, float by)> sunk = new Dictionary<int, (int, Vector3, float, float)>();
        /// <summary>How far down a tree stands on steep ground, so the low side of its foot (WoodTube's, about twice its trunk's
        /// radius r, and going down as far again) is in the ground too. Kept till it's grown or the ground has changed.</summary>
        float Sunk(int b, Vector3 pp, float g, float r)
        {
            if (r < 0.02f || !world.Planet) return 0f;
            if (sunk.TryGetValue(b, out var s) && s.ground == world.groundVersion && Mathf.Abs(s.r - r) < 0.03f * r && (s.p - pp).sqrMagnitude < 1e-4f) return s.by;
            EvoPlanet.Frame(pp, out var e, out var n, out _); float low = g, wide = 2.3f * r;
            for (int i = 0; i < 8; i++) { float a = i * 0.7854f; low = Mathf.Min(low, world.HeightP(pp + (e * Mathf.Cos(a) + n * Mathf.Sin(a)) * wide)); }
            float by = Mathf.Max(0f, g - low - 1.9f * r); sunk[b] = (world.groundVersion, pp, r, by); return by;
        }
        /// <summary>Set by a check: every tree drawn, to see how it meets the ground.</summary>
        public static List<(Mesh mesh, Matrix4x4 m)> footing;
        bool DrawLTree(int b, in ReplayData.PlantLife life, Style st, Vector3 pp, Vector3 camPos, bool isDead, float vig, float full, float grown, float rot, float g, bool far, float tick = 0f)
        {
            long key = ((long)b << 32) | (uint)life.tick;
            var slots = ltrees;
            slots.TryGetValue(key, out var slot);
            if (slot != null)
            {
                if (slot.own != null && slot.own.gone) slot.own = null;
                if (slot.far != null && slot.far.gone) slot.far = null;
            }
            bool share = LTreeShare > 0f && far;
            var t = slot == null ? null : share ? slot.own ?? slot.far : slot.own;   // its own tree whenever it has one
            if (t == null)
            {
                if (!inView) { Prov(3); return true; }            // (a tree on its way: work it out again next frame)
                var lk = LookOf(life, st);
                var crown = CrownMix(lk, pp);
                var land = LandAt(pp, out float variety);
                string gk = null; float[] gv = null;
                if (LTreeShare > 0f)
                {
                    var cq = new Vector2(Mathf.Round(crown.x * 5f) / 5f, Mathf.Round(crown.y * 5f) / 5f);
                    gk = GroupKey(life.tree, st, lk, cq) + (int)land + (variety < 0.6f ? 'a' : variety < 0.7f ? 'b' : variety < 0.8f ? 'c' : 'd'); gv = ShapeGenes(life.tree);
                    if (share && ltreeGroups.TryGetValue(gk, out var grp)) t = Nearest(grp, gv);
                    if (share) crown = cq;                        // a tree built for afar is one of its group's
                }
                if (t != null) { statShared++; (slot ??= slots[key] = new LSlot()).far = t; Prov(11); }
                else
                {
                    // near trees first: far ones only take half the budget
                    Prov(10);
                    bool async = AsyncBuilds && b >= 0;
                    // built here: near trees first, far ones only take half the budget. On the workers only their number is held back
                    if (!async && lBuilds >= (far ? LBuildsPerFrame / 2 : LBuildsPerFrame)) { Prov(8); return true; }
                    if (async && System.Threading.Volatile.Read(ref buildsInFlight) >= MaxInFlight) { Prov(9); return true; }   // (the workers are busy: next frame)
                    if (!async) lBuilds++;
                    statGrow++;
                    if (28f * Mathf.Max(0.05f, grown) / Mathf.Max(0.1f, (pp - camPos).magnitude) * pxPerUnit < 4f) statTinyGrow++;
                    t = new LTree { g = life.tree, lk = lk, st = st, crown = crown, genes = gv, group = gk, land = land, variety = variety };
                    if (async)
                    {
                        var g0 = life.tree;
                        System.Threading.Interlocked.Increment(ref buildsInFlight);
                        t.prep = System.Threading.Tasks.Task.Run(() => { try { return Prep(g0); } finally { System.Threading.Interlocked.Decrement(ref buildsInFlight); } });
                    }
                    else { long bt0 = BT; Adopt(t, Prep(life.tree)); statTGrow += BT - bt0; }
                    lbuilt.Add(t);
                    if (!async) lBuilds--;                        // its first mesh comes with it, in the same build
                    (slot ??= slots[key] = new LSlot()).own = t;
                }
            }
            slot.used = frameNo;
            if (cur != null) cur.slot = slot;
            return DrawLTreeAs(t, b, life, st, pp, camPos, isDead, vig, full, grown, rot, g, far, tick);
        }

        bool DrawLTreeAs(LTree t, int b, in ReplayData.PlantLife life, Style st, Vector3 pp, Vector3 camPos, bool isDead, float vig, float full, float grown, float rot, float g, bool far, float tick)
        {
            t.used = frameNo;
            if (cur != null) cur.tree = t;
            if (!t.Ready)
            {   // still growing on a worker: nothing yet
                Prov(4);
                if (t.prep == null || !t.prep.IsCompleted) return true;
                var tg = t.g; Adopt(t, Result(t.prep, () => Prep(tg)));
            }
            // growth, smooth over time: from the last recorded size (or a sprout at its birth) on at the sim's own rate
            // (SimRun.GrowTicks: 600 + 250 x its grown height), unless the record shows it held back under a canopy
            if (!isDead && data.SizeSample(b, tick, out float s0, out float sT, out bool held))
            {
                if (sT < 0f || life.tick > sT) { s0 = 0.15f; sT = Mathf.Max(0f, life.tick); held = false; }
                float rate = 1f / (600f + 250f * t.heightU);
                grown = held ? s0 : Mathf.Min(1f, s0 + Mathf.Max(0f, tick - sT) * rate);
            }
            int state = isDead ? 2 : vig < 0.4f ? 1 : 0, v = Mathf.Abs(b) % Variants;
            int bi = state * 2 + (far ? 1 : 0);
            var job = t.bodyJobs[bi];
            if (t.bodies[bi] == null && job != null && job.IsCompleted && lBuilds < LBuildsPerFrame * 2)
            {   // a body built on a worker: its mesh is made here (a budget for this part only: ~0.3 ms each)
                t.bodyJobs[bi] = null; lBuilds++;
                long bm = BT;
                var (jf, ja) = Result(job, () => BodyData(t, v, state, far, null));
                FormSlot(t, state, far) ??= jf;
                t.bodies[bi] = ja.Empty ? null : ja.ToMesh("L-tree");
                statTMesh += BT - bm;
            }
            else if (t.bodies[bi] == null && job == null && inView && AsyncBuilds && b >= 0)
            {
                if (System.Threading.Volatile.Read(ref buildsInFlight) < MaxInFlight)
                {
                    statBody++;
                    var given = FormSlot(t, state, far); int vv = v; bool ff = far; int ss = state;
                    System.Threading.Interlocked.Increment(ref buildsInFlight);
                    t.bodyJobs[bi] = System.Threading.Tasks.Task.Run(() => { try { return BodyData(t, vv, ss, ff, given); } finally { System.Threading.Interlocked.Decrement(ref buildsInFlight); } });
                }
            }
            else if (t.bodies[bi] == null && job == null && lBuilds < LBuildsPerFrame && inView)
            {
                lBuilds++; statBody++;
                if (t.heightU * Mathf.Max(0.05f, grown) / Mathf.Max(0.1f, (pp - camPos).magnitude) * pxPerUnit < 4f) statTinyBody++;
                Form form;
                long bt0 = BT;
                form = FormSlot(t, state, far) ??= LTreeForm(t.g, t.body, state == 2, t.unit, t.crown.x, t.crown.y, LTreeLod && far, t.land, t.variety);
                long bt1 = BT; statTForm += bt1 - bt0;
                var mb = BuildBody(t.st, v, state, t.lk, far, form);
                long bt2 = BT; statTBuild += bt2 - bt1;
                t.bodies[bi] = mb.v.Count == 0 ? null : mb.ToMesh("L-tree");
                statTMesh += BT - bt2;
            }
            if (t.bodies[bi] == null) Prov(5);
            var mesh = t.bodies[bi] ?? t.bodies[state * 2 + (far ? 0 : 1)];       // the other detail meanwhile
            if (mesh == null) return true;                                          // not built yet: nothing (no stand-in)
            var up = pp.normalized;
            var lean = isDead ? Quaternion.Euler(10f + (b % 7) * 2.5f, 0, 0) : Quaternion.identity;
            float sc = Mathf.Max(0.05f, grown) / t.unit;
            if (t.trunkR <= 0f) t.trunkR = (t.live ?? t.liveFar ?? t.dead ?? t.deadFar)?.trunkR ?? 0f;
            g -= Sunk(b, pp, g, t.trunkR * sc);
            var root = up * (world.BaseR + g);
            var m = Matrix4x4.TRS(root, EvoPlanet.FrameRotation(pp) * Quaternion.Euler(0, rot, 0) * lean, Vector3.one * sc);
            footing?.Add((mesh, m));
            AddGrow(mesh, m, far, b < 0 ? previewGrow : grown);
            if (EvoFrameProf.on && inView)
            {   // (profiling) L-trees in view by distance, and their tris
                float dd = (pp - camPos).magnitude;
                int bin = dd < 30f ? 0 : dd < 50f ? 1 : dd < 70f ? 2 : dd < 100f ? 3 : dd < 150f ? 4 : 5;
                statLtDist[bin]++; statLtTris[bin] += mesh.GetIndexCount(0) / 3;
            }
            var lf = t.live;
            Mesh hang = null, fall = null;
            int offA = 0, offB = 0;
            if (!isDead && !far && lf != null)
            {
                // fruit on the blobs (flowers before it sets), and windfall under a laden tree, as on the other plants
                bool fclose = (pp - camPos).sqrMagnitude < FruitCloseDist * FruitCloseDist;
                int level = full > 0.04f ? (full < 0.3f ? 0 : full < 0.65f ? 1 : 2) : state == 0 && grown > 0.6f ? 3 : -1;
                if (level == 3) { hang = LFruit(t, v, 3, fclose); Add(hang, m); hang = null; }
                else if (level >= 0)
                {
                    hang = LFruit(t, v, 2, fclose);                                 // every slot; the level says how many show
                    offA = OffSlots(b, life.tick, false, HangCount(level), full > 0.65f);
                    Add(Without(hang, offA), m);
                }
                if (full > 0.65f) { fall = LFruit(t, v, 4, fclose); offB = OffSlots(b, life.tick, true, 0, true); Add(Without(fall, offB), m); }
            }
            lf ??= t.liveFar;                                                       // (the crown is the same on the far form)
            if (!isDead && lf != null && (pp - camPos).sqrMagnitude < 40000f)
            {
                float h = (lf.centre.y + lf.size) * sc, r = lf.foot * sc;
                crowns.Add(new FruitSpot { p = root, up = up, h = h, r = r });
                if (full > 0.04f && (pp - camPos).sqrMagnitude < 8100f) fruitSpots.Add(new FruitSpot { p = root, up = up, h = h, r = r, b = b, m = m, fm = full > 0.04f ? hang : null, fall = fall, offA = offA, offB = offB });
            }
            LTreesDrawn++;
            return true;
        }

        Mesh LFruit(LTree t, int v, int level, bool close)
        {
            int fi = level * 2 + (close ? 1 : 0);
            if (t.fruit[fi] != null) return t.fruit[fi];
            if (lBuilds >= LBuildsPerFrame || !inView) { Prov(2); return close ? t.fruit[level * 2] : null; }
            lBuilds++; statFruit++;
            long bt0 = BT;
            var mb = BuildFruit(t.st, v, level, t.lk, close, t.live);
            var fm = mb.v.Count == 0 ? Register(null) : Register(mb.ToMesh("L-tree fruit"));
            statTFruit += BT - bt0;
            return t.fruit[fi] = fm;
        }

        void EvictLTrees()
        {
            if (frameNo % 120 != 0) return;
            // a tree unseen for a while (by any plant drawn from it) goes, with its meshes; plant lives unseen for a while
            // forget theirs (and those whose tree went)
            for (int i = lbuilt.Count - 1; i >= 0; i--)
            {
                var t = lbuilt[i];
                if (frameNo - t.used <= 300) continue;
                foreach (var ms in new[] { t.bodies, t.fruit }) foreach (var mm in ms) if (mm != null) { batch.Remove(mm); batchFar.Remove(mm); growBatch.Remove(mm); growBatchFar.Remove(mm); EvoBRG.Current?.Forget(mm); UnityEngine.Object.Destroy(mm); }
                t.gone = true; statEvict++; plantEpoch++;
                if (t.group != null && ltreeGroups.TryGetValue(t.group, out var grp)) { grp.Remove(t); if (grp.Count == 0) ltreeGroups.Remove(t.group); }
                lbuilt[i] = lbuilt[lbuilt.Count - 1]; lbuilt.RemoveAt(lbuilt.Count - 1);
            }
            var drop = new List<long>();
            foreach (var slots in lslots)
            {
                drop.Clear();
                foreach (var kv in slots)
                {
                    var sl = kv.Value;
                    if (sl.own != null && sl.own.gone) sl.own = null;
                    if (sl.far != null && sl.far.gone) sl.far = null;
                    if (frameNo - sl.used > 300 || sl.own == null && sl.far == null) drop.Add(kv.Key);
                }
                foreach (var key in drop) slots.Remove(key);
            }
        }

        /// <summary>Plant b's fruit, vigour, growth and whether its slot is bare (the record, the live sim's fruit, and a
        /// sprout newer than the record's last sample).</summary>
        void PlantState(int b, float tick, bool genes, in ReplayData.PlantLife life, out Vector2 p, out float full, out float vig, out bool isDead, out float grown)
        {
            data.BushAt(b, tick, out p, out full, out vig, out isDead, out grown);
            if (liveFruit != null)
            {
                float lf = liveFruit(b);
                if (lf < 0f) { isDead = true; full = 0f; }
                else { if (isDead) { isDead = false; vig = 1f; } full = lf; }
            }
            // sprouted since the last track sample: the record still shows its slot empty, but it's here
            if (genes && isDead && life.tick >= 0 && life.tick <= tick && tick - life.tick < data.bushTrackEvery * 1.5f) { isDead = false; full = 0f; vig = 1f; }
        }

        void CountBare(float tick, bool genes)
        {
            deadCount = 0;
            for (int b = 0; b < data.bushes.Count; b++)
            {
                var life = genes ? data.PlantAt(b, tick) : default;
                PlantState(b, tick, genes, life, out _, out _, out _, out bool dead, out _);
                if (dead) deadCount++;
            }
        }

        /// <summary>Each plant slot's place for its current life, kept until the tick leaves that life or the slot gains a
        /// life (live runs append): the draw loop rejects far plants without looking their life up.</summary>
        public static bool quickReject = true;
        float[] slotFrom = new float[0], slotTo = new float[0]; int[] slotN = new int[0]; Vector3[] slotP = new Vector3[0];
        Vector3 SlotPos(int b, float tick)
        {
            if (b >= slotP.Length)
            {
                int n = Mathf.Max(b + 1, data.plantLives.Length);
                System.Array.Resize(ref slotFrom, n); System.Array.Resize(ref slotTo, n); System.Array.Resize(ref slotN, n); System.Array.Resize(ref slotP, n);
            }
            var l = data.plantLives[b];
            if (slotN[b] == l.Count && tick >= slotFrom[b] && tick < slotTo[b]) return slotP[b];
            int i = data.PlantLifeIndex(b, tick);
            slotN[b] = l.Count; slotP[b] = l[i].p;
            slotFrom[b] = i == 0 ? float.NegativeInfinity : l[i].tick;
            slotTo[b] = i + 1 < l.Count ? l[i + 1].tick : float.PositiveInfinity;
            return slotP[b];
        }

        public void Draw(float tick, Vector3 target, float range = 360f, bool draw = true)
        {
            frameNo++; lBuilds = 0; LTreesDrawn = 0;
            EvictLTrees();
            fruitSpots.Clear(); crowns.Clear();
            foreach (var l in batch.Values) l.Clear();
            foreach (var l in batchFar.Values) l.Clear();
            foreach (var l in growBatch.Values) { l.m.Clear(); l.g.Clear(); }
            foreach (var l in growBatchFar.Values) { l.m.Clear(); l.g.Clear(); }
            builds = 0;
            float W = data.worldSize;
            var cam = Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : target;
            pxPerUnit = cam != null ? cam.pixelHeight * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) : 500f;
            float R = data.IsPlanet ? data.planet.R : 0f, horizon = R * 0.97f;
            drawn = 0;
            bool genes = data.HasPlantGenes && giH >= 0;
            if (frameNo % 30 == 1) CountBare(tick, genes);                                     // the info line's count (all plants)
            long pt = EvoFrameProf.on ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            void PLap(ref long acc) { if (!EvoFrameProf.on) return; long n = System.Diagnostics.Stopwatch.GetTimestamp(); acc += n - pt; pt = n; }
            if (lastShare != LTreeShare) { lastShare = LTreeShare; plantEpoch++; }
            for (int b = 0; b < data.bushes.Count; b++)
            {
                if (cur != null) EndRecord(b - 1);
                PLap(ref statTRest);
                // where it stands first, and the culls: most of the planet's plants are out of sight
                if (quickReject && data.IsPlanet && data.plantLives != null)
                {   // its cached place (no life lookup): most fail the distance or horizon test right here
                    var qp = SlotPos(b, tick);
                    float q2 = (qp - camPos).sqrMagnitude;
                    if (q2 > MaxDist * MaxDist || (q2 > 1600f && Vector3.Dot(qp.normalized, camPos) < horizon)) continue;
                }
                int kind; Look lk; Vector3 pp = Vector3.zero;
                ReplayData.PlantLife life = default;
                if (genes)
                {
                    life = data.PlantAt(b, tick);
                    kind = Mathf.Clamp(life.kind, 0, styleOf.Length - 1);
                    pp = life.p;
                }
                else
                {
                    kind = Mathf.Clamp(Mathf.RoundToInt(data.bushes[b].z), 0, styleOf.Length - 1);
                    if (data.IsPlanet) pp = data.BushPosP(b, tick);
                }
                bool far = false;
                float gP = 0f;
                if (data.IsPlanet)
                {
                    float d2 = (pp - camPos).sqrMagnitude;
                    if (d2 > MaxDist * MaxDist) continue;                                          // too far to see
                    if (d2 > 1600f && Vector3.Dot(pp.normalized, camPos) < horizon) continue;     // round the back of the globe
                    bool bare = false;
                    foreach (var c in clearings) if ((pp - c.p).sqrMagnitude < c.r2) { bare = true; break; }
                    if (previewClear.r2 > 0f && (pp - previewClear.p).sqrMagnitude < previewClear.r2) bare = true;
                    if (bare) continue;                                                            // a home's cleared ground
                    far = d2 > NearDist * NearDist;
                    gP = world.HeightP(pp);
                    var cc = pp.normalized * (world.BaseR + gP + 5f);
                    inView = EvoCull.Visible(cc, 12f, !far);                                       // a generous sphere: the tallest trees
                    statPassed++; if (inView) statInView++;
                    if (!inView && skipUnseen && (d2 > ShadowReach * ShadowReach || !EvoCull.Visible(cc, 12f, true)))
                    {   // neither it nor its shadow can show: nothing to draw (its L-tree is kept, as if seen)
                        if (life.tree != null && ltrees.TryGetValue(((long)b << 32) | (uint)life.tick, out var sl))
                        { sl.used = frameNo; if (sl.own != null) sl.own.used = frameNo; if (sl.far != null) sl.far.used = frameNo; }
                        statSkipped++;
                        continue;
                    }
                    if (cachePlants && draw)
                    {
                        bool n90 = d2 < 8100f, n200 = d2 < 40000f, fcl = d2 < FruitCloseDist * FruitCloseDist;
                        if (Replay(b, life.tick, tick, gP, far, n90, n200, fcl)) { PLap(ref statTCull); continue; }
                        BeginRecord(b, life.tick, tick, gP, far, n90, n200, fcl);
                    }
                }
                else inView = true;                                                              // flat: the copies are culled as they're added
                PLap(ref statTCull);
                PlantState(b, tick, genes, life, out var p, out float full, out float vig, out bool isDead, out float grown);
                PLap(ref statTState);
                var st = styleOf[kind]; int v = b % Variants;
                float rot = (b * 137.508f) % 360f;
                float g = data.IsPlanet ? gP : world.Height(p.x, p.y);
                if (life.tree != null && (st == Style.Tree || st == Style.Bush) && data.IsPlanet)
                {
                    long lt = EvoFrameProf.Now;
                    bool asTree = DrawLTree(b, life, st, pp, camPos, isDead, vig, full, grown, rot, g, far, tick);
                    EvoFrameProf.Lap(EvoFrameProf.P_LTREE, ref lt);
                    if (asTree) { drawn++; continue; }
                }
                // its look (genes read into bins): only for the plants past the culls and not drawn as L-trees
                lk = genes ? LookOf(life, styleOf[kind]) : DefaultLook(styleOf[kind]);
                if (far) { lk.thorn = 0; lk.wind = 0; lk.wet = 0; lk.broad = 0; }
                float jitter = 0.85f + 0.3f * ((b * 0.6180339f) % 1f);
                // height gene: much taller (or squatter) plants, a little wider too
                var scale = new Vector3(Mathf.Pow(lk.hRel, 0.35f), Mathf.Pow(lk.hRel, 0.85f), Mathf.Pow(lk.hRel, 0.35f)) * (jitter * grown);
                if (st == Style.Kelp) scale.y = Mathf.Max(0.6f, (data.IsPlanet ? world.SurfP(pp) : EvoWorld.WaterLevel) - g + 0.1f) * grown;
                int state = isDead ? 2 : vig < 0.4f ? 1 : 0;
                if (!isDead) scale.y *= Mathf.Lerp(0.84f, 1f, vig);                 // tired, trampled plants sag
                var body = BodyMesh(st, v, state, lk, far);
                Mesh fm = null;
                if (!isDead && !far)
                {
                    bool fclose = data.IsPlanet && (pp - camPos).sqrMagnitude < FruitCloseDist * FruitCloseDist;
                    if (full > 0.04f) fm = FruitMesh(st, v, 2, lk, fclose);      // every slot; full says how many show (OffSlots)
                    else if (state == 0 && grown > 0.6f) fm = FruitMesh(st, v, 3, lk, fclose);      // in flower before the fruit sets
                }
                if (data.IsPlanet)
                {
                    // on the planet: stand along the local up (no copies: the globe doesn't wrap)
                    var up = pp.normalized;
                    var lean = isDead ? Quaternion.Euler(10f + (b % 7) * 2.5f, 0, 0) : Quaternion.identity;     // dead husks lean before they fall
                    var m = Matrix4x4.TRS(up * (world.BaseR + g), EvoPlanet.FrameRotation(pp) * Quaternion.Euler(0, rot, 0) * lean, scale);
                    int offA = full > 0.04f ? OffSlots(b, life.tick, false, HangCount(full < 0.3f ? 0 : full < 0.65f ? 1 : 2), full > 0.65f) : 0, offB = 0;
                    Add(body, m, far); Add(Without(fm, offA), m, far);
                    Mesh fall = null;
                    if (!isDead && !far && full > 0.65f && st != Style.Kelp)
                    {
                        fall = FruitMesh(st, v, 4, lk, (pp - camPos).sqrMagnitude < FruitCloseDist * FruitCloseDist);   // windfall under laden plants
                        offB = OffSlots(b, life.tick, true, 0, true);
                        Add(Without(fall, offB), m);
                    }
                    if (!isDead && full > 0.04f && body != null && (pp - camPos).sqrMagnitude < 8100f)
                    {
                        var bb = body.bounds;
                        fruitSpots.Add(new FruitSpot { p = up * (world.BaseR + g), up = up, h = bb.max.y * scale.y,
                                                       r = Mathf.Max(bb.extents.x * scale.x, bb.extents.z * scale.z), b = b, m = m, fm = fm, fall = fall, offA = offA, offB = offB });
                    }
                    if (!isDead && body != null && (st == Style.Tree || st == Style.Nut) && (pp - camPos).sqrMagnitude < 40000f)
                    {
                        var bb = body.bounds;
                        crowns.Add(new FruitSpot { p = up * (world.BaseR + g), up = up, h = bb.max.y * scale.y, r = Mathf.Max(bb.extents.x * scale.x, bb.extents.z * scale.z) });
                    }
                    drawn++;
                    continue;
                }
                // the copy of the plant nearest the camera, plus neighbouring copies still in view (the world wraps)
                float bx = p.x + W * Mathf.Round((target.x - p.x) / W), bz = p.y + W * Mathf.Round((target.z - p.y) / W);
                for (int ox = -1; ox <= 1; ox++)
                    for (int oz = -1; oz <= 1; oz++)
                    {
                        float X = bx + ox * W, Z = bz + oz * W;
                        if (Mathf.Abs(X - target.x) > range || Mathf.Abs(Z - target.z) > range) continue;
                        var m = Matrix4x4.TRS(new Vector3(X, g, Z), Quaternion.Euler(0, rot, 0), scale);
                        Add(body, m); Add(full > 0.04f ? Without(fm, OffSlots(b, life.tick, false, HangCount(full < 0.3f ? 0 : full < 0.65f ? 1 : 2), false)) : fm, m);
                        drawn++;
                    }
            }
            if (cur != null) EndRecord(data.bushes.Count - 1);
            inView = true;
            // preview trees (editor tools): drawn like any L-tree, in fruit, at their spots
            if (data.IsPlanet)
                for (int i = 0; i < previewTrees.Count; i++)
                {
                    var (life, rot) = previewTrees[i];
                    DrawLTree(-1 - i, life, i == 0 ? Style.Bush : Style.Tree, life.p, camPos, false, 1f, previewFull, 1f, rot, world.HeightP(life.p), false);
                }
            // dams standing at this time
            if (data.IsPlanet)
            {
                var dp = data.DamsAtP(tick);
                if (dp != null)
                    foreach (var d in dp)
                    {
                        if (d.fill < 0.2f) continue;
                        var up = d.p.normalized;
                        var tng = (d.t - Vector3.Dot(d.t, up) * up).normalized;      // along the stream: the logs lie across it
                        var m = Matrix4x4.TRS(up * (world.BaseR + world.HeightP(d.p) - 0.15f), Quaternion.LookRotation(Vector3.Cross(tng, up), up),
                                              Vector3.one * Mathf.Lerp(0.6f, 1f, d.fill));
                        Add(damMesh, m);
                    }
            }
            var dl = data.IsPlanet ? null : data.DamsAt(tick);
            if (dl != null)
                foreach (var d in dl)
                {
                    if (d.w < 0.2f) continue;
                    float X = d.x + W * Mathf.Round((target.x - d.x) / W), Z = d.y + W * Mathf.Round((target.z - d.y) / W);
                    // sim angle (x, y) -> Unity yaw; the logs lie across the stream
                    var m = Matrix4x4.TRS(new Vector3(X, world.Height(d.x, d.y) - 0.15f, Z), Quaternion.Euler(0, -d.z * Mathf.Rad2Deg, 0),
                                          Vector3.one * Mathf.Lerp(0.6f, 1f, d.w));
                    Add(damMesh, m);
                }
            if (!draw) { pool?.HideAll(); return; }
            long sp = EvoFrameProf.Now;
            PoolBegin();
            Submit(batch, rp); Submit(batchFar, rpFar);
            SubmitGrow(growBatch, rp); SubmitGrow(growBatchFar, rpFar);
            if (pool != null) { pool.End(); EvoFrameProf.Draw(EvoFrameProf.D_POOLED, pool.Shown); }
            EvoFrameProf.Lap(EvoFrameProf.P_SUBMIT, ref sp);
        }

        void Submit(Dictionary<Mesh, List<Matrix4x4>> bt, RenderParams p)
        {
            if (skipPlants) return;
            if (EvoBRG.Use)
            {
                var brg = EvoBRG.Current; bool sh = p.shadowCastingMode != ShadowCastingMode.Off;
                foreach (var kv in bt)
                {
                    var l = kv.Value;
                    if (l.Count == 0) continue;
                    int g = brg.Group(kv.Key, p.material, sh, 1f, 1f);
                    brg.AddRange(g, l);
                    EvoFrameProf.Draw(EvoFrameProf.D_PLANTS, l.Count);
                }
                return;
            }
            bool pooling = Pooling && pool != null;
            foreach (var kv in bt)
            {
                var l = kv.Value;
                if (l.Count == 0) continue;
                if (pooling && l.Count <= PoolMax) { for (int i = 0; i < l.Count; i++) pool.Draw(kv.Key, l[i], p.shadowCastingMode, 1f); continue; }
                for (int s0 = 0; s0 < l.Count; s0 += chunk.Length)
                {
                    int n = Mathf.Min(chunk.Length, l.Count - s0);
                    l.CopyTo(s0, chunk, 0, n);
                    var r = p; r.worldBounds = EvoCull.InstanceBounds(chunk, 0, n, kv.Key.bounds, 1f);
                    Graphics.RenderMeshInstanced(r, kv.Key, 0, chunk, n); EvoFrameProf.Draw(EvoFrameProf.D_PLANTS, n);
                }
            }
        }
    }
}
