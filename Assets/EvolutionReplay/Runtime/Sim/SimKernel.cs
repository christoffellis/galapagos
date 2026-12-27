// Port of sim.step() (sim.py) to Burst.
//
// The per-animal body of step() is split in two:
//   PhaseA(i)  look, think, move, pay running costs: writes only animal i's own state
//   PhaseB(i)  nurse, drop seeds, eat, attack, die, give birth: touches plants, carcasses, other animals, the RNG
//
// Serial mode (par = false) runs PhaseA(i); PhaseB(i) for each i in order, reading everyone's live state. That is
// exactly the Python loop, operation for operation, so a tick matches Numba to rounding (validated by compare.py).
// Since then the model itself has moved on from sim.py (CARCASS_MEAT, no biting close family), so compare.py would need
// the same changes to match again.
//
// Parallel mode (par = true) runs PhaseA for all animals at once across worker threads, reading the others'
// positions/headings/etc. from a snapshot taken at the start of the tick, then PhaseB serially. Everything that
// writes shared state (events, seeds, nursing) is deferred to PhaseB. The behaviour is the same model, but
// animals see each other as they were at the start of the tick instead of half-updated, so runs diverge from
// Python's (statistically equivalent, not bit-identical).
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        // ---------------------------------------------------------------- constants (sim.py)
        // MAXN: the most animals alive at once (the slots); a birth into a full world does not happen (NewAnimal)
        public const int MAXN = 5000, NB_BASE = 4800, NCAR = 10000, NFC = 55, NCELL = 6 * NFC * NFC, KMAX = 7, KS = 2 * KMAX + 1;
        public const int NBR_W = KS * KS, NWW = 248;
        public const int NG = SimTables.NG, NS = 35, NPG = 12, NSOC = 7, NI = 55, NH = 16, NO = 5, NW = NI * NH + NH * NO;
        const double CELL = 10.0, BERRY_MAX = 8.0;
        const double COMFORT = 0.2, THERM = 0.07, THIRST = 1.0 / 1200, DRINK = 0.08, DRINK_RANGE = 3.0, DEHYD = 0.02, WATER_SMELL = 60.0;
        const double BUSH_TRAMPLE = 1.0 / 350, BUSH_HEAL = 1.0 / 2500; const long BUSH_FALLOW = 3000;
        const int K_NUT = 5;
        const int PG_H = 0, PG_TH = 1, PG_SU = 2, PG_CO = 3, PG_FH = 7, PG_WR = 8, PG_BL = 9, PG_SC = 10;
        const double SWALLOW = 0.02; const long GUT_MIN = 350, GUT_VAR = 550;
        public const double KIN_CD = 0.2; const double KIN_NEAR = 15.0; public const long YOUNG = 500;
        public const long MAX_AGE = 4000;                 // dies of old age past this many ticks
        const double NURSE = 0.03; const long CALL_TICKS = 12, CALL_CD = 150; const double CALL_COST = 0.4, CALL_HEAR = 25.0;
        const double CONFUSE_PER = 0.035, PACK_BONUS = 0.35;
        // meat in a carcass per unit of body mass. Eating it gives 4 * diet energy per unit, so a carcass is worth at most
        // 12 x mass, exactly what a parent pays for a child: killing and eating your own young can't make a profit
        // (at 5.0, as in sim.py, it returned ~19 x mass and hunters evolved into legless cannibal families; at 2.5
        // hunting was too thin and the predators died out by ~70k ticks).
        // (SimConfig.meatValue, 0.25 by default, now lifts a full meat eater's take to ~13.5 x mass; the kin bite rule is what
        // keeps packs from farming their own young, and hunter-on-hunter kills stayed under 1% in testing.)
        const double CARCASS_MEAT = 3.0;
        const int SOC_CALL = 0, SOC_CALLCD = 1, SOC_PSLOT = 2, SOC_UNBUR = 3, SOC_STORYCD = 4, SOC_BITTEN = 5, SOC_KIN = 6;
        const double LEG_DRAG = 0.3, TURN_COST = 0.08, UPKEEP_EXP = 1.25;
        // body_len (SimTables.G_BODY_LEN, -1..1): a long slim body loses heat (it likes it warmer), swims better and
        // turns slower; a short round one keeps heat and turns fast
        const int G_BLEN = 44;
        const double BLEN_INS = 0.25, BLEN_SWIM = 0.2, BLEN_TURN = 0.2;
        const double SPROUT_P = 0.01, SPROUT_SIZE = 0.15, LOSE_BELOW = 0.08;
        const double MUT_P = 0.2, MUT_BODY = 0.03, MUT_COLOUR = 0.015, MUT_PART_A = 0.035, MUT_PART_B = 0.09;
        const double WING_FLIGHT = 0.7, GAS_FLOAT = 1.0, BURROW_DIG = 0.4; const long BURROW_AFTER = 12;
        const long HOP_TICKS = 8, JUMP_COOLDOWN = 60, INK_COOLDOWN = 250;
        const double SENSE_MAX = 60.0;
        // plankton: every water cell holds a stock (PLANK_FULL energy) that filter feeders eat down and that grows back
        // slowly (PLANK_REGROW of the gap a tick: ~3,000 ticks to recover). A feeder's take is its filter rate x the
        // season x how full its cell is (the full rate down to PLANK_SAT, less below it) x how hard it swims: a filter
        // only sieves the water pushed through it, so at rest it gets RAM_REST of its rate, and the full rate at RAM_SPD of
        // its top swimming speed (which costs energy: swimming costs grow with speed squared). A shoal that sits still
        // starves itself out.
        // On top of that the sea as a whole makes only PLANK_SUPPLY energy of plankton a tick, shared by every filter
        // feeder by how much it sieves: when they want more than that, each gets supply / demand of its take (from the
        // tick before, plankG). This is what caps them (~50-75 water dwellers); a bigger filter takes a bigger share of it
        // but can't grow it. (The local stock alone never settled: the sea is so big that a population ate its way
        // through it in waves, between ~100 and ~700, whatever the regrowth.)
        // (It used to be free: a flat income anywhere in the water, even at rest, and filter feeders took over the sea.
        // Richer coasts and a thin open sea were tried, but with no sense to find the coast the founders drifted out to
        // sea and died.)
        const double PLANK_FULL = 2.0, PLANK_REGROW = 1.0 / 3000, PLANK_SAT = 1.0, RAM_REST = 0.2, RAM_SPD = 0.5;
        const double PLANK_SUPPLY = 3.0;
        // shallows: water this close to the shore (wsd, in sim units; cells are ~2 across) is shallow enough to wade, so
        // swimming speed is doubled within SHALLOW_FULL of the shore and eases back to plain swimming by SHALLOW_END.
        // Deep water is unchanged. ~13% of the water is shallow: shore margins, rivers and streams.
        const double SHALLOW_FULL = 4.0, SHALLOW_END = 6.0, SHALLOW_MUL = 2.0;
        const long EV_BIRTH = 1, EV_STARVE = 2, EV_OLD = 3, EV_KILLED = 4, EV_INK = 5, EV_ALARM = 6, EV_CONFUSE = 7, EV_PACK = 8, EV_AMBUSH = 9, EV_LITTER = 10;
        // nests: a = nest slot. NEST b = owner slot; HATCH b = how many; EGGS (one eaten or trampled) b = raider slot or -1;
        // NEST_LOST b = cause (1 too cold, 2 the water left, 3 its tree died, 4 burnt)
        const long EV_NEST = 11, EV_HATCH = 12, EV_EGGS = 13, EV_NEST_LOST = 14;
        // a mating (a = the breeder, b = its mate: matings.bin, for telling species apart); deaths by thirst, by heat or
        // cold (exposure) and by poison, told apart from plain starving by what drained the most energy lately (drain)
        const long EV_MATE = 15, EV_THIRST = 16, EV_EXPOSURE = 17, EV_POISON = 18;
        // a death by fire (burnt drained it most: see DeathCause)
        const long EV_BURN = 19;

        // ---------------------------------------------------------------- young, gestation and nests
        // Young are weak: speed and bite grow with them (Grown). A hatchling starts smaller than a live-born young.
        // Live birth takes gestTicks (SimConfig.gestation, 120): the cost is set aside at conception (so a pregnancy never drains the mother), she
        // is a little slower near the end, and if she starves (below REABSORB of full) she reabsorbs it, getting most back.
        // The nest gene is the chance that a breeding animal lays a clutch instead; the body chooses which nest it can
        // build (NestType). Eggs are cheaper per young than live birth but hatch weaker and lie exposed while they
        // incubate; every kind of nest has its raiders. An egg is worth at most half its cost to whoever eats it, so
        // nobody profits from eating eggs it laid (and look-alikes can't eat each other's, like the kin bite rule).
        public const int NNEST = 1024;
        public const int N_DEN = 0, N_SPAWN = 1, N_MOUND = 2, N_HIGH = 3;
        const int G_NEST = 46, G_BROOD = 36;
        // the steepest ground a nest can go on (tan of the slope): mounds 25°, dens 40° (dug into a bank). Tree nests sit in
        // their tree and spawning beds under water, so they have no limit.
        const double MOUND_SLOPE = 0.466, DEN_SLOPE = 0.839;
        const double REABSORB = 0.1, REABSORB_BACK = 0.7, NEST_KEEP = 0.35, EGG_MEAT = 0.5, RAID_P = 0.12, TALL_TREE = 1.6;
        static int ClutchMin(int t) => t == N_DEN ? 2 : t == N_SPAWN ? 6 : t == N_MOUND ? 3 : 1;
        static int ClutchMax(int t) => t == N_DEN ? 3 : t == N_SPAWN ? 12 : t == N_MOUND ? 5 : 2;
        static double EggCost(int t) => t == N_DEN ? 6.0 : t == N_SPAWN ? 2.0 : t == N_MOUND ? 4.0 : 7.0;     // x body mass
        static double BuildCost(int t) => t == N_DEN ? 2.5 : t == N_SPAWN ? 0.0 : 1.0;                        // x body mass
        static double Incubation(int t) => t == N_DEN ? 250.0 : t == N_SPAWN ? 150.0 : t == N_MOUND ? 300.0 : 200.0;
        static double HatchGrown(int t) => t == N_DEN ? 0.2 : t == N_SPAWN ? 0.08 : t == N_MOUND ? 0.2 : 0.3;
        static double EggFood(int t) => t == N_DEN ? 0.6 : t == N_SPAWN ? 0.7 : t == N_MOUND ? 0.6 : 0.55;   // share of the egg the hatchling starts with

        // ---------------------------------------------------------------- per-tick inputs
        public long tick;
        public bool par;
        // tuning (SimConfig): gestation ticks (0 = born at once, as before), how weak young are (0 = as strong as adults),
        // and a scale on the nest gene (0 = nobody nests)
        public long gestTicks; public double youngWeak, nestScale; public bool birthChoice;
        // hunting experiments (SimConfig): preyNonKin = the "nearest animal" inputs (5-9) and the bite target skip look-alike
        // kin (kin have their own inputs, 16-20), so a pack mate no longer hides the prey behind it; meatSmell = meat eaters
        // smell carcasses from further: range x (1 + meatSmell * diet), up to KMAX cells
        public bool preyNonKin; public double meatSmell;
        // parallel interactions (SimConfig.parallelInteract): PhaseB runs in spatial tiles side by side (SimKernel.Tiles.cs);
        // mateEvery: an animal waiting for a mate looks for one every mateEvery ticks (1 = every tick, as before)
        public bool parB; public int mateEvery;
        // eye rays (SimConfig.eyes): instead of "where is the best food / the nearest animal" the brain sees EYE_R rays across
        // its field of view, each holding the strongest food (value x closeness) and the closest animal it can see that way.
        // They reuse the direction inputs (food 2-6, animal 7,8,9,12,16; 17 = the nearest animal's relative size), so the
        // brain keeps its size and the learning cues (21-23, 33-37) keep their meaning
        public bool eyes;
        // neighbour sense (SimConfig.nbrSense): the NBR_K nearest kin it senses, each as 5 inputs from NBR_IN: where it is
        // (ahead, left; /NBR_R), its heading in my frame (cos, sin) and its speed against mine -- what an animal needs to
        // run in formation. alignConfuse: a bite misses for each kin running beside the prey (within ALIGN_R, same way,
        // same pace), not for every relative standing near
        public bool nbrSense, alignConfuse;
        // half-rate sensing (SimConfig.halfSense): an animal looks around (the neighbour scan) every other tick, its slot's
        // parity against the tick's; in between it keeps what it found -- the same food, animal, caller, stranger, kin and
        // neighbours, re-measured where they are now, and the smell and herd as they were. Eye rays and the animal the
        // player steers always look. scanI: fb, aa, cj, nk, kj, nb0..2 (-1 = none); scanD: food at (3), its value, found,
        // smell (world, 3), kin_n, ka_c, ka_s, aligned, valid
        public bool halfSense;
        public const int SCI = 8, SCD = 13;
        [NativeDisableParallelForRestriction] public NativeArray<int> scanI;
        [NativeDisableParallelForRestriction] public NativeArray<double> scanD;
        public const int NBR_K = 3, NBR_IN = 38; public const double NBR_R = 30.0, ALIGN_R = 6.0, ALIGN_COS = 0.85, CONFUSE_ALIGN = 0.1, CONFUSE_ALIGN_MAX = 0.4;
        // per animal from PhaseA: [0] kin running beside it (aligned), [1] bearing of the nearest kin (radians; 9 = none in
        // KIN_NEAR), [2] mean heading cos of the kin within KIN_NEAR (0 = none), [3] kin within KIN_NEAR
        [NativeDisableParallelForRestriction] public NativeArray<float> grp;
        // fovea: the centre ray is narrow (|bearing| < 12% of the half field), the next pair cover to 40%, the outer pair the
        // rest -- sharp straight ahead (to aim a chase), coarse at the edges
        public bool fovea;
        public const int EYE_R = 5;
        public static int EyeFoodSlot(int r) => 2 + r;
        public static int EyeAnimSlot(int r) => r == 0 ? 7 : r == 1 ? 8 : r == 2 ? 9 : r == 3 ? 12 : 16;
        int EyeRay(double dx, double dy, double fov)
        {
            if (fov < 1e-6) return EYE_R / 2;
            double b = math.atan2(dy, dx);
            if (fovea)
            {
                double u = b / fov, a = math.abs(u);
                int side = a < 0.12 ? 0 : a < 0.4 ? 1 : 2;
                return u < 0 ? EYE_R / 2 - side : EYE_R / 2 + side;
            }
            int r = (int)math.floor((b + fov) / (2.0 * fov) * EYE_R);
            return r < 0 ? 0 : r >= EYE_R ? EYE_R - 1 : r;
        }
        void EyeFood(double* ray, double dx, double dy, double d, double v, double eye_r, double ant_r, double fov, double sense)
        {
            if (d >= eye_r && d >= ant_r) return;
            if (d >= ant_r && math.abs(math.atan2(dy, dx)) >= fov) return;
            int r = EyeRay(dx, dy, fov);
            double st = math.min(1.0, v / BERRY_MAX) * math.max(0.0, 1.0 - 0.75 * d / sense);
            if (st > ray[r]) ray[r] = st;
        }
        ulong prs;                                // parB: this animal's own dice (PR), seeded from the run, the tick and its id
        public ulong prSeed;
        public int probeSkip;                     // profiling only (EvoProfScale's interact ablation): PhaseB sections to skip, 0 = none
        // same kind (SameKind): looks alike (colour within KIN_CD) AND eats alike (diet within KIN_DIET). Look-alikes of the
        // same kind can't bite each other (so packs can't farm each other's young) and the hunting inputs skip them; a grazer
        // that merely looks like a hunter is fair game. Mimicry then protects only if hunters evolve or learn to avoid the
        // pattern, as in nature. mimicImmune (SimConfig, off) restores the old rule: any look-alike was immune.
        public bool mimicImmune; public const double KIN_DIET = 0.3;
        public bool shapeMating;                  // SimConfig.shapeMating: mate choice weighs the body plan too (ShapeMatch)
        // Crowded kinds mutate faster (SimConfig.crowdN, crowdMut): a young whose parent's kind has more than crowdN living
        // animals gets its genes mutated crowdMut times as often. The kernel knows no species (the analysis finds them
        // afterwards), so a kind is what the root species and mate choice go by: the same diet class (grazer, mixed,
        // hunter) and a signal hue within CROWD_HUE. Counted once a tick, at the grids (CountCrowds).
        public int crowdN; public double crowdMut;
        public const int HUEB = 50, CROWD_W = 5;                  // hue bins; a kind spans +-CROWD_W bins (CROWD_HUE = 0.1)
        public const int CROWD_BOOSTED = 3 * HUEB;                // crowd[]: per diet class and hue bin the kind's size; then the boosted births
        [NativeDisableParallelForRestriction] public NativeArray<int> crowd;
        static int DietClass(double d) => d < 0.35 ? 0 : d > 0.65 ? 2 : 1;
        static int HueBin(double h) => math.min(HUEB - 1, math.max(0, (int)math.floor((((h % 1.0) + 1.0) % 1.0) * HUEB)));

        /// <summary>How many living animals there are of each kind (diet class, hue bin +-CROWD_W), for CrowdOf.</summary>
        void CountCrowds()
        {
            int* cnt = stackalloc int[3 * HUEB];
            for (int q = 0; q < 3 * HUEB; q++) cnt[q] = 0;
            for (int i = 0; i < MAXN; i++)
                if (alive[i]) cnt[DietClass(genes[i * NG + 7]) * HUEB + HueBin(genes[i * NG + SimTables.G_SIG_HUE])]++;
            for (int d = 0; d < 3; d++)
                for (int b = 0; b < HUEB; b++)
                {
                    int s = 0;
                    for (int o = -CROWD_W; o <= CROWD_W; o++) s += cnt[d * HUEB + (b + o + HUEB) % HUEB];
                    crowd[d * HUEB + b] = s;
                }
        }

        /// <summary>How many living animals (at the start of the tick) are of the kind of an animal with this hue and diet.</summary>
        int CrowdOf(double hue, double diet) => crowd[DietClass(diet) * HUEB + HueBin(hue)];
        // Local crowding (SimConfig.kinCap): each patch of land holds only so many of one kind. kinCount says who counts as
        // "one kind": KIN_ANY every land animal, KIN_HUE_ the same diet class and signal hue (as CrowdOf), KIN_BODY the same
        // diet class, each weighed by how alike its build is (BodyPlanDist, KIN_BODY_W), so being built differently from the
        // neighbours is a relief in itself. Past the cap an animal may not start young (kinStress 0), or pays
        // kinStress x its upkeep for each cap's worth of neighbours too many, and breeds as usual.
        public double kinCap, kinCapR, kinStress; public int kinCount;
        public const int KIN_ANY = 0, KIN_HUE_ = 1, KIN_BODY = 2, KIN_EVERY = 8;     // KIN_EVERY: ticks between an animal's stress charges
        const double KIN_BODY_W = 1.5, KIN_OVER_MAX = 3.0;
        /// <summary>Grown animals of i's kind within kinCapR of it (itself included), as the tick's PhaseB began.</summary>
        double KinNear(int i)
        {
            int gi = i * NG, cn = (int)acell[i], dc = DietClass(genes[gi + 7]);
            int rc = math.min(KMAX, (int)math.ceil(kinCapR / 10.0));
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2], n = 1.0;
            for (int ox = -rc; ox <= rc; ox++)
                for (int oy = -rc; oy <= rc; oy++)
                {
                    int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long jl = c >= 0 ? grid_head[c] : -1;
                    while (jl >= 0)
                    {
                        int j = (int)jl; jl = grid_next[j];
                        if (j == i || (parB ? !alive0[j] || Age0(j) < 100 : !alive[j] || age[j] < 100)) continue;
                        int gj = j * NG;
                        if (kinCount != KIN_ANY && DietClass(genes[gj + 7]) != dc) continue;
                        if (kinCount == KIN_HUE_ && HueDist(genes[gi + SimTables.G_SIG_HUE], genes[gj + SimTables.G_SIG_HUE]) >= 0.1) continue;
                        if (Dist3(pos[j * 3], pos[j * 3 + 1], pos[j * 3 + 2], px, py, pz) >= kinCapR) continue;
                        if (kinCount == KIN_BODY) { double d = BodyPlanDist(gi, gj) / KIN_BODY_W; n += math.exp(-0.5 * d * d); }
                        else n += 1.0;
                    }
                }
            return n;
        }
        /// <summary>The player's own animal, colony and the tribes live crowded by design: no cap on them.</summary>
        bool KinCapped(int i) => kinCap > 0.0 && !homeBound[i] && !IsPlayer(i) && !(tribeOf.IsCreated && tribeOf[i] > 0);
        public bool satiation; public const double SATED = 0.9;
        // (since the mating signal: "looks alike" is the signal hue, the glow the animals court with, not the coat colour)
        bool SameKind(int a, int b, double colourDist) => HueDist(genes[a * NG + SimTables.G_SIG_HUE], genes[b * NG + SimTables.G_SIG_HUE]) < KIN_HUE
                                                          && (mimicImmune || math.abs(genes[a * NG + 7] - genes[b * NG + 7]) < KIN_DIET);
        public const double KIN_HUE = 0.06;
        static double HueDist(double a, double b) { double d = math.abs(a - b) % 1.0; return math.min(d, 1.0 - d); }
        /// <summary>How welcome j is as a mate to i: j's signal hue against i's preferred hue (a smooth fall-off, its width
        /// i's pickiness), times how brightly j shines.</summary>
        double MateMatch(int i, int j)
        {
            int gi = i * NG, gj = j * NG;
            double d = HueDist(genes[gj + SimTables.G_SIG_HUE], genes[gi + SimTables.G_PREF_HUE]) / math.max(0.02, genes[gi + SimTables.G_PREF_W]);
            return math.exp(-0.5 * d * d) * (0.4 + 0.6 * genes[gj + SimTables.G_SIG_AMP]) * (shapeMating ? ShapeMatch(gi, gj) : 1.0);
        }

        /// <summary>Like prefers like: how welcome j's body plan is to i, falling off smoothly with how different the two
        /// are (BodyPlanDist), i's shape_width the distance at which it is ~60% as welcome. The hue is a signal a mate can
        /// fake or drift on; the body is what the young are built from, so a fussy animal keeps its line's build.</summary>
        double ShapeMatch(int gi, int gj)
        {
            double d = BodyPlanDist(gi, gj) / math.max(0.2, genes[gi + SimTables.G_SHAPE_W]);
            return math.exp(-0.5 * d * d);
        }

        /// <summary>How far apart two body plans are, in rough "one noticeable step" units: size, build (length, depth,
        /// neck), legs (count, length), wings, and how many limb chains it carries. Mirror genes (legs, leg_len) are the
        /// chains' sums, written by Derived.</summary>
        double BodyPlanDist(int gi, int gj)
        {
            double s = 0.0, t;
            t = (genes[gi + SimTables.G_SIZE] - genes[gj + SimTables.G_SIZE]) / 0.35; s += t * t;
            t = (genes[gi + G_BLEN] - genes[gj + G_BLEN]) / 0.5; s += t * t;
            t = (genes[gi + SimTables.G_BODY_DEPTH] - genes[gj + SimTables.G_BODY_DEPTH]) / 0.6; s += t * t;
            t = (genes[gi + SimTables.G_NECK_LEN] - genes[gj + SimTables.G_NECK_LEN]) / 0.6; s += t * t;
            t = (genes[gi + SimTables.G_LEGS] - genes[gj + SimTables.G_LEGS]) / 2.0; s += t * t;
            t = (genes[gi + SimTables.G_LEG_LEN] - genes[gj + SimTables.G_LEG_LEN]) / 0.4; s += t * t;
            t = (math.min(genes[gi + SimTables.G_WINGS], 1.5) - math.min(genes[gj + SimTables.G_WINGS], 1.5)) / 0.5; s += t * t;
            int ci = 0, cj = 0;
            for (int k = 0; k < LimbChains.MAXC; k++)
            {
                if (genes[gi + LimbChains.Off(k)] > 0.5) ci++;
                if (genes[gj + LimbChains.Off(k)] > 0.5) cj++;
            }
            t = (ci - cj) / 1.5; s += t * t;
            return math.sqrt(s);
        }
        /// <summary>A fixed die per pair (0..1, the same both ways and every tick), so whether two animals take to each
        /// other is settled once: retrying every tick can't wear a mismatch down.</summary>
        /// <summary>The form genes' dice (SimTables.FORM): a hash of the run, a key (a newborn's id, a clutch), the gene and
        /// a draw number. Not the shared stream: the form genes are neutral, so they must not move anyone else's dice
        /// (adding them changed no run's results).</summary>
        double FormDie(ulong key, int q, int draw)
        {
            unchecked
            {
                ulong h = prSeed ^ key * 0xD6E8FEB86659FD93UL ^ (ulong)(q * 4 + draw + 1) * 0x9E3779B97F4A7C15UL;
                h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32;
                return (h >> 11) * (1.0 / 9007199254740992.0);
            }
        }
        double FormNormal(ulong key, int q) => math.sqrt(-2.0 * math.log(math.max(1e-12, FormDie(key, q, 2)))) * math.cos(6.283185307179586 * FormDie(key, q, 3));
        // a form gene's step when it mutates (x its range): faster than the body genes (MUT_BODY) so that, neutral and
        // unselected, a lineage's look still drifts visibly apart over a game (~0.3-0.5 of the range by 50k ticks)
        const double FORM_MUT = 0.1;     // (x the range: 10%, so a lineage drifts visibly; neutral, so free)

        static double PairDie(long a, long b)
        {
            unchecked
            {
                ulong lo = (ulong)math.min(a, b), hi = (ulong)math.max(a, b);
                ulong h = lo * 0x9E3779B97F4A7C15UL ^ (hi + 0x632BE59BD9B4E019UL) * 0xC2B2AE3D27D4EB4FUL;
                h ^= h >> 31; h *= 0x94D049BB133111EBUL; h ^= h >> 29;
                return (h >> 11) * (1.0 / 9007199254740992.0);
            }
        }
        // meatBreed (0..1): meat eaters (diet above 0.5, fully at 0.9) may breed on the child's cost plus 30% of their store
        // instead of 2.5 x the child's cost. Their food comes in lumps (a kill now and then), so the usual ~85% of a full
        // store took several kills in a row. The child's cost is unchanged (it must stay = a carcass, see CARCASS_MEAT).
        public double meatBreed;
        // meatStore: a meat eater's energy store can hold (1 + meatStore) x as much (gorge, then fast between kills). Only the
        // cap grows: breeding, laying and reabsorbing still go by the normal store, so a bigger tank doesn't delay breeding.
        // meatValue: meat (carcasses and bites) gives (1 + meatValue) x the energy to a meat eater. Both scale in from diet 0.5
        // to full at 0.9. Note above 0 a carcass is worth more than a child costs (see CARCASS_MEAT); the kin bite rule keeps
        // packs from farming their own young, but differently coloured hunters can profit from eating each other.
        public double meatStore, meatValue;
        double Carnivore(int gi) => math.saturate((genes[gi + 7] - 0.5) / 0.4);
        // mating (SimConfig.mating): a breeder looks for a mate near it (MATE_R): an adult look-alike (KIN_CD), fed, not its
        // parent, child or sibling. The young get each gene from one or the other, and each hidden unit of the brain (its
        // in and out weights together) from one or the other: whole units, since single weights only mean something with
        // the rest of their unit. With no mate around it waits up to MATE_WAIT ticks, then breeds alone.
        // The player's own animal still breeds alone unless the player picks a partner (EvoPossession).
        public bool mating;
        const double MATE_R = 25.0; const long MATE_WAIT = 300; const int MATE_CELLS = 3;   // cells (CELL = 10) searched either side: covers MATE_R
        // scavenging (SimConfig.scavenge): meat eaters (diet > 0.3) with antennae smell carcasses further (SCENT_ANT per unit),
        // and carcasses rot: from ROT_START ticks after death, fully by ROT_START + ROT_SPAN. Rotten meat is worth less and
        // poisons whoever eats it, unless it tolerates toxins (poison_skin, fully from ROT_TOL): old carcasses become food
        // only for scavengers, a resource the hunters don't compete for.
        public bool scavenge;
        // the carrion gut (gene carrion, 0..1): a carcass gives (1 + CARRION_GAIN x carrion) the energy and its rot is
        // tolerated as by poison_skin (whichever is more), but the bites of live prey give (1 - CARRION_HUNT x carrion).
        // Linear both ways, so a hunter living on its bites keeps it low and a scavenger living on others' kills takes it high.
        const int G_CARRION = SimTables.G_CARRION;
        const double CARRION_GAIN = 0.8, CARRION_HUNT = 0.6;
        // food stores (gene hoard): a fed animal (STORE_FED of its store) eating fruit puts hoard x each bite into its
        // load instead (up to CARRY_MAX energy) and, carrying, turns toward its site (STORE_STEER x hoard): where it nests,
        // or its kind's home if it's bound to one. Within STORE_DROP of it the load goes into the store there (one within
        // STORE_MERGE, or a new one). A hungry animal (under STORE_HUNGRY) near its own site eats from a store its
        // look-alikes (KIN_CD) made, and one carrying eats its own load when low (STORE_LOW). Stored fruit spoils slowly
        // (half-life STORE_HALF ticks, half a year). Reasons to hoard are the sim's own: the lean season, a parent sitting
        // on eggs, weak young near the nest, safety in numbers at home. Fruit only.
        const int G_HOARD = SimTables.G_HOARD;
        public const int NSTORE = 512;
        const double CARRY_MAX = 6.0, STORE_FED = 0.75, STORE_STEER = 0.25, STORE_DROP = 3.0, STORE_MERGE = 5.0,
                     STORE_HUNGRY = 0.6, STORE_LOW = 0.35, STORE_NEAR = 8.0;
        /// <summary>The player standing within NEST_EAT_IN of home's middle eats from any of its kind's stores within NEST_EAT_R
        /// (the larder, the granary, the rack) until NEST_EAT_FULL of its most energy.</summary>
        public const double NEST_EAT_IN = 3.0, NEST_EAT_R = 16.0, NEST_EAT_FULL = 0.95;
        public const double STORE_HALF = 6000.0;
        [NativeDisableParallelForRestriction] public NativeArray<double> carry, storePos, storeFood, storeCol;
        // what animals other than the player have eaten from each store since it was made (the quests: your kind eats)
        [NativeDisableParallelForRestriction] public NativeArray<double> storeEaten;
        public double storeKeep;                 // per tick: 0.5 ^ (1 / STORE_HALF) (set by the driver: no pow in a struct default)
        const double SCENT_ANT = 20.0, ROT_START = 300.0, ROT_SPAN = 600.0, ROT_LOSS = 0.5, ROT_TOX = 2.0, ROT_TOL = SimTables.POISON_FROM;
        [NativeDisableParallelForRestriction] public NativeArray<float> mateBrain;   // brains are stored as float (memory: MAXN slots x 928 weights)
        [NativeDisableParallelForRestriction] public NativeArray<long> mateWait, cborn;
        // [0] breedings with a mate, [1] breedings alone, [2] rotten meat eaten (rot > 0.5), [3] of it by the toxin tolerant
        [NativeDisableParallelForRestriction] public NativeArray<double> xstat;
        double Tolerance(int gi) => math.saturate(genes[gi + 33] / ROT_TOL);
        // site fidelity (SimConfig.siteFidelity): each animal remembers its site, where it last nested or (never yet) where it
        // was born. While it has no clutch, the own-nest inputs (31, 32) point there instead, at SITE_W strength (a memory,
        // not eggs to keep warm). Nothing makes it go back: whether it does is up to its brain's weights, so lineages that
        // gain from returning (nests guarded together, a known patch) evolve the pull and others lose it. Colonies, if any,
        // form on their own.
        public bool siteFid;
        public double homeRange;      // SimConfig.homeRange: leash to the site (0 = roam free)
        public double mateSite;       // SimConfig.mateSite: mates' sites must be within this (0 = off)
        const double SITE_W = 0.5;
        [NativeDisableParallelForRestriction] public NativeArray<double> site;
        const double LIVE_GROWN = 0.35;      // birthChoice: how grown a live-born young is (hatchlings: HatchGrown)
        public double sx, sy, sz;     // sun direction (parallel mode: set by the driver)
        int nEv, nEvMax;
        // the player (live play, EvoPossession): one animal whose five brain outputs come from the keyboard instead of
        // its network. Everything else (senses, costs, eating, breeding, dying) is the sim's as usual. Matched by slot
        // and id, so a newborn that later takes the slot is never steered.
        public bool ctrlOn; public int ctrlSlot; public long ctrlId;
        public double ctrlTurn, ctrlSpeed, ctrlBite, ctrlFly, ctrlCall;   // -1..1 each, like the brain's tanh outputs
        // the player eats on purpose (EvoPossession, F): only while ctrlEatOn, and only from that plant (slot and uid);
        // every other animal eats whatever is in reach, as always
        public bool ctrlEatOn; public int ctrlEatPlant; public long ctrlEatUid;
        // the player's needs run down slower than everyone else's (gameplay, not biology): a meat eater's (diet above 0.5)
        // energy and water at a quarter of the rate, a plant eater's at half. Running, keeping warm or cool, and thirst;
        // not bites, poison or what a call or a jump costs
        const double CTRL_NEED_MEAT = 0.25, CTRL_NEED_PLANT = 0.5;
        // what the player holds in a grasping limb (EvoPossession, G): its bites hit (1 + ctrlWeapon) as hard and reach
        // ctrlWeaponReach further (a stick: longer reach; a rock: a harder blow). 0 when empty-handed
        public double ctrlWeapon, ctrlWeaponReach;
        // the player stores on purpose (EvoPossession, F when fed): every bite of the fruit goes into its load
        public bool ctrlStore;
        // breeding (EvoPossession): manual = never on its own, only on ctrlBreedNow (cleared by the driver after a tick);
        // ctrlMateOn: breed with that partner (another animal, even of another kind): the young get each gene from one or
        // the other at random, so genes the line never had can come in
        public bool ctrlBreedManual, ctrlBreedNow, ctrlMateOn; public int ctrlMateSlot; public long ctrlMateId;
        // what the player's animal did with its body (EvoLimbLevels turns these into limb levels): running sums, only ever
        // added to for the controlled animal, so headless runs never touch them. See CU_* for what each one is.
        [NativeDisableParallelForRestriction] public NativeArray<double> ctrlUse;
        public const int CU_LAND = 0, CU_CLIMB = 1, CU_SWIM = 2, CU_HIT = 3, CU_HOLD = 4, CU_REACH = 5, CU_NUT = 6, CU_SENSE = 7,
            CU_DIG = 8, CU_MEAT = 9, CU_PACK = 10, CU_STORE = 11, CU_N = 12;   // CU_MEAT: energy from carcasses; CU_PACK: bites on prey others
                                                                 // bit this tick; CU_STORE: fruit the player put in a store
                                                                 // (all for the quests; no limb experience)
        // the player's home (EvoPossession): animals that answered the rally call there (homeBound) drift back to it
        public bool homeOn; public double homeX, homeY, homeZ;
        // the player's larder (EvoPossession.Build): a store pit near the home. Your kind's loads go there instead of the
        // home itself, and stores within LARDER_R of it spoil LARDER_KEEP x slower (storeKeepLarder). Live play only.
        public bool larderOn; public double larderX, larderY, larderZ;
        public double storeKeepLarder;           // per tick: 0.5 ^ (1 / (STORE_HALF x LARDER_KEEP)) (set by the driver)
        public const double LARDER_R = 5.0, LARDER_KEEP = 4.0;
        const double HOME_NEST = 15.0;      // home-bound egg-layers lay within this of home
        // the player's orders to its tribe (EvoTribes, the tribal stage): what the home-bound do instead of drifting home
        public int homeOrder; public double homeGoalX, homeGoalY, homeGoalZ;
        public const int ORDER_FREE = 0, ORDER_FOLLOW = 1, ORDER_GATHER = 2, ORDER_GUARD = 3, ORDER_RAID = 4;

        // ---------------------------------------------------------------- the player's camp (EvoPossession.Build; live play only)
        // One of each building, where campAt says (sim space), on when its bit (1 << CAMP_*) is set in campMask. What each
        // does here (the marker works in EvoTribes: raiders weigh it; the midden only shows):
        //   windbreak: within WIND_R the cold costs WIND_KEEP of what it would (not the heat);
        //   rack:      carcasses within RACK_R dry into a meat store there (RACK_DRY a tick), which keeps like the larder's;
        //   grove:     fruit plants within GROVE_R grow their fruit GROVE_GROW x as fast (tended);
        //   pen:       plant eaters (not the tribe's, not flying) that wander within PEN_R can't get out again;
        //   weir:      on water, fish come into its trap: a meat store there filling by WEIR_RATE a tick, up to WEIR_MAX;
        //   workshop:  stone tools: your tribe's bites (and yours) hit TOOL_HIT x as hard;
        //   granary:   stores within LARDER_R of it keep GRANARY_KEEP x longer (storeKeepGranary).
        // Meat stores (storeMeat 1: the rack's, the weir's) feed meat eaters as a carcass does, and loads of fruit don't
        // go into them. campCol: the colour of the player's kind, for the stores the camp makes (who may eat them).
        public const int CAMP_WINDBREAK = 0, CAMP_RACK = 1, CAMP_GROVE = 2, CAMP_PEN = 3, CAMP_WEIR = 4, CAMP_WORKSHOP = 5,
                         CAMP_MARKER = 6, CAMP_GRANARY = 7, NCAMP = 8;
        public int campMask;
        [NativeDisableParallelForRestriction] public NativeArray<double> campAt;      // NCAMP x 3
        public double campColR, campColG, campColB;
        [NativeDisableParallelForRestriction] public NativeArray<byte> storeMeat;     // NSTORE
        public double storeKeepGranary;          // per tick: 0.5 ^ (1 / (STORE_HALF x GRANARY_KEEP)) (set by the driver)
        public const double WIND_R = 8.0, WIND_KEEP = 0.4, RACK_R = 6.0, RACK_DRY = 0.06, GROVE_R = 9.0, GROVE_GROW = 2.0,
                            PEN_R = 4.0, WEIR_RATE = 0.004, WEIR_MAX = 30.0, TOOL_HIT = 1.25, GRANARY_KEEP = 10.0;
        public bool CampOn(int c) => (campMask & (1 << c)) != 0;

        /// <summary>The laid fence: the turn that keeps an animal at p (heading h) from crossing the nearest segment (0 if
        /// it's clear of them, heading away, or going in through the gate).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        double PenWalls(double px, double py, double pz, double hx, double hy, double hz)
        {
            int segs = wallGate1 > 0 ? wallN : wallN - 1;
            double bd = WALL_R, qx = 0, qy = 0, qz = 0; int bs = -1;
            for (int s = 0; s < segs; s++)
            {
                int a = s * 3, b = ((s + 1) % wallN) * 3;
                double abx = campPts[WALL_AT + b] - campPts[WALL_AT + a], aby = campPts[WALL_AT + b + 1] - campPts[WALL_AT + a + 1], abz = campPts[WALL_AT + b + 2] - campPts[WALL_AT + a + 2];
                double ll = abx * abx + aby * aby + abz * abz;
                double t = ll > 1e-9 ? ((px - campPts[WALL_AT + a]) * abx + (py - campPts[WALL_AT + a + 1]) * aby + (pz - campPts[WALL_AT + a + 2]) * abz) / ll : 0.0;
                t = math.max(0.0, math.min(1.0, t));
                double cx = campPts[WALL_AT + a] + abx * t, cy = campPts[WALL_AT + a + 1] + aby * t, cz = campPts[WALL_AT + a + 2] + abz * t;
                double d = Dist3(cx, cy, cz, px, py, pz);
                if (d < bd) { bd = d; bs = s; qx = cx; qy = cy; qz = cz; }
            }
            if (bs < 0) return 0.0;
            if (bs == wallGate1 - 1)
            {   // the gate: outside (farther from the pen's middle than the gate is), it lets them through
                double mx = campAt[CAMP_PEN * 3], my = campAt[CAMP_PEN * 3 + 1], mz = campAt[CAMP_PEN * 3 + 2];
                if (Dist3(px, py, pz, mx, my, mz) > Dist3(qx, qy, qz, mx, my, mz)) return 0.0;
            }
            Local(px, py, pz, hx, hy, hz, qx, qy, qz, out double dx, out double dy, out _);
            if (dx <= 0.0) return 0.0;                                    // heading away from it already
            return math.max(-0.8, math.min(0.8, math.atan2(-dy, -dx))) * (1.0 - bd / WALL_R + 0.4);
        }
        // torches (EvoPossession: up to NTORCH, torchAt sim space): at night (daylight under TORCH_DARK) hunters (diet over
        // 0.5) that aren't the tribe's or a neighbour's turn away within TORCH_R of one
        public const int NTORCH = 12;
        public int torchN;
        public const double TORCH_R = 7.0, TORCH_DARK = 0.35;
        // the pen's fence as the player laid it (EvoPossession.Walls): posts wallAt (sim space, wallN of them), segment q
        // from post q to q+1; closed, the last one runs back to the first and is the gate (wallGate1). Wild plant eaters can't cross a fence within WALL_R; the gate lets them in, not out. No posts: PEN_R circle.
        public const int NWALL = 32;
        public int wallN, wallGate1;           // wallGate1: the gate's segment + 1 (0: open fence, no gate)
        public const double WALL_R = 1.1;
        // the player's outposts (EvoPossession: secondary nests, up to NOUT, outAt sim space): the tribe spreads over its
        // nests (member by id: home, or outpost q), drifting back to and laying at its own. homeFull: the tribe is at its
        // capacity (set by EvoPossession), so its young are born free, not bound home.
        public const int NOUT = 3;
        public int outN; public bool homeFull;
        // every placed point of the camp in one array (Mono passes the kernel by value, and won't past ~10 kB: one array
        // instead of one each keeps it under): torches at TORCH_AT, fence posts at WALL_AT, outposts at OUT_AT, huts at
        // HUT_AT, the hearth at HEARTH_AT (x, y, z each, sim space)
        [NativeDisableParallelForRestriction] public NativeArray<double> campPts;
        // village life (TRIBAL.md section 11; live play only). The hearth (hearthOn, sim space) and the family huts (hutAt,
        // hutN; EvoPossession.Village). Free (no order), the home's own members keep a day by the local clock (LocalHour:
        // the sun's angle round the axis, 600 ticks a day): through the evening (EVENING_AT..BED_AT) and early morning
        // (RISE_AT..MORNING_END) they sit round the hearth, through the night they sleep in their family's hut (a young one
        // in its mother's: VillageKey), where the cold costs HUT_KEEP of what it would; through the working day
        // (WORK_FROM..WORK_TO) one in WORK_EVERY stays by the camp's work places (larder, workshop, rack, granary, grove). Sitting, sleeping or working they move
        // at a fraction of their pace. The hungry (energy under VILLAGE_HUNGRY of their most) go and eat instead.
        public bool hearthOn;
        public const int NHUT = 10, WORK_EVERY = 6;
        public int hutN;
        public const int TORCH_AT = 0, WALL_AT = TORCH_AT + NTORCH * 3, OUT_AT = WALL_AT + NWALL * 3, HUT_AT = OUT_AT + NOUT * 3,
            HEARTH_AT = HUT_AT + NHUT * 3, NCAMPPTS = HEARTH_AT + 3;
        public const double EVENING_AT = 17.5, BED_AT = 22.0, RISE_AT = 5.5, MORNING_END = 7.0, WORK_FROM = 8.5, WORK_TO = 16.0, HEARTH_SEAT = 3.2, HEARTH_NEAR = 1.6, HUT_IN = 0.8, HUT_KEEP = 0.3,
            WORK_NEAR = 2.8, VILLAGE_HUNGRY = 0.35, VILLAGE_WALK = 0.6;

        /// <summary>The local hour (0..24, 12 noon) at sim point p with the sun at s: from the sun's angle round the axis.</summary>
        public static double LocalHour(double px, double py, double sx, double sy)
        {
            double phi = math.atan2(px * sy - py * sx, px * sx + py * sy);      // 0 at noon, growing through the afternoon
            double h = 12.0 + phi / (2.0 * math.PI) * 24.0;
            return h >= 24.0 ? h - 24.0 : h < 0.0 ? h + 24.0 : h;
        }

        /// <summary>Whose hut an animal sleeps in: its mother's id while it's young, its own once grown.</summary>
        public long VillageKey(int i) => Grown(i) < 1.0 ? parent[i] : ids[i];
        /// <summary>The hut a key sleeps in (0..hutN-1).</summary>
        public int HutFor(long key) => hutN <= 0 ? -1 : (int)(((key * 2654435761L) & 0x7fffffffL) % hutN);

        /// <summary>Village life's goal for home-bound animal i at this local hour: where it goes (false: none, it drifts home as
        /// before), how near counts as there, how fast it moves once there (seat, x its pace) and how near it won't go (the fire).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        bool VillageGoal(int i, double hour, out double gx, out double gy, out double gz, out double leash, out double seat, out double near)
        {
            gx = gy = gz = 0.0; leash = 0.0; seat = 1.0; near = 0.0;
            if (energy[i] < VILLAGE_HUNGRY * stats[i * NS + 3]) return false;
            if (outN > 0 && ids[i] % (outN + 1) != 0) return false;           // an outpost's: its own nest
            bool night = hour >= BED_AT || hour < RISE_AT, fireside = (hour >= EVENING_AT && hour < BED_AT) || (hour >= RISE_AT && hour < MORNING_END);
            if (night && hutN > 0)
            {
                int h = HutFor(VillageKey(i));
                gx = campPts[HUT_AT + h * 3]; gy = campPts[HUT_AT + h * 3 + 1]; gz = campPts[HUT_AT + h * 3 + 2]; leash = HUT_IN; seat = 0.05;
                return true;
            }
            if ((fireside || night) && hearthOn)
            {
                gx = campPts[HEARTH_AT]; gy = campPts[HEARTH_AT + 1]; gz = campPts[HEARTH_AT + 2]; leash = HEARTH_SEAT; seat = 0.15; near = HEARTH_NEAR;
                return true;
            }
            if (hour >= WORK_FROM && hour < WORK_TO && ids[i] % WORK_EVERY == 1)
            {
                int n = (larderOn ? 1 : 0);
                if (campMask != 0) { if (CampOn(CAMP_WORKSHOP)) n++; if (CampOn(CAMP_RACK)) n++; if (CampOn(CAMP_GRANARY)) n++; if (CampOn(CAMP_GROVE)) n++; }
                if (n == 0) return false;
                int pick = (int)(ids[i] / WORK_EVERY % n);
                if (larderOn) { if (pick == 0) { gx = larderX; gy = larderY; gz = larderZ; leash = WORK_NEAR; seat = 0.35; return true; } pick--; }
                for (int c = 0; c < NCAMP; c++)
                {
                    if (c != CAMP_WORKSHOP && c != CAMP_RACK && c != CAMP_GRANARY && c != CAMP_GROVE || !CampOn(c)) continue;
                    if (pick-- == 0) { gx = campAt[c * 3]; gy = campAt[c * 3 + 1]; gz = campAt[c * 3 + 2]; leash = WORK_NEAR; seat = 0.35; return true; }
                }
            }
            return false;
        }

        /// <summary>A seated / sleeping / working animal's pace (its own call: keeps fast-math from reordering the speed's
        /// products for everyone else).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static double VillageSlow(double spd, double seat) => spd * seat;
        /// <summary>Heading to the hearth or its hut: at least a steady walk (VILLAGE_WALK of its top pace).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static double VillageWalk(double spd, double top) => math.max(spd, VILLAGE_WALK * top);

        /// <summary>In the dark, inside one of the huts: out of the cold (HUT_KEEP).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        bool InHut(double px, double py, double pz)
        {
            for (int h = 0; h < hutN; h++)
                if (Dist3(campPts[HUT_AT + h * 3], campPts[HUT_AT + h * 3 + 1], campPts[HUT_AT + h * 3 + 2], px, py, pz) < HUT_IN + 0.6) return true;
            return false;
        }

        double HomeDist(int i, double px, double py, double pz) { HomeOf(i, out double x, out double y, out double z); return Dist3(px, py, pz, x, y, z); }

        /// <summary>The nest a home-bound animal belongs to: the home, or one of the outposts (by its id).</summary>
        void HomeOf(int i, out double x, out double y, out double z)
        {
            int q = outN > 0 ? (int)(ids[i] % (outN + 1)) : 0;
            if (q == 0) { x = homeX; y = homeY; z = homeZ; return; }
            x = campPts[OUT_AT + (q - 1) * 3]; y = campPts[OUT_AT + (q - 1) * 3 + 1]; z = campPts[OUT_AT + (q - 1) * 3 + 2];
        }
        public double CampDist(int c, double x, double y, double z) => Dist3(campAt[c * 3], campAt[c * 3 + 1], campAt[c * 3 + 2], x, y, z);

        // ---------------------------------------------------------------- neighbouring tribes (EvoTribes; live play only)
        // tribeOf: the tribe an animal belongs to, + 1 (0: none); its young are born into it. Each tribe has a home, a goal
        // and a mode its mind (an evolved recurrent net, EvoTribes.Mind) picks: members not at the goal are pulled to it
        // (harder the further out than the mode's leash), carry their loads to the tribe's home, and raiders take food from
        // other kinds' stores at the goal to carry home.
        public const int NTRIBE = 16;
        public const int TRIBE_NONE = 0, TRIBE_FORAGE = 1, TRIBE_STORE = 2, TRIBE_GUARD = 3, TRIBE_RAID = 4, TRIBE_MIGRATE = 5;
        [NativeDisableParallelForRestriction] public NativeArray<int> tribeOf, tribeMode;
        [NativeDisableParallelForRestriction] public NativeArray<double> tribeHome;
        [NativeDisableParallelForRestriction] public NativeArray<double> tribeStolen;   // food raided per tribe (the driver reads and zeroes it)

        // War. A raid is a war party's: up to WAR_SHARE of the grown, fit members go (WarParty; V_PARTY), the rest get on with the day. The tribe
        // raided (tribeMode[FOE_AT + t]: tribe slot + 1, or FOE_PLAYER) fights whoever comes: hostile animals (Hostile) within WAR_SEE
        // make for each other and bite, whatever they eat and however alike they look. A bite in war does WAR_BITE of its usual
        // harm, but at least WAR_MIN (anyone can throw a stone), and one under WAR_BROKEN of its store gives up and heads home.
        public const int FOE_AT = NTRIBE, FOE_PLAYER = NTRIBE + 1, WAR_DEAD_AT = NTRIBE, LOOT_PLAYER = NTRIBE * 2 + 1;      // offsets in tribeMode; in tribeStolen: killed in war, per side, and the food your own raid took
        public const double WAR_SEE = 12.0, WAR_SHARE = 0.6, WAR_BITE = 0.35, WAR_MIN = 0.12, WAR_BROKEN = 0.35, WAR_FIT = 0.5;
        /// <summary>Whose side an animal is on: a tribe's slot + 1, FOE_PLAYER, or 0 for nobody's.</summary>
        public int SideOf(int i) => !tribeOf.IsCreated ? 0 : tribeOf[i] > 0 ? tribeOf[i] : homeOn && (homeBound[i] || IsPlayer(i)) ? FOE_PLAYER : 0;
        /// <summary>Is this member one of those who go on raids (the same ones each time)?</summary>
        public bool WarParty(int i)
        {
            if (IsPlayer(i)) return true;                          // (a player is always up for their own side's)
            int v = tribeOf[i] > 0 ? tribeOf[i] - 1 : homeBound[i] ? VIL_PLAYER : -1;
            return v >= 0 && age[i] > CHILD && ids[i] * 7919 % 100 < (long)(tribeHome[VT_AT + v * VW + V_PARTY] * 100);
        }
        /// <summary>The village that village v is raiding (-1: none): a tribe's by its mode, the player's by their order (V_FOE).</summary>
        public int RaidOf(int v) => v < NTRIBE ? (tribeMode[v] == TRIBE_RAID ? tribeMode[FOE_AT + v] - 1 : -1) : (int)tribeHome[VT_AT + v * VW + V_FOE] - 1;
        bool Raids(int side, int foe) => foe > 0 && RaidOf(side - 1) == foe - 1;
        /// <summary>A player bit one of village v's people a little while ago.</summary>
        bool Angry(int v) => tick < tribeHome[VT_AT + v * VW + V_ANGRY];
        /// <summary>At war just now: one of them is in a party raiding the other's people.</summary>
        bool Hostile(int i, int j)
        {
            int a = SideOf(i), b = SideOf(j);
            if (a == 0 || b == 0 || a == b) return false;
            return (Raids(a, b) && WarParty(i)) || (Raids(b, a) && WarParty(j)) || (Angry(b - 1) && IsPlayer(i)) || (Angry(a - 1) && IsPlayer(j));
        }
        /// <summary>The nearest enemy within WAR_SEE of i, if i is up to a fight (PhaseA; -1: none).</summary>
        int Enemy(int i, double px, double py, double pz, out double dist)
        {
            dist = WAR_SEE;
            int side = SideOf(i), best = -1;
            if (side == 0 || age[i] <= YOUNG || energy[i] < WAR_BROKEN * stats[i * NS + 3]) return -1;
            bool any = RaidOf(side - 1) >= 0 || Angry(side - 1);
            for (int t = 0; t < NVIL && !any; t++) any = Raids(t + 1, side);
            if (!any) return -1;
            int cn = CellOf(px, py, pz, NFC);
            for (int ox = -2; ox <= 2; ox++)
                for (int oy = -2; oy <= 2; oy++)
                {
                    int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    for (long jl = c >= 0 ? grid_head[c] : -1; jl >= 0; jl = grid_next[(int)jl])
                    {
                        int j = (int)jl;
                        if (j == i || !Hostile(i, j)) continue;
                        double d = Dist3(OPos(j, 0), OPos(j, 1), OPos(j, 2), px, py, pz);
                        if (d < dist) { dist = d; best = j; }
                    }
                }
            return best;
        }


        // ---------------------------------------------------------------- state (same names and layout as step()'s arguments)
        [NativeDisableParallelForRestriction] public NativeArray<bool> alive, flying, burrowed;
        [NativeDisableParallelForRestriction] public NativeArray<float> brain;
        [NativeDisableParallelForRestriction] public NativeArray<double> pos, hdir, energy, genes, stats, bpos, berries, bfert,
            cpos, cmeat, meat_eaten, poison, last_spd, hyd, bvig, food_kind, tstat, elev, grad, belev, bgrow, bpg, bmul, bval,
            bclim, seedbuf, bdry, bnearw;
        /// <summary>Plant slots this run (SimConfig.plantCover x NB_BASE: Plants). Every per-plant array is this long.</summary>
        public int nb;
        /// <summary>The climate's lasting rainfall (SimConfig.rainMap, SimRun.Rain): each plant's place's mean rain, 0..1
        /// (bwet); the weather's swing goes on round it. Off: the weather alone (it averages 0.5 everywhere).</summary>
        public bool rainOn;
        [NativeDisableParallelForRestriction] public NativeArray<double> bwet;
        /// <summary>Plant slots for a plant cover (the main menu's slider, SimConfig.plantCover): 1 = NB_BASE. At most
        /// 28,800 (plant_births.bin keeps the slot in an int16).</summary>
        public static int Plants(double cover) => math.clamp((int)math.round(NB_BASE * cover), NB_BASE / 4, NB_BASE * 6);
        /// <summary>Per plant: how high its fruit hangs (planet units), which an animal must reach (FoodEff). Its height
        /// for the old plants; for an L-system tree, the lower quartile of its fruit (TreeForest.Grown.FruitReach).</summary>
        [NativeDisableParallelForRestriction] public NativeArray<double> bfh;
        /// <summary>Per plant: how hard its fruit is to open, 0..1 (an L-tree's woody fruit, TreeForest.Grown.FruitHard; an
        /// old nut tree 1). Matters with niches (FoodEff).</summary>
        [NativeDisableParallelForRestriction] public NativeArray<double> bhard;
        /// <summary>Per plant, 3 each: the leaves an animal can browse now, the most it holds (its foliage, by its size and
        /// how grown it is: SimRun.LeafOf), and how high they hang (planet units). See LEAF_*.</summary>
        [NativeDisableParallelForRestriction] public NativeArray<double> bleaf;
        /// <summary>Grass per water cell (NWW grid), 3 each: the stock when last touched, the tick it was (-1: never; it
        /// regrows lazily, on read, as the plankton does), and what the cell holds grown (its climate, less under trees:
        /// SimRun.GrassCaps). See GRASS_*.</summary>
        [NativeDisableParallelForRestriction] public NativeArray<double> grass;
        [NativeDisableParallelForRestriction] public NativeArray<long> age, ids, parent, bkind, unlock_mask, next_id, ev_buf, kills,
            grid_head, grid_next, bgrid_head, bgrid_next, car_next, cgrid_head, cgrid_next, dead_tick, jump_cd, hop, ink_cd,
            blind, ink_flash, still, bfallow, soc, glob, acell, buid, gut;
        // what each animal is doing, for the replay only (never read by the sim): action << 8 | ticks left.
        // 1 eating from a plant, 2 eating a carcass, 3 drinking, 4 biting
        [NativeDisableParallelForRestriction] public NativeArray<long> act;
        [NativeDisableParallelForRestriction] public NativeArray<float> wsd, wnear, fresh;
        [NativeDisableParallelForRestriction] public NativeArray<int> nbr;
        // young, gestation, nests (see the constants)
        [NativeDisableParallelForRestriction] public NativeArray<double> grow0, pregE, pregK, npos, negg, ntime, ntemp, ngenes;
        [NativeDisableParallelForRestriction] public NativeArray<float> nbrain;
        // the player's game (EvoPossession): a mate's genome kept through a pregnancy, ticks left following a rally call,
        // bound to the player's home (inherited by the young)
        [NativeDisableParallelForRestriction] public NativeArray<double> mateGenes;
        [NativeDisableParallelForRestriction] public NativeArray<bool> pregMate, homeBound;
        // the id of the mate behind the last mated pregnancy (kept after the birth, for the player's line: EvoPossession;
        // written only, never read by the sim)
        [NativeDisableParallelForRestriction] public NativeArray<long> pregMateId;
        [NativeDisableParallelForRestriction] public NativeArray<long> rally;
        // food energy each animal took in (plants, carcasses, bites, eggs) since the driver last read it (SimRun.BrainSync)
        [NativeDisableParallelForRestriction] public NativeArray<double> intake;
        // the inherited brain (gbrain) and the lived one (brain). The network runs on brain; young inherit gbrain only (with
        // mutation), and at birth brain = gbrain. Anything that changes brain during a life (BrainSync now, learning later)
        // is never passed on: no Lamarckian inheritance.
        [NativeDisableParallelForRestriction] public NativeArray<float> gbrain;
        // the ethogram (SimRun.Ethogram): on ticks with ethNow, PhaseA keeps each animal's inputs, outputs and a few extras
        // (ETH_X: the targeted plant's toxin or -1, distance to the food target, to the nearest animal, to the parent,
        // the targeted plant's kind or -1).
        // Read-only for the sim: nothing reads these back, and no dice are rolled.
        public bool ethNow;
        public const int ETH_X = 5;
        [NativeDisableParallelForRestriction] public NativeArray<float> ethIn, ethOut, ethX;
        // toxic plants (SimConfig.toxins): plant gene PG_TX. Eating one costs TOX_PLANT x toxin x the energy it gives (less
        // for the toxin tolerant, poison_skin), at once: a full-toxin plant costs ~1.5x what it gives. (It first went into the
        // poison store, but that drains at most 0.06 a tick: grazers carried a backlog of ~40 they never paid, so one more
        // toxic meal cost nothing, toxic plants became free food and avoiding them never paid.) toxTaken: each animal's
        // lifetime total (the ethogram's before/after-poisoning tests). The cue the eater
        // sees is only the fruit's colour (colour vision, inputs 33-34); what violet means it has to learn or evolve.
        // Toxic founders start at that hue; afterwards hue and toxin evolve apart (mimicry can appear).
        [NativeDisableParallelForRestriction] public NativeArray<double> toxTaken;
        // ---------------------------------------------------------------- learning within a life (SimConfig.learning)
        // Only the lived brain (brain) learns; young inherit gbrain, so nothing learned is passed on by birth. It can be
        // passed on by imitation (SimRun.Imitation): the young copy what adults do.
        // From its own food (learnOn): when an animal first targets a plant it keeps what it sensed then (tgtIn); on its
        // first bite of that plant it nudges its lived brain by the meal's worth r (-1..1: net energy / energy, so a toxic
        // meal is negative): toward approaching such plants faster and turning toward them (r > 0) or slower and away (r < 0).
        // One plain gradient step through the net (Teach), rate LEARN_LR x the learn gene. Upkeep: LEARN_UPKEEP x (learn +
        // social) a tick: a brain that learns costs energy.
        // learnBase (SimConfig.learnBaseline): a meal's worth is judged against the animal's own recent meals (mealAvg, a
        // running mean of what first bites gave it) instead of against nothing: r = (net - mean) / mean. Without it every
        // meal that isn't toxic counts +1, so it can only learn "approach more"; with it a poor plant teaches "not that one".
        public bool learnBase;
        [NativeDisableParallelForRestriction] public NativeArray<double> mealAvg;
        public bool learnOn, keepIO;
        public bool learnMeals, learnFear; public double learnUpkeep;   // experiments (set from SimConfig): which lessons, and the upkeep's scale          // keepIO: keep every animal's inputs/outputs each tick (imitation reads them)
        public const int G_LEARN = 48, G_SOCIAL = 49, G_WINDOW = 50, G_MODEL = 51;
        public const double LEARN_LR = 0.5, LEARN_STEP = 0.5, LEARN_TURN = 1.0, LEARN_UPKEEP = 0.002, W_CLIP = 4.0, LEARN_CAP = 1.5;
        // pain and alarms (see ColourLesson): bitten and surviving teaches the biter's colour, by how much it hurt
        // (PAIN_FULL energy = a full lesson); an alarm call teaches the colour of the nearest stranger the CALLER could see
        // (gaze following), at ALARM_W of a full lesson, once per call, and never a look-alike's colour (too familiar
        // to fear). callCol / callOk / callT: what a caller was looking at; heard: the caller each animal heard this tick.
        // Fear is learned in one go, as in animals (one bite is remembered): FEAR_LR x the learn gene, 5x a meal's rate.
        public const double PAIN_FULL = 3.0, ALARM_W = 0.4, FEAR_LR = 2.5;
        // only a real alarm teaches: the caller must be fleeing (speed output above ALARM_FLEE) from a stranger within
        // ALARM_NEAR. A relaxed animal calling, or one calling at a stranger far off, teaches nothing.
        public const double ALARM_FLEE = 0.5, ALARM_NEAR = 12.0;
        [NativeDisableParallelForRestriction] public NativeArray<long> painT;   // when it was last bitten (habituation: SimRun.Forget)
        [NativeDisableParallelForRestriction] public NativeArray<float> callCol, scratchIn;
        [NativeDisableParallelForRestriction] public NativeArray<bool> callOk;
        [NativeDisableParallelForRestriction] public NativeArray<long> callT, lessonFrom, lessonT;
        [NativeDisableParallelForRestriction] public NativeArray<int> heard;
        // seeDiet (SimConfig.seeDiet, off): input 8 = the nearest animal's diet gene. Off, prey must tell hunters by how
        // they look (colour, inputs 35-37; size, 7) or learn it.
        public bool seeDiet;
        [NativeDisableParallelForRestriction] public NativeArray<float> tgtIn;
        [NativeDisableParallelForRestriction] public NativeArray<long> tgtB, tgtU;
        [NativeDisableParallelForRestriction] public NativeArray<bool> tgtUsed;
        // colour vision: the colour of what it looks at. Inputs 33, 34: the hue of the plant it is heading for, round the
        // colour wheel (cos, sin of 2 pi hue; 0, 0 when the target isn't a plant). Inputs 35-37: the nearest animal it
        // sees, its r, g, b (each 2c - 1; 0 when none). No colour is special: what violet fruit or a red stranger means is
        // for the brain to learn (SimKernel.Teach, SimRun.Imitation) or evolve. It works the same for food, for prey and for
        // hunters, and it makes mimicry possible (looking like something that bites or poisons).
        // skinBite (SimConfig): scale on the poison a biter takes from its prey's skin toxin (SKIN_BITE x SimTables.SkinToxin a
        // bite; 0 = off, an experiment). Was 1.2 x poison_skin, so every toxin-tolerant grazer poisoned its hunters.
        public double skinBite;
        const double SKIN_BITE = 4.0;
        // leaf colour and the light (LeafLight): leafFit is LeafLight.Table for the run's star and air; a plant grows
        // (1 - leafSel x (1 - fitness of its leaf_hue)) as fast (leafSel 0: leaf colour neutral)
        public NativeArray<double> leafFit; public double leafSel;
        // the air (AirEffects): oxygen against Earth's (animal upkeep) and CO2's effect on plant growth; 1 and 1 for Earth's air
        public double o2Rel, co2Grow;
        public bool toxOn; public double toxHarm;    // toxHarm 0: the warning hue and cue stay, the poison goes (a control)
        public const int PG_TX = SimTables.PG_TX;
        public const double TOX_PLANT = 2.5, TOX_WARN = SimTables.TOX_HUE;
        // plankton per water cell (NWW grid): the stock when last touched, and the tick it was (it regrows lazily, on read)
        [NativeDisableParallelForRestriction] public NativeArray<double> plankS;
        [NativeDisableParallelForRestriction] public NativeArray<long> plankT;
        // what each animal filtered this tick and from which cell: PhaseA reads the stock, PhaseB (serial) takes it away
        [NativeDisableParallelForRestriction] public NativeArray<double> filtTake;
        [NativeDisableParallelForRestriction] public NativeArray<int> filtCell;
        // the sea's plankton: [0] the share of its take each filter feeder gets this tick (supply / last tick's demand,
        // at most 1), [1] this tick's demand, summed in PhaseB
        [NativeDisableParallelForRestriction] public NativeArray<double> plankG;
        [NativeDisableParallelForRestriction] public NativeArray<long> preg, pregN, nestOf, nowner, nslot, ntype, neggs, nplant, nuid, nstall,
            ngrid_head, ngrid_next, nest_next;

        public Climate clim;
        public MtRng rng;
        [ReadOnly] public NativeArray<long> partIdx, isPart, isColour, isMirror, isChain;
        // how hard each animal is held by a gripping biter (LimbChains.Grip): its speed next tick x (1 - held). Set in PhaseB,
        // used up in the animal's own PhaseA.
        [NativeDisableParallelForRestriction] public NativeArray<double> held;
        // what has drained each animal lately (decaying sums, ~200 ticks): [0] running costs (upkeep, moving), [1] thirst,
        // [2] heat or cold, [3] poison, [4] fire. When it runs out of energy, the cause is the biggest extra drain if it was
        // a real share of the running costs, else plain starving (DeathCause)
        [NativeDisableParallelForRestriction] public NativeArray<double> drain;
        public const int DR = 5;                          // drain entries per animal
        const double DRAIN_KEEP = 0.995, DRAIN_SHARE = 0.5;
        // the environment's pressure (SimConfig.rampTicks): 0 at the start, up to SimConfig.rampMax; heat and cold bite
        // harder (narrower comfort band, bigger cost) and plants regrow more slowly. Set by the driver each tick.
        public double ramp;

        // ---------------------------------------------------------------- fire (SimRun.Fire.cs lights, spreads and puts it out)
        // fire: per water cell (the NWW grid, ~2 units) what burns there: 0 nothing, FIRE_GRASS a grass fire, FIRE_WOOD
        // burning bushes and trees (hotter, longer), FIRE_LAVA lava (a flow, or a volcano's crater). Then, from FIRE_NEAR
        // on, one byte per NFC cell: 1 when something burns within sensing range of it, so everyone else skips the look.
        // The driver writes it between ticks; during a tick it is read only.
        // Standing in it hurts (a share of the store a tick, so big and small last as long), less flying over it (heat
        // and smoke) or dug in (a den: only lava gets in), not at all in the water. It burns nests (not spawn in the water,
        // and a den only to lava). Animals smell and see it: inputs FIRE_IN (fire in front: the closest within the
        // forward cone, 0..1 by closeness) and FIRE_IN + 1 (fire to the left +, to the right -), from FireSense.
        public bool fireOn;
        [NativeDisableParallelForRestriction] public NativeArray<byte> fire;
        public const byte FIRE_GRASS = 1, FIRE_WOOD = 2, FIRE_LAVA = 3;
        public const int FIRE_NEAR = 6 * NWW * NWW, FIRE_IN = 53;
        public const double FIRE_SENSE = 14.0;
        const double FIRE_HURT_GRASS = 0.05, FIRE_HURT_WOOD = 0.09, FIRE_HURT_LAVA = 0.4, FIRE_HURT_FLY = 0.3, FIRE_HURT_DEN = 0.15;

        /// <summary>How much of its store fire takes from animal i this tick where it stands (cell wc): 0 if nothing burns.</summary>
        double FireHurt(int i, int wc, bool wet, bool fly)
        {
            byte f = fire[wc];
            if (f == 0 || wet) return 0.0;
            double h = f == FIRE_LAVA ? FIRE_HURT_LAVA : f == FIRE_WOOD ? FIRE_HURT_WOOD : FIRE_HURT_GRASS;
            if (fly) h *= FIRE_HURT_FLY;
            else if (burrowed[i] && f != FIRE_LAVA) h *= FIRE_HURT_DEN;
            return h * stats[i * NS + 3];
        }

        /// <summary>Fire near animal i (in NFC cell ci), as it would feel the heat and smell the smoke: it looks at 15
        /// points on three rings out to FIRE_SENSE across a wide fan ahead. ahead: the closest fire within the forward cone
        /// (1 = at its feet); side: fire to its left (+) against its right (-). Only for animals with fire near them.</summary>
        void FireSense(int ci, int wc, double px, double py, double pz, double hx, double hy, double hz, double lx, double ly, double lz,
                       out double ahead, out double side)
        {
            ahead = 0.0; side = 0.0;
            if (fire[FIRE_NEAR + ci] == 0) return;
            if (fire[wc] != 0) ahead = 1.0;
            for (int ring = 0; ring < 3; ring++)
            {
                double r = ring == 0 ? 2.5 : ring == 1 ? 6.0 : 11.0;
                double close = 1.0 - r / FIRE_SENSE;
                for (int q = -2; q <= 2; q++)
                {
                    double b = q * 0.6;                                    // bearings -1.2 .. 1.2 rad
                    math.sincos(b, out double sb, out double cb);
                    double x = px + (hx * cb + lx * sb) * r, y = py + (hy * cb + ly * sb) * r, z = pz + (hz * cb + lz * sb) * r;
                    byte f = fire[CellOf(x, y, z, NWW)];
                    if (f == 0) continue;
                    double w = close * (f == FIRE_GRASS ? 0.8 : 1.0);
                    if (q >= -1 && q <= 1 && w > ahead) ahead = w;
                    side += w * sb;
                }
            }
            side = math.clamp(side, -1.0, 1.0);
        }

        long DeathCause(int i)
        {
            int o = i * DR;
            double extra = math.max(math.max(drain[o + 1], drain[o + 4]), math.max(drain[o + 2], drain[o + 3]));
            if (extra < DRAIN_SHARE * drain[o]) return EV_STARVE;
            return extra == drain[o + 4] ? EV_BURN : extra == drain[o + 1] ? EV_THIRST : extra == drain[o + 2] ? EV_EXPOSURE : EV_POISON;
        }
        [ReadOnly] public NativeArray<double> partMass, partUpkeep, lo, hi;

        // ---------------------------------------------------------------- scratch: PhaseA -> PhaseB hand-off, snapshots
        [NativeDisableParallelForRestriction] public NativeArray<int> aaA;
        [NativeDisableParallelForRestriction] public NativeArray<double> adA, attA, pdA;
        [NativeDisableParallelForRestriction] public NativeArray<bool> hasParA, alarmA, seedA, newborn;
        [NativeDisableParallelForRestriction] public NativeArray<double> pos0, hdir0, ls0;
        [NativeDisableParallelForRestriction] public NativeArray<bool> bur0;
        [NativeDisableParallelForRestriction] public NativeArray<long> call0;
        // parallel mode: what PhaseB's eat search will look at, found in PhaseA (EatPrep): the cell i ended the move in and
        // the plants within its reach, in PhaseB's order (each entry: 3x3 position << 16 | plant). eatBn -1: too many, search
        // as before. ccell: each carcass's cell this tick (-1: none), worked out side by side (GridsPrep)
        public const int EATK = 16;
        [NativeDisableParallelForRestriction] public NativeArray<int> eatCell, eatB, eatBn, ccell;
        public NativeArray<int> nEvOut;               // [0] events this tick, [1] animals alive at the end of the tick
        public NativeArray<byte> snapBuf;             // PackSnapshot's output (one replay snapshot, as written to the chunk files)
        int freeFrom;                                 // births: every slot below this is taken this tick (see PhaseB)

        // ---------------------------------------------------------------- helpers
        /// <summary>Fruit an animal can't reach still falls: a share of it, eaten off the ground by anyone.</summary>
        const double WINDFALL = 0.35;
        // food niches (SimConfig.niches): less windfall and a steeper cost for reaching down to low fruit, so a reach suits
        // either low or high fruit; thorny plants and hard fruit are richer (x 1 + NICHE_RICH x how thorny / hard) for an
        // animal that can get at them, poorer for one that can't
        public bool niches;
        const double WINDFALL_N = 0.25, OVER_REACH = 0.5, OVER_REACH_N = 1.0, NICHE_RICH = 0.6, THORN_BAR = 0.9, HARD_BAR = 0.85;

        /// <summary>How well animal i gets past thorns (0..1): a shell or a trunk.</summary>
        double ThornGuard(int gi) => math.min(1.0, 0.8 * genes[gi + 15] + 0.7 * genes[gi + 19]);
        /// <summary>How well animal i opens hard fruit (0..1): handling (grip), horns, blunt (crushing) tips.</summary>
        double Cracking(int gi) { int si = gi / NG * NS; return math.min(1.0, stats[si + 32] + 0.5 * genes[gi + 10] + 2.0 * stats[si + 30]); }

        double FoodEff(long kind, double reach, int gi, bool fly, double h, double thorns, double hard)
        {
            double e;
            if (fly)
            {
                if (h < 1.3) return 0.0;
                e = 0.7;
            }
            else
            {
                e = math.min(1.0, math.max(0.0, 1.0 + (reach - 0.75 * h) * 3.0));
                e /= 1.0 + (niches ? OVER_REACH_N : OVER_REACH) * math.max(0.0, reach - 1.2 - 1.5 * math.max(0.0, h - 0.6));
                e = math.max(e, niches ? WINDFALL_N : WINDFALL);     // windfall under it
            }
            if (!niches)
            {
                if (kind == K_NUT) e *= 0.25 + 0.75 * math.min(1.0, stats[gi / NG * NS + 32] + 0.5 * genes[gi + 10]);
                if (thorns > 0.0) e *= 1.0 - 0.7 * thorns * (1.0 - ThornGuard(gi));
                return e;
            }
            if (hard > 0.0) e *= (1.0 + NICHE_RICH * hard) * (1.0 - HARD_BAR * hard * (1.0 - Cracking(gi)));
            if (thorns > 0.0) e *= (1.0 + NICHE_RICH * thorns) * (1.0 - THORN_BAR * thorns * (1.0 - ThornGuard(gi)));
            return e;
        }

        // ---- what plant eaters eat (the gut gene, SimTables.G_GUT): grass on the ground (grazers), leaves on bushes and trees
        // (browsers), fruit on the few plants that bear it (frugivores). Each food has a fibre content and each gut is made
        // for one: GutEff is 1 for a perfect match, GUT_SPEC less per unit of mismatch, never below DIGEST_MIN.
        const double FIBRE_FRUIT = 0.0, FIBRE_LEAF = 0.5, FIBRE_GRASS = 1.0, GUT_SPEC = 1.4, DIGEST_MIN = 0.12;
        // leaves: worth LEAF_VAL of fruit's energy a bite; a grown plant of a bush's foliage holds LEAF_MAX (SimRun.LeafOf)
        // and grows them back as fast as a plant of the same growth grew fruit. A browsed plant bears less fruit.
        public const double LEAF_MAX = 6.0;
        const double LEAF_VAL = 0.5, LEAF_GROW = 0.0156;
        // grass: a cell (~2 units across) holds up to GRASS_FULL where the climate suits it (SimRun.GrassCaps) and grows back
        // GRASS_REGROW of the gap a tick (~1,000 ticks to recover). Worth GRASS_VAL of fruit's energy a bite; a grazer crops
        // GRASS_BITE x its bite a tick from where it stands. Tall animals (reach past GRAZE_TALL) crop less: a long neck is
        // for browse. GRASS_SENSE: how much a patch of grass seen counts as food, against a plant's fruit or leaves.
        public const double GRASS_FULL = 1.5;
        internal const double GRASS_REGROW = 1.0 / 1000, GRASS_VAL = 0.4, GRASS_BITE = 0.6, GRAZE_TALL = 1.1, GRASS_SENSE = 4.0;
        public const long ACT_GRAZE = 5;

        /// <summary>How much of a food with this fibre animal i's gut gets (DIGEST_MIN..1).</summary>
        double GutEff(int gi, double fibre) => math.max(DIGEST_MIN, 1.0 - GUT_SPEC * math.abs(genes[gi + SimTables.G_GUT] - fibre));
        /// <summary>How well a body crops grass (0..1): fliers can't, a tall reach less.</summary>
        static double GrazeEff(double reach, bool fly) => fly ? 0.0 : 1.0 / (1.0 + math.max(0.0, reach - GRAZE_TALL));
        /// <summary>How well animal i gets at leaves hanging at h (0..1): reach as for fruit, but nothing falls; thorns guard
        /// leaves from all but a guarded browser.</summary>
        double BrowseEff(double reach, int gi, bool fly, double h, double thorns)
        {
            double e;
            if (fly) { if (h < 1.3) return 0.0; e = 0.7; }
            else
            {
                e = math.saturate(1.0 + (reach - 0.75 * h) * 3.0);
                e /= 1.0 + OVER_REACH * math.max(0.0, reach - 1.2 - 1.5 * math.max(0.0, h - 0.6));
            }
            if (thorns > 0.0) e *= 1.0 - 0.85 * thorns * (1.0 - ThornGuard(gi));
            return e;
        }
        /// <summary>Fleshy fruit (SimTables.Fleshy): 0 for a dry-seeded plant, 1 for a full fruit bearer.</summary>
        static double Flesh(double sugar) => math.saturate((sugar - SimTables.FLESH_FROM) / SimTables.FLESH_SPAN);
        /// <summary>Plant bi's worth to animal i as food it sees (fruit units): the better of its fruit and its leaves.</summary>
        double PlantFood(int bi, int gi, double diet, double reach, bool fly)
        {
            double th = bpg[bi * NPG + PG_TH];
            double f = berries[bi] > 0.0 ? berries[bi] * FoodEff(bkind[bi], reach, gi, fly, bfh[bi], th, bhard[bi]) * bval[bi] * GutEff(gi, FIBRE_FRUIT) : 0.0;
            double l = bleaf[bi * 3] > 0.0 ? bleaf[bi * 3] * BrowseEff(reach, gi, fly, bleaf[bi * 3 + 2], th) * LEAF_VAL * GutEff(gi, FIBRE_LEAF) : 0.0;
            return (1.0 - diet) * math.max(f, l);
        }
        /// <summary>The grass in water cell wc now: the stock when last touched, grown back toward the cell's full since.</summary>
        public double Grass(int wc)
        {
            int o = wc * 3;
            double cap = grass[o + 2], t0 = grass[o + 1];
            if (t0 < 0.0) return cap;
            return cap - (cap - grass[o]) * math.exp(-GRASS_REGROW * (tick - t0));
        }

        public void DerivedPublic(int slot) => Derived(slot);

        // stats from the limb chains (LimbChains): [30] blunt (shell-cracking), [31] hold (grip: slows a bitten animal), [32]
        // handling (opening nuts), [33] leg support (leg strength / what the body needs: below 1 the legs buckle and it
        // slows), [34] the legs' traction (climbing)
        const double SEG_P = 0.02, CHAIN_SPROUT = 0.005, SIG_UP = 0.012;

        void Derived(int slot)
        {
            int gi = slot * NG, o = slot * NS;
            double size = genes[gi];
            double* gp = (double*)NativeArrayUnsafeUtility.GetUnsafePtr(genes) + gi;
            // --- the limb chains, summed up in the old terms (written back into the mirror genes: SimTables.MIRRORS)
            double cMass = 0, cUp = 0, feet = 0, legL = 0, legS = 0, legT = 0, atk = 0, pierceW = 0, bluntW = 0;
            double hornsE = 0, clawsE = 0, senseE = 0, trunkE = 0, tailE = 0, tailL = 0, tentE = 0, digE = 0, manip = 0, hold = 0, frontReach = 0;
            for (int k = 0; k < LimbChains.MAXC; k++)
            {
                var c = LimbChains.Measure(gp + LimbChains.Off(k), size);
                if (!c.Present) continue;
                double m = c.mult;
                cMass += LimbChains.Mass(c); cUp += LimbChains.Upkeep(c);
                feet += c.legW * m; legL += c.legW * m * c.L; legS += c.legW * m * c.S; legT += c.legW * m * c.tract;
                double w = LimbChains.Weapon(c) * (1.0 - 0.7 * c.legW);       // legs kick, but weakly
                if (w > 0.0)
                {
                    double tp = c.pierce + 0.8 * c.blunt;
                    atk += m * w; pierceW += m * w * c.pierce / tp; bluntW += m * w * 0.8 * c.blunt / tp;
                }
                hornsE += c.headW * m * w / 0.6; clawsE += c.armW * m * w / 1.2;
                double gr = LimbChains.Grip(c) * (1.0 - c.legW) * (1.0 - c.tailW);
                manip += m * gr; hold += m * gr * c.fork;
                senseE += m * c.sense * c.L * (c.headW + 0.5 * c.armW) / 0.72;
                if (m < 1.5 && c.headW > 0.5) trunkE += c.headW * c.grip * c.L / 0.6;
                else tentE += (1.0 - c.legW) * (1.0 - c.tailW) * m * math.saturate((c.n - 2.0) / 2.0) * c.L * c.grip / 0.864;
                tailE += c.tailW * c.L / 1.1; tailL = math.max(tailL, c.tailW * c.L);
                digE += 1.333 * m * c.blunt * c.tract * (c.legW * math.saturate((c.u - 0.6) / 0.15) + c.armW);
                if (c.u > 0.6) frontReach = math.max(frontReach, c.L * (1.0 - c.legW));
            }
            double legLen = feet > 0.0 ? legL / feet : 0.2, tract = feet > 0.0 ? legT / feet : 0.0;
            double jumpE = 0.0;                                   // rear legs clearly longer than the rest: a jumper
            for (int k = 0; k < LimbChains.MAXC && feet > 0.0; k++)
            {
                var c = LimbChains.Measure(gp + LimbChains.Off(k), size);
                if (c.Present && c.legW > 0.0)
                    jumpE += c.legW * c.mult * 0.5 * math.saturate((0.4 - c.u) / 0.2) * math.saturate((c.L / legLen - 1.0) / 0.2);
            }
            Mirror(gi, 1, feet); Mirror(gi, 2, legLen); Mirror(gi, 10, hornsE); Mirror(gi, 18, senseE); Mirror(gi, 19, trunkE);
            Mirror(gi, 20, clawsE); Mirror(gi, 23, tailE); Mirror(gi, 25, digE); Mirror(gi, 27, tentE); Mirror(gi, 31, jumpE);
            Mirror(gi, 42, (tailL - 1.1) / 0.6);
            // --- the rest of the body
            double legs = feet, leg_len = legLen;
            double eyes = math.floor(genes[gi + 3] + 0.5), eye_size = genes[gi + 4];
            double mouth = genes[gi + 6], wings = genes[gi + 9], horns = hornsE, fat = genes[gi + 11];
            double shell = genes[gi + 15], spikes = genes[gi + 16], fins = genes[gi + 17], ant = senseE;
            double glow = genes[gi + 21], camo = genes[gi + 22];
            double tail = tailE, gas = genes[gi + 24], dig = digE, venom = genes[gi + 26], tent = tentE;
            double stalk = genes[gi + 28], pits = genes[gi + 29], ears = genes[gi + 30], jump = jumpE, filt = genes[gi + 32];
            double frill = genes[gi + 35], roots = genes[gi + 37];
            double glide = math.min(wings, 1.0);
            double coat = genes[gi + 38], blen = genes[gi + G_BLEN], amp = genes[gi + SimTables.G_SIG_AMP];
            double mass = size * size + cMass + 0.8 * fat + 0.1 * coat;
            double upkeep = (0.010 * size * size + cUp + 0.004 * eyes * eye_size
                             + 0.003 * mouth + 0.002 * fat + 0.003 * coat + SIG_UP * amp * amp);
            for (int k = 0; k < partIdx.Length; k++)
            {
                int q = (int)partIdx[k];
                if (isMirror[q] == 1) continue;                   // a limb part: its cost is in the chains
                double sz_ = genes[gi + q];
                if (sz_ > 0.0)
                {
                    mass += partMass[k] * sz_;
                    upkeep += partUpkeep[k] * math.pow(sz_, UPKEEP_EXP);
                }
            }
            // toxin stored in the skin (poison_skin above the tolerance: SimTables.SkinToxin) is dear to make and keep
            double skinTox = math.max(0.0, genes[gi + 33] - SimTables.POISON_FROM);
            if (skinTox > 0.0) upkeep += SimTables.POISON_UP * math.pow(skinTox, UPKEEP_EXP);
            if (o2Rel != 1.0) upkeep *= AirEffects.OxygenUpkeep(o2Rel, size);     // thin or rich oxygen: dearer or cheaper to run, the more so the bigger
            // legs that can't carry the body buckle: speed falls off fast below full support
            double support = legs > 0.0 ? legS / (LimbChains.K_SUP * mass) : 0.0;
            double legpow = (1.0 - math.exp(-legs / 2.0)) * leg_len * math.pow(math.saturate(support), 1.5) * (0.85 + 0.3 * tract) + 0.25 * tent;
            double balance = 1.0 + (legs <= 2.5 ? 0.18 : 0.08) * math.min(tail, 2.0);
            stats[o + 0] = mass;
            stats[o + 1] = (1.2 * legpow * balance / math.sqrt(mass) / (1.0 + 0.25 * fins) / (1.0 + 0.12 * dig)
                            / (1.0 + 0.1 * roots) * (1.0 + 0.25 * glide));
            stats[o + 2] = upkeep;
            stats[o + 3] = 40.0 * size * size + 80.0 * fat;
            stats[o + 4] = 0.6 * size + 0.5 * mouth + frontReach;
            stats[o + 5] = math.max(0.0, 0.5 * horns + 0.3 * size + 0.6 * shell - 0.15 * gas);
            stats[o + 6] = wings >= WING_FLIGHT ? 2.5 * wings / math.sqrt(mass) : 0.0;
            stats[o + 7] = eyes * eye_size * 12.0 * (1.2 - 0.4 * genes[gi + 5]) * (1.0 + 0.5 * stalk);
            stats[o + 8] = 0.6 + 2.4 * genes[gi + 5];
            stats[o + 9] = eyes < 0.5 ? 0.0 : 1.0;
            stats[o + 10] = ((0.12 * stats[o + 1] + (0.9 * fins + 0.25 * tail + 0.35 * tent + 0.1 * gas) / math.sqrt(mass))
                             / (1.0 + LEG_DRAG * legs * leg_len)) * (1.0 + BLEN_SWIM * blen);
            stats[o + 11] = 4.0 * ant;
            stats[o + 12] = 3.0 * spikes;
            stats[o + 13] = math.min(1.0, fins + gas);
            stats[o + 14] = (0.4 * mouth + 0.5 * atk) * size;
            stats[o + 15] = math.min(0.8, 0.25 * pierceW);
            stats[o + 16] = math.max(0.4, 1.0 - 0.2 * camo);
            stats[o + 17] = glow;
            stats[o + 18] = 0.012 * math.pow(dig, 0.8);
            stats[o + 19] = 1.5 * venom;
            stats[o + 20] = 1.0 / ((1.0 + 0.15 * gas) * (1.0 + 0.4 * glide));
            stats[o + 21] = 0.2 * tent;
            stats[o + 22] = 1.0 + 0.1 * stalk;
            stats[o + 23] = 6.0 * pits;
            stats[o + 24] = 8.0 * ears;
            stats[o + 25] = 0.9 * jump / math.sqrt(mass);
            stats[o + 26] = 0.03 * math.pow(filt, 0.8);     // filter feeding (0.02 before the plankton was shared: it barely paid its own upkeep)
            stats[o + 27] = 0.03 * roots;
            stats[o + 28] = 1.0 + 0.3 * frill;
            stats[o + 29] = gas >= GAS_FLOAT ? 1.0 : 0.0;
            stats[o + 30] = math.min(0.8, 0.25 * bluntW * math.sqrt(mass));
            stats[o + 31] = math.min(0.6, 0.3 * hold);
            stats[o + 32] = manip;
            stats[o + 33] = support;
            stats[o + 34] = tract;
        }

        void Mirror(int gi, int q, double v) => genes[gi + q] = math.clamp(v, lo[q], hi[q]);

        /// <summary>The limb chains of a newborn at gene row gs mutate (LimbChains): a segment added or dropped, segment
        /// sizes nudged, tip values nudged; an empty slot can sprout a one-segment stub with a tip near nothing; a chain
        /// whose thinnest segment wastes away is lost. Absent chains keep drifting socket genes, so a sprout can come up
        /// anywhere. mf: how many times as often as usual each change happens (a crowded kind's young, CrowdOf).</summary>
        void MutateChains(int gs, double mf)
        {
            double mp = math.min(1.0, MUT_P * mf);
            for (int k = 0; k < LimbChains.MAXC; k++)
            {
                int b = gs + LimbChains.Off(k);
                int n = (int)math.clamp(math.floor(genes[b] + 0.5), 0, LimbChains.MAXS);
                if (n > 0 && rng.Random() < SEG_P * mf)
                {
                    if ((n == 1 || rng.Random() < 0.5) && n < LimbChains.MAXS)
                    {
                        genes[b + LimbChains.LEN + n] = 0.9 * genes[b + LimbChains.LEN + n - 1];
                        genes[b + LimbChains.RAD + n] = 0.9 * genes[b + LimbChains.RAD + n - 1];
                        n++;
                    }
                    else { n--; genes[b + LimbChains.LEN + n] = 0.0; genes[b + LimbChains.RAD + n] = 0.0; }
                }
                else if (n == 0 && rng.Random() < CHAIN_SPROUT * mf)
                {
                    n = 1;
                    genes[b + LimbChains.LEN] = 0.15 + 0.15 * rng.Random();
                    genes[b + LimbChains.RAD] = 0.04 + 0.03 * rng.Random();
                    for (int t = 0; t < 5; t++) genes[b + LimbChains.GRIP + t] = 0.02 + 0.04 * rng.Random();
                }
                if (rng.Random() < mp) genes[b + LimbChains.U] += rng.Normal() * 0.02;
                if (rng.Random() < mp) genes[b + LimbChains.TH] += rng.Normal() * 0.02;
                if (rng.Random() < mp) genes[b + LimbChains.PAIR] += rng.Normal() * 0.05;
                double rmin = double.MaxValue;
                for (int s = 0; s < n; s++)
                {
                    int ql = b + LimbChains.LEN + s, qr = b + LimbChains.RAD + s;
                    if (rng.Random() < mp) genes[ql] += rng.Normal() * (0.02 + 0.06 * genes[ql]);
                    if (rng.Random() < mp) genes[qr] += rng.Normal() * (0.004 + 0.06 * genes[qr]);
                    rmin = math.min(rmin, genes[qr]);
                }
                if (n > 0)
                    for (int t = 0; t < 5; t++)
                        if (rng.Random() < mp) genes[b + LimbChains.GRIP + t] += rng.Normal() * 0.04;
                if (n > 0 && rmin < LimbChains.RAD_LOSE) n = 0;   // wasted away
                if (n == 0)
                    for (int f = LimbChains.LEN; f < LimbChains.PER; f++) genes[b + f] = 0.0;
                genes[b] = n;
                for (int f = 1; f < LimbChains.PER; f++) genes[b + f] = math.clamp(genes[b + f], lo[b - gs + f], hi[b - gs + f]);
            }
        }

        /// <summary>Which chains come from the mate (bit k set), for a mated birth or clutch: whole chains, never mixed.</summary>
        long ChainMask() { long m = 0; for (int k = 0; k < LimbChains.MAXC; k++) if (rng.Random() < 0.5) m |= 1L << k; return m; }
        static int ChainOf(int q) => (q - LimbChains.BASE) / LimbChains.PER;

        /// <summary>Where animal i keeps its stores: its kind's home if it's bound to one (the player too), else its site.</summary>
        void StoreTarget(int i, out double x, out double y, out double z)
        {
            bool me = IsPlayer(i);
            if (homeOn && (homeBound[i] || me))
            {
                if (larderOn) { x = larderX; y = larderY; z = larderZ; } else { x = homeX; y = homeY; z = homeZ; }
                return;
            }
            x = site[i * 3]; y = site[i * 3 + 1]; z = site[i * 3 + 2];
        }

        /// <summary>Food stores (see G_HOARD): eat its own load when low; near its site, leave its load in the store there
        /// and, hungry, eat from a store its look-alikes made. Serial (PhaseB).</summary>
        void Stores(int i, double px, double py, double pz, double diet, bool me)
        {
            int si = i * NS, gi = i * NG;
            double max = stats[si + 3];
            if (carry[i] > 0.0 && energy[i] < STORE_LOW * max) { energy[i] += carry[i]; intake[i] += carry[i]; carry[i] = 0.0; }
            StoreTarget(i, out double tx, out double ty, out double tz);
            double dT = Dist3(px, py, pz, tx, ty, tz);
            if (dT > STORE_NEAR) return;
            if (parB && carry[i] > 0.0 && dT < STORE_DROP)
            {   // side by side: into a store there already (only stores near it: tested by distance first); a new store is
                // made after the tiles (OP_STORE), since its slot is shared by the whole world
                int best = -1; double bd = STORE_MERGE;
                int hi = (int)glob[5];
                for (int s = 0; s < hi; s++)
                {
                    double d = Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tx, ty, tz);
                    if (d < bd && storeFood[s] > 0.0 && storeMeat[s] == 0) { bd = d; best = s; }
                }
                if (me && GuestOf(i) < 0) ctrlUse[CU_STORE] += carry[i];
                if (best >= 0) storeFood[best] += carry[i];
                else OpAt(OP_STORE, i, 0, carry[i], tx, ty, tz);
                carry[i] = 0.0;
            }
            else if (carry[i] > 0.0 && dT < STORE_DROP)
            {
                int best = -1, free = -1; double bd = STORE_MERGE;
                int hi = (int)glob[5];                            // every slot from hi up is empty
                for (int s = 0; s < hi; s++)
                {
                    if (storeFood[s] > 0.0)
                    {
                        if (storeMeat[s] != 0) continue;                  // a meat store (the rack's, the weir's): not for fruit
                        double d = Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tx, ty, tz);
                        if (d < bd) { bd = d; best = s; }
                    }
                    else if (free < 0) free = s;
                }
                if (free < 0 && hi < NSTORE) free = hi;
                int q = best >= 0 ? best : free;
                if (q >= 0)
                {
                    if (best < 0)
                    {
                        storePos[q * 3] = tx; storePos[q * 3 + 1] = ty; storePos[q * 3 + 2] = tz; storeEaten[q] = 0.0; storeMeat[q] = 0;
                        for (int c = 0; c < 3; c++) storeCol[q * 3 + c] = genes[gi + 12 + c];
                    }
                    if (me && GuestOf(i) < 0) ctrlUse[CU_STORE] += carry[i];
                    storeFood[q] += carry[i]; carry[i] = 0.0;
                    if (q >= glob[5]) glob[5] = q + 1;
                }
            }
            bool nestEat = me && homeOn && Dist3(px, py, pz, homeX, homeY, homeZ) < NEST_EAT_IN;   // you, in your nest: anything in reach of home
            if (energy[i] < (nestEat ? NEST_EAT_FULL : STORE_HUNGRY) * max)
            {
                double reach = nestEat ? NEST_EAT_R : stats[si + 4] + 1.5;
                double bite0 = 0.4 * genes[gi + 6] * math.sqrt(genes[gi + 0]) * 4.0;
                int hi = (int)glob[5];
                for (int s = 0; s < hi; s++)
                {
                    if (Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], px, py, pz) > reach) continue;
                    if (storeFood[s] <= 0.0 || (!me && VillageStore(s))) continue;
                    bool meat = storeMeat.IsCreated && storeMeat[s] != 0;
                    if (meat ? diet < 0.3 : diet >= 0.95) continue;               // fruit for plant eaters, dried meat and fish for meat eaters
                    double cd = math.abs(storeCol[s * 3] - genes[gi + 12]) + math.abs(storeCol[s * 3 + 1] - genes[gi + 13]) + math.abs(storeCol[s * 3 + 2] - genes[gi + 14]);
                    if (cd >= KIN_CD) continue;                                   // another kind's store
                    double bite = bite0 * (meat ? diet : 1.0 - diet);
                    double take = math.min(storeFood[s], bite);
                    storeFood[s] -= take;
                    energy[i] += take; intake[i] += take; xstat[11] += take;
                    if (!me) storeEaten[s] += take;
                    Act(i, ACT_PLANT, 14);
                    break;
                }
            }
        }

        void DropCarcass(double x, double y, double z, double meat)
        {
            if (parB) { OpAt(OP_CARCASS, -1, -1, meat, x, y, z); return; }
            DropCarcassNow(x, y, z, meat);
        }

        void DropCarcassNow(double x, double y, double z, double meat)
        {
            long k = car_next[0];
            cpos[(int)k * 3] = x; cpos[(int)k * 3 + 1] = y; cpos[(int)k * 3 + 2] = z; cmeat[(int)k] = meat; cborn[(int)k] = tick;
            car_next[0] = (k + 1) % NCAR;
        }

        void DropSeed(double x, double y, double z, int i)
        {
            if (parB) { OpAt(OP_SEED, gut[i * 3], gut[i * 3 + 1], 0.0, x, y, z); gut[i * 3] = -1; return; }
            DropSeedNow(x, y, z, gut[i * 3], gut[i * 3 + 1]);
            gut[i * 3] = -1;
        }

        void DropSeedNow(double x, double y, double z, long plant, long uid)
        {
            long k = glob[4];
            if (k < seedbuf.Length / 5)
            {
                int o = (int)k * 5;
                seedbuf[o] = x; seedbuf[o + 1] = y; seedbuf[o + 2] = z;
                seedbuf[o + 3] = plant; seedbuf[o + 4] = uid;
                glob[4] = k + 1;
            }
        }

        void Ev(long code, long a, long b)
        {
            int o = nEv * 3;
            ev_buf[o] = code; ev_buf[o + 1] = a; ev_buf[o + 2] = b; nEv++;
        }

        // "other animal" reads: live state in serial mode, start-of-tick snapshot in parallel mode
        double OPos(int j, int c) => par ? pos0[j * 3 + c] : pos[j * 3 + c];
        double OHdir(int j, int c) => par ? hdir0[j * 3 + c] : hdir[j * 3 + c];
        double OLastSpd(int j) => par ? ls0[j] : last_spd[j];
        bool OBurrowed(int j) => par ? bur0[j] : burrowed[j];
        long OCall(int j) => par ? call0[j] : soc[j * NSOC + SOC_CALL];

        // ---------------------------------------------------------------- the plants (start of step())
        public void Plant(int b)
        {
            if (bfallow[b] > 0)
            {
                bfallow[b] -= 1;
                if (bfallow[b] == 0) bfallow[b] = -1;
                return;
            }
            if (bfallow[b] < 0) return;
            if ((tick % 10 == 0 || bgrow[b] < 0.0) && rainOn) GrowRain(b);
            else if (tick % 10 == 0 || bgrow[b] < 0.0)
            {
                bool new_ = bgrow[b] < 0.0;
                double x = bpos[b * 3], y = bpos[b * 3 + 1], z = bpos[b * 3 + 2];
                double bl_ = Daylight(x, y, z, sx, sy, sz);
                double bt_ = Temperature(clim, x, y, z, tick, bl_, belev[b]);
                Weather(clim, x, y, z, tick, out _, out double br_);
                int pg = b * NPG;
                double cold_ = bpg[pg + PG_CO];
                double hot_ = math.min(1.0, math.max(0.0, (bt_ - 0.5) / 0.4));
                double succ_ = bpg[pg + PG_SC], broad_ = bpg[pg + PG_BL], wr_ = bpg[pg + PG_WR];
                double g_ = Growth(bt_ + 0.25 * cold_, math.max(br_, 0.7 * succ_)) * (1.0 - 0.35 * cold_ * hot_);
                g_ *= 1.0 - 0.6 * bdry[b] * (1.0 - succ_);
                double warm_ = math.min(1.0, math.max(0.0, (bt_ - 0.4) / 0.4));
                double lush_ = math.min(1.0, math.max(0.0, (bt_ - 0.55) / 0.3)) * br_ * (1.0 - bdry[b]);
                g_ *= (1.0 + 0.8 * broad_ * lush_) * (1.0 - 0.5 * broad_ * bdry[b]) * (1.0 - 0.4 * broad_ * (1.0 - warm_));
                g_ *= (1.0 + 0.3 * wr_ * bnearw[b]) * (1.0 - 0.55 * wr_ * (1.0 - bnearw[b]));
                if (leafSel > 0.0)                     // its leaves' colour against this world's light (kelp too: the sea's light is the sky's for now)
                    g_ *= 1.0 - leafSel * (1.0 - LeafLight.Lookup(leafFit, bpg[pg + SimTables.PG_LH], z / SimPlanet.R));
                g_ *= co2Grow;                         // CO2 to fix (1 for Earth's air)
                bgrow[b] = g_;
                bclim[b] = new_ ? math.max(0.15, bgrow[b]) : 0.9975 * bclim[b] + 0.0025 * bgrow[b];
            }
            // fruit only on a fleshy-fruited plant (its sugar), and less on one browsed bare
            int lo = b * 3; double lmax = bleaf[lo + 1];
            double leafy = lmax > 0.0 ? bleaf[lo] / lmax : 1.0;
            double slow = 1.0 - 0.15 * math.min(1.0, ramp);
            berries[b] = math.min(BERRY_MAX, berries[b] + 0.012 * bfert[b] * 1.3 * bgrow[b] * (0.3 + 0.7 * bvig[b]) * bmul[b] * slow
                                                          * Flesh(bpg[b * NPG + PG_SU]) * (0.4 + 0.6 * leafy));
            if (campMask != 0) Tended(b, slow, leafy);
            if (lmax > 0.0 && bleaf[lo] < lmax)
                bleaf[lo] = math.min(lmax, bleaf[lo] + LEAF_GROW * math.max(0.0, bgrow[b]) * (0.3 + 0.7 * bvig[b]) * (lmax / LEAF_MAX) * slow);
            if (bclim[b] < 0.05)
            {
                bvig[b] -= 1.0 / 1500;
                if (bvig[b] <= 0.0) { bvig[b] = 0.0; berries[b] = 0.0; bfallow[b] = BUSH_FALLOW; }
            }
            else bvig[b] = math.min(1.0, bvig[b] + BUSH_HEAL);
        }

        /// <summary>Plant's growth with the rain map (rainOn): the same as Plant's own, but round this place's own rainfall
        /// (bwet). A copy on purpose, kept out of line: the jobs are built with fast float maths, and touching Plant's own
        /// sum (even behind the flag) changed runs without the rain map in their last bits. Keep the two alike.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void GrowRain(int b)
        {
            bool new_ = bgrow[b] < 0.0;
            double x = bpos[b * 3], y = bpos[b * 3 + 1], z = bpos[b * 3 + 2];
            double bl_ = Daylight(x, y, z, sx, sy, sz);
            double bt_ = Temperature(clim, x, y, z, tick, bl_, belev[b]);
            Weather(clim, x, y, z, tick, out _, out double br_);
            br_ = math.min(1.0, math.max(0.0, br_ + bwet[b] - 0.5));   // the weather's swing round this place's own rainfall
            int pg = b * NPG;
            double cold_ = bpg[pg + PG_CO];
            double hot_ = math.min(1.0, math.max(0.0, (bt_ - 0.5) / 0.4));
            double succ_ = bpg[pg + PG_SC], broad_ = bpg[pg + PG_BL], wr_ = bpg[pg + PG_WR];
            double g_ = Growth(bt_ + 0.25 * cold_, math.max(br_, 0.7 * succ_)) * (1.0 - 0.35 * cold_ * hot_);
            g_ *= 1.0 - 0.6 * bdry[b] * (1.0 - succ_);
            double warm_ = math.min(1.0, math.max(0.0, (bt_ - 0.4) / 0.4));
            double lush_ = math.min(1.0, math.max(0.0, (bt_ - 0.55) / 0.3)) * br_ * (1.0 - bdry[b]);
            g_ *= (1.0 + 0.8 * broad_ * lush_) * (1.0 - 0.5 * broad_ * bdry[b]) * (1.0 - 0.4 * broad_ * (1.0 - warm_));
            g_ *= (1.0 + 0.3 * wr_ * bnearw[b]) * (1.0 - 0.55 * wr_ * (1.0 - bnearw[b]));
            if (leafSel > 0.0)                     // its leaves' colour against this world's light (kelp too: the sea's light is the sky's for now)
                g_ *= 1.0 - leafSel * (1.0 - LeafLight.Lookup(leafFit, bpg[pg + SimTables.PG_LH], z / SimPlanet.R));
            g_ *= co2Grow;                         // CO2 to fix (1 for Earth's air)
            bgrow[b] = g_;
            bclim[b] = new_ ? math.max(0.15, bgrow[b]) : 0.9975 * bclim[b] + 0.0025 * bgrow[b];
        }

        // ---------------------------------------------------------------- grids (and, in parallel mode, the snapshot)
        public void Grids()
        {
            for (int i = 0; i < MAXN; i++) soc[i * NSOC + SOC_BITTEN] = 0;
            for (int c = 0; c < NCELL; c++) cgrid_head[c] = -1;
            for (int k = 0; k < NCAR; k++)
            {
                if (cmeat[k] > 0.0)
                {
                    cmeat[k] *= 0.998;
                    if (cmeat[k] < 0.3) cmeat[k] = 0.0;
                    else
                    {
                        int c = CellOf(cpos[k * 3], cpos[k * 3 + 1], cpos[k * 3 + 2], NFC);
                        cgrid_next[k] = cgrid_head[c]; cgrid_head[c] = k;
                    }
                }
            }
            for (int c = 0; c < NCELL; c++) ngrid_head[c] = -1;
            for (int n = 0; n < NNEST; n++)
                if (neggs[n] > 0)
                {
                    int c = CellOf(npos[n * 3], npos[n * 3 + 1], npos[n * 3 + 2], NFC);
                    ngrid_next[n] = ngrid_head[c]; ngrid_head[c] = n;
                }
            for (int c = 0; c < NCELL; c++) grid_head[c] = -1;
            for (int i = 0; i < MAXN; i++)
            {
                if (alive[i])
                {
                    int c = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NFC);
                    acell[i] = c;
                    grid_next[i] = grid_head[c]; grid_head[c] = i;
                    if (par)
                    {
                        for (int q = 0; q < 3; q++) { pos0[i * 3 + q] = pos[i * 3 + q]; hdir0[i * 3 + q] = hdir[i * 3 + q]; }
                        ls0[i] = last_spd[i]; bur0[i] = burrowed[i]; call0[i] = soc[i * NSOC + SOC_CALL];
                    }
                }
                newborn[i] = false;
            }
            CountCrowds();
        }

        /// <summary>Parallel mode, Grids' per-item work side by side (index q: animal q and carcass q): bitten reset, cells,
        /// the start-of-tick snapshot, carcass decay. GridsLink then builds the lists in the same order as Grids.</summary>
        public void GridsPrep(int q)
        {
            if (q < MAXN)
            {
                soc[q * NSOC + SOC_BITTEN] = 0;
                if (parB) { alive0[q] = alive[q]; tLong[L_AGE + q] = age[q]; }
                if (alive[q])
                {
                    acell[q] = CellOf(pos[q * 3], pos[q * 3 + 1], pos[q * 3 + 2], NFC);
                    for (int c = 0; c < 3; c++) { pos0[q * 3 + c] = pos[q * 3 + c]; hdir0[q * 3 + c] = hdir[q * 3 + c]; }
                    ls0[q] = last_spd[q]; bur0[q] = burrowed[q]; call0[q] = soc[q * NSOC + SOC_CALL];
                }
                newborn[q] = false;
            }
            if (q < NCAR)
            {
                int cc = -1;
                if (cmeat[q] > 0.0)
                {
                    cmeat[q] *= 0.998;
                    if (cmeat[q] < 0.3) cmeat[q] = 0.0;
                    else cc = CellOf(cpos[q * 3], cpos[q * 3 + 1], cpos[q * 3 + 2], NFC);
                }
                ccell[q] = cc;
            }
        }

        public void GridsLink()
        {
            for (int c = 0; c < NCELL; c++) { cgrid_head[c] = -1; ngrid_head[c] = -1; grid_head[c] = -1; }
            for (int k = 0; k < NCAR; k++)
            {
                int c = ccell[k];
                if (c >= 0) { cgrid_next[k] = cgrid_head[c]; cgrid_head[c] = k; }
            }
            for (int n = 0; n < NNEST; n++)
                if (neggs[n] > 0)
                {
                    int c = CellOf(npos[n * 3], npos[n * 3 + 1], npos[n * 3 + 2], NFC);
                    ngrid_next[n] = ngrid_head[c]; ngrid_head[c] = n;
                }
            for (int i = 0; i < MAXN; i++)
                if (alive[i]) { int c = (int)acell[i]; grid_next[i] = grid_head[c]; grid_head[c] = i; }
            CountCrowds();
        }

        // ---------------------------------------------------------------- one animal: look, think, move, costs
        public void PhaseA(int i, double* inp, double* hid, double* outv)
        {
            int village = VillageOf(i);
            if (village >= 0) { VillagerA(i, village); return; }         // no brain: a job (SimKernel.Village.cs)
            int gi = i * NG, si = i * NS, so = i * NSOC;
            double diet = genes[gi + 7];
            for (int q = 0; q < DR; q++) drain[i * DR + q] *= DRAIN_KEEP;
            if (poison[i] > 0.0)
            {
                double dp = math.min(poison[i], 0.06);
                poison[i] -= dp; energy[i] -= dp; drain[i * DR + 3] += dp;
            }
            double px_ = pos[i * 3], py_ = pos[i * 3 + 1], pz_ = pos[i * 3 + 2];
            double hx = hdir[i * 3], hy = hdir[i * 3 + 1], hz = hdir[i * 3 + 2];
            double nx_ = px_ / R, ny_ = py_ / R, nz_ = pz_ / R;
            double lx_ = ny_ * hz - nz_ * hy, ly_ = nz_ * hx - nx_ * hz, lz_ = nx_ * hy - ny_ * hx;
            double light = Daylight(px_, py_, pz_, sx, sy, sz);
            double sight_mult = 0.4 + 0.6 * light;
            int wc = CellOf(px_, py_, pz_, NWW);
            double elev_i = elev[wc];
            bool wetA = wsd[wc] > 0.0;
            double temp_i = Temperature(clim, px_, py_, pz_, tick, light, elev_i);
            Weather(clim, px_, py_, pz_, tick, out _, out double rain_i);
            double seas = 0.4 + 0.9 * Growth(temp_i, rain_i);
            double dark = 1.0 - light;
            double eye_r = stats[si + 7] * math.min(1.0, sight_mult + 0.2 * stats[si + 17] * dark);
            double fov = stats[si + 8], ant_r = stats[si + 11];
            if (blind[i] > 0) { blind[i] -= 1; eye_r = 0.0; }
            double heat_r = stats[si + 23] * (0.6 + 0.4 * dark);
            double ear_r = stats[si + 24];
            eye_r = math.min(eye_r, SENSE_MAX);
            double sense = math.min(SENSE_MAX, math.max(math.max(eye_r + (eye_r > 0 ? 6.0 * dark : 0.0), ant_r), math.max(heat_r, ear_r)));
            if (jump_cd[i] > 0) jump_cd[i] -= 1;
            if (ink_cd[i] > 0) ink_cd[i] -= 1;
            if (ink_flash[i] > 0) ink_flash[i] -= 1;
            if ((act[i] & 255) > 0) { act[i] -= 1; if ((act[i] & 255) == 0) act[i] = 0; }
            if (soc[so + SOC_CALL] > 0) soc[so + SOC_CALL] -= 1;
            if (soc[so + SOC_CALLCD] > 0) soc[so + SOC_CALLCD] -= 1;
            if (soc[so + SOC_STORYCD] > 0) soc[so + SOC_STORYCD] -= 1;
            soc[so + SOC_UNBUR] = burrowed[i] ? 0 : math.min(100000L, soc[so + SOC_UNBUR] + 1);
            double hear_r = CALL_HEAR + ear_r;
            double scan = math.min(SENSE_MAX, math.max(sense, hear_r));
            bool fly_now = flying[i];
            int ci = (int)acell[i];
            double meatR = math.min(KMAX * CELL, (scan + (scavenge && diet > 0.3 ? SCENT_ANT * genes[gi + 18] : 0.0)) * (1.0 + meatSmell * diet));
            int k = math.min((int)(math.max(scan, meatR) / CELL) + 1, KMAX);
            double ch = 1.0, sh = 0.0;
            double fx = 0.0, fy = 0.0, fval = 0.0, fd = 1e9; int aa = -1; double ad = 1e9; int fb = -1;   // fb: the food target, if a plant
            double fscore = 0.0;
            double smx = 0.0, smy = 0.0;
            double kd = 1e9, kdx = 0.0, kdy = 0.0; long kin_n = 0; double ka_c = 0.0, ka_s = 0.0;
            double cdd = 1e9, cdx = 0.0, cdy = 0.0; int cj = -1;     // cj: the caller it hears
            double nkd = 1e9; int nk = -1;                            // nk: the nearest stranger (not a look-alike) it sees
            double st4 = stats[si + 4];
            double g12 = genes[gi + 12], g13 = genes[gi + 13], g14 = genes[gi + 14];
            double* eyeF = stackalloc double[EYE_R]; double* eyeA = stackalloc double[EYE_R];
            double* nbD = stackalloc double[NBR_K]; int* nbJ = stackalloc int[NBR_K];
            for (int q = 0; q < NBR_K; q++) { nbD[q] = 1e9; nbJ[q] = -1; }
            int alignedN = 0; double myV = last_spd[i];
            double ftx = 0.0, fty = 0.0, ftz = 0.0; int kj = -1;
            int sI = i * SCI, sD = i * SCD;
            bool doScan = !halfSense || eyes || ((tick + i) & 1) == 0 || scanD[sD + 12] == 0.0 || IsPlayer(i);
            for (int r = 0; r < EYE_R; r++) { eyeF[r] = 0.0; eyeA[r] = 0.0; }
            if (scan > 0 && doScan)
            {
                for (int ox = -k; ox <= k; ox++)
                {
                    for (int oy = -k; oy <= k; oy++)
                    {
                        int c = nbr[ci * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        if (c < 0) continue;
                        if (diet < 0.95)
                        {
                            long b = bgrid_head[c];
                            while (b >= 0)
                            {
                                int bi = (int)b;
                                double v = PlantFood(bi, gi, diet, st4, fly_now);
                                if (v > 0.5)
                                {
                                    Local(px_, py_, pz_, hx, hy, hz, bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], out double dx, out double dy, out double d);
                                    if (d < scan && d > 0.5)
                                    {
                                        double wsm = v / (d * (1.0 + d / 10.0));
                                        smx += dx * wsm; smy += dy * wsm;
                                    }
                                    double sc_ = v / (d + 4.0);
                                    if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                    { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = bi; ftx = bpos[bi * 3]; fty = bpos[bi * 3 + 1]; ftz = bpos[bi * 3 + 2]; }
                                    if (eyes) EyeFood(eyeF, dx, dy, d, v, eye_r, ant_r, fov, sense);
                                }
                                b = bgrid_next[bi];
                            }
                        }
                        if (diet > 0.05)
                        {
                            long q = cgrid_head[c];
                            while (q >= 0)
                            {
                                int qi = (int)q;
                                double v = cmeat[qi] * diet;
                                if (v > 0.5)
                                {
                                    Local(px_, py_, pz_, hx, hy, hz, cpos[qi * 3], cpos[qi * 3 + 1], cpos[qi * 3 + 2], out double dx, out double dy, out double d);
                                    if (d < meatR && d > 0.5)
                                    {
                                        double wsm = v / (d * (1.0 + d / 10.0));
                                        smx += dx * wsm; smy += dy * wsm;
                                    }
                                    double sc_ = v / (d + 4.0);
                                    if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                    { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = -1; ftx = cpos[qi * 3]; fty = cpos[qi * 3 + 1]; ftz = cpos[qi * 3 + 2]; }
                                    if (eyes) EyeFood(eyeF, dx, dy, d, v, eye_r, ant_r, fov, sense);
                                }
                                q = cgrid_next[qi];
                            }
                        }
                        // clutches it could get at smell and look like food (so egg thieves can find nests)
                        if (diet > 0.3 || genes[gi + 32] > 0.3)
                        {
                            long nq = ngrid_head[c];
                            while (nq >= 0)
                            {
                                int nn = (int)nq; nq = ngrid_next[nn];
                                if (!CanRaid(i, nn, fly_now, wetA, diet)) continue;
                                double v = neggs[nn] * negg[nn] * EGG_MEAT * math.max(diet, 0.6) * 0.5;
                                if (v <= 0.5) continue;
                                Local(px_, py_, pz_, hx, hy, hz, npos[nn * 3], npos[nn * 3 + 1], npos[nn * 3 + 2], out double dx, out double dy, out double d);
                                if (d < scan && d > 0.5)
                                {
                                    double wsm = v / (d * (1.0 + d / 10.0));
                                    smx += dx * wsm; smy += dy * wsm;
                                }
                                double sc_ = v / (d + 4.0);
                                if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = -1; ftx = npos[nn * 3]; fty = npos[nn * 3 + 1]; ftz = npos[nn * 3 + 2]; }
                                if (eyes) EyeFood(eyeF, dx, dy, d, v, eye_r, ant_r, fov, sense);
                            }
                        }
                        long jl = grid_head[c];
                        while (jl >= 0)
                        {
                            int j = (int)jl;
                            if (j != i)
                            {
                                Local(px_, py_, pz_, hx, hy, hz, OPos(j, 0), OPos(j, 1), OPos(j, 2), out double dx, out double dy, out double d);
                                double er_j = eye_r > 0 ? eye_r * stats[j * NS + 16] + 2.0 * stats[j * NS + 17] * dark : 0.0;
                                bool seen = d < heat_r;
                                if (!OBurrowed(j))
                                    seen = seen || d < ant_r || (d < ear_r && OLastSpd(j) > 0.05) ||
                                           (d < er_j && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov);
                                double kcd = 1e9;
                                if (seen) { int gj = j * NG; kcd = math.abs(genes[gj + 12] - g12) + math.abs(genes[gj + 13] - g13) + math.abs(genes[gj + 14] - g14); }
                                if (d < ad && seen && (!preyNonKin || !SameKind(i, j, kcd))) { ad = d; aa = j; }
                                if (eyes && seen && (!preyNonKin || !SameKind(i, j, kcd)))
                                {   // anything it senses (feelers, heat, ears too) lands in the nearest ray
                                    int r = EyeRay(dx, dy, fov);
                                    double st = math.max(0.0, 1.0 - 0.75 * d / sense);
                                    if (st > eyeA[r]) eyeA[r] = st;
                                }
                                if (OCall(j) > 0 && d < hear_r && d < cdd) { cdd = d; cdx = dx; cdy = dy; cj = j; }
                                if (seen && kcd >= KIN_CD && d < nkd) { nkd = d; nk = j; }
                                if (seen)
                                {
                                    if (kcd < KIN_CD)
                                    {
                                        if (d < kd) { kd = d; kdx = dx; kdy = dy; kj = j; }
                                        if (d < NBR_R && d < nbD[NBR_K - 1])
                                        {
                                            int q = NBR_K - 1;
                                            while (q > 0 && d < nbD[q - 1]) { nbD[q] = nbD[q - 1]; nbJ[q] = nbJ[q - 1]; q--; }
                                            nbD[q] = d; nbJ[q] = j;
                                        }
                                        if (d < ALIGN_R)
                                        {
                                            double vj = OLastSpd(j);
                                            if (vj > 0.05 && myV > 0.05 && math.abs(vj - myV) < 0.35 * math.max(vj, myV) &&
                                                OHdir(j, 0) * hx + OHdir(j, 1) * hy + OHdir(j, 2) * hz > ALIGN_COS) alignedN++;
                                        }
                                        if (d < KIN_NEAR)
                                        {
                                            kin_n += 1;
                                            ka_c += OHdir(j, 0) * hx + OHdir(j, 1) * hy + OHdir(j, 2) * hz;
                                            ka_s += OHdir(j, 0) * lx_ + OHdir(j, 1) * ly_ + OHdir(j, 2) * lz_;
                                        }
                                    }
                                }
                            }
                            jl = grid_next[j];
                        }
                    }
                }
                // grass: the pasture where it stands and ahead (here, 4 units ahead and to either side, 8 straight on), seen
                // as food like a plant's fruit or leaves, and smelt (the scent pull)
                if (diet < 0.95 && !fly_now && !wetA)
                {
                    double ge = (1.0 - diet) * GRASS_VAL * GutEff(gi, FIBRE_GRASS) * GrazeEff(st4, false) * GRASS_SENSE;
                    for (int q = 0; q < 5 && ge > 0.0; q++)
                    {
                        double gd = q == 0 ? 0.0 : q < 4 ? 4.0 : 8.0, ga = q == 1 ? 0.7 : q == 2 ? -0.7 : 0.0;
                        double ax = gd * math.cos(ga), ay = gd * math.sin(ga);
                        double qx = px_ + hx * ax + lx_ * ay, qy = py_ + hy * ax + ly_ * ay, qz = pz_ + hz * ax + lz_ * ay;
                        double v = Grass(CellOf(qx, qy, qz, NWW)) * ge;
                        if (v <= 0.5) continue;
                        if (gd > 0.5)
                        {
                            double wsm = v / (gd * (1.0 + gd / 10.0));
                            smx += ax * wsm; smy += ay * wsm;
                        }
                        double sc_ = v / (gd + 4.0);
                        if (sc_ > fscore && (gd < ant_r || gd < eye_r || gd == 0.0))
                        { fscore = sc_; fd = gd; fx = ax; fy = ay; fval = v; fb = -1; ftx = qx; fty = qy; ftz = qz; }
                        if (eyes) EyeFood(eyeF, ax, ay, gd, v, eye_r, ant_r, fov, sense);
                    }
                }
            }
            if (halfSense && doScan)
            {   // keep what it found for the tick it doesn't look
                scanI[sI] = fb; scanI[sI + 1] = aa; scanI[sI + 2] = cj; scanI[sI + 3] = nk; scanI[sI + 4] = kj;
                for (int q = 0; q < NBR_K; q++) scanI[sI + 5 + q] = nbJ[q];
                scanD[sD] = ftx; scanD[sD + 1] = fty; scanD[sD + 2] = ftz; scanD[sD + 3] = fval; scanD[sD + 4] = fd < 1e8 ? 1.0 : 0.0;
                scanD[sD + 5] = smx * hx + smy * lx_; scanD[sD + 6] = smx * hy + smy * ly_; scanD[sD + 7] = smx * hz + smy * lz_;
                scanD[sD + 8] = kin_n; scanD[sD + 9] = ka_c; scanD[sD + 10] = ka_s; scanD[sD + 11] = alignedN; scanD[sD + 12] = 1.0;
            }
            else if (halfSense)
            {   // the tick it doesn't look: the same things, where they are now
                fb = scanI[sI]; fval = scanD[sD + 3];
                if (scanD[sD + 4] != 0.0 && (fb < 0 || (bfallow[fb] == 0 && (berries[fb] > 0.0 || bleaf[fb * 3] > 0.0))))
                {
                    ftx = scanD[sD]; fty = scanD[sD + 1]; ftz = scanD[sD + 2];
                    Local(px_, py_, pz_, hx, hy, hz, ftx, fty, ftz, out fx, out fy, out fd);
                    fscore = fval / (fd + 4.0);
                }
                else fb = -1;
                aa = scanI[sI + 1];
                if (aa >= 0 && alive[aa]) Local(px_, py_, pz_, hx, hy, hz, OPos(aa, 0), OPos(aa, 1), OPos(aa, 2), out _, out _, out ad);
                else aa = -1;
                cj = scanI[sI + 2];
                if (cj >= 0 && alive[cj] && OCall(cj) > 0) Local(px_, py_, pz_, hx, hy, hz, OPos(cj, 0), OPos(cj, 1), OPos(cj, 2), out cdx, out cdy, out cdd);
                else cj = -1;
                nk = scanI[sI + 3];
                if (nk >= 0 && alive[nk]) Local(px_, py_, pz_, hx, hy, hz, OPos(nk, 0), OPos(nk, 1), OPos(nk, 2), out _, out _, out nkd);
                else nk = -1;
                kj = scanI[sI + 4];
                if (kj >= 0 && alive[kj]) Local(px_, py_, pz_, hx, hy, hz, OPos(kj, 0), OPos(kj, 1), OPos(kj, 2), out kdx, out kdy, out kd);
                for (int q = 0; q < NBR_K; q++) { int j = scanI[sI + 5 + q]; nbJ[q] = j >= 0 && alive[j] ? j : -1; }
                double swx = scanD[sD + 5], swy = scanD[sD + 6], swz = scanD[sD + 7];
                smx = swx * hx + swy * hy + swz * hz; smy = swx * lx_ + swy * ly_ + swz * lz_;
                kin_n = (long)scanD[sD + 8]; ka_c = scanD[sD + 9]; ka_s = scanD[sD + 10]; alignedN = (int)scanD[sD + 11];
            }
            // --- think
            for (int q = 0; q < NI; q++) inp[q] = 0.0;
            inp[0] = 1.0;
            inp[1] = energy[i] / stats[si + 3];
            if (fd < 1e8)
            {
                inp[2] = (fx * ch + fy * sh) / sense; inp[3] = (fx * -sh + fy * ch) / sense;
                inp[4] = math.min(1.0, fval / BERRY_MAX);
            }
            if (aa >= 0)
            {
                Local(px_, py_, pz_, hx, hy, hz, OPos(aa, 0), OPos(aa, 1), OPos(aa, 2), out double dx, out double dy, out _);
                inp[5] = (dx * ch + dy * sh) / sense; inp[6] = (dx * -sh + dy * ch) / sense;
                inp[7] = stats[aa * NS + 0] * stats[aa * NS + 28] / stats[si + 0] - 1.0;
                int ga = aa * NG;
                inp[8] = seeDiet ? genes[ga + 7] : 0.0;
                double cd = math.abs(genes[ga + 12] - g12) + math.abs(genes[ga + 13] - g13) + math.abs(genes[ga + 14] - g14);
                inp[9] = 1.0 - cd;
                inp[12] = math.min(1.0, 2.0 * math.max(0.0, genes[ga + 33] - SimTables.POISON_FROM) + 0.5 * genes[ga + 16]);   // poisonous (skin toxin) or spiny
            }
            inp[10] = light;
            double wdist = wsd[wc];
            bool in_water = wdist > 0.0;
            double shallowMul = 1.0 + (SHALLOW_MUL - 1.0) * math.saturate((SHALLOW_END - wdist) / (SHALLOW_END - SHALLOW_FULL));
            inp[11] = in_water ? 1.0 : 0.0;
            inp[13] = 1.0 - hyd[i];
            float fd_ = fresh[wc];
            if (fd_ <= 0.0 && -fd_ < WATER_SMELL)
            {
                Local(px_, py_, pz_, hx, hy, hz, wnear[wc * 3], wnear[wc * 3 + 1], wnear[wc * 3 + 2], out double wdx, out double wdy, out _);
                inp[14] = (wdx * ch + wdy * sh) / WATER_SMELL; inp[15] = (wdx * -sh + wdy * ch) / WATER_SMELL;
            }
            double sn = math.max(sense, 1.0);
            if (kd < 1e8) { inp[16] = (kdx * ch + kdy * sh) / sn; inp[17] = (kdx * -sh + kdy * ch) / sn; }
            heard[i] = cj;
            if (kin_n > 0) { inp[18] = ka_c / kin_n; inp[19] = ka_s / kin_n; inp[20] = math.min(1.0, kin_n / 6.0); }
            soc[so + SOC_KIN] = kin_n;
            grp[i * 4 + 0] = alignedN;
            grp[i * 4 + 1] = kd < KIN_NEAR ? (float)math.atan2(kdy, kdx) : 9f;
            grp[i * 4 + 2] = kin_n > 0 ? (float)(ka_c / kin_n) : 0f;
            grp[i * 4 + 3] = kin_n;
            if (nbrSense)
            {
                double st1n = math.max(stats[si + 1], 0.05);
                for (int q = 0; q < NBR_K; q++)
                {
                    int j = nbJ[q]; if (j < 0) break;
                    Local(px_, py_, pz_, hx, hy, hz, OPos(j, 0), OPos(j, 1), OPos(j, 2), out double ndx_, out double ndy_, out _);
                    int b = NBR_IN + 5 * q;
                    inp[b] = math.clamp(ndx_ / NBR_R, -1.0, 1.0); inp[b + 1] = math.clamp(ndy_ / NBR_R, -1.0, 1.0);
                    inp[b + 2] = OHdir(j, 0) * hx + OHdir(j, 1) * hy + OHdir(j, 2) * hz;
                    inp[b + 3] = OHdir(j, 0) * lx_ + OHdir(j, 1) * ly_ + OHdir(j, 2) * lz_;
                    inp[b + 4] = math.clamp((OLastSpd(j) - myV) / st1n, -1.0, 1.0);
                }
            }
            if (cdd < 1e8) { inp[21] = (cdx * ch + cdy * sh) / hear_r; inp[22] = (cdx * -sh + cdy * ch) / hear_r; inp[23] = 1.0; }
            int ps = (int)soc[so + SOC_PSLOT]; bool has_par = false; double pdx = 0.0, pdy = 0.0, pd = 0.0;
            if (age[i] < YOUNG && ps >= 0 && alive[ps] && ids[ps] == parent[i])
            {
                has_par = true;
                Local(px_, py_, pz_, hx, hy, hz, OPos(ps, 0), OPos(ps, 1), OPos(ps, 2), out pdx, out pdy, out pd);
                inp[24] = math.max(-1.0, math.min(1.0, (pdx * ch + pdy * sh) / 20.0));
                inp[25] = math.max(-1.0, math.min(1.0, (pdx * -sh + pdy * ch) / 20.0));
            }
            double smm = math.sqrt(smx * smx + smy * smy);
            if (smm > 1e-9)
            {
                double sk = math.min(1.0, smm * 2.0) / smm;
                inp[26] = (smx * ch + smy * sh) * sk; inp[27] = (smx * -sh + smy * ch) * sk;
            }
            long myNest = nestOf[i];
            if (myNest >= 0 && neggs[(int)myNest] > 0 && nowner[(int)myNest] == ids[i])
            {
                int mn = (int)myNest;
                Local(px_, py_, pz_, hx, hy, hz, npos[mn * 3], npos[mn * 3 + 1], npos[mn * 3 + 2], out double ndx, out double ndy, out _);
                inp[31] = math.max(-1.0, math.min(1.0, (ndx * ch + ndy * sh) / 20.0));
                inp[32] = math.max(-1.0, math.min(1.0, (ndx * -sh + ndy * ch) / 20.0));
            }
            else if (siteFid)
            {
                Local(px_, py_, pz_, hx, hy, hz, site[i * 3], site[i * 3 + 1], site[i * 3 + 2], out double sdx, out double sdy, out _);
                inp[31] = SITE_W * math.max(-1.0, math.min(1.0, (sdx * ch + sdy * sh) / 20.0));
                inp[32] = SITE_W * math.max(-1.0, math.min(1.0, (sdx * -sh + sdy * ch) / 20.0));
            }
            double ins = genes[gi + 38] + 0.25 * genes[gi + 11] - BLEN_INS * genes[gi + G_BLEN];
            double pref = 0.75 - 0.28 * ins;
            inp[28] = math.max(-1.0, math.min(1.0, (temp_i - pref) * 3.0));
            double ex_ = -nz_ * nx_, ey_ = -nz_ * ny_, ez_ = 1.0 - nz_ * nz_;
            double el_ = math.sqrt(ex_ * ex_ + ey_ * ey_ + ez_ * ez_);
            if (el_ > 1e-6)
            {
                double sg = nz_ > 0 ? -1.0 : 1.0;
                inp[29] = sg * (ex_ * hx + ey_ * hy + ez_ * hz) / el_; inp[30] = sg * (ex_ * lx_ + ey_ * ly_ + ez_ * lz_) / el_;
            }
            if (eyes)
            {
                for (int r = 0; r < EYE_R; r++) { inp[EyeFoodSlot(r)] = eyeF[r]; inp[EyeAnimSlot(r)] = eyeA[r]; }
                inp[17] = aa >= 0 ? stats[aa * NS + 0] * stats[aa * NS + 28] / stats[si + 0] - 1.0 : 0.0;
            }
            if (fb >= 0)
            {   // colour vision: the fruit it is heading for
                double fh_ = 2.0 * math.PI * bpg[fb * NPG + PG_FH];
                inp[33] = math.cos(fh_); inp[34] = math.sin(fh_);
            }
            if (aa >= 0)
            {   // ... and the animal nearest it
                int ga_ = aa * NG;
                inp[35] = 2.0 * genes[ga_ + 12] - 1.0; inp[36] = 2.0 * genes[ga_ + 13] - 1.0; inp[37] = 2.0 * genes[ga_ + 14] - 1.0;
            }
            if (fireOn)
            {   // fire in front, and on which side
                FireSense(ci, wc, px_, py_, pz_, hx, hy, hz, lx_, ly_, lz_, out double fa_, out double fs_);
                inp[FIRE_IN] = fa_; inp[FIRE_IN + 1] = fs_;
            }
            if (learnOn && fb >= 0 && (tgtB[i] != fb || tgtU[i] != buid[fb]))
            {   // a new plant in its sights: remember what it sensed as it set off for it
                tgtB[i] = fb; tgtU[i] = buid[fb]; tgtUsed[i] = false;
                for (int q = 0; q < NI; q++) tgtIn[i * NI + q] = (float)inp[q];
            }
            if (learnOn) energy[i] -= learnUpkeep * LEARN_UPKEEP * (genes[gi + G_LEARN] + genes[gi + G_SOCIAL]);
            int wb = i * NW;
            for (int h = 0; h < NH; h++)
            {
                double s = 0.0;
                for (int q = 0; q < NI; q++) s += brain[wb + q * NH + h] * inp[q];
                hid[h] = math.tanh(s);
            }
            for (int o = 0; o < NO; o++)
            {
                double s = 0.0;
                for (int h = 0; h < NH; h++) s += brain[wb + NI * NH + h * NO + o] * hid[h];
                outv[o] = math.tanh(s);
            }
            int guest = GuestOf(i);
            bool ctrl = ctrlOn && i == ctrlSlot && ids[i] == ctrlId, host = ctrl;                 // (host: only its use is counted)
            if (ctrl) { outv[0] = ctrlTurn; outv[1] = ctrlSpeed; outv[2] = ctrlBite; outv[3] = ctrlFly; outv[4] = ctrlCall; }
            else if (guest >= 0) { ctrl = true; for (int o = 0; o < NO; o++) outv[o] = Guest(guest, GF_TURN + o); }
            if (host)
            {   // something only its feelers could find (in feeler range, beyond the eyes)
                if (fd < ant_r && fd >= eye_r) ctrlUse[CU_SENSE] += 1.0;
                if (aa >= 0 && ad < ant_r && ad >= eye_r) ctrlUse[CU_SENSE] += 1.0;
            }
            if (ethNow || keepIO)
            {
                for (int q = 0; q < NI; q++) ethIn[i * NI + q] = (float)inp[q];
                for (int o = 0; o < NO; o++) ethOut[i * NO + o] = (float)outv[o];
            }
            if (ethNow)
            {
                ethX[i * ETH_X + 0] = fb >= 0 && toxOn ? (float)bpg[fb * NPG + PG_TX] : -1f;
                ethX[i * ETH_X + 1] = fd < 1e8 ? (float)fd : -1f;
                ethX[i * ETH_X + 2] = ad < 1e8 ? (float)ad : -1f;
                ethX[i * ETH_X + 3] = has_par ? (float)pd : -1f;
                ethX[i * ETH_X + 4] = fb >= 0 ? (float)bkind[fb] : -1f;
            }
            // --- alarm call
            alarmA[i] = false;
            if (outv[4] > 0.5 && soc[so + SOC_CALLCD] == 0)
            {
                soc[so + SOC_CALL] = CALL_TICKS; soc[so + SOC_CALLCD] = CALL_CD; energy[i] -= CALL_COST;
                callT[i] = tick; callOk[i] = nk >= 0 && nkd < ALARM_NEAR && outv[1] > ALARM_FLEE;   // a real alarm: fleeing from a stranger close by
                if (nk >= 0) { callCol[i * 3] = (float)genes[nk * NG + 12]; callCol[i * 3 + 1] = (float)genes[nk * NG + 13]; callCol[i * 3 + 2] = (float)genes[nk * NG + 14]; }
                if (kin_n >= 3)
                {
                    if (par) alarmA[i] = true;
                    else if (tick - glob[0] >= 40 && nEv < nEvMax) { glob[0] = tick; Ev(EV_ALARM, i, kin_n); }
                }
            }
            // --- move
            double st0 = stats[si + 0], st1 = stats[si + 1];
            double turn = outv[0] * 0.25 / (1.0 + 1.0 * last_spd[i] / math.max(st1, 0.05)) * (1.0 - BLEN_TURN * genes[gi + G_BLEN]);
            double follow = 0.0;
            if (has_par && pd > 2.5 && !ctrl)            // a young animal the player steers isn't pulled after its parent
            {
                follow = 1.0 - (double)age[i] / YOUNG;
                double dang = math.atan2(pdy, pdx);
                turn += math.max(-0.3, math.min(0.3, dang)) * follow;
            }
            // answering the player's rally call: follow the caller for a while (a hungry animal gives up); animals bound to
            // the player's home drift back to it, so they breed and nest there
            double rallyD = 0.0, villSeat = 1.0; bool villWalk = false;
            if (rally[i] > 0 && !ctrl)
            {
                rally[i] -= 1;
                int ls = Leader(G_CALLER);
                if (ls < 0 || energy[i] < 0.4 * stats[si + 3]) rally[i] = 0;
                else
                {
                    Local(px_, py_, pz_, hx, hy, hz, OPos(ls, 0), OPos(ls, 1), OPos(ls, 2), out double rdx, out double rdy, out double rd);
                    if (rd > 4.0) { rallyD = rd; turn += math.max(-0.3, math.min(0.3, math.atan2(rdy, rdx))) * 0.8; }
                }
            }
            else if (homeOn && homeBound[i] && !ctrl)
            {   // the player's tribe: its orders (EvoTribes) or, free, a drift back home
                int ls = homeOrder == ORDER_FOLLOW ? Leader(G_LEAD) : -1;
                if (ls >= 0)
                {
                    Local(px_, py_, pz_, hx, hy, hz, OPos(ls, 0), OPos(ls, 1), OPos(ls, 2), out double odx_, out double ody_, out double od_);
                    if (od_ > 5.0) { rallyD = od_; turn += math.max(-0.3, math.min(0.3, math.atan2(ody_, odx_))) * 0.7; }
                }
                else
                {
                    bool gather = homeOrder == ORDER_GATHER;
                    double gx = homeGoalX, gy = homeGoalY, gz = homeGoalZ;
                    double leash = gather ? 4.0 : homeOrder == ORDER_GUARD ? 6.0 : 12.0, vseat = 1.0, vnear = 0.0;
                    bool vill = homeOrder == ORDER_FREE && VillageGoal(i, LocalHour(px_, py_, sx, sy), out gx, out gy, out gz, out leash, out vseat, out vnear);
                    if (!vill)
                    {
                        gx = homeGoalX; gy = homeGoalY; gz = homeGoalZ;
                        leash = gather ? 4.0 : homeOrder == ORDER_GUARD ? 6.0 : 12.0;
                        if (!gather) HomeOf(i, out gx, out gy, out gz);   // (its own nest: the home or an outpost)
                    }
                    Local(px_, py_, pz_, hx, hy, hz, gx, gy, gz, out double hdx_, out double hdy_, out double hd_);
                    if (hd_ > leash) { double w = homeOrder == ORDER_FREE && !vill ? 0.15 : vill ? 0.5 : 0.3; turn += math.max(-w, math.min(w, math.atan2(hdy_, hdx_))); if (homeOrder != ORDER_FREE) rallyD = hd_; villWalk = vill; }
                    else if (vill)
                    {   // there: sit / sleep / work, and keep out of the fire
                        villSeat = vseat;
                        if (hd_ < vnear) { turn += math.max(-0.4, math.min(0.4, math.atan2(-hdy_, -hdx_))); villSeat = 1.0; }
                    }
                }
            }
            else if (homeRange > 0.0 && !ctrl)
            {   // home range: past homeRange from its site it's turned back, harder the further out. The site moves with each
                // nest, so a lineage still spreads, but a nest at a time: isolation by distance, so local kinds can split
                Local(px_, py_, pz_, hx, hy, hz, site[i * 3], site[i * 3 + 1], site[i * 3 + 2], out double rdx_, out double rdy_, out double rd_);
                double hr = homeRange * (1.0 + 2.0 * math.saturate(diet));      // meat eaters follow prey: up to 3x the range
                if (rd_ > hr)
                {
                    double w = math.min(1.0, (rd_ - hr) / (0.5 * hr));
                    turn += math.max(-0.3, math.min(0.3, math.atan2(rdy_, rdx_))) * w;
                }
            }
            if (campMask != 0 && CampOn(CAMP_PEN) && !ctrl && !fly_now && diet < 0.5 && !homeBound[i] && (!tribeOf.IsCreated || tribeOf[i] == 0))
            {   // the pen: a plant eater that wandered in meets the fence and turns back in
                if (wallN >= 2) turn += PenWalls(px_, py_, pz_, hx, hy, hz);
                else
                {
                    Local(px_, py_, pz_, hx, hy, hz, campAt[CAMP_PEN * 3], campAt[CAMP_PEN * 3 + 1], campAt[CAMP_PEN * 3 + 2], out double pdx_, out double pdy_, out double pd_);
                    if (pd_ < PEN_R + 0.6 && pd_ > PEN_R - 1.2) turn += math.max(-0.6, math.min(0.6, math.atan2(pdy_, pdx_)));
                }
            }
            if (torchN > 0 && light < TORCH_DARK && diet > 0.5 && !ctrl && !homeBound[i] && (!tribeOf.IsCreated || tribeOf[i] == 0))
            {   // torches at night: a hunter turns away from the nearest one it comes near
                double bd_ = TORCH_R; int bt_ = -1;
                for (int q = 0; q < torchN; q++)
                {
                    double d_ = Dist3(campPts[TORCH_AT + q * 3], campPts[TORCH_AT + q * 3 + 1], campPts[TORCH_AT + q * 3 + 2], px_, py_, pz_);
                    if (d_ < bd_) { bd_ = d_; bt_ = q; }
                }
                if (bt_ >= 0)
                {
                    Local(px_, py_, pz_, hx, hy, hz, campPts[TORCH_AT + bt_ * 3], campPts[TORCH_AT + bt_ * 3 + 1], campPts[TORCH_AT + bt_ * 3 + 2], out double tdx2_, out double tdy2_, out _);
                    double away_ = math.atan2(-tdy2_, -tdx2_);
                    turn += math.max(-0.6, math.min(0.6, away_)) * (1.0 - bd_ / TORCH_R + 0.3);
                }
            }
            if (carry[i] > 0.0 && !ctrl)
            {   // carrying food home: a pull toward its site, as strong as its urge to hoard
                StoreTarget(i, out double tx_, out double ty_, out double tz_);
                Local(px_, py_, pz_, hx, hy, hz, tx_, ty_, tz_, out double cdx_, out double cdy_, out double cd_);
                if (cd_ > STORE_DROP) turn += math.max(-0.3, math.min(0.3, math.atan2(cdy_, cdx_))) * STORE_STEER * genes[gi + G_HOARD] * 4.0;
            }
            TurnDir(pos, hdir, i, turn);
            bool wants_fly = outv[3] > 0.0 && stats[si + 6] > 0.05;
            flying[i] = wants_fly;
            double spd, cost;
            if (wants_fly)
            {
                spd = stats[si + 6] * (0.5 + 0.5 * outv[1]);
                cost = 0.012 * st0 * (0.5 + 0.5 * outv[1]);
            }
            else if (in_water)
            {
                spd = stats[si + 10] * shallowMul * math.max(0.0, outv[1]);
                if (stats[si + 29] > 0.0) spd = math.max(spd, 0.6 * st1 * math.max(0.0, outv[1]));
                cost = 0.004 * st0 * spd * spd * stats[si + 20] + 0.03 * st0 * (1.0 - stats[si + 13]);
            }
            else
            {
                spd = st1 * math.max(0.0, outv[1]);
                cost = 0.004 * st0 * spd * spd * stats[si + 20];
                if (stats[si + 25] > 0.0 && hop[i] == 0 && jump_cd[i] == 0 && outv[1] > 0.7)
                {
                    hop[i] = HOP_TICKS; jump_cd[i] = JUMP_COOLDOWN;
                    energy[i] -= 0.08 * st0 * genes[gi + 31];
                }
                if (hop[i] > 0) { hop[i] -= 1; spd += stats[si + 25]; }
            }
            spd *= 1.0 - 0.5 * math.abs(outv[0]);
            if (villSeat < 1.0) spd = VillageSlow(spd, villSeat);
            else if (villWalk && !wants_fly && !in_water) spd = VillageWalk(spd, st1);   // heading home for the evening / the night                 // sitting at the hearth, asleep in a hut, at work
            spd *= 0.55 + 0.45 * Young(i);                                        // young are slow...
            if (preg[i] > 0) spd *= 1.0 - 0.15 * (1.0 - preg[i] / (double)math.max(1L, gestTicks));   // ...and so is a mother near her time
            double slopeC = 0.0;
            if (!wants_fly && !in_water)
            {
                double g0 = grad[wc * 3], g1 = grad[wc * 3 + 1], g2 = grad[wc * 3 + 2];
                double slope = g0 * hdir[i * 3] + g1 * hdir[i * 3 + 1] + g2 * hdir[i * 3 + 2];
                slopeC = slope;
                double steep = math.sqrt(g0 * g0 + g1 * g1 + g2 * g2);
                double grab = 1.0 - 0.4 * stats[si + 34];          // gripping feet climb better
                spd *= (1.0 / (1.0 + 3.0 * grab * math.max(0.0, slope))) * (1.0 + 0.4 * math.min(0.3, math.max(0.0, -slope)));
                if (steep > 0.9) spd *= 0.35 + 0.25 * stats[si + 34];
                energy[i] -= 0.02 * st0 * math.max(0.0, slope) * spd;
            }
            if (follow > 0.0 && !wants_fly)
                spd = math.max(spd, math.min(in_water ? stats[si + 10] * shallowMul : st1, 0.08 * pd) * follow);
            if (rallyD > 0.0 && !wants_fly)
                spd = math.max(spd, math.min(in_water ? stats[si + 10] * shallowMul : st1, 0.06 * rallyD));
            spd *= 1.0 - held[i]; held[i] = 0.0;
            StepAlong(pos, hdir, i, spd);
            last_spd[i] = spd;
            if (host && !wants_fly)
            {
                if (in_water) ctrlUse[CU_SWIM] += spd;
                else { ctrlUse[CU_LAND] += spd; ctrlUse[CU_CLIMB] += spd * math.max(0.0, slopeC); }
            }
            // nursing touches the parent's energy: inline in serial mode, deferred to PhaseB in parallel mode
            hasParA[i] = has_par; pdA[i] = pd;
            if (!par && has_par && pd < 4.0 && energy[ps] > 0.5 * stats[ps * NS + 3])
            { energy[ps] -= NURSE; energy[i] += 0.9 * NURSE; }
            if (spd < 0.05 && !wants_fly && !in_water) still[i] += 1; else still[i] = 0;
            burrowed[i] = still[i] >= BURROW_AFTER && genes[gi + 25] >= BURROW_DIG;
            double need = ctrl ? (genes[gi + 7] > 0.5 ? CTRL_NEED_MEAT : CTRL_NEED_PLANT) : 1.0;
            double running = (stats[si + 2] * (burrowed[i] ? 0.67 : 1.0) + cost + TURN_COST * math.abs(turn) * st0) * need;
            energy[i] -= running; drain[i * DR] += running;
            // a harsher world (ramp): a narrower comfort band, and what's outside it costs more
            double stress = math.max(0.0, math.abs(temp_i - pref) - COMFORT * (1.0 - 0.25 * ramp)) * (burrowed[i] ? 0.5 : 1.0);
            if (campMask != 0 && temp_i < pref && CampOn(CAMP_WINDBREAK) && CampDist(CAMP_WINDBREAK, px_, py_, pz_) < WIND_R) stress *= WIND_KEEP;
            if (hutN > 0 && temp_i < pref && homeBound[i] && InHut(px_, py_, pz_)) stress = VillageSlow(stress, HUT_KEEP);
            double therm = THERM * (1.0 + 0.5 * ramp) * stress * st0 * need;     // (full ramp: 0.4 / x2 killed off the hunters, big and few, by ~30k ticks on 3 seeds of 3)
            energy[i] -= therm; drain[i * DR + 2] += therm;
            if (fireOn)
            {   // burning where it stood (the player too: fire is no gameplay need)
                double burn = FireHurt(i, wc, wetA, fly_now);
                if (burn > 0.0) { energy[i] -= burn; drain[i * DR + 4] += burn; }
            }
            tstat[i] = temp_i;
            hyd[i] -= THIRST * need;
            // a body built for the water (fins or a filter mouth) living in it takes its water from the water and its food,
            // salt or fresh (it used to die of thirst at sea, with only fresh water to drink)
            bool marine = in_water && !wants_fly && (genes[gi + 17] >= 0.5 || genes[gi + 32] >= 0.5);
            if (marine) hyd[i] = math.min(1.0, hyd[i] + DRINK);
            else if (fd_ > -DRINK_RANGE && !wants_fly)
            {
                if (hyd[i] < 0.92) Act(i, ACT_DRINK, 12 + (long)((1.0 - hyd[i]) * 220));   // the thirstier, the longer it drinks
                hyd[i] = math.min(1.0, hyd[i] + DRINK);
            }
            if (hyd[i] < 0.0) { hyd[i] = 0.0; energy[i] -= DEHYD * st0; drain[i * DR + 1] += DEHYD * st0; }
            // filter feeding: from the plankton in its cell (see PLANK_*), taken away in PhaseB
            filtTake[i] = 0.0;
            if (stats[si + 26] > 0.0 && in_water && !wants_fly && wsd[wc] > 0.0)
            {
                double stock = Plankton(wc), full = math.min(1.0, stock / PLANK_SAT);
                double ram = RAM_REST + (1.0 - RAM_REST) * math.saturate(spd / math.max(1e-6, RAM_SPD * stats[si + 10] * shallowMul));
                double take = math.min(stats[si + 26] * seas * full * ram * plankG[0], stock);
                energy[i] += take; intake[i] += take;
                filtTake[i] = take; filtCell[i] = wc;
            }
            if (stats[si + 27] > 0.0 && still[i] >= BURROW_AFTER)
            {
                int cn_ = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NFC);
                int bb = -1; double bd = 5.0;
                for (int ox = -1; ox < 2; ox++)
                    for (int oy = -1; oy < 2; oy++)
                    {
                        int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        long b = c >= 0 ? bgrid_head[c] : -1;
                        while (b >= 0)
                        {
                            int bi = (int)b;
                            double d = Dist3(bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                            if (d < bd) { bd = d; bb = bi; }
                            b = bgrid_next[bi];
                        }
                    }
                if (bb >= 0) energy[i] += stats[si + 27] * bfert[bb] * seas;
            }
            if (genes[gi + 8] > 0.0 && !wants_fly)
            {
                double sunf = spd < 0.05 ? 1.0 : 0.3;
                energy[i] += 0.06 * genes[gi + 8] * light * sunf;
            }
            if (stats[si + 18] > 0.0 && !wants_fly && !in_water && spd < 0.05) energy[i] += stats[si + 18] * seas;
            seedA[i] = false;
            if (gut[i * 3] >= 0)
            {
                gut[i * 3 + 2] -= 1;
                if (gut[i * 3 + 2] <= 0)
                {
                    if (par) seedA[i] = true;
                    else DropSeed(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], i);
                }
            }
            aaA[i] = aa; adA[i] = ad; attA[i] = outv[2];
            if (par) EatPrep(i, diet);
        }

        /// <summary>Parallel mode: PhaseB's eat search, the part that can't change before PhaseB gets to i (where it is,
        /// where the plants are): its cell and the plants within its reach, in the order PhaseB walks them. PhaseB still
        /// tests each one in full (and searches as before if its own cell disagrees), so the result is the same.</summary>
        void EatPrep(int i, double diet)
        {
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            int cn = CellOf(px, py, pz, NFC);
            eatCell[i] = cn;
            if (parB) { tInt[I_TILE + i] = TileRank(px, py, pz); tDbl[D_E0 + i] = energy[i]; }
            int n = 0, o = i * EATK;
            if (!burrowed[i] && diet < 0.95)
            {
                double reach = stats[i * NS + 4] + 1.0;
                double r = reach * (1.0 + 1e-9) + 1e-9;
                for (int ox = -1; ox < 2 && n >= 0; ox++)
                    for (int oy = -1; oy < 2 && n >= 0; oy++)
                    {
                        int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        if (c < 0) continue;
                        int cidx = (ox + 1) * 3 + oy + 1;
                        for (long b = bgrid_head[c]; b >= 0; b = bgrid_next[(int)b])
                        {
                            int bi = (int)b;
                            if (Dist3(bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], px, py, pz) >= r) continue;
                            if (n == EATK) { n = -1; break; }
                            eatB[o + n++] = cidx << 16 | bi;
                        }
                    }
            }
            eatBn[i] = n;
        }

        // ---------------------------------------------------------------- one animal: everything that touches shared state
        // the plankton in a water cell now: the stock when last touched, grown back toward PLANK_FULL since
        double Plankton(int wc)
        {
            long t0 = plankT[wc];
            if (t0 < 0) return PLANK_FULL;                            // never touched: full
            return PLANK_FULL - (PLANK_FULL - plankS[wc]) * math.exp(-PLANK_REGROW * (tick - t0));
        }

        public void PhaseB(int i)
        {
            int village = VillageOf(i);
            if (village >= 0) { VillagerB(i, village); return; }
            int gi = i * NG, si = i * NS, so = i * NSOC;
            if (parB) prs = PrSeed(prSeed, tick, ids[i]);
            if (filtTake[i] > 0.0)
            {
                int pc = filtCell[i];
                plankS[pc] = math.max(0.0, Plankton(pc) - filtTake[i]); plankT[pc] = tick;
                plankG[1] += filtTake[i] / math.max(1e-6, plankG[0]);
                filtTake[i] = 0.0;
            }
            double diet = genes[gi + 7];
            if (par)
            {
                if (alarmA[i] && tick - glob[0] >= 40 && nEv < nEvMax) { glob[0] = tick; Ev(EV_ALARM, i, soc[so + SOC_KIN]); }
                int ps = (int)soc[so + SOC_PSLOT];
                if (hasParA[i] && pdA[i] < 4.0 && energy[ps] > 0.5 * stats[ps * NS + 3])
                { energy[ps] -= NURSE; energy[i] += 0.9 * NURSE; }
                if (seedA[i]) DropSeed(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], i);
            }
            // --- an alarm heard: learn to fear what the caller was looking at (once per call; never a look-alike's colour)
            int hc = heard[i];
            if ((probeSkip & 1) == 0 && learnOn && learnFear && hc >= 0 && hc != i && (parB ? alive0[hc] : alive[hc]) && callOk[hc] && (lessonFrom[i] != ids[hc] || lessonT[i] != callT[hc]))
            {
                lessonFrom[i] = ids[hc]; lessonT[i] = callT[hc];
                double cr = callCol[hc * 3], cg = callCol[hc * 3 + 1], cb = callCol[hc * 3 + 2];
                if (math.abs(cr - genes[gi + 12]) + math.abs(cg - genes[gi + 13]) + math.abs(cb - genes[gi + 14]) >= KIN_CD)
                { ColourLesson(i, cr, cg, cb, ALARM_W, CUE_ANIMAL | CUE_CALL); xstat[9] += 1; }
            }
            bool wants_fly = flying[i];
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            // --- eat
            int guest = GuestOf(i);
            bool host = ctrlOn && i == ctrlSlot && ids[i] == ctrlId, meEat = host || guest >= 0;     // (host: only its use is counted, only it holds things)
            if (!burrowed[i] && (probeSkip & 2) == 0)
            {
                double reach = stats[si + 4] + 1.0;
                double bite = 0.4 * genes[gi + 6] * math.sqrt(genes[gi + 0]) / (1.0 + 0.3 * genes[gi + 32]);
                double appetite = math.saturate((0.95 - diet) / 0.45);     // a meat eater barely picks at plants it gets little from
                // grazing: the grass where it stands, while it has room for it (its own water cell: in its tile, so PhaseB may
                // write it). The player grazes as everyone does: there is no picking to do.
                if (diet < 0.95 && !wants_fly && energy[i] < stats[si + 3])
                {
                    int gc = CellOf(px, py, pz, NWW);
                    double ge = GrazeEff(stats[si + 4], false);
                    if (ge > 0.0 && wsd[gc] <= 0.0)
                    {
                        double have = Grass(gc);
                        double take = math.min(have, GRASS_BITE * bite * ge * appetite);
                        if (take > 1e-4)
                        {
                            grass[gc * 3] = have - take; grass[gc * 3 + 1] = tick;
                            double gain_ = take * 4.0 * GRASS_VAL * (1.0 - diet) * GutEff(gi, FIBRE_GRASS);
                            energy[i] += gain_; intake[i] += gain_;
                            xstat[14] += gain_; xstat[15] += gain_;
                            hyd[i] = math.min(1.0, hyd[i] + 0.005 * take);
                            Act(i, ACT_GRAZE, 14);
                        }
                    }
                }
                int cn_ = CellOf(px, py, pz, NFC);
                bool useList = par && eatBn[i] >= 0 && eatCell[i] == cn_;
                int li = i * EATK, le = li + (useList ? eatBn[i] : 0);
                for (int ox = -1; ox < 2; ox++)
                    for (int oy = -1; oy < 2; oy++)
                    {
                        int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        if (c < 0) continue;
                        int cidx = (ox + 1) * 3 + oy + 1;
                        if (diet < 0.95)
                        {
                            long b = useList ? -1 : bgrid_head[c];
                            while (true)
                            {
                                int bi;
                                if (useList) { if (li >= le || (eatB[li] >> 16) != cidx) break; bi = eatB[li] & 0xFFFF; li++; }
                                else { if (b < 0) break; bi = (int)b; b = bgrid_next[bi]; }
                                double th_ = bpg[bi * NPG + PG_TH];
                                double eff = FoodEff(bkind[bi], stats[si + 4], gi, wants_fly, bfh[bi], th_, bhard[bi]);
                                double effL = BrowseEff(stats[si + 4], gi, wants_fly, bleaf[bi * 3 + 2], th_);
                                bool allowed = !meEat || (host ? ctrlEatOn && bi == ctrlEatPlant && buid[bi] == ctrlEatUid
                                                       : Guest(guest, GF_EAT) > 0.0 && bi == (int)Guest(guest, GF_PLANT) && buid[bi] == (long)Guest(guest, GF_PLANTUID));
                                if (bfallow[bi] == 0 && (eff > 0.0 || effL > 0.0) && allowed)
                                {
                                    if (Dist3(bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], px, py, pz) < reach)
                                    {
                                        // browsing wears a plant down; with niches its thorns spare it from all but a guarded browser
                                        bvig[bi] -= BUSH_TRAMPLE * (0.5 + 0.5 * genes[gi + 0])
                                                    * (niches ? 1.0 - 0.8 * bpg[bi * NPG + PG_TH] * (1.0 - ThornGuard(gi)) : 1.0);
                                        if (bvig[bi] <= 0.0) { bvig[bi] = 0.0; berries[bi] = 0.0; bfallow[bi] = BUSH_FALLOW; }
                                        // one mouthful: its fruit or its leaves, whichever is worth more to this gut
                                        double fruitW = berries[bi] > 0.0 ? eff * bval[bi] * GutEff(gi, FIBRE_FRUIT) : 0.0;
                                        double leafW = bleaf[bi * 3] > 0.0 ? effL * LEAF_VAL * GutEff(gi, FIBRE_LEAF) : 0.0;
                                        bool browse = leafW > fruitW;
                                        double take, gain_;
                                        if (browse)
                                        {
                                            take = math.min(bleaf[bi * 3], bite * appetite);
                                            bleaf[bi * 3] -= take;
                                            gain_ = take * 4.0 * (1.0 - diet) * leafW;
                                            if (gain_ > 0.0) { xstat[12] += gain_ * th_; xstat[14] += gain_; xstat[16] += gain_; }
                                        }
                                        else
                                        {
                                            take = math.min(berries[bi], bite * appetite);
                                            berries[bi] -= take;
                                            gain_ = take * 4.0 * (1.0 - diet) * fruitW;
                                            if (gain_ > 0.0) { xstat[12] += gain_ * th_; xstat[13] += gain_ * bhard[bi]; xstat[14] += gain_; xstat[17] += gain_; }
                                        }
                                        if (take > 0.0) Act(i, ACT_PLANT, 14);
                                        // hoarding: a fed animal carries part of the fruit home (the player: all of it, on purpose); leaves aren't carried
                                        double share_ = browse ? 0.0 : meEat ? ((host ? ctrlStore : Guest(guest, GF_STORE) > 0.0) ? 1.0 : 0.0)
                                                      : energy[i] >= STORE_FED * stats[si + 3]
                                                        ? genes[gi + G_HOARD]
                                                        : 0.0;
                                        double load_ = math.min(math.max(0.0, CARRY_MAX - carry[i]), gain_ * share_);
                                        if (load_ > 0.0) { carry[i] += load_; gain_ -= load_; xstat[10] += load_; }
                                        energy[i] += gain_; intake[i] += gain_;
                                        food_kind[(int)bkind[bi]] += gain_;
                                        if (host && gain_ > 0.0 && !browse)
                                        {   // what its reaching limbs and handling were worth in this mouthful
                                            double front = stats[si + 4] - 0.6 * genes[gi + 0] - 0.5 * genes[gi + 6];
                                            if (front > 0.0 && eff > 0.0)
                                            {
                                                double eff0 = FoodEff(bkind[bi], stats[si + 4] - front, gi, wants_fly, bfh[bi], bpg[bi * NPG + PG_TH], bhard[bi]);
                                                ctrlUse[CU_REACH] += gain_ * math.max(0.0, 1.0 - eff0 / eff);
                                            }
                                            if (bkind[bi] == K_NUT) ctrlUse[CU_NUT] += gain_;
                                        }
                                        double tox_ = 0.0;
                                        if (toxOn && bpg[bi * NPG + PG_TX] > 0.0 && gain_ > 0.0)
                                        {
                                            tox_ = toxHarm * TOX_PLANT * bpg[bi * NPG + PG_TX] * gain_ * (1.0 - Tolerance(gi));
                                            energy[i] -= tox_; intake[i] -= tox_; toxTaken[i] += tox_; drain[i * DR + 3] += tox_;
                                            xstat[4] += gain_; xstat[5] += tox_;          // toxic food eaten, poison taken
                                        }
                                        if (learnOn && learnMeals && gain_ > 0.0 && tgtB[i] == bi && tgtU[i] == buid[bi] && !tgtUsed[i])
                                        {   // the first bite of the plant it set off for: was it worth it?
                                            tgtUsed[i] = true;
                                            double r;
                                            if (!learnBase) r = math.clamp((gain_ - tox_) / gain_, -1.0, 1.0);
                                            else
                                            {
                                                double net_ = gain_ - tox_, avg_ = mealAvg[i];
                                                r = avg_ > 1e-6 ? math.clamp((net_ - avg_) / avg_, -1.0, 1.0) : 0.0;
                                                mealAvg[i] = avg_ > 1e-6 ? 0.9 * avg_ + 0.1 * net_ : math.max(net_, 1e-5);
                                            }
                                            double side_ = tgtIn[i * NI + 3];
                                            if (eyes) { side_ = 0.0; for (int er = 0; er < EYE_R; er++) side_ += (er - EYE_R / 2) * tgtIn[i * NI + EyeFoodSlot(er)]; }
                                            double sx_ = side_ > 0 ? 1.0 : side_ < 0 ? -1.0 : 0.0;
                                            Teach(i, tgtIn, i * NI, r * LEARN_TURN * sx_, r * LEARN_STEP, 0.0, false, LEARN_LR * genes[gi + G_LEARN], CUE_FOOD);
                                            xstat[6] += 1; if (r < 0) xstat[7] += 1;
                                        }
                                        if (!browse && gut[i * 3] < 0 && Rnd() < SWALLOW * take * bpg[bi * NPG + PG_SU])
                                        {
                                            gut[i * 3] = bi; gut[i * 3 + 1] = buid[bi];
                                            gut[i * 3 + 2] = GUT_MIN + (long)(Rnd() * GUT_VAR);
                                        }
                                        hyd[i] = math.min(1.0, hyd[i] + (0.01 + 0.1 * bpg[bi * NPG + PG_SC]) * take);
                                    }
                                }
                            }
                        }
                        if (diet > 0.05 && !wants_fly)
                        {
                            long q = cgrid_head[c];
                            while (q >= 0)
                            {
                                int qi = (int)q;
                                if (cmeat[qi] > 0.0)
                                {
                                    if (Dist3(cpos[qi * 3], cpos[qi * 3 + 1], cpos[qi * 3 + 2], px, py, pz) < reach)
                                    {
                                        // appetite follows diet: a plant eater with a trace of meat in its diet only nibbles a
                                        // carcass (it used to strip a hunter's kill as fast as the hunter, for 5% of the value)
                                        double take = math.min(cmeat[qi], bite * 1.5 * math.saturate((diet - 0.05) / 0.45));
                                        cmeat[qi] -= take;
                                        if (take > 0.0) Act(i, ACT_MEAT, 14);
                                        double mg = take * 4.0 * diet * (1.0 + meatValue * Carnivore(gi)) * (1.0 + CARRION_GAIN * genes[gi + G_CARRION]);
                                        if (scavenge)
                                        {
                                            double rot = math.saturate((tick - cborn[qi] - ROT_START) / ROT_SPAN);
                                            if (rot > 0.0)
                                            {
                                                double tol = math.max(Tolerance(gi), genes[gi + G_CARRION]);
                                                mg *= 1.0 - ROT_LOSS * rot * (1.0 - tol);
                                                poison[i] += take * ROT_TOX * rot * (1.0 - tol);
                                                if (rot > 0.5) { xstat[2] += take; if (tol > 0.5) xstat[3] += take; }
                                            }
                                        }
                                        energy[i] += mg; intake[i] += mg;
                                        meat_eaten[0] += take;
                                        if (host) ctrlUse[CU_MEAT] += mg;
                                    }
                                }
                                q = cgrid_next[qi];
                            }
                        }
                        if (diet > 0.3 || genes[gi + 32] > 0.3)
                        {
                            long nq = ngrid_head[c];
                            while (nq >= 0) { int nn = (int)nq; nq = ngrid_next[nn]; Raid(i, nn, reach, wants_fly, diet); }
                        }
                    }
            }
            if (!burrowed[i] && (probeSkip & 4) == 0) Stores(i, px, py, pz, diet, meEat);
            // --- the player smashes nests: biting beside someone else's clutch breaks an egg every SMASH_EVERY ticks
            if (meEat && attA[i] > 0.3 && tick % SMASH_EVERY == 0) Smash(i, wants_fly, diet);
            // --- attack
            int aa = aaA[i];
            double ad = adA[i];
            // parallel mode: the serial loop measured prey earlier in the order (aa < i) after they had moved, so a
            // fleeing animal could get out of reach; give them the same chance (measured from where i looked from)
            if (par && aa >= 0 && aa < i)
                ad = Dist3(pos0[i * 3], pos0[i * 3 + 1], pos0[i * 3 + 2], pos[aa * 3], pos[aa * 3 + 1], pos[aa * 3 + 2]);
            // no biting close family: your own parent, your children, or your brothers and sisters
            bool family = aa >= 0 && (parent[aa] == ids[i] || parent[i] == ids[aa] || (parent[i] >= 0 && parent[i] == parent[aa]));
            // ...nor anything that looks like kin (the colour likeness herds and packs go by). Otherwise a pack of hunters
            // could live on each other's young (cousins aren't family): a newborn carries its whole birth energy plus half
            // its parent's surplus, so eating one returns about twice what it cost, and the pack sat in one spot breeding
            // and eating its own young ("burial grounds"). Only its own kind is spared (SameKind: looks and eats alike);
            // prey that merely looks like its hunters is not (it used to be: mimicry as a hard immunity, -simMimicImmune 1).
            if (aa >= 0 && !family)
            {
                int gk = aa * NG;
                family = SameKind(i, aa, math.abs(genes[gk + 12] - genes[gi + 12]) + math.abs(genes[gk + 13] - genes[gi + 13]) + math.abs(genes[gk + 14] - genes[gi + 14]));
            }
            // satiation: a full animal (SATED of what it can store, a meat eater's bigger store included) doesn't attack. Brains
            // alone bit more when full (59-72% of chances against 42-51% hungry): surplus killing, prey crashed, then the hunters.
            // satiation (SimConfig, on) ties hunting to hunger, so hunters press harder when prey is scarce and ease off when not.
            bool war = aa >= 0 && tribeOf.IsCreated && Hostile(i, aa);
            if (war) family = parent[aa] == ids[i] || parent[i] == ids[aa];         // however alike they look (its own parent and young are spared)
            bool sated = !war && satiation && energy[i] >= SATED * stats[si + 3] * (1.0 + meatStore * Carnivore(gi));
            double wReach = host ? ctrlWeaponReach : 0.0;
            if ((probeSkip & 8) == 0 && attA[i] > 0.3 && !sated && aa >= 0 && !family && ad < stats[si + 4] + stats[si + 21] + 0.5 * genes[aa * NG + 0] + wReach && alive[aa])
            {
                int ga = aa * NG, sa = aa * NS, soa = aa * NSOC;
                if (flying[aa] == flying[i] && genes[ga + 34] > 0.05 && ink_cd[aa] == 0)
                {
                    ink_cd[aa] = INK_COOLDOWN; ink_flash[aa] = 10;
                    blind[i] = (long)(20 + 30 * genes[ga + 34]);
                    energy[aa] -= 1.5 * genes[ga + 34];
                    if (tick - glob[3] >= 30 && nEv < nEvMax) { glob[3] = tick; Ev(EV_INK, aa, i); }
                }
                else if (flying[aa] == flying[i] && Rnd() < (alignConfuse ? math.min(CONFUSE_ALIGN_MAX, CONFUSE_ALIGN * grp[aa * 4])
                                                                                       : math.min(0.25, CONFUSE_PER * soc[soa + SOC_KIN])))
                {
                    energy[i] -= 0.03;
                    if (tick - glob[1] >= 40 && soc[so + SOC_STORYCD] == 0 && soc[soa + SOC_KIN] >= 4 && nEv < nEvMax)
                    { glob[1] = tick; soc[so + SOC_STORYCD] = 300; Ev(EV_CONFUSE, aa, i); }
                }
                else if (flying[aa] == flying[i])
                {
                    Act(i, ACT_BITE, 14);
                    energy[i] -= 0.03;
                    poison[i] += skinBite * SKIN_BITE * math.max(0.0, genes[ga + 33] - SimTables.POISON_FROM);   // the skin's stored toxin only (tolerance alone poisons no one)
                    double dmg = stats[si + 14] * Young(i) * (host ? 1.0 + ctrlWeapon : 1.0) * (campMask != 0 && CampOn(CAMP_WORKSHOP) && (meEat || homeBound[i]) ? TOOL_HIT : 1.0) - 0.5 * (stats[sa + 5] - 0.6 * genes[ga + 15] * (stats[si + 15] + stats[si + 30]));
                    if (war && !meEat) dmg = math.max(WAR_MIN, dmg * WAR_BITE);
                    else if (!meEat && VillageOf(aa) >= 0) dmg *= WildBite(aa);
                    energy[i] -= stats[sa + 12] * math.max(0.0, 1.0 - 0.3 * genes[gi + 15]);
                    dmg *= 1.0 + PACK_BONUS * math.min(3L, soc[soa + SOC_BITTEN]);
                    soc[soa + SOC_BITTEN] += 1;
                    if (host && soc[soa + SOC_BITTEN] >= 2) ctrlUse[CU_PACK] += 1.0;
                    if (dmg > 0)
                    {
                        double hit = math.min(energy[aa], dmg * 6.0 * stats[sa + 22]);
                        energy[aa] -= hit;
                        held[aa] = math.max(held[aa], stats[si + 31]);        // a gripping biter hangs on: it slows next tick
                        if (meEat) { int av = VillageOf(aa); if (av >= 0 && av < NTRIBE) tribeHome[VT_AT + av * VW + V_ANGRY] = tick + V_ANGER; }      // its people turn on you
                        if (host) { ctrlUse[CU_HIT] += hit; ctrlUse[CU_HOLD] += hit * stats[si + 31]; }
                        if (learnOn && learnFear && energy[aa] > 0)
                        {   // it survived the bite: learn the biter's colour (pain)
                            ColourLesson(aa, genes[gi + 12], genes[gi + 13], genes[gi + 14], math.min(1.0, hit / PAIN_FULL), CUE_ANIMAL);
                            painT[aa] = tick;
                            xstat[8] += 1;
                        }
                        poison[aa] += stats[si + 19] * math.max(0.0, 1.0 - 0.3 * genes[ga + 15]);
                        double eff = diet + (1.0 - diet) * math.min(1.0, genes[ga + 8] / 2.0) * 0.5;
                        double bg = hit * eff * (1.0 + meatValue * Carnivore(gi)) * (1.0 - CARRION_HUNT * genes[gi + G_CARRION]);
                        energy[i] += bg; intake[i] += bg;
                        if (learnOn && learnFear && bg > 0.0)
                        {   // a hunt that paid: learn the prey's look (a search image): that colour now sets off the chase
                            ColourLesson(i, genes[ga + 12], genes[ga + 13], genes[ga + 14], math.min(1.0, bg / PAIN_FULL), CUE_ANIMAL, 0.0);
                            xstat[8] += 1;
                        }
                        if (energy[aa] <= 0)
                        {
                            alive[aa] = false; kills[i] += 1; dead_tick[aa] = tick;
                            if (war) tribeStolen[WAR_DEAD_AT + SideOf(aa) - 1] += 1.0;
                            if (gut[aa * 3] >= 0) DropSeed(pos[aa * 3], pos[aa * 3 + 1], pos[aa * 3 + 2], aa);
                            DropCarcass(pos[aa * 3], pos[aa * 3 + 1], pos[aa * 3 + 2], CARCASS_MEAT * stats[sa + 0] * Grown(aa));
                            Ev(EV_KILLED, aa, i);
                            if (nEv < nEvMax)
                            {
                                if (soc[soa + SOC_BITTEN] >= 2) Ev(EV_PACK, aa, i);
                                else if (soc[so + SOC_UNBUR] < 40) Ev(EV_AMBUSH, aa, i);
                            }
                        }
                    }
                }
            }
            energy[i] = math.min(energy[i], stats[si + 3] * (1.0 + meatStore * Carnivore(gi)));
            age[i] += 1;
            if (kinStress > 0.0 && (tick + ids[i]) % KIN_EVERY == 0 && age[i] > 100 && KinCapped(i))
            {   // too many of its kind here: each costs it (looked at every KIN_EVERY ticks, charged for all of them)
                double over = math.min(KIN_OVER_MAX, KinNear(i) / kinCap - 1.0);
                if (over > 0.0) { double c_ = kinStress * over * stats[si + 2] * KIN_EVERY; energy[i] -= c_; drain[i * DR] += c_; }
            }
            // --- die
            if (energy[i] <= 0 || age[i] > MAX_AGE)
            {
                alive[i] = false; dead_tick[i] = tick;
                if (gut[i * 3] >= 0) DropSeed(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], i);
                DropCarcass(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], CARCASS_MEAT * stats[si + 0] * Grown(i) + 0.3 * math.max(0.0, energy[i]));
                Ev(energy[i] <= 0 ? DeathCause(i) : EV_OLD, i, -1);
                return;
            }
            // --- reproduce: a pregnancy runs its course (or is reabsorbed), or a new one starts, or a clutch is laid
            if ((probeSkip & 16) != 0) return;
            if (preg[i] > 0)
            {
                if (energy[i] < REABSORB * stats[si + 3]) { energy[i] += REABSORB_BACK * pregE[i]; preg[i] = 0; pregE[i] = 0.0; pregMate[i] = false; }
                else if (--preg[i] == 0) { if (parB) Op(OP_DELIVER, i); else Deliver(i); }
                return;
            }
            if (nestOf[i] >= 0) return;                  // one clutch at a time: a nesting parent waits for it to hatch or fail
            bool me = meEat;
            if (host ? ctrlBreedManual && !ctrlBreedNow : me && Guest(guest, GF_MANUAL) > 0.0 && Guest(guest, GF_BREED) <= 0.0) return;      // the player breeds by hand
            double child_cost = 12.0 * stats[si + 0];
            double gate = math.max(0.7 * stats[si + 3], 2.5 * child_cost);
            if (meatBreed > 0.0)
            {
                double mt = meatBreed * math.saturate((genes[gi + 7] - 0.5) / 0.4);
                if (mt > 0.0) gate = math.lerp(gate, math.min(gate, child_cost + 0.3 * stats[si + 3]), mt);
            }
            if (energy[i] > gate && age[i] > 100)
            {
                if (kinStress <= 0.0 && KinCapped(i) && KinNear(i) > kinCap) return;     // its patch is full of its kind
                int mate = -1;                                       // the player chose a partner (it agreed: EvoPossession)
                if (host && ctrlBreedNow && ctrlMateOn)
                {
                    int ms = ctrlMateSlot;
                    if (ms >= 0 && ms < MAXN && ms != i && alive[ms] && ids[ms] == ctrlMateId) mate = ms;
                }
                else if (guest >= 0 && Guest(guest, GF_BREED) > 0.0)
                {
                    int ms = (int)Guest(guest, GF_MATE);
                    if (ms >= 0 && ms < MAXN && ms != i && alive[ms] && ids[ms] == (long)Guest(guest, GF_MATEID)) mate = ms;
                }
                if (mating && !me && mate < 0)
                {
                    mate = mateEvery <= 1 || mateWait[i] % mateEvery == 0 || mateWait[i] >= MATE_WAIT ? FindMate(i) : -1;
                    if (mate < 0 && mateWait[i] < MATE_WAIT) { mateWait[i] += 1; return; }   // look a while longer, then alone
                }
                if (birthChoice)
                {
                    // one strategy per animal: the nest gene picks, blurred near the middle so averages still mean something.
                    // An egg-layer with nowhere to lay waits (it walks on and tries again), it never falls back to live birth.
                    double pe = math.saturate((genes[gi + G_NEST] - 0.4) / 0.2);
                    // bound to the player's home: lay there (wait until back within reach of it), so nests gather into a colony
                    if (pe > 0.0 && homeOn && homeBound[i] && !me && HomeDist(i, px, py, pz) > HOME_NEST) return;
                    if (pe > 0.0 && Rnd() < pe) { if (parB) Op(OP_LAY, i, mate); else TryLay(i, mate); return; }
                }
                else if (Rnd() < genes[gi + G_NEST] * nestScale && TryLay(i, mate)) return;
                double g36 = genes[gi + G_BROOD];
                int nk = 1 + (int)math.min(2.0, g36 * 0.8 + Rnd() * math.min(1.0, g36));
                while (nk > 1 && energy[i] < 2.5 * child_cost * (1.0 + 0.1 * (nk - 1))) nk -= 1;
                double each = child_cost * (1.0 + 0.1 * (nk - 1)) / nk;
                double share = (energy[i] - each * nk) * 0.5 / nk;
                pregE[i] = (each + share) * nk; pregK[i] = share; pregN[i] = nk; preg[i] = gestTicks;
                energy[i] -= pregE[i];
                pregMate[i] = mate >= 0;
                pregMateId[i] = mate >= 0 ? ids[mate] : -1;
                mateWait[i] = 0; xstat[mate >= 0 ? 0 : 1] += 1;
                if (mate >= 0)
                {
                    if (nEv < nEvMax) Ev(EV_MATE, i, mate);
                    for (int q = 0; q < NG; q++) mateGenes[i * NG + q] = genes[mate * NG + q];
                    for (int q = 0; q < NW; q++) mateBrain[i * NW + q] = gbrain[mate * NW + q];
                    if (parB) Op(OP_MATEPAY, mate, 0, 0.1 * child_cost);
                    else energy[mate] -= 0.1 * child_cost;           // the partner pays a little too
                }
                if (gestTicks <= 0) { preg[i] = 0; if (parB) Op(OP_DELIVER, i); else Deliver(i); }
            }
        }

        /// <summary>A pregnancy comes to term: the young are born beside their mother and follow her.</summary>
        void Deliver(int i)
        {
            int nk = (int)pregN[i];
            for (int kid = 0; kid < nk; kid++)
            {
                int slot = NewAnimal(false, i, pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], 2.0, ids[i], i, pregK[i], birthChoice ? LIVE_GROWN : 0.25);
                if (slot < 0) break;
                Ev(EV_BIRTH, slot, i);
            }
            pregE[i] = 0.0; pregMate[i] = false;
            if (nk >= 2 && tick - glob[2] >= 40 && nEv < nEvMax) { glob[2] = tick; Ev(EV_LITTER, i, nk); }
        }

        /// <summary>Which hidden unit a brain weight belongs to: input weights are [q * NH + h], output weights [NI * NH + h * NO + o].</summary>
        static int UnitOf(int q) => q < NI * NH ? q % NH : (q - NI * NH) / NO;
        /// <summary>A random set of hidden units (bit h set: unit h comes from the mate).</summary>
        long UnitMask() { long m = 0; for (int h = 0; h < NH; h++) if (rng.Random() < 0.5) m |= 1L << h; return m; }

        /// <summary>A mate for i (SimConfig.mating), or -1: the nearest adult look-alike within MATE_R (25) that is fed (40% of its
        /// store) and not i's parent, child or sibling.</summary>
        int FindMate(int i)
        {
            int gi = i * NG, cn = (int)acell[i];
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            int best = -1; double bs = 0.0;
            for (int ox = -MATE_CELLS; ox <= MATE_CELLS; ox++)
                for (int oy = -MATE_CELLS; oy <= MATE_CELLS; oy++)
                {
                    int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long jl = c >= 0 ? grid_head[c] : -1;
                    while (jl >= 0)
                    {
                        int j = (int)jl; jl = grid_next[j];
                        if (j == i || flying[j] != flying[i]) continue;
                        if (parB ? (!alive0[j] || Age0(j) < 100 || Energy0(j) < 0.4 * stats[j * NS + 3]) : (!alive[j] || age[j] < 100 || energy[j] < 0.4 * stats[j * NS + 3])) continue;
                        if (parent[j] == ids[i] || parent[i] == ids[j] || (parent[i] >= 0 && parent[i] == parent[j])) continue;
                        // both must take to each other: chance = how welcome each is to the other (MateMatch), fixed per pair
                        double mij = MateMatch(i, j);
                        if (mij * MateMatch(j, i) <= PairDie(ids[i], ids[j])) continue;
                        double d = Dist3(pos[j * 3], pos[j * 3 + 1], pos[j * 3 + 2], px, py, pz);
                        if (d >= MATE_R) continue;
                        // local mating (SimConfig.mateSite): only a mate whose site is near its own, so neighbours that range
                        // over each other's patch still breed apart: gene flow by distance between home sites, not chance meetings
                        if (mateSite > 0.0 && Dist3(site[j * 3], site[j * 3 + 1], site[j * 3 + 2], site[i * 3], site[i * 3 + 1], site[i * 3 + 2]) >= mateSite) continue;
                        double sc = mij / (1.0 + d / MATE_R);           // the most welcome, then the nearest
                        if (sc > bs) { bs = sc; best = j; }
                    }
                }
            return best;
        }

        /// <summary>A new animal in the lowest free slot: genes (mutated) and brain from a parent animal (src) or from a
        /// clutch's parent (fromNest, src = nest slot). Returns the slot, or -1 if the world is full.</summary>
        int NewAnimal(bool fromNest, int src, double x, double y, double z, double spread, long parentId, int pslot, double e0, double g0)
        {
            // the lowest free slot (not alive, and not freed this tick). Within a tick slots only ever stop being free
            // (filled, or died with dead_tick = tick), so the search carries on from the last one found.
            int slot = -1;
            for (int s = freeFrom; s < MAXN; s++)
                if (!alive[s] && dead_tick[s] != tick) { slot = s; break; }
            freeFrom = slot < 0 ? MAXN : slot + 1;
            if (slot < 0) return -1;
            int gs = slot * NG, gsrc = src * NG;
            // a crowded kind (its mother's, or the clutch's): mutations crowdMut times as often
            double mf = 1.0;
            if (crowdMut != 1.0)
            {
                var pg = fromNest ? ngenes : genes;
                if (CrowdOf(pg[gsrc + SimTables.G_SIG_HUE], pg[gsrc + 7]) > crowdN) { mf = crowdMut; crowd[CROWD_BOOSTED]++; }
            }
            double mutP = math.min(1.0, MUT_P * mf);
            long cmask = !fromNest && pregMate[src] ? ChainMask() : 0;
            for (int q = 0; q < NG; q++)
            {
                if (q >= SimTables.FORM_BASE && q < SimTables.FORM_END) continue;      // the form genes: below, on their own dice
                if (isChain[q] == 1)
                {   // whole chains from one parent or the other (mutated below, MutateChains)
                    genes[gs + q] = fromNest ? ngenes[gsrc + q] : ((cmask >> ChainOf(q)) & 1) != 0 ? mateGenes[gsrc + q] : genes[gsrc + q];
                    continue;
                }
                if (isMirror[q] == 1) { genes[gs + q] = 0.0; continue; }     // worked out from the chains (Derived)
                // a mated pregnancy: each gene from the mother or the mate at random (eggs were crossed when laid)
                double v = fromNest ? ngenes[gsrc + q] : pregMate[src] && rng.Random() < 0.5 ? mateGenes[gsrc + q] : genes[gsrc + q];
                if (isPart[q] == 1)
                {
                    if (v <= 0.0)
                    {
                        if (rng.Random() < SPROUT_P * mf) v = SPROUT_SIZE * (0.7 + 0.6 * rng.Random());
                    }
                    else if (rng.Random() < mutP)
                    {
                        v += rng.Normal() * (MUT_PART_A + MUT_PART_B * v);
                        if (v < LOSE_BELOW) v = 0.0;
                    }
                }
                else if (rng.Random() < mutP)
                    v += rng.Normal() * (isColour[q] == 1 ? MUT_COLOUR : MUT_BODY) * (hi[q] - lo[q]);
                if (q == SimTables.G_SIG_HUE || q == SimTables.G_PREF_HUE) v = ((v % 1.0) + 1.0) % 1.0;   // hues go round the wheel
                else v = math.min(hi[q], math.max(lo[q], v));
                if (unlock_mask[q] == 0) v = 0.0;
                genes[gs + q] = v;
            }
            {   // the form genes (SimTables.FORM, looks only): from one parent or the other, drifting, on their own dice
                ulong fk = (ulong)next_id[0];                      // the newborn's id (set below): its own dice
                for (int q = SimTables.FORM_BASE; q < SimTables.FORM_END; q++)
                {
                    double v = fromNest ? ngenes[gsrc + q] : pregMate[src] && FormDie(fk, q, 0) < 0.5 ? mateGenes[gsrc + q] : genes[gsrc + q];
                    if (FormDie(fk, q, 1) < mutP) v += FormNormal(fk, q) * FORM_MUT * (hi[q] - lo[q]);
                    genes[gs + q] = math.min(hi[q], math.max(lo[q], v));
                }
            }
            MutateChains(gs, mf);
            for (int q = 0; q < DR; q++) drain[slot * DR + q] = 0.0;
            held[slot] = 0.0;
            int bs = slot * NW, bsrc = src * NW;
            long um = !fromNest && pregMate[src] ? UnitMask() : 0;     // a mated pregnancy: each hidden unit from one parent
            for (int q = 0; q < NW; q++)
            {
                double v = fromNest ? nbrain[bsrc + q] : ((um >> UnitOf(q)) & 1) != 0 ? mateBrain[bsrc + q] : gbrain[bsrc + q];
                if (rng.Random() < 0.1) v += rng.Normal() * 0.3;
                gbrain[bs + q] = (float)(v); brain[bs + q] = (float)(v);        // born knowing only what it inherited
            }
            Derived(slot);
            energy[slot] = e0;
            alive[slot] = true; age[slot] = 0; flying[slot] = false; kills[slot] = 0; poison[slot] = 0.0; toxTaken[slot] = 0.0; tgtB[slot] = -1; tgtUsed[slot] = true; mealAvg[slot] = 0.0; lessonFrom[slot] = -1; callOk[slot] = false; painT[slot] = -100000;
            last_spd[slot] = 0.0; jump_cd[slot] = 0; hop[slot] = 0; ink_cd[slot] = 0; blind[slot] = 0;
            ink_flash[slot] = 0; act[slot] = 0; still[slot] = 0; burrowed[slot] = false; hyd[slot] = 0.8; gut[slot * 3] = -1;
            grow0[slot] = g0; preg[slot] = 0; pregE[slot] = 0.0; nestOf[slot] = -1; mateWait[slot] = 0;
            pregMate[slot] = false; rally[slot] = 0; carry[slot] = 0.0;
            homeBound[slot] = pslot >= 0 && pslot < MAXN && homeBound[pslot] && !homeFull;     // a colony's young stay with it (room allowing)
            if (tribeOf.IsCreated) tribeOf[slot] = pslot >= 0 && pslot < MAXN ? tribeOf[pslot] : 0;     // and a tribe's
            double ox_ = rng.Normal() * spread, oy_ = rng.Normal() * spread;
            OffsetPoint(x, y, z, ox_, oy_, out double qx, out double qy, out double qz);
            pos[slot * 3] = qx; pos[slot * 3 + 1] = qy; pos[slot * 3 + 2] = qz;
            site[slot * 3] = qx; site[slot * 3 + 1] = qy; site[slot * 3 + 2] = qz;   // its birthplace, until it nests
            hdir[slot * 3] = rng.Normal(); hdir[slot * 3 + 1] = rng.Normal(); hdir[slot * 3 + 2] = rng.Normal();
            Tangent(pos, hdir, slot);
            ids[slot] = next_id[0]; next_id[0] += 1; parent[slot] = parentId;
            int ss = slot * NSOC;
            soc[ss + SOC_CALL] = 0; soc[ss + SOC_CALLCD] = 0; soc[ss + SOC_PSLOT] = pslot;
            soc[ss + SOC_UNBUR] = 100000; soc[ss + SOC_STORYCD] = 0; soc[ss + SOC_KIN] = 0; grp[slot * 4] = 0f; scanD[slot * SCD + 12] = 0.0;
            newborn[slot] = true;
            return slot;
        }

        // ---------------------------------------------------------------- nests
        /// <summary>Which nest this body can build here, or -1: in the water, swimmers spawn; on land, diggers dig dens,
        /// fliers (and anything that can reach) build up in a tall tree, and anyone heaps a mound of litter beside a
        /// plant (bigger, fatter bodies prefer it). The best that fits wins. tree: the tall tree for a high nest.</summary>
        int NestType(int i, bool wet, out int tree)
        {
            int gi = i * NG, si = i * NS;
            tree = -1;
            if (wet) return genes[gi + 17] >= 0.2 || genes[gi + 32] >= 0.2 || genes[gi + 1] < 0.5 ? N_SPAWN : -1;
            double best = -1.0; int type = -1;
            // how steep the ground is here (rise over run): a mound needs gentle ground, a den can go into a bank
            int sc = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NWW);
            double steep = math.sqrt(grad[sc * 3] * grad[sc * 3] + grad[sc * 3 + 1] * grad[sc * 3 + 1] + grad[sc * 3 + 2] * grad[sc * 3 + 2]);
            if (genes[gi + 25] >= 0.2 && steep <= DEN_SLOPE) { best = 1.2 + 2.0 * genes[gi + 25]; type = N_DEN; }     // even small digging claws scrape a den
            bool flier = stats[si + 6] > 0.05;
            int plant = -1, tall = -1; double pd = 6.0, td = 4.0;
            int cn_ = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NFC);
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long b = c >= 0 ? bgrid_head[c] : -1;
                    while (b >= 0)
                    {
                        int bi = (int)b; b = bgrid_next[bi];
                        if (bfallow[bi] != 0 || bkind[bi] == 3) continue;                 // dead, or kelp
                        double d = Dist3(bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                        if (d < pd) { pd = d; plant = bi; }
                        double h = bpg[bi * NPG + PG_H];
                        if (h >= TALL_TREE && d < td && (flier || stats[si + 4] >= 0.75 * h)) { td = d; tall = bi; }
                    }
                }
            if (tall >= 0 && 1.5 > best) { best = 1.5; type = N_HIGH; }
            if (plant >= 0 && steep <= MOUND_SLOPE)
            {
                double sm = 0.8 + 0.3 * genes[gi + 0] + 0.3 * genes[gi + 11];
                if (sm > best) { best = sm; type = N_MOUND; }
            }
            if (type == N_HIGH) tree = tall;
            return type;
        }

        /// <summary>Lay a clutch, if this body can build a nest here and can afford at least one egg while keeping NEST_KEEP
        /// of its energy (it never lays itself into starving). Pays for the nest and the eggs at once.</summary>
        bool TryLay(int i, int mate = -1)
        {
            int gi = i * NG, si = i * NS;
            int wc = CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NWW);
            int t = NestType(i, wsd[wc] > 0.0, out int tree);
            if (t < 0) return false;
            double m = stats[si + 0];
            int cmin = ClutchMin(t), cmax = ClutchMax(t);
            int n = cmin + (int)math.round((cmax - cmin) * math.min(1.0, genes[gi + G_BROOD] / 1.5));
            double egg = EggCost(t) * m, build = BuildCost(t) * m;
            while (n >= 1 && energy[i] - build - n * egg < NEST_KEEP * stats[si + 3]) n--;
            if (n < 1) return false;
            int k = -1;
            for (int q = 0; q < NNEST; q++) if (neggs[q] <= 0) { k = q; break; }
            if (k < 0) return false;
            for (int q = 0; q < 3; q++) npos[k * 3 + q] = tree >= 0 ? bpos[tree * 3 + q] : pos[i * 3 + q];
            for (int q = 0; q < 3; q++) site[i * 3 + q] = npos[k * 3 + q];          // its site is now where it nested
            nowner[k] = ids[i]; nslot[k] = i; ntype[k] = t; neggs[k] = n; negg[k] = egg; ntime[k] = 0.0; ntemp[k] = -1.0;
            nplant[k] = tree; nstall[k] = 0; nuid[k] = nest_next[0]; nest_next[0] += 1;
            // mated: the clutch gets one genome crossed from both parents
            long cmask = mate >= 0 ? ChainMask() : 0;
            if (mate >= 0 && nEv < nEvMax) Ev(EV_MATE, i, mate);
            for (int q = 0; q < NG; q++)
                if (q < SimTables.FORM_BASE || q >= SimTables.FORM_END)
                ngenes[k * NG + q] = isChain[q] == 1 ? (((cmask >> ChainOf(q)) & 1) != 0 ? genes[mate * NG + q] : genes[gi + q])
                                   : mate >= 0 && rng.Random() < 0.5 ? genes[mate * NG + q] : genes[gi + q];
            for (int q = SimTables.FORM_BASE; q < SimTables.FORM_END; q++)          // the form genes: crossed on their own dice
                ngenes[k * NG + q] = mate >= 0 && FormDie(~(ulong)nuid[k], q, 0) < 0.5 ? genes[mate * NG + q] : genes[gi + q];
            long um = mate >= 0 ? UnitMask() : 0;
            for (int q = 0; q < NW; q++) nbrain[k * NW + q] = ((um >> UnitOf(q)) & 1) != 0 ? gbrain[mate * NW + q] : gbrain[i * NW + q];
            mateWait[i] = 0; xstat[mate >= 0 ? 0 : 1] += 1;
            energy[i] -= build + n * egg;
            if (mate >= 0) energy[mate] -= 1.2 * stats[si + 0];          // the partner pays a little too (a tenth of a child)
            nestOf[i] = k;
            if (nEv < nEvMax) Ev(EV_NEST, k, i);
            return true;
        }

        bool OwnerHere(int k, out int os)
        {
            os = (int)nslot[k];
            return os >= 0 && alive[os] && ids[os] == nowner[k];
        }

        /// <summary>A look-alike adult (the parent, or any of its kind in a colony) close to the nest and big enough
        /// drives a raider off.</summary>
        bool Guarded(int k, int raider)
        {
            int cn_ = CellOf(npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2], NFC);
            int ng = k * NG;
            double big = stats[raider * NS + 0] / 1.2;
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long jl = c >= 0 ? grid_head[c] : -1;
                    while (jl >= 0)
                    {
                        int j = (int)jl; jl = grid_next[j];
                        if (j == raider || Dist3(pos[j * 3], pos[j * 3 + 1], pos[j * 3 + 2], npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2]) >= 4.0) continue;
                        if (!alive[j] || age[j] < YOUNG || stats[j * NS + 0] < big) continue;
                        int gj = j * NG;
                        if (math.abs(genes[gj + 12] - ngenes[ng + 12]) + math.abs(genes[gj + 13] - ngenes[ng + 13]) + math.abs(genes[gj + 14] - ngenes[ng + 14]) >= KIN_CD) continue;
                        return true;
                    }
                }
            return false;
        }

        const long SMASH_EVERY = 4;

        /// <summary>The player's animal breaks an egg in the nearest clutch it can get at (not its own): unlike a raid it
        /// needn't be a meat eater or a stranger to the nest's kind, and it always breaks one (no searching), but the body
        /// still has to reach it (SmashReach) and look-alike guards still drive it off. A meat eater eats what it breaks.</summary>
        void Smash(int i, bool fly, double diet)
        {
            int cn = (int)acell[i];
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            double bd = stats[i * NS + 4] + 1.5;
            bool wet = wsd[CellOf(px, py, pz, NWW)] > 0.0;
            int best = -1;
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = nbr[cn * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long nq = c >= 0 ? ngrid_head[c] : -1;
                    while (nq >= 0)
                    {
                        int k = (int)nq; nq = ngrid_next[k];
                        if (neggs[k] <= 0 || nowner[k] == ids[i] || !SmashReach(i, k, fly, wet)) continue;
                        double d = Dist3(npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2], px, py, pz);
                        if (d < bd) { bd = d; best = k; }
                    }
                }
            if (best < 0) return;
            if (Guarded(best, i)) { energy[i] -= 0.05; return; }
            neggs[best] -= 1;
            if (GuestOf(i) < 0) ctrlUse[CU_DIG] += 1.0;        // only players smash (a guest's isn't the host's use)
            double food = EGG_MEAT * negg[best] * diet;        // a plant eater only tramples it
            energy[i] += food; intake[i] += food;
            Act(i, ACT_BITE, 14);
            if (nEv < nEvMax) Ev(EV_EGGS, best, i);
            if (neggs[best] <= 0) { if (parB) Op(OP_NESTCLEAR, best); else if (OwnerHere(best, out int os)) nestOf[os] = -1; }
        }

        /// <summary>Can this body get at nest k at all? A den takes digging claws, a trunk or tentacles; a tree nest wings or
        /// a reach to three quarters of the tree; a spawning bed being in the water; a mound anyone. (EvoReplayDirector's
        /// nest markers use the same rules.)</summary>
        public bool SmashReach(int i, int k, bool fly, bool wet)
        {
            int gi = i * NG, t = (int)ntype[k];
            if (t == N_SPAWN) return wet;
            if (t == N_DEN) return genes[gi + 25] >= 0.5 || genes[gi + 19] >= 0.5 || genes[gi + 27] >= 0.5;
            if (t == N_HIGH)
            {
                int b = (int)nplant[k];
                double h = b >= 0 ? bpg[b * NPG + PG_H] : 0.0;
                return fly || stats[i * NS + 4] >= 0.75 * h;
            }
            return true;
        }

        /// <summary>Can animal i get at nest k's eggs at all? Dens need a digger (or a trunk or tentacles to reach in), high
        /// nests a flier or a long reach, spawn is eaten in the water (filter feeders sieve it up), a mound by any meat
        /// eater. Never your own, never your kind's. wet: i is in the water.</summary>
        bool CanRaid(int i, int k, bool fly, bool wet, double diet)
        {
            if (neggs[k] <= 0 || nowner[k] == ids[i]) return false;
            int gi = i * NG, ng = k * NG, t = (int)ntype[k];
            if (math.abs(ngenes[ng + 12] - genes[gi + 12]) + math.abs(ngenes[ng + 13] - genes[gi + 13]) + math.abs(ngenes[ng + 14] - genes[gi + 14]) < KIN_CD) return false;
            if (t == N_SPAWN) return wet && (diet > 0.3 || genes[gi + 32] > 0.3);
            if (diet <= 0.3) return false;
            if (t == N_DEN) return genes[gi + 25] >= 0.5 || genes[gi + 19] >= 0.5 || genes[gi + 27] >= 0.5;
            if (t == N_HIGH)
            {
                int b = (int)nplant[k];
                double h = b >= 0 ? bpg[b * NPG + PG_H] : 0.0;
                return fly || stats[i * NS + 4] >= 0.75 * h;
            }
            return true;
        }

        /// <summary>Animal i, in reach of nest k, tries to eat an egg (now and then, not all at once; a mound's parent's
        /// camouflage makes it harder to find).</summary>
        void Raid(int i, int k, double reach, bool fly, double diet)
        {
            if (Dist3(npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2], pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]) >= reach) return;
            bool wet = wsd[CellOf(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2], NWW)] > 0.0;
            if (!CanRaid(i, k, fly, wet, diet)) return;
            int gi = i * NG, ng = k * NG;
            bool filt = genes[gi + 32] > 0.3;
            double p = RAID_P;
            if (ntype[k] == N_MOUND) p *= 1.0 - 0.5 * math.min(1.0, ngenes[ng + 22]);
            if (Rnd() > p) return;
            if (Guarded(k, i)) { energy[i] -= 0.05; return; }
            neggs[k] -= 1;
            energy[i] += EGG_MEAT * negg[k] * math.max(diet, filt ? 0.6 : 0.0); intake[i] += EGG_MEAT * negg[k] * math.max(diet, filt ? 0.6 : 0.0);
            Act(i, ACT_MEAT, 14);
            if (nEv < nEvMax) Ev(EV_EGGS, k, i);
            if (neggs[k] <= 0) { if (parB) Op(OP_NESTCLEAR, k); else if (OwnerHere(k, out int os)) nestOf[os] = -1; }
        }

        void LoseNest(int k, long cause)
        {
            neggs[k] = 0;
            if (OwnerHere(k, out int os)) nestOf[os] = -1;
            if (nEv < nEvMax) Ev(EV_NEST_LOST, k, cause);
        }

        /// <summary>A fruit plant in the player's grove (GROVE_R of it) is tended: its fruit grows GROVE_GROW x as fast.
        /// Out of line (see GrowRain: Plant's own sum is left alone).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Tended(int b, double slow, double leafy)
        {
            if (!CampOn(CAMP_GROVE) || CampDist(CAMP_GROVE, bpos[b * 3], bpos[b * 3 + 1], bpos[b * 3 + 2]) > GROVE_R) return;
            berries[b] = math.min(BERRY_MAX, berries[b] + (GROVE_GROW - 1.0) * 0.012 * bfert[b] * 1.3 * bgrow[b] * (0.3 + 0.7 * bvig[b]) * bmul[b] * slow
                                                        * Flesh(bpg[b * NPG + PG_SU]) * (0.4 + 0.6 * leafy));
        }

        /// <summary>The player's camp, once a tick (serial, after the stores spoil): the rack dries the carcasses round it
        /// into its meat store, and the weir's trap fills with fish while it stands in water.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void CampTick()
        {
            if (CampOn(CAMP_RACK))
            {
                double rx = campAt[CAMP_RACK * 3], ry = campAt[CAMP_RACK * 3 + 1], rz = campAt[CAMP_RACK * 3 + 2];
                double dried = 0.0;
                for (int c = 0; c < NCAR; c++)
                {
                    if (cmeat[c] <= 0.0 || Dist3(cpos[c * 3], cpos[c * 3 + 1], cpos[c * 3 + 2], rx, ry, rz) > RACK_R) continue;
                    double d = math.min(cmeat[c], RACK_DRY);
                    cmeat[c] -= d; dried += d;
                    if (cmeat[c] < 0.3) { dried += cmeat[c]; cmeat[c] = 0.0; }
                }
                if (dried > 0.0) CampStore(rx, ry, rz, dried, 1e9);
            }
            if (CampOn(CAMP_WEIR))
            {
                double wx = campAt[CAMP_WEIR * 3], wy = campAt[CAMP_WEIR * 3 + 1], wz = campAt[CAMP_WEIR * 3 + 2];
                if (wsd[CellOf(wx, wy, wz, NWW)] > 0.0) CampStore(wx, wy, wz, WEIR_RATE, WEIR_MAX);
            }
        }

        /// <summary>Into the camp's meat store at (x, y, z) (one within 1.5 there, else a new one in your kind's colour),
        /// up to `cap` in it.</summary>
        void CampStore(double x, double y, double z, double amount, double cap)
        {
            int best = -1, free = -1; double bd = 1.5;
            int hi = (int)glob[5];
            for (int s = 0; s < hi; s++)
            {
                if (storeFood[s] > 0.0)
                {
                    if (storeMeat[s] == 0) continue;
                    double d = Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], x, y, z);
                    if (d < bd) { bd = d; best = s; }
                }
                else if (free < 0) free = s;
            }
            if (free < 0 && hi < NSTORE) free = hi;
            int q = best >= 0 ? best : free;
            if (q < 0) return;
            if (best < 0)
            {
                storePos[q * 3] = x; storePos[q * 3 + 1] = y; storePos[q * 3 + 2] = z; storeEaten[q] = 0.0; storeMeat[q] = 1;
                storeCol[q * 3] = campColR; storeCol[q * 3 + 1] = campColG; storeCol[q * 3 + 2] = campColB;
            }
            storeFood[q] = math.min(math.max(storeFood[q], cap), storeFood[q] + amount);
            if (q >= glob[5]) glob[5] = q + 1;
        }

        /// <summary>Once a tick, after the animals: each clutch incubates (a den twice as fast with its parent resting in
        /// it; a mound by the warmth around it, stalling in the cold; spawn as long as there is water; a high nest as
        /// long as its tree lives), herds trample mounds, and ripe clutches hatch.</summary>
        void NestTick()
        {
            int shi = (int)glob[5];
            for (int s = 0; s < shi; s++)
                if (storeFood[s] > 0.0)
                {
                    bool kept = larderOn && Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], larderX, larderY, larderZ) < LARDER_R;
                    if (!kept && tribeOf.IsCreated)                                          // a neighbour tribe's stores are kept as in a larder too
                        for (int t = 0; t < NTRIBE && !kept; t++)
                            kept = tribeHome[VT_AT + t * VW + V_ON] != 0.0 && Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tribeHome[VT_AT + t * VW + V_LARDER], tribeHome[VT_AT + t * VW + V_LARDER + 1], tribeHome[VT_AT + t * VW + V_LARDER + 2]) < LARDER_R;
                    if (campMask != 0 && !kept && storeMeat[s] != 0) kept = true;           // dried meat, fish in the trap: kept as in a larder
                    if (campMask != 0 && CampOn(CAMP_GRANARY) && CampDist(CAMP_GRANARY, storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2]) < LARDER_R)
                        storeFood[s] *= storeKeepGranary;
                    else
                    storeFood[s] *= kept ? storeKeepLarder : storeKeep;
                    if (storeFood[s] < 0.05) storeFood[s] = 0.0;
                }
            while (shi > 0 && storeFood[shi - 1] <= 0.0) shi--;
            glob[5] = shi;
            if (campMask != 0) CampTick();
            for (int k = 0; k < NNEST; k++)
            {
                if (neggs[k] <= 0) continue;
                int t = (int)ntype[k];
                double x = npos[k * 3], y = npos[k * 3 + 1], z = npos[k * 3 + 2];
                bool here = OwnerHere(k, out int os);
                double rate = 1.0 / Incubation(t);
                int wc = CellOf(x, y, z, NWW);
                if (fireOn && t != N_SPAWN && fire[wc] != 0 && (t != N_DEN || fire[wc] == FIRE_LAVA)) { LoseNest(k, 4); continue; }   // burnt
                if (t == N_DEN)
                {
                    if (here && still[os] >= BURROW_AFTER && Dist3(pos[os * 3], pos[os * 3 + 1], pos[os * 3 + 2], x, y, z) < 2.5) rate *= 2.0;
                }
                else if (t == N_SPAWN)
                {
                    if (wsd[wc] <= 0.0) { LoseNest(k, 2); continue; }
                }
                else if (t == N_HIGH)
                {
                    int b = (int)nplant[k];
                    if (b < 0 || bfallow[b] != 0) { LoseNest(k, 3); continue; }
                }
                else
                {
                    if (ntemp[k] < -0.5 || (tick + k) % 50 == 0)
                        ntemp[k] = Temperature(clim, x, y, z, tick, Daylight(x, y, z, sx, sy, sz), elev[wc]);
                    double w = math.min(1.5, math.max(0.0, (ntemp[k] - 0.3) / 0.4));
                    rate *= w;
                    if (w <= 0.0) { nstall[k] += 1; if (nstall[k] > 800) { LoseNest(k, 1); continue; } }
                    else nstall[k] = 0;
                    if ((tick + k) % 10 == 0 && Trampled(k, here ? os : -1) && rng.Random() < 0.25)
                    {
                        neggs[k] -= 1;
                        if (nEv < nEvMax) Ev(EV_EGGS, k, -1);
                        if (neggs[k] <= 0) { if (here) nestOf[os] = -1; continue; }
                    }
                }
                ntime[k] += rate;
                if (ntime[k] >= 1.0) Hatch(k, here ? os : -1);
            }
        }

        /// <summary>Three or more animals milling over a mound (a herd) crush its eggs.</summary>
        bool Trampled(int k, int owner)
        {
            int cn_ = CellOf(npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2], NFC);
            int n = 0;
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    long jl = c >= 0 ? grid_head[c] : -1;
                    while (jl >= 0)
                    {
                        int j = (int)jl; jl = grid_next[j];
                        if (j == owner || !alive[j] || flying[j]) continue;
                        if (Dist3(pos[j * 3], pos[j * 3 + 1], pos[j * 3 + 2], npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2]) < 1.5 && ++n >= 3) return true;
                    }
                }
            return false;
        }

        void Hatch(int k, int owner)
        {
            int t = (int)ntype[k], n = (int)neggs[k], born = 0;
            for (int e = 0; e < n; e++)
            {
                int slot = NewAnimal(true, k, npos[k * 3], npos[k * 3 + 1], npos[k * 3 + 2], t == N_SPAWN ? 1.5 : 0.6, nowner[k], owner,
                                     negg[k] * EggFood(t), HatchGrown(t));
                if (slot < 0) break;
                Ev(EV_BIRTH, slot, -1);
                born++;
            }
            neggs[k] = 0;
            if (owner >= 0) nestOf[owner] = -1;
            if (nEv < nEvMax) Ev(EV_HATCH, k, born);
        }

        // ---------------------------------------------------------------- whole ticks
        // Serial: exactly sim.step()
        public void StepSerial()
        {
            nEv = 0; nEvMax = ev_buf.Length / 3 - 8; freeFrom = 0;
            SunDir(tick, out sx, out sy, out sz);
            for (int b = 0; b < nb; b++) Plant(b);
            Grids();
            double* inp = stackalloc double[NI]; double* hid = stackalloc double[NH]; double* outv = stackalloc double[NO];
            for (int i = 0; i < MAXN; i++)
            {
                if (!alive[i]) continue;
                PhaseA(i, inp, hid, outv);
                PhaseB(i);
            }
            NestTick();
            plankG[0] = math.min(1.0, PLANK_SUPPLY / math.max(1e-9, plankG[1])); plankG[1] = 0.0;
            nEvOut[0] = nEv; nEvOut[1] = CountAlive();
        }

        // Parallel mode, serial part: everything after PhaseA
        public void InteractAll()
        {
            nEv = 0; nEvMax = ev_buf.Length / 3 - 8; freeFrom = 0;
            for (int i = 0; i < MAXN; i++)
            {
                if (!alive[i] || newborn[i]) continue;
                PhaseB(i);
            }
            if ((probeSkip & 32) == 0) NestTick();
            plankG[0] = math.min(1.0, PLANK_SUPPLY / math.max(1e-9, plankG[1])); plankG[1] = 0.0;
            nEvOut[0] = nEv; nEvOut[1] = CountAlive();
        }

        int CountAlive()
        {
            int n = 0;
            for (int i = 0; i < MAXN; i++) if (alive[i]) n++;
            return n;
        }

        // ---------------------------------------------------------------- the replay snapshot ("planet1")
        public static int SnapshotBytes(int n) => 8 + n * 13;

        /// <summary>How grown an animal is (its meat, speed and bite): from where it started (a quarter for live young, less
        /// for most hatchlings, whole for founders) to full by YOUNG ticks.</summary>
        double Grown(int j) => grow0[j] + (1.0 - grow0[j]) * math.min(1.0, age[j] / (double)YOUNG);
        /// <summary>How strong a young animal is (speed, bite): how grown it is, as much as youngWeak says.</summary>
        double Young(int j) => 1.0 - youngWeak * (1.0 - Grown(j));

        const long ACT_PLANT = 1, ACT_MEAT = 2, ACT_DRINK = 3, ACT_BITE = 4;      // ACT_GRAZE (5): cropping grass
        static int ActRank(long a) => a == ACT_BITE ? 5 : a == ACT_MEAT ? 4 : a == ACT_PLANT ? 3 : a == ACT_GRAZE ? 2 : a == ACT_DRINK ? 1 : 0;

        /// <summary>Note what an animal is doing for the replay (held for a few ticks so the snapshots catch it; a bite
        /// outranks eating, eating outranks drinking).</summary>
        /// <summary>One learning step on animal i's lived brain, on the inputs x[off..off+NI): the outputs turn (0), speed (1)
        /// and call (4) get errors e0, e1, e4, as given (asTarget false) or as targets to move toward (asTarget true).
        /// Learning plugs triggers into instincts, it doesn't rewrite them: only the weights from the cue inputs (IsCue:
        /// colours seen, calls heard) into the hidden units change. The hidden units and what they do (hidden -> outputs: how
        /// to run, turn, call) stay as inherited. Each hidden unit's learned part (sum of |lived - inherited| over its cue
        /// weights) is capped at LEARN_CAP, so instinct keeps the bigger say, and SimRun.Forget fades it back.</summary>
        public void Teach(int i, NativeArray<float> x, int off, double e0, double e1, double e4, bool asTarget, double lr, int cues)
        {
            if (lr <= 0.0) return;
            int wb = i * NW;
            double* h = stackalloc double[NH]; double* o = stackalloc double[NO]; double* d = stackalloc double[NO];
            double* dhNoTurn = stackalloc double[NH];
            for (int j = 0; j < NH; j++)
            {
                double s = 0.0;
                for (int q = 0; q < NI; q++) s += brain[wb + q * NH + j] * x[off + q];
                h[j] = math.tanh(s);
            }
            for (int c = 0; c < NO; c++)
            {
                double s = 0.0;
                for (int j = 0; j < NH; j++) s += brain[wb + NI * NH + j * NO + c] * h[j];
                o[c] = math.tanh(s); d[c] = 0.0;
            }
            if (asTarget) { e0 -= o[0]; e1 -= o[1]; e4 -= o[4]; }
            // colour (and the heard-call flag) says nothing about left or right, so learning turns through it would only plant
            // a steering bias tied to whatever colour is in view: turning is taught only through the caller's direction (21, 22)
            if ((cues & CUE_CALL) == 0) e0 = 0.0;
            d[0] = e0 * (1.0 - o[0] * o[0]); d[1] = e1 * (1.0 - o[1] * o[1]); d[4] = e4 * (1.0 - o[4] * o[4]);
            for (int j = 0; j < NH; j++)
            {
                double back = 0.0;
                for (int c = 0; c < NO; c++) if (d[c] != 0.0) back += brain[wb + NI * NH + j * NO + c] * d[c];
                double dh = back * (1.0 - h[j] * h[j]);
                dhNoTurn[j] = (back - brain[wb + NI * NH + j * NO + 0] * d[0]) * (1.0 - h[j] * h[j]);
                if (dh == 0.0) continue;
                double sum = 0.0;
                for (int q = 0; q < NI; q++)
                {
                    if ((CueOf(q) & cues) == 0 || x[off + q] == 0f) continue;
                    int w = wb + q * NH + j;
                    double dq = dh;
                    if (q != 21 && q != 22) dq = dhNoTurn[j];      // non-directional cues: speed and call only
                    brain[w] = (float)(math.clamp(brain[w] + lr * dq * x[off + q], -W_CLIP, W_CLIP));
                }
                for (int q = 0; q < NI; q++) if (IsCue(q)) sum += math.abs(brain[wb + q * NH + j] - gbrain[wb + q * NH + j]);
                if (sum > LEARN_CAP)
                {   // instinct keeps the bigger say: scale this unit's learned part back to the cap
                    double f = LEARN_CAP / sum;
                    for (int q = 0; q < NI; q++)
                        if (IsCue(q)) { int w = wb + q * NH + j; brain[w] = (float)(gbrain[w] + f * (brain[w] - gbrain[w])); }
                }
            }
        }

        /// <summary>The cue inputs learning may attach to instincts: a call heard (21-23) and the colours seen (33-37).</summary>
        public static bool IsCue(int q) => CueOf(q) != 0;
        // prepared learning: each kind of lesson reaches only the cues that make sense for it, as in animals (a rat links
        // sickness to a taste, not to a light). Meals teach food colour (33-34); pain and alarms teach the look of animals
        // (35-37) and alarms also the call itself (21-23); imitation can pass on any of them.
        public const int CUE_CALL = 1, CUE_FOOD = 2, CUE_ANIMAL = 4, CUE_ALL = 7;
        public static int CueOf(int q) => q >= 21 && q <= 23 ? CUE_CALL : q == 33 || q == 34 ? CUE_FOOD : q >= 35 && q <= 37 ? CUE_ANIMAL : 0;

        /// <summary>Hunters learn the same way from a bite that paid (a search image: call 0, so it doesn't shout).
        /// A lesson about an animal's colour, on what animal i senses now but with the nearest-animal colour slots
        /// set to (r, g, b): "that colour means run" (speed up, call). Pain (bitten by it) and alarms (a caller was looking
        /// at it) both teach this way.</summary>
        public void ColourLesson(int i, double r, double g, double b, double strength, int cues, double call = 0.5)
        {
            int gi = i * NG;
            for (int q = 0; q < NI; q++) scratchIn[q] = ethIn[i * NI + q];
            scratchIn[35] = (float)(2.0 * r - 1.0); scratchIn[36] = (float)(2.0 * g - 1.0); scratchIn[37] = (float)(2.0 * b - 1.0);
            Teach(i, scratchIn, 0, 0.0, strength, call * strength, false, FEAR_LR * genes[gi + G_LEARN], cues);
        }

        void Act(int i, long what, long ticks)
        {
            long cur = act[i] >> 8, left = act[i] & 255;
            if (left > 0 && ActRank(cur) > ActRank(what)) return;
            if (cur == what) ticks = math.max(ticks, left);
            act[i] = what << 8 | math.min(255L, ticks);
        }

        /// <summary>One replay snapshot into snapBuf: int32 tick, int32 n, n*int32 id, n*int16 x, y, z (unit position
        /// * 32767), n*uint8 heading (from local east toward north), n*uint8 flags, n*uint8 energy.</summary>
        public void PackSnapshot()
        {
            byte* b = (byte*)NativeArrayUnsafeUtility.GetUnsafePtr(snapBuf);
            int n = CountAlive();
            *(int*)b = (int)tick; *(int*)(b + 4) = n;
            int* id = (int*)(b + 8);
            short* qx = (short*)(b + 8 + 4 * n), qy = qx + n, qz = qy + n;
            byte* hd = (byte*)(qz + n), fl = hd + n, en = fl + n;
            const double TAU = 2 * PI;
            int q = 0;
            for (int i = 0; i < MAXN; i++)
            {
                if (!alive[i]) continue;
                double ux = pos[i * 3] / R, uy = pos[i * 3 + 1] / R, uz = pos[i * 3 + 2] / R;
                double ex = -uy, ey = ux, ez = 0, el = math.sqrt(ex * ex + ey * ey);       // east = z x up
                if (el > 1e-6) { ex /= el; ey /= el; } else { ex = 1; ey = 0; }
                double nx = uy * ez - uz * ey, ny = uz * ex - ux * ez, nz = ux * ey - uy * ex;
                double hx = hdir[i * 3], hy = hdir[i * 3 + 1], hz = hdir[i * 3 + 2];
                double ang = math.atan2(hx * nx + hy * ny + hz * nz, hx * ex + hy * ey + hz * ez);
                ang = ((ang % TAU) + TAU) % TAU;
                id[q] = (int)ids[i];
                qx[q] = Q16((float)ux); qy[q] = Q16((float)uy); qz[q] = Q16((float)uz);
                hd[q] = (byte)(ang / TAU * 255);
                fl[q] = (byte)((flying[i] ? 1 : 0) | (hop[i] > 0 ? 2 : 0) | (ink_flash[i] > 0 ? 4 : 0) | (burrowed[i] ? 8 : 0) | (soc[i * NSOC + SOC_CALL] > 0 ? 16 : 0)
                                | (int)(((act[i] & 255) > 0 ? (act[i] >> 8) & 7 : 0) << 5));   // bits 5-7: what it's doing
                en[q] = (byte)math.min(255.0, math.max(0.0, energy[i] / stats[i * NS + 3] * 255));
                q++;
            }
        }

        static short Q16(float v) => (short)math.max(-32767.0, math.min(32767.0, math.round(v * 32767.0)));
    }
}
