// Fire: wildfires that lightning starts in dry weather, and volcanoes that erupt now and then and pour lava down their
// slopes. It lives on the water grid (PlanetWater.NW cells, ~2 units across) as a sparse list of the cells that burn, so
// a quiet world costs one die a tick and a fire costs in proportion to its front. The kernel reads SimKernel.fire
// (hurts what stands in it, lets animals sense it, burns nests); this file lights it, spreads it, burns the plants and
// puts it out, between ticks.
//
// What burns is fuel: grass where the land is warm enough (more in dry country, less in hot desert), more where plants
// stand (a burning wood lasts longer and burns hotter). Burnt ground grows its fuel back over a few thousand ticks
// (FUEL_REGROW), so a burnt patch is a firebreak for a while. Wind (a slowly turning planet-wide wind) and slopes
// (uphill) push a fire along; rain slows it and puts it out; water stops it.
// Volcanoes stand on the highest peaks. Their crater always holds lava. Every eruptEvery ticks or so one erupts for a few
// hundred ticks: lava fronts run downhill (a front stops in water or in a hollow), set what they touch alight and cool
// to bare rock that nothing grows on for LAVA_ROCK ticks; burning bombs land round the crater.
// The fire's dice are its own (frng), so the animals' and plants' dice run as without it; a run without fire
// (SimConfig.fire false) never touches any of it.
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int FIRE_STEP = 3;                 // the fire moves every this many ticks
        const int FIRE_REC = 10;                 // fire.bin: a frame every this many ticks while anything burns
        const double FUEL_REGROW = 2500.0;       // burnt ground's fuel grows back as 1 - exp(-age / this)
        const double FIRE_SPREAD = 0.1;          // the chance a step that a full-fuel neighbour catches (before wind, slope, rain):
                                                 // over a grass cell's ~4 steps ~1 in 4: near what carries a fire on for ever, so sizes vary a lot
        double fireMul = 1.0, fireDamp = 0.0;   // the air's oxygen (AirEffects.FireFactor / FireDamp): 1 and 0 for Earth's
        const double FUEL_MIN = 0.12;            // less than this doesn't carry a fire
        const int LAVA_ROCK = 6000;              // cooled lava stays bare this long before its fuel starts to grow back
        const int FIRE_SOFT_CAP = 4000;          // past this many burning cells, fires spread ever more slowly
        const int FLOW_MAX = 70;                 // the furthest a lava front runs (cells)
        const int FIRE_STORY_AFTER = 120;        // a wildfire's story moment: this long after it started, at its front
        public const int FIRE_MAGIC = 0x45524946; // "FIRE"

        sealed class Volcano
        {
            public int vent; public long next, end; public bool erupting;
            public int[] rim = new int[0];
            public readonly List<int> fronts = new List<int>(), runs = new List<int>();
        }

        byte[] fireLv, fireLeft, plantsIn, coarseMark, coarseSeen;
        int[] burntAt, f2c, plantCell;
        float[] fuel0;
        long plantsInT = -(1L << 40);                  // (not MinValue: tick - it would wrap)
        List<int> burning = new List<int>(), burnNext = new List<int>();
        readonly List<int> nearOn = new List<int>(), coarseList = new List<int>();
        SimRng frng;
        Volcano[] volcs = new Volcano[0];
        BinaryWriter fireF;
        bool fireWasOut = true, nearDirty;
        long fireStoryT = -1; int fireStoryCell = -1;
        long fireRunT = -1, fireRunCells0;          // the current outbreak (grass and wood burning): since when, cells burnt before it
        // totals for the census
        long wildfires, eruptions, cellsBurnt, plantsBurnt, fireDeaths, nestsBurnt;

        /// <summary>Live play: the fire as of the last step, each burning cell as cell &lt;&lt; 2 | level (SimKernel.FIRE_*), and
        /// which volcanoes are erupting (bit v). Main thread, between ticks.</summary>
        public int[] FireCells = new int[0];
        public int FireN, FireErupting;
        /// <summary>The tick FireCells was published at; the fire moves on every FireStep ticks (the viewer eases its
        /// flames from one step to the next over that time).</summary>
        public long FireAt;
        public const int FireStep = FIRE_STEP;
        /// <summary>The volcanoes' craters (water-grid cells), in the order fire.bin lists them.</summary>
        public int[] VolcanoVents { get; private set; } = new int[0];

        void InitFire(Allocator P)
        {
            k.fire = new NativeArray<byte>(SimKernel.FIRE_NEAR + SimKernel.NCELL, P);
            k.fireOn = cfg.fire;
            if (!cfg.fire) return;
            if (nwc != SimKernel.FIRE_NEAR) throw new InvalidOperationException("fire: the water grid isn't the kernel's");
            fireLv = new byte[nwc]; fireLeft = new byte[nwc]; plantsIn = new byte[nwc]; burntAt = new int[nwc]; fuel0 = new float[nwc];
            for (int c = 0; c < nwc; c++) burntAt[c] = int.MinValue / 2;
            f2c = new int[nwc];
            var C = water.C;
            System.Threading.Tasks.Parallel.For(0, nwc, c => f2c[c] = SimPlanet.CellOf(C[c * 3], C[c * 3 + 1], C[c * 3 + 2], NFC));
            coarseMark = new byte[SimKernel.NCELL]; coarseSeen = new byte[SimKernel.NCELL];
            plantCell = new int[NB];
            FuelBase();
            frng = new SimRng(cfg.seed * 9176L + 4242 + cfg.lifeSeed * 1000003L);
            PlaceVolcanoes();
            fireF = new BinaryWriter(Out(Path.Combine(cfg.outDir, "fire.bin")));
            fireF.Write(FIRE_MAGIC); fireF.Write(2); fireF.Write(PlanetWater.NW); fireF.Write(FIRE_REC);
            fireF.Write(volcs.Length); foreach (var v in volcs) fireF.Write(v.vent);
            fireF.Write(CraterCells.Length); foreach (int c in CraterCells) fireF.Write(c);     // (version 2)
            RebuildNear();
        }

        /// <summary>A founder's inborn flinch from fire (inherited: gbrain too), as founders start with a pull to water and
        /// food: through the hidden unit that steers it most, fire to one side turns it the other way, and fire dead ahead
        /// turns it (left). Evolution can sharpen it or lose it.</summary>
        void FireInstinct(int o)
        {
            int hb = 0; double bw = -1.0;
            for (int h = 0; h < NH; h++) { double w = Math.Abs(k.brain[o + NI * NH + h * NO]); if (w > bw) { bw = w; hb = h; } }
            double s = k.brain[o + NI * NH + hb * NO] >= 0f ? 1.0 : -1.0;
            int a = o + SimKernel.FIRE_IN * NH + hb, sd = o + (SimKernel.FIRE_IN + 1) * NH + hb;
            k.brain[a] = (float)(k.brain[a] + 1.0 * s); k.brain[sd] = (float)(k.brain[sd] - 2.5 * s);
            k.gbrain[a] = k.brain[a]; k.gbrain[sd] = k.brain[sd];
        }

        /// <summary>Each cell's own fuel (grass and litter), from the land and its climate: none in the water or the ice,
        /// more in dry country, half in hot desert. Plants add theirs on top (Fuel). Again after each water epoch.</summary>
        void FuelBase()
        {
            for (int c = 0; c < nwc; c++)
            {
                double t = cellTemp[c];
                if (wsd[c] > -0.5 || t < 0.18) { fuel0[c] = 0f; continue; }
                double dry = Dry(c);
                double warm = Math.Min(1.0, (t - 0.18) / 0.25); warm = warm * warm * (3 - 2 * warm);
                double f = warm * (0.5 + 0.35 * dry);
                if (RainOn ? dry > 0.8 : t > 0.85 && dry > 0.85) f *= 0.5;      // desert: sparse scrub (with the rain map, however warm)
                fuel0[c] = (float)f;
            }
        }

        /// <summary>What a cell has to burn now: its grass and its plants (up to two count), grown back since it last burnt.</summary>
        double Fuel(int c)
        {
            if (wsd[c] > 0.0) return 0.0;
            double f0 = fuel0[c] + 0.45 * Math.Min(2, (int)plantsIn[c]);
            if (f0 <= 0.0) return 0.0;
            double age = tick - (double)burntAt[c];
            return age <= 0.0 ? 0.0 : f0 * (1.0 - Math.Exp(-age / FUEL_REGROW));
        }

        double RainAt(int c)
        {
            SimPlanet.Weather(k.clim, water.C[c * 3], water.C[c * 3 + 1], water.C[c * 3 + 2], tick, out _, out double rain);
            return RainOn ? Math.Min(1.0, Math.Max(0.0, rain + rainMean[c] - 0.5)) : rain;   // the weather's swing round this place's own
        }

        /// <summary>Which cell each land plant stands in, and how many stand in each (once a plant tick, while fire needs it).</summary>
        void RefreshPlantsIn()
        {
            if (tick - plantsInT < PLANT_EVERY) return;
            plantsInT = tick;
            Array.Clear(plantsIn, 0, plantsIn.Length);
            for (int b = 0; b < NB; b++)
            {
                plantCell[b] = -1;
                if (k.bfallow[b] != 0 || k.bkind[b] == K_KELP) continue;
                int c = WCell(b);
                plantCell[b] = c;
                if (plantsIn[c] < 255) plantsIn[c]++;
            }
        }

        /// <summary>The plants standing in cell c burn (they die; their slots free as after old age).</summary>
        void BurnPlants(int c)
        {
            if (plantsIn[c] == 0) return;
            int cc = f2c[c];
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int n = k.nbr[cc * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                    for (long b = n >= 0 ? k.bgrid_head[n] : -1; b >= 0; b = k.bgrid_next[(int)b])
                    {
                        int bi = (int)b;
                        if (plantCell[bi] != c || k.bfallow[bi] != 0) continue;
                        k.bvig[bi] = 0.0; k.berries[bi] = 0.0; k.bfallow[bi] = 400;
                        plantCell[bi] = -1; plantsBurnt++;
                    }
                }
            plantsIn[c] = 0;
        }

        /// <summary>Cell c catches fire (into list): a burning wood if plants stand there, else a grass fire.</summary>
        void Ignite(int c, List<int> into)
        {
            bool wood = plantsIn[c] > 0;
            byte lv = wood ? SimKernel.FIRE_WOOD : SimKernel.FIRE_GRASS;
            fireLv[c] = lv; k.fire[c] = lv;
            fireLeft[c] = (byte)(wood ? 6 + frng.Integers(4) : 3 + frng.Integers(3));
            BurnPlants(c);
            if (fireRunT < 0) { fireRunT = tick; fireRunCells0 = cellsBurnt; }
            into.Add(c); cellsBurnt++; nearDirty = true;
        }

        /// <summary>Lava reaches cell c (a flow, or the crater's rim): it burns everything there and stays hot a while.</summary>
        void LavaAt(int c, List<int> into)
        {
            bool was = fireLv[c] != 0;
            fireLv[c] = SimKernel.FIRE_LAVA; k.fire[c] = SimKernel.FIRE_LAVA;
            fireLeft[c] = (byte)(50 + frng.Integers(30));
            BurnPlants(c);
            if (!was) { into.Add(c); cellsBurnt++; }
            nearDirty = true;
        }

        void Extinguish(int c)
        {
            bool lava = fireLv[c] == SimKernel.FIRE_LAVA;
            fireLv[c] = 0; k.fire[c] = 0;
            burntAt[c] = (int)tick + (lava ? LAVA_ROCK : 0);
            nearDirty = true;
        }

        // the volcanoes' shape, built into the ground (metres): a cone on the peak, a crater bowl at its top whose floor
        // holds lava for good, and a notch in the rim the lava pours out of when it erupts
        const double CONE_R = 55.0, CONE_H = 12.0, CRATER_R = 10.0, CRATER_DEEP = 5.0, CRATER_LIP = 1.2, BREACH_DEEP = 2.5;
        /// <summary>Every volcano's crater floor (lava for good), for the viewer (fire.bin lists them too).</summary>
        public int[] CraterCells { get; private set; } = new int[0];
        bool[] inCrater;

        /// <summary>Before the land is recorded (elevation.bin): the volcanoes on the highest peaks of the land (cells no
        /// neighbour stands above), far apart, built into the ground. Kept with the planet, so a world shared by several
        /// runs is shaped once.</summary>
        void ShapeVolcanoes()
        {
            if (!cfg.fire || cfg.volcanoes <= 0 || water.volcanoVents != null) return;
            var vr = new SimRng(cfg.seed * 31L + 4243);                // the planet's own: the same peaks whatever the life seed
            var E = water.E; var T = water.T; var C = water.C; int TW = PlanetWater.TW;
            var cand = new List<int>();
            for (int c = 0; c < nwc; c++)
            {
                if (wsd[c] > -3.0 || island[c]) continue;
                bool peak = true;
                for (int q = 0; q < TW && peak; q++) { int m = T[c * TW + q]; if (m >= 0 && m != c && E[m] > E[c]) peak = false; }
                if (peak) cand.Add(c);
            }
            cand.Sort((a, b) => E[b].CompareTo(E[a]));
            int pool = Math.Min(cand.Count, 12 * cfg.volcanoes);
            var order = vr.Permutation(pool);
            Array.Sort(order);                                     // the highest first, a few skipped at random
            var vents = new List<int>();
            foreach (int oi in order)
            {
                if (vents.Count >= cfg.volcanoes) break;
                if (vr.Random() < 0.35) continue;
                int c = cand[oi];
                bool clear = true;
                foreach (int v in vents)
                    if (SimPlanet.Dist3(C[c * 3], C[c * 3 + 1], C[c * 3 + 2], C[v * 3], C[v * 3 + 1], C[v * 3 + 2]) < 150.0) { clear = false; break; }
                if (clear) vents.Add(c);
            }
            var crater = new int[vents.Count][]; var rim = new int[vents.Count][];
            for (int vi = 0; vi < vents.Count; vi++)
                ShapeVent(vents[vi], vr.Uniform(0, 2 * Math.PI), out crater[vi], out rim[vi]);
            water.volcanoVents = vents.ToArray(); water.volcanoCrater = crater; water.volcanoRim = rim;
            water.Regrade();
        }

        /// <summary>One volcano built into the ground at cell v (ShapeVolcanoes; a new one the player raises, SimRun.Terra):
        /// the cone, the crater bowl and the notch in its rim, facing breachAz. crater: its floor cells; rim: its rim's.</summary>
        void ShapeVent(int v, double breachAz, out int[] craterOut, out int[] rimOut)
        {
            var E = water.E; var C = water.C;
            double vx = C[v * 3], vy = C[v * 3 + 1], vz = C[v * 3 + 2], vl = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double ux = vx / vl, uy = vy / vl, uz = vz / vl;
            double ex = -uy, ey = ux, ez = 0.0, el = Math.Sqrt(ex * ex + ey * ey);    // a frame on the ground there
            if (el < 1e-6) { ex = 1; ey = 0; el = 1; }
            ex /= el; ey /= el;
            double nx = uy * ez - uz * ey, ny = uz * ex - ux * ez, nz = ux * ey - uy * ex;
            var near = new List<int>(); var dist = new List<double>(); var az = new List<double>();
            for (int c = 0; c < nwc; c++)
            {
                double dx = C[c * 3] - vx, dy = C[c * 3 + 1] - vy, dz = C[c * 3 + 2] - vz;
                double d = dx * dx + dy * dy + dz * dz;
                if (d >= CONE_R * CONE_R) continue;
                near.Add(c); dist.Add(Math.Sqrt(d)); az.Add(Math.Atan2(dx * nx + dy * ny + dz * nz, dx * ex + dy * ey + dz * ez));
            }
            // the cone and the lip of the rim, on the land as it was; the notch cut through the rim
            double rimSum = 0; int rimN = 0;
            for (int q = 0; q < near.Count; q++)
            {
                int c = near[q]; double d = dist[q];
                if (d < CRATER_R) continue;
                double t = 1.0 - d / CONE_R, x = (d - CRATER_R) / 2.5;
                E[c] += CONE_H * t * t + CRATER_LIP * Math.Exp(-x * x);
                if (d < CRATER_R + 2.0) { rimSum += E[c]; rimN++; }
            }
            double rimE = rimN > 0 ? rimSum / rimN : E[v] + CONE_H;
            // the bowl: from the rim down to a floor CRATER_DEEP below it
            var fl = new List<int>(); var rl = new List<int>();
            for (int q = 0; q < near.Count; q++)
            {
                int c = near[q]; double d = dist[q];
                if (d < CRATER_R)
                {
                    double r = d / CRATER_R;
                    E[c] = rimE - CRATER_DEEP * (1.0 - r * r);
                    if (d < CRATER_R - 1.5) fl.Add(c);
                }
                double da = Math.Abs(Math.IEEERemainder(az[q] - breachAz, 2 * Math.PI));
                if (d > CRATER_R - 2.0 && d < CRATER_R + 8.0 && da < 0.4)
                    E[c] -= BREACH_DEEP * (1.0 - da / 0.4) * (1.0 - Math.Max(0.0, d - CRATER_R) / 8.0);
                if (d >= CRATER_R && d < CRATER_R + 2.5) rl.Add(c);
            }
            craterOut = fl.ToArray(); rimOut = rl.ToArray();
        }

        /// <summary>The volcanoes (as ShapeVolcanoes built them): their crater floors hold lava from the start.</summary>
        void PlaceVolcanoes()
        {
            var vents = water.volcanoVents ?? new int[0];
            volcs = new Volcano[vents.Length];
            VolcanoVents = (int[])vents.Clone();
            inCrater = new bool[nwc];
            var all = new List<int>();
            for (int v = 0; v < vents.Length; v++)
            {
                volcs[v] = new Volcano { vent = vents[v], rim = water.volcanoRim[v], next = (long)frng.Uniform(1500, Math.Max(2000, cfg.eruptEvery)) };
                foreach (int c in water.volcanoCrater[v])
                {
                    fireLv[c] = SimKernel.FIRE_LAVA; k.fire[c] = SimKernel.FIRE_LAVA; burntAt[c] = int.MaxValue / 2;   // never cools
                    inCrater[c] = true; all.Add(c);
                }
                int vc = vents[v];
                fireLv[vc] = SimKernel.FIRE_LAVA; k.fire[vc] = SimKernel.FIRE_LAVA; burntAt[vc] = int.MaxValue / 2;
                if (!inCrater[vc]) { inCrater[vc] = true; all.Add(vc); }
                var C = water.C;
                foreach (int c in water.volcanoRim[v])     // the rim's inside counts as crater too (the lava doesn't run back in)
                    if (SimPlanet.Dist3(C[c * 3], C[c * 3 + 1], C[c * 3 + 2], C[vc * 3], C[vc * 3 + 1], C[vc * 3 + 2]) < CRATER_R) inCrater[c] = true;
            }
            var Cc = water.C;
            for (int v = 0; v < vents.Length; v++)
            {
                int vc = vents[v];
                for (int c = 0; c < nwc; c++)
                    if (!inCrater[c] && SimPlanet.Dist3(Cc[c * 3], Cc[c * 3 + 1], Cc[c * 3 + 2], Cc[vc * 3], Cc[vc * 3 + 1], Cc[vc * 3 + 2]) < CRATER_R) inCrater[c] = true;
            }
            CraterCells = all.ToArray();
        }

        /// <summary>Once a tick (EndTick): lightning now and then; every FIRE_STEP ticks the volcanoes and the fire's front
        /// move on; the record and the live view.</summary>
        void FireTick()
        {
            if (!cfg.fire) return;
            long t0 = SimProf.Now;
            if (cfg.fireEvery > 0 && frng.Random() < fireMul / cfg.fireEvery) Lightning();
            if (tick % FIRE_STEP == 0)
            {
                VolcanoTick();
                if (fissures.Count > 0) FissureTick();        // (the player's: SimRun.Terra)
                if (burning.Count > 0) SpreadStep();
                if (fireStoryT >= 0 && tick >= fireStoryT) WildfireStory();
                if (nearDirty) RebuildNear();
                if (cfg.live) PublishFire();
            }
            if (tick % FIRE_REC == 0) RecordFire();
            SimProf.Lap(SimProf.FIRE, ref t0);
        }

        /// <summary>Live play: the player sets the ground at a point alight (a burning stick thrown into the brush, sparks
        /// off a thrown rock). Main thread, between ticks. Returns what caught: FIRE_GRASS, FIRE_WOOD (plants stand there),
        /// 0 if nothing could (no fire in this run, water, too little to burn, or pouring rain), -1 if it already burns.
        /// minFuel: the least fuel that catches (sparks need drier, fuller ground than a flame does).</summary>
        public int SetAlight(double x, double y, double z, double minFuel)
        {
            if (!cfg.fire || fireLv == null) return 0;
            int c = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
            if (fireLv[c] != 0) return -1;
            if (wsd[c] > 0.0) return 0;
            RefreshPlantsIn();
            if (Fuel(c) < minFuel || RainAt(c) > 0.75 + fireDamp || fireMul < 0.05) return 0;      // (too little oxygen: nothing catches)
            Ignite(c, burning);
            if (cfg.live) PublishFire();
            return fireLv[c];
        }

        /// <summary>A lightning strike on a random patch of land: in dry weather, where there is enough to burn, it starts
        /// a wildfire.</summary>
        void Lightning()
        {
            int c = anyLand[frng.Integers(anyLand.Length)];
            SimPlanet.OffsetPoint(water.C[c * 3], water.C[c * 3 + 1], water.C[c * 3 + 2], frng.Uniform(-8, 8), frng.Uniform(-8, 8), out double x, out double y, out double z);
            c = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
            if (fireLv[c] != 0) return;
            RefreshPlantsIn();
            if (Fuel(c) < 0.35 || RainAt(c) > 0.45 + fireDamp) return;
            Ignite(c, burning);
            wildfires++;
            fireStoryT = tick + FIRE_STORY_AFTER; fireStoryCell = c;
            Event(FormattableString.Invariant($"WILDFIRE: lightning sets the {(plantsIn[c] > 0 || fireLv[c] == SimKernel.FIRE_WOOD ? "woods" : "grass")} alight at latitude {Math.Asin(Math.Min(1, Math.Abs(water.C[c * 3 + 2]) / SimPlanet.R)) * 180 / Math.PI:0}"));
        }

        /// <summary>The story moment of the latest wildfire, once it has had time to take hold: at its burning cell
        /// nearest where it started (extra = how many cells burn then).</summary>
        void WildfireStory()
        {
            fireStoryT = -1;
            if (burning.Count < 8) return;
            var C = water.C; int s = fireStoryCell, best = -1; double bd = 1e18;
            foreach (int c in burning)
            {
                if (fireLv[c] == SimKernel.FIRE_LAVA) continue;
                double d = SimPlanet.Dist3(C[c * 3], C[c * 3 + 1], C[c * 3 + 2], C[s * 3], C[s * 3 + 1], C[s * 3 + 2]);
                if (d < bd) { bd = d; best = c; }
            }
            if (best < 0 || bd > 80.0) return;
            Story(StoryEvent.Wildfire, -1, -1, new[] { C[best * 3], C[best * 3 + 1], C[best * 3 + 2] }, burning.Count);
        }

        /// <summary>The wind the fire feels: one planet-wide direction that turns slowly (a full turn in ~9,000 ticks).</summary>
        void FireWind(out double wx, out double wy, out double wz)
        {
            double a = 2 * Math.PI * tick / 9000.0 + cfg.seed;
            wx = Math.Cos(a); wy = Math.Sin(a); wz = 0.35 * Math.Sin(0.7 * a);
            double l = Math.Sqrt(wx * wx + wy * wy + wz * wz); wx /= l; wy /= l; wz /= l;
        }

        /// <summary>One step of the fire: every burning cell may set its neighbours alight (more with fuel, downwind,
        /// uphill, in dry weather) and burns down (fast in the rain); lava sets fuel round it alight.</summary>
        void SpreadStep()
        {
            RefreshPlantsIn();
            FireWind(out double wx, out double wy, out double wz);
            var C = water.C; var E = water.E; var T = water.T; int TW = PlanetWater.TW;
            double cap = burning.Count > FIRE_SOFT_CAP ? FIRE_SOFT_CAP / (double)burning.Count : 1.0;
            burnNext.Clear();
            for (int idx = 0; idx < burning.Count; idx++)
            {
                int c = burning[idx];
                byte lv = fireLv[c];
                if (lv == 0) continue;
                bool lava = lv == SimKernel.FIRE_LAVA;
                if (wsd[c] > 0.0) { Extinguish(c); continue; }                       // the water came (an epoch)
                double rain = RainAt(c);
                double dk = lava ? 1.0 : Math.Min(1.0, Math.Max(0.0, (0.8 - rain) / 0.45));
                if (dk > 0.0)
                    for (int q = 0; q < TW; q++)
                    {
                        int n = T[c * TW + q];
                        if (n < 0 || n == c || fireLv[n] != 0 || wsd[n] > 0.0) continue;
                        double f = Fuel(n);
                        if (f < FUEL_MIN) continue;
                        double p;
                        if (lava) p = 0.35 * f;
                        else
                        {
                            double dx = C[n * 3] - C[c * 3], dy = C[n * 3 + 1] - C[c * 3 + 1], dz = C[n * 3 + 2] - C[c * 3 + 2];
                            double dl = Math.Sqrt(dx * dx + dy * dy + dz * dz) + 1e-9;
                            double wk = 1.0 + 0.9 * (dx * wx + dy * wy + dz * wz) / dl;
                            double sk = 1.0 + 0.35 * Math.Min(2.0, Math.Max(-1.0, E[n] - E[c]));
                            p = FIRE_SPREAD * f * wk * sk * dk * cap * fireMul;
                        }
                        if (frng.Random() < p) Ignite(n, burnNext);
                    }
                int left = fireLeft[c] - (!lava && rain > 0.75 + fireDamp ? 3 : 1);
                if (left <= 0) Extinguish(c);
                else { fireLeft[c] = (byte)left; burnNext.Add(c); }
            }
            (burning, burnNext) = (burnNext, burning);
            if (fireRunT >= 0)
            {
                bool any = false;
                foreach (int c in burning) if (fireLv[c] != SimKernel.FIRE_LAVA) { any = true; break; }
                if (!any)
                {
                    if (cellsBurnt - fireRunCells0 >= 25)
                        Event(FormattableString.Invariant($"FIRE OUT: the fire burns itself out after {cellsBurnt - fireRunCells0} cells, {tick - fireRunT} ticks"));
                    fireRunT = -1;
                }
            }
        }

        /// <summary>The volcanoes: a quiet one waits for its next eruption; an erupting one sends its lava fronts a cell
        /// downhill each step (spreading a little sideways) and throws burning bombs round its crater.</summary>
        void VolcanoTick()
        {
            var E = water.E; var T = water.T; int TW = PlanetWater.TW;
            for (int vi = 0; vi < volcs.Length; vi++)
            {
                var v = volcs[vi];
                if (!v.erupting)
                {
                    if (tick < v.next) continue;
                    v.erupting = true; v.end = tick + (long)frng.Uniform(240, 480);
                    int nf = 2 + frng.Integers(3);
                    v.fronts.Clear(); v.runs.Clear();
                    // the lava wells up and pours over the rim where it is lowest (the notch)
                    var low = new List<int>(v.rim); low.Sort((x, y) => E[x].CompareTo(E[y]));
                    int pick0 = Math.Min(low.Count, 5);
                    for (int q = 0; q < nf && pick0 > 0; q++)
                    {
                        int st = low[frng.Integers(pick0)];
                        LavaAt(st, burning);
                        v.fronts.Add(st); v.runs.Add(0);
                    }
                    RefreshPlantsIn();
                    eruptions++;
                    var C = water.C; int c0 = v.vent;
                    Event($"VOLCANO ERUPTS: {nf} lava flows pour down its slopes");
                    Story(StoryEvent.Eruption, -1, -1, new[] { C[c0 * 3], C[c0 * 3 + 1], C[c0 * 3 + 2] }, nf);
                }
                if (tick >= v.end)
                {
                    v.erupting = false; v.fronts.Clear(); v.runs.Clear();
                    v.next = tick + 1500 + (long)frng.Exponential(Math.Max(1, cfg.eruptEvery));
                    continue;
                }
                RefreshPlantsIn();
                AdvanceFronts(v.fronts, v.runs);
                if (frng.Random() < 0.35)
                {   // a burning bomb lands round the crater
                    var C = water.C; int c0 = v.vent;
                    SimPlanet.OffsetPoint(C[c0 * 3], C[c0 * 3 + 1], C[c0 * 3 + 2], frng.Normal(0, 9), frng.Normal(0, 9), out double x, out double y, out double z);
                    int b = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
                    if (fireLv[b] == 0 && Fuel(b) >= FUEL_MIN) Ignite(b, burning);
                }
            }
        }

        /// <summary>Lava fronts (a volcano's flows, a fissure's) each move a cell downhill (spreading a little sideways); a
        /// front stops in a hollow, in water, or when it has run FLOW_MAX cells.</summary>
        void AdvanceFronts(List<int> fronts, List<int> runs)
        {
            var E = water.E; var T = water.T; int TW = PlanetWater.TW;
            for (int f = fronts.Count - 1; f >= 0; f--)
            {
                int cur = fronts[f];
                double tot = 0.0;
                for (int q = 0; q < TW; q++)
                {
                    int n = T[cur * TW + q];
                    if (n < 0 || n == cur || fireLv[n] == SimKernel.FIRE_LAVA || inCrater[n]) continue;
                    double drop = E[cur] - E[n] + 0.02;
                    if (drop > 0.0) tot += drop;
                }
                if (tot <= 0.0 || runs[f] >= FLOW_MAX) { fronts.RemoveAt(f); runs.RemoveAt(f); continue; }   // a hollow: it pools and sets
                double pick = frng.Random() * tot; int next = -1;
                for (int q = 0; q < TW; q++)
                {
                    int n = T[cur * TW + q];
                    if (n < 0 || n == cur || fireLv[n] == SimKernel.FIRE_LAVA || inCrater[n]) continue;
                    double drop = E[cur] - E[n] + 0.02;
                    if (drop <= 0.0) continue;
                    next = n; pick -= drop;
                    if (pick <= 0.0) break;
                }
                if (wsd[next] > 0.0) { fronts.RemoveAt(f); runs.RemoveAt(f); continue; }        // it hisses into the water and stops
                LavaAt(next, burning);
                fronts[f] = next; runs[f] += 1;
                if (frng.Random() < 0.3)
                {   // the flow widens: a cell beside it that isn't above it
                    int s = T[next * TW + frng.Integers(TW)];
                    if (s >= 0 && fireLv[s] != SimKernel.FIRE_LAVA && !inCrater[s] && wsd[s] <= 0.0 && E[s] <= E[next] + 0.05) LavaAt(s, burning);
                }
            }
        }

        /// <summary>The kernel's "fire near" bytes: every NFC cell within two of one where something burns (or a crater
        /// glows), so an animal there looks for it (SimKernel.FireSense) and everyone else doesn't.</summary>
        void RebuildNear()
        {
            nearDirty = false;
            foreach (int cc in nearOn) { coarseMark[cc] = 0; k.fire[SimKernel.FIRE_NEAR + cc] = 0; }
            nearOn.Clear(); coarseList.Clear();
            foreach (int c in burning) { int cc = f2c[c]; if (coarseSeen[cc] == 0) { coarseSeen[cc] = 1; coarseList.Add(cc); } }
            foreach (var v in volcs) { int cc = f2c[v.vent]; if (coarseSeen[cc] == 0) { coarseSeen[cc] = 1; coarseList.Add(cc); } }
            foreach (int cc in coarseList)
            {
                coarseSeen[cc] = 0;
                for (int ox = -2; ox <= 2; ox++)
                    for (int oy = -2; oy <= 2; oy++)
                    {
                        int n = k.nbr[cc * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        if (n < 0 || coarseMark[n] != 0) continue;
                        coarseMark[n] = 1; nearOn.Add(n); k.fire[SimKernel.FIRE_NEAR + n] = 1;
                    }
            }
        }

        int EruptMask()
        {
            int m = 0;
            for (int v = 0; v < volcs.Length && v < 31; v++) if (volcs[v].erupting) m |= 1 << v;
            return m;
        }

        void PublishFire()
        {
            if (FireCells.Length < burning.Count) FireCells = new int[Math.Max(64, burning.Count * 2)];
            int n = 0;
            foreach (int c in burning) if (fireLv[c] != 0) FireCells[n++] = c << 2 | fireLv[c];
            FireN = n; FireErupting = EruptMask(); FireAt = tick;
        }

        /// <summary>fire.bin, after its header (int32 magic, version 1, NW, frame step, volcano count, their crater cells):
        /// a frame every FIRE_REC ticks while anything burns or erupts (and one empty frame when it goes out): int32 tick,
        /// erupting volcanoes (bit mask), count, then count x int32 cell &lt;&lt; 2 | level.</summary>
        void RecordFire()
        {
            int mask = EruptMask();
            bool any = burning.Count > 0 || mask != 0;
            if (!any && fireWasOut) return;
            fireWasOut = !any;
            if (!writeReplay) return;              // live play: the viewer reads FireCells
            fireF.Write((int)tick); fireF.Write(mask);
            int n = 0; foreach (int c in burning) if (fireLv[c] != 0) n++;
            fireF.Write(n);
            foreach (int c in burning) if (fireLv[c] != 0) fireF.Write(c << 2 | fireLv[c]);
        }
    }
}
