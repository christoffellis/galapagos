using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EvolutionReplay.Trees
{
    /// <summary>Writes specimens in the format of the reference viewer (evolved_trees.html, specimens.json), so runs made
    /// in Unity can be opened there too. A specimen is one tree alone or a whole stand.</summary>
    public static class TreeExport
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Where a grappling root meets the trunk it wraps (in the stand's frame).</summary>
        public static V3 GrappleTarget(TreeRoot rt, V3 rootStart, double trunkX, double trunkZ)
        {
            double dx = trunkX - rootStart.x, dz = trunkZ - rootStart.z, h = Math.Sqrt(dx * dx + dz * dz);
            double drop = Math.Sqrt(Math.Max(0, rt.length * rt.length - h * h));
            double y = Math.Max(0.2, Math.Min(rootStart.y - 0.1, rootStart.y - drop));
            return new V3(trunkX, y, trunkZ);
        }

        /// <summary>Where a free root ends: straight down, to the ground if it is long enough.</summary>
        public static V3 HangEnd(TreeRoot rt, V3 start) => new V3(start.x, Math.Max(0, start.y - rt.length), start.z);

        public static string Specimens(IEnumerable<string> specimenJson)
        {
            var sb = new StringBuilder("[\n");
            bool first = true;
            foreach (var s in specimenJson) { if (!first) sb.Append(",\n"); sb.Append(s); first = false; }
            return sb.Append("\n]\n").ToString();
        }

        public static string Tree(string label, TreePlant p)
        {
            var sb = new StringBuilder();
            sb.Append("{\"label\":").Append(Str(label)).Append(",\"rules\":").Append(Str(p.genome.RuleString()));
            sb.Append(",\"nodes\":[");
            Nodes(sb, p, 0, 0, 0, false);
            sb.Append("],\"trees\":[[0,0,").Append(F(p.body.BaseRadius)).Append(",0]],\"roots\":[");
            bool first = true;
            foreach (var rt in p.body.roots)
            {
                if (!first) sb.Append(','); first = false;
                Root(sb, rt.start, HangEnd(rt, rt.start), rt.radius, false, false, false, 0);
            }
            sb.Append("],\"rows\":");
            Rows(sb, p);
            return sb.Append('}').ToString();
        }

        public static string Stand(string label, TreePlant[] plants, StandResult r)
        {
            var sb = new StringBuilder();
            sb.Append("{\"label\":").Append(Str(label)).Append(",\"rules\":").Append(Str($"{plants.Length} trees, each with its own genome"));
            sb.Append(",\"nodes\":[");
            int offset = 0;
            for (int i = 0; i < plants.Length; i++)
            {
                if (i > 0) sb.Append(',');
                Nodes(sb, plants[i], r.x[i], r.z[i], offset, r.dead[i]);
                offset += plants[i].body.count;
            }
            sb.Append("],\"trees\":[");
            for (int i = 0; i < plants.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[').Append(F(r.x[i])).Append(',').Append(F(r.z[i])).Append(',').Append(F(plants[i].body.BaseRadius))
                  .Append(',').Append(r.dead[i] ? 1 : 0).Append(']');
            }
            sb.Append("],\"roots\":[");
            var grappled = new Dictionary<long, int>();
            foreach (var g in r.grapples) grappled[((long)g.from << 32) | (uint)g.root] = g.to;
            bool first = true;
            int grapples = 0;
            for (int i = 0; i < plants.Length; i++)
            {
                var roots = plants[i].body.roots;
                for (int k = 0; k < roots.Count; k++)
                {
                    var rt = roots[k];
                    var s = new V3(rt.start.x + r.x[i], rt.start.y, rt.start.z + r.z[i]);
                    if (!first) sb.Append(','); first = false;
                    if (grappled.TryGetValue(((long)i << 32) | (uint)k, out int to))
                    {
                        grapples++;
                        Root(sb, s, GrappleTarget(rt, s, r.x[to], r.z[to]), rt.radius, true, r.dead[to], r.dead[i], plants[to].body.BaseRadius);
                    }
                    else Root(sb, s, HangEnd(rt, s), rt.radius, false, false, r.dead[i], 0);
                }
            }
            sb.Append("],\"rows\":[");
            double tall = 0, shortest = double.MaxValue, total = 0, bestE = double.MinValue, worstE = double.MaxValue, grip = 0;
            int dead = 0, shaded = 0;
            var lights = new List<double>();
            for (int i = 0; i < plants.Length; i++)
            {
                var st = plants[i].stats;
                tall = Math.Max(tall, st.height); shortest = Math.Min(shortest, st.height);
                double l = r.dead[i] ? 0 : r.light[i];
                total += l; lights.Add(l);
                bestE = Math.Max(bestE, l); worstE = Math.Min(worstE, l);
                grip += plants[i].genome.rootGrip;
                if (r.shaded[i]) shaded++;
                else if (r.dead[i]) dead++;
            }
            lights.Sort();
            double bottom3 = 0, top3 = 0;
            for (int i = 0; i < Math.Min(3, lights.Count); i++) { bottom3 += lights[i]; top3 += lights[lights.Count - 1 - i]; }
            Row(sb, "Trees", plants.Length.ToString(Inv), true);
            Row(sb, "Strangled by roots", dead.ToString(Inv));
            Row(sb, "Shaded out", shaded.ToString(Inv));
            Row(sb, "Grappling roots", grapples.ToString(Inv));
            Row(sb, "Mean root grip", Str((grip / plants.Length).ToString("0.00", Inv)));
            Row(sb, "Tallest", Str(tall.ToString("0.00", Inv) + " m"));
            Row(sb, "Shortest", Str(shortest.ToString("0.00", Inv) + " m"));
            Row(sb, "Light, whole stand", F1(total));
            Row(sb, "Top 3 trees' share", Str(Pct(total > 0 ? top3 / total : 0)));
            Row(sb, "Bottom 3 trees' share", Str(Pct(total > 0 ? bottom3 / total : 0)));
            Row(sb, "Best / worst tree", Str(bestE.ToString("0.0", Inv) + " / " + worstE.ToString("0.0", Inv)));
            return sb.Append("]}").ToString();
        }

        static void Nodes(StringBuilder sb, TreePlant p, double ox, double oz, int offset, bool dead)
        {
            var b = p.body; var g = p.genome;
            int k = g.LeafK;
            for (int i = 0; i < b.count; i++)
            {
                if (i > 0) sb.Append(',');
                var t = g[b.type[i]];
                V3 s = b.start[i], e = b.end[i];
                sb.Append("[\"").Append(b.type[i].ToString()).Append("\",").Append(b.parent[i] < 0 ? -1 : b.parent[i] + offset)
                  .Append(',').Append(F(s.x + ox)).Append(',').Append(F(s.y)).Append(',').Append(F(s.z + oz))
                  .Append(',').Append(F(e.x + ox)).Append(',').Append(F(e.y)).Append(',').Append(F(e.z + oz))
                  .Append(',').Append(F4(b.radius[i]))
                  .Append(',').Append(F(t.woodiness)).Append(',').Append(F(t.spikiness)).Append(',').Append(F(t.discolour))
                  .Append(',').Append(F(t.size)).Append(',').Append(F(t.thickness))
                  .Append(',').Append(F(g.leafLen)).Append(',').Append(F(g.leafAspect)).Append(',').Append(F(g.leafLobes))
                  .Append(',').Append(F(g.leafPoint)).Append(',').Append(dead ? 1 : 0).Append(',').Append(k).Append(']');
            }
        }

        static void Root(StringBuilder sb, V3 s, V3 t, double rad, bool grapple, bool victimDead, bool ownerDead, double targetR)
        {
            sb.Append('[').Append(F(s.x)).Append(',').Append(F(s.y)).Append(',').Append(F(s.z)).Append(',')
              .Append(F(t.x)).Append(',').Append(F(t.y)).Append(',').Append(F(t.z)).Append(',').Append(F(rad)).Append(',')
              .Append(grapple ? 1 : 0).Append(',').Append(victimDead ? 1 : 0).Append(',').Append(ownerDead ? 1 : 0).Append(',')
              .Append(F(targetR)).Append(']');
        }

        static void Rows(StringBuilder sb, TreePlant p)
        {
            var s = p.stats; var g = p.genome;
            double L = 0.15 + 0.4 * g.leafLen, W = L * (0.25 + 0.75 * g.leafAspect);
            sb.Append('[');
            Row(sb, "Cells", s.cells.ToString(Inv), true);
            Row(sb, "Leaves", Str($"{s.leaves} x {s.leafK}"));
            Row(sb, "Fruit", s.fruit.ToString(Inv));
            Row(sb, "Height", Str(s.height.ToString("0.00", Inv) + " m"));
            Row(sb, "Trunk radius", Str(p.body.BaseRadius.ToString("0.000", Inv) + " m"));
            Row(sb, "Wood volume", s.woodVolume.ToString("0.00", Inv));
            Row(sb, "Light captured", F1(s.soloLight));
            Row(sb, "Seeds dispersed", s.seeds.ToString("0.00", Inv));
            Row(sb, "Load", Str(s.stress.ToString("0.00", Inv)));
            Row(sb, "Leaf length / width", Str(L.ToString("0.00", Inv) + " / " + W.ToString("0.00", Inv) + " m"));
            Row(sb, "Leaf lobing", Str(g.leafLobes.ToString("0.00", Inv)));
            Row(sb, "Light passed down", Str(Pct(s.passDown)));
            Row(sb, "Aerial roots", p.body.roots.Count.ToString(Inv));
            Row(sb, "Roots reaching ground", s.groundRoots.ToString(Inv));
            Row(sb, "Root grip", Str(g.rootGrip.ToString("0.00", Inv)));
            Row(sb, "Neighbours strangled, last generation", Str(p.kills.ToString(Inv)));
            sb.Append(']');
        }

        static void Row(StringBuilder sb, string name, string jsonValue, bool first = false)
        {
            if (!first) sb.Append(',');
            sb.Append('[').Append(Str(name)).Append(',').Append(jsonValue).Append(']');
        }

        static string Pct(double v) => (v * 100).ToString("0", Inv) + "%";
        static string F(double v) => Math.Round(v, 3).ToString("0.###", Inv);
        static string F4(double v) => Math.Round(v, 4).ToString("0.####", Inv);
        static string F1(double v) => Math.Round(v, 1).ToString("0.0", Inv);

        static string Str(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
