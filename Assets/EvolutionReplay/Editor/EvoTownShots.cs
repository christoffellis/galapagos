using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using EvolutionReplay.Sim;
using TownKind = EvolutionReplay.EvoPossession.TownKind;
using TownThing = EvolutionReplay.EvoPossession.TownThing;
using TownTool = EvolutionReplay.EvoPossession.TownTool;

namespace EvolutionReplay.Editor
{
    /// <summary>Editing the village from above, driven as a player would (EvoCampShots -evoReview -evoOnly town): checks that
    /// each edit lands and undoes, and stills of the view with its panel. "[TW] ok" / "[TW] FAIL" lines in the log.</summary>
    static partial class EvoTownShots
    {
        const BindingFlags NP = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static EvoReplayDirector d; static SimRun run; static EvoPossession p; static Camera cam; static RenderTexture rt; static string outDir; static int W, H, fails;
        static object Call(string m, params object[] a) => typeof(EvoReplayDirector).GetMethod(m, NP).Invoke(d, a);
        static object Get(string f) => typeof(EvoReplayDirector).GetField(f, NP).GetValue(d);
        static void Set(string f, object v) => typeof(EvoReplayDirector).GetField(f, NP).SetValue(d, v);
        static void Ok(bool ok, string what) { if (!ok) fails++; Debug.Log($"[TW] {(ok ? "ok" : "FAIL")} {what}"); }

        static Vector2 mouse;
        static void Drive(Vector2 at, bool down, bool held, bool up, float wheel = 0f, bool shift = false, bool rd = false, bool ru = false)
        { mouse = at; typeof(EvoReplayDirector).GetMethod("TownDrive", NP).Invoke(d, new object[] { at, down, held, up, wheel, shift, rd, ru }); }
        static Vector2 Scr(Vector3 w) { var n = (Vector3)Call("NodeWorld", w); var s = cam.WorldToScreenPoint(n); return s; }
        static void Hover(Vector2 a) => Drive(a, false, false, false);
        static void Press(Vector2 a) => Drive(a, true, true, false);
        static void Drag(Vector2 a, Vector2 b) { for (int i = 1; i <= 8; i++) Drive(Vector2.Lerp(a, b, i / 8f), false, true, false); }
        static void Release(Vector2 a) => Drive(a, false, false, true);
        static void Click(Vector2 a) { Hover(a); Press(a); Release(a); }
        static void Right(Vector2 a) { Drive(a, false, false, false, 0f, false, true); Drive(a, false, false, false, 0f, false, false, true); }

        static void Settle(int n = 30)
        {
            // (the marks only once: everything drawn before a still lands in it)
            for (int i = 0; i < n; i++) { Call("HomeVisuals"); Call(p.shaping >= 0 && (bool)Get("shapeView") ? "ShapeCamera" : "TownCamera"); d.Step(1f / 60f, 0f, true, i == n - 1); }
        }

        static void Shot(string name)
        {
            if (name != "6_put_back") Set("townSaidAt", -100f);
            Settle(); Hold(); Call("TownFrame");
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
            Gui(EventType.Repaint);
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[TW] shot {name}");
        }
        static void Hold() { if (p.shaping >= 0) { SDrive(mouse, false, Get("shapeDo").ToString() != "None", false); return; } if (Get("townDo").ToString() is "Move" or "Turn" or "Node") Drive(mouse, false, true, false); else Hover(mouse); }

        /// <summary>The view's OnGUI, for a repaint or a click at the pointer.</summary>
        static void Gui(EventType type)
        {
            var gu = typeof(GUIUtility); const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic;
            var begin = gu.GetMethod("BeginGUI", S); var end = gu.GetMethod("EndGUI", S);
            var prev = RenderTexture.active; RenderTexture.active = rt; GL.PushMatrix();
            try
            {
                var stT = gu.Assembly.GetType("UnityEngine.ObjectGUIState"); var bc = gu.GetMethod("BeginContainer", S);
                if (bc != null && stT != null) bc.Invoke(null, new[] { guiState ??= Activator.CreateInstance(stT, true) });
                begin.Invoke(null, new object[] { 0, Activator.CreateInstance(begin.GetParameters()[1].ParameterType), 0 });
                Event.current = new Event { type = type, button = 0, clickCount = 1, mousePosition = new Vector2(mouse.x, H - mouse.y) };
                GL.LoadPixelMatrix(0, W, H, 0); GUI.matrix = Matrix4x4.identity;
                GL.sRGBWrite = false;                             // (as the screen takes it)
                EvoUI.Init(); GUI.BeginClip(new Rect(0, 0, W, H)); try { Call("TownGUI"); } finally { GUI.EndClip(); }
            }
            catch (Exception e) { fails++; Debug.LogWarning("[TW] FAIL GUI: " + (e.InnerException ?? e)); }
            finally
            {
                try { end.Invoke(null, new object[] { 0 }); } catch { }
                GL.PopMatrix(); RenderTexture.active = prev;
            }
        }
        static object guiState;
        // shaping a hut (EvoReplayDirector.Design)
        static void SDrive(Vector2 at, bool down, bool held, bool up) { mouse = at; Call("ShapeDrive", at, down, held, up, false); }
        static Vector2 SAt(Vector3 v) => cam.WorldToScreenPoint(d.world.nests.HutPlace(p.shaping).MultiplyPoint3x4(v));
        static void SDrag(Vector2 a, Vector2 b, bool drop = true) { SDrive(a, false, false, false); SDrive(a, true, true, false); for (int i = 1; i <= 8; i++) { SDrive(Vector2.Lerp(a, b, i / 8f), false, true, false); Call("HomeVisuals"); } if (drop) SDrive(b, false, false, true); }
        static Vector3 Knob(string k) { var t = typeof(EvoReplayDirector).GetNestedType("ShapeDo", NP); return (Vector3)typeof(EvoReplayDirector).GetMethod("ShapeKnob", BindingFlags.Static | NP).Invoke(null, new object[] { p.Shape, (int)Get("shapeSel"), Enum.Parse(t, k) }); }
        static void Click3(Vector2 a) { SDrive(a, false, false, false); SDrive(a, true, true, false); SDrive(a, false, false, true); }
        /// <summary>A shape taken from the panel with a press, and set down with a click at a point of the building.</summary>
        static void Take(int i) { float s = (float)Get("townS"); var r = (Rect)Get("townPanel"); mouse = new Vector2(r.xMax - (288 - 16 - (i % 3) * 87.3f - 40f) * s, H - (r.y + (162 + (i / 3) * 62f + 28f) * s)); Set("townPushed", (Vector2?)new Vector2(mouse.x, H - mouse.y)); Gui(EventType.Repaint); Set("townPushed", null); SDrive(mouse, false, false, true); }
        static void Carry(int i, Vector3 to) { Set("shapeSel", -1); Take(i); SDrive(SAt(to), false, false, false); }
        static void Place(int i, Vector3 to) { Carry(i, to); Click3(SAt(to)); if (Get("shapeDo").ToString() == "Place") Call("ShapePutBack"); Settle(2); }
        static Vector3 TopOf(int i) { var q = p.Shape.pieces[i]; return new Vector3(q.x, q.y, p.Shape.Z(i) + q.h); }
        /// <summary>The + on shape `on` (-1: on the ground), and one of the shapes in the ring it opens.</summary>
        static bool Plus(int on, PieceKind k, string shot = null)
        {
            var l = (System.Collections.IEnumerable)Call("PlusSpots", p.Shape); foreach (var o in l)
            {
                if ((int)o.GetType().GetField("on").GetValue(o) != on) continue; Click3(SAt((Vector3)o.GetType().GetField("at").GetValue(o))); if (!(bool)Get("ringOn")) return false;
                foreach (var (kk, g) in (List<(PieceKind, Vector2)>)Call("RingSpots", d.world.nests.HutPlace(p.shaping), p.Shape)) if (kk == k) { float s = (float)Get("townS"); var a = new Vector2(g.x * s, H - g.y * s); SDrive(a, false, false, false); if (shot != null) Shot(shot); Click3(a); return true; }
            }
            return false;
        }
        /// <summary>A click on the panel, at a point given from its top right corner (the panel's units).</summary>
        static void PanelClick(float fromRight, float fromTop)
        {
            float s = (float)Get("townS"); var r = (Rect)Get("townPanel");
            mouse = new Vector2(r.xMax - fromRight * s, H - (r.y + fromTop * s));
            Set("townClick", (Vector2?)new Vector2(mouse.x, H - mouse.y)); Gui(EventType.Repaint); Set("townClick", null);
        }

        /// <summary>The most a thing's foot hangs over the ground (m), going round it: of its low vertices, sector by sector,
        /// how far the lowest is above the ground under it. And the way round it that is.</summary>
        static float Hang(Mesh mesh, in Matrix4x4 m, float low, out Vector3 where)
        {
            const int N = 8; var least = new float[N]; var at = new Vector3[N]; for (int i = 0; i < N; i++) least[i] = 9f; where = default; var w = d.world; float sc = m.GetColumn(1).magnitude; float far = 0f; var vs = mesh.vertices;
            foreach (var v in vs) if (v.y * sc < low) far = Mathf.Max(far, new Vector2(v.x, v.z).magnitude);
            foreach (var v in vs)
            {
                if (v.y * sc > low || new Vector2(v.x, v.z).magnitude < far * 0.35f) continue; var p = m.MultiplyPoint3x4(v); float over = p.magnitude - w.BaseR - w.HeightP(p); int s = Mathf.Clamp((int)((Mathf.Atan2(v.z, v.x) / 6.28319f + 0.5f) * N), 0, N - 1); if (over < least[s]) { least[s] = over; at[s] = p; }
            }
            float most = -9f; for (int i = 0; i < N; i++) if (least[i] < 8f && least[i] > most) { most = least[i]; where = at[i]; } return most;
        }
        /// <summary>..and a tree's: the highest any of the bottom ring of its trunk stands over the ground.</summary>
        static float TrunkHang(Mesh mesh, in Matrix4x4 m, out Vector3 where, out int ring)
        {
            var vs = mesh.vertices; var w = d.world; float lo = 1e9f; foreach (var v in vs) lo = Mathf.Min(lo, v.y); float sc = m.GetColumn(1).magnitude, most = -9f; where = default; ring = 0;
            foreach (var v in vs) if ((v.y - lo) * sc < 0.004f) { ring++; var p = m.MultiplyPoint3x4(v); float over = p.magnitude - w.BaseR - w.HeightP(p); if (over > most) { most = over; where = p; } } return most;
        }
        static void Footings(string what)
        {
            var bt = (Dictionary<Mesh, List<Matrix4x4>>)typeof(EvoNests).GetField("batch", NP).GetValue(d.world.nests); var seen = new SortedDictionary<string, (int n, float most, int over)>();
            void Put(string nm, float h) { seen.TryGetValue(nm, out var e); if (e.n == 0) e.most = -9f; seen[nm] = (e.n + 1, Mathf.Max(e.most, h), e.over + (h > 0.04f ? 1 : 0)); }
            foreach (var kv in bt) foreach (var m in kv.Value) if (kv.Key.isReadable && kv.Key.bounds.size.magnitude > 0.8f) Put(kv.Key.name, Hang(kv.Key, m, 0.3f, out _));
            foreach (var e in seen) Debug.Log($"[FT] {what} {e.Key}: {e.Value.n}, hangs {e.Value.most:F2} m at most, {e.Value.over} over 4 cm");
            EvoPlants.footing = new List<(Mesh, Matrix4x4)>(); Settle(1); var l = EvoPlants.footing; EvoPlants.footing = null; var hs = new List<float>(); int few = 0; (float h, Vector3 at) worst = (-9f, default); foreach (var (mesh, m) in l) { if (mesh == null || !mesh.isReadable) continue; float h = TrunkHang(mesh, m, out var at, out int ring); if (h > 0.04f) Debug.Log($"[FT] {mesh.name}: {h:F2} m up, {ring} points"); if (ring < 4) { few++; continue; } hs.Add(h); if (h > worst.h) worst = (h, at); }
            hs.Sort(); if (hs.Count > 0) Debug.Log($"[FT] {what} trees: {hs.Count} of {l.Count}, hang {hs[hs.Count / 2]:F2} m median, {hs[hs.Count * 9 / 10]:F2} m at 90%, {hs[hs.Count - 1]:F2} m at most; {hs.FindAll(h => h > 0.04f).Count} over 4 cm; {few} with no trunk of their own"); Ok(hs.Count > few && hs[hs.Count - 1] <= 0.04f, "every tree's foot is in the ground"); foreach (var e in seen) if (e.Key.StartsWith("Built")) Ok(e.Value.most <= 0.04f, $"{e.Key} meets the ground all round");
            if (hs.Count > 0)
            {   // the worst one's foot, from close by
                var up = worst.at.normalized; var pos = cam.transform.position; var rot = cam.transform.rotation; (Mesh mesh, Matrix4x4 m) near = l[0]; float steep = -1f; foreach (var q in l)
                {   // (a thick trunk on the steepest ground)
                    TrunkHang(q.mesh, q.m, out _, out _); var c0 = (Vector3)q.m.GetColumn(3); float wide = 0f, hi = -9f, lo2 = 9f; Vector3 low = default; float y0 = 1e9f; foreach (var v in q.mesh.vertices) y0 = Mathf.Min(y0, v.y); foreach (var v in q.mesh.vertices) if (v.y - y0 < 0.004f) { var w = q.m.MultiplyPoint3x4(v); wide = Mathf.Max(wide, Vector3.ProjectOnPlane(w - c0, c0.normalized).magnitude); float g = d.world.HeightP(w); hi = Mathf.Max(hi, g); if (g < lo2) { lo2 = g; low = w; } }
                    if (wide is > 0.3f and < 1.2f && hi - lo2 > steep && hi - lo2 < wide * 1.6f) { steep = hi - lo2; near = q; worst.at = low; up = c0.normalized; }
                }
                Debug.Log($"[FT] the photo: ground falls {steep:F2} m across the trunk");
                var foot = (Vector3)near.m.GetColumn(3); var side = Vector3.ProjectOnPlane(worst.at - foot, up).normalized; cam.transform.position = worst.at + Vector3.Cross(up, side) * 3.4f + side * 1.2f; cam.transform.position = cam.transform.position.normalized * (d.world.BaseR + d.world.HeightP(cam.transform.position) + 0.9f); cam.transform.rotation = Quaternion.LookRotation(foot + up * 0.35f - cam.transform.position, up);
                var req = new RenderPipeline.StandardRequest { destination = rt }; if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false); var prev = RenderTexture.active; RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false); tex.Apply(); RenderTexture.active = prev; File.WriteAllBytes(Path.Combine(outDir, "36_tree_foot.png"), tex.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(tex); cam.transform.SetPositionAndRotation(pos, rot);
            }
        }

        public static void Queue(EvoReplayDirector dir, SimRun r, EvoPossession poss, Camera c, RenderTexture target, string o, Queue<Action> q)
        {
            bool only = Array.IndexOf(Environment.GetCommandLineArgs(), "-townOnly") >= 0;      // (the shaping of huts alone)
            d = dir; run = r; p = poss; cam = c; rt = target; outDir = o; W = rt.width; H = rt.height; fails = 0;
            Vector3 home = default, was = default; Vector2 a = default, b = default; int hut = 0;
            TownThing T(TownKind k, int i = 0) => new TownThing(k, i);
            // a free spot for a thing, some way round the home, by what the view itself allows
            Vector3 Free(TownThing t, float near, float far, bool ok = true)
            {
                var at = p.TownAt(run, t); float R = at.magnitude; EvoPlanet.Frame(home, out var e, out var n, out _);
                for (float rad = near; rad <= far; rad += 0.7f) for (int i = 0; i < 40; i++)
                {
                    float an = i * 9f * Mathf.Deg2Rad; var w = (home + (e * Mathf.Cos(an) + n * Mathf.Sin(an)) * rad).normalized * R;
                    if ((w - at).magnitude < 4f || Scr(w).x > W - 330 || Scr(w).x < 60 || Scr(w).y < 90 || Scr(w).y > H - 60) continue;
                    if ((p.TownWhyNot(run, t, w) == null) == ok && (p.TownWhyNot(run, t, (w + e * 0.3f).normalized * R) == null) == ok && (p.TownWhyNot(run, t, (w - e * 0.3f).normalized * R) == null) == ok) return w;
                }
                Debug.Log("[TW] no free spot for " + p.TownName(t)); return at;
            }
            double Sim(int k, int off) => run.k.campPts[off + k];
            q.Enqueue(() =>
            {
                ref var k = ref run.k; home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
                d.lighting.fullSun = false; d.SetCloudFade(0.2f); Set("liveView", true); d.rig.LookAt(home, 24f); d.rig.pitch = 40f; d.rig.yaw = 20f;
                for (int i = 0; i < 20; i++) { Call("HomeVisuals"); d.Step(1f / 60f, 0f, true, false); }
                p.OpenTown(run); Call("TownFrame"); Set("townAt", -10f); Set("townPaper", 1f); mouse = new Vector2(300, 100);
                Ok(p.Planning && (bool)Get("townView"), "the view opens"); Settle(40); Call("TownFrameAll"); Shot("_warm");
            });
            var args = Environment.GetCommandLineArgs(); int oa = Array.IndexOf(args, "-townOnly"); if (only && oa + 1 < args.Length && args[oa + 1] is "links" or "water" or "fish") { if (args[oa + 1] == "links") LinkSteps(q); else WaterSteps(q); q.Enqueue(() => Debug.Log($"[TW] DONE {fails} fails")); return; }
            if (!only) {
            q.Enqueue(() => { mouse = new Vector2(120, 120); Shot("1_open"); });
            q.Enqueue(() =>
            {
                // hover, pick, drag a hut to a free spot, undo and redo
                hut = 0; Hover(Scr(p.huts[hut])); Ok(((TownThing)Get("townHover")).Equals(T(TownKind.Hut, hut)), "hover finds the hut: " + ((TownThing)Get("townHover")).kind); Shot("2_hover");
            });
            q.Enqueue(() =>
            {
                Click(Scr(p.huts[hut])); Ok(p.townSel.Equals(T(TownKind.Hut, hut)), "a click picks it"); mouse = Scr(p.huts[hut]) + new Vector2(120, 60); Shot("3_selected");
            });
            q.Enqueue(() =>
            {
                was = p.huts[hut]; var to = Free(T(TownKind.Hut, hut), 7f, 16f); var f0 = p.FrontOf(run, p.townSel);
                a = Scr(was); b = Scr(to); Hover(a); Press(a); Drag(a, b); Shot("4_dragging");
                Release(b); Ok((p.huts[hut] - to).magnitude < 0.6f, $"dropped where it was let go ({(p.huts[hut] - to).magnitude:F2} m off)");
                Ok(Mathf.Abs(p.TownTurnedBy(run, T(TownKind.Hut, hut))) < 0.5f, "it still faces home");
                var s = EvoPlanet.ToSim(p.huts[hut]); Ok(Math.Abs(run.k.campPts[SimKernel.HUT_AT + hut * 3] - s.x) < 1e-3, "the sim has its new place");
                p.TownUndo(run); Ok((p.huts[hut] - was).magnitude < 0.01f, "undo"); p.TownRedo(run); Ok((p.huts[hut] - to).magnitude < 0.6f, "redo");
            });
            q.Enqueue(() =>
            {
                was = p.huts[hut]; a = Scr(was); b = Scr(p.hearthAt); Hover(a); Press(a); Drag(a, b); Shot("5_blocked");
            });
            q.Enqueue(() =>
            {
                Release(b); Ok((p.huts[hut] - was).magnitude < 0.01f, "a drop on the hearth goes back"); Shot("6_put_back");
            });
            q.Enqueue(() =>
            {   // the handle
                Set("townSaidAt", -100f); Click(Scr(p.huts[hut])); var th = p.townSel; var f0 = p.FrontOf(run, th); var at = p.huts[hut]; var up = at.normalized;
                a = cam.WorldToScreenPoint((Vector3)Call("TownKnob", th)); Hover(a); Ok((bool)Get("townKnobHot"), "the handle is under the pointer"); Press(a);
                var w = at + Quaternion.AngleAxis(74f, up) * f0 * 4f; for (int i = 1; i < 9; i++) Drive(Scr(at + Quaternion.AngleAxis(74f * i / 8f, up) * f0 * 4f), false, true, false); Shot("7_turning"); Release(Scr(w));
                float turned = Vector3.SignedAngle(f0, p.FrontOf(run, th), up); Ok(Mathf.Abs(turned - 75f) < 1f, $"turned in steps ({turned:F1})");
                Call("TownTurnBy", 15f); Ok(Mathf.Abs(Vector3.SignedAngle(f0, p.FrontOf(run, th), up) - 90f) < 1f, "R turns 15 more");
                p.TownReset(run, th); Ok(Mathf.Abs(p.TownTurnedBy(run, th)) < 0.5f, "lined up with home"); p.TownUndo(run); Ok(Mathf.Abs(p.TownTurnedBy(run, th)) > 5f, "and undone");
            });
            q.Enqueue(() =>
            {   // every kind: a turn, and a move to a free spot; stores go along; everything undoes
                var list = new List<TownThing>(); p.TownThings(list); object before = p.TownNow();
                foreach (var t in list)
                {
                    if (EvoPossession.TownTurns(t)) { var f0 = p.FrontOf(run, t); int n0 = p.TownEdits; bool did = p.TownTurnStep(run, t, 45f); float an = Vector3.SignedAngle(f0, p.FrontOf(run, t), p.TownAt(run, t).normalized); Ok(!did || Mathf.Abs(an - 45f) < 1.5f, $"turn {p.TownName(t)}: {an:F1}{(did ? "" : " (refused)")}"); if (did) p.TownUndo(run); Ok(Vector3.Angle(f0, p.FrontOf(run, t)) < 0.1f, $"  undone, {p.TownEdits - n0} left over"); }
                    if (!EvoPossession.TownMoves(t)) continue;
                    var at = p.TownAt(run, t); var (mn, mx) = p.TownReach(t); var to = Free(t, Mathf.Max(3f, mn + 0.5f), Mathf.Min(mx - 0.5f, 22f));
                    if ((to - at).sqrMagnitude < 0.01f) continue;
                    var g = p.TownGrab(run, t); p.TownMove(run, t, to); string no = p.TownDrop(run, t, g); Ok(no == null && (p.TownAt(run, t) - to).magnitude < 0.01f, $"move {p.TownName(t)}: {no ?? "stands"}");
                    p.TownUndo(run); Ok((p.TownAt(run, t) - at).magnitude < 0.01f, "  undone");
                }
                // the food goes with the larder
                double In(Vector3 c) { var s = EvoPlanet.ToSim(c); double f = 0; for (int i = 0; i < SimKernel.NSTORE; i++) if (run.k.storeFood[i] > 0 && SimPlanet.Dist3(run.k.storePos[i * 3], run.k.storePos[i * 3 + 1], run.k.storePos[i * 3 + 2], s.x, s.y, s.z) < 3.0) f += run.k.storeFood[i]; return f; }
                double had = In(p.larderAt); var L = T(TownKind.Larder); var gg = p.TownGrab(run, L); p.TownMove(run, L, Free(L, 7f, 13f)); p.TownDrop(run, L, gg); Ok(Math.Abs(In(p.larderAt) - had) < 1.0, $"the larder's food moved with it ({had:F0} -> {In(p.larderAt):F0})"); p.TownUndo(run); Ok(Math.Abs(In(p.larderAt) - had) < 1.0, "  and back");
            });
            q.Enqueue(() =>
            {   // the panel's own buttons
                p.townSel = T(TownKind.Midden); mouse = new Vector2(120, 120); Shot("8_midden");
                p.townSel = T(TownKind.Hut, hut); var f0 = p.FrontOf(run, p.townSel); Settle(2); PanelClick(16 + 20, 60 + 144 + 28 + 19); float an = Vector3.SignedAngle(f0, p.FrontOf(run, p.townSel), p.huts[hut].normalized); Ok(Mathf.Abs(an - 15f) < 1f, $"the panel's turn button ({an:F0})");
                PanelClick(288 - 16 - 130, 60 + 34); Ok(p.townTool == TownTool.Path, "the panel's path tool: " + p.townTool);
            });
            q.Enqueue(() =>
            {   // a path
                p.TownPick(run, TownTool.Path); EvoPlanet.Frame(home, out var e, out var n, out _); int had = p.customPaths.Count;
                for (int i = 0; i < 5; i++) Click(new Vector2(W * (0.47f + 0.05f * i), H * (0.13f + 0.018f * i * i)));
                Ok(p.wallDraft.Count >= 3, $"{p.wallDraft.Count} points set"); mouse = new Vector2(W * 0.69f, H * 0.21f); Shot("9_path");
                int np = p.wallDraft.Count; p.TownUndo(run); Ok(p.wallDraft.Count == np - 1, "undo takes the last back"); p.TownRedo(run); p.TownFinish(run); Ok(p.customPaths.Count == had + 1 && p.townTool == TownTool.Path, "the path's laid");
            });
            q.Enqueue(() =>
            {   // torches
                p.TownPick(run, TownTool.Torch); int n0 = p.wallDraft.Count; p.torchColorPick = 0; var spot = Free(T(TownKind.Hut, 0), 9f, 14f); Click(Scr(spot)); Ok(p.wallDraft.Count == n0 + 1, "a torch stood"); mouse = Scr(p.wallDraft[p.wallDraft.Count - 1]); Shot("10_torches");
                Right(mouse); Ok(p.wallDraft.Count == n0, "a right click takes it away"); p.TownUndo(run); p.TownPick(run, TownTool.Arrange); Ok(p.torches.Count == n0 + 1 && run.k.torchN == n0 + 1, "kept, and the sim has them");
            });
            }
            q.Enqueue(() =>
            {   // a hut shaped by hand: opened, only looked at, and shut
                HutDesignStore.pathOverride = Path.Combine(outDir, "buildings.json"); File.Delete(HutDesignStore.pathOverride);
                p.townSel = T(TownKind.Hut, hut); Settle(2); PanelClick(288 - 16 - 60, 60 + 144 + 28 + 112 + 21); Ok(p.shaping == hut, "the Shape button"); Call("TownFrame"); Ok((bool)Get("shapeView"), "the shaping view");
                p.ShapeClose(run); Call("TownFrame"); Ok(p.DesignOf(hut) == null && !(bool)Get("shapeView"), "only looked at: left as it was");
                Call("ShapeEnter", hut); Call("TownFrame"); Set("shapeAt", -10f); Settle(60); mouse = new Vector2(120, 120); Shot("20_shape_open"); Debug.Log($"[TW] {p.Shape.name}: {p.Shape.Count} shapes, made in {d.world.nests.builtMs:F0} ms");
            });
            q.Enqueue(() =>
            {   // from nothing: a box, its handles, a roof on it
                p.ShapeTo(new HutDesign { name = "Empty" }); Settle(3); mouse = new Vector2(120, 120); Shot("21_empty"); Carry(0, new Vector3(0.1f, 0f, 0f)); Ok(p.Shape.Count == 1 && Get("shapeDo").ToString() == "Place", "the box in hand stands under the pointer"); Shot("21_in_hand"); int eb = p.TownEdits; Click3(mouse); Ok(p.TownEdits == eb + 1, "set down, one step"); Settle(3); Ok(p.Shape.Count == 1 && p.Shape.pieces[0].door, "a box, with a door"); Settle(5);
                float w0 = p.Shape.pieces[0].w; int e0 = p.TownEdits; var k = Knob("Wide"); SDrag(SAt(k), SAt(k + (k - new Vector3(p.Shape.pieces[0].x, p.Shape.pieces[0].y, k.z)).normalized * 0.4f)); Ok(p.Shape.pieces[0].w > w0 + 0.3f, $"wider by its handle ({w0:F2} -> {p.Shape.pieces[0].w:F2})"); Ok(p.TownEdits == e0 + 1, "one step");
                p.ShapeUndo(run); Ok(Mathf.Abs(p.Shape.pieces[0].w - w0) < 0.001f, "undone"); p.ShapeRedo(run); Ok(p.Shape.pieces[0].w > w0 + 0.3f, "redone"); Settle(3);
                float h0 = p.Shape.pieces[0].h; k = Knob("Tall"); SDrag(SAt(k), SAt(k + Vector3.forward * 0.3f)); Ok(p.Shape.pieces[0].h > h0 + 0.2f, $"taller ({h0:F2} -> {p.Shape.pieces[0].h:F2})"); Settle(3);
                k = Knob("Turn"); var c0 = new Vector3(p.Shape.pieces[0].x, p.Shape.pieces[0].y, k.z); SDrag(SAt(k), SAt(c0 + Quaternion.AngleAxis(30f, Vector3.forward) * (k - c0))); Ok(Mathf.Abs(Mathf.DeltaAngle(p.Shape.pieces[0].turn, 30f)) < 1f, $"turned ({p.Shape.pieces[0].turn:F0})"); p.ShapeUndo(run); Settle(3);
                Set("shapeSel", -1); mouse = new Vector2(120, 120); Shot("22_plus"); Ok(Plus(0, PieceKind.Gable, "22_ring"), "the + on the box opens the ring"); Ok(p.Shape.Count == 2 && p.Shape.Z(1) > 0.5f, "a gable goes on top"); mouse = new Vector2(120, 120); Shot("22_box_gable");
            });
            q.Enqueue(() =>
            {   // moving: a click picks what's under it; dragged off, it comes down to the ground; never past the edge
                Set("shapeSel", -1); var top = new Vector3(p.Shape.pieces[1].x, p.Shape.pieces[1].y, p.Shape.Z(1) + p.Shape.pieces[1].h * 0.55f); var s0 = SAt(top); SDrive(s0, false, false, false); SDrive(s0, true, true, false); SDrive(s0, false, false, true); Ok((int)Get("shapeSel") == 1, $"a click picks the roof ({(int)Get("shapeSel")})");
                Set("shapeSel", -1); Ok(Plus(-1, PieceKind.Dome), "the + on the ground"); int dm = p.Shape.Count - 1; Debug.Log($"[TW] dome at z {p.Shape.Z(dm):F2}"); Settle(3); Shot("23_dome"); Ok(p.Shape.Count == 3, "a dome");
                var at = new Vector3(p.Shape.pieces[dm].x, p.Shape.pieces[dm].y, p.Shape.Z(dm) + p.Shape.pieces[dm].h * 0.5f); SDrag(SAt(at), SAt(at + new Vector3(9f, 2f, 0f)), false); Shot("24_dragging"); SDrive(mouse, false, false, true); bool inside = true; foreach (var q0 in p.Shape.pieces) inside &= new Vector2(q0.x, q0.y).magnitude <= HutDesign.Reach + 0.01f; Ok(inside, "never past the edge");
            });
            q.Enqueue(() =>
            {   // two levels at most, by the panel and by dragging; so many shapes at most
                p.ShapeTo(new HutDesign { name = "Empty" }); Set("shapeSel", -1); Place(0, default); Place(0, TopOf(0)); var d2 = p.Shape; Ok(d2.Count == 2 && d2.Z(1) > 0.5f, "a box on a box"); Settle(3); int nn2 = p.Shape.Count; Place(0, TopOf(1)); Ok(p.Shape.Count == nn2, "a third level is refused"); bool two = true; float tall = 0f; for (int i = 0; i < p.Shape.Count; i++) { two &= p.Shape.Storey(i) <= HutDesign.Levels; tall = Mathf.Max(tall, p.Shape.Top); } Ok(two && tall <= HutDesign.Tallest + 0.01f, $"a third box isn't a third level ({p.Shape.Count} shapes, {tall:F1} m, {Get("townSaid")})"); mouse = new Vector2(120, 120); Shot("25_two_levels");
                for (int i = 0; i < 20; i++) { float an = i * 2.4f; Place(i % 9, i == 0 ? TopOf(1) : new Vector3(Mathf.Cos(an) * 1.7f, Mathf.Sin(an) * 1.7f, 0f)); } bool ok = true; for (int i = 0; i < p.Shape.Count; i++) ok &= p.Shape.Storey(i) <= HutDesign.Levels; Ok(p.Shape.Count <= HutDesign.Most && ok && p.Shape.Top <= HutDesign.Tallest + 0.01f, $"{p.Shape.Count} shapes at most, {p.Shape.Top:F1} m"); Settle(3); Shot("26_full");
            });
            q.Enqueue(() =>
            {   // the bases, one picked and changed; saved, and offered again
                Set("shapeSel", -1); PanelClick(150, 58 + 21); Ok((bool)Get("basePop"), "the bases open"); mouse = new Vector2(120, 120); Shot("27_bases");
                Set("basePop", true); PanelClick(288 + 10 + 12 + 88 * 0.5f + 94 * 0f, 58 - 8 + 12 + 94 * 1 + 40); Ok(p.Shape.name == HutDesign.BaseNames[6] && !(bool)Get("basePop"), "the tower: " + p.Shape.name); Settle(4); Shot("28_tower");
                string no = HutDesignStore.Keep(p.Shape); Ok(no == null && HutDesignStore.All.Count == 1 && File.Exists(HutDesignStore.pathOverride) && HutDesignStore.All[0].Key == p.Shape.Key, "saved: " + no); Ok(HutDesignStore.Keep(p.Shape) != null, "not twice");
                var o = new Net.NetWriter(); HutDesign.Write(o, p.Shape); HutDesign.Write(o, null); HutDesign.Write(o, new HutDesign()); var rd = new Net.NetReader(o.ToArray()); var b1 = HutDesign.Read(rd); Ok(b1 != null && b1.Key == p.Shape.Key && HutDesign.Read(rd) == null && HutDesign.Read(rd) == null, "over the network and back");
            });
            q.Enqueue(() =>
            {   // a slider, a door's side, the other bases
                Set("shapeSel", 0); Settle(2); mouse = new Vector2(120, 120); Shot("29_piece");
                p.ShapeTo(HutDesign.Base(0, d.world.nests.HutCulture(hut))); Settle(3); if (p.Shape.pieces[0].door) { float sd = p.Shape.pieces[0].side; var dk = Knob("Door"); var dc = new Vector3(p.Shape.pieces[0].x, p.Shape.pieces[0].y, dk.z); SDrag(SAt(dk), SAt(dc + Quaternion.AngleAxis(45f, Vector3.forward) * (dk - dc))); Ok(Mathf.Abs(Mathf.DeltaAngle(sd + 45f, p.Shape.pieces[0].side)) < 16f, $"the door dragged round ({sd:F0} -> {p.Shape.pieces[0].side:F0})"); }
                Take(3); Ok(Get("shapeDo").ToString() == "Place", "a dome in hand"); Call("ShapePutBack"); Ok(!p.townHeld && Get("shapeDo").ToString() == "None", "Esc puts it away"); Settle(2); Set("shapeSel", 0); float w0 = p.Shape.pieces[0].w; int e0 = p.TownEdits; 
                // (no pointer in batch mode for IMGUI: a slider's moves as it would hand them on)
                Set("shapeWas0", p.TownNow()); Set("shapeStart", p.Shape); Set("shapeDo", Enum.Parse(typeof(EvoReplayDirector).GetNestedType("ShapeDo", NP), "Slide")); for (int i = 1; i <= 4; i++) { var qp = p.Shape.pieces[0]; qp.w -= 0.1f; Call("ShapeSlid", qp, 0f); } float w1 = p.Shape.pieces[0].w; Gui(EventType.Repaint); Ok(Mathf.Abs(w1 - w0) > 0.05f, $"the width's slider ({w0:F2} -> {w1:F2})"); Ok(p.TownEdits == e0 + 1 && !p.townHeld, $"one step ({p.TownEdits - e0})");
                {   // made on another thread, the same as at once
                    EvoNests.builtAtOnce = false; var dd = HutDesign.Base(6, d.world.nests.HutCulture(hut)); p.ShapeTo(dd); float worst = 0f, t0 = Time.realtimeSinceStartup; bool made = false; d.world.nests.builtMs = -1f;
                    while (!made && Time.realtimeSinceStartup - t0 < 10f) { float t1 = Time.realtimeSinceStartup; Settle(1); worst = Mathf.Max(worst, Time.realtimeSinceStartup - t1); System.Threading.Thread.Sleep(5); made = d.world.nests.builtMs >= 0f; }
                    var bl = (System.Collections.IList)typeof(EvoNests).GetField("built", NP).GetValue(d.world.nests); var nm = (Mesh)bl[hut].GetType().GetField("near").GetValue(bl[hut]); EvoNests.builtAtOnce = true; var c1 = d.world.nests.HutCulture(hut); var same = CampHut.Build(dd, c1, c1.seed * 29 + hut, false, -1f);
                    Ok(made && nm != null && nm.vertexCount == same.vertexCount && (nm.bounds.size - same.bounds.size).magnitude < 1e-4f, $"made on another thread in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms, the same ({nm?.vertexCount} / {same.vertexCount}); {d.world.nests.builtMs:F1} ms of it, and {worst * 1000f:F0} ms at most a frame, on the main one"); UnityEngine.Object.DestroyImmediate(same);
                }
                Set("shapeSel", -1); foreach (int i in new[] { 1, 7, 8 }) { p.ShapeTo(HutDesign.Base(i, d.world.nests.HutCulture(hut))); mouse = new Vector2(120, 120); Shot("30_base_" + i); Debug.Log($"[TW] {p.Shape.name}: made in {d.world.nests.builtMs:F0} ms"); }
                {   // what it gathers of itself (CampHut.Life), and as one's dragged from the other
                    HutPiece P(PieceKind k, float x, float y, float w, float dd, float h, int on = -1, bool door = false, float side = 0f) { var a = HutDesign.New(k); a.x = x; a.y = y; a.w = w; a.d = dd; a.h = h; a.on = on; a.door = door; a.side = side; a.windows = 0; return a; }
                    HutDesign D(params HutPiece[] l) { var a = new HutDesign { name = "" }; a.pieces.AddRange(l); return a.Fix(); } HutDesign Two(float x, float y) => D(P(PieceKind.Box, 0.1f, -1.05f, 1.4f, 1.3f, 1.2f, -1, true), P(PieceKind.Gable, 0.1f, -1.05f, 1.4f, 1.3f, 0.7f, 0), P(PieceKind.Round, x, y, 1.2f, 1.2f, 1.1f, -1, true), P(PieceKind.Cone, x, y, 1.2f, 1.2f, 0.8f, 2));
                    var ter = D(P(PieceKind.Box, 0f, 0f, 2.6f, 2.6f, 1.15f, -1, true), P(PieceKind.Box, -0.55f, 0f, 1.3f, 1.7f, 1.1f, 0, true), P(PieceKind.Gable, -0.55f, 0f, 1.3f, 1.7f, 0.7f, 1)); var cu = d.world.nests.HutCulture(hut);
                    p.ShapeTo(ter); Shot("33_terrace"); var g1 = CampHut.GatheredBy(ter, cu, 5); Ok(g1.rails > 3, $"a terrace gathers {g1}"); var apart = Two(0f, 1.25f); var g2 = CampHut.GatheredBy(apart, cu, 5); p.ShapeTo(apart); Shot("34_line"); Ok(g2.lines == 1 && g2.stones > 0, $"two apart gather {g2}");
                    var near = Two(0.1f, 0.05f); p.ShapeDrag(near); Settle(2); Shot("35_line_dragged"); var g3 = CampHut.GatheredBy(near, cu, 5); Ok(g3.lines == 0, $"pushed together, no line: {g3}"); p.ShapeLetBe(apart); Ok(!p.townHeld, "let go");
                }
                p.TribeRestyle((int)CampStyle.Stone); Shot("31_stone"); p.TownUndo(run);
            });
            q.Enqueue(() =>
            {   // for every hut; back in the village, undone all the way
                p.ShapeForAll(); int all = 0; for (int i = 0; i < p.huts.Count; i++) if (p.DesignOf(i) != null) all++; Ok(all == p.huts.Count, "used for all huts"); p.ShapeClose(run); Call("TownFrame"); mouse = new Vector2(120, 120); Shot("32_village_shaped"); Footings("shaped"); Ok(p.TownSetByYou(T(TownKind.Hut, hut)), "Reset is offered"); var f0 = p.DoorSpot(run, hut); Ok((f0 - p.huts[hut]).magnitude is > 0.5f and < 4f, $"a way in, {(f0 - p.huts[hut]).magnitude:F1} m out");
                p.TownReset(run, T(TownKind.Hut, hut)); Ok(p.DesignOf(hut) == null, "reset to its people's own"); p.TownUndo(run); Ok(p.DesignOf(hut) != null, "and undone"); int guard = 0; while (p.CanUndo && p.DesignOf(hut) != null && guard++ < 200) p.TownUndo(run); bool none = true; for (int i = 0; i < p.huts.Count; i++) none &= p.DesignOf(i) == null; Ok(none, "all undone: its people's own huts again"); p.townSel = default;
            });
            if (only) { q.Enqueue(() => Debug.Log($"[TW] DONE {fails} fails")); return; }
            LinkSteps(q); WaterSteps(q);
            q.Enqueue(() =>
            {   // the village's style and colour, one building's own, and undo
                p.TownPick(run, TownTool.Arrange); p.townSel = default; mouse = new Vector2(120, 120); Settle(2);
                PanelClick(150, 60 + 144 + 28 + 23); Shot("14_style_popup"); PanelClick(288 + 10 + 12 + 4 * 70 + 18 - 35, 60 + 144 + 28 - 8 + 12 + 72 + 33); Ok(p.tribeStyle == 4, "the popup's Hide style: " + p.tribeStyle); Ok(!(bool)Get("styleMenu"), "the popup shuts when one's picked");
                PanelClick(16 + 3 + 13, 60 + 144 + 28 + 98 + 13); Ok(p.tribeColour.HasValue, "the panel's colour");
                var h1 = T(TownKind.Hut, 1); p.TownRestyle(h1, (int)CampStyle.Mud); Settle(4); var nn = d.world.nests;
                Ok(nn.culture.roof == HutRoof.Hide && nn.hutCult[1] != null && nn.hutCult[1].roof == HutRoof.Clay && nn.hutCult[0] == null, $"all in hide but the one in mud ({nn.culture.roof}, {nn.hutCult[1]?.roof})");
                p.TribeRestyle((int)CampStyle.Leaf); Ok(p.StyleOf(h1) == (int)CampStyle.Mud && p.StyleOf(T(TownKind.Hut, 0)) == (int)CampStyle.Leaf, "a later pick leaves it be");
                p.TownUndo(run); mouse = new Vector2(120, 120); Shot("14_style_hide");
            });
            q.Enqueue(() =>
            {   // one building's popup: its own style, and back to the village's
                var h1 = T(TownKind.Hut, 1); p.townSel = h1; Settle(2); PanelClick(150, 60 + 144 + 28 + 54 + 23); mouse = new Vector2(120, 120); Shot("14_style_popup_hut");
                PanelClick(288 + 10 + 60, 60 + 144 + 28 + 54 - 8 + 12 + 20); Ok(p.StyleSet(h1) < 0, "a hut back to the village's style"); p.TownUndo(run);
                p.townSel = h1; PanelClick(150, 60 + 144 + 28 + 54 + 23); Ok((bool)Get("styleMenu"), "the popup opens again"); Click(Scr(p.torches.Count > 0 ? p.torches[0] : p.huts[0])); Ok(!(bool)Get("styleMenu"), "a click elsewhere shuts it"); p.townSel = default;
            });
            foreach (var (st, col) in new[] { (CampStyle.Reed, 6), (CampStyle.Leaf, 3), (CampStyle.Stone, 7), (CampStyle.Bark, 2), (CampStyle.Grass, 5), (CampStyle.Mud, 1) })
                q.Enqueue(() => { p.TribeRestyle((int)st); p.TribeRecolour(EvoPossession.TribeColours[col]); if (st == CampStyle.Mud) { p.townSel = T(TownKind.Hut, 1); p.TownRestyle(p.townSel, (int)CampStyle.Leaf); } Shot("15_style_" + st.ToString().ToLower()); });
            q.Enqueue(() =>
            {
                while (p.CanUndo && (p.tribeStyle != 0 || p.tribeColour.HasValue || p.StyleSet(T(TownKind.Hut, 1)) >= 0)) p.TownUndo(run);
                Ok(p.tribeStyle == 0 && p.tribeColour == null && p.StyleSet(T(TownKind.Hut, 1)) < 0, "styles and colour all undone"); p.townSel = default;
            });
            q.Enqueue(() =>
            {   // the pen, the trees
                p.TownPick(run, TownTool.Pen); Ok(p.wallKind == SimKernel.CAMP_PEN && p.wallDraft.Count > 2, $"the pen's posts ({p.wallDraft.Count})"); mouse = Scr(p.wallDraft[1]); Shot("11_pen");
            });
            q.Enqueue(() =>
            {
                a = Scr(p.wallDraft[1]); var wp = p.wallDraft[1]; b = Scr(wp + (wp - p.campAt[SimKernel.CAMP_PEN]).normalized * 0.9f); Hover(a); Press(a); Drag(a, b); Release(b); Ok((p.wallDraft[1] - wp).magnitude > 0.3f, "a post dragged");
                p.TownPick(run, TownTool.Windbreak); Ok(p.wallDraft.Count >= 2, $"the windbreak's posts ({p.wallDraft.Count})"); mouse = new Vector2(120, 120); Shot("12_windbreak");
            });
            q.Enqueue(() =>
            {
                p.TownPick(run, TownTool.Trees); int best = -1; for (int i = 0, got = 0; i < run.k.nb && got < 3; i++) if (run.k.bfallow[i] == 0) { var w = EvoPlanet.ToUnity(new Vector3((float)run.k.bpos[i * 3], (float)run.k.bpos[i * 3 + 1], (float)run.k.bpos[i * 3 + 2])); if ((bool)Call("OnMyLand", w) && (w - home).magnitude > 25f && Scr(w).x > 40 && Scr(w).x < W - 340 && Scr(w).y > 40 && Scr(w).y < H - 40) { p.TreeToggle(run, i); got++; best = i; } }
                Ok(p.TreesPicked > 0, $"{p.TreesPicked} trees picked"); Shot("13_trees");
                p.TownPick(run, TownTool.Arrange); int pick = p.TreesPicked; Ok(pick > 0, "they stay picked with another tool");
                int far = -1; for (int i = 0; i < run.k.nb && far < 0; i++) if (run.k.bfallow[i] == 0) { var w = EvoPlanet.ToUnity(new Vector3((float)run.k.bpos[i * 3], (float)run.k.bpos[i * 3 + 1], (float)run.k.bpos[i * 3 + 2])); if ((w - home).magnitude < 39f && !(bool)Call("OnMyLand", w)) far = i; }
                p.TownPick(run, TownTool.Trees); p.TreeToggle(run, far); Ok(far < 0 || p.TreesPicked == pick, $"a tree off your land can't be picked ({far})");
                int gone = p.treePick[0]; p.TownFell(run); Ok(run.k.bfallow[gone] != 0 && p.TreesPicked == 0, "Fell fells them");
                for (int i = 0; i < run.k.nb; i++) if (run.k.bfallow[i] == 0) { var w = EvoPlanet.ToUnity(new Vector3((float)run.k.bpos[i * 3], (float)run.k.bpos[i * 3 + 1], (float)run.k.bpos[i * 3 + 2])); if ((bool)Call("OnMyLand", w)) { p.TreeToggle(run, i); best = i; break; } }
                p.CloseTown(run); Ok(!p.Planning && run.k.bfallow[best] == 0, "Done closes, and lets picked trees be"); Call("TownFrame"); Ok(!(bool)Get("townView"), "the view's gone"); Set("townPaper", 1e-9f); Call("TownPaper", false); if (Time.unscaledDeltaTime > 0f) Ok(!d.paper.enabled, "and the paper with it");
                for (int i = 0; i < 3; i++) run.Tick();
                Debug.Log($"[TW] DONE {fails} fails");
            });
        }
    }
}
