using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The villages (TRIBAL.md section 14): what each tribe's people live by (SimKernel.Village.cs carries it out). Every
    /// VillageEvery ticks each village eats from its stores, and how well it does sets how strong its people are and how often
    /// a child is born; with nothing left, people drift away one at a time. It gets its places (fire, huts, larder, work,
    /// foraging patches), the share of its people at each job, what threatens it, and its orders (move home, go to war).
    /// The same for the neighbours and for your own people; yours take their orders from you.</summary>
    public sealed partial class EvoTribes
    {
        public const int VillageEvery = 10;
        public const double EatDay = 3.0;                // what a grown one eats in a day (a child half; a forager's full load is 6)
        const double FedDays = 1.5;                      // a village goes from full to starving in this long with nothing to eat
        const double BirthsMost = 7e-4;                  // births a tick for each grown one, well fed and with room
        const long LeaveEvery = 300;                     // starving: one leaves this often
        const long MusterTicks = 250;                    // a war party gathers at the fire this long before it sets out
        const int PartyMost = 9;                         // about how many go on a raid at most
        const double DangerR = 24.0, PatchMin = 9.0, PatchMax = 42.0;
        const long DangerKept = 40;
        long nextVillage;
        readonly long[] leaveAt = new long[SimKernel.NVIL], patchAt = new long[SimKernel.NVIL], dangerAt = new long[SimKernel.NVIL];
        readonly double[] stand = new double[SimKernel.NVIL];                          // how much there is to pick on its patches (0..1)
        readonly int[] vGrown = new int[SimKernel.NVIL], vYoung = new int[SimKernel.NVIL], vOld = new int[SimKernel.NVIL];
        readonly double[] vDiet = new double[SimKernel.NVIL];

        // ---------------------------------------------------------------- a neighbour's camp: where things stand (EvoNests draws it by these)
        public static int CampStage(int pop) => pop < 8 ? 0 : pop < 14 ? 1 : pop < 22 ? 2 : 3;
        public static float CampRing(int stage) => 2.6f + 0.7f * Mathf.Clamp(stage, 0, 3) + (stage >= 3 ? 1.5f : 0.6f);
        public static readonly float[] CampHutAt = { 70f, 190f, 290f, 10f, 130f, 235f };
        public static float CampHutR(int q, float ring) => ring + 5.2f + 0.8f * Mathf.Sin(q * 2.1f);
        public static int CampHuts(Tribe t, long tick) => Settled(t, tick) > 1500 ? Mathf.Clamp(t.pop / 5, 1, 6) : 0;
        public static long Settled(Tribe t, long tick) => tick - System.Math.Max(t.born, t.settledAt);
        /// <summary>What it has built by now (1 &lt;&lt; SimKernel.CAMP_*): by how long it's been settled and how many it is.</summary>
        public static int CampMask(Tribe t, long tick)
        {
            long settled = Settled(t, tick); int mask = 0;
            if (settled > 1000) mask |= 1 << SimKernel.CAMP_WINDBREAK;
            if (settled > 4000) mask |= 1 << SimKernel.CAMP_RACK;
            if (t.gen > 0 || settled > 6000) mask |= 1 << SimKernel.CAMP_MARKER;
            if (settled > 9000) mask |= 1 << SimKernel.CAMP_WORKSHOP;
            if (settled > 12000 && t.pop >= 16) mask |= 1 << SimKernel.CAMP_GRANARY;
            return mask;
        }
        /// <summary>A place in a camp: `deg` round from east, r out from home (Unity space).</summary>
        public static Vector3 CampSpot(Vector3 home, float deg, float r)
        {
            EvoPlanet.Frame(home, out var east, out var north, out _);
            float a = deg * Mathf.Deg2Rad;
            return home + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * r;
        }
        static Vector3 U(double x, double y, double z) => EvoPlanet.ToUnity(new Vector3((float)x, (float)y, (float)z));

        /// <summary>Where its fire burns, once it has settled in (Unity space).</summary>
        public static bool CampFire(Tribe t, long tick, out Vector3 at)
        {
            var home = U(t.hx, t.hy, t.hz);
            at = CampSpot(home, 290f, CampRing(CampStage(t.pop)) + 2.2f);
            return Settled(t, tick) > 600 && t.mode != SimKernel.TRIBE_MIGRATE;
        }

        // ---------------------------------------------------------------- writing a village (SimKernel.V_*)
        static int At(int v, int f) => SimKernel.VT_AT + v * SimKernel.VW + f;
        static void Put(ref SimKernel k, int v, int f, double x, double y, double z) { int a = At(v, f); k.tribeHome[a] = x; k.tribeHome[a + 1] = y; k.tribeHome[a + 2] = z; }
        static void Put(ref SimKernel k, int v, int f, Vector3 u) { var p = EvoPlanet.ToSim(u); double l = SimPlanet.R / p.magnitude; Put(ref k, v, f, p.x * l, p.y * l, p.z * l); }
        static bool Dry(in SimKernel k, int v, int f) { int a = At(v, f); return k.wsd[SimPlanet.CellOf(k.tribeHome[a], k.tribeHome[a + 1], k.tribeHome[a + 2], SimKernel.NWW)] <= 0f; }
        /// <summary>How well fed a village is (0 starving .. 1): a tribe's slot, or SimKernel.VIL_PLAYER.</summary>
        public static double Fed(in SimKernel k, int v) => k.tribeHome[At(v, SimKernel.V_FED)];

        /// <summary>The slot of whoever leads your tribe: you, or the guest who gave the order.</summary>
        static int Leads(in SimKernel k) => k.ctrlUse[SimKernel.G_LEAD] != 0.0 ? k.Leader(SimKernel.G_LEAD) : k.ctrlOn ? k.ctrlSlot : -1;

        void Villages(SimRun run)
        {
            ref var k = ref run.k;
            int you = SimKernel.VIL_PLAYER, lead = Leads(k);
            if ((order == SimKernel.ORDER_FOLLOW || (order == SimKernel.ORDER_RAID && raidLed)) && lead >= 0 && k.tribeHome[At(you, SimKernel.V_ON)] != 0.0)
                Put(ref k, you, SimKernel.V_GOAL, k.pos[lead * 3], k.pos[lead * 3 + 1], k.pos[lead * 3 + 2]);
            if (run.tick < nextVillage) return;
            nextVillage = run.tick + VillageEvery;
            for (int v = 0; v < SimKernel.NVIL; v++) { vGrown[v] = vYoung[v] = vOld[v] = 0; vDiet[v] = 0; }
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                int v = !k.alive[j] ? -1 : k.tribeOf[j] > 0 ? k.tribeOf[j] - 1 : k.homeBound[j] ? you : -1;
                if (v < 0) continue;
                if (k.age[j] < SimKernel.CHILD) vYoung[v]++; else vGrown[v]++;
                if (k.age[j] >= SimKernel.ELDER) vOld[v]++;
                vDiet[v] += k.genes[j * SimKernel.NG + 7];
            }
            foreach (var t in tribes) if (t.pop > 0) Camp(run, ref k, t);
            if (k.homeOn) YourVillage(run, ref k); else k.tribeHome[At(you, SimKernel.V_ON)] = 0.0;
        }

        void Open(ref SimKernel k, int v, long tick)
        {
            if (k.tribeHome[At(v, SimKernel.V_ON)] != 0.0) return;
            k.tribeHome[At(v, SimKernel.V_FED)] = 0.75; leaveAt[v] = 0; patchAt[v] = 0; stand[v] = 0.5;
        }

        /// <summary>A neighbour's village.</summary>
        void Camp(SimRun run, ref SimKernel k, Tribe t)
        {
            int v = t.slot; long tick = run.tick;
            Open(ref k, v, tick);
            var home = U(t.hx, t.hy, t.hz); float ring = CampRing(CampStage(t.pop));
            Put(ref k, v, SimKernel.V_HOME, t.hx, t.hy, t.hz);
            if (CampFire(t, tick, out var fire)) Put(ref k, v, SimKernel.V_HEARTH, fire); else Put(ref k, v, SimKernel.V_HEARTH, t.hx, t.hy, t.hz);
            Put(ref k, v, SimKernel.V_LARDER, CampSpot(home, 40f, ring + 1.6f));
            int n = 0, huts = CampHuts(t, tick);
            for (int q = 0; q < huts; q++) { Put(ref k, v, SimKernel.V_HUTS + n * 3, CampSpot(home, CampHutAt[q], CampHutR(q, ring))); if (Dry(k, v, SimKernel.V_HUTS + n * 3)) n++; }
            k.tribeHome[At(v, SimKernel.V_HUTN)] = n;
            int mask = CampMask(t, tick), w = 0;
            void Work(ref SimKernel k, int c, float deg, float r) { if ((mask & (1 << c)) != 0) Put(ref k, v, SimKernel.V_WORK + w++ * 3, CampSpot(home, deg, r)); }
            Work(ref k, SimKernel.CAMP_RACK, 250f, ring + 1.6f); Work(ref k, SimKernel.CAMP_WORKSHOP, 330f, ring + 1.6f);
            Work(ref k, SimKernel.CAMP_GRANARY, 100f, ring + 1.4f); Work(ref k, SimKernel.CAMP_WINDBREAK, 160f, ring + 1.2f);
            k.tribeHome[At(v, SimKernel.V_WORKN)] = w;

            bool moving = t.mode == SimKernel.TRIBE_MIGRATE;
            int o = SimKernel.VO_NONE;
            if (moving) o = SimKernel.VO_ALL;
            else if (t.mode == SimKernel.TRIBE_RAID) o = tick - t.modeAt < MusterTicks ? SimKernel.VO_MUSTER : SimKernel.VO_MARCH;
            k.tribeHome[At(v, SimKernel.V_ORDER)] = o;
            if (o == SimKernel.VO_MUSTER) Put(ref k, v, SimKernel.V_GOAL, k.tribeHome[At(v, SimKernel.V_HEARTH)], k.tribeHome[At(v, SimKernel.V_HEARTH) + 1], k.tribeHome[At(v, SimKernel.V_HEARTH) + 2]); else Put(ref k, v, SimKernel.V_GOAL, t.gx, t.gy, t.gz);
            double forage = t.mode == SimKernel.TRIBE_STORE ? 0.7 : t.mode == SimKernel.TRIBE_GUARD ? 0.42 : t.mode == SimKernel.TRIBE_RAID ? 0.5 : 0.6;
            k.tribeHome[At(v, SimKernel.V_PARTY)] = System.Math.Min(SimKernel.WAR_SHARE, PartyMost / (double)System.Math.Max(1, vGrown[v]));
            double guard = t.mode == SimKernel.TRIBE_GUARD ? 0.3 : t.mode == SimKernel.TRIBE_STORE ? 0.06 : 0.12;
            Live(run, ref k, v, forage, guard, moving, MaxPop, t.y[5], t.y[6]);
            if (moving) k.tribeHome[At(v, SimKernel.V_DANGER)] = 0.0;
        }

        /// <summary>Your village: its places as you've laid them out, its orders yours.</summary>
        void YourVillage(SimRun run, ref SimKernel k)
        {
            int v = SimKernel.VIL_PLAYER;
            Open(ref k, v, run.tick);
            Put(ref k, v, SimKernel.V_HOME, k.homeX, k.homeY, k.homeZ);
            if (k.larderOn) Put(ref k, v, SimKernel.V_LARDER, k.larderX, k.larderY, k.larderZ); else Put(ref k, v, SimKernel.V_LARDER, k.homeX, k.homeY, k.homeZ);
            int ha = SimKernel.HEARTH_AT;
            if (k.hearthOn) Put(ref k, v, SimKernel.V_HEARTH, k.campPts[ha], k.campPts[ha + 1], k.campPts[ha + 2]); else Put(ref k, v, SimKernel.V_HEARTH, k.homeX, k.homeY, k.homeZ);
            for (int q = 0; q < k.hutN; q++) { int h = SimKernel.HUT_AT + q * 3; Put(ref k, v, SimKernel.V_HUTS + q * 3, k.campPts[h], k.campPts[h + 1], k.campPts[h + 2]); }
            k.tribeHome[At(v, SimKernel.V_HUTN)] = k.hutN; WaysToSim(ref k);
            int w = 0;
            foreach (int c in WorkPlaces)
                if (k.CampOn(c) && w < SimKernel.VWORK)
                {
                    Put(ref k, v, SimKernel.V_WORK + w * 3, k.campAt[c * 3], k.campAt[c * 3 + 1], k.campAt[c * 3 + 2]);
                    if (Dry(k, v, SimKernel.V_WORK + w * 3)) w++;
                }
            k.tribeHome[At(v, SimKernel.V_WORKN)] = w;
            bool all = order == SimKernel.ORDER_GATHER || (order == SimKernel.ORDER_FOLLOW && Leads(k) >= 0);
            int war = RaidStep(ref k, run.tick);
            k.tribeHome[At(v, SimKernel.V_ORDER)] = all ? SimKernel.VO_ALL : war;
            if (order == SimKernel.ORDER_GATHER) Put(ref k, v, SimKernel.V_GOAL, k.homeGoalX, k.homeGoalY, k.homeGoalZ);
            bool g = order == SimKernel.ORDER_GUARD;
            Fish(ref k, run.tick);
            Live(run, ref k, v, g ? 0.3 : 0.6, g ? 0.6 : 0.12, false, k.homeFull ? 0 : int.MaxValue, 0, 0);
        }
        /// <summary>The walkways out to your huts on the water, as drawn (EvoNests.Ways), and which change of them the sim has.</summary>
        public List<(Vector3 p, int to)> ways; public int waysV; int waysHad;
        /// <summary>The ids of those out on them now, for the drawing (it stands them on the boards).</summary>
        public readonly HashSet<int> onWays = new HashSet<int>();
        public void OnWays(in SimKernel k)
        {
            if (onWays.Count > 0) onWays.Clear(); if (!k.tribeHome.IsCreated || k.tribeHome[SimKernel.WAYN_AT] == 0.0) return;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.tribeHome[SimKernel.ONWAY_AT + j] != 0.0 && k.alive[j] && k.VillageOf(j) == SimKernel.VIL_PLAYER) onWays.Add((int)k.ids[j]);
        }
        void WaysToSim(ref SimKernel k)
        {
            if (ways == null || (waysV == waysHad && (ways.Count == 0 || k.tribeHome[SimKernel.WAYN_AT] != 0.0))) return; waysHad = waysV; int n = System.Math.Min(ways.Count, SimKernel.NWAY);
            for (int q = 0; q < n; q++) { var p = EvoPlanet.ToSim(ways[q].p); double l = SimPlanet.R / p.magnitude; int a = SimKernel.WAY_AT + q * 4; k.tribeHome[a] = p.x * l; k.tribeHome[a + 1] = p.y * l; k.tribeHome[a + 2] = p.z * l; k.tribeHome[a + 3] = ways[q].to; }
            k.tribeHome[SimKernel.WAYN_AT] = n; FishToSim(ref k);
            // whoever's out on them now is at the nearest point of the new ones
            for (int j = 0; j < SimKernel.MAXN; j++) { int o = SimKernel.ONWAY_AT + j; if (k.tribeHome[o] != 0.0) k.tribeHome[o] = !k.alive[j] || n == 0 ? 0.0 : k.WayNear(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], 2.5) + 1; }
        }
        static readonly int[] WorkPlaces = { SimKernel.CAMP_WORKSHOP, SimKernel.CAMP_RACK, SimKernel.CAMP_GROVE, SimKernel.CAMP_PEN, SimKernel.CAMP_GRANARY, SimKernel.CAMP_WINDBREAK };

        /// <summary>Eating, births, hunger, jobs and danger.</summary>
        void Live(SimRun run, ref SimKernel k, int v, double forage, double guard, bool moving, int cap, double dirX, double dirY)
        {
            long tick = run.tick; int a = SimKernel.VT_AT + v * SimKernel.VW, pop = vGrown[v] + vYoung[v];
            double hx = k.tribeHome[a + 1], hy = k.tribeHome[a + 2], hz = k.tribeHome[a + 3], lx = k.tribeHome[a + 4], ly = k.tribeHome[a + 5], lz = k.tribeHome[a + 6];
            double diet = vDiet[v] / System.Math.Max(1, pop), fed = k.tribeHome[a + SimKernel.V_FED];
            // --- the pantry: everyone eats, wherever they are (on the move they live off the land)
            double part = VillageEvery / (double)SimPlanet.DAY, want = (vGrown[v] + 0.5 * vYoung[v]) * EatDay * part, food = StoresNear(k, lx, ly, lz, HomeR, -1, 0, 0);
            if (!moving && pop > 0)
            {
                double got = food < want ? food : want;
                if (got > 0.0) Eat(ref k, lx, ly, lz, got);
                double days = (food - got) / System.Math.Max(1e-6, want / part);
                double to = got < 0.999 * want ? 0.0 : 0.6 + 0.4 * System.Math.Min(1.0, days);       // a day's food in hand: as well fed as they get
                double step = part / FedDays;
                fed += System.Math.Max(-step, System.Math.Min(step, to - fed));
                food = days;
            }
            else food = 1.0;
            k.tribeHome[a + SimKernel.V_FED] = fed;
            double room = cap == int.MaxValue ? 1.0 : System.Math.Max(0.0, System.Math.Min(1.0, (cap - pop + vOld[v]) / (0.3 * cap + 1e-9)));
            k.tribeHome[a + SimKernel.V_BIRTH] = moving ? 0.0 : BirthsMost * System.Math.Max(0.0, System.Math.Min(1.0, (fed - 0.4) / 0.3)) * room;
            // --- nothing left: they drift away, one at a time
            if (fed <= 0.02 && pop > 0 && tick >= leaveAt[v])
            {
                if (leaveAt[v] > 0) Leave(run, ref k, v);
                leaveAt[v] = tick + LeaveEvery;
            }
            else if (fed > 0.1) leaveAt[v] = 0;
            // --- the jobs: more at foraging the less there is in store
            forage = System.Math.Min(0.85 - guard, forage + 0.2 * System.Math.Max(0.0, 1.0 - food)) * System.Math.Max(0.12, System.Math.Min(1.0, 1.0 - (food - 1.5) / 3.0));
            k.tribeHome[a + SimKernel.V_JOBS] = forage; k.tribeHome[a + SimKernel.V_JOBS + 1] = forage + guard; k.tribeHome[a + SimKernel.V_JOBS + 2] = forage + guard + 0.6 * (1.0 - forage - guard);
            if (tick >= patchAt[v]) { patchAt[v] = tick + ScoutEvery; Patches(ref k, v, tick, hx, hy, hz, diet, dirX, dirY); }
            int danger = Danger(k, v, hx, hy, hz), was = (int)k.tribeHome[a + SimKernel.V_DANGER] - 1;
            if (danger >= 0) dangerAt[v] = tick;
            else if (was >= 0 && k.alive[was] && tick - dangerAt[v] < DangerKept) danger = was;               // (they stay wary a while)
            k.tribeHome[a + SimKernel.V_DANGER] = danger + 1;
            k.tribeHome[a + SimKernel.V_STAMP] = tick;
            k.tribeHome[a + SimKernel.V_ON] = 1.0;
        }

        static void Eat(ref SimKernel k, double x, double y, double z, double want)
        {
            int hi = (int)k.glob[5];
            for (int s = 0; s < hi && want > 0.0; s++)
            {
                if (k.storeFood[s] <= 0.0 || SimPlanet.Dist3(k.storePos[s * 3], k.storePos[s * 3 + 1], k.storePos[s * 3 + 2], x, y, z) > HomeR) continue;
                double take = System.Math.Min(want, k.storeFood[s]);
                k.storeFood[s] -= take; k.storeEaten[s] += take; want -= take;
            }
        }

        /// <summary>One of a starving village's grown gives up on it and lives wild again (a neighbour's or yours alike).</summary>
        void Leave(SimRun run, ref SimKernel k, int v)
        {
            var who = new List<int>();
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.VillageOf(j) == v && k.age[j] >= SimKernel.CHILD) who.Add(j);
            if (who.Count == 0) return;
            int i = who[rng.Next(who.Count)];
            for (int c = 0; c < 3; c++) k.site[i * 3 + c] = k.pos[i * 3 + c];
            if (v == SimKernel.VIL_PLAYER) { k.homeBound[i] = false; news.Add("Someone left your village: no food"); } else k.tribeOf[i] = 0;
        }

        /// <summary>Where its foragers go: up to VPATCH spots with most to pick (the mind's way counting for more), apart from each other. Meat
        /// eaters hunt on open ground round about. And what a trip brings now: by the season and how much there is.</summary>
        const int PatchFew = 3;                  // fewer places than this to pick: look further, then make do
        void Patches(ref SimKernel k, int v, long tick, double hx, double hy, double hz, double diet, double dirX, double dirY)
        {
            int a = SimKernel.VT_AT + v * SimKernel.VW, n = 0;
            double l = System.Math.Max(1e-6, System.Math.Sqrt(dirX * dirX + dirY * dirY)); if (l > 1e-5) { dirX /= l; dirY /= l; }
            double sum = 0.0;
            for (double most = PatchMax; diet <= 0.5 && n < PatchFew && most <= 2.0 * PatchMax; most *= 2.0)
            {   // (bare ground round home: they walk further)
                n = 0; sum = 0.0;
                var spots = new List<(double score, int b)>();
                SimPlanet.OffsetPoint(hx, hy, hz, dirX * 10.0, dirY * 10.0, out double mx, out double my, out double mz);
                for (int b = 0; b < k.nb; b++)
                {
                    if (k.bfallow[b] != 0 || k.bvig[b] <= 0.0 || k.berries[b] + k.bleaf[b * 3] < 0.05) continue;
                    double x = k.bpos[b * 3], y = k.bpos[b * 3 + 1], z = k.bpos[b * 3 + 2], d = SimPlanet.Dist3(x, y, z, hx, hy, hz);
                    if (d < PatchMin || d > most || k.wsd[SimPlanet.CellOf(x, y, z, SimKernel.NWW)] > 0f) continue;
                    double way = (d - SimPlanet.Dist3(x, y, z, mx, my, mz)) / 10.0;                          // -1 .. 1: the mind's way or not
                    spots.Add(((k.berries[b] + 0.5 * k.bleaf[b * 3]) * (1.0 + 0.3 * way) * (1.3 - d / most), b));
                }
                spots.Sort((p, q) => q.score != p.score ? q.score.CompareTo(p.score) : p.b.CompareTo(q.b));
                foreach (var (_, b) in spots)
                {
                    if (n == SimKernel.VPATCH) break;
                    double x = k.bpos[b * 3], y = k.bpos[b * 3 + 1], z = k.bpos[b * 3 + 2]; bool near = false;
                    for (int q = 0; q < n && !near; q++) near = SimPlanet.Dist3(k.tribeHome[a + SimKernel.V_PATCH + q * 3], k.tribeHome[a + SimKernel.V_PATCH + q * 3 + 1], k.tribeHome[a + SimKernel.V_PATCH + q * 3 + 2], x, y, z) < 5.0;
                    if (near) continue;
                    Put(ref k, v, SimKernel.V_PATCH + n++ * 3, x, y, z);
                    sum += System.Math.Min(1.0, (k.berries[b] + 0.5 * k.bleaf[b * 3]) / (0.4 * SimRun.BERRY_MAX));
                }
            }
            if (diet > 0.5)
                for (int q = 0; q < SimKernel.VPATCH; q++)
                {
                    double an = (q + rng.NextDouble()) * System.Math.PI / 4, r = 18.0 + 16.0 * rng.NextDouble();
                    SimPlanet.OffsetPoint(hx, hy, hz, System.Math.Cos(an) * r, System.Math.Sin(an) * r, out double x, out double y, out double z);
                    Put(ref k, v, SimKernel.V_PATCH + n * 3, x, y, z);
                    if (Dry(k, v, SimKernel.V_PATCH + n * 3)) { n++; sum += 0.7; }
                }
            for (int q = 0; q < 24 && n < PatchFew; q++)
            {   // still next to nothing: roots, grubs, what the shore gives; thin, but never nothing
                double an = rng.NextDouble() * 2.0 * System.Math.PI, r = PatchMin + 25.0 * rng.NextDouble();
                SimPlanet.OffsetPoint(hx, hy, hz, System.Math.Cos(an) * r, System.Math.Sin(an) * r, out double x, out double y, out double z);
                Put(ref k, v, SimKernel.V_PATCH + n * 3, x, y, z);
                if (Dry(k, v, SimKernel.V_PATCH + n * 3)) { n++; sum += 0.7; }
            }
            k.tribeHome[a + SimKernel.V_PATCHN] = n;
            stand[v] = sum / SimKernel.VPATCH;
            double best = 1e-6; for (int s = 0; s < 12; s++) best = System.Math.Max(best, Season.Growth(k, hx, hy, hz, tick + s * SimPlanet.YEAR / 12));
            double season = System.Math.Min(1.0, Season.Growth(k, hx, hy, hz, tick) / best);
            if (v == SimKernel.VIL_PLAYER) fishSeason = season;
            k.tribeHome[a + SimKernel.V_YIELD] = (0.4 + 0.6 * season) * (0.4 + 0.6 * stand[v]);
        }

        /// <summary>What threatens a village now: raiders on their way in, or a hunter after one of them (its slot; -1: nothing).</summary>
        static int Danger(in SimKernel k, int v, double hx, double hy, double hz)
        {
            int best = -1; double bd = DangerR;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || k.age[j] < SimKernel.YOUNG) continue;
                int o = k.VillageOf(j);
                if (o == v) continue;
                bool foe = k.HostileTo(j, v) || (o < 0 && !k.IsPlayer(j) && k.genes[j * SimKernel.NG + 7] > 0.5 && k.attA[j] > 0.3 && k.aaA[j] >= 0 && k.VillageOf((int)k.aaA[j]) == v);
                if (!foe) continue;
                double d = SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], hx, hy, hz);
                if (d < bd) { bd = d; best = j; }
            }
            return best;
        }
    }
}
