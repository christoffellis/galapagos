// Brain sync (an experiment): close relatives share what their brains know.
//
// By default brains never learn within a life; a child copies its parent's inherited weights with a few mutations, so a good brain spreads
// only as fast as its owner breeds. With SimConfig.brainSync, every syncEvery ticks each animal looks at the close
// relatives around it and pulls its weights a step (syncRate) toward the best forager among them. It pulls only the lived
// brain (SimKernel.brain): children inherit gbrain, so what was learned this way dies with the learner. (Until Nov 2026
// the pulled brain was inherited: Lamarckian, and it lowered survival.) "Close relative" means all three of:
//   - kin by look: colour within SimKernel.KIN_CD (the likeness herds and packs already go by)
//   - near: within syncNear (a herd mate it can watch)
//   - kin by brain: weights within syncBrainDist (RMS per weight). Two brains are only blended if they share most of
//     their ancestry; averaging unrelated nets gives mush, since hidden units are in no particular order.
// The forager score is food energy taken in per tick (plants, carcasses, bites, eggs), smoothed over ~200 ticks.
// A teacher must be at least TEACH_AGE old (so its score means something) and score at least 10% better than the
// learner; the young (below TEACH_AGE) learn from the best elder near them whatever their own score.
//
// brain.csv is written by every run, synced or not, so the two can be compared: intake per animal per tick, births,
// deaths by cause, mean age at death, hunters, brain spread, and how many syncs happened.
using System;
using System.Globalization;
using System.IO;
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int TEACH_AGE = 300, BRAIN_LOG = 500;
        const double TEACH_MARGIN = 1.1;
        readonly double[] score = new double[MAXN];
        float[] brainBuf;
        StreamWriter brainLog;
        // this BRAIN_LOG window
        double wIntake, wIntakeH, wIntakeG; long wAnimalTicks, wTicksH, wTicksG, wBirths, wStarve, wOld, wKilled, wSyncs; double wDeathAge, wPull;

        void SyncBorn(int i) { k.intake[i] = 0; score[i] = 0; }

        void BrainTick(int nEv)
        {
            if (brainLog == null)
            {
                brainLog = new StreamWriter(Path.Combine(cfg.outDir, "brain.csv"));
                brainLog.WriteLine("tick,pop,intake_rate,intake_hunter,intake_grazer,births,starved,old_age,killed,mean_death_age,starve_share,hunters,brain_spread,syncs,mean_pull,mated,alone,rotten_eaten,rotten_by_tolerant,tolerant_meat_eaters");
            }
            for (int e = 0; e < nEv; e++)
            {
                int code = (int)k.ev_buf[e * 3], i = (int)k.ev_buf[e * 3 + 1];
                if (code == EV_BIRTH) wBirths++;
                else if (code == EV_STARVE || code == EV_OLD || code == EV_KILLED)
                {
                    if (code == EV_STARVE) wStarve++; else if (code == EV_OLD) wOld++; else wKilled++;
                    wDeathAge += k.age[i];
                    Collect(i);
                    k.intake[i] = 0;
                }
            }
            if (tick % cfg.syncEvery == 0) Sync();
            if (tick % BRAIN_LOG == 0) LogBrains();
        }

        // fold an animal's intake since the last sync into the window's totals
        void Collect(int i)
        {
            double v = k.intake[i];
            long t = Math.Max(1, Math.Min(cfg.syncEvery, k.age[i]));
            wIntake += v;
            if (k.genes[i * NG + 7] > 0.6) { wIntakeH += v; wTicksH += t; } else { wIntakeG += v; wTicksG += t; }
        }

        void Sync()
        {
            // scores: food per tick over this window, smoothed
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                long a = k.age[i];
                double rate = k.intake[i] / Math.Max(1, Math.Min(cfg.syncEvery, a));
                score[i] = a <= cfg.syncEvery ? rate : 0.75 * score[i] + 0.25 * rate;
                Collect(i);
                k.intake[i] = 0;
            }
            if (!cfg.brainSync) return;
            if (brainBuf == null) brainBuf = new float[MAXN * NWB];
            k.brain.CopyTo(brainBuf);                    // everyone learns from the brains as they were before this sync
            double maxD2 = cfg.syncBrainDist * cfg.syncBrainDist * NWB, near = cfg.syncNear;
            const int R = 2;                             // cells of CELL = 10 either side: covers syncNear 15
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int gi = i * NG;
                double px = k.pos[i * 3], py = k.pos[i * 3 + 1], pz = k.pos[i * 3 + 2];
                double g12 = k.genes[gi + 12], g13 = k.genes[gi + 13], g14 = k.genes[gi + 14];
                double bar = k.age[i] < TEACH_AGE ? double.NegativeInfinity : score[i] * TEACH_MARGIN;
                int best = -1; double bestS = bar;
                int cn = SimPlanet.CellOf(px, py, pz, NFC);
                for (int ox = -R; ox <= R; ox++)
                    for (int oy = -R; oy <= R; oy++)
                    {
                        int c = k.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        long jl = c >= 0 ? k.grid_head[c] : -1;
                        while (jl >= 0)
                        {
                            int j = (int)jl; jl = k.grid_next[j];
                            if (j == i || !k.alive[j] || k.age[j] < TEACH_AGE || score[j] <= bestS) continue;
                            int gj = j * NG;
                            if (Math.Abs(k.genes[gj + 12] - g12) + Math.Abs(k.genes[gj + 13] - g13) + Math.Abs(k.genes[gj + 14] - g14) >= SimKernel.KIN_CD) continue;
                            if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], px, py, pz) >= near) continue;
                            double d2 = 0; int bi = i * NWB, bj = j * NWB;
                            for (int q = 0; q < NWB && d2 <= maxD2; q++) { double dq = brainBuf[bj + q] - brainBuf[bi + q]; d2 += dq * dq; }
                            if (d2 > maxD2) continue;
                            best = j; bestS = score[j];
                        }
                    }
                if (best < 0) continue;
                double moved = 0; int ii = i * NWB, bb = best * NWB;
                for (int q = 0; q < NWB; q++)
                {
                    double step = cfg.syncRate * (brainBuf[bb + q] - brainBuf[ii + q]);
                    k.brain[ii + q] = (float)(brainBuf[ii + q] + step);
                    moved += step * step;
                }
                wSyncs++; wPull += math.sqrt(moved / NWB);
            }
        }

        void LogBrains()
        {
            int pop = 0, hunters = 0, tolerant = 0;
            var mean = new double[NWB];
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                pop++; if (k.genes[i * NG + 7] > 0.6) hunters++;
                if (k.genes[i * NG + 7] > 0.3 && k.genes[i * NG + 33] >= 0.3) tolerant++;
                for (int q = 0; q < NWB; q++) mean[q] += k.brain[i * NWB + q];
            }
            double spread = 0;
            if (pop > 0)
            {
                for (int q = 0; q < NWB; q++) mean[q] /= pop;
                for (int i = 0; i < MAXN; i++)
                {
                    if (!k.alive[i]) continue;
                    double d2 = 0; for (int q = 0; q < NWB; q++) { double dq = k.brain[i * NWB + q] - mean[q]; d2 += dq * dq; }
                    spread += math.sqrt(d2 / NWB);
                }
                spread /= pop;
            }
            wAnimalTicks = wTicksH + wTicksG;
            long deaths = wStarve + wOld + wKilled;
            string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
            brainLog.WriteLine(string.Join(",", tick, pop, F(wIntake / Math.Max(1, wAnimalTicks)), F(wIntakeH / Math.Max(1, wTicksH)), F(wIntakeG / Math.Max(1, wTicksG)),
                wBirths, wStarve, wOld, wKilled, F(wDeathAge / Math.Max(1, deaths)), F(wStarve / (double)Math.Max(1, deaths)), hunters, F(spread), wSyncs, F(wPull / Math.Max(1, wSyncs)),
                F(k.xstat[0]), F(k.xstat[1]), F(k.xstat[2]), F(k.xstat[3]), tolerant));
            for (int q = 0; q < 4; q++) k.xstat[q] = 0;
            brainLog.Flush();
            wIntake = wIntakeH = wIntakeG = wDeathAge = wPull = 0; wTicksH = wTicksG = wBirths = wStarve = wOld = wKilled = wSyncs = 0;
        }
    }
}
