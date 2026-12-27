// The villagers' day (SimKernel.Village, EvoTribes.Village: TRIBAL.md section 14), checked and drawn. Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoVillageShots.Run [-evoSeed 5] [-evoOut dir]
// Takes over an animal, makes it a tribe with the kit's camp (EvoPossession.TestTribeKit), then logs what everyone is doing
// through a day (yours and the neighbours'), how your village does over the next days, and a raid on it; stills on the way.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoVillageShots
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static readonly string[] Doing = { "-", "sleep", "fire", "forage", "drop", "craft", "guard", "play", "keep", "order", "hide", "fight" };
        static EvoReplayDirector d; static SimRun run; static EvoPossession possess; static RenderTexture rt; static Camera cam; static string outDir;
        const int W = 1600, H = 900;
        static readonly Queue<Action> steps = new Queue<Action>();

        public static void Run()
        {
            try { Setup(); } catch (Exception e) { Debug.LogException(e); End(1); return; }
            UnityEditor.EditorApplication.update += Next;      // one still an editor update (within one the frame never advances)
        }
        static void Next()
        {
            try { if (steps.Count > 0) { steps.Dequeue()(); return; } Debug.Log("[VS] gone in all: " + string.Join(", ", gone.Select(g => g.Key + " " + g.Value))); Debug.Log("[VS] DONE"); End(0); }
            catch (Exception e) { Debug.LogException(e); End(1); }
        }
        static void End(int code) { UnityEditor.EditorApplication.update -= Next; EvoReplayDirector.shotScreen = null; if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code); }

        static object F(object o, string f) => o.GetType().GetField(f, NP).GetValue(o);
        static void Tick(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Keep(); Roll(); run.Tick(); possess.OnTicked(run); Missing();
                if (run.tick % 20 == 0)
                {
                    typeof(EvoPossession).GetField("popCountAt", NP).SetValue(possess, 0f); typeof(EvoPossession).GetField("hutNextAt", NP).SetValue(possess, 0f);
                    typeof(EvoPossession).GetMethod("CapacityTick", NP).Invoke(possess, new object[] { run });
                }
            }
        }
        // how each of your people goes: slot, id, strength, age, what they were doing
        static readonly List<(int j, long id, double e, long age, int doing)> roll = new List<(int, long, double, long, int)>();
        static readonly Dictionary<string, int> gone = new Dictionary<string, int>();
        static void Roll()
        {
            ref var k = ref run.k; roll.Clear();
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j]) roll.Add((j, k.ids[j], k.energy[j] / k.stats[j * SimKernel.NS + 3], k.age[j], k.VillageOf(j) >= 0 ? k.VillagerDoing(j, out _) : -1));
        }
        /// <summary>Who was at it: side (0 wild), what it eats, how old.</summary>
        static string Biter(int who)
        {
            ref var k = ref run.k; string s = "";
            for (int j = 0; j < SimKernel.MAXN; j++)
                if (k.alive[j] && j != who && k.aaA[j] == who) s += $"[side {k.SideOf(j)}{(k.IsPlayer(j) ? " player" : "")} diet {k.genes[j * SimKernel.NG + 7]:0.0} village {k.VillageOf(j)}]";
            return s == "" ? "?" : s;
        }
        static void Missing()
        {
            ref var k = ref run.k;
            foreach (var r in roll)
            {
                if (k.alive[r.j] && k.ids[r.j] == r.id && k.homeBound[r.j]) continue;
                string how = k.alive[r.j] && k.ids[r.j] == r.id ? "left" : r.age >= SimKernel.MAX_AGE - 1 ? "old" : run.tick - k.painT[r.j] < 5 ? "bitten" : r.e < 0.1 ? "weak" : "sudden";
                gone.TryGetValue(how, out int n); gone[how] = n + 1;
                if (how != "old" && n < 60) Debug.Log($"[VS]     gone t{run.tick}: {how} by {Biter(r.j)}, age {r.age}, strength {r.e:0.00}, was {(r.doing < 0 ? "no village" : Doing[r.doing])}, {SimPlanet.Dist3(k.pos[r.j * 3], k.pos[r.j * 3 + 1], k.pos[r.j * 3 + 2], k.homeX, k.homeY, k.homeZ):0} m from home, energy now {k.energy[r.j]:0.0}, drains {string.Join(" ", Enumerable.Range(0, SimKernel.DR).Select(q => run.k.drain[r.j * SimKernel.DR + q].ToString("0.0")))}");
            }
        }
        /// <summary>Nobody plays your animal here: it mustn't die.</summary>
        static void Keep() { ref var q = ref run.k; int me = possess.Slot; if (!possess.Active || !q.alive[me]) return; q.energy[me] = Math.Max(q.energy[me], 0.9 * q.stats[me * SimKernel.NS + 3]);      // (never down: it would eat the larder bare making it up)
            q.age[me] = Math.Min(q.age[me], 1500); }
        static double Hour(double x, double y) { SimPlanet.SunDir(run.tick, out double sx, out double sy, out _); return SimKernel.LocalHour(x, y, sx, sy); }
        static void Until(double x, double y, double h) { for (int i = 0; i < 700; i++) { double a = Hour(x, y); if (a >= h && a < h + 0.3) return; Tick(1); } }

        /// <summary>Who's doing what in a village: arrived / on the way.</summary>
        static string Census(int v)
        {
            ref var k = ref run.k; var n = new int[12]; var there = new int[12]; int pop = 0, kids = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || k.VillageOf(j) != v) continue;
                int w = k.VillagerDoing(j, out bool at); n[w]++; if (at) there[w]++; pop++; if (k.age[j] < SimKernel.CHILD) kids++;
            }
            return $"{pop} people ({kids} children), fed {EvoTribes.Fed(k, v):0.00}: " + string.Join(", ", Enumerable.Range(0, 12).Where(q => n[q] > 0).Select(q => $"{Doing[q]} {there[q]}/{n[q]}"));
        }
        static double Larder()
        {
            ref var k = ref run.k; double s = 0;
            for (int q = 0; q < SimKernel.NSTORE; q++) if (k.storeFood[q] > 0.0 && SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], k.larderX, k.larderY, k.larderZ) < 8.0) s += k.storeFood[q];
            return s;
        }

        /// <summary>Where the food is between the patch and the larder.</summary>
        static double ateWas;
        /// <summary>Tick by tick: what the larder gained and lost, and who near it grew by it (-evoOnly pantry).</summary>
        static void Probe()
        {
            var e = new double[SimKernel.MAXN]; var c = new double[SimKernel.MAXN]; double lost = 0, got = 0, you = 0; var by = new Dictionary<string, double>();
            for (int t = 0; t < 1200; t++)
            {
                double was = Larder(); for (int j = 0; j < SimKernel.MAXN; j++) { e[j] = run.k.intake[j]; c[j] = run.k.carry[j]; }
                Tick(1); ref var k = ref run.k; double now = Larder(), put = 0;
                for (int j = 0; j < SimKernel.MAXN; j++) if (k.VillageOf(j) == SimKernel.VIL_PLAYER && c[j] > k.carry[j]) put += c[j] - k.carry[j];
                got += put; lost += was + put - now;
                for (int j = 0; j < SimKernel.MAXN; j++)
                    if (k.alive[j] && k.intake[j] > e[j] && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], k.larderX, k.larderY, k.larderZ) < 9.0)
                    { string w = $"side {k.SideOf(j)} player {k.IsPlayer(j)} village {k.VillageOf(j)} diet {k.genes[j * SimKernel.NG + 7]:0.0}"; by.TryGetValue(w, out double b); by[w] = b + k.intake[j] - e[j]; }
                if (t % 100 == 99) { int m = possess.Slot; Debug.Log($"[VS] probe t{run.tick}: brought {got:0.0}, gone {lost:0.0}, larder {now:0.0}, you {k.energy[m]:0.0} of {k.stats[m * SimKernel.NS + 3]:0.0}; ate by the larder: {string.Join("; ", by.Select(q => q.Key + " = " + q.Value.ToString("0.0")))}; {Census(SimKernel.VIL_PLAYER)}"); }
            }
        }
        static void Pantry()
        {
            ref var k = ref run.k; int v = SimKernel.VIL_PLAYER, a = SimKernel.VT_AT + v * SimKernel.VW, carrying = 0; double load = 0, all = 0, close = 0; int stores = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.VillageOf(j) == v && k.carry[j] > 0) { carrying++; load += k.carry[j]; }
            double lx = k.tribeHome[a + SimKernel.V_LARDER], ly = k.tribeHome[a + SimKernel.V_LARDER + 1], lz = k.tribeHome[a + SimKernel.V_LARDER + 2];
            for (int q = 0; q < SimKernel.NSTORE; q++) { if (k.storeFood[q] <= 0.0) continue; double f = SimPlanet.Dist3(k.storePos[q * 3], k.storePos[q * 3 + 1], k.storePos[q * 3 + 2], lx, ly, lz); if (f < 40) { all += k.storeFood[q]; stores++; } if (f < 8) close += k.storeFood[q]; }
            float W(double x, double y, double z) => (float)run.k.wsd[SimPlanet.CellOf(x, y, z, SimKernel.NWW)];
            string who = string.Join(" ", Enumerable.Range(0, SimKernel.MAXN).Where(j => run.k.alive[j] && run.k.VillageOf(j) == v && run.k.VillagerDoing(j, out _) == SimKernel.VK_DROP).Take(3).Select(j => $"{SimPlanet.Dist3(run.k.pos[j * 3], run.k.pos[j * 3 + 1], run.k.pos[j * 3 + 2], lx, ly, lz):0.0}m"));
            int wild = 0, mine = 0; for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.VillageOf(j) != v && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], lx, ly, lz) < 6.0) { wild++; if (k.homeBound[j] || k.IsPlayer(j)) mine++; }
            Debug.Log($"[VS]     outsiders ate {k.xstat[11] - ateWas:0.0} from stores (whole world), {wild} outsiders within 6 m of the larder ({mine} yours)"); ateWas = k.xstat[11];
            Debug.Log($"[VS]   t{run.tick} h{Hour(k.homeX, k.homeY):0.0}: larder {close:0.0} (within 40 m {all:0.0} in {stores}), carrying {carrying} ({load:0.0}), droppers off by {who}, larder water {W(lx, ly, lz):0.0}, home-larder {SimPlanet.Dist3(lx, ly, lz, k.homeX, k.homeY, k.homeZ):0.0}, yield {k.tribeHome[a + SimKernel.V_YIELD]:0.00}, shares {k.tribeHome[a + SimKernel.V_JOBS]:0.00}, diet {Enumerable.Range(0, SimKernel.MAXN).Where(j => run.k.alive[j] && run.k.VillageOf(j) == v).Select(j => run.k.genes[j * SimKernel.NG + 7]).DefaultIfEmpty(0).Average():0.00} | {Census(v)}");
        }

        static void Setup()
        {
            outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/villageshots"); Directory.CreateDirectory(outDir);
            d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5"); d.liveRunsFolder = Path.GetFullPath("../_claude_scratch/villageshots_runs"); d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed");
            run = (SimRun)F(d, "liveRun"); possess = (EvoPossession)F(d, "possess");
            while (run.tick < 1500) run.Tick();
            ref var k = ref run.k;
            int best = -1; double be = -1;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {   // the one with most of its own kind about, on dry land
                if (!k.alive[i] || k.age[i] < 300 || k.age[i] > 1500 || k.genes[i * SimKernel.NG + 7] > 0.5 || k.wsd[SimPlanet.CellOf(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], PlanetWater.NW)] > -4f) continue;
                int c = 0;
                for (int j = 0; j < SimKernel.MAXN; j++)
                    if (k.alive[j] && Math.Abs(k.genes[j * SimKernel.NG + 12] - k.genes[i * SimKernel.NG + 12]) + Math.Abs(k.genes[j * SimKernel.NG + 13] - k.genes[i * SimKernel.NG + 13]) + Math.Abs(k.genes[j * SimKernel.NG + 14] - k.genes[i * SimKernel.NG + 14]) < SimKernel.KIN_CD
                        && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2]) < 60.0) c++;
                if (c > be) { be = c; best = i; }
            }
            d.rig.followId = (int)k.ids[best];
            typeof(EvoReplayDirector).GetMethod("TakeOver", NP, null, Type.EmptyTypes, null).Invoke(d, null);
            if (!possess.Active) throw new Exception("take over failed");
            possess.TestTribeKit(run, d.data);
            Debug.Log($"[VS] {possess.tribes.tribes.Count} neighbours");
            cam = Camera.main; rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 }; cam.targetTexture = rt; cam.aspect = W / (float)H;
            d.showUI = false; d.playing = false; d.SetTiltShift(false); d.lighting.depthOfField = false; EvoReplayDirector.shotScreen = new Vector2(W, H);
            EvoNests.nearPerFrame = 1000; UnityEditor.ShaderUtil.allowAsyncCompilation = false;

            int you = SimKernel.VIL_PLAYER; double hx = k.homeX, hy = k.homeY;
            int me = possess.Slot;
            {   // a village as one grows in play: its 16 nearest, of all ages
                var near = Enumerable.Range(0, SimKernel.MAXN).Where(j => run.k.alive[j] && run.k.homeBound[j] && j != me).OrderBy(j => SimPlanet.Dist3(run.k.pos[j * 3], run.k.pos[j * 3 + 1], run.k.pos[j * 3 + 2], run.k.homeX, run.k.homeY, run.k.homeZ)).ToList();
                for (int q = 0; q < near.Count; q++) if (q < 16) run.k.age[near[q]] = 100 + q * 190; else run.k.homeBound[near[q]] = false;
                Debug.Log($"[VS] village of 16, cap {possess.TribeCap}");
            }
            steps.Enqueue(() => Still("_warm", possess.hearthAt, 24f, 38f, 40f));
            steps.Enqueue(() => { for (int q = 0; q < 12; q++) { Tick(50); Pantry(); } Keep(); Debug.Log($"[VS] a day in: larder {Larder():0.0}, {Census(you)}"); });
            if (EvoReplaySetup.Arg("-evoOnly") == "pantry") { steps.Clear(); steps.Enqueue(Probe); return; }
            if (EvoReplaySetup.Arg("-evoOnly") == "raid") { YourRaids(); return; }
            if (EvoReplaySetup.Arg("-evoOnly") == "stay") { Stay(); return; }
            foreach (var (h, name, dist) in new[] { (6.0, "dawn", 24f), (10.0, "morning", 34f), (14.0, "afternoon", 34f), (19.0, "evening", 20f), (0.5, "night", 30f) })
                steps.Enqueue(() =>
                {
                    Until(hx, hy, h); Keep(); Debug.Log($"[VS] {name}: {Census(you)}");
                    Still("you_" + name, name == "evening" || name == "dawn" ? possess.hearthAt : EvoPlanet.ToUnity(new Vector3((float)run.k.homeX, (float)run.k.homeY, (float)run.k.homeZ)), dist, 38f, 40f);
                });
            steps.Enqueue(() => { Until(hx, hy, 11.0); if (possess.campOn[SimKernel.CAMP_WORKSHOP]) Still("you_workshop", possess.campAt[SimKernel.CAMP_WORKSHOP], 8f, 24f, 30f); });
            steps.Enqueue(() => Portrait(you, SimKernel.VK_CRAFT, "pose_work"));
            steps.Enqueue(() => Portrait(you, SimKernel.VK_PLAY, "pose_play"));
            steps.Enqueue(() => { for (int q = 0; q < 8; q++) { Tick(600); Keep(); Debug.Log($"[VS] day {q + 2}: larder {Larder():0.0}, {Census(you)}"); foreach (var n in possess.tribes.news) Debug.Log("[VS]   news " + n); possess.tribes.news.Clear(); } });
            steps.Enqueue(() =>
            {
                foreach (var t in possess.tribes.tribes) Debug.Log($"[VS] the {t.name}: larder {t.food:0.0}, hour {Hour(t.hx, t.hy):0.0}, {Census(t.slot)}");
                var o = possess.tribes.tribes.Where(t => t.mode != SimKernel.TRIBE_MIGRATE).OrderByDescending(t => EvoTribes.Settled(t, run.tick)).First();
                Until(o.hx, o.hy, 18.8); Debug.Log($"[VS] evening at the {o.name}: {Census(o.slot)}");
                Debug.Log($"[VS] its camp: settled {EvoTribes.Settled(o, run.tick)}, huts {EvoTribes.CampHuts(o, run.tick)}, fire {EvoTribes.CampFire(o, run.tick, out _)}");
                Still("camp_evening", EvoPlanet.ToUnity(new Vector3((float)o.hx, (float)o.hy, (float)o.hz)), 30f, 38f, 30f);
                Until(o.hx, o.hy, 11.0); Still("camp_day", EvoPlanet.ToUnity(new Vector3((float)o.hx, (float)o.hy, (float)o.hz)), 30f, 38f, 30f);
            });
            steps.Enqueue(() =>
            {   // the nearest tribe is made to raid you
                ref var q = ref run.k; double X = q.homeX, Y = q.homeY, Z = q.homeZ;
                var o = possess.tribes.tribes.Where(t => t.pop > 6 && t.mode != SimKernel.TRIBE_MIGRATE).OrderBy(t => SimPlanet.Dist3(t.hx, t.hy, t.hz, X, Y, Z)).First();
                double far = SimPlanet.Dist3(o.hx, o.hy, o.hz, X, Y, Z);
                o.mode = SimKernel.TRIBE_RAID; o.modeAt = run.tick; o.rival = -2; o.loot = 0; o.lost = 0; o.party = 9; o.march = (long)(6 * far); possess.tribes.news.Clear();
                Debug.Log($"[VS] raid by the {o.name} from {far:0} m: larder {Larder():0.0}, you {Census(you)}; them {Census(o.slot)}");
                bool shot = false;
                for (int s = 0; s < 260 && o.mode == SimKernel.TRIBE_RAID; s++)
                {
                    Tick(10); Keep();
                    int f = 0; Vector3 at = Vector3.zero;
                    for (int j = 0; j < SimKernel.MAXN; j++) if (run.k.alive[j] && run.k.VillageOf(j) >= 0 && run.k.VillagerDoing(j, out _) == SimKernel.VK_FIGHT) { f++; at = EvoPlanet.ToUnity(new Vector3((float)run.k.pos[j * 3], (float)run.k.pos[j * 3 + 1], (float)run.k.pos[j * 3 + 2])); }
                    if (s % 15 == 0) Debug.Log($"[VS]   raid +{s * 10}: fighting {f}, larder {Larder():0.0}, you {Census(you)}; them {Census(o.slot)}");
                    if (!shot && f >= 5) { shot = true; Still("raid", at, 18f, 35f, 60f); }
                }
                foreach (var n in possess.tribes.news) Debug.Log("[VS]   news " + n);
                Debug.Log($"[VS] after the raid: larder {Larder():0.0}, {Census(you)}");
            });
        }

        // ---------------------------------------------------------------- your raids (hold V, Raid)
        static EvoTribes.Tribe Foe() { ref var q = ref run.k; double X = q.homeX, Y = q.homeY, Z = q.homeZ; return possess.tribes.tribes.Where(t => t.pop > 6 && t.mode != SimKernel.TRIBE_MIGRATE).OrderBy(t => SimPlanet.Dist3(t.hx, t.hy, t.hz, X, Y, Z)).First(); }
        static void News() { foreach (var n in possess.tribes.news) Debug.Log("[VS]   news " + n); possess.tribes.news.Clear(); }
        static Vector3 U(double x, double y, double z) => EvoPlanet.ToUnity(new Vector3((float)x, (float)y, (float)z));
        /// <summary>Walk your animal towards a place, `step` metres.</summary>
        static void Walk(double x, double y, double z, double step)
        {
            ref var k = ref run.k; int m = possess.Slot * 3; double d = SimPlanet.Dist3(k.pos[m], k.pos[m + 1], k.pos[m + 2], x, y, z); if (d < 0.5) return;
            double f = Math.Min(1.0, step / d), l0 = Math.Sqrt(k.pos[m] * k.pos[m] + k.pos[m + 1] * k.pos[m + 1] + k.pos[m + 2] * k.pos[m + 2]);
            double a = k.pos[m] + (x - k.pos[m]) * f, b = k.pos[m + 1] + (y - k.pos[m + 1]) * f, c = k.pos[m + 2] + (z - k.pos[m + 2]) * f, l = l0 / Math.Sqrt(a * a + b * b + c * c);
            k.pos[m] = a * l; k.pos[m + 1] = b * l; k.pos[m + 2] = c * l;
        }
        static int Mine() => Enumerable.Range(0, SimKernel.MAXN).Count(j => run.k.alive[j] && run.k.VillageOf(j) == SimKernel.VIL_PLAYER);
        static int AtYou(int v)
        {
            ref var k = ref run.k; int n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.VillageOf(j) == v && (int)k.aaA[j] == possess.Slot && k.VillagerDoing(j, out _) == SimKernel.VK_FIGHT) n++;
            return n;
        }
        static void Raid(string label, bool lead)
        {
            var o = Foe(); var tr = possess.tribes; int you = SimKernel.VIL_PLAYER; tr.news.Clear();
            Walk(run.k.homeX, run.k.homeY, run.k.homeZ, 1e6); int before = Mine(), dead0 = o.warDead;
            tr.StartRaid(ref run.k, o, run.tick);
            Debug.Log($"[VS] {label}: on the {o.name} ({o.pop}), {SimPlanet.Dist3(run.k.homeX, run.k.homeY, run.k.homeZ, o.hx, o.hy, o.hz):0} m; larder {Larder():0.0}; {EvoTribes.YourParty(run.k, out _, out _, out _)} go");
            bool shot = false, march = false; int most = 0;
            for (int s = 0; s < 900 && tr.raidFoe != null; s++)
            {
                for (int q = 0; q < 10; q++)
                {
                    if (lead && s >= 25)
                    {   // ahead of them, not out of their sight; at the camp, biting
                        int n = EvoTribes.YourParty(run.k, out double cx, out double cy, out double cz); int m = possess.Slot * 3;
                        if (n > 0 && SimPlanet.Dist3(run.k.pos[m], run.k.pos[m + 1], run.k.pos[m + 2], cx, cy, cz) < 12.0) Walk(o.hx, o.hy, o.hz, 0.5);
                    }
                    Tick(1);
                }
                Keep(); most = Math.Max(most, AtYou(o.slot));
                int f = 0; Vector3 at = Vector3.zero;
                for (int j = 0; j < SimKernel.MAXN; j++) if (run.k.alive[j] && run.k.VillageOf(j) >= 0 && run.k.VillagerDoing(j, out _) == SimKernel.VK_FIGHT) { f++; at = U(run.k.pos[j * 3], run.k.pos[j * 3 + 1], run.k.pos[j * 3 + 2]); }
                if (s % 20 == 0) Debug.Log($"[VS]   +{s * 10} {tr.RaidLine} | fighting {f}, at you {AtYou(o.slot)} | you {Census(you)} | them {Census(o.slot)}");
                if (!march && s > 45) { march = true; EvoTribes.YourParty(run.k, out double cx, out double cy, out double cz); Still(label + "_march", U(cx, cy, cz), 16f, 35f, 60f); }
                if (!shot && f >= 4) { shot = true; Still(label + "_fight", at, 18f, 35f, 60f); }
            }
            News(); Debug.Log($"[VS] {label} ended {(tr.raidFoe == null ? "by itself" : "NOT")}: order {tr.order}, most at you {most}, grudge {o.grudgeAt > 0}, their dead {o.warDead - dead0}, you {before} -> {Mine()}");
            for (int q = 0; q < 6; q++) { Tick(100); Debug.Log($"[VS]   home +{(q + 1) * 100}: larder {Larder():0.0}, carrying {Enumerable.Range(0, SimKernel.MAXN).Count(j => run.k.alive[j] && run.k.homeBound[j] && run.k.carry[j] > 0)}, {Census(you)}"); }
        }
        static void YourRaids()
        {
            steps.Enqueue(() => { for (int q = 0; q < 4; q++) Tick(600); Debug.Log("[VS] gone so far: " + string.Join(", ", gone.Select(g => g.Key + " " + g.Value))); Debug.Log($"[VS] ready: patches {run.k.tribeHome[SimKernel.VT_AT + SimKernel.VIL_PLAYER * SimKernel.VW + SimKernel.V_PATCHN]}, yield {run.k.tribeHome[SimKernel.VT_AT + SimKernel.VIL_PLAYER * SimKernel.VW + SimKernel.V_YIELD]:0.00}, larder {Larder():0.0}, {Census(SimKernel.VIL_PLAYER)}"); News(); });
            steps.Enqueue(() =>
            {   // called off on the way
                var tr = possess.tribes; tr.StartRaid(ref run.k, Foe(), run.tick); Tick(400); string was = Census(SimKernel.VIL_PLAYER) + " / " + tr.RaidLine;
                tr.SetOrder(ref run.k, SimKernel.ORDER_FREE, 0, 0, 0); Tick(300); Debug.Log($"[VS] called off: {was} -> {Census(SimKernel.VIL_PLAYER)}, foe {tr.raidFoe != null}");
            });
            steps.Enqueue(() =>
            {   // a bite in peace: they turn on you, and calm down
                var o = Foe(); Walk(o.hx, o.hy, o.hz, 1e6); Tick(30); int calm = AtYou(o.slot); int most = 0;
                run.k.tribeHome[SimKernel.VT_AT + o.slot * SimKernel.VW + SimKernel.V_ANGRY] = run.tick + SimKernel.V_ANGER;
                for (int q = 0; q < 40; q++) { run.Tick(); possess.OnTicked(run); most = Math.Max(most, AtYou(o.slot)); }
                Debug.Log($"[VS] not fighting back: alive {run.k.alive[possess.Slot]}, strength {run.k.energy[possess.Slot] / run.k.stats[possess.Slot * SimKernel.NS + 3]:0.00}"); Tick(360);
                Tick(300); Debug.Log($"[VS] bit one of the {o.name}: at you {calm} before, most {most}, {AtYou(o.slot)} once calm");
            });
            steps.Enqueue(() => Raid("led", true));
            steps.Enqueue(() => { for (int q = 0; q < 3; q++) Tick(600); News(); Raid("alone", false); });
        }
        /// <summary>Left to itself for 20 days (-evoOnly stay).</summary>
        static void Stay()
        {
            steps.Enqueue(() => { for (int q = 0; q < 20; q++) { Tick(600); News(); int pn = Mine(); Debug.Log($"[VS]   day +{q + 1}: {Census(SimKernel.VIL_PLAYER)}; gone {string.Join(", ", gone.Select(g => g.Key + " " + g.Value))}; grown {Enumerable.Range(0, SimKernel.MAXN).Count(j => run.k.alive[j] && run.k.VillageOf(j) == SimKernel.VIL_PLAYER && run.k.age[j] > SimKernel.CHILD)}, expecting {Enumerable.Range(0, SimKernel.MAXN).Count(j => run.k.alive[j] && run.k.VillageOf(j) == SimKernel.VIL_PLAYER && run.k.preg[j] > 0)}, birth {run.k.tribeHome[SimKernel.VT_AT + SimKernel.VIL_PLAYER * SimKernel.VW + SimKernel.V_BIRTH]:0.00000}, full {run.k.homeFull}, me {run.k.alive[possess.Slot]}"); } Debug.Log($"[VS] 20 days on: raids on you {possess.tribes.tribes.Sum(t => t.raidsOnYou)}, {Census(SimKernel.VIL_PLAYER)}"); });
        }

        /// <summary>One of them at that work, close up.</summary>
        static void Portrait(int v, int what, string name)
        {
            for (int t = 0; t < 600; t++)
            {
                ref var k = ref run.k;
                for (int j = 0; j < SimKernel.MAXN; j++)
                    if (k.alive[j] && k.VillageOf(j) == v && k.VillagerDoing(j, out bool at) == what && at && k.tribeHome[SimKernel.VA_AT + j * SimKernel.VS + SimKernel.A_UNTIL] - run.tick > (what == SimKernel.VK_CRAFT ? 40 : 9))
                    { Still(name, EvoPlanet.ToUnity(new Vector3((float)k.pos[j * 3], (float)k.pos[j * 3 + 1], (float)k.pos[j * 3 + 2])), 4f, 28f, 30f, (int)k.ids[j]); return; }
                Tick(1);
            }
            Debug.Log("[VS] nobody to show at " + Doing[what]);
        }

        static void Still(string name, Vector3 p, float dist, float pitch, float yaw, int follow = -1)
        {
            for (int i = 0; i < 3; i++) Tick(1);
            typeof(EvoReplayDirector).GetField("liveView", NP).SetValue(d, true);        // (as in play: the neighbours' camps)
            d.data.PullLive(run); d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
            typeof(EvoReplayDirector).GetField("carryAt", NP).SetValue(d, 0f);
            d.rig.followId = -1; d.rig.cinematic = false; d.SetCloudFade(0.2f);
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = yaw; d.rig.followId = follow;
            for (int i = 0; i < 60; i++) d.Step(1f / 60f, 0f, true, i == 59);
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false); var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply(); RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(tex);
            typeof(EvoReplayDirector).GetField("liveView", NP).SetValue(d, false);
            Debug.Log($"[VS] shot {name}: playing {possess.Active}, live {F(d, "liveView")}, camps {d.world.nests.tribeCamps?.Count}; jobs drawn {d.creatures.jobs.Count}; {d.creatures.IdleCensus()}");
        }
    }
}
