using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: stills of a run's story moments (story.bin): pack hunts, alarm calls, attacks foiled by a crowd,
    /// ambushes, kills, hatchings, nest raids. Each is framed where and just before it happened, so the behaviour is on screen.
    /// Needs a run recorded with replay (-simReplay > 0) and graphics (no -nographics).
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoStoryShots.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoPer 2] [-evoW 1600] [-evoH 900] [-evoAfter 5000] [-evoDist 16] [-evoKinds wildfire,eruption]</summary>
    public static class EvoStoryShots
    {
        static readonly Dictionary<int, string> Kinds = new Dictionary<int, string>
        { { 8, "pack_hunt" }, { 6, "alarm_call" }, { 7, "crowd_foils_attack" }, { 9, "ambush" }, { 4, "kill" }, { 15, "hatching" }, { 16, "nest_raid" }, { 10, "litter" },
          { 17, "wildfire" }, { 18, "eruption" } };
        /// <summary>Camera distance for kinds that need more of the land in view (fire fronts, a volcano and its flows).</summary>
        static float DistFor(int kind, float dist) => kind == 18 ? 70f : kind == 17 ? 30f : dist;

        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                int per = int.Parse(EvoReplaySetup.Arg("-evoPer") ?? "2");
                int w = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1600"), h = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "900");
                int after = int.Parse(EvoReplaySetup.Arg("-evoAfter") ?? "5000");
                float dist = float.Parse(EvoReplaySetup.Arg("-evoDist") ?? "16", System.Globalization.CultureInfo.InvariantCulture);   // camera distance
                var kindsArg = EvoReplaySetup.Arg("-evoKinds");                                  // e.g. wildfire,eruption (default: all)
                var only = kindsArg != null ? new HashSet<string>(kindsArg.Split(',')) : null;
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);

                // story moments, by kind, after the founding crash; spread out in time (take evenly from each kind's list)
                var raw = File.ReadAllBytes(Path.Combine(run, "story.bin"));
                var byKind = new Dictionary<int, List<(int t, Vector3 p)>>();
                for (int o = 0; o + 32 <= raw.Length; o += 32)
                {
                    int t = BitConverter.ToInt32(raw, o), ty = BitConverter.ToInt32(raw, o + 4);
                    if (t < after || !Kinds.ContainsKey(ty) || (only != null && !only.Contains(Kinds[ty]))) continue;
                    if (ty == 18) t += 150;                 // an eruption's moment is its start: let the lava run a while
                    var p = new Vector3(BitConverter.ToSingle(raw, o + 16), BitConverter.ToSingle(raw, o + 20), BitConverter.ToSingle(raw, o + 24));
                    if (!byKind.TryGetValue(ty, out var l)) byKind[ty] = l = new List<(int, Vector3)>();
                    l.Add((t, p));
                }
                var shots = new List<(string name, int t, Vector3 p, float dist)>();
                foreach (var kv in byKind)
                {
                    var l = kv.Value;
                    for (int k = 0; k < per && k < l.Count; k++)
                    {
                        var e = l[(int)((k + 0.5) / per * l.Count)];
                        shots.Add(($"{Kinds[kv.Key]}_{k}", e.t, e.p, DistFor(kv.Key, dist)));
                    }
                    Debug.Log($"[StoryShots] {Kinds[kv.Key]}: {l.Count} moments");
                }
                shots.Sort((a, b) => a.t.CompareTo(b.t));

                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run;
                d.showUI = false;
                d.syncWorld = true;
                d.tiltShift = true;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.creatures.synchronous = true;          // stills: wait for bodies to be built from genes
                d.lighting.fullSun = true;               // daylight wherever the moment was
                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.aspect = w / (float)h;
                int n = 0;
                foreach (var s in shots)
                {
                    var target = EvoPlanet.ToUnity(s.p);
                    d.tick = Mathf.Max(0, s.t - 14);
                    d.rig.LookAt(target, s.dist);
                    d.rig.pitch = 32f; d.rig.yaw = 35f + 50f * (n % 4);
                    for (int i = 0; i < 12; i++) { d.tick += 1; d.rig.LookAt(target, s.dist); d.Step(1f / 30f, 1f, false, i == 11); }
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(outDir, $"{n++:D2}_{s.name}_t{s.t}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[StoryShots] wrote {file}");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[StoryShots] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
