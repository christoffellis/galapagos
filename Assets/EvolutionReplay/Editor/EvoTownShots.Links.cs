using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using EvolutionReplay.Sim;
using TownKind = EvolutionReplay.EvoPossession.TownKind;
using TownThing = EvolutionReplay.EvoPossession.TownThing;

namespace EvolutionReplay.Editor
{
    /// <summary>What a village grows between its buildings (EvoNests.Links): each kind made to happen, checked and
    /// photographed. Alone with -townOnly links.</summary>
    public static partial class EvoTownShots
    {
        static bool photoAsIs;        // (the game's own camera has been put there: leave it)
        static void Photo(string name, Vector3 at, Vector3 off, float h, float look = 0.5f)
        {
            float cd = d.world.nests.closeDist; d.world.nests.closeDist = 80f; if (photoAsIs) { for (int i = 0; i < 2; i++) { Call("HomeVisuals"); d.Step(1f / 60f, 0f, true, i == 1); } } else { Settle(1); Settle(2); } bool pe = d.paper != null && d.paper.enabled; if (pe) d.paper.enabled = false; var w = d.world; var pos = cam.transform.position; var rot = cam.transform.rotation; var up = at.normalized; var c = at + off; c = c.normalized * (w.BaseR + Mathf.Max(w.WaterOrGroundP(c), w.HeightP(at)) + h); var to = up * (w.BaseR + w.HeightP(at) + look);
            cam.transform.SetPositionAndRotation(c, Quaternion.LookRotation(to - c, up)); var req = new RenderPipeline.StandardRequest { destination = rt }; if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false); var prev = RenderTexture.active; RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply(); RenderTexture.active = prev; File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(tex); cam.transform.SetPositionAndRotation(pos, rot); d.world.nests.closeDist = cd; if (pe) d.paper.enabled = true;
        }

        static void LinkSteps(Queue<Action> q)
        {
            Vector3 home = default, e = default, n = default; EvoNests nn = null; int had = 0;
            Vector3 On(Vector3 v) => v.normalized * (d.world.BaseR + d.world.HeightP(v)); Vector3 At(float an, float r) => On(home + (e * Mathf.Cos(an) + n * Mathf.Sin(an)) * r);
            void Lay(params Vector3[] l) { while (p.customPaths.Count > had) p.customPaths.RemoveAt(p.customPaths.Count - 1); if (l.Length > 1) p.customPaths.Add(new List<Vector3>(l)); p.wallVersion++; for (int i = 0; i < 4; i++) Settle(1); }      // (each draws once)
            q.Enqueue(() =>
            {
                ref var k = ref run.k; home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ)); EvoPlanet.Frame(home, out e, out n, out _); nn = d.world.nests; had = p.customPaths.Count; EvoNests.builtAtOnce = true; mouse = new Vector2(120, 120); p.townSel = default;
                for (int i = 0; i < 4; i++) Settle(1); Debug.Log($"[TW] links as it stands: {nn.linked}, {d.world.cover.memory.paths.Count} path pieces, {nn.linksMs:F0} ms and {nn.pathsMs:F0} ms"); Shot("40_links"); nn.linksMs = -1f; Settle(5); Ok(nn.linksMs < 0f, "nothing's made again while nothing moves");
            });
            q.Enqueue(() =>
            {   // two huts side by side, then far apart
                int was = nn.linked.lines, best = -1; var t = new TownThing(TownKind.Hut, 0); var g = p.TownGrab(run, t, true); Vector3 spot = default; float R = p.huts[0].magnitude;
                for (int j = 1; j < p.huts.Count && best < 0; j++) for (float r = 4.2f; r < 6.5f && best < 0; r += 0.4f) for (int i = 0; i < 24 && best < 0; i++) { EvoPlanet.Frame(p.huts[j], out var e2, out var n2, out _); float an = i * 0.2618f; var w = (p.huts[j] + (e2 * Mathf.Cos(an) + n2 * Mathf.Sin(an)) * r).normalized * R; if (p.TownWhyNot(run, t, w) != null) continue; p.TownMove(run, t, w); Settle(2); if (nn.linked.lines > 0 && nn.linked.seats > 0) { best = j; spot = w; } }
                Ok(best > 0, $"a hut set down by another: {nn.linked} (it was {was} lines)"); p.TownKeep(run, t, g); Settle(3);
                if (best > 0) { var mid = (p.huts[0] + p.huts[best]) * 0.5f; var ac = (p.huts[best] - p.huts[0]).normalized; var sd = Vector3.Cross(mid.normalized, ac); if (Vector3.Dot(sd, home - mid) < 0f) sd = -sd; Photo("41_neighbours", mid, sd * 7f, 2.4f, 0.8f); Photo("41_neighbours_b", mid, sd * -7f + ac * 2f, 2.6f, 0.8f); }
                p.TownUndo(run); Settle(1); Settle(1); Settle(1); Ok(nn.linked.lines == was, $"undone: {nn.linked}");
            });
            q.Enqueue(() =>
            {   // a path through the pen's fence, and away again
                if (!p.Walled(SimKernel.CAMP_PEN)) { Ok(false, "no pen to cross"); return; } var w = p.walls[SimKernel.CAMP_PEN]; var mid = Vector3.zero; foreach (var v in w) mid += v; mid = On(mid / w.Count); int g0 = nn.linked.gates, s = 0; float bl = 0f; for (int i = 0; i + 1 < w.Count; i++) if ((w[i + 1] - w[i]).magnitude > bl) { bl = (w[i + 1] - w[i]).magnitude; s = i; }
                var x = On((w[s] + w[s + 1]) * 0.5f); var o = (x - mid).normalized; Lay(On(x + o * 5f), On(x + o * 1.5f), On(x - o * 2f)); Ok(nn.linked.gates == g0 + 1, $"a path through the fence opens a gate ({g0} -> {nn.linked.gates})"); Photo("42_gate", x, o * 4.6f + Vector3.Cross(x.normalized, o) * 2f, 1.8f, 0.9f); Photo("42_gate_in", x, o * -4.6f + Vector3.Cross(x.normalized, o) * 1.5f, 1.8f, 0.9f); var mg = (w[w.Count - 1] + w[0]) * 0.5f; var mo = (On(mg) - mid).normalized; Photo("42_gate_main", On(mg), mo * 5.5f - Vector3.Cross(x.normalized, mo) * 2.5f, 1.9f, 0.9f); Lay(); Ok(nn.linked.gates == g0, "no path, no gate");
            });
            q.Enqueue(() =>
            {   // ..and through the windbreak: an open way
                if (!p.Walled(SimKernel.CAMP_WINDBREAK)) { Debug.Log("[TW] no windbreak here"); return; } var w = p.walls[SimKernel.CAMP_WINDBREAK]; int s = (w.Count - 1) / 2; var x = On(Vector3.Lerp(w[s], w[s + 1], 0.45f)); var al = Vector3.ProjectOnPlane(w[s + 1] - w[s], x.normalized).normalized; var o = Vector3.Cross(x.normalized, al); int g0 = nn.linked.gates;
                Lay(On(x + o * 4f), On(x + o * 1.2f), On(x - o * 4f)); Ok(nn.linked.gates == g0 + 1, $"a path through the windbreak leaves a way ({g0} -> {nn.linked.gates})"); Photo("42_arch", x, o * 5f + al * 1.8f, 1.8f, 0.9f); Lay();
            });
            q.Enqueue(() =>
            {   // over water: the narrowest there is near home
                bool found = false; Vector3 A = default, B = default; float bw = 9.5f; bool Wet(Vector3 v) => d.world.WaterOver(v, out _);
                for (float r = 6f; r < 38f; r += 1.5f) for (int i = 0; i < 60; i++) { var c = At(i * 0.10472f, r); if (!Wet(c)) continue; for (int a = 0; a < 6; a++) { float an = a * 0.5236f; var dr = e * Mathf.Cos(an) + n * Mathf.Sin(an); float f = 0f, b = 0f; while (f < 9f && Wet(On(c + dr * f))) f += 0.3f; while (b < 9f && Wet(On(c - dr * b))) b += 0.3f; if (f + b < bw && f + b > 0.8f) { Vector3 a1 = On(c + dr * (f + 2.5f)), b1 = On(c - dr * (b + 2.5f)); if (Wet(a1) || Wet(b1)) continue; bw = f + b; A = a1; B = b1; found = true; } } }
                if (!found) { Debug.Log("[TW] no water narrow enough near this home: the bridge isn't checked"); return; }
                Lay(A, B); Ok(nn.linked.bridges == 1, $"a path over {bw:F1} m of water has a bridge: {nn.linked}"); var mid = (A + B) * 0.5f; var al = (B - A).normalized; Photo("43_bridge", mid, Vector3.Cross(mid.normalized, al) * 5f + al * 4f, 2.2f, 0.4f); Lay();
            });
            q.Enqueue(() =>
            {   // up the steepest ground there is
                float bs = 0f; Vector3 A = default, B = default; for (float r = 8f; r < 26f; r += 1.5f) for (int i = 0; i < 60; i++) for (int a = 0; a < 6; a++) { var c = At(i * 0.10472f, r); float an = a * 0.5236f; var dr = e * Mathf.Cos(an) + n * Mathf.Sin(an); Vector3 x = On(c + dr * 2.5f), y = On(c - dr * 2.5f); if (d.world.SpotAt(x).wet || d.world.SpotAt(y).wet || d.world.SpotAt(c).wet) continue; float sl = Mathf.Abs(x.magnitude - y.magnitude) / 5f; if (sl > bs && sl < 0.8f) { bs = sl; A = x; B = y; } }
                int s0 = nn.linked.steps; Lay(A, B); Debug.Log($"[TW] {d.world.cover.memory.paths.Count} path pieces"); Ok(bs < 0.3f || nn.linked.steps > s0, $"a path up a slope of {bs:F2} has steps ({s0} -> {nn.linked.steps})"); if (A.magnitude > B.magnitude) (A, B) = (B, A); Photo("44_steps", (A + B) * 0.5f, (A - B).normalized * 5f + Vector3.Cross(A.normalized, (A - B).normalized) * 2f, 2f, 0.2f); Lay();
            });
            q.Enqueue(() =>
            {   // one that stops short of a hut goes on to its door
                var door = On(p.DoorSpot(run, 0)); var o = Vector3.ProjectOnPlane(door - p.huts[0], door.normalized).normalized; Lay(On(door + o * 9f), On(door + o * 5f), On(door + o * 2.4f)); float near = 9f; int ends = 0; foreach (var (x, y, _) in d.world.cover.memory.paths) { near = Mathf.Min(near, (On(y) - door).magnitude); if ((On(y) - door).magnitude < 0.4f) ends++; }
                Ok(ends == 1, $"your path is the one way to the door ({ends} end there, {near:F2} m off)"); Photo("45_to_door", door, o * 7f + Vector3.Cross(door.normalized, o) * 3f, 3f); Lay(); Shot("46_links_after"); Debug.Log($"[TW] links made in {nn.linksMs:F0} ms and {nn.pathsMs:F0} ms");
            });
        }
    }
}
