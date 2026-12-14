using System;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Screenshots of the den creator from the real game (play mode, with graphics; not batch mode):
    /// Unity.exe -projectPath ... -executeMethod EvolutionReplay.Editor.EvoCreatorShots.Run -evoOut "D:\...\shots"
    /// Opens the scene, enters play mode, waits for the live sim, takes over a plant eater, and captures:
    /// 1 the den's scent swirl (a den put ~120 m away), 2 at the den (the ring and the K prompt), 3 the creator,
    /// 4 the creator with a change drafted. The limbs are given some experience so the levels show (a demo, not earned).
    /// Quits the editor when done (or after 10 minutes).</summary>
    [InitializeOnLoad]
    public static class EvoCreatorShots
    {
        const string Key = "EvoCreatorShots.out";
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        public static void Run()
        {
            EditorPrefs.SetInt(Key + ".mode", 0);
            EditorPrefs.SetString(Key + ".project", Application.dataPath);
            EditorPrefs.SetInt(Key + ".pid", System.Diagnostics.Process.GetCurrentProcess().Id);
            string outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("Temp/creator_shots");
            Directory.CreateDirectory(outDir);
            EditorPrefs.SetString(Key, outDir);
            EditorPrefs.SetFloat(Key + ".t0", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene("Assets/EvolutionReplay/EvolutionReplay.unity");
            EditorApplication.EnterPlaymode();
        }

        /// <summary>Quick test, from the menu: play, take over a plant eater, make its den right where it stands and give its
        /// limbs some levels (a demo, not earned) and unlimited points, then leave you in control: press K.</summary>
        [MenuItem("Evolution/Play: den studio test")]
        static void PlayTest()
        {
            EditorPrefs.SetString(Key, "");
            EditorPrefs.SetInt(Key + ".mode", 1);
            EditorPrefs.SetString(Key + ".project", Application.dataPath);
            EditorPrefs.SetInt(Key + ".pid", System.Diagnostics.Process.GetCurrentProcess().Id);
            EditorPrefs.SetFloat(Key + ".t0", (float)EditorApplication.timeSinceStartup);
            stage = 0; waitUntil = 0;
            if (EditorSceneManager.GetActiveScene().path != "Assets/EvolutionReplay/EvolutionReplay.unity"
                && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene("Assets/EvolutionReplay/EvolutionReplay.unity");
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        static bool TestMode => EditorPrefs.GetInt(Key + ".mode", 0) == 1;

        static EvoCreatorShots()
        {
            if (!EditorPrefs.HasKey(Key) || !Mine) return;
            EditorApplication.update += Tick;
        }

        /// <summary>EditorPrefs are shared by every editor on the machine: only the editor (process and project) that
        /// started the run may act on it, never another one that happens to be open (it would drive that session's play
        /// mode and, at the end, quit it).</summary>
        static bool Mine => EditorPrefs.GetString(Key + ".project", "") == Application.dataPath
                            && EditorPrefs.GetInt(Key + ".pid", -1) == System.Diagnostics.Process.GetCurrentProcess().Id;

        static int stage; static double waitUntil; static int frames;

        static void Log(string s) => Debug.Log("[creator shots] " + s);

        static void Finish(int code)
        {
            EditorApplication.update -= Tick;
            bool test = TestMode, mine = Mine;
            EditorPrefs.DeleteKey(Key); EditorPrefs.DeleteKey(Key + ".mode"); EditorPrefs.DeleteKey(Key + ".t0");
            EditorPrefs.DeleteKey(Key + ".project"); EditorPrefs.DeleteKey(Key + ".pid");
            if (!mine) return;
            if (test) { Log(code == 0 ? "ready: your den is here, press K" : "test setup failed"); return; }
            Log("done, exit " + code);
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
            // quit only an editor started for this from the command line (never one opened by hand)
            if (Environment.CommandLine.Contains("EvoCreatorShots.Run")) EditorApplication.delayCall += () => EditorApplication.Exit(code);
        }

        static void Tick()
        {
            if (!Mine) { EditorApplication.update -= Tick; return; }
            if (!EditorApplication.isPlaying) return;
            if (EditorApplication.timeSinceStartup - EditorPrefs.GetFloat(Key + ".t0", 0) > 600) { Log("timed out"); Finish(2); return; }
            if (EditorApplication.timeSinceStartup < waitUntil) return;
            try { Step(); }
            catch (Exception e) { Debug.LogException(e); Finish(1); }
        }

        static void Wait(double s) => waitUntil = EditorApplication.timeSinceStartup + s;

        static void Shot(string name)
        {
            string p = Path.Combine(EditorPrefs.GetString(Key), name + ".png");
            ScreenCapture.CaptureScreenshot(p);
            Log("shot " + p);
        }

        static void Step()
        {
            var dir = UnityEngine.Object.FindFirstObjectByType<EvoReplayDirector>();
            if (dir == null) return;
            var T = typeof(EvoReplayDirector);
            var run = T.GetField("liveRun", F).GetValue(dir) as SimRun;
            bool ready = (bool)T.GetField("ready", F).GetValue(dir);
            var possess = (EvoPossession)T.GetField("possess", F).GetValue(dir);
            switch (stage)
            {
                case 0:
                    if (!ready || run == null || run.tick < 400) return;
                    {   // a well-fed plant eater
                        ref var k = ref run.k;
                        int best = -1; double be = -1;
                        for (int i = 0; i < SimKernel.MAXN; i++)
                        {
                            if (!k.alive[i] || k.age[i] < 300 || k.genes[i * SimKernel.NG + 7] > 0.4) continue;
                            double e = k.energy[i] / k.stats[i * SimKernel.NS + 3];
                            if (e > be) { be = e; best = i; }
                        }
                        if (best < 0) return;
                        dir.rig.followId = (int)k.ids[best];
                        T.GetMethod("TakeOver", F, null, Type.EmptyTypes, null).Invoke(dir, null);
                        Log($"took over #{k.ids[best]}, active {possess.Active}");
                    }
                    stage = 1; Wait(4); return;
                case 1:
                    {
                        if (!possess.Active) { stage = 0; return; }
                        ref var k = ref run.k;
                        int s = possess.Slot;
                        double px = k.pos[s * 3], py = k.pos[s * 3 + 1], pz = k.pos[s * 3 + 2];
                        // a den ~120 m ahead and to the side, on the same sphere
                        double hx = k.hdir[s * 3], hy = k.hdir[s * 3 + 1], hz = k.hdir[s * 3 + 2];
                        double r = Math.Sqrt(px * px + py * py + pz * pz);
                        double qx = px + 100 * hx + 60 * (py * hz - pz * hy) / r, qy = py + 100 * hy + 60 * (pz * hx - px * hz) / r, qz = pz + 100 * hz + 60 * (px * hy - py * hx) / r;
                        double qr = Math.Sqrt(qx * qx + qy * qy + qz * qz);
                        qx *= r / qr; qy *= r / qr; qz *= r / qr;
                        SetHome(run, possess, qx, qy, qz);
                        // some experience, so the levels show
                        var lv = possess.levels;
                        for (int c = 0; c < LimbChains.MAXC; c++)
                        {
                            if (!possess.design.Present(c)) continue;
                            double xp = EvoLimbLevels.XpFor(1 + (c * 2 + 1) % 4) + 13 * c;
                            lv.xp[c] = xp; lv.byUse[c, c % 3 == 0 ? SimKernel.CU_LAND : c % 3 == 1 ? SimKernel.CU_HIT : SimKernel.CU_REACH] = xp;
                        }
                    }
                    if (TestMode)
                    {
                        possess.levels.unlimited = true;              // test freely: every change can pay
                        ref var k = ref run.k;
                        int s = possess.Slot;
                        SetHome(run, possess, k.pos[s * 3], k.pos[s * 3 + 1], k.pos[s * 3 + 2]);
                        Finish(0); return;
                    }
                    stage = 2; Wait(3); return;
                case 2: Shot("1_scent_away"); stage = 3; Wait(1.5); return;
                case 3:
                    {
                        ref var k = ref run.k;
                        int s = possess.Slot;
                        SetHome(run, possess, k.pos[s * 3], k.pos[s * 3 + 1], k.pos[s * 3 + 2]);
                    }
                    stage = 4; Wait(2.5); return;
                case 4: Shot("2_at_den"); stage = 5; Wait(1.5); return;
                case 5:
                    T.GetMethod("OpenCreator", F).Invoke(dir, null);
                    stage = 6; Wait(0.4); return;
                case 6: Shot("3_paper_wave"); stage = 7; Wait(4); return;
                case 7: MoveMouse(Screen.width * 0.5f, Screen.height - 300f); stage = 8; Wait(1); return;
                case 8: Shot("4_paper_world"); stage = 9; Wait(0.5); return;
                case 9:
                    {   // hover the front-most limb's end
                        var tip = FrontTip(dir, T, possess, out _);
                        if (tip.HasValue) MoveMouse(tip.Value.x, Screen.height - tip.Value.y);
                    }
                    stage = 10; Wait(1); return;
                case 10: Shot("5_hover_limb"); stage = 100; Wait(0.3); return;
                // ---- the living body under your hand: a root's socket, a pull it can pay for, one it can't, the wobble
                case 100:
                    {
                        var pts = FrontPts(dir, T, possess, out _);
                        if (pts != null) MoveMouse(pts[0].x, Screen.height - pts[0].y);
                    }
                    stage = 101; Wait(0.8); return;
                case 101: Shot("5b_hover_root_socket"); stage = 102; Wait(0.2); return;
                case 102:
                    {
                        var pts = FrontPts(dir, T, possess, out _);
                        if (pts != null) { grabAt = pts[pts.Count - 1]; MoveMouse(grabAt.x, Screen.height - grabAt.y); }
                    }
                    stage = 103; Wait(0.4); return;
                case 103: Press(true); stage = 104; Wait(0.3); return;
                case 104:
                    {   // pull the end out a little: within its points (a bend is free, a little growth costs)
                        var away = (grabAt - new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)).normalized;
                        var p = grabAt + away * 35f + new Vector2(0f, 20f);
                        MoveMouse(p.x, Screen.height - p.y);
                    }
                    stage = 105; Wait(0.9); return;
                case 105: Shot("5c_pull_within_budget"); stage = 106; Wait(0.1); return;
                case 106:
                    {   // and far past it: it strains, the node lags on an elastic
                        possess.levels.unlimited = false;
                        var away = (grabAt - new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)).normalized;
                        var p = grabAt + away * 420f;
                        MoveMouse(p.x, Screen.height - p.y);
                    }
                    stage = 107; Wait(1.0); return;
                case 107: Shot("5d_pull_past_budget_strained"); Log($"strained: over {T.GetField("grabOver", F).GetValue(dir)}"); stage = 108; Wait(0.1); return;
                case 108: Press(false); stage = 109; Wait(0.12); return;
                case 109: Shot("5e_let_go_wobble"); stage = 11; Wait(1.5); return;
                case 11:
                    {   // draft a change: that limb longer and thicker, with a claw at its end; drag a club over it
                        var tip = FrontTip(dir, T, possess, out int pick);
                        var draft = (EvoCreatorDesign.Edit[])T.GetField("draft", F).GetValue(dir);
                        var d = possess.design;
                        var e = draft[pick];
                        e.lenMul = 1.4; e.radMul = 1.2;
                        var bt = new double[5];
                        for (int t = 0; t < 5; t++) bt[t] = d.baseRow[LimbChains.Off(pick) + LimbChains.GRIP + t];
                        EvoCreatorDesign.SetTipKind(e.tip, bt, 1, 0.7);
                        draft[pick] = e;
                        // and a look: that limb's first segment turned up, the back arched, the rump stretched
                        var sh = (CreatureBlueprint)T.GetField("draftShape", F).GetValue(dir);
                        sh.bend[CreatureBlueprint.I(pick, 0)] = Quaternion.AngleAxis(35f, Vector3.forward);
                        sh.spine[4] = new Vector3(0f, 0.12f, 0.15f); sh.spine[0] = new Vector3(-0.15f, 0.05f, 0f);
                        T.GetField("creatorDirty", F).SetValue(dir, true);
                        Log($"drafted limb {pick}: cost {d.Cost(pick, e, sh)} (the bend and spine are free), free {possess.levels.Points(pick)}");
                    }
                    stage = 12; Wait(6); return;
                case 12:
                    {
                        var tip = FrontTip(dir, T, possess, out _);
                        if (tip.HasValue) MoveMouse(tip.Value.x + 30f, Screen.height - tip.Value.y + 25f);
                        T.GetField("trayDrag", F).SetValue(dir, 2);
                    }
                    stage = 13; Wait(1); return;
                case 13: Shot("6_drafted_dragging_club"); T.GetField("trayDrag", F).SetValue(dir, -1); stage = 14; Wait(0.5); return;
                case 14:
                    dir.rig.yaw += 130f;
                    MoveMouse(80f, Screen.height - 70f);
                    stage = 15; Wait(1.5); return;
                case 15: Shot("7_other_side_deaths_hover"); stage = 16; Wait(0.5); return;
                case 16:
                    // close on the changed design: you are remade in it, pop up and shake
                    MoveMouse(Screen.width * 0.5f, 80f);
                    T.GetMethod("CloseCreator", F).Invoke(dir, null);
                    stage = 17; Wait(0.22); return;
                case 17: Shot("8_remade_pop_shake"); stage = 18; Wait(1.5); return;
                case 18: Shot("9_after"); stage = 19; Wait(0.5); return;
                case 19: Finish(0); return;

            }
        }

        static Vector2 grabAt;

        static void Press(bool down)
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m == null) return;
            UnityEngine.InputSystem.LowLevel.InputState.Change(m.leftButton, down ? 1f : 0f);
        }

        /// <summary>The front-most limb's nodes on screen (GUI pixels, root first), the side nearer the camera.</summary>
        static System.Collections.Generic.List<Vector2> FrontPts(EvoReplayDirector dir, Type T, EvoPossession possess, out int pick)
        {
            FrontTip(dir, T, possess, out pick);
            var list = (System.Collections.IList)T.GetField("screenLimbs", F).GetValue(dir);
            System.Collections.Generic.List<Vector2> best = null; float bz = 1e9f;
            foreach (var o in list)
            {
                var ot = o.GetType();
                int c = (int)ot.GetField("chain").GetValue(o); float z = (float)ot.GetField("depth").GetValue(o);
                var pts = (System.Collections.Generic.List<Vector2>)ot.GetField("pts").GetValue(o);
                if (c != pick || pts.Count < 2 || z <= 0 || z > bz) continue;
                bz = z; best = new System.Collections.Generic.List<Vector2>(pts);
            }
            return best;
        }

        static void MoveMouse(float x, float y)
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m == null) return;
            UnityEngine.InputSystem.LowLevel.InputState.Change(m.position, new Vector2(x, y));
        }

        /// <summary>The front-most limb's end on screen (GUI pixels), from the studio's limbs this frame.</summary>
        static Vector2? FrontTip(EvoReplayDirector dir, Type T, EvoPossession possess, out int pick)
        {
            var d = possess.design; pick = -1; double bu = -1;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                if (!d.Present(c)) continue;
                double u = d.baseRow[LimbChains.Off(c) + LimbChains.U];
                if (u > bu) { bu = u; pick = c; }
            }
            var list = (System.Collections.IList)T.GetField("screenLimbs", F).GetValue(dir);
            Vector2? best = null; float bz = 1e9f;
            foreach (var o in list)
            {
                var ot = o.GetType();
                int c = (int)ot.GetField("chain").GetValue(o); float z = (float)ot.GetField("depth").GetValue(o);
                var pts = (System.Collections.Generic.List<Vector2>)ot.GetField("pts").GetValue(o);
                if (c != pick || pts.Count < 2 || z <= 0 || z > bz) continue;
                bz = z; best = pts[pts.Count - 1];
            }
            return best;
        }

        static void SetHome(SimRun run, EvoPossession possess, double x, double y, double z)
        {
            possess.journal.SetHome(x, y, z, default);
            possess.journal.current.colour = new Color(0.98f, 0.72f, 0.3f);
            run.k.homeOn = true; run.k.homeX = x; run.k.homeY = y; run.k.homeZ = z;
        }
    }
}
