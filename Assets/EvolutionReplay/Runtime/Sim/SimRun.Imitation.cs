// Imitation (SimConfig.imitation): the young copy what adults do.
//
// Every IMIT_EVERY ticks each young animal (younger than its learning window: the window gene x WINDOW_MAX ticks) picks a
// model among the adult look-alikes (colour within KIN_CD, at least TEACH_AGE old) within KIN_NEAR of it: with the chance
// set by its model gene the best forager among them (BrainSync's food score), otherwise its parent if it is there. It then
// takes one learning step (SimKernel.Teach) on its lived brain toward what the model just did (turn, speed, call), in the
// model's situation (the model's inputs this tick). Like all learning it only re-plugs triggers (which colours and calls
// set off which inherited response), so what spreads is what to eat and whom to fear, never how to run. The rate is SOCIAL_LR x its social
// gene. Only the lived brain changes, so a habit spreads only by being copied, never by birth: a tradition that its holders
// stop showing dies out within a generation.
// Copying alone discovers nothing (Rogers' paradox): what is worth copying comes from adults that learned from their own
// meals (SimKernel.learnOn) or were born with good instincts.
// Uses its own dice (not the sim's), so turning imitation off leaves everything else rolling the same.
using System;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int IMIT_EVERY = 10;
        const double WINDOW_MAX = 2000.0, SOCIAL_LR = 0.5, IMIT_NEAR = 15.0;
        Random imitRng;
        // forgetting: every FORGET_EVERY ticks each animal's learned triggers (cue weights: lived - inherited) shrink by
        // FORGET, a half-life of ~3,000 ticks. A habit that isn't kept up by experience or copying fades back to instinct.
        const int FORGET_EVERY = 10;
        static readonly double FORGET = Math.Pow(0.5, FORGET_EVERY / 3000.0);
        // habituation: an animal that sees a stranger and hasn't been bitten for HABIT_SAFE ticks loses its learned fear of
        // animal colours (cue weights 35-37) faster, a half-life of ~700 ticks of such harmless company. Harmless neighbours
        // stop being frightening; hunters that bite now and then stay feared.
        const long HABIT_SAFE = 200;
        static readonly double HABIT = Math.Pow(0.5, FORGET_EVERY / 700.0);
        void Forget()
        {
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int wb = i * NWB;
                bool calm = k.tick - k.painT[i] > HABIT_SAFE && (k.ethIn[i * NI + 35] != 0f || k.ethIn[i * NI + 36] != 0f || k.ethIn[i * NI + 37] != 0f);
                for (int q = 0; q < NI; q++)
                {
                    if (!SimKernel.IsCue(q)) continue;
                    double f = calm && SimKernel.CueOf(q) == SimKernel.CUE_ANIMAL ? FORGET * HABIT : FORGET;
                    for (int h = 0; h < SimKernel.NH; h++)
                    {
                        int w = wb + q * SimKernel.NH + h;
                        double g = k.gbrain[w];
                        k.brain[w] = g + f * (k.brain[w] - g);
                    }
                }
            }
        }
        public long imitations, imitParent;          // since the run began: copies made, of them from the parent

        void Imitate()
        {
            imitRng ??= new Random(cfg.seed * 7919 + 17);
            const int R = 2;                         // cells of CELL = 10 either side: covers IMIT_NEAR
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int gi = i * NG;
                double soc = k.genes[gi + SimKernel.G_SOCIAL];
                if (soc <= 0.0 || k.age[i] >= WINDOW_MAX * k.genes[gi + SimKernel.G_WINDOW]) continue;
                double px = k.pos[i * 3], py = k.pos[i * 3 + 1], pz = k.pos[i * 3 + 2];
                double g12 = k.genes[gi + 12], g13 = k.genes[gi + 13], g14 = k.genes[gi + 14];
                int best = -1, par = -1; double bestS = double.NegativeInfinity;
                int cn = SimPlanet.CellOf(px, py, pz, NFC);
                for (int ox = -R; ox <= R; ox++)
                    for (int oy = -R; oy <= R; oy++)
                    {
                        int c = k.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        long jl = c >= 0 ? k.grid_head[c] : -1;
                        while (jl >= 0)
                        {
                            int j = (int)jl; jl = k.grid_next[j];
                            if (j == i || !k.alive[j] || k.age[j] < TEACH_AGE) continue;
                            int gj = j * NG;
                            if (Math.Abs(k.genes[gj + 12] - g12) + Math.Abs(k.genes[gj + 13] - g13) + Math.Abs(k.genes[gj + 14] - g14) >= SimKernel.KIN_CD) continue;
                            if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], px, py, pz) >= IMIT_NEAR) continue;
                            if (k.ids[j] == k.parent[i]) par = j;
                            if (score[j] > bestS) { best = j; bestS = score[j]; }
                        }
                    }
                int m = par >= 0 && imitRng.NextDouble() >= k.genes[gi + SimKernel.G_MODEL] ? par : best;
                if (m < 0) continue;
                int mo = m * NO;
                k.Teach(i, k.ethIn, m * NI, k.ethOut[mo + 0], k.ethOut[mo + 1], k.ethOut[mo + 4], true, SOCIAL_LR * soc, SimKernel.CUE_ALL);
                imitations++; if (m == par) imitParent++;
            }
        }
    }
}
