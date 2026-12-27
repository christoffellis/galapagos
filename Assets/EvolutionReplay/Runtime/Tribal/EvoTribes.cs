using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The tribal stage (TRIBAL.md). Owned by EvoPossession; ticked after every sim tick in live play.
    ///
    /// Neighbouring tribes: groups of another kind of animal, each led by a Mind: a small recurrent neural net that every
    /// MindEvery ticks reads the tribe's state (its numbers, stores, hunger, the season and where it's heading, its nearest
    /// rival, strangers at home) and picks what the tribe does (forage out in a direction, store food, guard home, raid a
    /// rival's stores, migrate) and whether to split. The sim carries it out (SimKernel tribeOf / tribeMode / tribeGoal).
    /// Minds are never designed or trained: a tribe that grows past SplitPop and wants to splits, and the daughter tribe
    /// takes a mutated copy of its mind; a tribe that dwindles to nobody is gone with its mind. Selection between tribes
    /// is all there is, as it is for the animals' own brains.
    ///
    /// Your tribe: your home-bound kind, once you have a home, a hearth, a larder and enough of them living there. You
    /// lead it with orders (EvoPossession.Orders: follow me, gather here, guard home, free), and what it knows lives in
    /// its people: fire is known by those who learned it (lit a stick, or watched someone near a lit fire long enough).
    /// When the last who knows it dies, it's lost: the hearth goes cold and has to be lit again from a wild fire.</summary>
    public sealed partial class EvoTribes
    {
        // ------------------------------------------------------------------------------------------ tuning
        public const int MindEvery = 50;              // ticks between a tribe's decisions (5 s of play at 10 ticks/s)
        public const int MaxTribes = 10, SeedTribes = 3, SplitPop = 16, ForceSplitPop = 30, MaxPop = 40;
        public const double JoinR = 15.0, HomeR = 8.0, ForageR = 25.0, MigrateR = 70.0, RivalR = 220.0, SeedMinR = 80.0;
        public const long MinModeTicks = 300, MigrateGiveUp = 2500, FoundEvery = 4000, SplitAge = 3000, MigrateRest = 3000;
        public const double MutRate = 0.3, MutSigma = 0.15;
        // war: a raid is a party's (SimKernel.WarParty), lasts at most RaidMax ticks, and ends sooner once it has brought home
        // RaidEnough food for each who set out or lost RaidLosses of those who set out. Then the tribe rests RaidRest ticks before the next.
        // Peace wears thin: the raid score gains TensionYear for each year without a war (to TensionMax), so a quiet mind
        // fights now and then and a warlike one often; which kind lasts is up to selection.
        public const long RaidMax = 900, RaidRest = 5000; public const int RaidParty = 4;      // (RaidParty: fewest fit to set out)
        public const double RaidEnough = 2.5, RaidLosses = 0.35;
        public const float TensionYear = 1.2f, TensionMax = 4f, Grudge = 3f;      // (Grudge: added to its raid score when you've just raided it, fading over a year)
        public const double GrudgeR = 450.0;
        public const double PatchR = 20.0;           // how wide a patch the scouts judge (PlantFood)
        // the player's tribe
        public const int TribePop = 8;                 // living at home to become a tribe (with a hearth and a larder)
        public const float LearnSecs = 12f, LearnR = 6f;

        // ------------------------------------------------------------------------------------------ the mind
        /// <summary>A tribe's mind: h = tanh(Wx x + Wh h_prev + b), y = Wo h + c. Inputs and outputs as InNames / OutNames.</summary>
        public sealed class Mind
        {
            public const int NI = 13, NH = 8, NO = 8;
            public const int NW = NH * NI + NH * NH + NH + NO * NH + NO;
            public readonly float[] w = new float[NW];
            public readonly float[] h = new float[NH];
            public static readonly string[] InNames = { "bias", "people", "stores", "fed", "growth", "growth ahead", "young",
                                                         "rival near", "rival share", "rival stores", "strangers", "carrying", "raided" };
            public static readonly string[] OutNames = { "forage", "store", "guard", "raid", "migrate", "dir x", "dir y", "split" };

            public static Mind Random(System.Random r)
            {
                var m = new Mind();
                for (int i = 0; i < NW; i++) m.w[i] = (float)(Gauss(r) * 0.6);
                return m;
            }

            public Mind Child(System.Random r)
            {
                var m = new Mind();
                for (int i = 0; i < NW; i++) m.w[i] = w[i] + (r.NextDouble() < MutRate ? (float)(Gauss(r) * MutSigma) : 0f);
                return m;
            }

            public void Forward(float[] x, float[] y)
            {
                int o = 0;
                var hn = new float[NH];
                for (int j = 0; j < NH; j++)
                {
                    double a = 0;
                    for (int i = 0; i < NI; i++) a += w[o + j * NI + i] * x[i];
                    hn[j] = (float)a;
                }
                o += NH * NI;
                for (int j = 0; j < NH; j++)
                {
                    double a = hn[j];
                    for (int i = 0; i < NH; i++) a += w[o + j * NH + i] * h[i];
                    hn[j] = (float)a;
                }
                o += NH * NH;
                for (int j = 0; j < NH; j++) h[j] = (float)System.Math.Tanh(hn[j] + w[o + j]);
                o += NH;
                for (int k = 0; k < NO; k++)
                {
                    double a = w[o + NO * NH + k];
                    for (int j = 0; j < NH; j++) a += w[o + k * NH + j] * h[j];
                    y[k] = (float)a;
                }
            }
        }

        static double Gauss(System.Random r)
        {
            double u = 1.0 - r.NextDouble(), v = r.NextDouble();
            return System.Math.Sqrt(-2.0 * System.Math.Log(u)) * System.Math.Cos(2.0 * System.Math.PI * v);
        }

        // ------------------------------------------------------------------------------------------ a tribe
        public sealed class Tribe
        {
            public int slot;                             // its index in the sim's tribe arrays
            public string name;
            public int gen, lineage;                     // generations of splitting since its founder; the founder's number
            public long born;
            public double r, g, b;                       // its kind's colour (kin test: SimKernel.KIN_CD)
            public double hx, hy, hz;                    // home (sim space)
            public double gx, gy, gz;                    // the goal its members are pulled to
            public int mode = SimKernel.TRIBE_FORAGE;
            public long modeAt, migrateAt, settledAt = -100000, splitAt;
            public Mind mind;
            public readonly float[] x = new float[Mind.NI], y = new float[Mind.NO];
            // census (each decision)
            public int pop, young, carrying, empty;
            public double fed, food, stolen, raidedBy;
            public int raidsOnYou;                       // times it has raided your stores (how the HUD shows its stance)
            public int rival = -1;                       // tribe slot it last raided (-2: you)
            // its wars: when the last raid ended, how many set out, what this one has cost and won
            public long peaceAt; public int party, lost, wars, warDead; public double loot; public long grudgeAt; public long march;      // (march: what the way there and back adds to RaidMax; grudgeAt: when you last raided it, 0 never or avenged)
            public Color Colour => new Color((float)r, (float)g, (float)b);
            public string ModeWord => mode == SimKernel.TRIBE_FORAGE ? "foraging" : mode == SimKernel.TRIBE_STORE ? "storing food"
                                    : mode == SimKernel.TRIBE_GUARD ? "guarding home" : mode == SimKernel.TRIBE_RAID ? (rival == -2 ? "raiding you!" : "raiding")
                                    : mode == SimKernel.TRIBE_MIGRATE ? "on the move" : "";
        }

        public readonly List<Tribe> tribes = new List<Tribe>();
        public readonly List<string> news = new List<string>();
        /// <summary>Tribes that died out: name, generation, how long they lasted (ticks).</summary>
        public readonly List<(string name, int gen, long lasted)> fallen = new List<(string, int, long)>();
        public int founded, splits;
        System.Random rng;
        long nextMind = -1, nextFound;
        int lineages;

        // ------------------------------------------------------------------------------------------ your tribe
        public bool PlayerTribe => playerTribeAt >= 0f;
        public float playerTribeAt = -1f;            // real time it became a tribe (-1: not yet)
        public long playerTribeTick;
        public int order;                            // SimKernel.ORDER_*
        public static readonly string[] OrderNames = { "Free", "Follow me", "Gather here", "Guard home", "Raid" };
        public static readonly string[] OrderAbout = { "they go about their lives near home", "they come with you",
                                                       "they gather where you stand", "they stay close round home", "" };      // (Raid's says whom: EvoPossession.OrderKey)
        /// <summary>Your people who know fire (animal ids); and how long each has watched it (seconds).</summary>
        public readonly HashSet<long> fireKnowers = new HashSet<long>();
        readonly Dictionary<long, float> watched = new Dictionary<long, float>();
        float learnAt, keepAt;
        public int ordersGiven, taught;
        public int meetings;
        readonly HashSet<int> met = new HashSet<int>();

        static readonly string[] Syl = { "ka", "ru", "mo", "ti", "an", "ve", "lo", "sha", "ne", "ul", "ki", "ra", "bo", "e", "ya", "dun", "ma", "or" };
        string NewName(System.Random r)
        {
            int n = 2 + (r.NextDouble() < 0.4 ? 1 : 0);
            var s = "";
            for (int i = 0; i < n; i++) s += Syl[r.Next(Syl.Length)];
            return char.ToUpper(s[0]) + s.Substring(1);
        }
        string DaughterName(string parent, System.Random r)
        {
            string root = parent.Length > 4 ? parent.Substring(0, 4) : parent;
            for (int q = 0; ; q++)
            {   // not a name a living tribe has
                string name = root + Syl[r.Next(Syl.Length)] + (q >= 20 ? Syl[r.Next(Syl.Length)] : "");
                if (q >= 60 || !tribes.Exists(t => t.name == name)) return name;
            }
        }

        void EnsureRng(SimRun run) { if (rng == null) rng = new System.Random(run.cfg.seed * 7919 + 17); }

        // ------------------------------------------------------------------------------------------ each tick
        /// <summary>After each sim tick (live play): decisions every MindEvery ticks, founding, splits, deaths.</summary>
        public void Tick(SimRun run, int you)
        {
            if (!PlayerTribe || !run.k.tribeOf.IsCreated) return;
            lock (sync) TickLocked(run, you);
        }

        /// <summary>Held while the tribes change (Tick runs on the live sim's worker thread): take it to read them from
        /// the main thread (news, the HUD's snapshot).</summary>
        public readonly object sync = new object();

        void TickLocked(SimRun run, int you)
        {
            EnsureRng(run);
            if (nextMind < 0) { nextMind = run.tick; nextFound = run.tick + FoundEvery; }
            if (run.tick >= nextMind) Minds(run, you);
            Villages(run);
        }

        void Minds(SimRun run, int you)
        {
            nextMind = run.tick + MindEvery;
            ref var k = ref run.k;
            Census(ref k, you);
            for (int i = tribes.Count - 1; i >= 0; i--)
            {
                var t = tribes[i];
                if (t.pop == 0 && ++t.empty >= 3) { Fall(ref k, t, run.tick); continue; }
                if (t.pop > 0) t.empty = 0;
                Decide(ref k, t, run.tick);
            }
            for (int i = 0; i < tribes.Count; i++)
                if (tribes[i].pop >= SplitPop && run.tick - tribes[i].splitAt >= SplitAge && (tribes[i].y[7] > 0f || tribes[i].pop >= ForceSplitPop) && tribes.Count < MaxTribes)
                { Split(ref k, tribes[i], run.tick); break; }
            if (run.tick >= nextFound)
            {   // newcomers: while there are few tribes, another group of some kind settles down (a fresh, random mind)
                nextFound = run.tick + FoundEvery;
                if (tribes.Count < SeedTribes) Seed(ref k, run.tick, 1);
            }
        }

        /// <summary>The tribe begins: its first neighbours settle (the groups of other kinds that keep together most).</summary>
        public void Begin(SimRun run, float now)
        {
            lock (sync) BeginLocked(run, now);
        }

        void BeginLocked(SimRun run, float now)
        {
            EnsureRng(run);
            playerTribeAt = now; playerTribeTick = run.tick;
            ref var k = ref run.k;
            Seed(ref k, run.tick, SeedTribes);
            nextMind = run.tick; nextFound = run.tick + FoundEvery;
        }

        int FreeSlot()
        {
            for (int s = 0; s < SimKernel.NTRIBE; s++)
            {
                bool used = false;
                foreach (var t in tribes) if (t.slot == s) { used = true; break; }
                if (!used) return s;
            }
            return -1;
        }

        static double Kin(in SimKernel k, int j, double r, double g, double b)
        {
            int gj = j * SimKernel.NG;
            return System.Math.Abs(k.genes[gj + 12] - r) + System.Math.Abs(k.genes[gj + 13] - g) + System.Math.Abs(k.genes[gj + 14] - b);
        }

        bool FarFromAll(in SimKernel k, double x, double y, double z, double min)
        {
            if (k.homeOn && SimPlanet.Dist3(x, y, z, k.homeX, k.homeY, k.homeZ) < min) return false;
            foreach (var t in tribes) if (SimPlanet.Dist3(x, y, z, t.hx, t.hy, t.hz) < min) return false;
            return true;
        }

        /// <summary>Found up to n tribes from the densest groups of kin that aren't yours and belong to no tribe.</summary>
        void Seed(ref SimKernel k, long tick, int n)
        {
            int you = k.ctrlOn ? k.ctrlSlot : -1;
            double yr = 0, yg = 0, yb = 0;
            if (you >= 0) { int gi = you * SimKernel.NG; yr = k.genes[gi + 12]; yg = k.genes[gi + 13]; yb = k.genes[gi + 14]; }
            for (int made = 0; made < n && tribes.Count < MaxTribes; made++)
            {
                int best = -1, bestN = 3;
                for (int tries = 0; tries < 300; tries++)
                {
                    int i = rng.Next(SimKernel.MAXN);
                    if (!k.alive[i] || k.homeBound[i] || k.tribeOf[i] > 0) continue;
                    if (you >= 0 && Kin(k, i, yr, yg, yb) < SimKernel.KIN_CD) continue;
                    if (k.genes[i * SimKernel.NG + 1] < 0.5 && k.genes[i * SimKernel.NG + 17] >= 0.2) continue;    // a swimmer
                    double px = k.pos[i * 3], py = k.pos[i * 3 + 1], pz = k.pos[i * 3 + 2];
                    if (!FarFromAll(k, px, py, pz, SeedMinR)) continue;
                    int gi = i * SimKernel.NG; double r = k.genes[gi + 12], g = k.genes[gi + 13], b = k.genes[gi + 14];
                    int c = 0;
                    for (int j = 0; j < SimKernel.MAXN; j++)
                        if (k.alive[j] && k.tribeOf[j] == 0 && !k.homeBound[j] && Kin(k, j, r, g, b) < SimKernel.KIN_CD
                            && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], px, py, pz) < 20.0) c++;
                    if (c > bestN) { bestN = c; best = i; }
                }
                if (best < 0) return;
                int slot = FreeSlot();
                if (slot < 0) return;
                int bg = best * SimKernel.NG;
                var t = new Tribe
                {
                    slot = slot, name = NewName(rng), gen = 0, lineage = ++lineages, born = tick,
                    r = k.genes[bg + 12], g = k.genes[bg + 13], b = k.genes[bg + 14],
                    hx = k.pos[best * 3], hy = k.pos[best * 3 + 1], hz = k.pos[best * 3 + 2], mind = Mind.Random(rng), modeAt = tick, splitAt = tick, peaceAt = tick,
                };
                t.gx = t.hx; t.gy = t.hy; t.gz = t.hz;
                tribes.Add(t); founded++;
                Recruit(ref k, t, 25.0, MaxPop / 2);
                Push(ref k, t);
                news.Add($"The {t.name} have settled nearby ({TribeCount(k, t)} of them)");
            }
        }

        static int TribeCount(in SimKernel k, Tribe t)
        {
            int n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.tribeOf[j] == t.slot + 1) n++;
            return n;
        }

        /// <summary>Unattached kin near its home join (as many as `cap` in all).</summary>
        void Recruit(ref SimKernel k, Tribe t, double r, int cap)
        {
            int n = TribeCount(k, t);
            for (int j = 0; j < SimKernel.MAXN && n < cap; j++)
            {
                if (!k.alive[j] || k.tribeOf[j] != 0 || k.homeBound[j]) continue;
                if (k.ctrlOn && j == k.ctrlSlot) continue;
                if (Kin(k, j, t.r, t.g, t.b) >= SimKernel.KIN_CD) continue;
                if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], t.hx, t.hy, t.hz) > r) continue;
                k.tribeOf[j] = t.slot + 1; n++;
            }
        }

        /// <summary>Hand the tribe's home, goal and mode to the sim.</summary>
        static void Push(ref SimKernel k, Tribe t)
        {
            int s = t.slot;
            k.tribeMode[s] = t.mode;
            k.tribeMode[SimKernel.FOE_AT + s] = t.mode != SimKernel.TRIBE_RAID ? 0 : t.rival == -2 ? SimKernel.FOE_PLAYER : t.rival + 1;
            k.tribeHome[s * 3] = t.hx; k.tribeHome[s * 3 + 1] = t.hy; k.tribeHome[s * 3 + 2] = t.hz;
        }

        // ------------------------------------------------------------------------------------------ census and decisions
        readonly int[] slotOf = new int[SimKernel.NTRIBE];
        double yourPop, yourFood; int yourLost;           // (yourLost: your people killed in the raid on you)

        void Census(ref SimKernel k, int you)
        {
            for (int s = 0; s < slotOf.Length; s++) slotOf[s] = -1;
            for (int i = 0; i < tribes.Count; i++)
            {
                var t = tribes[i]; slotOf[t.slot] = i;
                t.pop = t.young = t.carrying = 0; t.fed = 0;
                t.stolen = k.tribeStolen[t.slot]; k.tribeStolen[t.slot] = 0.0; t.loot += t.stolen;
                int fell = (int)k.tribeStolen[SimKernel.WAR_DEAD_AT + t.slot]; k.tribeStolen[SimKernel.WAR_DEAD_AT + t.slot] = 0.0;
                t.lost += fell; t.warDead += fell;
            }
            yourLost += (int)k.tribeStolen[SimKernel.WAR_DEAD_AT + SimKernel.NTRIBE]; k.tribeStolen[SimKernel.WAR_DEAD_AT + SimKernel.NTRIBE] = 0.0;
            yourPop = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j]) continue;
                if (k.homeBound[j]) { yourPop++; continue; }
                int s = k.tribeOf[j] - 1;
                if (s < 0) continue;
                int ti = slotOf[s];
                if (ti < 0) { k.tribeOf[j] = 0; continue; }           // its tribe is gone
                var t = tribes[ti];
                t.pop++;
                if (k.age[j] < 4 * SimKernel.YOUNG) t.young++;
                if (k.carry[j] > 0.0) t.carrying++;
                t.fed += k.energy[j] / System.Math.Max(1e-6, k.stats[j * SimKernel.NS + 3]);
            }
            foreach (var t in tribes)
            {
                if (t.pop > 0) t.fed /= t.pop;
                if (!Larder(k, t.slot, out double lx, out double ly, out double lz)) { lx = t.hx; ly = t.hy; lz = t.hz; }
                t.food = StoresNear(k, lx, ly, lz, HomeR, -1, 0, 0);      // whatever their colours: the tribe shares it
            }
            yourFood = k.homeOn ? StoresNear(k, k.larderOn ? k.larderX : k.homeX, k.larderOn ? k.larderY : k.homeY, k.larderOn ? k.larderZ : k.homeZ, HomeR, -1, 0, 0) : 0;
            // recruits: unattached kin near each home
            foreach (var t in tribes) if (t.pop > 0 && t.pop < MaxPop && Fed(k, t.slot) > 0.4) Recruit(ref k, t, JoinR, MaxPop);
        }

        static double StoresNear(in SimKernel k, double x, double y, double z, double r, double cr, double cg, double cb)
        {
            if (!k.storeFood.IsCreated) return 0;
            double sum = 0;
            int hi = (int)k.glob[5];
            for (int s = 0; s < hi; s++)
            {
                if (k.storeFood[s] <= 0.0) continue;
                if (SimPlanet.Dist3(k.storePos[s * 3], k.storePos[s * 3 + 1], k.storePos[s * 3 + 2], x, y, z) > r) continue;
                if (cr >= 0 && System.Math.Abs(k.storeCol[s * 3] - cr) + System.Math.Abs(k.storeCol[s * 3 + 1] - cg) + System.Math.Abs(k.storeCol[s * 3 + 2] - cb) >= SimKernel.KIN_CD) continue;
                sum += k.storeFood[s];
            }
            return sum;
        }

        /// <summary>Your marker (SimKernel.CAMP_MARKER): seen from within MarkerSeen of a tribe's home, it counts as
        /// MarkerWorth more of you in that tribe's "rival share" input. Whether that keeps raiders off is up to their minds.</summary>
        public const double MarkerSeen = 90.0, MarkerWorth = 6.0;

        void Decide(ref SimKernel k, Tribe t, long tick)
        {
            // the nearest rival: another tribe, or you; you wherever you are (within GrudgeR), for a year after you raided it
            bool sore = false; int rival = -1; double rd = double.MaxValue, rPop = 0, rFood = 0, rx = 0, ry = 0, rz = 0;
            foreach (var o in tribes)
            {
                if (o == t || o.pop == 0) continue;
                double d = SimPlanet.Dist3(t.hx, t.hy, t.hz, o.hx, o.hy, o.hz);
                if (d < rd) { rd = d; rival = o.slot; rPop = o.pop; rFood = o.food; if (!Larder(k, o.slot, out rx, out ry, out rz)) { rx = o.hx; ry = o.hy; rz = o.hz; } }
            }
            if (k.homeOn)
            {
                double d = SimPlanet.Dist3(t.hx, t.hy, t.hz, k.homeX, k.homeY, k.homeZ);
                sore = t.grudgeAt > 0 && tick - t.grudgeAt < SimPlanet.YEAR && d < GrudgeR;
                if (d < rd || sore)
                {
                    rd = d; rival = -2; rPop = yourPop; rFood = yourFood;
                    // your marker: a tribe whose home is in sight of it counts you MarkerWorth stronger (its mind weighs that)
                    if (k.CampOn(SimKernel.CAMP_MARKER) && k.CampDist(SimKernel.CAMP_MARKER, t.hx, t.hy, t.hz) < MarkerSeen) rPop += MarkerWorth;
                    if (k.larderOn) { rx = k.larderX; ry = k.larderY; rz = k.larderZ; } else { rx = k.homeX; ry = k.homeY; rz = k.homeZ; }
                }
            }
            // strangers at home: animals of other kinds near it (more of them: more threat)
            int strangers = 0;
            for (int j = 0; j < SimKernel.MAXN; j += 3)
            {
                if (!k.alive[j] || k.tribeOf[j] == t.slot + 1) continue;
                if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], t.hx, t.hy, t.hz) > 20.0) continue;
                if (Kin(k, j, t.r, t.g, t.b) < SimKernel.KIN_CD) continue;
                strangers += k.genes[j * SimKernel.NG + 7] > 0.5 ? 3 : 1;
            }
            float now = (float)Season.Growth(k, t.hx, t.hy, t.hz, tick), ahead = (float)Season.Growth(k, t.hx, t.hy, t.hz, tick + SimPlanet.YEAR / 8);
            var x = t.x;
            x[0] = 1f;
            x[1] = Mathf.Clamp01(t.pop / 20f);
            x[2] = Mathf.Clamp01((float)t.food / 40f);
            x[3] = (float)t.fed;
            x[4] = now;
            x[5] = Mathf.Clamp((ahead - now) * 3f, -1f, 1f);
            x[6] = t.pop > 0 ? (float)t.young / t.pop : 0f;
            x[7] = rival == -1 ? 0f : Mathf.Clamp01(1f - (float)(rd / RivalR));
            x[8] = rival == -1 ? 0f : (float)(rPop / System.Math.Max(1.0, rPop + t.pop));
            x[9] = rival == -1 ? 0f : Mathf.Clamp01((float)rFood / 40f);
            x[10] = Mathf.Clamp01(strangers / 10f);
            x[11] = t.pop > 0 ? (float)t.carrying / t.pop : 0f;
            x[12] = Mathf.Clamp01((float)t.raidedBy / 10f);
            t.raidedBy *= 0.9;
            t.mind.Forward(x, t.y);

            // the mode it wants (a raid needs a rival within reach)
            int want = 0; float bestV = float.MinValue;
            for (int m = 0; m < 5; m++)
            {
                if (m + 1 == SimKernel.TRIBE_RAID)
                {
                    if (rival == -1 || (t == raidFoe && t.mode != SimKernel.TRIBE_RAID) || rd > (sore ? GrudgeR : RivalR) || (t.mode != SimKernel.TRIBE_RAID && PartyOf(k, t) < RaidParty) || (t.mode != SimKernel.TRIBE_RAID && tick - t.peaceAt < (sore ? RaidRest / 3 : RaidRest))) continue;
                    t.y[m] += Mathf.Min(TensionMax, TensionYear * (tick - t.peaceAt) / SimPlanet.YEAR);
                    if (sore) t.y[m] += Grudge * (1f - (tick - t.grudgeAt) / (float)SimPlanet.YEAR);
                }
                if (m + 1 == SimKernel.TRIBE_MIGRATE && tick - t.settledAt < MigrateRest) continue;     // a new home is kept a while
                if (t.y[m] > bestV) { bestV = t.y[m]; want = m + 1; }
            }
            bool migrating = t.mode == SimKernel.TRIBE_MIGRATE;
            if (t.mode == SimKernel.TRIBE_RAID)
            {   // the raid ends: long enough, enough brought home, or too many lost
                bool enough = t.loot >= RaidEnough * t.party, broken = t.lost > System.Math.Max(1.0, RaidLosses * t.party);
                if (tick - t.modeAt > MusterTicks + RaidMax + t.march || enough || broken || rival == -1)
                {
                    string who = t.rival == -2 ? "you" : "the " + (NameOf(t.rival) ?? "others");
                    int theirs = t.rival == -2 ? yourLost : FoeLost(t.rival);
                    news.Add($"The {t.name} {(broken ? "were beaten back by" : enough ? "came home rich from raiding" : t.loot >= 5.0 ? "came home from raiding" : "gave up their raid on")} {who}: {t.loot:0} food, {t.lost} of theirs and {theirs} of {(t.rival == -2 ? "yours" : "the others")} dead");
                    if (t.rival == -2) yourLost = 0;
                    t.mode = SimKernel.TRIBE_FORAGE; t.modeAt = tick; t.peaceAt = tick;
                    want = t.mode;
                }
                else want = t.mode;                      // under way: it goes on
            }
            if (migrating)
            {   // under way: there when most have arrived (or it gives up), and home moves with them
                int there = 0;
                for (int j = 0; j < SimKernel.MAXN; j++)
                    if (k.alive[j] && k.tribeOf[j] == t.slot + 1 && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], t.gx, t.gy, t.gz) < 12.0) there++;
                if (there * 2 >= t.pop || tick - t.migrateAt > MigrateGiveUp)
                {
                    t.hx = t.gx; t.hy = t.gy; t.hz = t.gz;
                    t.mode = SimKernel.TRIBE_FORAGE; t.modeAt = tick; t.settledAt = tick;
                    news.Add($"The {t.name} have made a new home");
                }
            }
            else if (want != t.mode && tick - t.modeAt >= MinModeTicks && bestV > t.y[t.mode - 1] + 0.1f)
            {
                t.mode = want; t.modeAt = tick;
                if (want == SimKernel.TRIBE_RAID)
                {
                    t.rival = rival; t.march = (long)(6.0 * rd); t.wars++; t.loot = 0; t.lost = 0; t.party = PartyOf(k, t);
                    if (rival == -2) yourLost = 0; else foreach (var o in tribes) if (o.slot == rival) { o.lost = 0; break; }
                    if (rival == -2) { t.raidsOnYou++; t.grudgeAt = 0; news.Add($"The {t.name} are coming to raid your stores!"); }
                    else foreach (var o in tribes) if (o.slot == rival) { o.raidedBy += 3; break; }
                }
                if (want == SimKernel.TRIBE_MIGRATE)
                {
                    if (DryAhead(ref k, t, MigrateR, out double mx, out double my, out double mz)) { t.gx = mx; t.gy = my; t.gz = mz; t.migrateAt = tick; }
                    else { t.mode = SimKernel.TRIBE_FORAGE; }
                }
            }
            if (t.stolen > 0.0 && t.rival == -2) news.Add($"The {t.name} took {t.stolen:0.#} food from your stores");

            // its goal for the mode
            switch (t.mode)
            {
                case SimKernel.TRIBE_FORAGE:
                case SimKernel.TRIBE_STORE:
                case SimKernel.TRIBE_GUARD:
                    t.gx = t.hx; t.gy = t.hy; t.gz = t.hz;
                    break;
                case SimKernel.TRIBE_RAID:
                    // the same foe to the end, wherever another has come nearer (a foe that's gone: whoever is nearest now)
                    if (rival == -1) { t.mode = SimKernel.TRIBE_FORAGE; break; }
                    if (t.rival != rival && !Where(k, t.rival, ref rx, ref ry, ref rz)) t.rival = rival;
                    t.gx = rx; t.gy = ry; t.gz = rz;
                    break;
            }
            Push(ref k, t);
        }

        /// <summary>Where a village keeps its food (false: not a village yet).</summary>
        static bool Larder(in SimKernel k, int v, out double x, out double y, out double z)
        {
            int a = At(v, SimKernel.V_LARDER); x = k.tribeHome[a]; y = k.tribeHome[a + 1]; z = k.tribeHome[a + 2];
            return k.tribeHome[At(v, SimKernel.V_ON)] != 0.0;
        }

        string NameOf(int slot) { foreach (var o in tribes) if (o.slot == slot) return o.name; return null; }
        int FoeLost(int slot) { foreach (var o in tribes) if (o.slot == slot) return o.lost; return 0; }

        /// <summary>Where a rival's stores or home are (-2: yours). False if there's no such rival any more.</summary>
        bool Where(in SimKernel k, int slot, ref double x, ref double y, ref double z)
        {
            if (slot == -2 && k.homeOn)
            {
                if (k.larderOn) { x = k.larderX; y = k.larderY; z = k.larderZ; } else { x = k.homeX; y = k.homeY; z = k.homeZ; }
                return true;
            }
            foreach (var o in tribes) if (o.slot == slot && o.pop > 0) { if (!Larder(k, slot, out x, out y, out z)) { x = o.hx; y = o.hy; z = o.hz; } return true; }
            return false;
        }

        static int PartyOf(in SimKernel k, Tribe t)
        {
            int n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
                if (k.alive[j] && k.tribeOf[j] == t.slot + 1 && k.WarParty(j) && k.energy[j] > SimKernel.WAR_FIT * k.stats[j * SimKernel.NS + 3]) n++;
            return n;
        }

        /// <summary>The fruit and leaves standing within r of a place.</summary>
        static double PlantFood(in SimKernel k, double x, double y, double z, double r)
        {
            double sum = 0;
            for (int b = 0; b < k.berries.Length; b++)
            {
                if (k.bvig[b] <= 0.0 || System.Math.Abs(k.bpos[b * 3] - x) > r || System.Math.Abs(k.bpos[b * 3 + 1] - y) > r) continue;
                if (SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], x, y, z) < r) sum += k.berries[b] + 0.5 * k.bleaf[b * 3];
            }
            return sum;
        }

        const long ScoutEvery = 300;                 // ticks between looks at where the foragers go (Patches)

        /// <summary>Dry ground about `dist` from home for a new one: the way with most food standing, the mind's way counting
        /// up to twice as much as the way opposite.</summary>
        bool DryAhead(ref SimKernel k, Tribe t, double dist, out double x, out double y, out double z)
        {
            double a0 = System.Math.Atan2(t.y[6], t.y[5]), best = -1.0, bx = 0, by = 0, bz = 0;
            for (int q = 0; q < 12; q++)
            {
                double a = a0 + q * System.Math.PI / 6;
                SimPlanet.OffsetPoint(t.hx, t.hy, t.hz, System.Math.Cos(a) * dist, System.Math.Sin(a) * dist, out x, out y, out z);
                int wc = SimPlanet.CellOf(x, y, z, SimKernel.NWW);
                if (k.wsd[wc] > -1.0f) continue;
                if (!FarFromAll(k, x, y, z, 40.0)) continue;
                double f = PlantFood(k, x, y, z, ForageR) * (1.0 + 0.33 * System.Math.Cos(a - a0));
                if (f > best) { best = f; bx = x; by = y; bz = z; }
            }
            x = bx; y = by; z = bz; return best >= 0.0;
        }

        /// <summary>A tribe too big splits: the members on the side its mind points take a mutated copy of its mind to a new home.</summary>
        void Split(ref SimKernel k, Tribe p, long tick)
        {
            int slot = FreeSlot();
            if (slot < 0) return;
            if (!DryAhead(ref k, p, 60.0, out double nx, out double ny, out double nz)) return;
            var d = new Tribe
            {
                slot = slot, name = DaughterName(p.name, rng), gen = p.gen + 1, lineage = p.lineage, born = tick,
                r = p.r, g = p.g, b = p.b, hx = nx, hy = ny, hz = nz, gx = nx, gy = ny, gz = nz,
                mind = p.mind.Child(rng), modeAt = tick, mode = SimKernel.TRIBE_MIGRATE, migrateAt = tick, splitAt = tick, peaceAt = tick,
            };
            // half go: those nearest the new home
            var who = new List<(double d, int j)>();
            for (int j = 0; j < SimKernel.MAXN; j++)
                if (k.alive[j] && k.tribeOf[j] == p.slot + 1)
                    who.Add((SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], nx, ny, nz), j));
            who.Sort((a, b2) => a.d.CompareTo(b2.d));
            for (int q = 0; q < who.Count / 2; q++) k.tribeOf[who[q].j] = slot + 1;
            if (Larder(k, p.slot, out double sx, out double sy, out double sz))
            {   // with their share of the stores on their backs
                double have = StoresNear(k, sx, sy, sz, HomeR, -1, 0, 0) / who.Count;
                for (int q = 0; q < who.Count / 2; q++)
                {
                    int j = who[q].j; double load = System.Math.Min(have, 6.0 - k.carry[j]);
                    if (load > 0.0 && k.age[j] >= SimKernel.CHILD) { Eat(ref k, sx, sy, sz, load); k.carry[j] += load; }
                }
            }
            k.tribeHome[At(slot, SimKernel.V_ON)] = 0.0;
            p.splitAt = tick;
            tribes.Add(d); splits++;
            Push(ref k, d);
            news.Add($"The {p.name} split: the {d.name} leave to make a home of their own");
        }

        void Fall(ref SimKernel k, Tribe t, long tick)
        {
            tribes.Remove(t);
            k.tribeMode[t.slot] = SimKernel.TRIBE_NONE; k.tribeHome[At(t.slot, SimKernel.V_ON)] = 0.0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.tribeOf[j] == t.slot + 1) k.tribeOf[j] = 0;
            fallen.Add((t.name, t.gen, tick - t.born));
            news.Add($"The {t.name} are gone");
        }

        // ------------------------------------------------------------------------------------------ your tribe
        /// <summary>Can your kind become a tribe now? (why not, if not)</summary>
        public static string TribeReady(EvoPossession p, SimRun run, int living)
        {
            ref var k = ref run.k;
            if (!k.homeOn) return "a home";
            if (!p.hearthOn) return "a hearth";
            if (!p.larderOn) return "a larder";
            if (living < TribePop) return $"{TribePop} of your kind living at home ({living} now)";
            return null;
        }

        public void SetOrder(ref SimKernel k, int o, double x, double y, double z)
        {
            order = o; k.homeOrder = o; ordersGiven++;
            if (o == SimKernel.ORDER_GATHER) { k.homeGoalX = x; k.homeGoalY = y; k.homeGoalZ = z; }
        }

        /// <summary>A few times a second: your people watch those who know fire beside a flame (a lit stick in a hand, the
        /// lit hearth), and after LearnSecs of it know it themselves. With no one left who knows it, the hearth goes cold.
        /// Returns a notice, or null.</summary>
        public string Knowledge(SimRun run, int you, bool youLit, Vector3 youAt, bool hearthLit, Vector3 hearthAt, float dt)
        {
            ref var k = ref run.k;
            string say = null;
            learnAt += dt;
            if (learnAt >= 0.5f)
            {
                float step = learnAt; learnAt = 0f;
                // flames someone who knows fire is tending: you with a lit stick; the lit hearth with a knower beside it
                bool hearthTended = false;
                if (hearthLit)
                {
                    if (you >= 0 && fireKnowers.Contains(k.ids[you]) && (youAt - hearthAt).magnitude < LearnR * 1.5f) hearthTended = true;
                    else
                        for (int j = 0; j < SimKernel.MAXN && !hearthTended; j++)
                            if (k.alive[j] && k.homeBound[j] && fireKnowers.Contains(k.ids[j]) && (At(k, j) - hearthAt).magnitude < LearnR * 1.5f) hearthTended = true;
                }
                if (youLit || hearthTended)
                    for (int j = 0; j < SimKernel.MAXN; j++)
                    {
                        if (!k.alive[j] || !k.homeBound[j] || j == you) continue;
                        long id = k.ids[j];
                        if (fireKnowers.Contains(id)) continue;
                        var p = At(k, j);
                        bool sees = (youLit && (p - youAt).magnitude < LearnR) || (hearthTended && (p - hearthAt).magnitude < LearnR);
                        if (!sees) continue;
                        watched.TryGetValue(id, out float w);
                        w += step;
                        if (w >= LearnSecs) { fireKnowers.Add(id); watched.Remove(id); taught++; say = $"One of your people has learned fire ({KnowersAlive(k)} know it)"; }
                        else watched[id] = w;
                    }
            }
            keepAt += dt;
            if (keepAt >= 5f)
            {
                keepAt = 0f;
                var live = new HashSet<long>();
                for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j]) live.Add(k.ids[j]);
                fireKnowers.RemoveWhere(id => !live.Contains(id));
                if (watched.Count > 64) watched.Clear();
            }
            return say;
        }

        static Vector3 At(in SimKernel k, int j) => EvoPlanet.ToUnity(new Vector3((float)k.pos[j * 3], (float)k.pos[j * 3 + 1], (float)k.pos[j * 3 + 2]));

        public int KnowersAlive(in SimKernel k)
        {
            int n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && fireKnowers.Contains(k.ids[j])) n++;
            return n;
        }

        /// <summary>You come within reach of a tribe's home for the first time: a meeting (the quests count them).</summary>
        public string Meet(in SimKernel k, int you)
        {
            if (you < 0) return null;
            double px = k.pos[you * 3], py = k.pos[you * 3 + 1], pz = k.pos[you * 3 + 2];
            foreach (var t in tribes)
            {
                if (met.Contains(t.lineage * 1000 + t.gen) || SimPlanet.Dist3(px, py, pz, t.hx, t.hy, t.hz) > 30.0) continue;
                met.Add(t.lineage * 1000 + t.gen); meetings++;
                return $"You've come to the home of the {t.name}: {t.pop} of them, {t.ModeWord}";
            }
            return null;
        }
    }

    /// <summary>The year at a place: growth (SimPlanet.Growth at a typical rain and daylight) through the seasons, and when
    /// the lean season (growth under LeanBelow of the year's best there) starts or ends.</summary>
    public static class Season
    {
        public const double LeanBelow = 0.55;
        const int Steps = 48;

        public static double Growth(in SimKernel k, double x, double y, double z, long t)
            => SimPlanet.Growth(SimPlanet.Temperature(k.clim, x, y, z, t, 0.7, 3.0), 0.5);

        /// <summary>Lean now? Days until it changes (lean ends / starts), and whether this place has a lean season at all.</summary>
        public static bool Lean(in SimKernel k, double x, double y, double z, long t, out float daysToChange, out bool seasonal)
        {
            double best = 0, worst = double.MaxValue;
            for (int s = 0; s < Steps; s++)
            {
                double g = Growth(k, x, y, z, t + (long)s * SimPlanet.YEAR / Steps);
                best = System.Math.Max(best, g); worst = System.Math.Min(worst, g);
            }
            seasonal = best > 1e-3 && worst < LeanBelow * best;
            daysToChange = -1f;
            bool lean = seasonal && Growth(k, x, y, z, t) < LeanBelow * best;
            if (!seasonal) return false;
            for (int s = 1; s <= Steps; s++)
            {
                long ts = t + (long)s * SimPlanet.YEAR / Steps;
                bool l = Growth(k, x, y, z, ts) < LeanBelow * best;
                if (l != lean) { daysToChange = (float)(ts - t) / SimPlanet.DAY; break; }
            }
            return lean;
        }
    }
}
