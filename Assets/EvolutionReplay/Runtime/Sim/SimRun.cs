// The sim driver (port of main() in sim.py): builds the planet, the plants and the founders, runs ticks, and records
// the run in the folder layout ReplayData reads. Use it headless (SimRun.RunToEnd, or the editor menu) or tick by tick
// (live play: EvoReplayDirector with a LiveSim).
//
// Outputs (in outDir): elevation.bin, water_frames.bin, water_surf.bin, water_still.bin, water_rivers.bin, bush_track.bin, plant_births.bin, story.bin, nests.bin,
// lineage.bin, events.log, census.csv, bushes.json, run_info.json, summary.json, replay/chunk_*.bin + index.json.
// Then RunPrepare.Prepare(outDir) writes replay/meta.json & co (species, genome curves, life), as replay.py did.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Jobs;
using EvolutionReplay.Trees;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    [Serializable]
    public sealed class SimConfig
    {
        public int seed = 1;
        // lifeSeed (0 = off): the planet comes from seed, but its plants' and animals' dice from lifeSeed, so runs on one world
        // can differ only by chance (comparisons without the planet-to-planet spread)
        public int lifeSeed;
        public int ticks = 60000;
        public int start = 1000;                  // starting animals
        public double scavengers = 0.04;          // share of the starting animals that are scavengers (FoundScavenger)
        public double swimmers = 0.05;            // share that are water dwellers (FoundSwimmer), started in open water
        public double predators = 0.07;           // share of the starting animals that are hunters (0 = plant eaters only).
                                                  // 15% overshot: hunters feasted while the grazers crashed, then starved to ~35
        public string unlock = DefaultUnlock;     // when each locked part becomes available ("name:tick,...")
        public double season = 0.5;
        public int replayEvery = 10;              // save every animal every N ticks for the replay (0 = off)
        public bool parallel = true;              // false: the exact (slower) serial order of the original sim
        public string outDir = "";
        public bool live;                         // also keep what each tick adds in memory for a viewer (ReplayData.PullLive)
        public int gestation = 120;               // ticks from conception to live birth (0: born at once)
        public double youngWeak = 1.0;            // how weak the young are (speed, bite) until grown (0: as strong as adults)
        public double nesting = 1.0;              // scale on the nest gene (0: nobody lays eggs)
        // brain sync (SimRun.BrainSync): close relatives pull their brains toward the best forager among them
        public bool brainSync;
        public int syncEvery = 50;                // ticks between syncs (scores are measured over these windows)
        public double syncRate = 0.25;            // how far a learner moves toward its teacher's weights each sync
        public double syncNear = 15.0;            // teacher within this distance (KIN_NEAR: a herd mate it can watch)
        public double syncBrainDist = 0.6;        // and with a brain no further than this (RMS per weight: ~20 generations of drift)
        public bool birthChoice = true;
        // parallel interactions (SimKernel.Tiles.cs): PhaseB in spatial tiles side by side (needs parallel and birthChoice).
        // Off = the old serial PhaseB, which keeps runs identical to those made before it.
        public bool parallelInteract = true;
        public int mateEvery;
        public bool founderBase = true;               // start grazers and hunters from the evolved templates in FounderBase.cs
        public bool founderSpecies = true;            // ... as the six founding species (FounderSpecies.cs): each pocket one of them
        public CustomFounder custom;                  // live play: the player's starting species, in place of one founding pocket (SimRun.Custom)
        public bool nbrSense = true, alignConfuse = true;
        public bool halfSense = true;                 // look around every other tick (SimKernel.halfSense)
        public bool waterAhead = true;                // work out the water epoch ahead on a worker (same result; off = all at the epoch)   // neighbour-sense inputs and confusion by kin running beside the prey (SimKernel)
        public bool fovea;                            // eye rays with a narrow centre ray (SimKernel.fovea)
        public bool eyes;                             // eye rays instead of best-food / nearest-animal directions (SimKernel.eyes)                         // a waiting animal looks for a mate every this many ticks (0 or 1: every tick)
        public bool preyNonKin = true;            // the nearest-animal inputs and bite target skip their own kind (SimKernel.SameKind)
        public bool satiation = true;             // a full animal doesn't attack (SimKernel.SATED)
        public bool mimicImmune;                  // old rule: any look-alike can't be bitten, whatever it eats (mimicry as immunity)
        public double meatSmell;                  // meat eaters smell carcasses from (1 + meatSmell * diet) x as far (0: off)
        // meat eaters: (1 + meatStore) x the energy cap (gorge, then fast); meat gives them (1 + meatValue) x the energy (0: off).
        // Without them the founding hunters crashed to ~10-45 by 10k ticks and died out on most seeds (3 of 5 by 50k);
        // 0.25 each kept them on both seeds tested at 6-17% of the animals. 0.5 each overshot (to 34%, still rising).
        // Nov 2026: 0.4 each (with satiation and the same-kind bite rule): over 9 runs of 30k ticks hunters never died out
        // (lowest 15-48), 3.5-9.4% of deaths were kills; at 0.25 they sat at ~23 and fell to single digits.
        public double meatStore = 0.4, meatValue = 0.4;
        public bool revivePredators = true;       // the last hunter gone, the best plant eater turns hunter (SimRun.Revive)
        public bool reviveBody = true;            // ... in the last hunter's build (off: only its diet turns)
        public bool shapeMating = true;           // mates are chosen by body plan as well as by the signal hue (SimKernel.ShapeMatch)
        public int crowdN = 1000;                 // a young whose kind has more than this many living animals ...
        public double crowdMut = 2.0;             // ... has its genes mutated this many times as often (SimKernel.CrowdOf; 1 = off)
        // local crowding (SimKernel.KinNear): how many grown animals of a kind a patch of radius kinCapR holds (0 = no cap);
        // kinCount 0 any animal, 1 same diet and hue, 2 same diet, weighed by likeness of build; kinStress 0: no young past
        // the cap, else the extra upkeep for each cap's worth too many
        public double kinCap, kinCapR = 25.0, kinStress = 1.0; public int kinCount = 1;
        public double shapeWidth0 = 2.0;          // founders' shape_width: how much unlikeness of build they put up with in a mate
        public bool mating = true;                    // breeders look for a look-alike mate near them (genes and brain units from both); alone after a wait
        public bool siteFidelity = true;          // with no clutch, the own-nest inputs point to where it last nested (or was born): an evolved pull home
        public double homeRange = 25.0;           // past this from its site an animal is turned back (0 = roam free): isolation by distance
        public bool foundPockets = true;          // founders start in pockets of 5-10 of a kind on food patches (false: spread evenly)
        public double mateSite = 30.0;            // mates' sites must be this close (0 = off): local mating, for isolation by distance
        public bool scavenge = true;                  // carcasses rot (rotten meat poisons all but the toxin tolerant: poison_skin); antennae smell carcasses far
        // the ethogram (SimRun.Ethogram): every N ticks write each animal's senses and choices to ethogram.bin (0 = off)
        public int ethogramEvery;
        // toxic plants (SimKernel.toxOn): toxinShare of the founding bushes and trees are toxic and wear the warning hue;
        // toxinOff > 0 turns toxins off from that tick (the extinction test: how fast does avoidance fade?)
        public bool toxins = true;
        public double toxinShare = 0.3;
        public int toxinOff;
        public double toxinHarm = 1.0;
        public double skinBite = 1.0;            // scale on the poison a biter takes from poison_skin (0: the experiment arm)
        // learning within a life: from its own meals (SimKernel.learnOn) and by copying adults (SimRun.Imitation)
        public bool learning = true, imitation = true;
        public bool learnBaseline = true;
        public bool learnMeals = true, learnFear = true; public double learnUpkeep = 1.0;   // experiments (SimKernel)
        public bool seeDiet;                     // input 8 tells the nearest animal's diet (off: prey tell hunters by their looks)
        public int imitateOff;                   // > 0: imitation stops at this tick (the culture-crash test)               // judge each meal against the animal's own recent meals (SimKernel.learnBase)
        public double toxinHarmDummy;            // scale on the poison (0: harmless toxic-looking plants, the control arm)
        public double meatBreed;
        // the environment ramp (SimKernel.ramp): pressure rises from 0 to rampMax over rampTicks (0 = off), then holds
        public int rampTicks; public double rampMax = 1.0;
        // L-system trees (SimRun.Trees): tree-kind plants grow from evolving genomes; founders start from the basic
        // genome (TreeGenome.Founder), varied a little, and evolve during the run
        public bool lTrees = true;
        // only the L-system plants: every founding plant is a bush or a tree on the mainland, grown from a genome (no old
        // bushes, nut trees, thorn scrub, island plants or kelp); seeds take their parent's kind, so none come back.
        // Needs lTrees.
        public bool onlyTrees = true;
        // food niches (SimKernel.FoodEff, -simNiches): what a plant's fruit takes to eat matters more. Reaching too high for
        // low fruit costs more and less windfall drops; thorny plants (thorn scrub founds on dry ground) are richer but
        // need a shell or a trunk; woody (hard) fruit is richer but needs grip, horns or blunt tips to crack. Thorns also
        // spare a plant browsers' damage. So different bodies do best on different plants.
        public bool niches;
        // trees' pipe model share (TreeModel.pipeArea) for tests (-simPipeArea); below 0 the model's own (1/3). A run made
        // with another value regrows its trees slightly differently in the viewer, which always uses the model's own
        public double pipeArea = -1;
        // fire (SimRun.Fire.cs): wildfires lightning starts (a strike tries every fireEvery ticks on average; it takes in
        // dry weather where there is enough to burn) and volcanoes on the highest peaks, each erupting about every
        // eruptEvery ticks. Animals sense it (inputs 53, 54) and it hurts them, burns plants and nests.
        public bool fire = true;
        public double fireEvery = 1500;
        public int volcanoes = 3;
        public double eruptEvery = 9000;
        // the star and the air (LeafLight, set on the main menu): the light at the ground decides which leaf colour
        // grows best. leafLight is how much: a plant at the worst hue grows (1 - leafLight) as fast as one at the best
        // (0 = leaf colour is neutral, as before). leafFounders: founding plants start near the best hue for their
        // latitude (each kind keeps its own shade), as if they had long lived under this star.
        public StarType star = StarType.G;
        public double n2 = 0.78, o2 = 0.21, co2 = 4.2e-4, ch4 = 1.9e-6;      // partial pressures, bar
        public double leafLight = 0.3;
        public bool leafFounders = true;
        // plant cover (the main menu's slider): the plant slots for the whole planet, as a share of SimKernel.NB_BASE
        // (4,800). The plants were sparse everywhere at 1: the slots ran out long before the land was full.
        public double plantCover = 1.0;
        // the climate's lasting rainfall (SimRun.Rain): wet tropics, dry belts at about 25 degrees, rain shadows behind
        // the ranges, drier far inland. Plants grow by it, and where it is dry they take root less often and stand further
        // apart (savannah, then desert); grass, fuel and fire follow. Off: the weather averages the same rain everywhere,
        // and only being far from fresh water makes a place dry (as before).
        public bool rainMap;
        public Atmosphere Air => new Atmosphere { n2 = n2, o2 = o2, co2 = co2, ch4 = ch4 };
    }

    /// <summary>What the sim added since a viewer last looked (live play). Everything is already in the replay's terms.</summary>
    public sealed class LiveFeed
    {
        public readonly List<Snapshot> snapshots = new List<Snapshot>();
        public readonly List<(int id, int parent, int tick)> births = new List<(int, int, int)>();
        public readonly List<(int id, int tick, byte cause)> deaths = new List<(int, int, byte)>();
        public readonly List<(int victim, int killer)> kills = new List<(int, int)>();
        public readonly List<StoryEvent> story = new List<StoryEvent>();
        public readonly List<KeyValuePair<int, string>> events = new List<KeyValuePair<int, string>>();
        public readonly List<(int slot, ReplayData.PlantLife life)> plants = new List<(int, ReplayData.PlantLife)>();
        public readonly List<NestRecord> nests = new List<NestRecord>();
        public readonly List<byte[]> bushTrack = new List<byte[]>();
        public readonly List<(sbyte[] frame, short[] surf, List<ReplayData.DamP> dams, sbyte[] still, float[] rivers)> water =
            new List<(sbyte[], short[], List<ReplayData.DamP>, sbyte[], float[])>();
        /// <summary>The water worked out again mid-epoch after the player reshaped the land (SimRun.Terra): it replaces the
        /// newest epoch's (no new epoch starts).</summary>
        public (sbyte[] frame, short[] surf, List<ReplayData.DamP> dams, sbyte[] still, float[] rivers)? waterRedo;
        /// <summary>Playing together: called before the feed is emptied (what the guests haven't had goes to them).</summary>
        public Action clearing;
        public void Clear()
        {
            clearing?.Invoke();
            snapshots.Clear(); births.Clear(); deaths.Clear(); kills.Clear(); story.Clear(); events.Clear(); plants.Clear(); nests.Clear(); bushTrack.Clear(); water.Clear();
            waterRedo = null;
        }
    }

    public sealed partial class SimRun : IDisposable
    {
        // ---------------------------------------------------------------- constants (sim.py)
        const int MAXN = SimKernel.MAXN, NCAR = SimKernel.NCAR, NFC = SimKernel.NFC, KMAX = SimKernel.KMAX;
        const int NS = SimKernel.NS, NI = SimKernel.NI, NH = SimKernel.NH, NO = SimKernel.NO, NWB = SimKernel.NW, NSOC = 7;
        public const double BERRY_MAX = 8.0;
        const double PLANT_SPACE = 1.8, WIND_P = 0.22, WIND_FAIL = 0.25, RUN_P = 0.16;
        const int PLANT_EVERY = 50, PLANT_MATURE = 1500, BUSH_TRACK = 500, WATER_EVERY = 5000, YOUNG = 500, REPLAY_CHUNK = 250;
        const int EV_BIRTH = 1, EV_STARVE = 2, EV_OLD = 3, EV_KILLED = 4, EV_INK = 5, EV_ALARM = 6, EV_CONFUSE = 7, EV_PACK = 8, EV_AMBUSH = 9, EV_LITTER = 10;
        const int EV_MATE = 15, EV_THIRST = 16, EV_EXPOSURE = 17, EV_POISON = 18, EV_BURN = 19;
        const int EV_NEST = 11, EV_HATCH = 12, EV_EGGS = 13, EV_NEST_LOST = 14, NNEST = SimKernel.NNEST;
        const int STORY_HATCH = StoryEvent.Hatch, STORY_RAID = StoryEvent.Raid;
        const int STORY_KILL = 4, SOC_CALL = 0, SOC_PSLOT = 2, SOC_UNBUR = 3, SOC_KIN = 6;

        public readonly SimConfig cfg;
        /// <summary>Plant slots this run (SimKernel.Plants of the config's plant cover).</summary>
        public readonly int NB;
        /// <summary>The leaf hue this run's star and air favour most at the equator (LeafLight).</summary>
        public double BestLeafHue => LeafLight.BestHue(leafTable, 0.0);
        double[] leafTable;                        // LeafLight.Table for this run's star and air (k.leafFit holds a copy)
        const double LEAF_EARTH = 0.31;            // the founders' leaf hues are Earth's (PG_DEF): their shades sit round this
        public long tick;                          // last tick simulated
        public bool Done => tick >= cfg.ticks;
        public int Alive => k.nEvOut.IsCreated ? k.nEvOut[1] : 0;   // animals alive after the last tick
        public int Population { get; private set; }
        public int TotalKills { get; private set; }
        public double Seconds => clock.Elapsed.TotalSeconds;
        public readonly PlanetWater water;
        public SimKernel k;                        // the state (NativeArrays), as step() sees it
        readonly SimRng rng, wrng;
        readonly int nwc;                          // water cells
        readonly bool[] island;
        readonly double[] cellTemp;
        readonly float[] wsd, fresh;
        int[] landCells, anyLand, lakeCells, warmWater;
        readonly int[] islandCells;
        readonly double[] bage, bspan;
        readonly double[] bpos0; readonly long[] bkind0; readonly double[] bpg0;
        long nextUid;
        readonly long[] sown = new long[4];
        readonly Dictionary<int, string> forms = new Dictionary<int, string> { { PG_WR, "MANGROVE (roots standing in water)" }, { PG_BL, "JUNGLE GIANT-LEAF" }, { PG_SC, "SUCCULENT (water-storing)" } };
        readonly HashSet<int> formSeen = new HashSet<int>();
        double pMaxLat; long frontierT = -1000000000, riverT = -1000000000, farT = -1000000000;
        readonly Dictionary<int, (int river, int k)> rmap = new Dictionary<int, (int, int)>();
        readonly Dictionary<int, List<string>> unlocks = new Dictionary<int, List<string>>();
        readonly Dictionary<string, double> milestones = new Dictionary<string, double>();
        bool firstKill;
        long animalTicks;
        readonly Stopwatch clock = new Stopwatch();

        // recorder
        readonly BinaryWriter wframes, wsurf, wstill, wrivers, btrack, births, storyF, lineage, nestsF, matingsF, convertsF;
        readonly StreamWriter evf, census;
        BinaryWriter replayF;
        int nWframes = 1, nBtrack, nBirths, storyN, replaySnaps, replayChunks, nestRecs;
        long nestsLaid, nestsHatched, nestsLost, eggsLost, hatchlings; int lastHatchId = -1; long hatchStoryT = -1000000, raidStoryT = -1000000;
        readonly HashSet<long> raidedNests = new HashSet<long>();
        readonly long[] nestsByType = new long[4];
        public readonly List<KeyValuePair<long, string>> eventLog = new List<KeyValuePair<long, string>>();
        public readonly LiveFeed feed = new LiveFeed();
        public int SnapshotCount => replaySnaps;
        /// <summary>Write the replay snapshots to disk. Live play turns this off once it has started (live runs are not
        /// saved for replay; the viewer keeps its own window of history in memory).</summary>
        public bool writeReplay = true;

        public SimRun(SimConfig c) : this(c, null, null) { }

        /// <summary>Make a run step by step, yielding the name of each step before it runs (live play draws a loader
        /// between them); done gets the run at the end. The same run as the constructor makes.</summary>
        public static IEnumerable<string> Create(SimConfig c, Action<SimRun> done)
        {
            var r = new SimRng(c.seed);
            var w = PlanetWater.Unbuilt();
            foreach (var step in w.Build(r)) yield return step;
            yield return "Mapping shores and water depth";
            w.PrimeField();
            yield return "Laying out the rivers and lakes";
            w.PrimeStill(); w.PrimeRivers();
            yield return "Sowing plants and placing the first animals";
            done(new SimRun(c, r, w));
        }

        /// <summary>The planet for a run, step by step (step gets each step's name before it runs): everything but the
        /// plants and animals. Safe on a worker thread while PlanetWater.OnMain hands its jobs to the main thread.</summary>
        /// <remarks>made gets the planet before it's built, so a viewer can watch its sketch (PlanetWater.sketch) as it forms.</remarks>
        public static (SimRng rng, PlanetWater water) MakeWorld(SimConfig c, Action<string> step, Action<PlanetWater> made = null)
        {
            var r = new SimRng(c.seed);
            var w = PlanetWater.Unbuilt();
            made?.Invoke(w);
            foreach (var s in w.Build(r)) step(s);
            step("Mapping shores and water depth");
            w.PrimeField();
            step("Laying out the rivers and lakes");
            w.PrimeStill(); w.PrimeRivers();
            return (r, w);
        }

        /// <summary>The run on a planet made by MakeWorld (main thread): plants, animals, the recorder.</summary>
        public static SimRun FromWorld(SimConfig c, SimRng r, PlanetWater w) => new SimRun(c, r, w);

        SimRun(SimConfig c, SimRng rngIn, PlanetWater waterIn)
        {
            cfg = c;
            NB = SimKernel.Plants(c.plantCover);
            Directory.CreateDirectory(c.outDir);
            rng = rngIn ?? new SimRng(c.seed);
            wrng = new SimRng(c.seed + 7777);                 // the streams' own dice (don't disturb the animals')

            // ---------------------------------------------------------------- the planet's water and land
            water = waterIn ?? new PlanetWater(rng);
            if (c.lifeSeed != 0) rng = new SimRng(c.lifeSeed * 1000003 + c.seed);   // same world, other lives
            nwc = water.nc;
            water.Field(out wsd, out var wnear, out var wsurf0, out fresh, out _);
            island = water.island;
            var P = Allocator.Persistent;
            k = new SimKernel();
            k.nb = NB; k.rainOn = c.rainMap;
            k.wsd = new NativeArray<float>(wsd, P); k.wnear = new NativeArray<float>(wnear, P); k.fresh = new NativeArray<float>(fresh, P);
            ShapeVolcanoes();                                   // (fire: the volcanoes are part of the land, before it is recorded)
            landHash = HashLand(water.E);                       // (SimRun.Save)
            k.elev = new NativeArray<double>(water.E, P); k.grad = new NativeArray<double>(water.G, P);
            WriteFloats(Path.Combine(c.outDir, "elevation.bin"), water.E);
            wsurf = new BinaryWriter(Out(Path.Combine(c.outDir, "water_surf.bin"))); WriteShorts(wsurf, PlanetWater.QuantizeSurf(wsurf0));
            wframes = new BinaryWriter(Out(Path.Combine(c.outDir, "water_frames.bin"))); WriteSbytes(wframes, PlanetWater.Quantize(wsd));
            // the viewer draws rivers as ribbons along their lines, and the lake / sea surface over standing water only
            wstill = new BinaryWriter(Out(Path.Combine(c.outDir, "water_still.bin"))); WriteSbytes(wstill, PlanetWater.Quantize(water.StillSd()));
            wrivers = new BinaryWriter(Out(Path.Combine(c.outDir, "water_rivers.bin"))); WriteRiverLines(wrivers, water.RiverLines());
            var wphase = new double[6]; for (int i = 0; i < 6; i++) wphase[i] = rng.Uniform(0, 2 * Math.PI);    // this planet's weather pattern
            k.clim = new Climate { wdirs = new NativeArray<double>(WEATHER_DIRS, P), wfreq = new NativeArray<double>(WEATHER_FREQ, P),
                                   wspeed = new NativeArray<double>(WEATHER_SPEED, P), phase = new NativeArray<double>(wphase, P),
                                   warm = AirEffects.Warmth(cfg.Air) };
            k.o2Rel = AirEffects.O2Rel(cfg.Air); k.co2Grow = AirEffects.CO2Growth(cfg.Air);    // before anyone is founded (their upkeep) or a plant grows
            fireMul = AirEffects.FireFactor(cfg.Air); fireDamp = AirEffects.FireDamp(cfg.Air);
            // how warm each water cell is on average (a spring day): keeps the founders and their plants out of the ice
            cellTemp = new double[nwc];
            var CW = water.C;
            for (int i = 0; i < nwc; i++) cellTemp[i] = SimPlanet.Temperature(k.clim, CW[i * 3], CW[i * 3 + 1], CW[i * 3 + 2], 0, 0.5, water.E[i]);
            BuildRain();                                        // the climate's lasting rainfall (SimRun.Rain; with rainMap)
            RefreshCellSets();
            var isl = new List<int>(); for (int i = 0; i < nwc; i++) if (island[i] && wsd[i] < -3.0) isl.Add(i);
            islandCells = isl.ToArray();

            // ---------------------------------------------------------------- plants
            AllocPlants(P);
            AllocBrowse(P);                                  // leaves and grass (SimRun.Browse)
            bool onlyTrees = c.onlyTrees && c.lTrees;
            var centres = new List<double[]>(); for (int i = 0; i < (onlyTrees ? FOUNDER_GROVES : 34); i++) centres.Add(RainOn ? CellPointWet(anyLand) : CellPoint(anyLand));
            // the founding plants scale with the plant cover (the slots), and with the rain map settle by the climate's room
            int b = 0, tries = 0;
            founderType = new int[NB];
            var placedF = new List<(double x, double y, double z, double r, bool bush)>();
            while (b < NB)
            {
                double[] p; double f; int kind;
                if (onlyTrees)
                {
                    // founders spread over all the habitable land: some anywhere, the rest in many loose groves
                    if (rng.Random() < FOUNDER_SCATTER) p = RainOn ? CellPointWet(anyLand) : CellPoint(anyLand);
                    else
                    {
                        var c0 = centres[rng.Integers(centres.Count)];
                        SimPlanet.OffsetPoint(c0[0], c0[1], c0[2], rng.Normal(0, 24), rng.Normal(0, 24), out double x, out double y, out double z);
                        p = new[] { x, y, z };
                    }
                    if (!PlantOk(K_TREE, p)) continue;
                    if (RainOn && rng.Random() > Math.Max(0.05, Room(WCell(p)))) continue;   // a grove thins out into dry country
                    // bushes and trees (small or jungle, more often jungle where it's warm), all grown from L-system genomes
                    int type = rng.Random() < 0.45 ? 0 : rng.Random() < (cellTemp[WCell(p)] > 0.6 ? 0.5 : 0.15) ? 2 : 1;
                    // room for its crown: clear of the others by their crown sizes (a bush may stand under a tree's edge)
                    double r = FOUNDER_CROWN[type];
                    bool crowded = false;
                    if (++tries < 400000)
                        foreach (var q in placedF)
                        {
                            double need = (q.bush || type == 0 ? 0.35 : 0.55) * (r + q.r);
                            if (Math.Abs(q.x - p[0]) < need && Math.Abs(q.y - p[1]) < need && Math.Abs(q.z - p[2]) < need &&
                                SimPlanet.Dist3(q.x, q.y, q.z, p[0], p[1], p[2]) < need) { crowded = true; break; }
                        }
                    if (crowded) continue;
                    placedF.Add((p[0], p[1], p[2], r, type == 0));
                    // by the water: small trees are willows, and every other bush a large-leaved plant (monsteras where it
                    // is hot, ferns elsewhere)
                    bool damp = fresh[WCell(p)] > WILLOW_WATER;
                    founderType[b] = damp && type == 1 ? 3 : damp && type == 0 && b % 2 == 0 ? (cellTemp[WCell(p)] > 0.6 ? 5 : 4) : type;
                    if (type == 0) { kind = K_BUSH; f = rng.Uniform(0.5, 1.5); }
                    else { kind = K_TREE; f = rng.Uniform(0.5, 1.5) * 2.0; }
                }
                else if (b < 120 && islandCells.Length > 0) { p = CellPoint(islandCells); f = 2.0; kind = K_ISLAND; }
                else if (b < 280 && lakeCells.Length > 0) { p = CellPoint(lakeCells); f = 1.5; kind = K_KELP; }
                else
                {
                    var c0 = centres[rng.Integers(centres.Count)];
                    SimPlanet.OffsetPoint(c0[0], c0[1], c0[2], rng.Normal(0, 18), rng.Normal(0, 18), out double x, out double y, out double z);
                    p = new[] { x, y, z }; f = rng.Uniform(0.5, 1.5);
                    if (!PlantOk(K_BUSH, p)) continue;
                    if (RainOn && rng.Random() > Math.Max(0.05, Room(WCell(p)))) continue;
                    double r = rng.Random();
                    if (fresh[WCell(p)] < -32.0 && rng.Random() < 0.5) { kind = K_THORN; f *= 1.3; }
                    else if (r < 0.28) { kind = K_TREE; f *= 2.0; }
                    else if (r < 0.48) { kind = K_NUT; f *= 1.8; }
                    else kind = K_BUSH;
                }
                for (int q = 0; q < 3; q++) k.bpos[b * 3 + q] = p[q];
                k.bfert[b] = f; k.bkind[b] = kind; b++;
            }
            bpos0 = k.bpos.ToArray(); bkind0 = k.bkind.ToArray();
            for (b = 0; b < NB; b++)
            {
                k.belev[b] = water.E[WCell(b)]; k.bgrow[b] = -1.0; k.berries[b] = BERRY_MAX / 2; k.bvig[b] = 1.0; k.bfallow[b] = 0;
                int kind = (int)k.bkind[b];
                for (int g = 0; g < NPG; g++) k.bpg[b * NPG + g] = PG_DEF[kind, g] + rng.Normal() * PG_SD[g] * 0.6;
                k.bpg[b * NPG + PG_CO] = PG_DEF[kind, PG_CO] + rng.Uniform(-0.1, 0.15);
                k.bpg[b * NPG + PG_TX] = 0.0;
                if (cfg.toxins && (kind == K_BUSH || kind == K_TREE) && rng.Random() < cfg.toxinShare)
                {   // a toxic founder: poisonous fruit in the warning colour
                    k.bpg[b * NPG + PG_TX] = rng.Uniform(0.6, 1.0);
                    k.bpg[b * NPG + PG_FH] = TOX_HUE + rng.Normal() * 0.03;
                }
                for (int g = 0; g < NPG; g++) k.bpg[b * NPG + g] = Math.Min(PG_HI[g], Math.Max(PG_LO[g], k.bpg[b * NPG + g]));
                if (cfg.leafFounders && cfg.leafLight > 0.0)
                {   // long settled under this star: its kind's shade moved onto the best hue for its latitude (no dice drawn: same runs otherwise)
                    double h = k.bpg[b * NPG + PG_LH] + LeafLight.BestHue(leafTable, k.bpos[b * 3 + 2] / SimPlanet.R) - LEAF_EARTH;
                    k.bpg[b * NPG + PG_LH] = h - Math.Floor(h);
                }
            }
            TreesFound();
            bpg0 = k.bpg.ToArray();
            bage = new double[NB]; bspan = new double[NB];
            var bpgM = k.bpg.ToArray();
            for (b = 0; b < NB; b++)
            {
                PlantCosts(bpgM, b * NPG, (int)k.bkind[b], out double mul, out double val);
                k.bmul[b] = mul; k.bval[b] = val; k.bclim[b] = 0.5;
                TreeMul(b);
                Habitat(b);
                k.bfh[b] = FruitReach(b); k.bhard[b] = FruitHard(b); LeafOf(b, true);
                bspan[b] = Lifespan(k.bpg[b * NPG + PG_H]);
                k.buid[b] = b;
            }
            for (b = 0; b < NB; b++) bage[b] = rng.Uniform(0, bspan[b]);                     // staggered: they don't all die at once
            nextUid = NB;
            k.nbr = new NativeArray<int>(SimPlanet.NeighbourTable(NFC, KMAX), P);            // neighbourhoods on the cube map
            BuildBgrid();
            births = new BinaryWriter(Out(Path.Combine(c.outDir, "plant_births.bin")));
            btrack = new BinaryWriter(Out(Path.Combine(c.outDir, "bush_track.bin")));
            pMaxLat = 0; for (b = 0; b < NB; b++) if (k.bkind[b] != K_KELP) pMaxLat = Math.Max(pMaxLat, Math.Abs(k.bpos[b * 3 + 2]) / SimPlanet.R);
            BuildRiverMap();

            // ---------------------------------------------------------------- animals
            AllocAnimals(P);
            k.AllocTiles(P);
            InitFire(P);
            foreach (var item in c.unlock.Split(','))
            {
                if (item.Length == 0) continue;
                var kv = item.Split(':'); int t = int.Parse(kv[1]);
                if (!unlocks.TryGetValue(t, out var l)) unlocks[t] = l = new List<string>();
                l.Add(kv[0]);
                k.unlock_mask[G[kv[0]]] = 0;
            }
            int nPred = (int)Math.Round(c.start * Math.Min(1.0, Math.Max(0.0, c.predators)));
            int nScav = (int)Math.Round(c.start * Math.Min(1.0, Math.Max(0.0, c.scavengers)));
            int nSwim = (int)Math.Round(c.start * Math.Min(1.0, Math.Max(0.0, c.swimmers)));
            // founding pockets (SimConfig.foundPockets): land founders start in small groups of one kind (5-10), each on a
            // patch with plants to eat and apart from the others, instead of spread evenly at one density everywhere
            var pockets = new List<double[]>(); double[] pocketAt = null; int pocketLeft = 0, pocketKind = -1;
            // the founding species (FounderSpecies.cs): each pocket of grazers or hunters is one of them, taken in turn
            var spOf = new[] { new List<int>(), new List<int>() }; var spNext = new int[2]; int pocketSp = -1;
            if (FounderSpeciesOn) for (int s = 0; s < FounderSpecies.Kind.Length; s++) spOf[FounderSpecies.Kind[s]].Add(s);
            CustomPlan(c.start - nPred - nScav - nSwim, nPred, nScav, nSwim);
            for (int i = 0; i < c.start; i++)
            {
                int kind = i >= c.start - nPred ? 1 : i >= c.start - nPred - nScav ? 2 : i >= c.start - nPred - nScav - nSwim ? 3 : 0;
                double[] at = null;
                bool newPocket = false;
                if (c.foundPockets && kind != 3 && landCells.Length > 0)
                {
                    if (pocketLeft <= 0 || kind != pocketKind)
                    {
                        pocketAt = PocketCentre(pockets); pockets.Add(pocketAt);
                        pocketLeft = rng.Integers(POCKET_MIN, POCKET_MAX + 1); pocketKind = kind; newPocket = true;
                    }
                    at = PocketMember(pocketAt); pocketLeft--;
                }
                foundSpecies = -1;
                bool custom = CustomTurn(kind, newPocket, c.foundPockets && kind != 3 && landCells.Length > 0);
                if (!custom && (kind == 0 || kind == 1) && spOf[kind].Count > 0)
                {
                    if (newPocket || !c.foundPockets || pocketSp < 0 || FounderSpecies.Kind[pocketSp] != kind)
                        pocketSp = spOf[kind][spNext[kind]++ % spOf[kind].Count];
                    foundSpecies = pocketSp;
                }
                Found(i, true, kind == 1, kind, at);
                if (custom) { ApplyCustom(i, c.custom); customIds.Add(k.ids[i]); }
            }
            foundSpecies = -1;
            k.rng.Seed((uint)(c.lifeSeed != 0 ? c.lifeSeed * 7919 + c.seed : c.seed));
            k.gestTicks = c.gestation; k.youngWeak = c.youngWeak; k.nestScale = c.nesting; k.birthChoice = c.birthChoice;
            k.parB = c.parallel && c.parallelInteract && c.birthChoice;
            k.mateEvery = c.mateEvery > 0 ? c.mateEvery : 1;
            k.eyes = c.eyes; k.fovea = c.fovea; k.nbrSense = c.nbrSense; k.alignConfuse = c.alignConfuse; k.halfSense = c.halfSense;
            k.prSeed = (ulong)(c.lifeSeed != 0 ? c.lifeSeed * 7919L + c.seed : c.seed) * 0x9E3779B97F4A7C15UL + 12345UL;
            k.niches = c.niches; k.preyNonKin = c.preyNonKin; k.mimicImmune = c.mimicImmune; k.shapeMating = c.shapeMating; k.crowdN = c.crowdN; k.crowdMut = c.crowdMut; k.kinCap = c.kinCap; k.kinCapR = c.kinCapR; k.kinStress = c.kinStress; k.kinCount = c.kinCount; k.satiation = c.satiation; k.meatSmell = c.meatSmell; k.meatBreed = c.meatBreed; k.meatStore = c.meatStore; k.meatValue = c.meatValue; k.mating = c.mating; k.scavenge = c.scavenge; k.siteFid = c.siteFidelity; k.homeRange = c.homeRange; k.mateSite = c.mateSite; k.toxOn = c.toxins; k.toxHarm = c.toxinHarm; k.leafSel = Math.Max(0.0, Math.Min(1.0, c.leafLight)); k.skinBite = c.skinBite; k.learnOn = c.learning; k.keepIO = c.imitation || c.learning; k.seeDiet = c.seeDiet; k.learnBase = c.learnBaseline; k.learnMeals = c.learnMeals; k.learnFear = c.learnFear; k.learnUpkeep = c.learnUpkeep;

            // ---------------------------------------------------------------- recorder
            storyF = new BinaryWriter(Out(Path.Combine(c.outDir, "story.bin")));
            nestsF = new BinaryWriter(Out(Path.Combine(c.outDir, "nests.bin")));
            lineage = new BinaryWriter(Out(Path.Combine(c.outDir, "lineage.bin")));
            matingsF = new BinaryWriter(Out(Path.Combine(c.outDir, "matings.bin")));     // int32 tick, id, mate id (RunPrepare: species)
            convertsF = new BinaryWriter(Out(Path.Combine(c.outDir, "converts.bin")));   // int32 tick, id: plant eaters turned hunter (SimRun.Revive)
            File.WriteAllText(Path.Combine(c.outDir, "lineage_genes.txt"), NG.ToString(CultureInfo.InvariantCulture));   // record size (RunPrepare)
            evf = new StreamWriter(Out(Path.Combine(c.outDir, "events.log")));
            census = new StreamWriter(Out(Path.Combine(c.outDir, "census.csv")));
            var head = new List<string> { "tick", "pop", "berries", "on_island", "in_water", "kills_so_far", "meat_on_ground", "meat_eaten_so_far" };
            foreach (var g in GENES) head.Add("mean_" + g);
            head.AddRange(KINDS); head.Add("plants_dead");
            foreach (var pk in PLANT_KINDS) head.Add("food_" + pk);
            head.AddRange(new[] { "calling", "mean_group", "young_with_parent", "story_events", "mean_temp", "polar_share", "tropical_share", "mean_lat_abs", "mean_elev", "highland_share" });
            for (int g = 0; g < NPG; g++) if (g != PG_LH && g != PG_FH) head.Add("plant_" + PG_NAMES[g]);
            head.AddRange(new[] { "plants_alive", "plant_max_lat", "plant_polar", "seeds_in_guts" });
            for (int m = 0; m < 4; m++) head.Add("sown_" + MODE_NAMES[m]);
            foreach (var pk in PLANT_KINDS) head.Add("alive_" + pk);
            head.AddRange(new[] { "pregnant", "nests_now", "eggs_now", "nests_laid", "nests_hatched", "nests_lost", "eggs_lost", "hatchlings",
                                  "laid_den", "laid_spawn", "laid_mound", "laid_high", "egg_layers", "egg_layer_meat", "tox_eaten", "tox_poison", "toxic_plants", "warn_hue_plants", "warn_hue_toxic", "learn_meals", "learn_bad_meals", "imitations", "imitations_parent", "pain_lessons", "alarm_lessons", "stored", "store_eaten", "store_food",
                                  "grp_align", "nb_front", "nb_side", "nb_back", "aligned_runners", "herd_share", "biggest_kind", "crowd_boosted",
                                  "fire_cells", "fire_burnt", "wildfires", "eruptions", "fire_deaths", "plants_burnt", "nests_burnt", "food_thorny", "food_hard", "food_plant", "leaf_fit", "leaf_hue_x", "leaf_hue_y" });
            census.WriteLine(string.Join(",", head));
            foreach (var kd in KINDS) milestones[kd] = 0;
            if (c.replayEvery > 0) Directory.CreateDirectory(Path.Combine(c.outDir, "replay"));
            Population = c.start;
            WriteRunInfo();
            Event(FormattableString.Invariant($"WORLD LIGHT: {LeafLight.Name(c.star)} star ({LeafLight.Temperature(c.star):0} K), air {c.Air}, best leaf hue {LeafLight.BestHue(leafTable, 0):0.00} at the equator, selection {c.leafLight:0.00}"));
            clock.Start();
        }

        // ---------------------------------------------------------------- allocation
        void AllocPlants(Allocator P)
        {
            k.bpos = new NativeArray<double>(NB * 3, P); k.berries = new NativeArray<double>(NB, P); k.bfert = new NativeArray<double>(NB, P);
            k.bkind = new NativeArray<long>(NB, P); k.bvig = new NativeArray<double>(NB, P); k.bfallow = new NativeArray<long>(NB, P);
            k.belev = new NativeArray<double>(NB, P); k.bgrow = new NativeArray<double>(NB, P); k.bfh = new NativeArray<double>(NB, P); k.bhard = new NativeArray<double>(NB, P); k.bpg = new NativeArray<double>(NB * NPG, P);
            k.bmul = new NativeArray<double>(NB, P); k.bval = new NativeArray<double>(NB, P); k.bclim = new NativeArray<double>(NB, P);
            k.buid = new NativeArray<long>(NB, P); k.bdry = new NativeArray<double>(NB, P); k.bnearw = new NativeArray<double>(NB, P); k.bwet = new NativeArray<double>(NB, P);
            k.food_kind = new NativeArray<double>(PLANT_KINDS.Length, P);
            leafTable = LeafLight.Table(cfg.star, cfg.Air);
            k.leafFit = new NativeArray<double>(leafTable, P);
            k.bgrid_head = new NativeArray<long>(SimKernel.NCELL, P); k.bgrid_next = new NativeArray<long>(NB, P);
        }

        void AllocAnimals(Allocator P)
        {
            int N = MAXN;
            k.alive = new NativeArray<bool>(N, P); k.flying = new NativeArray<bool>(N, P); k.burrowed = new NativeArray<bool>(N, P);
            k.pos = new NativeArray<double>(N * 3, P); k.hdir = new NativeArray<double>(N * 3, P); k.energy = new NativeArray<double>(N, P);
            k.genes = new NativeArray<double>(N * NG, P); k.brain = new NativeArray<float>(N * NWB, P); k.gbrain = new NativeArray<float>(N * NWB, P);
            k.grp = new NativeArray<float>(N * 4, P);
            k.scanI = new NativeArray<int>(N * SimKernel.SCI, P); k.scanD = new NativeArray<double>(N * SimKernel.SCD, P);
            k.toxTaken = new NativeArray<double>(N, P);
            k.ctrlUse = new NativeArray<double>(SimKernel.CU_LEN, P);
            k.tgtIn = new NativeArray<float>(N * NI, P); k.tgtB = new NativeArray<long>(N, P); k.tgtU = new NativeArray<long>(N, P); k.tgtUsed = new NativeArray<bool>(N, P); k.mealAvg = new NativeArray<double>(N, P);
            k.callCol = new NativeArray<float>(N * 3, P); k.scratchIn = new NativeArray<float>(NI, P); k.callOk = new NativeArray<bool>(N, P);
            k.callT = new NativeArray<long>(N, P); k.painT = new NativeArray<long>(N, P); k.lessonFrom = new NativeArray<long>(N, P); k.lessonT = new NativeArray<long>(N, P); k.heard = new NativeArray<int>(N, P);
            for (int q = 0; q < N; q++) { k.heard[q] = -1; k.lessonFrom[q] = -1; k.painT[q] = -100000; }
            for (int q = 0; q < N; q++) { k.tgtB[q] = -1; k.tgtUsed[q] = true; }
            k.ethIn = new NativeArray<float>(N * NI, P); k.ethOut = new NativeArray<float>(N * NO, P); k.ethX = new NativeArray<float>(N * SimKernel.ETH_X, P); k.stats = new NativeArray<double>(N * NS, P);
            k.age = new NativeArray<long>(N, P); k.ids = new NativeArray<long>(N, P); k.parent = new NativeArray<long>(N, P); k.kills = new NativeArray<long>(N, P);
            for (int i = 0; i < N; i++) k.parent[i] = -1;
            k.unlock_mask = new NativeArray<long>(NG, P); for (int i = 0; i < NG; i++) k.unlock_mask[i] = 1;
            k.next_id = new NativeArray<long>(1, P); k.ev_buf = new NativeArray<long>(N * 3 * 3, P);
            k.grid_head = new NativeArray<long>(SimKernel.NCELL, P); k.grid_next = new NativeArray<long>(N, P);
            k.cpos = new NativeArray<double>(NCAR * 3, P); k.cmeat = new NativeArray<double>(NCAR, P); k.car_next = new NativeArray<long>(1, P);
            k.cgrid_head = new NativeArray<long>(SimKernel.NCELL, P); k.cgrid_next = new NativeArray<long>(NCAR, P);
            k.meat_eaten = new NativeArray<double>(1, P);
            k.dead_tick = new NativeArray<long>(N, P); for (int i = 0; i < N; i++) k.dead_tick[i] = -1;
            k.poison = new NativeArray<double>(N, P); k.last_spd = new NativeArray<double>(N, P);
            k.jump_cd = new NativeArray<long>(N, P); k.hop = new NativeArray<long>(N, P); k.ink_cd = new NativeArray<long>(N, P);
            k.blind = new NativeArray<long>(N, P); k.ink_flash = new NativeArray<long>(N, P); k.act = new NativeArray<long>(N, P); k.still = new NativeArray<long>(N, P);
            k.hyd = new NativeArray<double>(N, P); for (int i = 0; i < N; i++) k.hyd[i] = 1.0;
            k.soc = new NativeArray<long>(N * NSOC, P); for (int i = 0; i < N; i++) { k.soc[i * NSOC + SOC_PSLOT] = -1; k.soc[i * NSOC + SOC_UNBUR] = 100000; }
            k.glob = new NativeArray<long>(6, P);
            k.acell = new NativeArray<long>(N, P); k.tstat = new NativeArray<double>(N, P);
            k.gut = new NativeArray<long>(N * 3, P); for (int i = 0; i < N * 3; i++) k.gut[i] = -1;
            k.seedbuf = new NativeArray<double>(4096 * 5, P);
            k.grow0 = new NativeArray<double>(N, P); k.pregE = new NativeArray<double>(N, P); k.pregK = new NativeArray<double>(N, P);
            k.preg = new NativeArray<long>(N, P); k.pregN = new NativeArray<long>(N, P);
            k.nestOf = new NativeArray<long>(N, P); for (int i = 0; i < N; i++) { k.nestOf[i] = -1; k.grow0[i] = 1.0; }
            k.npos = new NativeArray<double>(NNEST * 3, P); k.negg = new NativeArray<double>(NNEST, P); k.ntime = new NativeArray<double>(NNEST, P);
            k.ntemp = new NativeArray<double>(NNEST, P); k.ngenes = new NativeArray<double>(NNEST * NG, P); k.nbrain = new NativeArray<float>(NNEST * NWB, P);
            k.nowner = new NativeArray<long>(NNEST, P); k.nslot = new NativeArray<long>(NNEST, P); k.ntype = new NativeArray<long>(NNEST, P);
            k.neggs = new NativeArray<long>(NNEST, P); k.nplant = new NativeArray<long>(NNEST, P); k.nuid = new NativeArray<long>(NNEST, P);
            k.nstall = new NativeArray<long>(NNEST, P); k.ngrid_head = new NativeArray<long>(SimKernel.NCELL, P); k.ngrid_next = new NativeArray<long>(NNEST, P);
            k.nest_next = new NativeArray<long>(1, P);
            // the player's game (EvoPossession): mates, rally calls, home
            k.mateGenes = new NativeArray<double>(N * NG, P); k.pregMate = new NativeArray<bool>(N, P);
            k.pregMateId = new NativeArray<long>(N, P);
            k.homeBound = new NativeArray<bool>(N, P); k.rally = new NativeArray<long>(N, P);
            k.tribeOf = new NativeArray<int>(N, P); k.tribeMode = new NativeArray<int>(SimKernel.NTRIBE * 2, P);      // the modes, then whom each is raiding (FOE_AT)
            k.tribeHome = new NativeArray<double>(SimKernel.TRIBE_HOME_LEN, P);
            k.tribeStolen = new NativeArray<double>(SimKernel.NTRIBE * 2 + 2, P);      // food raided, then the war dead (WAR_DEAD_AT; the player last), then the player's loot (LOOT_PLAYER)
            k.intake = new NativeArray<double>(N, P);
            k.plankS = new NativeArray<double>(nwc, P); k.plankT = new NativeArray<long>(nwc, P);
            for (int c = 0; c < nwc; c++) k.plankT[c] = -1;                // full everywhere to start
            k.filtTake = new NativeArray<double>(N, P); k.filtCell = new NativeArray<int>(N, P);
            k.plankG = new NativeArray<double>(2, P); k.plankG[0] = 1.0;
            k.mateBrain = new NativeArray<float>(N * NWB, P); k.mateWait = new NativeArray<long>(N, P);
            k.cborn = new NativeArray<long>(NCAR, P); k.xstat = new NativeArray<double>(SimKernel.NX, P);   // [10] fruit carried for stores, [11] eaten from stores; [12] plant food from thorny plants (x thorns), [13] from hard fruit (x hardness), [14] all plant food; [15] grass, [16] leaves, [17] fruit
            k.crowd = new NativeArray<int>(SimKernel.CROWD_BOOSTED + 1, P);
            k.carry = new NativeArray<double>(N, P); k.storePos = new NativeArray<double>(SimKernel.NSTORE * 3, P);
            k.storeFood = new NativeArray<double>(SimKernel.NSTORE, P); k.storeCol = new NativeArray<double>(SimKernel.NSTORE * 3, P);
            k.storeEaten = new NativeArray<double>(SimKernel.NSTORE, P);
            k.storeMeat = new NativeArray<byte>(SimKernel.NSTORE, P); k.campAt = new NativeArray<double>(SimKernel.NCAMP * 3, P); k.campPts = new NativeArray<double>(SimKernel.NCAMPPTS, P);
            k.storeKeep = Math.Pow(0.5, 1.0 / SimKernel.STORE_HALF); k.storeKeepLarder = Math.Pow(0.5, 1.0 / (SimKernel.STORE_HALF * SimKernel.LARDER_KEEP)); k.storeKeepGranary = Math.Pow(0.5, 1.0 / (SimKernel.STORE_HALF * SimKernel.GRANARY_KEEP));
            k.site = new NativeArray<double>(N * 3, P);
            // constant tables
            var pi = new long[PARTS.Length]; var pm = new double[PARTS.Length]; var pu = new double[PARTS.Length];
            for (int q = 0; q < PARTS.Length; q++) { pi[q] = G[PARTS[q].name]; pm[q] = PARTS[q].mass; pu[q] = PARTS[q].upkeep; }
            k.partIdx = new NativeArray<long>(pi, P); k.partMass = new NativeArray<double>(pm, P); k.partUpkeep = new NativeArray<double>(pu, P);
            k.lo = new NativeArray<double>(LO, P); k.hi = new NativeArray<double>(HI, P);
            k.isPart = new NativeArray<long>(IS_PART, P); k.isColour = new NativeArray<long>(IS_COLOUR, P);
            k.isMirror = new NativeArray<long>(IS_MIRROR, P); k.isChain = new NativeArray<long>(IS_CHAIN, P);
            k.held = new NativeArray<double>(N, P); k.drain = new NativeArray<double>(N * SimKernel.DR, P);
            k.rng = new MtRng { mt = new NativeArray<uint>(624, P), meta = new NativeArray<int>(2, P), gauss = new NativeArray<double>(1, P) };
            // scratch
            k.aaA = new NativeArray<int>(N, P); k.adA = new NativeArray<double>(N, P); k.attA = new NativeArray<double>(N, P); k.pdA = new NativeArray<double>(N, P);
            k.hasParA = new NativeArray<bool>(N, P); k.alarmA = new NativeArray<bool>(N, P); k.seedA = new NativeArray<bool>(N, P); k.newborn = new NativeArray<bool>(N, P);
            k.pos0 = new NativeArray<double>(N * 3, P); k.hdir0 = new NativeArray<double>(N * 3, P); k.ls0 = new NativeArray<double>(N, P);
            k.bur0 = new NativeArray<bool>(N, P); k.call0 = new NativeArray<long>(N, P); k.nEvOut = new NativeArray<int>(2, P);
            k.eatCell = new NativeArray<int>(N, P); k.eatB = new NativeArray<int>(N * SimKernel.EATK, P); k.eatBn = new NativeArray<int>(N, P);
            k.ccell = new NativeArray<int>(NCAR, P);
            k.snapBuf = new NativeArray<byte>(SimKernel.SnapshotBytes(N), P);
        }

        public void Dispose()
        {
            try { Settle(); } catch (Exception e) { UnityEngine.Debug.LogWarning("[EvoSim] tick at dispose: " + e.Message); }
            try { SettleWater(); } catch (Exception e) { UnityEngine.Debug.LogWarning("[EvoSim] water epoch at dispose: " + e.Message); }
            object boxed = k;
            foreach (var f in typeof(SimKernel).GetFields())
            {
                var v = f.GetValue(boxed);
                if (v is IDisposable d && IsCreated(v)) d.Dispose();
            }
            k.clim.wdirs.Dispose(); k.clim.wfreq.Dispose(); k.clim.wspeed.Dispose(); k.clim.phase.Dispose();
            k.rng.mt.Dispose(); k.rng.meta.Dispose(); k.rng.gauss.Dispose();
            water.Dispose();
            DisposeImitation(); MirrorDispose();
            foreach (var s in new IDisposable[] { wframes, wsurf, wstill, wrivers, btrack, births, storyF, lineage, nestsF, evf, census, replayF, brainLog, ethLog, matingsF, convertsF, treeF, fireF }) s?.Dispose();
        }
        static bool IsCreated(object v) => (bool)(v.GetType().GetProperty("IsCreated")?.GetValue(v) ?? false);

        // ---------------------------------------------------------------- helpers
        int WCell(double[] p) => SimPlanet.CellOf(p[0], p[1], p[2], PlanetWater.NW);
        int WCell(int b) => SimPlanet.CellOf(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], PlanetWater.NW);

        void RefreshCellSets()
        {
            var l = new List<int>(); var a = new List<int>(); var w = new List<int>(); var ww = new List<int>();
            for (int i = 0; i < nwc; i++)
            {
                if (wsd[i] < -3.0 && !island[i] && cellTemp[i] > 0.35 && cellTemp[i] < 0.95) l.Add(i);
                if (wsd[i] < -3.0 && !island[i] && cellTemp[i] > 0.2) a.Add(i);
                if (wsd[i] > 3.0) w.Add(i);                                   // open water (not the narrow streams)
                if (wsd[i] > 3.0 && water.ocean[i] && cellTemp[i] > 0.45 && cellTemp[i] < 0.95) ww.Add(i);   // mild open sea: water dwellers start
                                                                  // here (lakes shift with the water epochs and stranded them on land)
            }
            landCells = l.ToArray(); anyLand = a.ToArray(); lakeCells = w.ToArray(); warmWater = ww.ToArray();
        }

        double[] CellPoint(int[] cs)
        {
            int c = cs[rng.Integers(cs.Length)];
            SimPlanet.OffsetPoint(water.C[c * 3], water.C[c * 3 + 1], water.C[c * 3 + 2], rng.Uniform(-1, 1), rng.Uniform(-1, 1), out double x, out double y, out double z);
            return new[] { x, y, z };
        }

        /// <summary>wet: the wetroot gene, which lets land plants stand in the shallows (and kelp go deeper).</summary>
        bool PlantOk(int kind, double[] p, double cold = 0.0, double wet = 0.0)
        {
            int c = WCell(p); double d = wsd[c]; bool isl = island[c];
            if (kind == K_KELP) return d > 3.0 && water.E[c] > -8.0 - 8.0 * wet;
            double shore = -1.5 + 4.0 * wet;
            if (kind == K_ISLAND) return isl && d < shore;
            if (isl || d > shore || cellTemp[c] < 0.15 - 0.3 * cold) return false;
            return kind == K_THORN ? fresh[c] < -32.0 : true;
        }

        // tall plants live longer (up to 3 units' worth: a jungle giant isn't immortal)
        double Lifespan(double h) => SpanOf(rng.Uniform(6000, 12000), h);
        static double SpanOf(double roll, double h) => roll * (1 + 0.3 * (Math.Min(h, 3.0) - 0.6));

        /// <summary>How high plant b's fruit hangs (SimKernel.bfh): an L-tree's own (TreeForest.Grown.FruitReach), else its height.</summary>
        double FruitReach(int b) => trees?[b] != null ? trees[b].FruitReach * (bsize != null ? bsize[b] : 1.0) : k.bpg[b * NPG + PG_H];
        /// <summary>How hard plant b's fruit is to open (SimKernel.bhard, 0..1): an L-tree's woody fruit (TreeForest.Grown.FruitHard);
        /// the old nut trees count as hard; else 0.</summary>
        double FruitHard(int b) => trees?[b] != null ? trees[b].FruitHard : k.bkind[b] == K_NUT ? 1.0 : 0.0;

        void Habitat(int b)
        {
            int c = WCell(b);
            k.bdry[b] = Dry(c);
            k.bnearw[b] = Math.Min(1.0, Math.Max(0.0, 1.0 + wsd[c] / 12.0));
            k.bwet[b] = RainOn ? rainMean[c] : 0.5;
        }

        void BuildBgrid()
        {
            for (int c = 0; c < SimKernel.NCELL; c++) k.bgrid_head[c] = -1;
            for (int b = 0; b < NB; b++)
            {
                int c = SimPlanet.CellOf(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], NFC);
                k.bgrid_next[b] = k.bgrid_head[c]; k.bgrid_head[c] = b;
            }
        }

        // the rivers as the map was built (the water moves on ahead of the epoch: see StartWater)
        readonly List<double[]> riverPts = new List<double[]>();
        void BuildRiverMap()
        {
            rmap.Clear(); riverPts.Clear();
            for (int si = 0; si < water.rivers.Count; si++)
            {
                var pts = (double[])water.rivers[si].pts.Clone(); riverPts.Add(pts);
                for (int q = 0; q < pts.Length / 3; q++)
                {
                    int c = SimPlanet.CellOf(pts[q * 3], pts[q * 3 + 1], pts[q * 3 + 2], PlanetWater.NW);
                    if (!rmap.ContainsKey(c)) rmap[c] = (si, q);
                }
            }
        }

        /// <summary>A seed dropped near a river may fall in: carried downstream, it washes up on a bank.</summary>
        bool FloatDown(double[] p, out double[] q, out double travel)
        {
            q = null; travel = 0;
            for (int t = 0; t < 10; t++)
            {
                SimPlanet.OffsetPoint(p[0], p[1], p[2], rng.Normal(0, 3.5), rng.Normal(0, 3.5), out double x, out double y, out double z);
                if (!rmap.TryGetValue(SimPlanet.CellOf(x, y, z, PlanetWater.NW), out var hit)) continue;
                var pts = riverPts[hit.river]; int n = pts.Length / 3;
                int k2 = Math.Min(n - 1, hit.k + rng.Integers(20, 260));
                if (k2 <= hit.k + 5) return false;
                for (int i = hit.k; i < k2; i++)
                {
                    double a = pts[i * 3 + 3] - pts[i * 3], b = pts[i * 3 + 4] - pts[i * 3 + 1], c = pts[i * 3 + 5] - pts[i * 3 + 2];
                    travel += Math.Sqrt(a * a + b * b + c * c);
                }
                SimPlanet.OffsetPoint(pts[k2 * 3], pts[k2 * 3 + 1], pts[k2 * 3 + 2], rng.Normal(0, 3.0), rng.Normal(0, 3.0), out x, out y, out z);
                q = new[] { x, y, z };
                return true;
            }
            return false;
        }

        static byte[] QGenes(double[] g, int o)
        {
            var q = new byte[NPG];
            for (int i = 0; i < NPG; i++) q[i] = (byte)Math.Min(255, Math.Max(0, Math.Round((g[o + i] - PG_LO[i]) / (PG_HI[i] - PG_LO[i]) * 255)));
            return q;
        }

        /// <summary>The player's home clears its ground (EvoPossession): land plants within this die when it's made, and no
        /// seed takes root there while it stands. The viewer keeps the same circle bare (EvoPlants.clearings).</summary>
        public const double HOME_CLEAR = 7.0;

        /// <summary>Colonies' clearings (live play, from the viewer's EvoColonies): sim position and radius. Plants inside die
        /// and no seed takes root there. Headless runs have no viewer, so no colony clearings.</summary>
        readonly List<(double x, double y, double z, double r)> clearings = new List<(double, double, double, double)>();

        public void SetClearings(List<(double x, double y, double z, double r)> sites)
        {
            if (mirror) return;
            clearings.Clear(); clearings.AddRange(sites);
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0 || k.bkind[b] == K_KELP) continue;
                foreach (var c in clearings)
                    if (SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], c.x, c.y, c.z) < c.r)
                    { k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 1; break; }
            }
        }

        bool InClearing(double[] p)
        {
            foreach (var c in clearings) if (SimPlanet.Dist3(p[0], p[1], p[2], c.x, c.y, c.z) < c.r) return true;
            return false;
        }

        /// <summary>Kill the land plants within HOME_CLEAR of a new home (their slots free at once). Returns how many.</summary>
        public int ClearForHome(double x, double y, double z)
        {
            int n = 0;
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0 || k.bkind[b] == K_KELP) continue;
                if (SimPlanet.Dist3(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], x, y, z) >= HOME_CLEAR) continue;
                k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 1; n++;
            }
            return n;
        }

        /// <summary>A seed taking root, waiting for its tree to grow (FinishSprouts). Its genes, the dice it rolled and its
        /// place are already set; what depends on the grown tree (height, thorns, wind, fruit, lifespan) comes after.</summary>
        struct Sprout { public int b, mode, kind; public double[] g, p; public TreeGenome tg; public double spanRoll; }
        readonly List<Sprout> sprouts = new List<Sprout>();

        /// <summary>A seed takes root in slot b. Everything but the tree's growth happens now, in seed order (the same
        /// dice in the same order as ever); the trees of a whole plant tick then grow side by side (FinishSprouts).</summary>
        void Establish(int b, int par, double[] p, int mode)
        {
            var g = new double[NPG];
            for (int i = 0; i < NPG; i++) g[i] = k.bpg[par * NPG + i];
            var mut = new bool[NPG]; for (int i = 0; i < NPG; i++) mut[i] = rng.Random() < PG_MUT;
            for (int i = 0; i < NPG; i++) if (mut[i]) g[i] += rng.Normal() * PG_SD[i];
            g[PG_LH] = ((g[PG_LH] % 1.0) + 1.0) % 1.0; g[PG_FH] = ((g[PG_FH] % 1.0) + 1.0) % 1.0;        // colours wrap round the hue circle
            for (int i = 0; i < NPG; i++) if (i != PG_LH && i != PG_FH) g[i] = Math.Min(PG_HI[i], Math.Max(PG_LO[i], g[i]));
            if (!cfg.toxins) g[PG_TX] = 0.0;
            int kind = (int)k.bkind[par];
            var tg = TreeSeed(b, par);
            for (int i = 0; i < NPG; i++) k.bpg[b * NPG + i] = g[i];          // (the tree's own genes once it has grown)
            k.bkind[b] = kind;
            for (int q = 0; q < 3; q++) k.bpos[b * 3 + q] = p[q];
            k.belev[b] = water.E[WCell(p)]; k.bgrow[b] = -1.0;
            Habitat(b);
            k.bfert[b] = KIND_FERT[kind] * rng.Uniform(0.75, 1.25);
            if (bsize != null) bsize[b] = SPROUT;                              // a new sprout: it grows in (GrowSaplings)
            double spanRoll = rng.Uniform(6000, 12000);                        // its lifespan's dice (Lifespan), scaled by height later
            bage[b] = 0; k.buid[b] = nextUid++;
            k.bfallow[b] = 0; k.bvig[b] = 0.6; k.berries[b] = 0.0;
            nBirths++; sown[mode]++;
            sprouts.Add(new Sprout { b = b, mode = mode, kind = kind, g = g, p = p, tg = tg, spanRoll = spanRoll });
        }

        /// <summary>Grow the trees of this plant tick's sprouts (in parallel: each tree grows from its genome alone), then
        /// finish each sprout in the order it took root: the tree's genes, costs, fruit, lifespan, and the records.</summary>
        void FinishSprouts()
        {
            if (sprouts.Count == 0) return;
            var grown = new TreeForest.Grown[sprouts.Count];
            System.Threading.Tasks.Parallel.For(0, sprouts.Count, i =>
            {
                var tg = sprouts[i].tg;
                if (tg != null) grown[i] = new TreeForest.Grown(tg, tmodel);
            });
            for (int i = 0; i < sprouts.Count; i++)
            {
                var sp = sprouts[i]; int b = sp.b; var g = sp.g;
                if (sp.tg != null) { trees[b] = grown[i]; ApplyTree(b, g); treeBirths++; }
                for (int q = 0; q < NPG; q++) k.bpg[b * NPG + q] = g[q];
                PlantCosts(g, 0, sp.kind, out double mul, out double val); k.bmul[b] = mul; k.bval[b] = val;
                if (sp.tg != null) TreeMul(b);
                k.bfh[b] = FruitReach(b); k.bhard[b] = FruitHard(b); k.bleaf[b * 3] = 0.0; LeafOf(b, false);     // a sprout grows its leaves in
                bspan[b] = SpanOf(sp.spanRoll, g[PG_H]);
                var p = sp.p;
                births.Write((int)tick); births.Write((short)b); births.Write((byte)sp.mode); births.Write((byte)sp.kind);
                births.Write((float)p[0]); births.Write((float)p[1]); births.Write((float)p[2]); births.Write(QGenes(g, 0));
                if (sp.tg != null) WriteTree(tick, b, sp.tg);
                if (cfg.live)
                    feed.plants.Add((b, new ReplayData.PlantLife { tick = (int)tick, kind = (byte)sp.kind, mode = (byte)sp.mode, g = QGenes(g, 0), tree = sp.tg,
                                                                   p = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)p[0], (float)p[1], (float)p[2])) }));
            }
            sprouts.Clear();
        }

        struct Seed { public double[] p; public int par, mode; public double dist; }

        void PlantTick()
        {
            long tf = SimProf.Now;
            if (trees != null && tick % Trees.TreeForest.LightEvery == 0) ForestLight();
            SimProf.Lap(SimProf.FOREST, ref tf);
            for (int b = 0; b < NB; b++) if (k.bfallow[b] == 0) bage[b] += PLANT_EVERY;
            long tp = SimProf.Now;
            GrowSaplings();
            SimProf.Lap(SimProf.P_GROW, ref tp);
            for (int b = 0; b < NB; b++)
                if (k.bfallow[b] == 0 && bage[b] > bspan[b]) { k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 400; }   // old age: the gap soon fills
            var seeds = new List<Seed>();
            // seeds dropped by animals (the parent must still be alive: its slot may have been reused)
            int ns = (int)k.glob[4];
            for (int s = 0; s < ns; s++)
            {
                int par = (int)k.seedbuf[s * 5 + 3];
                if (par >= 0 && par < NB && k.buid[par] == (long)k.seedbuf[s * 5 + 4] && k.bfallow[par] == 0)
                {
                    var p = new[] { k.seedbuf[s * 5], k.seedbuf[s * 5 + 1], k.seedbuf[s * 5 + 2] };
                    seeds.Add(new Seed { p = p, par = par, mode = M_ANIMAL, dist = SimPlanet.Dist3(p[0], p[1], p[2], k.bpos[par * 3], k.bpos[par * 3 + 1], k.bpos[par * 3 + 2]) });
                }
            }
            k.glob[4] = 0;
            var mature = new bool[NB]; var vg = new double[NB];
            for (int b = 0; b < NB; b++)
            {
                mature[b] = k.bfallow[b] == 0 && bage[b] > PLANT_MATURE && k.bgrow[b] > 0.05 && (bsize == null || bsize[b] >= 0.9);
                vg[b] = k.bvig[b] * Math.Min(1.0, Math.Max(k.bgrow[b], 0.0));
            }
            // wind (kelp: drifting in the current)
            var windRoll = new double[NB]; for (int b = 0; b < NB; b++) windRoll[b] = rng.Random();
            for (int b = 0; b < NB; b++)
            {
                if (!(mature[b] && windRoll[b] < WIND_P * k.bpg[b * NPG + PG_WI] * vg[b])) continue;
                double w_ = k.bpg[b * NPG + PG_WI], h = k.bpg[b * NPG + PG_H];
                var bp = new[] { k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2] };
                if (k.bkind[b] != K_KELP && fresh[WCell(bp)] > -6 && rng.Random() < 0.5)
                    if (FloatDown(bp, out var q, out double travel)) { seeds.Add(new Seed { p = q, par = b, mode = M_RIVER, dist = travel }); continue; }
                double d = rng.Exponential(4.0 + 24.0 * w_ * (0.6 + 0.4 * Math.Min(h, 3.0))), an = rng.Uniform(0, 2 * Math.PI);
                SimPlanet.OffsetPoint(bp[0], bp[1], bp[2], d * Math.Cos(an), d * Math.Sin(an), out double x, out double y, out double z);
                seeds.Add(new Seed { p = new[] { x, y, z }, par = b, mode = M_WIND, dist = d });
            }
            // runners: a new plant right beside the old one
            var runRoll = new double[NB]; for (int b = 0; b < NB; b++) runRoll[b] = rng.Random();
            for (int b = 0; b < NB; b++)
            {
                if (!(mature[b] && runRoll[b] < RUN_P * k.bpg[b * NPG + PG_RU] * vg[b])) continue;
                double d = rng.Uniform(PLANT_SPACE + 0.1, PLANT_SPACE + 1.4), an = rng.Uniform(0, 2 * Math.PI);
                SimPlanet.OffsetPoint(k.bpos[b * 3], k.bpos[b * 3 + 1], k.bpos[b * 3 + 2], d * Math.Cos(an), d * Math.Sin(an), out double x, out double y, out double z);
                seeds.Add(new Seed { p = new[] { x, y, z }, par = b, mode = M_RUNNER, dist = d });
            }
            // seeds take root in free slots of their own kind, wherever there is room and they can grow
            var free = new Dictionary<int, List<int>>();
            for (int b = 0; b < NB; b++)
                if (k.bfallow[b] < 0)
                {
                    int kd = (int)k.bkind[b];
                    if (!free.TryGetValue(kd, out var l)) free[kd] = l = new List<int>();
                    l.Add(b);
                }
            SimProf.Lap(SimProf.P_SEEDS, ref tp);
            if (free.Count == 0 || seeds.Count == 0) return;
            var placed = new List<double[]>();
            foreach (int si in rng.Permutation(seeds.Count))
            {
                var sd = seeds[si];
                if (sd.mode == M_WIND && rng.Random() < WIND_FAIL) continue;          // a light wind seed often dries out
                int kd = (int)k.bkind[sd.par];
                if (!free.TryGetValue(kd, out var fl) || fl.Count == 0) continue;
                if (!PlantOk(kd, sd.p, k.bpg[sd.par * NPG + PG_CO], k.bpg[sd.par * NPG + PG_WR])) continue;
                double space = PLANT_SPACE * (1.0 - 0.4 * k.bpg[sd.par * NPG + PG_BL]);  // big-leaved plants crowd together
                if (RainOn && kd != K_KELP)
                {   // the climate's room: in dry country few seeds take root, and they stand further apart
                    double room = Room(WCell(sd.p));
                    if (rng.Random() > RootChance(room)) continue;
                    space *= SpaceMul(room);
                }
                if (AnyPlantNear(sd.p, space)) continue;
                if (k.homeOn && SimPlanet.Dist3(sd.p[0], sd.p[1], sd.p[2], k.homeX, k.homeY, k.homeZ) < HOME_CLEAR) continue;   // the home's cleared ground
                if (clearings.Count > 0 && InClearing(sd.p)) continue;                                                       // a colony's
                bool crowd = false;
                foreach (var q in placed) if (SimPlanet.Dist3(sd.p[0], sd.p[1], sd.p[2], q[0], q[1], q[2]) < space) { crowd = true; break; }
                if (crowd) continue;
                int b = fl[fl.Count - 1]; fl.RemoveAt(fl.Count - 1);
                Establish(b, sd.par, sd.p, sd.mode);
                placed.Add(sd.p);
                double lat = Math.Abs(sd.p[2]) / SimPlanet.R;
                foreach (var f in forms)
                    if (!formSeen.Contains(f.Key) && k.bpg[b * NPG + f.Key] > 0.6 && !(f.Key == PG_SC && kd == K_THORN))
                    {
                        formSeen.Add(f.Key);
                        Story(14, b, sd.mode, sd.p, f.Key);
                        Event($"NEW PLANT FORM: the first {f.Value} {PLANT_KINDS[kd]}");
                    }
                if (kd != K_KELP && lat > pMaxLat + 0.01 && tick > 20000)
                {
                    pMaxLat = lat;
                    if (tick - frontierT > 1500)
                    {
                        frontierT = tick;
                        Story(11, b, sd.mode, sd.p, (int)(lat * 1000));
                        Event(FormattableString.Invariant($"PLANT FRONTIER: a {PLANT_KINDS[kd]} takes root at latitude {Math.Asin(Math.Min(1, lat)) * 180 / Math.PI:0} ({MODE_NAMES[sd.mode]} seed, cold {k.bpg[b * NPG + PG_CO]:0.00})"));
                    }
                }
                else if (sd.mode == M_RIVER && sd.dist > 80 && tick - riverT > 2500) { riverT = tick; Story(12, b, sd.mode, sd.p, (int)sd.dist); }
                else if (sd.mode == M_ANIMAL && sd.dist > 90 && tick - farT > 2500) { farT = tick; Story(13, b, sd.mode, sd.p, (int)sd.dist); }
            }
            FinishSprouts();
            SimProf.Lap(SimProf.P_ESTABLISH, ref tp);
            SimProf.established += placed.Count;
            if (placed.Count > 0) BuildBgrid();
            SimProf.Lap(SimProf.P_GRID, ref tp);
        }

        const int POCKET_MIN = 5, POCKET_MAX = 10;
        const double POCKET_R = 3.0;          // spread of a pocket around its centre (sd)
        const double POCKET_FOOD_R = 12.0;    // plants counted around a candidate centre
        const double POCKET_APART = 14.0;     // a new pocket's centre keeps this far from the others' (relaxed if it can't)

        /// <summary>A founding pocket's centre: of a few candidate land points clear of the other pockets, the one with the
        /// most plants about it (so every pocket starts beside food).</summary>
        double[] PocketCentre(List<double[]> others)
        {
            double[] best = null; int bestN = -1;
            for (int t = 0; t < 40 && (t < 8 || best == null); t++)
            {
                var p = CellPoint(landCells);
                bool near = false;
                if (t < 30)
                    foreach (var o in others)
                        if (SimPlanet.Dist3(o[0], o[1], o[2], p[0], p[1], p[2]) < POCKET_APART) { near = true; break; }
                if (near) continue;
                int n = NearPlants(p, POCKET_FOOD_R);
                if (n > bestN) { bestN = n; best = p; }
            }
            return best ?? CellPoint(landCells);
        }

        /// <summary>A founder's spot in a pocket: near its centre, on dry ground (else the centre itself).</summary>
        double[] PocketMember(double[] c)
        {
            for (int t = 0; t < 10; t++)
            {
                SimPlanet.OffsetPoint(c[0], c[1], c[2], rng.Normal(0, POCKET_R), rng.Normal(0, POCKET_R), out double x, out double y, out double z);
                var p = new[] { x, y, z };
                if (wsd[WCell(p)] < -3.0) return p;
            }
            return new[] { c[0], c[1], c[2] };
        }

        /// <summary>NearPlants(p, r) &gt; 0, the same answer sooner: the rings from the centre out, stopping at the first plant
        /// (the rain map's wide spacing in dry country searches up to 15 x 15 cells).</summary>
        bool AnyPlantNear(double[] p, double r)
        {
            int cn = SimPlanet.CellOf(p[0], p[1], p[2], NFC);
            int ring = RainOn ? Math.Min(KMAX, Math.Max(1, (int)Math.Ceiling(r / 9.0))) : 1;
            for (int d = 0; d <= ring; d++)
                for (int ox = -d; ox <= d; ox++)
                    for (int oy = -d; oy <= d; oy++)
                    {
                        if (Math.Max(Math.Abs(ox), Math.Abs(oy)) != d) continue;      // this ring's cells only
                        int c = k.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        long b = c >= 0 ? k.bgrid_head[c] : -1;
                        while (b >= 0)
                        {
                            int bi = (int)b;
                            if (k.bfallow[bi] == 0 && SimPlanet.Dist3(k.bpos[bi * 3], k.bpos[bi * 3 + 1], k.bpos[bi * 3 + 2], p[0], p[1], p[2]) < r) return true;
                            b = k.bgrid_next[bi];
                        }
                    }
            return false;
        }

        int NearPlants(double[] p, double r)
        {
            int cn = SimPlanet.CellOf(p[0], p[1], p[2], NFC), n = 0;
            // the rings of plant-grid cells (about 9 m across) the radius needs: one for the usual spacing, more for the
            // wide spacing of dry country (rain map)
            int ring = RainOn ? Math.Min(KMAX, Math.Max(1, (int)Math.Ceiling(r / 9.0))) : 1;   // without it: exactly as before
            for (int ox = -ring; ox <= ring; ox++)
                for (int oy = -ring; oy <= ring; oy++)
                {
                    int c = k.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                    long b = c >= 0 ? k.bgrid_head[c] : -1;
                    while (b >= 0)
                    {
                        int bi = (int)b;
                        if (k.bfallow[bi] == 0 && SimPlanet.Dist3(k.bpos[bi * 3], k.bpos[bi * 3 + 1], k.bpos[bi * 3 + 2], p[0], p[1], p[2]) < r) n++;
                        b = k.bgrid_next[bi];
                    }
                }
            return n;
        }

        /// <summary>A starting animal (or a reseeded one) in slot i: the same 4-legged, 2-eyed plant eater, a random colour
        /// and a random brain nudged to walk forward and steer at food and water. predator: a founding hunter instead
        /// (see <see cref="FoundPredator"/>).</summary>
        /// <summary>A starting (or reseeded) animal. kind: 0 the plain grazer, 1 a hunter, 2 a scavenger, 3 a water dweller
        /// (started in open water); -1 from predator.</summary>
        void Found(int i, bool initial, bool predator = false, int kind = -1, double[] at = null)
        {
            if (kind < 0) kind = predator ? 1 : 0;
            k.alive[i] = true;
            var p = at != null ? at : kind == 3 && warmWater != null && warmWater.Length > 0 ? CellPoint(warmWater) : CellPoint(landCells);
            for (int q = 0; q < 3; q++) { k.pos[i * 3 + q] = p[q]; k.site[i * 3 + q] = p[q]; }     // a founder's site: where it starts
            for (int q = 0; q < 3; q++) k.hdir[i * 3 + q] = rng.Normal();
            SimPlanet.Tangent(k.pos, k.hdir, i);
            k.energy[i] = 30;
            k.grow0[i] = 1.0; k.preg[i] = 0; k.pregE[i] = 0; k.nestOf[i] = -1; k.carry[i] = 0;
            for (int g = 0; g < NG; g++) k.genes[i * NG + g] = START[g];
            k.genes[i * NG + G_SHAPE_W] = Math.Clamp(cfg.shapeWidth0, LO[G_SHAPE_W], HI[G_SHAPE_W]);
            for (int g = 12; g < 15; g++) k.genes[i * NG + g] = rng.Uniform(0, 1);
            if (cfg.birthChoice) k.genes[i * NG + 46] = rng.Uniform(0.2, 0.8);   // founders split between live birth and eggs; selection decides
            int o = i * NWB;
            for (int q = 0; q < NWB; q++) k.brain[o + q] = (float)(rng.Normal(0, 0.8));
            if (NH != 8) for (int q = NI * NH; q < NWB; q++) k.brain[o + q] = (float)(k.brain[o + q] * (Math.Sqrt(8.0 / NH)));   // same output spread as 8 hidden
            if (initial)
            {
                for (int h = 0; h < NH; h++) k.brain[o + NI * NH + h * NO] = (float)(k.brain[o + NI * NH + h * NO] * (0.25));          // weak turning: founders walk fairly straight
                // hidden 1 is the steering neuron: it should answer only to directions (food, animal, water, family, ...)
                var dirs = cfg.eyes ? new HashSet<int> { 2, 3, 4, 5, 6, 7, 8, 9, 12, 16, 14, 15, 18, 19, 21, 22, 24, 25, 26, 27, 29, 30, 31, 32 }
                                    : new HashSet<int> { 2, 3, 5, 6, 14, 15, 16, 17, 18, 19, 21, 22, 24, 25, 26, 27, 29, 30, 31, 32 };
                for (int q = 0; q < NI; q++) if (!dirs.Contains(q)) k.brain[o + q * NH + 1] = (float)(k.brain[o + q * NH + 1] * (0.1));
                k.brain[o + 0 * NH + 0] = (float)(k.brain[o + 0 * NH + 0] + (1.5));              // bias -> hidden 0
                k.brain[o + NI * NH + 0 * NO + 1] = (float)(k.brain[o + NI * NH + 0 * NO + 1] + (1.5));    // hidden 0 -> speed
                k.brain[o + NI * NH + 1 * NO + 0] = (float)(k.brain[o + NI * NH + 1 * NO + 0] + (1.5));    // hidden 1 -> turn
                k.brain[o + NI * NH + 0 * NO + 3] = (float)(k.brain[o + NI * NH + 0 * NO + 3] - (2.0));    // don't try to fly at first
                k.brain[o + 15 * NH + 1] = (float)(k.brain[o + 15 * NH + 1] + (1.5));             // water left/right -> hidden 1: head for water
                k.brain[o + 27 * NH + 1] = (float)(k.brain[o + 27 * NH + 1] + (1.2));             // food scent left/right: follow your nose to food (carcasses too, for meat eaters)
                k.brain[o + 32 * NH + 1] = (float)(k.brain[o + 32 * NH + 1] + (1.0));             // own nest left/right: a weak pull home while it has eggs
                k.brain[o + NI * NH + 0 * NO + 4] = (float)(k.brain[o + NI * NH + 0 * NO + 4] - (1.5));    // don't call at first
                if (kind == 1) FoundPredator(i, o);
                else if (kind == 2) FoundScavenger(i, o);
                else if (kind == 3) FoundSwimmer(i, o);
                else
                {
                    if (cfg.eyes) EyeSteer(o, true, 2.0);
                    else k.brain[o + 3 * NH + 1] = (float)(k.brain[o + 3 * NH + 1] + (2.0));         // berry left/right -> hidden 1
                    k.brain[o + NI * NH + 0 * NO + 2] = (float)(k.brain[o + NI * NH + 0 * NO + 2] - (2.0));    // don't attack at first
                    if (!cfg.eyes) k.brain[o + 17 * NH + 1] = (float)(k.brain[o + 17 * NH + 1] + (0.8));   // relative left/right: a weak pull toward family
                    k.brain[o + 19 * NH + 1] = (float)(k.brain[o + 19 * NH + 1] + (0.5));             // group heading: a weak urge to go the same way
                }
            }
            for (int q = 0; q < NWB; q++) k.gbrain[o + q] = k.brain[o + q];     // what its young inherit (see SimKernel.gbrain)
            // the body above is set in the old limb genes; build its limb chains from them (LimbChains), then the mating
            // signal: each founding kind shares a hue and looks for it (with a little spread)
            LimbChains.FromLegacy(k.genes, i * NG);
            double hue = kind == 1 ? 0.05 : kind == 2 ? 0.75 : kind == 3 ? 0.55 : 0.33;
            hue = (hue + rng.Normal(0, 0.02) + 1.0) % 1.0;
            k.genes[i * NG + G_SIG_HUE] = hue; k.genes[i * NG + G_PREF_HUE] = hue;
            if (initial && cfg.founderBase && (kind == 0 || kind == 1) && !cfg.eyes && FounderBase.NG <= NG && FounderBase.NI <= NI &&
                FounderBase.NH == NH && FounderBase.NO == NO)
            {   // the evolved base (FounderBase.cs): a grazer or hunter taken whole -- body, colour, mating signal and inherited brain
                // (evolved before the last inputs were added (fire, 53-54): those come in unwired)
                var gs = kind == 1 ? FounderBase.HuntersGenes : FounderBase.GrazersGenes;
                var bs = kind == 1 ? FounderBase.HuntersBrains : FounderBase.GrazersBrains;
                if (gs.Length > 0)
                {
                    int t = Math.Min(gs.Length - 1, (int)(rng.Uniform(0, 1) * gs.Length));
                    for (int g = 0; g < FounderBase.NG; g++) k.genes[i * NG + g] = gs[t][g];   // (genes added since: at their start)
                    int fin = FounderBase.NI * NH;
                    for (int q = 0; q < NI * NH; q++) k.brain[o + q] = q < fin ? bs[t][q] : 0f;
                    for (int q = 0; q < NH * NO; q++) k.brain[o + NI * NH + q] = bs[t][fin + q];
                    for (int q = 0; q < NWB; q++) k.gbrain[o + q] = k.brain[o + q];
                }
            }
            bool asSpecies = initial && foundSpecies >= 0 && FounderSpeciesOn;
            if (asSpecies)
            {   // one of the founding species (FounderSpecies.cs): its whole baked body (features, looks, colour, mating hue) and
                // the evolved brain it was baked on; each founder a little off it (colour, hue, looks)
                int s = foundSpecies;
                var gs = FounderSpecies.Genes[s];
                for (int g = 0; g < NG; g++) k.genes[i * NG + g] = gs[g];
                var bs = FounderSpecies.Kind[s] == 1 ? FounderBase.HuntersBrains : FounderBase.GrazersBrains;
                var br = bs[Math.Min(bs.Length - 1, FounderSpecies.Brain[s])];
                int fin = FounderBase.NI * NH;
                for (int q = 0; q < NI * NH; q++) k.brain[o + q] = q < fin ? br[q] : 0f;
                for (int q = 0; q < NH * NO; q++) k.brain[o + NI * NH + q] = br[fin + q];
                for (int q = 0; q < NWB; q++) k.gbrain[o + q] = k.brain[o + q];
                for (int g = 12; g < 15; g++) k.genes[i * NG + g] = Math.Min(1, Math.Max(0, gs[g] + rng.Normal(0, 0.03)));
                double sh = (gs[G_SIG_HUE] + rng.Normal(0, 0.004) + 1.0) % 1.0;   // (tight: RootFor lumps hues within 0.1)
                k.genes[i * NG + G_SIG_HUE] = sh; k.genes[i * NG + G_PREF_HUE] = sh;
            }
            if (cfg.fire) FireInstinct(o);
            if (asSpecies) FormJitter(i);
            else FoundForm(i, kind);
            DerivedManaged(i);
            kidsArr[i] = 0;
            k.ids[i] = k.next_id[0]; k.next_id[0] += 1; k.parent[i] = -1;
        }

        int foundSpecies = -1;               // the founding species the next founder is (FounderSpecies; -1 none)
        bool FounderSpeciesOn => cfg.founderSpecies && cfg.founderBase && !cfg.eyes && FounderSpecies.NG == NG && FounderBase.NI <= NI &&
                                 FounderBase.NH == NH && FounderBase.NO == NO;

        /// <summary>A founding species member's form genes: the species' baked look, each founder a little off it (+-0.1,
        /// hashed like FoundForm's so no one else's dice move).</summary>
        void FormJitter(int i)
        {
            for (int q = FORM_BASE; q < FORM_END; q++)
            {
                ulong h = unchecked(k.prSeed ^ (0x51A7UL + (ulong)k.next_id[0]) * 0xD6E8FEB86659FD93UL ^ (ulong)q * 0x9E3779B97F4A7C15UL);
                unchecked { h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32; }
                double v = k.genes[i * NG + q] + 0.2 * ((h >> 11) * (1.0 / 9007199254740992.0) - 0.5);
                k.genes[i * NG + q] = Math.Min(HI[q], Math.Max(LO[q], v));
            }
        }

        /// <summary>A founder's form genes (SimTables.FORM, looks only): each founding kind its own look for this run (a hash
        /// of the run and the kind, -0.6..0.6 per gene), each founder a little off it (+-0.1), so the kinds start apart and
        /// there is some variation for drift to work on. Hashed, not the shared dice: the form genes must not move anyone
        /// else's dice.</summary>
        void FoundForm(int i, int kind)
        {
            static double H(ulong a, ulong b, ulong c)
            {
                unchecked
                {
                    ulong h = a ^ b * 0xD6E8FEB86659FD93UL ^ c * 0x9E3779B97F4A7C15UL;
                    h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL; h ^= h >> 32;
                    return (h >> 11) * (1.0 / 9007199254740992.0);
                }
            }
            for (int q = FORM_BASE; q < FORM_END; q++)
            {
                double v = 1.8 * (H(k.prSeed, 0xF0F0UL + (ulong)kind, (ulong)q) - 0.5) + 0.25 * (H(k.prSeed, 0x51A7UL + (ulong)k.next_id[0], (ulong)q) - 0.5);
                k.genes[i * NG + q] = Math.Min(HI[q], Math.Max(LO[q], v));
            }
        }

        /// <summary>A founding hunter: bigger, a wide mouth, forward-facing eyes (longer, narrower sight), longer legs to
        /// keep up, a meat diet, and a reddish colour shared by all of them, so they read each other as kin.
        /// Only the basic body genes are set (no parts), so the hunters start as plain as the grazers.
        /// Brain: steer at carcasses it can see and at the nearest animal, and bite when it is not kin (hidden 2: on,
        /// unless the colour matches).</summary>
        void FoundPredator(int i, int o)
        {
            int gi = i * NG;
            // long legs: ~20% faster than a grazer (0.92 vs 0.76); at 1.3 they were barely faster and few chases ended in a kill
            k.genes[gi + G["size"]] = 1.3; k.genes[gi + G["mouth"]] = 1.6; k.genes[gi + G["leg_len"]] = 1.5;
            k.genes[gi + G["eye_size"]] = 1.3; k.genes[gi + G["eye_side"]] = 0.2; k.genes[gi + G["diet"]] = 0.9;
            k.genes[gi + G["fat"]] = 0.5;
            k.genes[gi + 12] = Math.Min(1, Math.Max(0, 0.85 + rng.Normal(0, 0.04)));
            k.genes[gi + 13] = Math.Min(1, Math.Max(0, 0.22 + rng.Normal(0, 0.04)));
            k.genes[gi + 14] = Math.Min(1, Math.Max(0, 0.18 + rng.Normal(0, 0.04)));
            k.energy[i] = 55;                                       // a head start: the first hunt takes a while
            if (cfg.eyes) { EyeSteer(o, true, 2.0); EyeSteer(o, false, 2.0); }
            else
            {
            k.brain[o + 3 * NH + 1] = (float)(k.brain[o + 3 * NH + 1] + (2.0));                         // food left/right -> hidden 1: for a meat eater the "food" is
                                                                    // nearly always a carcass, so scavenge whatever it can see
            k.brain[o + 6 * NH + 1] = (float)(k.brain[o + 6 * NH + 1] + (2.0));                         // animal left/right -> hidden 1: chase
            k.brain[o + 5 * NH + 1] = (float)(k.brain[o + 5 * NH + 1] * (0.3));                         // (not ahead/behind: that would only make it circle)
            }
            for (int q = 0; q < NI; q++) k.brain[o + q * NH + 2] = (float)(k.brain[o + q * NH + 2] * (0.1));
            k.brain[o + 0 * NH + 2] = (float)(k.brain[o + 0 * NH + 2] + (2.0));                         // bias -> hidden 2 (the bite neuron)
            if (!cfg.eyes) k.brain[o + 9 * NH + 2] = (float)(k.brain[o + 9 * NH + 2] - (2.6));          // ... but not kin (input 9: colour likeness; eyes: rays skip kin)
            for (int h = 0; h < NH; h++) k.brain[o + NI * NH + h * NO + 2] = (float)(k.brain[o + NI * NH + h * NO + 2] * (0.25));
            k.brain[o + NI * NH + 2 * NO + 2] = (float)(k.brain[o + NI * NH + 2 * NO + 2] + (2.5));               // hidden 2 -> attack
        }

        /// <summary>Eye rays: steer toward the side whose rays are brightest (right rays push the turn up, as the old
        /// left/right input did), w at the outer rays.</summary>
        void EyeSteer(int o, bool food, double w)
        {
            for (int r = 0; r < SimKernel.EYE_R; r++)
            {
                int q = food ? SimKernel.EyeFoodSlot(r) : SimKernel.EyeAnimSlot(r);
                k.brain[o + q * NH + 1] = (float)(k.brain[o + q * NH + 1] + (w * (r - SimKernel.EYE_R / 2) / (double)(SimKernel.EYE_R / 2)));
            }
        }

        static double Jit(SimRng r, double v) => Math.Min(1, Math.Max(0, v + r.Normal(0, 0.04)));

        /// <summary>A founding scavenger: small and cheap to run, quick on its legs, a meat diet and some fat to fast on.
        /// Antennae smell carcasses from far off (SimKernel.SCENT_ANT, with scavenging on) and a toxin-tolerant skin
        /// (poison_skin, fully tolerant at 0.6) eats rotten meat no one else can. All dusky violet (kin to each other).
        /// A carrion gut (gene carrion) gets ~1.6x from a carcass but less than half from a live bite: not worth hunting.
        /// Brain: steer at the food it sees and follow the scent of carcasses, strongly; it never chases or bites.</summary>
        void FoundScavenger(int i, int o)
        {
            int gi = i * NG;
            // small and light, so a young one is cheap: they eat well enough (food ~0.075 a tick against ~0.044 upkeep) but a
            // heavy, fat body needed ~84 energy banked to breed and few ever did (size 1.0 / fat 1.0 died out by 4k ticks)
            k.genes[gi + G["size"]] = 0.8; k.genes[gi + G["leg_len"]] = 1.0; k.genes[gi + G["mouth"]] = 1.0;
            k.genes[gi + G["eye_size"]] = 1.0; k.genes[gi + G["diet"]] = 0.85; k.genes[gi + G["fat"]] = 0.5;
            k.genes[gi + G["antennae"]] = 1.0; k.genes[gi + G["poison_skin"]] = 0.6;
            k.genes[gi + G_CARRION] = 0.8;                          // a carrion gut: far more from a carcass, little from a bite
            k.genes[gi + G["fins"]] = 0.5;                          // a wader: shoreline carcasses cost ~0.05 a tick to reach
                                                                    // without fins (it was in the water 30-40% of its time)
            // live birth: a pregnancy goes anywhere it roams. As egg-layers they could breed (energy enough ~25% of the time)
            // but rarely found a place to nest (a mound needs a plant beside it; they spend ~40% of their time in the water)
            if (cfg.birthChoice) k.genes[gi + 46] = 0.25;
            k.genes[gi + 12] = Jit(rng, 0.42); k.genes[gi + 13] = Jit(rng, 0.32); k.genes[gi + 14] = Jit(rng, 0.5);
            k.energy[i] = 50;
            if (cfg.eyes) EyeSteer(o, true, 2.0);
            else k.brain[o + 3 * NH + 1] = (float)(k.brain[o + 3 * NH + 1] + (2.0));                    // food left/right -> hidden 1: carcasses it can see
            k.brain[o + 27 * NH + 1] = (float)(k.brain[o + 27 * NH + 1] + (1.6));                        // ...and the scent of them, further off
            k.brain[o + NI * NH + 0 * NO + 2] = (float)(k.brain[o + NI * NH + 0 * NO + 2] - (2.0));               // don't attack
            if (!cfg.eyes) k.brain[o + 17 * NH + 1] = (float)(k.brain[o + 17 * NH + 1] + (0.5));         // a weak pull toward its own kind (they share finds)
            k.brain[o + 15 * NH + 1] = (float)(k.brain[o + 15 * NH + 1] - (1.0));                        // a weaker pull to the water (it paid ~0.05 a tick wading
                                                                    // after shoreline carcasses, 35-40% of its time)
        }

        /// <summary>A founding water dweller, started in open water: legless (it can't leave the water: no land speed), full
        /// fins, a long slim body that swims well, a big filter mouth that feeds while it swims, and a little plant diet for
        /// the kelp. It spawns in the water (SimKernel.NestType). All teal-blue (kin to each other).
        /// Brain: keep swimming, steer at the food it sees, never bite.</summary>
        void FoundSwimmer(int i, int o)
        {
            int gi = i * NG;
            // (first tries: filter 1.5, two eyes, cruising flat out: it starved, 97% of deaths)
            k.genes[gi + G["legs"]] = 0; k.genes[gi + G["leg_len"]] = 0.5; k.genes[gi + G["size"]] = 0.75;
            k.genes[gi + G["eyes"]] = 1; k.genes[gi + G["eye_size"]] = 0.8; k.genes[gi + G["mouth"]] = 0.8; k.genes[gi + G["diet"]] = 0.15;
            k.genes[gi + G["fins"]] = 1.0; k.genes[gi + G["filter"]] = 2.2; k.genes[gi + G["tail"]] = 0.4;
            k.genes[gi + G["fat"]] = 0.6;                           // a reserve for the lean seasons
            k.genes[gi + G["body_len"]] = 0.6;
            k.genes[gi + 12] = Jit(rng, 0.2); k.genes[gi + 13] = Jit(rng, 0.55); k.genes[gi + 14] = Jit(rng, 0.8);
            k.energy[i] = 50;
            if (cfg.eyes) EyeSteer(o, true, 2.0);
            else k.brain[o + 3 * NH + 1] = (float)(k.brain[o + 3 * NH + 1] + (2.0));                    // food left/right -> hidden 1 (kelp)
            k.brain[o + NI * NH + 0 * NO + 2] = (float)(k.brain[o + NI * NH + 0 * NO + 2] - (2.0));               // don't attack
        }

        // derived() for one slot from managed code (same maths as the kernel)
        public void DerivedManaged(int slot)
        {
            var s = k; s.tick = tick;
            new DerivedJob { s = s, slot = slot }.Run();
        }

        [Unity.Burst.BurstCompile(Unity.Burst.FloatPrecision.High, Unity.Burst.FloatMode.Strict, CompileSynchronously = true)]
        struct DerivedJob : Unity.Jobs.IJob { public SimKernel s; public int slot; public void Execute() => s.DerivedPublic(slot); }

        void Story(int type, long a, long b, double[] p, long extra = 0)
        {
            storyF.Write((int)tick); storyF.Write(type); storyF.Write((int)a); storyF.Write((int)b);
            storyF.Write((float)p[0]); storyF.Write((float)p[1]); storyF.Write((float)p[2]); storyF.Write((int)extra);
            storyN++;
            if (cfg.live)
                feed.story.Add(new StoryEvent { tick = (int)tick, type = type, a = (int)a, b = (int)b, extra = (int)extra, x = (float)p[0], y = (float)p[1],
                                                p = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)p[0], (float)p[1], (float)p[2])) });
        }
        double[] PosOf(int i) => new[] { k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2] };
        double[] NestPos(int n) => new[] { k.npos[n * 3], k.npos[n * 3 + 1], k.npos[n * 3 + 2] };
        public static readonly string[] NestNames = { "den", "spawning bed", "mound", "tree nest" };

        /// <summary>nests.bin, one 36-byte record per change to a nest: int32 tick, int32 nest id, uint8 what (0 laid, 1 an egg
        /// lost: extra 1 eaten / 2 trampled, 2 hatched: extra = how many, 3 lost: extra 1 cold / 2 dried out / 3 tree died),
        /// uint8 type (0 den, 1 spawn, 2 mound, 3 tree), uint8 eggs left, uint8 extra, float32 x y z (sim space),
        /// int32 parent id, float32 tree height (tree nests), int32 parent species colour (r g b bytes).</summary>
        void NestRec(int n, int what, long extra)
        {
            int t = (int)k.ntype[n];
            float h = t == SimKernel.N_HIGH && k.nplant[n] >= 0 ? (float)k.bpg[(int)k.nplant[n] * NPG + PG_H] : 0f;
            int col = (int)(Math.Min(1, Math.Max(0, k.ngenes[n * NG + 12])) * 255) | (int)(Math.Min(1, Math.Max(0, k.ngenes[n * NG + 13])) * 255) << 8
                    | (int)(Math.Min(1, Math.Max(0, k.ngenes[n * NG + 14])) * 255) << 16;
            var r = new NestRecord { tick = (int)tick, id = (int)k.nuid[n], what = (byte)what, type = (byte)t, eggs = (byte)Math.Max(0, Math.Min(255, k.neggs[n])),
                                     extra = (byte)Math.Max(0, Math.Min(255, extra)), x = (float)k.npos[n * 3], y = (float)k.npos[n * 3 + 1], z = (float)k.npos[n * 3 + 2],
                                     owner = (int)k.nowner[n], height = h, colour = col };
            r.Write(nestsF);
            nestRecs++;
            if (cfg.live) feed.nests.Add(r.WithUnity());
        }

        void Event(string msg)
        {
            evf.WriteLine($"t={tick,6} {msg}");
            lock (eventLog) eventLog.Add(new KeyValuePair<long, string>(tick, msg));
            if (cfg.live && !msg.Contains("nearly gone")) feed.events.Add(new KeyValuePair<int, string>((int)tick, msg));
        }

        double Gene(int i, string name) => k.genes[i * NG + G[name]];
        List<string> KindOfSlot(int i) => KindOf(n => Gene(i, n));

        readonly long[] bornAtArr = new long[MAXN];

        void WriteDeath(int i, int cause, long died)
        {
            lineage.Write((int)k.ids[i]); lineage.Write((int)k.parent[i]); lineage.Write((int)bornAtArr[i]); lineage.Write((int)died);
            lineage.Write((byte)cause); lineage.Write((int)k.kills[i]);
            for (int g = 0; g < NG; g++) lineage.Write((float)k.genes[i * NG + g]);
            if (cfg.live && cause > 0) feed.deaths.Add(((int)k.ids[i], (int)died, (byte)cause));
        }

        // ---------------------------------------------------------------- one tick
        /// <summary>Live play: called with the newborn's slot for every birth, before anything reads its genes.</summary>
        public Action<int, int> onBirth;      // (the young's slot, its mother's slot or -1 for a hatchling)

        /// <summary>A death that isn't one: the den studio remade the animal (Remake). The death animations and the
        /// survival tallies skip it.</summary>
        public const byte CAUSE_REMADE = 7;
        /// <summary>Died of fire (burnt by a wildfire or lava: SimKernel.FireHurt).</summary>
        public const byte CAUSE_FIRE = 8;

        /// <summary>Live play, the den studio: the animal in slot s is remade in a new body. It dies (CAUSE_REMADE: no
        /// carcass, nothing to see) and a new animal, counted as its young, takes the slot at once: where it stood, facing
        /// its way, grown, with its brain, its food and water, its load, its nest and any young on the way, and the limb
        /// chains of chains (SimTables order; the other genes stay its own, but for the genes listed in extra, which it
        /// takes from chains too: the studio's features). The player's control moves to it. Returns the new animal's id.</summary>
        public long Remake(int s, double[] chains, System.Collections.Generic.IReadOnlyList<int> extra = null)
        {
            if (mirror) return k.ids[s];                           // (a guest's body is the host's to change)
            Settle();
            long old = k.ids[s];
            WriteDeath(s, CAUSE_REMADE, tick);                     // the old body, as it was, for the species analysis
            int gi = s * NG;
            for (int q = 0; q < NG; q++)
                if (k.isChain[q] == 1) k.genes[gi + q] = Math.Min(k.hi[q], Math.Max(k.lo[q], chains[q]));
            if (extra != null)
                foreach (int q in extra)
                    if (q >= 0 && q < NG && k.isChain[q] != 1) k.genes[gi + q] = Math.Min(k.hi[q], Math.Max(k.lo[q], chains[q]));
            long id = k.next_id[0]; k.next_id[0] += 1;
            k.ids[s] = id; k.parent[s] = old;
            k.age[s] = YOUNG;                                      // a young adult: grown, a whole life ahead
            k.kills[s] = 0; k.poison[s] = 0.0; k.toxTaken[s] = 0.0;
            k.soc[s * NSOC + SOC_PSLOT] = -1;                      // no parent to follow
            kidsArr[s] = 0; bornAtArr[s] = tick - YOUNG; SyncBorn(s);
            for (int n = 0; n < NNEST; n++) if (k.nowner[n] == old) k.nowner[n] = id;   // its clutch is the new body's to mind
            DerivedManaged(s);                                     // stats and mirror genes from the new chains
            k.energy[s] = Math.Min(k.energy[s], k.stats[s * NS + 3]);
            if (k.ctrlOn && k.ctrlSlot == s && k.ctrlId == old) k.ctrlId = id;
            // born "YOUNG ticks ago" to match its age: drawn full grown, no newborn pop
            if (cfg.live) feed.births.Add(((int)id, (int)old, (int)(tick - YOUNG)));
            return id;
        }

        // A tick can be split (BeginTick / EndTick) so its jobs run while the game draws a frame; Settle finishes one in flight.
        // Anything that reads or writes the kernel must Settle first (Tick does; the live director does at the top of its
        // Update and OnGUI).
        JobHandle tickJobs; bool tickInFlight;
        public bool InFlight => tickInFlight;
        public void Settle() { if (tickInFlight) EndTick(); }
        public void Tick() { if (mirror) return; Settle(); BeginTick(); EndTick(); }

        public void BeginTick()
        {
            Settle();
            tick++;
            k.ramp = cfg.rampTicks > 0 ? Math.Min(cfg.rampMax, tick / (double)cfg.rampTicks) : 0.0;
            if (unlocks.TryGetValue((int)tick, out var names))
                foreach (var n in names) { k.unlock_mask[G[n]] = 1; Event($"UNLOCK {n} can now evolve"); }
            if (cfg.toxinOff > 0 && tick == cfg.toxinOff && k.toxOn) { k.toxHarm = 0.0; Event("TOXINS OFF (extinction test): violet plants stay, harmless now"); }
            k.ethNow = cfg.ethogramEvery > 0 && tick % cfg.ethogramEvery == 0;
            tickJobs = SimJobs.Begin(ref k, tick, cfg.parallel);
            tickInFlight = true;
        }

        public void EndTick()
        {
            if (!tickInFlight) return;
            tickInFlight = false;
            SimJobs.End(ref k, tickJobs, cfg.parallel);
            long t0 = SimProf.Now;
            int nEv = k.nEvOut[0];
            if (cfg.imitateOff > 0 && tick == cfg.imitateOff && cfg.imitation) { cfg.imitation = false; Event("IMITATION OFF (culture-crash test)"); }
            if (cfg.imitation && tick % IMIT_EVERY == 0) Imitate();
            SimProf.Lap(SimProf.IMITATE, ref t0);
            if ((cfg.learning || cfg.imitation) && tick % FORGET_EVERY == 0) Forget();
            SimProf.Lap(SimProf.FORGET, ref t0);
            if (k.ethNow) EthogramTick();
            SimProf.Lap(SimProf.ETHO, ref t0);
            if (tick % PLANT_EVERY == 0) PlantTick();
            SimProf.Lap(SimProf.PLANT_TICK, ref t0);
            FireTick();
            t0 = SimProf.Now;
            if (tick % BUSH_TRACK == 0)
            {
                var buf = new byte[3 * NB];
                for (int b = 0; b < NB; b++)
                {
                    buf[b] = k.bfallow[b] != 0 ? (byte)255 : (byte)Math.Min(250, Math.Max(0, k.berries[b] / BERRY_MAX * 250));
                    buf[NB + b] = (byte)Math.Min(255, Math.Max(0, k.bvig[b] * 255));
                    buf[2 * NB + b] = (byte)Math.Min(250, Math.Max(0, (bsize != null ? bsize[b] : 1.0) * 250));
                }
                btrack.Write(buf); nBtrack++;
                if (cfg.live) feed.bushTrack.Add(buf);
            }
            SimProf.Lap(SimProf.BUSH_TRACK, ref t0);
            if (cfg.waterAhead && tick % WATER_EVERY == WATER_EVERY - WATER_LEAD) StartWater();
            PumpWater();
            if (tick % WATER_EVERY == 0) WaterEpoch();
            SimProf.Lap(SimProf.WATER, ref t0);
            // what happened this tick: births, deaths, story moments
            for (int e = 0; e < nEv; e++)
            {
                int code = (int)k.ev_buf[e * 3], i = (int)k.ev_buf[e * 3 + 1], other = (int)k.ev_buf[e * 3 + 2];
                switch (code)
                {
                    case EV_BIRTH:
                        onBirth?.Invoke(i, other);               // live play: the player's design reaches its young (EvoCreatorDesign)
                        bornAtArr[i] = tick; SyncBorn(i); CountKid(i);
                        if (cfg.ethogramEvery > 0) LamarckCheck(i);
                        if (other < 0) { lastHatchId = (int)k.ids[i]; hatchlings++; }
                        if (cfg.live) feed.births.Add(((int)k.ids[i], (int)k.parent[i], (int)tick));
                        break;
                    case EV_NEST:
                        nestsLaid++; nestsByType[k.ntype[i]]++;
                        NestRec(i, 0, 0);
                        if (nestsLaid == 1) Event($"FIRST NEST: #{k.nowner[i]} lays {k.neggs[i]} eggs in a {NestNames[k.ntype[i]]}");
                        break;
                    case EV_EGGS:
                        eggsLost++;
                        NestRec(i, 1, other >= 0 ? 1 : 2);
                        if (other >= 0 && raidedNests.Add(k.nuid[i]) && tick - raidStoryT >= 40)
                        { raidStoryT = tick; Story(STORY_RAID, k.ids[other], k.nowner[i], NestPos(i), k.ntype[i]); }
                        if (k.neggs[i] <= 0) { nestsLost++; raidedNests.Remove(k.nuid[i]); }
                        break;
                    case EV_HATCH:
                        nestsHatched++;
                        NestRec(i, 2, other);
                        raidedNests.Remove(k.nuid[i]);
                        if (other >= 2 && lastHatchId >= 0 && tick - hatchStoryT >= 40)
                        { hatchStoryT = tick; Story(STORY_HATCH, lastHatchId, k.ntype[i], NestPos(i), other); }
                        break;
                    case EV_NEST_LOST:
                        nestsLost++;
                        if (other == 4) nestsBurnt++;
                        NestRec(i, 3, other);
                        raidedNests.Remove(k.nuid[i]);
                        break;
                    case EV_ALARM: case EV_LITTER: Story(code, k.ids[i], -1, PosOf(i), other); break;
                    case EV_MATE:
                        matingsF.Write((int)tick); matingsF.Write((int)k.ids[i]); matingsF.Write((int)k.ids[other]);
                        break;
                    case EV_INK: case EV_CONFUSE: case EV_PACK: case EV_AMBUSH: Story(code, k.ids[i], k.ids[other], PosOf(i)); break;
                    default:
                        // causes: 1 starved, 2 old age, 3 killed, 4 thirst, 5 heat or cold, 6 poison, (7 remade,) 8 fire
                        if (code == EV_BURN) fireDeaths++;
                        WriteDeath(i, code == EV_STARVE ? 1 : code == EV_OLD ? 2 : code == EV_THIRST ? 4 : code == EV_EXPOSURE ? 5 : code == EV_POISON ? 6 : code == EV_BURN ? CAUSE_FIRE : 3, tick);
                        if (code == EV_KILLED)
                        {
                            if (cfg.live) feed.kills.Add(((int)k.ids[i], (int)k.ids[other]));
                            TotalKills++;
                            Story(STORY_KILL, k.ids[i], k.ids[other], PosOf(i));
                            if (!firstKill)
                            {
                                firstKill = true;
                                var kd = KindOfSlot(other);
                                Event($"FIRST KILL: #{k.ids[other]} ({(kd.Count > 0 ? string.Join(", ", kd) : "plain")}) killed #{k.ids[i]}");
                            }
                        }
                        break;
                }
            }
            SimProf.Lap(SimProf.EVENTS, ref t0);
            int pop = k.nEvOut[1];                    // counted in Burst at the end of the step
            animalTicks += pop;
            if (pop < 30)
            {
                Event("RESEED population crashed");
                int done = 0;
                for (int i = 0; i < MAXN && done < 100; i++)
                {
                    if (k.alive[i]) continue;
                    Found(i, false, cfg.predators > 0 && done % Math.Max(2, (int)Math.Round(1.0 / cfg.predators)) == 1);
                    for (int q = 0; q < SimKernel.DR; q++) k.drain[i * SimKernel.DR + q] = 0;
                    k.age[i] = 0; k.hyd[i] = 1.0; k.gut[i * 3] = -1; bornAtArr[i] = tick; k.kills[i] = 0; k.poison[i] = 0; k.toxTaken[i] = 0;
                    k.hop[i] = 0; k.jump_cd[i] = 0; k.ink_cd[i] = 0; k.blind[i] = 0; k.ink_flash[i] = 0; k.act[i] = 0; k.still[i] = 0; k.burrowed[i] = false;
                    for (int q = 0; q < NSOC; q++) k.soc[i * NSOC + q] = 0;
                    k.soc[i * NSOC + SOC_PSLOT] = -1; k.soc[i * NSOC + SOC_UNBUR] = 100000;
                    done++;
                }
                pop += done;
            }
            Population = pop;
            SimProf.Lap(SimProf.RESEED, ref t0);
            ReviveTick();
            SimProf.Lap(SimProf.REVIVE, ref t0);
            if (cfg.replayEvery > 0 && tick % cfg.replayEvery == 0) ReplaySnapshot();
            SimProf.Lap(SimProf.SNAPSHOT, ref t0);
            if (tick % 200 == 0) Census();
            SimProf.Lap(SimProf.CENSUS, ref t0);
            BrainTick(nEv);
            SimProf.Lap(SimProf.BRAIN, ref t0);
            mirrorTicked?.Invoke();                    // playing together: what this tick changed, for the guests
        }

        // The water epoch is worked out ahead: WATER_LEAD ticks early the streams move on (Evolve, main thread: it is quick
        // and rolls the water's own dice) and a worker thread computes the new fields; the Burst relax jobs it needs are
        // started and finished on the main thread by PumpWater, every tick. At the epoch the result goes in -- the same
        // result, on the same tick, however long the worker took (it waits for it if need be), so runs stay reproducible.
        // Nothing else reads the moving parts of the water (rivers, lakes, dams) between the two.
        const int WATER_LEAD = 400;
        sealed class WaterNext { public float[] nw, nn, ns, nf, rl; public sbyte[] qf, qst; public short[] qs; }
        System.Threading.Tasks.Task<WaterNext> waterTask;
        int mainThreadId = -1;
        readonly System.Collections.Concurrent.ConcurrentQueue<(Func<JobHandle> start, Action finish, System.Threading.ManualResetEventSlim done, Exception[] err)> wjobQ =
            new System.Collections.Concurrent.ConcurrentQueue<(Func<JobHandle>, Action, System.Threading.ManualResetEventSlim, Exception[])>();
        readonly List<(JobHandle h, Action finish, System.Threading.ManualResetEventSlim done, Exception[] err)> wjobRun =
            new List<(JobHandle, Action, System.Threading.ManualResetEventSlim, Exception[])>();

        /// <summary>The water's fields for a snapshot of the standing water (st: taken on the sim's thread before the
        /// worker starts, so the worker never reads the lakes, ponds and holes filling as they change).</summary>
        WaterNext ComputeWater(PlanetWater.Standing st)
        {
            var r = new WaterNext();
            water.Field(out r.nw, out r.nn, out r.ns, out r.nf, out _, st);
            r.qf = PlanetWater.Quantize(r.nw); r.qs = PlanetWater.QuantizeSurf(r.ns);
            r.qst = PlanetWater.Quantize(water.StillSd(st));
            r.rl = water.RiverLines();
            return r;
        }

        void StartWater()
        {
            if (waterTask != null) return;
            SettleTerra();                  // (a refresh after the player reshaped the land reads the rivers Evolve moves)
            water.Evolve(wrng);
            HookWaterJobs();
            var st = water.TakeStanding();
            waterTask = System.Threading.Tasks.Task.Run(() => ComputeWater(st));
        }

        /// <summary>The water's Burst jobs, asked for on the worker, run from the main thread (PumpWater).</summary>
        void HookWaterJobs()
        {
            mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            water.jobHook = (start, finish) =>
            {
                if (System.Threading.Thread.CurrentThread.ManagedThreadId == mainThreadId) { start().Complete(); finish(); return; }
                var item = (start, finish, new System.Threading.ManualResetEventSlim(false), new Exception[1]);
                wjobQ.Enqueue(item);
                item.Item3.Wait();
                if (item.Item4[0] != null) throw item.Item4[0];
            };
        }

        /// <summary>Start the worker's jobs and hand back the finished ones (main thread; cheap when there are none).</summary>
        void PumpWater()
        {
            if (waterTask == null && terraTask == null) return;
            while (wjobQ.TryDequeue(out var js))
            {
                try { wjobRun.Add((js.start(), js.finish, js.done, js.err)); }
                catch (Exception ex) { js.err[0] = ex; js.done.Set(); }
            }
            for (int q = wjobRun.Count - 1; q >= 0; q--)
            {
                var rj = wjobRun[q];
                if (!rj.h.IsCompleted) continue;
                try { rj.h.Complete(); rj.finish(); } catch (Exception ex) { rj.err[0] = ex; }
                rj.done.Set();
                wjobRun.RemoveAt(q);
            }
        }

        /// <summary>The worked-out epoch, waiting for it (and keeping its jobs going) if it isn't done yet.</summary>
        WaterNext TakeWater()
        {
            SettleTerra();
            if (waterTask == null) { water.Evolve(wrng); return ComputeWater(water.TakeStanding()); }   // (not started ahead: a run that began mid-way)
            while (!waterTask.IsCompleted) { PumpWater(); System.Threading.Thread.Yield(); }
            PumpWater();
            var t = waterTask; waterTask = null; water.jobHook = null;
            if (t.IsFaulted) throw t.Exception.InnerException ?? t.Exception;
            return t.Result;
        }

        /// <summary>Let a pending epoch finish (before anything reads the water whole: the end of a run, dispose).</summary>
        void SettleWater() { SettleTerra(); if (waterTask != null) { while (!waterTask.IsCompleted) { PumpWater(); System.Threading.Thread.Yield(); } PumpWater(); } }

        void WaterEpoch()
        {
            long tw = SimProf.Now;
            var wn = TakeWater();
            SimProf.Lap(SimProf.W_FIELD, ref tw);
            ApplyWater(wn, true);
            SimProf.Lap(SimProf.W_REST, ref tw);
        }

        /// <summary>The worked-out water goes in: at an epoch (recorded, and a new epoch for the viewer), or mid-epoch after
        /// the player reshaped the land (SimRun.Terra: the newest epoch is replaced, nothing recorded).</summary>
        void ApplyWater(WaterNext wn, bool epoch)
        {
            var nw = wn.nw; var nn = wn.nn; var nf = wn.nf;
            Array.Copy(nw, wsd, nwc); Array.Copy(nf, fresh, nwc);
            k.wsd.CopyFrom(nw); k.wnear.CopyFrom(nn); k.fresh.CopyFrom(nf);
            var qf = wn.qf; var qs = wn.qs; var qst = wn.qst; var rl = wn.rl;
            if (epoch)
            {
                WriteShorts(wsurf, qs);
                WriteSbytes(wframes, qf); nWframes++;
                WriteSbytes(wstill, qst); WriteRiverLines(wrivers, rl);
            }
            if (cfg.live)
            {
                var dl = new List<ReplayData.DamP>();
                foreach (var d in water.damLog[water.damLog.Count - 1])
                    dl.Add(new ReplayData.DamP { p = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)d[0], (float)d[1], (float)d[2])),
                                                 t = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)d[3], (float)d[4], (float)d[5])), fill = (float)d[6] });
                if (epoch) feed.water.Add((qf, qs, dl, qst, rl));
                else feed.waterRedo = (qf, qs, dl, qst, rl);
            }
            RefreshCellSets();
            RefreshWet();                   // ground wetness: the rivers and lakes moved (with rainMap)
            if (cfg.fire) FuelBase();
            // land plants the water reached are washed away; kelp left high and dry by a shrinking lake dies
            var drowned = new List<int>();
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0) continue;
                double d = wsd[WCell(b)];
                if ((k.bkind[b] != K_KELP && d > -1.5 + 4.0 * k.bpg[b * NPG + PG_WR]) || (k.bkind[b] == K_KELP && d < 1.0)) drowned.Add(b);
            }
            for (int b = 0; b < NB; b++) Habitat(b);
            foreach (int b in drowned) { k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 1; }    // its slot frees at once
            BuildRiverMap();
            water.RefreshStand();           // the standing water as it now is (the lakes' new levels, ponds): the viewer follows
        }

        // replay "planet1" snapshot (layout: SimKernel.PackSnapshot), packed in Burst and written in one go
        readonly byte[] snapBytes = new byte[SimKernel.SnapshotBytes(MAXN)];

        void ReplaySnapshot()
        {
            if (!writeReplay) { replayF?.Dispose(); replayF = null; }
            else if (replaySnaps % REPLAY_CHUNK == 0)
            {
                replayF?.Dispose();
                replayF = new BinaryWriter(new BufferedStream(Out(Path.Combine(cfg.outDir, "replay", $"chunk_{replayChunks:D5}.bin")), 1 << 16));
                replayChunks++;
            }
            var s = k; s.tick = tick;
            new SnapshotJob { s = s }.Run();
            int n = k.snapBuf[4] | k.snapBuf[5] << 8 | k.snapBuf[6] << 16 | k.snapBuf[7] << 24;
            int len = SimKernel.SnapshotBytes(n);
            NativeArray<byte>.Copy(k.snapBuf, 0, snapBytes, 0, len);
            replayF?.Write(snapBytes, 0, len);          // no flush per snapshot: Flush() / Finish() flush, and live play reads from memory
            if (cfg.live)
            {
                var sn = new Snapshot { tick = (int)tick, n = n, ids = new int[n], px = new short[n], py = new short[n], pz = new short[n],
                                        heading = new byte[n], flags = new byte[n], energy = new byte[n], index = new Dictionary<int, int>(n) };
                int o = 8;
                Buffer.BlockCopy(snapBytes, o, sn.ids, 0, 4 * n); o += 4 * n;
                Buffer.BlockCopy(snapBytes, o, sn.px, 0, 2 * n); o += 2 * n;
                Buffer.BlockCopy(snapBytes, o, sn.py, 0, 2 * n); o += 2 * n;
                Buffer.BlockCopy(snapBytes, o, sn.pz, 0, 2 * n); o += 2 * n;
                Buffer.BlockCopy(snapBytes, o, sn.heading, 0, n); o += n;
                Buffer.BlockCopy(snapBytes, o, sn.flags, 0, n); o += n;
                Buffer.BlockCopy(snapBytes, o, sn.energy, 0, n);
                for (int q = 0; q < n; q++) sn.index[sn.ids[q]] = q;
                feed.snapshots.Add(sn);
            }
            replaySnaps++;
        }

        void Census()
        {
            var al = new List<int>(); for (int i = 0; i < MAXN; i++) if (k.alive[i]) al.Add(i);
            var counts = new Dictionary<string, int>(); foreach (var kd in KINDS) counts[kd] = 0;
            var meanG = new double[NG];
            int onIsland = 0, inWater = 0, calling = 0, young = 0, highland = 0, polar = 0, tropical = 0, guts = 0;
            double kin = 0, temp = 0, latSum = 0, elevSum = 0;
            foreach (int i in al)
            {
                foreach (var kd in KindOfSlot(i)) counts[kd]++;
                for (int g = 0; g < NG; g++) meanG[g] += k.genes[i * NG + g];
                int wc = SimPlanet.CellOf(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], PlanetWater.NW);
                if (island[wc]) onIsland++;
                if (wsd[wc] > 0) inWater++;
                if (k.soc[i * NSOC + SOC_CALL] > 0) calling++;
                kin += k.soc[i * NSOC + SOC_KIN];
                if (tick - bornAtArr[i] < YOUNG) young++;
                temp += k.tstat[i];
                double lat = Math.Abs(k.pos[i * 3 + 2]) / SimPlanet.R; latSum += lat;
                if (lat > 0.8) polar++; if (lat < 0.3) tropical++;
                elevSum += water.E[wc]; if (water.E[wc] > 10) highland++;
                if (k.gut[i * 3] >= 0) guts++;
            }
            int n = Math.Max(1, al.Count);
            var row = new List<string>();
            double berries = 0, meat = 0; for (int b = 0; b < NB; b++) berries += k.berries[b]; for (int c = 0; c < NCAR; c++) meat += k.cmeat[c];
            row.AddRange(new[] { tick.ToString(), al.Count.ToString(), F1(berries), onIsland.ToString(), inWater.ToString(), TotalKills.ToString(), F1(meat), F1(k.meat_eaten[0]) });
            for (int g = 0; g < NG; g++) row.Add(F3(meanG[g] / n));
            foreach (var kd in KINDS) row.Add(counts[kd].ToString());
            int dead = 0; for (int b = 0; b < NB; b++) if (k.bfallow[b] != 0) dead++;
            row.Add(dead.ToString());
            for (int q = 0; q < PLANT_KINDS.Length; q++) row.Add(F1(k.food_kind[q]));
            row.AddRange(new[] { calling.ToString(), (kin / n).ToString("0.00", CultureInfo.InvariantCulture), young.ToString(), storyN.ToString(),
                                 F3(temp / n), F3(polar / (double)n), F3(tropical / (double)n), F3(latSum / n), (elevSum / n).ToString("0.00", CultureInfo.InvariantCulture), F3(highland / (double)n) });
            double leafFitSum = 0, leafHx = 0, leafHy = 0;
            var pm = new double[NPG]; int live = 0, plantPolar = 0, landLive = 0; double maxLat = 0;
            var aliveKind = new int[PLANT_KINDS.Length];
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0) continue;
                live++; aliveKind[k.bkind[b]]++;
                for (int g = 0; g < NPG; g++) pm[g] += k.bpg[b * NPG + g];
                if (k.bkind[b] != K_KELP) { double lat = Math.Abs(k.bpos[b * 3 + 2]) / SimPlanet.R; maxLat = Math.Max(maxLat, lat); landLive++; if (lat > 0.8) plantPolar++; }
                double lh = k.bpg[b * NPG + PG_LH];        // leaf colour against the light: its mean fitness, and the mean hue (on the circle)
                leafFitSum += LeafLight.Lookup(k.leafFit, lh, k.bpos[b * 3 + 2] / SimPlanet.R);
                leafHx += Math.Cos(2 * Math.PI * lh); leafHy += Math.Sin(2 * Math.PI * lh);
            }
            for (int g = 0; g < NPG; g++) if (g != PG_LH && g != PG_FH) row.Add(F3(pm[g] / Math.Max(1, live)));
            row.AddRange(new[] { live.ToString(), F3(maxLat), F3(plantPolar / (double)Math.Max(1, landLive)), guts.ToString() });
            for (int m = 0; m < 4; m++) row.Add(sown[m].ToString());
            foreach (int c in aliveKind) row.Add(c.ToString());
            int pregnant = 0, nestsNow = 0; long eggsNow = 0;
            foreach (int i in al) if (k.preg[i] > 0) pregnant++;
            int eggL = 0, eggLM = 0, meatN = 0;     // egg-layers (nest gene >= 0.5): share of all, and share among meat-eaters
            foreach (int i in al)
            {
                bool eg = k.genes[i * NG + 46] >= 0.5, isMeat = k.genes[i * NG + Array.IndexOf(GENES, "diet")] > 0.6;
                if (eg) eggL++; if (isMeat) { meatN++; if (eg) eggLM++; }
            }
            for (int q = 0; q < NNEST; q++) if (k.neggs[q] > 0) { nestsNow++; eggsNow += k.neggs[q]; }
            row.AddRange(new[] { pregnant.ToString(), nestsNow.ToString(), eggsNow.ToString(), nestsLaid.ToString(), nestsHatched.ToString(), nestsLost.ToString(),
                                 eggsLost.ToString(), hatchlings.ToString(), nestsByType[0].ToString(), nestsByType[1].ToString(), nestsByType[2].ToString(), nestsByType[3].ToString(),
                                 (eggL / (double)Math.Max(1, al.Count)).ToString("0.###", CultureInfo.InvariantCulture), (eggLM / (double)Math.Max(1, meatN)).ToString("0.###", CultureInfo.InvariantCulture) });
            // toxic plants: food energy from toxic plants and the poison it brought since the last census; living plants that are
            // toxic (toxin > 0.3), that wear the warning hue (cue > 0.7), and of those how many are toxic (low = mimics)
            int toxicN = 0, warnN = 0, warnTox = 0;
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0 || k.bvig[b] <= 0) continue;
                bool tx = k.bpg[b * NPG + PG_TX] > 0.3, warn = Math.Cos(2 * Math.PI * (k.bpg[b * NPG + PG_FH] - TOX_HUE)) > 0.7;
                if (tx) toxicN++; if (warn) { warnN++; if (tx) warnTox++; }
            }
            row.AddRange(new[] { F3(k.xstat[4]), F3(k.xstat[5]), toxicN.ToString(), warnN.ToString(), warnTox.ToString(),
                                 F3(k.xstat[6]), F3(k.xstat[7]), imitations.ToString(), imitParent.ToString(), F3(k.xstat[8]), F3(k.xstat[9]) });
            double inStores = 0; for (int s = 0; s < SimKernel.NSTORE; s++) inStores += k.storeFood[s];
            row.AddRange(new[] { F3(k.xstat[10]), F3(k.xstat[11]), F3(inStores) });
            {   // groups: how aligned an animal is with the kin around it (mean heading cos, animals with kin near); where its
                // nearest kin is (ahead |b| < 45 deg, beside 45-135, behind); kin running beside it, and the share with 2+ (a herd)
                double alg = 0, runners = 0; int withKin = 0, nbN = 0, front = 0, side = 0, back = 0, herd = 0;
                foreach (int i in al)
                {
                    float kn = k.grp[i * 4 + 3], br = k.grp[i * 4 + 1], an = k.grp[i * 4];
                    if (kn > 0) { withKin++; alg += k.grp[i * 4 + 2]; }
                    if (br < 8f) { nbN++; double a = Math.Abs(br); if (a < Math.PI / 4) front++; else if (a < 3 * Math.PI / 4) side++; else back++; }
                    runners += an; if (an >= 2) herd++;
                }
                int nb = Math.Max(1, nbN);
                row.AddRange(new[] { F3(alg / Math.Max(1, withKin)), F3(front / (double)nb), F3(side / (double)nb), F3(back / (double)nb), F3(runners / n), F3(herd / (double)n) });
            }
            {   // crowding: the biggest kind now (SimKernel.CountCrowds, as of this tick's start), and the young born since the
                // last census with their mutations sped up for it
                int big = 0; for (int q = 0; q < SimKernel.CROWD_BOOSTED; q++) big = Math.Max(big, k.crowd[q]);
                row.AddRange(new[] { big.ToString(), k.crowd[SimKernel.CROWD_BOOSTED].ToString() });
                k.crowd[SimKernel.CROWD_BOOSTED] = 0;
            }
            // fire: cells burning now, then running totals
            row.AddRange(new[] { (cfg.fire ? burning.Count : 0).ToString(), cellsBurnt.ToString(), wildfires.ToString(), eruptions.ToString(),
                                 fireDeaths.ToString(), plantsBurnt.ToString(), nestsBurnt.ToString() });
            // food niches: plant food since the last census taken from thorny plants and from hard fruit (each weighted by how
            // thorny / hard), and all plant food
            row.AddRange(new[] { F3(k.xstat[12]), F3(k.xstat[13]), F3(k.xstat[14]) });
            k.xstat[12] = 0; k.xstat[13] = 0; k.xstat[14] = 0;
            row.AddRange(new[] { F3(leafFitSum / Math.Max(1, live)), F3(leafHx / Math.Max(1, live)), F3(leafHy / Math.Max(1, live)) });
            k.xstat[4] = 0; k.xstat[5] = 0; k.xstat[6] = 0; k.xstat[7] = 0; k.xstat[8] = 0; k.xstat[9] = 0; k.xstat[10] = 0; k.xstat[11] = 0; imitations = 0; imitParent = 0;
            census.WriteLine(string.Join(",", row));
            foreach (var kd in KINDS)
            {
                double frac = counts[kd] / (double)n;
                foreach (double lvl in new[] { 0.05, 0.25, 0.5 })
                    if (frac >= lvl && milestones[kd] < lvl) { milestones[kd] = lvl; Event($"{kd.ToUpperInvariant()} animals reach {(int)(lvl * 100)}% of the population"); }
                if (frac < 0.01 && milestones[kd] >= 0.25) { milestones[kd] = 0; Event($"{kd.ToUpperInvariant()} animals nearly gone (<1%)"); }
            }
            if (onIsland > 0 && !milestones.ContainsKey("island")) { milestones["island"] = 1; Event($"FIRST ANIMALS reach the island ({onIsland})"); }
        }

        static string F1(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        static string F3(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------- finishing
        /// <summary>Flush the files a viewer reads mid-run (live play), without closing the run.</summary>
        public void Flush() => Flush(out _, out _);

        /// <summary>Flush, and return a consistent cut for a species analysis on another thread: how much of lineage.bin
        /// existed at this moment, and the records of everyone alive now (also written to lineage_alive.bin).</summary>
        public void Flush(out long lineageBytes, out byte[] aliveRecords)
        {
            foreach (var w in new BinaryWriter[] { wframes, wsurf, wstill, wrivers, btrack, births, storyF, lineage, nestsF, replayF, matingsF, convertsF, treeF, fireF }) w?.Flush();
            evf.Flush(); census.Flush();
            WriteWorld(); WriteIndex();
            lineageBytes = lineage.BaseStream.Length;
            var ms = new MemoryStream();
            using (var aw = new BinaryWriter(ms, Encoding.UTF8, true))
                for (int i = 0; i < MAXN; i++)
                {
                    if (!k.alive[i]) continue;
                    aw.Write((int)k.ids[i]); aw.Write((int)k.parent[i]); aw.Write((int)bornAtArr[i]); aw.Write(-1); aw.Write((byte)0); aw.Write((int)k.kills[i]);
                    for (int g = 0; g < NG; g++) aw.Write((float)k.genes[i * NG + g]);
                }
            aliveRecords = ms.ToArray();
            File.WriteAllBytes(Path.Combine(cfg.outDir, "lineage_alive.bin"), aliveRecords);
        }

        bool finished;

        /// <summary>End of the run: the living go into the lineage, and the world description and index are written.</summary>
        /// <summary>living.bin: every animal alive at the end, for picking founders (FounderBase). int32 NG, NI, NH, NO, count;
        /// then per animal int64 id, int64 age, int32 kills, int32 kind (0 grazer, 1 hunter: diet > 0.6), float32 genes[NG],
        /// float32 inherited brain[NW] (gbrain: no in-life learning), float32 energy.</summary>
        void WriteLiving()
        {
            try
            {
                using var w = new BinaryWriter(File.Create(Path.Combine(cfg.outDir, "living.bin")));
                int n = 0; for (int i = 0; i < MAXN; i++) if (k.alive[i]) n++;
                w.Write(NG); w.Write(NI); w.Write(NH); w.Write(NO); w.Write(n);
                int dietG = Array.IndexOf(GENES, "diet");
                for (int i = 0; i < MAXN; i++)
                {
                    if (!k.alive[i]) continue;
                    w.Write(k.ids[i]); w.Write(k.age[i]); w.Write((int)k.kills[i]); w.Write(k.genes[i * NG + dietG] > 0.6 ? 1 : 0);
                    for (int g = 0; g < NG; g++) w.Write((float)k.genes[i * NG + g]);
                    for (int q = 0; q < NWB; q++) w.Write((float)k.gbrain[i * NWB + q]);
                    w.Write((float)k.energy[i]);
                }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[EvoSim] living.bin: " + e.Message); }
            try
            {   // living_pos.bin: where each of them is, for measuring pockets (isolation by distance). int32 count; then per
                // animal int64 id, float32 x, y, z, site x, y, z
                using var w = new BinaryWriter(File.Create(Path.Combine(cfg.outDir, "living_pos.bin")));
                int n = 0; for (int i = 0; i < MAXN; i++) if (k.alive[i]) n++;
                w.Write(n);
                for (int i = 0; i < MAXN; i++)
                {
                    if (!k.alive[i]) continue;
                    w.Write(k.ids[i]);
                    for (int q = 0; q < 3; q++) w.Write((float)k.pos[i * 3 + q]);
                    for (int q = 0; q < 3; q++) w.Write((float)k.site[i * 3 + q]);
                }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[EvoSim] living_pos.bin: " + e.Message); }
        }

        public void Finish()
        {
            if (finished) return;
            finished = true;
            Settle();
            SettleWater();
            WriteLiving();
            for (int i = 0; i < MAXN; i++) if (k.alive[i]) WriteDeath(i, 0, -1);
            foreach (var w in new BinaryWriter[] { wframes, wsurf, wstill, wrivers, btrack, births, storyF, lineage, nestsF, replayF, matingsF, convertsF, treeF, fireF }) w?.Flush();
            evf.Flush(); census.Flush(); brainLog?.Flush(); ethLog?.Flush();
            if (cfg.ethogramEvery > 0)
            {   // and instinct untouched: the largest lived-vs-inherited change outside the cue weights (must be 0 unless BrainSync is on)
                double maxNonCue = 0;
                for (int i = 0; i < MAXN; i++)
                {
                    if (!k.alive[i]) continue;
                    for (int q = 0; q < NWB; q++)
                    {
                        bool cue = q < NI * NH && SimKernel.IsCue(q / NH);
                        if (!cue) maxNonCue = Math.Max(maxNonCue, Math.Abs(k.brain[i * NWB + q] - k.gbrain[i * NWB + q]));
                    }
                }
                File.WriteAllText(Path.Combine(cfg.outDir, "lamarck_check.json"), string.Format(CultureInfo.InvariantCulture,
                    "{{\"births_checked\": {0}, \"weights_from_inherited\": {1}, \"weights_from_learned\": {2}, \"max_noncue_change\": {3}}}\n",
                    lamBirths, lamInherited, lamLearned, maxNonCue));
            }
            WriteWorld(); WriteIndex(); WriteRunInfo();
            string alivePath = Path.Combine(cfg.outDir, "lineage_alive.bin");
            if (File.Exists(alivePath)) File.Delete(alivePath);
            double dt = clock.Elapsed.TotalSeconds;
            File.WriteAllText(Path.Combine(cfg.outDir, "summary.json"),
                $"{{\n \"ticks\": {tick},\n \"seconds\": {Json.Num(Math.Round(dt, 1))},\n \"ticks_per_sec\": {Json.Num(Math.Round(tick / Math.Max(dt, 1e-9), 1))},\n" +
                $" \"animal_ticks_per_sec\": {(long)(animalTicks / Math.Max(dt, 1e-9))},\n \"final_pop\": {Population},\n \"kills\": {TotalKills}\n}}\n");
        }

        void WriteRunInfo()
        {
            var info = new StringBuilder("{\n \"unlocks\": {");
            bool first = true;
            var keys = new List<int>(unlocks.Keys); keys.Sort();
            foreach (int t in keys) { info.Append(first ? "" : ",").Append($"\n  \"{t}\": [{string.Join(", ", unlocks[t].ConvertAll(s => Json.Str(s)))}]"); first = false; }
            info.Append($"\n }},\n \"ticks\": {cfg.ticks},\n \"seed\": {cfg.seed},\n \"start\": {cfg.start},\n \"predators\": {Json.Num(cfg.predators)},\n \"scavengers\": {Json.Num(cfg.scavengers)},\n \"swimmers\": {Json.Num(cfg.swimmers)},\n \"parallel\": {(cfg.parallel ? "true" : "false")},\n \"gestation\": {cfg.gestation},\n \"young_weak\": {Json.Num(cfg.youngWeak)},\n \"nesting\": {Json.Num(cfg.nesting)},\n \"birth_choice\": {(cfg.birthChoice ? "true" : "false")},\n \"brain_sync\": {(cfg.brainSync ? "true" : "false")},\n \"prey_non_kin\": {(cfg.preyNonKin ? "true" : "false")},\n \"meat_smell\": {Json.Num(cfg.meatSmell)},\n \"meat_breed\": {Json.Num(cfg.meatBreed)},\n \"meat_store\": {Json.Num(cfg.meatStore)},\n \"meat_value\": {Json.Num(cfg.meatValue)},\n \"mating\": {(cfg.mating ? "true" : "false")},\n \"scavenge\": {(cfg.scavenge ? "true" : "false")},\n \"site_fidelity\": {(cfg.siteFidelity ? "true" : "false")},\n \"revive_predators\": {(cfg.revivePredators ? "true" : "false")},\n \"revive_body\": {(cfg.reviveBody ? "true" : "false")},\n \"shape_mating\": {(cfg.shapeMating ? "true" : "false")},\n \"crowd_n\": {cfg.crowdN},\n \"crowd_mut\": {Json.Num(cfg.crowdMut)},\n \"converts\": {converts}\n}}\n");
            File.WriteAllText(Path.Combine(cfg.outDir, "run_info.json"), info.ToString());
        }

        void WriteIndex()
        {
            if (cfg.replayEvery <= 0) return;
            File.WriteAllText(Path.Combine(cfg.outDir, "replay", "index.json"),
                $"{{\"every\": {cfg.replayEvery}, \"chunk_snaps\": {REPLAY_CHUNK}, \"chunks\": {replayChunks}, \"snapshots\": {replaySnaps}, " +
                $"\"world\": 560.0, \"ticks\": {cfg.ticks}, \"format\": \"planet1\", \"R\": {Json.Num(SimPlanet.R)}}}");
        }

        /// <summary>bushes.json: everything about the world the replay needs (planet, climate, water, plants, story).</summary>
        void WriteWorld()
        {
            var j = new StringBuilder();
            j.Append("{\"world\": 560.0, \"lake_inner\": 0.0, \"lake_outer\": 0.0, \"planet\": {");
            j.Append($"\"R\": {Json.Num(SimPlanet.R)}, \"day\": {SimPlanet.DAY}, \"year\": {SimPlanet.YEAR}, \"tilt\": {Json.Num(SimPlanet.TILT)}, \"lapse\": {Json.Num(SimPlanet.LAPSE)}, ");
            // the star and the air (LeafLight, AirEffects): the viewer's sun and sky colour, warmth (snow) and leaf colours follow them
            j.Append($"\"star\": {Json.Str(cfg.star.ToString())}, \"air\": {Json.Arr(new[] { cfg.n2, cfg.o2, cfg.co2, cfg.ch4 })}, \"warm\": {Json.Num(k.clim.warm)}, \"leaf_centre\": {Json.Num(BestLeafHue)}, ");
            j.Append("\"weather\": {\"dirs\": [");
            for (int q = 0; q < 6; q++) j.Append(q > 0 ? ", " : "").Append($"[{Json.Num(Math.Round(WEATHER_DIRS[q * 3], 6))}, {Json.Num(Math.Round(WEATHER_DIRS[q * 3 + 1], 6))}, {Json.Num(Math.Round(WEATHER_DIRS[q * 3 + 2], 6))}]");
            j.Append($"], \"freq\": {Json.Arr(WEATHER_FREQ)}, \"speed\": {Json.Arr(WEATHER_SPEED)}, \"phase\": [");
            for (int q = 0; q < 6; q++) j.Append(q > 0 ? ", " : "").Append(Json.Num(Math.Round(k.clim.phase[q], 6)));
            j.Append("]}, \"grid\": \"cube map: face = largest axis; a = atan(p.u / p.n), b = atan(p.v / p.n) in [-pi/4, pi/4]; cell = face * N * N + i * N + j\"}, ");
            // water
            int nwet = 0; foreach (var v in wsd) if (v > 0) nwet++;
            j.Append($"\"water\": {{\"res\": {Json.Num(PlanetWater.WRES)}, \"nw\": {PlanetWater.NW}, \"ocean_share\": {Json.Num(Math.Round(water.OceanShare, 3))}, \"lakes\": [");
            for (int q = 0; q < water.lakes.Count; q++)
            {
                var l = water.lakes[q];
                j.Append(q > 0 ? ", " : "").Append($"[{Json.Num(Math.Round(l.centre[0], 2))}, {Json.Num(Math.Round(l.centre[1], 2))}, {Json.Num(Math.Round(l.centre[2], 2))}, {Json.Num(Math.Round(l.spill, 2))}]");
            }
            j.Append($"], \"rivers\": {water.rivers.Count}, \"dams\": [");
            for (int e = 0; e < water.damLog.Count; e++)
            {
                j.Append(e > 0 ? ", " : "").Append("[");
                for (int q = 0; q < water.damLog[e].Count; q++) j.Append(q > 0 ? ", " : "").Append(Json.Arr(water.damLog[e][q]));
                j.Append("]");
            }
            j.Append($"], \"water_share\": {Json.Num(Math.Round(nwet / (double)nwc, 3))}, \"elevation\": {{\"min\": {Json.Num(Math.Round(water.ElevMin, 2))}, \"max\": {Json.Num(Math.Round(water.ElevMax, 2))}, ");
            j.Append("\"file\": \"elevation.bin\", \"layout\": \"float32 per cell: ground height above the radius\"}, ");
            if (RainOn) j.Append("\"rain\": {\"file\": \"rain.bin\", \"layout\": \"float32 per cell: the climate's mean rainfall 0..1\"}, ");
            j.Append($"\"frames\": {{\"file\": \"water_frames.bin\", \"count\": {nWframes}, \"every\": {WATER_EVERY}, \"scale\": 0.25}}, ");
            j.Append("\"surface\": {\"file\": \"water_surf.bin\", \"scale\": 0.05, \"layout\": \"per frame: int16 per cell, water surface height x 20\"}, ");
            j.Append("\"still\": {\"file\": \"water_still.bin\", \"scale\": 0.25, \"layout\": \"per frame: int8 per cell, signed distance to standing water x 4\"}, ");
            j.Append("\"river_lines\": {\"file\": \"water_rivers.bin\", \"layout\": \"per frame: int32 n, then n float32: strips, per strip m and m x (x y z radius level)\"}, ");
            j.Append("\"island_cells\": [");
            bool first = true;
            for (int c = 0; c < nwc; c++) if (island[c]) { j.Append(first ? "" : ", ").Append(c); first = false; }
            j.Append("]}, ");
            j.Append($"\"story\": {{\"file\": \"story.bin\", \"count\": {storyN}, \"record\": 32, \"types\": {{\"4\": \"kill\", \"5\": \"ink\", \"6\": \"alarm\", \"7\": \"confused\", \"8\": \"pack\", \"9\": \"ambush\", \"10\": \"litter\", \"11\": \"plant frontier\", \"12\": \"river seed\", \"13\": \"seed carried far\", \"14\": \"new plant form\", \"15\": \"hatch\", \"16\": \"raid\"}}, ");
            j.Append($"\"nests\": {{\"file\": \"nests.bin\", \"count\": {nestRecs}, \"record\": {NestRecord.Bytes}}}, ");
            j.Append("\"layout\": \"int32 tick, int32 type, int32 a, int32 b, float32 x, float32 y, float32 z, int32 extra\"}, ");
            j.Append("\"bush_kinds\": [").Append(string.Join(", ", Array.ConvertAll(PLANT_KINDS, Json.Str))).Append("], \"bushes\": [");
            for (int b = 0; b < NB; b++)
                j.Append(b > 0 ? ", " : "").Append($"[{Json.Num(Math.Round(bpos0[b * 3], 2))}, {Json.Num(Math.Round(bpos0[b * 3 + 1], 2))}, {Json.Num(Math.Round(bpos0[b * 3 + 2], 2))}, {bkind0[b]}]");
            j.Append("], \"bush_moves\": [], ");
            j.Append($"\"bush_track\": {{\"file\": \"bush_track.bin\", \"every\": {BUSH_TRACK}, \"count\": {nBtrack}, \"channels\": 3, \"layout\": \"per sample: uint8 fullness[NB] (0..250, 255 = dead/fallow), uint8 vigour[NB], uint8 size[NB] (0..250, grown)\"}}, ");
            j.Append($"\"plant_genes\": {{\"names\": [{string.Join(", ", Array.ConvertAll(PG_NAMES, Json.Str))}], \"lo\": {Json.Arr(PG_LO)}, \"hi\": {Json.Arr(PG_HI)}, ");
            j.Append($"\"modes\": [{string.Join(", ", Array.ConvertAll(MODE_NAMES, Json.Str))}], \"initial\": [");
            for (int b = 0; b < NB; b++) j.Append(b > 0 ? ", " : "").Append("[").Append(string.Join(", ", QGenes(bpg0, b * NPG))).Append("]");
            j.Append($"], \"births\": {{\"file\": \"plant_births.bin\", \"record\": {20 + NPG}, \"count\": {nBirths}, \"layout\": \"int32 tick, int16 slot, uint8 mode, uint8 kind, float32 x, y, z, uint8 genes[{NPG}] (lo + g/255 (hi - lo))\"}}}}}}");
            File.WriteAllText(Path.Combine(cfg.outDir, "bushes.json"), j.ToString());
        }

        // ---------------------------------------------------------------- file helpers
        static FileStream Out(string path) => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

        static void WriteFloats(string path, double[] v)
        {
            using var w = new BinaryWriter(File.Create(path));
            foreach (var x in v) w.Write((float)x);
        }
        static void WriteShorts(BinaryWriter w, short[] v) { var b = new byte[v.Length * 2]; Buffer.BlockCopy(v, 0, b, 0, b.Length); w.Write(b); }
        static void WriteRiverLines(BinaryWriter w, float[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); w.Write(v.Length); w.Write(b); }
        static void WriteSbytes(BinaryWriter w, sbyte[] v) { var b = new byte[v.Length]; Buffer.BlockCopy(v, 0, b, 0, b.Length); w.Write(b); }

        /// <summary>Run a whole sim headless (blocking) and prepare it for the replay.</summary>
        public static void RunToEnd(SimConfig c, Action<string> log = null)
        {
            var build = Stopwatch.StartNew();
            using var run = new SimRun(c);
            log?.Invoke(FormattableString.Invariant($"world built in {build.Elapsed.TotalSeconds:0.0}s; {run.water.lakes.Count} lakes, {run.water.rivers.Count} rivers"));
            while (!run.Done)
            {
                run.Tick();
                if (run.tick % 5000 == 0) log?.Invoke($"tick {run.tick} pop {run.Population} kills {run.TotalKills} {run.Seconds:0}s");
            }
            run.Finish();
            log?.Invoke(FormattableString.Invariant($"done: {run.tick} ticks in {run.Seconds:0}s ({run.tick / run.Seconds:0.0} ticks/s), final pop {run.Population}"));
        }
    }

    /// <summary>Minimal JSON text helpers (InvariantCulture).</summary>
    public static class Json
    {
        public static string Num(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "0" : v.ToString("R", CultureInfo.InvariantCulture);
        public static string Arr(double[] a) { var s = new StringBuilder("["); for (int i = 0; i < a.Length; i++) s.Append(i > 0 ? ", " : "").Append(Num(a[i])); return s.Append("]").ToString(); }
        public static string Str(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
    }
}
