using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: stills of a planet run's rivers where they meet the sea or a lake, where they join each other
    /// and where they rise from springs, each from a low and a high angle, plus the same low shot with the river debug
    /// tint (red: spring head, green: near its mouth, blue: another river joins). For checking the river look without
    /// flying around by hand.
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.RiverShots.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoTick 2000] [-evoEach 3]</summary>
    public static class RiverShots
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                float tick0 = float.Parse(EvoReplaySetup.Arg("-evoTick") ?? "2000");
                int each = int.Parse(EvoReplaySetup.Arg("-evoEach") ?? "3");
                const int W = 1280, H = 720;
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);
                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run;
                d.showUI = false;
                d.syncWorld = true;
                d.tiltShift = false;
                d.startTick = tick0;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.lighting.fullSun = true;                  // daylight wherever the shot is
                // -evoHide "Rivers,Water": switch those objects off (to tell which one draws something)
                foreach (var name in (EvoReplaySetup.Arg("-evoHide") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                        if (r.gameObject.name == name.Trim()) r.enabled = false;
                d.lighting.depthOfField = false;
                var lines = d.world.RiverLines;
                if (lines == null) throw new Exception("this run has no river lines");

                // the features: mouths into still water, junctions, springs (spread out: the longest rivers first)
                var shots = new List<(string name, Vector3 p, Vector3 dir)>();
                var order = new List<ReplayData.RiverLine>(lines);
                order.Sort((a, b) => b.p.Length.CompareTo(a.p.Length));
                int nm = 0, nj = 0, ns = 0;
                foreach (var L in order)
                {
                    int n = L.p.Length;
                    if (n < 3) continue;
                    if (L.mouth >= 0 && !L.intoRiver && nm < each && Far(shots, L.p[L.mouth]))
                        shots.Add(($"mouth{nm++}", L.p[L.mouth], L.p[L.mouth] - L.p[Mathf.Max(0, L.mouth - 3)]));
                    else if (L.mouth >= 0 && L.intoRiver && nj < each && Far(shots, L.p[L.mouth]))
                        shots.Add(($"join{nj++}", L.p[L.mouth], L.p[L.mouth] - L.p[Mathf.Max(0, L.mouth - 3)]));
                    if (L.spring && ns < each && Far(shots, L.p[0]))
                        shots.Add(($"spring{ns++}", L.p[0], L.p[Mathf.Min(n - 1, 3)] - L.p[0]));
                }
                // bumps: where the drawn ground stands above a river's water near its mouth (worst first: those get shots)
                var bumps = new List<(float h, Vector3 p, Vector3 dir)>();
                foreach (var L in lines)
                {
                    if (L.mouth < 0) continue;
                    float worst = -1f; Vector3 at = Vector3.zero, dirAt = Vector3.zero;
                    for (int i = Mathf.Max(1, L.mouth - 14); i < L.p.Length; i++)
                    {
                        float above = d.world.HeightP(L.p[i]) - L.lev[i];
                        if (above > worst) { worst = above; at = L.p[i]; dirAt = L.p[i] - L.p[i - 1]; }
                    }
                    if (worst > 0.05f) bumps.Add((worst, at, dirAt));
                }
                // uphill: a river whose level climbs on its way down (most it rises over the lowest level before)
                int uphill = 0; float worstUp = 0f;
                foreach (var L in lines)
                {
                    float lo = float.MaxValue, up = 0f;
                    foreach (var v in L.lev) { lo = Mathf.Min(lo, v); up = Mathf.Max(up, v - lo); }
                    if (up > 0.1f) uphill++;
                    worstUp = Mathf.Max(worstUp, up);
                }
                Debug.Log($"[RiverShots] {uphill} rivers climb on their way down (> 0.1), worst {worstUp:0.00}");
                bumps.Sort((a, b) => b.h.CompareTo(a.h));
                // mouths into the open sea (deep water a little way on), seen from up the river at a middle height
                int ns2 = 0;
                foreach (var L in order)
                {
                    if (L.mouth < 0 || L.intoRiver || ns2 >= each) continue;
                    var m = L.p[L.mouth]; var dm = (m - L.p[Mathf.Max(0, L.mouth - 3)]).normalized;
                    if (d.world.StillDistance(m + dm * 20f) < 10f) continue;
                    shots.Add(($"sea{ns2++}", m, dm));
                }
                Debug.Log($"[RiverShots] {bumps.Count} mouths with ground above the water near them" + (bumps.Count > 0 ? $", worst {bumps[0].h:0.00}" : ""));
                for (int b = 0; b < Mathf.Min(each, bumps.Count); b++)
                {
                    Debug.Log($"[RiverShots] bump{b}: {bumps[b].h:0.00} above at {bumps[b].p}");
                    shots.Add(($"bump{b}", bumps[b].p, bumps[b].dir));
                }
                Debug.Log($"[RiverShots] merged: {d.world.Merged} rivers cut short to join one they crossed or ran beside, {d.world.MergedAway} dropped");
                int mouths = 0, joins = 0, springs = 0;
                foreach (var L in lines) { if (L.mouth >= 0 && !L.intoRiver) mouths++; if (L.mouth >= 0 && L.intoRiver) joins++; if (L.spring) springs++; }
                Debug.Log($"[RiverShots] {lines.Count} rivers: {mouths} mouths into still water, {joins} join another river, {springs} springs");

                var cam = Camera.main;
                var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.aspect = W / (float)H;
                foreach (var s in shots)
                {
                    if (s.name.StartsWith("join"))
                        foreach (var m in d.world.MergeLog)
                        {
                            int a = m.LastIndexOf("at ("); if (a < 0) continue;
                            var v = m.Substring(a + 4).TrimEnd(')').Split(',');
                            var ci = System.Globalization.CultureInfo.InvariantCulture; var mp = new Vector3(float.Parse(v[0], ci), float.Parse(v[1], ci), float.Parse(v[2], ci));
                            if ((mp - s.p).magnitude < 60f) Debug.Log($"[RiverShots] {s.name} merge: {m}");
                        }
                    if (s.name.StartsWith("join"))
                        for (int li = 0; li < lines.Count; li++)
                        {
                            var L = lines[li]; float best = 1e9f;
                            foreach (var q in L.p) best = Mathf.Min(best, (q - s.p).magnitude);
                            if (best < 40f)
                                Debug.Log($"[RiverShots] {s.name} line {li}: {L.p.Length} pts, lev {L.lev[0]:0.0}->{L.lev[L.p.Length - 1]:0.0}, mouth {L.mouth} intoRiver {L.intoRiver} spring {L.spring}, start {L.p[0]} end {L.p[L.p.Length - 1]}, start dist {(L.p[0] - s.p).magnitude:0} end dist {(L.p[L.p.Length - 1] - s.p).magnitude:0}");
                        }
                    // low: from upstream looking down the river at the meeting; high: from above
                    bool spring = s.name.StartsWith("spring");
                    float lowD = spring ? 12f : 22f, lowP = spring ? 38f : 22f;     // a spring is small, often in a hollow
                    Shoot(d, cam, rt, s.p, s.dir, lowD, lowP, 0f, Path.Combine(outDir, s.name + "_low.png"));
                    Shoot(d, cam, rt, s.p, s.dir, spring ? 25f : 45f, 75f, 0f, Path.Combine(outDir, s.name + "_high.png"));
                    Shoot(d, cam, rt, s.p, s.dir, lowD, lowP, 1f, Path.Combine(outDir, s.name + "_debug.png"));
                    Shoot(d, cam, rt, s.p, s.dir, spring ? 25f : 45f, 75f, 1f, Path.Combine(outDir, s.name + "_highdebug.png"));
                    Shoot(d, cam, rt, s.p, s.dir, spring ? 25f : 45f, 75f, 2f, Path.Combine(outDir, s.name + "_cover.png"));
                    // standing on the bank beside it, looking along it toward the meeting
                    var side = Vector3.Cross(s.p.normalized, s.dir).normalized;
                    var bank = (s.p + side * 9f - s.dir.normalized * 6f).normalized * s.p.magnitude;
                    Shoot(d, cam, rt, bank, s.dir, 8f, 6f, 0f, Path.Combine(outDir, s.name + "_eye.png"));
                }
                Shader.SetGlobalFloat("_EvoRiverDebug", 0f);
            }
            catch (Exception e)
            {
                Debug.LogError($"[RiverShots] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        static bool Far(List<(string name, Vector3 p, Vector3 dir)> shots, Vector3 p)
        {
            if (Mathf.Abs(p.normalized.y) > 0.55f) return false;           // not in the frozen polar caps
            foreach (var s in shots) if ((s.p - p).sqrMagnitude < 40f * 40f) return false;
            return true;
        }

        static void Shoot(EvoReplayDirector d, Camera cam, RenderTexture rt, Vector3 p, Vector3 dir, float dist, float pitch,
                          float debug, string file)
        {
            Shader.SetGlobalFloat("_EvoRiverDebug", debug);
            d.rig.LookAt(p, dist);
            d.rig.pitch = pitch;
            // face down the river: yaw is measured from the rig's forward, carried over the surface
            for (int i = 0; i < 6; i++)
            {
                var up = p.normalized;
                var fwd = Vector3.ProjectOnPlane(dir, up);
                var camF = Vector3.ProjectOnPlane(cam.transform.forward, up);
                if (fwd.sqrMagnitude > 1e-6f && camF.sqrMagnitude > 1e-6f) d.rig.yaw += Vector3.SignedAngle(camF, fwd, up);
                d.Step(1f / 30f, 0f, false, i == 5);
            }
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
            else cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[RiverShots] wrote {file}");
        }
    }
}
