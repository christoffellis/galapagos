using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay.Editor
{
    /// <summary>Batch mode: stills of idle life (EvoCreatures.Idle). Freezes the replay at one tick, frames the biggest group
    /// of animals standing about, and lets idle life play in real time: first each behaviour forced on everyone that can do
    /// it (a few frames each), then free choice over ~20 s. Needs graphics (no -nographics).
    /// Unity.exe -batchmode -projectPath ... -executeMethod EvolutionReplay.Editor.EvoIdleShots.Run
    ///   -evoRun "D:\...\run" -evoOut "D:\...\shots" [-evoAfter 4000] [-evoDist 6] [-evoW 1280] [-evoH 720]</summary>
    public static class EvoIdleShots
    {
        static readonly string[] Names = { "free", "sniff", "look", "scratch", "shake", "stretch", "rest", "greet", "curious", "wary", "growl", "groom" };

        public static void Run()
        {
            int code = 0;
            try
            {
                string run = EvoReplaySetup.Arg("-evoRun"), outDir = EvoReplaySetup.Arg("-evoOut");
                int after = int.Parse(EvoReplaySetup.Arg("-evoAfter") ?? "4000");
                int w = int.Parse(EvoReplaySetup.Arg("-evoW") ?? "1280"), h = int.Parse(EvoReplaySetup.Arg("-evoH") ?? "720");
                float dist = float.Parse(EvoReplaySetup.Arg("-evoDist") ?? "1.6", System.Globalization.CultureInfo.InvariantCulture);
                // CG skin debug view (EvoVertexLit): 1 cavity, 2 surface kind (red skin, blue eye, white hard, green thin), 3 spot colour
                CreatureForge.cavitySteps = int.Parse(EvoReplaySetup.Arg("-evoCavSteps") ?? "5");
                Shader.SetGlobalFloat("_EvoCgDebug", float.Parse(EvoReplaySetup.Arg("-evoCgDebug") ?? "0", System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(outDir);
                foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);

                var d = EvoReplaySetup.BuildScene();
                d.runFolder = run; d.showUI = false; d.syncWorld = true; d.tiltShift = false;
                if (!d.Init()) throw new Exception("could not load run " + run);
                d.creatures.synchronous = true;
                d.lighting.fullSun = true;
                if (EvoReplaySetup.Arg("-evoNight") == "1") d.lighting.forceNight = true;   // midnight over the shots
                var cam = Camera.main;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt; cam.aspect = w / (float)h;

                // the moment: the first tick after `after` with a good crowd standing still on dry land; aim at its middle
                Vector3 target = Vector3.zero; int bestN = -1; float bestTick = after;
                // idle: not eating, drinking or biting, on dry land, standing or ambling
                bool Standing(in AnimalState x) => x.act == 0 && !x.moving && !x.flying && d.creatures.LegPairs(x.species) >= 2 && !x.burrowed && !d.world.SpotAt(x, d.rig.target).wet;
                for (int t = after; t < after + 2400; t += 120)
                {
                    d.tick = t; d.Step(1f / 30f, 0f, false, false); d.Step(1f / 30f, 0f, false, false);   // posed once, so leg counts are known
                    var a = d.animals;
                    for (int i = 0; i < a.Count; i += 2)
                    {
                        if (!Standing(a[i])) continue;
                        var pi = d.creatures.WorldPos(a[i], d.rig.target);
                        int n = 0; Vector3 sum = Vector3.zero;
                        for (int j = 0; j < a.Count; j++)
                        {
                            var pj = d.creatures.WorldPos(a[j], d.rig.target);
                            if ((pj - pi).sqrMagnitude < 2.2f && Standing(a[j])) { n++; sum += pj; }
                        }
                        if (n > bestN) { bestN = n; target = sum / n; bestTick = t; }
                    }
                    if (bestN >= 4) break;
                }
                Debug.Log($"[IdleShots] tick {bestTick}, {bestN} standing round {target}");
                {   // how animals move across the run: standing, slow, fast (speed per tick), acting
                    int still = 0, flying = 0, acting = 0, total = 0; var hist = new int[12];
                    for (int t = after; t < after + 2400; t += 100)
                    {
                        d.tick = t; d.Step(1f / 30f, 0f, false, false);
                        foreach (var x in d.animals)
                        {
                            total++;
                            if (x.flying) { flying++; continue; }
                            if (x.act != 0) acting++;
                            if (!x.moving) still++;
                            else hist[Mathf.Clamp((int)(x.speed / 0.05f), 0, 11)]++;
                        }
                    }
                    var sb = new System.Text.StringBuilder($"[IdleShots] motion: {total} samples, still {still}, flying {flying}, acting {acting}; moving speed /0.05:");
                    foreach (int c in hist) sb.Append(' ').Append(c);
                    Debug.Log(sb.ToString());
                }
                d.tick = bestTick;
                d.Step(1f / 30f, 0f, false, false);
                // the subject: a standing animal of the group with company, but room round it (its own body in clear view)
                int subject = -1; float clear = -1f;
                foreach (var x in d.animals)
                {
                    if (!Standing(x)) continue;
                    var px = d.creatures.WorldPos(x, d.rig.target);
                    if ((px - target).sqrMagnitude > 4f) continue;
                    float nearest = 99f; int company = 0;
                    foreach (var y in d.animals)
                    {
                        if (y.id == x.id) continue;
                        float dd = (d.creatures.WorldPos(y, d.rig.target) - px).magnitude;
                        nearest = Mathf.Min(nearest, dd); if (dd < 1.6f) company++;
                    }
                    float score = company > 0 ? Mathf.Min(nearest, 0.9f) + 0.05f * company : nearest * 0.1f;
                    if (score > clear) { clear = score; subject = x.id; }
                }
                Debug.Log($"[IdleShots] subject {subject}");

                int shot = 0;
                void Frame(string name)
                {
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(outDir, $"{shot++:D3}_{name}.png"), tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                }
                // one engine frame per still: instanced draws queued in a frame are all drawn by its renders, so drawing
                // several stills in one frame would pile up ghosts of earlier poses
                System.Collections.IEnumerator Play(float seconds, float[] at, string name)
                {
                    int k = 0; float time = 0f;
                    const float dt = 1f / 30f;
                    while (time < seconds)
                    {
                        time += dt;
                        bool snap = k < at.Length && time >= at[k];
                        for (int view = 0; view < (snap ? 2 : 1); view++)
                        {
                        d.rig.LookAt(target, 2.5f); d.rig.pitch = 22f; d.rig.yaw = 40f; d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(view == 0 ? dt : 0f, 0f, false, snap);   // the second view: the same moment drawn again
                        foreach (var x in d.animals)
                        {   // side-on to the subject, a little in front of it
                            if (x.id != subject) continue;
                            var sp = d.world.SpotAt(x, d.rig.target);
                            var p = d.world.At(sp, sp.ground);
                            var turn = sp.q * Quaternion.AngleAxis(-x.moveHeading * Mathf.Rad2Deg, Vector3.up);
                            Vector3 up = sp.q * Vector3.up, fwd = turn * Vector3.right, side = turn * Vector3.forward;
                            var pos = p + (side * (view == 0 ? 0.85f : -0.85f) + fwd * 0.5f).normalized * dist + up * dist * 0.35f;
                            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(p + up * 0.2f * dist - pos, up));
                        }
                        if (snap) { Frame($"{name}_{k}{(view == 0 ? "a" : "b")}"); yield return null; }
                        }
                        if (snap) { k++; Debug.Log($"[IdleShots] {name}_{k - 1}: {d.creatures.IdleCensus()}"); }
                    }
                }

                // the replay running: follow one animal (picked near the group) side-on, a still every `every` seconds.
                // head: frame its head close (the jaw) instead of the whole body (the spine, from above-side)
                System.Collections.IEnumerator Follow(Func<AnimalState, bool> pick, string name, int stills, float every, bool head)
                {
                    int id = -1; float best = 1e9f;
                    foreach (var x in d.animals)
                    {
                        if (!pick(x)) continue;
                        float dd = (d.creatures.WorldPos(x, d.rig.target) - target).sqrMagnitude;
                        if (dd < best) { best = dd; id = x.id; }
                    }
                    Debug.Log($"[IdleShots] {name}: following {id}");
                    if (id < 0) yield break;
                    d.creatures.soloId = id;
                    const float dt = 1f / 30f, ticksPerFrame = 0.12f;      // about real pace
                    float time = 0f; int k = 0;
                    while (k < stills)
                    {
                        time += dt; d.tick += ticksPerFrame;
                        bool snap = time >= 0.8f + k * every;
                        AnimalState me = default; bool found = false;
                        foreach (var x in d.animals) if (x.id == id) { me = x; found = true; break; }
                        if (!found) yield break;
                        var wp = d.creatures.WorldPos(me, d.rig.target);
                        d.rig.LookAt(wp, 2.5f); d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(dt, ticksPerFrame, false, snap);
                        var sp = d.world.SpotAt(me, d.rig.target);
                        var p = d.world.At(sp, sp.ground);
                        var turn = sp.q * Quaternion.AngleAxis(-me.moveHeading * Mathf.Rad2Deg, Vector3.up);
                        Vector3 up = sp.q * Vector3.up, fwd = turn * Vector3.right, side = turn * Vector3.forward;
                        Vector3 pos, look;
                        if (head) { look = p + up * 0.3f * dist + fwd * 0.35f * dist; pos = look + (side * 0.8f + fwd * 0.6f).normalized * 0.7f * dist + up * 0.1f * dist; }
                        else { look = p + up * 0.2f * dist; pos = p + side * 0.55f * dist + up * 1.1f * dist - fwd * 0.2f * dist; }   // high: the spine's curve shows from above
                        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up));
                        if (snap) { Frame($"{name}_{k}"); k++; yield return null; }
                    }
                    d.creatures.soloId = -1;
                }

                // the frozen subject alone, held still, at a fixed jaw or spine bend: head close-up from the side, or from above
                System.Collections.IEnumerator Fixed(string name, bool top)
                {
                    d.creatures.soloId = subject;
                    for (int f = 0; f < 20; f++)
                    {
                        bool snap = f == 19;
                        d.rig.LookAt(target, 2.5f); d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(1f / 30f, 0f, false, snap);
                        if (d.creatures.DrawnBody(subject, out var bm, out var mouth))
                        {   // framed on the body as drawn (a standing animal's moveHeading isn't where it faces)
                            Vector3 p = bm.GetColumn(3), fwd = ((Vector3)bm.GetColumn(0)).normalized, up = ((Vector3)bm.GetColumn(1)).normalized,
                                    side = ((Vector3)bm.GetColumn(2)).normalized;
                            Vector3 pos, look;
                            if (top) { look = p + up * 0.15f * dist; pos = look + up * 1.5f * dist + side * 0.05f * dist; cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, fwd)); }
                            else { look = mouth - fwd * 0.08f * dist; pos = look + (side * 0.9f + fwd * 0.45f).normalized * 0.42f * dist + up * 0.04f * dist; cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up)); }
                        }
                        if (snap) { Frame(name); yield return null; }
                    }
                    d.creatures.soloId = -1;
                }

                System.Collections.IEnumerator All()
                {
                    d.idleLife = false;
                    foreach (float j in new[] { 0f, 20f, 40f })
                    {
                        d.creatures.jawForce = j;
                        var fx = Fixed($"jaw_{j:0}", false);
                        while (fx.MoveNext()) yield return null;
                    }
                    d.creatures.jawForce = -1f;
                    foreach (float b in new[] { -0.2f, 0f, 0.2f })
                    {
                        d.creatures.bendForce = b;
                        var fx = Fixed($"bend_{(b < 0 ? "m" : "p")}{Mathf.Abs(b) * 10:0}", true);
                        while (fx.MoveNext()) yield return null;
                    }
                    d.creatures.bendForce = 0f;
                    d.idleLife = true;
                    // a fight on demand: the subject attacks its nearest neighbour; stills every 0.12 s, wide enough for both
                    Matrix4x4 fb = Matrix4x4.identity; Vector3 fightA = Vector3.zero, fightB = Vector3.zero;
                    for (int f = 0; f < 30 + 16 * 4; f++)
                    {
                        int k = f - 30;
                        if (f == 25) d.creatures.forceBiteId = subject;          // the fight starts once the camera is set
                        bool snap = k >= 0 && k % 4 == 0;
                        d.rig.LookAt(target, 2.5f); d.rig.followId = -1; d.rig.cinematic = false;
                        d.Step(1f / 30f, 0f, false, snap);
                        if (f < 25) d.creatures.DrawnBody(subject, out fb, out _);
                        {   // side-on to the line between the two, held still once the fight is on
                            Vector3 p = fb.GetColumn(3), up = ((Vector3)fb.GetColumn(1)).normalized;
                            if (f == 29 && d.creatures.FightInfo(subject, out var at, out var tg)) { fightA = at; fightB = tg; }
                            Vector3 a0 = f >= 29 ? fightA : p, b0 = f >= 29 ? fightB : p + (Vector3)fb.GetColumn(0);
                            var line = b0 - a0; line -= up * Vector3.Dot(line, up);
                            var side = Vector3.Cross(up, line.sqrMagnitude > 1e-6f ? line.normalized : (Vector3)fb.GetColumn(0)).normalized;
                            var look = (a0 + b0) * 0.5f + up * 0.2f * dist;
                            var pos = look + side * 1.15f * dist + up * 0.35f * dist;
                            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up));
                        }
                        if (snap) { Frame($"fight_{k / 4:D2}"); yield return null; }
                    }
                    d.creatures.forceBiteId = -1;
                    if (EvoReplaySetup.Arg("-evoOnlyFixed") != null) yield break;
                    yield return null;                       // a clean frame first
                    d.creatures.idleRate = 20f;              // no long pauses: the stills catch the behaviour itself
                    for (int kind = 1; kind < Names.Length; kind++)
                    {
                        d.creatures.ResetPoses();
                        d.creatures.idleForce = kind;
                        d.creatures.soloId = kind >= 7 && kind <= 10 ? -1 : subject;     // the social ones show the others too
                        var it = Play(kind == 6 ? 4.5f : 3.2f, kind == 6 ? new[] { 1.5f, 3f, 4.4f } : new[] { 0.9f, 1.6f, 2.4f }, Names[kind]);
                        while (it.MoveNext()) yield return null;
                    }
                    d.creatures.idleForce = 0; d.creatures.idleRate = 1f; d.creatures.soloId = -1;
                    d.creatures.ResetPoses();
                    var fr = Play(24f, new[] { 3f, 6f, 9f, 12f, 15f, 18f, 21f, 24f - 0.05f }, "free");
                    while (fr.MoveNext()) yield return null;
                    // the spine walking and the jaw eating, the replay running
                    float t0 = d.tick;
                    var wk = Follow(x => x.moving && !x.flying && x.act == 0 && x.speed > 0.05f && d.creatures.LegPairs(x.species) >= 2 && !d.world.SpotAt(x, d.rig.target).wet, "walk", 8, 0.12f, false);
                    while (wk.MoveNext()) yield return null;
                    d.tick = t0;
                    var et = Follow(x => x.act == 1 && !x.flying && d.creatures.LegPairs(x.species) >= 1, "eat", 8, 0.18f, true);
                    while (et.MoveNext()) yield return null;
                }
                var all = All();
                void Tick()
                {
                    try { if (all.MoveNext()) return; Debug.Log("[IdleShots] done; " + d.creatures.BuildStats); }
                    catch (Exception e) { Debug.LogError($"[IdleShots] failed: {e}"); code = 1; }
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(code);
                }
                EditorApplication.update += Tick;
                return;                                      // the editor loop drives the stills from here
            }
            catch (Exception e)
            {
                Debug.LogError($"[IdleShots] failed: {e}");
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
