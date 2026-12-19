using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using EvolutionReplay.Sim;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: key art. A staged "growing" lineup (a hatchling by its nest .. a big evolved descendant) walking
    /// through a real run's world at golden hour, shot with a long lens, low and shallow. Settings come from a text file
    /// (key=value lines; "shot:" lines with key=value tokens), so framing can change without a recompile.
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoCoverShots.Run -evoCfg "D:\...\cover.cfg"
    /// mode=scout renders candidate spots (herds near water) from four sides at golden hour, to pick a place.</summary>
    public static class EvoCoverShots
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        static Dictionary<string, string> cfg;
        static string S(string k, string def) => cfg.TryGetValue(k, out var v) ? v : def;
        static float Fl(Dictionary<string, string> d, string k, float def) => d.TryGetValue(k, out var v) ? float.Parse(v, Inv) : def;
        static float Fl(string k, float def) => Fl(cfg, k, def);
        static Vector3 V3(string s) { var p = s.Split(','); return new Vector3(float.Parse(p[0], Inv), float.Parse(p[1], Inv), float.Parse(p[2], Inv)); }

        public static void Run()
        {
            int code = 0;
            try
            {
                cfg = new Dictionary<string, string>();
                var shots = new List<Dictionary<string, string>>();
                foreach (var raw in File.ReadAllLines(EvoReplaySetup.Arg("-evoCfg")))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("shot:"))
                    {
                        var d = new Dictionary<string, string>(cfg);         // a shot inherits the globals
                        foreach (var tok in line.Substring(5).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                        { int e = tok.IndexOf('='); d[tok.Substring(0, e)] = tok.Substring(e + 1); }
                        shots.Add(d);
                    }
                    else { int e = line.IndexOf('='); cfg[line.Substring(0, e).Trim()] = line.Substring(e + 1).Trim(); }
                }
                string outDir = S("out", null);
                Directory.CreateDirectory(outDir);

                var dir = EvoReplaySetup.BuildScene();
                dir.runFolder = S("run", null); dir.showUI = false; dir.syncWorld = true; dir.tiltShift = false;
                if (!dir.Init()) throw new Exception("could not load run " + dir.runFolder);
                dir.creatures.synchronous = true;
                // cover: daytime sky, then a low sun of our own (Relight); night=1: the real night sky (stars, aurora) instead
                dir.lighting.fullSun = S("mode", "cover") != "scout" && S("night", "0") != "1";
                EvoCull.enabled = false;                    // the camera is placed after the rig: draw everything near
                if (cfg.ContainsKey("fullSun")) dir.lighting.fullSun = S("fullSun", "1") == "1";
                if (S("mode", "") == "candid") dir.tiltShift = S("tilt", "1") == "1";
                var it = S("mode", "cover") == "scout" ? Scout(dir) : S("mode", "") == "candid" ? Candid(dir) : S("mode", "") == "grass" ? Grass(dir) : S("mode", "") == "items" ? Items(dir) : S("mode", "") == "trees" ? Trees(dir) : Cover(dir, shots);
                void Tick()
                {
                    try { if (it.MoveNext()) return; Debug.Log("[Cover] done"); }
                    catch (Exception e) { Debug.LogError($"[Cover] failed: {e}"); code = 1; }
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(code);
                }
                EditorApplication.update += Tick;          // one engine frame per still (no ghosts of instanced draws)
                return;
            }
            catch (Exception e) { Debug.LogError($"[Cover] failed: {e}"); code = 1; }
            EditorApplication.Exit(code);
        }

        // ------------------------------------------------------------------ shared
        static void Render(Camera cam, int w, int h, string file)
        {
            // msaa=1: as the live view draws (the pipeline's MSAA setting), to judge aliasing; default 8 for finals
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = cfg != null ? (int)Fl("msaa", 8) : 8 };
            cam.targetTexture = rt; cam.aspect = w / (float)h;
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
            else cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            cam.targetTexture = null; rt.Release(); UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log("[Cover] wrote " + file);
        }

        /// <summary>The first tick at or after t0 when the sun stands `elev` (sine) over the spot, going down (or up).</summary>
        static float GoldenTick(EvoPlanet pl, Vector3 p, float t0, float elev, bool setting)
        {
            var up = p.normalized;
            float prev = Vector3.Dot(up, pl.SunDir(t0));
            for (float t = t0 + 0.5f; t < t0 + pl.day * 2f; t += 0.5f)
            {
                float e = Vector3.Dot(up, pl.SunDir(t));
                if (setting ? (prev >= elev && e < elev) : (prev <= elev && e > elev)) return t;
                prev = e;
            }
            return t0;
        }

        /// <summary>The sun's direction along the ground at p (unit, in the tangent plane).</summary>
        static Vector3 SunFlat(EvoPlanet pl, Vector3 p, float t)
        {
            var up = p.normalized;
            var s = Vector3.ProjectOnPlane(pl.SunDir(t), up);
            return s.sqrMagnitude > 1e-8f ? s.normalized : Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
        }

        static Vector3 Ground(EvoReplayDirector d, Vector3 p, float h = 0f)
        {
            var sp = d.world.SpotAt(p.normalized * d.data.planet.R);
            return p.normalized * (sp.baseR + Mathf.Max(sp.terrain, sp.surf) + h);
        }

        // ------------------------------------------------------------------ scout: where to shoot
        static System.Collections.IEnumerator Scout(EvoReplayDirector d)
        {
            var pl = d.data.planet;
            float t = Fl("tick", 13000f);
            int want = (int)Fl("candidates", 8);
            d.tick = t; d.rig.LookAt(Vector3.forward * pl.R, 20f); d.Step(1f / 30f, 0f, false, false);
            // candidates: dry-land animals with water 4..18 m away (shore) and few other candidates near (spread out)
            var cands = new List<(Vector3 p, float score)>();
            foreach (var a in d.animals)
            {
                if (a.flying) continue;
                var sp = d.world.SpotAt(a.p);
                if (sp.wet) continue;
                var up = a.p.normalized; EvoPlanet.Frame(a.p, out var east, out var north, out _);
                int wet = 0, n = 0;
                for (int k = 0; k < 16; k++)
                    foreach (float r in new[] { 5f, 10f, 16f })
                    {
                        float ang = k * Mathf.PI / 8f;
                        var q = (a.p + (east * Mathf.Cos(ang) + north * Mathf.Sin(ang)) * r).normalized * pl.R;
                        n++; if (d.world.SpotAt(q).wet) wet++;
                    }
                float wf = wet / (float)n;
                int herd = 0;
                foreach (var b in d.animals) if ((b.p - a.p).sqrMagnitude < 64f) herd++;
                float score = (1f - Mathf.Abs(wf - 0.3f) * 2.5f) + Mathf.Min(herd, 12) * 0.03f;
                cands.Add((a.p, score));
            }
            cands.Sort((x, y) => y.score.CompareTo(x.score));
            var picked = new List<Vector3>();
            foreach (var c in cands)
            {
                if (picked.Count >= want) break;
                bool near = false;
                foreach (var p in picked) if ((p - c.p).magnitude < 30f) near = true;
                if (!near) { picked.Add(c.p); Debug.Log($"[Cover] spot {picked.Count - 1}: {c.p.x.ToString(Inv)},{c.p.y.ToString(Inv)},{c.p.z.ToString(Inv)} score {c.score:0.00}"); }
            }
            var cam = Camera.main;
            bool setting = S("setting", "1") == "1";
            if (cfg.ContainsKey("spot"))
            {   // one place over several days and sun heights: the weather and light differ
                var P = V3(S("spot", "")).normalized * pl.R;
                foreach (var dayS in S("days", "0").Split(','))
                    foreach (var elS in S("elevs", "0.2").Split(','))
                        foreach (var azS in S("azs", "60").Split(','))
                        {
                            float t0 = float.Parse(dayS, Inv), el = float.Parse(elS, Inv), az = float.Parse(azS, Inv);
                            float gt = GoldenTick(pl, P, t0, el, setting);
                            d.tick = gt;
                            var up = P.normalized; var sun = SunFlat(pl, P, gt);
                            var look = Quaternion.AngleAxis(az, up) * sun;
                            var F0 = Ground(d, P);
                            var pos = Ground(d, F0 - look * 14f, 1.2f);
                            d.rig.LookAt(F0, 14f);
                            d.Step(1f / 30f, 0f, false, true);
                            cam.fieldOfView = 40f;
                            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(F0 + up * 1.5f - pos, up));
                            d.lighting.dof.active = false;
                            var wx = pl.Weather(P, gt);
                            Render(cam, 640, 360, Path.Combine(S("out", ""), $"d{t0:00000}_e{el:0.00}_az{az:000}_w{wx.x:0.00}_{wx.y:0.00}.png"));
                            yield return null;
                        }
                yield break;
            }
            for (int i = 0; i < picked.Count; i++)
            {
                var P = picked[i];
                float gt = GoldenTick(pl, P, t - pl.day, Fl("elev", 0.2f), setting);
                foreach (float az in new[] { 0f, 70f, 140f, 220f, 290f })
                {
                    d.tick = gt;
                    var up = P.normalized; var sun = SunFlat(pl, P, gt);
                    var look = Quaternion.AngleAxis(az, up) * sun;
                    var F0 = Ground(d, P);
                    var pos = Ground(d, F0 - look * 14f, 1.2f);
                    d.rig.LookAt(F0, 14f);
                    d.Step(1f / 30f, 0f, false, true);
                    cam.fieldOfView = 40f;
                    cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(F0 + up * 1.5f - pos, up));
                    d.lighting.dof.active = false;
                    Render(cam, 640, 360, Path.Combine(S("out", ""), $"spot{i}_az{az:000}.png"));
                    yield return null;
                }
            }
        }

        // ------------------------------------------------------------------ grass: the same ground, before and after a look change
        /// <summary>mode=grass: four kinds of ground picked from the run (lush by water, open meadow, the dry belt, a wood's
        /// edge; the same each time for the same run and tick) or given as spots=name@x,y,z;..., each shot from a few views
        /// (views=label:sunYaw:sunEl:dist:camH:lookH:fov;...) under a set sun, so look changes compare like for like.</summary>
        static System.Collections.IEnumerator Grass(EvoReplayDirector d)
        {
            var pl = d.data.planet; var cam = Camera.main;
            float t = Fl("tick", 13500f);
            d.tick = t; d.rig.LookAt(Vector3.forward * pl.R, 20f); d.Step(1f / 30f, 0f, false, false);
            var spots = new List<(string name, Vector3 p, Vector3 look)>();
            if (cfg.ContainsKey("spots"))
                foreach (var sp in S("spots", "").Split(';'))
                {
                    var q = sp.Split('@'); var p = V3(q[1]).normalized * pl.R;
                    EvoPlanet.Frame(p, out var east, out _, out _);
                    spots.Add((q[0], p, east));
                }
            else spots = PickGrassSpots(d, t);
            foreach (var s in spots) Debug.Log($"[Cover] grass spot {s.name}: {s.p.x.ToString(Inv)},{s.p.y.ToString(Inv)},{s.p.z.ToString(Inv)}");
            string views = S("views", "eye_back:30:16:9:0.7:0.35:55;eye_side:115:34:9:0.7:0.35:55;play:140:42:16:7:0:50");
            int w = (int)Fl("w", 1280), h = (int)Fl("h", 720);
            string tag = S("tag", "");
            Shader.SetGlobalFloat("_EvoGrassDebug", S("dbgWood", "0") == "1" ? 1f : 0f);
            var plantClear = new List<(Vector3 p, float r2)>();
            d.afterSample = animals => d.world.plants.clearings.AddRange(plantClear);
            foreach (var s in spots)
            {
                // daytime there (the sky and its fill; the sun itself is set per view): the highest sun over the next day
                float st = t, bestE = -2f;
                for (float tt = t; tt < t + pl.day; tt += 1f) { float e = Vector3.Dot(s.p.normalized, pl.SunDir(tt)); if (e > bestE) { bestE = e; st = tt; } }
                Debug.Log($"[Cover] grass spot {s.name}: noon tick {st:0} sun elev {bestE:0.00}");
                foreach (var v in views.Split(';'))
                {
                    var q = v.Split(':');
                    string label = q[0];
                    float sunYaw = float.Parse(q[1], Inv), sunEl = float.Parse(q[2], Inv), dist = float.Parse(q[3], Inv);
                    float camH = float.Parse(q[4], Inv), lookH = float.Parse(q[5], Inv), fov = float.Parse(q[6], Inv);
                    var up = s.p.normalized;
                    var look = Vector3.ProjectOnPlane(s.look, up).normalized;
                    var F0 = Ground(d, s.p);
                    var camPos = Ground(d, F0 - look * dist, camH);
                    var lookAt = Ground(d, F0, lookH);
                    var cover = d.world.cover;
                    if (cover != null) { cover.sites.Clear(); cover.sites.Add((camPos, Fl("camClear", 0.5f))); cover.Invalidate(); }
                    plantClear.Clear(); plantClear.Add((camPos, 2.5f * 2.5f));
                    if (cover != null)
                    {   // push=1: a path pressed through the grass in front of the camera (a curve of pushers, as something passing)
                        cover.extraPushers.Clear();
                        if (S("push", "0") == "1")
                        {
                            var right = Vector3.Cross(up, look).normalized;
                            for (int k = 0; k < 7; k++)
                            {
                                float u = k / 6f;
                                var pp = Ground(d, F0 - look * (dist * 0.55f) + look * (u * dist * 0.9f) + right * Mathf.Sin(u * 3f) * 1.6f);
                                var travel = look * (dist * 0.9f) + right * Mathf.Cos(u * 3f) * 3f * 1.6f;   // the curve's tangent
                                cover.extraPushers.Add((new Vector4(pp.x, pp.y, pp.z, k == 6 ? 1.1f : 0.8f), travel.normalized));
                            }
                        }
                    }
                    var sh = new Dictionary<string, string>(cfg) { ["sunYaw"] = q[1], ["sunEl"] = q[2] };
                    for (int f = 0; f < 3; f++)
                    {
                        bool last = f == 2;
                        d.tick = st + f * 0.1f;
                        d.rig.LookAt(lookAt, dist); d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(1f / 30f, 0.1f, false, last);
                        Relight(d, look, up, sh);
                        cam.fieldOfView = fov;
                        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(lookAt - camPos, up));
                        d.lighting.dof.active = false;
                        if (last)
                        {
                            Render(cam, w, h, Path.Combine(S("out", ""), $"{s.name}_{label}{tag}.png"));
                            if (cover != null) Debug.Log($"[Cover] {s.name}_{label}: cover instances {cover.drawnInstances}, grass clumps near {cover.drawnGrassNear}, far {cover.drawnGrassFar}");
                        }
                        yield return null;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ trees: a few of the tall plants near a spot, each framed
        /// <summary>mode=trees: from above a spot (spot=x,y,z, default the lush test spot), the tall plants drawn round it;
        /// up to n of them (spread over their heights, at least minH tall) are each shot whole from views
        /// (label:sunYaw:sunEl:distK:camHk, the distance and camera height as shares of the plant's height; sunYaw is
        /// measured from the view direction: 0 puts the sun behind the tree, 180 behind the camera). Logs "[Cover] tree file h r".</summary>
        static System.Collections.IEnumerator Trees(EvoReplayDirector d)
        {
            var pl = d.data.planet; var cam = Camera.main; var plants = d.world.plants;
            float t = Fl("tick", 13500f);
            var P0 = Ground(d, V3(S("spot", "-118.4097,207.497,206.7514")).normalized * pl.R);
            var up0 = P0.normalized;
            float st = t, bestE = -2f;
            for (float tt = t; tt < t + pl.day; tt += 1f) { float e = Vector3.Dot(up0, pl.SunDir(tt)); if (e > bestE) { bestE = e; st = tt; } }
            d.tick = st; d.rig.LookAt(P0, 30f); d.rig.followId = -1;
            for (int f = 0; f < 4; f++) { d.Step(1f / 30f, 0.1f, false, false); cam.transform.SetPositionAndRotation(P0 + up0 * 25f, Quaternion.LookRotation(-up0, Vector3.Cross(up0, Vector3.right))); yield return null; }
            var all = new List<EvoPlants.FruitSpot>(plants.crowns);
            all.RemoveAll(c => c.h < Fl("minH", 1.5f));
            all.Sort((a, b) => a.h.CompareTo(b.h));
            int n = Mathf.Min((int)Fl("n", 4), all.Count);
            Debug.Log($"[Cover] trees: {all.Count} tall plants near the spot");
            var pick = new List<EvoPlants.FruitSpot>();
            for (int i = 0; i < n; i++) pick.Add(all[n <= 1 ? all.Count - 1 : Mathf.RoundToInt(i * (all.Count - 1f) / (n - 1f))]);
            string views = S("views", "lit:200:35:2.2:0.35;backlit:15:16:2.2:0.3");
            int w = (int)Fl("w", 1280), h = (int)Fl("h", 720);
            var plantClear = new List<(Vector3 p, float r2)>();
            d.afterSample = animals => d.world.plants.clearings.AddRange(plantClear);
            for (int i = 0; i < pick.Count; i++)
            {
                var tr = pick[i]; var up = tr.up.normalized;
                EvoPlanet.Frame(tr.p, out var east, out _, out _);
                var look = Vector3.ProjectOnPlane(Quaternion.AngleAxis(i * 70f, up) * east, up).normalized;
                foreach (var v in views.Split(';'))
                {
                    var q = v.Split(':');
                    float dk = float.Parse(q[3], Inv), hk = float.Parse(q[4], Inv);
                    float dist = Mathf.Max(4f, tr.h * dk);
                    var camPos = Ground(d, tr.p - look * dist, tr.h * hk);
                    var lookAt = tr.p + up * tr.h * 0.55f;
                    var cover = d.world.cover;
                    if (cover != null) { cover.sites.Clear(); cover.sites.Add((camPos, 0.6f)); cover.Invalidate(); }
                    plantClear.Clear(); plantClear.Add((camPos, 2f * 2f));
                    var sh = new Dictionary<string, string>(cfg) { ["sunYaw"] = q[1], ["sunEl"] = q[2] };
                    for (int f = 0; f < 4; f++)
                    {
                        bool last = f == 3;
                        d.tick = st + f * 0.1f;
                        d.rig.LookAt(lookAt, dist); d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(1f / 30f, 0.1f, false, last);
                        Relight(d, look, up, sh);
                        cam.fieldOfView = Fl("fov", 50f);
                        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(lookAt - camPos, up));
                        d.lighting.dof.active = false;
                        if (last)
                        {
                            string file = $"tree_{i:00}_{q[0]}{S("tag", "")}.png";
                            Render(cam, w, h, Path.Combine(S("out", ""), file));
                            Debug.Log($"[Cover] tree {file} h {tr.h:0.0} r {tr.r:0.0}");
                        }
                        yield return null;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ items: every ground cover kind, in a row, in context
        /// <summary>mode=items: every kind of ground cover (both variants where there are two) laid out in rows of `per` on
        /// the ground at a spot (spot=x,y,z, default the lush test spot), each row shot from eye height in the lawn.
        /// Logs each item's name and screen x ("[Cover] item ...") for labelling.</summary>
        static System.Collections.IEnumerator Items(EvoReplayDirector d)
        {
            var pl = d.data.planet; var cam = Camera.main; var cover = d.world.cover;
            float t = Fl("tick", 13500f);
            d.tick = t; d.rig.LookAt(Vector3.forward * pl.R, 20f); d.Step(1f / 30f, 0f, false, false);
            var P0 = V3(S("spot", "-118.4097,207.497,206.7514")).normalized * pl.R;
            float st = t, bestE = -2f;
            for (float tt = t; tt < t + pl.day; tt += 1f) { float e = Vector3.Dot(P0.normalized, pl.SunDir(tt)); if (e > bestE) { bestE = e; st = tt; } }
            var items = new List<(int k, string name)>();
            for (int k = 0; k < EvoGroundCover.KindNames.Length - 1; k++)
            {
                if (!cover.Showable(k)) continue;
                if (cfg.ContainsKey("kinds") && System.Array.IndexOf(S("kinds", "").Split(','), EvoGroundCover.KindNames[k]) < 0) continue;
                items.Add((k * 2, EvoGroundCover.KindNames[k]));
                if (cover.HasVariant(k)) items.Add((k * 2 + 1, EvoGroundCover.KindNames[k] + " B"));
            }
            int per = (int)Fl("per", 6), w = (int)Fl("w", 1280), h = (int)Fl("h", 720);
            float spacing = Fl("spacing", 0.9f), dist = Fl("dist", 2.6f), camH = Fl("camH", 0.75f);
            EvoPlanet.Frame(P0, out var east, out _, out _);
            var up = P0.normalized; var look = Vector3.ProjectOnPlane(east, up).normalized; var right = Vector3.Cross(up, look).normalized;
            var sh = new Dictionary<string, string>(cfg) { ["sunYaw"] = S("sunYaw", "40"), ["sunEl"] = S("sunEl", "35") };
            for (int r = 0; r * per < items.Count; r++)
            {
                var F0 = Ground(d, P0 + look * (r * 6f));
                var camPos = Ground(d, F0 - look * dist, camH);
                var lookAt = Ground(d, F0, 0.15f);
                cover.sites.Clear(); cover.sites.Add((camPos, 0.4f));
                if (Fl("stage", 0f) > 0f) cover.sites.Add((F0, Fl("stage", 0f)));   // stage=r: a bare patch round the row (nothing grows on it)
                cover.Invalidate();
                cover.showcase.Clear();
                var row = new List<(Vector3 at, string name)>();
                for (int i = 0; i < per && r * per + i < items.Count; i++)
                {
                    var it = items[r * per + i];
                    var at = Ground(d, F0 + right * ((i - (per - 1) * 0.5f) * spacing), -0.02f);
                    var q = EvoPlanet.FrameRotation(at) * Quaternion.Euler(0, 30f + 50f * i, 0);
                    cover.showcase.Add((it.k, Matrix4x4.TRS(at, q, Vector3.one * Fl("size", 1f))));
                    row.Add((at, it.name));
                }
                int nf = (int)Fl("frames", 3);                                  // more frames: let the cover rebuild round a stage
                for (int f = 0; f < nf; f++)
                {
                    bool last = f == nf - 1;
                    d.tick = st + f * 0.1f;
                    d.rig.LookAt(lookAt, dist); d.rig.followId = -1; d.rig.cinematic = false;
                    d.Step(1f / 30f, 0.1f, false, last);
                    Relight(d, look, up, sh);
                    cam.fieldOfView = Fl("fov", 50f);
                    cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(lookAt - camPos, up));
                    d.lighting.dof.active = false;
                    if (last)
                    {
                        string file = Path.Combine(S("out", ""), $"items_{r:00}.png");
                        Render(cam, w, h, file);
                        foreach (var (at, name) in row)
                        {
                            var sp = cam.WorldToViewportPoint(at);
                            Debug.Log($"[Cover] item items_{r:00}.png {(sp.x * w).ToString("0", Inv)} {name}");
                        }
                    }
                    yield return null;
                }
            }
            cover.showcase.Clear();
        }

        /// <summary>One spot of each kind of grassy ground, searched over the planet from a fixed seed (the same spots for
        /// the same run and tick): lush (by water), meadow (open, far from water), dry (the hot belt), forest (a wood's
        /// edge, looking in at the trees).</summary>
        static List<(string, Vector3, Vector3)> PickGrassSpots(EvoReplayDirector d, float tick)
        {
            var data = d.data; var world = d.world; float R = world.BaseR;
            var trees = new List<Vector3>();
            for (int b = 0; b < data.bushes.Count; b++)
            {
                int kind = data.HasPlantGenes ? data.PlantAt(b, tick).kind : (int)data.bushes[b].z;
                string kn = kind >= 0 && kind < data.bushKinds.Count ? data.bushKinds[kind] : "";
                if (kn != "tree" && kn != "nut") continue;
                data.BushAt(b, tick, out _, out _, out _, out bool dead, out _);
                if (!dead) trees.Add(data.BushPosP(b, tick).normalized * R);
            }
            var best = new Dictionary<string, (float score, Vector3 p, Vector3 look)>();
            var rng = new System.Random(7);
            for (int k = 0; k < 40000; k++)
            {
                var dir = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
                if (dir.sqrMagnitude > 1f || dir.sqrMagnitude < 0.01f) continue;
                bool top = dir.normalized.y >= Fl("minUpY", 0.6f);          // the skybox is world-Y up: only near the top does it read as day
                var p = dir.normalized * R;
                var sp = world.SpotAt(p);
                if (sp.wet || world.UnderRiver(p)) continue;
                float T = EvoPlanet.MeanTemperature(p, sp.terrain);
                world.GroundFields(p, out float dirt, out float sand, out float wd);
                if (sand > 0.2f || sp.terrain > 8f) continue;
                // the ground must be fairly level over the view (the camera stands 9..16 m back), with no river or water in
                // it, and the same kind of ground all round (not one green cell in a patch of bare earth)
                EvoPlanet.Frame(p, out var east, out var north, out _);
                float rough = 0f, ringDirt = dirt; bool water = false, waterFar = false; var toWater = Vector3.zero;
                for (int a = 0; a < 8; a++)
                    foreach (float rr in new[] { 6f, 14f })
                    {
                        float ang = a * Mathf.PI / 4f;
                        var q = (p + (east * Mathf.Cos(ang) + north * Mathf.Sin(ang)) * rr).normalized * R;
                        var sq = world.SpotAt(q);
                        if (sq.wet || world.UnderRiver(q)) { if (rr < 10f) water = true; else { waterFar = true; toWater += q - p; } continue; }
                        if (rr < 10f) rough += Mathf.Abs(sq.terrain - sp.terrain) * 0.5f;
                        world.GroundFields(q, out float qd, out float qs, out _);
                        ringDirt = Mathf.Max(ringDirt, Mathf.Max(qd, qs) * (rr < 10f ? 1f : 0.6f));
                    }
                if (water || rough > 3f) continue;
                dirt = ringDirt;
                float nearT = 1e9f; Vector3 nearP = p; int wood = 0;
                foreach (var tp in trees)
                {
                    float dd = (tp - p).sqrMagnitude;
                    if (dd < nearT) { nearT = dd; nearP = tp; }
                    if (dd < 18f * 18f) wood++;
                }
                nearT = Mathf.Sqrt(nearT);
                var toTree = Vector3.ProjectOnPlane(nearP - p, p.normalized);
                void Try(string name, float score, Vector3 look) { if (score > 0f && (!best.TryGetValue(name, out var b) || score > b.score)) best[name] = (score, p, look); }
                float temperate = Mathf.Clamp01(1f - Mathf.Abs(T - 0.6f) / 0.25f), flat = 1f - rough / 3f;
                // lush: by the water, looking out over the grass to it (the camera stands back from it, on land)
                if (!top) { Try("dry", Mathf.Clamp01((T - 0.88f) * 8f) * (1 - dirt) * (nearT > 12f ? 1f : 0f) * flat * (waterFar ? 0f : 1f), east); continue; }
                if (waterFar) { Try("lush", temperate * (1 - dirt) * (wd > -9f && wd < -6.5f ? 1f : 0f) * (nearT > 12f ? 1f : 0f) * flat, toWater.normalized); continue; }
                Try("meadow", temperate * (1 - dirt) * (wd < -18f ? 1f : 0f) * (nearT > 14f ? 1f : 0f) * flat, east);
                Try("dry", Mathf.Clamp01((T - 0.88f) * 8f) * (1 - dirt) * (nearT > 12f ? 1f : 0f) * flat, east);
                Try("forest", temperate * (1 - dirt) * (nearT > 5f && nearT < 9f ? 1f : 0f) * Mathf.Min(1f, wood / 4f) * flat, toTree.normalized);
            }
            var list = new List<(string, Vector3, Vector3)>();
            foreach (var n in new[] { "lush", "meadow", "dry", "forest" })
                if (best.TryGetValue(n, out var b)) list.Add((n, b.p, b.look));
                else Debug.LogWarning("[Cover] no " + n + " spot found");
            return list;
        }

        // ------------------------------------------------------------------ candid: the run's own moments, the game's camera
        static readonly Dictionary<int, string> StoryKinds = new Dictionary<int, string>
        { { 8, "pack_hunt" }, { 6, "alarm_call" }, { 7, "crowd_foils" }, { 9, "ambush" }, { 4, "kill" }, { 15, "hatching" }, { 16, "nest_raid" }, { 10, "litter" } };

        static System.Collections.IEnumerator Candid(EvoReplayDirector d)
        {
            var raw = File.ReadAllBytes(Path.Combine(S("run", ""), "story.bin"));
            int per = (int)Fl("per", 3), after = (int)Fl("after", 3000);
            var byKind = new Dictionary<int, List<(int t, Vector3 p)>>();
            for (int o = 0; o + 32 <= raw.Length; o += 32)
            {
                int t = BitConverter.ToInt32(raw, o), ty = BitConverter.ToInt32(raw, o + 4);
                if (t < after || !StoryKinds.ContainsKey(ty)) continue;
                var p = new Vector3(BitConverter.ToSingle(raw, o + 16), BitConverter.ToSingle(raw, o + 20), BitConverter.ToSingle(raw, o + 24));
                if (!byKind.TryGetValue(ty, out var l)) byKind[ty] = l = new List<(int, Vector3)>();
                l.Add((t, p));
            }
            var shots = new List<(string name, int t, Vector3 p)>();
            foreach (var kv in byKind)
                for (int k = 0; k < per && k < kv.Value.Count; k++)
                {
                    var e = kv.Value[(int)((k + 0.5f) / per * kv.Value.Count)];
                    shots.Add(($"{StoryKinds[kv.Key]}_{k}", e.t, e.p));
                }
            if (cfg.ContainsKey("only"))
            {   // re-shoot picked ones: name=dist:pitch:yaw:tickOffset ; ...
                var keep = new List<(string, int, Vector3)>();
                foreach (var spec in S("only", "").Split(';'))
                {
                    var q = spec.Split('='); var sh = shots.Find(x => x.name == q[0]);
                    if (sh.name != null) { keep.Add(sh); camFor[sh.name] = q.Length > 1 ? q[1] : null; }
                }
                shots = keep;
            }
            shots.Sort((a, b) => a.t.CompareTo(b.t));
            var cam = Camera.main;
            int w = (int)Fl("w", 1280), h = (int)Fl("h", 720), n = 0;
            foreach (var s in shots)
            {
                float dist = Fl("dist", 9f), pitch = 26f, yaw = 35f + 70f * (n % 5), dt0 = 14f;
                if (camFor.TryGetValue(s.name, out var c) && c != null)
                { var q = c.Split(':'); dist = float.Parse(q[0], Inv); pitch = float.Parse(q[1], Inv); yaw = float.Parse(q[2], Inv); if (q.Length > 3) dt0 = float.Parse(q[3], Inv); }
                var target = EvoPlanet.ToUnity(s.p);
                d.tick = Mathf.Max(0, s.t - dt0);
                d.creatures.ResetPoses();
                for (int i = 0; i < 24; i++)
                {
                    d.tick += 0.6f;
                    d.rig.LookAt(target, dist); d.rig.pitch = pitch; d.rig.yaw = yaw; d.rig.followId = -1; d.rig.cinematic = false;
                    d.Step(1f / 30f, 0.6f, false, i == 23);
                    if (i % 6 == 5 && i < 23) yield return null;
                }
                Render(cam, w, h, Path.Combine(S("out", ""), $"{n:D2}_{s.name}_t{s.t}.{(S("jpg", "0") == "1" ? "png" : "png")}"));
                n++;
                yield return null;
            }
        }
        static readonly Dictionary<string, string> camFor = new Dictionary<string, string>();

        // ------------------------------------------------------------------ the lineup: genomes
        /// <summary>A body (SimTables order) from the run's founder, with overrides, extra limb chains and the leg mirrors.</summary>
        sealed class Design
        {
            public string name; public float size; public int seed = -1; public double[] g = new double[SimTables.NG];
            public void Set(string k, double v) { g[SimTables.G[k]] = v; }
            public void Chain(int k, int n, double u, double th, bool pair, double len, double r0, double r1,
                              double grip = 0, double pierce = 0, double blunt = 0, double sense = 0, double tract = 0)
            {
                void C(string f, double v) => Set($"c{k}_{f}", v);
                C("n", n); C("u", u); C("th", th); C("pair", pair ? 1 : 0);
                for (int s = 0; s < 6; s++)
                {
                    C("len" + s, s < n ? len : 0);
                    C("rad" + s, s < n ? r0 + (r1 - r0) * (n > 1 ? s / (double)(n - 1) : 0) : 0);
                }
                C("grip", grip); C("pierce", pierce); C("blunt", blunt); C("sense", sense); C("traction", tract);
            }
            public void Mirror()
            {
                double feet = 0, L = 0, size = g[0];
                var scratch = new double[LimbChains.PER];
                for (int k = 0; k < LimbChains.MAXC; k++)
                {
                    var c = LimbChains.Measure(n => (float)g[SimTables.G[n]], k, size, scratch);
                    if (!c.Present) continue;
                    feet += c.legW * c.mult; L += c.legW * c.mult * c.L;
                }
                g[1] = feet; g[2] = feet > 0 ? Math.Max(0.2, L / feet) : 0.2;
            }
            public float[] ForRun(ReplayData data)
            {
                var o = new float[data.geneNames.Count];
                for (int i = 0; i < o.Length; i++)
                    o[i] = SimTables.G.TryGetValue(data.geneNames[i], out int q) ? (float)g[q] : 0f;
                return o;
            }
        }

        static Design Founder(ReplayData data, string name)
        {
            var d = new Design { name = name };
            for (int q = 0; q < SimTables.NG; q++) d.g[q] = SimTables.START[q];
            var fg = data.species[0].founderGenes;
            if (fg != null)
                for (int i = 0; i < fg.Length && i < data.geneNames.Count; i++)
                    if (SimTables.G.TryGetValue(data.geneNames[i], out int q)) d.g[q] = fg[i];
            return d;
        }

        static void Rgb(Design d, float h, float s, float v) { var c = Color.HSVToRGB(h, s, v); d.Set("r", c.r); d.Set("g", c.g); d.Set("b", c.b); }

        static List<Design> FromFile(string path)
        {
            var L = new List<Design>();
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Trim().Length == 0) continue;
                var f = line.Split('|');
                var vals = f[2].Split(',');
                var x = new Design { name = f[0], seed = int.Parse(f[1].Trim(), Inv) };
                for (int q = 0; q < SimTables.NG; q++) x.g[q] = q < vals.Length ? double.Parse(vals[q], Inv) : SimTables.START[q];
                x.size = (float)x.g[0];
                L.Add(x);
            }
            return L;
        }

        /// <summary>The lineup, small and plain to big and elaborate: each one a step further down the same line.</summary>
        static List<Design> Lineup(ReplayData data)
        {
            var L = new List<Design>();
            var a = Founder(data, "hatchling"); a.Set("size", 0.5); a.Set("eye_size", 1.6); a.Set("fat", 0.6); a.Set("coat", 0.2);
            a.Set("neck_len", -0.2); a.Set("body_len", -0.4);
            Rgb(a, (float)Fl("hue0", 0.09f), 0.25f, 0.62f); L.Add(a);

            var b = Founder(data, "juvenile"); b.Set("size", 0.75); b.Set("ears", 0.6); b.Set("eye_size", 1.3); b.Set("tail_len", 0.3);
            Rgb(b, (float)Fl("hue1", 0.13f), 0.45f, 0.7f); L.Add(b);

            var c = Founder(data, "frilled"); c.Set("size", 1.0); c.Set("frill", 0.8); c.Set("spikes", 0.4); c.Set("ears", 0.4);
            c.Set("neck_len", 0.3); c.Set("body_len", 0.2);
            c.Chain(2, 6, 0.0, 0.5, false, 0.28, 0.12, 0.03);                         // long tail
            Rgb(c, (float)Fl("hue2", 0.3f), 0.55f, 0.7f); L.Add(c);

            var e = Founder(data, "horned"); e.Set("size", 1.3); e.Set("spikes", 0.8); e.Set("frill", 0.5); e.Set("eye_stalks", 0.0);
            e.Set("back_arch", 0.4); e.Set("body_depth", 0.3);
            e.Chain(3, 1, 0.95, 0.85, true, 0.4, 0.1, 0.1, pierce: 1.0);              // horns
            e.Chain(2, 5, 0.0, 0.5, false, 0.26, 0.14, 0.05, blunt: 1.0);             // club tail
            Rgb(e, (float)Fl("hue3", 0.5f), 0.6f, 0.7f); L.Add(e);

            var f = Founder(data, "armoured"); f.Set("size", 1.65); f.Set("shell", 0.9); f.Set("spikes", 0.6); f.Set("neck_len", 0.6);
            f.Set("glow", 0.5); f.Set("legs", 6);
            f.Chain(3, 1, 0.95, 0.8, true, 0.5, 0.12, 0.12, pierce: 1.0);
            f.Chain(4, 3, 0.97, 0.9, true, 0.15, 0.035, 0.025, sense: 1.0);           // antennae
            f.Chain(2, 6, 0.0, 0.45, false, 0.3, 0.14, 0.04);
            Rgb(f, (float)Fl("hue4", 0.62f), 0.6f, 0.68f); L.Add(f);

            var h = Founder(data, "titan"); h.Set("size", 2.1); h.Set("frill", 1.2); h.Set("spikes", 1.0); h.Set("coat", 0.8);
            h.Set("neck_len", 0.5); h.Set("back_arch", 0.5); h.Set("body_depth", 0.4); h.Set("glow", 0.7); h.Set("eye_size", 1.1);
            h.Set("mouth", 1.5); h.Set("diet", 0.6);
            h.Chain(3, 2, 0.95, 0.85, true, 0.45, 0.12, 0.1, pierce: 1.0);            // sweeping horns
            h.Chain(4, 2, 0.8, 0.3, true, 0.38, 0.13, 0.11, grip: 0.6, pierce: 0.5);  // raptor arms
            h.Chain(2, 6, 0.0, 0.5, false, 0.32, 0.16, 0.05, blunt: 0.8);
            Rgb(h, (float)Fl("hue5", 0.86f), 0.62f, 0.72f); L.Add(h);

            foreach (var x in L) { x.size = (float)x.g[0]; x.Mirror(); }
            return L;
        }

        // ------------------------------------------------------------------ cover
        struct Staged { public Vector3 p; public Vector3 dir; public int slot; public float speed; public bool walk; }

        static System.Collections.IEnumerator Cover(EvoReplayDirector d, List<Dictionary<string, string>> shots)
        {
            var pl = d.data.planet; var cam = Camera.main;
            // genomes=file: the animals from a genome list (name|seed|g0,g1,... in SimTables order, as chainshots and
            // popexport write them) instead of the staged lineup; a shot's only=k stages just that one
            var designs = cfg.ContainsKey("genomes") ? FromFile(S("genomes", null)) : Lineup(d.data);
            var cr = d.creatures;
            for (int i = 0; i < designs.Count; i++) cr.SetMorph(i, i % Mathf.Max(1, d.data.species.Count), designs[i].ForRun(d.data), designs[i].seed);   // its own design seed (a file's), else its species'
            var staged = new List<Staged>();
            float clear = 0f; Vector3 clearAt = Vector3.zero;
            var plantClear = new List<(Vector3 p, float r2)>();
            d.afterSample = animals =>
            {
                d.world.plants.clearings.AddRange(plantClear);     // (the director resets them after the plants are drawn)
                if (staged.Count == 0) return;
                for (int i = animals.Count - 1; i >= 0; i--)
                    if ((animals[i].p - clearAt).sqrMagnitude < clear * clear) animals.RemoveAt(i);
                for (int i = 0; i < staged.Count; i++)
                {
                    var s = staged[i];
                    var up = s.p.normalized; var q = EvoPlanet.FrameRotation(s.p);
                    var loc = Quaternion.Inverse(q) * s.dir;
                    animals.Add(new AnimalState
                    {
                        id = 2000000 + i, species = cr.MorphBase + s.slot, p = s.p.normalized * pl.R,
                        moving = s.walk, speed = s.walk ? s.speed : 0f, moveHeading = Mathf.Atan2(loc.z, loc.x), energy = 1f,
                    });
                }
            };
            // gliders: two flocks forced in, hanging in the sky of the frame
            var amb = typeof(EvoReplayDirector).GetField("ambient", F).GetValue(d);
            if (cfg.ContainsKey("fireflies"))   // review shots: no motes or fireflies in front of the faces
            {
                amb.GetType().GetField("fireflyCount").SetValue(amb, (int)Fl("fireflies", 90));
                amb.GetType().GetField("moteCount").SetValue(amb, (int)Fl("fireflies", 90) * 2);
            }
            var flocks = amb.GetType().GetField("flocks", F).GetValue(amb);
            var flockArr = (Array)flocks.GetType().GetField("flocks", F).GetValue(flocks);

            foreach (var sh in shots)
            {
                string name = sh["name"];
                int w = (int)Fl(sh, "w", 1920), h = (int)Fl(sh, "h", 1080);
                var P = V3(sh["spot"]).normalized * pl.R;
                float gt = sh.ContainsKey("tick") ? Fl(sh, "tick", 0) : GoldenTick(pl, P, Fl(sh, "t0", 13000f), Fl(sh, "elev", 0.2f), Fl(sh, "setting", 1) > 0.5f);
                var up = P.normalized;
                var sun = SunFlat(pl, P, gt);
                var look = (Quaternion.AngleAxis(Fl(sh, "az", 120f), up) * sun).normalized;      // where the camera looks, along the ground
                var right = Vector3.Cross(up, look).normalized;
                var F0 = Ground(d, P);
                // the lineup: x (right) : z (away from the camera) per animal, metres from the spot; a walking heading
                var lay = sh["lineup"].Split(';');
                float walkDeg = Fl(sh, "walk", 15f);
                var dirW = (right * Mathf.Cos(walkDeg * Mathf.Deg2Rad) - look * Mathf.Sin(walkDeg * Mathf.Deg2Rad)).normalized;
                staged.Clear();
                float speed = Fl(sh, "speed", 0.06f), tpf = 0.12f; int frames = (int)Fl(sh, "frames", 50);
                var basePos = new List<Vector3>(); var slotOf = new List<int>();
                int only = sh.ContainsKey("only") ? (int)Fl(sh, "only", 0) : -1;
                for (int i = 0; i < lay.Length && i < designs.Count && (only < 0 || i < 1); i++)
                {
                    var xz = lay[i].Split(':');
                    float x = float.Parse(xz[0], Inv), z = float.Parse(xz[1], Inv);
                    bool walk = xz.Length < 3 || xz[2] != "s";
                    var pAt = F0 + right * x + look * z;
                    basePos.Add(pAt); slotOf.Add(only >= 0 ? only : i);
                    staged.Add(new Staged { p = pAt - (walk ? dirW * speed * tpf * frames : Vector3.zero), dir = dirW, slot = only >= 0 ? only : i, speed = speed, walk = walk });
                }
                clear = Fl(sh, "clear", 9f); clearAt = F0 + look * Fl(sh, "clearZ", 2f);
                // the nest: a mound of eggs by the hatchling
                if (sh.ContainsKey("nest"))
                {
                    var nz = sh["nest"].Split(':');
                    var np = (F0 + right * float.Parse(nz[0], Inv) + look * float.Parse(nz[1], Inv)).normalized * pl.R;
                    d.data.nests.RemoveAll(n => n.id == 987654);
                    var nl = new NestLife { id = 987654, type = NestRecord.Mound, owner = -1, laid = (int)gt - 300, p = np, colour = Color.HSVToRGB(Fl(sh, "eggHue", 0.12f), 0.3f, 0.95f) };
                    nl.eggTick.Add(nl.laid); nl.eggCount.Add((byte)Fl(sh, "eggs", 4));
                    int at = d.data.nests.FindIndex(n => n.laid > nl.laid); d.data.nests.Insert(at < 0 ? d.data.nests.Count : at, nl);
                }
                // camera
                float camDist = Fl(sh, "dist", 14f), camH = Fl(sh, "camH", 0.5f), lookH = Fl(sh, "lookH", 0.4f);
                var lookAt = F0 + right * Fl(sh, "lookX", 0f) + look * Fl(sh, "lookZ", 0f);
                var camPos = sh.ContainsKey("camX") ? Ground(d, F0 + right * Fl(sh, "camX", 0f) + look * Fl(sh, "camZ", 0f), camH)
                                                    : Ground(d, lookAt - look * camDist, camH);
                lookAt = Ground(d, lookAt, lookH);
                int hero = (int)Fl(sh, "hero", designs.Count - 1);
                float fovFit = -1f; Quaternion rotFit = Quaternion.identity;
                if (sh.ContainsKey("orbit"))
                {   // orbit: yaw (deg from straight ahead of the procession, + toward the camera side) : pitch (deg) : distance,
                    // round the lineup's middle; then aim and zoom so the animals fill box = x0:x1:y0:y1 (0..1, y up) of the frame
                    var o = sh["orbit"].Split(':');
                    float oy = float.Parse(o[0], Inv), op = float.Parse(o[1], Inv), od = float.Parse(o[2], Inv);
                    Vector3 mid = Vector3.zero; foreach (var bp in basePos) mid += bp; mid /= basePos.Count;
                    mid += dirW * Fl(sh, "orbitAlong", 0f);
                    var ahead = Quaternion.AngleAxis(-oy, up) * dirW;
                    var flat = ahead * Mathf.Cos(op * Mathf.Deg2Rad) + up * Mathf.Sin(op * Mathf.Deg2Rad);
                    camPos = Ground(d, mid + ahead * od * Mathf.Cos(op * Mathf.Deg2Rad), 0f);
                    camPos += up * Mathf.Max(camH, od * Mathf.Sin(op * Mathf.Deg2Rad));
                    // the points to frame: each animal's feet and top (about its size), and the nest
                    var pts = new List<Vector3>();
                    for (int i = 0; i < basePos.Count; i++)
                    {
                        var g0 = Ground(d, basePos[i]); float sz = designs[slotOf[i]].size;
                        float fr = Fl(sh, "extF", 0.6f), bk = Fl(sh, "extB", 0.55f), tp = Fl(sh, "extT", 0.75f);
                        pts.Add(g0 - dirW * bk * sz); pts.Add(g0 + dirW * fr * sz); pts.Add(g0 + up * tp * sz);
                        pts.Add(g0 + right * 0.3f * sz); pts.Add(g0 - right * 0.3f * sz);
                    }
                    if (sh.ContainsKey("nest")) { var nz = sh["nest"].Split(':'); pts.Add(Ground(d, F0 + right * float.Parse(nz[0], Inv) + look * float.Parse(nz[1], Inv))); }
                    var bx = (sh.TryGetValue("box", out var bxs) ? bxs : "0.08:0.92:0.12:0.6").Split(':');
                    float x0 = float.Parse(bx[0], Inv), x1 = float.Parse(bx[1], Inv), y0 = float.Parse(bx[2], Inv), y1 = float.Parse(bx[3], Inv);
                    float aspect = w / (float)h;
                    var rot = Quaternion.LookRotation(mid - camPos, up);
                    float vfov = 30f;
                    for (int iter = 0; iter < 6; iter++)
                    {
                        // tangent-space extent of the points round the current view axis
                        float mnx = 1e9f, mxx = -1e9f, mny = 1e9f, mxy = -1e9f;
                        var inv = Quaternion.Inverse(rot);
                        foreach (var pt in pts)
                        {
                            var v = inv * (pt - camPos);
                            if (v.z < 0.1f) continue;
                            float tx = v.x / v.z, ty = v.y / v.z;
                            mnx = Mathf.Min(mnx, tx); mxx = Mathf.Max(mxx, tx); mny = Mathf.Min(mny, ty); mxy = Mathf.Max(mxy, ty);
                        }
                        // the frame's half-height in tangent units, so the box spans its share; then where the axis must point
                        float thH = Mathf.Max((mxy - mny) / ((y1 - y0) * 2f), (mxx - mnx) / ((x1 - x0) * 2f * aspect));
                        vfov = 2f * Mathf.Atan(thH) * Mathf.Rad2Deg;
                        float thW = thH * aspect;
                        // screen position s (-1..1) = t / th; want the box centre at the box's centre on screen
                        float wantCx = ((x0 + x1) - 1f) * thW, wantCy = ((y0 + y1) - 1f) * thH;
                        float haveCx = (mnx + mxx) * 0.5f, haveCy = (mny + mxy) * 0.5f;
                        float dyaw = Mathf.Atan(haveCx) - Mathf.Atan(wantCx), dpitch = Mathf.Atan(haveCy) - Mathf.Atan(wantCy);
                        var axis = rot * Vector3.forward;
                        var yawd = Quaternion.AngleAxis(dyaw * Mathf.Rad2Deg, up);
                        var pitchd = Quaternion.AngleAxis(-dpitch * Mathf.Rad2Deg, rot * Vector3.right);
                        rot = Quaternion.LookRotation(yawd * pitchd * axis, up);
                    }
                    fovFit = vfov; rotFit = rot;
                    var sp = d.world.SpotAt(camPos);
                    Debug.Log($"[Cover] {name}: orbit camera {(sp.wet ? "over water" : "on land")}, {Vector3.Distance(camPos, Ground(d, camPos)):0.00} m up, fov {vfov:0.0}");
                    lookAt = camPos + rot * Vector3.forward * Vector3.Distance(camPos, mid);
                }
                // trampled ground: no grass right at the lens, nor where the lineup walks (stones and twigs stay)
                var cover = d.world.cover;
                if (cover != null)
                {
                    cover.sites.Clear();
                    float cc = Fl(sh, "camClear", 2.5f);
                    if (cc > 0f) cover.sites.Add((camPos, cc));
                    if (sh.ContainsKey("bare"))
                        foreach (var bs in sh["bare"].Split(';'))
                        {
                            var q = bs.Split(':');
                            cover.sites.Add((F0 + right * float.Parse(q[0], Inv) + look * float.Parse(q[1], Inv), float.Parse(q[2], Inv)));
                        }
                    cover.Invalidate();
                }
                plantClear.Clear();
                { float pc = Fl(sh, "plantClear", 3f); if (pc > 0f) plantClear.Add((camPos, pc * pc)); }
                bool over = Fl(sh, "over", 0f) > 0f;      // a look from above at the staging (to place things)
                d.tick = gt - frames * tpf;
                cr.ResetPoses();
                for (int f = 0; f <= frames; f++)
                {
                    bool last = f == frames;
                    for (int i = 0; i < staged.Count; i++)
                        if (staged[i].walk) { var s = staged[i]; s.p += s.dir * speed * tpf; staged[i] = s; }
                    d.rig.LookAt(lookAt, camDist); d.rig.followId = -1; d.rig.cinematic = false;
                    if (last) PlaceFlocks(flockArr, sh, camPos, look, right, up, pl, d);
                    d.tick += tpf;
                    d.Step(1f / 30f, tpf, false, last);
                    Relight(d, look, up, sh);
                    cam.fieldOfView = fovFit > 0f ? fovFit : Fl(sh, "fov", 22f);
                    cam.transform.SetPositionAndRotation(camPos, (fovFit > 0f ? rotFit : Quaternion.LookRotation(lookAt - camPos, up)) * Quaternion.Euler(0, 0, Fl(sh, "roll", 0f)));
                    if (over)
                    {
                        var op = lookAt - look * 10f + up * 10f;
                        cam.fieldOfView = 60f;
                        cam.transform.SetPositionAndRotation(op, Quaternion.LookRotation(lookAt - op, up));
                    }
                    var dof = d.lighting.dof;
                    dof.active = Fl(sh, "aperture", 4f) > 0f && !over;
                    var heroP = Ground(d, basePos[Mathf.Min(hero, basePos.Count - 1)], 0.3f);
                    dof.focusDistance.Override(Vector3.Distance(camPos, heroP) + Fl(sh, "focusAdd", 0f));
                    dof.aperture.Override(Fl(sh, "aperture", 4f)); dof.focalLength.Override(Fl(sh, "focal", 120f));
                    if (last && Fl(sh, "starSky", 0f) > 0f)
                    {   // the day moment under a night sky: aurora woken by a night sun direction; sharp stars from a second
                        // frame, as a layer (composited into the sky only, so the blur on the scene stays as it is)
                        string o = S("out", "");
                        var sunW = Shader.GetGlobalVector("_EvoSunDir").w;
                        void Night() { Shader.SetGlobalVector("_EvoSunDir", new Vector4(-up.x, -up.y, -up.z, sunW)); Aurora(d, sh, camPos, look, right, up); }
                        Night();
                        Render(cam, w, h, Path.Combine(o, name + "_A.png"));                     // the cover, blurred, no stars
                        dof.active = false;
                        Render(cam, w, h, Path.Combine(o, name + "_Bp.png"));                    // sharp, no stars
                        var cf = cam.clearFlags; var bgc = cam.backgroundColor;
                        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.magenta;
                        Render(cam, w, h, Path.Combine(o, name + "_D.png"));                     // the sky mask (magenta)
                        cam.clearFlags = cf; cam.backgroundColor = bgc;
                        yield return null;
                        d.rig.LookAt(lookAt, camDist);
                        d.Step(0f, 0f, false, true);                                             // the same moment again
                        Relight(d, look, up, sh);
                        cam.fieldOfView = fovFit > 0f ? fovFit : Fl(sh, "fov", 22f);
                        cam.transform.SetPositionAndRotation(camPos, (fovFit > 0f ? rotFit : Quaternion.LookRotation(lookAt - camPos, up)) * Quaternion.Euler(0, 0, Fl(sh, "roll", 0f)));
                        Night();
                        var stars = typeof(EvoReplayDirector).GetField("stars", F).GetValue(d);
                        stars?.GetType().GetMethod("Draw").Invoke(stars, new object[] { cam.transform.position, Fl(sh, "starK", 1f), d.lighting.skySpin });
                        d.lighting.dof.active = false;
                        Render(cam, w, h, Path.Combine(o, name + "_B.png"));                     // sharp, with stars
                        Debug.Log($"[Cover] {name}: star-sky layers written");
                    }
                    else if (last)
                    {
                        Aurora(d, sh, camPos, look, right, up);
                        Render(cam, w, h, Path.Combine(S("out", ""), name + ".png"));
                        Debug.Log($"[Cover] {name}: tick {gt:0.0} sun elev {Vector3.Dot(up, pl.SunDir(gt)):0.00} az {Fl(sh, "az", 120f)} spot {P}");
                    }
                    if (last || f % 6 == 0) yield return null;
                }
                yield return null;
            }
        }

        /// <summary>The key light: a low warm sun at sunYaw (degrees from straight ahead of the camera; 180 = behind it) and
        /// sunEl (degrees over the horizon), over the daytime sky and ambient fullSun gives.</summary>
        static void Relight(EvoReplayDirector d, Vector3 look, Vector3 up, Dictionary<string, string> sh)
        {
            var L = d.lighting;
            float yaw = Fl(sh, "sunYaw", 130f), el = Fl(sh, "sunEl", 16f) * Mathf.Deg2Rad;
            var flat = Quaternion.AngleAxis(yaw, up) * look;
            var toSun = (flat * Mathf.Cos(el) + up * Mathf.Sin(el)).normalized;
            L.sun.transform.rotation = Quaternion.LookRotation(-toSun);
            L.sun.color = Color.Lerp(EvoPalette.Light(63, 1.13f), EvoPalette.Light(62, 0.95f), Fl(sh, "warm", 0.8f));
            L.sun.intensity = Fl(sh, "sunI", 2.1f);
            var sky = (Material)typeof(EvoLighting).GetField("sky", F).GetValue(L);
            bool night = Fl(sh, "night", 0f) > 0f;
            if (night)
            {   // twilight fill, so the animals still read against the dark
                if (sh.TryGetValue("ambSky", out var ah) && ColorUtility.TryParseHtmlString("#" + ah, out var ac))
                { Shader.SetGlobalColor("_EvoSkyAmbient", ac); RenderSettings.ambientLight = ac * 0.7f; }
                if (sh.TryGetValue("ambGround", out var gh) && ColorUtility.TryParseHtmlString("#" + gh, out var gc)) Shader.SetGlobalColor("_EvoGroundAmbient", gc);
                L.moon.intensity = Fl(sh, "moonI", 0.5f);
            }
            if (sky != null && (!night || sh.ContainsKey("skyExp")))
            {
                sky.SetFloat("_Exposure", Fl(sh, "skyExp", 1.2f));
                sky.SetFloat("_AtmosphereThickness", Fl(sh, "atmo", 1.1f));
                sky.SetFloat("_SunSize", Fl(sh, "sunSize", 0.05f));
                if (sh.TryGetValue("skyTint", out var hex) && ColorUtility.TryParseHtmlString("#" + hex, out var tint)) sky.SetColor("_SkyTint", tint);
            }
            RenderSettings.ambientLight *= Fl(sh, "amb", 1f);
            if (sh.TryGetValue("fog", out var fhex) && ColorUtility.TryParseHtmlString("#" + fhex, out var fogC))
            {   // golden-hour haze: distance goes warm and soft
                RenderSettings.fog = true;
                RenderSettings.fogColor = fogC;
                RenderSettings.fogStartDistance = Fl(sh, "fogStart", 25f); RenderSettings.fogEndDistance = Fl(sh, "fogEnd", 260f);
                if (sky != null) sky.SetColor("_GroundColor", fogC);
            }
            var prof = L.volume.sharedProfile;
            if (!prof.TryGet<UnityEngine.Rendering.Universal.WhiteBalance>(out var wb)) wb = prof.Add<UnityEngine.Rendering.Universal.WhiteBalance>(true);
            wb.temperature.Override(Fl(sh, "temp", 0f)); wb.tint.Override(Fl(sh, "wbTint", 0f));
            if (prof.TryGet<UnityEngine.Rendering.Universal.ColorAdjustments>(out var ca))
            { ca.saturation.Override(Fl(sh, "sat", 4f)); ca.contrast.Override(Fl(sh, "contrast", 12f)); ca.postExposure.Override(Fl(sh, "exposure", 0f)); }
            if (prof.TryGet<UnityEngine.Rendering.Universal.Vignette>(out var vg)) vg.intensity.Override(Fl(sh, "vignette", 0.16f));
        }

        /// <summary>Aurora curtains (EvoAurora's colony curtain, built through its own mesher) hung far behind the scene:
        /// aurora = distance ahead : metres right : hex colour : strength ; ... Each is turned to run across the view.</summary>
        static void Aurora(EvoReplayDirector d, Dictionary<string, string> sh, Vector3 camPos, Vector3 look, Vector3 right, Vector3 up)
        {
            if (!sh.ContainsKey("aurora")) return;
            var au = typeof(EvoReplayDirector).GetField("aurora", F).GetValue(d);
            if (au == null) { Debug.LogWarning("[Cover] no aurora (shader missing?)"); return; }
            var T = au.GetType();
            var site = T.GetMethod("SiteMesh", F); var submit = T.GetMethod("Submit", F);
            var hash = T.GetMethod("Hash", BindingFlags.NonPublic | BindingFlags.Static);
            float R = d.data.planet.R; int slot = 10;
            foreach (var spec in sh["aurora"].Split(';'))
            {
                var q = spec.Split(':');
                float dist = float.Parse(q[0], Inv), off = float.Parse(q[1], Inv), k = q.Length > 3 ? float.Parse(q[3], Inv) : 1f;
                ColorUtility.TryParseHtmlString("#" + q[2], out var col);
                var p = (camPos + look * dist + right * off).normalized * R;
                EvoPlanet.Frame(p, out var east, out var north, out _);
                var lookHere = Vector3.ProjectOnPlane(look, p.normalized).normalized;
                // a key whose curtain runs across the view (EvoAurora.SiteMesh turns it by Hash(key, 7)), and long
                int best = 0; float bs = -1f;
                for (int key = 1; key < 20000; key++)
                {
                    float th = (float)hash.Invoke(null, new object[] { key, 7 }) * Mathf.PI;
                    var along = east * Mathf.Cos(th) + north * Mathf.Sin(th);
                    float sc = (1f - Mathf.Abs(Vector3.Dot(along, lookHere))) + 0.3f * (float)hash.Invoke(null, new object[] { key, 11 });
                    if (sc > bs) { bs = sc; best = key; }
                    if (key > 400 && bs > 1.28f) break;
                }
                var c = new EvoColonies.Colony { p = p, stage = 3, species = 0 };
                var m = (Mesh)site.Invoke(au, new object[] { c, best, col });
                submit.Invoke(au, new object[] { m, slot++, k });
            }
        }

        /// <summary>Put the glider flocks where the frame's sky is (gliders: f.sea false), already faded in.</summary>
        static void PlaceFlocks(Array flockArr, Dictionary<string, string> sh, Vector3 camPos, Vector3 look, Vector3 right, Vector3 up, EvoPlanet pl, EvoReplayDirector d)
        {
            if (!sh.ContainsKey("birds")) return;
            var b = sh["birds"].Split(':');            // distance ahead : right : height over the camera : count
            float bd = float.Parse(b[0], Inv), bx = float.Parse(b[1], Inv), bh = float.Parse(b[2], Inv); int count = int.Parse(b[3]);
            var rng = new System.Random(5);
            foreach (var fl in flockArr)
            {
                var T = fl.GetType();
                if ((bool)T.GetProperty("Sea").GetValue(fl)) continue;   // fish / jellies: only the gliders go in the sky
                var p = (Vector3[])T.GetField("p").GetValue(fl); var v = (Vector3[])T.GetField("v").GetValue(fl);
                var vis = (float[])T.GetField("vis").GetValue(fl); var ph = (float[])T.GetField("ph").GetValue(fl);
                int n = Mathf.Min(count, p.Length);
                T.GetField("n").SetValue(fl, n); T.GetField("live").SetValue(fl, true);
                var c = camPos + look * bd + right * bx + up * bh;
                for (int i = 0; i < n; i++)
                {
                    var o = right * (float)(rng.NextDouble() - 0.5) * 7f + look * (float)(rng.NextDouble() - 0.5) * 6f + up * (float)(rng.NextDouble() - 0.5) * 2.5f;
                    p[i] = c + o; v[i] = (right * 0.8f + look * 0.3f).normalized * 4f; vis[i] = 1f; ph[i] = (float)rng.NextDouble() * 6.28f;
                }
                bx = -bx * 0.6f; bh *= 1.25f; bd *= 1.3f;     // the second flock elsewhere, further off
            }
        }
    }
}
