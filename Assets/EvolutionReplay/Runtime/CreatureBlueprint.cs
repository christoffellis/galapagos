using System;
using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The player's custom shape (made in the den studio), carried by animals as an inherited trait outside the
    /// sim: it only changes how a body is drawn. Everything is kept relative to the shape the builder makes from the genes,
    /// so it rides along as the genes evolve (a longer leg keeps its bend, a longer body keeps its arch):
    ///   bend: each limb segment's turn away from the direction the builder gives it (the right side; the left mirrors)
    ///   rootFree: the limb sits exactly on its socket (u, th) on the body's skin, wherever that is (legs and head or tail
    ///             limbs otherwise follow their own placing rules)
    ///   spine: SpineK control points along the trunk (rump to neck): an offset of the spine (x along, y up, in units of
    ///          the body's scale S) and a girth change (z: +0.2 = a fifth thicker)
    /// Passing down (EvoPossession): a young blends its parents' shapes (a parent without one counts as no change), the
    /// player's line weighing more (LineWeight), then drifts a little. Bodies drawn as their species' average carry the
    /// species' average shape (Mean), so you can watch a shape spread.</summary>
    public sealed class CreatureBlueprint
    {
        public const int SpineK = 9;
        public const float LineWeight = 0.75f;        // a parent of the player's line, against one from outside it
        public const float DriftDeg = 2.5f, DriftSpine = 0.01f, DriftGirth = 0.015f;

        public readonly Quaternion[] bend = new Quaternion[LimbChains.MAXC * LimbChains.MAXS];
        public readonly float[] rootFree = new float[LimbChains.MAXC];
        public readonly float[] rootSide = new float[LimbChains.MAXC];    // an unpaired limb set free: which side (+1 right, -1 left)
        public readonly Vector3[] spine = new Vector3[SpineK];
        public bool line;                              // carried by one of the player's line
        public int stamp;                              // changes whenever the shape does (rebuild the body)
        static int stamps;

        public CreatureBlueprint()
        {
            for (int i = 0; i < bend.Length; i++) bend[i] = Quaternion.identity;
            for (int c = 0; c < rootSide.Length; c++) rootSide[c] = 1f;
            Touch();
        }
        public float Side(int c) => c >= 0 && c < rootSide.Length && rootSide[c] < 0 ? -1f : 1f;
        public void Touch() => stamp = ++stamps;

        public static int I(int c, int s) => c * LimbChains.MAXS + s;
        public bool RootFree(int c) => c >= 0 && c < rootFree.Length && rootFree[c] > 0.5f;

        /// <summary>Segment s of chain c's bend, for a body side (-1 mirrors it across the midline).</summary>
        public Quaternion Bend(int c, int s, float side)
        {
            if (c < 0 || c >= LimbChains.MAXC || s < 0 || s >= LimbChains.MAXS) return Quaternion.identity;
            var q = bend[I(c, s)];
            return side < 0 ? Mirror(q) : q;
        }

        /// <summary>A turn seen in the mirror (across the body's midline, z -> -z).</summary>
        public static Quaternion Mirror(Quaternion q) => new Quaternion(-q.x, -q.y, q.z, q.w);

        public CreatureBlueprint Clone() { var b = new CreatureBlueprint(); b.CopyFrom(this); return b; }

        public void CopyFrom(CreatureBlueprint o)
        {
            Array.Copy(o.bend, bend, bend.Length); Array.Copy(o.rootFree, rootFree, rootFree.Length); Array.Copy(o.rootSide, rootSide, rootSide.Length);
            Array.Copy(o.spine, spine, spine.Length); line = o.line; Touch();
        }

        /// <summary>Copy one limb's part of the shape (its bends and placing) from another.</summary>
        public void CopyChain(CreatureBlueprint o, int c)
        {
            for (int s = 0; s < LimbChains.MAXS; s++) bend[I(c, s)] = o != null ? o.bend[I(c, s)] : Quaternion.identity;
            rootFree[c] = o != null ? o.rootFree[c] : 0f;
            rootSide[c] = o != null ? o.rootSide[c] : 1f;
            Touch();
        }

        public void CopySpine(CreatureBlueprint o)
        {
            for (int k = 0; k < SpineK; k++) spine[k] = o != null ? o.spine[k] : Vector3.zero;
            Touch();
        }

        public bool Neutral
        {
            get
            {
                foreach (var q in bend) if (Quaternion.Angle(q, Quaternion.identity) > 0.5f) return false;
                foreach (var r in rootFree) if (r > 0.5f) return false;
                foreach (var p in spine) if (p.sqrMagnitude > 1e-6f) return false;
                return true;
            }
        }

        public bool AnyLegOrChainBend(int c)
        {
            for (int s = 0; s < LimbChains.MAXS; s++) if (Quaternion.Angle(bend[I(c, s)], Quaternion.identity) > 0.5f) return true;
            return false;
        }

        /// <summary>How a spine edit spreads (the den studio): a control point moved or thickened carries its neighbours
        /// along by this share of its change, d points away (1 for itself, ~0.8, 0.4, 0.15, then nothing), so the trunk
        /// bends and swells in smooth arcs instead of kinking around one point.</summary>
        public const float SpineSpread = 1.5f;
        public static float SpineFalloff(int d) => d == 0 ? 1f : Mathf.Abs(d) > 3 ? 0f : Mathf.Exp(-0.5f * d * d / (SpineSpread * SpineSpread));
        /// <summary>The falloff's sum: one point dragged moves this many points' worth (the spine's price divides by it, so a
        /// drag costs what moving one point did).</summary>
        public static readonly float SpineSpreadSum = 1f + 2f * (SpineFalloff(1) + SpineFalloff(2) + SpineFalloff(3));

        /// <summary>Apply a spine edit at control point k: its change (delta: x, y along and up, z girth) to it in full and
        /// to its neighbours by SpineFalloff, from the shape as it was (from), clamped to the studio's bounds.</summary>
        public void SpreadSpine(CreatureBlueprint from, int k, Vector3 delta)
        {
            for (int j = 0; j < SpineK; j++)
            {
                float w = SpineFalloff(j - k);
                var o = from.spine[j];
                if (w <= 0f) { spine[j] = o; continue; }
                spine[j] = new Vector3(Mathf.Clamp(o.x + delta.x * w, -0.9f, 0.9f), Mathf.Clamp(o.y + delta.y * w, -0.9f, 0.9f),
                                       Mathf.Clamp(o.z + delta.z * w, -0.6f, 1.5f));
            }
            Touch();
        }

        /// <summary>The spine offset at t (0 rump .. 1 neck), smooth through the control points (Catmull-Rom).</summary>
        public Vector3 SpineAt(float t)
        {
            float f = Mathf.Clamp01(t) * (SpineK - 1);
            int i = Mathf.Min(SpineK - 2, (int)f); float u = f - i;
            Vector3 p0 = spine[Mathf.Max(0, i - 1)], p1 = spine[i], p2 = spine[i + 1], p3 = spine[Mathf.Min(SpineK - 1, i + 2)];
            return 0.5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u + (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u);
        }

        // ------------------------------------------------------------ passing down
        /// <summary>A young's shape from its parents' (null = no custom shape: the plain generated one). The player's line
        /// weighs LineWeight against a parent from outside it; then a little random drift. Null if neither had one.</summary>
        public static CreatureBlueprint Inherit(CreatureBlueprint mother, CreatureBlueprint father, System.Random rng)
        {
            if (mother == null && father == null) return null;
            bool ml = mother != null && mother.line, fl = father != null && father.line;
            float wm = ml == fl ? 0.5f : ml ? LineWeight : 1f - LineWeight;
            var b = new CreatureBlueprint { line = ml || fl };
            for (int i = 0; i < b.bend.Length; i++)
            {
                var qm = mother != null ? mother.bend[i] : Quaternion.identity;
                var qf = father != null ? father.bend[i] : Quaternion.identity;
                b.bend[i] = Quaternion.Slerp(qf, qm, wm);
            }
            for (int c = 0; c < b.rootFree.Length; c++)
            {
                b.rootFree[c] = wm * (mother != null ? mother.rootFree[c] : 0f) + (1f - wm) * (father != null ? father.rootFree[c] : 0f);
                float sd = wm * (mother != null ? mother.rootSide[c] : 1f) + (1f - wm) * (father != null ? father.rootSide[c] : 1f);
                b.rootSide[c] = sd < 0 ? -1f : 1f;
            }
            for (int k = 0; k < SpineK; k++)
                b.spine[k] = wm * (mother != null ? mother.spine[k] : Vector3.zero) + (1f - wm) * (father != null ? father.spine[k] : Vector3.zero);
            b.Drift(rng);
            return b;
        }

        /// <summary>Small random changes at birth (only where there is a shape: a plain bend stays plain).</summary>
        public void Drift(System.Random rng)
        {
            float N() { double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble(); return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2)); }
            for (int i = 0; i < bend.Length; i++)
            {
                if (Quaternion.Angle(bend[i], Quaternion.identity) < 0.5f) continue;
                var axis = new Vector3(N(), N(), N());
                if (axis.sqrMagnitude < 1e-6f) continue;
                bend[i] = Quaternion.AngleAxis(N() * DriftDeg, axis.normalized) * bend[i];
            }
            for (int k = 0; k < SpineK; k++)
            {
                if (spine[k].sqrMagnitude < 1e-8f) continue;
                spine[k] += new Vector3(N() * DriftSpine, N() * DriftSpine, N() * DriftGirth);
            }
            Touch();
        }

        /// <summary>The average shape of a group of animals, of whom only `carriers` have one (the other total - carriers.Count
        /// count as plain). Null if it comes out plain.</summary>
        public static CreatureBlueprint Mean(List<CreatureBlueprint> carriers, int total)
        {
            if (carriers.Count == 0 || total <= 0) return null;
            var b = new CreatureBlueprint();
            float w = 1f / Mathf.Max(total, carriers.Count);
            for (int i = 0; i < b.bend.Length; i++)
            {
                // the normalised sum of the turns (plain ones are identity), all on identity's side
                var sum = new Vector4(0, 0, 0, (total - carriers.Count) * w);
                foreach (var cb in carriers)
                {
                    var q = cb.bend[i]; if (q.w < 0) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    sum += new Vector4(q.x, q.y, q.z, q.w) * w;
                }
                sum = sum.sqrMagnitude > 1e-12f ? sum.normalized : new Vector4(0, 0, 0, 1);
                b.bend[i] = new Quaternion(sum.x, sum.y, sum.z, sum.w);
            }
            for (int c = 0; c < b.rootSide.Length; c++) b.rootSide[c] = 0f;
            foreach (var cb in carriers)
            {
                for (int c = 0; c < b.rootSide.Length; c++) b.rootSide[c] += cb.rootSide[c];
                for (int c = 0; c < b.rootFree.Length; c++) b.rootFree[c] += cb.rootFree[c] * w;
                for (int k = 0; k < SpineK; k++) b.spine[k] += cb.spine[k] * w;
            }
            for (int c = 0; c < b.rootSide.Length; c++) b.rootSide[c] = b.rootSide[c] < 0 ? -1f : 1f;
            b.Touch();
            return b.Neutral ? null : b;
        }

        /// <summary>How far apart two shapes are (degrees of bend, plus spine moves as degrees' worth), for deciding when an
        /// average has moved enough to rebuild a body.</summary>
        public static float Distance(CreatureBlueprint a, CreatureBlueprint b)
        {
            float d = 0;
            for (int i = 0; i < LimbChains.MAXC * LimbChains.MAXS; i++)
                d = Mathf.Max(d, Quaternion.Angle(a != null ? a.bend[i] : Quaternion.identity, b != null ? b.bend[i] : Quaternion.identity));
            for (int k = 0; k < SpineK; k++)
                d = Mathf.Max(d, 300f * ((a != null ? a.spine[k] : Vector3.zero) - (b != null ? b.spine[k] : Vector3.zero)).magnitude);
            for (int c = 0; c < LimbChains.MAXC; c++)
                if ((a != null && a.RootFree(c)) != (b != null && b.RootFree(c))) d = Mathf.Max(d, 90f);
            return d;
        }
    }
}
