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
        public void Execute() => s.InteractAll();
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
        /// <summary>One tick. Parallel: look/think/move across all job workers, the rest serial (about 4x faster).
        /// Serial: exactly the Python loop.</summary>
        public static void Step(ref SimKernel s, long tick, bool parallel)
        {
            s.tick = tick;
            s.par = parallel;
            if (!parallel) { new SerialStepJob { s = s }.Run(); return; }
            SimPlanet.SunDir(tick, out s.sx, out s.sy, out s.sz);
            var h = new PlantsJob { s = s }.Schedule(SimKernel.NB, 64);
            h = new GridsJob { s = s }.Schedule(h);
            h = new SenseJob { s = s }.Schedule(SimKernel.MAXN, 16, h);
            h = new InteractJob { s = s }.Schedule(h);
            h.Complete();
        }
    }
}
