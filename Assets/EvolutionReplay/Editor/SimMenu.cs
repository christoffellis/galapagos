using System;
using System.IO;
using EvolutionReplay.Sim;
using UnityEditor;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Run the evolution sim headless from the editor (or batch mode), then prepare it for the replay.</summary>
    public static class SimMenu
    {
        public static string DefaultRunsDir => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "EvoRuns");

        [MenuItem("Tools/Evolution Replay/Run Sim (headless)...")]
        public static void RunInteractive()
        {
            int ticks = 60000, seed = 1;
            string outDir = EditorUtility.SaveFolderPanel("Folder for the new run", DefaultRunsDir, $"seed{seed}");
            if (string.IsNullOrEmpty(outDir)) return;
            var cfg = new SimConfig { seed = seed, ticks = ticks, outDir = outDir };
            try
            {
                using var run = new SimRun(cfg);
                while (!run.Done)
                {
                    run.Tick();
                    if (run.tick % 200 == 0 && EditorUtility.DisplayCancelableProgressBar("Evolution sim",
                            $"tick {run.tick:N0} / {cfg.ticks:N0} · {run.Population} alive · {run.TotalKills} kills · {run.tick / Math.Max(run.Seconds, 1e-3):0} ticks/s",
                            run.tick / (float)cfg.ticks))
                        break;
                }
                cfg.ticks = (int)run.tick;
                run.Finish();
                EditorUtility.DisplayProgressBar("Evolution sim", "finding species...", 1f);
                RunPrepare.Prepare(outDir, log: m => Debug.Log("[EvoSim] " + m));
                Debug.Log($"[EvoSim] run ready for the replay: {outDir}");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        [MenuItem("Tools/Evolution Replay/Prepare Run...")]
        public static void PrepareInteractive()
        {
            string dir = EditorUtility.OpenFolderPanel("Run folder to prepare", DefaultRunsDir, "");
            if (string.IsNullOrEmpty(dir)) return;
            RunPrepare.Prepare(dir, log: m => Debug.Log("[EvoSim] " + m));
            Debug.Log($"[EvoSim] prepared {dir}");
        }

        /// <summary>Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.SimMenu.RunBatch
        ///   [-simSeed 1] [-simTicks 60000] [-simStart 2800] [-simPredators 0.07] [-simOut dir] [-simSerial] [-simReplay 10]
        ///   [-simGest 120] [-simYoungWeak 1] [-simNesting 1] [-simBirth choice|classic]
        ///   [-simSync 0|1] [-simSyncRate 0.25] [-simSyncDist 0.6]
        ///   [-simPreyNonKin 0|1] [-simMeatSmell 0] [-simMeatBreed 0] [-simMeatStore 0.25] [-simMeatValue 0.25]
        ///   [-simMating 1|0] [-simScavenge 1|0] [-simSite 1|0] (all on by default)
        ///   [-simEtho 0] (ethogram every N ticks) [-simToxin 1|0] [-simToxinShare 0.3] [-simToxinOff 0] [-simToxinHarm 1] [-simLearn 1|0] [-simImitate 1|0] [-simLearnBase 1|0] [-simSeeDiet 0|1] [-simImitateOff 0] [-simLife 0] [-simLTrees 1|0] [-simOnlyTrees 1|0] -quit
        ///   or: -simBatchFile queue.txt -simOutRoot dir (one run per line: name args..., all in this one process)</summary>
        public static void RunBatch()
        {
            var cl = Environment.GetCommandLineArgs();
            int bi = Array.IndexOf(cl, "-simBatchFile");
            if (bi >= 0 && bi + 1 < cl.Length)
            {   // many runs in one Unity process (no start-up per run): each line "name -simSeed 2 ...", out to -simOutRoot/name
                int ri = Array.IndexOf(cl, "-simOutRoot");
                string root = ri >= 0 && ri + 1 < cl.Length ? cl[ri + 1] : DefaultRunsDir;
                foreach (var line in File.ReadAllLines(cl[bi + 1]))
                {
                    var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length == 0) continue;
                    var c = Config(t);
                    c.outDir = Path.Combine(root, t[0]);
                    if (Directory.Exists(c.outDir)) Directory.Delete(c.outDir, true);
                    try
                    {
                        SimRun.RunToEnd(c, m => Debug.Log("[EvoSim] " + m));
                        if (c.replayEvery > 0) RunPrepare.Prepare(c.outDir, log: m => Debug.Log("[EvoSim] " + m));
                        Debug.Log($"[EvoSim] BATCH DONE {t[0]}");
                    }
                    catch (Exception e) { Debug.LogException(e); Debug.Log($"[EvoSim] BATCH FAILED {t[0]}"); }
                }
                return;
            }
            var cfg = Config(cl);
            cfg.outDir = Array.IndexOf(cl, "-simOut") >= 0 ? cl[Array.IndexOf(cl, "-simOut") + 1] : Path.Combine(DefaultRunsDir, $"seed{cfg.seed}");
            try
            {
                SimRun.RunToEnd(cfg, m => Debug.Log("[EvoSim] " + m));
                if (cfg.replayEvery > 0) RunPrepare.Prepare(cfg.outDir, log: m => Debug.Log("[EvoSim] " + m));
                Debug.Log($"[EvoSim] run ready for the replay: {cfg.outDir}");
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        /// <summary>A SimConfig from command-line style arguments (the Unity command line or one line of a batch file).</summary>
        static SimConfig Config(string[] a)
        {
            string Arg(string n, string d) { int k = Array.IndexOf(a, n); return k >= 0 && k + 1 < a.Length ? a[k + 1] : d; }
            return new SimConfig
            {
                lifeSeed = int.Parse(Arg("-simLife", "0")),
                seed = int.Parse(Arg("-simSeed", "1")), ticks = int.Parse(Arg("-simTicks", "60000")), start = int.Parse(Arg("-simStart", "2800")),
                replayEvery = int.Parse(Arg("-simReplay", "10")), parallel = Array.IndexOf(a, "-simSerial") < 0,
                predators = double.Parse(Arg("-simPredators", "0.07"), System.Globalization.CultureInfo.InvariantCulture),
                scavengers = double.Parse(Arg("-simScavengers", "0.04"), System.Globalization.CultureInfo.InvariantCulture),
                swimmers = double.Parse(Arg("-simSwimmers", "0.05"), System.Globalization.CultureInfo.InvariantCulture),
                gestation = int.Parse(Arg("-simGest", "120")),
                rampTicks = int.Parse(Arg("-simRamp", "0")),
                youngWeak = double.Parse(Arg("-simYoungWeak", "1"), System.Globalization.CultureInfo.InvariantCulture),
                nesting = double.Parse(Arg("-simNesting", "1"), System.Globalization.CultureInfo.InvariantCulture),
                birthChoice = Arg("-simBirth", "choice") != "classic",
                brainSync = Arg("-simSync", "0") == "1",
                mating = Arg("-simMating", "1") == "1",
                scavenge = Arg("-simScavenge", "1") == "1",
                siteFidelity = Arg("-simSite", "1") == "1",
                preyNonKin = Arg("-simPreyNonKin", "1") == "1",
                mimicImmune = Arg("-simMimicImmune", "0") == "1",
                satiation = Arg("-simSatiation", "1") == "1",
                meatSmell = double.Parse(Arg("-simMeatSmell", "0"), System.Globalization.CultureInfo.InvariantCulture),
                meatBreed = double.Parse(Arg("-simMeatBreed", "0"), System.Globalization.CultureInfo.InvariantCulture),
                meatStore = double.Parse(Arg("-simMeatStore", "0.4"), System.Globalization.CultureInfo.InvariantCulture),
                meatValue = double.Parse(Arg("-simMeatValue", "0.4"), System.Globalization.CultureInfo.InvariantCulture),
                syncRate = double.Parse(Arg("-simSyncRate", "0.25"), System.Globalization.CultureInfo.InvariantCulture),
                syncBrainDist = double.Parse(Arg("-simSyncDist", "0.6"), System.Globalization.CultureInfo.InvariantCulture),
                ethogramEvery = int.Parse(Arg("-simEtho", "0")),
                toxins = Arg("-simToxin", "1") == "1",
                lTrees = Arg("-simLTrees", "1") == "1",
                onlyTrees = Arg("-simOnlyTrees", "1") == "1",
                toxinShare = double.Parse(Arg("-simToxinShare", "0.3"), System.Globalization.CultureInfo.InvariantCulture),
                toxinOff = int.Parse(Arg("-simToxinOff", "0")),
                toxinHarm = double.Parse(Arg("-simToxinHarm", "1"), System.Globalization.CultureInfo.InvariantCulture),
                learning = Arg("-simLearn", "1") == "1",
                imitation = Arg("-simImitate", "1") == "1",
                learnBaseline = Arg("-simLearnBase", "1") == "1",
                seeDiet = Arg("-simSeeDiet", "0") == "1",
                learnMeals = Arg("-simLearnMeals", "1") == "1",
                learnFear = Arg("-simLearnFear", "1") == "1",
                learnUpkeep = double.Parse(Arg("-simLearnUpkeep", "1"), System.Globalization.CultureInfo.InvariantCulture),
                imitateOff = int.Parse(Arg("-simImitateOff", "0")),
            };
        }
    }
}
