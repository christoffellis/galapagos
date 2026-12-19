using System.Collections.Generic;
using EvolutionReplay.Pond.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay.Pond
{
    /// <summary>The body studio's hands-on part: you shape the body itself, in 3D, the land den's way.
    /// Its skeleton shows on the body as hollow bones, only near the pointer: the spine's vertebrae from snout to tail tip (clear near
    /// the pointer), and a ring on each part (eyes, side fins, spikes, armor, mouth). A dashed ring with a plus is a
    /// part you don't have yet. One rule everywhere:
    ///   drag  = shape it (free): a vertebra bends the spine (its neighbours follow in a curve), an eye or a fin slides
    ///           over the body, the spike row slides along the back;
    ///   wheel = how much of it (DNA): on a part, its level (PondGame.Traits); on the tail's tip vertebra, the tail;
    ///           on the body between the bones, its size; on the other vertebrae, the girth there (free).
    /// What's under the pointer, its level and the price of the next step show beside it. Too dear: the part shakes red.
    /// Drag the empty water (or the right button, or A / D) to turn round; the wheel there zooms. Ctrl+Z undoes a shaping.
    /// The handles are where PondBody.Build puts the parts (its anchors), carried by the drawn body's matrix, so they
    /// sit on the body as drawn (it is held still in the studio: PondCreatures.restPlayer).</summary>
    public sealed partial class PondDirector
    {
        readonly List<PondBody.Anchor> anchors = new List<PondBody.Anchor>();
        Vector2[] anchorScr = new Vector2[0];
        float[] anchorDepth = new float[0];
        int anchorsKey = int.MinValue;
        int hoverA = -1, grabA = -1, refuseA = -1, rowHoverTrait = -1;
        bool hoverBody, orbiting, grabMoved;
        float refuseT = -10f, studioPitch = 12f, studioZoom = 1f;
        PondShape grabFrom;
        Plane grabPlane; Vector3 grabStart;
        readonly List<PondShape> shapeUndo = new List<PondShape>();
        readonly List<(Vector2 at, string text, Color col, float t)> studioPops = new List<(Vector2, string, Color, float)>();

        const float NodeHitPx = 13f, PartHitPx = 19f;

        /// <summary>Which trait a handle's wheel changes (-1: the spine's girth, free).</summary>
        static int TraitOf(PondBody.Anchor a)
        {
            switch (a.kind)
            {
                case PondBody.AnchorKind.Spine: return a.index == PondShape.K - 1 ? 0 : -1;    // the tail's tip: the tail
                case PondBody.AnchorKind.Fin: return 1;
                case PondBody.AnchorKind.Eye: return 2;
                case PondBody.AnchorKind.Spikes: return 3;
                case PondBody.AnchorKind.Armor: return 4;
                case PondBody.AnchorKind.Mouth: return 6;
                case PondBody.AnchorKind.Legs: return PondGame.LegsT;
                case PondBody.AnchorKind.Skin: return PondGame.SkinT;
                case PondBody.AnchorKind.Lungs: return PondGame.LungsT;
            }
            return -1;
        }
        const int SizeTrait = 5;

        static string PartName(PondBody.Anchor a)
        {
            switch (a.kind)
            {
                case PondBody.AnchorKind.Spine: return a.index == PondShape.K - 1 ? "Tail" : a.index == 0 ? "Snout" : "Spine";
                case PondBody.AnchorKind.Fin: return "Side fins";
                case PondBody.AnchorKind.Eye: return "Eyes";
                case PondBody.AnchorKind.Spikes: return "Spikes";
                case PondBody.AnchorKind.Armor: return "Armor";
                case PondBody.AnchorKind.Legs: return "Legs";
                case PondBody.AnchorKind.Skin: return "Thick skin";
                case PondBody.AnchorKind.Lungs: return "Lungs";
                default: return "Jaw";
            }
        }

        /// <summary>The handles where the body is built now (rebuilt when the genes or the design change).</summary>
        void RefreshAnchors(PondGame g)
        {
            int key = g.bodyVersion * 7919 + g.shape.version;
            if (key == anchorsKey) return;
            anchorsKey = key;
            anchors.Clear();
            PondBody.Build(sim.cfg, g.player.gen, 0, g.shape, anchors, g.Legs, g.Skin, g.Lungs);
            if (anchorScr.Length != anchors.Count) { anchorScr = new Vector2[anchors.Count]; anchorDepth = new float[anchors.Count]; }
        }

        Vector3 AnchorWorld(int i) => creatures.PlayerMatrix.MultiplyPoint3x4(anchors[i].pos);

        /// <summary>The studio's handles in the world now (batch stills mark them to check they sit on the body).</summary>
        public List<Vector3> StudioHandlesWorld()
        {
            var l = new List<Vector3>();
            for (int i = 0; i < anchors.Count; i++) l.Add(AnchorWorld(i));
            return l;
        }

        static Vector2 MouseGui(Mouse m) { var p = m.position.ReadValue(); return new Vector2(p.x, Screen.height - p.y); }

        /// <summary>Input in the studio: hover, grab and drag, the wheel, turning round, undo.</summary>
        void StudioHands(float dt)
        {
            var g = Game;
            if (g == null || !g.Alive) return;
            creatures.restPlayer = true;
            RefreshAnchors(g);
            // where every handle is on screen (GUI space: y down)
            for (int i = 0; i < anchors.Count; i++)
            {
                var sp = cam.WorldToScreenPoint(AnchorWorld(i));
                anchorScr[i] = new Vector2(sp.x, Screen.height - sp.y);
                anchorDepth[i] = sp.z;
            }
            var mouse = interactive ? Mouse.current : null;
            var kb = interactive ? Keyboard.current : null;
            if (mouse == null) return;
            var mp = MouseGui(mouse);
            bool overCard = OverUi(mouse) && grabA < 0 && !orbiting;

            // undo
            if (kb != null && kb.zKey.wasPressedThisFrame && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) && shapeUndo.Count > 0)
            {
                int v = g.shape.version;
                shapeUndo[shapeUndo.Count - 1].CopyTo(g.shape);
                g.shape.version = v + 1;                                  // a new version, whatever the copy held
                shapeUndo.RemoveAt(shapeUndo.Count - 1);
            }

            // holding a handle: follow the pointer on a plane facing the camera through where it was taken
            if (grabA >= 0)
            {
                if (!mouse.leftButton.isPressed)
                {
                    if (grabMoved) { shapeUndo.Add(grabFrom); if (shapeUndo.Count > 40) shapeUndo.RemoveAt(0); }
                    grabA = -1; grabFrom = null;
                }
                else if (grabA < anchors.Count)
                {
                    var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
                    if (grabPlane.Raycast(ray, out float t))
                    {
                        var dw = ray.GetPoint(t) - grabStart;
                        var db = creatures.PlayerMatrix.inverse.MultiplyVector(dw) / Mathf.Max(1e-4f, PondBody.Length(sim.cfg, g.player.gen));
                        if (db.sqrMagnitude > 1e-6f) grabMoved = true;
                        DragTo(g, anchors[grabA], db);
                    }
                }
                return;
            }
            if (orbiting)
            {
                if (!mouse.leftButton.isPressed) orbiting = false;
                else
                {
                    var d = mouse.delta.ReadValue();
                    studioYaw += d.x * 0.3f;
                    studioPitch = Mathf.Clamp(studioPitch - d.y * 0.2f, -30f, 70f);
                }
                return;
            }

            // what's under the pointer: the nearest handle (parts before vertebrae, the near side first)
            hoverA = -1; hoverBody = false;
            if (!overCard)
            {
                float best = float.MaxValue;
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (anchorDepth[i] <= 0) continue;
                    bool node = anchors[i].kind == PondBody.AnchorKind.Spine;
                    float r = node ? NodeHitPx : PartHitPx;
                    float dpx = (anchorScr[i] - mp).magnitude;
                    if (dpx > r) continue;
                    float score = dpx + (node ? 6f : 0f) + anchorDepth[i] * 2f;     // nearer the camera wins a tie (the near eye)
                    if (score < best) { best = score; hoverA = i; }
                }
                if (hoverA < 0) hoverBody = OnBody(g, mp);
            }

            // the wheel
            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f && !overCard)
            {
                int dir = wheel > 0 ? 1 : -1;
                if (hoverA >= 0)
                {
                    var a = anchors[hoverA];
                    int tr = TraitOf(a);
                    if (tr >= 0) Step(g, tr, dir, hoverA, anchorScr[hoverA]);
                    else
                    {   // the spine's girth there: free
                        var from = g.shape.Clone();
                        g.shape.SpreadSpine(from, a.index, 0f, 0f, 0.08f * dir);
                        shapeUndo.Add(from); if (shapeUndo.Count > 40) shapeUndo.RemoveAt(0);
                    }
                }
                else if (hoverBody) Step(g, SizeTrait, dir, -1, mp);
                else studioZoom = Mathf.Clamp(studioZoom * Mathf.Pow(0.9f, dir), 0.5f, 2.5f);
            }

            // press: take the handle (if it can be shaped), else turn round
            if (mouse.leftButton.wasPressedThisFrame && !overCard)
            {
                if (hoverA >= 0 && CanDrag(anchors[hoverA]))
                {
                    grabA = hoverA; grabMoved = false;
                    grabFrom = g.shape.Clone();
                    grabStart = AnchorWorld(hoverA);
                    grabPlane = new Plane(-cam.transform.forward, grabStart);
                }
                else if (hoverA < 0) orbiting = true;
            }
            if (mouse.rightButton.isPressed) studioYaw += mouse.delta.ReadValue().x * 0.3f;
            if (kb != null) studioYaw += ((kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f)) * 70f * dt;
        }

        /// <summary>Turn the studio's camera (batch stills): yaw off your heading, and pitch.</summary>
        public void SetStudioView(float yawOff, float pitch)
        {
            var g = Game;
            if (g != null && g.Alive) studioYaw = g.player.yaw * Mathf.Rad2Deg + yawOff;
            studioPitch = pitch;
        }

        static bool CanDrag(PondBody.Anchor a)
            => !a.ghost && (a.kind == PondBody.AnchorKind.Spine || a.kind == PondBody.AnchorKind.Eye || a.kind == PondBody.AnchorKind.Fin || a.kind == PondBody.AnchorKind.Spikes);

        /// <summary>A drag of db (body space, x the body's length) on this handle, from the design as it was taken.</summary>
        void DragTo(PondGame g, PondBody.Anchor a, Vector3 db)
        {
            var s = g.shape; var f = grabFrom;
            switch (a.kind)
            {
                case PondBody.AnchorKind.Spine:
                    s.SpreadSpine(f, a.index, db.y, db.z, 0f);
                    return;
                case PondBody.AnchorKind.Eye:
                    s.eyeX = Mathf.Clamp(f.eyeX + db.x, 0.12f, 0.42f);
                    s.eyeUp = Mathf.Clamp(f.eyeUp + db.y, -0.06f, 0.16f);
                    break;
                case PondBody.AnchorKind.Fin:
                    s.finX = Mathf.Clamp(f.finX + db.x, -0.14f, 0.3f);
                    s.finY = Mathf.Clamp(f.finY + db.y, -0.12f, 0.08f);
                    break;
                case PondBody.AnchorKind.Spikes:
                    float dx = Mathf.Clamp(db.x, -0.36f - Mathf.Min(f.spikeX0, f.spikeX1), 0.36f - Mathf.Max(f.spikeX0, f.spikeX1));
                    s.spikeX0 = f.spikeX0 + dx; s.spikeX1 = f.spikeX1 + dx;
                    break;
                default: return;
            }
            s.Touch();
        }

        /// <summary>One level of a trait up (dir 1) or down: paid or refunded, or refused (the part shakes).</summary>
        void Step(PondGame g, int trait, int dir, int anchor, Vector2 at)
        {
            float before = g.dna;
            bool ok = dir > 0 ? g.Raise(trait) : g.Lower(trait);
            if (!ok)
            {
                refuseA = anchor; refuseT = Time.unscaledTime;
                int p = dir > 0 ? g.PriceUp(trait) : g.RefundDown(trait);
                string why = dir > 0 && g.Locked(trait) ? LockText(g, trait)
                           : p == PondGame.Cannot ? (dir > 0 ? "That's the most it can be" : "Already none") : $"Needs {(dir > 0 ? p : -p)} DNA";
                studioPops.Add((at, why, EvoUI.Coral, Time.unscaledTime));
                return;
            }
            float d = g.dna - before;
            studioPops.Add((at, d < 0 ? $"{d:0}" : $"+{d:0}", d < 0 ? EvoUI.Sun : EvoUI.Leaf, Time.unscaledTime));
        }

        /// <summary>Is the pointer on the body (between the handles)? Near the drawn spine, within its girth.</summary>
        bool OnBody(PondGame g, Vector2 mp)
        {
            float L = PondBody.Length(sim.cfg, g.player.gen);
            Vector2 prev = default; bool have = false;
            for (int i = 0; i < anchors.Count; i++)
            {
                if (anchors[i].kind != PondBody.AnchorKind.Spine || anchorDepth[i] <= 0) continue;
                var p = anchorScr[i];
                if (have)
                {
                    int k = anchors[i].index;
                    float rWorld = (k <= 2 ? 0.17f : 0.07f) * L * g.shape.girth[k] * creatures.PlayerMatrix.lossyScale.x;
                    float rPx = rWorld / Mathf.Max(1e-4f, anchorDepth[i]) * Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                    if (DistToSegment(mp, prev, p) < Mathf.Max(10f, rPx)) return true;
                }
                prev = p; have = true;
            }
            return false;
        }

        static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        // ------------------------------------------------------------------ drawing (OnGUI)

        /// <summary>The skeleton and handles on the body, the hint beside the pointer, the floating prices.</summary>
        void StudioOverlay()
        {
            var g = Game;
            if (g == null || !g.Alive || anchors.Count == 0 || anchorScr.Length != anchors.Count) return;
            var mouse = interactive ? Mouse.current : null;
            Vector2 mp = mouse != null ? MouseGui(mouse) : new Vector2(-999, -999);
            float now = Time.unscaledTime;
            float pulse = 0.85f + 0.15f * Mathf.Sin(now * 5f);
            var bone = new Color(1f, 0.97f, 0.9f);
            var warm = EvoUI.Sun;
            int hot = grabA >= 0 ? grabA : hoverA;
            // the card's row under the pointer lights its part
            int rowA = -1;
            if (rowHoverTrait >= 0) for (int i = 0; i < anchors.Count; i++) if (TraitOf(anchors[i]) == rowHoverTrait) { rowA = i; break; }

            if (EvoGL.Begin())
            {
                // the spine: a vertebra between each pair of nodes; clearer near the pointer
                Vector2 prev = default; bool have = false;
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (anchors[i].kind != PondBody.AnchorKind.Spine || anchorDepth[i] <= 0) continue;
                    var p = anchorScr[i];
                    if (have)
                    {
                        float L = (p - prev).magnitude;
                        if (L > 4f)
                        {
                            var u = (p - prev) / L; float gap = Mathf.Min(3f, L * 0.1f);
                            float near = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(25f, 80f, DistToSegment(mp, prev, p)));
                            bool h = hot == i || hot == i - 1 || grabA >= 0 && anchors[grabA].kind == PondBody.AnchorKind.Spine;
                            float a = Mathf.Max(near, h ? 1f : 0f);          // only near the pointer (or in hand)
                            float w = Mathf.Clamp(L * 0.45f, 9f, 22f);
                            EvoGL.Bone(prev + u * gap, p - u * gap, w, 1.6f, new Color(bone.r, bone.g, bone.b, a * 0.9f), new Color(1, 1, 1, 0.14f * a), 0.26f);
                        }
                    }
                    prev = p; have = true;
                }
                // the handles
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (anchorDepth[i] <= 0) continue;
                    var a = anchors[i]; var p = anchorScr[i];
                    bool node = a.kind == PondBody.AnchorKind.Spine;
                    bool isHot = i == hot || i == rowA || (hot >= 0 && SameGroup(anchors[hot], a));
                    bool refused = i == refuseA && now - refuseT < 0.5f;
                    if (refused) p.x += Mathf.Sin((now - refuseT) * 60f) * 4f * (1f - (now - refuseT) / 0.5f);
                    var col = refused ? EvoUI.Coral : isHot ? Color.Lerp(bone, warm, 0.6f) : bone;
                    float near = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 90f, (p - mp).magnitude));
                    float alpha = isHot || refused ? 1f : near;                 // hidden until the pointer comes close
                    if (alpha < 0.02f) continue;
                    float r = node ? (isHot ? 7f * pulse : 4.5f) : (isHot ? 13f * pulse : 9f);
                    if (a.ghost)
                    {   // not there yet: a dashed ring with a plus (the wheel grows it)
                        for (int q = 0; q < 8; q++) EvoGL.Arc(p, r, 1.6f, q * 45f, q * 45f + 25f, new Color(col.r, col.g, col.b, alpha));
                        EvoGL.Plus(p, r * 0.6f, new Color(col.r, col.g, col.b, alpha));
                    }
                    else if (node) EvoGL.Disc(p, r, new Color(col.r, col.g, col.b, alpha * 0.9f));
                    else EvoGL.Ring(p, r, isHot ? 2.4f : 1.6f, new Color(col.r, col.g, col.b, alpha));
                    // its level, as beads round the ring
                    int tr = TraitOf(a);
                    if (isHot && tr >= 0 && !node || isHot && tr == 0)
                    {
                        var t = PondGame.Traits[tr];
                        for (int l = 0; l < t.max; l++)
                        {
                            var bp = EvoGL.At(p, r + 7f, 90f + (l - (t.max - 1) * 0.5f) * 16f);
                            bool on = t.slider ? l == g.level[tr] : l < g.level[tr];
                            EvoGL.Disc(bp, 3f, on ? EvoUI.Teal : new Color(1, 1, 1, 0.5f));
                        }
                    }
                }
                EvoGL.End();
            }

            // the hint beside the pointer: what it is, its level, what the wheel and a drag do
            string title = null, line = null;
            if (hot >= 0 && hot < anchors.Count)
            {
                var a = anchors[hot];
                int tr = TraitOf(a);
                title = PartName(a);
                if (tr >= 0)
                {
                    var t = PondGame.Traits[tr];
                    title += t.slider ? $" · {JawWord(g.level[tr])}" : $" · level {g.level[tr]} of {t.max}";
                    line = WheelLine(g, tr);
                }
                else line = "wheel: thicker / thinner here (free)";
                if (CanDrag(a)) line += a.kind == PondBody.AnchorKind.Spine ? "\ndrag: bend the body (free)" : "\ndrag: move (free)";
                if (a.ghost) title = $"{PartName(a)} · none yet";
            }
            else if (hoverBody)
            {
                title = $"Body · size {g.level[SizeTrait]} of {PondGame.Traits[SizeTrait].max}";
                line = WheelLine(g, SizeTrait);
            }
            if (title != null && grabA < 0 && mouse != null)
            {
                var st = new GUIStyle(EvoUI.small) { wordWrap = false };
                var size = st.CalcSize(new GUIContent(line ?? "")); float tw = Mathf.Max(EvoUI.bold.CalcSize(new GUIContent(title)).x, size.x);
                float lines = line == null ? 0 : line.Split('\n').Length;
                var r = new Rect(mp.x + 22, mp.y + 18, tw + 24, 30 + lines * 17);
                if (r.xMax > Screen.width - 8) r.x = mp.x - r.width - 14;
                if (r.yMax > Screen.height - 8) r.y = mp.y - r.height - 10;
                EvoUI.Card(r, 10f);
                GUI.Label(new Rect(r.x + 12, r.y + 6, tw + 4, 20), title, EvoUI.bold);
                if (line != null) GUI.Label(new Rect(r.x + 12, r.y + 26, tw + 4, lines * 17 + 2), line, st);
            }

            // prices floating up off the part
            for (int i = studioPops.Count - 1; i >= 0; i--)
            {
                float age = now - studioPops[i].t;
                if (age > 1.3f) { studioPops.RemoveAt(i); continue; }
                var c = studioPops[i].col; c.a = 1f - age / 1.3f;
                var old = GUI.color; GUI.color = c;
                var at = studioPops[i].at;
                GUI.Label(new Rect(at.x - 100, at.y - 30 - age * 30f, 200, 22), studioPops[i].text, new GUIStyle(EvoUI.bold) { alignment = TextAnchor.MiddleCenter });
                GUI.color = old;
            }
        }

        static bool SameGroup(PondBody.Anchor a, PondBody.Anchor b)
            => a.kind == b.kind && a.kind != PondBody.AnchorKind.Spine;      // both eyes, both fins light together

        static string JawWord(int l) => l <= 0 ? "grazer" : l == 1 ? "mostly plants" : l == 2 ? "omnivore" : l == 3 ? "mostly meat" : "hunter";

        static string LockText(PondGame g, int tr)
        {
            int left = PondGame.Traits[tr].unlockTides - g.Tides;
            return $"Locked: survive {left} more tide{(left == 1 ? "" : "s")}";
        }

        static string WheelLine(PondGame g, int tr)
        {
            if (g.Locked(tr)) return LockText(g, tr);
            int up = g.PriceUp(tr), down = g.RefundDown(tr);
            var t = PondGame.Traits[tr];
            string u = up == PondGame.Cannot ? "max" : up >= 0 ? $"{up} DNA" : $"+{-up} back";
            string d = down == PondGame.Cannot ? "none" : down >= 0 ? $"+{down} back" : $"{-down} DNA";
            return t.slider ? $"wheel up: more meat ({u}) · down: more plants ({d})" : $"wheel up: grow ({u}) · down: shrink ({d})";
        }
    }
}
