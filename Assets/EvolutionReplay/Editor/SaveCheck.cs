using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Headless check of saved worlds (SimRun.Save). A world saved without rounding and loaded into a fresh one must run
    /// on exactly as the original does; one saved as the game does it (rounded) must hold the same animals and plants and run on
    /// without trouble. Also: every kernel array is accounted for, and what takes the room in the file.
    /// Unity.exe -batchmode -nographics -projectPath ... -executeMethod EvolutionReplay.Editor.SaveCheck.Sim [-simTicks 4800] [-simAfter 600] -quit</summary>
    public static class SaveCheck
    {
        static int fails;
        static void Check(bool ok, string what) { if (!ok) fails++; Debug.Log($"[SaveCheck] {(ok ? "ok  " : "FAIL")} {what}"); }

        static SimRun Make(string name, int seed)
        {
            var cfg = new SimConfig { seed = seed, ticks = 1000000, parallel = true, predators = 0.07, live = true, rampTicks = 60000, toxins = true, fire = true,
                                      plantCover = 1.0, rainMap = true, outDir = Path.Combine(SimMenu.DefaultRunsDir, "savecheck_" + name) };
            if (Directory.Exists(cfg.outDir)) Directory.Delete(cfg.outDir, true);
            return new SimRun(cfg) { writeReplay = false };
        }

        /// <summary>One number per part of the state, so a mismatch says where.</summary>
        static SortedDictionary<string, ulong> Hash(SimRun r)
        {
            var d = new SortedDictionary<string, ulong>(); ref var k = ref r.k;
            ulong h = 0; void Start() { h = 1469598103934665603UL; }
            void H(double v) { h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 1099511628211UL; }
            Start(); for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i]) { H(i); H(k.ids[i]); H(k.energy[i]); H(k.hyd[i]); H(k.age[i]); for (int q = 0; q < 3; q++) { H(k.pos[i * 3 + q]); H(k.hdir[i * 3 + q]); } } d["animals"] = h;
            Start(); for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i]) for (int q = 0; q < SimKernel.NG; q++) H(k.genes[i * SimKernel.NG + q]); d["genes"] = h;
            Start(); for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i]) for (int q = 0; q < SimKernel.NS; q++) H(k.stats[i * SimKernel.NS + q]); d["stats"] = h;
            Start(); for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i]) for (int q = 0; q < SimKernel.NW; q++) { H(k.brain[i * SimKernel.NW + q]); H(k.gbrain[i * SimKernel.NW + q]); } d["brains"] = h;
            Start(); for (int b = 0; b < r.NB; b++) { H(k.berries[b]); H(k.bfallow[b]); H(k.buid[b]); H(k.bval[b]); H(k.bmul[b]); for (int q = 0; q < 3; q++) H(k.bpos[b * 3 + q]); } d["plants"] = h;
            Start(); for (int n = 0; n < SimKernel.NNEST; n++) { H(k.neggs[n]); if (k.neggs[n] > 0) { H(k.negg[n]); H(k.ntime[n]); H(k.nuid[n]); } } d["nests"] = h;
            Start(); for (int c = 0; c < SimKernel.NCAR; c++) H(k.cmeat[c]); d["carcasses"] = h;
            Start(); for (int c = 0; c < k.wsd.Length; c++) { H(k.wsd[c]); H(k.fresh[c]); H(k.wnear[c]); H(k.elev[c]); } d["water"] = h;
            Start(); for (int c = 0; c < k.fire.Length; c++) H(k.fire[c]); d["fire"] = h;
            Start(); foreach (var v in k.rng.mt) H(v); d["rng"] = h;
            return d;
        }

        /// <summary>Which genes and stats of the living differ, and by how much at most.</summary>
        static string Rows(SimRun a, SimRun b)
        {
            var o = new List<string>();
            void Cols(string n, Unity.Collections.NativeArray<double> x, Unity.Collections.NativeArray<double> y, int w)
            { for (int q = 0; q < w; q++) { int c = 0; double m = 0; for (int i = 0; i < SimKernel.MAXN; i++) if (a.k.alive[i] && BitConverter.DoubleToInt64Bits(x[i * w + q]) != BitConverter.DoubleToInt64Bits(y[i * w + q])) { c++; m = Math.Max(m, Math.Abs(x[i * w + q] - y[i * w + q])); } if (c > 0) o.Add($"{n}[{q}] {c}x {m:0.0e0}"); } }
            Cols("gene", a.k.genes, b.k.genes, SimKernel.NG); Cols("stat", a.k.stats, b.k.stats, SimKernel.NS);
            return string.Join(", ", o);
        }

        static byte[] Raw<T>(Unity.Collections.NativeArray<T> a) where T : struct { var s = a.Reinterpret<byte>(Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<T>()); return s.ToArray(); }
        /// <summary>Every kernel field that isn't the same in both: arrays with a row per animal by the living only.</summary>
        static string Fields(SimRun a, SimRun b)
        {
            var o = new List<string>(); object ka = a.k, kb = b.k;
            foreach (var f in typeof(SimKernel).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            {
                object x = f.GetValue(ka), y = f.GetValue(kb);
                if (f.FieldType.IsPrimitive) { if (!x.Equals(y)) o.Add($"{f.Name}={x}/{y}"); continue; }
                if (!f.FieldType.IsGenericType || f.FieldType.GetGenericTypeDefinition() != typeof(Unity.Collections.NativeArray<>)) continue;
                if (!(bool)f.FieldType.GetProperty("IsCreated").GetValue(x) || !(bool)f.FieldType.GetProperty("IsCreated").GetValue(y)) continue;
                var raw = typeof(SaveCheck).GetMethod("Raw", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).MakeGenericMethod(f.FieldType.GetGenericArguments()[0]);
                var p = (byte[])raw.Invoke(null, new[] { x }); var q = (byte[])raw.Invoke(null, new[] { y });
                int N = SimKernel.MAXN, w = p.Length % N == 0 ? p.Length / N : 0, n = 0, first = -1;
                if (w > 0) { for (int i = 0; i < N; i++) if (a.k.alive[i]) for (int c = 0; c < w; c++) if (p[i * w + c] != q[i * w + c]) { n++; if (first < 0) first = i; break; } }
                else for (int i = 0; i < p.Length; i++) if (p[i] != q[i]) { n++; if (first < 0) first = i; }
                if (n > 0) o.Add($"{f.Name}({n}, first {first})");
            }
            return string.Join(" ", o);
        }

        static string Differ(SortedDictionary<string, ulong> a, SortedDictionary<string, ulong> b) => string.Join(", ", a.Keys.Where(q => a[q] != b[q]));
        static void Run(SimRun r, int n) { for (int t = 0; t < n; t++) { r.Tick(); r.feed.Clear(); } }
        static int Arg(string n, int d) { var a = Environment.GetCommandLineArgs(); int at = Array.IndexOf(a, n); return at >= 0 ? int.Parse(a[at + 1]) : d; }

        static byte[] Pack(SimRun r, bool exact, Dictionary<string, int> sizes = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); var s = r.SaveState(exact, sizes); s.sizes = sizes; double cap = sw.Elapsed.TotalMilliseconds;
            var w = new NetWriter(); s.Write(w);
            var f = SaveFile.Build(new SaveInfo { name = "check", tick = r.tick, seed = 5, animals = r.Population }, w.buf, w.len);
            Debug.Log($"[SaveCheck] tick {r.tick}, {r.Population} animals, {(exact ? "exact" : "as the game saves")}: {w.len / 1024} KB, packed {f.Length / 1024} KB; {cap:0} ms to copy, {sw.Elapsed.TotalMilliseconds - cap:0} ms to pack");
            return f;
        }
        static SimRun Load(string name, byte[] file, bool exact)
        {
            var r = Make(name, 5); Run(r, 30);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var rd = new NetReader(SaveFile.Open(file, out _)); r.LoadState(rd, exact);
            Check(rd.Left == 0, $"{name}: read whole ({rd.Left} left), {sw.Elapsed.TotalMilliseconds:0} ms");
            return r;
        }

        /// <summary>-simPart exact | game (two processes side by side; both without it).</summary>
        public static void Sim()
        {
            var args = Environment.GetCommandLineArgs(); int pa = Array.IndexOf(args, "-simPart"); string part = pa >= 0 ? args[pa + 1] : "";
            int ticks = Arg("-simTicks", 1500), after = Arg("-simAfter", 300); fails = 0;
            SimRun a = null, b = null, c = null, d = null;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                a = Make("first" + part, 5); Run(a, ticks); Debug.Log($"[SaveCheck] {ticks} ticks in {sw.Elapsed.TotalSeconds:0.0} s");
                if (part != "game")
                {
                    var un = a.SaveUnnamed(); Check(un.Count == 0, "every kernel array accounted for: " + string.Join(" ", un));
                    var exact = Pack(a, true); var h0 = Hash(a);
                    foreach (var t in SaveRules.Types) foreach (var n in SaveRules.Names(t))
                        if (t.GetField(n, (System.Reflection.BindingFlags)62) == null) Check(false, $"{t.Name}.{n} is skipped but no longer exists");
                    b = Load("exact", exact, true); Check(Differ(h0, Hash(b)) == "", "exact, as loaded: differs in " + Differ(h0, Hash(b)) + " " + Rows(a, b));
                    Debug.Log("[SaveCheck] kernel fields not the same as loaded (worked out again each tick, or missed): " + Fields(a, b));
                    foreach (int n in new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 100, after })
                    { Run(a, n); Run(b, n); string x = Differ(Hash(a), Hash(b)); Check(x == "", $"exact, tick {a.tick}: differs in {x}"); if (x != "") { Debug.Log("[SaveCheck] fields: " + Fields(a, b)); break; } }
                }
                if (part != "exact")
                {
                    // rounded: near enough, and it lives
                    var sizes = new Dictionary<string, int>(); var game = Pack(a, false, sizes);
                    Debug.Log("[SaveCheck] biggest: " + string.Join(", ", sizes.OrderByDescending(q => q.Value).Take(24).Select(q => $"{q.Key} {q.Value / 1024.0:0.0}")));
                    c = Load("game", game, false); int pop = c.Population; Check(pop == a.Population, $"the same {pop} animals");
                    Run(a, after); Run(c, after); Check(c.Population > a.Population * 0.8, $"as the game saves: {pop} animals, {c.Population} after {after} ticks (the original {a.Population})");
                    c.Dispose(); c = null;
                    // a save while the next epoch's water is being worked out
                    while (a.tick % 5000 < 4700) Run(a, 1);
                    d = Load("lead", Pack(a, false), false); Run(d, 400); Check(d.tick == a.tick + 400, "saved just before an epoch: runs over it");
                }
            }
            catch (Exception e) { fails++; Debug.LogException(e); }
            finally { a?.Dispose(); b?.Dispose(); c?.Dispose(); d?.Dispose(); }
            Debug.Log($"[SaveCheck] {(fails == 0 ? "PASSED" : fails + " FAILED")}");
        }

        // ------------------------------------------------------------ the whole game
        const System.Reflection.BindingFlags NP = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        static T Get<T>(EvoReplayDirector d, string f) => (T)typeof(EvoReplayDirector).GetField(f, NP).GetValue(d);
        static void Set(EvoReplayDirector d, string f, object v) => typeof(EvoReplayDirector).GetField(f, NP).SetValue(d, v);
        static object Call(EvoReplayDirector d, string m, params object[] a) => typeof(EvoReplayDirector).GetMethod(m, NP, null, a.Select(x => x.GetType()).ToArray(), null).Invoke(d, a);

        /// <summary>The player's side as the save writes it: the same bytes before and after means nothing of it was lost.</summary>
        static byte[] Player(EvoReplayDirector d) { var g = new SaveGraphWriter(false); Get<EvoPossession>(d, "possess").SaveWrite(g, Get<SimRun>(d, "liveRun")); return g.o.ToArray(); }

        static EvoReplayDirector Stand(string runs)
        {
            var d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = 5; d.liveRunsFolder = Path.Combine(runs, "runs"); d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed: " + Get<string>(d, "loadError"));
            return d;
        }
        static void Live(EvoReplayDirector d, int n)
        {
            var run = Get<SimRun>(d, "liveRun"); var p = Get<EvoPossession>(d, "possess");
            for (int t = 0; t < n; t++) { p.BeforeTick(run); run.Tick(); p.OnTicked(run); if (t % 50 == 49) d.data.PullLive(run); }
            d.data.PullLive(run);
        }
        static void Species(EvoReplayDirector d)
        {
            var run = Get<SimRun>(d, "liveRun"); run.Flush(out long lb, out byte[] alive);
            d.data.ApplySpecies(RunPrepare.AnalyseLive(Get<string>(d, "runFolder"), Get<RunPrepare.LiveAnalysis>(d, "liveAnalysis"), 24, lb, alive));
        }
        static Dictionary<int, string> Kinds(EvoReplayDirector d)
        {
            var run = Get<SimRun>(d, "liveRun"); var o = new Dictionary<int, string>();
            for (int i = 0; i < SimKernel.MAXN; i++) if (run.k.alive[i]) { int id = (int)run.k.ids[i], sp = d.data.SpeciesOf(id); o[id] = sp >= 0 && sp < d.data.species.Count ? d.data.species[sp].name : "?"; }
            return o;
        }

        /// <summary>-executeMethod EvolutionReplay.Editor.SaveCheck.World: a tribe and its village saved and opened through the
        /// director, as the player does it.</summary>
        public static void World()
        {
            fails = 0; int code = 0;
            string dir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/save/world");
            try
            {
                if (Directory.Exists(Path.Combine(dir, "saves"))) Directory.Delete(Path.Combine(dir, "saves"), true);
                EvoReplayDirector.WorldsFolder = Path.Combine(dir, "saves");
                var d = Stand(dir); Live(d, 400);
                var run = Get<SimRun>(d, "liveRun"); var p = Get<EvoPossession>(d, "possess");
                int s = -1; double fed = 0; for (int i = 0; i < SimKernel.MAXN; i++) if (run.k.alive[i] && run.k.age[i] > 150 && run.k.wsd[SimPlanet.CellOf(run.k.pos[i * 3], run.k.pos[i * 3 + 1], run.k.pos[i * 3 + 2], PlanetWater.NW)] < -3f && run.k.energy[i] > fed) { fed = run.k.energy[i]; s = i; }
                d.rig.followId = (int)run.k.ids[s]; Call(d, "TakeOver"); Check(p.Active, "took an animal over");
                p.TestTribeKit(run, d.data); Species(d); d.data.NameSpecies(d.data.SpeciesOf(p.id), "Hearthfolk");
                // ground made over: a hill, a volcano, an asteroid's crater, all away from home
                int Dry(double from) { for (int c = 0; c < run.k.wsd.Length; c += 37) if (run.k.wsd[c] < -8f && SimPlanet.Dist3(run.water.C[c * 3], run.water.C[c * 3 + 1], run.water.C[c * 3 + 2], run.k.homeX, run.k.homeY, run.k.homeZ) > from) return c; return -1; }
                double[] At(int c) => new[] { run.water.C[c * 3], run.water.C[c * 3 + 1], run.water.C[c * 3 + 2] };
                int vents = run.VolcanoVents.Length; var hill = At(Dry(80)); for (int q = 0; q < 6; q++) run.Sculpt(hill[0], hill[1], hill[2], 9.0, 0.5, SimRun.TerraBrush.Raise);
                var vol = At(Dry(150)); Check(run.AddVolcano(vol[0], vol[1], vol[2], out string no), "a volcano made: " + no); var hit = At(Dry(220)); run.Asteroid(hit[0], hit[1], hit[2], 8.0);
                Live(d, 300); Species(d); Live(d, 40);
                Check(p.Active && p.tribes.PlayerTribe, "a tribe of its own");
                // save
                Check((string)Call(d, "SaveWorld", "My: tribe / one?") == null, "saving begins");
                Get<System.Threading.Tasks.Task>(d, "saving").Wait();
                var before = Player(d); var h0 = Hash(run); var kinds = Kinds(d); int id = p.id; long tick = run.tick; int pop = run.Population;
                var land = (double[])run.water.E.Clone(); int craters = InCrater(run); vents = run.VolcanoVents.Length; var fresh = Make("land", 5); int made = 0; for (int c = 0; c < land.Length; c++) if (land[c] != fresh.water.E[c]) made++; fresh.Dispose();
                int torches = p.torches.Count, mask = run.k.campMask; double larder = 0; for (int q = 0; q < SimKernel.NSTORE; q++) larder += run.k.storeFood[q];
                foreach (var f in new[] { typeof(EvoPossession), typeof(EvoTribes), typeof(SimRun), typeof(PlanetWater) }) Debug.Log($"[SaveCheck] saved of {f.Name}: " + string.Join(" ", SaveNames(f)));
                Check((string)Call(d, "SaveWorld", "My: tribe _ one:") == null, "another whose file name would be the same"); Get<System.Threading.Tasks.Task>(d, "saving").Wait();
                var list = EvoReplayDirector.SavedWorlds(); Check(list.Count == 2, $"both kept: {list.Count}"); File.Delete(list[0].path); list.RemoveAt(0);
                 Check(list.Count == 1 && list[0].name == "My: tribe / one?" && list[0].tick == tick && list[0].animals == pop && list[0].stage == "Tribe", $"in the list: {list.Count}, {list[0].name}, {list[0].stage} of the {list[0].species}, {list[0].bytes / 1024} KB");
                // a damaged copy says so
                var bytes = File.ReadAllBytes(list[0].path); bytes[bytes.Length / 2] ^= 0x55; string bad = Path.Combine(dir, "saves", "bad" + SaveFile.Ext); File.WriteAllBytes(bad, bytes);
                Set(d, "menuOpen", true);
                Debug.Log("[SaveCheck] a damaged one: " + Call(d, "OpenWorld", new SaveInfo { path = bad })); Check(typeof(EvoReplayDirector).GetField("openWorld", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null) == null, "a damaged one isn't opened");
                File.WriteAllText(bad, "not a world"); Check(EvoReplayDirector.SavedWorlds().Count(q => q.animals < 0) == 1, "and one that can't be read is still listed");
                Check((string)Call(d, "OpenWorld", list[0]) == null, "opening begins");
                UnityEngine.Object.DestroyImmediate(d.gameObject);
                // open
                d = Stand(dir); Call(d, "EnterOpened"); run = Get<SimRun>(d, "liveRun"); p = Get<EvoPossession>(d, "possess");
                Check(run.tick == tick && run.Population == pop, $"tick {run.tick}, {run.Population} animals");
                Check(p.Active && p.id == id && d.rig.followId == id, $"back in #{id}");
                Check(p.tribes.PlayerTribe && p.torches.Count == torches && run.k.campMask == mask && p.hearthOn && p.larderOn, $"the camp stands ({torches} torches, mask {mask})");
                double off = 0, seenOff = 0; for (int c = 0; c < land.Length; c++) { off = Math.Max(off, Math.Abs(land[c] - run.water.E[c])); seenOff = Math.Max(seenOff, Math.Abs(land[c] - d.data.elevation[c])); }
                Check(made > 50 && off < 1e-3 && seenOff < 1e-3, $"the ground made over ({made} cells) within {off:0.0e0} m, as seen {seenOff:0.0e0}"); Check(run.VolcanoVents.Length == vents && InCrater(run) == craters, $"{vents} volcanoes, {craters} crater cells");
                double l2 = 0; for (int q = 0; q < SimKernel.NSTORE; q++) l2 += run.k.storeFood[q]; Check(Math.Abs(l2 - larder) < 0.01, $"the stores hold {l2:0.0}");
                var after = Player(d); int at = 0; while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                Check(before.Length == after.Length && at == before.Length, $"the player's side is the same, {before.Length} bytes" + (at < before.Length ? $" (differs at {at}, now {after.Length})" : ""));
                Debug.Log("[SaveCheck] rounded away: " + Differ(h0, Hash(run)));
                var k2 = Kinds(d); int other = kinds.Count(q => !k2.TryGetValue(q.Key, out var n) || n != q.Value); Check(other == 0, $"{kinds.Count} animals of the same species ({other} differ)");
                // and on: the clock, births, deaths, the species told apart again, and a save of the opened world
                Live(d, 300); Species(d); var k3 = Kinds(d); int kept = kinds.Count(q => k3.ContainsKey(q.Key)), moved = kinds.Count(q => k3.TryGetValue(q.Key, out var n) && n != q.Value);
                Check(run.tick == tick + 300 && kept > pop / 2 && moved < kept / 10, $"300 ticks on: {run.Population} animals, {kept} of those from the save, {moved} of another species now");
                Check(d.data.species.Any(q => q.name == "Hearthfolk"), "the name given to its kind stays");
                Check((string)Call(d, "SaveWorld", "again") == null, "saved again"); Get<System.Threading.Tasks.Task>(d, "saving").Wait();
                Check(EvoReplayDirector.SavedWorlds()[0].name == "again", "and listed first");
                UnityEngine.Object.DestroyImmediate(d.gameObject);
            }
            catch (Exception e) { fails++; Debug.LogException(e); }
            Debug.Log($"[SaveCheck] {(fails == 0 ? "PASSED" : fails + " FAILED")}"); code = fails == 0 ? 0 : 1;
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        static int InCrater(SimRun r) => ((bool[])typeof(SimRun).GetField("inCrater", NP).GetValue(r)).Count(q => q);
        static List<string> SaveNames(Type t)
        {
            var m = typeof(SimRun).Assembly.GetType("EvolutionReplay.Sim.SaveTypes").GetMethod("Fields"); var o = new List<string>();
            foreach (var f in (System.Collections.IEnumerable)m.Invoke(null, new object[] { t })) o.Add((string)f.GetType().GetField("Item1").GetValue(f));
            return o;
        }
    }
}
