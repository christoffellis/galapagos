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
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        const int IMIT_EVERY = 10;
        const double WINDOW_MAX = 2000.0, SOCIAL_LR = 0.5, IMIT_NEAR = 15.0;
        Random imitRng;
        readonly int[] learners = new int[MAXN];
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
            // in Burst, one animal per worker: each changes only its own weights (strict maths: the same numbers as ever)
            var s = k;
            new ForgetJob { s = s, forget = FORGET, forgetCalm = FORGET * HABIT, safe = HABIT_SAFE }.Schedule(MAXN, 64).Complete();
        }

        [BurstCompile(FloatPrecision.High, FloatMode.Strict, CompileSynchronously = true, DisableSafetyChecks = true)]
        struct ForgetJob : IJobParallelFor
        {
            public SimKernel s; public double forget, forgetCalm; public long safe;
            public void Execute(int i)
            {
                if (!s.alive[i]) return;
                int wb = i * NWB;
                bool calm = s.tick - s.painT[i] > safe && (s.ethIn[i * NI + 35] != 0f || s.ethIn[i * NI + 36] != 0f || s.ethIn[i * NI + 37] != 0f);
                for (int q = 0; q < NI; q++)
                {
                    if (!SimKernel.IsCue(q)) continue;
                    double f = calm && SimKernel.CueOf(q) == SimKernel.CUE_ANIMAL ? forgetCalm : forget;
                    for (int h = 0; h < SimKernel.NH; h++)
                    {
                        int w = wb + q * SimKernel.NH + h;
                        double g = s.gbrain[w];
                        s.brain[w] = (float)(g + f * (s.brain[w] - g));
                    }
                }
            }
        }

        public long imitations, imitParent;          // since the run began: copies made, of them from the parent
        // Imitate's working arrays: each learner's cell (-1: not learning now), and the model it found: the best forager
        // and its parent among the adult look-alikes near it (-1: none); the forager scores
        NativeArray<int> imitCell, imitBest, imitPar; NativeArray<double> scoreN;

        void Imitate()
        {
            imitRng ??= new Random(cfg.seed * 7919 + 17);
            if (!imitCell.IsCreated)
            {
                imitCell = new NativeArray<int>(MAXN, Allocator.Persistent); imitBest = new NativeArray<int>(MAXN, Allocator.Persistent);
                imitPar = new NativeArray<int>(MAXN, Allocator.Persistent); scoreN = new NativeArray<double>(MAXN, Allocator.Persistent);
            }
            long tp = SimProf.Now;
            // who is learning now (alive, social, within its window), and the cell it is in (worked out here, as ever)
            for (int i = 0; i < MAXN; i++)
            {
                int c = -1;
                if (k.alive[i])
                {
                    int gi = i * NG;
                    if (!(k.genes[gi + SimKernel.G_SOCIAL] <= 0.0 || k.age[i] >= WINDOW_MAX * k.genes[gi + SimKernel.G_WINDOW]))
                        c = SimPlanet.CellOf(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], NFC);
                }
                imitCell[i] = c;
            }
            // each learner's models, found side by side in Burst (the search only reads: nothing it looks at is taught)
            SimProf.Lap(SimProf.I_CELLS, ref tp);
            scoreN.CopyFrom(score);
            var s = k;
            new ImitateFindJob { s = s, score = scoreN, cell = imitCell, best = imitBest, par = imitPar }.Schedule(MAXN, 32).Complete();
            SimProf.Lap(SimProf.I_FIND, ref tp);
            // then, in slot order as ever (the same dice), each picks its parent or the best...
            for (int i = 0; i < MAXN; i++)
            {
                int m = -1;
                if (imitCell[i] >= 0)
                {
                    int gi = i * NG;
                    int best = imitBest[i], par = imitPar[i];
                    m = par >= 0 && imitRng.NextDouble() >= k.genes[gi + SimKernel.G_MODEL] ? par : best;
                    if (m >= 0) { imitations++; if (m == par) imitParent++; }
                }
                imitBest[i] = m;                                   // now: the model it copies (-1: none)
            }
            // ...and takes its step toward it, side by side (each changes only its own lived brain). Still managed code, not
            // Burst: Burst's tanh can differ from Mono's in the last bit, and that would change every run from here on.
            int nl = 0;
            for (int i = 0; i < MAXN; i++) if (imitBest[i] >= 0) learners[nl++] = i;
            var model = imitBest;
            System.Threading.Tasks.Parallel.For(0, nl, j =>
            {
                int i = learners[j], m = model[i], mo = m * NO;
                s.Teach(i, s.ethIn, m * NI, s.ethOut[mo + 0], s.ethOut[mo + 1], s.ethOut[mo + 4], true, SOCIAL_LR * s.genes[i * NG + SimKernel.G_SOCIAL], SimKernel.CUE_ALL);
            });
            SimProf.Lap(SimProf.I_TEACH, ref tp);
        }

        void DisposeImitation()
        {
            if (imitCell.IsCreated) { imitCell.Dispose(); imitBest.Dispose(); imitPar.Dispose(); scoreN.Dispose(); }
        }

        /// <summary>A learner's models: among the adult look-alikes (colour within KIN_CD, TEACH_AGE or older) within
        /// IMIT_NEAR, the best forager (the first of the highest score) and its parent.</summary>
        [BurstCompile(FloatPrecision.High, FloatMode.Strict, CompileSynchronously = true, DisableSafetyChecks = true)]
        struct ImitateFindJob : IJobParallelFor
        {
            public SimKernel s;
            [ReadOnly] public NativeArray<double> score; [ReadOnly] public NativeArray<int> cell;
            public NativeArray<int> best, par;
            public void Execute(int i)
            {
                int cn = cell[i];
                best[i] = -1; par[i] = -1;
                if (cn < 0) return;
                const int R = 2;                         // cells of CELL = 10 either side: covers IMIT_NEAR
                int gi = i * NG;
                double px = s.pos[i * 3], py = s.pos[i * 3 + 1], pz = s.pos[i * 3 + 2];
                double g12 = s.genes[gi + 12], g13 = s.genes[gi + 13], g14 = s.genes[gi + 14];
                int b = -1, p = -1; double bestS = double.NegativeInfinity;
                for (int ox = -R; ox <= R; ox++)
                    for (int oy = -R; oy <= R; oy++)
                    {
                        int c = s.nbr[cn * SimKernel.NBR_W + (ox + KMAX) * SimKernel.KS + oy + KMAX];
                        long jl = c >= 0 ? s.grid_head[c] : -1;
                        while (jl >= 0)
                        {
                            int j = (int)jl; jl = s.grid_next[j];
                            if (j == i || !s.alive[j] || s.age[j] < TEACH_AGE) continue;
                            int gj = j * NG;
                            if (math_abs(s.genes[gj + 12] - g12) + math_abs(s.genes[gj + 13] - g13) + math_abs(s.genes[gj + 14] - g14) >= SimKernel.KIN_CD) continue;
                            if (SimPlanet.Dist3(s.pos[j * 3], s.pos[j * 3 + 1], s.pos[j * 3 + 2], px, py, pz) >= IMIT_NEAR) continue;
                            if (s.ids[j] == s.parent[i]) p = j;
                            if (score[j] > bestS) { b = j; bestS = score[j]; }
                        }
                    }
                best[i] = b; par[i] = p;
            }
            static double math_abs(double v) => Math.Abs(v);
        }
    }
}
