using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Shaping a hut yourself (TRIBAL.md section 15), a step in from the village editor: which hut has which design,
    /// and the edits, kept for undo with the village's own (TownState). EvoReplayDirector.Design is the view.</summary>
    public sealed partial class EvoPossession
    {
        /// <summary>Each hut's own design (null: as its people build).</summary>
        public readonly List<HutDesign> hutDesign = new List<HutDesign>();
        public HutDesign DesignOf(int q) => q >= 0 && q < hutDesign.Count && hutDesign[q] != null && hutDesign[q].Count > 0 ? hutDesign[q] : null;
        public void SetDesign(int q, HutDesign d) { while (hutDesign.Count <= q) hutDesign.Add(null); hutDesign[q] = d; }

        /// <summary>The hut being shaped (-1: none).</summary>
        public int shaping { get; private set; } = -1;
        HutDesign shapeFirst; int shapeUndos, shapeRedos;

        /// <summary>Begin on hut q: from the design it has, or its people's own hut as basic shapes.</summary>
        public void ShapeOpen(SimRun run, int q, HutDesign asBuilt)
        {
            if (!Planning || townHeld || q < 0 || q >= huts.Count) return;
            shapeFirst = null; if (DesignOf(q) == null) SetDesign(q, shapeFirst = asBuilt);
            shaping = q; shapeUndos = shapeRedos = 0; townTool = TownTool.Arrange; townSel = new TownThing(TownKind.Hut, q);
        }
        /// <summary>Done with it. One that was only looked at stays as it was, and so does one with nothing left of it.</summary>
        public void ShapeClose(SimRun run)
        {
            if (shaping < 0) return; int q = shaping; shaping = -1; townHeld = false;
            if (q >= huts.Count || q >= hutDesign.Count) return;
            if (hutDesign[q] != null && (ReferenceEquals(hutDesign[q], shapeFirst) || hutDesign[q].Count == 0)) hutDesign[q] = null;
            // (undone from the village, it's its people's own hut again, not that hut in basic shapes)
            if (shapeFirst != null) foreach (var l in new[] { townUndo, townRedo }) foreach (var s in l) if (q < s.hutDesign.Count && ReferenceEquals(s.hutDesign[q], shapeFirst)) s.hutDesign[q] = null;
            shapeFirst = null; wallVersion++;
        }
        public HutDesign Shape => shaping >= 0 && shaping < hutDesign.Count ? hutDesign[shaping] : null;

        /// <summary>One step: how it stood is kept.</summary>
        public void ShapeTo(HutDesign d) { if (shaping < 0) return; Remember(); shapeUndos++; shapeRedos = 0; SetDesign(shaping, d); }
        /// <summary>As it's dragged; ShapeKept once it's let go, with how the village stood before.</summary>
        public void ShapeDrag(HutDesign d) { if (shaping < 0) return; townHeld = true; SetDesign(shaping, d); }
        public void ShapeKept(object was) { townHeld = false; Remember(was); shapeUndos++; shapeRedos = 0; }
        public void ShapeLetBe(HutDesign d) { townHeld = false; if (shaping >= 0) SetDesign(shaping, d); }
        public void ShapeForAll() { if (Shape == null || Shape.Count == 0) return; Remember(); shapeUndos++; shapeRedos = 0; var d = Shape.Copy(); for (int q = 0; q < huts.Count; q++) SetDesign(q, d); }
        /// <summary>A style picked while shaping is a step here too.</summary>
        public void ShapeStyled(int edits) { if (shaping >= 0 && townUndo.Count > edits) { shapeUndos++; shapeRedos = 0; } }

        /// <summary>Undo goes back as far as where the shaping began.</summary>
        public bool ShapeCanUndo => shapeUndos > 0 && CanUndo;
        public bool ShapeCanRedo => shapeRedos > 0 && CanRedo;
        public void ShapeUndo(SimRun run) { if (!ShapeCanUndo) return; TownUndo(run); shapeUndos--; shapeRedos++; }
        public void ShapeRedo(SimRun run) { if (!ShapeCanRedo) return; TownRedo(run); shapeRedos--; shapeUndos++; }

        /// <summary>How far round from its front (HutDoor) the way out of a hut is: a design's first door on the ground.</summary>
        float DoorTurn(int q) => DoorIn(q, out var w) ? Mathf.Atan2(w.dir.y, w.dir.x) * Mathf.Rad2Deg : 0f;
        bool DoorIn(int q, out CampHut.Doorway w)
        {
            w = default; var d = DesignOf(q); if (d == null) return false;
            if (!ReferenceEquals(d, doorOf) || q != doorQ) { doorOf = d; doorQ = q; var l = CampHut.DoorsOf(d); doorHas = l.Count > 0; doorW = doorHas ? l[0] : default; }
            w = doorW; return doorHas;
        }
        HutDesign doorOf; int doorQ; bool doorHas; CampHut.Doorway doorW;

        /// <summary>The ground before a hut's door, where a path would come to.</summary>
        public Vector3 DoorSpot(SimRun run, int q)
        {
            var t = new TownThing(TownKind.Hut, q); var h = huts[q]; if (!DoorIn(q, out var w)) return h + FrontOf(run, t) * 1.9f;
            var f = FaceOf(run, t); var s = Vector3.Cross(h.normalized, f); float a = HutDoor(q) * Mathf.Deg2Rad; var x = f * Mathf.Cos(a) + s * Mathf.Sin(a); var y = Vector3.Cross(x, h.normalized); var p = w.at + w.dir * 0.8f; return h + x * p.x + y * p.y;
        }
    }
}
