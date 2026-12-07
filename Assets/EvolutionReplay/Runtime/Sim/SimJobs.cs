// Burst jobs around SimKernel.
//
// Serial mode (SerialStepJob): FloatMode.Strict + FloatPrecision.High keep it a faithful port of the Python step()
// (validated to ~1e-15 against Numba before the Python code was retired). Don't relax it.
//
// Parallel mode (the other jobs): already not bit-identical to Python (animals see each other as they were at the start
// of the tick), so it uses fast maths: FloatMode.Fast lets Burst reorder and vectorise arithmetic, FloatPrecision.Standard
// uses quicker sin/atan2/tanh/pow (accurate to ~3.5 ulp, far below anything the model can feel). Runs stay deterministic
// on one machine and build, but a seed no longer reproduces a parallel run made before this change.
using Unity.Burst;
using Unity.Jobs;

namespace EvolutionReplay.Sim
{
    [BurstCompile(FloatPrecision.High, FloatMode.Strict, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct SerialStepJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.StepSerial();
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct PlantsJob : IJobParallelFor
    {
        public SimKernel s;
        public void Execute(int b) => s.Plant(b);
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct GridsJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.Grids();
    }

    /// <summary>Parallel mode: Grids' per-animal and per-carcass work side by side (SimKernel.GridsPrep).</summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct GridsPrepJob : IJobParallelFor
    {
        public SimKernel s;
        public void Execute(int q) => s.GridsPrep(q);
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct GridsLinkJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.GridsLink();
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public unsafe struct SenseJob : IJobParallelFor
    {
        public SimKernel s;
        public void Execute(int i)
        {
            if (!s.alive[i]) return;
            double* inp = stackalloc double[SimKernel.NI];
            double* hid = stackalloc double[SimKernel.NH];
            double* outv = stackalloc double[SimKernel.NO];
            s.PhaseA(i, inp, hid, outv);
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct InteractJob : IJob
    {
        public SimKernel s;
        public void Execute() { if (s.parB) s.InteractTilesSerial(); else s.InteractAll(); }
    }

    // parallel interactions (SimKernel.Tiles.cs): sort into tiles, each colour's tiles side by side, then merge
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct TilePartitionJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.TilePartition();
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct InteractTileJob : IJobParallelFor
    {
        public SimKernel s; public int first;
        public void Execute(int j) => s.RunTile(first + j);
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct TileMergeJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.TileMerge();
    }

    /// <summary>The replay snapshot, packed in Burst (see SimKernel.PackSnapshot). Strict maths so the bytes
    /// are the same in serial and parallel runs.</summary>
    [BurstCompile(FloatPrecision.High, FloatMode.Strict, CompileSynchronously = true, DisableSafetyChecks = true)]
    public struct SnapshotJob : IJob
    {
        public SimKernel s;
        public void Execute() => s.PackSnapshot();
    }

    public static class SimJobs
    {
        const int GRID_N = SimKernel.MAXN > SimKernel.NCAR ? SimKernel.MAXN : SimKernel.NCAR;
        /// <summary>One tick. Parallel: look/think/move across all job workers, the rest serial (about 4x faster).
        /// Serial: exactly the Python loop.</summary>
        public static void Step(ref SimKernel s, long tick, bool parallel) => End(ref s, Begin(ref s, tick, parallel), parallel);

        /// <summary>A tick in two halves: Begin schedules plants, grids and sensing (the bulk) and returns at once, so the
        /// job workers can run them while the main thread draws a frame; End finishes them and runs the interactions.
        /// Nothing may touch the kernel's arrays in between. (Serial and profiled ticks are done whole in Begin.)</summary>
        public static JobHandle Begin(ref SimKernel s, long tick, bool parallel)
        {
            s.tick = tick;
            s.par = parallel;
            if (!parallel) { new SerialStepJob { s = s }.Run(); return default; }
            SimPlanet.SunDir(tick, out s.sx, out s.sy, out s.sz);
            if (SimProf.on)
            {   // the same chain, completed stage by stage so each can be timed
                long t0 = SimProf.Now;
                new PlantsJob { s = s }.Schedule(SimKernel.NB, 64).Complete(); SimProf.Lap(SimProf.PLANTS, ref t0);
                new GridsPrepJob { s = s }.Schedule(GRID_N, 64).Complete();
                new GridsLinkJob { s = s }.Schedule().Complete(); SimProf.Lap(SimProf.GRIDS, ref t0);
                new SenseJob { s = s }.Schedule(SimKernel.MAXN, 16).Complete(); SimProf.Lap(SimProf.SENSE, ref t0);
                if (s.parB) Interact(ref s, default).Complete();
                else new InteractJob { s = s }.Schedule().Complete();
                SimProf.Lap(SimProf.INTERACT, ref t0);
                return default;
            }
            var h = new PlantsJob { s = s }.Schedule(SimKernel.NB, 64);
            h = new GridsPrepJob { s = s }.Schedule(GRID_N, 64, h);
            h = new GridsLinkJob { s = s }.Schedule(h);
            h = new SenseJob { s = s }.Schedule(SimKernel.MAXN, 16, h);
            JobHandle.ScheduleBatchedJobs();
            return h;
        }

        public static void End(ref SimKernel s, JobHandle h, bool parallel)
        {
            if (!parallel || SimProf.on) return;
            if (s.parB) h = Interact(ref s, h);
            else h = new InteractJob { s = s }.Schedule(h);
            h.Complete();
        }

        /// <summary>Parallel interactions: the partition has to finish first (the tile counts size the jobs), then each
        /// colour's tiles side by side, one colour after another, then the merge.</summary>
        static unsafe JobHandle Interact(ref SimKernel s, JobHandle dep)
        {
            new TilePartitionJob { s = s }.Schedule(dep).Complete();
            var col = stackalloc int[9];                 // read before any tile job is scheduled (they write the same array)
            for (int c = 0; c < 9; c++) col[c] = s.ColStart(c);
            JobHandle h = default;
            for (int c = 0; c < 8; c++)
            {
                int a = col[c], n = col[c + 1] - a;
                if (n > 0) h = new InteractTileJob { s = s, first = a }.Schedule(n, 1, h);
            }
            return new TileMergeJob { s = s }.Schedule(h);
        }
    }
}
