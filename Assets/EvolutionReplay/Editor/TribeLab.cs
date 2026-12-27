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
    ///   [-simSeed 5,2,7] [-simLife 0] [-labSettle 6000] [-simTicks 72000] [-labEvery 3000] [-simPlantCover 2] [-simRainMap 1] -quit
    /// Several seeds run one after another. LABSUM lines sum each up: tribe members' births, deaths by cause and hunger
    /// against animals of the same kinds that belong to no tribe (whether tribe life pays), and the wars.</summary>
    public static class TribeLab
    {
        public static void Run()
        {
            var a = Environment.GetCommandLineArgs(); int q = Array.IndexOf(a, "-simSeed");
            foreach (var sd in (q >= 0 ? a[q + 1] : "5").Split(',')) One(int.Parse(sd));
        }

        static void One(int seed)
        {
            var cl = Environment.GetCommandLineArgs();
            string Arg(string n, string d) { int k = Array.IndexOf(cl, n); return k >= 0 && k + 1 < cl.Length ? cl[k + 1] : d; }
            int settle = int.Parse(Arg("-labSettle", "6000")), ticks = int.Parse(Arg("-simTicks", "72000")), every = int.Parse(Arg("-labEvery", "3000"));
            var cfg = new SimConfig { seed = seed, lifeSeed = int.Parse(Arg("-simLife", "0")), ticks = settle + ticks, parallel = true, predators = 0.07, live = true,
                                      rampTicks = 60000, toxins = true, swimmers = 0, parallelInteract = true,
                                      plantCover = double.Parse(Arg("-simPlantCover", "2"), System.Globalization.CultureInfo.InvariantCulture), rainMap = Arg("-simRainMap", "1") == "1",
                                      outDir = Path.Combine(SimMenu.DefaultRunsDir, "tribelab_" + seed) };
            if (Directory.Exists(cfg.outDir)) Directory.Delete(cfg.outDir, true);
            void Log(string m) => Debug.Log($"[TribeLab] s{seed} " + m);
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
                // the books: [0] tribe members, [1] the same kinds outside: animal-ticks, births, deaths by cause (SimRun: 1 starved,
                // 2 old, 3 killed, 4 thirst, 5 heat or cold, 6 poison, 8 fire), hunger; and who was killed by another tribe
                var at = new double[2]; var births = new double[2]; var fedSum = new double[2]; var dead = new double[2, 10];
                double peopleSum = 0, tribeSum = 0, storeSum = 0, samples = 0; int warDead = 0, wars = 0, lowTribes = 99;
                // where breeding stalls, of the grown: [0] grown, [1] fed enough to breed, [2] with a clutch, [3] with young on the way,
                // [4] fed but looking for a mate; and the clutches: [5] laid, [6] eggs laid, [7] hatched, [8] eaten, [9] trodden on, [10] lost with the nest
                var br = new double[2, 11]; var clutch = new Dictionary<long, int>();
                var side = new Dictionary<int, int>();               // id -> tribe (0: none; -1: none, and not of a tribe's kind), as of the last look
                void Look()
                {
                    ref var k = ref run.k; side.Clear();
                    for (int j = 0; j < SimKernel.MAXN; j++)
                    {
                        if (!k.alive[j]) continue;
                        int s = k.tribeOf[j];
                        if (s == 0)
                        {
                            s = -1; int gj = j * SimKernel.NG;
                            foreach (var t in tr.tribes)
                                if (Math.Abs(k.genes[gj + 12] - t.r) + Math.Abs(k.genes[gj + 13] - t.g) + Math.Abs(k.genes[gj + 14] - t.b) < SimKernel.KIN_CD) { s = 0; break; }
                        }
                        side[(int)k.ids[j]] = s;
                        if (s < 0) continue;
                        int w = s > 0 ? 0 : 1;
                        if (k.age[j] > SimKernel.YOUNG)
                        {
                            bool ready = k.energy[j] > 0.7 * k.stats[j * SimKernel.NS + 3] && k.preg[j] <= 0 && k.nestOf[j] < 0;
                            br[w, 0]++; if (ready) br[w, 1]++; if (k.nestOf[j] >= 0) br[w, 2]++; if (k.preg[j] > 0) br[w, 3]++; if (ready && k.mateWait[j] > 0) br[w, 4]++;
                        }
                        if (k.nestOf[j] >= 0) { long u = k.nuid[(int)k.nestOf[j]]; if (!clutch.ContainsKey(u)) { clutch[u] = w; br[w, 5]++; br[w, 6] += k.neggs[(int)k.nestOf[j]]; } }
                        at[w] += 10; fedSum[w] += 10 * k.energy[j] / Math.Max(1e-6, k.stats[j * SimKernel.NS + 3]);
                    }
                }
                while (!run.Done)
                {
                    if (run.tick % 10 == 0)
                    {
                        Look();
                        peopleSum += tr.tribes.Sum(t => t.pop); tribeSum += tr.tribes.Count; storeSum += tr.tribes.Sum(t => t.food); samples++;
                        if (run.tick > settle + 1000) lowTribes = Math.Min(lowTribes, tr.tribes.Count);
                    }
                    run.Tick();
                    foreach (var (id, parent, _) in run.feed.births)
                        if (side.TryGetValue(parent, out int s)) { if (s >= 0) births[s > 0 ? 0 : 1]++; side[id] = s; }
                    foreach (var nr in run.feed.nests) if (nr.what != NestRecord.Laid && clutch.TryGetValue(nr.id, out int cw))
                        { if (nr.what == NestRecord.Hatched) br[cw, 7] += nr.extra; else if (nr.what == NestRecord.Lost) br[cw, 10] += nr.eggs; else br[cw, nr.extra == 1 ? 8 : 9]++; }
                    foreach (var (id, _, cause) in run.feed.deaths)
                        if (side.TryGetValue(id, out int s) && s >= 0) dead[s > 0 ? 0 : 1, Math.Min(9, (int)cause)]++;
                    foreach (var (victim, killer) in run.feed.kills)
                        if (side.TryGetValue(victim, out int v) && side.TryGetValue(killer, out int o) && v > 0 && o > 0 && v != o) warDead++;
                    run.feed.Clear();
                    tr.Tick(run, -1);
                    if (run.tick % EvoTribes.MindEvery == 0) foreach (var t in tr.tribes) modes[t.mode]++;
                    foreach (var n in tr.news) { Log($"  t{run.tick}: {n}"); if (n.Contains("raid") && n.Contains(" dead")) wars++; else if (n.Contains("beaten back") || n.Contains("came home ")) wars++; }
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
                string[] who = { "members ", "outside " };
                for (int w = 0; w < 2; w++)
                {
                    double per = 1e4 / Math.Max(1, at[w]), all = 0; for (int c = 0; c < 10; c++) all += dead[w, c];
                    Log(FormattableString.Invariant($"LABSUM {who[w]} per animal per 10k ticks: births {births[w] * per:0.00} deaths {all * per:0.00} (starved {dead[w, 1] * per:0.00} old {dead[w, 2] * per:0.00} killed {dead[w, 3] * per:0.00} thirst {dead[w, 4] * per:0.00} climate {dead[w, 5] * per:0.00} poison {dead[w, 6] * per:0.00} fire {dead[w, 8] * per:0.00}) fed {fedSum[w] / Math.Max(1, at[w]):0.00}"));
                    double ad = Math.Max(1, br[w, 0]) / 100;
                    Log(FormattableString.Invariant($"LABSUM {who[w]} grown {1000 * br[w, 0] / Math.Max(1, at[w]):0}%; of them ready {br[w, 1] / ad:0}% (seeking a mate {br[w, 4] / ad:0}%) nesting {br[w, 2] / ad:0}% pregnant {br[w, 3] / ad:0}%; clutches {br[w, 5] * per:0.00} eggs {br[w, 6] * per:0.00} hatched {br[w, 7] * per:0.00} eaten {br[w, 8] * per:0.00} trodden {br[w, 9] * per:0.00} nest lost {br[w, 10] * per:0.00}"));
                }
                Log(FormattableString.Invariant($"LABSUM tribes {tribeSum / samples:0.0} (fewest {lowTribes}) people each {peopleSum / Math.Max(1, tribeSum):0.0} stores each {storeSum / Math.Max(1, tribeSum):0.0} founded {tr.founded} splits {tr.splits} gone {tr.fallen.Count} wars {wars} war dead {warDead} pop {run.Population}"));
                Log("TRIBELAB DONE");
            }
            catch (Exception e) { Debug.LogException(e); }
            finally { run?.Dispose(); }
        }
    }
}
