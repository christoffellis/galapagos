using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Editing the village (TRIBAL.md section 13): one view from above for everything about how it's laid out. Pick
    /// up any building and put it somewhere else, turn it, lay paths, stand torches, draw the pen and the windbreak, fell
    /// trees; every step can be undone. The things your tribe placed itself (huts, the woodpile, the midden) move too.
    /// This half is what the edits do; EvoReplayDirector.Town is the view, the pointer and the panel.</summary>
    public sealed partial class EvoPossession
    {
        public enum TownTool { Arrange, Path, Torch, Pen, Windbreak, Trees }
        public const int TownTools = 6;
        public static readonly string[] TownToolNames = { "Move", "Paths", "Torches", "Pen", "Windbreak", "Trees" };
        public static readonly EvoIcons.Icon[] TownToolIcons = { EvoIcons.Icon.UiMove, EvoIcons.Icon.UiPath, EvoIcons.Icon.UiTorch, EvoIcons.Icon.UiPen, EvoIcons.Icon.UiWindbreak, EvoIcons.Icon.UiAxe };

        public enum TownKind { None, Nest, Hearth, Larder, Camp, Hut, Torch, Midden, Wood, Outpost }
        /// <summary>One thing standing in the village: its kind and which (the CAMP_* index, the hut, torch or outpost).</summary>
        public struct TownThing : System.IEquatable<TownThing>
        {
            public TownKind kind; public int i;
            public TownThing(TownKind k, int q = 0) { kind = k; i = q; }
            public bool Is => kind != TownKind.None;
            public bool Equals(TownThing o) => kind == o.kind && i == o.i;
        }

        /// <summary>The village is being edited (the view from above is up), with which tool, and what's picked out.</summary>
        public bool Planning { get; private set; }
        public TownTool townTool;
        public TownThing townSel;
        /// <summary>Something is being dragged or turned: the ground, the paths and the clearings wait for it to be put down.</summary>
        public bool townHeld;
        /// <summary>Set by the view: is there water at a point?</summary>
        public System.Func<Vector3, bool> townWet;
        /// <summary>..and is it too deep for a torch on a pile?</summary>
        public System.Func<Vector3, bool> townDeep;
        /// <summary>Set by the view: is a point on your tribe's land? (Trees are only felled there.)</summary>
        public System.Func<Vector3, bool> townLand;

        // which way each thing faces (along the ground, Unity space: the frame's f, "away from home"); zero: as its people
        // would set it, by the home
        public Vector3 nestFace, hearthFace, larderFace, middenFace, woodFace;
        public readonly Vector3[] campFace = new Vector3[SimKernel.NCAMP];
        public readonly List<Vector3> hutFace = new List<Vector3>(), outpostFace = new List<Vector3>();
        /// <summary>Where you put the midden and the woodpile (null: where the tribe keeps them), and where they are now
        /// (from the director, which finds their spots).</summary>
        public Vector3? middenMoved, woodMoved;
        public Vector3 middenNow, woodNow, woodFromNow; public bool middenUp, woodUp;
        const float MiddenSize = 1.15f, WoodSize = 1.1f;

        Vector3 HomeU(SimRun run) => EvoPlanet.ToUnity(new Vector3((float)run.k.homeX, (float)run.k.homeY, (float)run.k.homeZ));

        // ------------------------------------------------------------ opening and closing
        public void OpenTown(SimRun run, TownTool tool = TownTool.Arrange)
        {
            if (run == null || !run.k.homeOn) { notice = "Make a home first"; return; }
            CloseMenu();
            townUndo.Clear(); townRedo.Clear(); treeKeep.Clear(); treeKeepAt.Clear();
            townSel = default; townHeld = false; wallKind = -1; wallDraft.Clear();
            Planning = true;
            MenuLocks(run);
            TownPick(run, tool);
        }

        /// <summary>Done: what's half laid is finished if it can be, and the view closes. Trees only picked are let be: felling
        /// can't be undone, so it has its own button.</summary>
        public void CloseTown(SimRun run)
        {
            if (!Planning) return;
            ShapeClose(run); Commit(run);
            treeKeep.Clear(); treeKeepAt.Clear();
            AbandonTown();
        }

        /// <summary>The view goes as it is (you died, or let go).</summary>
        public void AbandonTown()
        {
            Planning = false; townHeld = false; shaping = -1; townSel = default; wallKind = -1; wallDraft.Clear(); wallDraftColor.Clear(); treePick.Clear(); wallDraftClosed = false;
            townUndo.Clear(); townRedo.Clear();
        }

        /// <summary>Why a tool can't be used yet (null: it can).</summary>
        public string TownToolLock(TownTool t) => t switch
        {
            TownTool.Torch => FireKnown || unlockAll ? null : "Needs fire",
            TownTool.Pen => menuNeed[CampFirst + SimKernel.CAMP_PEN] is string p ? "Locked: " + p : null,
            TownTool.Windbreak => menuNeed[CampFirst + SimKernel.CAMP_WINDBREAK] is string w ? "Locked: " + w : null,
            _ => null,
        };

        /// <summary>Take up a tool: what the last one had in hand is kept if it can stand.</summary>
        public void TownPick(SimRun run, TownTool t)
        {
            string no = TownToolLock(t);
            if (no != null) { notice = no; return; }
            Commit(run);
            StartTool(run, t);
        }

        readonly List<int> treeKeep = new List<int>(); readonly List<Vector3> treeKeepAt = new List<Vector3>();
        /// <summary>Trees picked to fell, with whichever tool is up.</summary>
        public int TreesPicked => wallKind == PlanTrees ? treePick.Count : treeKeep.Count;

        void StartTool(SimRun run, TownTool t)
        {
            townTool = t; townSel = default;
            if (t == TownTool.Arrange) { wallKind = -1; wallDraft.Clear(); return; }
            int c = t == TownTool.Path ? PlanPath : t == TownTool.Torch ? PlanTorch : t == TownTool.Trees ? PlanTrees : t == TownTool.Pen ? SimKernel.CAMP_PEN : SimKernel.CAMP_WINDBREAK;
            bool open = Planning;
            StartWall(c);
            Planning = open; notices.Clear();
            if (c == PlanTrees) { treePick.AddRange(treeKeep); wallDraft.AddRange(treeKeepAt); treeKeep.Clear(); treeKeepAt.Clear(); }
            else if (c < SimKernel.NCAMP && campOn[c] && !Walled(c)) wallDraft.AddRange(AsPosts(run, c));
            if (c == SimKernel.CAMP_PEN && campOn[c] && !Walled(c)) wallDraftClosed = true;
            draftWas.Clear(); draftWas.AddRange(wallDraft); draftWasClosed = wallDraftClosed; penWas = penTorchPick;
        }
        readonly List<Vector3> draftWas = new List<Vector3>(); bool draftWasClosed; int penWas;

        /// <summary>A pen or windbreak put up in one piece, as posts that can be dragged.</summary>
        List<Vector3> AsPosts(SimRun run, int c)
        {
            var o = new List<Vector3>(); var at = campAt[c]; var up = at.normalized;
            var f = FaceOf(run, new TownThing(TownKind.Camp, c)); var s = Vector3.Cross(up, f);
            if (c == SimKernel.CAMP_PEN)
                for (int q = 0; q < 8; q++)
                {   // (the last stretch, its gate, on the side toward home)
                    float a = (202.5f + q * 45f) * Mathf.Deg2Rad;
                    o.Add((at + (f * Mathf.Cos(a) + s * Mathf.Sin(a)) * (float)SimKernel.PEN_R).normalized * at.magnitude);
                }
            else { o.Add((at - s * 1.25f).normalized * at.magnitude); o.Add((at + s * 1.25f).normalized * at.magnitude); }
            return o;
        }

        bool DraftChanged()
        {
            if (wallDraftClosed != draftWasClosed || wallDraft.Count != draftWas.Count || (wallKind == SimKernel.CAMP_PEN && penTorchPick != penWas)) return true;
            for (int q = 0; q < wallDraft.Count; q++) if ((wallDraft[q] - draftWas[q]).sqrMagnitude > 1e-4f) return true;
            return false;
        }

        /// <summary>Finish what's in hand: a path or a wall with two points or more stands, one with its posts all taken
        /// away goes, torches stay as they are, picked trees are kept for later.</summary>
        void Commit(SimRun run)
        {
            if (!Walling) return;
            int c = wallKind;
            if (c == PlanTrees) { treeKeep.Clear(); treeKeep.AddRange(treePick); treeKeepAt.Clear(); treeKeepAt.AddRange(wallDraft); wallKind = -1; wallDraft.Clear(); treePick.Clear(); return; }
            if (c == PlanTorch) { TorchesFromDraft(run); wallKind = -1; wallDraft.Clear(); wallDraftColor.Clear(); return; }
            if (c == PlanPath) { if (wallDraft.Count >= 2) WallComplete(run); else { wallKind = -1; wallDraft.Clear(); } return; }
            if (DraftChanged())
            {
                if (wallDraft.Count == 0 && campOn[c]) RemoveWall(run, c);
                else if (wallDraft.Count >= 2) { bool had = campOn[c]; WallComplete(run); campFace[c] = Vector3.zero; if (had) campMadeAt[c] = -100f; return; }
            }
            wallKind = -1; wallDraft.Clear(); wallDraftClosed = false;
        }

        /// <summary>The path, the wall being laid is finished and the tool stays up for another.</summary>
        public void TownFinish(SimRun run)
        {
            if (townTool == TownTool.Arrange) return;
            if (wallKind == PlanTrees) { TownFell(run); return; }
            if (wallKind == PlanPath && wallDraft.Count < 2) { notice = "Needs 2 points"; return; }
            Remember();
            var t = townTool; Commit(run);
            StartTool(run, t);
        }

        public void TownFell(SimRun run)
        {
            if (wallKind != PlanTrees) return;
            WallComplete(run);
            foreach (var st in townUndo) st.NoTrees(); foreach (var st in townRedo) st.NoTrees();     // (what's felled stays felled)
            var said = new List<string>(notices);
            StartTool(run, TownTool.Trees);
            notices.AddRange(said);
        }

        void TorchesFromDraft(SimRun run)
        {
            ref var k = ref run.k;
            var made = new List<float>();
            for (int q = 0; q < wallDraft.Count; q++)
            {   // (one that stood here already doesn't drop in again)
                int had = -1; for (int j = 0; j < torches.Count; j++) if ((torches[j] - wallDraft[q]).sqrMagnitude < 0.01f) had = j;
                made.Add(had >= 0 && had < torchMadeAt.Count ? torchMadeAt[had] : -100f);
            }
            torches.Clear(); torchMadeAt.Clear(); torchColor.Clear(); k.torchN = 0;
            for (int q = 0; q < wallDraft.Count; q++) { BuildTorchAt(run, wallDraft[q], q < wallDraftColor.Count ? wallDraftColor[q] : 0); if (q < torchMadeAt.Count) torchMadeAt[q] = made[q]; }
            wallVersion++;
        }

        void RemoveWall(SimRun run, int c)
        {
            campOn[c] = false; walls[c] = null; wallClosed[c] = false; run.k.campMask &= ~(1 << c); campFace[c] = Vector3.zero;
            if (c == SimKernel.CAMP_PEN) PenToSim(ref run.k);
            wallVersion++;
        }

        // ------------------------------------------------------------ what stands in the village
        /// <summary>Everything that can be picked out, the small things last (so they win over what they stand in).</summary>
        public void TownThings(List<TownThing> o)
        {
            o.Clear();
            for (int c = 0; c < SimKernel.NCAMP; c++) if (campOn[c]) o.Add(new TownThing(TownKind.Camp, c));
            o.Add(new TownThing(TownKind.Nest));
            for (int q = 0; q < outposts.Count; q++) o.Add(new TownThing(TownKind.Outpost, q));
            if (hearthOn) o.Add(new TownThing(TownKind.Hearth));
            if (larderOn) o.Add(new TownThing(TownKind.Larder));
            for (int q = 0; q < huts.Count; q++) o.Add(new TownThing(TownKind.Hut, q));
            if (middenUp) o.Add(new TownThing(TownKind.Midden));
            if (woodUp) o.Add(new TownThing(TownKind.Wood));
            for (int q = 0; q < torches.Count; q++) o.Add(new TownThing(TownKind.Torch, q));
        }

        public bool TownHas(TownThing t) => t.kind switch
        {
            TownKind.Nest => true, TownKind.Hearth => hearthOn, TownKind.Larder => larderOn, TownKind.Camp => campOn[t.i], TownKind.Hut => t.i < huts.Count,
            TownKind.Torch => t.i < torches.Count, TownKind.Midden => middenUp, TownKind.Wood => woodUp, TownKind.Outpost => t.i < outposts.Count, _ => false,
        };

        public Vector3 TownAt(SimRun run, TownThing t) => t.kind switch
        {
            TownKind.Hearth => hearthAt, TownKind.Larder => larderAt, TownKind.Camp => campAt[t.i], TownKind.Hut => huts[t.i], TownKind.Torch => torches[t.i],
            TownKind.Midden => middenMoved ?? middenNow, TownKind.Wood => woodMoved ?? woodNow, TownKind.Outpost => outposts[t.i], _ => HomeU(run),
        };

        /// <summary>How much ground it takes (m, its radius), as the ring round it shows.</summary>
        public float TownSize(TownThing t)
        {
            switch (t.kind)
            {
                case TownKind.Nest: return 3.2f + 0.7f * HomeStageNow;
                case TownKind.Hearth: return HearthSize + 0.5f;
                case TownKind.Larder: return LarderSize + 0.3f;
                case TownKind.Hut: return HutSize + 0.35f;
                case TownKind.Torch: return TorchSize + 0.1f;
                case TownKind.Midden: return MiddenSize + 0.15f;
                case TownKind.Wood: return WoodSize + 0.15f;
                case TownKind.Outpost: return OutpostSize + 0.4f;
                case TownKind.Camp:
                    if (!Walled(t.i)) return CampSize[t.i] + 0.2f;
                    float r = 0f; foreach (var w in walls[t.i]) r = Mathf.Max(r, (w - campAt[t.i]).magnitude);
                    return r + 0.5f;
            }
            return 1f;
        }

        public string TownName(TownThing t) => t.kind switch
        {
            TownKind.Nest => "Nest", TownKind.Hearth => "Hearth", TownKind.Larder => "Larder", TownKind.Camp => BuildNames[t.i + CampFirst], TownKind.Hut => "Family hut",
            TownKind.Torch => "Torch", TownKind.Midden => "Midden", TownKind.Wood => "Woodpile", TownKind.Outpost => "Outpost", _ => "",
        };
        public EvoIcons.Icon TownIcon(TownThing t) => t.kind switch
        {
            TownKind.Nest => EvoIcons.Icon.BuildNest, TownKind.Hearth => EvoIcons.Icon.BuildHearth, TownKind.Larder => EvoIcons.Icon.BuildLarder, TownKind.Camp => BuildIcons[t.i + CampFirst],
            TownKind.Hut => EvoIcons.Icon.TownHut, TownKind.Torch => EvoIcons.Icon.BuildTorch, TownKind.Midden => EvoIcons.Icon.TownMidden, TownKind.Wood => EvoIcons.Icon.TownWood, _ => EvoIcons.Icon.BuildOutpost,
        };
        /// <summary>Your tribe chose where this one stands.</summary>
        public static bool TownAuto(TownThing t) => t.kind == TownKind.Hut || t.kind == TownKind.Midden || t.kind == TownKind.Wood;
        public static bool TownMoves(TownThing t) => t.Is && t.kind != TownKind.Nest;
        /// <summary>A torch is the same all round.</summary>
        public static bool TownTurns(TownThing t) => t.Is && t.kind != TownKind.Torch;
        public bool TownRemoves(TownThing t) => t.kind == TownKind.Torch || (t.kind == TownKind.Camp && Walled(t.i));
        /// <summary>You've turned it or put it somewhere its people wouldn't have.</summary>
        public bool TownSetByYou(TownThing t) => FaceSet(t) != Vector3.zero || (t.kind == TownKind.Midden && middenMoved.HasValue) || (t.kind == TownKind.Wood && woodMoved.HasValue) || (t.kind == TownKind.Hut && DesignOf(t.i) != null);

        // ------------------------------------------------------------ facing
        Vector3 FaceSet(TownThing t) => t.kind switch
        {
            TownKind.Nest => nestFace, TownKind.Hearth => hearthFace, TownKind.Larder => larderFace, TownKind.Camp => campFace[t.i], TownKind.Midden => middenFace, TownKind.Wood => woodFace,
            TownKind.Hut => t.i < hutFace.Count ? hutFace[t.i] : Vector3.zero, TownKind.Outpost => t.i < outpostFace.Count ? outpostFace[t.i] : Vector3.zero, _ => Vector3.zero,
        };
        void SetFace(TownThing t, Vector3 f)
        {
            switch (t.kind)
            {
                case TownKind.Nest: nestFace = f; break;
                case TownKind.Hearth: hearthFace = f; break;
                case TownKind.Larder: larderFace = f; break;
                case TownKind.Camp: campFace[t.i] = f; break;
                case TownKind.Midden: middenFace = f; break;
                case TownKind.Wood: woodFace = f; break;
                case TownKind.Hut: while (hutFace.Count <= t.i) hutFace.Add(Vector3.zero); hutFace[t.i] = f; break;
                case TownKind.Outpost: while (outpostFace.Count <= t.i) outpostFace.Add(Vector3.zero); outpostFace[t.i] = f; break;
            }
        }

        /// <summary>Set by the view: which way the weir faces when you haven't turned it (downstream; zero: unknown).</summary>
        public Vector3 weirDownNow;

        /// <summary>Which way it's turned now (its frame's f, a unit vector along the ground).</summary>
        public Vector3 FaceOf(SimRun run, TownThing t)
        {
            var at = TownAt(run, t); var up = at.normalized;
            var f = Vector3.ProjectOnPlane(FaceSet(t), up);
            if (f.sqrMagnitude > 1e-6f) return f.normalized;
            if (t.kind == TownKind.Camp && t.i == SimKernel.CAMP_WEIR && weirDownNow != Vector3.zero) return weirDownNow;
            EvoPlanet.Frame(at, out var east, out _, out _);
            if (t.kind == TownKind.Nest || t.kind == TownKind.Outpost) return east;
            f = Vector3.ProjectOnPlane(at - (t.kind == TownKind.Wood ? woodFromNow : HomeU(run)), up);
            return f.sqrMagnitude > 1e-4f ? f.normalized : east;
        }

        /// <summary>How far round from its f a hut's door is (degrees, f toward s): toward home, give or take.</summary>
        public static float HutDoor(int q) => 180f + 11f * Mathf.Sin(q * 2.4f + 1f);

        /// <summary>The way its front looks (a door, a hearth's open side, the marker's skull): what the handle shows.</summary>
        public Vector3 FrontOf(SimRun run, TownThing t)
        {
            var f = FaceOf(run, t); var up = TownAt(run, t).normalized;
            if (t.kind == TownKind.Hut) { float a = (HutDoor(t.i) - DoorTurn(t.i)) * Mathf.Deg2Rad; return f * Mathf.Cos(a) + Vector3.Cross(up, f) * Mathf.Sin(a); }
            if (t.kind == TownKind.Camp && t.i == SimKernel.CAMP_PEN && Walled(t.i) && wallClosed[t.i])
            {   // a drawn pen: its gate
                var w = walls[t.i]; var g = Vector3.ProjectOnPlane((w[w.Count - 1] + w[0]) * 0.5f - campAt[t.i], up);
                if (g.sqrMagnitude > 1e-4f) return g.normalized;
            }
            bool outward = t.kind == TownKind.Camp && (t.i == SimKernel.CAMP_WINDBREAK || t.i == SimKernel.CAMP_MARKER || t.i == SimKernel.CAMP_WEIR);
            return outward ? f : -f;
        }
        public static string FrontName(TownThing t) => t.kind == TownKind.Hut ? "Door" : t.kind == TownKind.Camp && t.i == SimKernel.CAMP_PEN ? "Gate side" : t.kind == TownKind.Camp && t.i == SimKernel.CAMP_WINDBREAK ? "Wind side"
            : t.kind == TownKind.Camp && t.i == SimKernel.CAMP_WEIR ? "Downstream" : "Front";

        /// <summary>Turn it by `deg` (clockwise from above). A laid wall's posts swing round its middle.</summary>
        public void TownTurn(SimRun run, TownThing t, float deg)
        {
            if (!TownTurns(t) || !TownHas(t)) return;
            var at = TownAt(run, t); var q = Quaternion.AngleAxis(deg, at.normalized);
            var f = q * FaceOf(run, t);
            if (t.kind == TownKind.Camp && Walled(t.i))
            {
                var w = walls[t.i];
                for (int j = 0; j < w.Count; j++) w[j] = (at + q * (w[j] - at)).normalized * at.magnitude;
            }
            SetFace(t, f);
        }

        /// <summary>A turn by the buttons or the key: checked (a wall may swing into the water), kept for undo.</summary>
        public bool TownTurnStep(SimRun run, TownThing t, float deg)
        {
            if (!TownTurns(t) || !TownHas(t)) return false;
            var was = Take(); TownTurn(run, t, deg);
            if (t.kind == TownKind.Camp && Walled(t.i) && TownWhyNot(run, t, TownAt(run, t)) is string no) { Put(run, was); notice = no; return false; }
            Push(was); TownToSim(run, t);
            return true;
        }

        /// <summary>Back to how its people would have it: facing home (or down the stream), the midden and the woodpile where
        /// the tribe keeps them.</summary>
        public void TownReset(SimRun run, TownThing t)
        {
            if (!TownSetByYou(t)) return;
            Remember();
            if (t.kind == TownKind.Camp && Walled(t.i))
            {   // a wall: its front swung back toward (the windbreak's away from) home
                var up = campAt[t.i].normalized; var home = Vector3.ProjectOnPlane(campAt[t.i] - HomeU(run), up);
                if (home.sqrMagnitude > 1e-4f) TownTurn(run, t, Vector3.SignedAngle(FaceOf(run, t), home, up));
            }
            SetFace(t, Vector3.zero);
            if (t.kind == TownKind.Midden) middenMoved = null;
            if (t.kind == TownKind.Hut) SetDesign(t.i, null);
            if (t.kind == TownKind.Wood) woodMoved = null;
            TownToSim(run, t);
        }

        // ------------------------------------------------------------ style and colour
        /// <summary>The style the village is built in (CampStyle), and your tribe's colour (its border, its paint; null: your
        /// kind's own). A building keeps to the village's style until it's given one of its own.</summary>
        public int tribeStyle; public Color? tribeColour;
        readonly int[] oneStyle = { -1, -1, -1, -1, -1 };        // nest, hearth, larder, midden, woodpile
        readonly int[] campStyle = NoStyles(); readonly List<int> hutStyle = new List<int>(), outpostStyle = new List<int>();
        static int[] NoStyles() { var a = new int[SimKernel.NCAMP]; for (int q = 0; q < a.Length; q++) a[q] = -1; return a; }
        public static readonly string[] StyleNames = { "Native", "Grass", "Reed", "Leaf", "Hide", "Bark", "Stone", "Mud" };
        public static readonly EvoIcons.Icon[] StyleIcons = { EvoIcons.Icon.StyleLocal, EvoIcons.Icon.StyleGrass, EvoIcons.Icon.StyleReed, EvoIcons.Icon.StyleLeaf, EvoIcons.Icon.StyleHide, EvoIcons.Icon.StyleBark, EvoIcons.Icon.StyleStone, EvoIcons.Icon.StyleMud };
        /// <summary>The colours a tribe can take; the first is its kind's own (JournalColour).</summary>
        public static readonly Color[] TribeColours = { Color.white, new Color(0.80f, 0.25f, 0.20f), new Color(0.90f, 0.52f, 0.16f), new Color(0.92f, 0.76f, 0.25f), new Color(0.36f, 0.62f, 0.27f), new Color(0.16f, 0.62f, 0.60f), new Color(0.24f, 0.43f, 0.80f), new Color(0.56f, 0.34f, 0.74f) };
        public Color KindColour => journal?.current != null ? journal.current.colour : Color.white;

        static int One(TownKind k) => k == TownKind.Nest ? 0 : k == TownKind.Hearth ? 1 : k == TownKind.Larder ? 2 : k == TownKind.Midden ? 3 : k == TownKind.Wood ? 4 : -1;
        public static bool TownStyles(TownThing t) => t.Is && t.kind != TownKind.Torch;
        /// <summary>The style this one was given (-1: it goes with the village's).</summary>
        public int StyleSet(TownThing t) => One(t.kind) >= 0 ? oneStyle[One(t.kind)] : t.kind == TownKind.Camp ? campStyle[t.i] : t.kind == TownKind.Hut ? (t.i < hutStyle.Count ? hutStyle[t.i] : -1)
            : t.kind == TownKind.Outpost && t.i < outpostStyle.Count ? outpostStyle[t.i] : -1;
        public int StyleOf(TownThing t) { int s = StyleSet(t); return s < 0 ? tribeStyle : s; }

        /// <summary>Give one building a style; the village's own puts it back with the rest.</summary>
        public void TownRestyle(TownThing t, int s)
        {
            if (!TownStyles(t) || StyleOf(t) == s) return;
            Remember(); if (s == tribeStyle) s = -1;
            if (One(t.kind) >= 0) oneStyle[One(t.kind)] = s;
            else if (t.kind == TownKind.Camp) campStyle[t.i] = s;
            else { var l = t.kind == TownKind.Hut ? hutStyle : outpostStyle; while (l.Count <= t.i) l.Add(-1); l[t.i] = s; }
        }
        public void TribeRestyle(int s) { if (s == tribeStyle) return; Remember(); tribeStyle = s; }
        public void TribeRecolour(Color? c) { if (c == tribeColour) return; Remember(); tribeColour = c; }

        // ------------------------------------------------------------ moving
        /// <summary>How near and how far from home it may stand (m).</summary>
        /// <summary>..and a hut out on the water, further.</summary>
        public const float HutReachWater = 26f;
        public (float min, float max) TownReach(TownThing t) => t.kind switch
        {
            TownKind.Hearth => (HearthMinFromHome - 0.5f, HearthRange), TownKind.Larder => (HearthMinFromHome - 0.5f, HearthRange),
            TownKind.Camp => t.i == SimKernel.CAMP_WEIR ? (0f, WeirReach) : Walled(t.i) ? (2.5f, WallReach(t.i)) : (CampMin[t.i], CampMax[t.i]),
            TownKind.Hut => (5.6f, 17.5f), TownKind.Torch => (2.5f, TorchRange), TownKind.Midden => (5f, 20f), TownKind.Wood => (4.5f, 22f), TownKind.Outpost => (OutpostMin, OutpostMax), _ => (0f, 0f),
        };

        static float ToWall(List<Vector3> w, bool closed, Vector3 p)
        {
            float best = 1e9f; int n = closed ? w.Count : w.Count - 1;
            for (int q = 0; q < n; q++)
            {
                Vector3 a = w[q], ab = w[(q + 1) % w.Count] - a;
                best = Mathf.Min(best, (a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude)) - p).magnitude);
            }
            return best;
        }
        /// <summary>How far p is from a laid wall's line (m).</summary>
        public float WallDist(int c, Vector3 p) => Walled(c) ? ToWall(walls[c], wallClosed[c], p) : 1e9f;

        /// <summary>What was in the way, when TownWhyNot last said no to a spot.</summary>
        public TownThing townBlock;
        readonly List<TownThing> others = new List<TownThing>(); readonly List<Vector3> moved = new List<Vector3>();
        /// <summary>Why `t` can't stand at p (null: it can): too near or far from home, in the water (or, the weir, out of
        /// it), or on top of something else. It may always go back where it was.</summary>
        public string TownWhyNot(SimRun run, TownThing t, Vector3 p)
        {
            var home = HomeU(run); float d = (p - home).magnitude; var (min, max) = TownReach(t);
            bool wall = t.kind == TownKind.Camp && Walled(t.i), weir = t.kind == TownKind.Camp && t.i == SimKernel.CAMP_WEIR;
            float r = CrowdSize(t); var shift = p - TownAt(run, t); townBlock = default;
            if (wall)
            {   // its posts as they'd stand there
                moved.Clear(); foreach (var w in walls[t.i]) moved.Add((w + shift).normalized * w.magnitude);
                foreach (var w in moved)
                {
                    float dw = (w - home).magnitude;
                    if (dw > max) return "Too far from home";
                    if (dw < min) return "Too close to the nest";
                    if (Wet(w)) return "Not in the water";
                }
            }
            else
            {
                if (weir) d = NearestNest(run, p); if (t.kind == TownKind.Hut && Wet(p)) max = HutReachWater;
                if (d > max) return weir ? "Too far from a nest" : "Too far from home";
                if (d < min) return t.kind == TownKind.Camp && t.i == SimKernel.CAMP_MARKER ? "Too close to home" : t.kind == TownKind.Outpost ? "Too close to home" : "Too close to the nest";
                if (weir) { if (!Wet(p)) return "Needs water"; }
                else if (t.kind == TownKind.Hut) { }                       // (in the water it stands on a deck: EvoNests.Water)
                else if (t.kind == TownKind.Torch) { if (townDeep != null && townDeep(p)) return "Too deep"; }
                else
                {
                    EvoPlanet.Frame(p, out var e, out var n, out _);
                    if (Wet(p) || Wet(p + e * r * 0.8f) || Wet(p - e * r * 0.8f) || Wet(p + n * r * 0.8f) || Wet(p - n * r * 0.8f)) return "Not in the water";
                }
                if (t.kind == TownKind.Outpost)
                {
                    for (int q = 0; q < outposts.Count; q++) if (q != t.i && (outposts[q] - p).magnitude < OutpostMin) return "Too close to an outpost";
                    foreach (var o in tribes.tribes)
                        if (o.pop > 0 && (EvoPlanet.ToUnity(new Vector3((float)o.hx, (float)o.hy, (float)o.hz)) - p).magnitude < Mathf.Max(OutpostFromTribe, Mathf.Min(28f, 12f + 0.6f * o.pop) + 15f)) return "Too close to another tribe";
                }
            }
            TownThings(others);
            foreach (var o in others)
            {
                if (o.Equals(t) || o.kind == TownKind.Nest) continue;
                float ro = CrowdSize(o); var at = TownAt(run, o); bool on;
                if (wall && o.kind == TownKind.Camp && Walled(o.i)) { on = false; foreach (var w in moved) if (WallDist(o.i, w) < 0.6f) on = true; }
                else if (wall) on = ToWall(moved, wallClosed[t.i], at) < ro * 0.85f;
                else if (o.kind == TownKind.Camp && Walled(o.i)) on = WallDist(o.i, p) < r * 0.9f + 0.2f;
                else on = (at - p).magnitude < r + ro;
                if (on) townBlock = o;
                if (on) return "Too close to " + (o.kind == TownKind.Hut ? "a hut" : o.kind == TownKind.Torch ? "a torch" : "the " + TownName(o).ToLower());
            }
            return null;
        }
        public float CrowdSize(TownThing t) => t.kind switch
        {
            TownKind.Hearth => HearthSize, TownKind.Larder => LarderSize, TownKind.Camp => CampSize[t.i], TownKind.Hut => HutSize, TownKind.Torch => 0.35f, TownKind.Midden => MiddenSize - 0.1f, TownKind.Wood => WoodSize - 0.1f, _ => OutpostSize,
        };
        bool Wet(Vector3 p) => townWet != null && townWet(p);

        /// <summary>Put it at p, as it's dragged (the sim hears of it when it's put down: TownToSim). It keeps the way it faces.</summary>
        public void TownMove(SimRun run, TownThing t, Vector3 p)
        {
            var was = TownAt(run, t);
            switch (t.kind)
            {
                case TownKind.Hearth: hearthAt = p; break;
                case TownKind.Larder: larderAt = p; break;
                case TownKind.Hut: huts[t.i] = p; break;
                case TownKind.Torch: torches[t.i] = p; break;
                case TownKind.Midden: middenMoved = p; break;
                case TownKind.Wood: woodMoved = p; break;
                case TownKind.Outpost: outposts[t.i] = p; break;
                case TownKind.Camp:
                    if (Walled(t.i)) { var w = walls[t.i]; for (int q = 0; q < w.Count; q++) w[q] = (w[q] + p - was).normalized * w[q].magnitude; }
                    campAt[t.i] = p; break;
            }
        }

        /// <summary>Picked up. One you've turned keeps the way it faces wherever it goes (so does a laid wall); the rest go on
        /// facing home as they're moved. Returns how things stood (TownDrop).</summary>
        public object TownGrab(SimRun run, TownThing t, bool move = false)
        {
            var s = Take(); townHeld = true;
            if (TownTurns(t) && (!move || (t.kind == TownKind.Camp && Walled(t.i)))) SetFace(t, FaceOf(run, t));
            return s;
        }

        /// <summary>Put down (moved or turned): kept if it can stand there, else everything goes back. Null, or why not.</summary>
        public string TownDrop(SimRun run, TownThing t, object grabbed)
        {
            townHeld = false;
            var s = (TownState)grabbed;
            string no = TownWhyNot(run, t, TownAt(run, t));
            if (no != null) { Put(run, s); return no; }
            Push(s);
            TownToSim(run, t, s);
            return null;
        }
        /// <summary>Turned and let go: it stays (a turn never puts a round thing on top of another).</summary>
        public void TownKeep(SimRun run, TownThing t, object grabbed) { townHeld = false; Push((TownState)grabbed); TownToSim(run, t, (TownState)grabbed); }

        /// <summary>How far it's turned from the way its people would set it where it stands now (degrees, clockwise).</summary>
        public float TownTurnedBy(SimRun run, TownThing t)
        {
            var set = FaceSet(t); if (set == Vector3.zero) return 0f;
            var now = FaceOf(run, t); SetFace(t, Vector3.zero); var rest = FaceOf(run, t); SetFace(t, set);
            return Vector3.SignedAngle(rest, now, TownAt(run, t).normalized);
        }
        public string TownAtRest(TownThing t) => t.kind == TownKind.Camp && t.i == SimKernel.CAMP_WEIR ? "Downstream" : t.kind == TownKind.Nest || t.kind == TownKind.Outpost ? ""
            : t.kind == TownKind.Camp && (t.i == SimKernel.CAMP_WINDBREAK || t.i == SimKernel.CAMP_MARKER) ? "Facing out" : "Facing home";

        public void TownLetBe(SimRun run, object grabbed) { townHeld = false; Put(run, (TownState)grabbed); }

        public void TownRemove(SimRun run, TownThing t)
        {
            if (!TownRemoves(t) || !TownHas(t)) return;
            Remember();
            if (t.kind == TownKind.Torch) { torches.RemoveAt(t.i); if (t.i < torchMadeAt.Count) torchMadeAt.RemoveAt(t.i); if (t.i < torchColor.Count) torchColor.RemoveAt(t.i); TorchesToSim(run); }
            else RemoveWall(run, t.i);
            townSel = default; wallVersion++;
        }

        public void TownPaint(SimRun run, TownThing t, int colour)
        {
            if (t.kind != TownKind.Torch || t.i >= torches.Count) return;
            while (torchColor.Count < torches.Count) torchColor.Add(0);
            if (torchColor[t.i] == colour) return;
            Remember(); torchColor[t.i] = colour; torchColorPick = colour;
        }

        /// <summary>The first thing a straight stretch of path from a to b would run through (null: none).</summary>
        string PathThrough(SimRun run, Vector3 a, Vector3 b)
        {
            TownThings(others); Vector3 ab = b - a;
            foreach (var o in others)
            {
                if (o.kind == TownKind.Nest || o.kind == TownKind.Torch || o.kind == TownKind.Outpost || (o.kind == TownKind.Camp && (Walled(o.i) || o.i == SimKernel.CAMP_WEIR))) continue;
                var at = TownAt(run, o); float u = Mathf.Clamp01(Vector3.Dot(at - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                if (u > 0.02f && (a + ab * u - at).magnitude < CrowdSize(o) * 0.8f && (a - at).magnitude > CrowdSize(o) * 0.8f) return "Runs through " + (o.kind == TownKind.Hut ? "a hut" : "the " + TownName(o).ToLower());
            }
            return null;
        }

        /// <summary>The wall in hand differs from the one standing.</summary>
        public bool TownDraftDirty => Walling && wallKind != PlanTrees && wallKind != PlanTorch && DraftChanged();

        // ------------------------------------------------------------ the sim
        void TorchesToSim(SimRun run)
        {
            ref var k = ref run.k;
            for (int q = 0; q < torches.Count; q++) ToPts(ref k, SimKernel.TORCH_AT + q * 3, torches[q]);
            k.torchN = torches.Count;
        }
        static void ToPts(ref SimKernel k, int at, Vector3 p) { var s = EvoPlanet.ToSim(p); k.campPts[at] = s.x; k.campPts[at + 1] = s.y; k.campPts[at + 2] = s.z; }

        /// <summary>Where `t` stands now, to the sim; the food kept in a store goes with it (from where it stood in `was`).</summary>
        void TownToSim(SimRun run, TownThing t, TownState was = null)
        {
            ref var k = ref run.k;
            switch (t.kind)
            {
                case TownKind.Hearth: ToPts(ref k, SimKernel.HEARTH_AT, hearthAt); break;
                case TownKind.Larder:
                    var ls = EvoPlanet.ToSim(larderAt); k.larderX = ls.x; k.larderY = ls.y; k.larderZ = ls.z;
                    if (was != null) ShiftStores(run, was.larderAt, larderAt, 3f);
                    break;
                case TownKind.Hut: HutsToSim(run); break;
                case TownKind.Torch: TorchesToSim(run); break;
                case TownKind.Outpost: ToPts(ref k, SimKernel.OUT_AT + t.i * 3, outposts[t.i]); break;
                case TownKind.Camp:
                    var cs = EvoPlanet.ToSim(campAt[t.i]); k.campAt[t.i * 3] = cs.x; k.campAt[t.i * 3 + 1] = cs.y; k.campAt[t.i * 3 + 2] = cs.z;
                    if (t.i == SimKernel.CAMP_PEN) PenToSim(ref k);
                    if (was != null && (t.i == SimKernel.CAMP_RACK || t.i == SimKernel.CAMP_WEIR || t.i == SimKernel.CAMP_GRANARY)) ShiftStores(run, was.campAt[t.i], campAt[t.i], 1.8f);
                    break;
            }
            wallVersion++;                                             // (the paths and the clearings are redone)
        }

        void ShiftStores(SimRun run, Vector3 from, Vector3 to, float r)
        {
            if (guest || (to - from).sqrMagnitude < 1e-4f) return;     // (a guest's stores are the host's to move)
            ref var k = ref run.k;
            Vector3 a = EvoPlanet.ToSim(from), d = EvoPlanet.ToSim(to) - a;
            for (int q = 0; q < SimKernel.NSTORE; q++)
            {
                if (k.storeFood[q] <= 0.0) continue;
                var p = new Vector3((float)k.storePos[q * 3], (float)k.storePos[q * 3 + 1], (float)k.storePos[q * 3 + 2]);
                if ((p - a).sqrMagnitude > r * r) continue;
                var n = (p + d).normalized * p.magnitude;
                k.storePos[q * 3] = n.x; k.storePos[q * 3 + 1] = n.y; k.storePos[q * 3 + 2] = n.z;
            }
        }

        // ------------------------------------------------------------ undo
        sealed class TownState
        {
            public Vector3 hearthAt, larderAt, nestFace, hearthFace, larderFace, middenFace, woodFace; public Vector3? midden, wood;
            public Vector3[] campAt, campFace; public bool[] campOn, wallClosed; public List<Vector3>[] walls;
            public List<Vector3> huts, hutFace, torches, outposts, outpostFace, draft, draftWas; public List<float> torchMade; public List<int> torchColor, draftColor, trees, keep; public List<Vector3> keepAt;
            public List<List<Vector3>> paths; public bool closed, wasClosed; public int kind, penTorch, penPick, penWas; public TownTool tool; public TownThing sel;
            public int style; public Color? colour; public int[] one, campStyle; public List<int> hutStyle, outpostStyle; public List<HutDesign> hutDesign;
            public void NoTrees() { trees.Clear(); keep.Clear(); keepAt.Clear(); if (kind == PlanTrees) draft.Clear(); }
        }
        const int UndoMax = 60;
        readonly List<TownState> townUndo = new List<TownState>(), townRedo = new List<TownState>();
        public bool CanUndo => townUndo.Count > 0;
        public bool CanRedo => townRedo.Count > 0;
        public int TownEdits => townUndo.Count;

        TownState Take()
        {
            var s = new TownState
            {
                hearthAt = hearthAt, larderAt = larderAt, nestFace = nestFace, hearthFace = hearthFace, larderFace = larderFace, middenFace = middenFace, woodFace = woodFace, midden = middenMoved, wood = woodMoved,
                campAt = (Vector3[])campAt.Clone(), campFace = (Vector3[])campFace.Clone(), campOn = (bool[])campOn.Clone(), wallClosed = (bool[])wallClosed.Clone(), walls = new List<Vector3>[walls.Length],
                huts = new List<Vector3>(huts), hutFace = new List<Vector3>(hutFace), torches = new List<Vector3>(torches), outposts = new List<Vector3>(outposts), outpostFace = new List<Vector3>(outpostFace),
                draft = new List<Vector3>(wallDraft), draftWas = new List<Vector3>(draftWas), torchMade = new List<float>(torchMadeAt), torchColor = new List<int>(torchColor), draftColor = new List<int>(wallDraftColor),
                trees = new List<int>(treePick), keep = new List<int>(treeKeep), keepAt = new List<Vector3>(treeKeepAt), paths = new List<List<Vector3>>(), closed = wallDraftClosed, wasClosed = draftWasClosed,
                style = tribeStyle, colour = tribeColour, one = (int[])oneStyle.Clone(), campStyle = (int[])campStyle.Clone(), hutStyle = new List<int>(hutStyle), outpostStyle = new List<int>(outpostStyle), hutDesign = new List<HutDesign>(hutDesign),
                kind = wallKind, penTorch = penTorch, penPick = penTorchPick, penWas = penWas, tool = townTool, sel = townSel,
            };
            for (int c = 0; c < walls.Length; c++) s.walls[c] = walls[c] == null ? null : new List<Vector3>(walls[c]);
            foreach (var p in customPaths) s.paths.Add(new List<Vector3>(p));
            return s;
        }

        static void Fill<T>(List<T> a, List<T> b) { a.Clear(); a.AddRange(b); }

        void Put(SimRun run, TownState s)
        {
            Vector3 larderWas = larderAt; var campWas = (Vector3[])campAt.Clone();
            hearthAt = s.hearthAt; larderAt = s.larderAt; nestFace = s.nestFace; hearthFace = s.hearthFace; larderFace = s.larderFace; middenFace = s.middenFace; woodFace = s.woodFace; middenMoved = s.midden; woodMoved = s.wood;
            for (int c = 0; c < campAt.Length; c++) { campAt[c] = s.campAt[c]; campFace[c] = s.campFace[c]; campOn[c] = s.campOn[c]; wallClosed[c] = s.wallClosed[c]; walls[c] = s.walls[c] == null ? null : new List<Vector3>(s.walls[c]); }
            Fill(huts, s.huts); Fill(hutFace, s.hutFace); Fill(torches, s.torches); Fill(torchMadeAt, s.torchMade); Fill(torchColor, s.torchColor); Fill(outposts, s.outposts); Fill(outpostFace, s.outpostFace);
            Fill(wallDraft, s.draft); Fill(draftWas, s.draftWas); Fill(wallDraftColor, s.draftColor); Fill(treePick, s.trees); Fill(treeKeep, s.keep); Fill(treeKeepAt, s.keepAt);
            customPaths.Clear(); foreach (var p in s.paths) customPaths.Add(new List<Vector3>(p));
            tribeStyle = s.style; tribeColour = s.colour; s.one.CopyTo(oneStyle, 0); s.campStyle.CopyTo(campStyle, 0); Fill(hutStyle, s.hutStyle); Fill(outpostStyle, s.outpostStyle); Fill(hutDesign, s.hutDesign);
            wallDraftClosed = s.closed; draftWasClosed = s.wasClosed; wallKind = s.kind; penTorch = s.penTorch; penTorchPick = s.penPick; penWas = s.penWas; townTool = s.tool; townSel = s.sel;
            ref var k = ref run.k;
            if (hearthOn) ToPts(ref k, SimKernel.HEARTH_AT, hearthAt);
            if (larderOn) { var ls = EvoPlanet.ToSim(larderAt); if (k.larderX != ls.x || k.larderY != ls.y || k.larderZ != ls.z) { k.larderX = ls.x; k.larderY = ls.y; k.larderZ = ls.z; ShiftStores(run, larderWas, larderAt, 3f); } }
            int mask = k.campMask;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (campOn[c]) mask |= 1 << c; else mask &= ~(1 << c);
                if (!campOn[c]) continue;
                var cs = EvoPlanet.ToSim(campAt[c]); k.campAt[c * 3] = cs.x; k.campAt[c * 3 + 1] = cs.y; k.campAt[c * 3 + 2] = cs.z;
                if (c == SimKernel.CAMP_RACK || c == SimKernel.CAMP_WEIR || c == SimKernel.CAMP_GRANARY) ShiftStores(run, campWas[c], campAt[c], 1.8f);
            }
            k.campMask = mask;
            PenToSim(ref k); HutsToSim(run); TorchesToSim(run);
            for (int q = 0; q < outposts.Count; q++) ToPts(ref k, SimKernel.OUT_AT + q * 3, outposts[q]);
            wallVersion++;
        }

        void Push(TownState s) { townUndo.Add(s); if (townUndo.Count > UndoMax) townUndo.RemoveAt(0); townRedo.Clear(); }
        /// <summary>How things stand now, kept: call before changing anything in the view.</summary>
        public void Remember() => Push(Take());
        public object TownNow() => Take();
        public void Remember(object s) => Push((TownState)s);

        public void TownUndo(SimRun run)
        {
            if (townUndo.Count == 0) return;
            var s = townUndo[townUndo.Count - 1]; townUndo.RemoveAt(townUndo.Count - 1);
            townRedo.Add(Take()); Put(run, s);
        }
        public void TownRedo(SimRun run)
        {
            if (townRedo.Count == 0) return;
            var s = townRedo[townRedo.Count - 1]; townRedo.RemoveAt(townRedo.Count - 1);
            townUndo.Add(Take()); Put(run, s);
        }

        /// <summary>The home moved: what you'd set by hand is forgotten where the thing itself is left behind.</summary>
        void TownFollowsHome(Vector3 homeU)
        {
            nestFace = Vector3.zero;
            if (middenMoved is Vector3 m && (m - homeU).magnitude > 20f) { middenMoved = null; middenFace = Vector3.zero; }
            if (woodMoved is Vector3 w && (w - homeU).magnitude > 22f) { woodMoved = null; woodFace = Vector3.zero; }
            for (int c = 0; c < SimKernel.NCAMP; c++) if (!campOn[c]) { campFace[c] = Vector3.zero; campStyle[c] = -1; }
            if (!larderOn) larderFace = Vector3.zero;
        }
    }
}
