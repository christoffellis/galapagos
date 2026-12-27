using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The camp's buildings, made for each people from what they have (CampCulture, CampGear, CampHut; TRIBAL.md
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
        public struct TribeCamp { public Vector3 p; public int stage, mask, huts; public bool lit; public Vector3 fire; public float fill, midden; public CampCulture culture; }
        public const int LarderBit = 1 << 16;
        public List<TribeCamp> tribeCamps;

        /// <summary>Village life (TRIBAL.md section 11): the family huts (EvoPossession.huts; doors toward home) and seconds
        /// since each went up; the woodpile by the hearth (woodN: trees felled, 0 none).</summary>
        public readonly List<Vector3> hutP = new List<Vector3>();
        public readonly List<float> hutT = new List<float>();
        public Vector3 woodP, woodFrom; public int woodN;
        /// <summary>Which way each thing was turned by hand (EvoPossession.Town; zero: as its people would set it).</summary>
        public Vector3[] campFace; public Vector3 homeFace, hearthFace, larderFace, middenFace, woodFace; public List<Vector3> hutFace, outpostFace;
        static Vector3 FaceAt(List<Vector3> l, int q) => l != null && q < l.Count ? l[q] : Vector3.zero;
        // ---- what each people builds: their gear and huts, made (CampGear, CampHut) from their culture as it's first drawn
        /// <summary>Your people's culture (the director works it out from where they live and what they eat).</summary>
        public CampCulture culture;
        /// <summary>The style each of your buildings stands in (EvoPossession.Town), where it isn't the village's (null: it is).</summary>
        public readonly CampCulture[] campCult = new CampCulture[SimKernel.NCAMP]; public readonly List<CampCulture> hutCult = new List<CampCulture>(), outpostCult = new List<CampCulture>();
        public CampCulture nestCult, hearthCult, larderCult, middenCult, woodCult;
        static CampCulture CultAt(List<CampCulture> l, int q) => q < l.Count ? l[q] : null;
        /// <summary>How another kind's colony is built (null: as yours).</summary>
        public System.Func<EvoColonies.Colony, CampCulture> colonyCulture;
        static readonly int[] HutRoles = { 0, 1, 3, 2, 5, 0, 4, 0, 3 };       // (HutShape.Kin)
        /// <summary>The q-th hut is the long one many share.</summary>
        public static bool HutLong(int q) => HutRoles[q % HutKinds] == 1;
        /// <summary>Your huts' doorways this frame, where a fire's light shows at night (EvoFire).</summary>
        public readonly List<Vector3> doorGlow = new List<Vector3>();
        public const int HutKinds = 9;                         // how many different huts a people has
        sealed class Gear { public CampCulture c; public readonly Dictionary<string, Lod> parts = new Dictionary<string, Lod>(); public readonly Lod[] huts = new Lod[HutKinds]; }
        readonly Dictionary<int, Gear> gears = new Dictionary<int, Gear>();
        Gear gear; static CampCulture plain;
        const float campSx = -1f;                              // the parts' +x lies along Unity's -x, as the model files' came in

        void Use(CampCulture c)
        {
            c ??= plain ??= CampCulture.Of(new CampPlace { wood = 0.4f, broadleaf = 0.4f, dry = 0.3f, warmth = 0.55f, stone = 0.3f, diet = new Vector3(1, 0, 0), leaf = new Color(0.36f, 0.47f, 0.24f), body = new Color(0.7f, 0.45f, 0.3f), bodySize = 1f, seed = 1 });
            if (gear != null && gear.c == c) return;
            if (!gears.TryGetValue(c.Key, out gear)) gears[c.Key] = gear = new Gear { c = c };
        }

        Lod G(string name)
        {
            if (gear == null) Use(culture);
            if (!gear.parts.TryGetValue(name, out var l)) { var c = gear.c; gear.parts[name] = l = new Lod { make = f => CampGear.Build(name, c, f, campSx) }; }
            return l;
        }

        /// <summary>One of this people's huts: kin of one shape, no two alike.</summary>
        Lod HutOf(int q)
        {
            q %= HutKinds; var g = gear;
            return g.huts[q] ??= new Lod { make = f => CampHut.Build(g.c.shape.Kin(g.c.seed * 17 + q, HutRoles[q]), g.c, g.c.seed * 29 + q, f, campSx) };
        }

        Lod campLarderPit => G("Larder_Pit");
        Lod campLarderLid => G("Larder_Lid");
        Lod campLarderHeap => G("Larder_Heap");
        Lod campWindbreak => G("Windbreak");
        Lod campRackFrame => G("Rack_Frame");
        Lod campRackStrips => G("Rack_Strips");
        Lod campGroveBed => G("Grove_Bed");
        Lod campSapling => G("Grove_Sapling");
        Lod campStick => G("Digging_Stick");
        Lod campPost => G("Fence_Post");
        Lod campRails => G("Fence_Rails");
        Lod campGate => G("Fence_Gate");
        Lod campArch => G("Fence_Arch");
        Lod campWeirArm => G("Weir_Arm");
        Lod campWeirTrap => G("Weir_Trap");
        Lod campMidden => G("Midden");
        Lod campAnvil => G("Work_Anvil");
        Lod campHide => G("Work_HideFrame");
        Lod campMarker => G("Marker");
        Lod campGranary => G("Granary");
        Lod campTorch => G("Torch");
        Lod campWoodpile => G("Woodpile");
        Lod campCarryMeat => G("Carry_Meat");
        Lod campCarryFruit => G("Carry_Fruit");

        /// <summary>The rotation that lays a camp part on the ground at `up` with its model's +X (Blender) along `bx`.</summary>
        Quaternion CampFace(Vector3 up, Vector3 bx)
        {
            var right = campSx < 0f ? -bx : bx;
            return Quaternion.LookRotation(Vector3.Cross(right, up), up);
        }

        /// <summary>A camp's frame at `centre`: f along the ground away from `from` (or east, when it's on it), s to its side.</summary>
        /// `face`: turned by hand (EvoPossession.Town), it faces that way instead (zero: not).
        static void CampFrame(Vector3 centre, Vector3 from, out Vector3 f, out Vector3 s, Vector3 face = default)
        {
            var up = centre.normalized;
            f = face != Vector3.zero ? face : centre - from; f -= up * Vector3.Dot(f, up);
            if (f.sqrMagnitude < 1e-4f) EvoPlanet.Frame(centre, out f, out _, out _);
            f.Normalize();
            s = Vector3.Cross(up, f);
        }

        // ------------------------------------------------------------ the soft shade round each thing's foot (EvoTerritory.hlsl)
        const int SoftMax = 128;
        static readonly int SoftNId = Shader.PropertyToID("_EvoSoftN"), SoftAId = Shader.PropertyToID("_EvoSoftA"), SoftBId = Shader.PropertyToID("_EvoSoftB"), SoftBoundId = Shader.PropertyToID("_EvoSoftBound"), SoftEarthId = Shader.PropertyToID("_EvoSoftEarth");
        readonly Vector4[] softA = new Vector4[SoftMax], softB = new Vector4[SoftMax];
        int softN;

        /// <summary>A part standing on the ground with matrix `x`: its footprint (a round or a long one, from its bounds) darkens
        /// the ground, by `k`.</summary>
        void Contact(Mesh m, in Matrix4x4 x, float k)
        {
            if (m == null) return;
            float sc = x.GetColumn(1).magnitude;
            if (CampKit.Feet.TryGetValue(m, out var feet)) { foreach (var (fa, fb, fr) in feet) Soft(x.MultiplyPoint3x4(fa), x.MultiplyPoint3x4(fb), fr * sc, k); return; }
            var b = m.bounds; float ex = b.extents.x, ez = b.extents.z, w = Mathf.Min(ex, ez); bool along = ex > ez;
            if (Mathf.Max(ex, ez) * sc < 0.5f) return;
            var c = b.center; c.y = 0f; var d = (along ? Vector3.right : Vector3.forward) * Mathf.Max(0f, Mathf.Max(ex, ez) - w * 1.1f);
            Soft(x.MultiplyPoint3x4(c - d), x.MultiplyPoint3x4(c + d), w * sc * 0.85f, k);
        }

        void Soft(Vector3 p0, Vector3 p1, float r, float k)
        {
            bool mound = r < 0f; r = Mathf.Abs(r); if (softN >= SoftMax) return;
            for (int q = 0; q < softN; q++) if (((Vector3)softA[q] - p0).sqrMagnitude < 0.09f && softA[q].w >= r - 0.1f) return;       // (what stands on another thing's ground already)
            softA[softN] = new Vector4(p0.x, p0.y, p0.z, r); softB[softN++] = new Vector4(p1.x, p1.y, p1.z, mound ? 2f : Mathf.Clamp01(k));
        }

        /// <summary>The frame's footprints to the ground shader.</summary>
        void UploadContact()
        {
            Shader.SetGlobalFloat(SoftNId, softN); if (softN == 0) return;
            if (culture != null) { var e = CampKit.Mul(culture.earth, 0.57f).linear; Shader.SetGlobalVector(SoftEarthId, new Vector4(e.r * 1.5f, e.g * 1.42f, e.b * 1.34f, 1f)); }      // (as a mound's own rim comes out: CampKit's darkening low down, the shader's lightening at the rim)
            var mid = Vector3.zero; for (int q = 0; q < softN; q++) mid += (Vector3)softA[q]; mid /= softN;
            float r = 0f; for (int q = 0; q < softN; q++) r = Mathf.Max(r, Mathf.Max(((Vector3)softA[q] - mid).magnitude, ((Vector3)softB[q] - mid).magnitude) + softA[q].w + 0.7f);
            Shader.SetGlobalVector(SoftBoundId, new Vector4(mid.x, mid.y, mid.z, r)); Shader.SetGlobalVectorArray(SoftAId, softA); Shader.SetGlobalVectorArray(SoftBId, softB);
        }

        /// <summary>One part: at (u, v) metres in the frame (f, s) from `centre`, its +X turned `ang` degrees from f toward
        /// s, dropped in at `drop` seconds on the clock `bt` (scale `scale`), leaning with the slope by `lean`.</summary>
        void CampPart(Lod part, bool close, Vector3 centre, Vector3 f, Vector3 s, float u, float v, float ang, float scale, float bt, float drop, float lean = 1f, float waterR = 0f)
        {
            if (part == null || !part.Has || scale <= 0.001f) return;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            var p = centre + f * u + s * v;
            var up = p.normalized;
            var at = up * ((waterR > 0f ? waterR : world.BaseR + world.HeightP(p)) + rise);
            float a = ang * Mathf.Deg2Rad;
            var bx = f * Mathf.Cos(a) + s * Mathf.Sin(a);
            var pm = part.Pick(close); var px = Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * CampFace(up, bx), Vector3.one * scale * k);
            Add(pm, px); if (close && waterR <= 0f) Contact(pm, px, k);
        }

        /// <summary>Your camp: each building that's up, the one going up, and the midden.</summary>
        void DrawCamp(Vector3 camPos)
        {
            DecksTick(); DrawFishing(CampClose(homeP, camPos, out _)); penTorchAt.Clear(); yardSpots.Clear(); linked.gates = 0;
            var from = homeOn ? homeP : Vector3.zero;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!campOn[c] || c == campGatherC || c == draftKind) continue;
                float bt = campBuildT[c] >= 0f ? campBuildT[c] + EvoPossession.HomeHoldSecs * 0.55f : 1e3f;
                Use(campCult[c] ?? culture);
                if (walls != null && walls[c] != null && walls[c].Count >= 2) DrawWall(c, walls[c], wallClosed[c], from, bt, camPos);
                else DrawBuilding(c, campP[c], from, bt, camPos, campFace != null ? campFace[c] : default);
            }
            Use(draftKind >= 0 && draftKind < SimKernel.NCAMP ? campCult[draftKind] ?? culture : culture);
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
            Use(culture);
            if (campGatherC >= 0) DrawBuilding(campGatherC, campGatherP, from, campGatherT * 0.55f, camPos);
            Use(middenCult ?? culture);
            if (middenOn && middenSize > 0.01f) DrawMidden(middenP, from, middenSize, camPos);
            doorGlow.Clear(); BuiltTidy();
            for (int q = 0; q < hutP.Count; q++)
            {   // a family hut, its door (+X) toward home, give or take
                if (!CampClose(hutP[q], camPos, out bool hc)) continue;
                Use(CultAt(hutCult, q) ?? culture);
                CampFrame(hutP[q], from, out var hf, out var hs, FaceAt(hutFace, q));
                DrawDeck(q, hc, q < hutT.Count ? hutT[q] : 1e3f); if (Cleared(q)) continue; var own = DesignAt(q); var deck = DeckOf(q); if (own != null) DrawBuilt(q, own, hc, q < hutT.Count ? hutT[q] : 1e3f); else CampPart(HutOf(q), hc, hutP[q], hf, hs, 0f, 0f, EvoPossession.HutDoor(q), 1f, q < hutT.Count ? hutT[q] : 1e3f, 0.1f, deck != null ? 0f : 0.3f, deck != null ? world.BaseR + deck.h : 0f);
                int role = HutRoles[q % HutKinds]; bool built = q >= hutT.Count || hutT[q] > 3f;
                if (own != null) { if (built) BuiltGlow(q, own); }
                else if (role != 5 && built) { var dp = hutP[q] - hf * (role == 1 ? 3.1f : 2.5f); doorGlow.Add(dp.normalized * (world.BaseR + (deck != null ? deck.h : world.HeightP(dp)) + 0.6f)); }
                if (role != 2 && built)
                {   // what they're making in the yard beside it, where nothing else stands
                    for (int sd = 0; sd < 2; sd++)
                    {
                        float v = (q + sd) % 2 == 0 ? 2.05f : -2.05f; var yp = hutP[q] - hf * 1.75f + hs * v; if (!YardClear(yp, q) || own != null && own.Covers(HutPlace(q).inverse.MultiplyPoint3x4(yp.normalized * (world.BaseR + world.HeightP(yp))), 0.75f)) continue; yardSpots.Add(yp);
                        CampPart(G(YardParts[(q * 3 + (gear.c?.motif ?? 0)) % 4]), hc, hutP[q], hf, hs, -1.75f, v, 150f + 47f * q, 1f, q < hutT.Count ? hutT[q] : 1e3f, 1.2f, 0.9f); break;
                    }
                }
            }
            Use(culture); DrawLinks(camPos);
            Use(woodCult ?? culture);
            if (woodN > 0 && CampClose(woodP, camPos, out bool wc))
            {   // the woodpile: bigger the more trees were felled, a second stack past six
                CampFrame(woodP, woodFrom, out var wf, out var ws, woodFace);
                CampPart(campWoodpile, wc, woodP, wf, ws, 0f, 0f, 90f, Mathf.Lerp(0.6f, 1f, Mathf.Clamp01((woodN - 1) / 5f)), 1e3f, 0.1f, 0.3f);
                if (woodN > 6) CampPart(campWoodpile, wc, woodP, wf, ws, 0.05f, 1.4f, 96f, Mathf.Lerp(0.6f, 1f, Mathf.Clamp01((woodN - 7) / 5f)), 1e3f, 0.1f, 0.3f);
            }
            for (int q = 0; q < outpostP.Count; q++) { Use(CultAt(outpostCult, q) ?? culture); DrawSite(outpostP[q], 0, camPos, q < outpostT.Count ? outpostT[q] : 1e3f, face: FaceAt(outpostFace, q)); }
            Use(culture);
            torchTips.Clear(); torchTipC.Clear(); torchTipS.Clear();
            foreach (var pt in penTorchAt)
            {   // the pen's small torches (drawn with its posts): their flames
                torchTips.Add(TipOf(pt, TorchTip * PenTorchScale)); torchTipC.Add(penTorchC); torchTipS.Add(0.75f);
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
            int piece = 0; bool after = closed && segs > 0 && Gated(pts, segs - 1, Pieces(segs - 1) - 1);     // (after a gate: its post is the gate's)
            int Pieces(int s) => Mathf.Max(1, Mathf.CeilToInt((pts[(s + 1) % pts.Count] - pts[s]).magnitude / (c == SimKernel.CAMP_PEN ? 2.15f : 2.45f)));
            bool Gated(System.Collections.Generic.List<Vector3> l, int s, int i) { if (c != SimKernel.CAMP_PEN) return false; int n = Pieces(s); Vector3 a = l[s], b = l[(s + 1) % l.Count]; return closed && s == segs - 1 && i == n / 2 || PathThrough(Vector3.Lerp(a, b, i / (float)n), Vector3.Lerp(a, b, (i + 1f) / n)); }
            for (int s = 0; s < segs; s++)
            {
                Vector3 a = pts[s], b = pts[(s + 1) % pts.Count];
                float len = (b - a).magnitude;
                if (len < 0.05f) continue;
                bool pen = c == SimKernel.CAMP_PEN;
                int n = Pieces(s);
                for (int i = 0; i < n; i++, piece++)
                {
                    var p0 = Vector3.Lerp(a, b, i / (float)n); var p1 = Vector3.Lerp(a, b, (i + 1f) / n);
                    var up = p0.normalized; var dir = Vector3.ProjectOnPlane(p1 - p0, up).normalized;
                    float L = (p1 - p0).magnitude;
                    if (pen)
                    {
                        bool gate = Gated(pts, s, i); if (gate && !(closed && s == segs - 1 && i == n / 2)) linked.gates++;      // (your own path through it: a way in there too)
                        if (!gate && !after) WallPart(campPost, close, p0, dir, 1f, bt, 0.1f + piece * 0.05f, 0.3f, piece * 47f);
                        if (gate) GatePart(campGate, close, p0, p1, mid, bt, 0.4f + piece * 0.05f); else RailPart(campRails, close, p0, p1, 2.12f, bt, 0.4f + piece * 0.05f);
                        bool was = after; after = gate; if (i == 0 && !gate && !was) PenTorch(p0, mid, close, bt, 0.2f + piece * 0.05f);          // a corner (each laid post)
                        if (gate) { var aside = dir * 0.42f; PenTorch(p0 - aside, mid, close, bt, 0.25f + piece * 0.05f); PenTorch(p1 + aside, mid, close, bt, 0.3f + piece * 0.05f); }
                    }
                    else
                    {
                        if (PathThrough(p0, p1)) { linked.gates++; GatePart(campArch, close, p0, p1, mid, bt, 0.15f + piece * 0.08f); continue; }      // (a path through it: left open there)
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
                if (!after) WallPart(campPost, close, e, d, 1f, bt, 0.1f + piece * 0.05f, 0.3f, 19f);
                PenTorch(e, mid, close, bt, 0.2f + piece * 0.05f);
            }
        }

        /// <summary>A rail (or gate) from the post at p0 to the one at p1, pitched to the ground between them: on a slope it
        /// runs from fork to fork, not level (`len`: the model's length at scale 1).</summary>
        void RailPart(Lod part, bool close, Vector3 p0, Vector3 p1, float len, float bt, float drop)
        {
            if (part == null || !part.Has) return;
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

        /// <summary>A gateway from p0 to p1: upright whatever the ground does (its posts go well down), its leaf opening
        /// toward `inside`.</summary>
        void GatePart(Lod part, bool close, Vector3 p0, Vector3 p1, Vector3 inside, float bt, float drop)
        {
            if (part == null || !part.Has) return; float k = Drop(bt, drop, out float rise); if (k <= 0.001f) return;
            var up = ((p0 + p1) * 0.5f).normalized; var dh = Vector3.ProjectOnPlane(p1 - p0, up); float L = dh.magnitude; if (L < 0.1f) return; dh /= L;
            for (int turn = 0; turn < 2; turn++)
            {
                var rot = CampFace(up, dh); if (turn == 0 && Vector3.Dot(rot * Vector3.forward, inside - p0) * CampGateSide < 0f) { dh = -dh; (p0, p1) = (p1, p0); continue; }
                float h = Mathf.Lerp(world.HeightP(p0), world.HeightP(p1), 0.5f); var at = p0.normalized * (world.BaseR + h + rise); var m = Matrix4x4.TRS(at, rot, new Vector3(L / 2.02f, 1f, 1f) * k); var mesh = part.Pick(close); Add(mesh, m); if (close) Contact(mesh, m, k); break;
            }
        }
        const float CampGateSide = -1f;                               // (which way the model's leaf swings, along its z)

        /// <summary>One of the pen's small torches, planted just outside the post at p (away from the pen's middle), if the
        /// pen has them; its flame is added with the rest (penTorchAt).</summary>
        void PenTorch(Vector3 p, Vector3 mid, bool close, float bt, float drop)
        {
            if (!penTorchOn) return;
            var up = p.normalized;
            var o = Vector3.ProjectOnPlane(p - mid, up);
            o = o.sqrMagnitude > 1e-4f ? o.normalized : Vector3.ProjectOnPlane(Vector3.right, up).normalized;
            var at = p + o * 0.24f; foreach (var t in penTorchAt) if ((t - at).sqrMagnitude < 1.7f * 1.7f) return;      // (one's enough where a gate's by a corner)
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            WallPart(campTorch, close, at, o, PenTorchScale, bt, drop, 0.2f, 0f);
            if (bt > 0.8f) penTorchAt.Add(at);
        }

        /// <summary>A camp part at p, its +X along bx (spun `spin` degrees more round its up), as CampPart places them.</summary>
        void WallPart(Lod part, bool close, Vector3 p, Vector3 bx, float scale, float bt, float drop, float lean, float spin)
        {
            if (part == null || !part.Has || scale <= 0.001f) return;
            float k = Drop(bt, drop, out float rise);
            if (k <= 0.001f) return;
            var up = p.normalized;
            var at = up * (world.BaseR + world.HeightP(p) + rise);
            if (spin != 0f) bx = Quaternion.AngleAxis(spin, up) * bx;
            var pm = part.Pick(close); var px = Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * CampFace(up, bx), Vector3.one * scale * k);
            Add(pm, px); if (close) Contact(pm, px, k);
        }

        /// <summary>A torch: the post drops in, then (`lit`, built) it burns: its flame tip for EvoFire.</summary>
        void DrawTorch(Vector3 p, float bt, Vector3 camPos, bool lit, Color tint = default)
        {
            if (!CampClose(p, camPos, out bool close)) return;
            EvoPlanet.Frame(p, out var f, out var s, out _);
            float th = StandH(p, out bool over); CampPart(campTorch, close, p, f, s, 0f, 0f, 0f, 1f, bt, 0.1f, over ? 0f : 0.2f, over ? world.BaseR + th : 0f);
            if (lit && bt > 0.8f)
            {
                var up = p.normalized;
                torchTips.Add(TipOf(p, TorchTip)); torchTipC.Add(tint); torchTipS.Add(1f);
            }
        }

        static readonly string[] YardParts = { "Yard_Basket", "Yard_Mat", "Yard_Flint", "Yard_Hide" };
        /// <summary>Is there room at p for the things in hut `q`'s yard?</summary>
        bool YardClear(Vector3 p, int q)
        {
            bool Near(Vector3 o, float r) => (o - p).sqrMagnitude < r * r;
            for (int i = 0; i < hutP.Count; i++) if (i != q && Near(hutP[i], 2.9f)) return false;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!campOn[c]) continue;
                if (walls != null && walls[c] != null && walls[c].Count >= 2)
                {
                    for (int i = 0; i + (wallClosed[c] ? 0 : 1) < walls[c].Count; i++) { Vector3 a = walls[c][i], d = walls[c][(i + 1) % walls[c].Count] - a; if (Near(a + d * Mathf.Clamp01(Vector3.Dot(p - a, d) / Mathf.Max(1e-4f, d.sqrMagnitude)), 1.2f)) return false; }
                }
                else if (Near(campP[c], c == SimKernel.CAMP_PEN ? (float)SimKernel.PEN_R + 1.2f : 2.4f)) return false;
            }
            foreach (var t in torchP) if (Near(t, 1.1f)) return false;
            if (homeOn && Near(homeP, 3f) || hearthOn && Near(hearthP, 3.6f) || larderOn && Near(larderP, 2.4f) || middenOn && Near(middenP, 2.3f) || woodN > 0 && Near(woodP, 1.9f)) return false;
            return !world.SpotAt(p).wet;
        }

        /// <summary>A torch's head, leaning as its pole does.</summary>
        Vector3 TipOf(Vector3 p, float h) { var up = p.normalized; float th = StandH(p, out bool over); if (over) return up * (world.BaseR + th + h); var at = up * (world.BaseR + world.HeightP(p)); return at + world.Tilt(at, 35f, 0.2f) * up * h; }

        bool CampClose(Vector3 centre, Vector3 camPos, out bool close)
        {
            float d2 = (centre - camPos).sqrMagnitude;
            close = d2 < (closeDist + 8f) * (closeDist + 8f);
            return d2 <= homeMaxDist * homeMaxDist;
        }

        /// <summary>Camp building `c` (CAMP_*) at `centre`, facing away from `from`, `bt` seconds into its making.</summary>
        void DrawBuilding(int c, Vector3 centre, Vector3 from, float bt, Vector3 camPos, Vector3 face = default)
        {
            if (!CampClose(centre, camPos, out bool close)) return;
            CampFrame(centre, from, out var f, out var s, face);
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
                    CampPart(campGroveBed, close, centre, f, s, 0f, 0f, 90f, 1.35f, bt, 0.1f);
                    CampPart(campSapling, close, centre, f, s, 0.1f, 2.1f, 40f, 1f, bt, 0.45f, 0.4f);
                    CampPart(campSapling, close, centre, f, s, 0.25f, -2.1f, 200f, 0.85f, bt, 0.65f, 0.4f);
                    CampPart(campStick, close, centre, f, s, -1.35f, 0.6f, 30f, 1f, bt, 0.85f);
                    break;
                case SimKernel.CAMP_PEN:
                    DrawPen(centre, f, s, close, bt);
                    break;
                case SimKernel.CAMP_WEIR:           // the trap's mouth upstream (the water runs into it), its arms in a V leading in
                    if (weirDown != Vector3.zero && face == Vector3.zero) { f = weirDown; s = Vector3.Cross(centre.normalized, f); }   // +X downstream: the mouth (-X) faces up
                    // (made for water 0.4 m deep: in deeper it stands on longer stakes, as high out of the water)
                    var ws = world.SpotAt(centre); float wr = ws.wet ? ws.baseR + Mathf.Max(ws.terrain, ws.surf - 0.4f) : 0f;
                    CampPart(campWeirTrap, close, centre, f, s, 0f, 0f, 0f, 1f, bt, 0.15f, 0f, wr);
                    CampPart(campWeirArm, close, centre, f, s, -0.05f, 0.32f, 145f, 1f, bt, 0.4f, 0f, wr);
                    CampPart(campWeirArm, close, centre, f, s, -0.05f, -0.32f, 215f, 1f, bt, 0.6f, 0f, wr);
                    for (int sd = -1; sd <= 1 && wr > 0f; sd += 2)
                    {   // as many more lengths of fence as it takes to reach the bank
                        float wa = (180f - sd * 35f) * Mathf.Deg2Rad; Vector3 wd = f * Mathf.Cos(wa) + s * Mathf.Sin(wa);
                        for (int j = 1; j < 6; j++) { float du = -0.05f + Mathf.Cos(wa) * 1.95f * j, dv = 0.32f * sd + Mathf.Sin(wa) * 1.95f * j; bool inWater = world.SpotAt(centre + f * du + s * dv).wet; CampPart(campWeirArm, close, centre, f, s, du, dv, 180f - sd * 35f, 1f, bt, 0.6f + 0.2f * j, 0f, wr); if (!inWater) break; }
                    }
                    break;
                case SimKernel.CAMP_WORKSHOP:       // the hide's flesh side and the flakes toward home
                    CampPart(campAnvil, close, centre, f, s, 0.1f, -0.85f, 90f, 1f, bt, 0.15f);
                    CampPart(campHide, close, centre, f, s, 0.35f, 0.8f, 90f, 1f, bt, 0.45f, 0.4f);
                    CampPart(G("Work_Yard"), close, centre, f, s, -1.25f, 0.35f, 205f, 0.9f, bt, 0.7f, 0.9f);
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
            CampFrame(centre, homeOn ? homeP : Vector3.zero, out var f, out var s, larderFace);
            float dig = Ease(bt / 1.3f);
            if (dig > 0.001f) CampPart(campLarderPit, close, centre, f, s, 0f, 0f, 90f, dig, 1e3f, 0f);
            CampPart(campLarderLid, close, centre, f, s, 0f, 0f, 90f, 1f, bt, 1.0f);
            if (fill > 0.01f) CampPart(campLarderHeap, close, centre, f, s, 0f, 0f, 90f, Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(fill)), bt, 1.3f);
        }

        void DrawMidden(Vector3 centre, Vector3 from, float size, Vector3 camPos)
        {
            if (!CampClose(centre, camPos, out bool close)) return;
            CampFrame(centre, from, out var f, out var s, middenFace);
            CampPart(campMidden, close, centre, f, s, 0f, 0f, 35f, size, 1e3f, 0f);
        }

        /// <summary>A neighbouring tribe's camp: its ring (DrawSite), and its buildings round it, outside the ring.</summary>
        void DrawTribeCamp(in TribeCamp t, Vector3 camPos)
        {
            DrawSite(t.p, t.stage, camPos);
            if (!CampClose(t.p, camPos, out bool close)) return;
            EvoPlanet.Frame(t.p, out var east, out var north, out _);
            float ring = EvoTribes.CampRing(t.stage);
            var home = t.p;
            void At(float deg, float r, out Vector3 p, out Vector3 f, out Vector3 s)
            {
                float a = deg * Mathf.Deg2Rad;
                var dir = east * Mathf.Cos(a) + north * Mathf.Sin(a);
                p = home + dir * r;
                CampFrame(p, home, out f, out s);                    // f: out from their ring
            }
            if (t.lit)
            {   // their fire (EvoFire burns it): the plain ring of stones, whatever stage yours is at
                int hs = hearthStage, was = hearthStageWas; float at = hearthStageAt; var face = hearthFace; hearthStage = 0; hearthStageWas = 0; hearthStageAt = -1e3f; hearthFace = (t.fire - home).normalized;
                DrawHearth(t.fire, 1e3f, camPos);
                hearthStage = hs; hearthStageWas = was; hearthStageAt = at; hearthFace = face;
            }
            Vector3 c, f2, s2;
            for (int q = 0; q < t.huts; q++)
            {   // their families' huts, a wider ring round the rest, doors in
                At(EvoTribes.CampHutAt[q % EvoTribes.CampHutAt.Length], EvoTribes.CampHutR(q, ring), out c, out f2, out s2);
                if (world.SpotAt(c).wet || world.UnderRiver(c)) continue;
                CampPart(HutOf(q), close, c, f2, s2, 0f, 0f, 180f + 14f * Mathf.Sin(q * 2.7f), 1f, 1e3f, 0f, 0.3f);
            }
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
