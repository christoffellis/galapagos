// Scaling profile (SimMenu.ProfileLive -profClone 2500,3500,5000): at the end of a profiled run, crowd the planet with
// copies of the living animals (each beside its original: more animals in the same places, as a bigger population would
// live) and time real ticks at each population, then the read-only probes (SimKernel.Probe.cs) on that state.
// Measurement only: the run is thrown away afterwards.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using EvolutionReplay.Sim;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

namespace EvolutionReplay.Editor
{
    public static class EvoProfScale
    {
        const int MAXN = SimKernel.MAXN;

        static void CopySlice<T>(NativeArray<T> a, int stride, int src, int dst) where T : struct
        {
            for (int q = 0; q < stride; q++) a[dst * stride + q] = a[src * stride + q];
        }

        /// <summary>One copier per per-animal NativeArray of the kernel (its length a multiple of MAXN).</summary>
        internal static List<Action<int, int>> Copiers(SimKernel k)
        {
            var list = new List<Action<int, int>>();
            object boxed = k;
            var gm = typeof(EvoProfScale).GetMethod(nameof(CopySlice), BindingFlags.NonPublic | BindingFlags.Static);
            foreach (var f in typeof(SimKernel).GetFields())
            {
                var ft = f.FieldType;
                if (!ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(NativeArray<>)) continue;
                if (f.Name == "ev_buf" || f.Name == "snapBuf") continue;
                object arr = f.GetValue(boxed);
                if (!(bool)ft.GetProperty("IsCreated").GetValue(arr)) continue;
                int len = (int)ft.GetProperty("Length").GetValue(arr);
                if (len == 0 || len % MAXN != 0) continue;
                int stride = len / MAXN;
                var m = gm.MakeGenericMethod(ft.GetGenericArguments()[0]);
                list.Add((s, d) => m.Invoke(null, new object[] { arr, stride, s, d }));
            }
            return list;
        }

        internal static int TopUp(SimRun run, List<Action<int, int>> copiers, int target, Random rng)
        {
            var k = run.k;
            var alive = new List<int>();
            for (int i = 0; i < MAXN; i++) if (k.alive[i]) alive.Add(i);
            int n = alive.Count, made = 0;
            for (int dst = 0; dst < MAXN && n < target; dst++)
            {
                if (k.alive[dst]) continue;
                int src = alive[rng.Next(alive.Count)];
                foreach (var c in copiers) c(src, dst);
                k.ids[dst] = k.next_id[0]; k.next_id[0] = k.next_id[0] + 1;
                k.nestOf[dst] = -1; k.dead_tick[dst] = -1; k.newborn[dst] = false;
                // beside the original: 2-8 units off along the ground, same height above the centre
                double px = k.pos[dst * 3], py = k.pos[dst * 3 + 1], pz = k.pos[dst * 3 + 2];
                double r = Math.Sqrt(px * px + py * py + pz * pz);
                double nx = px / r, ny = py / r, nz = pz / r;
                double tx = rng.NextDouble() - 0.5, ty = rng.NextDouble() - 0.5, tz = rng.NextDouble() - 0.5;
                double dp = tx * nx + ty * ny + tz * nz; tx -= dp * nx; ty -= dp * ny; tz -= dp * nz;
                double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz) + 1e-9, step = 2.0 + 6.0 * rng.NextDouble();
                px += tx / tl * step; py += ty / tl * step; pz += tz / tl * step;
                double r2 = Math.Sqrt(px * px + py * py + pz * pz);
                px *= r / r2; py *= r / r2; pz *= r / r2;
                k.pos[dst * 3] = px; k.pos[dst * 3 + 1] = py; k.pos[dst * 3 + 2] = pz;
                double hx = k.hdir[dst * 3], hy = k.hdir[dst * 3 + 1], hz = k.hdir[dst * 3 + 2];
                nx = px / r; ny = py / r; nz = pz / r;
                double hd = hx * nx + hy * ny + hz * nz; hx -= hd * nx; hy -= hd * ny; hz -= hd * nz;
                double hl = Math.Sqrt(hx * hx + hy * hy + hz * hz) + 1e-9;
                k.hdir[dst * 3] = hx / hl; k.hdir[dst * 3 + 1] = hy / hl; k.hdir[dst * 3 + 2] = hz / hl;
                n++; made++;
            }
            return made;
        }

        // ---- whole-kernel snapshot (every NativeArray field, and the RNG's), for timing PhaseB again and again from one state
        static NativeArray<T> CloneArr<T>(NativeArray<T> a) where T : struct => new NativeArray<T>(a, Allocator.Persistent);
        static void RestoreArr<T>(NativeArray<T> dst, NativeArray<T> src) where T : struct => dst.CopyFrom(src);
        static void FreeArr<T>(NativeArray<T> a) where T : struct => a.Dispose();

        sealed class Snap
        {
            readonly List<(object live, object copy, Type t)> arrs = new List<(object, object, Type)>();
            static MethodInfo M(string n, Type t) => typeof(EvoProfScale).GetMethod(n, BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(t);
            void Add(object arr, Type ft)
            {
                if (!(bool)ft.GetProperty("IsCreated").GetValue(arr)) return;
                var t = ft.GetGenericArguments()[0];
                arrs.Add((arr, M(nameof(CloneArr), t).Invoke(null, new[] { arr }), t));
            }
            public Snap(SimKernel k)
            {
                object boxed = k;
                foreach (var f in typeof(SimKernel).GetFields())
                {
                    var ft = f.FieldType;
                    if (ft.IsGenericType && ft.GetGenericTypeDefinition() == typeof(NativeArray<>)) Add(f.GetValue(boxed), ft);
                }
                Add(k.rng.mt, k.rng.mt.GetType()); Add(k.rng.meta, k.rng.meta.GetType()); Add(k.rng.gauss, k.rng.gauss.GetType());
            }
            public void Restore() { foreach (var a in arrs) M(nameof(RestoreArr), a.t).Invoke(null, new[] { a.live, a.copy }); }
            public void Free() { foreach (var a in arrs) M(nameof(FreeArr), a.t).Invoke(null, new[] { a.copy }); }
        }

        /// <summary>The next tick's PhaseB timed from one state, whole and with each section skipped (SimKernel.probeSkip).</summary>
        static void InteractAblation(SimRun run, Action<string> log)
        {
            var k = run.k;
            k.tick = run.tick + 1; k.par = true;
            SimPlanet.SunDir(k.tick, out k.sx, out k.sy, out k.sz);
            new PlantsJob { s = k }.Schedule(SimKernel.NB, 64).Complete();
            new GridsPrepJob { s = k }.Schedule(SimKernel.MAXN, 64).Complete();
            new GridsLinkJob { s = k }.Schedule().Complete();
            new SenseJob { s = k }.Schedule(SimKernel.MAXN, 16).Complete();
            var snap = new Snap(k);
            try
            {
                int[] masks = { 0, 1, 2, 4, 8, 16, 32, 63 };
                string[] names = { "whole", "-alarmLesson", "-eat", "-stores", "-attack", "-reproduce", "-nestTick", "-all six" };
                double whole = 0;
                var sb = new StringBuilder("  interact ablation (ms, one tick, serial):");
                for (int m = 0; m < masks.Length; m++)
                {
                    double best = double.MaxValue;
                    for (int r = 0; r < 5; r++)
                    {
                        snap.Restore();
                        k.probeSkip = masks[m];
                        var sw = Stopwatch.StartNew();
                        new InteractJob { s = k }.Schedule().Complete();
                        best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                    }
                    if (m == 0) { whole = best; sb.Append($" whole {F(best)}"); }
                    else sb.Append($"  {names[m]} saves {F(whole - best)}");
                }
                log(sb.ToString());
                snap.Restore(); k.probeSkip = 0;
                new InteractJob { s = k }.Schedule().Complete();     // finish the tick (its events go unread: measurement only)
            }
            finally { snap.Free(); }
        }

        static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        public static bool abEyes, abHalf;   // the second same-state pass flips eye rays instead of the parallel PhaseB

        public static void Run(SimRun run, string targets, int ticksPer, bool ablate, Action<string> log)
        {
            var rng = new Random(12345);
            var copiers = Copiers(run.k);
            log($"SCALE copiers {copiers.Count}, job workers {JobsUtility.JobWorkerCount}, kernel {Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<SimKernel>()} bytes");
            var cnt = new NativeArray<double>(MAXN * SimKernel.PC, Allocator.Persistent);
            var res = new NativeArray<double>(MAXN * SimKernel.PRES, Allocator.Persistent);
            var outv = new NativeArray<double>(2, Allocator.Persistent);
            try
            {
                var list = new List<int> { 0 };
                foreach (var t in targets.Split(',')) list.Add(int.Parse(t));
                foreach (int target in list)
                {
                    int made = target > 0 ? TopUp(run, copiers, target, rng) : 0;
                    for (int w = 0; w < 10; w++) { if (target > 0) TopUp(run, copiers, target, rng); run.Tick(); }
                    // ---- real ticks; with parB, the same ticks again from the same state with the serial PhaseB (A/B on one state)
                    Snap ab = run.k.parB || abEyes || abHalf ? new Snap(run.k) : null;
                    bool parB0 = run.k.parB, eyes0 = run.k.eyes, half0 = run.k.halfSense; int mate0 = run.k.mateEvery;
                    for (int pass = 0; pass < (ab != null ? 2 : 1); pass++)
                    {
                        if (pass == 1) { ab.Restore(); if (abHalf) run.k.halfSense = !half0; else if (abEyes) run.k.eyes = !eyes0; else { run.k.parB = false; run.k.mateEvery = 1; } }
                        SimProf.Reset();
                        long popSum = 0;
                        var sw = Stopwatch.StartNew();
                        for (int t = 0; t < ticksPer; t++) { run.Tick(); popSum += run.Population; }
                        double ms = sw.Elapsed.TotalMilliseconds;
                        string mode = ab == null ? "" : abHalf ? (run.k.halfSense ? " [half-rate sensing]" : " [full sensing]") + (pass == 1 ? " same start" : "") : abEyes ? (run.k.eyes ? " [eye rays]" : " [nearest answers]") + (pass == 1 ? " same start" : "")
                                     : pass == 0 ? " [parallel PhaseB]" : " [serial PhaseB, same start]";
                        log($"SCALE target {target} (cloned {made}) mean pop {popSum / ticksPer}{mode}: {ticksPer / (ms / 1000):0} ticks/s, {ms / ticksPer:0.00} ms/tick");
                        log("  " + SimProf.Report(ms));
                    }
                    if (ab != null) { ab.Restore(); run.k.parB = parB0; run.k.eyes = eyes0; run.k.halfSense = half0; run.k.mateEvery = mate0; ab.Free(); }
                    // ---- probes on the state now (the grids are the last tick's)
                    var k = run.k;
                    int pop = 0; for (int i = 0; i < MAXN; i++) if (k.alive[i]) pop++;
                    const int REP = 8;
                    double T(Func<JobHandle> job) { job().Complete(); var s = Stopwatch.StartNew(); for (int r = 0; r < REP; r++) job().Complete(); return s.Elapsed.TotalMilliseconds / REP; }
                    var sb = new StringBuilder($"  probes pop {pop} (ms/tick, parallel):");
                    string[] names = { "full", "anim", "plant", "cells", "animPack", "animK3", "plantFast", "climate", "brain" };
                    double[] avg = new double[SimKernel.PC];
                    for (int mode = 0; mode < SimKernel.PR_N; mode++)
                    {
                        if (mode == SimKernel.PR_ANIM_PACK) continue;          // retired
                        int md = mode;
                        double tm = T(() => new ProbeSenseJob { s = k, mode = md, cnt = cnt, res = res }.Schedule(MAXN, 16));
                        sb.Append($"  {names[mode]} {F(tm)}");
                        if (mode == SimKernel.PR_FULL)
                            for (int i = 0; i < MAXN; i++) if (k.alive[i]) for (int q = 0; q < SimKernel.PC; q++) avg[q] += cnt[i * SimKernel.PC + q] / pop;
                    }
                    // the full scan on the main thread alone: how well the parallel phases spread over the cores
                    int workers = JobsUtility.JobWorkerCount;
                    JobsUtility.JobWorkerCount = 0;
                    double t1 = T(() => new ProbeSenseJob { s = k, mode = SimKernel.PR_FULL, cnt = cnt, res = res }.Schedule(MAXN, 16));
                    JobsUtility.JobWorkerCount = workers;
                    sb.Append($"  | full on 1 thread {F(t1)}");
                    log(sb.ToString());
                    log($"  per animal (full scan): cells {F(avg[0])}, plants {F(avg[1])}, carcasses {F(avg[2])}, nests {F(avg[3])}, animals looked at {F(avg[4])}, of them within scan {F(avg[5])}, seen {F(avg[6])}, k {F(avg[7])}");
                    var isb = new StringBuilder("  interact probes (ms/tick, serial):");
                    string[] inames = { "eat", "stores", "mate", "bareLoop" };
                    for (int w = 0; w < 4; w++)
                    {
                        int ww = w;
                        double tm = T(() => new ProbeInteractJob { s = k, what = ww, outv = outv }.Schedule());
                        isb.Append($"  {inames[w]} {F(tm)} (n {outv[1]:0})");
                    }
                    log(isb.ToString());
                    if (ablate) InteractAblation(run, log);
                }
            }
            finally { cnt.Dispose(); res.Dispose(); outv.Dispose(); }
        }
    }
}
