using System;
using System.Collections.Generic;
using System.Text;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>The four tide-pool plants, each an L-system drawn by a 3D turtle. Symbols: F stem segment, A/B growing
    /// apices (rewritten, dropped at the end), L a side leaf, + - yaw, &amp; ^ pitch, / \ roll, [ ] branch.
    /// Every branch end gets a leaf: at each ] and at the end of the string, if the branch drew stem since its last leaf.
    /// Leaves are the food: each is eaten bite by bite and regrows by light and the sediment under the roots.</summary>
    public static class PondLSystems
    {
        public const int Kelp = 0, Fern = 1, Lettuce = 2, Whorl = 3, Kinds = 4;
        public static readonly string[] KindNames = { "ribbon kelp", "fan fern", "sea lettuce", "whorl stalk" };

        public sealed class Kind
        {
            public string name, axiom;
            public Dictionary<char, string> rules = new Dictionary<char, string>();
            public int iterations;
            public float seg, segDecay, angle, pitch, roll, radius, tropism, leafSize, sideLeaf;
            public float wander;                    // degrees of random bend a segment: stems curve, none run ruler-straight
            public int leafShape;                   // which leaf mesh the view draws
        }

        public static readonly Kind[] All = Build();

        static Kind[] Build()
        {
            var k = new Kind[Kinds];
            // tall buoyant stipe, alternating blades up it, reaching for the light
            k[Kelp] = new Kind { name = KindNames[Kelp], axiom = "FA", iterations = 9, seg = 0.045f, segDecay = 1f, angle = 0, pitch = 55,
                                 roll = 137.5f, radius = 0.006f, tropism = 0.22f, leafSize = 0.07f, sideLeaf = 1f, leafShape = 0, wander = 16 };
            k[Kelp].rules['A'] = "F[&L]/A";
            // a flat fan: forked branches in one plane, a leaflet at every tip
            k[Fern] = new Kind { name = KindNames[Fern], axiom = "FFA", iterations = 5, seg = 0.06f, segDecay = 0.8f, angle = 28, pitch = 0,
                                 roll = 0, radius = 0.005f, tropism = 0.06f, leafSize = 0.035f, sideLeaf = 0.8f, leafShape = 1, wander = 9 };
            k[Fern].rules['A'] = "F[+A][-A]";
            // a low rosette: five arms splayed out near the floor with broad round leaves
            k[Lettuce] = new Kind { name = KindNames[Lettuce], axiom = "F[&B]/[&B]/[&B]/[&B]/[&B]", iterations = 2, seg = 0.035f, segDecay = 0.9f,
                                    angle = 60, pitch = 62, roll = 72, radius = 0.006f, tropism = -0.02f, leafSize = 0.06f, sideLeaf = 1f, leafShape = 2, wander = 7 };
            k[Lettuce].rules['B'] = "F[+L][-L]B";
            // a segmented stalk with whorls of three twigs, a leaf cluster at each twig tip
            k[Whorl] = new Kind { name = KindNames[Whorl], axiom = "FA", iterations = 5, seg = 0.05f, segDecay = 0.92f, angle = 0, pitch = 50,
                                  roll = 120, radius = 0.005f, tropism = 0.15f, leafSize = 0.04f, sideLeaf = 0.7f, leafShape = 3, wander = 11 };
            k[Whorl].rules['A'] = "FF[&FL]/[&FL]/[&FL]/A";
            return k;
        }

        public static string Expand(Kind k, int iterations)
        {
            string s = k.axiom;
            var sb = new StringBuilder();
            for (int it = 0; it < iterations; it++)
            {
                sb.Clear();
                foreach (char c in s) sb.Append(k.rules.TryGetValue(c, out var r) ? r : c.ToString());
                s = sb.ToString();
            }
            return s;
        }

        struct Turtle { public V3 p, h, l, u; public int depth, chain; public float seg; public bool stem; }

        /// <summary>Draw one plant at its root: stems and leaves (in world space). The jitter (0..1 numbers from the
        /// plant's own dice) bends angles and lengths, so no two plants of a kind are the same.</summary>
        public static void Grow(Plant p, Kind k, SimRng rng, float surfaceY)
        {
            string s = Expand(k, k.iterations);
            float yaw0 = (float)rng.Uniform(0, Math.PI * 2);
            float sizeK = (float)rng.Uniform(0.8, 1.2);
            var t = new Turtle { p = p.root, h = V3.Up, depth = 0, seg = k.seg * sizeK };
            t.l = new V3(MathF.Cos(yaw0), 0, MathF.Sin(yaw0)); t.u = V3.Cross(t.h, t.l).Norm;
            var stack = new Stack<Turtle>();
            int chains = 0;                                   // each branch is one continuous stem (the view draws it as a tube)
            float D2R = MathF.PI / 180f;
            float J(float a) => a * (float)rng.Uniform(0.8, 1.2);
            void Leaf(ref Turtle tt, float sizeMul)
            {
                float sz = k.leafSize * sizeK * sizeMul * (float)rng.Uniform(0.85, 1.15);
                p.leaves.Add(new Leaf { pos = tt.p, dir = tt.h, side = tt.u, size = sz, mid = tt.p + tt.h * (0.55f * sz),
                                        full = (float)rng.Uniform(0.6, 1), shape = k.leafShape });
                tt.stem = false;
            }
            foreach (char c in s)
            {
                switch (c)
                {
                    case 'F':
                    {
                        var a = t.p;
                        float len = t.seg * (float)rng.Uniform(0.85, 1.15);
                        t.p = t.p + t.h * len;
                        if (t.p.y > surfaceY - 0.03f) t.p.y = surfaceY - 0.03f;       // stems stop just under the surface
                        float r = MathF.Max(0.0015f, k.radius * sizeK * MathF.Pow(0.72f, t.depth));
                        p.stems.Add(new Stem { a = a, b = t.p, r1 = r, r2 = r * 0.85f, chain = t.chain });
                        // tropism: bend toward the light (or away, for the splayed rosette); at the surface, lie along it
                        // (a kelp's canopy floats out) instead of piling up under it
                        t.h = (t.h + V3.Up * k.tropism).Norm;
                        if (t.p.y > surfaceY - 0.06f && t.h.y > 0) { t.h.y *= 0.15f; t.h = t.h.Norm; }
                        // and a wander: nothing grows ruler-straight
                        Yaw(ref t, (float)rng.Normal() * k.wander * D2R);
                        Pitch(ref t, (float)rng.Normal() * k.wander * 0.6f * D2R);
                        t.l = V3.Cross(t.u, t.h).Norm; t.u = V3.Cross(t.h, t.l).Norm;
                        t.stem = true;
                        break;
                    }
                    case '+': Yaw(ref t, J(k.angle) * D2R); break;
                    case '-': Yaw(ref t, -J(k.angle) * D2R); break;
                    case '&': Pitch(ref t, J(k.pitch) * D2R); break;
                    case '^': Pitch(ref t, -J(k.pitch) * D2R); break;
                    case '/': Roll(ref t, J(k.roll) * D2R); break;
                    case '\\': Roll(ref t, -J(k.roll) * D2R); break;
                    case 'L':
                    {
                        var tt = t;
                        Leaf(ref tt, k.sideLeaf);
                        break;
                    }
                    case '[':
                        stack.Push(t);
                        t.chain = ++chains;
                        t.depth++; t.seg *= k.segDecay; t.stem = false;
                        break;
                    case ']':
                        if (t.stem) Leaf(ref t, 1f);          // the branch's end node always ends in a leaf
                        t = stack.Pop();
                        break;
                }
            }
            if (t.stem) Leaf(ref t, 1.15f);                   // the top of the main stem
            float top = 0; foreach (var st in p.stems) top = MathF.Max(top, st.b.y - p.root.y);
            p.height = top;
        }

        /// <summary>A plant's own phase in the current (its stems and leaves together).</summary>
        public static float Phase(Plant p) => (p.id * 0.6180339f % 1f) * 6.2831853f;

        /// <summary>The pool's slow drift at time t (seconds of sim time): xyz the drift, w the time.</summary>
        public static (float x, float y, float z, float t) Current(float t) => (0.05f * MathF.Sin(t * 0.07f), 0f, 0.04f, t);

        /// <summary>How far the current carries a point h up a plant H tall (any unit: the offset comes out in the same
        /// one). The view, the shader (EvoVertexLit's EvoPondSway) and the sim (a leaf's blade, where it is bitten) all
        /// use this, so a creature bites the leaf where it is drawn.</summary>
        public const float SurgeW = 1.1f, SurgeA = 0.13f, FlutterW = 2.7f, FlutterA = 0.045f;   // (EvoVertexLit's EvoPondSway: keep in step)
        public static V3 Sway(float h, float ph, float H, float t)
        {
            var c = Current(t);
            float k = Math.Clamp(h / MathF.Max(H, 1e-3f), 0f, 1f);
            float a = k * k * 0.12f * H;
            float s1 = MathF.Sin(t * 0.8f + ph - k * 1.6f), s2 = MathF.Sin(t * 0.53f + ph * 1.7f - k * 1.1f + 2.0f);
            // the surge: the whole garden rocks to and fro together (each plant a little behind its neighbour, the tips
            // behind the base), and a quicker flutter out at the tips
            float s3 = MathF.Sin(t * SurgeW + ph * 0.35f - k * 1.5f), s4 = MathF.Sin(t * FlutterW + ph * 2.3f - k * 4.2f);
            float a3 = k * k * SurgeA * H, a4 = k * k * k * FlutterA * H;
            float kk = k * k * H;
            return new V3(s1 * a + c.x * kk + 0.8f * s3 * a3 - 0.6f * s4 * a4, c.y * kk, s2 * 0.7f * a + c.z * kk + 0.6f * s3 * a3 + 0.8f * s4 * a4);
        }

        /// <summary>How the tide folds a buoyant plant (any unit, the same for all: h up a plant H tall rooted at rootY,
        /// water the surface). With room above it, it stands at full height; as the water drops below its top it lies
        /// over: each point sinks in proportion and leans out along the plant's own direction (ph), the tips most, so the
        /// fronds stay under the water. The sim (where leaves are bitten), the view's leaves and the shader's stems
        /// (EvoVertexLit's EvoPondSway) all use this.</summary>
        public static V3 Tide(float h, float ph, float H, float rootY, float water)
        {
            if (H <= 1e-4f) return default;
            float s = (water - rootY) * 0.9f / H;            // the share of its height the water holds up
            if (s >= 1f) return default;
            s = Math.Clamp(s, 0.12f, 1f);
            float k = Math.Clamp(h / H, 0f, 1f);
            float outK = h * MathF.Sqrt(1f - s * s) * 0.75f * k;
            return new V3(MathF.Cos(ph) * outK, -h * (1f - s), MathF.Sin(ph) * outK);
        }

        static void Yaw(ref Turtle t, float a) { t.h = V3.Rotate(t.h, t.u, a); t.l = V3.Rotate(t.l, t.u, a); }
        static void Pitch(ref Turtle t, float a) { t.h = V3.Rotate(t.h, t.l, a); t.u = V3.Rotate(t.u, t.l, a); }
        static void Roll(ref Turtle t, float a) { t.l = V3.Rotate(t.l, t.h, a); t.u = V3.Rotate(t.u, t.h, a); }
    }

    public struct Stem { public V3 a, b; public float r1, r2; public int chain; }

    public sealed class Leaf
    {
        public V3 pos, dir, side;   // where it hangs and which way it points (side = the blade's flat normal)
        public V3 mid;              // the middle of the blade (pos + dir x 0.55 size), at rest
        public V3 at;               // ... and where the current has carried it this tick: where it is seen, sought and bitten
        public float swayK2H = -1, swayS1, swayC1, swayS2, swayC2, swayK3H, swayS3, swayC3, swayS4, swayC4;   // its sway terms that never change (PondSim.SwayLeaves)
        public float size;          // blade length in metres
        public float full;          // 0..1: eaten down to 0, regrows
        public float ret, ca;       // retinol (from carotene, by light) and calcium (from the sediment) in a full leaf
        public int shape;
        public Plant plant;
        public int index;           // in the sim's leaf list
        public float viewH, viewS, viewV; public int viewStamp = -1;   // the view's cached recolour (not sim state)
        public float Energy(PondConfig cfg) => cfg.leafEnergy * Size2;
        public float Size2 => size * size / (0.05f * 0.05f);   // food scales with blade area (a 5 cm blade = 1)
    }

    public sealed class Plant
    {
        public int id, kind;
        public V3 root;
        public int sed;              // sediment cell index
        public long born, deathTick;
        public int starved;          // ticks with almost no leaf left
        public float height;
        public readonly List<Stem> stems = new List<Stem>();
        public readonly List<Leaf> leaves = new List<Leaf>();
        public bool dead;
        public float MeanFull { get { if (leaves.Count == 0) return 0; float s = 0; foreach (var l in leaves) s += l.full; return s / leaves.Count; } }
    }
}
