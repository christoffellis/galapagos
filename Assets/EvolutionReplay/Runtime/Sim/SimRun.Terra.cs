using System;
using System.Collections.Generic;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    /// <summary>Live play, the world tools (EvoReplayDirector.Terra): the player reshapes the planet and sets off natural
    /// disasters. Everything here runs on the main thread between ticks (each call settles a tick in flight first).
    ///
    /// The land is PlanetWater.E (per water cell); every change goes on to the kernel's copies (k.elev, k.grad), the cells'
    /// climate, the plants standing there and the sea's outline at once (GroundChanged), and the water is worked out again
    /// on a worker shortly after (TerraFrame: rivers, lakes and the sea fill the new shape; it replaces the newest water
    /// epoch, LiveFeed.waterRedo). The viewer reads which cells changed (TakeTerraChanges) to redraw the ground there.
    ///
    /// Disasters: a new volcano (built into the ground as ShapeVolcanoes builds them, erupting at once), an asteroid (a
    /// crater with a raised rim, a blast that kills and flattens, a fireball that sets the country round alight), an earth
    /// fissure (a trench along a line that fills with lava and sends flows downhill for a while). Rivers: a line the player
    /// drew from a spring, carved into the land as a valley, then a river like the land's own (it meanders and floods).
    /// None of it is deterministic with the run's seed: it happens when the player says.</summary>
    public sealed partial class SimRun
    {
        public enum TerraBrush { Raise, Lower, Smooth, Flatten, Mountain }

        /// <summary>Bumped on every change to the land (or the water worked out for it).</summary>
        public int TerraVersion { get; private set; }
        /// <summary>The viewer holds this while a brush stroke goes on: the water waits for the stroke to end.</summary>
        public bool TerraHold;
        /// <summary>The water is being worked out again for the reshaped land (the viewer may show it).</summary>
        public bool TerraWaterBusy => terraTask != null || terraWaterWanted || water.Filling;

        System.Threading.Tasks.Task<WaterNext> terraTask;
        bool terraWaterWanted;
        double terraLastEdit;
        static readonly System.Diagnostics.Stopwatch terraClock = System.Diagnostics.Stopwatch.StartNew();
        int[] tMark; int tGen;
        bool[] tChangedMark;
        readonly List<int> tChanged = new List<int>();          // changed since the viewer last asked
        readonly List<int> tWater = new List<int>();            // changed since the standing water was last worked out
        bool[] tWaterMark;
        long fillTick = -1;                                     // the tick the holes filling were last moved on to
        readonly List<int> tCells = new List<int>(), tExt = new List<int>();
        double[] tOld;                                          // scratch: heights before a smoothing step
        int[] tOldMark; int tOldGen;                            // which cells tOld holds this step

        sealed class OpenFissure
        {
            public int[] line;
            public long end;
            public readonly List<int> fronts = new List<int>(), runs = new List<int>();
        }
        readonly List<OpenFissure> fissures = new List<OpenFissure>();
        const double TERRA_MIN = -45.0, TERRA_MAX = 90.0, MOUNTAIN_TOP = 70.0;

        // ---------------------------------------------------------------- cells round a point
        /// <summary>The water cells within r (straight-line, sim space) of a point, found by walking out from its cell.</summary>
        List<int> CellsWithin(double x, double y, double z, double r, List<int> into, bool keep = false)
        {
            if (!keep) into.Clear();
            tMark ??= new int[nwc];
            if (++tGen == int.MaxValue) { Array.Clear(tMark, 0, tMark.Length); tGen = 1; }
            var T = water.T; var C = water.C; int TW = PlanetWater.TW;
            int c0 = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
            int head = into.Count;
            foreach (int c in into) tMark[c] = tGen;
            if (tMark[c0] != tGen) { tMark[c0] = tGen; into.Add(c0); }
            double r2 = (r + 1.5) * (r + 1.5);
            while (head < into.Count)
            {
                int c = into[head++];
                for (int q = 0; q < TW; q++)
                {
                    int n = T[c * TW + q];
                    if (n < 0 || tMark[n] == tGen) continue;
                    tMark[n] = tGen;
                    double dx = C[n * 3] - x, dy = C[n * 3 + 1] - y, dz = C[n * 3 + 2] - z;
                    if (dx * dx + dy * dy + dz * dz <= r2) into.Add(n);
                }
            }
            return into;
        }

        double CellDist(int c, double x, double y, double z)
        {
            var C = water.C;
            double dx = C[c * 3] - x, dy = C[c * 3 + 1] - y, dz = C[c * 3 + 2] - z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // ---------------------------------------------------------------- after the land changed
        /// <summary>The land at these cells has changed: the gradient there and round them, the kernel's copies, the
        /// cells' climate, the plants standing there, the sea's outline; the water is worked out again soon.</summary>
        void GroundChanged(List<int> cells)
        {
            if (cells.Count == 0) return;
            var E = water.E; var G = water.G; var T = water.T; int TW = PlanetWater.TW;
            tChangedMark ??= new bool[nwc];
            landEdited ??= new bool[nwc]; foreach (int c in cells) landEdited[c] = true;        // (SimRun.Save)
            // the cells and their neighbours: their gradients lean on the changed heights
            tExt.Clear();
            tMark ??= new int[nwc];
            if (++tGen == int.MaxValue) { Array.Clear(tMark, 0, tMark.Length); tGen = 1; }
            foreach (int c in cells)
                for (int q = 0; q < TW; q++)
                {
                    int n = T[c * TW + q];
                    if (n >= 0 && tMark[n] != tGen) { tMark[n] = tGen; tExt.Add(n); }
                }
            water.RegradeCells(tExt);
            var CW = water.C;
            foreach (int c in tExt)
            {
                k.elev[c] = E[c];
                k.grad[c * 3] = G[c * 3]; k.grad[c * 3 + 1] = G[c * 3 + 1]; k.grad[c * 3 + 2] = G[c * 3 + 2];
            }
            foreach (int c in cells)
            {
                cellTemp[c] = SimPlanet.Temperature(k.clim, CW[c * 3], CW[c * 3 + 1], CW[c * 3 + 2], 0, 0.5, E[c]);
                if (!tChangedMark[c]) { tChangedMark[c] = true; tChanged.Add(c); }
            }
            // the standing water follows once a frame (TerraFrame -> FlushTerraWater), not every dab of a brush
            tWaterMark ??= new bool[nwc];
            foreach (int c in cells) if (!tWaterMark[c]) { tWaterMark[c] = true; tWater.Add(c); }
            // the plants standing on the changed ground: their height (their climate) follows it
            foreach (int c in cells) tMark[c] = -tGen;           // (a second stamp: "changed", without another array)
            for (int b = 0; b < NB; b++)
            {
                if (k.bfallow[b] != 0) continue;
                int c = WCell(b);
                if (tMark[c] == -tGen) k.belev[b] = E[c];
            }
            TerraVersion++;
            terraWaterWanted = true;
            terraLastEdit = terraClock.Elapsed.TotalSeconds;
        }

        /// <summary>The cells whose ground changed since the last call (the viewer redraws them); clears the list.</summary>
        public void TakeTerraChanges(List<int> into)
        {
            into.Clear();
            foreach (int c in tChanged) { into.Add(c); tChangedMark[c] = false; }
            tChanged.Clear();
        }

        // ---------------------------------------------------------------- the water, again
        /// <summary>Once a frame (main thread, between ticks): the water for the reshaped land is worked out on a worker
        /// (after a short pause once the editing stops, and not alongside an epoch's), and goes in when it is done.</summary>
        public void TerraFrame()
        {
            if (mirror) return;                                    // (a guest's land and water come from the host)
            FlushTerraWater();
            if (water.Filling)
            {   // holes filling: their levels rise with the sim's time (paused, they wait)
                if (fillTick < 0) fillTick = tick;
                if (tick > fillTick)
                {
                    if (water.AdvanceFills(tick - fillTick)) { terraWaterWanted = true; terraLastEdit = terraClock.Elapsed.TotalSeconds; }
                    DrownFilling();
                }
                fillTick = tick;
            }
            else fillTick = -1;
            if (terraTask != null)
            {
                PumpWater();
                if (terraTask.IsCompleted) FinishTerra();
                return;
            }
            if (!terraWaterWanted || TerraHold || waterTask != null) return;
            if (terraClock.Elapsed.TotalSeconds - terraLastEdit < 0.35) return;
            terraWaterWanted = false;
            HookWaterJobs();
            var st = water.TakeStanding();
            terraTask = System.Threading.Tasks.Task.Run(() => ComputeWater(st));
        }

        readonly List<int> fillPlants = new List<int>();     // the plants standing in holes that are filling

        /// <summary>Land plants the rising water of a filling hole has reached are drowned as it reaches them (as an epoch
        /// drowns them: deeper than their water tolerance allows), not when the hole has filled.</summary>
        void DrownFilling()
        {
            var st = water.stand; var E = water.E;
            for (int q = fillPlants.Count - 1; q >= 0; q--)
            {
                int b = fillPlants[q];
                if (k.bfallow[b] != 0 || k.bkind[b] == K_KELP) { fillPlants.RemoveAt(q); continue; }
                int c = WCell(b);
                float lv = st[c];
                if (float.IsNaN(lv) || lv - E[c] < 0.25 + 2.0 * k.bpg[b * NPG + PG_WR]) continue;
                k.bvig[b] = 0.0; k.berries[b] = 0.0; k.bfallow[b] = 1;
                fillPlants.RemoveAt(q);
            }
        }

        /// <summary>The standing water for the land reshaped since the last call (sea, lakes, holes starting to fill):
        /// stand follows at once, and the viewer's water with it. Main thread, between ticks.</summary>
        void FlushTerraWater()
        {
            if (tWater.Count == 0) return;
            water.TerraWater(tWater);
            foreach (int c in tWater) tWaterMark[c] = false;
            tWater.Clear();
            if (water.Filling && fillTick < 0) fillTick = tick;
            fillPlants.Clear();
            if (water.Filling)
                for (int b = 0; b < NB; b++)
                    if (k.bfallow[b] == 0 && k.bkind[b] != K_KELP && water.InFill(WCell(b))) fillPlants.Add(b);
        }

        void FinishTerra()
        {
            var t = terraTask; terraTask = null; water.jobHook = null;
            if (t.IsFaulted) { UnityEngine.Debug.LogException(t.Exception.InnerException ?? t.Exception); return; }
            ApplyWater(t.Result, false);
            if (cfg.fire) RefreshPlantsIn();
            TerraVersion++;
        }

        /// <summary>Let a refresh of the water in flight finish (before anything else touches the water's rivers).</summary>
        void SettleTerra()
        {
            if (terraTask == null) return;
            while (!terraTask.IsCompleted) { PumpWater(); System.Threading.Thread.Yield(); }
            PumpWater();
            FinishTerra();
        }

        // ---------------------------------------------------------------- brushes
        /// <summary>A dab of a brush at a point (sim space): radius r, with a smooth falloff to its edge. amount: metres
        /// (Raise, Lower, Mountain) or how far toward the result (Smooth, Flatten: 0..1) at its middle. target: the level
        /// Flatten levels to.</summary>
        public void Sculpt(double x, double y, double z, double r, double amount, TerraBrush brush, double target = 0.0)
        {
            if (r <= 0.0 || amount <= 0.0) return;
            Settle();
            var E = water.E; var T = water.T; int TW = PlanetWater.TW;
            CellsWithin(x, y, z, r, tCells);
            if (brush == TerraBrush.Smooth)
            {   // the neighbourhood as it was, so the result doesn't depend on the order the cells are visited
                tOld ??= new double[nwc]; tOldMark ??= new int[nwc];
                if (++tOldGen == int.MaxValue) { Array.Clear(tOldMark, 0, tOldMark.Length); tOldGen = 1; }
                foreach (int c in tCells) { tOld[c] = E[c]; tOldMark[c] = tOldGen; }
            }
            for (int q = tCells.Count - 1; q >= 0; q--)
            {
                int c = tCells[q];
                double d = CellDist(c, x, y, z);
                if (d >= r) { tCells.RemoveAt(q); continue; }
                double t = 1.0 - d / r, w = t * t * (3.0 - 2.0 * t);
                double e = E[c];
                switch (brush)
                {
                    case TerraBrush.Raise: e += amount * w; break;
                    case TerraBrush.Lower: e -= amount * w; break;
                    case TerraBrush.Mountain:
                    {   // ridges and peaks, not a smooth bump: a ridged noise over the brush, sharper toward the top
                        var C = water.C;
                        double n = Ridged(C[c * 3], C[c * 3 + 1], C[c * 3 + 2]);
                        // growth eases off toward MOUNTAIN_TOP (no plateau where TERRA_MAX would clip it flat)
                        double room = Math.Max(0.0, 1.0 - Math.Max(0.0, e) / MOUNTAIN_TOP);
                        e += amount * w * (0.25 + 1.5 * n * n) * room * room;
                        break;
                    }
                    case TerraBrush.Smooth:
                    {
                        double s = 0; int m = 0;
                        for (int nq = 0; nq < TW; nq++)
                        {
                            int nb = T[c * TW + nq];
                            if (nb < 0) continue;
                            s += tOldMark[nb] == tOldGen ? tOld[nb] : E[nb]; m++;
                        }
                        if (m > 0) e += (s / m - e) * Math.Min(1.0, amount * w);
                        break;
                    }
                    case TerraBrush.Flatten: e += (target - e) * Math.Min(1.0, amount * w); break;
                }
                E[c] = Math.Min(TERRA_MAX, Math.Max(TERRA_MIN, e));
            }
            GroundChanged(tCells);
        }

        /// <summary>The land's height at a point (sim space), from the cell it falls in.</summary>
        public double GroundAt(double x, double y, double z) => water.E[SimPlanet.CellOf(x, y, z, PlanetWater.NW)];

        // ridged value noise over the sphere (the mountain brush): 0 in the valleys .. 1 on the ridge lines
        static double Hash3(int x, int y, int z)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + z * 1274126177;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777215.0;
            }
        }
        static double Noise3(double x, double y, double z)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            double L(int a, int b, int c) => Hash3(ix + a, iy + b, iz + c);
            double Lerp(double a, double b, double t) => a + (b - a) * t;
            double x00 = Lerp(L(0, 0, 0), L(1, 0, 0), fx), x10 = Lerp(L(0, 1, 0), L(1, 1, 0), fx);
            double x01 = Lerp(L(0, 0, 1), L(1, 0, 1), fx), x11 = Lerp(L(0, 1, 1), L(1, 1, 1), fx);
            return Lerp(Lerp(x00, x10, fy), Lerp(x01, x11, fy), fz);
        }
        static double Ridged(double x, double y, double z)
        {
            double s = 0, a = 0.55, f = 1.0 / 26.0, tot = 0;
            for (int o = 0; o < 3; o++)
            {
                double n = 1.0 - Math.Abs(2.0 * Noise3(x * f + o * 17.3, y * f + o * 5.1, z * f + o * 11.7) - 1.0);
                s += a * n * n; tot += a; a *= 0.5; f *= 2.1;
            }
            return s / tot;
        }

        // ---------------------------------------------------------------- disasters
        /// <summary>A new volcano bursts out of the ground at a point (sim space): its cone and crater built into the land
        /// as the planet's own are, lava in the crater for good, and an eruption at once. why: what stopped it (false).</summary>
        public bool AddVolcano(double x, double y, double z, out string why)
        {
            why = null;
            if (!cfg.fire || fireLv == null) { why = "Fire is off in this world"; return false; }
            if (volcs.Length >= 31) { why = "There are as many volcanoes as the world can hold"; return false; }
            Settle();
            int v = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
            if (wsd[v] > 0.0) { why = "A volcano needs dry land"; return false; }
            var C = water.C;
            foreach (var o in volcs)
                if (SimPlanet.Dist3(C[v * 3], C[v * 3 + 1], C[v * 3 + 2], C[o.vent * 3], C[o.vent * 3 + 1], C[o.vent * 3 + 2]) < 2.2 * CRATER_R + 6.0)
                { why = "Too close to another volcano's crater"; return false; }
            ShapeVent(v, frng.Uniform(0, 2 * Math.PI), out var crater, out var rim);
            int n0 = volcs.Length;
            water.volcanoVents = Append(water.volcanoVents ?? new int[0], v);
            water.volcanoCrater = Append(water.volcanoCrater ?? new int[0][], crater);
            water.volcanoRim = Append(water.volcanoRim ?? new int[0][], rim);
            var vol = new Volcano { vent = v, rim = rim, next = tick };      // it erupts at the next fire step
            volcs = Append(volcs, vol);
            VolcanoVents = Append(VolcanoVents, v);
            var all = new List<int>(CraterCells);
            foreach (int c in crater)
            {
                fireLv[c] = SimKernel.FIRE_LAVA; k.fire[c] = SimKernel.FIRE_LAVA; burntAt[c] = int.MaxValue / 2;
                BurnPlantsNow(c);
                if (!inCrater[c]) { inCrater[c] = true; all.Add(c); }
            }
            fireLv[v] = SimKernel.FIRE_LAVA; k.fire[v] = SimKernel.FIRE_LAVA; burntAt[v] = int.MaxValue / 2;
            if (!inCrater[v]) { inCrater[v] = true; all.Add(v); }
            CellsWithin(C[v * 3], C[v * 3 + 1], C[v * 3 + 2], CRATER_R, tCells);
            foreach (int c in tCells) if (CellDist(c, C[v * 3], C[v * 3 + 1], C[v * 3 + 2]) < CRATER_R) inCrater[c] = true;
            CraterCells = all.ToArray();
            CellsWithin(C[v * 3], C[v * 3 + 1], C[v * 3 + 2], CONE_R + 2.0, tCells);
            GroundChanged(tCells);
            nearDirty = true; RebuildNear();
            Event($"NEW VOLCANO: the ground swells into a cone and breaks open (volcano {n0 + 1})");
            if (cfg.live) PublishFire();
            return true;
        }

        /// <summary>An asteroid strikes at a point (sim space). r: the crater's radius (metres). Out to 2 r the blast kills
        /// every animal and flattens every plant; out to 3.2 r the fireball sets what can burn alight; the crater floor is
        /// molten for a while. Returns how many animals died.</summary>
        public int Asteroid(double x, double y, double z, double r)
        {
            Settle();
            r = Math.Max(4.0, r);
            double depth = Math.Min(0.32 * r, 16.0), rimH = 0.32 * depth;
            CellsWithin(x, y, z, 2.6 * r, tCells);
            var E = water.E;
            foreach (int c in tCells)
            {
                double d = CellDist(c, x, y, z), u = d / r, rimX = (d - r) / (0.35 * r);
                double dh = rimH * Math.Exp(-rimX * rimX);                    // the raised rim, and ejecta thinning outward
                if (u < 1.0) dh -= depth * (1.0 - u * u);
                else dh += 0.25 * rimH * Math.Exp(-(u - 1.0) * 1.2);
                E[c] = Math.Min(TERRA_MAX, Math.Max(TERRA_MIN, E[c] + dh));
            }
            GroundChanged(tCells);
            // the blast: everyone within 2 r dies (counted as burnt: the fireball)
            int killed = 0; double rk = 2.0 * r, rk2 = rk * rk;
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                double dx = k.pos[i * 3] - x, dy = k.pos[i * 3 + 1] - y, dz = k.pos[i * 3 + 2] - z;
                if (dx * dx + dy * dy + dz * dz > rk2) continue;
                k.energy[i] = -1e9; k.drain[i * SimKernel.DR + 4] = 1e12;
                killed++;
            }
            if (cfg.fire && fireLv != null)
            {
                RefreshPlantsIn(); plantsInT = -(1L << 40);
                CellsWithin(x, y, z, 3.2 * r, tCells);
                foreach (int c in tCells)
                {
                    double d = CellDist(c, x, y, z);
                    if (d < 2.0 * r) BurnPlantsNow(c);
                    if (wsd[c] > 0.0 || fireLv[c] != 0) continue;
                    if (d < 0.75 * r) LavaAt(c, burning);                         // the floor: molten rock, cooling over a few thousand ticks
                    else if (d < 3.2 * r && frng.Random() < 0.85 * (1.0 - d / (3.2 * r)) + 0.1 && Fuel(c) >= FUEL_MIN) Ignite(c, burning);
                }
                nearDirty = true;
                if (cfg.live) PublishFire();
            }
            Event(FormattableString.Invariant($"ASTEROID: an impact blasts a crater {2 * r:0} m across; {killed} animals die in the blast"));
            return killed;
        }

        /// <summary>An earth fissure from a to b (sim space, on the ground): a trench splits the land along the line and
        /// fills with lava, which wells up for a while and sends flows downhill. width: the trench's half width.</summary>
        public void Fissure(double ax, double ay, double az, double bx, double by, double bz, double width = 2.6)
        {
            Settle();
            double R = SimPlanet.R;
            double al = Math.Sqrt(ax * ax + ay * ay + az * az), bl = Math.Sqrt(bx * bx + by * by + bz * bz);
            double ux = ax / al, uy = ay / al, uz = az / al, vx = bx / bl, vy = by / bl, vz = bz / bl;
            double ang = Math.Acos(Math.Max(-1.0, Math.Min(1.0, ux * vx + uy * vy + uz * vz)));
            double len = ang * R;
            int steps = Math.Max(2, (int)Math.Ceiling(len / 1.0) + 1);
            // points along the great circle, and the cells near the line (with their distance to it)
            var pts = new double[steps * 3];
            for (int s = 0; s < steps; s++)
            {
                double t = s / (double)(steps - 1);
                double sa = Math.Sin(ang), wa = ang < 1e-6 ? 1 - t : Math.Sin((1 - t) * ang) / sa, wb = ang < 1e-6 ? t : Math.Sin(t * ang) / sa;
                double px = ux * wa + vx * wb, py = uy * wa + vy * wb, pz = uz * wa + vz * wb, pl = Math.Sqrt(px * px + py * py + pz * pz);
                pts[s * 3] = px / pl * R; pts[s * 3 + 1] = py / pl * R; pts[s * 3 + 2] = pz / pl * R;
            }
            var dist = new Dictionary<int, double>();
            double reach = width + 5.0;
            for (int s = 0; s < steps; s += 2)
            {
                double px = pts[s * 3], py = pts[s * 3 + 1], pz = pts[s * 3 + 2];
                CellsWithin(px, py, pz, reach, tCells);
                foreach (int c in tCells)
                {
                    double d = CellDist(c, px, py, pz);
                    if (!dist.TryGetValue(c, out double o) || d < o) dist[c] = d;
                }
            }
            var E = water.E;
            var changed = new List<int>(dist.Count);
            var line = new List<int>();
            foreach (var kv in dist)
            {
                int c = kv.Key; double d = kv.Value;
                if (d > reach) continue;
                double dh = 0.0, lipX = (d - width) / 1.6;
                if (d < width) dh -= 3.2 * (1.0 - (d / width) * (d / width));    // the trench
                dh += 0.9 * Math.Exp(-lipX * lipX);                                  // its torn lips, pushed up
                E[c] = Math.Min(TERRA_MAX, Math.Max(TERRA_MIN, E[c] + dh));
                changed.Add(c);
                if (d < 0.8 * width) line.Add(c);
            }
            GroundChanged(changed);
            var f = new OpenFissure { line = line.ToArray(), end = tick + (long)(cfg.fire ? frng.Uniform(700, 1300) : 0) };
            if (cfg.fire && fireLv != null)
            {
                RefreshPlantsIn(); plantsInT = -(1L << 40);
                foreach (int c in line)
                {
                    if (wsd[c] > 0.0) continue;
                    LavaAt(c, burning);
                    fireLeft[c] = (byte)(180 + frng.Integers(70));
                }
                fissures.Add(f);
                nearDirty = true;
                if (cfg.live) PublishFire();
            }
            Event(FormattableString.Invariant($"FISSURE: the ground splits open for {len:0} m and lava wells up"));
        }

        /// <summary>Every fire step (FireTick): an open fissure keeps its lava molten, now and then sends a new flow down
        /// from a point along it, and spits burning spatter; it closes (and cools) when its time is up.</summary>
        void FissureTick()
        {
            for (int fi = fissures.Count - 1; fi >= 0; fi--)
            {
                var f = fissures[fi];
                if (tick >= f.end || f.line.Length == 0) { fissures.RemoveAt(fi); continue; }
                foreach (int c in f.line)
                {
                    if (wsd[c] > 0.0) continue;
                    if (fireLv[c] != SimKernel.FIRE_LAVA) LavaAt(c, burning);
                    if (fireLeft[c] < 60) fireLeft[c] = 60;
                }
                if (f.fronts.Count < 3 + f.line.Length / 40 && frng.Random() < 0.25)
                {
                    int st = f.line[frng.Integers(f.line.Length)];
                    f.fronts.Add(st); f.runs.Add(0);
                }
                RefreshPlantsIn();
                AdvanceFronts(f.fronts, f.runs);
                if (frng.Random() < 0.3)
                {   // spatter: a burning clot lands beside the crack
                    var C = water.C; int c0 = f.line[frng.Integers(f.line.Length)];
                    SimPlanet.OffsetPoint(C[c0 * 3], C[c0 * 3 + 1], C[c0 * 3 + 2], frng.Normal(0, 6), frng.Normal(0, 6), out double x, out double y, out double z);
                    int b = SimPlanet.CellOf(x, y, z, PlanetWater.NW);
                    if (fireLv[b] == 0 && Fuel(b) >= FUEL_MIN) Ignite(b, burning);
                }
            }
        }

        /// <summary>The plants in cell c are destroyed now (blast, a new cone), whatever the last plant tick said.</summary>
        void BurnPlantsNow(int c)
        {
            if (plantsIn == null) return;
            if (plantsIn[c] == 0)
            {   // the cached count may be stale: look anyway
                int cc = f2c[c];
                for (int ox = -1; ox < 2; ox++)
                    for (int oy = -1; oy < 2; oy++)
                    {
                        int n = k.nbr[cc * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        for (long b = n >= 0 ? k.bgrid_head[n] : -1; b >= 0; b = k.bgrid_next[(int)b])
                        {
                            int bi = (int)b;
                            if (k.bfallow[bi] != 0 || k.bkind[bi] == K_KELP || WCell(bi) != c) continue;
                            k.bvig[bi] = 0.0; k.berries[bi] = 0.0; k.bfallow[bi] = 400; plantsBurnt++;
                        }
                    }
                return;
            }
            BurnPlants(c);
        }

        // ---------------------------------------------------------------- rivers
        /// <summary>A river the player drew: pts (sim space, 3 per point) from its spring to where it ends. Its valley is
        /// carved into the land (the water level falling all the way, a V-shaped valley either side, as the land's own
        /// rivers were carved), then it runs like them. why: what stopped it (false).</summary>
        public bool AddRiver(double[] pts, out string why)
        {
            why = null;
            int m = pts.Length / 3;
            if (m < 2) { why = "Draw the river further first"; return false; }
            double len = 0;
            for (int i = 1; i < m; i++) len += SimPlanet.Dist3(pts[i * 3 - 3], pts[i * 3 - 2], pts[i * 3 - 1], pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);
            if (len < 20.0) { why = "A river needs to run at least 20 m"; return false; }
            Settle();
            SettleTerra();
            if (waterTask != null) { while (!waterTask.IsCompleted) { PumpWater(); System.Threading.Thread.Yield(); } PumpWater(); }   // (it reads the rivers)
            FlushTerraWater();               // (the sea as the land is now: does it run to the sea?)
            var E = water.E;
            // the water level along it: never rising, just under the ground, at least sea level where it reaches the sea
            var lev = new double[m];
            double run = double.MaxValue;
            for (int i = 0; i < m; i++)
            {
                int c = SimPlanet.CellOf(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2], PlanetWater.NW);
                run = Math.Min(run - 0.012, E[c] - 0.3);
                lev[i] = run;
            }
            int last = SimPlanet.CellOf(pts[(m - 1) * 3], pts[(m - 1) * 3 + 1], pts[(m - 1) * 3 + 2], PlanetWater.NW);
            bool toSea = water.ocean[last];
            if (toSea) for (int i = 0; i < m; i++) lev[i] = Math.Max(lev[i], 0.02 - 0.0001 * (m - i));
            // the valley: each cell near the line down to its nearest point's level, rising 0.32 per metre out to 16 m
            const double VALLEY = 16.0;
            var best = new Dictionary<int, double>();
            for (int i = 0; i < m; i++)
            {
                double px = pts[i * 3], py = pts[i * 3 + 1], pz = pts[i * 3 + 2];
                CellsWithin(px, py, pz, VALLEY, tCells);
                foreach (int c in tCells)
                {
                    double d = CellDist(c, px, py, pz);
                    if (d > VALLEY) continue;
                    double floor = lev[i] + 0.35 + 0.32 * d;
                    if (!best.TryGetValue(c, out double o) || floor < o) best[c] = floor;
                }
            }
            var changed = new List<int>(best.Count);
            foreach (var kv in best)
            {
                int c = kv.Key;
                if (water.ocean[c] || E[c] <= kv.Value) continue;
                E[c] = Math.Max(TERRA_MIN, kv.Value);
                changed.Add(c);
            }
            GroundChanged(changed);
            water.AddRiver(pts, 900.0, (uint)(water.rivers.Count * 7919 + tick));
            terraWaterWanted = true; terraLastEdit = -1.0;       // the water at once (no editing to wait for)
            TerraVersion++;
            Event(FormattableString.Invariant($"NEW RIVER: a river runs {len:0} m from its spring{(toSea ? " to the sea" : "")}"));
            return true;
        }

        static T[] Append<T>(T[] a, T v)
        {
            var b = new T[a.Length + 1];
            Array.Copy(a, b, a.Length);
            b[a.Length] = v;
            return b;
        }
    }
}
