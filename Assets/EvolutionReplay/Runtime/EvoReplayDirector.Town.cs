using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Editing the village (EvoPossession.Town, TRIBAL.md section 13): the view from above, the pointer, the marks on
    /// the ground and the panel down the right of the screen. The camera glides up over the home; WASD, the middle button or
    /// a drag on open ground pans, the wheel zooms, Q / E turn it. Everything shows as it will stand while you move it, green
    /// where it can go, red (and why) where it can't.</summary>
    public partial class EvoReplayDirector
    {
        bool townView, townSun, townSavedSun, townSavedTilt, townSavedDof, townWheel;
        float townSavedPitch, townSavedDist, townSavedYaw, townAt; int townSavedFollow;
        Rect townPanel;                                    // the panel (screen pixels, top-left origin): clicks there aren't the world's
        float townS = 1f;                                  // the panel's scale: bigger on a tall screen
        float TW => SW / townS;
        float TH => SH / townS;
        const float TownPW = 288f, TownPad = 16f, TurnStep = 15f, KnobPx = 17f;

        /// <summary>What the pointer does this frame.</summary>
        struct TownPtr { public Vector2 mp; public bool down, held, up, rdown, rup, shift; public float wheel; }
        enum TownDo { None, Press, Move, Turn, Pan, Node }
        TownDo townDo; EvoPossession.TownThing townHover; bool townKnobHot;
        Vector2 townPress, townRPress, townLast; object townWas; Vector3 townGrip, townFrom, townFront0; float townTurned; string townWhy;
        string townSaid; bool townSaidBad; float townSaidAt = -100f;
        readonly List<EvoPossession.TownThing> townThings = new List<EvoPossession.TownThing>();

        Vector3? townSaidPos;
        void TownSay(string s, bool bad, Vector3? at = null) { townSaid = s; townSaidPos = at; townSaidBad = bad; townSaidAt = Time.realtimeSinceStartup; }

        Vector3 HomeUnity() { ref var k = ref liveRun.k; return EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ)); }

        // ------------------------------------------------------------ each frame
        /// <summary>After the camera's flags are set: in and out of the view, the keys, the pointer, the marks.</summary>
        void TownFrame()
        {
            if (possess.Planning && (!possess.Active || liveRun == null || !liveRun.k.homeOn)) possess.AbandonTown();
            bool on = liveRun != null && possess.Active && possess.Planning && liveView;
            if (on && !townView) TownEnter(); else if (!on && townView) TownLeave();
            townWheel = false;
            TownPaper(on);
            if (!on) return;
            rig.possessed = false; rig.toolMouse = true;       // the keys pan the camera, the left button is the tools'
            var kb = Keyboard.current; var m = Mouse.current;
            if (ShapeFrame(kb, m)) return;                     // (a hut's being shaped: EvoReplayDirector.Design)
            TownCamera();
            if (kb != null) TownKeys(kb);
            if (!possess.Planning) return;                     // (Done, by a key)
            if (m != null)
                TownPointer(new TownPtr { mp = m.position.ReadValue(), down = m.leftButton.wasPressedThisFrame, held = m.leftButton.isPressed, up = m.leftButton.wasReleasedThisFrame,
                    rdown = m.rightButton.wasPressedThisFrame, rup = m.rightButton.wasReleasedThisFrame, wheel = m.scroll.ReadValue().y, shift = kb != null && kb.shiftKey.isPressed });
            DrawTownMarks();
        }

        /// <summary>The pointer as the checks move it (no mouse in batch mode): see EvoTownShots.</summary>
        internal void TownDrive(Vector2 mp, bool down, bool held, bool up, float wheel = 0f, bool shift = false, bool rdown = false, bool rup = false)
            => TownPointer(new TownPtr { mp = mp, down = down, held = held, up = up, wheel = wheel, shift = shift, rdown = rdown, rup = rup });

        void TownEnter()
        {
            townView = true; townDo = TownDo.None; townHover = default; townSaidAt = -100f; townAt = Time.realtimeSinceStartup;
            townSavedPitch = rig.pitch; townSavedDist = rig.distance; townSavedYaw = rig.yaw; townSavedFollow = rig.followId;
            townSavedSun = lighting.fullSun; townSavedTilt = tiltShift; townSavedDof = lighting.depthOfField;
            SetTiltShift(false); lighting.depthOfField = false; townSun = true;
            possess.townWet = p => world.SpotAt(p).wet; possess.townDeep = TorchDeep; possess.townLand = OnMyLand;
            rig.followId = -1; rig.cinematic = false;
            TownFrameAll();
        }

        void TownLeave()
        {
            townView = false; ShapeOut(); townHover = default; townDo = TownDo.None; wallHoverOn = false; hoverNode = -1; dragIdx = -1; treeHoverOn = false;
            rig.pitch = townSavedPitch; rig.distance = townSavedDist; rig.yaw = townSavedYaw; rig.followId = townSavedFollow >= 0 ? townSavedFollow : possess.id;
            lighting.fullSun = townSavedSun; SetTiltShift(townSavedTilt); lighting.depthOfField = townSavedDof;
        }

        /// <summary>The whole village in the part of the screen the panel leaves free.</summary>
        void TownFrameAll()
        {
            // the box round everything near home, as the camera will see it, in the middle of the free part of the screen
            var home = HomeUnity(); var up = home.normalized;
            var right = Vector3.ProjectOnPlane(cam.transform.right, up).normalized; var fwd = Vector3.Cross(right, up);
            float x0 = -6f, x1 = 6f, y0 = -6f, y1 = 6f;
            possess.TownThings(townThings);
            foreach (var t in townThings)
            {
                var d = possess.TownAt(liveRun, t) - home; float s = possess.TownSize(t), x = Vector3.Dot(d, right), y = Vector3.Dot(d, fwd);
                if (d.magnitude > 24f) continue;             // (an outpost, a far weir: pan or zoom out for those)
                x0 = Mathf.Min(x0, x - s); x1 = Mathf.Max(x1, x + s); y0 = Mathf.Min(y0, y - s); y1 = Mathf.Max(y1, y + s);
            }
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            townS = Mathf.Max(1f, SH / 1000f);
            float free = (SW - (TownPW + 16f) * townS) / SH;             // the free part's width over the screen's height
            rig.distance = Mathf.Max((y1 - y0) * 0.5f + 2.8f, ((x1 - x0) * 0.5f + 1.5f) / free) / tan;
            float off = (TownPW + 16f) * townS / SH * rig.distance * tan;
            var p = home + right * ((x0 + x1) * 0.5f + off) + fwd * ((y0 + y1) * 0.5f - 1.6f);
            rig.target = p.normalized * (data.planet.R + world.WaterOrGroundP(p));
        }

        /// <summary>The camera tips over to look down (half a second), daylight while it's wanted, and it never strays far.</summary>
        void TownCamera()
        {
            float u = Mathf.Clamp01((Time.realtimeSinceStartup - townAt) / 0.5f);
            if (u < 1f || townPitching) { rig.pitch = Mathf.Lerp(townSavedPitch, 84f, Mathf.SmoothStep(0f, 1f, u)); townPitching = u < 1f; }
            lighting.fullSun = townSun;
            var home = HomeUnity(); float far = 45f;
            foreach (var o in possess.outposts) far = Mathf.Max(far, (o - home).magnitude + 12f);
            var d = rig.target - home;
            if (d.magnitude > far) { var p = home + d.normalized * far; rig.target = p.normalized * (data.planet.R + world.WaterOrGroundP(p)); }
            rig.distance = Mathf.Clamp(rig.distance, 9f, 130f);
        }
        bool townPitching;

        /// <summary>The world outside your land turned to paper (EvoPaper), out from the home as the view opens and back in as
        /// it closes: 0 none, 1 as far as you can see.</summary>
        float townPaper;
        /// <summary>Is there water here that what's being laid can't go in: a path runs over it (a walkway), a torch stands in the
        /// shallows or on a deck, a wall not at all.</summary>
        bool WetFor(Vector3 p) => possess.wallKind == EvoPossession.PlanPath ? false : possess.wallKind == EvoPossession.PlanTorch ? TorchDeep(p) : world.SpotAt(p).wet;
        bool TorchDeep(Vector3 p) { var s = world.SpotAt(p); return s.wet && s.surf - s.terrain > 1.4f && !(world.nests != null && world.nests.DeckAt(p, out _)); }
        const float TownPaperIn = 0.8f, TownPaperOut = 0.4f, TownPaperFar = 330f, TownPaperAmount = 0.72f;      // (some of its own colour left)
        bool TownPapered => townPaper > 0f && paper != null && paper.Available && paper.land && paper.enabled;
        void TownPaper(bool on)
        {
            if (paper == null || creatorOpen || (!on && townPaper <= 0f)) return;
            townPaper = Mathf.Clamp01(townPaper + Time.unscaledDeltaTime * (on ? 1f / TownPaperIn : -1f / TownPaperOut));
            if (townPaper <= 0f || liveRun == null) { townPaper = 0f; paper.enabled = false; paper.land = false; paper.marks = null; return; }
            paper.enabled = true; paper.land = true; paper.amount = TownPaperAmount;
            if (on) { paper.marks = EnsureOverlay() ? overlay : null; paper.centre = NodeWorld(HomeUnity()); paper.up = paper.centre.normalized; } else paper.marks = null;
            paper.wave = TownPaperFar * townPaper * townPaper;
        }

        static readonly Key[] ToolKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6 };

        void TownKeys(Keyboard kb)
        {
            bool ctrl = kb.ctrlKey.isPressed || kb.leftCommandKey.isPressed || kb.rightCommandKey.isPressed, shift = kb.shiftKey.isPressed;
            bool busy = townDo == TownDo.Move || townDo == TownDo.Turn || townDo == TownDo.Node;
            if (kb.rKey.wasPressedThisFrame) TownTurnBy(shift ? -TurnStep : TurnStep);
            if (kb.lKey.wasPressedThisFrame) townSun = !townSun;
            if (busy)
            {   // Esc puts back what's in hand
                if (kb.escapeKey.wasPressedThisFrame) TownPutBack();
                return;
            }
            for (int i = 0; i < ToolKeys.Length; i++) if (kb[ToolKeys[i]].wasPressedThisFrame) TownTool((EvoPossession.TownTool)i);
            if (ctrl && kb.zKey.wasPressedThisFrame) { if (shift) possess.TownRedo(liveRun); else possess.TownUndo(liveRun); }
            else if (ctrl && kb.yKey.wasPressedThisFrame) possess.TownRedo(liveRun);
            else if (kb.backspaceKey.wasPressedThisFrame && possess.townTool != EvoPossession.TownTool.Arrange) possess.TownUndo(liveRun);
            if (kb.fKey.wasPressedThisFrame) TownFrameAll();
            if (kb.deleteKey.wasPressedThisFrame || (kb.backspaceKey.wasPressedThisFrame && possess.townTool == EvoPossession.TownTool.Arrange)) { if (possess.TownRemoves(possess.townSel)) possess.TownRemove(liveRun, possess.townSel); }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) TownEnterKey();
            else if (kb.escapeKey.wasPressedThisFrame) TownEsc();
        }

        /// <summary>Enter finishes a path being laid; otherwise you're done.</summary>
        void TownEnterKey()
        {
            if (possess.wallKind == EvoPossession.PlanPath && possess.wallDraft.Count >= 2) possess.TownFinish(liveRun);
            else possess.CloseTown(liveRun);
        }

        /// <summary>Esc steps back: what's picked is let go, then the tool, then the view (your changes stay).</summary>
        void TownEsc()
        {
            if (StyleMenuOn) styleMenu = false;
            else if (possess.townSel.Is) possess.townSel = default;
            else if (possess.townTool != EvoPossession.TownTool.Arrange) TownTool(EvoPossession.TownTool.Arrange);
            else possess.CloseTown(liveRun);
        }

        void TownTool(EvoPossession.TownTool t)
        {
            string no = possess.TownToolLock(t);
            if (no != null) { TownSay(no, true); return; }
            townSaidAt = -100f;
            if (t != possess.townTool) { possess.TownPick(liveRun, t); townDo = TownDo.None; dragIdx = -1; }
        }

        void TownTurnBy(float deg)
        {
            var t = possess.townSel;
            if (townDo == TownDo.Move) { possess.TownTurn(liveRun, t, deg); return; }        // (in hand: checked when it's put down)
            if (townDo != TownDo.None) return;
            if (!t.Is) { TownSay("Nothing selected", false); return; }
            if (!EvoPossession.TownTurns(t)) return;
            possess.TownTurnStep(liveRun, t, deg);
        }

        void TownPutBack()
        {
            if (townDo == TownDo.Move || townDo == TownDo.Turn) possess.TownLetBe(liveRun, townWas);
            else if (townDo == TownDo.Node && dragList != null && dragIdx >= 0 && dragIdx < dragList.Count) { dragList[dragIdx] = dragFrom; dragIdx = -1; possess.townHeld = false; }
            townDo = TownDo.None; townWhy = null;
        }

        // ------------------------------------------------------------ the pointer
        /// <summary>The thing under the pointer: the one whose ground (or, seen from above, its roof) it's most in the middle of.</summary>
        EvoPossession.TownThing TownUnder(Vector3 hit)
        {
            possess.TownThings(townThings);
            var home = HomeUnity(); float R = home.magnitude;
            var cp = cam.transform.position; float alt = Mathf.Max(2f, (cp - hit).magnitude);
            var roof = Vector3.Lerp(hit, cp, Mathf.Min(0.3f, 1.3f / alt)).normalized * R; var foot = hit.normalized * R;
            EvoPossession.TownThing best = default; float bs = 1f;
            foreach (var t in townThings)
            {
                float s;
                if (t.kind == EvoPossession.TownKind.Camp && possess.Walled(t.i))
                {
                    s = Mathf.Min(possess.WallDist(t.i, foot), possess.WallDist(t.i, roof)) / 1.0f;
                    if (possess.wallClosed[t.i] && Inside(possess.walls[t.i], foot)) s = Mathf.Min(s, 0.98f);
                }
                else
                {
                    var at = possess.TownAt(liveRun, t).normalized * R; float r = possess.TownSize(t);
                    s = (foot - at).magnitude / r;
                    if (t.kind != EvoPossession.TownKind.Nest) s = Mathf.Min(s, (roof - at).magnitude / r);
                }
                if (s < bs) { bs = s; best = t; }
            }
            return best;
        }

        static bool Inside(List<Vector3> w, Vector3 p)
        {
            EvoPlanet.Frame(p, out var e, out var n, out _); bool on = false;
            for (int q = 0, j = w.Count - 1; q < w.Count; j = q++)
            {
                float ax = Vector3.Dot(w[q] - p, e), ay = Vector3.Dot(w[q] - p, n), bx = Vector3.Dot(w[j] - p, e), by = Vector3.Dot(w[j] - p, n);
                if ((ay > 0f) != (by > 0f) && 0f < (bx - ax) * (0f - ay) / (by - ay) + ax) on = !on;
            }
            return on;
        }

        /// <summary>Where the handle that turns the picked thing is: out past its ring, on the side its front looks.</summary>
        Vector3 TownKnob(EvoPossession.TownThing t)
        {
            var at = possess.TownAt(liveRun, t);
            return NodeWorld(at + possess.FrontOf(liveRun, t) * (possess.TownSize(t) + 1.15f));
        }

        void TownPointer(TownPtr p)
        {
            var gp = new Vector2(p.mp.x, SH - p.mp.y);
            bool overUI = (townPanel.Contains(gp) || (StyleMenuOn && stylePop.Contains(gp))) && townDo == TownDo.None;
            if (styleMenu && !overUI && (p.down || p.rdown)) styleMenu = false;
            wallHoverOn = !overUI && world.RayToSurface(cam.ScreenPointToRay(p.mp), out wallHover, rig.MaxDistance + data.planet.R * 3f);
            float homeR = HomeUnity().magnitude;
            var hit = wallHover;
            if (wallHoverOn) wallHover = wallHover.normalized * homeR;       // (as the sim has things: on its sphere)
            townWheel = townDo == TownDo.Move;
            if (possess.townSel.Is && !possess.TownHas(possess.townSel)) possess.townSel = default;
            if (townDo == TownDo.Pan)
            {
                if (!p.held) { townDo = TownDo.None; return; }
                float mpp = 2f * rig.distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / SH; var up = rig.target.normalized;
                var d = p.mp - townLast; townLast = p.mp;
                var q = rig.target - (Vector3.ProjectOnPlane(cam.transform.right, up).normalized * d.x + Vector3.ProjectOnPlane(cam.transform.up, up).normalized * d.y) * mpp;
                rig.target = q.normalized * (data.planet.R + world.WaterOrGroundP(q));
                return;
            }
            if (possess.townTool == EvoPossession.TownTool.Arrange) TownArrange(p, hit, overUI); else TownDraw(p, overUI);
        }

        /// <summary>Move and turn: press on a thing and drag it; click it to pick it out; drag its handle to turn it.</summary>
        void TownArrange(TownPtr p, Vector3 hit, bool overUI)
        {
            var sel = possess.townSel;
            if (townDo == TownDo.Press && p.held && (p.mp - townPress).sqrMagnitude > 25f)
            {
                if (EvoPossession.TownMoves(sel)) { townWas = possess.TownGrab(liveRun, sel, true); townDo = TownDo.Move; townWheel = true; }
                else { TownSay("The nest can't be moved", false); townDo = TownDo.Pan; townLast = p.mp; return; }
            }
            if (townDo == TownDo.Move)
            {
                if (wallHoverOn) possess.TownMove(liveRun, sel, (wallHover + townGrip).normalized * townFrom.magnitude);
                if (Mathf.Abs(p.wheel) > 0.01f) possess.TownTurn(liveRun, sel, p.wheel > 0f ? TurnStep : -TurnStep);
                townWhy = possess.TownWhyNot(liveRun, sel, possess.TownAt(liveRun, sel));
                if (p.held) return;
                townDo = TownDo.None; townWhy = null;
                string no = possess.TownDrop(liveRun, sel, townWas);
                if (no != null) TownSay(no, true, possess.TownAt(liveRun, sel));
                return;
            }
            if (townDo == TownDo.Turn)
            {
                var at = possess.TownAt(liveRun, sel); var up = at.normalized;
                var d = Vector3.ProjectOnPlane(wallHover - at, up);
                if (wallHoverOn && d.sqrMagnitude > 0.04f)
                {
                    float a = Vector3.SignedAngle(townFront0, d, up);
                    if (!p.shift) a = Mathf.Round(a / TurnStep) * TurnStep;
                    if (Mathf.Abs(Mathf.DeltaAngle(a, townTurned)) > 0.01f) { possess.TownTurn(liveRun, sel, Mathf.DeltaAngle(townTurned, a)); townTurned = a; }
                }
                townWhy = possess.TownWhyNot(liveRun, sel, at);
                if (p.held) return;
                townDo = TownDo.None; townWhy = null;
                if (Mathf.Abs(townTurned) < 0.01f) { possess.TownLetBe(liveRun, townWas); return; }
                string no = sel.kind == EvoPossession.TownKind.Camp && possess.Walled(sel.i) ? possess.TownWhyNot(liveRun, sel, at) : null;
                if (no != null) { possess.TownLetBe(liveRun, townWas); TownSay(no, true); }
                else possess.TownKeep(liveRun, sel, townWas);
                return;
            }
            if (townDo == TownDo.Press) { if (!p.held) townDo = TownDo.None; return; }
            townHover = overUI || !wallHoverOn ? default : TownUnder(hit);
            townKnobHot = false;
            if (!overUI && EvoPossession.TownTurns(sel))
            {
                var ks = cam.WorldToScreenPoint(TownKnob(sel));
                townKnobHot = ks.z > 0f && ((Vector2)ks - p.mp).magnitude < (KnobPx + 6f) * townS;
                if (townKnobHot) townHover = default;
            }
            if (overUI || !p.down) return;
            townPress = p.mp;
            if (townKnobHot)
            {
                townFront0 = possess.FrontOf(liveRun, sel); townTurned = 0f;
                townWas = possess.TownGrab(liveRun, sel); townDo = TownDo.Turn;
                return;
            }
            possess.townSel = townHover;
            if (townHover.Is) { townDo = TownDo.Press; townFrom = possess.TownAt(liveRun, townHover); townGrip = wallHoverOn ? townFrom - wallHover : Vector3.zero; }
            else { townDo = TownDo.Pan; townLast = p.mp; }
        }

        /// <summary>The tools that set points: paths, torches, the pen, the windbreak; and felling.</summary>
        void TownDraw(TownPtr p, bool overUI)
        {
            townHover = default;
            bool trees = possess.wallKind == EvoPossession.PlanTrees;
            wallHoverWhy = wallHoverOn ? possess.WallWhyNot(liveRun, wallHover, WetFor(wallHover)) : "";
            treeHoverB = trees && !overUI ? TreeUnder(p.mp) : -1; treeHoverOn = treeHoverB >= 0;
            if (treeHoverOn) { ref var kk = ref liveRun.k; treeHover = EvoPlanet.ToUnity(new Vector3((float)kk.bpos[treeHoverB * 3], (float)kk.bpos[treeHoverB * 3 + 1], (float)kk.bpos[treeHoverB * 3 + 2])); }
            if (townDo == TownDo.Node)
            {
                if (dragList == null || dragIdx < 0 || dragIdx >= dragList.Count) { townDo = TownDo.None; dragIdx = -1; possess.townHeld = false; return; }
                bool moved = (p.mp - townPress).sqrMagnitude > 25f || (dragList[dragIdx] - dragFrom).sqrMagnitude > 1e-4f;
                if (moved && wallHoverOn) dragList[dragIdx] = wallHover;
                townWhy = moved ? possess.NodeWhyNot(liveRun, dragList[dragIdx], WetFor(dragList[dragIdx])) : null;
                wallHoverWhy = "";                                 // (no new post follows the pointer)
                if (p.held) return;
                townDo = TownDo.None; possess.townHeld = false;
                if (!moved)
                {   // a click on a point: on a pen's first post it closes it, on a torch it gives it the colour
                    if (!dragPath && dragIdx == 0 && possess.WallClosing(dragFrom)) { possess.Remember(townWas); possess.WallClick(liveRun, dragFrom, false); }
                    else if (!dragPath && possess.wallKind == EvoPossession.PlanTorch) { possess.Remember(townWas); possess.PaintTorch(dragIdx); }
                }
                else if (townWhy != null) { dragList[dragIdx] = dragFrom; TownSay(townWhy, true); }
                else { possess.Remember(townWas); if (dragPath) possess.wallVersion++; }
                dragIdx = -1; townWhy = null;
                return;
            }
            bool onNode = !overUI && !trees && NodeAt(p.mp, out hoverList, out hoverNode);
            if (!onNode) hoverNode = -1;
            if (p.rdown) townRPress = p.mp;
            if (p.rup && !overUI && (p.mp - townRPress).sqrMagnitude < 36f)
            {   // a right click takes a point away
                if (onNode)
                {
                    possess.Remember();
                    if (hoverList == possess.wallDraft) possess.WallRemoveAt(hoverNode);
                    else { hoverList.RemoveAt(hoverNode); if (hoverList.Count < 2) possess.customPaths.Remove(hoverList); possess.wallVersion++; }
                    hoverNode = -1;
                }
                else if (possess.wallDraft.Count > 0 && possess.wallKind == EvoPossession.PlanPath) possess.TownFinish(liveRun);
                return;
            }
            if (overUI || !p.down) return;
            townPress = p.mp;
            if (onNode)
            {
                townWas = possess.TownNow(); townDo = TownDo.Node; dragList = hoverList; dragIdx = hoverNode; dragFrom = dragList[dragIdx]; dragPath = dragList != possess.wallDraft;
                return;
            }
            if (trees) { if (treeHoverOn) { possess.Remember(); possess.TreeToggle(liveRun, treeHoverB); } else { townDo = TownDo.Pan; townLast = p.mp; } return; }
            if (!wallHoverOn) return;
            if (wallHoverWhy != null) { TownSay(wallHoverWhy, true); return; }
            possess.Remember();
            possess.WallClick(liveRun, wallHover, WetFor(wallHover));
        }

        // ------------------------------------------------------------ the marks on the ground (EvoToolOverlay)
        static Color Al(Color c, float a) => new Color(c.r, c.g, c.b, a);
        static readonly Color TownOk = new Color(0.62f, 0.93f, 0.45f), TownNo = new Color(1f, 0.36f, 0.3f), TownPickC = new Color(1f, 0.86f, 0.36f);

        void DrawTownMarks()
        {
            if (!townView || !EnsureOverlay()) return;
            var o = overlay; o.Begin(cam);
            float px = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / SH * townS;
            float W(Vector3 p, float n) => n * px * Vector3.Distance(cam.transform.position, p);      // n pixels, in metres there
            // a dark edge under a line, so it reads on grass, sand and water alike
            void Halo(Vector3 at, float r, float n, Color c, float kind = EvoToolOverlay.Band, float dash = 1f) { for (int q = 0; q < 2; q++) o.Ring(at, r, W(at, n + 3f), Al(EvoUI.Ink, c.a * 0.5f), kind, dash); }
            void Round(EvoPossession.TownThing t, Color c, float n, float grow, float fill, float size = -1f)
            {
                if (t.kind == EvoPossession.TownKind.Camp && possess.Walled(t.i))
                {
                    var w = possess.walls[t.i]; int m = possess.wallClosed[t.i] ? w.Count : w.Count - 1;
                    for (int q = 0; q < m; q++) { o.Line(w[q], w[(q + 1) % w.Count], 0.9f + grow, Al(c, c.a * 0.4f)); o.Line(w[q], w[(q + 1) % w.Count], W(w[q], n), c); }
                    return;
                }
                var at = possess.TownAt(liveRun, t); float r = (size > 0f ? size : possess.TownSize(t)) + grow;
                if (fill > 0f) o.Disc(at, r, Al(c, fill * 0.7f), Al(c, fill));
                Halo(at, r, n, c); o.Ring(at, r, W(at, n), c);
            }
            void Limit(Vector3 at, float r, float d)
            {   // how far from home it can go, once you're near that
                float a = Mathf.Clamp01((d - r + 7f) / 3f); if (a <= 0f) return;
                maxRing = (at, r, a); var c = Al(EvoUI.Paper, a);
                Halo(at, r, 4f, c, EvoToolOverlay.Dashed, 1.4f); o.Ring(at, r, W(at, 4f), c, EvoToolOverlay.Dashed, 1.4f);
            }
            maxRing.a = 0f;
            var sel = possess.townSel;
            bool moving = townDo == TownDo.Move, turning = townDo == TownDo.Turn;
            if (possess.townTool == EvoPossession.TownTool.Arrange)
            {
                if (moving)
                {   // where it may go: the reach, what's in the way, where it came from
                    var home = HomeUnity(); var (_, max) = possess.TownReach(sel);
                    if (sel.kind != EvoPossession.TownKind.Camp || sel.i != SimKernel.CAMP_WEIR)
                    {
                        Limit(home, max, (possess.TownAt(liveRun, sel) - home).magnitude);
                    }
                    possess.TownThings(townThings);
                    var here = possess.TownAt(liveRun, sel); float mine = possess.CrowdSize(sel);
                    foreach (var t in townThings)
                    {   // the ground its neighbours take, as it comes near them: two rings may touch, not cross
                        if (t.Equals(sel) || t.kind == EvoPossession.TownKind.Nest) continue;
                        if (townWhy != null) { if (t.Equals(possess.townBlock)) Round(t, TownNo, 4f, 0f, 0.12f, possess.CrowdSize(t)); continue; }
                        bool wall = t.kind == EvoPossession.TownKind.Camp && possess.Walled(t.i);
                        float gap = (wall ? possess.WallDist(t.i, here) : (possess.TownAt(liveRun, t) - here).magnitude - possess.CrowdSize(t)) - mine, near = Mathf.Clamp01((4.5f - gap) / 2.5f);
                        if (near > 0f) Round(t, Al(EvoUI.Paper, 0.75f * near), 2.5f, 0f, 0f, possess.CrowdSize(t));
                    }
                    o.Ring(townFrom, 0.4f, W(townFrom, 4f), EvoUI.Paper);
                    var at = possess.TownAt(liveRun, sel);
                    if ((at - townFrom).magnitude > possess.TownSize(sel) + 0.6f) o.Line(townFrom, at + (townFrom - at).normalized * possess.CrowdSize(sel), W(townFrom, 3.5f), EvoUI.Paper, EvoToolOverlay.Dashed, 0.8f);
                }
                else if (townHover.Is && !townHover.Equals(sel)) Round(townHover, EvoUI.Paper, 4f, 0f, 0.08f);
                float open = Time.realtimeSinceStartup - townAt;
                if (open < 1.8f && townDo == TownDo.None)
                {   // as it opens, everything that can be moved shows itself
                    possess.TownThings(townThings); float a = Mathf.Sin(Mathf.Clamp01((open - 0.4f) / 1.4f) * Mathf.PI);
                    foreach (var t in townThings) if (EvoPossession.TownMoves(t)) Round(t, Al(TownPickC, 0.9f * a), 3.5f, 0f, 0f);
                }
                if (sel.Is && possess.TownHas(sel))
                {
                    var c = moving || turning ? (townWhy == null ? TownOk : TownNo) : TownPickC;
                    Round(sel, c, 5.5f, 0f, moving || turning ? 0.2f : 0.1f, possess.CrowdSize(sel) + (sel.kind != EvoPossession.TownKind.Hut ? 0.12f : EvoNests.HutLong(sel.i) ? 0.55f : 0.25f));
                    if (EvoPossession.TownTurns(sel) && !moving)
                    {   // the stalk out to its handle
                        var at = possess.TownAt(liveRun, sel); var f = possess.FrontOf(liveRun, sel); float r = possess.TownSize(sel);
                        o.Line(at + f * (sel.kind == EvoPossession.TownKind.Camp && possess.Walled(sel.i) ? r * 0.4f : r), at + f * (r + 1.0f), W(at, 5f), c);
                    }
                }
            }
            else if (possess.wallKind == EvoPossession.PlanTrees)
            {   // the trees that can go, faintly; the picked ones
                ref var k = ref liveRun.k;
                for (int b = 0; b < k.nb; b++)
                {
                    if (k.bfallow[b] != 0 || (k.bkind[b] != SimTables.K_TREE && k.bkind[b] != SimTables.K_NUT)) continue;
                    var at = EvoPlanet.ToUnity(new Vector3((float)k.bpos[b * 3], (float)k.bpos[b * 3 + 1], (float)k.bpos[b * 3 + 2]));
                    if ((at - HomeUnity()).magnitude < EvoPossession.TreeReach && OnMyLand(at) && !possess.treePick.Contains(b)) o.Ring(at, 1.8f, W(at, 3f), Al(EvoUI.Paper, 0.8f));
                }
                foreach (var t in possess.wallDraft) { Halo(t, 1.8f, 5f, TownNo); o.Ring(t, 1.8f, W(t, 5f), TownNo); }
                if (treeHoverOn) { Halo(treeHover, 1.8f, 4f, EvoUI.Paper); o.Ring(treeHover, 1.8f, W(treeHover, 4f), EvoUI.Paper); }
            }
            else
            {
                var home = HomeUnity(); float reach = EvoPossession.WallReach(possess.wallKind);
                if (wallHoverOn) Limit(home, reach, (wallHover - home).magnitude);
                var d = possess.wallDraft;
                if (possess.wallKind == EvoPossession.PlanPath)
                {   // the ones laid already, and the one in hand as wide as it'll be worn
                    foreach (var l in possess.customPaths) for (int q = 0; q + 1 < l.Count; q++) o.Line(l[q], l[q + 1], W(l[q], 3f), Al(EvoUI.Paper, 0.7f));
                    for (int q = 0; q + 1 < d.Count; q++) o.Line(d[q], d[q + 1], 1.1f, new Color(1f, 0.86f, 0.55f, 0.45f));
                }
                if (possess.wallKind != EvoPossession.PlanTorch)
                {
                    int m = possess.wallDraftClosed ? d.Count : d.Count - 1;
                    for (int q = 0; q < m; q++) o.Line(d[q], d[(q + 1) % d.Count], W(d[q], 4.5f), TownPickC, EvoToolOverlay.Dashed, 0.7f);
                    if (wallHoverOn && d.Count > 0 && !possess.wallDraftClosed && townDo == TownDo.None && hoverNode < 0)
                        o.Line(d[d.Count - 1], possess.WallClosing(wallHover) ? d[0] : wallHover, W(wallHover, 4.5f), wallHoverWhy == null ? TownOk : TownNo, EvoToolOverlay.Dashed, 0.7f);
                }
                if (wallHoverOn && townDo == TownDo.None && hoverNode < 0 && !possess.wallDraftClosed)
                    o.Ring(wallHover, possess.wallKind == EvoPossession.PlanTorch ? 0.6f : 0.45f, W(wallHover, 5f), wallHoverWhy == null ? TownOk : TownNo);
            }
            o.Draw(!TownPapered);                              // (over the paper: it draws them)
        }

        // ------------------------------------------------------------ the screen
        GUIStyle tRow, tRowR, tSub, tHead, tCount, tTile, tKey, tNum, tHint, tHintL, tCap;
        (Vector3 at, float r, float a) maxRing;
        void TownStyles()
        {
            if (tHead != null) return;
            tHead = new GUIStyle(EvoUI.heading) { fontSize = 16 };
            tRow = new GUIStyle(EvoUI.body) { fontSize = 15, alignment = TextAnchor.MiddleLeft };
            tRowR = new GUIStyle(EvoUI.body) { fontSize = 15, alignment = TextAnchor.MiddleRight };
            tCount = new GUIStyle(EvoUI.body) { fontSize = 14, alignment = TextAnchor.MiddleRight, normal = { textColor = EvoUI.InkSoft } };
            tCap = new GUIStyle(EvoUI.centre) { fontSize = 12 };
            tHintL = new GUIStyle(EvoUI.centreLight) { fontSize = 13, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft };
            tSub = new GUIStyle(EvoUI.body) { fontSize = 14, wordWrap = true, alignment = TextAnchor.UpperLeft, normal = { textColor = EvoUI.InkSoft } };
            tTile = new GUIStyle(EvoUI.centreSmall) { fontSize = 12 };
            tKey = new GUIStyle(EvoUI.centreSmall) { fontSize = 10, normal = { textColor = EvoUI.Muted } };
            tNum = new GUIStyle(EvoUI.centre) { fontSize = 15 };
            tHint = new GUIStyle(EvoUI.centreLight) { fontSize = 13, fontStyle = FontStyle.Normal };
        }

        /// <summary>A point of the world in the panel's units; false when it's behind the camera.</summary>
        bool TownScreen(Vector3 w, out Vector2 g) { var s = cam.WorldToScreenPoint(w); g = new Vector2(s.x, SH - s.y) / townS; return s.z > 0f; }

        void TownGUI()
        {
            EvoUI.Init(); TownStyles();
            bool shape = shapeView && possess.shaping >= 0; townS = Mathf.Max(1f, SH / 1000f); if (shape) townS = Mathf.Min(townS, SH / (ShapeH + 32f));
            var gm = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(townS, townS, 1f)) * gm;
            if (shape) ShapeGUI(); else { TownMarksGUI(); TownPanelGUI(); }
            if (possess.Planning) TownHintGUI();
            GUI.matrix = gm;
        }

        /// <summary>A small dark label centred on a point.</summary>
        void TownLabel(Vector2 at, string s, Color fill, float a = 1f)
        {
            float w = EvoUI.centreLight.CalcSize(new GUIContent(s)).x + 22f;
            var r = new Rect(Mathf.Clamp(at.x - w * 0.5f, 6f, TW - TownPW - 28f - w), at.y - 13f, w, 26f);
            EvoUI.Round(r, Al(fill, 0.92f * a), 13f);
            GUI.Label(r, s, EvoUI.centreLight);
        }

        /// <summary>The handles and names over the marks.</summary>
        void TownMarksGUI()
        {
            var sel = possess.townSel;
            if (maxRing.a > 0.05f)
            {   // the dashed ring named, on the side you're heading for
                var dir = Vector3.ProjectOnPlane((townDo == TownDo.Move ? possess.TownAt(liveRun, sel) : wallHover) - maxRing.at, maxRing.at.normalized).normalized;
                if (TownScreen(NodeWorld(maxRing.at + Quaternion.AngleAxis(9f, maxRing.at.normalized) * dir * maxRing.r), out var mg)) TownLabel(mg, "Limit", EvoUI.Ink, 0.85f * maxRing.a);
            }
            if (possess.townTool == EvoPossession.TownTool.Arrange)
            {
                if (sel.Is && possess.TownHas(sel))
                {
                    var at = possess.TownAt(liveRun, sel); bool moving = townDo == TownDo.Move, turning = townDo == TownDo.Turn;
                    if (EvoPossession.TownTurns(sel) && !moving && TownScreen(TownKnob(sel), out var k))
                    {   // the handle: a round button at the front, the way it's turned
                        float r = KnobPx * (townKnobHot || turning ? 1.18f : 1f);
                        var kr = new Rect(k.x - r, k.y - r, 2 * r, 2 * r);
                        EvoUI.Shadow(kr, r); EvoUI.Round(kr, turning ? (townWhy == null ? TownOk : TownNo) : TownPickC, r); EvoUI.Round(kr, EvoUI.Paper, r, 2.5f);
                        EvoIcons.Glyph(new Rect(k.x - 10f, k.y - 10f, 20f, 20f), EvoIcons.Icon.TurnRight, EvoUI.Ink);
                        if (TownScreen(NodeWorld(at), out var c0)) { var dir = (k - c0).normalized; TownLabel(k + new Vector2(dir.x * 46f, dir.y * 32f), turning ? $"{Mathf.Abs(Mathf.DeltaAngle(0f, townTurned)):0}°" : EvoPossession.FrontName(sel), EvoUI.Ink); }
                    }
                    if (moving && TownScreen(NodeWorld(at), out var g))
                        TownLabel(g + new Vector2(0f, (TownPx(at, possess.TownSize(sel)) + 22f) * (townWhy != null && possess.townBlock.Is && TownScreen(NodeWorld(possess.TownAt(liveRun, possess.townBlock)), out var bg) && bg.y < g.y ? 1f : -1f)), townWhy ?? possess.TownName(sel), townWhy != null ? new Color(0.75f, 0.2f, 0.2f) : EvoUI.Ink);
                }
                if (townHover.Is && !townHover.Equals(sel) && townDo == TownDo.None)
                {
                    var at = possess.TownAt(liveRun, townHover); float r = possess.TownSize(townHover);
                    if (TownScreen(NodeWorld(at), out var g)) TownLabel(g - new Vector2(0f, Mathf.Min(TownPx(at, r), 130f) + 20f), possess.TownName(townHover), EvoUI.Ink);
                }
                return;
            }
            void Nodes(List<Vector3> l, Color c, bool torch)
            {
                for (int q = 0; q < l.Count; q++)
                {
                    if (!TownScreen(NodeWorld(l[q]), out var g)) continue;
                    bool hot = (l == dragList && q == dragIdx) || (l == hoverList && q == hoverNode);
                    float r = hot ? 11f : 8f; var rr = new Rect(g.x - r, g.y - r, 2 * r, 2 * r);
                    var cc = torch && q < possess.wallDraftColor.Count ? EvoPossession.TorchSwatch(possess.wallDraftColor[q]) : c;
                    EvoUI.Round(new Rect(rr.x - 2f, rr.y - 1f, rr.width + 4f, rr.height + 4f), Al(EvoUI.Ink, 0.35f), r + 2f);
                    EvoUI.Round(rr, cc, r); EvoUI.Round(rr, EvoUI.Paper, r, hot ? 3f : 2f);
                }
            }
            if (possess.wallKind == EvoPossession.PlanPath) foreach (var l in possess.customPaths) Nodes(l, EvoUI.PaperDim, false);
            if (possess.wallKind == EvoPossession.PlanTrees)
                foreach (var tp in possess.wallDraft)
                {   // a badge on each picked one, over its crown
                    if (!TownScreen(NodeWorld(tp), out var g)) continue;
                    var br = new Rect(g.x - 14f, g.y - 14f, 28f, 28f);
                    EvoUI.Round(br, new Color(0.78f, 0.33f, 0.28f), 14f); EvoUI.Round(br, EvoUI.Paper, 14f, 2f);
                    EvoIcons.Glyph(new Rect(g.x - 8f, g.y - 8f, 16f, 16f), EvoIcons.Icon.UiAxe, EvoUI.Paper);
                }
            if (possess.wallKind == SimKernel.CAMP_PEN && possess.wallDraftClosed && possess.wallDraft.Count > 2)
            { var pd = possess.wallDraft; if (TownScreen(NodeWorld((pd[pd.Count - 1] + pd[0]) * 0.5f), out var gg)) TownLabel(gg, "Gate", EvoUI.Ink); }
            if (possess.wallKind != EvoPossession.PlanTrees) Nodes(possess.wallDraft, TownPickC, possess.wallKind == EvoPossession.PlanTorch);
            string why = townDo == TownDo.Node ? townWhy : hoverNode < 0 && possess.wallKind != EvoPossession.PlanTrees && wallHoverOn && townDo == TownDo.None ? wallHoverWhy : null;
            if (!string.IsNullOrEmpty(why) && TownScreen(NodeWorld(wallHover), out var hg)) TownLabel(hg - new Vector2(0f, 30f), why, new Color(0.75f, 0.2f, 0.2f));
            else if (wallHoverOn && townDo == TownDo.None && possess.WallClosing(wallHover) && TownScreen(NodeWorld(wallHover), out hg)) TownLabel(hg - new Vector2(0f, 30f), "Close", EvoUI.Ink);
        }

        /// <summary>`m` metres at p, in the panel's units.</summary>
        float TownPx(Vector3 p, float m) => m * SH / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * Vector3.Distance(cam.transform.position, p)) / townS;

        // ------------------------------------------------------------ the panel
        const float CtxH = 154f, RowY = 112f;             // the part about the tool: always as tall, so nothing under it moves

        bool TownFlat(Rect r, string s, bool on, Color? fill = null)
        {   // a quiet button, faded when there's nothing for it to do
            var gc = GUI.color; if (!on) GUI.color = new Color(1f, 1f, 1f, 0.38f);
            bool hover = on && r.Contains(Event.current.mousePosition);
            var c = fill ?? EvoUI.Wash; if (!on) c.a *= 0.4f;
            EvoUI.Round(r, fill.HasValue ? (hover ? Color.Lerp(c, EvoUI.Ink, 0.12f) : c) : (hover ? EvoUI.Hover : c), 11f);
            GUI.Label(r, s, fill.HasValue ? EvoUI.centreLight : EvoUI.centre);
            GUI.color = gc;
            return TownHit(r) && on;
        }

        bool TownGlyph(Rect r, EvoIcons.Icon i, bool on, string tip = null, float size = 22f)
        {
            bool hover = on && r.Contains(Event.current.mousePosition);
            EvoUI.Round(r, hover ? EvoUI.Hover : EvoUI.Wash, 11f);
            EvoIcons.Glyph(new Rect(r.center.x - size * 0.5f, r.center.y - size * 0.5f, size, size), i, Al(EvoUI.Ink, on ? 0.9f : 0.22f));
            if (hover && tip != null) townTip = tip;
            return TownHit(r) && on;
        }
        string townTip;
        /// <summary>An unseen button over r. (The checks can't send IMGUI real clicks in batch mode: they set townClick and repaint.)</summary>
        bool TownHit(Rect r) => GUI.Button(r, GUIContent.none, GUIStyle.none) || (townClick is Vector2 q && Event.current.type == EventType.Repaint && r.Contains(q / townS));
        internal Vector2? townClick, townPushed;
        /// <summary>The left button pressed over r just now (townPushed: by the checks).</summary>
        bool TownPressed(Rect r)
        {
            var e = Event.current; if (townPushed is Vector2 q && e.type == EventType.Repaint && r.Contains(q / townS)) { townPushed = null; return true; }
            if (e.type != EventType.MouseDown || e.button != 0 || !r.Contains(e.mousePosition)) return false; e.Use(); return true;
        }

        void TownPanelGUI()
        {
            townTip = null;
            const float tileH = 68f, gap = 8f;
            float h = 60f + 2 * tileH + gap + 28f + CtxH + 28f + 44f + 16f;
            float slide = 1f - Mathf.Pow(1f - Mathf.Clamp01((Time.realtimeSinceStartup - townAt) / 0.35f), 3f);
            var r = new Rect(TW - TownPW - 16f + (1f - slide) * (TownPW + 40f), 16f, TownPW, h);
            townPanel = new Rect(r.x * townS, r.y * townS, r.width * townS, r.height * townS);
            EvoUI.Card(r, 20f);
            float x = r.x + TownPad, w = r.width - 2 * TownPad, y = r.y + 14f;
            GUI.Label(new Rect(x, y, w - 44f, 34f), "Edit village", EvoUI.title);
            {   // daylight, whatever the hour
                var sr = new Rect(x + w - 34f, y, 34f, 34f); bool hv = sr.Contains(Event.current.mousePosition);
                EvoUI.Round(sr, hv ? EvoUI.Hover : EvoUI.Wash, 11f);
                EvoIcons.Glyph(new Rect(sr.x + 6f, sr.y + 6f, 22f, 22f), EvoIcons.Icon.Sun, townSun ? new Color(0.9f, 0.6f, 0.1f) : Al(EvoUI.Ink, 0.35f));
                if (hv) townTip = "Daylight (L)";
                if (TownHit(sr)) townSun = !townSun;
            }
            y = r.y + 60f;
            float tw = (w - 2 * gap) / 3f;
            for (int i = 0; i < EvoPossession.TownTools; i++)
            {
                var tr = new Rect(x + (i % 3) * (tw + gap), y + (i / 3) * (tileH + gap), tw, tileH);
                var tool = (EvoPossession.TownTool)i; bool on = possess.townTool == tool; string lk = possess.TownToolLock(tool);
                bool hv = tr.Contains(Event.current.mousePosition);
                EvoUI.Round(tr, on ? EvoUI.Ink : hv && lk == null ? EvoUI.Hover : EvoUI.Wash, 14f);
                EvoIcons.Glyph(new Rect(tr.center.x - 15f, tr.y + 11f, 30f, 30f), EvoPossession.TownToolIcons[i], on ? EvoUI.Paper : Al(EvoUI.Ink, lk == null ? 0.88f : 0.22f));
                GUI.Label(new Rect(tr.x, tr.yMax - 23f, tr.width, 16f), EvoPossession.TownToolNames[i], on ? tTileOn : lk == null ? tTile : tKey);
                if (hv) townTip = lk ?? $"{EvoPossession.TownToolNames[i]} ({i + 1})";
                if (TownHit(tr)) TownTool(tool);
            }
            y += 2 * tileH + gap + 14f;
            EvoUI.Round(new Rect(x, y, w, 1f), EvoUI.Hairline, 0f);
            y += 14f;
            TownCtx(new Rect(x, y, w, CtxH));
            y += CtxH + 14f;
            EvoUI.Round(new Rect(x, y, w, 1f), EvoUI.Hairline, 0f);
            y += 14f;
            bool idle = townDo == TownDo.None;
            if (TownGlyph(new Rect(x, y, 46f, 44f), EvoIcons.Icon.Undo, possess.CanUndo, "Undo (Ctrl+Z)") && idle) possess.TownUndo(liveRun);
            if (TownGlyph(new Rect(x + 52f, y, 46f, 44f), EvoIcons.Icon.Redo, possess.CanRedo, "Redo (Ctrl+Y)") && idle) possess.TownRedo(liveRun);
            {   // quiet while something's half laid: its own button leads then
                var dr = new Rect(x + 106f, y, w - 106f, 44f); bool hv = dr.Contains(Event.current.mousePosition), quiet = possess.TownDraftDirty;
                EvoUI.Round(dr, quiet ? (hv ? EvoUI.Hover : EvoUI.Wash) : hv ? new Color(0.17f, 0.5f, 0.3f) : new Color(0.21f, 0.58f, 0.36f), 11f);
                GUI.Label(dr, "Done", quiet ? EvoUI.centre : EvoUI.centreLight);
                if (TownHit(dr) && idle) possess.CloseTown(liveRun);
            }
            TownStylePop(r);
            if (townTip != null)
            {   // to the left of the panel, by the pointer
                float tipW = EvoUI.centreLight.CalcSize(new GUIContent(townTip)).x + 24f;
                var tp = new Rect(r.x - tipW - 10f, Mathf.Clamp(Event.current.mousePosition.y - 14f, 10f, TH - 40f), tipW, 28f);
                EvoUI.Round(tp, Al(EvoUI.Ink, 0.94f), 14f); GUI.Label(tp, townTip, EvoUI.centreLight);
            }
        }
        GUIStyle _tTileOn; GUIStyle tTileOn => _tTileOn ??= new GUIStyle(tTile) { normal = { textColor = EvoUI.Paper } };

        /// <summary>A row of flame colours; returns the one clicked (-2 none). `none`: a first swatch for no torches (-1).</summary>
        int TownSwatches(float x, float y, float w, int pick, bool none)
        {
            int off = none ? 1 : 0, n = EvoPossession.TorchColorNames.Length + off, got = -2; float sw = 30f, g = (w - n * sw) / (n - 1);
            for (int i = 0; i < n; i++)
            {
                int c = i - off; var r = new Rect(x + i * (sw + g), y, sw, sw); bool hv = r.Contains(Event.current.mousePosition);
                if (c == pick) EvoUI.Round(new Rect(r.x - 4f, r.y - 4f, sw + 8f, sw + 8f), EvoUI.Ink, sw * 0.5f + 4f, 2.5f);
                if (c < 0) { EvoUI.Round(r, EvoUI.Hover, sw * 0.5f); GUI.Label(r, "×", EvoUI.centre); }
                else { var q = hv ? new Rect(r.x - 1.5f, r.y - 1.5f, sw + 3f, sw + 3f) : r; EvoUI.Round(q, EvoPossession.TorchSwatch(c), q.width * 0.5f); EvoUI.Round(q, Al(EvoUI.Ink, 0.12f), q.width * 0.5f, 1f); }
                if (hv) townTip = c < 0 ? "No torches" : EvoPossession.TorchColorNames[c] + (none ? " torches" : "");
                if (TownHit(r)) got = c;
            }
            return got;
        }

        void TownHeadRow(Rect r, string head, string right)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, 22f), head, tHead);
            if (right != null) GUI.Label(new Rect(r.x, r.y, r.width, 22f), right, tCount);
        }

        /// <summary>The two buttons at the foot of the tool's part: the main one, and the other (null: none).</summary>
        (bool, bool) TownRow(Rect r, string main, bool mainOn, Color? fill, string other, bool otherOn)
        {
            float w = r.width; bool a = false, b = false, idle = townDo == TownDo.None;
            if (main != null) a = TownFlat(new Rect(r.x, r.y + RowY, other == null ? w : w * 0.6f - 4f, 42f), main, mainOn, fill);
            if (other != null) b = TownFlat(main == null ? new Rect(r.x, r.y + RowY, w, 42f) : new Rect(r.x + w * 0.6f + 4f, r.y + RowY, w * 0.4f - 4f, 42f), other, otherOn);
            return (a && idle, b && idle);
        }

        void TownCtx(Rect r)
        {
            float x = r.x, y = r.y, w = r.width; var d = possess.wallDraft; int n = d.Count;
            float L = possess.WallDraftLength, max = EvoPossession.WallTotalMax(possess.wallKind); bool a, b;
            switch (possess.townTool)
            {
                case EvoPossession.TownTool.Arrange: TownCtxPick(r); return;
                case EvoPossession.TownTool.Path:
                    TownHeadRow(r, "Path", $"{L:0} / {max:0} m");
                    EvoUI.Bar(new Rect(x, y + 34f, w, 6f), L / max, EvoUI.Teal);
                    (a, b) = TownRow(r, "Finish", n >= 2, EvoUI.Teal, "Clear", n > 0);
                    if (a) possess.TownFinish(liveRun);
                    if (b) { possess.Remember(); d.Clear(); }
                    return;
                case EvoPossession.TownTool.Torch:
                {
                    TownHeadRow(r, "Torches", $"{n} / {EvoPossession.MaxTorches}");
                    int c = TownSwatches(x + 3f, y + 44f, w - 6f, possess.torchColorPick, false); if (c >= 0) possess.torchColorPick = c;
                    return;
                }
                case EvoPossession.TownTool.Pen:
                case EvoPossession.TownTool.Windbreak:
                {
                    bool pen = possess.townTool == EvoPossession.TownTool.Pen, dirty = possess.TownDraftDirty;
                    TownHeadRow(r, pen ? "Pen" : "Windbreak", $"{L:0} / {max:0} m");
                    EvoUI.Bar(new Rect(x, y + 34f, w, 6f), L / max, EvoUI.Teal);
                    if (pen) { GUI.Label(new Rect(x, y + 43f, w, 20f), "Torches", tSub); int c = TownSwatches(x + 3f, y + 66f, w - 6f, possess.penTorchPick, true); if (c >= -1 && c != possess.penTorchPick) { possess.Remember(); possess.penTorchPick = c; } }
                    bool close = pen && !possess.wallDraftClosed && n > 0;
                    (a, b) = TownRow(r, close ? "Close" : dirty && n > 0 ? "Finish" : null, close ? n >= 3 : n >= 2, EvoUI.Teal, "Remove", n > 0);
                    if (a) { if (close) { possess.Remember(); possess.wallDraftClosed = true; } else TownTool(EvoPossession.TownTool.Arrange); }
                    if (b) { possess.Remember(); d.Clear(); possess.wallDraftClosed = false; }
                    return;
                }
                case EvoPossession.TownTool.Trees:
                    TownHeadRow(r, "Trees", n > 0 ? $"{n} picked" : null);
                    if (TownFlat(new Rect(x, y + RowY - 50f, w, 42f), n == 0 ? "Fell" : $"Fell {n}", n > 0, new Color(0.78f, 0.33f, 0.28f)) && townDo == TownDo.None) possess.TownFell(liveRun);
                    (_, b) = TownRow(r, null, false, null, "Clear fallen wood", true);
                    if (b) possess.ClearWood(liveRun);
                    return;
            }
        }

        /// <summary>Nothing picked: the whole village's style and colour.</summary>
        void TownVillage(Rect r)
        {
            float x = r.x, y = r.y, w = r.width; bool idle = townDo == TownDo.None;
            TownStyleRow(new Rect(x, y, w, 46f), possess.tribeStyle);
            GUI.Label(new Rect(x, y + 66f, w, 20f), "Colour", tHead);
            int n = EvoPossession.TribeColours.Length; float sw = 26f, g = (w - 6f - n * sw) / (n - 1);
            for (int i = 0; i < n; i++)
            {   // the first: your kind's own
                var q = new Rect(x + 3f + i * (sw + g), y + 98f, sw, sw); var c = i == 0 ? possess.KindColour : EvoPossession.TribeColours[i]; bool on = i == 0 ? possess.tribeColour == null : possess.tribeColour == c;
                bool hv = q.Contains(Event.current.mousePosition);
                if (on) EvoUI.Round(new Rect(q.x - 4f, q.y - 4f, sw + 8f, sw + 8f), EvoUI.Ink, sw * 0.5f + 4f, 2.5f);
                var qq = hv ? new Rect(q.x - 1.5f, q.y - 1.5f, sw + 3f, sw + 3f) : q; EvoUI.Round(qq, new Color(c.r, c.g, c.b), qq.width * 0.5f); EvoUI.Round(qq, Al(EvoUI.Ink, 0.12f), qq.width * 0.5f, 1f);
                if (hv && i == 0) townTip = "Your own";
                if (TownHit(q) && idle) possess.TribeRecolour(i == 0 ? (Color?)null : c);
            }
        }

        bool styleMenu; EvoPossession.TownThing styleMenuFor; float styleRowY; Rect stylePop;
        bool StyleMenuOn => styleMenu && possess.townTool == EvoPossession.TownTool.Arrange && styleMenuFor.Equals(possess.townSel);

        /// <summary>One row with the style in use; it opens the choice beside the panel.</summary>
        void TownStyleRow(Rect q, int style)
        {
            bool hv = q.Contains(Event.current.mousePosition), on = StyleMenuOn; styleRowY = q.y;
            EvoUI.Round(q, hv || on ? EvoUI.Hover : EvoUI.Wash, 11f); if (on) EvoUI.Round(q, EvoUI.Ink, 11f, 2.5f);
            EvoIcons.Glyph(new Rect(q.x + 10f, q.center.y - 8f, 16f, 16f), EvoIcons.Icon.More, Al(EvoUI.Ink, 0.55f));
            GUI.Label(new Rect(q.x + 36f, q.y, 80f, q.height), "Style", tRow);
            float nw = tRowR.CalcSize(new GUIContent(EvoPossession.StyleNames[style])).x;
            GUI.Label(new Rect(q.x, q.y, q.width - 14f, q.height), EvoPossession.StyleNames[style], tRowR);
            EvoIcons.Draw(new Rect(q.xMax - 14f - nw - 36f, q.center.y - 14f, 28f, 28f), EvoPossession.StyleIcons[style]);
            if (TownHit(q) && townDo == TownDo.None) { styleMenu = !on; styleMenuFor = possess.townSel; }
        }

        /// <summary>The choice of styles, open beside the panel until one is picked (or a click elsewhere, or Esc).</summary>
        void TownStylePop(Rect panel)
        {
            stylePop = default; if (!StyleMenuOn) return;
            var t = possess.townSel; bool one = t.Is; int set = one ? possess.StyleSet(t) : possess.tribeStyle, got = -1;
            const float pad = 12f, tw = 70f, th = 66f, gap = 6f; float w = 4 * tw + 3 * gap + 2 * pad, top = one ? 46f : 0f, h = 2 * pad + top + 2 * th + gap;
            var r = new Rect(panel.x - w - 10f, styleRowY - 8f, w, h); stylePop = new Rect(r.x * townS, r.y * townS, r.width * townS, r.height * townS);
            EvoUI.Card(r, 16f);
            bool Tile(Rect q, bool on)
            {
                EvoUI.Round(q, q.Contains(Event.current.mousePosition) ? EvoUI.Hover : EvoUI.Wash, 11f); if (on) EvoUI.Round(q, EvoUI.Ink, 11f, 2.5f);
                return TownHit(q);
            }
            if (one)
            {
                var q = new Rect(r.x + pad, r.y + pad, w - 2 * pad, 40f); if (Tile(q, set < 0)) got = possess.tribeStyle;
                GUI.Label(new Rect(q.x + 14f, q.y, 160f, q.height), "Same as village", tRow);
                EvoIcons.Draw(new Rect(q.xMax - 40f, q.y + 7f, 26f, 26f), EvoPossession.StyleIcons[possess.tribeStyle]);
            }
            for (int i = 0; i < CampCulture.Styles; i++)
            {
                var q = new Rect(r.x + pad + (i % 4) * (tw + gap), r.y + pad + top + (i / 4) * (th + gap), tw, th);
                if (Tile(q, i == set)) got = i;
                EvoIcons.Draw(new Rect(q.center.x - 17f, q.y + 7f, 34f, 34f), EvoPossession.StyleIcons[i]);
                GUI.Label(new Rect(q.x, q.yMax - 23f, tw, 16f), EvoPossession.StyleNames[i], tTile);
            }
            if (got < 0) return;
            styleMenu = false; if (one) possess.TownRestyle(t, got); else possess.TribeRestyle(got);
        }

        /// <summary>What's picked out: what it is, turning it, and putting it back as its people would have it.</summary>
        void TownCtxPick(Rect r)
        {
            float x = r.x, y = r.y, w = r.width; var t = possess.townSel; bool idle = townDo == TownDo.None;
            if (!t.Is || !possess.TownHas(t)) { TownVillage(r); return; }
            EvoIcons.Draw(new Rect(x - 2f, y - 4f, 44f, 44f), possess.TownIcon(t));
            bool turns = EvoPossession.TownTurns(t); string at = null;
            if (EvoPossession.TownTurns(t))
            {
                if (TownGlyph(new Rect(x + w - 86f, y, 40f, 38f), EvoIcons.Icon.TurnLeft, true, "Turn left (Shift+R)", 22f) && idle) TownTurnBy(-TurnStep);
                if (TownGlyph(new Rect(x + w - 40f, y, 40f, 38f), EvoIcons.Icon.TurnRight, true, "Turn right (R)", 22f) && idle) TownTurnBy(TurnStep);
                float a = possess.TownTurnedBy(liveRun, t);
                at = Mathf.Abs(a) < 0.5f ? possess.TownAtRest(t) : $"{a:0}°";
            }
            else if (t.kind == EvoPossession.TownKind.Torch)
            {
                int c0 = t.i < possess.torchColor.Count ? possess.torchColor[t.i] : 0;
                int c = TownSwatches(x + 3f, y + 60f, w - 6f, c0, false); if (c >= 0 && idle) possess.TownPaint(liveRun, t, c);
            }
            GUI.Label(new Rect(x + 50f, y + (string.IsNullOrEmpty(at) ? 8f : -2f), w - (turns ? 140f : 50f), 22f), possess.TownName(t), tHead);
            if (!string.IsNullOrEmpty(at)) GUI.Label(new Rect(x + 50f, y + 19f, w - 140f, 20f), at, tSub);
            if (EvoPossession.TownStyles(t)) TownStyleRow(new Rect(x, y + 54f, w, 46f), possess.StyleOf(t));
            bool set = possess.TownSetByYou(t), rem = possess.TownRemoves(t);
            string back = t.kind == EvoPossession.TownKind.Midden || t.kind == EvoPossession.TownKind.Wood || t.kind == EvoPossession.TownKind.Outpost || t.kind == EvoPossession.TownKind.Nest || (t.kind == EvoPossession.TownKind.Camp && t.i == SimKernel.CAMP_WEIR) ? "Reset" : "Face home";
            if (t.kind == EvoPossession.TownKind.Hut)
            {   // made your own way, from basic shapes
                var (sh, rs) = TownRow(r, "Shape", true, EvoUI.Teal, set ? possess.DesignOf(t.i) != null ? "Reset" : back : null, true);
                if (sh) ShapeEnter(t.i); if (rs) possess.TownReset(liveRun, t);
                return;
            }
            if (!set && !rem) return;
            var (p, q) = TownRow(r, set ? back : null, true, null, rem ? "Remove" : null, true);
            if (p) possess.TownReset(liveRun, t);
            if (q) possess.TownRemove(liveRun, t);
        }

        static readonly (string, string) Pan = ("WASD", "Move view"), Zoom = ("Scroll", "Zoom");
        static readonly (string, string)[] KLook = { ("Drag", "Move building"), ("Click", "Select"), ("WASD", "Move view"), ("Scroll", "Zoom"), ("Q E", "Rotate view") },
            KSel = { ("R", "Turn"), ("Esc", "Deselect"), Pan, Zoom }, KSelRem = { ("R", "Turn"), ("Del", "Remove"), ("Esc", "Deselect"), Pan, Zoom }, KTorch = { ("Del", "Remove"), ("Esc", "Deselect"), Pan, Zoom },
            KMove = { ("R", "Turn"), ("Esc", "Cancel") }, KMoveT = { ("Esc", "Cancel") }, KTurn = { ("Shift", "Free turn"), ("Esc", "Cancel") },
            KPath = { ("Click", "Add point"), ("Enter", "Finish"), Pan, Zoom }, KPoints = { ("Click", "Add post"), ("Drag", "Move"), ("Right-click", "Remove"), Pan, Zoom },
            KPlace = { ("Click", "Place"), ("Drag", "Move"), ("Right-click", "Remove"), Pan, Zoom }, KShut = { ("Drag", "Move post"), ("Right-click", "Remove post"), Pan, Zoom }, KTrees = { ("Click", "Pick"), Pan, Zoom };

        (string, string)[] TownKeysNow()
        {
            if (shapeView) return ShapeKeysNow();
            var t = possess.townSel;
            if (townDo == TownDo.Move) return EvoPossession.TownTurns(t) ? KMove : KMoveT;
            if (townDo == TownDo.Turn) return KTurn;
            if (townDo == TownDo.Node) return KMoveT;
            switch (possess.townTool)
            {
                case EvoPossession.TownTool.Arrange: return !t.Is ? KLook : !EvoPossession.TownTurns(t) ? KTorch : possess.TownRemoves(t) ? KSelRem : KSel;
                case EvoPossession.TownTool.Path: return KPath;
                case EvoPossession.TownTool.Torch: return KPlace;
                case EvoPossession.TownTool.Trees: return KTrees;
                default: return possess.wallDraftClosed ? KShut : KPoints;
            }
        }

        /// <summary>Along the bottom: the keys that do something now, or, for a moment, why something didn't work.</summary>
        void TownHintGUI()
        {
            float said = Time.realtimeSinceStartup - townSaidAt, mid = (TW - TownPW - 16f) * 0.5f;
            if (said < 2.6f && townSaid != null)
            {
                if (townSaidPos is Vector3 sp && TownScreen(NodeWorld(sp), out var sg)) { TownLabel(sg - new Vector2(0f, 62f), townSaid, new Color(0.75f, 0.2f, 0.2f), Mathf.Clamp01((2.6f - said) / 0.4f)); goto keys; }
                float a = Mathf.Clamp01((2.6f - said) / 0.4f), sw = tHint.CalcSize(new GUIContent(townSaid)).x + 40f;
                var sr = new Rect(mid - sw * 0.5f, TH - 54f, sw, 36f);
                EvoUI.Round(sr, townSaidBad ? new Color(0.72f, 0.2f, 0.2f, 0.95f * a) : Al(EvoUI.Ink, 0.9f * a), 18f);
                var gc = GUI.color; GUI.color = new Color(1f, 1f, 1f, a); GUI.Label(sr, townSaid, tHint); GUI.color = gc;
                return;
            }
            keys:
            var keys = TownKeysNow(); float w = 12f;
            foreach (var (k, s) in keys) w += KeyW(k) + 6f + tHintL.CalcSize(new GUIContent(s)).x + 16f;
            var r = new Rect(mid - w * 0.5f, TH - 54f, w, 38f);
            EvoUI.Round(r, Al(EvoUI.Ink, 0.86f), 19f);
            float x = r.x + 12f;
            foreach (var (k, s) in keys)
            {
                float kw = KeyW(k), sw = tHintL.CalcSize(new GUIContent(s)).x;
                var kr = new Rect(x, r.y + 8f, kw, 22f);
                EvoUI.Round(kr, Al(EvoUI.Paper, 0.94f), 6f); GUI.Label(kr, k, tCap);
                GUI.Label(new Rect(x + kw + 6f, r.y, sw + 4f, r.height), s, tHintL);
                x += kw + 6f + sw + 16f;
            }
        }
        float KeyW(string k) => Mathf.Max(22f, tCap.CalcSize(new GUIContent(k)).x + 12f);
    }
}
