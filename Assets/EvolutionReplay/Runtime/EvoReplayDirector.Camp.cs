using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: your camp's buildings (EvoPossession.Build) and the neighbours' camps handed to EvoNests to draw,
    /// how full the rack and the weir's trap are, the midden growing with what your tribe eats at home, and the ground
    /// levelled and cleared under it all (pads, ground cover).</summary>
    public sealed partial class EvoReplayDirector
    {
        float campFillAt, middenEatenWas = -1f, middenFood;
        Vector3 middenAt; bool middenPlaced; Vector3 middenHome;
        readonly List<EvoNests.TribeCamp> tribeCamps = new List<EvoNests.TribeCamp>();
        /// <summary>Food eaten at home before the midden shows, and how much more makes it full size.</summary>
        const float MiddenFrom = 4f, MiddenFull = 150f;

        /// <summary>Each frame, from HomeVisuals: your camp to EvoNests.</summary>
        void CampVisuals(bool homeOn, Vector3 homeU)
        {
            var n = world.nests;
            if (n == null) return;
            bool live = liveRun != null;
            StyleVisuals(n, HomeCulture(homeOn, homeU), live); n.colonyCulture = ColonyCulture;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                n.campOn[c] = live && possess.campOn[c]; n.campP[c] = possess.campAt[c]; n.campBuildT[c] = possess.CampBuildT(c);
            }
            n.torchP.Clear(); n.torchBuildT.Clear();
            if (live && possess.wallKind != EvoPossession.PlanTorch)   // (placing torches: they're all in the draft)
                for (int q = 0; q < possess.torches.Count; q++) { n.torchP.Add(possess.torches[q]); n.torchBuildT.Add(Time.realtimeSinceStartup - possess.torchMadeAt[q]); }
            bool torching = liveView && possess.Active && possess.TorchGatherT >= 0f;
            n.torchGatherT = torching ? possess.TorchGatherT : -1f; n.torchGatherP = possess.CampGatherAt;
            if (world.fire != null)
            {   // (last frame's: drawn before the fire)
                world.fire.torchTips.Clear(); world.fire.torchTips.AddRange(n.torchTips);
                world.fire.torchTints.Clear(); world.fire.torchTints.AddRange(n.torchTipC);
                world.fire.torchSizes.Clear(); world.fire.torchSizes.AddRange(n.torchTipS);
                world.fire.doorGlow.Clear(); world.fire.doorGlow.AddRange(n.doorGlow);
            }
            int penC = live ? (possess.wallKind == SimKernel.CAMP_PEN ? possess.penTorchPick : possess.penTorch) : -1;
            n.penTorchOn = penC >= 0; n.penTorchC = penC >= 0 ? EvoPossession.TorchColor(penC) : default;
            n.torchC.Clear();
            if (live && possess.wallKind != EvoPossession.PlanTorch) foreach (var ci in possess.torchColor) n.torchC.Add(EvoPossession.TorchColor(ci));
            n.draftC = draftColors; draftColors.Clear();
            foreach (var ci in possess.wallDraftColor) draftColors.Add(EvoPossession.TorchColor(ci));
            n.walls = live ? possess.walls : null; n.wallClosed = possess.wallClosed;
            if (live && possess.campOn[SimKernel.CAMP_WEIR])
            {   // the weir's trap faces upstream: which way the water runs where it stands (worked out once per spot)
                var wp = possess.campAt[SimKernel.CAMP_WEIR];
                if ((wp - weirAtSeen).sqrMagnitude > 0.01f) { weirAtSeen = wp; n.weirDown = Downstream(wp); }
            }
            else { n.weirDown = Vector3.zero; weirAtSeen = Vector3.zero; }
            n.hutP.Clear(); n.hutT.Clear();
            if (live) for (int q = 0; q < possess.huts.Count; q++)
                { n.hutP.Add(possess.huts[q]); n.hutT.Add(Time.realtimeSinceStartup - possess.hutMadeAt[q]); }
            n.campFace = live ? possess.campFace : null; n.hutFace = live ? possess.hutFace : null; n.outpostFace = live ? possess.outpostFace : null;
            n.homeFace = live ? possess.nestFace : default; n.hearthFace = live ? possess.hearthFace : default; n.larderFace = live ? possess.larderFace : default;
            n.middenFace = live ? possess.middenFace : default; n.woodFace = live ? possess.woodFace : default; possess.weirDownNow = n.weirDown;
            n.woodN = live && homeOn ? possess.felled.Count : 0;
            if (n.woodN > 0) { n.woodP = WoodKept(homeU, out n.woodFrom); possess.woodNow = n.woodP; possess.woodFromNow = n.woodFrom; if (possess.woodMoved is Vector3 wm) n.woodP = wm; }
            possess.woodUp = n.woodN > 0; possess.middenUp = n.middenOn;
            CarryingTick();
            n.outpostP.Clear(); n.outpostT.Clear();
            if (live) for (int q = 0; q < possess.outposts.Count; q++) { n.outpostP.Add(possess.outposts[q]); n.outpostT.Add(Time.realtimeSinceStartup - possess.outpostMadeAt[q]); }
            if (world.cover != null && woodSeen != possess.wallVersion)
            {   // wood cleared from round the camp: the floor there loses its logs and branches
                woodSeen = possess.wallVersion;
                bool changed = world.cover.woodFree.Count != possess.woodCleared.Count;
                world.cover.woodFree.Clear(); world.cover.woodFree.AddRange(possess.woodCleared);
                if (changed) foreach (var (p, r) in possess.woodCleared) world.cover.InvalidateNear(p, r + 2f);
            }
            bool walling = liveView && possess.Active && (possess.Walling || possess.Planning) && possess.wallKind >= 0;
            n.draftKind = walling ? possess.wallKind : -1; n.draft = possess.wallDraft; n.draftClosed = possess.wallDraftClosed;
            n.draftHoverOn = walling && wallHoverOn && (wallHoverWhy == null); n.draftHover = wallHover;
            if (n.draftHoverOn && possess.WallClosing(wallHover)) n.draftHover = possess.wallDraft[0];
            bool building = liveView && possess.Active && possess.CampGathering >= 0;
            n.campGatherC = building ? possess.CampGathering : -1; n.campGatherT = possess.CampGatherT; n.campGatherP = possess.CampGatherAt;
            Territory(homeOn, homeU);
            if (!live) { n.middenOn = false; return; }
            ref var k = ref liveRun.k;
            if (Time.realtimeSinceStartup >= campFillAt && k.storeFood.IsCreated)
            {   // twice a second: the rack's and the weir's meat stores, and what's been eaten from the stores round home
                campFillAt = Time.realtimeSinceStartup + 0.5f;
                double rack = 0, weir = 0, eaten = 0;
                for (int q = 0; q < SimKernel.NSTORE; q++)
                {
                    if (k.storeFood[q] <= 0.0 && k.storeEaten[q] <= 0.0) continue;
                    double x = k.storePos[q * 3], y = k.storePos[q * 3 + 1], z = k.storePos[q * 3 + 2];
                    if (k.storeMeat[q] != 0)
                    {
                        if (k.CampOn(SimKernel.CAMP_RACK) && k.CampDist(SimKernel.CAMP_RACK, x, y, z) < 1.6) rack += k.storeFood[q];
                        if (k.CampOn(SimKernel.CAMP_WEIR) && k.CampDist(SimKernel.CAMP_WEIR, x, y, z) < 1.6) weir += k.storeFood[q];
                    }
                    if (k.homeOn && SimPlanet.Dist3(x, y, z, k.homeX, k.homeY, k.homeZ) < 15.0) eaten += k.storeEaten[q];
                }
                n.rackFill = Mathf.Clamp01((float)rack / 20f);
                n.weirFill = Mathf.Clamp01((float)(weir / SimKernel.WEIR_MAX));
                // the midden grows by what's eaten (each store counts its own, from when it was made: count the rises)
                float e = (float)eaten;
                if (middenEatenWas >= 0f && e > middenEatenWas) middenFood += e - middenEatenWas;
                middenEatenWas = e;
            }
            if (!homeOn) { n.middenOn = false; return; }
            if (middenPlaced && (middenHome - homeU).sqrMagnitude > 4f) { middenPlaced = false; middenFood = 0f; }    // a new home: a new midden
            if (middenFood < MiddenFrom) { n.middenOn = false; return; }
            if (!middenPlaced || (!possess.middenMoved.HasValue && possess.NearHutPublic(middenAt, 0.9f))) { middenAt = MiddenSpot(homeU); middenHome = homeU; middenPlaced = true; }
            n.middenOn = true; possess.middenNow = middenAt; n.middenP = possess.middenMoved ?? middenAt; possess.middenUp = true;
            n.middenSize = Mathf.Lerp(0.45f, 1.25f, Mathf.Clamp01((middenFood - MiddenFrom) / MiddenFull));
        }

        /// <summary>Where the midden goes: ~9 m out from home, on the first of a few bearings clear of the camp.</summary>
        Vector3 MiddenSpot(Vector3 homeU)
        {
            EvoPlanet.Frame(homeU, out var east, out var north, out _);
            for (int q = 0; q < 48; q++)
            {
                float a = (200f + q * 67f) * Mathf.Deg2Rad;
                var p = homeU + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * (9f + 2.5f * (q / 12));
                if (world.SpotAt(p).wet) continue;
                bool clear = !(possess.hearthOn && (possess.hearthAt - p).magnitude < 4f) && !(possess.larderOn && (possess.larderAt - p).magnitude < 3.5f);
                for (int c = 0; c < SimKernel.NCAMP && clear; c++)
                    if (possess.campOn[c] && (possess.campAt[c] - p).magnitude < EvoPossession.CampSize[c] + 2f) clear = false;
                if (possess.NearHutPublic(p, 1.9f)) clear = false;
                foreach (var w in possess.walls)                    // (nor on a wall or fence that was drawn out)
                    for (int c = 0; w != null && c < w.Count && clear; c++)
                    {
                        Vector3 a0 = w[c], ab = w[(c + 1) % w.Count] - a0;
                        if ((a0 + ab * Mathf.Clamp01(Vector3.Dot(p - a0, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude)) - p).magnitude < 2.2f) clear = false;
                    }
                if (clear) return p;
            }
            return homeU + east * 9f;
        }

        /// <summary>The ground levelled under the camp (EvoWorld.Pads): each building's footprint (not the weir: it's in the water).</summary>
        void CampPads(List<EvoWorld.Pad> pads)
        {
            if (liveRun == null) return;
            for (int c = 0; c < SimKernel.NCAMP; c++)
                if (possess.campOn[c] && c != SimKernel.CAMP_WEIR && c != SimKernel.CAMP_MARKER && !possess.Walled(c))
                    pads.Add(new EvoWorld.Pad(possess.campAt[c], EvoPossession.CampSize[c] * (c == SimKernel.CAMP_PEN ? 0.95f : 0.9f), 2.5f));
            for (int q = 0; q < possess.huts.Count; q++) if (world.nests == null || !world.nests.Afloat(possess.huts[q])) pads.Add(new EvoWorld.Pad(possess.huts[q], HutPad(q), 2.5f));
            if (world.nests != null && world.nests.middenOn) pads.Add(new EvoWorld.Pad(world.nests.middenP, 1.3f, 2f));
        }

        /// <summary>How far out a hut's ground is level: as far as a shaped one reaches (not while a shape's being dragged).</summary>
        float HutPad(int q)
        {
            if (possess.townHeld && q == possess.shaping && q < hutPads.Count) return hutPads[q]; float r = 1.5f; var own = possess.DesignOf(q);
            if (own != null) foreach (var p in own.pieces) r = Mathf.Max(r, new Vector2(p.x, p.y).magnitude + (p.Oval ? Mathf.Max(p.w, p.d) : new Vector2(p.w, p.d).magnitude) * 0.5f + 0.1f);
            while (hutPads.Count <= q) hutPads.Add(1.5f); return hutPads[q] = Mathf.Min(r, HutDesign.Reach + 0.3f);
        }
        readonly List<float> hutPads = new List<float>();

        /// <summary>Where the felled wood is stacked: beside the hearth (across from the home side), else beside the home.</summary>
        Vector3 woodKept, woodKeptFrom, woodKeptHome; bool woodKeptOn;
        /// <summary>The woodpile stays where it was first put while nothing's set on it (WoodpileAt would shift it as huts move).</summary>
        Vector3 WoodKept(Vector3 homeU, out Vector3 from)
        {
            if (!woodKeptOn || (woodKeptHome - homeU).sqrMagnitude > 1f || possess.NearHutPublic(woodKept, 1f) || (possess.hearthOn && (possess.hearthAt - woodKept).magnitude < 2.4f && !possess.townHeld))
            { woodKept = WoodpileAt(homeU, out woodKeptFrom); woodKeptHome = homeU; woodKeptOn = true; }
            from = woodKeptFrom; return woodKept;
        }

        /// <summary>Is a point on your tribe's land (the circles the territory line is drawn from)?</summary>
        bool OnMyLand(Vector3 p)
        {
            int n = Mathf.RoundToInt(Shader.GetGlobalFloat(TerrNId));
            for (int k = 0; k < n && k < TerrMax; k++) if (terrCol[k].w < 0.5f && ((Vector3)terr[k] - p.normalized * ((Vector3)terr[k]).magnitude).magnitude < terr[k].w) return true;
            return false;
        }

        Vector3 WoodpileAt(Vector3 homeU, out Vector3 from)
        {
            // beside the hearth (either side, then behind or before it, further out), else beside the home: the first dry spot
            for (int pass = 0; pass < 2; pass++)
            {
                var c = pass == 0 && possess.hearthOn ? possess.hearthAt : homeU;
                if (pass == 1 && !possess.hearthOn) break;
                EvoNests_Frame(c, homeU, out var f, out var s);
                from = c;
                float d0 = pass == 0 && possess.hearthOn ? 3.8f : 4.6f;
                foreach (float m in WoodSides)
                    for (int ax = 0; ax < 2; ax++)
                    {
                        var p = (c + (ax == 0 ? s : f) * (d0 * m)).normalized * c.magnitude;
                        if (Dry(p, c, s) && !possess.NearHutPublic(p, 1.2f)) return p;
                    }
            }
            from = possess.hearthOn ? possess.hearthAt : homeU;
            EvoNests_Frame(from, homeU, out _, out var s0);
            return (from + s0 * 3.8f).normalized * from.magnitude;
        }

        bool Dry(Vector3 p, Vector3 c, Vector3 s)
        {
            var up = c.normalized; var t = Vector3.Cross(up, s);
            for (int q = 0; q < 5; q++)
            {   // its footprint and a margin round it
                var e = q == 0 ? p : (p + (q == 1 ? s : q == 2 ? -s : q == 3 ? t : -t) * 1.8f).normalized * c.magnitude;
                if (world.SpotAt(e).wet || world.UnderRiver(e)) return false;
            }
            return true;
        }

        static readonly float[] WoodSides = { 1f, -1f, 1.5f, -1.5f };

        static void EvoNests_Frame(Vector3 centre, Vector3 from, out Vector3 f, out Vector3 s)
        {
            var up = centre.normalized;
            f = centre - from; f -= up * Vector3.Dot(f, up);
            if (f.sqrMagnitude < 1e-4f) EvoPlanet.Frame(centre, out f, out _, out _);
            f.Normalize();
            s = Vector3.Cross(up, f);
        }

        float carryAt; int crowdN; Vector3 crowdSum;

        /// <summary>Each frame: your camp to the soundscape (the hearth, the work places, the tribe gathered near home).</summary>
        void CampSound(EvoSoundscape sc)
        {
            sc.campOn = liveRun != null && liveView && possess.Active && liveRun.k.homeOn;
            if (!sc.campOn) return;
            ref var k = ref liveRun.k;
            var homeU = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            sc.fireP = possess.hearthOn ? possess.hearthAt : homeU;
            sc.fireLit = possess.hearthOn && possess.hearthLit ? 1f : 0f;
            sc.workOn = possess.campOn[SimKernel.CAMP_WORKSHOP];
            sc.workP = sc.workOn ? possess.campAt[SimKernel.CAMP_WORKSHOP] : homeU;
            sc.crowd = crowdN; sc.crowdP = crowdN > 0 ? crowdSum / crowdN : homeU;
        }
        /// <summary>Twice a second: who is carrying food home (SimKernel.carry), to EvoCreatures to draw in their jaws.</summary>
        void CarryingTick()
        {
            if (Time.realtimeSinceStartup < carryAt || creatures == null) return;
            carryAt = Time.realtimeSinceStartup + 0.5f;
            creatures.carrying.Clear(); creatures.carryFish.Clear(); creatures.jobs.Clear(); var nests = world?.nests; if (nests != null) { nests.jobs = creatures.jobs; nests.paddlers.Clear(); }
            if (liveRun == null) return;
            ref var k = ref liveRun.k;
            if (!k.carry.IsCreated) return;
            if (nests != null)
            {   // the catch on the decks' lines: by what's in store of it
                double meat = 0; int hi = (int)k.glob[5]; if (nests.fishing.Count > 0) for (int s = 0; s < hi; s++) if (k.storeFood[s] > 0.0 && k.storeMeat[s] != 0 && k.larderOn && SimPlanet.Dist3(k.storePos[s * 3], k.storePos[s * 3 + 1], k.storePos[s * 3 + 2], k.larderX, k.larderY, k.larderZ) < 12.0) meat += k.storeFood[s];
                nests.driedFish = Mathf.Min(6, Mathf.CeilToInt((float)meat / 4f));
            }
            crowdN = 0; crowdSum = Vector3.zero;
            var gather = k.homeOn ? (possess.hearthOn ? EvoPlanet.ToSim(possess.hearthAt) : new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ)) : Vector3.zero;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j]) continue;
                int doing = k.VillagerDoing(j, out bool there);
                if (doing != SimKernel.VK_NONE && there) creatures.jobs[k.ids[j]] = doing;
                if ((doing == SimKernel.VK_FISH || doing == SimKernel.VK_LAND) && nests != null) nests.paddlers.Add((int)k.ids[j]);
                if (doing == SimKernel.VK_LAND && k.carry[j] > 0.0) creatures.carryFish.Add(k.ids[j]);
                if (k.carry[j] > 0.0) creatures.carrying[k.ids[j]] = k.genes[j * SimKernel.NG + 7] > 0.5;
                if (k.homeOn && k.homeBound[j] && SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], gather.x, gather.y, gather.z) < 14.0)
                { crowdN++; crowdSum += EvoPlanet.ToUnity(new Vector3((float)k.pos[j * 3], (float)k.pos[j * 3 + 1], (float)k.pos[j * 3 + 2])); }
            }
        }

        /// <summary>Ground cover cleared under the camp; folds what changed into `sig`.</summary>
        void CampCover(List<(Vector3, float)> cs, ref int sig)
        {
            if (liveRun == null) return;
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!possess.campOn[c] || c == SimKernel.CAMP_WEIR) continue;
                if (possess.Walled(c))
                {   // a laid wall: cleared along its line only
                    foreach (var w in possess.WallSamples(c, 1.2f)) cs.Add((w, 0.75f));
                    sig = sig * 19 + 3 + possess.wallVersion;
                    continue;
                }
                cs.Add((possess.campAt[c], EvoPossession.CampSize[c] + 0.3f));
                sig = sig * 19 + 7 + c + Mathf.RoundToInt(possess.campAt[c].x + 7f * possess.campAt[c].z);
            }
            if (world.nests != null && world.nests.middenOn) { cs.Add((world.nests.middenP, 1.4f)); sig = sig * 23 + 11; }
            foreach (var o in possess.outposts) { cs.Add((o, 2.6f)); sig = sig * 29 + 5 + Mathf.RoundToInt(o.x + 7f * o.z); }
            foreach (var h in possess.huts) { cs.Add((h, 1.9f)); sig = sig * 29 + 9 + Mathf.RoundToInt(h.x + 7f * h.z); }
            if (world.nests != null && world.nests.woodN > 0) { cs.Add((world.nests.woodP, 1.3f)); sig = sig * 31 + 2 + Mathf.RoundToInt(world.nests.woodP.x); }
        }

        // ------------------------------------------------------------ territory (EvoTerritory.hlsl)
        static readonly int TerrNId = Shader.PropertyToID("_EvoTerrN"), TerrId = Shader.PropertyToID("_EvoTerr"), TerrColId = Shader.PropertyToID("_EvoTerrCol");
        const int TerrMax = 32;
        readonly Vector4[] terr = new Vector4[TerrMax], terrCol = new Vector4[TerrMax];
        /// <summary>How far your land reaches (m) round the home (by its stage), each building, each torch; a
        /// neighbour's round its home, by how many it is.</summary>
        public const float TerrHome = 16f, TerrHomeStage = 3f, TerrBuilding = 6f, TerrTorch = 7f, TerrMarker = 24f, TerrOutpost = 14f, TerrHut = 6f;
        /// <summary>How near (m) to a neighbour's land you must be to see its border; further off it is only a smell.</summary>
        public const float TerrSeeBorder = 25f;

        /// <summary>Each frame: the tribes' land to the ground shader. Yours (once you have a home) as circles round the
        /// home and everything you built; each neighbour's round its home (drawn only as a faint smell).</summary>
        void Territory(bool homeOn, Vector3 homeU)
        {
            Shader.SetGlobalFloat("_EvoTerrInk", townView && possess.tribeColour != null ? 1f : 0f);
            int n = 0;
            if (liveRun != null && possess.Active && homeOn)
            {
                Color c = possess.tribeColour ?? (possess.journal?.current != null ? possess.journal.current.colour : Color.white);
                var lc = (Vector4)c.linear; lc.w = 0f;
                void Add(Vector3 p, float r) { if (n < TerrMax) { terr[n] = new Vector4(p.x, p.y, p.z, r); terrCol[n] = lc; n++; } }
                int st = possess.journal?.current != null ? Mathf.Clamp(possess.journal.current.stage, 0, 3) : 0;
                Add(homeU, TerrHome + TerrHomeStage * st);
                if (possess.hearthOn) Add(possess.hearthAt, 8f);
                if (possess.larderOn) Add(possess.larderAt, TerrBuilding);
                for (int b = 0; b < SimKernel.NCAMP; b++)
                    if (possess.campOn[b]) Add(possess.campAt[b], b == SimKernel.CAMP_MARKER ? TerrMarker : EvoPossession.CampSize[b] + TerrBuilding);
                foreach (var t in possess.torches) Add(t, TerrTorch);
                foreach (var o in possess.outposts) Add(o, TerrOutpost);
                foreach (var h in possess.huts) Add(h, TerrHut);
                int me = possess.Slot;
                var meU = me >= 0 ? EvoPlanet.ToUnity(new Vector3((float)liveRun.k.pos[me * 3], (float)liveRun.k.pos[me * 3 + 1], (float)liveRun.k.pos[me * 3 + 2])) : homeU;
                foreach (var tc in tribeCards)
                {
                    if (n >= TerrMax) break;
                    var col = (Vector4)tc.colour.linear;
                    col.w = (meU - tc.home).magnitude - tc.radius < TerrSeeBorder ? 0.5f : 1f;   // near enough: its border shows
                    terr[n] = new Vector4(tc.home.x, tc.home.y, tc.home.z, tc.radius); terrCol[n] = col; n++;
                }
            }
            Shader.SetGlobalFloat(TerrNId, n);
            if (n > 0) { Shader.SetGlobalVectorArray(TerrId, terr); Shader.SetGlobalVectorArray(TerrColId, terrCol); }
        }

        // ------------------------------------------------------------ village walkways (EvoGroundMemory.paths, EvoGrass.hlsl)
        int pathSig, woodSeen = -1;
        readonly List<Color> draftColors = new List<Color>();
        Vector3 weirAtSeen;

        /// <summary>Which way the water runs at pU (Unity space, along the ground; zero if it can't tell): along the nearest
        /// river within 12 m (its points run from source to mouth), else down the land's slope.</summary>
        Vector3 Downstream(Vector3 pU)
        {
            var w = liveRun?.water;
            if (w == null) return Vector3.zero;
            var s = EvoPlanet.ToSim(pU);
            double bd = 12.0; Vector3 dir = Vector3.zero;
            foreach (var r in w.rivers)
                for (int q = 0; q + 1 < r.Count; q++)
                {
                    var a = new Vector3((float)r.pts[q * 3], (float)r.pts[q * 3 + 1], (float)r.pts[q * 3 + 2]);
                    var b = new Vector3((float)r.pts[q * 3 + 3], (float)r.pts[q * 3 + 4], (float)r.pts[q * 3 + 5]);
                    var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(s - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    float d = (a + ab * t - s).magnitude;
                    if (d < bd) { bd = d; dir = ab; }
                }
            if (dir == Vector3.zero && w.G != null && w.C != null)
            {   // no river near: down the slope of the nearest cell
                int bc = -1; double cd = double.MaxValue;
                for (int c = 0; c < w.nc; c++)
                {
                    double dx = w.C[c * 3] - s.x, dy = w.C[c * 3 + 1] - s.y, dz = w.C[c * 3 + 2] - s.z, dd = dx * dx + dy * dy + dz * dz;
                    if (dd < cd) { cd = dd; bc = c; }
                }
                if (bc >= 0) dir = -new Vector3((float)w.G[bc * 3], (float)w.G[bc * 3 + 1], (float)w.G[bc * 3 + 2]);
            }
            var du = EvoPlanet.ToUnity(dir);
            var up = pU.normalized;
            du -= up * Vector3.Dot(du, up);
            return du.sqrMagnitude > 1e-8f ? du.normalized : Vector3.zero;
        }
        const int PathMax = 96, PathClearMax = 24;
        static readonly int PathNId = Shader.PropertyToID("_EvoPathN"), PathAId = Shader.PropertyToID("_EvoPathA"), PathBId = Shader.PropertyToID("_EvoPathB"),
            PathCNId = Shader.PropertyToID("_EvoPathCN"), PathCId = Shader.PropertyToID("_EvoPathC"), PathBoundId = Shader.PropertyToID("_EvoPathBound");
        readonly Vector4[] pathA = new Vector4[PathMax], pathB = new Vector4[PathMax], pathC = new Vector4[PathClearMax];

        /// <summary>One thing the walkways lead to: where, its path's half width (by how busy it is), the clearing round
        /// it (0: none), and how far out from its centre the path stops (a fence, a bed).</summary>
        struct Stop { public Vector3 p; public float w, clear, stopR; public int wall; public bool served, hut, afloat; }

        /// <summary>Walkways worn the day things go up: a clearing round the home (the nest, the hearth), round each busy
        /// spot (hearth, larder, rack, workshop, granary, marker, each torch), and a curving path to each, as wide as its
        /// use (the hearth's and the stores' broad, a torch's a footpath). Things more than 12 m out branch off the nearest
        /// stop closer to home. Paths and clearings melt into one another in the shader (a smooth union).</summary>
        void CampPaths(bool on, Vector3 homeU)
        {
            if (possess.townHeld) return;                    // (something's in hand: worn anew once it's put down)
            var m = world.cover.memory;
            var stops = new List<Stop>();
            int stage = 0;
            if (on && liveRun != null && possess.Active)
            {
                stage = possess.journal?.current != null ? Mathf.Clamp(possess.journal.current.stage, 0, 3) : 0;
                if (possess.hearthOn) stops.Add(new Stop { wall = -1, p = possess.hearthAt, w = 0.9f, clear = 2.5f });
                if (possess.larderOn) stops.Add(new Stop { wall = -1, p = possess.larderAt, w = 0.8f, clear = 1.8f });
                for (int c = 0; c < SimKernel.NCAMP; c++)
                {
                    if (!possess.campOn[c]) continue;
                    var st = new Stop { p = possess.campAt[c], wall = possess.Walled(c) ? c : -1 };
                    switch (c)
                    {
                        case SimKernel.CAMP_WINDBREAK: st.w = 0.55f; st.stopR = 1.2f; break;
                        case SimKernel.CAMP_RACK: st.w = 0.7f; st.clear = 1.7f; break;
                        case SimKernel.CAMP_GROVE: st.w = 0.65f; st.stopR = 2.2f; break;
                        case SimKernel.CAMP_PEN: st.w = 0.65f; st.stopR = (float)SimKernel.PEN_R + 0.6f; break;
                        case SimKernel.CAMP_WEIR: st.w = 0.5f; st.stopR = 1.5f; break;
                        case SimKernel.CAMP_WORKSHOP: st.w = 0.7f; st.clear = 2.1f; break;
                        case SimKernel.CAMP_MARKER: st.w = 0.45f; st.clear = 1.3f; break;
                        case SimKernel.CAMP_GRANARY: st.w = 0.8f; st.clear = 1.7f; break;
                    }
                    stops.Add(st);
                }
                foreach (var t in possess.torches) if (!world.SpotAt(t).wet) stops.Add(new Stop { wall = -1, p = t, w = 0.32f, clear = 0.75f });
                foreach (var o in possess.outposts) stops.Add(new Stop { wall = -1, p = o, w = 0.6f, clear = 2.4f });
                for (int q = 0; q < possess.huts.Count; q++)
                {   // a hut: a path to its door (on the home side, unless you turned it) and a little trodden yard before it
                    var h = possess.huts[q]; var door = possess.DoorSpot(liveRun, q);
                    bool af = world.nests != null && world.nests.Afloat(h); stops.Add(new Stop { wall = -1, p = door, w = 0.5f, clear = af ? 0f : 0.95f, hut = true, afloat = af });
                }
            }
            // your own paths, and the one being laid (a smooth curve through its points)
            var own = new List<List<Vector3>>();
            if (on && liveRun != null && possess.Active)
            {
                foreach (var l in possess.customPaths) own.Add(new List<Vector3>(l));
                if (possess.wallKind == EvoPossession.PlanPath && possess.wallDraft.Count >= 2) own.Add(new List<Vector3>(possess.wallDraft));
                foreach (var l in own)
                    for (int end = 0; end < 2; end++)
                    {   // one that ends by a hut goes on to its door, and is then the way there
                        var e = end == 0 ? l[0] : l[l.Count - 1]; int at = -1; float bd = 3.5f; for (int q = 0; q < stops.Count; q++) if (stops[q].hut && (stops[q].p - e).magnitude < bd) { bd = (stops[q].p - e).magnitude; at = q; }
                        if (at < 0) continue; var st = stops[at]; st.served = true; stops[at] = st; if (bd < 0.3f) continue; if (end == 0) l.Insert(0, st.p); else l.Add(st.p);
                    }
            }
            int sig = on ? 17 + stage + Mathf.RoundToInt(homeU.x * 3f + 7f * homeU.z) + 1013 * possess.wallVersion : 0;
            foreach (var o in own) { sig = sig * 37 + o.Count; foreach (var l in o) sig = sig * 31 + Mathf.RoundToInt(l.x * 3f + 7f * l.z); }
            foreach (var e in stops) sig = sig * 31 + Mathf.RoundToInt(e.p.x * 3f + 7f * e.p.z);
            if (sig == pathSig) return;
            pathSig = sig;
            foreach (var (a, b, w) in m.paths) world.cover.InvalidateNear((a + b) * 0.5f, (a - b).magnitude * 0.5f + w + 2f);
            foreach (var (p, r) in m.clearings) world.cover.InvalidateNear(p, r + 2f);
            m.paths.Clear(); m.clearings.Clear();
            int segs = 0, nc = 0; float reach = 0f;
            void Clear(Vector3 p, float r)
            {
                if (nc >= PathClearMax || r <= 0f) return;
                m.clearings.Add((p, r)); pathC[nc++] = new Vector4(p.x, p.y, p.z, r);
                reach = Mathf.Max(reach, (p - homeU).magnitude + r);
            }
            if (on && stops.Count > 0) Clear(homeU, 2.6f + 0.4f * stage);   // the trodden yard round the nest
            const float OwnW = 0.7f;                             // (yours first: there's only room for PathMax pieces in all)
            foreach (var o in own)
            {   // Catmull-Rom through the points: up to 4 pieces a stretch
                Vector3 P(int i) => o[Mathf.Clamp(i, 0, o.Count - 1)];
                Vector3 prev = o[0];
                for (int s = 0; s + 1 < o.Count; s++)
                {
                    int nj = Mathf.Clamp(Mathf.CeilToInt((o[s + 1] - o[s]).magnitude / 1.6f), 1, 4);
                    for (int j = 1; j <= nj; j++)
                    {
                        float t = j / (float)nj, t2 = t * t, t3 = t2 * t;
                        var pt = 0.5f * (2f * P(s) + (-P(s - 1) + P(s + 1)) * t + (2f * P(s - 1) - 5f * P(s) + 4f * P(s + 1) - P(s + 2)) * t2 + (-P(s - 1) + 3f * P(s) - 3f * P(s + 1) + P(s + 2)) * t3);
                        if (segs >= PathMax) break;
                        float w = OwnW * (0.88f + 0.24f * Mathf.PerlinNoise(pt.x * 0.5f, pt.z * 0.5f));
                        m.paths.Add((prev, pt, w));
                        pathA[segs] = new Vector4(prev.x, prev.y, prev.z, w); pathB[segs] = new Vector4(pt.x, pt.y, pt.z, 0f); segs++;
                        reach = Mathf.Max(reach, (pt - homeU).magnitude + w);
                        prev = pt;
                    }
                }
                foreach (var q in o) world.cover.InvalidateNear(q, 4f);
            }
            m.ownPaths = segs;
            // the rest share what room is left: in pieces of 2.5 m, or as much longer as it takes for all to have a way
            bool Way(int q, out Vector3 from, out float fromW, out Vector3 to)
            {
                var e = stops[q]; from = homeU; fromW = 0.9f;
                if (e.afloat)
                {   // out on the water: from the nearest hut that's nearer home
                    foreach (var o in stops) if (o.hut && (o.p - homeU).magnitude < (e.p - homeU).magnitude - 0.5f && (o.p - e.p).magnitude < (from - e.p).magnitude) { from = o.p; fromW = o.w; }
                    to = e.p; return !e.served && (to - from).magnitude >= 2f;
                }
                if ((e.p - homeU).magnitude > 12f)
                    for (int r = 0; r < q; r++)   // a far one: off the nearest stop that's closer to home
                        if ((stops[r].p - homeU).magnitude < (e.p - homeU).magnitude - 3f && (stops[r].p - e.p).magnitude < (from - e.p).magnitude)
                        { from = stops[r].p; fromW = stops[r].w; }
                to = e.p;
                if (e.wall >= 0) to = possess.WallEntry(e.wall, from);          // a laid wall: to its gate, or its nearest point
                else if (e.stopR > 0f) to = e.p + (from - e.p).normalized * e.stopR;   // to its gate or its edge, not through it
                return !e.served && (to - from).magnitude >= 2f;
            }
            static int Pieces(float len, float piece) => Mathf.Clamp(Mathf.CeilToInt(len / piece), piece > 4f ? 2 : 3, 8);
            float piece = 2.5f; for (; piece < 12f; piece += 0.5f) { int all = segs; for (int q = 0; q < stops.Count; q++) if (Way(q, out var f0, out _, out var t0)) all += Pieces((t0 - f0).magnitude, piece); if (all <= PathMax) break; }
            for (int q = 0; q < stops.Count; q++)
            {
                var e = stops[q]; Clear(e.p, e.clear); if (!Way(q, out var from, out float fromW, out var to)) continue; float len = (to - from).magnitude;
                // a meandering line: a broad bow plus a smaller S-wiggle, both fading to nothing at the ends
                float h1 = Mathf.PerlinNoise(e.p.x * 0.37f + 3.1f, e.p.z * 0.41f), h2 = Mathf.PerlinNoise(e.p.z * 0.29f, e.p.x * 0.33f + 7.7f);
                float bend = e.afloat ? 0.4f : 1f, bow = (h1 - 0.5f) * 0.45f * len * bend, wig = (h2 - 0.5f) * 0.28f * len * bend, ph = h1 * 6.283f;
                var side = Vector3.Cross(to - from, (from + to) * 0.5f).normalized;
                int n = Pieces(len, piece);
                if (segs + n > PathMax) break;
                Vector3 prev = from;
                for (int k = 1; k <= n; k++)
                {
                    float t = k / (float)n, env = Mathf.Sin(Mathf.PI * t);
                    var pt = Vector3.Lerp(from, to, t) + side * (bow * env + wig * Mathf.Sin(2f * Mathf.PI * t + ph) * env);
                    // wide near home (the shared start), narrowing to its own width, a little uneven along the way
                    float w = Mathf.Lerp(Mathf.Max(fromW, e.w) , e.w, Mathf.Sqrt(t)) * (0.88f + 0.24f * Mathf.PerlinNoise(pt.x * 0.5f, pt.z * 0.5f));
                    m.paths.Add((prev, pt, w));
                    pathA[segs] = new Vector4(prev.x, prev.y, prev.z, w); pathB[segs] = new Vector4(pt.x, pt.y, pt.z, 0f); segs++;
                    reach = Mathf.Max(reach, (pt - homeU).magnitude + w);
                    prev = pt;
                }
                world.cover.InvalidateNear((from + to) * 0.5f, len * 0.5f + Mathf.Abs(bow) + 3f);
            }
            foreach (var (p, r) in m.clearings) world.cover.InvalidateNear(p, r + 2f);
            Shader.SetGlobalFloat(PathNId, segs); Shader.SetGlobalFloat(PathCNId, nc);
            Shader.SetGlobalVector(PathBoundId, new Vector4(homeU.x, homeU.y, homeU.z, reach + 2f));
            if (segs > 0) { Shader.SetGlobalVectorArray(PathAId, pathA); Shader.SetGlobalVectorArray(PathBId, pathB); }
            if (nc > 0) Shader.SetGlobalVectorArray(PathCId, pathC);
        }

        int campClearSig;
        /// <summary>What the camp's clearings depend on (which buildings are up, and where).</summary>
        int CampClearSig()
        {
            if (liveRun == null) return 0;
            if (possess.townHeld) return campClearSig;
            int sig = (possess.hearthOn ? 1 : 0) + (possess.larderOn ? 2 : 0);
            if (possess.hearthOn) sig = sig * 31 + Mathf.RoundToInt(possess.hearthAt.x * 3f + 7f * possess.hearthAt.z);
            if (possess.larderOn) sig = sig * 31 + Mathf.RoundToInt(possess.larderAt.x * 3f + 7f * possess.larderAt.z);
            for (int c = 0; c < SimKernel.NCAMP; c++)
                if (possess.campOn[c]) sig = sig * 31 + 1 + c + Mathf.RoundToInt(possess.campAt[c].x * 3f + 7f * possess.campAt[c].z);
            foreach (var t in possess.torches) sig = sig * 31 + 13 + Mathf.RoundToInt(t.x * 3f + 7f * t.z);
            foreach (var h in possess.huts) sig = sig * 31 + 17 + Mathf.RoundToInt(h.x * 3f + 7f * h.z);
            sig = sig * 31 + possess.wallVersion;
            return sig;
        }

        /// <summary>The sim's clearings under the camp (SimRun.SetClearings: plants there die, none take root): each
        /// building's footprint, the grove only its bed (the plants round it are what it tends), not the weir.</summary>
        void CampClearings(List<(double x, double y, double z, double r)> into)
        {
            if (liveRun == null) return;
            void Add(Vector3 p, double r) { var s = EvoPlanet.ToSim(p); into.Add((s.x, s.y, s.z, r)); }
            if (possess.hearthOn) Add(possess.hearthAt, 2.2);
            if (possess.larderOn) Add(possess.larderAt, 1.8);
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!possess.campOn[c] || c == SimKernel.CAMP_WEIR) continue;
                if (possess.Walled(c)) { foreach (var w in possess.WallSamples(c, 1.5f)) Add(w, 1.0); continue; }
                Add(possess.campAt[c], c == SimKernel.CAMP_GROVE ? 1.5 : c == SimKernel.CAMP_PEN ? SimKernel.PEN_R + 0.8 : EvoPossession.CampSize[c] + 0.6);
            }
            foreach (var t in possess.torches) Add(t, 0.9);
            foreach (var o in possess.outposts) Add(o, SimRun.HOME_CLEAR * 0.8);   // (as a home clears round it, a little less)
            foreach (var f in possess.felled) Add(f, 1.0);                  // felled trees: nothing grows back there
            foreach (var h in possess.huts) Add(h, 2.0);                    // the huts and the yard round them
        }

        /// <summary>A neighbouring tribe's camp: what it has built by now (how long it's been settled, how many it is).</summary>
        EvoNests.TribeCamp TribeCampOf(EvoTribes.Tribe t, Vector3 hU, int stage, long tick)
        {
            long settled = EvoTribes.Settled(t, tick);
            int mask = EvoNests.LarderBit | EvoTribes.CampMask(t, tick);
            float midden = settled > 2000 ? Mathf.Lerp(0.45f, 1.2f, Mathf.Clamp01((settled - 2000) / 20000f)) : 0f;
            bool lit = EvoTribes.CampFire(t, tick, out var fire);
            return new EvoNests.TribeCamp { p = hU, lit = lit, fire = fire, stage = stage, mask = mask, fill = Mathf.Clamp01((float)t.food / 40f), midden = midden,
                                            huts = EvoTribes.CampHuts(t, tick), culture = TribeCulture(t, hU) };
        }
    }
}
