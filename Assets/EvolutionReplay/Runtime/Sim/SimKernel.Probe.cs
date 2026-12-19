// Profiling probes (SimMenu.ProfileLive -profClone). Read-only re-runs of the per-animal neighbour scans, so their cost
// can be timed apart from the rest of the tick and "what if" variants costed without changing the sim. Nothing here is
// called by a normal run, and nothing here writes sim state: only the probe's own count/result arrays.
//
// Sense modes (parallel, one animal per index): the scan at the top of PhaseA, with counters per animal.
//   FULL       the scan as PhaseA does it (plants, carcasses, nests, animals)
//   ANIM       only the animal loop          PLANT  only the plant loop          CELLS  only walking the cells
//   ANIM_PACK  (retired: cell-sorted packed arrays for the animal loop gave nothing; the slot is kept so modes keep their numbers)
//   ANIM_K3    the animal loop, scan capped at 3 cells either side (~30 units)
//   PLANT_FAST the plant loop, distance first (skip a plant beyond scan before FoodEff)
// The results (nearest seen animal, nearest kin, caller, stranger, kin count) are written to res.
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        public const int PR_FULL = 0, PR_ANIM = 1, PR_PLANT = 2, PR_CELLS = 3, PR_ANIM_PACK = 4, PR_ANIM_K3 = 5, PR_PLANT_FAST = 6, PR_CLIMATE = 7, PR_BRAIN = 8, PR_N = 9;
        public const int PC = 8;     // counters per animal: cells, plants, carcasses, nests, animals looked at, animals within scan, seen, k
        public const int PRES = 6;   // results per animal: aa, ad, kd, cj, nk, kin_n

        public void ProbeScan(int i, int mode, double* cnt, double* res)
        {
            if (mode == PR_CLIMATE)
            {   // PhaseA's per-animal climate reads: daylight, water cell, temperature, weather, growth
                double x = pos[i * 3], y = pos[i * 3 + 1], z = pos[i * 3 + 2];
                double lt = Daylight(x, y, z, sx, sy, sz);
                int w = CellOf(x, y, z, NWW);
                double tp = Temperature(clim, x, y, z, tick, lt, elev[w]);
                Weather(clim, x, y, z, tick, out _, out double rn);
                res[1] = lt + tp + Growth(tp, rn) + wsd[w];
                return;
            }
            if (mode == PR_BRAIN)
            {   // the brain: 38 inputs -> 8 hidden -> 5 outputs (on the inputs it last had)
                int wb = i * NW; double acc = 0.0;
                double* hd = stackalloc double[NH];
                for (int h = 0; h < NH; h++) { double sm = 0.0; for (int q = 0; q < NI; q++) sm += brain[wb + q * NH + h] * ethIn[i * NI + q]; hd[h] = math.tanh(sm); }
                for (int o = 0; o < NO; o++) { double sm = 0.0; for (int h = 0; h < NH; h++) sm += brain[wb + NI * NH + h * NO + o] * hd[h]; acc += math.tanh(sm); }
                res[1] = acc;
                return;
            }
            int gi = i * NG, si = i * NS;
            double diet = genes[gi + 7];
            double px_ = pos[i * 3], py_ = pos[i * 3 + 1], pz_ = pos[i * 3 + 2];
            double hx = hdir[i * 3], hy = hdir[i * 3 + 1], hz = hdir[i * 3 + 2];
            double nx_ = px_ / R, ny_ = py_ / R, nz_ = pz_ / R;
            double lx_ = ny_ * hz - nz_ * hy, ly_ = nz_ * hx - nx_ * hz, lz_ = nx_ * hy - ny_ * hx;
            double light = Daylight(px_, py_, pz_, sx, sy, sz);
            double sight_mult = 0.4 + 0.6 * light;
            int wc = CellOf(px_, py_, pz_, NWW);
            bool wetA = wsd[wc] > 0.0;
            double dark = 1.0 - light;
            double eye_r = stats[si + 7] * math.min(1.0, sight_mult + 0.2 * stats[si + 17] * dark);
            double fov = stats[si + 8], ant_r = stats[si + 11];
            if (blind[i] > 0) eye_r = 0.0;
            double heat_r = stats[si + 23] * (0.6 + 0.4 * dark);
            double ear_r = stats[si + 24];
            eye_r = math.min(eye_r, SENSE_MAX);
            double sense = math.min(SENSE_MAX, math.max(math.max(eye_r + (eye_r > 0 ? 6.0 * dark : 0.0), ant_r), math.max(heat_r, ear_r)));
            double hear_r = CALL_HEAR + ear_r;
            double scan = math.min(SENSE_MAX, math.max(sense, hear_r));
            bool fly_now = flying[i];
            int ci = (int)acell[i];
            double meatR = math.min(KMAX * CELL, (scan + (scavenge && diet > 0.3 ? SCENT_ANT * genes[gi + 18] : 0.0)) * (1.0 + meatSmell * diet));
            int k = math.min((int)(math.max(scan, meatR) / CELL) + 1, KMAX);
            if (mode == PR_ANIM_K3) k = math.min(k, 3);
            double ch = 1.0, sh = 0.0;
            double fx = 0.0, fy = 0.0, fval = 0.0, fd = 1e9; int aa = -1; double ad = 1e9; int fb = -1;
            double fscore = 0.0, smx = 0.0, smy = 0.0;
            double kd = 1e9, kdx = 0.0, kdy = 0.0; long kin_n = 0; double ka_c = 0.0, ka_s = 0.0;
            double cdd = 1e9, cdx = 0.0, cdy = 0.0; int cj = -1;
            double nkd = 1e9; int nk = -1;
            double st4 = stats[si + 4];
            double g12 = genes[gi + 12], g13 = genes[gi + 13], g14 = genes[gi + 14];
            bool doPlant = mode == PR_FULL || mode == PR_PLANT || mode == PR_PLANT_FAST;
            bool doMeat = mode == PR_FULL;
            bool doAnim = mode == PR_FULL || mode == PR_ANIM || mode == PR_ANIM_K3;
            double nCell = 0, nPl = 0, nCar = 0, nNest = 0, nAn = 0, nAnIn = 0, nSeen = 0;
            // the furthest any animal-loop output can reach (ANIM_PACK's reject): heat, feelers, ears, eyes (at most
            // eye_r * the largest visibility + 2 * dark), calls
            double cosF = math.cos(fov); bool allF = fov >= math.PI;
            if (scan > 0)
            {
                for (int ox = -k; ox <= k; ox++)
                {
                    for (int oy = -k; oy <= k; oy++)
                    {
                        int c = nbr[ci * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                        if (c < 0) continue;
                        nCell++;
                        if (mode == PR_CELLS) { smx += bgrid_head[c] + grid_head[c] + cgrid_head[c]; continue; }
                        if (doPlant && diet < 0.95)
                        {
                            long b = bgrid_head[c];
                            while (b >= 0)
                            {
                                int bi = (int)b; nPl++;
                                if (mode == PR_PLANT_FAST)
                                {
                                    double ddx = bpos[bi * 3] - px_, ddy = bpos[bi * 3 + 1] - py_, ddz = bpos[bi * 3 + 2] - pz_;
                                    if (ddx * ddx + ddy * ddy + ddz * ddz >= scan * scan || berries[bi] * (1.0 - diet) * bval[bi] <= 0.5) { b = bgrid_next[bi]; continue; }
                                }
                                double v = berries[bi] * (1.0 - diet) * FoodEff(bkind[bi], st4, gi, fly_now, bfh[bi], bpg[bi * NPG + PG_TH], bhard[bi]) * bval[bi];
                                if (v > 0.5)
                                {
                                    Local(px_, py_, pz_, hx, hy, hz, bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], out double dx, out double dy, out double d);
                                    if (d < scan && d > 0.5) { double wsm = v / (d * (1.0 + d / 10.0)); smx += dx * wsm; smy += dy * wsm; }
                                    double sc_ = v / (d + 4.0);
                                    if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                    { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = bi; }
                                }
                                b = bgrid_next[bi];
                            }
                        }
                        if (doMeat && diet > 0.05)
                        {
                            long q = cgrid_head[c];
                            while (q >= 0)
                            {
                                int qi = (int)q; nCar++;
                                double v = cmeat[qi] * diet;
                                if (v > 0.5)
                                {
                                    Local(px_, py_, pz_, hx, hy, hz, cpos[qi * 3], cpos[qi * 3 + 1], cpos[qi * 3 + 2], out double dx, out double dy, out double d);
                                    if (d < meatR && d > 0.5) { double wsm = v / (d * (1.0 + d / 10.0)); smx += dx * wsm; smy += dy * wsm; }
                                    double sc_ = v / (d + 4.0);
                                    if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                    { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = -1; }
                                }
                                q = cgrid_next[qi];
                            }
                        }
                        if (doMeat && (diet > 0.3 || genes[gi + 32] > 0.3))
                        {
                            long nq = ngrid_head[c];
                            while (nq >= 0)
                            {
                                int nn = (int)nq; nq = ngrid_next[nn]; nNest++;
                                if (!CanRaid(i, nn, fly_now, wetA, diet)) continue;
                                double v = neggs[nn] * negg[nn] * EGG_MEAT * math.max(diet, 0.6) * 0.5;
                                if (v <= 0.5) continue;
                                Local(px_, py_, pz_, hx, hy, hz, npos[nn * 3], npos[nn * 3 + 1], npos[nn * 3 + 2], out double dx, out double dy, out double d);
                                if (d < scan && d > 0.5) { double wsm = v / (d * (1.0 + d / 10.0)); smx += dx * wsm; smy += dy * wsm; }
                                double sc_ = v / (d + 4.0);
                                if (sc_ > fscore && (d < ant_r || (d < eye_r && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov)))
                                { fscore = sc_; fd = d; fx = dx; fy = dy; fval = v; fb = -1; }
                            }
                        }
                        if (!doAnim) continue;
                        long jl = grid_head[c];
                        while (jl >= 0)
                        {
                            int j = (int)jl;
                            if (j != i)
                            {
                                nAn++;
                                Local(px_, py_, pz_, hx, hy, hz, OPos(j, 0), OPos(j, 1), OPos(j, 2), out double dx, out double dy, out double d);
                                if (d < scan) nAnIn++;
                                double er_j = eye_r > 0 ? eye_r * stats[j * NS + 16] + 2.0 * stats[j * NS + 17] * dark : 0.0;
                                bool seen = d < heat_r;
                                if (!OBurrowed(j))
                                    seen = seen || d < ant_r || (d < ear_r && OLastSpd(j) > 0.05) ||
                                           (d < er_j && math.abs(math.atan2(dx * -sh + dy * ch, dx * ch + dy * sh)) < fov);
                                double kcd = 1e9;
                                if (seen) { nSeen++; int gj = j * NG; kcd = math.abs(genes[gj + 12] - g12) + math.abs(genes[gj + 13] - g13) + math.abs(genes[gj + 14] - g14); }
                                if (d < ad && seen && (!preyNonKin || !SameKind(i, j, kcd))) { ad = d; aa = j; }
                                if (OCall(j) > 0 && d < hear_r && d < cdd) { cdd = d; cdx = dx; cdy = dy; cj = j; }
                                if (seen && kcd >= KIN_CD && d < nkd) { nkd = d; nk = j; }
                                if (seen && kcd < KIN_CD)
                                {
                                    if (d < kd) { kd = d; kdx = dx; kdy = dy; }
                                    if (d < KIN_NEAR)
                                    {
                                        kin_n += 1;
                                        ka_c += OHdir(j, 0) * hx + OHdir(j, 1) * hy + OHdir(j, 2) * hz;
                                        ka_s += OHdir(j, 0) * lx_ + OHdir(j, 1) * ly_ + OHdir(j, 2) * lz_;
                                    }
                                }
                            }
                            jl = grid_next[j];
                        }
                    }
                }
            }
            cnt[0] = nCell; cnt[1] = nPl; cnt[2] = nCar; cnt[3] = nNest; cnt[4] = nAn; cnt[5] = nAnIn; cnt[6] = nSeen; cnt[7] = k;
            res[0] = aa; res[1] = ad + ka_c + ka_s + smx + smy + fx + fy + fval + fd + fb + kdx + kdy + cdx + cdy; res[2] = kd; res[3] = cj; res[4] = nk; res[5] = kin_n;
        }

        // ---------------------------------------------------------------- PhaseB's searches, read-only
        /// <summary>PhaseB's eat search for i (3x3 cells: plants with FoodEff + distance, carcasses, nests in reach),
        /// without eating. Returns a checksum.</summary>
        public double ProbeEat(int i)
        {
            int gi = i * NG, si = i * NS;
            double diet = genes[gi + 7], s = 0.0;
            bool fly = flying[i];
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            double reach = stats[si + 4] + 1.0;
            int cn_ = CellOf(px, py, pz, NFC);
            for (int ox = -1; ox < 2; ox++)
                for (int oy = -1; oy < 2; oy++)
                {
                    int c = nbr[cn_ * NBR_W + (ox + KMAX) * KS + oy + KMAX];
                    if (c < 0) continue;
                    if (diet < 0.95)
                        for (long b = bgrid_head[c]; b >= 0; b = bgrid_next[(int)b])
                        {
                            int bi = (int)b;
                            double eff = FoodEff(bkind[bi], st(si + 4), gi, fly, bfh[bi], bpg[bi * NPG + PG_TH], bhard[bi]);
                            if (bfallow[bi] == 0 && eff > 0.0 && Dist3(bpos[bi * 3], bpos[bi * 3 + 1], bpos[bi * 3 + 2], px, py, pz) < reach) s += eff;
                        }
                    if (diet > 0.05 && !fly)
                        for (long q = cgrid_head[c]; q >= 0; q = cgrid_next[(int)q])
                        {
                            int qi = (int)q;
                            if (cmeat[qi] > 0.0 && Dist3(cpos[qi * 3], cpos[qi * 3 + 1], cpos[qi * 3 + 2], px, py, pz) < reach) s += cmeat[qi];
                        }
                    if (diet > 0.3 || genes[gi + 32] > 0.3)
                        for (long nq = ngrid_head[c]; nq >= 0; nq = ngrid_next[(int)nq])
                        {
                            int nn = (int)nq;
                            if (Dist3(npos[nn * 3], npos[nn * 3 + 1], npos[nn * 3 + 2], px, py, pz) < reach) s += 1.0;
                        }
                }
            return s;
        }
        double st(int q) => stats[q];

        /// <summary>Stores' scans for i, without moving any food: returns how many store slots it would look at.</summary>
        public double ProbeStores(int i, out double sum)
        {
            int si = i * NS, gi = i * NG;
            double max = stats[si + 3], diet = genes[gi + 7], looked = 0; sum = 0.0;
            double px = pos[i * 3], py = pos[i * 3 + 1], pz = pos[i * 3 + 2];
            StoreTarget(i, out double tx, out double ty, out double tz);
            double dT = Dist3(px, py, pz, tx, ty, tz);
            if (dT > STORE_NEAR) return 0;
            if (carry[i] > 0.0 && dT < STORE_DROP)
                for (int s = 0; s < NSTORE; s++) { looked++; if (storeFood[s] > 0.0) sum += Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tx, ty, tz); }
            if (diet < 0.95 && energy[i] < STORE_HUNGRY * max)
                for (int s = 0; s < NSTORE; s++)
                {
                    looked++;
                    if (storeFood[s] <= 0.0) continue;
                    sum += Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], px, py, pz);
                }
            return looked;
        }

        /// <summary>Would i call FindMate this tick (PhaseB's breeding gate, as for an ordinary animal)?</summary>
        public bool ProbeWouldSeekMate(int i)
        {
            int si = i * NS, gi = i * NG;
            if (!mating || preg[i] > 0 || nestOf[i] >= 0 || age[i] <= 100) return false;
            double child_cost = 12.0 * stats[si + 0];
            double gate = math.max(0.7 * stats[si + 3], 2.5 * child_cost);
            if (meatBreed > 0.0)
            {
                double mt = meatBreed * math.saturate((genes[gi + 7] - 0.5) / 0.4);
                if (mt > 0.0) gate = math.lerp(gate, math.min(gate, child_cost + 0.3 * stats[si + 3]), mt);
            }
            return energy[i] > gate;
        }
        public int ProbeFindMate(int i) => FindMate(i);
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public unsafe struct ProbeSenseJob : IJobParallelFor
    {
        public SimKernel s; public int mode;
        [NativeDisableParallelForRestriction] public NativeArray<double> cnt, res;
        public void Execute(int i)
        {
            if (!s.alive[i]) return;
            double* c = stackalloc double[SimKernel.PC]; double* r = stackalloc double[SimKernel.PRES];
            s.ProbeScan(i, mode, c, r);
            for (int q = 0; q < SimKernel.PC; q++) cnt[i * SimKernel.PC + q] = c[q];
            for (int q = 0; q < SimKernel.PRES; q++) res[i * SimKernel.PRES + q] = r[q];
        }
    }

    /// <summary>PhaseB's searches, serial as in InteractAll. what: 0 eat, 1 stores, 2 mate (FindMate for every animal that
    /// would call it), 3 everything PhaseB loops over but nothing (the bare loop). out: [0] checksum, [1] count.</summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct ProbeInteractJob : IJob
    {
        public SimKernel s; public int what; public NativeArray<double> outv;
        public void Execute()
        {
            double sum = 0, n = 0;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!s.alive[i] || s.newborn[i]) continue;
                if (what == 0) { if (!s.burrowed[i]) { sum += s.ProbeEat(i); n++; } }
                else if (what == 1) { if (!s.burrowed[i]) { n += s.ProbeStores(i, out double q); sum += q; } }
                else if (what == 2) { if (s.ProbeWouldSeekMate(i)) { sum += s.ProbeFindMate(i); n++; } }
                else { sum += s.energy[i]; n++; }
            }
            outv[0] = sum; outv[1] = n;
        }
    }
}
