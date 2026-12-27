// Stills of the craft table (EvoCraftTable, EvoCraft: TRIBAL.md section 12). Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoCraftShots.Run [-evoSeed 5] [-evoOut dir] [-evoW 1600 -evoH 900]
// Takes over an animal, gives it the tribe kit (fire, the four throwable materials), opens the table and shoots it empty,
// then works pieces as drags would (stone on stone, the log in its three stages, bark to twine, a wet twig to rope, a twig
// dried) and shoots the result with every discovery on the rim. Logs what was found and what each step said.
using System;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoCraftShots
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        static readonly Type T = typeof(EvoReplayDirector);

        public static void Run()
        {
            int code = 0;
            try { Shots(); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EvoReplayDirector.shotScreen = null;
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        static void Shots()
        {
            int seed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
            int W = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"), H = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
            string outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/craftshots");
            Directory.CreateDirectory(outDir);
            var d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = seed;
            d.liveRunsFolder = Path.GetFullPath("../_claude_scratch/craftshots_runs");
            d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed");
            var run = (SimRun)T.GetField("liveRun", NP).GetValue(d);
            while (run.tick < 600) run.Tick();
            var possess = (EvoPossession)T.GetField("possess", NP).GetValue(d);
            ref var k = ref run.k;
            int best = -1; double be = -1;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || k.age[i] < 300) continue;
                int wc = SimPlanet.CellOf(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], PlanetWater.NW);
                if (k.wsd[wc] > -3f) continue;
                double e = k.energy[i] / k.stats[i * SimKernel.NS + 3];
                if (e > be) { be = e; best = i; }
            }
            if (best < 0) throw new Exception("no animal to take over");
            d.rig.followId = (int)k.ids[best];
            T.GetMethod("TakeOver", NP, null, Type.EmptyTypes, null).Invoke(d, null);
            if (!possess.Active) throw new Exception("take over failed");
            possess.TestTribeKit(run, d.data);
            Debug.Log($"[CR] took over #{k.ids[best]}, tribe fire {possess.TribeFire}, known {possess.craft.KnownCount}, nest action ok {possess.NestActionOk(EvoPossession.NestCraft)}");

            // the real way in: Crafting from the nest's page, through the director's frame and its let-go check
            {
                Debug.Log($"[CR] before: active {possess.Active}, at nest {possess.AtNest(run)}, from home {SimPlanet.Dist3(k.pos[possess.Slot * 3], k.pos[possess.Slot * 3 + 1], k.pos[possess.Slot * 3 + 2], k.homeX, k.homeY, k.homeZ):F1} m");
                // stand in the nest
                k.pos[possess.Slot * 3] = k.homeX; k.pos[possess.Slot * 3 + 1] = k.homeY; k.pos[possess.Slot * 3 + 2] = k.homeZ;
                possess.StartCraft(run);
                Debug.Log($"[CR] start craft: {possess.Crafting}");
                d.data.PullLive(run);
                d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);   // (the replay's clock at now, as in play)
                var lvF = T.GetField("liveView", NP); var lvP = T.GetProperty("liveView", NP);
                lvF?.SetValue(d, true);                                   // (as in play: drawing the present)
                Debug.Log($"[CR] liveView {(lvF != null ? lvF.GetValue(d) : lvP?.GetValue(d))}, follow {d.rig.followId} focus {possess.FocusId}, tick {d.tick} live {run.tick} every {d.data.every}");
                var cf = T.GetMethod("CraftFrame", NP); var cp = T.GetMethod("CheckPossession", NP);
                for (int i = 0; i < 5; i++) { cf.Invoke(d, null); cp.Invoke(d, null); }
                Debug.Log($"[CR] entering: crafting {possess.Crafting}, still in the animal {possess.Active}, phase {T.GetField("craftPhase", NP).GetValue(d)}");
                if (!possess.Active) throw new Exception("opening the craft table let go of the animal");
                if ((int)T.GetField("craftPhase", NP).GetValue(d) == 0) throw new Exception("the craft table didn't open");
                possess.StopCraft(); cf.Invoke(d, null); cp.Invoke(d, null);
                Debug.Log($"[CR] left: crafting {possess.Crafting}, still in the animal {possess.Active}, follow {d.rig.followId}");
            }
            var table = new EvoCraftTable(d.world.parts, d.vertexLitShader, d.flameShader) { sun = d.lighting.sun, moon = d.lighting.moon };
            EvoReplayDirector.shotScreen = new Vector2(W, H);
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            table.Enter(possess.craft);
            var cam = table.Cam;
            cam.targetTexture = rt; cam.aspect = W / (float)H;

            void Shot(string name)
            {
                table.TestFrame();
                var req = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log($"[CR] shot {name}: known {possess.craft.KnownCount}, pieces: {table.TestPieces()}");
            }
            Vector2 mouseAt = new Vector2(-100f, -100f);
            // the table's overlay (OnGUI) drawn into the still, as EvoTerraShots does
            void DrawGui()
            {
                var begin = typeof(GUIUtility).GetMethod("BeginGUI", BindingFlags.Static | BindingFlags.NonPublic);
                var end = typeof(GUIUtility).GetMethod("EndGUI", BindingFlags.Static | BindingFlags.NonPublic);
                var prevA = RenderTexture.active;
                RenderTexture.active = rt;
                GL.PushMatrix();
                try
                {
                    var ps = begin.GetParameters();
                    var gu = typeof(GUIUtility);
                    var stT = gu.Assembly.GetType("UnityEngine.ObjectGUIState");
                    var bc = gu.GetMethod("BeginContainer", BindingFlags.Static | BindingFlags.NonPublic);
                    if (bc != null && stT != null) bc.Invoke(null, new[] { Activator.CreateInstance(stT, true) });
                    begin.Invoke(null, new object[] { 0, Activator.CreateInstance(ps[1].ParameterType), 0 });
                    Event.current = new Event { type = EventType.Repaint, mousePosition = mouseAt };
                    GL.LoadPixelMatrix(0, W, H, 0);
                    GUI.matrix = Matrix4x4.identity;
                    GL.sRGBWrite = false;          // (as the game view draws IMGUI: colours as authored, not brightened)
                    EvoUI.Init();
                    table.testMouse = mouseAt.x < 0f ? (Vector2?)null : mouseAt;
                    table.DrawGUI();
                }
                catch (Exception e) { Debug.LogWarning("[CR] GUI: " + (e.InnerException ?? e)); }
                finally
                {
                    try { end.Invoke(null, new object[] { 0 }); } catch (Exception e) { Debug.LogWarning("[CR] EndGUI: " + (e.InnerException ?? e).Message); }
                    GL.PopMatrix();
                    GL.sRGBWrite = true;
                    RenderTexture.active = prevA;
                }
            }
            void ShotUI(string name) { table.TestFrame(); ShotRaw(name, true); }
            void ShotRaw(string name, bool ui = false)
            {
                var req = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                if (ui) DrawGui();
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log($"[CR] shot {name}");
            }
            void Log(string step) => Debug.Log($"[CR] {step}: \"{table.say}\"");

            Shot("craft_start");
            // stone on stone: a flake
            int sA = table.TestSpawn(EvoCraft.Mat.Stone, new Vector3(-0.3f, 0f, 0.18f));
            int sB = table.TestSpawn(EvoCraft.Mat.Stone, new Vector3(-0.12f, 0f, 0.22f));
            table.TestStroke(sA, sB); Log("stone across stone");
            // the log: bark (stone, 2 passes), a plank (needs an edge), hollowed (flake, 3 passes)
            int log = table.TestSpawn(EvoCraft.Mat.Trunk, new Vector3(0.18f, 0f, -0.05f), 20f);
            table.TestStroke(sA, log, 2); Log("stone across log");
            table.TestStroke(sA, log, 1); Log("stone across bare log");
            int fl = table.TestSpawn(EvoCraft.Mat.Flake, new Vector3(0.0f, 0f, -0.3f), 40f);
            table.TestStroke(fl, log, 2); Log("flake across bare log");
            int log2 = table.TestSpawn(EvoCraft.Mat.Trunk, new Vector3(0.25f, 0f, 0.3f), -15f, 2);
            table.TestStroke(fl, log2, 3); Log("flake across flat log");
            // bark to twine: the bark the first log shed
            int bark = table.TestSpawn(EvoCraft.Mat.Bark, new Vector3(-0.32f, 0f, -0.2f), 70f);
            table.TestStroke(sA, bark, 2); Log("stone across bark");
            // a twig: dry pounds to nothing, wet to rope; one left dried, one wet
            int tw = table.TestSpawn(EvoCraft.Mat.Twig, new Vector3(-0.05f, 0f, -0.45f), 10f);
            table.TestStroke(sA, tw, 2); Log("stone across a plain twig");
            int tw2 = table.TestSpawn(EvoCraft.Mat.Twig, new Vector3(-0.42f, 0f, 0.05f), 100f);
            table.TestWet(tw2, true); Log("twig in the bowl");
            table.TestStroke(sA, tw2, 3); Log("stone across the wet twig");
            int tw3 = table.TestSpawn(EvoCraft.Mat.Twig, new Vector3(0.0f, 0f, 0.0f), -30f);
            table.TestWet(tw3, false); Log("twig in the flame");
            int tw4 = table.TestSpawn(EvoCraft.Mat.Twig, new Vector3(0.0f, 0f, 0.0f), 60f);
            table.TestWet(tw4, true); Log("twig in the bowl again");
            Shot("craft_worked");

            // ---- snapping and trying: every tool, then the failures
            table.Exit(); table.Enter(possess.craft);
            int Sp(EvoCraft.Mat m, float x, float z, float yaw = 0f, EvoCraft.Wet w = EvoCraft.Wet.Plain) => table.TestSpawn(m, new Vector3(x, 0f, z), yaw, 0, w);
            void Rig(string name, int handle, params (int part, EvoCraft.Point at)[] parts)
            {
                foreach (var (part, at) in parts) if (!table.TestSnap(part, handle, at)) Debug.Log($"[CR] {name}: {part} would not snap at {at}");
            }
            var dry = EvoCraft.Wet.Dry; var wet = EvoCraft.Wet.Wet;
            // spear: dry twig, flake at the tip, twine binding
            int spear = Sp(EvoCraft.Mat.Twig, -0.35f, 0.3f, 0f, dry); int f1 = Sp(EvoCraft.Mat.Flake, 0f, 0f); int t1 = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("spear", spear, (f1, EvoCraft.Point.Tip), (t1, EvoCraft.Point.Tip));
            int axe = Sp(EvoCraft.Mat.Twig, 0.2f, 0.32f, 0f, dry); int f2 = Sp(EvoCraft.Mat.Flake, 0f, 0f); int t2 = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("axe", axe, (f2, EvoCraft.Point.Side), (t2, EvoCraft.Point.Side));
            int ham = Sp(EvoCraft.Mat.Twig, -0.4f, 0.0f, 0f, dry); int s1 = Sp(EvoCraft.Mat.Stone, 0f, 0f); int r1 = Sp(EvoCraft.Mat.Rope, 0f, 0f);
            Rig("hammer", ham, (s1, EvoCraft.Point.Tip), (r1, EvoCraft.Point.Tip));
            int rod = Sp(EvoCraft.Mat.Twig, 0.15f, 0.02f, 0f, wet); int t3 = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("rod", rod, (t3, EvoCraft.Point.Tip));
            int bow = Sp(EvoCraft.Mat.Twig, -0.3f, -0.3f, 0f, wet); int r2 = Sp(EvoCraft.Mat.Rope, 0f, 0f);
            Rig("bow", bow, (r2, EvoCraft.Point.Tip), (r2, EvoCraft.Point.Butt));   // (a rope tied by both its ends)
            int sling = Sp(EvoCraft.Mat.Rope, 0.25f, -0.3f); int pb = Sp(EvoCraft.Mat.Pebble, 0f, 0f);
            Rig("sling", sling, (pb, EvoCraft.Point.Cradle));
            Shot("craft_rigs");
            Debug.Log($"[CR] rigs: {table.TestPieces()}");
            // try each (indices of the handles shift as parts are taken in: find them by what they are)
            foreach (var h in new[] { spear, axe, ham, rod, bow, sling })
            {
                var t = table.TestTry(h);
                Log($"try {h} -> {(t == EvoCraft.Tool.Count ? "FAIL" : EvoCraft.ToolNames[(int)t])}");
            }
            Shot("craft_tools");
            ShotRaw("critic_ui_discovery", true);
            table.TestFrame(); table.TestLook(3, 1.1f, 62f, 0f); ShotRaw("craft_tools_close");
            int before = table.Count; bool binned = table.TestBin(table.Count - 1);
            Debug.Log($"[CR] bin: took {binned}, pieces {before} -> {table.Count}");
            table.TestFrame(); table.TestLook(2, 0.8f, 55f, 0f); ShotRaw("craft_bin");
            table.Exit(); table.Enter(possess.craft);
            // failures: a loose spear head, a hammer bound with twine, a dry bow, a green axe, an undried spear
            int a1 = Sp(EvoCraft.Mat.Twig, -0.3f, 0.3f, 0f, dry); int a1f = Sp(EvoCraft.Mat.Flake, 0f, 0f);
            Rig("loose spear", a1, (a1f, EvoCraft.Point.Tip));
            Log($"loose spear -> {table.TestTry(a1)}");
            int a2 = Sp(EvoCraft.Mat.Twig, 0.2f, 0.3f, 0f, dry); int a2s = Sp(EvoCraft.Mat.Stone, 0f, 0f); int a2t = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("twine hammer", a2, (a2s, EvoCraft.Point.Tip), (a2t, EvoCraft.Point.Tip));
            Log($"twine hammer -> {table.TestTry(a2)}");
            int a3 = Sp(EvoCraft.Mat.Twig, -0.3f, -0.1f, 0f, dry); int a3r = Sp(EvoCraft.Mat.Rope, 0f, 0f);
            Rig("dry bow", a3, (a3r, EvoCraft.Point.Tip), (a3r, EvoCraft.Point.Butt));
            Log($"dry bow -> {table.TestTry(a3)}");
            int a4 = Sp(EvoCraft.Mat.Twig, 0.2f, -0.1f, 0f, wet); int a4f = Sp(EvoCraft.Mat.Flake, 0f, 0f); int a4t = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("green axe", a4, (a4f, EvoCraft.Point.Side), (a4t, EvoCraft.Point.Side));
            Log($"green axe -> {table.TestTry(a4)}");
            int a5 = Sp(EvoCraft.Mat.Twig, 0f, -0.35f, 0f); int a5f = Sp(EvoCraft.Mat.Flake, 0f, 0f); int a5t = Sp(EvoCraft.Mat.Twine, 0f, 0f);
            Rig("plain spear", a5, (a5f, EvoCraft.Point.Tip), (a5t, EvoCraft.Point.Tip));
            Log($"plain spear -> {table.TestTry(a5)}");
            Debug.Log($"[CR] after failures: {table.TestPieces()}");
            Shot("craft_failed");
            Debug.Log($"[CR] tools known: {possess.craft.ToolsKnown}");
            {   // ties and bending: a rope tied by both ends to a soaked twig, a plain twig and a plank, each drawn from its middle
                table.TestClear();
                int bw = Sp(EvoCraft.Mat.Twig, 0.0f, 0.15f, 0f, wet); int br = Sp(EvoCraft.Mat.Rope, 0.0f, -0.1f);
                int pt = Sp(EvoCraft.Mat.Twig, -0.6f, 0.15f, 0f); int prp = Sp(EvoCraft.Mat.Rope, -0.6f, -0.1f);
                int pk = Sp(EvoCraft.Mat.Plank, 0.6f, 0.15f, 0f); int pkr = Sp(EvoCraft.Mat.Rope, 0.6f, -0.1f);
                foreach (var (h2, c2) in new[] { (bw, br), (pt, prp), (pk, pkr) })
                { table.TestSnap(c2, h2, EvoCraft.Point.Tip); table.TestSnap(c2, h2, EvoCraft.Point.Butt); }
                table.TestFrame(); Shot("craft_ties_slack");
                table.TestPull(br, new Vector3(0.0f, 0f, -0.32f), 40); table.TestLetGo();
                table.TestPull(prp, new Vector3(-0.6f, 0f, -0.32f), 40); table.TestLetGo();
                table.TestPull(pkr, new Vector3(0.6f, 0f, -0.32f), 40);
                Log($"bend: wet twig {table.TestBend(bw):F2}, plain twig {table.TestBend(pt):F2}, plank {table.TestBend(pk):F2}");
                table.TestPull(br, new Vector3(0.0f, 0f, -0.32f), 40);
                Log($"bend held: wet twig {table.TestBend(bw):F2} (the plank springs back to {table.TestBend(pk):F2})");
                table.TestFrame(); Shot("craft_ties_drawn");
                table.TestPull(br, new Vector3(0.0f, 0f, -0.32f), 2); table.TestFrame(); table.TestLook(3, 1.0f, 62f, 0f); ShotRaw("craft_ties_drawn_close");
                table.TestLetGo(); table.TestStep(6); Log($"let go, 0.1 s: wet twig {table.TestBend(bw):F2}"); table.TestStep(54); Log($"let go, 1 s: wet twig {table.TestBend(bw):F2}"); table.TestFrame(); table.TestLook(3, 1.0f, 62f, 0f); ShotRaw("craft_ties_slack_close");
                table.TestLetGo();
                var tb = table.TestTry(bw); Log($"tied bow tried: {(tb == EvoCraft.Tool.Count ? "FAIL" : EvoCraft.ToolNames[(int)tb])}");
                table.TestClear();
            }
            // momentum: a stone flicked slides on and stops; a twig held by one end swings round to trail; a log barely slides;
            // a stone thrown at the pen's edge knocks back
            {
                int st = Sp(EvoCraft.Mat.Stone, -0.9f, 0.2f);
                float slid = table.TestThrow(st, new Vector3(-0.9f, 0f, 0.2f), new Vector3(-0.5f, 0f, 0.2f), 12, 120);
                int mt = Sp(EvoCraft.Mat.Twig, 0.3f, 0.3f);
                float y0 = table.TestYaw(mt);
                table.TestThrow(mt, new Vector3(0.12f, 0f, 0.3f), new Vector3(0.12f, 0f, -0.2f), 30, 0);
                int lg = Sp(EvoCraft.Mat.Trunk, 0.9f, 0.1f);
                float slidLog = table.TestThrow(lg, new Vector3(0.9f, 0f, 0.1f), new Vector3(1.2f, 0f, 0.1f), 12, 120);
                int sb = Sp(EvoCraft.Mat.Stone, 0f, 0.4f);
                table.TestThrow(sb, new Vector3(0f, 0f, 0.4f), new Vector3(0f, 0f, 0.8f), 8, 180);
                Log($"momentum: stone slid {slid:F2} m on, log {slidLog:F2} m; twig held by its end and pulled toward the camera turned {Mathf.DeltaAngle(y0, table.TestYaw(mt)):F0} deg (yaw {table.TestYaw(mt):F0}); stone thrown at the back stopped at {table.TestPos(sb)}");
                table.TestFrame(); Shot("craft_momentum");
                table.TestClear();
            }
            // cords drag: pull a rope and a twine by one end round a curve, they trail behind without stretching
            {
                int rp = Sp(EvoCraft.Mat.Rope, -0.8f, 0.45f); int tn = Sp(EvoCraft.Mat.Twine, 0.8f, 0.45f);
                foreach (var (i, sx) in new[] { (rp, -1f), (tn, 1f) })
                {
                    var c0 = table.TestChain(i);
                    for (int st = 0; st <= 90; st++)
                    {
                        float a = st / 90f * Mathf.PI * 1.2f;
                        table.TestDrag(i, new Vector3(sx * (0.8f - 0.45f * Mathf.Sin(a)), 0f, 0.1f + 0.35f * Mathf.Cos(a)));
                        table.TestSettle(1, 1f / 60f);
                    }
                    var c = table.TestChain(i);
                    float len = 0f, maxSeg = 0f, minSeg = 9f;
                    for (int j = 0; j + 1 < c.Length; j++) { float l = (c[j + 1] - c[j]).magnitude; len += l; maxSeg = Mathf.Max(maxSeg, l); minSeg = Mathf.Min(minSeg, l); }
                    Debug.Log($"[CR] cord {i}: held end at {c[0]}, tail at {c[c.Length - 1]}, length {len:F3}, links {minSeg:F3}..{maxSeg:F3}");
                    table.TestDrag(i, c[0]); table.TestFrame(); ShotRaw(i == rp ? "craft_rope_held" : "craft_twine_held");
                    table.TestDrop(); table.TestSettle(30, 1f / 60f);
                }
            }

            // ---- critic set: the craft pieces beside the world's (their far versions), close
            table.TestClear();
            {
                string[] craftP = { "Craft_Stone", "Craft_Pebble", "Craft_Twig", "Craft_Trunk", "Craft_Flake", "Craft_Bark", "Craft_Twine", "Craft_Rope", "Craft_Plank" };
                string[] worldP = { "Stone_Medium", "Stone_Small", "Twigs_B", "Log_A", null, null, null, null, null };
                for (int i = 0; i < craftP.Length; i++)
                {
                    float x = -1.36f + i * 0.34f;
                    table.TestShowPart(craftP[i], new Vector3(x, 0f, -0.3f), 90f);
                    if (worldP[i] != null) table.TestShowPart(worldP[i], new Vector3(x, 0f, 0.42f), 90f, worldP[i] == "Log_A" ? 0.4f : worldP[i] == "Stone_Medium" ? 0.45f : 0.8f);
                }
                table.TestFrame(); table.TestLook(3, 2.7f, 68f, 0f); ShotRaw("critic_compare");
                table.TestClearParts();
            }
            // the floor and the wall up close
            table.TestFrame(); table.TestLook(3, 0.8f, 55f, 0f); ShotRaw("critic_floor_close");
            { var cam0 = table.Cam.transform; cam0.localPosition = new Vector3(1.2f, 0.55f, 0.25f); cam0.localRotation = Quaternion.LookRotation(new Vector3(0.6f, -0.55f, 0.5f)); ShotRaw("critic_wall_corner"); }
            // a scene in use, with the overlay: tools made, pieces about, a twig held in the water (its tip)
            {
                int sp = Sp(EvoCraft.Mat.Twig, -0.5f, 0.15f, 20f, dry); int sf = Sp(EvoCraft.Mat.Flake, 0f, 0f); int stw = Sp(EvoCraft.Mat.Twine, 0f, 0f);
                table.TestSnap(sf, sp, EvoCraft.Point.Tip); table.TestSnap(stw, sp, EvoCraft.Point.Tip); table.TestTry(sp);
                Sp(EvoCraft.Mat.Stone, 0.3f, 0.2f); Sp(EvoCraft.Mat.Trunk, 0.1f, -0.25f, 10f, 0); Sp(EvoCraft.Mat.Rope, 0.6f, -0.1f, 40f);
                int held = Sp(EvoCraft.Mat.Twig, 1.0f, -0.62f, -30f);
                table.TestDrag(held, new Vector3(1.0f, 0f, -0.62f));
                table.TestFrame(); mouseAt = table.TestScreenOf(held, W, H);
                ShotUI("critic_ui_in_use");
                table.TestDrop(); mouseAt = new Vector2(-100f, -100f);
                table.TestFrame(); table.TestHover(sp); mouseAt = table.TestScreenOf(sp, W, H); ShotUI("critic_ui_hover"); table.TestHover(-1); mouseAt = new Vector2(-100f, -100f);
            }

            // ---- effects, caught mid-flight
            table.TestClear();
            {
                int fxS1 = Sp(EvoCraft.Mat.Stone, -0.1f, 0.05f), fxS2 = Sp(EvoCraft.Mat.Stone, 0.05f, 0.0f);
                int fxLg = Sp(EvoCraft.Mat.Trunk, 0.55f, 0.1f, 15f); int fxFl = Sp(EvoCraft.Mat.Flake, 0.4f, -0.05f);
                table.TestStrikeFx(fxS1, fxS2); table.TestStrikeFx(fxFl, fxLg); table.TestFx(5, 1f / 60f);
                table.TestFrame(); table.TestLook(3, 1.0f, 55f, 0f); ShotRaw("critic_fx_strike");
                table.TestClear(); table.TestFx(200, 1f / 30f);
                int fxTw = Sp(EvoCraft.Mat.Twig, -1.05f, -0.6f, 30f, EvoCraft.Wet.Wet);
                table.TestHold(fxTw, new Vector3(-1.05f, 0f, -0.66f));
                for (int st2 = 0; st2 < 60; st2++) { if (st2 % 2 == 0) { table.TestSteam(new Vector3(-1.05f - UnityEngine.Random.Range(0.07f, 0.17f), 0.5f, -0.66f), 1); table.TestSteam(new Vector3(-1.05f + UnityEngine.Random.Range(0.07f, 0.17f), 0.5f, -0.66f), 1); } table.TestFx(1, 1f / 60f); }
                table.TestFrame(); table.TestLook(0, 1.0f, 28f, 15f); ShotRaw("critic_fx_steam");
                table.TestClear(); table.TestFx(200, 1f / 30f);
                int fxBw = Sp(EvoCraft.Mat.Twig, 0.0f, 0.0f, 0f, EvoCraft.Wet.Wet); int fxRp = Sp(EvoCraft.Mat.Rope, 0f, 0f);
                table.TestSnap(fxRp, fxBw, EvoCraft.Point.Tip); table.TestSnap(fxRp, fxBw, EvoCraft.Point.Butt); table.TestTry(fxBw); table.TestDiscoverFx(fxBw); table.TestFx(14, 1f / 60f);
                table.TestFrame(); ShotRaw("critic_fx_discover", true);
                table.TestLook(3, 0.9f, 55f, 0f); ShotRaw("critic_fx_discover_close");
                table.TestClear(); table.TestFx(300, 1f / 30f);
            }

            // ---- the fire and the water, close
            table.TestFrame(); table.TestLook(0, 0.75f, 35f, 20f); ShotRaw("craft_fire");
            table.TestRipple(new Vector3(0.03f, 0f, 0.02f), 0.35f); table.TestRipple(new Vector3(-0.05f, 0f, -0.03f), 0.9f);
            table.TestFrame(); table.TestLook(1, 0.7f, 50f, -15f); ShotRaw("craft_water");
            table.TestFrame(); ShotRaw("craft_table_end");
            Debug.Log($"[CR] rim: {string.Join(", ", possess.craft.Rim())}");
            table.Exit();
            table.Dispose();
            Debug.Log("[CR] DONE");
        }
    }
}
