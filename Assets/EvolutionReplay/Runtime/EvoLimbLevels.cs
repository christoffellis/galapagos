using System;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: each of your line's limbs (chain slot 0..5) earns experience from what you do with it, and its
    /// level buys changes to it in the den's creator (EvoCreatorDesign). The sim only knows whole-body totals (walking
    /// speed, bite strength, reach...), so each thing you did is credited to the limbs in proportion to how much each one
    /// gives that total (the same terms as SimKernel.Derived): walking to the legs by length and traction, biting to the
    /// weapons, holding prey and opening nuts to the gripping limbs, eating out of reach to the longest front limb, finding
    /// things beyond your eyes to the feelers, smashing nests to the digging limbs.
    /// Levels belong to the bloodline: they carry over to heirs (slots line up from parent to young). Points spent stay
    /// spent; a design that never reached a newborn is refunded (EvoCreatorDesign).</summary>
    public sealed class EvoLimbLevels
    {
        // ---- tuning (one place, for after the user's notes)
        /// <summary>Experience for level n is XP_K * n^2.</summary>
        public const double XP_K = 40.0;
        /// <summary>Design points each level gives that limb.</summary>
        public const int PTS_PER_LEVEL = 2;
        // experience per unit of each counter (SimKernel.CU_*): about a level's worth from a minute or two of doing it
        static readonly double[] W =
        {
            0.15,   // CU_LAND: distance walked
            1.0,    // CU_CLIMB: distance x uphill slope
            0.25,   // CU_SWIM: distance swum
            1.0,    // CU_HIT: damage dealt
            2.0,    // CU_HOLD: damage x hold
            4.0,    // CU_REACH: food only reaching limbs got
            2.0,    // CU_NUT: food from nuts
            0.05,   // CU_SENSE: ticks with something found only by feeler
            8.0,    // CU_DIG: eggs smashed
            0,      // CU_MEAT (quests only)
            0,      // CU_PACK (quests only)
            0,      // CU_STORE (quests only)
        };
        public static readonly string[] UseNames = { "walking", "climbing", "swimming", "biting", "holding prey", "reaching food", "opening nuts", "feeling", "breaking nests", "", "", "" };

        public readonly double[] xp = new double[LimbChains.MAXC];
        public readonly int[] spent = new int[LimbChains.MAXC];
        /// <summary>Points every limb gets on top of its levels (first-step quests, EvoQuests).</summary>
        public int gift;
        /// <summary>Testing (the "den studio test" menu): every limb can always pay.</summary>
        public bool unlimited;
        const int Unlimited = 999;
        /// <summary>What each limb mostly earned its experience from (index into UseNames), for the creator.</summary>
        public readonly double[,] byUse = new double[LimbChains.MAXC, SimKernel.CU_N];
        readonly double[] last = new double[SimKernel.CU_N];
        readonly double[] row = new double[SimKernel.NG];
        readonly double[] share = new double[LimbChains.MAXC];
        int lastSlot = -1; long lastId = -1;

        public static int LevelOf(double xp) => (int)Math.Floor(Math.Sqrt(Math.Max(0, xp) / XP_K));
        public static double XpFor(int level) => XP_K * level * level;
        public int Level(int k) => LevelOf(xp[k]);
        /// <summary>All the points limb k has ever had: its levels' and the quests' gift (unlimited: plenty past what it spent).</summary>
        public int Cap(int k) => unlimited ? spent[k] + Unlimited : Level(k) * PTS_PER_LEVEL + gift;
        public int Points(int k) => Cap(k) - spent[k];
        /// <summary>0..1 of the way to the next level.</summary>
        public float Progress(int k)
        {
            int l = Level(k);
            double a = XpFor(l), b = XpFor(l + 1);
            return (float)((xp[k] - a) / (b - a));
        }

        /// <summary>Read the sim's use counters for the controlled animal and credit the limbs; returns news of a level
        /// gained (or null). Call a few times a second.</summary>
        public string Update(ref SimKernel k, int slot)
        {
            if (!k.ctrlUse.IsCreated) return null;
            if (slot != lastSlot || k.ids[slot] != lastId)
            {   // a new body (an heir, a swap): start counting from what the counters hold now
                lastSlot = slot; lastId = k.ids[slot];
                for (int u = 0; u < SimKernel.CU_N; u++) last[u] = k.ctrlUse[u];
                return null;
            }
            int gi = slot * SimKernel.NG;
            for (int q = 0; q < SimKernel.NG; q++) row[q] = k.genes[gi + q];
            double size = row[0];
            string news = null;
            for (int u = 0; u < SimKernel.CU_N; u++)
            {
                double now = k.ctrlUse[u], d = now - last[u];
                last[u] = now;
                if (d <= 0 || W[u] <= 0) continue;
                if (!Shares(u, size)) continue;
                for (int c = 0; c < LimbChains.MAXC; c++)
                {
                    if (share[c] <= 0) continue;
                    double gain = W[u] * d * share[c];
                    int before = Level(c);
                    xp[c] += gain; byUse[c, u] += gain;
                    int after = Level(c);
                    if (after > before) news = $"{LimbName(row, c)} reached level {after} ({UseNames[u]})  ·  shape it at your den";
                }
            }
            return news;
        }

        /// <summary>Each limb's share (summing to 1) of what counter u measures, for the genome in row; false if no limb
        /// does that at all.</summary>
        unsafe bool Shares(int u, double size)
        {
            double tot = 0;
            int bestReach = -1; double bestL = 0;
            fixed (double* g = row)
                for (int c = 0; c < LimbChains.MAXC; c++)
                {
                    var m = LimbChains.Measure(g + LimbChains.Off(c), size);
                    double s = 0;
                    if (m.Present)
                    {
                        double mult = m.mult;
                        switch (u)
                        {
                            case SimKernel.CU_LAND: s = m.legW * mult * m.L * (0.85 + 0.3 * m.tract); break;
                            case SimKernel.CU_CLIMB: s = m.legW * mult * (0.2 + m.tract); break;
                            case SimKernel.CU_SWIM:
                                s = m.tailW * m.L + (1 - m.legW) * (1 - m.tailW) * mult * Sat((m.n - 2.0) / 2.0) * m.L * m.grip;
                                break;
                            case SimKernel.CU_HIT: s = LimbChains.Weapon(m) * (1 - 0.7 * m.legW) * mult; break;
                            case SimKernel.CU_HOLD: s = LimbChains.Grip(m) * (1 - m.legW) * (1 - m.tailW) * mult * m.fork; break;
                            case SimKernel.CU_NUT: s = LimbChains.Grip(m) * (1 - m.legW) * (1 - m.tailW) * mult; break;
                            case SimKernel.CU_SENSE: s = mult * m.sense * m.L * (m.headW + 0.5 * m.armW); break;
                            case SimKernel.CU_DIG:
                                s = mult * m.blunt * m.tract * (m.legW * Sat((m.u - 0.6) / 0.15) + m.armW)
                                    + 0.3 * LimbChains.Weapon(m) * (1 - 0.7 * m.legW) * mult;     // smashing is a strike too
                                break;
                            case SimKernel.CU_REACH:
                                if (m.u > 0.6 && m.L * (1 - m.legW) > bestL) { bestL = m.L * (1 - m.legW); bestReach = c; }
                                break;
                        }
                    }
                    share[c] = Math.Max(0, s); tot += share[c];
                }
            if (u == SimKernel.CU_REACH)
            {
                Array.Clear(share, 0, share.Length);
                if (bestReach < 0) return false;
                share[bestReach] = 1; return true;
            }
            if (tot <= 1e-9) return false;
            for (int c = 0; c < LimbChains.MAXC; c++) share[c] /= tot;
            return true;
        }

        static double Sat(double x) => x < 0 ? 0 : x > 1 ? 1 : x;

        /// <summary>A plain name for chain c of a genome row (SimTables order), from what its geometry makes it: "front
        /// legs", "tail", "head feelers", "arms"...</summary>
        public static unsafe string LimbName(double[] row, int c)
        {
            LimbChains.Geom m;
            fixed (double* g = row) m = LimbChains.Measure(g + LimbChains.Off(c), row[0]);
            if (!m.Present) return "empty socket";
            string where = m.u > 0.66 ? "front " : m.u < 0.34 ? "rear " : "middle ";
            bool pair = m.mult > 1.5;
            if (m.legW >= 0.5) return where + (pair ? "legs" : "leg");
            if (m.tailW >= 0.5) return "tail";
            string tip = TipWord(m);
            if (m.headW >= 0.5)
            {
                if (tip == "feeler") return pair ? "feelers" : "feeler";
                if (tip == "spike" || tip == "club") return pair ? "horns" : "horn";
                if (!pair && m.grip > 0.3) return "trunk";
                return pair ? "head stalks" : "head stalk";
            }
            if (tip == "hand" && m.n >= 4) return pair ? "tentacles" : "tentacle";
            return where + (pair ? "arms" : "arm");
        }

        /// <summary>What the tip mostly is: claw (pierce), club (blunt), hand (grip), feeler (sense), foot (traction).</summary>
        public static string TipWord(in LimbChains.Geom m)
        {
            double best = 0.12; string w = "stub";
            if (m.pierce > best) { best = m.pierce; w = "spike"; }
            if (m.blunt > best) { best = m.blunt; w = "club"; }
            if (m.grip > best) { best = m.grip; w = "hand"; }
            if (m.sense > best) { best = m.sense; w = "feeler"; }
            if (m.tract > best) { w = "foot"; }
            return w;
        }

        /// <summary>The use that earned limb c the most experience, or null.</summary>
        public string MainUse(int c)
        {
            int best = -1; double b = 0;
            for (int u = 0; u < SimKernel.CU_N; u++) if (byUse[c, u] > b) { b = byUse[c, u]; best = u; }
            return best >= 0 ? UseNames[best] : null;
        }
    }
}
