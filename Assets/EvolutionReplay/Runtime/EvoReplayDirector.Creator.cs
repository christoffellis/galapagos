using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EvolutionReplay
{
    /// <summary>The den studio (live play). At your kind's den (the journal's home) K stops the world and turns it to white
    /// paper, spreading out from you, all but the patch of ground you stand on (EvoPaper); you are drawn as your design.
    /// Everything is done with the mouse, on the body itself, every node going where the pointer is:
    ///   a limb's root (the ring): drag it over the body: it sits on the skin under the pointer
    ///   a joint or a limb's end (the knobs): drag it: it follows the pointer at the same distance from the camera; the
    ///     segment before it turns and stretches to reach, the rest of the limb comes along
    ///   the spine: move close to the back and its nodes show; drag one (it follows the pointer, at the same distance) to
    ///     bend, arch or stretch the body
    ///   scroll on a joint: thicker / thinner there; on a spine node: girth; on a limb's end: one joint more / fewer
    ///     (Shift: a stronger / weaker end); along a limb: the whole limb thicker / thinner
    ///   drag a token from the tray (hand, claw, club, feeler, foot) onto a limb: that's its end now
    ///   the column on the left (EvoReplayDirector.CreatorFeatures): add a feature (horns, feelers, crest, ears, frill, eye
    ///     stalks, the back's row, tail, fins, wings, shell, glow), open its styles (the mouth's, the horns', the frill's,
    ///     the row's) or take it away; scroll on one: bigger, smaller
    /// The skeleton is drawn over the body as hollow bones (EvoGL.Bone): every limb faint, the one under your hand clear,
    /// the joint you'd take ringed; the spine's vertebrae faint, clear when the pointer nears the back.
    ///   double-click a node: that limb (or the spine) back as it was · Ctrl+Z: undo · drag the room: turn it · scroll the
    ///     room: closer / further
    /// Lengths, thickness, joints and ends are genes (they change what the young can do) and cost the limb's points; bends
    /// and the spine's shape are looks only (CreatureBlueprint), passed down the line, and free (creativity costs nothing).
    /// The animal is alive under your hand (EvoStudioLife): it breathes, looks at your hand, twitches when you touch a limb,
    /// wobbles when you let go, and the budget is in its flesh: the limb you work on glows warmer as it spends, and past
    /// what it can pay for it goes taut and red, resists (the node lags your hand on an elastic) and springs back to what it
    /// can afford when you let go. Your hand is a pool of light on its skin (the shader's _EvoTouch), a socket a lit ring.
    /// K or Esc goes back; the design is paid for and you are remade in it at once: your old body dies and the new one
    /// stands where you stood, pops up and shakes itself, yours to play (EvoPossession.Remake, SimRun.Remake).
    /// Away from the den, a swirl of the den's colour shows the way (EvoGameHud.Scent).</summary>
    public sealed partial class EvoReplayDirector
    {
        enum StudioPhase { Off, WipeIn, Up, WipeOut }
        StudioPhase studioPhase;
        float studioT;
        bool creatorOpen => studioPhase != StudioPhase.Off;
        bool creatorWasPlaying, creatorDirty;
        EvoCreatorDesign.Edit[] draft;
        CreatureBlueprint draftShape;
        EvoStudio studio;
        double[] designedRow;
        readonly double[] baseTip = new double[5];
        readonly List<(EvoCreatorDesign.Edit[] e, CreatureBlueprint s, double[] f)> undo = new List<(EvoCreatorDesign.Edit[], CreatureBlueprint, double[])>();
        double[] draftFeat;                   // the features' genes set outright (EvoCreatorDesign.feat; NaN: the base's)
        int featSel = -1;                     // the feature whose styles show beside it (the left column)
        int featCostNow, featOwedNow; bool featOverNow;
        List<EvoStudio.Limb> limbsBase = new List<EvoStudio.Limb>();
        float lastShow, lastUndoPush, hintUntil;
        float savedDist, savedPitch; bool savedTilt, savedSun;
        // this frame's prices (worked out once a frame) and the design's limbs as drawn
        readonly int[] costNow = new int[LimbChains.MAXC], owedNow = new int[LimbChains.MAXC];
        readonly bool[] overNow = new bool[LimbChains.MAXC];
        List<EvoStudio.Limb> limbsNow = new List<EvoStudio.Limb>();
        float lastEdit;
        bool shapeStale; int limbsVersion = -1;
        public EvoPaper paper;
        const float WaveFar = 320f, WaveIn = 0.8f;
        float waveOut = 0.6f;                 // the wipe back (longer when remade: you watch the new body pop and shake)

        // the living body and your hand on it
        EvoStudioLife life;
        Vector3 touchW; bool touchOn; float touchLight, touchPress, touchRing, pokeDent;
        Matrix4x4 grabFrameInv = Matrix4x4.identity;   // the held limb's base as drawn (a head-borne limb turns with the head), undone
        Vector2 lastPointer; float lastPointerMove;
        int twitchChain = -1;                 // the limb last touched (it twitched)
        float orbitV;                         // the room's turn, carrying on a moment after you let go (deg/s)
        readonly float[] strainShow = new float[LimbChains.MAXC], strainFlash = new float[LimbChains.MAXC];
        // the limb in hand against its budget: the fraction of the wanted change it can pay for, that change, and whether
        // the hand is past it (the limb drawn a little beyond, strained, until you let go)
        double grabAfford = 1; EvoCreatorDesign.Edit grabAffordEdit; bool grabOver, wasOver;
        bool greetPending, songPending; float pendingUntil;
        static readonly int TouchId = Shader.PropertyToID("_EvoTouch"), TouchKId = Shader.PropertyToID("_EvoTouchK");

        // on screen, this frame: each limb side's nodes (GUI pixels, root first) and the same in body space
        sealed class SideScr
        {
            public int chain; public float sign; public bool leg; public float depth;
            public readonly List<Vector2> pts = new List<Vector2>();      // as drawn (the living body), GUI pixels, z distance
            public readonly List<Vector3> body = new List<Vector3>();     // as built (rest pose, body space): the drag's maths
            public readonly List<Vector3> world = new List<Vector3>();    // as drawn, world
            public readonly List<float> dist = new List<float>();         // as drawn, distance from the camera
            public readonly List<int> parts = new List<int>();            // each node's part (EvoCreatures.watchMats)
            public readonly List<Vector2> mid = new List<Vector2>();      // a leg's shin joints between knee and foot, as drawn (bones only)
        }
        readonly List<SideScr> screenLimbs = new List<SideScr>();
        readonly List<int> boneOrder = new List<int>();
        readonly List<Vector2> bonePath = new List<Vector2>();
        readonly Vector2[] spineScr = new Vector2[CreatureBlueprint.SpineK];
        bool spineSeen; float spineShow;     // how visible the spine's nodes are (the pointer close to them)

        // the pointer: what it is over
        enum Node { None, Root, Joint, End, Shaft, Spine }
        Node hoverKind; int hoverChain = -1, hoverSide = -1, hoverJoint = -1, hoverSpine = -1;
        // what it holds
        Node grabKind; int grabChain = -1, grabSide = -1, grabJoint = -1, grabSpine = -1;
        EvoCreatorDesign.Edit grab0; CreatureBlueprint grabShape0;
        Matrix4x4 grabBody, grabBodyInv; float grabDepth; Vector3 grabNode0; readonly List<Vector3> grabPts = new List<Vector3>();
        Vector3 grabTarget; bool grabMoved;   // a joint in hand: where it was last put (the right side's space)
        int trayDrag = -1, dropChain = -1, dropSide = -1;
        bool trayArmed; Vector2 trayPress;     // a token clicked (not dragged): it rides the pointer until you click a limb
        bool orbiting;
        float lastClickT; int lastClickKey = -99;

        const int Tray = 5;
        const float TrayR = 26f, TraySpace = 72f;
        const float NodeR = 14f;              // how near the pointer must be to take a node

        // ------------------------------------------------------------ opening and closing
        /// <summary>K at the den opens; K or Esc closes. True if it used the key.</summary>
        bool CreatorKeys(Keyboard kb)
        {
            if (creatorOpen)
            {
                if (studioPhase == StudioPhase.Up && (kb.kKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) { CloseCreator(); return true; }
                return kb.kKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame;
            }
            if (!kb.kKey.wasPressedThisFrame) return false;
            if (possess.journal.current == null || !liveRun.k.homeOn) { Notify("Your kind has no den yet: hold Q, standing still, on dry flat ground, to make a home"); return true; }
            if (!possess.AtDen(liveRun)) { Notify("Only at your den: follow the scent"); return true; }
            OpenCreator();
            possess.quests.Done("den", possess.levels);
            return true;
        }

        void OpenCreator()
        {
            var d = possess.design;
            if (!d.HasBase) return;
            draft = new EvoCreatorDesign.Edit[LimbChains.MAXC];
            for (int c = 0; c < draft.Length; c++) draft[c] = d.edits[c].Clone();
            draftShape = d.shape.Clone(); draftShape.line = true;
            draftFeat = (double[])d.feat.Clone(); featSel = -1; featCat = -1;
            undo.Clear();
            studio ??= new EvoStudio();
            studio.SetBase(d.baseRow, SpeciesSeed(), d.baseShape);
            limbsBase = EvoStudio.Limbs(studio.shapeBase);
            creatorDirty = true;
            creatorWasPlaying = playing; if (!Together) playing = false;
            if (journalOpen) ToggleJournal();
            studioPhase = StudioPhase.WipeIn; studioT = 0f;
            // the camera closes in; full daylight, no tilt-shift blur (the paper wants light and crisp edges)
            savedDist = rig.distance; savedPitch = rig.pitch; savedTilt = tiltShift; savedSun = lighting.fullSun;
            SetTiltShift(false); lighting.fullSun = true;
            rig.pitch = 22f;
            creatures.watchId = possess.id; creatures.partTint = null; creatures.exactPersonal = true; creatures.watchRest = true;
            // alive: its own colours, lit where you touch it (HiFor), breathing, looking, on springs (EvoStudioLife)
            life ??= new EvoStudioLife(); life.Reset();
            creatures.studioLife = life; creatures.partHi = HiFor;
            System.Array.Clear(strainShow, 0, strainShow.Length); System.Array.Clear(strainFlash, 0, strainFlash.Length);
            grabOver = wasOver = false; touchOn = false; touchLight = touchPress = touchRing = pokeDent = 0f; orbitV = 0f; twitchChain = -1;
            greetPending = true; songPending = false; pendingUntil = Time.realtimeSinceStartup + 4f;   // it looks up at you and chirps
            lastPointerMove = Time.realtimeSinceStartup; waveOut = 0.6f;
            possess.showShape = draftShape;
            limbsNow.Clear(); limbsVersion = -1; shapeStale = true;
            if (paper != null) { paper.enabled = true; paper.wave = 0f; paper.land = false; paper.amount = 1f; townPaper = 0f; }
            grabKind = Node.None; grabChain = trayDrag = hoverChain = -1; hoverKind = Node.None; orbiting = false; trayArmed = false;
            CheckMirrors();
        }

        void CloseCreator()
        {
            // keep every limb (and the spine) that can pay; the rest go back to what they were
            var d = possess.design;
            Prices();
            int dear = 0;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                if (d.Present(c) && overNow[c]) { draft[c] = d.edits[c].Clone(); draftShape.CopyChain(d.shape, c); dear++; continue; }
                d.edits[c] = draft[c].Clone();
            }
            Prices();
            // the features from what's left: if they can't be paid for, they all go back as they were
            if (featOverNow)
            {   // (taking away is free: only what was grown or added goes back)
                for (int c = 0; c < LimbChains.MAXC; c++) if (!d.Present(c)) { d.edits[c] = d.Neutral(c); draft[c] = d.Neutral(c); }
                System.Array.Copy(d.feat, draftFeat, draftFeat.Length);
                dear++;
            }
            System.Array.Copy(draftFeat, d.feat, d.feat.Length);
            Prices();
            d.shape.CopyFrom(draftShape); d.shape.line = true;
            // you as kept (limbs that couldn't pay back as they were): what the studio draws until the paper is gone
            designedRow = d.Designed(d.edits, designedRow, d.feat);
            possess.showAs = designedRow;
            creatorDirty = false;
            // a changed design: you are remade in it now, your old body gone (EvoPossession.Remake). The body the studio
            // built is the new one's, so it carries straight on (EvoCreatures.RenamePersonal); its stride and pose are
            // worked out afresh for it once the paper is gone
            int old = possess.Remake(liveRun, data);
            if (old >= 0)
            {
                creatures.RenamePersonal(old, possess.id);
                rig.followId = possess.id;
                for (int c = 0; c < draft.Length; c++) draft[c] = d.edits[c].Clone();   // nothing left to pay against the new body
                System.Array.Copy(d.feat, draftFeat, draftFeat.Length);
                // the new body pops up to size, shakes itself and sings while the paper clears
                life?.Pop(); songPending = true; pendingUntil = Time.realtimeSinceStartup + 2f; waveOut = 0.95f;
            }
            if (dear > 0) Notify("Some changes couldn't be paid for: they stay as they were");
            if (old >= 0) Notify("Your old body is gone: you live on in the new one");
            studioPhase = StudioPhase.WipeOut; studioT = 0f; Cursor.visible = true;
            grabKind = Node.None; grabChain = trayDrag = -1; orbiting = false; trayArmed = false; grabOver = false;
        }

        void StudioOff()
        {
            studioPhase = StudioPhase.Off;
            playing = creatorWasPlaying || Together;
            if (paper != null) paper.enabled = false;
            possess.showAs = null; possess.showShape = null;
            if (creatures != null)
            {
                creatures.watchId = -1; creatures.partTint = null; creatures.exactPersonal = false; creatures.studioFast = false; creatures.watchRest = false;
                creatures.studioLife = null; creatures.partHi = null;
            }
            Shader.SetGlobalVector(TouchKId, Vector4.zero);
            Cursor.visible = true;
            rig.distance = savedDist; rig.pitch = savedPitch;
            lighting.fullSun = savedSun; SetTiltShift(savedTilt);
        }

        int SpeciesSeed()
        {
            int sp = possess.species;
            return sp >= 0 && sp < data.species.Count ? data.species[sp].seed : 1;
        }

        /// <summary>The preview's mirror genes come from a copy of the kernel's maths (LimbChains.Fold): check once that it
        /// still agrees with the kernel, on your own body.</summary>
        bool mirrorsChecked;
        void CheckMirrors()
        {
            if (mirrorsChecked) return;
            mirrorsChecked = true;
            var row = (double[])possess.design.baseRow.Clone();
            var before = (double[])row.Clone();
            LimbChains.MirrorsManaged(row);
            foreach (var n in SimTables.MIRRORS)
            {
                int q = SimTables.G[n];
                if (System.Math.Abs(row[q] - before[q]) > 1e-6)
                    Debug.LogWarning($"[studio] LimbChains.Fold disagrees with SimKernel.Derived on {n}: {row[q]} vs {before[q]}");
            }
        }

        bool Grabbing => grabKind != Node.None;

        // ------------------------------------------------------------ each frame (Update)
        void CreatorFrame()
        {
            if (!creatorOpen) return;
            if (!possess.Active || possess.choosing) { StudioOff(); return; }
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            studioT += dt;
            float wave = WaveFar;
            switch (studioPhase)
            {
                case StudioPhase.WipeIn:
                    wave = WaveFar * Mathf.Pow(Mathf.Clamp01(studioT / WaveIn), 2f);
                    if (studioT >= WaveIn)
                    {
                        studioPhase = StudioPhase.Up; studioT = 0f; hintUntil = Time.realtimeSinceStartup + 9f;
                        Cursor.visible = false;        // your hand is the light on its skin (or a small dot off it)
                    }
                    break;
                case StudioPhase.WipeOut:
                    wave = WaveFar * Mathf.Pow(1f - Mathf.Clamp01(studioT / waveOut), 2f);
                    if (studioT >= waveOut) { StudioOff(); return; }
                    break;
            }
            float now = Time.realtimeSinceStartup;
            if (creatorDirty)
            {   // the design's genes and shape: cheap, every frame you change something; the world's forge rebuilds the body
                creatorDirty = false;
                designedRow = possess.design.Designed(draft, designedRow, draftFeat);
                possess.showAs = designedRow;
                draftShape.Touch();
                lastEdit = now; shapeStale = true;
            }
            // the whole shape (bounds, the skin's sockets, the spine's nodes) is a full body build on this thread: only once
            // your edits pause, never mid-drag
            if (shapeStale && designedRow != null && !Grabbing && (now - lastEdit > 0.15f || studio.shapeNow == null || studioPhase == StudioPhase.WipeIn))
            {
                shapeStale = false; lastShow = now;
                studio.Show(designedRow, SpeciesSeed(), draftShape);
            }
            // the limbs' nodes sit on the body as drawn (its parts), so they never run ahead of the mesh you see
            if (creatures.watchVersion != limbsVersion)
            {
                limbsVersion = creatures.watchVersion;
                limbsNow = EvoStudio.Limbs(creatures.watchInfos);
            }
            // the paper: everything but a column round you, as wide and tall as the design needs
            bool seen = creatures.watchFrame >= Time.frameCount - 2;
            if (paper != null && seen)
            {
                var body = creatures.watchBody;
                float sc = body.lossyScale.x;
                var b = studio.bounds;
                paper.centre = body.GetPosition();
                paper.up = data.IsPlanet ? paper.centre.normalized : Vector3.up;
                paper.keep = Mathf.Max(1f, (Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)) + 0.35f) * sc);
                paper.keepHeight = b.max.y * sc + 0.6f;
                paper.wave = wave;
                if (studioPhase == StudioPhase.WipeIn && studioT < dt * 1.5f)
                    rig.distance = Mathf.Clamp(b.extents.magnitude * sc * 2.7f, 1.8f, 30f);   // close: it fills half the view
            }
            Prices();
            // while you edit, only the quick, rough body is rebuilt and drawn; the detailed one once you let go a moment
            creatures.studioFast = Grabbing || Time.realtimeSinceStartup - lastEdit < 0.35f;
            ScreenNodes();
            LifeFrame(dt);
            if (studioPhase == StudioPhase.Up && studioT > 0.1f) StudioInput();
        }

        // ------------------------------------------------------------ the living body (EvoStudioLife) and your hand on it
        void LifeFrame(float dt)
        {
            if (life == null) return;
            float now = Time.realtimeSinceStartup;
            life.Step(dt);
            creatures.PrewarmCalls();
            // calls waiting for their voice to be made (the first of a kind renders in the background)
            if (greetPending && (now > pendingUntil || creatures.Call(CallKind.Greet, life.Rnd01))) greetPending = false;
            if (songPending && (now > pendingUntil || creatures.Call(CallKind.Song, life.Rnd01))) songPending = false;
            // strain: the limb in hand past its budget, or a refused scroll / end (a flash)
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                float want = Grabbing && grabChain == c && grabOver ? Mathf.Clamp01(0.35f + (float)(1.0 - grabAfford) * 2f) : 0f;
                want = Mathf.Max(want, strainFlash[c]);
                strainShow[c] = Mathf.MoveTowards(strainShow[c], want, dt * (want > strainShow[c] ? 6f : 2.5f));
                strainFlash[c] = Mathf.Max(0f, strainFlash[c] - dt * 2.2f);
                life.SetStrain(c, strainShow[c]);
            }
            // the hand on the limb holds it still (its spring can only shiver)
            // the hand on the limb holds it exactly where the drag puts it (its strain shows in the skin, not as a swing)
            if (Grabbing && grabChain >= 0) life.Hold(grabChain, 0f);
            life.headHeld = Grabbing;
            if (grabOver && !wasOver && grabChain >= 0)
            {   // it just went past what it can pay for: a wince and a growl
                creatures.Poke(possess.id, cam.transform.forward, 0.18f);
                if (life.Ready(CallKind.Threat, now)) creatures.Call(CallKind.Threat, life.Rnd01);
            }
            else if (grabOver && strainShow[grabChain] > 0.6f && life.Ready(CallKind.Threat, now)) creatures.Call(CallKind.Threat, life.Rnd01);
            wasOver = grabOver;
            Touch(dt);
            Look(now, dt);
            // the room keeps turning a moment after you let go of it
            if (!orbiting && !Grabbing && Mathf.Abs(orbitV) > 0.5f) { rig.yaw += orbitV * dt; orbitV *= Mathf.Exp(-dt * 5f); }
        }

        /// <summary>Where your hand is on the body (world), for the shader: the node in hand, the node or limb under the
        /// pointer, else the skin of the trunk under it; a socket (a root) shows as a lit ring.</summary>
        void Touch(float dt)
        {
            bool up = studioPhase == StudioPhase.Up && creatures.watchFrame >= Time.frameCount - 2;
            float sc = up ? creatures.watchBody.lossyScale.x : 1f;
            float rT = 0.07f * Mathf.Max(0.3f, studio.bounds.extents.magnitude) * sc;
            bool on = false, ring = false; Vector3 at = touchW;
            if (up && trayDrag < 0 && !orbiting)
            {
                if (Grabbing && grabKind != Node.Spine && grabSide >= 0 && grabSide < screenLimbs.Count && grabJoint >= 0 && grabJoint < screenLimbs[grabSide].world.Count)
                { at = screenLimbs[grabSide].world[grabJoint]; on = true; ring = grabKind == Node.Root; }
                else if (Grabbing && grabKind == Node.Spine && studio.shapeNow?.spineCtl != null)
                { at = creatures.watchBody.MultiplyPoint3x4(studio.SpineNow(grabSpine, draftShape)); on = true; }
                else if (!Grabbing && hoverKind == Node.Spine && studio.shapeNow?.spineCtl != null)
                { at = creatures.watchBody.MultiplyPoint3x4(studio.SpineNow(hoverSpine, draftShape)); on = true; }
                else if (!Grabbing && hoverSide >= 0 && hoverSide < screenLimbs.Count && (hoverKind == Node.Root || hoverKind == Node.Joint || hoverKind == Node.End))
                { at = screenLimbs[hoverSide].world[hoverJoint]; on = true; ring = hoverKind == Node.Root; }
                else if (!Grabbing && hoverKind == Node.Shaft && hoverSide >= 0 && hoverSide < screenLimbs.Count)
                    on = ShaftPoint(screenLimbs[hoverSide], MouseGui(), out at);
                else if (!Grabbing && SkinHit(Mouse.current.position.ReadValue(), out var hit)) { at = hit; on = true; }
            }
            touchOn = on;
            if (on) touchW = at;
            float k = Mathf.Clamp01(dt * 12f);
            touchLight = Mathf.Lerp(touchLight, on ? 1f : 0f, k);
            touchPress = Mathf.Lerp(touchPress, on && Grabbing ? 1f : 0f, k);
            touchRing = Mathf.Lerp(touchRing, on && ring ? 1f : 0f, k);
            pokeDent = Mathf.Max(0f, pokeDent - dt * 4f);
            float rim = studioPhase == StudioPhase.Up ? 1f : studioPhase == StudioPhase.WipeIn ? Mathf.Clamp01(studioT / WaveIn) : 1f - Mathf.Clamp01(studioT / waveOut);
            Shader.SetGlobalVector(TouchId, new Vector4(touchW.x, touchW.y, touchW.z, rT * (1f + 0.7f * touchRing)));
            Shader.SetGlobalVector(TouchKId, new Vector4(0.55f * touchLight, Mathf.Max(touchPress * 0.6f, pokeDent), touchRing, rim));
        }

        /// <summary>The point along a limb (drawn, world) nearest the pointer on screen.</summary>
        static bool ShaftPoint(SideScr sd, Vector2 m, out Vector3 at)
        {
            at = default; float best = 1e9f;
            for (int j = 0; j + 1 < sd.pts.Count && j + 1 < sd.world.Count; j++)
            {
                Vector2 a = sd.pts[j], b = sd.pts[j + 1]; var ab = b - a;
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(m - a, ab) / ab.sqrMagnitude) : 0f;
                float dd = (a + ab * t - m).magnitude;
                if (dd < best) { best = dd; at = Vector3.Lerp(sd.world[j], sd.world[j + 1], t); }
            }
            return best < 1e8f;
        }

        /// <summary>The trunk's skin under a screen point (world): of its surface points (the sockets grid) the pointer's ray
        /// passes through, the nearest the camera.</summary>
        bool SkinHit(Vector2 screen, out Vector3 world)
        {
            world = default;
            var grid = studio.shapeNow?.sockets;
            if (grid == null || creatures.watchFrame < Time.frameCount - 2) return false;
            var ray = cam.ScreenPointToRay(screen);
            var body = creatures.watchBody; var inv = body.inverse;
            Vector3 o = inv.MultiplyPoint3x4(ray.origin), dir = inv.MultiplyVector(ray.direction).normalized;
            float eps = 0.035f * Mathf.Max(0.2f, studio.bounds.extents.magnitude);
            float hitT = 1e9f; bool hit = false; Vector3 hp = default;
            for (int i = 0; i < grid.Length; i++)
                for (int sd = 0; sd < 2; sd++)
                {
                    var v = grid[i]; if (sd == 1) { if (Mathf.Abs(v.z) < 1e-5f) continue; v.z = -v.z; }
                    var w = v - o; float t = Vector3.Dot(w, dir);
                    if (t <= 0 || t >= hitT) continue;
                    if ((w - dir * t).magnitude < eps) { hitT = t; hit = true; hp = v; }
                }
            if (hit) world = body.MultiplyPoint3x4(hp);
            return hit;
        }

        /// <summary>Where it looks: your hand on it (or the limb in hand); the pointer out in the room; you, once the pointer
        /// has rested a while.</summary>
        void Look(float now, float dt)
        {
            var mp = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
            if ((mp - lastPointer).sqrMagnitude > 9f) { lastPointer = mp; lastPointerMove = now; }
            Vector3 look;
            if (Grabbing || (touchOn && now - lastPointerMove < EvoStudioLife.IdleGlance)) look = touchW;
            else if (now - lastPointerMove >= EvoStudioLife.IdleGlance || studioPhase != StudioPhase.Up) look = cam.transform.position;
            else
            {   // the pointer out in the room: a point along its ray as far off as the animal
                var ray = cam.ScreenPointToRay(mp);
                float depth = Vector3.Dot(creatures.watchBody.GetPosition() - cam.transform.position, cam.transform.forward);
                look = ray.origin + ray.direction * (depth / Mathf.Max(0.05f, Vector3.Dot(ray.direction, cam.transform.forward)));
            }
            life.lookAt = Vector3.Lerp(life.lookAt, look, life.lookW <= 0.01f ? 1f : Mathf.Clamp01(dt * 10f));
            life.lookW = Mathf.MoveTowards(life.lookW, studioPhase == StudioPhase.WipeOut ? 0f : 1f, dt * 2f);
        }

        /// <summary>Each part's light (EvoCreatures.partHi): the limb under your hand glows warm, warmer the more of its
        /// points this change spends; a limb past its budget is strained (flushed, taut, shivering); the back glows when
        /// its spine is under your hand.</summary>
        Vector2 HiFor(PartInfo p)
        {
            if (draft == null || studioPhase == StudioPhase.Off) return default;
            int c = p.chain;
            float strain = c >= 0 && c < strainShow.Length ? strainShow[c] : 0f;
            float glow = 0f;
            if (studioPhase == StudioPhase.Up)
            {
                if (SpineActive) glow = p.kind == "body" ? 0.3f : 0f;
                else if (c >= 0 && c == ActiveChain) glow = 0.4f + 0.5f * Spent(c);
            }
            return new Vector2(glow, strain);
        }

        /// <summary>How much of what limb c can spend this change uses (0 free .. 1 all of it).</summary>
        float Spent(int c)
        {
            var lv = possess.levels;
            if (lv.unlimited) return owedNow[c] > 0 ? 0.3f : 0f;
            int pts = lv.Points(c);
            return pts <= 0 ? (owedNow[c] > 0 ? 1f : 0f) : Mathf.Clamp01(owedNow[c] / (float)pts);
        }

        Vector3 ToGui(Vector3 bodyPoint) => ToGui(bodyPoint, creatures.watchBody);
        Vector3 ToGui(Vector3 bodyPoint, Matrix4x4 body)
        {
            var p = cam.WorldToScreenPoint(body.MultiplyPoint3x4(bodyPoint));
            return new Vector3(p.x, Screen.height - p.y, p.z);
        }

        void ScreenNodes()
        {
            screenLimbs.Clear(); spineSeen = false;
            if (creatures == null || creatures.watchFrame < Time.frameCount - 2) return;
            var mats = creatures.watchMats; var wb = creatures.watchBody;
            foreach (var l in limbsNow)
                for (int si = 0; si < l.sides.Count; si++)
                {
                    var sd = new SideScr { chain = l.chain, sign = l.sideSign[si], leg = l.leg };
                    float z = 0;
                    var side = l.sides[si]; var ids = si < l.parts.Count ? l.parts[si] : null;
                    for (int j = 0; j < side.Count; j++)
                    {   // where the node is drawn: on its part as the living body moves it (EvoCreatures.watchMats)
                        var p = side[j];
                        int pi = ids != null && j < ids.Count ? ids[j] : -1;
                        var drawn = pi >= 0 && pi < mats.Length ? mats[pi].MultiplyPoint3x4(p) : p;
                        var g = ToGui(drawn); sd.pts.Add(g); sd.dist.Add(g.z); sd.body.Add(p); sd.parts.Add(pi); sd.world.Add(wb.MultiplyPoint3x4(drawn)); z += g.z;
                    }
                    sd.depth = z / Mathf.Max(1, sd.pts.Count);
                    // the shin's own joints (the hock...), on the shin as drawn, so its bones bend where the leg does
                    var mids = si < l.mids.Count ? l.mids[si] : null;
                    if (mids != null && ids != null && ids.Count >= 3)
                    {
                        int sp = ids[2];
                        foreach (var p in mids)
                        {
                            var g = ToGui(sp >= 0 && sp < mats.Length ? mats[sp].MultiplyPoint3x4(p) : p);
                            if (g.z > 0) sd.mid.Add(g);
                        }
                    }
                    screenLimbs.Add(sd);
                }
            var ctl = studio.shapeNow?.spineCtl;
            if (ctl != null && ctl.Length == CreatureBlueprint.SpineK)
            {   // on the trunk as drawn (it breathes, rears, rolls, flinches: the vertebrae go with it)
                int bi = -1;
                var infos = creatures.watchInfos;
                for (int i = 0; i < infos.Count && i < mats.Length; i++) if (infos[i].kind == "body") { bi = i; break; }
                spineSeen = true;
                for (int k = 0; k < ctl.Length; k++)
                {
                    Vector3 p = studio.SpineNow(k, draftShape);      // (mid-drag: where the blueprint has it, no build yet)
                    var g = ToGui(bi >= 0 ? mats[bi].MultiplyPoint3x4(p) : p); spineScr[k] = g; if (g.z <= 0) spineSeen = false;
                }
            }
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).magnitude;
        }

        Vector2 MouseGui()
        {
            var m = Mouse.current.position.ReadValue();
            return new Vector2(m.x, Screen.height - m.y);
        }

        // the two ways back, beside the K cap: 0 the design as last kept, 1 your own body (no changes)
        Vector2 ResetPos(int k) => new Vector2(Screen.width - 46f - 52f * (k + 1), 40f);
        int ResetAt(Vector2 m) { for (int k = 0; k < 2; k++) if ((ResetPos(k) - m).magnitude < 21f) return k; return -1; }
        static readonly string[] ResetWords = { "back to the design you last kept", "back to your own body: no changes" };

        void ResetTo(int k)
        {
            var d = possess.design;
            PushUndo();
            for (int c = 0; c < draft.Length; c++) draft[c] = k == 0 ? d.edits[c].Clone() : d.Neutral(c);
            draftShape.CopyFrom(k == 0 ? d.shape : d.baseShape); draftShape.line = true;
            if (k == 0) System.Array.Copy(d.feat, draftFeat, draftFeat.Length);
            else for (int q = 0; q < draftFeat.Length; q++) draftFeat[q] = double.NaN;
            featSel = -1;
            creatorDirty = true;
        }

        void ResetLimb(int c)
        {
            var d = possess.design;
            PushUndo(); draft[c] = d.Neutral(c); draftShape.CopyChain(d.baseShape, c); creatorDirty = true;
        }

        Vector2 TrayPos(int k) => new Vector2(Screen.width * 0.5f + (k - (Tray - 1) * 0.5f) * TraySpace, Screen.height - 58f);

        int TrayAt(Vector2 m)
        {
            for (int k = 0; k < Tray; k++) if ((TrayPos(k) - m).magnitude < TrayR + 4) return k;
            return -1;
        }

        /// <summary>How much the spine's nodes show: they fade in as the pointer comes near them.</summary>
        float SpineNear(Vector2 m)
        {
            if (!spineSeen) return 0f;
            float best = 1e9f;
            for (int k = 0; k + 1 < spineScr.Length; k++) best = Mathf.Min(best, SegDist(m, spineScr[k], spineScr[k + 1]));
            return Mathf.Clamp01(1f - (best - 25f) / 55f);
        }

        /// <summary>Spine vertebra k on screen: a bone centred on its node, reaching halfway to each neighbour (the ends as
        /// far out as in), so the bone you see is the handle.</summary>
        void Vertebra(int k, out Vector2 a, out Vector2 b)
        {
            int n = spineScr.Length; var p = spineScr[k];
            var prev = k > 0 ? spineScr[k - 1] : p - (spineScr[1] - p);
            var next = k + 1 < n ? spineScr[k + 1] : p + (p - spineScr[n - 2]);
            a = Vector2.Lerp(p, prev, 0.5f); b = Vector2.Lerp(p, next, 0.5f);
        }

        /// <summary>The node under the pointer: a limb's end, joint or root (nearest wins), else a spine vertebra (once
        /// they show), else somewhere along a limb.</summary>
        void Pick(Vector2 m)
        {
            hoverKind = Node.None; hoverChain = hoverSide = hoverJoint = hoverSpine = -1;
            float best = NodeR;
            for (int i = 0; i < screenLimbs.Count; i++)
            {
                var sd = screenLimbs[i];
                if (sd.pts.Count < 2 || sd.depth <= 0) continue;
                for (int j = 0; j < sd.pts.Count; j++)
                {
                    float dd = (sd.pts[j] - m).magnitude - (j == sd.pts.Count - 1 ? 2f : 0f);   // ends win ties
                    if (dd < best) { best = dd; hoverChain = sd.chain; hoverSide = i; hoverJoint = j; hoverKind = j == 0 ? Node.Root : j == sd.pts.Count - 1 ? Node.End : Node.Joint; }
                }
            }
            if (hoverKind != Node.None) return;
            if (SpineNear(m) > 0.3f)
            {   // a vertebra: anywhere along the bone takes it (each is centred on its node)
                best = NodeR;
                for (int k = 0; k < spineScr.Length; k++)
                {
                    Vertebra(k, out var va, out var vb);
                    float dd = SegDist(m, va, vb);
                    if (dd < best) { best = dd; hoverSpine = k; hoverKind = Node.Spine; }
                }
                if (hoverKind != Node.None) return;
            }
            best = 10f;
            for (int i = 0; i < screenLimbs.Count; i++)
            {
                var sd = screenLimbs[i];
                if (sd.pts.Count < 2 || sd.depth <= 0) continue;
                for (int j = 0; j + 1 < sd.pts.Count; j++)
                {
                    float dd = SegDist(m, sd.pts[j], sd.pts[j + 1]);
                    if (dd < best) { best = dd; hoverChain = sd.chain; hoverSide = i; hoverJoint = -1; hoverKind = Node.Shaft; }
                }
            }
        }

        void PushUndo()
        {
            var snap = new EvoCreatorDesign.Edit[draft.Length];
            for (int c = 0; c < draft.Length; c++) snap[c] = draft[c].Clone();
            undo.Add((snap, draftShape.Clone(), (double[])draftFeat.Clone()));
            if (undo.Count > 60) undo.RemoveAt(0);
            lastUndoPush = Time.realtimeSinceStartup;
        }

        /// <summary>Where the pointer is, held at a fixed distance from the camera (the grabbed node's), in the body's space
        /// as it stood when you took hold.</summary>
        Vector3 PointerAtDepth()
        {
            var ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            float along = Vector3.Dot(ray.direction, cam.transform.forward);
            var w = ray.origin + ray.direction * (grabDepth / Mathf.Max(0.05f, along));
            return grabFrameInv.MultiplyPoint3x4(grabBodyInv.MultiplyPoint3x4(w));
        }

        void TakeHold(Node kind, Vector3 bodyNode)
        {
            PushUndo();
            grabKind = kind; grabChain = hoverChain; grabSide = hoverSide; grabJoint = hoverJoint; grabSpine = hoverSpine;
            grab0 = grabChain >= 0 ? draft[grabChain].Clone() : default;
            grabShape0 = draftShape.Clone();
            grabBody = creatures.watchBody; grabBodyInv = grabBody.inverse;
            grabNode0 = bodyNode;
            // the limb's base as drawn: a limb on the head turns with it (the head holds still while you hold the limb), so
            // the pointer is taken into that frame and the node lands under it; on the trunk it's the body itself
            grabFrameInv = Matrix4x4.identity;
            var drawnNode = bodyNode;
            if (kind != Node.Spine && hoverSide >= 0 && hoverSide < screenLimbs.Count)
            {
                var sdh = screenLimbs[hoverSide]; var mats = creatures.watchMats;
                int bp = sdh.parts.Count > 0 ? sdh.parts[0] : -1;
                if (bp >= 0 && bp < mats.Length) grabFrameInv = mats[bp].inverse;   // (Drag mirrors a left limb's point after)
                if (hoverJoint >= 0 && hoverJoint < sdh.world.Count) drawnNode = grabBodyInv.MultiplyPoint3x4(sdh.world[hoverJoint]);
            }
            grabDepth = Vector3.Dot(grabBody.MultiplyPoint3x4(drawnNode) - cam.transform.position, cam.transform.forward);
            grabPts.Clear(); grabMoved = false; grabOver = wasOver = false; grabAfford = 1;
            orbitV = 0f;                           // the room stops: nothing moves under your hand but the limb
            // it feels your hand: now and then a chirp (no flinch: the body must stay put under the node you hold)
            if (life != null && life.Rnd01 < 0.35f && life.Ready(CallKind.Greet, Time.realtimeSinceStartup)) creatures.Call(CallKind.Greet, life.Rnd01);
            if (grabSide >= 0 && grabSide < screenLimbs.Count)
            {   // the limb's nodes, seen from its right side (the left mirrors it)
                var sd = screenLimbs[grabSide];
                foreach (var p in sd.body) grabPts.Add(sd.sign < 0 ? new Vector3(p.x, p.y, -p.z) : p);
            }
        }

        void StudioInput()
        {
            var mouse = Mouse.current; var kb = Keyboard.current;
            if (mouse == null || OnlineOpen) return;                 // a dialog (save, load) has the pointer
            var m = MouseGui();
            if (!Grabbing && trayDrag < 0 && !orbiting && OverStudioButtons(m))
            {   // on Save / Load: their clicks are theirs
                hoverKind = Node.None; hoverChain = hoverSide = hoverJoint = hoverSpine = -1;
                return;
            }
            var d = possess.design;
            bool down = mouse.leftButton.wasPressedThisFrame, held = mouse.leftButton.isPressed, up = mouse.leftButton.wasReleasedThisFrame;
            var delta = mouse.delta.ReadValue();       // screen pixels, y up
            bool shift = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
            spineShow = Mathf.MoveTowards(spineShow, Grabbing && grabKind == Node.Spine ? 1f : SpineNear(m), Time.unscaledDeltaTime * 6f);

            if (kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) && kb.zKey.wasPressedThisFrame && undo.Count > 0)
            {
                var (e, s, f) = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1);
                draft = e; draftShape.CopyFrom(s); draftShape.line = true; draftFeat = f; creatorDirty = true;
            }

            if (!Grabbing && trayDrag < 0 && !orbiting) Pick(m);
            if (!Grabbing && trayDrag < 0 && OverFeatures(m)) { hoverKind = Node.None; hoverChain = hoverSide = hoverJoint = hoverSpine = -1; }
            // a limb first touched twitches under your hand
            if (!Grabbing && hoverChain >= 0 && hoverChain != twitchChain && life != null) life.Twitch(hoverChain, 0.6f);
            if (!Grabbing) twitchChain = hoverChain;

            // press
            if (down)
            {
                int t = TrayAt(m), rs = ResetAt(m), fg = CatAt(m), ft = FeatAt(m), fc = ChipAt(m);
                if (fg >= 0 || ft >= 0 || fc >= 0) { if (fg >= 0) CatClick(fg); else if (ft >= 0) FeatureClick(ft); else ChipClick(fc); trayArmed = false; trayDrag = -1; down = false; }
                else if (rs >= 0) { ResetTo(rs); trayArmed = false; trayDrag = -1; down = false; }
                else if (trayArmed && t < 0)
                {   // a token in hand: this click puts it on the limb under the pointer (or puts it back)
                    if (dropChain >= 0) DropTip(d);
                    trayArmed = false; trayDrag = -1; dropChain = -1;
                    down = false;
                }
                else if (t >= 0) { trayDrag = t; trayArmed = false; trayPress = m; }
                else if (hoverKind != Node.None && hoverKind != Node.Shaft)
                {
                    float now = Time.realtimeSinceStartup;
                    int key = hoverKind == Node.Spine ? -10 : hoverChain;
                    if (key == lastClickKey && now - lastClickT < 0.35f)
                    {   // double-click: that limb (or the spine) back as it was
                        if (hoverKind == Node.Spine) { PushUndo(); draftShape.CopySpine(d.baseShape); creatorDirty = true; }
                        else ResetLimb(hoverChain);
                        lastClickKey = -99;
                    }
                    else
                    {
                        lastClickKey = key; lastClickT = now;
                        Vector3 node = hoverKind == Node.Spine ? studio.SpineNow(hoverSpine, draftShape) : screenLimbs[hoverSide].body[hoverJoint];
                        TakeHold(hoverKind, node);
                    }
                }
                else if (hoverKind == Node.Shaft && Time.realtimeSinceStartup - lastClickT < 0.35f && lastClickKey == hoverChain)
                { ResetLimb(hoverChain); lastClickKey = -99; }
                else
                {
                    if (hoverKind == Node.Shaft) { lastClickKey = hoverChain; lastClickT = Time.realtimeSinceStartup; }
                    if (touchOn && life != null)
                    {   // a poke on its skin: it gives under your finger and flinches; it may chirp
                        pokeDent = 1f;
                        creatures.Poke(possess.id, cam.transform.forward, 0.22f);
                        if (hoverChain >= 0) life.Twitch(hoverChain, 1.2f);
                        if (life.Rnd01 < 0.6f && life.Ready(CallKind.Greet, Time.realtimeSinceStartup)) creatures.Call(CallKind.Greet, life.Rnd01);
                    }
                    orbiting = true; orbitV = 0f;
                }
            }
            if (mouse.rightButton.wasPressedThisFrame && !Grabbing && trayDrag < 0) orbiting = true;

            // drag
            if (Grabbing && held) Drag(d);
            if (orbiting && (held || mouse.rightButton.isPressed))
            {
                rig.yaw += delta.x * 0.3f;
                orbitV = Mathf.Clamp(Mathf.Lerp(orbitV, delta.x * 0.3f / Mathf.Max(0.008f, Time.unscaledDeltaTime), 0.5f), -240f, 240f);
                rig.pitch = Mathf.Clamp(rig.pitch - delta.y * 0.22f, 3f, 80f);
            }
            if (trayDrag >= 0) DropTarget(m);

            // release
            if (up || (!held && !mouse.rightButton.isPressed))
            {
                if (trayDrag >= 0 && !trayArmed)
                {
                    if (dropChain >= 0) { DropTip(d); trayDrag = -1; }
                    else if ((m - trayPress).magnitude < 8f) trayArmed = true;   // a click on a token: carry it
                    else trayDrag = -1;
                }
                if (Grabbing && grabKind == Node.Joint || Grabbing && grabKind == Node.End)
                    if (grabMoved && grabSide >= 0 && grabSide < screenLimbs.Count && screenLimbs[grabSide].leg) SettleLeg();
                if (Grabbing && grabChain >= 0) LetGoOfLimb();
                if (Grabbing) creatorDirty = true;            // the last shape at full rate
                grabKind = Node.None; grabChain = -1; orbiting = false;
                if (!trayArmed) { trayDrag = -1; dropChain = -1; }
            }

            // scroll
            float sc = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(sc) > 0.01f && !Grabbing && trayDrag < 0)
            {
                float steps = Mathf.Abs(sc) >= 20f ? sc / 120f : Mathf.Sign(sc);
                int fs = FeatAt(m); if (fs < 0 && ChipAt(m) >= 0) fs = featSel;
                if (fs >= 0) FeatureScroll(fs, steps);
                else if (hoverKind != Node.None) Scroll(d, steps, shift);
                else rig.distance = Mathf.Clamp(rig.distance * (1f - 0.08f * steps), 1.5f, 40f);
            }
        }

        /// <summary>The node in hand follows the pointer.</summary>
        void Drag(EvoCreatorDesign d)
        {
            bool changed = false;
            if (grabKind == Node.Spine)
            {   // a spine node: where the pointer is (same distance from the camera), on the body's midline; its neighbours
                // come along by a falloff (CreatureBlueprint.SpreadSpine), so the back bends in an arc, not a spike
                var T = PointerAtDepth();
                float S = Mathf.Max(0.05f, studio.shapeNow.S);
                var o = grabShape0.spine[grabSpine];
                var nw = new Vector3(o.x + (T.x - grabNode0.x) / S, o.y + (T.y - grabNode0.y) / S, o.z);
                nw.x = Mathf.Clamp(nw.x, -0.9f, 0.9f); nw.y = Mathf.Clamp(nw.y, -0.9f, 0.9f);
                if ((nw - draftShape.spine[grabSpine]).sqrMagnitude > 1e-8f) { draftShape.SpreadSpine(grabShape0, grabSpine, nw - o); changed = true; }
            }
            else if (grabChain >= 0)
            {
                var e = draft[grabChain];
                if (grabKind == Node.Root)
                {   // the root: on the skin under the pointer (a ray from the camera onto the body's sockets)
                    if (PickSocket(Mouse.current.position.ReadValue(), out float su, out float sth, out float sside))
                    {
                        KeepRole(grabChain, grab0.u, grab0.th, ref su, ref sth);
                        if (System.Math.Abs(e.u - su) > 1e-4 || System.Math.Abs(e.th - sth) > 1e-4 || !draftShape.RootFree(grabChain) || draftShape.Side(grabChain) != sside)
                        { e.u = su; e.th = sth; draftShape.rootFree[grabChain] = 1f; draftShape.rootSide[grabChain] = sside; changed = true; }
                    }
                }
                else if (grabJoint >= 1 && grabJoint < grabPts.Count)
                {   // a joint or the end: where the pointer is (same distance from the camera); the segment before it turns
                    // and stretches to reach it, what comes after rides along
                    var T = PointerAtDepth();
                    if (grabSide >= 0 && grabSide < screenLimbs.Count && screenLimbs[grabSide].sign < 0) T.z = -T.z;
                    grabTarget = T; grabMoved = true;
                    int seg = grabJoint - 1;
                    var P = grabPts[seg]; var cur = grabPts[grabJoint] - P; var v = T - P;
                    if (cur.sqrMagnitude > 1e-8f && v.sqrMagnitude > 1e-6f)
                    {
                        int bi = CreatureBlueprint.I(grabChain, seg);
                        draftShape.bend[bi] = Quaternion.FromToRotation(cur.normalized, v.normalized) * grabShape0.bend[bi];
                        float ratio = v.magnitude / cur.magnitude;
                        if (screenLimbs[grabSide].leg)
                        {   // a leg is drawn as thigh and shin from its whole length
                            float sum = 0; for (int j = 0; j + 1 < grabPts.Count; j++) sum += (grabPts[j + 1] - grabPts[j]).magnitude;
                            float now = sum - cur.magnitude + v.magnitude;
                            e.lenMul = System.Math.Round(Clamp(grab0.lenMul * now / Mathf.Max(1e-4f, sum), 0.2, d.MaxLenMul(grabChain)), 3);
                        }
                        else e.segLen[seg] = System.Math.Round(Clamp(grab0.segLen[seg] * ratio, d.MinSegLen(grabChain, seg, e.lenMul), d.MaxSegLen(grabChain, seg, e.lenMul)), 3);
                        changed = true;
                    }
                }
                draft[grabChain] = e;
                if (changed) Budget(d);
            }
            if (changed) creatorDirty = true;
        }

        int Owes(int c, in EvoCreatorDesign.Edit e) => Mathf.Max(0, possess.design.Cost(c, e) - possess.design.paid[c]);
        bool CanPay(int c, in EvoCreatorDesign.Edit e) => Owes(c, e) <= possess.levels.Points(c);

        /// <summary>Part of the way from a to b (every gene-carrying number; the joint count from b).</summary>
        static EvoCreatorDesign.Edit LerpEdit(in EvoCreatorDesign.Edit a, in EvoCreatorDesign.Edit b, double t)
        {
            var r = b.Clone();
            r.lenMul = a.lenMul + (b.lenMul - a.lenMul) * t; r.radMul = a.radMul + (b.radMul - a.radMul) * t;
            r.u = a.u + (b.u - a.u) * t; r.th = a.th + (b.th - a.th) * t;
            for (int i = 0; i < r.tip.Length; i++) r.tip[i] = a.tip[i] + (b.tip[i] - a.tip[i]) * t;
            for (int i = 0; i < r.segLen.Length; i++) { r.segLen[i] = a.segLen[i] + (b.segLen[i] - a.segLen[i]) * t; r.segRad[i] = a.segRad[i] + (b.segRad[i] - a.segRad[i]) * t; }
            return r;
        }

        /// <summary>The farthest part of the way from the grab's start to `want` the limb can pay for (bends are free, so
        /// they always go all the way: only its genes are held back).</summary>
        double Affordable(int c, in EvoCreatorDesign.Edit want, out EvoCreatorDesign.Edit afford)
        {
            afford = want;
            if (CanPay(c, want)) return 1;
            double lo = 0, hi = 1;
            if (!CanPay(c, grab0)) { afford = grab0.Clone(); return 0; }
            for (int i = 0; i < 12; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (CanPay(c, LerpEdit(grab0, want, mid))) lo = mid; else hi = mid;
            }
            afford = LerpEdit(grab0, want, lo);
            return lo;
        }

        /// <summary>The limb in hand against its points: past them it gives only a little beyond what it can pay for (an
        /// elastic: the further you pull, the less it comes), strained, until you let go (LetGoOfLimb).</summary>
        void Budget(EvoCreatorDesign d)
        {
            int c = grabChain;
            var want = draft[c];
            grabAfford = Affordable(c, want, out grabAffordEdit);
            grabOver = grabAfford < 1;
            if (!grabOver) return;
            double rest = 1 - grabAfford;
            draft[c] = LerpEdit(grab0, want, grabAfford + rest * 0.25 * (1 - System.Math.Exp(-rest * 4)));
        }

        /// <summary>Let go of a limb: past its budget it springs back to what it can pay for; either way it wobbles and settles
        /// (harder the further you pulled it), and a good change that cost something may get a contented purr.</summary>
        void LetGoOfLimb()
        {
            int c = grabChain;
            if (c < 0 || draft == null) return;
            bool back = !CanPay(c, draft[c]);
            if (back) { Affordable(c, draft[c], out var a); draft[c] = a; strainFlash[c] = 0.5f; }
            if (life == null) return;
            float S = Mathf.Max(0.05f, studio.shapeNow != null ? studio.shapeNow.S : 1f);
            Vector3 axis = Vector3.zero; float pulled = 0.3f;
            if (grabMoved && grabJoint >= 1 && grabJoint < grabPts.Count)
            {
                var pull = grabTarget - grabPts[grabJoint];
                pulled = pull.magnitude / S;
                axis = Vector3.Cross(grabPts[grabJoint] - grabPts[0], pull);
            }
            life.Wobble(c, back ? Mathf.Max(0.8f, pulled) : pulled, axis);
            if (!back && possess.design.Cost(c, draft[c]) > possess.design.paid[c] && life.Rnd01 < 0.5f && life.Ready(CallKind.Rest, Time.realtimeSinceStartup))
                creatures.Call(CallKind.Rest, life.Rnd01);
            grabOver = false;
        }

        /// <summary>A change refused (a scroll or an end the limb can't pay for): it strains a moment and winces.</summary>
        void Refuse(int c)
        {
            if (c >= 0 && c < strainFlash.Length) strainFlash[c] = 1f;
            life?.Twitch(c, 1.6f);
            creatures.Poke(possess.id, cam.transform.forward, 0.12f);
            if (life != null && life.Ready(CallKind.Threat, Time.realtimeSinceStartup)) creatures.Call(CallKind.Threat, life.Rnd01);
        }

        /// <summary>A leg's design pins its foot to the ground and sets the body's height from the leg's length, so its knee
        /// and foot don't move in step with its genes: once you let go, build it, see where the joint went, and correct the
        /// leg's length and turn toward where you put it (a few rounds, on this thread: a moment's work, once).</summary>
        void SettleLeg()
        {
            var d = possess.design; int c = grabChain, j = grabJoint, seg = j - 1;
            float sign = screenLimbs[grabSide].sign;
            for (int it = 0; it < 4; it++)
            {
                designedRow = d.Designed(draft, designedRow, draftFeat); draftShape.Touch();
                studio.Show(designedRow, SpeciesSeed(), draftShape);
                var l = EvoStudio.Limbs(studio.shapeNow).Find(x => x.chain == c);
                if (l == null || !l.leg) return;
                int si = l.sideSign.IndexOf(sign); if (si < 0) si = 0;
                var pts = l.sides[si];
                if (j >= pts.Count) return;
                Vector3 M(Vector3 p) => l.sideSign[si] < 0 ? new Vector3(p.x, p.y, -p.z) : p;
                Vector3 P = M(pts[seg]), got = M(pts[j]);
                Vector3 want = grabTarget - grabPts[seg] + P;         // the same reach from the joint before, wherever it is now
                Vector3 g = got - P, w = want - P;
                if ((got - want).magnitude < 0.004f * Mathf.Max(0.1f, studio.bounds.extents.magnitude) || g.sqrMagnitude < 1e-8f || w.sqrMagnitude < 1e-8f) break;
                int bi = CreatureBlueprint.I(c, seg);
                draftShape.bend[bi] = Quaternion.FromToRotation(g.normalized, w.normalized) * draftShape.bend[bi];
                var e = draft[c];
                e.lenMul = System.Math.Round(Clamp(e.lenMul * w.magnitude / g.magnitude, 0.2, d.MaxLenMul(c)), 4);
                draft[c] = e;
            }
            shapeStale = false;
        }

        void Scroll(EvoCreatorDesign d, float steps, bool shift)
        {
            if (Time.realtimeSinceStartup - lastUndoPush > 0.8f) PushUndo();
            if (hoverKind == Node.Spine)
            {
                // thicker or thinner there, easing into the neighbours (a smooth swell, not a lump)
                draftShape.SpreadSpine(draftShape.Clone(), hoverSpine, new Vector3(0f, 0f, 0.05f * steps)); creatorDirty = true;
                return;
            }
            if (hoverChain < 0) return;
            var e = draft[hoverChain].Clone();
            bool leg = hoverSide >= 0 && hoverSide < screenLimbs.Count && screenLimbs[hoverSide].leg;
            if (hoverKind == Node.End && (shift || leg))
            {   // a stronger or weaker end
                int kind = TipKindOf(e.tip);
                if (kind >= 0) e.tip[kind] = System.Math.Round(Clamp(e.tip[kind] + 0.05 * steps, 0.05, 1), 2);
            }
            else if (hoverKind == Node.End)
            {   // one joint more or fewer
                int nb = d.BaseSegments(hoverChain), n = Mathf.Clamp(nb + e.dn + (steps > 0 ? 1 : -1), 1, LimbChains.MAXS);
                e.dn = n - nb;
            }
            else if ((hoverKind == Node.Joint || hoverKind == Node.Root) && !leg && hoverJoint >= 0 && hoverJoint < LimbChains.MAXS)
                e.segRad[hoverJoint] = System.Math.Round(Clamp(e.segRad[hoverJoint] * (1 + 0.06 * steps), 0.4, 2.5), 3);
            else e.radMul = System.Math.Round(Clamp(e.radMul * (1 + 0.05 * steps), EvoCreatorDesign.MIN_MUL, EvoCreatorDesign.MAX_MUL), 3);
            // a step it can't pay for doesn't happen (going back toward what it was always can)
            if (!CanPay(hoverChain, e) && Owes(hoverChain, e) > Owes(hoverChain, draft[hoverChain])) { Refuse(hoverChain); return; }
            draft[hoverChain] = e; creatorDirty = true;
            life?.Twitch(hoverChain, 0.35f);
        }

        /// <summary>A limb's kind (0 leg, 1 tail, 2 head, 3 arm: the sim's roles, LimbChains.Measure) with its root at (u, th).</summary>
        int RoleAt(int c, double u, double th)
        {
            var row = designedRow ?? possess.design.baseRow;
            int o = LimbChains.Off(c);
            roleTmp ??= new double[LimbChains.PER];
            double size = SimTables.G.TryGetValue("size", out int si) ? row[si] : 1.0;
            var g = LimbChains.Measure(n =>
            {
                int f = System.Array.IndexOf(roleNames, n);
                return f == LimbChains.U ? (float)u : f == LimbChains.TH ? (float)th : f >= 0 ? (float)row[o + f] : 0f;
            }, c, size, roleTmp);
            return g.legW >= 0.5 ? 0 : g.tailW >= 0.5 ? 1 : g.headW >= 0.5 ? 2 : 3;
        }
        double[] roleTmp; string[] roleNames; int roleNamesFor = -1;

        /// <summary>Dragging a root never turns the limb into another kind (a leg into an arm, an arm into a head's feeler):
        /// past where it would, the root stops at the edge, so the limb you hold stays the limb you see.</summary>
        void KeepRole(int c, double u0, double th0, ref float u, ref float th)
        {
            if (roleNamesFor != c)
            {
                roleNamesFor = c; roleNames = new string[LimbChains.PER];
                for (int f = 0; f < LimbChains.PER; f++) roleNames[f] = LimbChains.NameOf(c, f);
            }
            int want = RoleAt(c, u0, th0);
            if (RoleAt(c, u, th) == want) return;
            double lo = 0, hi = 1;                       // the farthest point toward the pointer that keeps the kind
            for (int i = 0; i < 14; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (RoleAt(c, u0 + (u - u0) * mid, th0 + (th - th0) * mid) == want) lo = mid; else hi = mid;
            }
            u = (float)(u0 + (u - u0) * lo); th = (float)(th0 + (th - th0) * lo);
        }

        /// <summary>The socket (u along the spine, th belly..back) under a screen point: of the body's surface points the
        /// pointer's ray passes through, the one nearest the camera; if it misses the body, the point nearest the ray.</summary>
        bool PickSocket(Vector2 screen, out float u, out float th, out float side)
        {
            u = th = 0; side = 1f;
            var grid = studio.shapeNow?.sockets;
            if (grid == null || creatures.watchFrame < Time.frameCount - 2) return false;
            var ray = cam.ScreenPointToRay(screen);
            var inv = Grabbing ? grabBodyInv : creatures.watchBody.inverse;
            Vector3 o = inv.MultiplyPoint3x4(ray.origin), dir = inv.MultiplyVector(ray.direction).normalized;
            float eps = 0.03f * Mathf.Max(0.2f, studio.bounds.extents.magnitude);
            int hit = -1, near = -1, hitS = 0, nearS = 0; float hitT = 1e9f, nearD = 1e9f;
            for (int i = 0; i < grid.Length; i++)
                for (int sd = 0; sd < 2; sd++)
                {
                    var v = grid[i]; if (sd == 1) { if (Mathf.Abs(v.z) < 1e-5f) continue; v.z = -v.z; }
                    var w = v - o; float t = Vector3.Dot(w, dir);
                    if (t <= 0) continue;
                    float dd = (w - dir * t).magnitude;
                    if (dd < eps && t < hitT) { hitT = t; hit = i; hitS = sd; }
                    if (dd < nearD) { nearD = dd; near = i; nearS = sd; }
                }
            int k = hit >= 0 ? hit : near;
            side = (hit >= 0 ? hitS : nearS) == 1 ? -1f : 1f;
            if (k < 0) return false;
            u = (float)System.Math.Round((k / CreatureShape.SockT) / (float)(CreatureShape.SockU - 1), 4);
            th = (float)System.Math.Round((k % CreatureShape.SockT) / (float)(CreatureShape.SockT - 1), 4);
            return true;
        }

        /// <summary>The limb a carried token would land on: the nearest one anywhere along its length (its end counts a
        /// little nearer), within a generous reach, so it needn't hit the end itself.</summary>
        void DropTarget(Vector2 m)
        {
            dropChain = -1; dropSide = -1; float best = 1e9f;
            for (int i = 0; i < screenLimbs.Count; i++)
            {
                var pts = screenLimbs[i].pts;
                if (pts.Count < 2 || screenLimbs[i].depth <= 0) continue;
                float dd = (pts[pts.Count - 1] - m).magnitude - 25f;
                for (int j = 0; j + 1 < pts.Count; j++) dd = Mathf.Min(dd, SegDist(m, pts[j], pts[j + 1]));
                if (dd < 110f && dd < best) { best = dd; dropChain = screenLimbs[i].chain; dropSide = i; }
            }
        }

        void DropTip(EvoCreatorDesign d)
        {
            var e = draft[dropChain].Clone();
            int o = LimbChains.Off(dropChain);
            for (int t = 0; t < 5; t++) baseTip[t] = d.baseRow[o + LimbChains.GRIP + t];
            double strength = System.Math.Max(0.5, e.tip[trayDrag]);
            EvoCreatorDesign.SetTipKind(e.tip, baseTip, trayDrag, strength);
            if (!CanPay(dropChain, e)) { Refuse(dropChain); return; }
            PushUndo();
            draft[dropChain] = e; creatorDirty = true;
            if (life != null)
            {   // it tries its new end: a flex, and maybe a pleased chirp
                life.Twitch(dropChain, 1.4f);
                if (life.Ready(CallKind.Greet, Time.realtimeSinceStartup)) creatures.Call(CallKind.Greet, life.Rnd01);
            }
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        void Prices()
        {
            if (draft == null) return;
            var d = possess.design; var lv = possess.levels;
            for (int c = 0; c < LimbChains.MAXC; c++)
            {
                costNow[c] = d.Present(c) ? d.Cost(c, draft[c], draftShape) : 0;
                owedNow[c] = Mathf.Max(0, costNow[c] - d.paid[c]);
                overNow[c] = owedNow[c] > lv.Points(c);
            }
            featCostNow = d.FeatureCost(draft, draftFeat);
            featOwedNow = Mathf.Max(0, featCostNow - d.paidFeat);
            featOverNow = featOwedNow > FreePool();
        }

        /// <summary>The points the limbs have to spare after their own changes (features and the spine are paid from these,
        /// the richest limb first).</summary>
        int FreePool()
        {
            var lv = possess.levels; int sum = 0;
            for (int c = 0; c < LimbChains.MAXC; c++) sum += Mathf.Max(0, lv.Points(c) - owedNow[c]);
            return sum;
        }
        int ActiveChain => Grabbing ? grabChain : trayDrag >= 0 ? dropChain : hoverChain;
        bool SpineActive => (Grabbing && grabKind == Node.Spine) || (!Grabbing && hoverKind == Node.Spine);

        static int TipKindOf(double[] tip)
        {
            int best = -1; double b = 0.15;
            for (int t = 0; t < 5; t++) if (tip[t] > b) { b = tip[t]; best = t; }
            return best;
        }

        // ------------------------------------------------------------ drawing (OnGUI)
        void CreatorOverlay()
        {
            var ink = EvoUI.Ink;
            float now = Time.realtimeSinceStartup;
            if (studioPhase == StudioPhase.Up && draft != null && (screenLimbs.Count > 0 || spineSeen))
            {
                var d = possess.design; var lv = possess.levels;
                var m = MouseGui();
                var warm = new Color(1f, 0.78f, 0.45f);
                int act = ActiveChain;
                int showSide = Grabbing ? grabSide : trayDrag >= 0 ? dropSide : hoverSide;
                float bodyZ = creatures.watchFrame >= Time.frameCount - 2 ? ToGui(studio.bounds.center).z : 0f;
                float ext = Mathf.Max(0.2f, studio.bounds.extents.magnitude) * creatures.watchBody.lossyScale.x;
                if (EvoGL.Begin())
                {
                    // the limb you work on, as it was: a faint dashed ghost (only while its genes have changed)
                    if (act >= 0 && costNow[act] > 0 && !SpineActive)
                        foreach (var l in limbsBase)
                        {
                            if (l.chain != act) continue;
                            foreach (var side in l.sides)
                            {
                                var pts = new List<Vector2>(side.Count); bool ok = true;
                                foreach (var p in side) { var g = ToGui(p); if (g.z <= 0) ok = false; pts.Add(g); }
                                if (ok) EvoGL.Dashed(pts, 1.5f, new Color(ink.r, ink.g, ink.b, 0.28f));
                            }
                        }
                    // the skeleton, as hollow bones: the spine's vertebrae (faint, clear near the back or in hand), every limb
                    // faintly, the limb under your hand (or in it) clearly, the joint you'd take ringed; the far side and
                    // what's behind the body dimmer
                    var boneCol = new Color(1f, 0.97f, 0.9f);
                    float bpulse = 0.85f + 0.15f * Mathf.Sin(now * 5f);
                    if (spineSeen)
                    {
                        int hs = Grabbing && grabKind == Node.Spine ? grabSpine : !Grabbing && hoverKind == Node.Spine ? hoverSpine : -1;
                        float sa = Mathf.Max(0.22f, spineShow);
                        for (int k = 0; k < spineScr.Length; k++)
                        {   // one vertebra on each node: the bone is what you take hold of
                            Vertebra(k, out var p0, out var p1); float L = (p1 - p0).magnitude;
                            if (L < 4f) continue;
                            var u = (p1 - p0) / L; float gap = Mathf.Min(3f, L * 0.1f);
                            bool hot = hs == k;
                            var col = hot ? Color.Lerp(boneCol, warm, 0.6f) : boneCol;
                            float w = Mathf.Clamp(L * 0.6f, 11f, 24f) * (hot ? 1.12f : 1f);
                            EvoGL.Bone(p0 + u * gap, p1 - u * gap, w, hot ? 2.4f : 1.6f,
                                       new Color(col.r, col.g, col.b, sa * (hot ? 1f : 0.85f)), new Color(1f, 1f, 1f, (hot ? 0.3f : 0.14f) * sa), 0.26f);
                        }
                    }
                    boneOrder.Clear();
                    for (int i = 0; i < screenLimbs.Count; i++) if (screenLimbs[i].pts.Count >= 2 && screenLimbs[i].depth > 0) boneOrder.Add(i);
                    boneOrder.Sort((x, y) => screenLimbs[y].depth.CompareTo(screenLimbs[x].depth));    // far first
                    int hotJ = trayDrag >= 0 ? -1 : Grabbing ? grabJoint : hoverJoint;
                    foreach (int i in boneOrder)
                    {
                        var sd = screenLimbs[i];
                        bool active = act >= 0 && i == showSide && !SpineActive;
                        bool kin = act >= 0 && sd.chain == act && !SpineActive;
                        float a = active ? 1f : kin ? 0.5f : 0.26f;
                        if (trayDrag >= 0 && !active) a *= 0.6f;
                        var col = active && strainShow[act] > 0.05f ? Color.Lerp(boneCol, new Color(1f, 0.35f, 0.3f), strainShow[act]) : active ? Color.Lerp(boneCol, warm, 0.35f) : boneCol;
                        for (int j = 0; j + 1 < sd.pts.Count; j++)
                        {
                            float behind = j + 1 < sd.dist.Count && sd.dist[j + 1] > bodyZ + 0.3f * ext ? 0.5f : 1f;
                            bool hotSeg = active && (hotJ == j || hotJ == j + 1);
                            // a leg's shin bends at its own joints (the hock...): a bone for each piece, as the leg is drawn
                            bonePath.Clear(); bonePath.Add(sd.pts[j]);
                            if (sd.leg && j == 1) bonePath.AddRange(sd.mid);
                            bonePath.Add(sd.pts[j + 1]);
                            for (int q = 0; q + 1 < bonePath.Count; q++)
                            {
                                Vector2 p0 = bonePath[q], p1 = bonePath[q + 1]; float L = (p1 - p0).magnitude;
                                if (L < 4f) continue;
                                var u = (p1 - p0) / L; float gap = Mathf.Min(2.5f, L * 0.08f);
                                float w = Mathf.Clamp(L * 0.3f, 8f, 22f) * (hotSeg ? 1.12f : 1f);
                                EvoGL.Bone(p0 + u * gap, p1 - u * gap, w, hotSeg ? 2.2f : 1.6f,
                                           new Color(col.r, col.g, col.b, a * behind * (hotSeg ? 1f : 0.85f)), new Color(1f, 1f, 1f, 0.16f * a * behind), 0.19f);
                            }
                        }
                        if (active && hotJ >= 0 && hotJ < sd.pts.Count) EvoGL.Ring(sd.pts[hotJ], 7f * bpulse, 1.8f, col);
                    }
                    if (act >= 0 && showSide >= 0 && showSide < screenLimbs.Count && !SpineActive)
                    {
                        var sd = screenLimbs[showSide];
                        // past its budget: an elastic from your hand to the node that won't come all the way
                        if (Grabbing && grabOver && grabJoint >= 0 && grabJoint < sd.pts.Count)
                        {
                            float st = strainShow[act];
                            var to = sd.pts[grabJoint];
                            float len = ((Vector2)to - m).magnitude;
                            var col = new Color(0.9f, 0.2f + 0.3f * (1f - st), 0.15f, 0.35f + 0.5f * st);
                            EvoGL.Line(m, to, Mathf.Lerp(3f, 1.2f, Mathf.Clamp01(len / 160f)), col);
                        }
                    }
                    // the tray of ends
                    int cur = act >= 0 ? TipKindOf(draft[act].tip) : -1;
                    for (int k = 0; k < Tray; k++)
                    {
                        var c = TrayPos(k);
                        bool hot = TrayAt(m) == k || trayDrag == k;
                        EvoGL.Disc(c + new Vector2(0, 3), TrayR + 2, new Color(ink.r, ink.g, ink.b, 0.10f));
                        EvoGL.Disc(c, TrayR, Color.white);
                        if (k == cur) EvoGL.Ring(c, TrayR + 3f, 3f, EvoUI.Teal);
                        else if (hot) EvoGL.Ring(c, TrayR + 2f, 2f, new Color(ink.r, ink.g, ink.b, 0.35f));
                        EvoGL.TipGlyph(k, c, TrayR * 0.62f, new Color(ink.r, ink.g, ink.b, trayDrag == k ? 0.25f : 0.85f));
                    }
                    if (trayDrag >= 0)
                    {
                        if (dropSide >= 0 && dropSide < screenLimbs.Count)
                        {
                            var pts = screenLimbs[dropSide].pts;
                            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 8f);
                            EvoGL.Dashed(new List<Vector2> { m, pts[pts.Count - 1] }, 2f, new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.8f), 5f, 4f);
                            EvoGL.Ring(pts[pts.Count - 1], 15f + 3f * pulse, 3f, EvoUI.Teal);
                            EvoGL.TipGlyph(trayDrag, pts[pts.Count - 1] + new Vector2(0, -26f), 9f, new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.9f));
                        }
                        EvoGL.Disc(m + new Vector2(0, 4), TrayR, new Color(ink.r, ink.g, ink.b, 0.12f));
                        EvoGL.Disc(m, TrayR - 2, Color.white);
                        EvoGL.TipGlyph(trayDrag, m, TrayR * 0.6f, ink);
                    }
                    DeathsPictures(m, now, true);
                    DrawFeatures(m);
                    // the ways back: the kept design (a bookmark in a turning arrow), your own body (an egg in one)
                    for (int k = 0; k < 2; k++)
                    {
                        var rc = ResetPos(k);
                        bool hot = ResetAt(m) == k;
                        EvoGL.Disc(rc + new Vector2(0, 3), 20f, new Color(ink.r, ink.g, ink.b, 0.1f));
                        EvoGL.Disc(rc, hot ? 20f : 19f, Color.white);
                        EvoGL.ResetGlyph(rc, 12f, new Color(ink.r, ink.g, ink.b, 0.85f), k);
                    }
                    // the way out: a key cap
                    var kc = new Vector2(Screen.width - 46f, 40f);
                    EvoGL.Disc(kc + new Vector2(0, 3), 20f, new Color(ink.r, ink.g, ink.b, 0.1f));
                    EvoGL.Disc(kc, 19f, Color.white);
                    // your hand: on the body it is the light on the skin, with a fine point for aiming; off it a soft dot
                    if (trayDrag < 0)
                    {
                        float r = touchOn ? 2.2f : 4f;
                        EvoGL.Disc(m, r + 2.5f, new Color(1f, 1f, 1f, 0.6f));
                        EvoGL.Disc(m, r, new Color(ink.r, ink.g, ink.b, 0.8f));
                    }
                    EvoGL.End();
                }
                GUI.Label(new Rect(Screen.width - 66f, 20f, 40f, 40f), "K", new GUIStyle(EvoUI.heading) { alignment = TextAnchor.MiddleCenter });
                StudioOnlineButtons();
                DeathsPictures(m, now, false);
                // while you pull a limb that costs: its points left, by your hand (red past them)
                if (Grabbing && grabChain >= 0 && !lv.unlimited && (owedNow[grabChain] > 0 || grabOver))
                {
                    int left = lv.Points(grabChain) - owedNow[grabChain];
                    var st = new GUIStyle(EvoUI.small) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                                                         normal = { textColor = grabOver || left < 0 ? new Color(0.85f, 0.12f, 0.1f) : new Color(ink.r, ink.g, ink.b, 0.8f) } };
                    GUI.Label(new Rect(m.x + 16f, m.y + 6f, 120f, 20f), $"{Mathf.Max(0, left)} left", st);
                }
                // tooltips: the tray token, a way back, or the node under the pointer
                int t = trayDrag >= 0 ? -1 : TrayAt(m);
                int rh = ResetAt(m);
                FeatureLabels();
                if (FeatureTips(m)) { }
                else if (rh >= 0) Tip(m + new Vector2(0, 70f), ResetWords[rh]);
                else if (t >= 0) Tip(m, EvoCreatorDesign.TipKinds[t] + "  ·  " + EvoCreatorDesign.TipAbout[t]);
                else if (!Grabbing && trayDrag < 0 && hoverKind == Node.Spine)
                    Tip(m, "the spine  ·  its shape is yours: free");
                else if (hoverChain >= 0 && !Grabbing && trayDrag < 0)
                {
                    string name = EvoLimbLevels.LimbName(d.baseRow, hoverChain);
                    string use = lv.MainUse(hoverChain);
                    int free = lv.Points(hoverChain) - owedNow[hoverChain];
                    string pts = lv.unlimited ? "" : $"  ·  {Mathf.Max(0, free)} point{(free == 1 ? "" : "s")} free";
                    Tip(m, $"{char.ToUpper(name[0])}{name.Substring(1)}  ·  level {lv.Level(hoverChain)}{pts}" + (use != null ? $"  ·  {use}" : ""));
                }
                // a first-time hint, then gone
                if (now < hintUntil)
                {
                    float a = Mathf.Clamp01((hintUntil - now) / 1.5f);
                    var st = new GUIStyle(EvoUI.small) { alignment = TextAnchor.MiddleCenter, fontSize = 12, normal = { textColor = new Color(ink.r, ink.g, ink.b, 0.55f * a) } };
                    GUI.Label(new Rect(0, Screen.height - 112f, Screen.width, 20f),
                        "take hold of a bone: bending is free, growing costs its points  ·  near the back: the spine  ·  scroll on it  ·  drop an end from the tray  ·  left: add, restyle or take away features  ·  double-click: undo it  ·  drag the room to turn", st);
                }
            }
        }

        void Tip(Vector2 m, string text)
        {
            var st = new GUIStyle(EvoUI.small) { fontSize = 12, wordWrap = false, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            var size = st.CalcSize(new GUIContent(text));
            var r = new Rect(m.x - size.x * 0.5f - 10f, m.y - 44f, size.x + 20f, 24f);
            r.x = Mathf.Clamp(r.x, 6f, Screen.width - r.width - 6f);
            EvoUI.Round(r, new Color(0.08f, 0.09f, 0.12f, 0.88f), 12f);
            GUI.Label(r, text, st);
        }

        // ------------------------------------------------------------ how your kind dies, in pictures (top left)
        // Averaged over the last few generations, each stretch of time weighing the same, so a bad spell just now (a
        // drought, one hungry hunter) doesn't swamp what usually kills your kind.
        const int DeathGens = 3;
        readonly float[] deathShare = new float[NCause];
        int deathGensSeen, deathWindows; float deathAt = -1f;

        Vector2 DonutC => new Vector2(72f, 76f);

        /// <summary>Each cause's share of your kind's deaths, averaged over the windows covering the last DeathGens
        /// generations (a generation ~ how old they get, from the Survival tally), every window weighing the same.</summary>
        void AverageDeaths()
        {
            SurvivalTally();
            System.Array.Clear(deathShare, 0, deathShare.Length);
            double life = survNMine > 0 ? survAgeMine / survNMine : 1500.0;
            double gen = System.Math.Max(600.0, System.Math.Min(4000.0, life));
            deathWindows = Mathf.Clamp(Mathf.CeilToInt((float)(DeathGens * gen / SurvWindow)), 1, SurvWindows);
            int used = 0;
            for (int w = SurvWindows - deathWindows; w < SurvWindows; w++)
            {
                int tot = RowTotal(survMine, w);
                if (tot == 0) continue;
                for (int c = 1; c < NCause; c++) deathShare[c] += survMine[w, c] / (float)tot;
                used++;
            }
            if (used > 0) for (int c = 1; c < NCause; c++) deathShare[c] /= used;
            deathGensSeen = used == 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt((float)(used * SurvWindow / gen)));
        }

        /// <summary>A ring of the causes (the commonest's picture in its middle) and a dot per generation it covers. gl: the
        /// shapes (inside EvoGL); else the words on hover.</summary>
        void DeathsPictures(Vector2 m, float now, bool gl)
        {
            if (gl && now - deathAt > 1f) { deathAt = now; AverageDeaths(); }
            var c0 = DonutC; var ink = EvoUI.Ink;
            bool any = deathGensSeen > 0;
            if (gl)
            {
                EvoGL.Disc(c0 + new Vector2(0, 3), 50f, new Color(ink.r, ink.g, ink.b, 0.07f));
                EvoGL.Disc(c0, 49f, Color.white);
                float a = 90f; int top = 0;
                for (int c = 1; c < NCause; c++)
                {
                    float f = deathShare[c];
                    if (f > (top > 0 ? deathShare[top] : 0f)) top = c;
                    if (f <= 0) continue;
                    EvoGL.Arc(c0, 39f, 13f, a - 360f * f + 1f, a - 1f, CauseCols[c]);
                    a -= 360f * f;
                }
                if (!any) EvoGL.Ring(c0, 39f, 13f, new Color(ink.r, ink.g, ink.b, 0.08f));
                if (top > 0) EvoGL.CauseGlyph(top, c0, 17f, CauseCols[top], Color.white);
                for (int g = 0; g < deathGensSeen && g < 6; g++)                      // generations covered
                    EvoGL.Disc(c0 + new Vector2((g - (Mathf.Min(deathGensSeen, 6) - 1) * 0.5f) * 8f, 60f), 2.4f, new Color(ink.r, ink.g, ink.b, 0.5f));
                return;
            }
            if (!any || (c0 - m).magnitude > 50f) return;
            var parts = new List<string>();
            for (int c = 1; c < NCause; c++) if (deathShare[c] > 0.005f) parts.Add($"{CauseNames[c]} {100f * deathShare[c]:0}%");
            string by = deathShare[3] > 0.005f && survKillers.Count > 0 ? $"  ·  killers: mostly the {survKillers[0].name}" : "";
            Tip(m + new Vector2(0, 110f), string.Join("  ·  ", parts) + by + $"  ·  over the last {deathGensSeen} generation{(deathGensSeen == 1 ? "" : "s")}");
        }

        // ------------------------------------------------------------ the den's scent (HUD, out in the world)
        void DenScent()
        {
            if (!HomeAvailable(out var denU, out var home)) return;
            double dist = possess.DenDistance(liveRun);
            if (dist < 0) return;
            int s = possess.Slot;
            if (s < 0) return;
            ref var k = ref liveRun.k;
            var meU = EvoPlanet.ToUnity(new Vector3((float)k.pos[s * 3], (float)k.pos[s * 3 + 1], (float)k.pos[s * 3 + 2]));
            var sp = cam.WorldToScreenPoint(meU);
            if (sp.z <= 0) return;
            var from = new Vector2(sp.x, Screen.height - sp.y);
            bool atDen = dist <= EvoJournal.HomeRadius;
            var toward = denU - meU;
            var up = data.IsPlanet ? meU.normalized : Vector3.up;
            toward = Vector3.ProjectOnPlane(toward, up);
            var step = cam.WorldToScreenPoint(meU + toward.normalized * 3f);
            var dir = new Vector2(step.x - sp.x, sp.y - step.y);
            if (step.z <= 0) dir = -dir;
            float near = Mathf.Clamp01(1f - (float)(dist - EvoJournal.HomeRadius) / 400f);
            var col = home.colour.maxColorComponent > 0.05f ? home.colour : EvoUI.Sun;
            gameHud.Scent(from, dir, near, col, atDen, atDen ? "K  ·  shape your kind" : null);
        }
    }
}
