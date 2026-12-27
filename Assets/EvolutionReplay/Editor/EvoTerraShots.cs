// Stills of the world tools (EvoReplayDirector.Terra). Batch, WITH graphics:
// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoTerraShots.Run [-evoSeed 5] [-evoOut dir] [-evoW 1920 -evoH 1080]
// For each tool: the overview with its marks on the globe, their labels and the palette (the GUI drawn into the still),
// then the tool used for real and the result close up.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    public static class EvoTerraShots
    {
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        static EvoReplayDirector d;
        static SimRun run;
        static RenderTexture rt;
        static Camera cam;
        static string outDir;
        static int W, H;
        static readonly Type T = typeof(EvoReplayDirector);

        static void Set(string f, object v) => T.GetField(f, NP).SetValue(d, v);
        static object Get(string f) => T.GetField(f, NP).GetValue(d);
        static object Call(string m, params object[] a) => T.GetMethod(m, NP).Invoke(d, a);
        static void SetTool(string name)
        {
            Set("tool", Enum.Parse(T.GetField("tool", NP).FieldType, name));
            Set("toolsOpen", name != "None"); Set("toolsAnim", name != "None" ? 1f : 0f);   // the menu open for a tool, shut for none
        }

        public static void Run()
        {
            int code = 0;
            try
            {
                if (EvoReplaySetup.Arg("-evoWeather") != null) WeatherShots();
                else if (EvoReplaySetup.Arg("-evoRock") != null) RockShots();
                else if (EvoReplaySetup.Arg("-evoGround") != null) GroundShots(); else Shots();
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EvoReplayDirector.shotScreen = null;
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(code);
        }

        static void Setup()
        {
            int seed = int.Parse(EvoReplaySetup.Arg("-evoSeed") ?? "5");
            W = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1920"); H = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "1080");
            outDir = EvoReplaySetup.Arg("-evoOut") ?? Path.GetFullPath("../_claude_scratch/terrashots");
            Directory.CreateDirectory(outDir);
            d = EvoReplaySetup.BuildScene();
            d.live = true; d.skipHomepage = true; d.liveSeed = seed;
            d.liveRunsFolder = Path.GetFullPath("../_claude_scratch/terrashots_runs");
            d.overlapTicks = false;
            if (!d.Init()) throw new Exception("live start failed");
            run = (SimRun)Get("liveRun");
            while (run.tick < 3000) run.Tick();
            Pull();
            cam = Camera.main;
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = W / (float)H;
            d.showUI = true; d.playing = false;
            d.lighting.fullSun = true;
            d.SetTiltShift(false); d.lighting.depthOfField = false;
            EvoReplayDirector.shotScreen = new Vector2(W, H);
        }

        /// <summary>The mountains' rock close up (-evoRock name: a tag for the files, for before/after): the world's
        /// highest warm land, and a range painted with the Mountains brush.</summary>
        static void RockShots()
        {
            Setup();
            string tag = EvoReplaySetup.Arg("-evoRock");
            // -evoLeafShift h: as if this world's light favoured a leaf hue h away from Earth's green (moss follows it)
            if (EvoReplaySetup.Arg("-evoLeafShift") is string ls) Shader.SetGlobalFloat("_EvoLeafShift", float.Parse(ls, System.Globalization.CultureInfo.InvariantCulture));
            float R = d.data.planet.R;
            var E = run.water.E; var C = run.water.C;
            var temp = (double[])typeof(SimRun).GetField("cellTemp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run);
            int best = -1, low = -1;
            for (int c = 0; c < E.Length; c++)
            {
                if (run.water.ocean[c] || temp[c] < 0.4) continue;
                if (best < 0 || E[c] > E[best]) best = c;
                if (low < 0 && E[c] > 1.5 && E[c] < 4 && run.k.wsd[c] < -25f && c % 7 == 3) low = c;
            }
            Vector3 At(int c) => EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2])).normalized * R;
            var pk = At(best);
            Debug.Log($"[TS] peak {E[best]:F1} m");
            Close($"rock_{tag}_peak_far", pk, 110f, 22f);
            Close($"rock_{tag}_peak_near", pk, 45f, 14f);
            var pm = At(low);
            EvoPlanet.Frame(pm, out var east, out var north, out _);
            for (int i = 0; i <= 60; i++)
            {
                var q = (pm + east * (-60f + 2f * i) + north * (12f * Mathf.Sin(i * 0.12f))).normalized * R;
                var sp = EvoPlanet.ToSim(q);
                for (int k = 0; k < 10; k++) run.Sculpt(sp.x, sp.y, sp.z, 30f, 14.0 * 0.6 / 60.0, SimRun.TerraBrush.Mountain);
            }
            Advance(10);
            Close($"rock_{tag}_painted", pm, 95f, 20f);
            Close($"rock_{tag}_painted_near", pm + east * 15f, 40f, 12f);
            Debug.Log("[TS] DONE");
        }

        /// <summary>The floor, by kind of ground (-evoGround name: a tag for the files, for before/after): meadow, dry
        /// country, beach, riverbank, woods, tundra, rock and a trodden path, each near, mid and far under the same
        /// slanting sun, so a change to the ground shader compares like for like. -evoSpots a,b: only those.</summary>
        static void GroundShots()
        {
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            Setup();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string tag = EvoReplaySetup.Arg("-evoGround"), only = EvoReplaySetup.Arg("-evoSpots");
            float el = float.Parse(EvoReplaySetup.Arg("-evoSunEl") ?? "38", inv);
            float R = d.data.planet.R;
            var E = run.water.E; var C = run.water.C; var wsd = run.k.wsd;
            Vector3 At(int c) => EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2])).normalized * R;
            d.Step(1f / 60f, 0f, true, true);
            var can = Shader.GetGlobalTexture("_EvoCanopy") as Texture2D;
            float Canopy(Vector3 p)
            {
                if (can == null || !can.isReadable) return 0f;
                var u = p.normalized;
                return can.GetPixelBilinear(Mathf.Atan2(u.z, u.x) * 0.15915494f + 0.5f, Mathf.Asin(Mathf.Clamp(u.y, -1f, 1f)) * 0.31830989f + 0.5f).a;
            }
            // the best cell for each: a score, never under 0 to be taken at all
            var names = new[] { "meadow", "dry", "beach", "river", "woods", "tundra", "rock" };
            var best = new int[names.Length]; var top = new float[names.Length];
            for (int i = 0; i < best.Length; i++) best[i] = -1;
            var peaks = new List<Vector3>(); for (int c = 0; c < E.Length; c += 11) if (E[c] > 20) peaks.Add(At(c));      // (volcanoes: not the rock we mean)
            for (int c = 3; c < E.Length; c += 5)
            {
                if (run.water.ocean[c] || E[c] < 0.3) continue;
                var p = At(c);
                float e = (float)E[c], w = (float)wsd[c], T = d.data.planet.Temperature(p, d.tick, e), dry = EvoArid.Dry(p, T), cn = Canopy(p);
                float jit = ((c * 7919) % 1000) / 1000f * 0.05f;
                float low = e > 1.2f && e < 6f ? 1f : 0f, warm = T > 0.45f && T < 0.85f ? 1f : 0f;
                var s = new[]
                {
                    low * warm * (w < -12f && w > -28f ? 1f : 0f) * (1f - dry) * (1f - cn),
                    low * (w < -20f ? 1f : 0f) * dry,
                    warm * (w > -2.6f && w < -1.2f && e < 0.9f ? 1f : 0f) * (1f - cn),
                    warm * (w > -3f && w < -1.5f && e > 2f ? 1f : 0f) * (1f - cn),
                    low * warm * (w < -6f ? 1f : 0f) * cn,
                    low * (w < -8f ? 1f : 0f) * Mathf.Clamp01(1f - Mathf.Abs(T - 0.25f) * 12f),
                    T > 0.4f && e > 6f && !peaks.Exists(q => (q - p).sqrMagnitude < 4900f) ? e / 20f * (1f - 0.7f * cn) : 0f,
                };
                for (int i = 0; i < s.Length; i++) if (s[i] > 0.05f && s[i] + jit > top[i]) { top[i] = s[i] + jit; best[i] = c; }
            }
            void Trio(string name, Vector3 p, Action set)
            {
                if (only != null && Array.IndexOf(only.Split(','), name) < 0) return;
                GroundClose($"g_{tag}_{name}_1near", p, 7f, 38f, el, set);
                GroundClose($"g_{tag}_{name}_2mid", p, name == "woods" ? 11f : 22f, name == "woods" ? 55f : 28f, el, set);
                GroundClose($"g_{tag}_{name}_3far", p, 75f, 30f, el, set);
            }
            void All()
            {
                Shader.SetGlobalFloat("_EvoPathN", 0); Shader.SetGlobalFloat("_EvoPathCN", 0);
                for (int i = 0; i < names.Length; i++)
                {
                    Debug.Log($"[TS] {names[i]} cell {best[i]} score {top[i]:F2}");
                    if (best[i] >= 0) Trio(names[i], At(best[i]), null);
                }
                if (best[0] >= 0)
                {
                    // a trodden path across the meadow, as a village's (the globals the camp uploads)
                    var p = At(best[0]); EvoPlanet.Frame(p, out var east, out var north, out _);
                    Trio("path", p, () =>
                    {
                        var a = new Vector4[96]; var b = new Vector4[96]; var q = new Vector4[24];
                        Vector3 On(float t) => (p + east * t + north * (2.2f * Mathf.Sin(t * 0.22f))).normalized * R;
                        for (int k = 0; k < 14; k++)
                        {
                            a[k] = On(-21f + 3f * k); b[k] = On(-18f + 3f * k); a[k].w = 0.7f;
                        }
                        q[0] = On(6f); q[0].w = 2.6f;
                        Shader.SetGlobalVectorArray("_EvoPathA", a); Shader.SetGlobalVectorArray("_EvoPathB", b); Shader.SetGlobalVectorArray("_EvoPathC", q);
                        Shader.SetGlobalFloat("_EvoPathN", 14); Shader.SetGlobalFloat("_EvoPathCN", 1);
                        Shader.SetGlobalVector("_EvoPathBound", new Vector4(p.x, p.y, p.z, 40f));
                    });
                }
            }
            if (best[0] >= 0) { d.rig.LookAt(At(best[0]), 7f); for (int i = 0; i < 150; i++) d.Step(1f / 60f, 0f, true, true); }   // (the first grass laid out)
            All();
            // -evoServe file: stay up, the world loaded. Each time the file appears (a line: tag [spots]) the ground's shaders
            // and textures are taken in again and the floor shot once more: seconds a round, not a whole start. "quit" ends it
            string serve = EvoReplaySetup.Arg("-evoServe");
            if (serve != null)
            {
                Debug.Log("[TS] SERVING"); File.WriteAllText(serve + ".done", tag);
                var taken = DateTime.UtcNow;
                var idle = System.Diagnostics.Stopwatch.StartNew();
                while (idle.Elapsed.TotalMinutes < 45)
                {
                    System.Threading.Thread.Sleep(250);
                    if (!File.Exists(serve)) continue;
                    var q = File.ReadAllText(serve).Trim().Split(' '); File.Delete(serve);
                    if (q[0] == "quit") break;
                    tag = q[0]; only = q.Length > 1 ? q[1] : null;
                    var opt = UnityEditor.ImportAssetOptions.ForceUpdate | UnityEditor.ImportAssetOptions.ForceSynchronousImport;
                    // (only what changed: each shader import compiles it again)
                    var files = new List<string>(Directory.GetFiles("Assets/EvolutionReplay/Resources/EvoGroundTex", "*.bytes"));
                    foreach (var f in new[] { "EvoGroundMat.hlsl", "EvoGrass.hlsl", "EvoStyle.hlsl", "EvoVertexLit.shader", "EvoGrass.shader" }) files.Add("Assets/EvolutionReplay/Shaders/" + f); files.Add("Assets/EvolutionReplay/Resources/EvoSunRays.shader");
                    foreach (var f in files) if (File.GetLastWriteTimeUtc(f) > taken) UnityEditor.AssetDatabase.ImportAsset(f.Replace('\\', '/'), opt);
                    taken = DateTime.UtcNow;
                    var vl = Shader.Find("Evolution/VertexLit");
                    foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(vl)) if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) Debug.Log($"[TS] Shader error {msg.file}:{msg.line} {msg.message}");
                    EvoGroundTex.Load(true);
                    outDir = Path.Combine(Path.GetDirectoryName(serve), tag); Directory.CreateDirectory(outDir);
                    // "perf": the floor's own cost, old and new turn about on the same view; "old": the ground without its materials
                    if (tag == "perf") { try { GroundPerf(At(best[1]), At(best[4]), At(best[0])); } catch (Exception e) { Debug.LogException(e); } File.WriteAllText(serve + ".done", tag); continue; }
                    if (tag.StartsWith("rays")) { try { RayShots(tag, only, Array.ConvertAll(best, x => x >= 0 ? At(x) : At(best[0])), names); } catch (Exception e) { Debug.LogException(e); } foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(Shader.Find("Hidden/Evolution/SunRays"))) Debug.Log($"[TS] Shader {msg.severity} {msg.file}:{msg.line} {msg.message}"); File.WriteAllText(serve + ".done", tag); idle.Restart(); continue; }
                    if (tag.StartsWith("old")) Shader.SetGlobalFloat("_EvoGroundTexOn", 0f);
                    try { All(); } catch (Exception e) { Debug.LogException(e); }
                    foreach (var msg in UnityEditor.ShaderUtil.GetShaderMessages(vl)) if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) Debug.Log($"[TS] Shader error {msg.file}:{msg.line} {msg.message}");
                    File.WriteAllText(serve + ".done", tag); idle.Restart();
                }
            }
            Debug.Log("[TS] DONE");
        }

        /// <summary>The sun rays (EvoSunRays), looking toward a low sun: each view without and with them, and what they cost.</summary>
        static void RayShots(string tag, string only, Vector3[] at, string[] names)
        {
            var views = new (int spot, float dist, float pitch, float el, float yaw)[] { (4, 10f, 16f, 26f, 110f), (4, 22f, 24f, 32f, 20f), (5, 14f, 12f, 20f, 20f), (4, 14f, 20f, 38f, 250f), (6, 30f, 18f, 28f, 20f), (4, 70f, 32f, 35f, 20f), (0, 16f, 12f, 16f, 20f) };
            for (int k = 0; k < views.Length; k++)
            {
                var q = views[k]; var p = at[q.spot]; if (only != null && !only.Contains(k.ToString())) continue;
                SetTool("None"); ClearMarks(); d.SetCloudFade(0f); d.rig.followId = -1;
                typeof(EvoCameraRig).GetField("refFwd", NP).SetValue(d.rig, Vector3.ProjectOnPlane(Mathf.Abs(p.normalized.y) < 0.95f ? Vector3.up : Vector3.right, p).normalized);
                d.rig.LookAt(p, q.dist); d.rig.pitch = q.pitch; d.rig.yaw = q.yaw;
                for (int i = 0; i < 40; i++) d.Step(1f / 60f, 0f, true, true);
                var up = p.normalized; var fwd = Vector3.ProjectOnPlane(p - cam.transform.position, up).normalized;
                var side = (fwd * 0.85f + Vector3.Cross(up, fwd) * 0.5f).normalized;
                var dir = side * Mathf.Cos(q.el * Mathf.Deg2Rad) + up * Mathf.Sin(q.el * Mathf.Deg2Rad);
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && l.intensity > 1f) l.transform.rotation = Quaternion.LookRotation(-dir);
                d.rays.enabled = false; Render($"{tag}_{k}{names[q.spot]}_0off", false);
                d.rays.enabled = true; Render($"{tag}_{k}{names[q.spot]}_1on", false);
            }
            // the cost: the same view into a 4K target, off and on turn about, waiting for the GPU each time
            var big = new RenderTexture(3840, 2160, 24, RenderTextureFormat.ARGB32); var one = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var was = cam.targetTexture; cam.targetTexture = big;
            var ms = new[] { new List<double>(), new List<double>() }; var req = new RenderPipeline.StandardRequest { destination = big };
            for (int r = 0; r < 44; r++)
            {
                int k = r % 2; d.rays.enabled = k == 1;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                RenderPipeline.SubmitRenderRequest(cam, req);
                var prev = RenderTexture.active; RenderTexture.active = big; one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); RenderTexture.active = prev;
                if (r > 3) ms[k].Add(sw.Elapsed.TotalMilliseconds);
            }
            ms[0].Sort(); ms[1].Sort(); int m = ms[0].Count / 2, u = ms[0].Count / 4;
            Debug.Log($"[TS] RAYCOST whole frame 4K, off {ms[0][m]:F2} ms ({ms[0][u]:F2}-{ms[0][m + u]:F2}), on {ms[1][m]:F2} ms ({ms[1][u]:F2}-{ms[1][m + u]:F2})");
            cam.targetTexture = was; big.Release(); d.rays.enabled = true;
        }

        /// <summary>The ground pass alone at 4K, with and without its materials, turn about on the same view (the whole
        /// frame is mostly the editor's own time: no telling them apart).</summary>
        static void GroundPerf(params Vector3[] at)
        {
            var one = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var big = new RenderTexture(3840, 2160, 32, RenderTextureFormat.ARGBHalf);
            var ground = new List<Renderer>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Evo Ground")) ground.Add(r);
            foreach (var p in at) foreach (float dist in new[] { 7f, 22f, 75f })
            {
                GroundClose("perf", p, dist, 45f, 38f, null);
                var cb = new CommandBuffer();
                cb.SetRenderTarget(big); cb.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
                for (int i = 0; i < 6; i++) { cb.ClearRenderTarget(true, true, Color.black); foreach (var r in ground) cb.DrawRenderer(r, r.sharedMaterial, 0, 0); }
                var ms = new[] { new List<double>(), new List<double>() };
                for (int r = 0; r < 30; r++)
                {
                    int k = r % 2; Shader.SetGlobalFloat("_EvoGroundTexOn", k);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Graphics.ExecuteCommandBuffer(cb);
                    var prev = RenderTexture.active; RenderTexture.active = big; one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); RenderTexture.active = prev;   // (waits for the GPU)
                    if (r > 5) ms[k].Add(sw.Elapsed.TotalMilliseconds / 6);
                }
                ms[0].Sort(); ms[1].Sort();
                Debug.Log($"[TS] PERF {ground.Count} parts, dist {dist}: ground pass at 4K, old {ms[0][6]:F2} ms, new {ms[1][6]:F2} ms (medians of 12; {ms[0][0]:F2}-{ms[0][11]:F2}, {ms[1][0]:F2}-{ms[1][11]:F2})");
                cb.Release();
            }
            Shader.SetGlobalFloat("_EvoGroundTexOn", 1f);
            big.Release();
        }

        static void GroundClose(string name, Vector3 p, float dist, float pitch, float sunEl, Action set)
        {
            SetTool("None");
            ClearMarks();
            d.SetCloudFade(0f);
            d.rig.followId = -1;
            // the same heading every time: the rig's "forward" is carried along from wherever it was
            typeof(EvoCameraRig).GetField("refFwd", NP).SetValue(d.rig, Vector3.ProjectOnPlane(Mathf.Abs(p.normalized.y) < 0.95f ? Vector3.up : Vector3.right, p).normalized);
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = 20f;
            for (int i = 0; i < 40; i++) d.Step(1f / 60f, 0f, true, true);
            set?.Invoke();
            // a slanting morning sun from the side: straight overhead (fullSun) hides every bump
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(p - cam.transform.position, up).normalized;
            var side = (Vector3.Cross(up, fwd) * 0.85f - fwd * 0.3f).normalized;
            var dir = side * Mathf.Cos(sunEl * Mathf.Deg2Rad) + up * Mathf.Sin(sunEl * Mathf.Deg2Rad);
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && l.intensity > 1f) l.transform.rotation = Quaternion.LookRotation(-dir);
            Render(name, false);
        }

        /// <summary>Rain on warm land and snow on cold, forced (EvoWeatherFx.force), from low down and from further off.</summary>
        static void WeatherShots()
        {
            Setup();
            EvoWeatherFx.force = EvoReplaySetup.Arg("-evoWeather") != "off";
            string tag = EvoReplaySetup.Arg("-evoWeather");
            float R = d.data.planet.R;
            var E = run.water.E; var C = run.water.C;
            Vector3 At(int c) => EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2])).normalized * R;
            int warm = -1, cold = -1, shore = -1;
            for (int c = 7; c < E.Length; c += 13)
            {
                if (run.water.ocean[c] || E[c] < 1 || run.k.wsd[c] > -10f) continue;
                float T = d.data.planet.Temperature(At(c), d.tick, (float)E[c]);
                if (warm < 0 && T > 0.55f && T < 0.8f) warm = c;
                if (cold < 0 && T < 0.09f) cold = c;
            }
            for (int c = 7; c < E.Length && shore < 0; c += 13)
            {
                if (run.water.ocean[c] || run.k.wsd[c] < -4f || run.k.wsd[c] > -1f) continue;   // land just by the water
                float T = d.data.planet.Temperature(At(c), d.tick, (float)E[c]);
                if (T > 0.5f && T < 0.8f) shore = c;
            }
            if (shore >= 0) { Close($"weather_{tag}_shore", At(shore), 16f, 24f); Close($"weather_{tag}_shore_near", At(shore), 7f, 30f); }
            Debug.Log($"[TS] warm {warm} cold {cold}");
            if (warm >= 0) { Close($"weather_{tag}_rain_low", At(warm), 22f, 8f); Close($"weather_{tag}_rain_mid", At(warm), 60f, 22f); }
            if (cold >= 0) { Close($"weather_{tag}_snow_low", At(cold), 22f, 8f); Close($"weather_{tag}_snow_mid", At(cold), 60f, 22f); }
            EvoWeatherFx.force = false;
            Debug.Log("[TS] DONE");
        }

        static void Shots()
        {
            Setup();
            float R = d.data.planet.R;

            // spots: land of a given height, apart from each other
            var used = new List<Vector3>();
            Vector3 Spot(double lo, double hi, float apart)
            {
                var E = run.water.E; var C = run.water.C;
                var temp = (double[])typeof(SimRun).GetField("cellTemp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(run);
                for (int c = 5000; c < E.Length; c += 211)
                {
                    if (E[c] < lo || E[c] > hi || run.water.ocean[c] || run.k.wsd[c] > -6f || temp[c] < 0.55) continue;   // (warm country: no snow over the marks)
                    var p = EvoPlanet.ToUnity(new Vector3((float)C[c * 3], (float)C[c * 3 + 1], (float)C[c * 3 + 2]));
                    bool ok = true;
                    foreach (var u in used) if ((u - p).magnitude < apart) ok = false;
                    if (!ok) continue;
                    used.Add(p);
                    return p;
                }
                throw new Exception($"no land between {lo} and {hi}");
            }

            // ---- volcano
            var pv = Spot(2, 10, 300);
            Overview(pv, 330f, 35f);
            SetTool("Volcano");
            Mark("1_volcano_marks", pv);
            Debug.Log("[TS] volcano: " + run.AddVolcano(EvoPlanet.ToSim(pv).x, EvoPlanet.ToSim(pv).y, EvoPlanet.ToSim(pv).z, out string why) + " " + why);
            Advance(60);
            Close("1_volcano_result", pv, 120f, 22f);

            // ---- asteroid
            var pa = Spot(1, 8, 300);
            Overview(pa, 300f, 40f);
            SetTool("Asteroid"); Set("asteroidSize", 2);
            Mark("2_asteroid_marks", pa);
            // in flight: the meteor on its way down
            var st = T.GetNestedType("Strike", BindingFlags.NonPublic);
            var strike = Activator.CreateInstance(st);
            EvoPlanet.Frame(pa, out var east, out _, out _);
            st.GetField("at").SetValue(strike, pa);
            st.GetField("from").SetValue(strike, pa.normalized * (R + 650f) + east * 520f);
            st.GetField("r").SetValue(strike, 32f);
            st.GetField("t").SetValue(strike, 2.15f);
            var strikes = (IList)Get("strikes"); strikes.Add(strike);
            SetTool("None");
            Mark("2_asteroid_incoming", pa);
            strikes.Clear();
            var sa = EvoPlanet.ToSim(pa.normalized * R);
            Debug.Log("[TS] asteroid killed " + run.Asteroid(sa.x, sa.y, sa.z, 32f));
            Advance(40);
            Close("2_asteroid_result", pa, 150f, 30f);

            // ---- fissure
            var pf = Spot(1, 8, 300);
            Overview(pf, 300f, 40f);
            SetTool("Fissure");
            EvoPlanet.Frame(pf, out east, out var north, out _);
            var fa = (pf + (-east * 70f + north * 20f)).normalized * R; var fb = (pf + (east * 80f - north * 25f)).normalized * R;
            Set("fissureA", (Vector3?)fa);
            Mark("3_fissure_marks", fb);
            Set("fissureA", null);
            var sfa = EvoPlanet.ToSim(fa); var sfb = EvoPlanet.ToSim(fb);
            run.Fissure(sfa.x, sfa.y, sfa.z, sfb.x, sfb.y, sfb.z, 2.6);
            Advance(90);
            Close("3_fissure_result", pf, 150f, 28f);

            // ---- river: a spring in the hills, let it run downhill
            var pr = Spot(9, 22, 300);
            Overview(pr, 280f, 45f);
            SetTool("River");
            var pts = (List<Vector3>)Get("riverPts");
            pts.Clear(); pts.Add(pr.normalized * R);
            Call("RiverDownhill");
            Debug.Log($"[TS] river points {pts.Count}");
            var mid = pts[pts.Count / 2];
            Overview(mid, 280f, 45f);
            Mark("4_river_marks", pts[pts.Count - 1] + north * 20f);
            Call("MakeRiver");
            Advance(30);
            Close("4_river_result", mid, 130f, 30f);

            // ---- mountains: a stroke across lowland
            var pm = Spot(1, 6, 300);
            Overview(pm, 280f, 40f);
            SetTool("Mountains"); Set("brushR", 30f);
            Mark("5_mountains_marks", pm);
            EvoPlanet.Frame(pm, out east, out north, out _);
            for (int i = 0; i <= 60; i++)
            {
                var q = (pm + east * (-60f + 2f * i) + north * (12f * Mathf.Sin(i * 0.12f))).normalized * R;
                var s = EvoPlanet.ToSim(q);
                for (int k = 0; k < 10; k++) run.Sculpt(s.x, s.y, s.z, 30f, 14.0 * 0.6 / 60.0, SimRun.TerraBrush.Mountain);   // ~10 frames a step at 60 fps, strength 60%
            }
            Advance(10);
            Close("5_mountains_result", pm, 170f, 25f);

            // ---- terrain brushes (the options card; lower: dig a bay)
            var pt = Spot(0.5, 3, 300);
            Overview(pt, 260f, 40f);
            SetTool("Terrain"); Set("brushR", 40f); Set("terrainBrush", SimRun.TerraBrush.Lower);
            Mark("6_terrain_marks", pt);
            Set("terrainBrush", SimRun.TerraBrush.Flatten);
            Mark("6_terrain_flatten_marks", pt);
            // close to the ground: the tools work at any height now
            Overview(pt, 70f, 30f);
            SetTool("Volcano");
            Mark("7_close_volcano_marks", pt);
            SetTool("None");
            Mark("7_close_closed", pt);
            Debug.Log("[TS] DONE");
        }

        static void Pull()
        {
            d.data.PullLive(run);
            d.tick = Mathf.Max(d.data.FirstTick, d.data.LastTick - d.data.every);
        }

        /// <summary>Let the sim go on (lava flows, fires), the water find its course, the ground rebuild.</summary>
        static void Advance(int ticks)
        {
            for (int i = 0; i < ticks; i++) run.Tick();
            Call("TakeTerraChanges");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (run.TerraWaterBusy && sw.Elapsed.TotalSeconds < 60) { run.TerraFrame(); System.Threading.Thread.Sleep(5); }
            Pull();
            d.world.UpdateWater(d.tick, true);
            Call("TakeTerraChanges");
        }

        static void Overview(Vector3 p, float dist, float pitch)
        {
            d.rig.followId = -1; d.rig.cinematic = false;
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = 20f;
            for (int i = 0; i < 4; i++) d.Step(1f / 60f, 0f, true, true);
        }

        /// <summary>The marks drawn last stay queued in a batch run (no frame ends): empty their mesh.</summary>
        static void ClearMarks()
        {
            if (Get("overlay") is EvoToolOverlay o) { o.Begin(cam); o.Draw(); }
        }

        static void Close(string name, Vector3 p, float dist, float pitch)
        {
            SetTool("None");
            ClearMarks();
            d.SetCloudFade(0.2f);      // as just after using a tool (the deck comes back over a moment)
            d.rig.followId = -1;
            d.rig.LookAt(p, dist); d.rig.pitch = pitch; d.rig.yaw = 20f;
            for (int i = 0; i < 40; i++) d.Step(1f / 60f, 0f, true, true);     // the floor and plants built out
            Render(name, false);
        }

        /// <summary>The tool's marks with the pointer at p, the labels and the palette.</summary>
        static void Mark(string name, Vector3 pointer)
        {
            for (int i = 0; i < 3; i++) d.Step(1f / 60f, 0f, true, true);
            d.SetCloudFade(0.2f);      // (TerraUpdate fades it so while a tool is in hand)
            Set("pointer", pointer.normalized * (d.data.planet.R + d.world.WaterOrGroundP(pointer)));
            Set("pointerOk", true);
            Call("DrawToolMarks");
            Render(name, true);
        }

        static void Render(string name, bool gui)
        {
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            if (gui) DrawGui();
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[TS] shot {name}");
        }

        /// <summary>The tools' GUI (palette, options, labels) drawn into the render texture, as OnGUI would.</summary>
        static void DrawGui()
        {
            var begin = typeof(GUIUtility).GetMethod("BeginGUI", BindingFlags.Static | BindingFlags.NonPublic);
            var end = typeof(GUIUtility).GetMethod("EndGUI", BindingFlags.Static | BindingFlags.NonPublic);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix();
            try
            {
                var ps = begin.GetParameters();
                // IMGUI only runs inside a container (OnGUI, or UI Toolkit's IMGUIContainer): enter one as that does
                var gu = typeof(GUIUtility);
                var stT = gu.Assembly.GetType("UnityEngine.ObjectGUIState");
                var bc = gu.GetMethod("BeginContainer", BindingFlags.Static | BindingFlags.NonPublic);
                if (bc != null && stT != null) bc.Invoke(null, new[] { Activator.CreateInstance(stT, true) });
                begin.Invoke(null, new object[] { 0, Activator.CreateInstance(ps[1].ParameterType), 0 });
                Event.current = new Event { type = EventType.Repaint, mousePosition = new Vector2(-100, -100) };
                GL.LoadPixelMatrix(0, W, H, 0);
                GUI.matrix = Matrix4x4.identity;
                EvoUI.Init();
                Call("TerraGUI");
            }
            catch (Exception e) { Debug.LogWarning("[TS] GUI: " + (e.InnerException ?? e)); }
            finally
            {
                try { end.Invoke(null, new object[] { 0 }); } catch (Exception e) { Debug.LogWarning("[TS] EndGUI: " + (e.InnerException ?? e).Message); }
                GL.PopMatrix();
                RenderTexture.active = prev;
            }
        }
    }
}
