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
        ///   [-simEtho 0] (ethogram every N ticks) [-simToxin 1|0] [-simToxinShare 0.3] [-simToxinOff 0] [-simToxinHarm 1] [-simLearn 1|0] [-simImitate 1|0] [-simLearnBase 1|0] [-simSeeDiet 0|1] [-simImitateOff 0] [-simLife 0] [-simLTrees 1|0] [-simOnlyTrees 1|0] [-simFire 1|0] [-simFireEvery 1500] [-simVolcanoes 3] [-simEruptEvery 9000] [-simStar F|G|K|EarlyM|LateM] [-simN2 0.78] [-simO2 0.21] [-simCO2 0.00042] [-simCH4 0.0000019] [-simLeafLight 0.3] [-simLeafFounders 1|0] [-simPlantCover 1] [-simRainMap 0|1] -quit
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

        /// <summary>Profile the live "No graphics" loop (EvoReplayDirector.LiveStep) headless: the live config, the sim run in
        /// frames of -profFrameMs, the feed taken each frame, the species re-analysed on a worker every 2,000 ticks.
        /// Unity.exe -batchmode -nographics -projectPath ... -executeMethod EvolutionReplay.Editor.SimMenu.ProfileLive
        ///   [-simSeed 5] [-simTicks 20000] [-profFrameMs 250] [-profPhases 1|0] [-profAnalyse 1|0] [-profEvery 2000] [-simOut dir]
        ///   [-simScav 0.04] [-simParB 1|0] [-simMateEvery 0|N] [-profClone 2500,3500,5000 [-profCloneTicks 300] [-profAblate 1|0]] (then the crowding test: EvoProfScale) -quit</summary>
        public static void ProfileLive()
        {
            var cl = Environment.GetCommandLineArgs();
            string Arg(string n, string d) { int k = Array.IndexOf(cl, n); return k >= 0 && k + 1 < cl.Length ? cl[k + 1] : d; }
            var cfg = new SimConfig { seed = int.Parse(Arg("-simSeed", "5")), ticks = int.Parse(Arg("-simTicks", "20000")), parallel = true,
                                      predators = 0.07, live = true, rampTicks = 60000, toxins = true, swimmers = 0,
                                      scavengers = double.Parse(Arg("-simScav", "0"), System.Globalization.CultureInfo.InvariantCulture),
                                      parallelInteract = Arg("-simParB", "1") == "1", mateEvery = int.Parse(Arg("-simMateEvery", "0")), eyes = Arg("-simEyes", "0") != "0", nbrSense = Arg("-simNbr", "1") == "1", founderBase = Arg("-simFounderBase", "1") == "1", founderSpecies = Arg("-simFounderSpecies", "1") == "1", halfSense = Arg("-simHalfSense", "1") == "1", waterAhead = Arg("-simWaterAhead", "1") == "1", alignConfuse = Arg("-simAlignConfuse", "1") == "1", fovea = Arg("-simEyes", "0") == "2",
                                      fire = Arg("-simFire", "1") == "1", fireEvery = double.Parse(Arg("-simFireEvery", "1500"), System.Globalization.CultureInfo.InvariantCulture), volcanoes = int.Parse(Arg("-simVolcanoes", "3")),
                                      plantCover = double.Parse(Arg("-simPlantCover", "1"), System.Globalization.CultureInfo.InvariantCulture), rainMap = Arg("-simRainMap", "0") == "1",
                                      outDir = Arg("-simOut", Path.Combine(DefaultRunsDir, "prof_live")) };
            if (Directory.Exists(cfg.outDir)) Directory.Delete(cfg.outDir, true);
            double frameMs = double.Parse(Arg("-profFrameMs", "250"), System.Globalization.CultureInfo.InvariantCulture);
            bool analyse = Arg("-profAnalyse", "1") == "1";
            int every = int.Parse(Arg("-profEvery", "2000"));
            SimProf.on = Arg("-profPhases", "1") == "1";
            void Log(string m) => Debug.Log("[EvoProf] " + m);
            SimRun run = null;
            try
            {
                run = new SimRun(cfg);
                while (run.tick < 3 * cfg.replayEvery) run.Tick();
                run.Flush(out long lb0, out byte[] alive0);
                var slots = new RunPrepare.LiveSlots();
                RunPrepare.Prepare(cfg.outDir, 24, null, slots, lb0, alive0);
                RunPrepare.Forget(cfg.outDir);
                var la = new RunPrepare.LiveAnalysis(slots);                // as the director: the live analysis carries on
                run.writeReplay = false;
                long lastRefresh = run.tick;
                System.Threading.Tasks.Task<RunPrepare.Result> refresh = null;
                double lastAnalyseMs = 0, flushMs = 0, analyseMsSum = 0; int analyses = 0;
                var wall = System.Diagnostics.Stopwatch.StartNew();
                var clock = System.Diagnostics.Stopwatch.StartNew(); double allowedAt = 0;
                long wTick = run.tick; int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2); int frames = 0;
                SimProf.Reset();
                while (!run.Done)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (!run.Done && sw.Elapsed.TotalMilliseconds < frameMs) run.Tick();
                    run.feed.Clear();                                   // the viewer's PullLive takes it
                    frames++;
                    if (refresh != null && refresh.IsCompleted)
                    {
                        if (refresh.IsFaulted) Debug.LogException(refresh.Exception);
                        refresh = null; analyses++; analyseMsSum += lastAnalyseMs;
                        allowedAt = clock.Elapsed.TotalMilliseconds + 2 * lastAnalyseMs;      // as the director: at most a third of the time
                    }
                    if (analyse && refresh == null && run.tick - lastRefresh >= 2000 && clock.Elapsed.TotalMilliseconds >= allowedAt)
                    {
                        var fs = System.Diagnostics.Stopwatch.StartNew();
                        run.Flush(out long lb, out byte[] alive);
                        flushMs += fs.Elapsed.TotalMilliseconds;
                        lastRefresh = run.tick;
                        string dir = cfg.outDir;
                        refresh = System.Threading.Tasks.Task.Run(() =>
                        {
                            var t = System.Diagnostics.Stopwatch.StartNew();
                            var r = RunPrepare.AnalyseLive(dir, la, 24, lb, alive);
                            lastAnalyseMs = t.Elapsed.TotalMilliseconds;
                            return r;
                        });
                    }
                    if (run.tick - wTick >= every || run.Done)
                    {
                        double ms = wall.Elapsed.TotalMilliseconds;
                        Log(FormattableString.Invariant($"tick {run.tick} pop {run.Population}: {(run.tick - wTick) / (ms / 1000):0} ticks/s, {frames} frames, gc0 {GC.CollectionCount(0) - gc0} gc2 {GC.CollectionCount(2) - gc2}, heap {GC.GetTotalMemory(false) / 1048576} MB (reserved {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / 1048576} MB), flush {flushMs:0}ms, analyses {analyses} avg {(analyses > 0 ? analyseMsSum / analyses : 0):0}ms"));
                        if (SimProf.on) Log("  " + SimProf.Report(ms));
                        wall.Restart(); wTick = run.tick; gc0 = GC.CollectionCount(0); gc2 = GC.CollectionCount(2); frames = 0; flushMs = 0; analyses = 0; analyseMsSum = 0;
                        SimProf.Reset();
                    }
                }
                refresh?.Wait();
                string clone = Arg("-profClone", "");
                EvoProfScale.abEyes = Arg("-profABEyes", "0") == "1"; EvoProfScale.abHalf = Arg("-profABHalf", "0") == "1";
                if (Arg("-profMem", "0") == "1") EvoMemReport.Run(run, Log);
                if (clone.Length > 0) EvoProfScale.Run(run, clone, int.Parse(Arg("-profCloneTicks", "300")), Arg("-profAblate", "1") == "1", Log);
                Log("PROFILE DONE");
            }
            catch (Exception e) { Debug.LogException(e); Log("PROFILE FAILED"); }
            finally
            {
                SimProf.on = false;
                try { run?.Dispose(); } catch (Exception e) { Debug.LogException(e); }   // after the log, so a failed dispose can't hide why
            }
        }

        /// <summary>A SimConfig from command-line style arguments (the Unity command line or one line of a batch file).</summary>
        static SimConfig Config(string[] a)
        {
            string Arg(string n, string d) { int k = Array.IndexOf(a, n); return k >= 0 && k + 1 < a.Length ? a[k + 1] : d; }
            return new SimConfig
            {
                lifeSeed = int.Parse(Arg("-simLife", "0")),
                seed = int.Parse(Arg("-simSeed", "1")), ticks = int.Parse(Arg("-simTicks", "60000")), start = int.Parse(Arg("-simStart", "1000")),
                replayEvery = int.Parse(Arg("-simReplay", "10")), parallel = Array.IndexOf(a, "-simSerial") < 0,
                predators = double.Parse(Arg("-simPredators", "0.07"), System.Globalization.CultureInfo.InvariantCulture),
                scavengers = double.Parse(Arg("-simScavengers", "0.04"), System.Globalization.CultureInfo.InvariantCulture),
                swimmers = double.Parse(Arg("-simSwimmers", "0.05"), System.Globalization.CultureInfo.InvariantCulture),
                gestation = int.Parse(Arg("-simGest", "120")),
                rampTicks = int.Parse(Arg("-simRamp", "0")),
                youngWeak = double.Parse(Arg("-simYoungWeak", "1"), System.Globalization.CultureInfo.InvariantCulture),
                nesting = double.Parse(Arg("-simNesting", "1"), System.Globalization.CultureInfo.InvariantCulture),
                birthChoice = Arg("-simBirth", "choice") != "classic",
                parallelInteract = Arg("-simParB", "1") == "1", mateEvery = int.Parse(Arg("-simMateEvery", "0")), eyes = Arg("-simEyes", "0") != "0", nbrSense = Arg("-simNbr", "1") == "1", founderBase = Arg("-simFounderBase", "1") == "1", founderSpecies = Arg("-simFounderSpecies", "1") == "1", halfSense = Arg("-simHalfSense", "1") == "1", waterAhead = Arg("-simWaterAhead", "1") == "1", alignConfuse = Arg("-simAlignConfuse", "1") == "1", fovea = Arg("-simEyes", "0") == "2",
                brainSync = Arg("-simSync", "0") == "1",
                mating = Arg("-simMating", "1") == "1",
                revivePredators = Arg("-simRevive", "1") == "1",
                reviveBody = Arg("-simReviveBody", "1") == "1",
                shapeMating = Arg("-simShapeMate", "1") == "1",
                shapeWidth0 = double.Parse(Arg("-simShapeW", "2"), System.Globalization.CultureInfo.InvariantCulture),
                crowdN = int.Parse(Arg("-simCrowdN", "1000")),
                crowdMut = double.Parse(Arg("-simCrowdMut", "2"), System.Globalization.CultureInfo.InvariantCulture),
                kinCap = double.Parse(Arg("-simKinCap", "0"), System.Globalization.CultureInfo.InvariantCulture),
                kinCapR = double.Parse(Arg("-simKinCapR", "25"), System.Globalization.CultureInfo.InvariantCulture),
                kinStress = double.Parse(Arg("-simKinStress", "1"), System.Globalization.CultureInfo.InvariantCulture),
                kinCount = int.Parse(Arg("-simKinCount", "1")),
                scavenge = Arg("-simScavenge", "1") == "1",
                siteFidelity = Arg("-simSite", "1") == "1",
                homeRange = double.Parse(Arg("-simRange", "25"), System.Globalization.CultureInfo.InvariantCulture),
                mateSite = double.Parse(Arg("-simMateSite", "30"), System.Globalization.CultureInfo.InvariantCulture),
                foundPockets = Arg("-simPockets", "1") == "1",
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
                niches = Arg("-simNiches", "0") == "1",
                pipeArea = double.Parse(Arg("-simPipeArea", "-1"), System.Globalization.CultureInfo.InvariantCulture),
                toxinShare = double.Parse(Arg("-simToxinShare", "0.3"), System.Globalization.CultureInfo.InvariantCulture),
                toxinOff = int.Parse(Arg("-simToxinOff", "0")),
                toxinHarm = double.Parse(Arg("-simToxinHarm", "1"), System.Globalization.CultureInfo.InvariantCulture),
                skinBite = double.Parse(Arg("-simSkinBite", "1"), System.Globalization.CultureInfo.InvariantCulture),
                learning = Arg("-simLearn", "1") == "1",
                imitation = Arg("-simImitate", "1") == "1",
                learnBaseline = Arg("-simLearnBase", "1") == "1",
                seeDiet = Arg("-simSeeDiet", "0") == "1",
                learnMeals = Arg("-simLearnMeals", "1") == "1",
                learnFear = Arg("-simLearnFear", "1") == "1",
                learnUpkeep = double.Parse(Arg("-simLearnUpkeep", "1"), System.Globalization.CultureInfo.InvariantCulture),
                imitateOff = int.Parse(Arg("-simImitateOff", "0")),
                fire = Arg("-simFire", "1") == "1",
                fireEvery = double.Parse(Arg("-simFireEvery", "1500"), System.Globalization.CultureInfo.InvariantCulture),
                volcanoes = int.Parse(Arg("-simVolcanoes", "3")),
                eruptEvery = double.Parse(Arg("-simEruptEvery", "9000"), System.Globalization.CultureInfo.InvariantCulture),
                star = (StarType)Enum.Parse(typeof(StarType), Arg("-simStar", "G"), true),
                n2 = double.Parse(Arg("-simN2", "0.78"), System.Globalization.CultureInfo.InvariantCulture),
                o2 = double.Parse(Arg("-simO2", "0.21"), System.Globalization.CultureInfo.InvariantCulture),
                co2 = double.Parse(Arg("-simCO2", "0.00042"), System.Globalization.CultureInfo.InvariantCulture),
                ch4 = double.Parse(Arg("-simCH4", "0.0000019"), System.Globalization.CultureInfo.InvariantCulture),
                leafLight = double.Parse(Arg("-simLeafLight", "0.3"), System.Globalization.CultureInfo.InvariantCulture),
                leafFounders = Arg("-simLeafFounders", "1") == "1",
                plantCover = double.Parse(Arg("-simPlantCover", "1"), System.Globalization.CultureInfo.InvariantCulture),
                rainMap = Arg("-simRainMap", "0") == "1",
            };
        }
    }
}
