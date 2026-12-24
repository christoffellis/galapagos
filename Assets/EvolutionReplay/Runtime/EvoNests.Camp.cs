using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The camp's buildings, from Resources/EvoModels/EvoCamp.glb (object-gen models/evo/camp.py; TRIBAL.md
    /// section 10): your own (EvoPossession.Build: windbreak, drying rack, grove, pen, fish weir, workshop, marker, granary,
    /// and the larder's pit, lid and heap), the midden that grows where your tribe eats, and the neighbouring tribes'
    /// camps round their rings. Each part drops in one after another as it's built.</summary>
    public sealed partial class EvoNests
    {
        // your camp (set each frame by the director): which are up, where (Unity space), seconds since each went up (large:
        // long built), and the one going up now (its CAMP_* index, -1 none: seconds into the build, where)
        public readonly bool[] campOn = new bool[SimKernel.NCAMP];
        public readonly Vector3[] campP = new Vector3[SimKernel.NCAMP];
        public readonly float[] campBuildT = new float[SimKernel.NCAMP];
        public int campGatherC = -1; public float campGatherT; public Vector3 campGatherP;
        /// <summary>How full the rack's meat store and the weir's trap are (0..1): strips hang on the rack as it fills.</summary>
        public float rackFill, weirFill;
        /// <summary>The midden (where your tribe's food waste piles up): its size grows with what's been eaten at home.</summary>
        public bool middenOn; public Vector3 middenP; public float middenSize;
        /// <summary>Your torches (Unity space, on the ground) and seconds since each went up; one going up (-1: none).</summary>
        public readonly List<Vector3> torchP = new List<Vector3>();
        public readonly List<float> torchBuildT = new List<float>();
        public float torchGatherT = -1f; public Vector3 torchGatherP;
        /// <summary>Where each drawn torch's flame goes (for EvoFire), filled as they're drawn.</summary>
        public readonly List<Vector3> torchTips = new List<Vector3>();
        /// <summary>Each torch's flame colour (as torchP; a = 0 ordinary), the draft's (as draft), and the drawn flames' (as torchTips).</summary>
        public readonly List<Color> torchC = new List<Color>(), torchTipC = new List<Color>();
        public readonly List<float> torchTipS = new List<float>();          // each drawn flame's size (as torchTips)
        /// <summary>The pen's small torches: on (one colour for the set) or not, and where they stand this frame.</summary>
        public bool penTorchOn; public Color penTorchC;
        readonly List<Vector3> penTorchAt = new List<Vector3>();
        const float PenTorchScale = 0.72f;
        public List<Color> draftC; public Color draftHoverC;
        public const float TorchTip = 1.62f;
        /// <summary>Laid walls (EvoPossession.walls, by camp kind; null: none) and the one being laid in the wall view
        /// (draftKind -1: none), with the post that follows the pointer.</summary>
        public System.Collections.Generic.List<Vector3>[] walls; public bool[] wallClosed;
        public int draftKind = -1; public System.Collections.Generic.List<Vector3> draft; public bool draftClosed;
        public bool draftHoverOn; public Vector3 draftHover;
        /// <summary>Which way the water runs at the weir (along the ground; zero: unknown, it faces home instead).</summary>
        public Vector3 weirDown;
        readonly System.Collections.Generic.List<Vector3> draftPts = new System.Collections.Generic.List<Vector3>();
        /// <summary>Your outposts (Unity space) and seconds since each was made: a small nest ring each (DrawSite).</summary>
        public readonly System.Collections.Generic.List<Vector3> outpostP = new System.Collections.Generic.List<Vector3>();
        public readonly System.Collections.Generic.List<float> outpostT = new System.Collections.Generic.List<float>();

        /// <summary>A neighbouring tribe's camp: its ring (stage, as a colony's), and round it the buildings it has (bits
        /// 1 &lt;&lt; CAMP_*, and LarderBit), how full its larder is (0..1), how big its midden (0 none).</summary>
        public struct TribeCamp { public Vector3 p; public int stage, mask; public float fill, midden; }
        public const int LarderBit = 1 << 16;
        public List<TribeCamp> tribeCamps;

        /// <summary>Village life (TRIBAL.md section 11): the family huts (EvoPossession.huts; doors toward home) and seconds
        /// since each went up; the woodpile by the hearth (woodN: trees felled, 0 none).</summary>
        public readonly List<Vector3> hutP = new List<Vector3>();
        public readonly List<float> hutT = new List<float>();
        public readonly List<Color> hutC = new List<Color>();     // each hut's local leaf colour (its leaf roof, if it has one)
        public Vector3 woodP, woodFrom; public int woodN;
        Lod campHut, campHutLeaf, campWoodpile, campCarryMeat, campCarryFruit;

        Lod campLarderPit, campLarderLid, campLarderHeap, campWindbreak, campRackFrame, campRackStrips, campGroveBed, campSapling,
            campStick, campPost, campRails, campGate, campWeirArm, campWeirTrap, campMidden, campAnvil, campHide, campMarker, campGranary, campTorch;
        bool campLoaded; float campSx = -1f;

        void LoadCamp()
        {
            if (campLoaded) return;
            campLoaded = true;
            Lod P(string n) => Pair(n, EvoParts.Own);
            campLarderPit = P("Larder_Pit"); campLarderLid = P("Larder_Lid"); campLarderHeap = P("Larder_Heap");
            campWindbreak = P("Windbreak"); campRackFrame = P("Rack_Frame"); campRackStrips = P("Rack_Strips");
            campGroveBed = Leafy("Grove_Bed", false); campSapling = Leafy("Grove_Sapling", true); campStick = P("Digging_Stick");
            campPost = P("Fence_Post"); campRails = P("Fence_Rails"); campGate = P("Fence_Gate");
            campWeirArm = P("Weir_Arm"); campWeirTrap = P("Weir_Trap"); campMidden = P("Midden");
            campAnvil = P("Work_Anvil"); campHide = P("Work_HideFrame"); campMarker = P("Marker"); campGranary = P("Granary"); campTorch = P("Torch");
            campHut = P("Hut"); campHutLeaf = P("Hut_Leaf"); campWoodpile = P("Woodpile"); campCarryMeat = P("Carry_Meat"); campCarryFruit = P("Carry_Fruit");
            // which way the model's +X (Blender's) came in: the importer mirrors one axis (glTFast: x). Fence_Rails runs along +X
            var rails = parts.Get("Fence_Rails");
            if (rails != null) campSx = rails.reach.x < 0f ? -1f : 1f;
        }

        /// <summary>A grove part dressed in the trees' painterly leaf cards (MeshBuilder.AddLeafCards, as EvoPlants' crowns):
        /// its leafy parts (the green ones) found from the model's colours. `crown`: one soft ball of cards over the leaves
        /// above 0.7 m (the sapling); else a little tuft on each seedling (the bed's, by 0.12 m cells).</summary>
        Lod Leafy(string name, bool crown)
        {
            Mesh Build(string n, bool far)
            {
                var p = parts.Get(n);
                if (p == null) return null;
                var mb = new EvoWorld.MeshBuilder { contact = 0.45f, topLift = 0.12f };
                var rng = new System.Random(n.Length * 31 + (far ? 7 : 0));
                mb.AddPart(p, Matrix4x4.identity, EvoParts.Own, rng, 0f);
                // the leaves: green-dominant vertices
                var cells = new Dictionary<Vector3Int, (Vector3 sum, Color col, int k)>();
                Vector3 lo = Vector3.one * 1e5f, hi = -lo; Color sumC = Color.clear; int nc = 0;
                for (int i = 0; i < p.v.Length; i++)
                {
                    var c = p.c[i];
                    if (!(c.g > c.r * 1.12f && c.g > c.b * 1.02f)) continue;
                    var v = p.v[i];
                    if (crown)
                    {
                        if (v.y < 0.7f) continue;
                        lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); sumC += c; nc++;
                    }
                    else
                    {
                        if (v.y > 0.7f) continue;
                        var key = new Vector3Int(Mathf.FloorToInt(v.x / 0.12f), 0, Mathf.FloorToInt(v.z / 0.12f));
                        cells.TryGetValue(key, out var e); cells[key] = (e.sum + v, e.col + c, e.k + 1);
                    }
                }
                if (crown && nc > 0)
                {
                    var col = sumC / nc; col.a = 1f;
                    var ext = Vector3.Max((hi - lo) * 0.55f, Vector3.one * 0.12f);
                    mb.AddLeafCards(Matrix4x4.TRS((lo + hi) * 0.5f, Quaternion.identity, ext), col, rng, far ? 26 : 64, far ? 0.5f : 0.36f, 1.1f);
                }
                else if (!crown)
                    foreach (var e in cells.Values)
                    {
                        if (e.k < 3) continue;
                        var col = e.col / e.k; col.a = 1f;
                        var at = e.sum / e.k + Vector3.up * 0.03f;
                        mb.AddLeafCards(Matrix4x4.TRS(at, Quaternion.identity, new Vector3(0.07f, 0.055f, 0.07f)), col, rng, far ? 3 : 6, 0.55f, 1.1f);
                    }
                return mb.ToMesh(n);
            }
            var near = Build(name, false); var farM = Build(name + "_Far", true);
            return new Lod { near = near ?? farM, far = farM ?? near };
        }

        /// <summary>The leaf-thatched hut in the local leaves' colour: its roof courses take the colour (their painted
        /// shades kept, darker, the base layer between the leaves), and over them the trees' painterly leaf cards (as
        /// EvoPlants' crowns), little clumps laid along the roof's own surface. One mesh per colour (to 1/24 steps).</summary>
        Lod LeafHut(Color c)
        {
            int key = Mathf.RoundToInt(c.r * 24f) * 625 + Mathf.RoundToInt(c.g * 24f) * 25 + Mathf.RoundToInt(c.b * 24f);
            if (leafHuts.TryGetValue(key, out var l)) return l;
            c = new Color(Mathf.Round(c.r * 24f) / 24f, Mathf.Round(c.g * 24f) / 24f, Mathf.Round(c.b * 24f) / 24f, 1f);
            Mesh Build(string n, bool far)
            {
                var src = parts.Get(n);
                if (src == null) return null;
                var p = src.Clone();
                p.tint = (float[])src.tint.Clone();
                const float refL = 0.46f;                     // the roof's middle course (#7d7845): luma (as the parts keep it, sRGB)
                for (int i = 0; i < p.v.Length; i++)
                    if (p.mat != null && p.mat[i] == EvoWorld.MeshBuilder.SurfaceLeafThatch)
                        p.tint[i] = 0.7f * EvoPalette.Luma(p.c[i]) / refL;
                var mb = new EvoWorld.MeshBuilder { contact = 0.45f, topLift = 0.12f };
                var rng = new System.Random(n.Length * 31 + (far ? 7 : 0));
                mb.AddPart(p, Matrix4x4.identity, c, rng, 0f);
                // the leaves: big laid leaf cards spread evenly over the roof's area (area-weighted, so the crown gets as many
                // as the eaves), each lying along the roof and pointing down it, tip lifted: stacked like shingles. Close
                // enough that they overlap; each its own shade
                float spacing = far ? 0.36f : 0.2f, size = far ? 0.3f : 0.2f;
                for (int t = 0; t + 2 < p.t.Length; t += 3)
                {
                    int a0 = p.t[t], a1 = p.t[t + 1], a2 = p.t[t + 2];
                    if (p.mat == null || p.mat[a0] != EvoWorld.MeshBuilder.SurfaceLeafThatch || p.mat[a1] != EvoWorld.MeshBuilder.SurfaceLeafThatch
                        || p.mat[a2] != EvoWorld.MeshBuilder.SurfaceLeafThatch) continue;
                    Vector3 v0 = p.v[a0], v1 = p.v[a1], v2 = p.v[a2];
                    float area = Vector3.Cross(v1 - v0, v2 - v0).magnitude * 0.5f;
                    if (area < 1e-6f) continue;
                    var nn = (p.n[a0] + p.n[a1] + p.n[a2]).normalized;
                    if (nn.y < 0.15f) continue;                // (not the eaves' undersides)
                    float want = area / (spacing * spacing);
                    int k = Mathf.FloorToInt(want) + (rng.NextDouble() < want - Mathf.Floor(want) ? 1 : 0);
                    for (int q = 0; q < k; q++)
                    {
                        float u = (float)rng.NextDouble(), w = (float)rng.NextDouble();
                        if (u + w > 1f) { u = 1f - u; w = 1f - w; }
                        var at = v0 + (v1 - v0) * u + (v2 - v0) * w;
                        if (at.x * campSx > 1.0f && Mathf.Abs(at.z) < 0.36f && at.y < 1.0f) continue;   // (just the doorway kept clear: the door is on +X)
                        float rnd = (float)rng.NextDouble();
                        mb.AddLaidLeaf(at, nn, c * (0.82f + 0.3f * (float)rng.NextDouble()), size * (0.85f + 0.3f * (float)rng.NextDouble()), rnd);
                    }
                }
                return mb.ToMesh(n + "_Leaves");
            }
            var near = Build("Hut_Leaf", false); var farM = Build("Hut_Leaf_Far", true);
            l = near == null && farM == null ? campHutLeaf : new Lod { near = near ?? farM, far = farM ?? near };
            leafHuts[key] = l;
            return l;
        }
        readonly Dictionary<int, Lod> leafHuts = new Dictionary<int, Lod>();

        bool CampReady => campLarderPit != null && campLarderPit.near != null;

        /// <summary>The rotation that lays a camp part on the ground at `up` with its model's +X (Blender) along `bx`.</summary>
        Quaternion CampFace(Vector3 up, Vector3 bx)
        {
            var right = campSx < 0f ? -bx : bx;
            return Quaternion.LookRotation(Vector3.Cross(right, up), up);
        }

        /// <summary>A camp's frame at `centre`: f along the ground away from `from` (or east, when it's on it), s to its side.</summary>
        static void CampFrame(Vector3 centre, Vector3 from, out Vector3 f, out Vector3 s)
        {
            var up = centre.normalized;
            f = centre - from; f -= up * Vector3.Dot(f, up);
            if (f.sqrMagnitude < 1e-4f) EvoPlanet.Frame(centre, out f, out _, out _);
            f.Normalize();
            s = Vector3.Cross(up, f);
        }

        /// <summary>One part: at (u, v) metres in the frame (f, s) from `centre`, its +X turned `ang` degrees from f toward
        /// s, dropped in at `drop` seconds on the clock `bt` (scale `scale`), leaning with the slope by `lean`.</summary>
        void CampPart(Lod part, bool close, Vector3 centre, Vector3 f, Vector3 s, float u, float v, float ang, float scale, float bt, float drop, float lean = 1f)
        {
            if (part == null || part.near == null || scale <= 0.001f) return;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            var p = centre + f * u + s * v;
            var up = p.normalized;
            var at = up * (world.BaseR + world.HeightP(p) + rise);
            float a = ang * Mathf.Deg2Rad;
            var bx = f * Mathf.Cos(a) + s * Mathf.Sin(a);
            Add(part.Pick(close), Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * CampFace(up, bx), Vector3.one * scale * k));
        }

        /// <summary>Your camp: each building that's up, the one going up, and the midden.</summary>
        void DrawCamp(Vector3 camPos)
        {
            LoadCamp();
            if (!CampReady) return;
            penTorchAt.Clear();
            var from = homeOn ? homeP : Vector3.zero;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!campOn[c] || c == campGatherC || c == draftKind) continue;
                float bt = campBuildT[c] >= 0f ? campBuildT[c] + EvoPossession.HomeHoldSecs * 0.55f : 1e3f;
                if (walls != null && walls[c] != null && walls[c].Count >= 2) DrawWall(c, walls[c], wallClosed[c], from, bt, camPos);
                else DrawBuilding(c, campP[c], from, bt, camPos);
            }
            if (draftKind == EvoPossession.PlanTorch && draft != null)
            {   // torches being placed: each where it was clicked, one more at the pointer (unlit till Complete)
                for (int q = 0; q < draft.Count; q++) DrawTorch(draft[q], 1e3f, camPos, true, draftC != null && q < draftC.Count ? draftC[q] : default);   // (lit: you see their colours)
                if (draftHoverOn) DrawTorch(draftHover, 1e3f, camPos, false);
            }
            else if (draftKind == EvoPossession.PlanPath || draftKind == EvoPossession.PlanTrees) { }   // a path shows on the ground (CampPaths); picked trees by their rings (the HUD)
            else if (draftKind >= SimKernel.NCAMP) { }                     // (anything else that isn't a wall: nothing to draw)
            else if (draftKind >= 0 && draft != null)
            {   // the wall being laid: its posts, and one more following the pointer
                draftPts.Clear(); draftPts.AddRange(draft);
                bool closing = draftHoverOn && draftPts.Count >= 3 && (draftHover - draftPts[0]).sqrMagnitude < 0.01f;
                if (draftHoverOn && !closing && !draftClosed) draftPts.Add(draftHover);
                if (draftPts.Count >= 1) DrawWall(draftKind, draftPts, draftClosed || closing, from, 1e3f, camPos);
            }
            if (campGatherC >= 0) DrawBuilding(campGatherC, campGatherP, from, campGatherT * 0.55f, camPos);
            if (middenOn && middenSize > 0.01f) DrawMidden(middenP, from, middenSize, camPos);
            for (int q = 0; q < hutP.Count; q++)
            {   // a family hut, its door (+X) toward home; every other one roofed with leaves instead of straw
                if (!CampClose(hutP[q], camPos, out bool hc)) continue;
                CampFrame(hutP[q], from, out var hf, out var hs);
                CampPart(q % 2 == 1 ? LeafHut(q < hutC.Count ? hutC[q] : new Color(0.49f, 0.47f, 0.27f)) : campHut, hc, hutP[q], hf, hs, 0f, 0f, 180f, 1f, q < hutT.Count ? hutT[q] : 1e3f, 0.1f, 0.3f);
            }
            if (woodN > 0 && CampClose(woodP, camPos, out bool wc))
            {   // the woodpile: bigger the more trees were felled, a second stack past six
                CampFrame(woodP, woodFrom, out var wf, out var ws);
                CampPart(campWoodpile, wc, woodP, wf, ws, 0f, 0f, 90f, Mathf.Lerp(0.6f, 1f, Mathf.Clamp01((woodN - 1) / 5f)), 1e3f, 0.1f, 0.3f);
                if (woodN > 6) CampPart(campWoodpile, wc, woodP, wf, ws, 0.05f, 1.4f, 96f, Mathf.Lerp(0.6f, 1f, Mathf.Clamp01((woodN - 7) / 5f)), 1e3f, 0.1f, 0.3f);
            }
            for (int q = 0; q < outpostP.Count; q++) DrawSite(outpostP[q], 0, camPos, q < outpostT.Count ? outpostT[q] : 1e3f);
            torchTips.Clear(); torchTipC.Clear(); torchTipS.Clear();
            foreach (var pt in penTorchAt)
            {   // the pen's small torches (drawn with its posts): their flames
                torchTips.Add(pt.normalized * (world.BaseR + world.HeightP(pt) + TorchTip * PenTorchScale)); torchTipC.Add(penTorchC); torchTipS.Add(0.75f);
            }
            for (int q = 0; q < torchP.Count; q++)
                DrawTorch(torchP[q], q < torchBuildT.Count && torchBuildT[q] >= 0f ? torchBuildT[q] + EvoPossession.HomeHoldSecs * 0.55f : 1e3f, camPos, true, q < torchC.Count ? torchC[q] : default);
            if (torchGatherT >= 0f) DrawTorch(torchGatherP, torchGatherT * 0.55f, camPos, false);
        }

        /// <summary>A laid wall. The pen's: a post at each corner and every ~2.1 m between, rails between them, the gate in
        /// the middle of a closed pen's last stretch. The windbreak's: dead-hedge panels end to end along it, each facing its
        /// wind side away from home.</summary>
        void DrawWall(int c, System.Collections.Generic.List<Vector3> pts, bool closed, Vector3 home, float bt, Vector3 camPos)
        {
            var mid = Vector3.zero;
            foreach (var p in pts) mid += p;
            mid /= pts.Count;
            if (!CampClose(mid, camPos, out bool close)) return;
            int segs = closed && pts.Count >= 3 ? pts.Count : pts.Count - 1;
            int piece = 0;
            for (int s = 0; s < segs; s++)
            {
                Vector3 a = pts[s], b = pts[(s + 1) % pts.Count];
                float len = (b - a).magnitude;
                if (len < 0.05f) continue;
                bool pen = c == SimKernel.CAMP_PEN;
                int n = Mathf.Max(1, Mathf.CeilToInt(len / (pen ? 2.15f : 2.45f)));
                for (int i = 0; i < n; i++, piece++)
                {
                    var p0 = Vector3.Lerp(a, b, i / (float)n); var p1 = Vector3.Lerp(a, b, (i + 1f) / n);
                    var up = p0.normalized; var dir = Vector3.ProjectOnPlane(p1 - p0, up).normalized;
                    float L = (p1 - p0).magnitude;
                    if (pen)
                    {
                        WallPart(campPost, close, p0, dir, 1f, bt, 0.1f + piece * 0.05f, 0.3f, piece * 47f);
                        bool gate = closed && s == segs - 1 && i == n / 2;
                        RailPart(gate ? campGate : campRails, close, p0, p1, gate ? 2.02f : 2.12f, bt, 0.4f + piece * 0.05f);
                        if (i == 0 && !gate) PenTorch(p0, mid, close, bt, 0.2f + piece * 0.05f);          // a corner (each laid post)
                        if (gate) { PenTorch(p0, mid, close, bt, 0.25f + piece * 0.05f); PenTorch(p1, mid, close, bt, 0.3f + piece * 0.05f); }
                    }
                    else
                    {
                        var pm = (p0 + p1) * 0.5f;
                        var bx = Vector3.Cross(pm.normalized, dir);           // across the line; +X (its wind side) away from home
                        if (Vector3.Dot(bx, pm - home) < 0f) bx = -bx;
                        WallPart(campWindbreak, close, pm, bx, L / 2.5f, bt, 0.15f + piece * 0.08f, 0.4f, 0f);
                    }
                }
            }
            if (c == SimKernel.CAMP_PEN && !(closed && pts.Count >= 3))
            {   // an open fence's last post (a lone first post too)
                var e = pts[pts.Count - 1];
                var d = pts.Count >= 2 ? Vector3.ProjectOnPlane(e - pts[pts.Count - 2], e.normalized).normalized : Vector3.ProjectOnPlane(Vector3.right, e.normalized).normalized;
                WallPart(campPost, close, e, d, 1f, bt, 0.1f + piece * 0.05f, 0.3f, 19f);
                PenTorch(e, mid, close, bt, 0.2f + piece * 0.05f);
            }
        }

        /// <summary>A rail (or gate) from the post at p0 to the one at p1, pitched to the ground between them: on a slope it
        /// runs from fork to fork, not level (`len`: the model's length at scale 1).</summary>
        void RailPart(Lod part, bool close, Vector3 p0, Vector3 p1, float len, float bt, float drop)
        {
            if (part == null || part.near == null) return;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            var up = p0.normalized;
            var at0 = up * (world.BaseR + world.HeightP(p0) + rise);
            var at1 = p1.normalized * (world.BaseR + world.HeightP(p1) + rise);
            var d = at1 - at0;
            var dh = Vector3.ProjectOnPlane(d, up);
            if (dh.sqrMagnitude < 1e-6f) return;
            float pitch = Mathf.Atan2(Vector3.Dot(d, up), dh.magnitude) * Mathf.Rad2Deg;
            dh.Normalize();
            var rot = Quaternion.AngleAxis(pitch, Vector3.Cross(dh, up)) * CampFace(up, dh);   // (+pitch lifts the far end)
            Add(part.Pick(close), Matrix4x4.TRS(at0, rot, Vector3.one * (d.magnitude / len) * k));
        }

        /// <summary>One of the pen's small torches, planted just outside the post at p (away from the pen's middle), if the
        /// pen has them; its flame is added with the rest (penTorchAt).</summary>
        void PenTorch(Vector3 p, Vector3 mid, bool close, float bt, float drop)
        {
            if (!penTorchOn) return;
            var up = p.normalized;
            var o = Vector3.ProjectOnPlane(p - mid, up);
            o = o.sqrMagnitude > 1e-4f ? o.normalized : Vector3.ProjectOnPlane(Vector3.right, up).normalized;
            var at = p + o * 0.24f;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            WallPart(campTorch, close, at, o, PenTorchScale, bt, drop, 0.2f, 0f);
            if (bt > 0.8f) penTorchAt.Add(at);
        }

        /// <summary>A camp part at p, its +X along bx (spun `spin` degrees more round its up), as CampPart places them.</summary>
        void WallPart(Lod part, bool close, Vector3 p, Vector3 bx, float scale, float bt, float drop, float lean, float spin)
        {
            if (part == null || part.near == null || scale <= 0.001f) return;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            var up = p.normalized;
            var at = up * (world.BaseR + world.HeightP(p) + rise);
            if (spin != 0f) bx = Quaternion.AngleAxis(spin, up) * bx;
            Add(part.Pick(close), Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * CampFace(up, bx), Vector3.one * scale * k));
        }

        /// <summary>A torch: the post drops in, then (`lit`, built) it burns: its flame tip for EvoFire.</summary>
        void DrawTorch(Vector3 p, float bt, Vector3 camPos, bool lit, Color tint = default)
        {
            if (!CampClose(p, camPos, out bool close)) return;
            EvoPlanet.Frame(p, out var f, out var s, out _);
            CampPart(campTorch, close, p, f, s, 0f, 0f, 0f, 1f, bt, 0.1f, 0.2f);
            if (lit && bt > 0.8f)
            {
                var up = p.normalized;
                torchTips.Add(up * (world.BaseR + world.HeightP(p) + TorchTip)); torchTipC.Add(tint); torchTipS.Add(1f);
            }
        }

        bool CampClose(Vector3 centre, Vector3 camPos, out bool close)
        {
            float d2 = (centre - camPos).sqrMagnitude;
            close = d2 < (closeDist + 8f) * (closeDist + 8f);
            return d2 <= homeMaxDist * homeMaxDist;
        }

        /// <summary>Camp building `c` (CAMP_*) at `centre`, facing away from `from`, `bt` seconds into its making.</summary>
        void DrawBuilding(int c, Vector3 centre, Vector3 from, float bt, Vector3 camPos)
        {
            if (!CampClose(centre, camPos, out bool close)) return;
            CampFrame(centre, from, out var f, out var s);
            switch (c)
            {
                case SimKernel.CAMP_WINDBREAK:      // its wind side (+X) out, its stakes toward home
                    CampPart(campWindbreak, close, centre, f, s, 0f, 0f, 0f, 1f, bt, 0.15f, 0.4f);
                    break;
                case SimKernel.CAMP_RACK:           // broadside to home; strips hang as its meat store fills
                    CampPart(campRackFrame, close, centre, f, s, 0f, 0f, 90f, 1f, bt, 0.15f, 0.4f);
                    if (rackFill > 0.02f) CampPart(campRackStrips, close, centre, f, s, 0f, 0f, 90f, Mathf.Lerp(0.55f, 1f, rackFill), bt, 0.6f, 0.4f);
                    break;
                case SimKernel.CAMP_GROVE:
                    CampPart(campGroveBed, close, centre, f, s, 0f, 0f, 90f, 1f, bt, 0.1f);
                    CampPart(campSapling, close, centre, f, s, 0.1f, 1.75f, 40f, 1f, bt, 0.45f, 0.4f);
                    CampPart(campSapling, close, centre, f, s, 0.25f, -1.7f, 200f, 0.85f, bt, 0.65f, 0.4f);
                    CampPart(campStick, close, centre, f, s, -1.05f, 0.55f, 30f, 1f, bt, 0.85f);
                    break;
                case SimKernel.CAMP_PEN:
                    DrawPen(centre, f, s, close, bt);
                    break;
                case SimKernel.CAMP_WEIR:           // the trap's mouth upstream (the water runs into it), its arms in a V leading in
                    if (weirDown != Vector3.zero) { f = weirDown; s = Vector3.Cross(centre.normalized, f); }   // +X downstream: the mouth (-X) faces up
                    CampPart(campWeirTrap, close, centre, f, s, 0f, 0f, 0f, 1f, bt, 0.15f);
                    CampPart(campWeirArm, close, centre, f, s, -0.05f, 0.32f, 145f, 1f, bt, 0.4f);
                    CampPart(campWeirArm, close, centre, f, s, -0.05f, -0.32f, 215f, 1f, bt, 0.6f);
                    break;
                case SimKernel.CAMP_WORKSHOP:       // the hide's flesh side and the flakes toward home
                    CampPart(campAnvil, close, centre, f, s, 0.1f, -0.85f, 90f, 1f, bt, 0.15f);
                    CampPart(campHide, close, centre, f, s, 0.35f, 0.8f, 90f, 1f, bt, 0.45f, 0.4f);
                    break;
                case SimKernel.CAMP_MARKER:         // the skull looks out, away from home
                    CampPart(campMarker, close, centre, f, s, 0f, 0f, 270f, 1f, bt, 0.15f, 0.3f);
                    break;
                case SimKernel.CAMP_GRANARY:
                    CampPart(campGranary, close, centre, f, s, 0f, 0f, 90f, 1f, bt, 0.15f, 0.3f);
                    break;
            }
        }

        const int PenSides = 12;
        /// <summary>The pen: a ring of PenSides posts (radius SimKernel.PEN_R) with rails between, the gate on the side toward home.</summary>
        void DrawPen(Vector3 centre, Vector3 f, Vector3 s, bool close, float bt)
        {
            float R = (float)SimKernel.PEN_R;
            for (int q = 0; q < PenSides; q++)
            {
                float a0 = (15f + q * 360f / PenSides) * Mathf.Deg2Rad, a1 = (15f + (q + 1) * 360f / PenSides) * Mathf.Deg2Rad;
                float u0 = Mathf.Cos(a0) * R, v0 = Mathf.Sin(a0) * R, u1 = Mathf.Cos(a1) * R, v1 = Mathf.Sin(a1) * R;
                float run = Mathf.Atan2(v1 - v0, u1 - u0) * Mathf.Rad2Deg, len = Mathf.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0));
                CampPart(campPost, close, centre, f, s, u0, v0, q * 47f, 1f, bt, 0.1f + q * 0.07f, 0.3f);
                bool gate = q == PenSides / 2 - 1;                 // the segment straddling 180°: toward home
                var w0 = centre + f * u0 + s * v0; var w1 = centre + f * u1 + s * v1;
                RailPart(gate ? campGate : campRails, close, w0, w1, gate ? 2.02f : 2.12f, bt, 0.5f + q * 0.07f);
                if (q % 3 == 0 || gate) PenTorch(w0, centre, close, bt, 0.2f + q * 0.07f);     // every third post, and the gate's
                if (gate) PenTorch(w1, centre, close, bt, 0.25f + q * 0.07f);
            }
        }

        /// <summary>The larder from the camp's parts: the pit dug out, the lid of branches and slabs dropped over its back,
        /// and the heap of food in it growing with how full it is.</summary>
        void DrawCampLarder(Vector3 centre, float bt, Vector3 camPos, float fill)
        {
            if (!CampClose(centre, camPos, out bool close)) return;
            CampFrame(centre, homeOn ? homeP : Vector3.zero, out var f, out var s);
            float dig = Ease(bt / 1.3f);
            if (dig > 0.001f) CampPart(campLarderPit, close, centre, f, s, 0f, 0f, 90f, dig, 1e3f, 0f);
            CampPart(campLarderLid, close, centre, f, s, 0f, 0f, 90f, 1f, bt, 1.0f);
            if (fill > 0.01f) CampPart(campLarderHeap, close, centre, f, s, 0f, 0f, 90f, Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(fill)), bt, 1.3f);
        }

        void DrawMidden(Vector3 centre, Vector3 from, float size, Vector3 camPos)
        {
            if (!CampClose(centre, camPos, out bool close)) return;
            CampFrame(centre, from, out var f, out var s);
            CampPart(campMidden, close, centre, f, s, 0f, 0f, 35f, size, 1e3f, 0f);
        }

        /// <summary>A neighbouring tribe's camp: its ring (DrawSite), and its buildings round it, outside the ring.</summary>
        void DrawTribeCamp(in TribeCamp t, Vector3 camPos)
        {
            DrawSite(t.p, t.stage, camPos);
            LoadCamp();
            if (!CampReady || !CampClose(t.p, camPos, out bool close)) return;
            EvoPlanet.Frame(t.p, out var east, out var north, out _);
            float ring = 2.6f + 0.7f * Mathf.Clamp(t.stage, 0, 3) + (t.stage >= 3 ? 1.5f : 0.6f);
            var home = t.p;
            void At(float deg, float r, out Vector3 p, out Vector3 f, out Vector3 s)
            {
                float a = deg * Mathf.Deg2Rad;
                var dir = east * Mathf.Cos(a) + north * Mathf.Sin(a);
                p = home + dir * r;
                CampFrame(p, home, out f, out s);                    // f: out from their ring
            }
            Vector3 c, f2, s2;
            if ((t.mask & LarderBit) != 0)
            {
                At(40f, ring + 1.6f, out c, out f2, out s2);
                CampPart(campLarderPit, close, c, f2, s2, 0f, 0f, 90f, 1f, 1e3f, 0f);
                CampPart(campLarderLid, close, c, f2, s2, 0f, 0f, 90f, 1f, 1e3f, 0f);
                if (t.fill > 0.01f) CampPart(campLarderHeap, close, c, f2, s2, 0f, 0f, 90f, Mathf.Lerp(0.55f, 1f, t.fill), 1e3f, 0f);
            }
            if ((t.mask & (1 << SimKernel.CAMP_WINDBREAK)) != 0) { At(160f, ring + 1.2f, out c, out f2, out s2); CampPart(campWindbreak, close, c, f2, s2, 0f, 0f, 0f, 1f, 1e3f, 0f, 0.4f); }
            if ((t.mask & (1 << SimKernel.CAMP_RACK)) != 0) { At(250f, ring + 1.6f, out c, out f2, out s2); CampPart(campRackFrame, close, c, f2, s2, 0f, 0f, 90f, 1f, 1e3f, 0f, 0.4f); CampPart(campRackStrips, close, c, f2, s2, 0f, 0f, 90f, 0.8f, 1e3f, 0f, 0.4f); }
            if ((t.mask & (1 << SimKernel.CAMP_GRANARY)) != 0) { At(100f, ring + 1.4f, out c, out f2, out s2); CampPart(campGranary, close, c, f2, s2, 0f, 0f, 90f, 1f, 1e3f, 0f, 0.3f); }
            if ((t.mask & (1 << SimKernel.CAMP_WORKSHOP)) != 0) { At(330f, ring + 1.6f, out c, out f2, out s2); CampPart(campAnvil, close, c, f2, s2, 0f, -0.85f, 270f, 1f, 1e3f, 0f); CampPart(campHide, close, c, f2, s2, 0f, 0.8f, 270f, 1f, 1e3f, 0f, 0.4f); }
            if ((t.mask & (1 << SimKernel.CAMP_MARKER)) != 0) { At(300f, ring + 7f, out c, out f2, out s2); CampPart(campMarker, close, c, f2, s2, 0f, 0f, 270f, 1f, 1e3f, 0f, 0.3f); }
            if (t.midden > 0.01f) { At(205f, ring + 2.6f, out c, out f2, out s2); CampPart(campMidden, close, c, f2, s2, 0f, 0f, 35f, t.midden, 1e3f, 0f); }
        }
    }
}
