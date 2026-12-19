using System;
using System.Collections.Generic;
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
            public int grow;     // a limb the base hasn't, grown by the design: 0 none, else the feature it grew as (Features)
            public bool drop;    // the base's limb taken away (a feature removed: its horns, its tail)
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
        // the features (Features): genes set outright (NaN: as the base has it): the part genes (ears, frill, the back's
        // row...) cost, the form genes (the mouth's style, the horns' and the row's shapes, the crest) are free
        public readonly double[] feat = NewFeat();
        public int paidFeat;                       // points already spent on features
        public static double[] NewFeat() { var f = new double[SimKernel.NG]; for (int q = 0; q < f.Length; q++) f[q] = double.NaN; return f; }

        /// <summary>Start over from this body: no changes.</summary>
        public void Reset(ref SimKernel k, int slot, CreatureBlueprint own)
        {
            baseShape = own != null ? own.Clone() : new CreatureBlueprint();
            shape = baseShape.Clone(); shape.line = true; paidSpine = 0; paidFeat = 0;
            for (int q = 0; q < feat.Length; q++) feat[q] = double.NaN;
            parentId = k.ids[slot];
            for (int q = 0; q < SimKernel.NG; q++) baseRow[q] = k.genes[slot * SimKernel.NG + q];
            for (int c = 0; c < LimbChains.MAXC; c++) { edits[c] = Neutral(c); paid[c] = 0; }
            born = 0;
        }

        public Edit Neutral(int c)
        {
            int o = LimbChains.Off(c);
            var e = new Edit { dn = 0, lenMul = 1, radMul = 1, u = baseRow[o + LimbChains.U], th = baseRow[o + LimbChains.TH], tip = new double[5], grow = 0, drop = false,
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

        public int BaseSegments(int c) => BaseSegments(baseRow, c);
        static int BaseSegments(double[] row, int c) => (int)Math.Max(0, Math.Min(LimbChains.MAXS, Math.Floor(row[LimbChains.Off(c)] + 0.5)));
        /// <summary>Does the base body have limb c?</summary>
        public bool Present(int c) => BaseSegments(c) > 0;
        /// <summary>Does the design have limb c (the base's, not taken away, or one it grew)?</summary>
        public bool Has(int c, in Edit e) => Present(c) ? !e.drop : e.grow > 0;

        /// <summary>Chain c's 21 genes as the design has them (from the base and the edit).</summary>
        public void Compose(int c, in Edit e, double[] outRow)
        {
            int o = LimbChains.Off(c);
            Array.Copy(baseRow, o, outRow, o, LimbChains.PER);
            int nb = BaseSegments(c);
            if (e.drop) { for (int f = 0; f < LimbChains.PER; f++) outRow[o + f] = 0; return; }
            if (nb == 0)
            {
                if (e.grow <= 0) return;
                Template(e.grow, outRow, o, baseRow[SimTables.G_SIZE]);
                nb = BaseSegments(outRow, c);
            }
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
        public double[] Designed(Edit[] es, double[] outRow = null, double[] f = null)
        {
            outRow ??= new double[SimKernel.NG];
            f ??= feat;
            Array.Copy(baseRow, outRow, SimKernel.NG);
            for (int q = 0; q < SimKernel.NG; q++) if (!double.IsNaN(f[q])) outRow[q] = f[q];
            for (int c = 0; c < LimbChains.MAXC; c++) Compose(c, es[c], outRow);
            LimbChains.MirrorsManaged(outRow);
            return outRow;
        }

        readonly double[] tmp = new double[SimKernel.NG];

        /// <summary>The price of limb c's edit (points, rounded up; 0 if nothing changed). Only its genes' effect on what
        /// it can do: the shape sh (its bends) is free, creativity costs nothing.</summary>
        public int Cost(int c, in Edit e, CreatureBlueprint sh = null)
        {
            if (!Present(c) || e.drop) return 0;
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
        public bool Changed(int c) => Present(c) ? edits[c].drop || GenePrice(c, edits[c]) >= 0.02 : edits[c].grow > 0;
        public bool ShapeChanged => CreatureBlueprint.Distance(shape, baseShape) > 0.5f;
        public bool FeatChanged { get { for (int q = 0; q < feat.Length; q++) if (!double.IsNaN(feat[q]) && Math.Abs(feat[q] - baseRow[q]) > 1e-4) return true; return false; } }
        public bool AnyChange { get { if (ShapeChanged || FeatChanged) return true; for (int c = 0; c < LimbChains.MAXC; c++) if (Changed(c)) return true; return false; } }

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
                if (!Changed(c) || edits[c].drop || edits[c].grow > 0) continue;   // (a limb grown or taken away: only by Remake)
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

        // ------------------------------------------------------------ features: what the body carries, added and taken away
        // Three sorts. Limbs (horns, feelers, a tail): a limb chain grown in a free slot from a template, or the base's
        // taken away. Parts (ears, frill, eye stalks, the back's row, fins, wings, shell, glow): a part gene (its size;
        // shown from CreatureBuilder.PartShow up), which the sim reads (mass, upkeep, what it's for), so it costs. Form
        // (the mouth, the crest, and every feature's style): the neutral form genes (SimTables.FORM), looks only, free.
        public const int F_MOUTH = 0, F_HORNS = 1, F_FEELERS = 2, F_CREST = 3, F_EARS = 4, F_FRILL = 5, F_STALKS = 6, F_ROW = 7,
                         F_TAIL = 8, F_FINS = 9, F_WINGS = 10, F_SHELL = 11, F_GLOW = 12, NFeat = 13;
        public static readonly string[] Features = { "Mouth", "Horns", "Feelers", "Crest", "Ears", "Frill", "Eye stalks", "Back row", "Tail", "Fins", "Wings", "Shell", "Glow" };
        public static readonly string[] FeatureAbout = { "its look is yours: free", "pierce: a weapon on the head", "feel: find food and others beyond the eyes",
            "a bony ridge on the skull: free", "hear: danger heard sooner", "a show round the neck", "see further round",
            "spines, plates or a sail along the back", "balance, a fly whisk", "swim", "fly, with a light enough body", "armour against bites", "a light of its own" };
        static readonly string[] PartOf = { null, null, null, null, "ears", "frill", "eye_stalks", "spikes", null, "fins", "wings", "shell", "glow" };
        static readonly double[] PartAdd = { 0, 0, 0, 0, 0.6, 0.6, 0.6, 0.7, 0, 0.6, 0.9, 0.6, 0.6 };
        public static bool IsLimb(int f) => f == F_HORNS || f == F_FEELERS || f == F_TAIL;
        public static bool Removable(int f) => f != F_MOUTH;
        public static bool Sizable(int f) => f != F_MOUTH;

        // styles: each a set of form-gene targets (the drawn value, after the lineage's taste: CreatureForm.Offset)
        public static readonly string[][] Styles = {
            new[] { "muzzle", "long snout", "flat face", "beak", "hooked beak", "heavy jaw" }, new[] { "straight", "curled", "blades", "antlers" },
            null, null, null, new[] { "spines", "shield" }, null, new[] { "spikes", "plates", "sail", "many small", "hooked" }, null, null, null, null, null };
        static readonly string[][] StyleGenes = {
            new[] { "snout", "skull_len", "hook", "jaw", "keratin" }, new[] { "horn_curl", "horn_flat", "horn_branch" }, null, null, null, new[] { "frill_web" },
            null, new[] { "row_flat", "row_web", "row_count", "row_curl" }, null, null, null, null, null };
        static readonly double[][][] StyleAt = {
            new[] { new[] { 0.0, 0.0, 0.0, 0.0, -0.5 }, new[] { 0.9, 0.5, 0.1, 0.0, -0.5 }, new[] { -0.9, -0.5, 0.0, 0.0, -0.5 },
                    new[] { 0.4, 0.0, 0.0, -0.2, 1.0 }, new[] { 0.4, 0.0, 0.9, -0.2, 1.0 }, new[] { 0.2, 0.0, 0.0, 0.9, -0.5 } },
            new[] { new[] { -0.9, -0.5, -0.5 }, new[] { 0.9, -0.5, -0.5 }, new[] { -0.2, 0.9, -0.5 }, new[] { -0.3, -0.5, 0.9 } },
            null, null, null, new[] { new[] { -0.9 }, new[] { 0.9 } }, null,
            new[] { new[] { -0.5, -0.5, 0.0, 0.0 }, new[] { 0.9, -0.5, -0.3, 0.0 }, new[] { 0.0, 0.95, 0.2, 0.0 }, new[] { -0.5, -0.5, 0.9, 0.0 }, new[] { -0.5, -0.5, -0.2, 0.9 } },
            null, null, null, null, null };
        const double CrestOn = 0.7, CrestOff = -0.5;

        // ---- pricing of features (points)
        public const double P_PART = 3.0;     // per unit of a part gene changed (x its upkeep against a typical part's)
        public const double P_GROW = 1.0;     // a limb grown: this, plus its size and its tip
        public const double P_GROW_SIZE = 2.0, P_GROW_TIP = 2.0;

        /// <summary>The limb template a feature grows as (in a free chain slot o of row), for a body of this size
        /// (after LimbChains.FromLegacy's horns, antennae and tail).</summary>
        static void Template(int f, double[] row, int o, double size)
        {
            for (int q = 0; q < LimbChains.PER; q++) row[o + q] = 0;
            switch (f)
            {
                case F_HORNS:
                    row[o + LimbChains.N] = 2; row[o + LimbChains.U] = 0.95; row[o + LimbChains.TH] = 0.85; row[o + LimbChains.PAIR] = 1;
                    row[o + LimbChains.LEN] = 0.3; row[o + LimbChains.LEN + 1] = 0.25; row[o + LimbChains.RAD] = 0.09; row[o + LimbChains.RAD + 1] = 0.06;
                    row[o + LimbChains.PIERCE] = 0.9; break;
                case F_FEELERS:
                    row[o + LimbChains.N] = 3; row[o + LimbChains.U] = 0.97; row[o + LimbChains.TH] = 0.9; row[o + LimbChains.PAIR] = 1;
                    for (int s = 0; s < 3; s++) { row[o + LimbChains.LEN + s] = 0.12; row[o + LimbChains.RAD + s] = 0.03; }
                    row[o + LimbChains.SENSE] = 0.9; break;
                default:  // tail
                    row[o + LimbChains.N] = 5; row[o + LimbChains.U] = 0.0; row[o + LimbChains.TH] = 0.5; row[o + LimbChains.PAIR] = 0;
                    for (int s = 0; s < 5; s++) { row[o + LimbChains.LEN + s] = 0.22; row[o + LimbChains.RAD + s] = 0.11 * size * Math.Pow(0.78, s); }
                    break;
            }
        }

        /// <summary>Which limb feature chain c of a genome is (F_HORNS, F_FEELERS, F_TAIL), or -1 (a leg, an arm, a trunk,
        /// none): its role as the sim reads it (LimbChains.Measure) and its tip.</summary>
        public static unsafe int LimbFeature(double[] row, int c)
        {
            LimbChains.Geom g;
            fixed (double* p = row) g = LimbChains.Measure(p + LimbChains.Off(c), row[SimTables.G_SIZE]);
            if (!g.Present) return -1;
            if (g.tailW > 0.5) return F_TAIL;
            if (g.headW <= 0.5) return -1;
            if (g.pierce > 0.2 && g.pierce >= Math.Max(g.grip, g.sense)) return F_HORNS;
            return g.sense > 0.2 && g.sense > g.grip ? F_FEELERS : -1;
        }

        static double Eff(string gene, double v, int seed)
        {
            double x = Clamp(v + CreatureForm.Offset(gene, seed), -1, 1);
            return gene == "crest" || gene == "cheek" || gene == "keratin" || gene == "row_flat" || gene == "row_web" || gene == "horn_flat" || gene == "horn_branch" ? Math.Max(0, x) : x;
        }
        /// <summary>The gene value that draws as `target` for this lineage (its taste taken off).</summary>
        static double ForLook(string gene, double target, int seed) => Clamp(target - CreatureForm.Offset(gene, seed), -1, 1);

        /// <summary>Does the designed genome row carry feature f?</summary>
        public static bool HasFeature(double[] row, int f, int seed)
        {
            if (f == F_MOUTH) return true;
            if (IsLimb(f)) { for (int c = 0; c < LimbChains.MAXC; c++) if (LimbFeature(row, c) == f) return true; return false; }
            if (f == F_CREST) return Eff("crest", row[SimTables.G["crest"]], seed) > 0.35;
            return row[SimTables.G[PartOf[f]]] >= CreatureBuilder.PartShow;
        }

        /// <summary>The style of feature f the row is nearest (-1: it has none).</summary>
        public static int StyleOf(double[] row, int f, int seed)
        {
            var st = StyleAt[f]; if (st == null) return -1;
            var gs = StyleGenes[f]; int best = -1; double bd = 1e9;
            for (int s = 0; s < st.Length; s++)
            {
                double d = 0;
                for (int i = 0; i < gs.Length; i++) { double e = Eff(gs[i], row[SimTables.G[gs[i]]], seed), t = Eff(gs[i], ForLook(gs[i], st[s][i], seed), seed); d += (e - t) * (e - t); }
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        /// <summary>Add feature f to a draft (es, f), its row as drawn now. False if there's no room (every limb slot full).</summary>
        public bool AddFeature(int f, Edit[] es, double[] ft, double[] row, int seed)
        {
            if (IsLimb(f))
            {
                for (int c = 0; c < LimbChains.MAXC; c++)                 // one of the base's, taken away: back
                    if (Present(c) && es[c].drop && LimbFeature(baseRow, c) == f) { es[c].drop = false; return true; }
                for (int c = 0; c < LimbChains.MAXC; c++)
                    if (!Present(c) && es[c].grow <= 0)
                    {
                        var e = Neutral(c); e.grow = f;
                        var tmp = new double[SimKernel.NG];
                        int o = LimbChains.Off(c);
                        Template(f, tmp, o, baseRow[SimTables.G_SIZE]);
                        e.u = tmp[o + LimbChains.U]; e.th = tmp[o + LimbChains.TH];
                        for (int t = 0; t < 5; t++) e.tip[t] = tmp[o + LimbChains.GRIP + t];
                        es[c] = e; return true;
                    }
                return false;
            }
            if (f == F_CREST) { ft[SimTables.G["crest"]] = ForLook("crest", CrestOn, seed); return true; }
            if (f == F_MOUTH) return true;
            int q = SimTables.G[PartOf[f]];
            ft[q] = Math.Max(baseRow[q], PartAdd[f]);
            return true;
        }

        public void RemoveFeature(int f, Edit[] es, double[] ft, double[] row, int seed)
        {
            if (IsLimb(f))
            {
                for (int c = 0; c < LimbChains.MAXC; c++)
                {
                    if (LimbFeature(row, c) != f) continue;
                    if (Present(c)) es[c].drop = true; else es[c] = Neutral(c);
                }
                return;
            }
            if (f == F_CREST) { ft[SimTables.G["crest"]] = ForLook("crest", CrestOff, seed); return; }
            if (f == F_MOUTH) return;
            ft[SimTables.G[PartOf[f]]] = 0;
        }

        /// <summary>Feature f bigger (steps > 0) or smaller.</summary>
        public void SizeFeature(int f, float steps, Edit[] es, double[] ft, double[] row, int seed)
        {
            if (IsLimb(f))
            {
                for (int c = 0; c < LimbChains.MAXC; c++)
                {
                    if (LimbFeature(row, c) != f || !Has(c, es[c])) continue;
                    var e = es[c].Clone();
                    e.lenMul = Math.Round(Clamp(e.lenMul * (1 + 0.08 * steps), 0.3, Math.Max(1.0, MaxLenMul(c))), 3);
                    e.radMul = Math.Round(Clamp(e.radMul * (1 + 0.05 * steps), MIN_MUL, MAX_MUL), 3);
                    es[c] = e;
                }
                return;
            }
            if (f == F_CREST) { int qc = SimTables.G["crest"]; ft[qc] = Clamp(row[qc] + 0.1 * steps, -1, 1); return; }
            if (f == F_MOUTH) return;
            int q = SimTables.G[PartOf[f]];
            ft[q] = Math.Round(Clamp(row[q] + 0.1 * steps, CreatureBuilder.PartShow, 2.0), 2);
        }

        /// <summary>Feature f in style s: its form genes set to look like it (free).</summary>
        public static void SetStyle(int f, int s, double[] ft, int seed)
        {
            var gs = StyleGenes[f]; if (gs == null || s < 0 || s >= StyleAt[f].Length) return;
            for (int i = 0; i < gs.Length; i++) ft[SimTables.G[gs[i]]] = ForLook(gs[i], StyleAt[f][s][i], seed);
        }

        /// <summary>The price of a draft's features (points, rounded up): limbs grown (by their size and tip) and part genes
        /// changed (by their upkeep). Taking away is free; looks (form genes) are free.</summary>
        public int FeatureCost(Edit[] es, double[] ft)
        {
            double p = 0;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                if (Present(c) || es[c].grow <= 0) continue;
                Array.Copy(baseRow, tmp, SimKernel.NG);
                Compose(c, es[c], tmp);
                int o = LimbChains.Off(c); double l = 0, r = 0, t = 0;
                for (int s = 0; s < LimbChains.MAXS; s++) { l += tmp[o + LimbChains.LEN + s]; r += tmp[o + LimbChains.RAD + s]; }
                for (int k = 0; k < 5; k++) t += tmp[o + LimbChains.GRIP + k];
                p += P_GROW + P_GROW_SIZE * (l / LimbChains.LEN_MAX + r / LimbChains.RAD_MAX) + P_GROW_TIP * t;
            }
            foreach (var part in SimTables.PARTS)
            {
                int q = SimTables.G[part.name];
                if (double.IsNaN(ft[q])) continue;
                double up = Clamp(part.upkeep / 0.004, 0.5, 2.0);
                double d = ft[q] - baseRow[q];
                if (d > 0) p += P_PART * d * up;                    // growing a part costs; shrinking or losing it doesn't
            }
            return p < 0.02 ? 0 : (int)Math.Ceiling(p - 1e-6);
        }
        public int FeatOwed => Math.Max(0, FeatureCost(edits, feat) - paidFeat);

        /// <summary>A saved animal (its genome row, already in this lineage's taste: CreatureCodec.GenesFor) as a draft on
        /// this base: each limb chain as an edit (segments added or dropped, each segment's length and thickness, socket,
        /// tip; a limb the base hasn't grown from the nearest template, one it has and the save hasn't taken away), and its
        /// features and colour set outright. Priced like any edit when the studio closes. What a chain carries besides
        /// (its pairing) stays the base's, and the genes the studio doesn't touch (size, diet, gut...) stay yours.</summary>
        public void DraftFrom(double[] row, Edit[] es, double[] ft)
        {
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                int o = LimbChains.Off(c);
                int nl = BaseSegments(row, c), nb = BaseSegments(c);
                var e = Neutral(c);
                if (nl == 0) { if (nb > 0) e.drop = true; es[c] = e; continue; }
                var start = new double[SimKernel.NG];
                Array.Copy(baseRow, start, SimKernel.NG);
                if (nb == 0)
                {   // grown: from the template nearest what it is (a head limb's pierce or sense, else paired or a tail)
                    int lf = LimbFeature(row, c);
                    e.grow = lf > 0 ? lf : row[o + LimbChains.PAIR] >= 0.5 ? F_HORNS : F_TAIL;
                    Template(e.grow, start, o, baseRow[SimTables.G_SIZE]);
                    nb = BaseSegments(start, c);
                }
                e.dn = nl - nb;
                double l0 = 0.1, r0 = 0.05;
                for (int s = 0; s < LimbChains.MAXS; s++)
                {
                    if (s < nb) { l0 = start[o + LimbChains.LEN + s]; r0 = start[o + LimbChains.RAD + s]; }
                    else { l0 *= 0.9; r0 *= 0.9; }                  // as Compose extends a limb
                    if (s >= nl) continue;
                    e.segLen[s] = row[o + LimbChains.LEN + s] / Math.Max(1e-4, l0);
                    e.segRad[s] = row[o + LimbChains.RAD + s] / Math.Max(1e-4, r0);
                }
                e.u = row[o + LimbChains.U]; e.th = row[o + LimbChains.TH];
                for (int t = 0; t < 5; t++) e.tip[t] = row[o + LimbChains.GRIP + t];
                es[c] = e;
            }
            for (int q = 0; q < ft.Length; q++) ft[q] = double.NaN;
            void Set(int q) { if (Math.Abs(row[q] - baseRow[q]) > 1e-6) ft[q] = row[q]; }
            foreach (int q in FeatureGenes) Set(q);
            for (int q = 12; q < 15; q++) Set(q);                  // colour: looks, free
        }

        /// <summary>The genes the design sets outright (for SimRun.Remake to write besides the chains).</summary>
        public List<int> FeatTouched()
        {
            var l = new List<int>();
            for (int q = 0; q < feat.Length; q++) if (!double.IsNaN(feat[q])) l.Add(q);
            return l;
        }

        /// <summary>The genes a young of yours takes from you exactly, besides its limbs: the visible parts and the form.</summary>
        public static readonly int[] FeatureGenes = BuildFeatureGenes();
        static int[] BuildFeatureGenes()
        {
            var l = new List<int>();
            foreach (var n in PartOf) if (n != null) l.Add(SimTables.G[n]);
            for (int q = SimTables.FORM_BASE; q < SimTables.FORM_END; q++) l.Add(q);
            return l.ToArray();
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
