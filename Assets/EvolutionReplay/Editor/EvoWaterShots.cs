using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: stills of the waters' life (EvoFlocks fish and jellies, the underwater ground cover) in each
    /// habitat: open ocean, warm sea shallows and lakes (lagoons), rivers; a night shot of the glowing kinds; and the
    /// point-and-click marker on the ground. Needs a run recorded with replay and graphics (no -nographics).
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoWaterShots.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoTick 1000] [-evoEach 2]</summary>
    public static class EvoWaterShots
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                float tick0 = float.Parse(EvoReplaySetup.Arg("-evoTick") ?? "1000");
                int each = int.Parse(EvoReplaySetup.Arg("-evoEach") ?? "2");
                const int W = 1600, H = 900;
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);
                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run; d.showUI = false; d.syncWorld = true; d.tiltShift = false; d.startTick = tick0;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.lighting.depthOfField = false;
                d.creatures.synchronous = true;
                EvoFlocks.Stills = true;
                var w = d.world; float R = w.BaseR;

                // spots: deep enough water of one kind all round (so the school has room), away from the poles
                var found = new Dictionary<string, List<Vector3>>();
                void Keep(string k, Vector3 p)
                {
                    if (!found.TryGetValue(k, out var l)) found[k] = l = new List<Vector3>();
                    if (l.Count >= each * 6) return;
                    foreach (var q in l) if ((q - p).sqrMagnitude < 80f * 80f) return;
                    l.Add(p);
                }
                bool Around(Vector3 p, EvoWorld.WaterKind kind, float rad)
                {
                    var fr = EvoPlanet.FrameRotation(p);
                    for (int a = 0; a < 8; a++)
                    {
                        var q = p + fr * new Vector3(Mathf.Cos(a * 0.785f) * rad, 0, Mathf.Sin(a * 0.785f) * rad);
                        if (w.WaterAt(q, out _, out _) != kind) return false;
                    }
                    return true;
                }
                var rng = new System.Random(5);
                var land = new List<Vector3>();
                for (int s = 0; s < 60000; s++)
                {
                    var dir = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
                    if (dir.sqrMagnitude > 1f || dir.sqrMagnitude < 0.01f) continue;
                    dir.Normalize();
                    if (Mathf.Abs(dir.y) > 0.6f) continue;
                    var p = dir * R;
                    var kind = w.WaterAt(p, out float surf, out float bed);
                    float depth = surf - bed;
                    float day = d.data.planet.Daylight(p, tick0);
                    switch (kind)
                    {
                        case EvoWorld.WaterKind.Ocean:
                            if (depth > 1.2f && depth < 4f && Around(p, kind, 6f)) Keep(day < 0.02f ? "night_ocean" : "ocean", p);
                            break;
                        case EvoWorld.WaterKind.Lagoon:
                            if (depth > 0.5f && Around(p, kind, 5f)) Keep((day < 0.02f ? "night_" : "") + (surf > 0.15f ? "lake" : "reef"), p);
                            break;
                        case EvoWorld.WaterKind.River:
                            if (depth > 0.25f && Around(p, kind, 0.8f)) Keep("river", p);
                            break;
                        default:
                            if (land.Count < 200 && day > 0.3f && w.HeightP(p) > 0.5f) land.Add(p);
                            break;
                    }
                }
                foreach (var kv in found) Debug.Log($"[WaterShots] {kv.Key}: {kv.Value.Count} spots");

                var cam = Camera.main;
                var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.aspect = W / (float)H;
                int n = 0;
                void Shoot(string name, Vector3 p, float dist, float pitch, float yaw, bool sun)
                {
                    d.lighting.fullSun = sun;
                    d.rig.followId = -1;
                    for (int i = 0; i < 8; i++) { d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = yaw; d.Step(1f / 30f, 0f, false, i == 7); }
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(outDir, $"{n++:D2}_{name}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[WaterShots] wrote {file}");
                }
                foreach (var key in new[] { "ocean", "reef", "lake", "river", "night_ocean", "night_reef", "night_lake" })
                {
                    if (!found.TryGetValue(key, out var l)) { Debug.Log($"[WaterShots] no {key} spot"); continue; }
                    bool night = key.StartsWith("night");
                    for (int k = 0; k < Mathf.Min(each, l.Count); k++)
                    {
                        Shoot($"{key}{k}_close", l[k], key == "river" ? 3.5f : 4.5f, 38f, 20f + 70f * k, !night);
                        Shoot($"{key}{k}_wide", l[k], 9f, 58f, 120f + 70f * k, !night);
                    }
                }
                // the click marker on open ground
                for (int k = 0; k < Mathf.Min(2, land.Count); k++)
                {
                    var p = land[k * 7 % land.Count]; p = p.normalized * (R + w.WaterOrGroundP(p));
                    d.Possession.PreviewMarker(p, 1.2f);
                    Shoot($"marker{k}", p, 5f, 35f, 30f, true);
                }
                d.Possession.PreviewMarker(Vector3.zero, -1f);
            }
            catch (Exception e)
            {
                Debug.LogError($"[WaterShots] failed: {e}");
                code = 1;
            }
            EvoFlocks.Stills = false;
            EditorApplication.Exit(code);
        }
    }
}
