using System;
using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The den studio's geometry: the design's shape and the body it started from, built straight from the genes
    /// by CreatureBuilder (the same build EvoCreatures meshes, so it lines up with the body drawn in the world), and every
    /// limb chain's points (root, joints, end) for the handles. The body itself is drawn by the world: you, as the design
    /// (EvoPossession.showAs), on a patch of real ground while the rest turns to paper (EvoPaper).</summary>
    public sealed class EvoStudio
    {
        public CreatureShape shapeNow, shapeBase;
        public Bounds bounds = new Bounds(Vector3.zero, Vector3.one);   // the design's shape, body space

        static Func<string, float> Genes(float[] g) => n => SimTables.G.TryGetValue(n, out int i) && i < g.Length ? g[i] : (n == "coat" ? -1f : 0f);
        static float[] F(double[] row) { var f = new float[row.Length]; for (int i = 0; i < f.Length; i++) f[i] = (float)row[i]; return f; }

        public void SetBase(double[] baseRow, int seed, CreatureBlueprint shape) => shapeBase = CreatureBuilder.Build(Genes(F(baseRow)), seed, null, shape);

        public void Show(double[] row, int seed, CreatureBlueprint shape)
        {
            shapeNow = CreatureBuilder.Build(Genes(F(row)), seed, null, shape);
            bounds = ShapeBounds(shapeNow);
        }

        static Bounds ShapeBounds(CreatureShape s)
        {
            var b = new Bounds(); bool first = true;
            foreach (var r in s.rows)
            {
                var rb = new Bounds(new Vector3(r[32], r[33], r[34]), Vector3.one * r[35] * 2f);
                if (first) { b = rb; first = false; } else b.Encapsulate(rb);
            }
            return b;
        }

        /// <summary>One limb as drawn: for each side, its points from root to end (body space).</summary>
        public sealed class Limb
        {
            public int chain;
            public bool leg;
            public readonly List<List<Vector3>> sides = new List<List<Vector3>>();
            public readonly List<float> sideSign = new List<float>();    // +1 the right (+z) side, -1 the left (mirrored)
        }

        /// <summary>Every limb chain in a shape, with its points (legs: hip, knee, foot; other limbs: each joint, then the end).</summary>
        public static List<Limb> Limbs(CreatureShape s) => Limbs(s?.groups);

        /// <summary>The same, from a body's parts (as EvoCreatures draws them).</summary>
        public static List<Limb> Limbs(IEnumerable<PartInfo> groups)
        {
            var list = new List<Limb>();
            if (groups == null) return list;
            var byKey = new Dictionary<(int, float), List<PartInfo>>();
            foreach (var g in groups)
            {
                if (g.chain < 0 || g.kind == "shin") continue;
                var key = g.kind == "leg" ? (g.chain, g.side * 10f + g.pair) : (g.chain, g.side);
                if (!byKey.TryGetValue(key, out var l)) byKey[key] = l = new List<PartInfo>();
                l.Add(g);
            }
            foreach (var kv in byKey)
            {
                int c = kv.Key.Item1;
                var limb = list.Find(x => x.chain == c);
                if (limb == null) { limb = new Limb { chain = c }; list.Add(limb); }
                var pts = new List<Vector3>();
                var segs = kv.Value;
                if (segs[0].kind == "leg") { pts.Add(segs[0].pivot); pts.Add(segs[0].knee); pts.Add(segs[0].foot); limb.leg = true; }
                else
                {
                    segs.Sort((a, b) => a.pair.CompareTo(b.pair));
                    foreach (var g in segs) pts.Add(g.pivot);
                    pts.Add(segs[segs.Count - 1].tip);
                }
                limb.sides.Add(pts); limb.sideSign.Add(segs[0].side < 0 ? -1f : 1f);
            }
            return list;
        }
    }
}
