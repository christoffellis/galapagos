using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Headless check of the neighbouring tribes (EvoTribes, TRIBAL.md): a live-like run with no player, tribes
    /// founded once the world has settled, then years of sim. Logs every -labEvery ticks: each tribe (name, generation,
    /// people, mode, stores, raids), and the totals (founded, splits, gone, the deepest generation). At the end, how long
    /// tribes lasted by generation and how often each mode was chosen: whether selection between minds is doing anything.
    /// Unity.exe -batchmode -nographics -projectPath ... -executeMethod EvolutionReplay.Editor.TribeLab.Run
    ///   [-simSeed 5] [-labSettle 6000] [-simTicks 72000] [-labEvery 3000] -quit</summary>
    public static class TribeLab
    {
        public static void Run()
        {
            var cl = Environment.GetCommandLineArgs();
            string Arg(string n, string d) { int k = Array.IndexOf(cl, n); return k >= 0 && k + 1 < cl.Length ? cl[k + 1] : d; }
            int settle = int.Parse(Arg("-labSettle", "6000")), ticks = int.Parse(Arg("-simTicks", "72000")), every = int.Parse(Arg("-labEvery", "3000"));
            var cfg = new SimConfig { seed = int.Parse(Arg("-simSeed", "5")), ticks = settle + ticks, parallel = true, predators = 0.07, live = true,
                                      rampTicks = 60000, toxins = true, swimmers = 0, parallelInteract = true,
                                      outDir = Path.Combine(SimMenu.DefaultRunsDir, "tribelab") };
            if (Directory.Exists(cfg.outDir)) Directory.Delete(cfg.outDir, true);
            void Log(string m) => Debug.Log("[TribeLab] " + m);
            var tr = new EvoTribes();
            var modes = new long[6];
            var lived = new Dictionary<int, List<long>>();       // generation -> how long its tribes lasted (gone ones)
            SimRun run = null;
            try
            {
                run = new SimRun(cfg);
                run.writeReplay = false;
                while (run.tick < settle) { run.Tick(); run.feed.Clear(); }
                tr.Begin(run, 0f);
                Log($"tick {run.tick}: pop {run.Population}, {tr.tribes.Count} tribes founded");
                int fallenSeen = 0;
                while (!run.Done)
                {
                    run.Tick(); run.feed.Clear();
                    tr.Tick(run, -1);
                    if (run.tick % EvoTribes.MindEvery == 0) foreach (var t in tr.tribes) modes[t.mode]++;
                    foreach (var n in tr.news) Log($"  t{run.tick}: {n}");
                    tr.news.Clear();
                    for (; fallenSeen < tr.fallen.Count; fallenSeen++)
                    {
                        var f = tr.fallen[fallenSeen];
                        if (!lived.TryGetValue(f.gen, out var l)) lived[f.gen] = l = new List<long>();
                        l.Add(f.lasted);
                    }
                    if (run.tick % every == 0)
                    {
                        int deepest = tr.tribes.Count > 0 ? tr.tribes.Max(t => t.gen) : 0;
                        // the baseline: how fed are animals of the tribes' kinds that belong to no tribe?
                        double wf = 0; int wn = 0;
                        ref var k = ref run.k;
                        for (int j = 0; j < SimKernel.MAXN; j++)
                        {
                            if (!k.alive[j] || k.tribeOf[j] != 0) continue;
                            bool kind = false;
                            foreach (var t in tr.tribes)
                                if (Math.Abs(k.genes[j * SimKernel.NG + 12] - t.r) + Math.Abs(k.genes[j * SimKernel.NG + 13] - t.g) + Math.Abs(k.genes[j * SimKernel.NG + 14] - t.b) < SimKernel.KIN_CD) { kind = true; break; }
                            if (!kind) continue;
                            wf += k.energy[j] / Math.Max(1e-6, k.stats[j * SimKernel.NS + 3]); wn++;
                        }
                        if (wn > 0) Log(FormattableString.Invariant($"  their kinds outside tribes: {wn} animals, fed {wf / wn:0.00}"));
                        Log($"tick {run.tick} (year {(run.tick - settle) / (double)SimPlanet.YEAR:0.00}): pop {run.Population}, tribes {tr.tribes.Count}, founded {tr.founded}, splits {tr.splits}, gone {tr.fallen.Count}, deepest gen {deepest}");
                        foreach (var t in tr.tribes)
                            Log($"    {t.name,-12} lineage {t.lineage} gen {t.gen}: {t.pop,2} people ({t.young} young), fed {t.fed:0.00}, stores {t.food,5:0.0}, {t.ModeWord}");
                    }
                }
                foreach (var t in tr.tribes)
                {
                    if (!lived.TryGetValue(t.gen, out var l)) lived[t.gen] = l = new List<long>();
                    l.Add(run.tick - t.born);                    // still alive at the end: lasted at least this long
                }
                long total = Math.Max(1, modes.Sum());
                Log($"modes chosen: forage {100.0 * modes[1] / total:0}%, store {100.0 * modes[2] / total:0}%, guard {100.0 * modes[3] / total:0}%, raid {100.0 * modes[4] / total:0}%, migrate {100.0 * modes[5] / total:0}%");
                foreach (var kv in lived.OrderBy(p => p.Key))
                    Log($"gen {kv.Key}: {kv.Value.Count} tribes, lasted mean {kv.Value.Average():0} ticks (max {kv.Value.Max()})");
                Log("TRIBELAB DONE");
            }
            catch (Exception e) { Debug.LogException(e); }
            finally { run?.Dispose(); }
        }
    }
}
