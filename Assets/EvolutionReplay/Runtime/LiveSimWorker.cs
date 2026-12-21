using System;
using System.Diagnostics;
using System.Threading;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The live sim's own thread. The director hands it the sim when it has done with it for the frame (LateUpdate,
    /// and again after the GUI is painted) and takes it back before anything reads it again (the top of Update and OnGUI):
    /// in between, whole ticks (their jobs and their serial part) run here while the main thread draws. Ticks are the same
    /// whichever thread runs them; only one thread ever touches the sim at a time.</summary>
    public sealed class LiveSimWorker : IDisposable
    {
        readonly Thread thread;
        readonly AutoResetEvent go = new AutoResetEvent(false);
        readonly ManualResetEventSlim idle = new ManualResetEventSlim(true);
        volatile bool stop, quit;
        SimRun run;
        EvoPossession possess;
        long target;
        double budgetMs;
        Exception error;
        // how long the sim is left with on each kind of release (ms, learnt from when it was taken back), and a tick's
        // cost: no tick is started that would still be running when the main thread wants the sim back
        readonly double[] window = { 1000.0, 1000.0 };
        double tickMs = -1.0;
        int site;
        readonly Stopwatch since = new Stopwatch();

        /// <summary>Ticks run here, and the time spent on them (ms), since the counters were last cleared.</summary>
        public long ticksRun;
        public double busyMs;

        public LiveSimWorker()
        {
            thread = new Thread(Loop) { IsBackground = true, Name = "Evo live sim", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        /// <summary>Is it running ticks now (the sim is not the main thread's to touch)?</summary>
        public bool Busy => !idle.IsSet;

        /// <summary>Main thread: run ticks until the sim reaches target (or budgetMs passes, or Settle). Taken over
        /// (possess set): the player's controls go in before each tick and its outcome is read after, as on the main thread.</summary>
        public void Release(SimRun run, EvoPossession possess, long target, double budgetMs, int site = 0)
        {
            if (Busy || run == null || run.Done || run.tick >= target) return;
            run.Settle();                        // (a tick split the old way would be finished here first)
            this.site = site & 1;
            this.run = run; this.possess = possess; this.target = target;
            this.budgetMs = Math.Min(budgetMs, window[this.site]);
            since.Restart();
            stop = false;
            idle.Reset();
            go.Set();
        }

        /// <summary>Main thread: take the sim back: the tick in progress is finished, no other is started.</summary>
        public void Settle()
        {
            if (since.IsRunning)
            {   // the window this kind of release had (eased: one long frame doesn't let it run into the next)
                double w = since.Elapsed.TotalMilliseconds; since.Reset();
                window[site] = window[site] >= 1000.0 ? w : window[site] + 0.3 * (w - window[site]);
            }
            if (!idle.IsSet) { stop = true; idle.Wait(); }
            var e = error;
            if (e != null) { error = null; throw new Exception("The live sim failed on its thread", e); }
        }

        void Loop()
        {
            while (true)
            {
                go.WaitOne();
                if (quit) return;
                var sw = Stopwatch.StartNew();
                long ran = ticksRun;
                try
                {
                    while (!stop && !run.Done && run.tick < target && sw.Elapsed.TotalMilliseconds + 0.8 * Math.Max(0.0, tickMs) < budgetMs)
                    {
                        double t0 = sw.Elapsed.TotalMilliseconds;
                        possess?.BeforeTick(run);
                        run.Tick();
                        possess?.OnTicked(run);
                        ticksRun++;
                        // (an odd long tick, a water epoch waiting on its build, moves the estimate only a little)
                        double dt = sw.Elapsed.TotalMilliseconds - t0;
                        tickMs = tickMs < 0.0 ? dt : tickMs + 0.2 * (Math.Min(dt, 2.0 * tickMs + 0.5) - tickMs);
                    }
                    // nothing started because a tick looked too long for the window: lower the guess, so it tries again
                    if (ticksRun == ran && !stop && tickMs > 0.0) tickMs *= 0.8;
                }
                catch (Exception e) { error = e; }
                finally
                {
                    busyMs += sw.Elapsed.TotalMilliseconds;
                    run = null; possess = null;
                    idle.Set();
                }
            }
        }

        public void Dispose()
        {
            stop = true;
            idle.Wait();
            quit = true;
            go.Set();
            thread.Join(1000);
            go.Dispose(); idle.Dispose();
        }
    }
}
