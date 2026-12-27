// Villagers (TRIBAL.md section 14): an animal that lives in a village (a neighbouring tribe's, or the player's once it is a
// tribe) doesn't run its brain. It has a job and a day: it picks a place to go, walks there, does something for a while,
// and picks the next. Nobody forages for itself: foragers bring loads to the village's stores and everyone eats from them
// (EvoTribes.Village.cs, which also decides births, hunger, the shares of each job, danger and war). Bodies still count (pace,
// bite, armour) and are still inherited from two parents. PhaseA and PhaseB hand villagers over on their first line, so an
// animal outside a village never comes here.
using Unity.Collections;
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        // All of it lives in tribeHome after the homes (an array more would push the kernel past what Mono passes by value):
        // per village (the tribes by slot, the player's last) VW numbers from VT_AT, then per animal VS numbers from VA_AT.
        public const int NVIL = NTRIBE + 1, VIL_PLAYER = NTRIBE, VW = 112, VS = 6, VT_AT = NTRIBE * 3, VA_AT = VT_AT + NVIL * VW, TRIBE_HOME_LEN = CATCH_AT + MAXN;     // (the ways over the water: SimKernel.Ways; fishing: SimKernel.Fish)
        // a village: on, home, larder, hearth (x, y, z each), how well fed (0..1), births (per grown one a tick), jobs (shares,
        // running totals: forager, guard, crafter; the rest keep house), danger (the animal's slot + 1), the order in force and its
        // goal, what a forager's trip brings now (x a load), then counts and places: huts, work places, foraging patches
        public const int V_ON = 0, V_HOME = 1, V_LARDER = 4, V_HEARTH = 7, V_FED = 10, V_BIRTH = 11, V_JOBS = 12, V_DANGER = 15, V_ORDER = 16, V_GOAL = 17,
                         V_YIELD = 20, V_HUTN = 21, V_WORKN = 22, V_PATCHN = 23, V_HUTS = 24, V_WORK = V_HUTS + NHUT * 3, V_PATCH = V_WORK + VWORK * 3, V_STAMP = V_PATCH + VPATCH * 3, V_PARTY = V_STAMP + 1, V_FOE = V_STAMP + 2, V_ANGRY = V_STAMP + 3;
        public const int VWORK = 8, VPATCH = 8;
        // orders: everyone to the goal (follow, gather, move home); the war party gathers there; the war party goes there to raid
        public const int VO_NONE = 0, VO_ALL = 1, VO_MUSTER = 2, VO_MARCH = 3;
        // a villager: where it's going (x, y, z), when it's done with this (tick), what it's doing (VK_*), 1 once it's there
        public const int A_AT = 0, A_UNTIL = 3, A_KIND = 4, A_THERE = 5;
        public const int VK_NONE = 0, VK_SLEEP = 1, VK_HEARTH = 2, VK_FORAGE = 3, VK_DROP = 4, VK_CRAFT = 5, VK_GUARD = 6, VK_PLAY = 7, VK_KEEP = 8, VK_ORDER = 9, VK_HIDE = 10, VK_FIGHT = 11;
        public const int JOB_FORAGE = 0, JOB_GUARD = 1, JOB_CRAFT = 2, JOB_KEEP = 3, JOB_CHILD = 4;
        public const long ELDER = 3000;                       // from this age it no longer counts against the room there is for children
        public const long CHILD = 700;                        // younger than this it plays (and hides from danger)
        // a blow in a fight between villages does STRIKE of the harm; one beaten down to WAR_SPARED of its strength is finished off only WAR_FINISH of the time
        const double WAR_CLOSE = 4.0, WAR_NEAR = 2.5, WAR_PUSH = 1.2, STRIKE = 2.5, WAR_SPARED = 0.25, WAR_FINISH = 0.12;
        public const long V_ANGER = 600;
        // wild hunters: villagers look out for each other, so a hunter's bite does WILD_BITE of its harm, and WILD_HOME of it within
        // WILD_NEAR of home (the fire, the huts, the neighbours) or in a war party out together. Nobody but the village (and raiders) eats from its stores (VillageStore).
        const double WILD_BITE = 0.35, WILD_HOME = 0.1, WILD_NEAR = 20.0;
        const double V_REACH = 0.9, V_HEAL = 0.002, V_LOAD = 6.0, V_MINPACE = 0.1;

        double Vil(int v, int f) => tribeHome[VT_AT + v * VW + f];
        /// <summary>The village animal i lives in (a tribe's slot, VIL_PLAYER), or -1. A player's own animal lives by its own rules.</summary>
        public int VillageOf(int i)
        {
            if (!tribeOf.IsCreated) return -1;
            int v = tribeOf[i] > 0 ? tribeOf[i] - 1 : homeBound[i] ? VIL_PLAYER : -1;
            if (v < 0 || tribeHome[VT_AT + v * VW + V_ON] == 0.0 || IsPlayer(i)) return -1;
            return v;
        }
        /// <summary>Is villager i (or a player) one of a war party against village v, or a player its people are angry with?</summary>
        public bool HostileTo(int i, int v)
        {
            int s = SideOf(i);
            return s > 0 && s - 1 != v && ((Raids(s, v + 1) && WarParty(i)) || (Angry(v) && IsPlayer(i)));
        }
        /// <summary>How much of a wild hunter's bite a villager feels.</summary>
        double WildBite(int i)
        {
            int v = VillageOf(i), h = VT_AT + v * VW + V_HOME;
            if (Vil(v, V_ORDER) >= VO_MUSTER && WarParty(i)) return WILD_HOME;
            return Dist3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], tribeHome[h], tribeHome[h + 1], tribeHome[h + 2]) < WILD_NEAR ? WILD_HOME : WILD_BITE;
        }
        /// <summary>Is store s part of a village's larder?</summary>
        bool VillageStore(int s)
        {
            if (!tribeOf.IsCreated) return false;
            for (int v = 0; v < NVIL; v++)
            {
                int l = VT_AT + v * VW + V_LARDER;
                if (tribeHome[VT_AT + v * VW + V_ON] != 0.0 && Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tribeHome[l], tribeHome[l + 1], tribeHome[l + 2]) < LARDER_R + STORE_MERGE) return true;
            }
            return false;
        }
        /// <summary>A villager's own die (0..1): the same for one id and salt every time.</summary>
        public static double VHash(long id, long salt) => (Mix((ulong)id * 0x9E3779B97F4A7C15UL ^ (ulong)salt * 0xD6E8FEB86659FD93UL) >> 11) * (1.0 / 9007199254740992.0);
        /// <summary>Its job (JOB_*): a child's until it's CHILD old, then by its own die against the village's shares.</summary>
        public int JobOf(int i, int v)
        {
            if (age[i] < CHILD) return JOB_CHILD;
            double u = VHash(ids[i], 1);
            for (int q = 0; q < 3; q++) if (u < Vil(v, V_JOBS + q)) return q;
            return JOB_KEEP;
        }
        /// <summary>What villager i is doing (VK_*), and whether it's there yet; VK_NONE outside a village.</summary>
        public int VillagerDoing(int i, out bool there)
        {
            there = false;
            if (VillageOf(i) < 0) return VK_NONE;
            there = tribeHome[VA_AT + i * VS + A_THERE] != 0.0;
            return (int)tribeHome[VA_AT + i * VS + A_KIND];
        }

        void VGo(int i, int kind, double x, double y, double z)
        {
            int a = VA_AT + i * VS;
            if ((int)tribeHome[a + A_KIND] == kind && tribeHome[a + A_THERE] != 0.0 && Dist3(tribeHome[a], tribeHome[a + 1], tribeHome[a + 2], x, y, z) < 0.1) { tribeHome[a + A_UNTIL] = tick + VDwell(i, kind); return; }      // (stays on)
            tribeHome[a] = x; tribeHome[a + 1] = y; tribeHome[a + 2] = z; tribeHome[a + A_KIND] = kind; tribeHome[a + A_THERE] = 0.0;
            tribeHome[a + A_UNTIL] = tick + 500;                // not there by then: something else
        }
        /// <summary>Go to a place, to its own spot round it: r out, on its own side.</summary>
        void VGoRound(int i, int kind, int at, double r, long salt)
        {
            double a = VHash(ids[i], salt) * 2.0 * math.PI;
            OffsetPoint(tribeHome[at], tribeHome[at + 1], tribeHome[at + 2], math.cos(a) * r, math.sin(a) * r, out double x, out double y, out double z);
            VGo(i, kind, x, y, z);
        }

        /// <summary>What next? By what it carries, the hour and its job.</summary>
        void VillagerPick(int i, int v, double hour)
        {
            int V = VT_AT + v * VW;
            if (carry[i] > 0.0) { VGoRound(i, v == VIL_PLAYER && tribeHome[CATCH_AT + i] != 0.0 ? VK_LAND : VK_DROP, V + V_LARDER, 1.2, 2); return; }
            int job = JobOf(i, v);
            hour += (VHash(ids[i], 3) - 0.5) * 0.9;                 // nobody keeps the same hours
            bool night = hour >= BED_AT || hour < RISE_AT, fireside = hour >= EVENING_AT || hour < MORNING_END;
            long turn = tick / 40;
            if (night && !(job == JOB_GUARD && (ids[i] & 1) == 0))
            {
                int hn = (int)tribeHome[V + V_HUTN];
                if (v == VIL_PLAYER && outN > 0 && ids[i] % (outN + 1) != 0) { HomeOf(i, out double ox, out double oy, out double oz); VGo(i, VK_SLEEP, ox, oy, oz); }
                else if (hn > 0) { int h = (int)(((VillageKey(i) * 2654435761L) & 0x7fffffffL) % hn); VGoRound(i, VK_SLEEP, V + V_HUTS + h * 3, 0.5, 4); }
                else VGoRound(i, VK_SLEEP, V + V_HEARTH, 2.4 + 1.4 * VHash(ids[i], 5), 4);
                return;
            }
            if (fireside && job != JOB_GUARD) { VGoRound(i, VK_HEARTH, V + V_HEARTH, 2.1 + 1.3 * VHash(ids[i], 5), 6); return; }
            int wn = (int)tribeHome[V + V_WORKN], pn = (int)tribeHome[V + V_PATCHN];
            if (job == JOB_FORAGE && GoFish(i, v)) return;
            if (job == JOB_FORAGE && pn > 0) { VGoRound(i, VK_FORAGE, V + V_PATCH + (int)(VHash(ids[i], 100 + turn) * pn) * 3, 1.0, 101 + turn); return; }
            if (job == JOB_GUARD) { VGoRound(i, VK_GUARD, V + V_HOME, 13.0 + 4.0 * VHash(ids[i], turn), 200 + turn); return; }
            if (job == JOB_CHILD) { VGoRound(i, VK_PLAY, V + V_HEARTH, 3.0 + 5.0 * VHash(ids[i], 300 + turn), 301 + turn); return; }
            double u = VHash(ids[i], 400 + turn);
            if (wn > 0 && (job == JOB_CRAFT || u < 0.45)) { VGoRound(i, VK_CRAFT, V + V_WORK + (int)(VHash(ids[i], 401 + turn) * wn) * 3, 1.5, 402 + turn); return; }
            if (u < 0.75) VGoRound(i, VK_KEEP, V + V_HEARTH, 2.2, 403 + turn); else VGoRound(i, VK_KEEP, V + V_LARDER, 1.8, 404 + turn);
        }

        /// <summary>Its work can wait: it's evening.</summary>
        bool DayOver(int i, int v, int kind, double hour) => hour >= EVENING_AT + 0.45 && (kind == VK_CRAFT || kind == VK_KEEP || kind == VK_PLAY) && JobOf(i, v) != JOB_GUARD;

        /// <summary>How long it stays at what it's come to do (ticks; 10 a second).</summary>
        long VDwell(int i, int kind) => kind == VK_FORAGE ? 22 : kind == VK_CRAFT ? 60 + (long)(70 * VHash(ids[i], tick)) : kind == VK_GUARD ? 14 + (long)(20 * VHash(ids[i], tick))
            : kind == VK_PLAY ? 4 + (long)(16 * VHash(ids[i], tick)) : kind == VK_KEEP ? 30 + (long)(40 * VHash(ids[i], tick)) : kind == VK_DROP || kind == VK_LAND ? 6 : kind == VK_FISH ? FishFor(FishPlace(i, VIL_PLAYER) is int f && f >= 0 && tribeHome[f + F_BOAT] != 0.0) : 25;

        /// <summary>A villager's PhaseA: look after itself, pick what to do, walk or do it.</summary>
        void VillagerA(int i, int v)
        {
            int si = i * NS, so = i * NSOC, V = VT_AT + v * VW, a = VA_AT + i * VS;
            double max = stats[si + 3], px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            // what a brain would have left for PhaseB: nothing
            aaA[i] = -1; adA[i] = 1e9; attA[i] = 0.0; alarmA[i] = false; heard[i] = -1; seedA[i] = false; hasParA[i] = false; filtTake[i] = 0.0;
            flying[i] = false; burrowed[i] = false; scanD[i * SCD + 12] = 0.0; hyd[i] = 1.0; poison[i] = 0.0; gut[i * 3] = -1; hop[i] = 0;
            for (int q = 0; q < DR; q++) drain[i * DR + q] *= DRAIN_KEEP;
            if (blind[i] > 0) blind[i] -= 1;
            if (jump_cd[i] > 0) jump_cd[i] -= 1;
            if (ink_cd[i] > 0) ink_cd[i] -= 1;
            if (ink_flash[i] > 0) ink_flash[i] -= 1;
            if ((act[i] & 255) > 0) { act[i] -= 1; if ((act[i] & 255) == 0) act[i] = 0; }
            if (soc[so + SOC_CALL] > 0) soc[so + SOC_CALL] -= 1;
            if (soc[so + SOC_CALLCD] > 0) soc[so + SOC_CALLCD] -= 1;
            if (soc[so + SOC_STORYCD] > 0) soc[so + SOC_STORYCD] -= 1;
            int wc = CellOf(px, py, pz, NWW);
            bool wet = wsd[wc] > 0.0;
            tstat[i] = Temperature(clim, px, py, pz, tick, Daylight(px, py, pz, sx, sy, sz), elev[wc]);
            // its strength follows how well the village eats; wounds heal the same way
            double want = (0.42 + 0.53 * tribeHome[V + V_FED]) * max;
            energy[i] += math.max(-V_HEAL * max, math.min(V_HEAL * max, want - energy[i]));
            double burn = fireOn ? FireHurt(i, wc, wet, false) : 0.0;
            if (burn > 0.0) { energy[i] -= burn; drain[i * DR + 4] += burn; }

            // --- what it's doing: a fight, danger, an order, or its own day
            bool child = age[i] < CHILD, fit = !child && energy[i] > WAR_BROKEN * max;
            double pace = 0.62, foeD = 1e9; int foe = -1;
            int order = (int)tribeHome[V + V_ORDER];
            bool party = WarParty(i), away = party && fit && (order == VO_MUSTER || order == VO_MARCH);       // away: on a raid, it's there for the food
            if (fit) foe = Enemy(i, px, py, pz, out foeD);
            bool hurt = tick - painT[i] < 30;                     // bitten a moment ago: that's worth a fight, or waking for
            double range = away ? (hurt ? WAR_CLOSE : WAR_PUSH) : JobOf(i, v) == JOB_GUARD ? WAR_SEE : hurt ? WAR_CLOSE : (int)tribeHome[a + A_KIND] == VK_SLEEP ? 0.0 : WAR_NEAR;
            if (foe >= 0 && (carry[i] > 0.0 || foeD > range)) foe = -1;       // the guards go for raiders; the rest only fight what's upon them, and one with a load just runs
            int danger = (int)tribeHome[V + V_DANGER] - 1;
            if (danger >= 0 && (danger >= MAXN || !alive[danger])) danger = -1;
            double dangerD = danger >= 0 ? Dist3(OPos(danger, 0), OPos(danger, 1), OPos(danger, 2), px, py, pz) : 1e9;
            if (away && dangerD > WAR_CLOSE) danger = -1;
            if (foe < 0 && danger >= 0 && fit && dangerD < 40.0 && JobOf(i, v) == JOB_GUARD) { foe = danger; foeD = dangerD; }
            int kind = (int)tribeHome[a + A_KIND];
            if (foe >= 0)
            {
                VGo(i, VK_FIGHT, OPos(foe, 0), OPos(foe, 1), OPos(foe, 2)); pace = 1.0;
                aaA[i] = foe; adA[i] = foeD; attA[i] = 1.0;
            }
            else if (danger >= 0 && dangerD < (child ? 18.0 : VillageOf(danger) >= 0 ? 8.0 : 3.5))
            {   // the young to the huts; the rest in from its way
                if (kind != VK_HIDE)
                {
                    int hn = (int)tribeHome[V + V_HUTN];
                    if (hn > 0) VGoRound(i, VK_HIDE, V + V_HUTS + (int)(VHash(ids[i], 7) * hn) * 3, 0.5, 8); else VGoRound(i, VK_HIDE, V + V_HEARTH, 2.0, 8);
                }
                pace = 1.0;
            }
            else if (rally[i] > 0 && Leader(G_CALLER) >= 0)
            {   // the player's call
                rally[i] -= 1; pace = 1.0; int cs = Leader(G_CALLER);
                double ra = VHash(ids[i], 9) * 2.0 * math.PI;
                OffsetPoint(OPos(cs, 0), OPos(cs, 1), OPos(cs, 2), math.cos(ra) * 3.5, math.sin(ra) * 3.5, out double gx, out double gy, out double gz);
                VKeep(i, VK_ORDER, gx, gy, gz);
            }
            else if (order == VO_ALL || (party && fit && (order == VO_MUSTER || (order == VO_MARCH && carry[i] <= 0.0))))
            {
                double ra = VHash(ids[i], 10) * 2.0 * math.PI, rr = order == VO_MARCH ? 1.0 + 1.5 * VHash(ids[i], 11) : 1.5 + 2.5 * VHash(ids[i], 11);
                OffsetPoint(tribeHome[V + V_GOAL], tribeHome[V + V_GOAL + 1], tribeHome[V + V_GOAL + 2], math.cos(ra) * rr, math.sin(ra) * rr, out double gx, out double gy, out double gz);
                VKeep(i, VK_ORDER, gx, gy, gz); pace = 0.85;
            }
            else
            {
                if (kind == VK_NONE || kind == VK_FIGHT || kind == VK_ORDER || (kind == VK_HIDE && (danger < 0 || !child)) || (((tick + ids[i]) & 7) == 0 && DayOver(i, v, kind, LocalHour(px, py, sx, sy))) || tick >= (long)tribeHome[a + A_UNTIL])
                {   // done with that: a forager comes away with its load
                    if (kind == VK_FORAGE && tribeHome[a + A_THERE] != 0.0) { carry[i] = V_LOAD * tribeHome[V + V_YIELD]; tribeHome[CATCH_AT + i] = 0.0; }
                    else if (kind == VK_FISH && tribeHome[a + A_THERE] != 0.0) Catch(i, v);
                    VillagerPick(i, v, LocalHour(px, py, sx, sy));
                }
                kind = (int)tribeHome[a + A_KIND];
                pace = kind == VK_PLAY ? 0.95 : kind == VK_GUARD ? 0.5 : kind == VK_KEEP ? 0.6 : kind == VK_HEARTH || kind == VK_CRAFT ? 0.7 : 0.8;
            }
            kind = (int)tribeHome[a + A_KIND];

            // --- walk there, round the fire, the huts and the water; there, face what it came for
            double tx = tribeHome[a], ty = tribeHome[a + 1], tz = tribeHome[a + 2];
            double hx = hdir[i * 3], hy = hdir[i * 3 + 1], hz = hdir[i * 3 + 2], turn, spd = 0.0;
            Local(px, py, pz, hx, hy, hz, tx, ty, tz, out double dx, out double dy, out double d);
            double reach = kind == VK_FIGHT ? 0.4 : V_REACH; bool boards = false;
            if (v == VIL_PLAYER && tribeHome[WAYN_AT] != 0.0)
            {   // huts out on the water: by the walkways (to a point of them, all the way to it)
                double d0 = d; if (d0 > 2.5) tribeHome[a + A_THERE] = 0.0;
                if (kind == VK_FIGHT) tribeHome[ONWAY_AT + i] = 0.0; else boards = WayAim(i, px, py, pz, ref tx, ref ty, ref tz);
                if (d0 > reach && (tx != tribeHome[a] || ty != tribeHome[a + 1] || tz != tribeHome[a + 2])) { Local(px, py, pz, hx, hy, hz, tx, ty, tz, out dx, out dy, out d); reach = 0.1; d = math.max(d, 0.11); }
                if (boards) wet = false;
            }
            if (d > reach)
            {
                if (tribeHome[a + A_THERE] != 0.0 && d > 2.5) tribeHome[a + A_THERE] = 0.0;
                turn = math.max(-0.4, math.min(0.4, math.atan2(dy, dx)));
                if (kind != VK_FIGHT && !boards) turn += VillagerSteer(i, V, px, py, pz, hx, hy, hz, tx, ty, tz, d, wet);
                double top = wet ? math.max(stats[si + 10], 0.4 * stats[si + 1]) : stats[si + 1];
                spd = math.max(V_MINPACE, pace * top) * (0.55 + 0.45 * Young(i)) * (1.0 - math.min(0.8, 1.6 * math.abs(turn)));
                if (boards) spd *= math.max(0.04, 1.0 - 1.3 * math.abs(math.atan2(dy, dx)));      // (it turns first: the boards are narrow)
                if (preg[i] > 0) spd *= 0.85;
                spd = math.min(spd, math.max(0.02, d - 0.5 * reach)) * (1.0 - held[i]);
            }
            else
            {
                if (tribeHome[a + A_THERE] == 0.0) { tribeHome[a + A_THERE] = 1.0; if (kind != VK_FIGHT) tribeHome[a + A_UNTIL] = tick + VDwell(i, kind); }
                turn = 0.0;
                int face = kind == VK_HEARTH || kind == VK_KEEP || kind == VK_PLAY ? V + V_HEARTH : kind == VK_DROP || kind == VK_LAND ? V + V_LARDER : kind == VK_FISH && FishPlace(i, v) is int fp && fp >= 0 ? fp + F_LOOK : kind == VK_CRAFT ? VNearest(V + V_WORK, (int)tribeHome[V + V_WORKN], px, py, pz) : -1;
                if (face >= 0 || kind == VK_GUARD)
                {   // a guard looks out, everyone else at their work or the fire
                    int f = face >= 0 ? face : V + V_HOME;
                    Local(px, py, pz, hx, hy, hz, tribeHome[f], tribeHome[f + 1], tribeHome[f + 2], out double fx, out double fy, out _);
                    double an = face >= 0 ? math.atan2(fy, fx) : math.atan2(-fy, -fx);
                    if (math.abs(an) > 0.15) turn = math.max(-0.2, math.min(0.2, an));
                }
                if (kind == VK_FORAGE) Act(i, genes[i * NG + 7] > 0.5 ? ACT_MEAT : ACT_PLANT, 8);
                else if (kind == VK_HEARTH && VHash(ids[i], tick / 60) < 0.2) Act(i, genes[i * NG + 7] > 0.5 ? ACT_MEAT : ACT_PLANT, 10);      // supper
            }
            held[i] = 0.0;
            TurnDir(pos, hdir, i, turn);
            if (spd > 0.0) StepAlong(pos, hdir, i, spd);
            last_spd[i] = spd;
            if (spd < 0.05) still[i] += 1; else still[i] = 0;
            if (par) EatPrep(i, genes[i * NG + 7]);
        }

        /// <summary>The same doing as before with its goal moved, or a new one (orders: the goal may move every tick).</summary>
        void VKeep(int i, int kind, double x, double y, double z)
        {
            int a = VA_AT + i * VS;
            if ((int)tribeHome[a + A_KIND] != kind) { VGo(i, kind, x, y, z); return; }
            tribeHome[a] = x; tribeHome[a + 1] = y; tribeHome[a + 2] = z;
        }

        int VNearest(int at, int n, double px, double py, double pz)
        {
            int b = -1; double bd = 1e9;
            for (int q = 0; q < n; q++) { double d = Dist3(tribeHome[at + q * 3], tribeHome[at + q * 3 + 1], tribeHome[at + q * 3 + 2], px, py, pz); if (d < bd) { bd = d; b = at + q * 3; } }
            return b;
        }

        /// <summary>The turn that takes it round what's in the way (the hearth, huts it isn't going to) and along a shore.</summary>
        double VillagerSteer(int i, int V, double px, double py, double pz, double hx, double hy, double hz, double tx, double ty, double tz, double d, bool wet)
        {
            double t = 0.0; int hn = (int)tribeHome[V + V_HUTN];
            for (int q = -1; q < hn; q++)
            {
                int o = q < 0 ? V + V_HEARTH : V + V_HUTS + q * 3; double r = q < 0 ? 1.5 : 2.0;
                if (Dist3(tribeHome[o], tribeHome[o + 1], tribeHome[o + 2], tx, ty, tz) < r) continue;          // that's where it's going
                Local(px, py, pz, hx, hy, hz, tribeHome[o], tribeHome[o + 1], tribeHome[o + 2], out double ox, out double oy, out double od);
                if (od > r + 1.5 || ox < 0.0 || od > d + r) continue;
                t += (oy >= 0.0 ? -0.45 : 0.45) * math.saturate((r + 1.5 - od) / 1.5) * math.saturate(1.2 - math.abs(oy) / r);
            }
            if (!wet && d > 4.0)
            {   // water ahead: the drier side
                double lx = (py * hz - pz * hy) / R, ly = (pz * hx - px * hz) / R, lz = (px * hy - py * hx) / R;
                if (VWater(px + 3.0 * hx, py + 3.0 * hy, pz + 3.0 * hz))
                {
                    bool l = VWater(px + 2.0 * hx + 2.5 * lx, py + 2.0 * hy + 2.5 * ly, pz + 2.0 * hz + 2.5 * lz), r = VWater(px + 2.0 * hx - 2.5 * lx, py + 2.0 * hy - 2.5 * ly, pz + 2.0 * hz - 2.5 * lz);
                    if (!l || !r) t += !l && (r || VHash(ids[i], tick / 50) < 0.5) ? 0.5 : -0.5;                    // (both wet: it swims across)
                }
            }
            return t;
        }
        bool VWater(double x, double y, double z) => wsd[CellOf(x, y, z, NWW)] > 0.0;

        /// <summary>A villager's PhaseB: the plant it picks, the store it fills or raids, blows, age, and young.</summary>
        void VillagerB(int i, int v)
        {
            if (parB) prs = PrSeed(prSeed, tick, ids[i]);
            int si = i * NS, V = VT_AT + v * VW, a = VA_AT + i * VS;
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            int kind = (int)tribeHome[a + A_KIND]; bool there = tribeHome[a + A_THERE] != 0.0;
            if (kind == VK_FORAGE && there && genes[i * NG + 7] <= 0.5)
            {   // the fruit it picks is gone from the plant
                int cn = CellOf(px, py, pz, NFC), best = -1; double bd = 3.0;
                for (int ox = -1; ox < 2; ox++)
                    for (int oy = -1; oy < 2; oy++)
                    {
                        int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        for (long b = c >= 0 ? bgrid_head[c] : -1; b >= 0; b = bgrid_next[(int)b])
                        {
                            double d = Dist3(bpos[(int)b * 3], bpos[(int)b * 3 + 1], bpos[(int)b * 3 + 2], px, py, pz);
                            if (d < bd) { bd = d; best = (int)b; }
                        }
                    }
                if (best >= 0) berries[best] = math.max(0.0, berries[best] - 0.02);
            }
            else if (carry[i] > 0.0)
            {
                double x = tribeHome[V + V_LARDER], y = tribeHome[V + V_LARDER + 1], z = tribeHome[V + V_LARDER + 2];
                if (Dist3(px, py, pz, x, y, z) < STORE_DROP)
                {
                    int best = -1, hi = (int)glob[5], meat = LoadMeat(i); double bd = STORE_MERGE;
                    for (int s = 0; s < hi; s++)
                    {
                        if (storeFood[s] <= 0.0 || storeMeat[s] != meat) continue;
                        double d = Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], x, y, z);
                        if (d < bd) { bd = d; best = s; }
                    }
                    double load = carry[i]; carry[i] = 0.0;
                    if (best >= 0) storeFood[best] += load; else if (parB) OpAt(OP_STORE, i, 0, load, x, y, z); else NewStoreNow(i, x, y, z, load);
                    if (there) tribeHome[a + A_UNTIL] = tick + 4;
                }
            }
            else if ((int)tribeHome[V + V_ORDER] == VO_MARCH && RaidOf(v) >= 0 && WarParty(i) && energy[i] > WAR_BROKEN * stats[si + 3])
            {   // a raider at the store it came for: a full load, and home with it
                int hi = (int)glob[5], F = VT_AT + RaidOf(v) * VW + V_LARDER;
                for (int s = 0; s < hi && carry[i] <= 0.0; s++)
                {
                    if (storeFood[s] < 0.5 || Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], px, py, pz) > 4.0) continue;
                    if (Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tribeHome[F], tribeHome[F + 1], tribeHome[F + 2]) > LARDER_R + STORE_MERGE) continue;
                    double take = math.min(storeFood[s], V_LOAD);
                    storeFood[s] -= take; carry[i] = take; tribeHome[CATCH_AT + i] = 0.0; tribeStolen[v < NTRIBE ? v : LOOT_PLAYER] += take;
                    tribeHome[a + A_KIND] = VK_NONE;
                    Act(i, ACT_PLANT, 14);
                }
            }
            int aa = aaA[i];
            if (aa >= 0 && alive[aa] && attA[i] > 0.3 && Dist3(px, py, pz, pos[aa * 3], pos[aa * 3 + 1], pos[aa * 3 + 2]) < stats[si + 4] + stats[si + 21] + 0.5 * genes[aa * NG] + 0.6) Strike(i, aa);

            age[i] += 1;
            if (energy[i] <= 0.0 || age[i] > MAX_AGE)
            {
                alive[i] = false; dead_tick[i] = tick;
                DropCarcass(px, py, pz, CARCASS_MEAT * stats[si] * Grown(i));
                Ev(energy[i] <= 0.0 ? DeathCause(i) : EV_OLD, i, -1);
                return;
            }
            if (preg[i] > 0) { if (--preg[i] == 0) { if (parB) Op(OP_DELIVER, i); else Deliver(i); } }
            else if (age[i] > CHILD && tribeHome[V + V_BIRTH] > 0.0 && tick - tribeHome[V + V_STAMP] < 200 && Rnd() < tribeHome[V + V_BIRTH])
            {
                int mate = VillageMate(i, v);
                if (mate < 0) return;                       // no one here but close family
                pregN[i] = 1; pregK[i] = 12.0 * stats[si]; pregE[i] = pregK[i]; preg[i] = math.max(1L, gestTicks);
                pregMate[i] = true; pregMateId[i] = ids[mate];
                for (int q = 0; q < NG; q++) mateGenes[i * NG + q] = genes[mate * NG + q];
                for (int q = 0; q < NW; q++) mateBrain[i * NW + q] = gbrain[mate * NW + q];
                if (nEv < nEvMax) Ev(EV_MATE, i, mate);
            }
        }

        /// <summary>1 if what a villager carries is meat (stores keep meat and fruit apart); everyone else carries fruit.</summary>
        int LoadMeat(int i) => VillageOf(i) >= 0 && (genes[i * NG + 7] > 0.5 || tribeHome[CATCH_AT + i] != 0.0) ? 1 : 0;

        /// <summary>The nearest grown villager within MATE_R that isn't its parent, young or sibling.</summary>
        int VillageMate(int i, int v)
        {
            int cn = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NFC), best = -1; double bd = MATE_R;
            for (int ox = -MATE_CELLS; ox <= MATE_CELLS; ox++)
                for (int oy = -MATE_CELLS; oy <= MATE_CELLS; oy++)
                {
                    int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    for (long jl = c >= 0 ? grid_head[c] : -1; jl >= 0; jl = grid_next[(int)jl])
                    {
                        int j = (int)jl;
                        if (j == i || (parB ? !alive0[j] || Age0(j) <= CHILD : !alive[j] || age[j] <= CHILD) || VillageOf(j) != v) continue;
                        if (parent[j] == ids[i] || parent[i] == ids[j] || (parent[i] >= 0 && parent[i] == parent[j])) continue;
                        double d = Dist3(pos[j * 3], pos[j * 3 + 1], pos[j * 3 + 2], pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                        if (d < bd) { bd = d; best = j; }
                    }
                }
            return best;
        }

        /// <summary>A villager's blow (at an enemy, or at a hunter come too near): its own bite against the other's armour, scaled so
        /// a fight takes a while (WAR_BITE), and never nothing (WAR_MIN).</summary>
        void Strike(int i, int aa)
        {
            int si = i * NS, sa = aa * NS, soa = aa * NSOC;
            if (IsPlayer(aa) && attA[aa] <= 0.3 && energy[aa] <= WAR_SPARED * stats[sa + 3]) return;       // you're beaten and not biting: they let you go
            if (SideOf(aa) > 0 && !IsPlayer(aa) && attA[aa] <= 0.3 && energy[aa] <= WAR_SPARED * stats[sa + 3]) return;      // so with anyone beaten who's given up: they limp home
            Act(i, ACT_BITE, 14);
            double dmg = math.max(WAR_MIN, (stats[si + 14] * Young(i) - 0.5 * stats[sa + 5]) * WAR_BITE) * (1.0 + PACK_BONUS * math.min(3L, soc[soa + SOC_BITTEN]));
            soc[soa + SOC_BITTEN] += 1;
            painT[aa] = tick;
            int side = SideOf(aa);
            double hit = dmg * STRIKE * stats[sa + 22], floor = WAR_SPARED * stats[sa + 3];
            if (side > 0 && energy[aa] - hit < floor && Rnd() > WAR_FINISH) { energy[aa] = math.min(energy[aa], floor); return; }      // beaten: mostly let go, to limp home
            energy[aa] -= math.min(energy[aa], hit);
            if (energy[aa] > 0.0) return;
            alive[aa] = false; kills[i] += 1; dead_tick[aa] = tick;
            if (side > 0) tribeStolen[WAR_DEAD_AT + side - 1] += 1.0;
            DropCarcass(pos[aa * 3], pos[aa * 3 + 1], pos[aa * 3 + 2], CARCASS_MEAT * stats[sa] * Grown(aa));
            Ev(EV_KILLED, aa, i);
        }
    }
}
