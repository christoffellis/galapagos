using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>Shaping a hut from basic shapes (HutDesign, EvoPossession.Design; TRIBAL.md section 15). From the village
    /// editor the camera glides down to the hut and circles it. Shapes are added on the building itself: one taken from the
    /// panel is carried to where it's to stand, or a + on the building opens a ring of them there. They're dragged about
    /// (over a flat one they settle on top of it), and pulled wider, longer, taller or round by their handles, or by the sliders. The
    /// building stands there in its style all the while.</summary>
    public partial class EvoReplayDirector
    {
        enum ShapeDo { None, Press, Move, Wide, Long, Tall, Turn, Door, Place, Slide }
        ShapeDo shapeDo; ShapeDo shapeHot; int shapeSel = -1, shapeHover = -1; HutDesign shapeStart; object shapeWas0; Vector2 shapePress; Vector3 shapeGrip; bool shapeView, shapeThere; int shapeHut = -1;
        float shapeAt, shapeYaw0, shapePitch0, shapeDist0, shapeYaw1; Vector3 shapeTarget0; float shapeOutPitch, shapeOutDist, shapeOutYaw; Vector3 shapeOutTarget; float shapeTallest;
        PieceKind placeKind; bool placeOk; Vector2 placeAt; string placeNo;                    // a shape in hand
        bool ringOn; PlusSpot ringAt; int ringHot = -1, plusHot = -1;                          // the + marks, and the ring of shapes one opens
        struct PlusSpot { public int on; public float x, y; public Vector3 at; }
        bool basePop; float baseRowY; Rect basePopR;
        static readonly EvoIcons.Icon[] PieceIcons = { EvoIcons.Icon.ShapeBox, EvoIcons.Icon.ShapeRound, EvoIcons.Icon.ShapePosts, EvoIcons.Icon.ShapeDome, EvoIcons.Icon.ShapeCone, EvoIcons.Icon.ShapePyramid, EvoIcons.Icon.ShapeGable, EvoIcons.Icon.ShapeArch, EvoIcons.Icon.ShapeSlope };
        static readonly string[] PieceNames = { "Box", "Cylinder", "Posts", "Dome", "Cone", "Pyramid", "Gable", "Vault", "Slope" };

        void ShapeEnter(int q)
        {
            if (townDo != TownDo.None) return;
            possess.ShapeOpen(liveRun, q, world.nests.HutAsBuilt(q));
        }

        // ------------------------------------------------------------ each frame
        /// <summary>In place of the village's own keys and pointer while a hut's being shaped. False: none is.</summary>
        bool ShapeFrame(Keyboard kb, Mouse m)
        {
            bool on = possess.shaping >= 0 && possess.shaping < possess.huts.Count && possess.Shape != null; if (!on && possess.shaping >= 0) possess.ShapeClose(liveRun);
            if (on && !shapeView) ShapeIn(); else if (!on && shapeView) ShapeOut();
            if (!on) return false;
            ShapeCamera();
            if (shapeSel >= possess.Shape.Count) shapeSel = -1;
            if (kb != null) ShapeKeys(kb);
            if (possess.shaping < 0 || !possess.Planning) return true;
            if (m != null) ShapePointer(new TownPtr { mp = m.position.ReadValue(), down = m.leftButton.wasPressedThisFrame, held = m.leftButton.isPressed, up = m.leftButton.wasReleasedThisFrame, shift = kb != null && kb.shiftKey.isPressed });
            DrawShapeMarks(); return true;
        }

        void ShapeIn()
        {
            shapeView = true; shapeThere = false; shapeHut = possess.shaping; shapeDo = ShapeDo.None; shapeSel = -1; shapeHover = -1; ringOn = false; basePop = false; styleMenu = false; townHover = default; townSaidAt = -100f; shapeAt = Time.realtimeSinceStartup; shapeTallest = 2f;
            shapeOutPitch = rig.pitch; shapeOutDist = rig.distance; shapeOutYaw = rig.yaw; shapeOutTarget = rig.target; shapePitch0 = rig.pitch; shapeDist0 = rig.distance; shapeYaw0 = rig.yaw; shapeTarget0 = rig.target;
            // round to look at its front, a little from the side
            var up = possess.huts[shapeHut].normalized; var now = Vector3.ProjectOnPlane(cam.transform.forward + cam.transform.up, up); var want = -possess.FrontOf(liveRun, new EvoPossession.TownThing(EvoPossession.TownKind.Hut, shapeHut));
            shapeYaw1 = rig.yaw + Mathf.DeltaAngle(0f, Vector3.SignedAngle(now, want, up) + 32f);
        }

        void ShapeOut()
        {
            shapeView = false; if (shapeDo == ShapeDo.Slide) GUIUtility.hotControl = 0; shapeDo = ShapeDo.None; ringOn = false; basePop = false;
            if (!possess.Planning) return;             // (the village view goes too: it puts the camera back)
            rig.pitch = shapeOutPitch; rig.distance = shapeOutDist; rig.yaw = shapeOutYaw; rig.target = shapeOutTarget; townDo = TownDo.None;
        }

        /// <summary>The middle of the building, in the middle of the part of the screen the panel leaves free.</summary>
        void ShapeCamera()
        {
            lighting.fullSun = townSun; var hut = possess.huts[possess.shaping]; var up = hut.normalized; float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.realtimeSinceStartup - shapeAt) / 0.6f));
            if (!shapeThere) { shapeThere = u >= 1f; rig.pitch = Mathf.Lerp(shapePitch0, 24f, u); rig.yaw = Mathf.Lerp(shapeYaw0, shapeYaw1, u); rig.distance = Mathf.Lerp(shapeDist0, 7.6f, u); }
            rig.distance = Mathf.Clamp(rig.distance, 3.8f, 20f); rig.followId = -1;
            if (shapeDo == ShapeDo.None) shapeTallest = Mathf.Lerp(shapeTallest, Mathf.Max(1.4f, possess.Shape.Top), 1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f));
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad); var right = Vector3.ProjectOnPlane(cam.transform.right, up).normalized;
            var p = hut + right * ((TownPW + 16f) * townS / SH * rig.distance * tan * u); float R = data.planet.R + world.WaterOrGroundP(hut) + (shapeTallest * 0.5f - 0.4f) * u;
            rig.target = u < 1f ? Vector3.Lerp(shapeTarget0, p.normalized * R, u) : p.normalized * R;
        }

        void ShapeKeys(Keyboard kb)
        {
            bool ctrl = kb.ctrlKey.isPressed || kb.leftCommandKey.isPressed || kb.rightCommandKey.isPressed, shift = kb.shiftKey.isPressed, esc = kb.escapeKey.wasPressedThisFrame;
            if (shapeDo != ShapeDo.None && shapeDo != ShapeDo.Press) { if (esc) ShapePutBack(); return; }
            if (kb.lKey.wasPressedThisFrame) townSun = !townSun;
            if (ctrl && kb.zKey.wasPressedThisFrame) { if (shift) possess.ShapeRedo(liveRun); else possess.ShapeUndo(liveRun); }
            else if (ctrl && kb.yKey.wasPressedThisFrame) possess.ShapeRedo(liveRun);
            else if (ctrl && kb.dKey.wasPressedThisFrame) ShapeTwin();
            if (kb.rKey.wasPressedThisFrame && shapeSel >= 0) { var d = possess.Shape.Copy(); d.Turn(shapeSel, shift ? TurnStep : -TurnStep); possess.ShapeTo(d); }
            if (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) ShapeDelete();
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) possess.ShapeClose(liveRun);
            else if (esc) ShapeEsc();
        }
        /// <summary>Esc steps back: an open choice, the shape picked, then the shaping (what you made stays).</summary>
        void ShapeEsc() { if (ringOn) ringOn = false; else if (basePop) basePop = false; else if (StyleMenuOn) styleMenu = false; else if (shapeSel >= 0) shapeSel = -1; else possess.ShapeClose(liveRun); }

        void ShapePutBack() { possess.ShapeLetBe(shapeStart); if (shapeDo == ShapeDo.Place) shapeSel = -1; if (shapeDo == ShapeDo.Slide) GUIUtility.hotControl = 0; shapeDo = ShapeDo.None; }
        /// <summary>A shape taken in hand from the panel, to be set down on the building.</summary>
        void ShapeTake(PieceKind k)
        {
            if (shapeDo == ShapeDo.Place) { bool same = placeKind == k; ShapePutBack(); if (same) return; }
            if (shapeDo != ShapeDo.None) return; if (possess.Shape.Count >= HutDesign.Most) { TownSay($"{HutDesign.Most} shapes at most", true); return; }
            shapeStart = possess.Shape; shapeWas0 = possess.TownNow(); shapeDo = ShapeDo.Place; placeKind = k; placeOk = false; placeNo = null; ringOn = false; basePop = false; styleMenu = false; shapeSel = -1; placeAt = new Vector2(-1000f, 0f);
        }
        /// <summary>Carried: it stands on what's under the pointer, a flat top or the ground, as it would be built.</summary>
        void ShapeCarry(Ray ray, bool over, Vector2 gp)
        {
            placeAt = gp; placeOk = false; placeNo = null; var d = shapeStart.Copy(); int i = -1;
            if (!over)
            {
                int on = d.Hit(ray.origin, ray.direction, out var at); if (on >= 0 && d.pieces[on].Flat && OnLevel(ray, d.Z(on) + d.pieces[on].h, out var top) && d.pieces[on].TopOver(top.x, top.y)) at = top;
                if (on >= 0 || OnLevel(ray, 0f, out at) && new Vector2(at.x, at.y).magnitude < HutDesign.Reach + 0.4f) { if (on >= 0 && !d.pieces[on].TopOver(at.x, at.y) && d.pieces[on].Flat) { at.x = d.pieces[on].x; at.y = d.pieces[on].y; } i = d.Put(placeKind, on, Step(at.x, false), Step(at.y, false), out placeNo); }
            }
            placeOk = i >= 0; shapeSel = i; var want = placeOk ? d : shapeStart; if (want.Key != possess.Shape.Key) possess.ShapeDrag(want);
        }
        void ShapeSetDown()
        {
            if (!placeOk) { if (placeNo != null) TownSay(placeNo, true); return; }
            shapeDo = ShapeDo.None; possess.ShapeKept(shapeWas0);
        }

        /// <summary>Where another shape can go: on each flat top (once one's picked, on its), and beside the building.</summary>
        List<PlusSpot> PlusSpots(HutDesign d)
        {
            var l = new List<PlusSpot>(); if (d.Count >= HutDesign.Most) return l;
            for (int i = 0; i < d.Count; i++) if (d.pieces[i].Flat && !d.Holds(i) && (shapeSel < 0 || shapeSel == i)) { var p = d.pieces[i]; l.Add(new PlusSpot { on = i, x = p.x, y = p.y, at = new Vector3(p.x, p.y, d.Z(i) + p.h + (shapeSel == i ? 0.85f : 0.3f)) }); }
            var eye = world.nests.HutPlace(possess.shaping).inverse.MultiplyPoint3x4(cam.transform.position); float to = Mathf.Round((Mathf.Atan2(eye.y, eye.x) * Mathf.Rad2Deg + 50f) / 45f) * 45f;      // (on the side you're looking from)
            if (shapeSel < 0 && (d.Beside(to, out float x, out float y, (px, py) => InView(d, eye, new Vector3(px, py, 0.2f))) || d.Beside(to, out x, out y))) l.Add(new PlusSpot { on = -1, x = x, y = y, at = new Vector3(x, y, 0.2f) });
            return l;
        }
        /// <summary>Not behind the building, nor a porch of it.</summary>
        bool InView(HutDesign d, Vector3 eye, Vector3 p)
        {
            if (!Seen(eye, p)) return false; var to = p - eye; float L2 = to.x * to.x + to.y * to.y;
            foreach (var w in CampHut.DoorsOf(d)) { var c = w.at + w.dir * 0.3f; float t = Mathf.Clamp01(((c.x - eye.x) * to.x + (c.y - eye.y) * to.y) / L2); if (t < 0.99f && new Vector2(eye.x + to.x * t - c.x, eye.y + to.y * t - c.y).magnitude < 0.6f) return false; }
            return true;
        }
        const float RingR = 78f;
        /// <summary>The ring's shapes: which, and where on the screen (kept whole on it, clear of the panel).</summary>
        List<(PieceKind k, Vector2 g)> RingSpots(in Matrix4x4 M, HutDesign d)
        {
            var l = new List<(PieceKind, Vector2)>(); if (!ringOn || ringAt.on >= d.Count || !ShapeScreen(M, ringAt.at, out var c)) return l; int n = 0;
            for (int k = 0; k < PieceIcons.Length; k++) if (ringAt.on < 0 || d.CanHold(ringAt.on, (PieceKind)k)) n++;
            float m = RingR + 34f; c.x = Mathf.Clamp(c.x, m, TW - TownPW - 16f - m); c.y = Mathf.Clamp(c.y, m, TH - m - 50f); int at = 0;
            for (int k = 0; k < PieceIcons.Length; k++) if (ringAt.on < 0 || d.CanHold(ringAt.on, (PieceKind)k)) { float a = at++ * 6.28319f / n - 1.5708f; l.Add(((PieceKind)k, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * RingR)); }
            return l;
        }
        void ShapeAddAt(PieceKind k, PlusSpot s) { var d = possess.Shape.Copy(); int i = d.Put(k, s.on, s.x, s.y, out string no); if (i < 0) { TownSay(no, true); return; } possess.ShapeTo(d); shapeSel = i; }
        void ShapeTwin() { if (shapeSel < 0) return; var d = possess.Shape.Copy(); int i = d.Twin(shapeSel, out string no); if (i < 0) { TownSay(no, true); return; } possess.ShapeTo(d); shapeSel = i; }
        void ShapeDelete() { if (shapeSel < 0) return; var d = possess.Shape.Copy(); d.Remove(shapeSel); possess.ShapeTo(d); shapeSel = -1; }

        // ------------------------------------------------------------ the pointer
        /// <summary>A handle of shape i: where it is (the hut's frame).</summary>
        static Vector3 ShapeKnob(HutDesign d, int i, ShapeDo k)
        {
            var p = d.pieces[i]; float z = d.Z(i); Vector3 At(float x, float y, float h) { var o = p.Off(x, y); return new Vector3(o.x, o.y, z + h); }
            if (k == ShapeDo.Door) { foreach (var w in CampHut.DoorsOf(d)) if (w.piece == i) return w.at + w.dir * 0.3f + Up3 * 0.4f; float a = (p.turn + p.side) * Mathf.Deg2Rad; return new Vector3(p.x + Mathf.Cos(a) * p.w * 0.6f, p.y + Mathf.Sin(a) * p.d * 0.6f, z + 0.4f); }
            return k == ShapeDo.Wide ? At((p.w * 0.5f + 0.28f) * KnobSide(p, k), 0f, p.h * 0.4f) : k == ShapeDo.Long ? At(0f, (p.d * 0.5f + 0.28f) * KnobSide(p, k), p.h * 0.4f) : k == ShapeDo.Tall ? At(0f, 0f, p.h + 0.4f) : At(p.w * 0.5f + 0.3f, -p.d * 0.5f - 0.3f, 0.06f);
        }
        /// <summary>The width's and length's handles keep clear of a door.</summary>
        static float KnobSide(in HutPiece p, ShapeDo k) => p.door && (k == ShapeDo.Wide ? Mathf.Cos(p.side * Mathf.Deg2Rad) : Mathf.Sin(p.side * Mathf.Deg2Rad)) > 0.6f ? -1f : 1f;
        static readonly ShapeDo[] ShapeKnobs = { ShapeDo.Tall, ShapeDo.Wide, ShapeDo.Long, ShapeDo.Turn, ShapeDo.Door };
        bool ShapeScreen(in Matrix4x4 M, Vector3 p, out Vector2 g) => TownScreen(M.MultiplyPoint3x4(p), out g);
        Ray ShapeRay(in Matrix4x4 M, Vector2 mp) { var r = cam.ScreenPointToRay(mp); var i = M.inverse; return new Ray(i.MultiplyPoint3x4(r.origin), i.MultiplyVector(r.direction).normalized); }
        static bool OnLevel(Ray r, float z, out Vector3 at) { float t = Mathf.Abs(r.direction.z) < 1e-4f ? -1f : (z - r.origin.z) / r.direction.z; at = r.origin + r.direction * t; return t > 0f && t < 60f; }
        /// <summary>How far along a line (through o, along a) the pointer is.</summary>
        static float Along(Ray r, Vector3 o, Vector3 a) { var w = r.origin - o; float b = Vector3.Dot(r.direction, a), dn = 1f - b * b; return dn < 0.02f ? 0f : (Vector3.Dot(w, a) - b * Vector3.Dot(w, r.direction)) / dn; }

        /// <summary>The pointer as the checks move it (EvoTownShots).</summary>
        internal void ShapeDrive(Vector2 mp, bool down, bool held, bool up, bool shift = false) => ShapePointer(new TownPtr { mp = mp, down = down, held = held, up = up, shift = shift });

        void ShapePointer(TownPtr p)
        {
            if (shapeDo == ShapeDo.Slide) return;
            var gp = new Vector2(p.mp.x, SH - p.mp.y); bool over = (townPanel.Contains(gp) || (basePop && basePopR.Contains(gp)) || (StyleMenuOn && stylePop.Contains(gp))) && shapeDo == ShapeDo.None;
            if (!over && p.down) { basePop = false; styleMenu = false; }
            if (shapeDo == ShapeDo.Place)
            {
                bool onPanel = townPanel.Contains(gp); ShapeCarry(ShapeRay(world.nests.HutPlace(possess.shaping), p.mp), onPanel, gp / townS); if (p.up && !onPanel) ShapeSetDown(); return;
            }
            var M = world.nests.HutPlace(possess.shaping); var ray = ShapeRay(M, p.mp);
            if (shapeDo == ShapeDo.Press && p.held && (p.mp - shapePress).sqrMagnitude > 25f) shapeDo = ShapeDo.Move;
            if (shapeDo == ShapeDo.Press) { if (!p.held) shapeDo = ShapeDo.None; return; }
            if (shapeDo != ShapeDo.None)
            {
                if (p.held) { ShapeDragged(ray, p.shift); return; }
                shapeDo = ShapeDo.None; if (possess.Shape.Key != shapeStart.Key) possess.ShapeKept(shapeWas0); else possess.ShapeLetBe(shapeStart); return;
            }
            shapeHover = -1; shapeHot = ShapeDo.None; ringHot = plusHot = -1; if (over) return; var d = possess.Shape;
            if (ringOn)
            {
                var ring = RingSpots(M, d); for (int q = 0; q < ring.Count; q++) if ((ring[q].g * townS - gp).magnitude < 24f * townS) ringHot = q;
                if (p.down) { ringOn = false; if (ringHot >= 0) ShapeAddAt(ring[ringHot].k, ringAt); ringHot = -1; }
                return;
            }
            var plus = PlusSpots(d); for (int q = 0; q < plus.Count; q++) if (ShapeScreen(M, plus[q].at, out var pg) && (pg * townS - gp).magnitude < 17f * townS) plusHot = q;
            if (plusHot >= 0) { if (p.down) { ringOn = true; ringAt = plus[plusHot]; plusHot = -1; } return; }
            if (shapeSel >= 0) { float best = 17f; foreach (var k in ShapeKnobs) if ((k != ShapeDo.Door || d.pieces[shapeSel].door) && ShapeScreen(M, ShapeKnob(d, shapeSel, k), out var g)) { float q = (g * townS - gp).magnitude / townS; if (q < best) { best = q; shapeHot = k; } } }
            var hit = Vector3.zero; if (shapeHot == ShapeDo.None) shapeHover = d.Hit(ray.origin, ray.direction, out hit);
            if (!p.down) return;
            shapePress = p.mp; shapeStart = d; shapeWas0 = possess.TownNow();
            if (shapeHot != ShapeDo.None) { shapeDo = shapeHot; return; }
            shapeSel = shapeHover; if (shapeSel >= 0) { shapeDo = ShapeDo.Press; shapeGrip = hit; }
        }

        static float Step(float v, bool free) => free ? v : Mathf.Round(v * 20f) / 20f;
        void ShapeDragged(Ray ray, bool free)
        {
            var d = shapeStart.Copy(); int i = shapeSel; var p = d.pieces[i]; float z = d.Z(i); var o = new Vector3(p.x, p.y, z); float a = p.turn * Mathf.Deg2Rad; string no = null;
            switch (shapeDo)
            {
                case ShapeDo.Move:
                    if (!OnLevel(ray, shapeGrip.z, out var at)) return; no = d.Move(i, Step(p.x + at.x - shapeGrip.x, free), Step(p.y + at.y - shapeGrip.y, free)); break;
                case ShapeDo.Wide: p.w = Step(2f * (Along(ray, o + Up3 * p.h * 0.4f, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * KnobSide(p, shapeDo)) - 0.28f), free); d.pieces[i] = p; d.Fix(); break;
                case ShapeDo.Long: p.d = Step(2f * (Along(ray, o + Up3 * p.h * 0.4f, new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f) * KnobSide(p, shapeDo)) - 0.28f), free); d.pieces[i] = p; d.Fix(); break;
                case ShapeDo.Tall: p.h = Step(Along(ray, o, Up3) - 0.4f, free); d.pieces[i] = p; d.Fix(); break;
                case ShapeDo.Door:
                    if (!OnLevel(ray, z + 0.4f, out at)) return; float sd = Mathf.Atan2(at.y - p.y, at.x - p.x) * Mathf.Rad2Deg - p.turn; p.side = free ? sd : Mathf.Round(sd / TurnStep) * TurnStep; d.pieces[i] = p; d.Fix(); break;
                case ShapeDo.Turn:
                    if (!OnLevel(ray, z + 0.06f, out at)) return; float to = Mathf.Atan2(at.y - p.y, at.x - p.x) - Mathf.Atan2(-p.d * 0.5f - 0.3f, p.w * 0.5f + 0.3f), by = Mathf.DeltaAngle(p.turn, to * Mathf.Rad2Deg); if (!free) by = Mathf.Round((p.turn + by) / TurnStep) * TurnStep - p.turn; d.Turn(i, by); break;
            }
            if (no != null) { TownSay(no, true); return; }
            townSaidAt = -100f; if (d.Key != possess.Shape.Key) possess.ShapeDrag(d);
        }
        static readonly Vector3 Up3 = new Vector3(0f, 0f, 1f);

        // ------------------------------------------------------------ the marks
        void DrawShapeMarks()
        {
            if (!shapeView || !EnsureOverlay()) return; var o = overlay; o.Begin(cam); var hut = possess.huts[possess.shaping];
            float w = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / SH * townS * Vector3.Distance(cam.transform.position, hut); var c = Al(EvoUI.Paper, 0.85f);
            bool room = shapeDo == ShapeDo.Move || shapeDo == ShapeDo.Place || shapeDo == ShapeDo.Wide || shapeDo == ShapeDo.Long || possess.Shape.Count == 0;       // (how far it may reach, only when that matters)
            if (room) { o.Ring(hut, HutDesign.Reach + 0.12f, 5f * w, Al(EvoUI.Ink, 0.3f), EvoToolOverlay.Band, 1f); o.Ring(hut, HutDesign.Reach + 0.12f, 2.5f * w, c, EvoToolOverlay.Dashed, 0.4f); }
            if (shapeDo == ShapeDo.None && possess.Shape.Count > 0) { var P = world.nests.HutPlace(possess.shaping); if (ringOn && ringAt.on < 0) Spot(ringAt); else if (!ringOn) foreach (var s in PlusSpots(possess.Shape)) if (s.on < 0) Spot(s); void Spot(PlusSpot s) { var g = P.MultiplyPoint3x4(new Vector3(s.x, s.y, 0f)); o.Ring(g, 0.42f, 4f * w, Al(EvoUI.Ink, 0.25f), EvoToolOverlay.Band, 1f); o.Ring(g, 0.42f, 2f * w, Al(EvoUI.Paper, 0.8f), EvoToolOverlay.Band, 1f); } }
            o.Draw(!TownPapered);
        }

        static Texture2D softLine;
        /// <summary>White across the middle half, soft to both edges.</summary>
        static Texture2D SoftLine
        {
            get
            {
                if (softLine != null) return softLine; const int n = 16; softLine = new Texture2D(1, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
                for (int i = 0; i < n; i++) softLine.SetPixel(0, i, new Color(1f, 1f, 1f, Mathf.Clamp01((1f - Mathf.Abs((i + 0.5f) / n * 2f - 1f)) * 2f - 0.1f))); softLine.Apply(); return softLine;
            }
        }
        static void ScreenLine(Vector2 a, Vector2 b, float w, Color c)
        {
            float L = (b - a).magnitude; if (L < 0.2f || Event.current.type != EventType.Repaint) return; var m = GUI.matrix; var d = (b - a) / L; var gc = GUI.color; GUI.color = c;
            var t = Matrix4x4.identity; t.SetColumn(0, new Vector4(d.x, d.y, 0f, 0f)); t.SetColumn(1, new Vector4(-d.y, d.x, 0f, 0f)); t.SetColumn(3, new Vector4(a.x, a.y, 0f, 1f)); GUI.matrix = m * t;
            GUI.DrawTexture(new Rect(-w * 0.3f, -w, L + w * 0.6f, 2f * w), SoftLine); GUI.matrix = m; GUI.color = gc;
        }

        /// <summary>Nothing of the building stands between.</summary>
        bool Seen(Vector3 eye, Vector3 p) { var to = p - eye; return possess.Shape.Hit(eye, to, out var at, 0.07f) < 0 || (at - eye).magnitude > to.magnitude - 0.22f; }
        /// <summary>The outline of a shape over the building, fainter where it's behind something.</summary>
        void ShapeOutline(in Matrix4x4 M, HutDesign d, int i, Color c, float w)
        {
            var p = d.pieces[i]; float z = d.Z(i); var lines = new List<(Vector2[], bool[])>(); var eye = M.inverse.MultiplyPoint3x4(cam.transform.position); Vector3 At(float x, float y, float h) { var o = p.Off(x, y); return new Vector3(o.x, o.y, z + h); }
            float A = p.w * 0.5f, B = p.d * 0.5f; var m = M;
            void Run(int n, System.Func<float, Vector3> f) { n = Mathf.Max(n, 8); var l = new Vector2[n + 1]; var vis = new bool[n + 1]; for (int q = 0; q <= n; q++) { if (!ShapeScreen(m, f(q / (float)n), out l[q])) return; if (q == 0) continue; var mp = f((q - 0.5f) / n); vis[q] = Seen(eye, mp); } lines.Add((l, vis)); }
            Vector2 Rim(float t)
            {   // round its plan
                float a = t * 6.28319f; if (p.Oval) return new Vector2(A * Mathf.Cos(a), B * Mathf.Sin(a)); float r = p.Ridge || p.kind == PieceKind.Wedge ? 0f : p.Rc, q = Mathf.Repeat(t * 4f, 4f); int s = Mathf.Min(3, (int)q); float f = q - s;
                float sx = s == 0 || s == 3 ? 1f : -1f, sy = s < 2 ? 1f : -1f, b = (s + f) * 1.5708f; return new Vector2(sx * (A - r) + r * Mathf.Cos(b), sy * (B - r) + r * Mathf.Sin(b));
            }
            void Loop(float k, float h) { if (p.Oval || p.Rc > 0.12f && !p.Ridge && p.kind != PieceKind.Wedge) { Run(40, t => { var e = Rim(t) * k; return At(e.x, e.y, h); }); } else for (int s = 0; s < 4; s++) { float x0 = s == 0 || s == 3 ? A : -A, y0 = s < 2 ? B : -B, x1 = s == 3 || s == 2 ? A : -A, y1 = s == 3 || s == 0 ? B : -B; Run(1, t => At(Mathf.Lerp(x0, x1, t) * k, Mathf.Lerp(y0, y1, t) * k, h)); } }
            Loop(1f, 0f);
            if (p.Flat) { Loop(1f - p.taper, p.h); for (int s = 0; s < 4; s++) { var e = Rim((s + (p.Oval ? 0f : 0.5f)) / 4f); Run(6, t => At(e.x * p.Girth(t), e.y * p.Girth(t), p.h * t)); } }
            else if (p.kind == PieceKind.Wedge) { foreach (float y in new[] { -B, B }) { Run(1, t => At(-A, y, p.h * t)); Run(1, t => At(Mathf.Lerp(-A, A, t), y, p.h * (1f - t))); } Run(1, t => At(-A, Mathf.Lerp(-B, B, t), p.h)); }
            else if (p.Ridge) { foreach (float x in new[] { -A, A }) Run(16, t => { float r = 1f - 2f * t; return At(x, B * r, p.Prof(Mathf.Abs(r)) * p.h); }); Run(1, t => At(Mathf.Lerp(-A, A, t), 0f, p.h)); }
            else for (int s = 0; s < 4; s++) { var e = Rim((s + (p.Oval ? 0f : 0.5f)) / 4f); Run(12, t => { float r = Mathf.Cos(t * 1.5708f); return At(e.x * r, e.y * r, p.Prof(r) * p.h); }); }
            if (Event.current.type != EventType.Repaint) return;
            foreach (var (l, vis) in lines) for (int q = 1; q < l.Length; q++) if (vis[q]) ScreenLine(l[q - 1], l[q], w + 2.5f, Al(EvoUI.Ink, 0.4f * c.a)); foreach (var (l, vis) in lines) for (int q = 1; q < l.Length; q++) ScreenLine(l[q - 1], l[q], vis[q] ? w : w * 0.6f, vis[q] ? c : Al(c, 0.28f));
        }

        void ShapeMarksGUI()
        {
            var d = possess.Shape; if (d == null || shapeDo == ShapeDo.None && !shapeView) return; var M = world.nests.HutPlace(possess.shaping);
            if (shapeHover >= 0 && shapeHover < d.Count && shapeHover != shapeSel && shapeDo == ShapeDo.None) ShapeOutline(M, d, shapeHover, Al(EvoUI.Paper, 0.9f), 2f);
            ShapeAddGUI(M, d);
            if (shapeSel < 0 || shapeSel >= d.Count) return;
            ShapeOutline(M, d, shapeSel, TownPickC, 2.5f); if (ringOn || shapeDo == ShapeDo.Move || shapeDo == ShapeDo.Slide || shapeDo == ShapeDo.Place) return; var p = d.pieces[shapeSel];
            foreach (var k in ShapeKnobs)
            {
                if (shapeDo != ShapeDo.None && shapeDo != ShapeDo.Press && shapeDo != k || k == ShapeDo.Door && !p.door || !ShapeScreen(M, ShapeKnob(d, shapeSel, k), out var g)) continue; bool hot = shapeHot == k || shapeDo == k; float r = hot ? 14.5f : 12.5f; var q = new Rect(g.x - r, g.y - r, 2f * r, 2f * r);
                EvoUI.Shadow(q, r); EvoUI.Round(q, TownPickC, r); EvoUI.Round(q, EvoUI.Paper, r, 2f);
                if (k == ShapeDo.Turn) EvoIcons.Glyph(new Rect(g.x - 7f, g.y - 7f, 14f, 14f), EvoIcons.Icon.TurnRight, EvoUI.Ink); else if (k == ShapeDo.Door) EvoIcons.Glyph(new Rect(g.x - 7f, g.y - 7f, 14f, 14f), EvoIcons.Icon.UiDoor, EvoUI.Ink);
                else
                {   // a double arrow, the way it pulls
                    var c0 = ShapeKnob(d, shapeSel, k); float a = p.turn * Mathf.Deg2Rad; var ax = k == ShapeDo.Tall ? Up3 : k == ShapeDo.Wide ? new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) : new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f); if (!ShapeScreen(M, c0 + ax * 0.1f, out var g1)) continue; var dir = (g1 - g).sqrMagnitude > 0.5f ? (g1 - g).normalized : Vector2.up; var sd = new Vector2(-dir.y, dir.x);
                    ScreenLine(g - dir * 6f, g + dir * 6f, 2f, EvoUI.Ink); foreach (float s in new[] { -1f, 1f }) foreach (float t in new[] { -1f, 1f }) ScreenLine(g + dir * (6f * s), g + dir * (2.5f * s) + sd * (3.5f * t), 2f, EvoUI.Ink);
                }
                if (hot) TownLabel(g + new Vector2(0f, -30f), k == ShapeDo.Door ? "Door" : k == ShapeDo.Turn ? $"{p.turn:0}°" : $"{(k == ShapeDo.Tall ? p.h : k == ShapeDo.Wide ? p.w : p.d):0.0#} m", EvoUI.Ink);
            }
        }

        /// <summary>On the building: the + marks, the ring one opens, and the shape in hand where it can't stand.</summary>
        void ShapeAddGUI(in Matrix4x4 M, HutDesign d)
        {
            void Disc(Vector2 g, float r, bool hot) { var q = new Rect(g.x - r, g.y - r, 2f * r, 2f * r); EvoUI.Shadow(q, r); EvoUI.Round(q, hot ? EvoUI.Ink : EvoUI.Paper, r); }
            if (shapeDo == ShapeDo.Place)
            {
                if (placeOk || placeAt.x < -500f) return; var g = placeAt + new Vector2(22f, 22f); Disc(g, 20f, false); EvoIcons.Glyph(new Rect(g.x - 12f, g.y - 12f, 24f, 24f), PieceIcons[(int)placeKind], Al(EvoUI.Ink, 0.55f)); if (placeNo != null) TownLabel(g + new Vector2(0f, 34f), placeNo, new Color(0.75f, 0.2f, 0.2f)); return;
            }
            if (shapeDo != ShapeDo.None) return;
            if (ringOn)
            {
                var ring = RingSpots(M, d); if (ring.Count == 0) return; var mid = Vector2.zero; foreach (var (_, g) in ring) mid += g / ring.Count;
                for (int q = 0; q < ring.Count; q++) { bool hot = q == ringHot; float r = hot ? 25f : 22f; Disc(ring[q].g, r, hot); EvoIcons.Glyph(new Rect(ring[q].g.x - 14f, ring[q].g.y - 14f, 28f, 28f), PieceIcons[(int)ring[q].k], hot ? EvoUI.Paper : EvoUI.Ink); }
                if (ringHot >= 0 && ringHot < ring.Count) TownLabel(mid, PieceNames[(int)ring[ringHot].k], EvoUI.Ink); return;
            }
            var plus = PlusSpots(d);
            for (int q = 0; q < plus.Count; q++) if (ShapeScreen(M, plus[q].at, out var g)) { bool hot = q == plusHot; Disc(g, hot ? 15f : 13f, hot); var c = hot ? EvoUI.Paper : EvoUI.Ink; ScreenLine(g - new Vector2(6f, 0f), g + new Vector2(6f, 0f), 2.5f, c); ScreenLine(g - new Vector2(0f, 6f), g + new Vector2(0f, 6f), 2.5f, c); if (hot) TownLabel(g + new Vector2(0f, -30f), "Add", EvoUI.Ink); }
        }

        // ------------------------------------------------------------ the panel
        const float ShapeH = 772f, PieceH = 56f, SlideH = 27f; 
        /// <summary>How tall the part for what's picked is.</summary>
        float ShapeCtxH(HutDesign d)
        {
            if (shapeSel < 0 || shapeSel >= d.Count) return possess.huts.Count > 1 ? 90f : 42f; var p = d.pieces[shapeSel]; var k = p.kind; bool posts = k == PieceKind.Posts;
            int n = 4 + (p.Flat ? 1 : 0) + (k == PieceKind.Box || k == PieceKind.Round || !p.Flat && k != PieceKind.Wedge ? 1 : 0) + (k == PieceKind.Box || posts || k == PieceKind.Pyramid ? 1 : 0) + (p.Flat ? 0 : 1) + (p.door || p.windows > 0 ? 1 : 0); return 46f + n * SlideH + (posts ? 0f : 47f);
        }
        void ShapeGUI()
        {
            ShapeMarksGUI(); townTip = null; var d = possess.Shape; if (d == null) return; const float gap = 6f; float shapeCtxH = ShapeCtxH(d); float slide = 1f - Mathf.Pow(1f - Mathf.Clamp01((Time.realtimeSinceStartup - shapeAt) / 0.35f), 3f);
            var r = new Rect(TW - TownPW - 16f + (1f - slide) * (TownPW + 40f), 16f, TownPW, 58f + 104f + 3f * PieceH + 2f * gap + 26f + shapeCtxH + 86f); townPanel = new Rect(r.x * townS, r.y * townS, r.width * townS, r.height * townS); EvoUI.Card(r, 20f);
            float x = r.x + TownPad, w = r.width - 2 * TownPad, y = r.y + 14f; bool idle = shapeDo == ShapeDo.None; GUI.Label(new Rect(x, y, w - 44f, 34f), "Shape hut", EvoUI.title);
            GUI.Label(new Rect(x, y, w, 34f), $"{d.Count} / {HutDesign.Most}", tCount); y = r.y + 58f;
            {   // what to begin from
                var q = new Rect(x, y, w, 42f); bool hv = q.Contains(Event.current.mousePosition); baseRowY = q.y; EvoUI.Round(q, hv || basePop ? EvoUI.Hover : EvoUI.Wash, 11f); if (basePop) EvoUI.Round(q, EvoUI.Ink, 11f, 2.5f);
                EvoIcons.Glyph(new Rect(q.x + 10f, q.center.y - 8f, 16f, 16f), EvoIcons.Icon.More, Al(EvoUI.Ink, 0.55f)); GUI.Label(new Rect(q.x + 36f, q.y, 80f, q.height), "Base", tRow); GUI.Label(new Rect(q.x, q.y, q.width - 14f, q.height), BaseLabel(d), tRowR);
                if (TownHit(q) && idle) { basePop = !basePop; styleMenu = false; }
            }
            y += 48f; { bool was = StyleMenuOn; TownStyleRow(new Rect(x, y, w, 42f), possess.StyleOf(possess.townSel)); if (StyleMenuOn && !was) basePop = false; }
            y += 56f; float tw = (w - 2 * gap) / 3f;
            for (int i = 0; i < PieceIcons.Length; i++)
            {   // (the flat ones, then roofs) taken in hand as it's pressed: dragged out and let go, or clicked and then clicked where it goes
                var q = new Rect(x + (i % 3) * (tw + gap), y + (i / 3) * (PieceH + gap), tw, PieceH); bool mine = shapeDo == ShapeDo.Place && placeKind == (PieceKind)i, hv = q.Contains(Event.current.mousePosition), can = shapeDo == ShapeDo.Place || d.Count < HutDesign.Most;
                EvoUI.Round(q, mine ? EvoUI.Ink : hv && can ? EvoUI.Hover : EvoUI.Wash, 11f); EvoIcons.Glyph(new Rect(q.center.x - 13f, q.y + 7f, 26f, 26f), PieceIcons[i], mine ? EvoUI.Paper : Al(EvoUI.Ink, can ? 0.88f : 0.22f)); GUI.Label(new Rect(q.x, q.yMax - 20f, q.width, 16f), PieceNames[i], mine ? tTileOn : can ? tTile : tKey);
                if (TownPressed(q)) ShapeTake((PieceKind)i);
            }
            if (shapeDo == ShapeDo.Place && Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition)) ShapePutBack();
            y += 3 * PieceH + 2 * gap + 13f; EvoUI.Round(new Rect(x, y, w, 1f), EvoUI.Hairline, 0f); y += 13f;
            if (shapeSel >= 0 && shapeSel < d.Count) ShapeCtx(new Rect(x, y, w, shapeCtxH), idle); else ShapeWhole(new Rect(x, y, w, shapeCtxH), idle);
            y = r.yMax - 16f - 44f - 13f; EvoUI.Round(new Rect(x, y, w, 1f), EvoUI.Hairline, 0f); y += 13f;
            if (TownGlyph(new Rect(x, y, 46f, 44f), EvoIcons.Icon.Undo, possess.ShapeCanUndo, "Undo (Ctrl+Z)") && idle) possess.ShapeUndo(liveRun);
            if (TownGlyph(new Rect(x + 52f, y, 46f, 44f), EvoIcons.Icon.Redo, possess.ShapeCanRedo, "Redo (Ctrl+Y)") && idle) possess.ShapeRedo(liveRun);
            {
                var q = new Rect(x + 106f, y, w - 106f, 44f); bool hv = q.Contains(Event.current.mousePosition); EvoUI.Round(q, hv ? new Color(0.17f, 0.5f, 0.3f) : new Color(0.21f, 0.58f, 0.36f), 11f); GUI.Label(q, "Done", EvoUI.centreLight); if (TownHit(q) && idle) { possess.ShapeClose(liveRun); return; }
            }
            { int n0 = possess.TownEdits; TownStylePop(r); possess.ShapeStyled(n0); }
            if (basePop) ShapeBases(r);
            if (townTip != null) { float tipW = EvoUI.centreLight.CalcSize(new GUIContent(townTip)).x + 24f; var tp = new Rect(Mathf.Min(Event.current.mousePosition.x, r.x) - tipW - 10f, Mathf.Clamp(Event.current.mousePosition.y - 14f, 10f, TH - 40f), tipW, 28f); EvoUI.Round(tp, Al(EvoUI.Ink, 0.94f), 14f); GUI.Label(tp, townTip, EvoUI.centreLight); }
            if (shapeDo == ShapeDo.Slide && GUIUtility.hotControl == 0) { shapeDo = ShapeDo.None; if (possess.Shape.Key != shapeStart.Key) possess.ShapeKept(shapeWas0); else possess.ShapeLetBe(shapeStart); }
        }

        /// <summary>No shape picked: the whole building.</summary>
        void ShapeWhole(Rect r, bool idle)
        {
            bool any = possess.Shape.Count > 0; if (TownFlat(new Rect(r.x, r.y, r.width, 42f), "Save", any) && idle) { string no = HutDesignStore.Keep(possess.Shape); TownSay(no ?? "Saved", no != null); }
            if (possess.huts.Count > 1 && TownFlat(new Rect(r.x, r.y + 48f, r.width, 42f), "Use for all huts", any) && idle) { possess.ShapeForAll(); TownSay("All huts changed", false); }
        }

        /// <summary>Change the shape that's picked, as one step.</summary>
        void ShapeSet(System.Func<HutPiece, HutPiece> f) { var d = possess.Shape.Copy(); d.pieces[shapeSel] = f(d.pieces[shapeSel]); possess.ShapeTo(d.Fix()); }

        void ShapeCtx(Rect r, bool idle)
        {
            float x = r.x, y = r.y, w = r.width; var p = possess.Shape.pieces[shapeSel]; var k = p.kind; EvoIcons.Glyph(new Rect(x, y + 5f, 28f, 28f), PieceIcons[(int)k], Al(EvoUI.Ink, 0.9f)); GUI.Label(new Rect(x + 38f, y, 120f, 38f), PieceNames[(int)k], tHeadM);
            if (TownGlyph(new Rect(x + w - 86f, y, 40f, 38f), EvoIcons.Icon.UiCopy, possess.Shape.Count < HutDesign.Most, "Duplicate (Ctrl+D)") && idle) { ShapeTwin(); return; }
            if (TownGlyph(new Rect(x + w - 40f, y, 40f, 38f), EvoIcons.Icon.Trash, true, "Delete (Del)") && idle) { ShapeDelete(); return; }
            y += 46f; if (GUIUtility.hotControl == 0 && Event.current.type == EventType.MouseDown && idle) { shapeWas0 = possess.TownNow(); shapeStart = possess.Shape; }
            var q = p; string M(float v) => $"{v:0.0#} m"; string Pc(float v) => $"{v * 100f:0}%";
            float S(string label, float v, float lo, float hi, string shown) { float n = ShapeSlider(new Rect(x, y, w, SlideH), label, v, lo, hi, shown); y += SlideH; return n; }
            q.w = S("Width", p.w, HutDesign.SizeMin, HutDesign.SizeMax, M(p.w)); q.d = S("Length", p.d, HutDesign.SizeMin, HutDesign.SizeMax, M(p.d)); q.h = S("Height", p.h, HutDesign.LowMin(k), HutDesign.HighMax(k), M(p.h)); float turn = S("Turn", p.turn, 0f, 359f, $"{p.turn:0}°");
            if (p.Flat) q.taper = S("Taper", p.taper, 0f, 0.6f, Pc(p.taper)); if (k == PieceKind.Box || k == PieceKind.Round || !p.Flat && k != PieceKind.Wedge) q.curve = S(p.Flat ? "Bulge" : "Curve", p.curve, -1f, 1f, Pc(p.curve)); if (k == PieceKind.Box || k == PieceKind.Posts || k == PieceKind.Pyramid) q.corner = S("Corners", p.corner, 0f, 1f, Pc(p.corner)); if (!p.Flat) q.eave = S("Eaves", p.eave, 0f, 0.4f, M(p.eave));
            if (p.door || p.windows > 0) q.side = S(p.door ? "Door side" : "Side", p.side, 0f, 359f, $"{p.side:0}°");
            if (GUIUtility.hotControl != 0 && (shapeDo == ShapeDo.None || shapeDo == ShapeDo.Slide) && (!q.Equals(p) || Mathf.Abs(turn - p.turn) > 0.01f)) { if (shapeDo == ShapeDo.None) { shapeDo = ShapeDo.Slide; } ShapeSlid(q, turn - p.turn); }
            y += 9f; if (k == PieceKind.Posts) return;
            if (p.Doors)
            {   // a door; windows, fewer or more; what it's covered with
                bool On(Rect b, EvoIcons.Icon ic, bool on, string tip) { bool hv = b.Contains(Event.current.mousePosition); EvoUI.Round(b, on ? EvoUI.Ink : hv ? EvoUI.Hover : EvoUI.Wash, 11f); EvoIcons.Glyph(new Rect(b.center.x - 11f, b.center.y - 11f, 22f, 22f), ic, on ? EvoUI.Paper : Al(EvoUI.Ink, 0.85f)); if (hv) townTip = tip; return TownHit(b) && idle; }
                if (On(new Rect(x, y, 40f, 38f), EvoIcons.Icon.UiDoor, p.door, "Door")) { ShapeSet(v => { v.door = !v.door; return v; }); return; }
                var wr = new Rect(x + 46f, y, 108f, 38f); EvoUI.Round(wr, EvoUI.Wash, 11f); EvoIcons.Glyph(new Rect(wr.x + 33f, wr.y + 9f, 20f, 20f), EvoIcons.Icon.UiWindow, Al(EvoUI.Ink, 0.85f)); GUI.Label(new Rect(wr.x + 55f, wr.y, 20f, wr.height), p.windows.ToString(), tNum); if (wr.Contains(Event.current.mousePosition)) townTip = "Windows";
                foreach (int s in new[] { -1, 1 }) { var b = new Rect(s < 0 ? wr.x : wr.xMax - 32f, wr.y, 32f, wr.height); bool can = s < 0 ? p.windows > 0 : p.windows < 4; if (can && b.Contains(Event.current.mousePosition)) EvoUI.Round(b, EvoUI.Hover, 11f); GUI.Label(b, s < 0 ? "−" : "+", can ? tNum : tNumOff); if (TownHit(b) && can && idle) { ShapeSet(v => { v.windows += s; return v; }); return; } }
            }
            float cw = p.Doors ? 48f : w * 0.5f - 1f, cx = x + w - 2f * cw;
            for (int s = 0; s < 2; s++) { bool wall = s == 0, on = p.AsWall == wall; var b = new Rect(cx + s * cw, y, cw, 38f); bool hv = b.Contains(Event.current.mousePosition); EvoUI.Round(b, on ? EvoUI.Ink : hv ? EvoUI.Hover : EvoUI.Wash, 11f); GUI.Label(b, wall ? "Wall" : "Roof", on ? tTileOnC : tTile); if (hv) townTip = wall ? "Cover with wall" : "Cover with roofing"; if (TownHit(b) && !on && idle) { ShapeSet(v => { v.cover = wall ? 1 : 2; return v; }); return; } }
        }
        GUIStyle _tHeadM, _tNumOff, _tTileOnC; GUIStyle tHeadM => _tHeadM ??= new GUIStyle(tHead) { alignment = TextAnchor.MiddleLeft }; GUIStyle tNumOff => _tNumOff ??= new GUIStyle(tNum) { normal = { textColor = Al(EvoUI.Ink, 0.25f) } }; GUIStyle tTileOnC => _tTileOnC ??= new GUIStyle(tTile) { normal = { textColor = EvoUI.Paper } };

        /// <summary>One line of the panel: name, slider (filled from its middle when it goes both ways), value.</summary>
        float ShapeSlider(Rect r, string label, float v, float lo, float hi, string shown)
        {
            GUI.Label(new Rect(r.x, r.y, 80f, r.height), label, tSlide); GUI.Label(new Rect(r.xMax - 60f, r.y, 60f, r.height), shown, tSlideR);
            var tr = new Rect(r.x + 80f, r.center.y - 3f, r.width - 80f - 58f, 6f); float f = Mathf.InverseLerp(lo, hi, v), f0 = lo < 0f ? 0.5f : 0f, kx = tr.x + tr.width * f; bool hv = r.Contains(Event.current.mousePosition);
            EvoUI.Round(tr, Al(EvoUI.Ink, 0.12f), 3f); float a = tr.x + tr.width * Mathf.Min(f, f0), b = tr.x + tr.width * Mathf.Max(f, f0); if (b - a > 1f) EvoUI.Round(new Rect(a, tr.y, b - a, 6f), EvoUI.Ink, 3f); if (lo < 0f) EvoUI.Round(new Rect(tr.center.x - 1f, tr.y - 3f, 2f, 12f), Al(EvoUI.Ink, 0.3f), 1f);
            float kr = hv ? 8.5f : 7.5f; var kn = new Rect(kx - kr, tr.center.y - kr, 2f * kr, 2f * kr); EvoUI.Round(kn, EvoUI.Ink, kr); EvoUI.Round(new Rect(kn.x + 2f, kn.y + 2f, kn.width - 4f, kn.height - 4f), EvoUI.Paper, kr - 2f);
            return SliderPull(tr, new Rect(tr.x - 10f, r.y, tr.width + 20f, r.height), v, lo, hi);
        }
        GUIStyle _tSlide, _tSlideR; GUIStyle tSlide => _tSlide ??= new GUIStyle(tRow) { fontSize = 13 }; GUIStyle tSlideR => _tSlideR ??= new GUIStyle(tRowR) { fontSize = 13, normal = { textColor = EvoUI.InkSoft } };

        /// <summary>What a design is called: a base's or a saved one's name while it's just as that is.</summary>
        string BaseLabel(HutDesign d)
        {
            if (d.Count == 0) return "Empty"; var cu = world.nests.HutCulture(possess.shaping); int key; unchecked { key = d.Key * 31 + (cu?.Key ?? 0) + HutDesignStore.All.Count; } if (key == labelKey && label != null) return label; labelKey = key; int k = d.Key;
            for (int i = 0; i < baseMade.Length; i++) if (BaseOf(i, cu).Key == k) return label = HutDesign.BaseNames[i];
            foreach (var o in HutDesignStore.All) if (o.Key == k) return label = o.name;
            return label = world.nests.HutAsBuilt(possess.shaping).Key == k ? "Original" : "Custom";
        }
        int labelKey; string label;

        /// <summary>A slider's been moved: from how it was when it was taken hold of.</summary>
        void ShapeSlid(HutPiece q, float turned)
        {
            var d = possess.Shape.Copy(); d.pieces[shapeSel] = q; if (Mathf.Abs(turned) > 0.01f) d.Turn(shapeSel, turned); d.Fix(); if (d.Key != possess.Shape.Key) possess.ShapeDrag(d);
        }

        /// <summary>What to begin from, beside the panel: nothing, the tribe's own buildings, those of two levels, and the ones you've saved.</summary>
        void ShapeBases(Rect panel)
        {
            const int cols = 4; const float pad = 12f, tw = 88f, th = 88f, gap = 6f; var mine = HutDesignStore.All; int n = 1 + HutDesign.BaseNames.Length + mine.Count, rows = (n + cols - 1) / cols; float w = cols * tw + (cols - 1) * gap + 2 * pad, h = 2 * pad + rows * th + (rows - 1) * gap;
            var r = new Rect(panel.x - w - 10f, Mathf.Min(baseRowY - 8f, TH - h - 8f), w, h); basePopR = new Rect(r.x * townS, r.y * townS, r.width * townS, r.height * townS); EvoUI.Card(r, 16f); var cu = world.nests.HutCulture(possess.shaping);
            for (int i = 0; i < n; i++)
            {
                var q = new Rect(r.x + pad + (i % cols) * (tw + gap), r.y + pad + (i / cols) * (th + gap), tw, th); int b = i - 1, s = b - HutDesign.BaseNames.Length; bool hv = q.Contains(Event.current.mousePosition); EvoUI.Round(q, hv ? EvoUI.Hover : EvoUI.Wash, 11f);
                var d = b < 0 ? null : s < 0 ? BaseOf(b, cu) : mine[s]; if (d != null && Event.current.type == EventType.Repaint) { var t = BaseThumb(d, cu); if (t != null) GUI.DrawTexture(new Rect(q.center.x - 40f, q.y + 3f, 80f, 64f), t); }
                if (d == null) { var c0 = new Vector2(q.center.x, q.y + 36f); ScreenLine(c0 - new Vector2(10f, 0f), c0 + new Vector2(10f, 0f), 3f, Al(EvoUI.Ink, 0.5f)); ScreenLine(c0 - new Vector2(0f, 10f), c0 + new Vector2(0f, 10f), 3f, Al(EvoUI.Ink, 0.5f)); }
                GUI.Label(new Rect(q.x, q.yMax - 22f, tw, 18f), b < 0 ? "Empty" : d.name, tTile);
                if (s >= 0 && hv) { var x = new Rect(q.xMax - 26f, q.y + 4f, 22f, 22f); if (TownGlyph(x, EvoIcons.Icon.Trash, true, "Delete", 14f)) { HutDesignStore.Drop(s); return; } }
                if (!TownHit(q)) continue; basePop = false; shapeSel = -1; possess.ShapeTo(d != null ? d.Copy() : new HutDesign { name = "Empty" }); return;
            }
        }
        readonly HutDesign[] baseMade = new HutDesign[9]; CampCulture baseFor;
        HutDesign BaseOf(int i, CampCulture c) { if (c != baseFor) { baseFor = c; System.Array.Clear(baseMade, 0, baseMade.Length); } return baseMade[i] ??= HutDesign.Base(i, c); }

        readonly Dictionary<int, Texture2D> thumbs = new Dictionary<int, Texture2D>(); readonly Dictionary<int, System.Threading.Tasks.Task<Color32[]>> thumbJobs = new Dictionary<int, System.Threading.Tasks.Task<Color32[]>>();
        /// <summary>A small picture of a design as it'd be built here (null till it's made).</summary>
        Texture2D BaseThumb(HutDesign d, CampCulture c)
        {
            if (c == null) return null; const int W = 160, H = 128; int key; unchecked { key = d.Key * 31 + c.Key; } if (thumbs.TryGetValue(key, out var t)) return t;
            if (!thumbJobs.TryGetValue(key, out var job)) { if (thumbJobs.Count >= 3) return null; thumbJobs[key] = job = CampHut.Picture(d, c, W, H); }
            if (Application.isBatchMode) job.Wait(); else if (!job.IsCompleted) return null; thumbJobs.Remove(key);
            if (thumbs.Count > 80) { foreach (var o in thumbs.Values) Destroy(o); thumbs.Clear(); }
            if (job.IsFaulted) { Debug.LogWarning("No picture of a hut: " + job.Exception.InnerException); return thumbs[key] = null; }
            t = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave }; t.SetPixels32(job.Result); t.Apply(); thumbs[key] = t; return t;
        }

        static readonly (string, string)[] KShape = { ("Click", "Select"), ("Right-drag", "Rotate view"), ("Scroll", "Zoom"), ("Esc", "Back") }, KShapeSel = { ("Drag", "Move"), ("R", "Turn"), ("Del", "Delete"), ("Right-drag", "Rotate view") }, KShapePlace = { ("Click", "Place"), ("Right-drag", "Rotate view"), ("Esc", "Cancel") }, KShapeRing = { ("Click", "Add"), ("Esc", "Cancel") }, KShapeDo = { ("Shift", "No snapping"), ("Esc", "Cancel") };
        (string, string)[] ShapeKeysNow() => ringOn ? KShapeRing : shapeDo == ShapeDo.Place ? KShapePlace : shapeDo != ShapeDo.None && shapeDo != ShapeDo.Press && shapeDo != ShapeDo.Slide ? KShapeDo : shapeSel >= 0 ? KShapeSel : KShape;
    }
}
