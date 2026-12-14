using System;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Live play: the player's design, made in the den's creator (EvoReplayDirector.Creator): a set of changes to
    /// the limb chains of whoever you are now (the base). When the creator closes on a changed design it is paid for and
    /// you are remade in it at once (EvoPossession.Remake): the old body dies, a new one built to the design takes its
    /// place, and the design starts over from that body, whose young inherit it (with the sim's random variation on top).
    /// Each limb pays for its changes from its own level (EvoLimbLevels), by how far its stats move from the base: a little
    /// longer is cheap, a new kind of tip is dear. Only what changes what the body can do costs: the shape (bends, the
    /// spine: CreatureBlueprint) is free, and moving a limb's root costs only as far as it changes the limb's role (a leg
    /// becoming more of an arm, a forelimb that can dig), never for where on the body it sits.
    /// (ApplyTo: the older path, a design handed to the maker's newborns and paid at the first, for a design left unmade.)</summary>
    public sealed class EvoCreatorDesign
    {
        // ---- pricing (points), one place for tuning
        public const double P_LEN = 6.0;    // per LEN_MAX of total segment length changed
        public const double P_RAD = 6.0;    // per RAD_MAX of total segment radius changed
        public const double P_MOVE = 3.0;   // per unit of role weight a moved root shifts (RoleShift: leg/tail/head/arm, the digging forelimb)
        public const double P_TIP = 4.0;    // per unit of tip values changed (sum over the five)
        public const double P_SEG = 2.0;    // per segment added or taken away
        public const double MIN_MUL = 0.5, MAX_MUL = 1.6;      // how far one design can scale a limb

        /// <summary>One limb's change: segments added (+) or dropped (-), length and thickness scale (whole limb, and each
        /// segment on top), socket, tip.</summary>
        public struct Edit
        {
            public int dn; public double lenMul, radMul, u, th; public double[] tip;   // tip: grip, pierce, blunt, sense, traction
            public double[] segLen, segRad;                                          // per segment, on top of lenMul / radMul
            public Edit Clone() { var e = this; e.tip = (double[])tip.Clone(); e.segLen = (double[])segLen.Clone(); e.segRad = (double[])segRad.Clone(); return e; }
        }

        public long parentId = -1;                 // whose young get it (the body it was drawn on)
        public readonly double[] baseRow = new double[SimKernel.NG];   // that body's genome (SimTables order)
        public readonly Edit[] edits = new Edit[LimbChains.MAXC];
        public readonly int[] paid = new int[LimbChains.MAXC];         // points already spent on this design, per limb
        public int born;                           // young born with it so far
        public bool HasBase => parentId >= 0;
        // the custom shape (looks only, CreatureBlueprint): the base body's own (inherited) and the design's; the young of
        // the design's maker are born with the design's in full (EvoPossession)
        public CreatureBlueprint baseShape = new CreatureBlueprint(), shape = new CreatureBlueprint { line = true };
        public int paidSpine;                      // points already spent on the spine's shape

        /// <summary>Start over from this body: no changes.</summary>
        public void Reset(ref SimKernel k, int slot, CreatureBlueprint own)
        {
            baseShape = own != null ? own.Clone() : new CreatureBlueprint();
            shape = baseShape.Clone(); shape.line = true; paidSpine = 0;
            parentId = k.ids[slot];
            for (int q = 0; q < SimKernel.NG; q++) baseRow[q] = k.genes[slot * SimKernel.NG + q];
            for (int c = 0; c < LimbChains.MAXC; c++) { edits[c] = Neutral(c); paid[c] = 0; }
            born = 0;
        }

        public Edit Neutral(int c)
        {
            int o = LimbChains.Off(c);
            var e = new Edit { dn = 0, lenMul = 1, radMul = 1, u = baseRow[o + LimbChains.U], th = baseRow[o + LimbChains.TH], tip = new double[5],
                               segLen = new double[LimbChains.MAXS], segRad = new double[LimbChains.MAXS] };
            for (int s = 0; s < LimbChains.MAXS; s++) { e.segLen[s] = 1; e.segRad[s] = 1; }
            for (int t = 0; t < 5; t++) e.tip[t] = baseRow[o + LimbChains.GRIP + t];
            return e;
        }

        /// <summary>How far one segment's length can be scaled before its gene hits its bounds (0.02 .. LEN_MAX).</summary>
        public double MaxSegLen(int c, int s, double lenMul) => LimbChains.LEN_MAX / Math.Max(1e-4, SegBase(c, s) * lenMul);
        public double MinSegLen(int c, int s, double lenMul) => 0.02 / Math.Max(1e-4, SegBase(c, s) * lenMul);
        /// <summary>... and the whole limb (its longest segment reaching LEN_MAX).</summary>
        public double MaxLenMul(int c)
        {
            double m = 0; for (int s = 0; s < LimbChains.MAXS; s++) m = Math.Max(m, SegBase(c, s));
            return m > 1e-4 ? LimbChains.LEN_MAX / m : MAX_MUL;
        }
        /// <summary>Segment s's base length (a segment the design adds: 0.9 of the one before, as Compose makes it).</summary>
        double SegBase(int c, int s)
        {
            int o = LimbChains.Off(c), nb = BaseSegments(c);
            if (nb == 0) return 0.1;
            double l = baseRow[o + LimbChains.LEN + Math.Min(s, nb - 1)];
            for (int q = nb; q <= s; q++) l *= 0.9;
            return l;
        }

        public int BaseSegments(int c) => (int)Math.Max(0, Math.Min(LimbChains.MAXS, Math.Floor(baseRow[LimbChains.Off(c)] + 0.5)));
        public bool Present(int c) => BaseSegments(c) > 0;

        /// <summary>Chain c's 21 genes as the design has them (from the base and the edit).</summary>
        public void Compose(int c, in Edit e, double[] outRow)
        {
            int o = LimbChains.Off(c);
            Array.Copy(baseRow, o, outRow, o, LimbChains.PER);
            int nb = BaseSegments(c);
            if (nb == 0) return;
            int n = Math.Max(1, Math.Min(LimbChains.MAXS, nb + e.dn));
            for (int s = nb; s < n; s++)                       // a new segment: a little smaller than the one before
            {
                outRow[o + LimbChains.LEN + s] = 0.9 * outRow[o + LimbChains.LEN + s - 1];
                outRow[o + LimbChains.RAD + s] = 0.9 * outRow[o + LimbChains.RAD + s - 1];
            }
            for (int s = 0; s < LimbChains.MAXS; s++)
            {
                if (s < n)
                {
                    outRow[o + LimbChains.LEN + s] = Clamp(outRow[o + LimbChains.LEN + s] * e.lenMul * e.segLen[s], 0.02, LimbChains.LEN_MAX);
                    outRow[o + LimbChains.RAD + s] = Clamp(outRow[o + LimbChains.RAD + s] * e.radMul * e.segRad[s], 1.5 * LimbChains.RAD_LOSE, LimbChains.RAD_MAX);
                }
                else { outRow[o + LimbChains.LEN + s] = 0; outRow[o + LimbChains.RAD + s] = 0; }
            }
            outRow[o + LimbChains.N] = n;
            outRow[o + LimbChains.U] = Clamp(e.u, 0, 1);
            outRow[o + LimbChains.TH] = Clamp(e.th, 0, 1);
            for (int t = 0; t < 5; t++) outRow[o + LimbChains.GRIP + t] = Clamp(e.tip[t], 0, 1);
        }

        /// <summary>The whole designed genome (SimTables order), with its mirror genes worked out (for the preview).</summary>
        public double[] Designed(Edit[] es, double[] outRow = null)
        {
            outRow ??= new double[SimKernel.NG];
            Array.Copy(baseRow, outRow, SimKernel.NG);
            for (int c = 0; c < LimbChains.MAXC; c++) Compose(c, es[c], outRow);
            LimbChains.MirrorsManaged(outRow);
            return outRow;
        }

        readonly double[] tmp = new double[SimKernel.NG];

        /// <summary>The price of limb c's edit (points, rounded up; 0 if nothing changed). Only its genes' effect on what
        /// it can do: the shape sh (its bends) is free, creativity costs nothing.</summary>
        public int Cost(int c, in Edit e, CreatureBlueprint sh = null)
        {
            if (!Present(c)) return 0;
            double p = GenePrice(c, e);
            return p < 0.02 ? 0 : (int)Math.Ceiling(p - 1e-6);
        }

        /// <summary>The price of a spine shape: nothing (looks only). Kept so a design paid for before still settles.</summary>
        public int SpineCost(CreatureBlueprint sh) => 0;

        public int SpineOwed => Math.Max(0, SpineCost(shape) - paidSpine);

        /// <summary>The genes' part of the price of limb c's edit (points, unrounded).</summary>
        double GenePrice(int c, in Edit e)
        {
            if (!Present(c)) return 0;
            Array.Copy(baseRow, tmp, SimKernel.NG);
            Compose(c, e, tmp);
            int o = LimbChains.Off(c);
            double p = 0;
            for (int s = 0; s < LimbChains.MAXS; s++)
            {
                p += P_LEN * Math.Abs(tmp[o + LimbChains.LEN + s] - baseRow[o + LimbChains.LEN + s]) / LimbChains.LEN_MAX;
                p += P_RAD * Math.Abs(tmp[o + LimbChains.RAD + s] - baseRow[o + LimbChains.RAD + s]) / LimbChains.RAD_MAX;
            }
            p += P_MOVE * RoleShift(c, tmp);
            for (int t = 0; t < 5; t++) p += P_TIP * Math.Abs(tmp[o + LimbChains.GRIP + t] - baseRow[o + LimbChains.GRIP + t]);
            p += P_SEG * Math.Abs(tmp[o + LimbChains.N] - baseRow[o + LimbChains.N]);
            return p;
        }

        /// <summary>How far a moved root changes what the limb is for, as the sim reads it (LimbChains.Measure): its role
        /// weights (leg, tail, head, arm) and the forelimb's digging and reach band (SimKernel derived stats: u past 0.6).
        /// A root slid anywhere within its role costs nothing. Measured with the moved limb's own lengths, against the
        /// same lengths at the old socket, so a longer leg isn't charged twice.</summary>
        unsafe double RoleShift(int c, double[] row)
        {
            int o = LimbChains.Off(c);
            double u0 = baseRow[o + LimbChains.U], th0 = baseRow[o + LimbChains.TH];
            if (Math.Abs(row[o + LimbChains.U] - u0) < 1e-6 && Math.Abs(row[o + LimbChains.TH] - th0) < 1e-6) return 0;
            double size = SimTables.G.TryGetValue("size", out int si) ? row[si] : 1.0;
            LimbChains.Geom a, b;
            fixed (double* p = row) a = LimbChains.Measure(p + o, size);
            double u1 = row[o + LimbChains.U], th1 = row[o + LimbChains.TH];
            row[o + LimbChains.U] = u0; row[o + LimbChains.TH] = th0;
            fixed (double* p = row) b = LimbChains.Measure(p + o, size);
            row[o + LimbChains.U] = u1; row[o + LimbChains.TH] = th1;
            static double Dig(in LimbChains.Geom g) => Clamp((g.u - 0.6) / 0.15, 0, 1);
            return Math.Abs(a.legW - b.legW) + Math.Abs(a.tailW - b.tailW) + Math.Abs(a.headW - b.headW) + Math.Abs(a.armW - b.armW)
                 + Math.Abs(Dig(a) - Dig(b));
        }

        /// <summary>What limb c's current edit still owes (beyond what was already paid for this design).</summary>
        public int Owed(int c) => Math.Max(0, Cost(c, edits[c], shape) - paid[c]);

        /// <summary>Does limb c's edit change its genes (not just its look)?</summary>
        public bool Changed(int c) => Present(c) && GenePrice(c, edits[c]) >= 0.02;
        public bool ShapeChanged => CreatureBlueprint.Distance(shape, baseShape) > 0.5f;
        public bool AnyChange { get { if (ShapeChanged) return true; for (int c = 0; c < LimbChains.MAXC; c++) if (Changed(c)) return true; return false; } }

        /// <summary>A newborn (slot) of the design's maker: add the design's changes to its own chains. Returns true if
        /// it changed anything (the caller pays what's owed on the first one).</summary>
        public bool ApplyTo(ref SimKernel k, int slot, bool parentChecked = false)
        {
            if (parentId < 0 || (!parentChecked && k.parent[slot] != parentId) || !AnyChange) return false;
            if (ShapeChanged) { born++; ApplyGenes(ref k, slot); return true; }
            bool any = ApplyGenes(ref k, slot);
            if (any) born++;
            return any;
        }

        bool ApplyGenes(ref SimKernel k, int slot)
        {
            int gi = slot * SimKernel.NG;
            bool any = false;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                if (!Changed(c)) continue;
                int o = LimbChains.Off(c);
                int nYoung = (int)Math.Floor(k.genes[gi + o] + 0.5);
                if (nYoung <= 0) continue;                        // the young lost this limb (or got its other parent's none)
                Array.Copy(baseRow, tmp, SimKernel.NG);
                Compose(c, edits[c], tmp);
                for (int f = 0; f < LimbChains.PER; f++)
                {
                    int q = o + f;
                    double v = k.genes[gi + q] + (tmp[q] - baseRow[q]);
                    k.genes[gi + q] = Clamp(v, k.lo[q], k.hi[q]);
                }
                int n = (int)Math.Max(1, Math.Min(LimbChains.MAXS, Math.Floor(k.genes[gi + o] + 0.5)));
                k.genes[gi + o] = n;
                for (int s = 0; s < LimbChains.MAXS; s++)
                {
                    int ql = gi + o + LimbChains.LEN + s, qr = gi + o + LimbChains.RAD + s;
                    if (s >= n) { k.genes[ql] = 0; k.genes[qr] = 0; continue; }
                    if (k.genes[ql] < 0.02) k.genes[ql] = 0.02;
                    if (k.genes[qr] < 1.5 * LimbChains.RAD_LOSE) k.genes[qr] = 1.5 * LimbChains.RAD_LOSE;
                }
                any = true;
            }
            return any;
        }

        // ---- tip kinds: the creator offers these as "change the end of the limb"
        public static readonly string[] TipKinds = { "Hand", "Claw", "Club", "Feeler", "Foot" };
        public static readonly string[] TipAbout = { "grips: holds prey, opens nuts", "pierces: bites deeper, cuts shells", "smashes: cracks shells, digs",
                                                     "feels: finds food and others beyond the eyes", "grips the ground: faster, climbs" };

        /// <summary>A tip turned into kind t (index into TipKinds, same order as the tip genes) at this strength: that value
        /// up, the others mostly gone.</summary>
        public static void SetTipKind(double[] tip, double[] baseTip, int t, double strength)
        {
            for (int i = 0; i < 5; i++) tip[i] = i == t ? strength : Math.Min(baseTip[i], 0.08);
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
