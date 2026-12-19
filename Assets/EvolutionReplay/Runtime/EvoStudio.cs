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
        // the blueprint's spine offsets shapeNow was built from: mid-drag (no full build) the drawn spine is shapeNow's
        // nodes moved by how far the blueprint has moved since (SpineNow)
        public readonly Vector3[] spineShown = new Vector3[CreatureBlueprint.SpineK];

        static Func<string, float> Genes(float[] g) => n => SimTables.G.TryGetValue(n, out int i) && i < g.Length ? g[i] : (n == "coat" ? -1f : 0f);
        static float[] F(double[] row) { var f = new float[row.Length]; for (int i = 0; i < f.Length; i++) f[i] = (float)row[i]; return f; }

        public void SetBase(double[] baseRow, int seed, CreatureBlueprint shape) => shapeBase = CreatureBuilder.Build(Genes(F(baseRow)), seed, null, shape);

        public void Show(double[] row, int seed, CreatureBlueprint shape)
        {
            shapeNow = CreatureBuilder.Build(Genes(F(row)), seed, null, shape);
            bounds = ShapeBounds(shapeNow);
            for (int k = 0; k < spineShown.Length; k++) spineShown[k] = shape != null ? shape.spine[k] : Vector3.zero;
        }

        /// <summary>Spine node k (body space) as the blueprint has it now: the last build's node, moved along and up by
        /// the blueprint's change since (in units of the body's size, as the drag moves it).</summary>
        public Vector3 SpineNow(int k, CreatureBlueprint shape)
        {
            Vector3 p = shapeNow.spineCtl[k];
            if (shape == null) return p;
            var d = (shape.spine[k] - spineShown[k]) * Mathf.Max(0.05f, shapeNow.S);
            return p + new Vector3(d.x, d.y, 0f);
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
            // for each side, each point's part (an index into the list the limb was read from: EvoCreatures.watchMats moves
            // it as drawn): a segment's pivot is on that segment, the end on the last; a leg's hip and knee on the thigh, its
            // foot on the shin
            public readonly List<List<int>> parts = new List<List<int>>();
            // a leg's shin joints between its knee and foot, per side (PartInfo.mids; on the shin, part parts[side][2]):
            // drawn only, never handles (the handles stay hip, knee, foot)
            public readonly List<Vector3[]> mids = new List<Vector3[]>();
        }

        /// <summary>Every limb chain in a shape, with its points (legs: hip, knee, foot; other limbs: each joint, then the end).</summary>
        public static List<Limb> Limbs(CreatureShape s) => Limbs(s?.groups);

        /// <summary>The same, from a body's parts (as EvoCreatures draws them).</summary>
        public static List<Limb> Limbs(IEnumerable<PartInfo> groups)
        {
            var list = new List<Limb>();
            if (groups == null) return list;
            var byKey = new Dictionary<(int, float), List<PartInfo>>();
            var index = new Dictionary<PartInfo, int>();
            var shinOf = new Dictionary<PartInfo, int>();
            int gi = 0;
            foreach (var g in groups)
            {
                int at = gi++;
                index[g] = at;
                if (g.kind == "shin" && g.parent != null) shinOf[g.parent] = at;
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
                var pts = new List<Vector3>(); var ids = new List<int>();
                var segs = kv.Value;
                if (segs[0].kind == "leg")
                {
                    int th = index[segs[0]];
                    pts.Add(segs[0].pivot); pts.Add(segs[0].knee); pts.Add(segs[0].foot); limb.leg = true;
                    ids.Add(th); ids.Add(th); ids.Add(shinOf.TryGetValue(segs[0], out int sh) ? sh : th);
                }
                else
                {
                    segs.Sort((a, b) => a.pair.CompareTo(b.pair));
                    foreach (var g in segs) { pts.Add(g.pivot); ids.Add(index[g]); }
                    pts.Add(segs[segs.Count - 1].tip); ids.Add(index[segs[segs.Count - 1]]);
                }
                limb.sides.Add(pts); limb.parts.Add(ids); limb.sideSign.Add(segs[0].side < 0 ? -1f : 1f);
                limb.mids.Add(segs[0].kind == "leg" ? segs[0].mids : null);
            }
            return list;
        }
    }
}
