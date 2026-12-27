using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Draws the nests (ReplayData.nests, from the sim's nests.bin) with their eggs, built from the authored parts
    /// in Resources/EvoModels/EvoNests.glb (object-gen models/evo/nests.py):
    ///   den: a mound of dug earth with a tunnel mouth (its eggs are underground, out of sight);
    ///   mound: a heap of leaf litter with the eggs in the hollow on top;
    ///   spawning bed: a ring of pebbles on the bed of the river or lake, with clumps of jelly spawn;
    ///   tree nest: a twig cup up in the crown of the tree it was built in.
    /// Eggs take a pale version of the parent's colour (snapped to the palette). A hatched nest lies empty a while
    /// before it goes; a raided or lost one sooner.
    /// Also the player's home (live play), built from its people's own materials (CampCulture, CampGear), growing
    /// with its stage: a camp is a trampled bed ringed by a few stones; a nesting ground widens the ring; a colony adds a
    /// cairn; a settlement adds standing stones round the ring and a bigger cairn.</summary>
    public sealed partial class EvoNests
    {
        readonly ReplayData data;
        readonly EvoWorld world;
        readonly EvoParts parts;
        readonly RenderParams rp;
        /// <summary>A part's detailed mesh (close up) and its cheap one (EvoParts: "Name" and "Name_Far").</summary>
        sealed class Lod
        {
            public Mesh near, far;
            /// <summary>Made here from a people's own materials (CampGear, CampHut) when first drawn: (far) to its mesh.</summary>
            public System.Func<bool, Mesh> make;
            public bool Has => near != null || make != null;
            public Mesh Pick(bool close)
            {
                if (make == null) return close ? near : far;
                if (!close) return far != null ? far : far = make(true);
                if (near == null && budget > 0) { budget--; near = make(false); }        // (a detailed one or two a frame: no hitch as you walk up)
                return near != null ? near : far != null ? far : far = make(true);
            }
            public static int budget;
        }
        /// <summary>Detailed camp meshes made in one frame at most (stills: all at once).</summary>
        public static int nearPerFrame = 2;
        readonly Lod den, mound, spawn, cup;
        /// <summary>Within this of the camera, nests, eggs, homes and colonies use their detailed meshes.</summary>
        public float closeDist = 30f;
        readonly Dictionary<int, Mesh> eggMeshes = new Dictionary<int, Mesh>();
        readonly Dictionary<Mesh, List<Matrix4x4>> batch = new Dictionary<Mesh, List<Matrix4x4>>();
        readonly Matrix4x4[] chunk = new Matrix4x4[1023];
        public float maxDist = 150f;
        public int drawn;
        // the player's home (set each frame by EvoReplayDirector): where it is (Unity space) and its stage (EvoJournal 0..3)
        public bool homeOn; public Vector3 homeP; public int homeStage;
        /// <summary>Seconds since the player made the home (EvoPossession.HomeBuildT; -1 or long past: built). The making
        /// plays out over the first few: the bed spreads as the ground is scraped, then the stones drop into their ring one
        /// by one. A stage up widens the ring and drops in what's new (stones, the cairn, the standing stones).</summary>
        public float homeBuildT = -1f;
        int stageWas = -1; float stageAt = -100f; int stageFrom;
        /// <summary>Holding Q to make a home (EvoPossession.HomeGatherT; -1 not): seconds in, and where. Twigs and bedding
        /// are raked in to it from round about (from the side the animal faces, GatherDir) and the bed starts to form; let
        /// go too soon and they melt away; made, they lie in the new bed a while, then settle into it.</summary>
        public float gatherT = -1f; public Vector3 gatherP;
        /// <summary>The player's hearth (EvoPossession): built (where, seconds since: its stones drop in), or being built
        /// (seconds into the hold, where). Lit or not is EvoFire's.</summary>
        public bool hearthOn; public Vector3 hearthP; public float hearthBuildT = -1f;
        public float hearthGatherT = -1f; public Vector3 hearthGatherP;
        /// <summary>The player's larder (EvoPossession.Build): built (where, seconds since: its stones drop in), or being
        /// dug (seconds in, where), and how full its stores are (0..1: the heap of litter covering the food grows).</summary>
        public bool larderOn; public Vector3 larderP; public float larderBuildT = -1f;
        public float larderGatherT = -1f; public Vector3 larderGatherP; public float larderFill;
        float lastGatherT = -1f, cancelAt = -100f, cancelT; Vector3 lastGatherP, madeP;
        readonly Lod[] litter = new Lod[4];
        const int Gathered = 9;
        public const float GatherTurn = 0.8f;                  // seconds raking from one side before turning to the next

        /// <summary>The side the bedding is raked in from at `t` seconds into gathering, at `at` (a unit vector along the
        /// ground): a new side every GatherTurn, swinging round. EvoCreatures turns the animal to it.</summary>
        public static Vector3 GatherDir(Vector3 at, float t)
        {
            int n = Mathf.FloorToInt(Mathf.Max(0f, t) / GatherTurn);
            float a = n * 2.1f + 0.5f * Mathf.Sin(n * 1.7f) + 0.6f;
            EvoPlanet.Frame(at, out var east, out var north, out _);
            return east * Mathf.Cos(a) + north * Mathf.Sin(a);
        }
        public float homeMaxDist = 600f;
        // colonies of other kinds (EvoColonies, set by EvoReplayDirector): drawn with the same parts, by their stage
        public List<EvoColonies.Colony> colonies;
        /// <summary>Neighbouring tribes' camps (EvoTribes, set by the director): drawn like a colony of their size.</summary>
        public List<(Vector3 p, int stage)> tribeSites;
        Lod homeBed => G("Home_Bed"); Lod homeStone => G("Home_Stone"); Lod homeStanding => G("Home_Standing"); Lod homeCairn => G("Home_Cairn");

        public EvoNests(ReplayData data, EvoWorld world, Material mat, EvoParts parts)
        {
            this.data = data; this.world = world; this.parts = parts;
            mat.enableInstancing = true;
            rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true,
                                         worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            den = Pair("Nest_Den", EvoParts.Own); mound = Pair("Nest_Mound", EvoParts.Own);
            if (mound.Has) { var plain = CampCulture.Of(new CampPlace { seed = 3, wood = 0.5f, warmth = 0.5f, dry = 0.4f, diet = new Vector3(1, 0, 0), leaf = new Color(0.40f, 0.47f, 0.25f), body = Color.grey, bodySize = 1f }); mound = new Lod { make = f => CampGear.Build("Nest_Mound", plain, f, campSx) }; }
            spawn = Pair("Nest_Spawn", EvoParts.Own); cup = Pair("Nest_Cup", EvoParts.Own);
            EvoCampTex.Load();
            string[] lit = { "Twigs_A", "Bedding", "Twigs_B", "Down" };                     // the ground cover's (EvoGroundObjects.glb)
            for (int i = 0; i < lit.Length; i++) litter[i] = Pair(lit[i], EvoParts.Own);
        }

        /// <summary>A part's two meshes; either falls back to the other if the file has only one.</summary>
        Lod Pair(string name, Color col)
        {
            var n = PartMesh(name, col); var f = PartMesh(name + "_Far", col);
            return new Lod { near = n ?? f, far = f ?? n };
        }

        /// <summary>A part of a site at (x, z) metres from its centre, on the ground, turned by yaw and scaled.</summary>
        void AddSitePart(Lod part, bool close, Vector3 centre, Vector3 east, Vector3 north, float x, float z, float yaw, float scale, float rise = 0f)
        {
            if (scale <= 0.001f) return;
            var p = centre + east * x + north * z;
            var up = p.normalized;
            var at = up * (world.BaseR + world.HeightP(p) + rise);
            yaw += siteTurn;
            float lean = part == homeStanding ? 0.5f : 1f;           // a standing stone leans only half as much as the slope
            var pm = part.Pick(close); var px = Matrix4x4.TRS(at, world.Tilt(at, 35f, lean) * EvoPlanet.FrameRotation(at) * Quaternion.Euler(0, yaw, 0), Vector3.one * scale);
            Add(pm, px); if (close) Contact(pm, px, 1f);
        }

        float siteTurn;                                        // the site being drawn is turned by this (degrees)

        void DrawHome(Vector3 camPos)
        {
            // the gathering: going on, just made into a home, or given up
            float now = Time.realtimeSinceStartup;
            if (gatherT < 0f && lastGatherT >= 0f)
            {
                if (homeOn && homeBuildT >= 0f && homeBuildT < 0.5f) madeP = lastGatherP;
                else { cancelAt = now; cancelT = lastGatherT; }
            }
            lastGatherT = gatherT; if (gatherT >= 0f) lastGatherP = gatherP;
            if (gatherT >= 0f) Gather(gatherP, gatherT, 1f, camPos);
            else if (now - cancelAt < 0.45f) Gather(lastGatherP, cancelT, 1f - (now - cancelAt) / 0.45f, camPos);
            else if (homeOn && homeBuildT >= 0f && homeBuildT < 3.4f) Gather(madeP, 99f, 1f - Ease((homeBuildT - 2.6f) / 0.8f), camPos);
            if (homeOn)
            {
                // a stage up (in the same place) is shown going up; a new home is built from nothing (homeBuildT)
                if (stageWas >= 0 && homeStage > stageWas) { stageFrom = stageWas; stageAt = Time.realtimeSinceStartup; }
                stageWas = homeStage;
                float bt = homeBuildT >= 0f ? homeBuildT : 1e3f, su = Time.realtimeSinceStartup - stageAt;
                if (bt < su) { su = 1e3f; stageAt = -100f; }               // made anew since: the building covers it
                Use(nestCult ?? culture); DrawSite(homeP, homeStage, camPos, bt, su, stageFrom, homeFace); Use(culture);
            }
            else stageWas = -1;
            Use(hearthCult ?? culture);
            if (hearthGatherT >= 0f) DrawHearth(hearthGatherP, hearthGatherT * 0.55f, camPos);           // going up as you hold Q
            else if (hearthOn) DrawHearth(hearthP, hearthBuildT >= 0f ? hearthBuildT + EvoPossession.HomeHoldSecs * 0.55f : 1e3f, camPos);
            Use(larderCult ?? culture);
            if (larderGatherT >= 0f) DrawLarder(larderGatherP, larderGatherT * 0.55f, camPos, 0f);
            else if (larderOn) DrawLarder(larderP, larderBuildT >= 0f ? larderBuildT + EvoPossession.HomeHoldSecs * 0.55f : 1e3f, camPos, larderFill);
            Use(culture);
            DrawCamp(camPos);
            if (tribeCamps != null)
                foreach (var t in tribeCamps) { Use(t.culture ?? culture); DrawTribeCamp(t, camPos); }
            else if (tribeSites != null)
                foreach (var (p, st) in tribeSites) DrawSite(p, st, camPos);
            if (colonies != null)
                foreach (var c in colonies)
                    if (!homeOn || (c.p - homeP).sqrMagnitude > 15f * 15f)     // your own kind nesting at your home: draw it once
                    {
                        if ((c.p - camPos).sqrMagnitude > homeMaxDist * homeMaxDist) continue;
                        Use(colonyCulture?.Invoke(c) ?? culture); DrawSite(c.p, c.stage, camPos);
                    }
            Use(culture);
        }

        /// <summary>A home or a colony: a trampled bed ringed by stones, wider and fuller each stage, a cairn from a colony
        /// on, standing stones round a settlement.</summary>
        /// <summary>`bt`: seconds since the site was made (large: long built); `su`: seconds since it went up from stage
        /// `from` (large: it didn't lately).</summary>
        void DrawSite(Vector3 centre, int stage, Vector3 camPos, float bt = 1e3f, float su = 1e3f, int from = 0, Vector3 face = default)
        {
            float d2 = (centre - camPos).sqrMagnitude;
            if (d2 > homeMaxDist * homeMaxDist) return;
            bool close = d2 < (closeDist + 8f) * (closeDist + 8f);     // the whole site at once (it's up to ~6 m across)
            EvoPlanet.Frame(centre, out var east, out var north, out var upC);
            siteTurn = face != Vector3.zero ? Vector3.SignedAngle(east, Vector3.ProjectOnPlane(face, upC), upC) : 0f;
            if (siteTurn != 0f) { var tq = Quaternion.AngleAxis(siteTurn, upC); east = tq * east; north = tq * north; }
            int st = Mathf.Clamp(stage, 0, 3);
            bool up = su < 10f; int st0 = up ? Mathf.Clamp(from, 0, st) : st;
            float grow = up ? Ease(su / 1.2f) : 1f;                    // a stage up: the bed and the ring widen to the new size
            // the bed spreads as it's scraped out (EvoCreatures dig)
            float bed = Mathf.Lerp(1.1f + 0.3f * st0, 1.1f + 0.3f * st, grow) * Mathf.Lerp(BedGathered, 1f, Ease(bt / 1.8f));
            AddSitePart(homeBed, close, centre, east, north, 0f, 0f, 20f, bed);
            // the ring of stones: wider and fuller each stage; dropped in one by one round the ring as it's made, and the
            // new ones of a stage up after the ring has widened
            float ringR = Mathf.Lerp(2.6f + 0.7f * st0, 2.6f + 0.7f * st, grow);
            int stones = 5 + 3 * st, had = 5 + 3 * st0;
            for (int q = 0; q < stones; q++)
            {
                float a = (q + 0.2f * Mathf.Sin(q * 2.3f)) / stones * Mathf.PI * 2f;
                float r = ringR * (0.95f + 0.1f * Mathf.Sin(q * 1.7f));
                float k = Drop(bt, 0.25f + q * 0.35f * 5f / stones, out float rise);
                if (q >= had) { k = Mathf.Min(k, Drop(su, 0.9f + (q - had) * 0.25f, out float r2)); rise = Mathf.Max(rise, r2); }
                AddSitePart(homeStone, close, centre, east, north, Mathf.Cos(a) * r, Mathf.Sin(a) * r, q * 67f, (0.9f + 0.25f * Mathf.Sin(q * 3.1f)) * k, rise);
            }
            if (st >= 2)
            {
                float rise = 0f, k = st0 < 2 ? Drop(su, 0.5f, out rise) : 1f;
                float big = st >= 3 ? (st0 >= 3 ? 1.6f : Mathf.Lerp(1.1f, 1.6f, st0 >= 2 ? grow : 1f)) : 1.1f;
                AddSitePart(homeCairn, close, centre, east, north, 0.6f, -0.4f, 30f, big * k, rise * 0.6f);
            }
            if (st >= 3)
                for (int q = 0; q < 4; q++)
                {
                    float a = (q + 0.5f) / 4f * Mathf.PI * 2f;
                    float rise = 0f, k = st0 < 3 ? Drop(su, 1.2f + q * 0.35f, out rise) : 1f;
                    AddSitePart(homeStanding, close, centre, east, north, Mathf.Cos(a) * (ringR + 0.9f), Mathf.Sin(a) * (ringR + 0.9f), q * 90f + 15f, 1.2f * k, rise);
                }
            siteTurn = 0f;
        }

        // ------------------------------------------------------------ the hearth (CampGear)
        /// <summary>The hearth's stage (0 kept fire, 1 stone ring, 2 cooking hearth), its people's diet mix (plant eaters,
        /// hunters, scavengers) and how many live at the home: set by the director each frame.</summary>
        public int hearthStage; public Vector3 hearthDiet = new Vector3(1, 0, 0); public int hearthPop = 6;
        readonly List<(string part, float x, float y, float yaw, float scale)> hearthItems = new List<(string, float, float, float, float)>();
        readonly HashSet<string> hearthHad = new HashSet<string>();
        int hearthStageWas = -1; float hearthStageAt = -100f;

        Lod HearthPart(string name)
        {
            return G(name);
        }

        static float DietFeature(float wi)
        {   // hut_diets.feature: none below ~5%, growing in to full by ~35%, then a little bigger with the share
            float t = Mathf.Clamp01((wi - 0.05f) / 0.3f);
            return t * t * (3 - 2 * t) * (0.7f + 0.3f * wi);
        }

        const float HearthSize = 1.25f;
        static readonly int[] SeatAngles = { 90, 270, 147, 213 };     // the hut side (180) left open: the path to its door

        /// <summary>hearth.py layout(): (part, x, y, yaw deg, scale) in the model's frame (metres; the hut at -X, the
        /// hearth's back to the wind at +X), for this stage, diet mix and population.</summary>
        void HearthLayout(int stage, Vector3 diet, int pop, List<(string, float, float, float, float)> o)
        {
            o.Clear();
            float sum = Mathf.Max(1e-4f, Mathf.Max(0, diet.x) + Mathf.Max(0, diet.y) + Mathf.Max(0, diet.z));
            float fh = DietFeature(Mathf.Max(0, diet.x) / sum), fc = DietFeature(Mathf.Max(0, diet.y) / sum), fb = DietFeature(Mathf.Max(0, diet.z) / sum);
            float wood = 0.7f + 0.6f * Mathf.Clamp01(pop / 20f);
            if (stage >= 1) o.Add(("Hearth_Litter", 0, 0, 0, 1f));
            if (stage <= 0)
            {
                o.Add(("Hearth_Ash", 0, 0, 0, 0.9f)); o.Add(("Hearth_Ring", 0, 0, 0, 0.88f)); o.Add(("Hearth_Teepee", 0, 0, 0, 1.15f)); o.Add(("Hearth_Kindling", -0.2f, 0, 0, 1f));
                return;
            }
            o.Add(("Hearth_Ash", 0, 0, 0, stage == 1 ? 1f : 1.1f)); o.Add(("Hearth_Ring", 0, 0, 0, 1f)); o.Add(("Hearth_Star", 0, 0, 0, 1f));
            o.Add(stage == 1 ? ("Hearth_Woodpile", 0.55f, 1.2f, 30f, wood) : ("Hearth_Woodpile", 1.45f, 0.9f, 55f, wood));
            if (fh > 0) o.Add(stage == 2 ? ("Hearth_Quern", 0.95f, 1.9f, 25f, fh) : ("Hearth_Quern", -0.9f, 0.9f, 25f, fh));
            if (fc > 0) o.Add(stage == 2 ? ("Hearth_Bones", 0.95f, -1.9f, 40f, fc) : ("Hearth_Bones", -0.9f, -0.9f, 40f, fc));
            if (fb > 0) o.Add(stage == 2 ? ("Hearth_Shells", -0.4f, -2.15f, 0f, fb) : ("Hearth_Shells", 0.9f, -1.0f, 0f, fb));
            if (stage >= 2)
            {
                o.Add(("Hearth_Wall", 0, 0, 0, 1f)); o.Add(("Hearth_Spit", 0, 0, 0, 1f));
                if (fh > 0) o.Add(("Hearth_Slab", 0, 0, 0, fh));
                if (fc > 0) { o.Add(("Hearth_Roast", 0, 0, 0, fc)); o.Add(("Hearth_Smoker", 1.5f, -1.0f, 20f, fc)); }
                if (fb > 0) o.Add(("Hearth_Oven", -0.35f, 2.25f, 0f, fb));
                for (int i = 0; i < 1 + Mathf.Min(3, pop / 5); i++)
                {
                    float a = SeatAngles[i], r = a * Mathf.Deg2Rad;
                    o.Add(("Hearth_Seat", Mathf.Cos(r) * 1.4f, Mathf.Sin(r) * 1.4f, a + 90 + (a < 180 ? 8 : -8), 1f));
                }
            }
        }

        /// <summary>The hearth at `centre`, its open (hut) side toward `homeP`: the parts of its stage, each dropping in
        /// one after another as it's built (`bt` seconds in) or, a stage up, the new ones.</summary>
        void DrawHearth(Vector3 centre, float bt, Vector3 camPos)
        {
            float d2 = (centre - camPos).sqrMagnitude;
            if (d2 > homeMaxDist * homeMaxDist) return;
            bool close = d2 < (closeDist + 8f) * (closeDist + 8f);
            var up = centre.normalized;
            // the model's -X (the hut side) faces the home; its +X the wind (in the game's frame the model's X runs
            // the other way: x_game = -x_model, z_game = -y_model)
            var toHome = hearthFace != Vector3.zero ? -hearthFace : homeP - centre; toHome -= up * Vector3.Dot(toHome, up);
            EvoPlanet.Frame(centre, out var east, out _, out _);
            var ex = toHome.sqrMagnitude > 1e-4f ? toHome.normalized : east;    // game +x: toward the home
            var ez = Vector3.Cross(ex, up);
            var frame = Quaternion.LookRotation(ez, up);
            int stage = Mathf.Clamp(hearthStage, 0, 2);
            if (hearthStageWas >= 0 && stage > hearthStageWas) { hearthStageAt = Time.realtimeSinceStartup; hearthHad.Clear(); foreach (var it in hearthItems) hearthHad.Add(it.part); }
            if (hearthStageWas < 0 || stage < hearthStageWas) hearthHad.Clear();
            hearthStageWas = stage;
            float su = Time.realtimeSinceStartup - hearthStageAt;
            HearthLayout(stage, hearthDiet, hearthPop, hearthItems);
            int q = 0, newQ = 0;
            foreach (var (part, x, y, yaw, scale) in hearthItems)
            {
                var lod = HearthPart(part);
                if (!lod.Has) { q++; continue; }
                float k = Drop(bt, 0.15f + q * 0.12f, out float rise);
                if (su < 10f && !hearthHad.Contains(part)) { k = Mathf.Min(k, Drop(su, 0.3f + newQ * 0.2f, out float r2)); rise = Mathf.Max(rise, r2); newQ++; }
                q++;
                if (k <= 0.001f) continue;
                var p = centre + ex * (-x * HearthSize) + ez * (-y * HearthSize);
                var pu = p.normalized;
                var at = pu * (world.BaseR + world.HeightP(p) + rise);
                var rot = world.Tilt(at, 35f, 1f) * frame * Quaternion.Euler(0, -yaw, 0);
                var hm = lod.Pick(close); var hx = Matrix4x4.TRS(at, rot, Vector3.one * scale * k * HearthSize);
                Add(hm, hx); if (close && Grounded(part)) Contact(hm, hx, k);
            }
        }

        // ------------------------------------------------------------ the larder
        /// <summary>The larder at `centre`, `bt` seconds into its making, its heap of food growing with its stores (`fill` 0..1).</summary>
        void DrawLarder(Vector3 centre, float bt, Vector3 camPos, float fill)
        {
            DrawCampLarder(centre, bt, camPos, fill);
        }

        const float BedGathered = 0.45f;                       // how far the bed is formed when the gathering's done

        /// <summary>The gathering, `t` seconds in (all landed past HomeHoldSecs), faded by `fade` (1 full, 0 gone): the bed
        /// forming, and twigs and bedding that appear round about, wait a moment, then are raked in toward the middle in
        /// a low tumbling hop.</summary>
        void Gather(Vector3 centre, float t, float fade, Vector3 camPos)
        {
            if (fade <= 0.001f) return;
            float d2 = (centre - camPos).sqrMagnitude;
            if (d2 > maxDist * maxDist) return;
            bool close = d2 < (closeDist + 8f) * (closeDist + 8f);
            EvoPlanet.Frame(centre, out var east, out var north, out _);
            if (t < 50f)                                           // still gathering (or given up): the bed starts to form
                AddSitePart(homeBed, close, centre, east, north, 0f, 0f, 20f,
                            1.1f * BedGathered * Ease(t / EvoPossession.HomeHoldSecs) * fade);
            for (int i = 0; i < Gathered; i++)
            {
                var part = litter[i % litter.Length];
                if (part.near == null) continue;
                float ts = 0.15f + i * 0.18f, u = t - ts;
                if (u <= 0f) continue;
                float h1 = Hash(i, 1), h2 = Hash(i, 2), h3 = Hash(i, 3), h4 = Hash(i, 4);
                var dir = GatherDir(centre, ts);
                var side = Vector3.Cross(centre.normalized, dir).normalized;
                var from = centre + dir * (1.8f + 1.1f * h1) + side * (h2 - 0.5f) * 1.4f;
                float la = h3 * Mathf.PI * 2f, lr = 0.25f + 0.85f * h4;
                var to = centre + east * (Mathf.Cos(la) * lr) + north * (Mathf.Sin(la) * lr);
                // found (pops up where it lay), a beat, then raked in: quick, low, tumbling
                float m = Mathf.Clamp01((u - 0.2f) / 0.5f), e = m * m * (3f - 2f * m);
                var p = Vector3.Lerp(from, to, e);
                float rise = 0.35f * Mathf.Sin(Mathf.PI * m) + 0.02f;
                float sc = Mathf.Clamp01(u / 0.15f) * (1.25f + 0.3f * h2) * fade;
                var up = p.normalized;
                var at = up * (world.BaseR + world.HeightP(p) + rise);
                var rot = world.Tilt(at, 35f, 1f) * EvoPlanet.FrameRotation(at)
                        * Quaternion.Euler(28f * Mathf.Sin(Mathf.PI * m) * (h1 - 0.5f) * 2f, h3 * 360f + 220f * e, 0f);
                Add(part.Pick(close), Matrix4x4.TRS(at, rot, Vector3.one * sc));
            }
        }

        static float Hash(int i, int k)
        {
            uint x = (uint)(i * 73856093) ^ (uint)(k * 19349663) ^ 0x9e3779b9u;
            x ^= x >> 13; x *= 0x5bd1e995u; x ^= x >> 15;
            return (x & 0xffffff) / 16777216f;
        }

        static float Ease(float u) { u = Mathf.Clamp01(u); return 1f - (1f - u) * (1f - u) * (1f - u); }

        /// <summary>A part dropped in at time `at` (seconds on the clock `t`): it pops in above the ground, falls, bounces
        /// once and settles. Its scale (0 before it appears) and, through `rise`, its height above the ground (metres).</summary>
        static float Drop(float t, float at, out float rise)
        {
            const float Fall = 0.35f, Bounce = 0.22f, H = 1.8f;
            float u = t - at;
            rise = 0f;
            if (u <= 0f) return 0f;
            if (u < Fall) { float f = u / Fall; rise = H * (1f - f * f); }
            else if (u < Fall + Bounce) rise = 0.18f * Mathf.Sin((u - Fall) / Bounce * Mathf.PI);
            float pop = Mathf.Clamp01(u / 0.12f);
            float squash = u >= Fall && u < Fall + 0.1f ? 1f + 0.12f * Mathf.Sin((u - Fall) / 0.1f * Mathf.PI) : 1f;
            return pop * squash;
        }

        Mesh PartMesh(string name, Color col)
        {
            var p = parts.Get(name);
            if (p == null) return null;
            var mb = new EvoWorld.MeshBuilder { contact = 0.45f, topLift = 0.12f };   // soft-CG gradient, as ground cover
            mb.AddPart(p, Matrix4x4.identity, col, new System.Random(name.Length), 0f);
            return mb.ToMesh(name);
        }

        /// <summary>An egg (or a spawn clump) in a pale version of the parent's colour (to 1/32 steps, one mesh each),
        /// detailed close up.</summary>
        Mesh EggMesh(Color parent, bool spawnClump, bool close)
        {
            var c = Color.Lerp(parent, Color.white, spawnClump ? 0.6f : 0.45f);
            int r = Mathf.RoundToInt(c.r * 31), g = Mathf.RoundToInt(c.g * 31), b = Mathf.RoundToInt(c.b * 31);
            c = new Color(r / 31f, g / 31f, b / 31f);
            int key = (close ? 1 << 16 : 0) | (spawnClump ? 1 << 15 : 0) | r << 10 | g << 5 | b;
            if (!eggMeshes.TryGetValue(key, out var m))
            {
                string name = spawnClump ? "Spawn_Eggs" : "Egg";
                eggMeshes[key] = m = (close ? PartMesh(name, c) : null) ?? PartMesh(name + "_Far", c) ?? PartMesh(name, c);
            }
            return m;
        }

        /// <summary>What an animal carries home in its jaws (meat: a haunch; else fruit in a leaf), drawn at once (EvoCreatures).</summary>
        public void DrawCarry(bool meat, bool close, in Matrix4x4 w)
        {
            var l = meat ? campCarryMeat : campCarryFruit;
            var m = l?.Pick(close);
            if (m != null) Graphics.RenderMesh(rp, m, 0, w);
        }

        /// <summary>The hearth's pieces that stand on the ground and shade it (not the ash, the litter or what hangs over the fire).</summary>
        static bool Grounded(string part) => part == "Hearth_Ring" || part == "Hearth_Woodpile" || part == "Hearth_Quern" || part == "Hearth_Oven" || part == "Hearth_Seat";

        void Add(Mesh m, in Matrix4x4 x)
        {
            if (m == null) return;
            if (!batch.TryGetValue(m, out var l)) batch[m] = l = new List<Matrix4x4>();
            l.Add(x);
            drawn++;
        }

        /// <summary>The drawn tree crown a tree nest sits in (EvoPlants.crowns): up in it, a little off the trunk.</summary>
        bool InCrown(Vector3 p, int id, out Vector3 at)
        {
            at = default;
            float best = 2.25f; bool found = false;
            foreach (var c in world.plants.crowns)
            {
                float d = (c.p.normalized * p.magnitude - p).sqrMagnitude;
                if (d >= best) continue;
                best = d; found = true;
                var side = Vector3.Cross(c.up, (id & 1) == 0 ? Vector3.right : Vector3.forward).normalized;
                at = c.p + c.up * (c.h * 0.7f) + side * (c.r * 0.35f);
            }
            return found;
        }

        public void Draw(float tick, Vector3 camPos)
        {
            softN = 0;
            foreach (var l in batch.Values) l.Clear();
            drawn = 0; Lod.budget = nearPerFrame; Use(culture);
            if (!data.IsPlanet) { UploadContact(); return; }
            DrawHome(camPos);
            var ns = data.nests;
            float horizon = data.planet.R * 0.97f;
            for (int i = data.NestIndex(tick); i < ns.Count; i++)
            {
                var n = ns[i];
                if (n.laid > tick) break;
                int linger = n.endWhat == NestRecord.Hatched ? 400 : 200;
                if (tick > (long)n.end + linger) continue;        // (long: a standing nest's end is int.MaxValue; int overflowed and hid them all)
                float d2 = (n.p - camPos).sqrMagnitude;
                if (d2 > maxDist * maxDist) continue;
                if (d2 > 1600f && Vector3.Dot(n.p.normalized, camPos) < horizon) continue;     // round the back of the globe
                var up = n.p.normalized;
                var rot = EvoPlanet.FrameRotation(n.p) * Quaternion.Euler(0, (n.id * 137.508f) % 360f, 0);
                var at = up * (world.BaseR + world.HeightP(n.p));
                if (n.type != NestRecord.Tree) rot = world.Tilt(at) * rot;            // lies on the slope (a tree nest sits in its crown)
                bool close = d2 < closeDist * closeDist;
                int eggs = tick < n.end ? n.EggsAt(tick) : 0;
                switch (n.type)
                {
                    case NestRecord.Den:
                        Add(den.Pick(close), Matrix4x4.TRS(at, rot, Vector3.one));
                        break;
                    case NestRecord.Mound:
                    {
                        var m = Matrix4x4.TRS(at, rot, Vector3.one);
                        var mm = mound.Pick(close); Add(mm, m);
                        if (close && softN > 0 && ((Vector3)softA[0] - at).sqrMagnitude < 900f) Contact(mm, m, 1f);      // (your own camp's: one far off would stretch the bound)
                        var egg = eggs > 0 ? EggMesh(n.colour, false, close) : null;
                        for (int e = 0; e < eggs; e++)
                        {
                            float a = e * 2.4f, r = 0.075f * Mathf.Sqrt(e + 0.3f);
                            Add(egg, m * Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, 0.19f, Mathf.Sin(a) * r), Quaternion.Euler(12f * Mathf.Sin(a * 3f), 0, 12f * Mathf.Cos(a)), Vector3.one * 0.13f));
                        }
                        break;
                    }
                    case NestRecord.Spawn:
                    {
                        var m = Matrix4x4.TRS(at, rot, Vector3.one * 0.9f);
                        Add(spawn.Pick(close), m);
                        var clump = eggs > 0 ? EggMesh(n.colour, true, close) : null;
                        int clumps = (eggs + 3) / 4;
                        for (int e = 0; e < clumps; e++)
                        {
                            float a = e * 2.1f, r = clumps == 1 ? 0f : 0.15f;
                            Add(clump, m * Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, 0.01f, Mathf.Sin(a) * r), Quaternion.Euler(0, e * 70f, 0), Vector3.one));
                        }
                        break;
                    }
                    default:
                    {
                        if (!InCrown(n.p, n.id, out var top)) break;               // its tree isn't drawn here (too far)
                        var m = Matrix4x4.TRS(top, rot, Vector3.one * 0.8f);
                        Add(cup.Pick(close), m);
                        var egg = eggs > 0 ? EggMesh(n.colour, false, close) : null;
                        for (int e = 0; e < eggs; e++)
                            Add(egg, m * Matrix4x4.TRS(new Vector3(e == 0 ? -0.04f : 0.05f, 0.05f, e == 0 ? 0.01f : -0.02f), Quaternion.Euler(70f, e * 40f, 0), Vector3.one * 0.1f));
                        break;
                    }
                }
            }
            UploadContact();
            if (EvoBRG.Use)
            {   // with the plants, in EvoBRG (the same material): no draw call of their own
                var brg = EvoBRG.Current;
                foreach (var kv in batch)
                {
                    if (kv.Value.Count == 0) continue;
                    int g = brg.Group(kv.Key, rp.material, true, 1f, 1f);
                    foreach (var m in kv.Value) brg.Add(g, m);
                    EvoFrameProf.Draw(EvoFrameProf.D_NESTS, kv.Value.Count);
                }
                return;
            }
            foreach (var kv in batch)
            {
                var l = kv.Value;
                for (int s0 = 0; s0 < l.Count; s0 += chunk.Length)
                {
                    int c = Mathf.Min(chunk.Length, l.Count - s0);
                    l.CopyTo(s0, chunk, 0, c);
                    var r = rp; r.worldBounds = EvoCull.InstanceBounds(chunk, 0, c, kv.Key.bounds, 1f);
                    Graphics.RenderMeshInstanced(r, kv.Key, 0, chunk, c); EvoFrameProf.Draw(EvoFrameProf.D_NESTS, c);
                }
            }
        }
    }
}
