using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Draws every animal as its species' 3D creature with GPU instancing, and animates it:
    /// faces where it walks (holds still when standing), legs step with distance walked,
    /// wings flap in flight, swimmers bob at the surface.</summary>
    public sealed partial class EvoCreatures
    {
        sealed class Part
        {
            public PartInfo info;
            public Mesh mesh;
            public Matrix4x4[] matrices = new Matrix4x4[256];
            public Vector4[] recol = new Vector4[256];      // per instance: its own colour (EvoVertexLit _EvoRecol)
            public Vector4[] flexA = new Vector4[256], flexB = new Vector4[256];   // per instance: trunk bend / jaw (EvoFlex.hlsl)
            public int count;
            public Vector3 centre; public Mesh centreOf;   // mesh.bounds.center, read on the main thread for the pose workers
        }

        // ------------------------------------------------------------ each animal in its own colour
        // A species is built from its average genome, so every member would wear the average colour, and the whole
        // species would change colour whenever the average drifts. Instead the shader recolours each animal from the
        // colour the body was built in to the animal's own (its r, g, b genes, through the same palette rules): a hue
        // turn, saturation and brightness scaled (_EvoRecol). Its colour then only changes between generations.
        /// <summary>Each living animal's own colour genes (r, g, b) by id; filled by the director while a sim runs live.
        /// Animals not in it wear their species' colour.</summary>
        public readonly Dictionary<int, Vector3> ownColour = new Dictionary<int, Vector3>();
        /// <summary>Each living animal's own build genes (size, body_len, body_depth, fat) by id, filled with ownColour.
        /// Within the body it's drawn with (its species' or its morph's), it is drawn a little bigger or smaller, longer or
        /// shorter, deeper or broader, plumper or leaner as its own genes say (OwnBuild): no extra meshes, only its matrices.</summary>
        public readonly Dictionary<int, Vector4> ownBuild = new Dictionary<int, Vector4>();
        [Tooltip("How far an animal's own build genes stretch the body it's drawn with (0 = everyone as built)")]
        public float ownBuildAmount = 1f;

        /// <summary>This animal against the genome its body was built from: a size factor (scales the whole animal, so its
        /// legs and feet still plant) and a trunk scale (length, height, width; the trunk only, about its middle).</summary>
        void OwnBuild(int id, float[] built, out float sizeK, out Vector3 trunk)
        {
            sizeK = 1f; trunk = Vector3.one;
            if (ownBuildAmount <= 0f || built == null || !ownBuild.TryGetValue(id, out var o)) return;
            float B(int i) => i >= 0 && i < built.Length ? built[i] : 0f;
            float k = ownBuildAmount;
            if (iSize >= 0) sizeK = Mathf.Clamp(Mathf.Pow(Mathf.Max(0.3f, o.x) / Mathf.Max(0.3f, B(iSize)), 0.6f * k), 0.85f, 1.18f);   // as traits S
            float len = iBlen >= 0 ? o.y - B(iBlen) : 0f, depth = iDepth >= 0 ? o.z - B(iDepth) : 0f, fat = iFat >= 0 ? o.w - B(iFat) : 0f;
            float plump = 1f + 0.06f * k * fat;
            trunk = new Vector3(Mathf.Clamp(1f + 0.12f * k * len, 0.9f, 1.1f),
                                Mathf.Clamp((1f + 0.10f * k * depth) * plump, 0.88f, 1.14f),     // deep-chested: taller ...
                                Mathf.Clamp((1f - 0.07f * k * depth) * plump, 0.88f, 1.14f));    // ... and narrower
        }

        readonly Dictionary<int, Vector3> ownHsv = new Dictionary<int, Vector3>();          // id -> its palette main (h, s, v)
        readonly Dictionary<float[], Vector3> builtHsv = new Dictionary<float[], Vector3>(); // built genome -> its main (h, s, v)
        int iR = -1, iG = -1, iB = -1;
        MaterialPropertyBlock[] mpbs = new MaterialPropertyBlock[0];
        int[] mpbLen = new int[0];                       // the array length each block was set up with (0 = none yet)
        // per-call instance arrays sized to the call (16, 32, .. 1023): most calls draw a dozen parts, and each call's
        // arrays are copied into its block and uploaded per pass, so full 1023-long arrays cost ~50 KB a call
        static readonly int[] ArrLens = { 16, 32, 64, 128, 256, 512, 1023 };
        public static bool sizedArrays = true;           // false: every call 1023 long (as before; for profiling)
        readonly Vector4[][] recolArr = new Vector4[ArrLens.Length][], flexAArr = new Vector4[ArrLens.Length][], flexBArr = new Vector4[ArrLens.Length][];
        static readonly int RecolId = Shader.PropertyToID("_EvoRecol");

        static Vector3 MainHsv(float r, float g, float b)
        {
            var m = CreatureBuilder.MakePalette(r, g, b).main;           // linear, snapped to the world palette
            var c = new Color(Mathf.LinearToGammaSpace(m.x), Mathf.LinearToGammaSpace(m.y), Mathf.LinearToGammaSpace(m.z));
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return new Vector3(h, s, v);
        }

        /// <summary>The recolour for one animal drawn with a body built from `built` (x: hue turn, y: saturation
        /// scale, z: brightness scale, w: amount; w = 0 leaves the built colour).</summary>
        Vector4 Recolour(int id, float[] built)
        {
            if (built == null || iR < 0 || !ownColour.TryGetValue(id, out var own)) return Vector4.zero;
            if (!ownHsv.TryGetValue(id, out var a)) { a = MainHsv(own.x, own.y, own.z); ownHsv[id] = a; }
            if (!builtHsv.TryGetValue(built, out var b))
            {
                b = MainHsv(built[iR], built[iG], built[iB]);
                if (builtHsv.Count > 512) builtHsv.Clear();
                builtHsv[built] = b;
            }
            float dh = a.x - b.x; dh -= Mathf.Round(dh);
            if (Mathf.Abs(dh) < 1e-3f && Mathf.Abs(a.y - b.y) < 1e-3f && Mathf.Abs(a.z - b.z) < 1e-3f) return Vector4.zero;
            return new Vector4(dh, Mathf.Clamp(a.y / Mathf.Max(0.05f, b.y), 0.3f, 3f), Mathf.Clamp(a.z / Mathf.Max(0.05f, b.z), 0.3f, 3f), 1f);
        }

        /// <summary>Forget colours of animals no longer alive (call now and then).</summary>
        public void PruneColours() { if (ownHsv.Count > ownColour.Count * 2 + 256) ownHsv.Clear(); }

        /// <summary>One foot of a near animal, in world space: a planted foot stays put while the body walks or turns
        /// over it; a lifted one swings from where it left the ground to where it will land. The gait's phase says
        /// when each foot lifts, but the foot keeps its own swing progress (u), so a step that has begun always
        /// finishes and lands, even when the animal stops mid-stride; a planted foot stretched as far as the leg reaches
        /// snaps into a quick step of its own instead of locking the leg straight (EvoCreatures.Gait).</summary>
        struct Foot
        {
            public Vector3 plant, from, land;
            public bool init, swing, snap, fidget;
            public float u;                    // through its swing (0 lift-off .. 1 down)
            public int n;                      // the last stride whose lift-off it has taken
        }

        sealed class Pose
        {
            // half-rate animation far away (EvoCreatures.halfRateFar): last frame's parts, replayed moved along with it
            public readonly List<RecPart> rec = new List<RecPart>();
            public List<Part> recList; public Vector3 recGround; public int recFrame = -10;
            public bool recGlow; public GlowCand recGlowC;
            public float lagDt, lagTicks;      // the time skipped: the next posed frame catches up on it
            public float face, walk, lastSeen, bobPhase;
            public float gait;                 // stride cycles walked: legs plant and push the body along
            public float stepAmt;              // 0 standing .. 1 walking (eased, so legs settle when it stops)
            public float flap, swim;           // wingbeat and swim-stroke phases (faster when going faster)
            public float hop = -1f;            // 0..1 through a leap, -1 when not leaping
            public float leafOpen, rootAmt, burrowAmt, frillAmt = 0.6f;
            public float pitch, roll;          // leaning with the ground under it (eased)
            public float fidgetT = -1f, fidget = -1f; // standing still: now and then one foot lifts and settles again
            public int fidgetLeg;
            public float cycle, run;           // ground covered per stride (lengthens at speed), 0 walk .. 1 run
            public float gallop;               // 0 .. 1 flat out: a gallop or bound (four legs), a hop (a jumping biped)
            public int ikSeen = -10;           // last draw its feet were placed (stale feet are put down afresh)
            public Foot[] feet;                // near animals: where each foot is planted on the ground
            public int act;                    // what it's doing (AnimalState.act), held a little past the last flag
            public float actHold, actW, actTime, tgtAge = 99f, lean, lunge;
            public Vector3 tgt;                // what its mouth is going for (world)
            public bool hasTgt;
            // eating fruit (EvoCreatures.Eating): this frame's head moves, how the body reaches, where mouth and hand are
            public float eatAmt, eatChomp, eatRaise, eatChew, eatLunge, rear, eatShort, eatCycle;
            public Vector3 mouthW, neckW, handW;
            public bool mouthOk, handOk;
            // the player's fruit: picked at each new one (serial), how it's eaten, and the loose fruit to draw
            public int eatSerial = -1, armIdx = -1;
            public bool hasFruit, grasp, pluck;
            public EvoPlants.FruitPick fruit;
            public Mesh fruitMesh;
            public bool inkSeen, birthFx, callSeen;
            public int introSeen;
            // idle life (EvoCreatures.Idle): what it's doing with itself, and this frame's result
            public uint rng;
            public int idle, idleLast, idleOther = -1, idleSeed, scratchLeg = -1;
            public float idleT, idleDur, idleGap = -1f, idleW, idleSide, stillT, exert, breathPh, clock, wetT, scanAt, scanX, scanZ, tilt;
            public bool idleJob;                 // doing it because its job says so (JobIdle)
            public bool wasSwim, idleRear, lookPt, dusty;
            public float digEnv;                // digging a home: how far the raking forefoot is into its stroke (0..1..0)
            public float lookAmt, idleLift, idlePitch, idleRoll, idleBow, wag, tailStiff, breath, hackle, scratchW, faceAmt, leanK = 1f;
            public Vector3 lookW, faceTo, scratchLocal;
            public float idleBendA, idleBendV, idleJaw, turnBend, jaw;   // flex (EvoCreatures.Flex)
            public Matrix4x4 drawn;            // where its body was last drawn (body space -> world)
            // fights (EvoCreatures.Fight): the attack under way, its outputs; knock-backs taken
            public int fightKind, fightTgt = -1;
            public float fightW, fightT, fightDur, fightSideK = 1f;
            public float fightFwd, fightSide, fightLift, fightHop, fightPitch, fightRoll, fightTilt, fightStrike, fightShake, fightJaw,
                         fightBendA, fightBendV, swipeRaise, swipeSlash;
            public float clubRaise, clubSwing;  // a blow with a held stick or rock: wound up overhead, then brought down (0..1)
            public float flinchT, flinchK, cowerT, cower, flinchRoll, flinchPitch, flinchHead, flinchJaw, flinchLift;
            public Vector3 flinchDir, flinchOff;
            public Quaternion lookRhythm = Quaternion.identity;
        }

        readonly ReplayData data;
        readonly EvoWorld world;
        readonly Material material;
        public Material Material => material;      // the den creator's preview draws with it too
        readonly List<Part>[] parts, partsLo, partsMid;      // detailed (near), light (far), and between (hiDistance..lodDistance)

        // ---- bodies built from genes on the fly (morph as the species evolves during the replay)
        public readonly bool procedural;
        readonly CreatureForge forge;
        readonly float[][][] builtGenes;       // [species][lod] genome the current meshes were built from
        readonly int[] nearCounts, midCounts;
        readonly float[] genomeTmp;
        readonly List<CreatureForge.Result> finished = new List<CreatureForge.Result>();
        int scanStart;
        public int hiCells = 140;              // detail of close-up bodies: edges ~ creature size / hiCells (part mesher)
        public int loCells = 40;               // distant bodies
        public int midCells = 80;              // bodies between hiDistance and lodDistance (~1/3 the detailed one's tris)
        public float hiDistance = 20f;         // within this, animals use the detailed mesh; out to lodDistance the middle one
        public float morphStep = 0.02f;
        // the den studio: one animal (watchId) reports where its body is drawn (watchBody, body space -> world) and can tint
        // each of its parts on its own (partTint: an _EvoRecol value, w 0 = its own colour); exactPersonal: personal bodies
        // rebuild on any change at all (the studio's edits are small)
        public int watchId = -1;
        public Matrix4x4 watchBody; public int watchFrame = -1;
        // live play: the stick or rock the player holds (EvoPossession.held), drawn in its grasping limb (heldChain:
        // the chain slot that grips best, or any arm)
        public int heldId = -1, heldChain = -1; public EvoGroundCover.Item heldItem;
        /// <summary>Live play: animals carrying food home (SimKernel.carry), by id: true = meat (a haunch in the jaws), false =
        /// fruit (a bundle). Set by the director; drawn at the mouth while they aren't eating or biting.</summary>
        public readonly Dictionary<long, bool> carrying = new Dictionary<long, bool>();
        public readonly HashSet<long> carryFish = new HashSet<long>();       // (of those, whose load is fish)
        /// <summary>Live play: villagers at their work, by id: what they're doing (SimKernel.VK_*). Set by the director with `carrying`.</summary>
        public readonly Dictionary<long, int> jobs = new Dictionary<long, int>();
        /// <summary>Live play: the player throwing (EvoPossession.ThrowT): who, and seconds into the swing (-1: none).</summary>
        public int throwId = -1; public float throwT = -1f;
        public float heldLit;                  // the held stick burns (0..1 strength; set by the director from EvoPossession)
        public Func<PartInfo, Vector4> partTint;
        public bool exactPersonal;
        public bool studioFast;     // the den studio while you edit: the watched body rebuilds and draws only its light mesh
        public bool watchRest;      // the den studio: the watched body stands exactly as built (no IK, sway or stride)
        // the den studio's life for the watched body (null: none): it breathes, its head turns to your hand, its limbs
        // wobble on springs about their roots, it pops and shakes when remade (EvoStudioLife; the studio feeds it)
        public EvoStudioLife studioLife;
        // the den studio: each of the watched body's parts lit up (x: a warm glow, the limb under your hand; y: strain, the
        // flesh taut and flushed past what it can pay for). Sent packed in _EvoFlexB.z (EvoFlex.hlsl EvoStudioHi)
        public Func<PartInfo, Vector2> partHi;
        // each of the watched body's parts as drawn this frame, in body space (watchBody's): aligned with watchInfos, so
        // the studio's handles ride the living body, not the pose it was built in
        public Matrix4x4[] watchMats = new Matrix4x4[0];
        // the parts the watched body is drawn with right now (so the studio's handles sit on the mesh you see, not on a newer
        // shape still being built); watchVersion changes whenever that list does
        public List<PartInfo> watchInfos = new List<PartInfo>();
        public int watchVersion;
        object watchListRef; int watchSpecies = -1;
        // the watched body's detailed mesh is from older genes than its light one: keep drawing the light one until it
        // catches up (else letting go shows the body from before your edit for a moment, then jumps)
        float[] watchLoDone, watchHiDone; bool watchHiBehind;
        bool WatchLight(int species) => watchId >= 0 && species == watchSpecies && (studioFast || watchHiBehind) && partsLo[species].Count > 0;        // rebuild a species when any gene has moved this far
        public float colourStep = 0.15f;       // ... or a colour gene this far (slow: colours shouldn't flicker)
        public int maxBuilds = 4;              // builds running at once
        public bool synchronous;               // wait for builds (batch-mode stills)
        public int BuildsRunning => forge != null ? forge.Running : 0;
        /// <summary>The part designs a species is drawn with (null for runs with prepared meshes).</summary>
        public string DesignOf(int species) => forge != null && forge.designs.TryGetValue(species, out var d) ? d : null;
        public string BuildStats => forge == null ? "prepared meshes" : $"bodies built {forge.built}, last {forge.lastBuildMs:0} ms, avg {forge.avgBuildMs:0} ms, building {forge.Running}";

        /// <summary>Body slots holding a built body (either detail), and the memory of all their meshes (MB).</summary>
        public void MeshStats(out int bodies, out float mb)
        {
            bodies = 0; long bytes = 0;
            for (int s = 0; s < parts.Length; s++)
            {
                if (parts[s].Count == 0 && partsLo[s].Count == 0) continue;
                bodies++;
                foreach (var p in parts[s]) if (p.mesh != null) bytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(p.mesh);
                if (!ReferenceEquals(partsLo[s], parts[s]))
                    foreach (var p in partsLo[s]) if (p.mesh != null) bytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(p.mesh);
                if (!ReferenceEquals(partsMid[s], parts[s]))
                    foreach (var p in partsMid[s]) if (p.mesh != null) bytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(p.mesh);
            }
            mb = bytes / (1024f * 1024f);
        }
        readonly Dictionary<int, Pose> poses = new Dictionary<int, Pose>();
        RenderParams rp;

        public int highlightSpecies = -1;      // -1 = all
        public readonly int[] visibleCounts;   // per body slot (species, personal, morph): which bodies to keep built
        /// <summary>Animals of each species in view this frame, whichever body they're drawn with (the legend).</summary>
        public readonly int[] speciesCounts;
        public float turnRate = 5f;            // how fast animals turn toward where they walk (per second)
        [Tooltip("How big animals are drawn against the world (1 = the size the forge builds them)")]
        public float bodyScale = 0.5f;
        public float legSwing = 26f;           // leg swing either side of straight down (degrees)
        public float maxStridesPerSecond = 3.2f; // fast-forwarding: the gait never cycles faster than this (real time)
        int drawCount;
        float[] speciesLeg = new float[0];     // each species' longest leg (stride length comes from it)
        public static readonly long[] statDist = new long[6], statDistTris = new long[6];   // profiling: drawn animals by distance (0-15-30-45-70-120-) and their tris
        public float lodDistance = 45f;        // beyond this, animals use the light mesh
        public bool legIK = true;              // near animals bend their legs with IK: feet plant, swing in arcs, follow the ground
        public float legHideDistance = 70f;    // beyond this, legs fold away and the body settles onto the ground
        float[] speciesLegLen = new float[0];  // each species' longest leg as built (hip -> knee -> foot), for the step height
        int[] speciesPairs = new int[0];       // leg pairs (sets the gait)
        float[] speciesBodyMin = new float[0]; // how far the body's underside is above its feet (how far it settles without legs)
        float[] speciesRad = new float[0];     // a sphere round the body as built (about its origin), for view culling
        /// <summary>The body's own reach (its built sphere, without the limb-swing margin), in world units: the grass's
        /// imprint is sized from it. 0: unknown species.</summary>
        public float BodyRadius(int species) => species >= 0 && species < speciesRad.Length ? speciesRad[species] / 1.25f * bodyScale : 0f;
        [Tooltip("Skip animals the camera can't see (no pose, IK or draw); the one you watch or play is always kept")]
        public bool cullOffscreen = true;

        // ------------------------------------------------------------ personal bodies
        // Every animal is drawn with its species' average body, so when the average drifts (or the species analysis
        // regroups animals) everyone of that species changes look together. The animal you control (and the ones you're
        // choosing between) is drawn from its own genes instead: a few extra body slots after the species, built by the
        // same forge from one animal's genome (EvoPossession.Bodies). Its colour and parts stay its own.
        public const int IntroBase = 4, IntroSlots = 4;          // the game's opening (EvoReplayDirector.Intro): your ancestors
        public const int PersonalSlots = IntroBase + IntroSlots;
        /// <summary>Body slots to keep built (both detail levels) though nothing is drawn with them yet: the opening's
        /// ancestors, ready before their turn.</summary>
        public readonly HashSet<int> keepBuilt = new HashSet<int>();
        /// <summary>The opening: the animal drawn at introScale, and a burst of sparks and a ring of light round it each time
        /// introPulse changes (a new ancestor takes its place).</summary>
        [NonSerialized] public int introId = -1, introPulse;
        [NonSerialized] public float introScale = 1f;
        readonly int ns;                                   // species slots; personal ones follow, then the morphs
        public int PersonalBase => ns;
        float[][] personalGenes; int[] personalId, personalSeed, personalBase; string[] personalName;

        // ------------------------------------------------------------ morphs
        // A species drawn as one average body hides what varies inside it (a quarter of a herd on two legs, the rest on
        // four, all drawn on four). Live, EvoMorphs groups each species' members by body plan and gives each group its own
        // body: a pool of slots after the personal ones, built by the same forge from the group's average genome.
        public const int MorphSlots = 12;
        public int MorphBase => ns + PersonalSlots;
        float[][] morphGenes; int[] morphSpecies;          // the group's average genome; its species (-1: free)
        int[] morphSeed;                                     // a design seed of its own (-1: its species')

        /// <summary>Draw morph slot m (0..MorphSlots-1) as this genome (genes in data.geneNames order), a group of
        /// species `species`. A slot moved to another species drops its old body.</summary>
        public void SetMorph(int m, int species, float[] genes, int seed = -1)
        {
            if (!procedural || m < 0 || m >= MorphSlots || species < 0 || species >= ns) return;
            morphSeed[m] = seed;
            if (morphSpecies[m] != species) { DropSlot(MorphBase + m); morphSpecies[m] = species; }
            Array.Copy(genes, morphGenes[m], Mathf.Min(genes.Length, morphGenes[m].Length));
        }

        /// <summary>Free morph slot m (its group is gone, or merged back).</summary>
        public void ClearMorph(int m)
        {
            if (!procedural || m < 0 || m >= MorphSlots || morphSpecies[m] < 0) return;
            morphSpecies[m] = -1;
            DropSlot(MorphBase + m);
        }

        public bool MorphReady(int m) => procedural && m >= 0 && m < MorphSlots && morphSpecies[m] >= 0
                                         && (parts[MorphBase + m].Count > 0 || partsLo[MorphBase + m].Count > 0);

        /// <summary>The species a body slot belongs to: itself, the species a personal body is counted as, or a morph's.</summary>
        public int BaseSpecies(int slot)
        {
            if (slot < ns) return slot;
            if (slot < MorphBase) return personalBase != null ? personalBase[slot - ns] : -1;
            int m = slot - MorphBase;
            return morphSpecies != null && m < MorphSlots ? morphSpecies[m] : -1;
        }

        void DropSlot(int s)
        {
            foreach (var list in new[] { parts, partsLo, partsMid })
            {
                foreach (var old in list[s]) { EvoBRG.Current?.Forget(old.mesh); if (Application.isPlaying) UnityEngine.Object.Destroy(old.mesh); else UnityEngine.Object.DestroyImmediate(old.mesh); }
                list[s] = new List<Part>();
            }
            builtGenes[s][0] = builtGenes[s][1] = builtGenes[s][2] = null;
        }
        // custom shapes (the player's line, CreatureBlueprint) per body slot (species: their members' average; personal: the
        // animal's own), and the stamp of the shape each slot's light / detailed body was built with
        CreatureBlueprint[] slotShape; int[,] builtShape;

        /// <summary>The average custom shape of a species' members (null: none), drawn on everyone shown as the species.</summary>
        public void SetSpeciesShape(int species, CreatureBlueprint shape)
        {
            if (slotShape == null || species < 0 || species >= ns) return;
            slotShape[species] = shape;
        }

        /// <summary>Draw this animal from its own genome in personal slot p (genes in data.geneNames order).</summary>
        public void SetPersonal(int p, int animalId, float[] genes, int baseSpecies, CreatureBlueprint shape = null)
        {
            if (!procedural || p < 0 || p >= PersonalSlots) return;
            int s = ns + p;
            if (slotShape != null) slotShape[s] = shape;
            if (personalId[p] != animalId)
            {
                // someone else now: drop the old body (the species body stands in until the new one is built)
                personalId[p] = animalId;
                DropSlot(s);
            }
            personalBase[p] = baseSpecies;
            Array.Copy(genes, personalGenes[p], Mathf.Min(genes.Length, personalGenes[p].Length));
            var sp = baseSpecies >= 0 && baseSpecies < ns ? data.species[baseSpecies] : null;
            personalSeed[p] = sp != null ? sp.seed : 1;                 // its lineage's design taste
            personalName[p] = sp != null ? sp.name + " #" + animalId : "#" + animalId;
        }

        /// <summary>The den studio remade an animal (SimRun.Remake): the body it was just drawn with is its new id's. Its
        /// personal slot keeps the built body (no flash of the species' body while it rebuilds), and the new id starts a
        /// pose of its own (stride, feet, sway), worked out for the new body.</summary>
        public void RenamePersonal(int oldId, int newId)
        {
            if (personalId != null)
                for (int p = 0; p < personalId.Length; p++) if (personalId[p] == oldId) personalId[p] = newId;
            poses.Remove(oldId);
            if (watchId == oldId) watchId = newId;
        }

        public bool PersonalReady(int p) => procedural && p >= 0 && p < PersonalSlots && personalId[p] >= 0
                                            && (parts[ns + p].Count > 0 || partsLo[ns + p].Count > 0);

        /// <summary>The genome a body slot is drawn from: the species' average now, or a personal animal's own.</summary>
        bool GenomeFor(int s, float tick, float[] g)
        {
            if (s < ns) { data.GenomeAt(s, tick, g); return true; }
            if (s >= MorphBase)
            {
                int m = s - MorphBase;
                if (morphSpecies == null || morphSpecies[m] < 0) return false;
                Array.Copy(morphGenes[m], g, Mathf.Min(g.Length, morphGenes[m].Length));
                return true;
            }
            int p = s - ns;
            if (personalGenes == null || personalId[p] < 0) return false;
            Array.Copy(personalGenes[p], g, Mathf.Min(g.Length, personalGenes[p].Length));
            return true;
        }

        public EvoCreatures(ReplayData data, EvoWorld world, Material material)
        {
            this.data = data; this.world = world; this.material = material;
            ns = data.species.Count;
            int total = ns + PersonalSlots + MorphSlots;
            parts = new List<Part>[total];
            partsLo = new List<Part>[total]; partsMid = new List<Part>[total];
            for (int i = 0; i < total; i++) { parts[i] = new List<Part>(); partsLo[i] = new List<Part>(); partsMid[i] = new List<Part>(); }
            visibleCounts = new int[total];
            speciesCounts = new int[ns];
            nearCounts = new int[total]; midCounts = new int[total];
            InitTraits();
            procedural = data.HasGenomes;
            if (procedural)
            {
                forge = new CreatureForge();
                builtGenes = new float[total][][];
                for (int i = 0; i < builtGenes.Length; i++) builtGenes[i] = new float[3][];
                genomeTmp = new float[data.geneNames.Count];
                personalGenes = new float[PersonalSlots][]; personalId = new int[PersonalSlots]; personalSeed = new int[PersonalSlots]; personalName = new string[PersonalSlots];
                personalBase = new int[PersonalSlots];
                morphGenes = new float[MorphSlots][]; morphSpecies = new int[MorphSlots]; morphSeed = new int[MorphSlots];
                for (int m = 0; m < MorphSlots; m++) { morphGenes[m] = new float[data.geneNames.Count]; morphSpecies[m] = -1; morphSeed[m] = -1; }
                slotShape = new CreatureBlueprint[total]; builtShape = new int[total, 3];
                for (int p = 0; p < PersonalSlots; p++) { personalGenes[p] = new float[data.geneNames.Count]; personalId[p] = -1; personalBase[p] = -1; }
            }
            else
            foreach (var sp in data.species)
            {
                parts[sp.index] = LoadParts(sp.meshFile, sp.parts, sp.name);
                var lo = LoadParts(sp.meshFileLo, sp.partsLo, sp.name + " lo");
                partsLo[sp.index] = lo.Count > 0 ? lo : parts[sp.index];   // older runs: no light mesh
                partsMid[sp.index] = parts[sp.index];                      // (recorded runs have two levels)
            }
            rp = new RenderParams(material)
            {
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 100000f),
            };
        }

        static List<Part> LoadParts(string file, List<PartInfo> infos, string name)
        {
            var list = new List<Part>();
            if (file == null || !File.Exists(file)) return list;
            byte[] bytes = File.ReadAllBytes(file);
            int k = 0;
            foreach (var p in infos)
                list.Add(new Part { info = p, mesh = BuildMesh(bytes, p, $"{name} {p.kind} {k++}") });
            return list;
        }

        static Mesh BuildMesh(byte[] b, PartInfo p, string name)
        {
            int nv = p.nv, nt = p.nt;
            var v = new Vector3[nv]; var n = new Vector3[nv]; var c = new Color32[nv];
            for (int i = 0; i < nv; i++)
            {
                int o = p.oPos + 12 * i;
                v[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                o = p.oNrm + 4 * i;
                n[i] = new Vector3((sbyte)b[o], (sbyte)b[o + 1], (sbyte)b[o + 2]) / 127f;
                o = p.oCol + 4 * i;
                c[i] = new Color32(b[o], b[o + 1], b[o + 2], b[o + 3]);   // rgb = sRGB albedo, a = glow
            }
            var t = new int[nt * 3];
            Buffer.BlockCopy(b, p.oIdx, t, 0, nt * 12);
            var m = new Mesh { name = name, indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        Pose PoseFor(in AnimalState a, float now)
        {
            if (!poses.TryGetValue(a.id, out var p))
            {
                p = new Pose { face = a.moveHeading, walk = (a.id * 1.37f) % 6.28f, bobPhase = (a.id * 0.71f) % 6.28f,
                               rng = ((uint)a.id * 2654435761u) | 1u, breathPh = (a.id * 1.91f) % 6.28f };
                poses[a.id] = p;
            }
            p.lastSeen = now;
            return p;
        }

        /// <summary>Update poses (dtTicks = sim ticks advanced this frame, dt = real seconds) and draw.</summary>
        public void Draw(List<AnimalState> animals, Vector3 cameraTarget, float tick, float dtTicks, float dt, Camera cam, bool submit = true)
        {
            long fp = EvoFrameProf.Now;
            float now = Time.realtimeSinceStartup;
            if (procedural) UpdateShapes(tick);
            BeginIdleFrame();
            BeginVoices(cam, tick, dtTicks, submit);
            Array.Clear(visibleCounts, 0, visibleCounts.Length);
            Array.Clear(speciesCounts, 0, speciesCounts.Length);
            Array.Clear(nearCounts, 0, nearCounts.Length); Array.Clear(midCounts, 0, midCounts.Length);
            foreach (var list in parts) foreach (var p in list) p.count = 0;
            foreach (var list in partsLo) foreach (var p in list) p.count = 0;
            foreach (var list in partsMid) foreach (var p in list) p.count = 0;
            drawNo++;
            float cx = cameraTarget.x, cz = cameraTarget.z;
            Vector3 camPos = cam != null ? cam.transform.position : cameraTarget;
            float lod2 = lodDistance * lodDistance, hi2 = hiDistance * hiDistance, quarter2 = quarterDistance * quarterDistance;
            var up = Vector3.up;

            // per-species genome right now (for things the replay doesn't record per animal: floating, gliding...)
            for (int sp = 0; sp < spGenes.Length; sp++)
                if (visibleCounts.Length > sp) SpeciesTraits(sp, tick);
            float lightFlat = Mathf.Max(0f, Mathf.Sin(tick / EvoLighting.DayTicks * Mathf.PI * 2f));
            moundCount = 0;
            // each species' longest leg: one full stride (both swings) covers ~4 x leg x sin(swing)
            if (speciesLeg.Length != parts.Length)
            {
                speciesLeg = new float[parts.Length]; speciesLegLen = new float[parts.Length];
                speciesPairs = new int[parts.Length]; speciesBodyMin = new float[parts.Length];
                speciesRad = new float[parts.Length];
                speciesTop = new float[parts.Length];
            }
            for (int sp = 0; sp < parts.Length; sp++)
            {
                float L = 0f, LL = 0f, bmin = 0f, rad = 0.5f; int legs = 0;
                var pl = parts[sp].Count > 0 && !WatchLight(sp) ? parts[sp] : partsLo[sp];
                foreach (var p in pl)
                {
                    var pb = p.mesh.bounds;
                    rad = Mathf.Max(rad, pb.center.magnitude + pb.extents.magnitude);
                    if (p.info.kind == "body") bmin = p.mesh.bounds.min.y;
                    if (p.info.kind != "leg") continue;
                    legs++;
                    L = Mathf.Max(L, p.info.length);
                    LL = Mathf.Max(LL, p.info.ik ? (p.info.knee - p.info.pivot).magnitude + (p.info.foot - p.info.knee).magnitude : p.info.length);
                }
                speciesLeg[sp] = L; speciesLegLen[sp] = LL; speciesPairs[sp] = (legs + 1) / 2;
                speciesBodyMin[sp] = legs > 0 ? Mathf.Max(0f, bmin) : 0f;
                speciesRad[sp] = rad * 1.25f;                                   // limbs swing and reach past the built pose
            }
            float strideK = 4f * Mathf.Sin(legSwing * Mathf.Deg2Rad);
            // where every animal stands, all at once (a Burst job on the planet): the loop and the fight targets read it
            spotsOk = world.SpotsAt(animals, ref animalSpots); spotsList = animals; if (world.Planet) world.nests?.OnDecks(animals, spotsOk ? animalSpots : null);
            if (checkSpots && spotsOk) { checkSpots = false; spotCheck = CheckSpots(animals, cameraTarget); }
            EvoFrameProf.Lap(EvoFrameProf.C_SETUP, ref fp);

            int ai = -1;
            foreach (var a in animals)
            {
                ai++;
                long lt = EvoFrameProf.on ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                if (a.species >= parts.Length) continue;
                visibleCounts[a.species]++;
                int baseSp = BaseSpecies(a.species);
                if (baseSp >= 0 && baseSp < ns) speciesCounts[baseSp]++;
                if (highlightSpecies >= 0 && baseSp != highlightSpecies) continue;
                if (parts[a.species].Count == 0 && partsLo[a.species].Count == 0) continue;
                // from its death tick on, an animal is drawn by the death animation instead
                int diedAt = data.DiedAt(a.id);
                if (diedAt >= 0 && tick >= diedAt) continue;
                var pose = PoseFor(a, now);
                var tr = traits[a.species];
                Lp(8, ref lt);
                // where it stands: a local frame (east/up/north on the planet) and the ground there
                var spot = spotsOk ? animalSpots[ai] : world.SpotAt(a, cameraTarget);
                Lp(9, ref lt);
                // out of view (and its shadow and glow too): skip it. Keep it facing its way, so it doesn't spin round
                // when it comes into view, and its calls and ink seen, so they don't play late
                if (cullOffscreen && EvoCull.Active && a.id != watchId && a.id != playerEat.id
                    && !OnScreen(a, spot, tr, birthScaleMax: bodyScale))
                {
                    if (a.moving || a.steered) pose.face = a.moveHeading;
                    pose.callSeen = a.calling; pose.inkSeen = a.inked;
                    float od2 = (world.At(spot, spot.ground) - camPos).sqrMagnitude;
                    if (od2 <= hi2) nearCounts[a.species]++; else if (od2 <= lod2) midCounts[a.species]++;   // keep its nearer bodies built
                    pose.lagDt = pose.lagTicks = 0f; pose.recFrame = -10;
                    Lp(7, ref lt);
                    continue;
                }
                int recAge = drawNo - pose.recFrame;
                if (halfRateFar && recAge >= 1 && recAge <= 3 && pose.recList != null && ReferenceEquals(pose.recList, partsLo[a.species]) && pose.rec.Count > 0
                    && a.id != watchId && a.id != playerEat.id && a.id != introId && !(a.calling && !pose.callSeen) && !(a.inked && !pose.inkSeen))
                {
                    var g0 = world.At(spot, spot.ground);
                    var dl = g0 - pose.recGround;
                    float rd2 = (g0 - camPos).sqrMagnitude;
                    bool quarter = quarterRateFar && rd2 > quarter2;   // a quarter rate: posed on its own slot of every 4 frames
                    if (rd2 > lod2 && dl.sqrMagnitude < 4f && (quarter ? recAge < 4 && ((drawNo + a.id) & 3) != 0 : recAge == 1))
                    {   // far, posed last frame: the same parts, moved along with it
                        foreach (var r in pose.rec)
                        {
                            var p = r.p;
                            if (p.count == p.matrices.Length) { Array.Resize(ref p.matrices, p.matrices.Length * 2); Array.Resize(ref p.recol, p.matrices.Length); Array.Resize(ref p.flexA, p.matrices.Length); Array.Resize(ref p.flexB, p.matrices.Length); }
                            var m = r.m; m.m03 += dl.x; m.m13 += dl.y; m.m23 += dl.z;
                            p.matrices[p.count] = m; p.recol[p.count] = r.recol; p.flexA[p.count] = r.flexA; p.flexB[p.count] = r.flexB; p.count++;
                        }
                        if (pose.recGlow)
                        {
                            var gc = pose.recGlowC; gc.pos.x += dl.x; gc.pos.y += dl.y; gc.pos.z += dl.z;
                            gc.d2 = (new Vector3(gc.pos.x, gc.pos.y, gc.pos.z) - camPos).sqrMagnitude; glowCands.Add(gc);
                        }
                        pose.lagDt += dt; pose.lagTicks += dtTicks;
                        statReplayed++;
                        Lp(13, ref lt);
                        continue;
                    }
                }
                float adt = Mathf.Min(0.1f, dt + pose.lagDt), adtTicks = dtTicks + pose.lagTicks;   // (with any frame skipped far away)
                pose.lagDt = pose.lagTicks = 0f;
                Lp(0, ref lt); loopN++;
                float light = data.IsPlanet ? data.planet.Daylight(a.p, tick) : lightFlat;
                // birth: newborns pop up from nothing (with a little sparkle)
                float birthScale = bodyScale;
                int bornAt = data.BornAt(a.id);
                if (bornAt > 0 && tick - bornAt < BirthTicks)
                {
                    float u = Mathf.Clamp01((tick - bornAt) / BirthTicks);
                    birthScale = bodyScale * Mathf.Max(0.05f, EaseOutBack(u));
                    if (!pose.birthFx && u < 0.5f) { pose.birthFx = true; Spawn(FxBirth, world.At(spot, spot.ground + 0.3f * tr.S), tr.S, spot.q); }
                }
                // youngsters are small and grow up over their first YoungTicks (while they follow their parent)
                if (bornAt > 0 && tick - bornAt < YoungTicks)
                    birthScale *= Mathf.Lerp(0.55f, 1f, Smooth(0f, 1f, (tick - bornAt) / YoungTicks));
                // its own build within the body it's drawn with (live: ownBuild)
                OwnBuild(a.id, builtGenes != null ? builtGenes[a.species][1] ?? builtGenes[a.species][0] : null, out float ownSize, out var trunkScale);
                birthScale *= ownSize;
                if (a.id == introId)
                {   // the opening: it grows through its ancestors, each one arriving in a burst
                    birthScale *= introScale;
                    if (pose.introSeen != introPulse)
                    {
                        pose.introSeen = introPulse;
                        Spawn(FxBirth, world.At(spot, spot.ground + 0.4f * tr.S), 2.5f * tr.S, spot.q);
                        Spawn(FxCall, world.At(spot, spot.ground + 0.3f * tr.S), 1.6f * tr.S, spot.q);
                    }
                }
                // alarm call: a ring of light spreads out from the caller
                if (a.calling && !pose.callSeen)
                {
                    var callAt = world.At(spot, spot.ground + 0.6f * tr.S);
                    Spawn(FxCall, callAt, tr.S, spot.q);
                    AlarmVoice(a, callAt, tr.S);
                }
                pose.callSeen = a.calling;

                // face the way it's walking; standing animals keep their facing instead of spinning (except the one
                // the player turns on the spot with A / D)
                float turned = 0f;
                if (a.moving || a.steered)
                {
                    float d = Mathf.DeltaAngle(pose.face * Mathf.Rad2Deg, a.moveHeading * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    turned = d * Mathf.Clamp01(adt * turnRate);
                    pose.face += turned;
                }
                else if (pose.act != 0 && pose.hasTgt && pose.actW > 0.2f && !a.flying)
                {
                    // standing at its food, water or prey: turn to face it (stepping round as it turns)
                    var dl = Quaternion.Inverse(spot.q) * (pose.tgt - world.At(spot, spot.ground));
                    if (dl.x * dl.x + dl.z * dl.z > 0.01f)
                    {
                        float d = Mathf.DeltaAngle(pose.face * Mathf.Rad2Deg, Mathf.Atan2(dl.z, dl.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                        if (Mathf.Abs(d) > 0.35f) { turned = d * Mathf.Clamp01(adt * turnRate * 0.6f); pose.face += turned; }
                    }
                }
                else if (pose.faceAmt > 0.5f && !a.flying)
                {
                    // idle: turning to whatever it's taking an interest in (a herd-mate to sniff, a stranger), unhurried
                    var dl = Quaternion.Inverse(spot.q) * (pose.faceTo - world.At(spot, spot.ground));
                    if (dl.x * dl.x + dl.z * dl.z > 0.01f)
                    {
                        float d = Mathf.DeltaAngle(pose.face * Mathf.Rad2Deg, Mathf.Atan2(dl.z, dl.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                        bool dig = pose.idle == IdDig;              // gathering for a home: brisk turns from side to side
                        if (Mathf.Abs(d) > (dig ? 0.2f : 0.6f)) { turned = d * Mathf.Clamp01(adt * turnRate * (dig ? 1.1f : 0.35f)); pose.face += turned; }
                    }
                }
                float dist = a.speed * Mathf.Abs(adtTicks);
                pose.walk += dist;
                // the gait follows the ground covered: one cycle per stride, so feet plant instead of skating
                // (turning on the spot steps too: the feet walk round the body)
                float legL = speciesLeg[a.species] > 0.01f ? speciesLeg[a.species] * birthScale : 0.35f * traits[a.species].S;
                float turnWalk = Mathf.Abs(turned) * legL * 1.2f;
                // faster than the legs can cycle (the replay runs many ticks a second): lengthen the stride, up to what
                // the legs can reach, so the feet keep planting; past that they slip a little
                float baseCycle = Mathf.Max(0.05f, strideK * legL);
                float reachLen = speciesLegLen[a.species] > 0f ? speciesLegLen[a.species] * birthScale : legL;
                // (capped so a planted foot's travel stays inside what the leg reaches: past it feet snap-step, not lock straight)
                float maxCycle = Mathf.Max(baseCycle, 0.95f * reachLen / 0.4f);
                float rate = adt > 0f ? (dist + turnWalk) / adt : 0f;
                float wantCycle = Mathf.Clamp(rate / maxStridesPerSecond, baseCycle, maxCycle);
                pose.cycle = pose.cycle <= 0f ? wantCycle : Mathf.Lerp(pose.cycle, wantCycle, Mathf.Clamp01(adt * 3f));
                pose.gait += Mathf.Min((dist + turnWalk) / pose.cycle, maxStridesPerSecond * 1.25f * adt);
                pose.run = Mathf.Max(Smooth(0.35f, 0.85f, Mathf.Clamp01(a.speed * 1.4f)), Smooth(1.05f, 1.8f, pose.cycle / baseCycle));
                // flat out for its kind (its species' recent top speed): walk -> trot -> gallop
                UpdateGallop(a, pose, adt);
                bool stepping = a.speed > 0.015f || (adt > 0f && Mathf.Abs(turned) / adt > 0.5f);
                pose.stepAmt = Mathf.MoveTowards(pose.stepAmt, stepping ? 1f : 0f, adt * 3f);
                pose.flap += adt * (a.flying ? 7f + 9f * Mathf.Clamp01(a.speed) : 0f);
                pose.swim += adt * (2.5f + 7f * Mathf.Clamp01(a.speed * 2f));
                pose.bobPhase += adt * 1.5f;

                float ground = spot.ground;
                float terrain = spot.terrain;
                bool overWater = spot.wet;
                bool floating = !a.flying && tr.floatHeight > 0f;            // big gas sac: hovers, even over water
                bool swimming = !a.flying && !floating && overWater;
                bool still = !a.moving && !a.flying;
                float walkAmt = Mathf.Clamp01(a.speed * 1.4f);
                float k = Mathf.Clamp01(adt * 2f);

                // leap (jumping legs): a hop arc that plays whenever the replay says it leapt
                if (a.leaping && pose.hop < 0f) pose.hop = 0f;
                float hopH = 0f, hopPitch = 0f;
                if (pose.hop >= 0f)
                {
                    pose.hop += Mathf.Max(Mathf.Abs(adtTicks) / 8f, adt / 0.55f);
                    if (pose.hop >= 1f) pose.hop = -1f;
                    else
                    {
                        hopH = Mathf.Sin(pose.hop * Mathf.PI) * (0.4f + 0.5f * tr.jump) * tr.S;
                        hopPitch = Mathf.Cos(pose.hop * Mathf.PI) * 14f;
                    }
                }
                // slow states, eased so nothing pops
                pose.leafOpen = Mathf.Lerp(pose.leafOpen, still && light > 0.1f ? 1f : 0f, k * 0.6f);
                pose.rootAmt = Mathf.Lerp(pose.rootAmt, still && !overWater ? 1f : 0.2f, k * (still ? 0.4f : 2f));
                pose.burrowAmt = Mathf.Lerp(pose.burrowAmt, a.burrowed ? 1f : 0f, k * 0.8f);
                pose.frillAmt = Mathf.Lerp(pose.frillAmt, 0.55f + 0.45f * walkAmt + (a.inked ? 0.4f : 0f), k * 1.5f);
                if (a.inked && !pose.inkSeen) Spawn(FxInk, world.At(spot, ground + 0.4f * tr.S), tr.S, spot.q);
                pose.inkSeen = a.inked;

                float lift = a.flying ? ground + 3f + Mathf.Sin(pose.bobPhase) * 0.25f
                           : floating ? Mathf.Max(terrain, spot.wet ? spot.surf : terrain) + tr.floatHeight + Mathf.Sin(pose.bobPhase * 0.9f) * 0.12f * tr.S
                           : swimming ? ground + Mathf.Sin(pose.bobPhase * 1.3f) * 0.05f
                           : ground + GaitLift(pose, a.species, birthScale, tr.S,    // the bob of each step, the crouch of a run
                                               legIK && (world.At(spot, ground) - camPos).sqrMagnitude <= lod2);
                lift += hopH;
                // sim heading: travel along (cos h, sin h) in (x, y) -> Unity (x, z); creature model faces +x
                var rot = Quaternion.AngleAxis(-pose.face * Mathf.Rad2Deg, up);
                if (swimming) rot *= Quaternion.AngleAxis(Mathf.Sin(pose.bobPhase) * 4f, Vector3.right);
                if (floating) rot *= Quaternion.AngleAxis(Mathf.Sin(pose.bobPhase * 0.7f) * 3f, Vector3.right) * Quaternion.AngleAxis(Mathf.Sin(pose.bobPhase * 0.5f) * 2f, Vector3.forward);
                if (hopH > 0f) rot *= Quaternion.AngleAxis(hopPitch, Vector3.forward);
                var bodyPos = world.At(spot, lift);
                bool near = (bodyPos - camPos).sqrMagnitude <= lod2;
                // bioluminescence: a glowing animal lights its surroundings, faintly by day, strongly at night
                int glow0 = glowCands.Count;
                if (iGlow >= 0 && iGlow < spGenes[a.species].Length)
                {
                    float gl = spGenes[a.species][iGlow];
                    if (gl >= 0.1f)
                    {
                        float amt = Mathf.Min(1.5f, gl) * (0.15f + 0.85f * (1f - light)) * glowLightIntensity;
                        var gp = world.At(spot, lift + 0.6f * tr.S);
                        glowCands.Add(new GlowCand { d2 = (gp - camPos).sqrMagnitude, pos = new Vector4(gp.x, gp.y, gp.z, glowLightRadius * (0.6f + 0.6f * Mathf.Min(gl, 1.5f)) * tr.S),
                                                     col = new Vector4(GlowColour.r * amt, GlowColour.g * amt, GlowColour.b * amt, 0) });
                    }
                }
                pose.recGlow = glowCands.Count > glow0; if (pose.recGlow) pose.recGlowC = glowCands[glow0];
                bool hiNear = near && (!midLod || (bodyPos - camPos).sqrMagnitude <= hi2 || a.id == watchId);
                if (hiNear) nearCounts[a.species]++; else if (near) midCounts[a.species]++;
                var midL = partsMid[a.species];
                var list = near && !(a.id == watchId && WatchLight(a.species)) ? (hiNear || midL.Count == 0 ? parts[a.species] : midL) : partsLo[a.species];
                if (list.Count == 0) list = near ? (midL.Count > 0 ? midL : partsLo[a.species]) : parts[a.species];   // another detail level until this one is built
                if (a.id == watchId)
                {
                    if (watchSpecies != a.species) { watchSpecies = a.species; watchLoDone = watchHiDone = null; watchHiBehind = false; }
                    if (!ReferenceEquals(list, watchListRef))
                    {
                        watchListRef = list; watchVersion++;
                        watchInfos = new List<PartInfo>(list.Count);
                        foreach (var p in list) watchInfos.Add(p.info);
                    }
                }
                if (EvoFrameProf.on)
                {   // (profiling) where the drawn animals stand, and what each detail level costs
                    float dd = (bodyPos - camPos).magnitude;
                    int bin = dd < 15f ? 0 : dd < 30f ? 1 : dd < 45f ? 2 : dd < 70f ? 3 : dd < 120f ? 4 : 5;
                    statDist[bin]++;
                    long tri = 0; foreach (var pp in list) if (pp.mesh != null) tri += pp.mesh.GetIndexCount(0) / 3;
                    statDistTris[bin] += tri;
                }
                var recol = Recolour(a.id, builtGenes[a.species][ReferenceEquals(list, parts[a.species]) ? 1 : ReferenceEquals(list, midL) ? 2 : 0]);
                // burrowed: sink into the ground under a mound of earth
                if (pose.burrowAmt > 0.02f)
                {
                    float top = list.Count > 0 && list[0].info.kind == "body" ? list[0].mesh.bounds.max.y * birthScale : 0.8f * tr.S;
                    lift -= pose.burrowAmt * top * 0.8f;
                    AddMound(Matrix4x4.TRS(world.At(spot, ground - 0.08f), spot.q * rot, new Vector3(0.95f, 0.32f * pose.burrowAmt, 0.7f) * top));
                }
                // far away the legs fold up into the body and it settles onto the ground (they would only flicker)
                float camD = (bodyPos - camPos).magnitude;
                float fold = speciesPairs[a.species] > 0 && legHideDistance > 0f ? Smooth(legHideDistance * 0.8f, legHideDistance, camD) : 0f;
                bool onLand = !a.flying && !floating && !swimming && !a.burrowed;
                if (onLand) lift -= fold * speciesBodyMin[a.species] * birthScale;
                // what it's doing: eating from a plant, at a carcass, drinking, biting. Find what its mouth goes for
                PartInfo headInfo = null;
                bool flukes = false;
                foreach (var p in list)
                {
                    if (p.info.kind == "head") headInfo = p.info;
                    else if (p.info.kind == "tail" && p.info.upDown) flukes = true;
                }
                // the animal you play eating: one real fruit over the bout (EvoCreatures.Eating)
                bool playerEating = playerEat.id == a.id && playerEat.t >= 0f && headInfo != null && !a.flying;
                byte aAct = a.id == forceBiteId ? (byte)4 : a.act;     // (checks: this one fights its nearest neighbour)
                if (playerEating) { if (pose.act != 1) { pose.act = 1; pose.actTime = 0f; } pose.actHold = 0.3f; }
                else if (aAct != 0 && !(aAct == 1 && playerEat.id == a.id)) { if (pose.act != aAct) { pose.act = aAct; pose.tgtAge = 99f; pose.actTime = 0f; } pose.actHold = aAct == 3 ? 2.5f : 0.9f; }
                else if ((pose.actHold -= adt) <= 0f) pose.act = 0;
                bool acting = pose.act != 0 && !a.flying && !a.burrowed && camD < legHideDistance * 1.2f && !(swimming && pose.act == 3);
                Lp(1, ref lt);
                var Q0 = spot.q * rot; var O0 = world.At(spot, lift);
                if (playerEating) PlayerTarget(pose, bodyPos, headInfo, list, Q0, O0, birthScale);
                else
                {
                    if (pose.eatSerial >= 0) { pose.eatSerial = -1; pose.hasFruit = false; pose.fruitMesh = null; pose.grasp = false; pose.handOk = false; pose.tgtAge = 99f; }
                    if (acting && (pose.tgtAge += adt) > 0.4f)
                    {
                        pose.tgtAge = 0f;
                        long ft = EvoFrameProf.on ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                        pose.hasTgt = FindTarget(a, pose.act, spot, bodyPos, spot.q * rot * Vector3.right, tr, animals, cameraTarget, pose.mouthOk ? pose.mouthW : bodyPos, out pose.tgt, out pose.fightTgt);
                        Lp(pose.act == 4 ? 10 : pose.act == 1 ? 11 : 12, ref ft);
                    }
                }
                pose.actW = Mathf.MoveTowards(pose.actW, acting && pose.hasTgt ? 1f : 0f, adt * (playerEating ? 6f : 3f));
                pose.actTime += adt;
                // eating fruit: this frame of the bite, and how the body reaches for it (lunge, rear, hop)
                var ef = EatFrameFor(pose, a, playerEating, tr);
                float hindX = list.Count > 0 && list[0].info.kind == "body" ? list[0].mesh.bounds.min.x * 0.6f : -0.3f;
                if (pose.act == 1 && pose.hasTgt && headInfo != null && onLand && pose.actW > 0f) SolveEat(pose, headInfo, list, Q0, O0, birthScale, hindX, adt);
                else RelaxEat(pose, adt);
                Lp(2, ref lt);
                // idle life: sniffing, scratching, resting, greeting ... while it isn't busy (EvoCreatures.Idle; visual only)
                bool restHere = watchRest && a.id == watchId;
                bool landIdle = onLand && !restHere && hopH <= 0f && camD < legHideDistance * 1.2f;
                bool ikIdle = legIK && near && landIdle && fold <= 0f;
                UpdateIdle(a, pose, tr, spot, Q0, O0, birthScale, headInfo, list, landIdle, ikIdle, swimming,
                           a.id == playerEat.id, light, camPos, adt);
                // fights: the biter's attacks, and knock-backs for whatever is hit (EvoCreatures.Fight; visual only)
                UpdateFight(a, pose, tr, spot, Q0, bodyPos, list, onLand, acting, adt);
                Lp(3, ref lt);
                lift += pose.idleLift + pose.fightLift + pose.flinchLift + pose.fightHop;
                if (pose.fightHop > 0.02f * tr.S) hopH = Mathf.Max(hopH, pose.fightHop);   // off its feet: legs swing, not planted
                float bodyReach = pose.act != 1 ? 0f : (pose.grasp ? ef.hand * (1f - ef.toMouth) : ef.reach) * pose.actW;
                // a low target (water, a carcass, fallen fruit, a scent on the ground) beyond what the neck can bend to:
                // dip the front of the body
                float wantLean = 0f;
                if (headInfo != null && pose.actW > 0f && pose.hasTgt && onLand)
                    wantLean = LeanFor(headInfo, spot.q * rot, world.At(spot, lift), birthScale, pose.tgt) * (pose.act == 1 ? bodyReach : pose.actW);
                if (headInfo != null && pose.lookAmt > 0f && pose.lookPt && onLand)
                    wantLean = Mathf.Max(wantLean, LeanFor(headInfo, spot.q * rot, world.At(spot, lift), birthScale, pose.lookW) * pose.lookAmt * pose.leanK * (1f - pose.actW));
                pose.lean = Mathf.Lerp(pose.lean, wantLean, Mathf.Clamp01(adt * 4f));
                // a bite: the whole body lunges in with each snap; eating fruit, it leans in to meet it
                pose.lunge = pose.fightFwd;                    // a fight: pounces, recoils (EvoCreatures.Fight)
                if (pose.act == 1) pose.lunge = pose.eatLunge * bodyReach + ef.chomp * pose.actW * 0.05f * tr.S;
                float rearNow = pose.rear * bodyReach;
                // lean with the ground: nose up a slope, tilted across one (planet runs; eased so it never snaps)
                float wantPitch = 0f, wantRoll = 0f;
                if (onLand && data.IsPlanet && camD < legHideDistance * 1.5f)
                {
                    var fw = spot.q * rot * Vector3.right; var sdw = spot.q * rot * Vector3.forward;
                    float hl = Mathf.Max(0.3f * bodyScale, speciesLeg[a.species] * birthScale * 0.9f + 0.25f * tr.S);
                    var c0 = world.At(spot, spot.terrain);
                    float gF = world.HeightP(c0 + fw * hl), gB = world.HeightP(c0 - fw * hl);
                    float gR = world.HeightP(c0 + sdw * hl * 0.6f), gL = world.HeightP(c0 - sdw * hl * 0.6f);
                    wantPitch = Mathf.Clamp(Mathf.Atan2(gF - gB, 2f * hl) * Mathf.Rad2Deg * 0.75f, -24f, 24f);
                    wantRoll = Mathf.Clamp(-Mathf.Atan2(gR - gL, 1.2f * hl) * Mathf.Rad2Deg * 0.5f, -12f, 12f);
                }
                pose.pitch = Mathf.Lerp(pose.pitch, wantPitch, Mathf.Clamp01(adt * 6f));
                pose.roll = Mathf.Lerp(pose.roll, wantRoll, Mathf.Clamp01(adt * 6f));
                // a little sway over the stance leg as it walks
                float sway = onLand ? Mathf.Sin(pose.gait * Mathf.PI * 2f) * 2.2f * pose.stepAmt * (1f - pose.gallop) * (1f - fold) : 0f;
                // a gallop rocks the trunk nose-up as the fore feet push off and nose-down as they reach for the ground
                float rock = onLand ? GaitRock(pose, a.species) * (1f - fold) : 0f;
                // a fluked swimmer rocks its body against each beat of the tail (a dolphin kick)
                float kick = swimming && flukes ? -Mathf.Sin(pose.swim) * 4f : 0f;
                var life = studioLife != null && a.id == watchId ? studioLife : null;
                float bow = a.id == heldId && life == null ? PickupStep(adt) : 0f;   // picking a stick or rock up: a bow to it
                var bodyRot = spot.q * rot * Quaternion.AngleAxis(pose.pitch - pose.lean + kick + rock + pose.idlePitch + pose.fightPitch + pose.flinchPitch + bow, Vector3.forward)
                            * Quaternion.AngleAxis(pose.roll + sway + pose.fightRoll + pose.flinchRoll + (life != null ? life.roll : 0f), Vector3.right);
                var body = Matrix4x4.TRS(world.At(spot, lift) + spot.q * rot * (Vector3.right * pose.lunge + Vector3.forward * pose.fightSide) + pose.flinchOff,
                                         bodyRot, Vector3.one * birthScale * (life != null ? life.pop : 1f));
                if (a.id == watchId) { watchBody = body; watchFrame = Time.frameCount; watchSlot = a.species; watchS = tr.S; }
                pose.drawn = body;
                // up on the hind legs for a high fruit, or down at the front in a stretch / a growl (turning about the hips)
                float hindTilt = rearNow + pose.idleBow + pose.fightTilt;
                if (Mathf.Abs(hindTilt) > 0.05f)
                    body *= Matrix4x4.Translate(new Vector3(hindX, 0f, 0f)) * Matrix4x4.Rotate(Quaternion.AngleAxis(hindTilt, Vector3.forward)) * Matrix4x4.Translate(new Vector3(-hindX, 0f, 0f));
                if (Mathf.Abs(pose.idleRoll) > 0.05f)
                {   // a shake or a weight shift rolls the trunk about its own middle (the feet stay planted)
                    float cy = list.Count > 0 && list[0].info.kind == "body" ? list[0].mesh.bounds.center.y : 0.4f * tr.S / Mathf.Max(0.05f, birthScale);
                    body *= Matrix4x4.Translate(new Vector3(0f, cy, 0f)) * Matrix4x4.Rotate(Quaternion.AngleAxis(pose.idleRoll, Vector3.right)) * Matrix4x4.Translate(new Vector3(0f, -cy, 0f));
                }

                // standing still: now and then one foot lifts and settles (a weight shift), so a resting herd isn't frozen
                // (not while lying down or with a foot up scratching)
                if (onLand && pose.stepAmt < 0.05f && speciesPairs[a.species] > 0 && pose.idle != IdRest && pose.scratchW <= 0.001f)
                {
                    if (pose.fidget >= 0f) { pose.fidget += adt / 0.45f; if (pose.fidget >= 1f) pose.fidget = -1f; }
                    else if (pose.fidgetT < 0f) pose.fidgetT = 1.5f + Hash01(a.id, (int)(now * 3f)) * 5f;
                    else if ((pose.fidgetT -= adt) < 0f) { pose.fidget = 0f; pose.fidgetLeg = (int)(Hash01(a.id * 7, (int)(now * 5f)) * 64f); }
                }
                else pose.fidget = -1f;

                var ctx = new Ctx { a = a, pose = pose, tr = tr, walkAmt = walkAmt, swimming = swimming, floating = floating, still = still, light = light,
                                    fold = fold, sp = a.species, cycle = pose.cycle / Mathf.Max(0.01f, birthScale), dt = adt };
                bool rest = watchRest && a.id == watchId;
                bool ik = legIK && near && onLand && fold <= 0f && hopH <= 0f && !rest;   // (planted feet are found again after)
                // the spine's curve and the jaw this frame (EvoCreatures.Flex); parts fixed to the trunk follow it (BendAt)
                SetFlex(a, pose, list, headInfo, swimming, rest || camD > legHideDistance, adt, turned);
                if (ik)
                {
                    bodyInv = body.inverse;
                    if (pose.feet == null) pose.feet = new Foot[16];
                    if (pose.ikSeen < drawCount - 1) for (int f = 0; f < pose.feet.Length; f++) pose.feet[f].init = false;   // new up close, or scrubbed
                    pose.ikSeen = drawCount;
                }
                if (headInfo != null && rest && life != null)
                {   // the den studio: the head as built, turned toward your hand (StudioLook)
                    headInfo.shinLocal = StudioLook(life, pose, headInfo, body);
                    headInfo.shinSet = true;
                }
                else if (headInfo != null)
                {
                    headInfo.shinLocal = Mul(BendAt(headInfo.pivot), HeadLocal(headInfo, ctx, body, a.id));
                    headInfo.shinSet = true;
                    var hm = body * headInfo.shinLocal;
                    pose.neckW = hm.MultiplyPoint3x4(headInfo.pivot); pose.mouthW = hm.MultiplyPoint3x4(headInfo.foot); pose.mouthOk = true;
                }
                if (landIdle) RecordNear(a, pose, tr, world.At(spot, spot.ground), body, list, headInfo != null);
                // breathing (panting after a run), and hackles up in a growl: the trunk swells a little
                float hackles = pose.hackle + 0.05f * pose.fightW;
                if ((!restHere || life != null) && (pose.breath != 0f || hackles > 0f))
                {
                    float br = pose.breath * (life != null ? EvoStudioLife.BreathBoost : 1f);
                    trunkScale = Vector3.Scale(trunkScale, new Vector3(1f, 1f + br + hackles, 1f + 0.7f * br + 0.3f * hackles));
                }
                // the arm grasping the player's fruit: where its segments are drawn, to bend them to the fruit after
                Arm grasping = null;
                if (playerEating && pose.grasp && pose.armIdx >= 0)
                {
                    var arms = ArmsOf(list);
                    if (pose.armIdx < arms.Count) { grasping = arms[pose.armIdx]; Array.Clear(armPart, 0, armPart.Length); }
                }
                Lp(4, ref lt);
                bool hidden = soloId >= 0 && a.id != soloId;   // checks: only one animal drawn (the rest still pose and are seen)
                Arm holding = a.id == heldId && heldItem.Valid && !rest ? HoldingArm(list, grasping) : null;
                if (holding != null) Array.Clear(heldPart, 0, heldPart.Length);
                bool watched = a.id == watchId;
                bool rec = halfRateFar && !watched && !hidden && !rest && holding == null && grasping == null && !playerEating && a.id != introId
                           && pose.burrowAmt <= 0.02f && camD > lodDistance && ReferenceEquals(list, partsLo[a.species]);
                pose.recFrame = rec ? drawNo : -10;
                if (rec) { pose.rec.Clear(); pose.recList = list; pose.recGround = world.At(spot, spot.ground); }
                if (parallelPose && !watched && !hidden && !rest && holding == null && grasping == null && !playerEating)
                {   // an ordinary animal: its parts are posed after the loop, on the worker threads (RunDeferred)
                    Defer(list, pose, ctx, spot, body, trunkScale, recol, ik, rec, fold, headInfo);
                    DrawCarried(a, pose, tr, camD);
                    Lp(5, ref lt);
                    continue;
                }
                Matrix4x4 watchInv = watched ? watchBody.inverse : Matrix4x4.identity;
                if (watched && watchMats.Length != list.Count) watchMats = new Matrix4x4[list.Count];
                int pi = -1;
                prongs.Clear();
                float curl = holding != null ? ClawCurl() : 0f;
                foreach (var p in list)
                {
                    var info = p.info;
                    pi++;
                    if (holding != null)
                    {
                        int hi = Array.IndexOf(holding.segs, info);
                        if (hi >= 0 && hi < heldPart.Length) { heldPart[hi] = p; heldSlot[hi] = p.count; }
                    }
                    if (grasping != null)
                    {
                        int si = Array.IndexOf(grasping.segs, info);
                        if (si >= 0 && si < armPart.Length) { armPart[si] = p; armSlot[si] = p.count; }
                    }
                    bool isLeg = info.kind == "leg" || info.kind == "shin";
                    if (isLeg && fold >= 0.995f) continue;
                    Matrix4x4 m = body;
                    if (info.kind == "body" && (!rest || life != null) && trunkScale != Vector3.one)
                    {   // its own proportions: the trunk stretched about its middle (head, limbs and tail stay where they're fixed)
                        var c = p.mesh.bounds.center;
                        m = Mul(body, About(c, Matrix4x4.Scale(trunkScale)));
                    }
                    if (rest && life != null) m = StudioPart(life, info, m, body);   // the den studio, alive (watchMats keeps the handles on it)
                    else if (rest) { }                     // the den studio: as built, so the nodes sit on what you see
                    else if (info.kind == "leg" && info.ik)
                    {   // the hip rides on the bending spine: the leg is solved from there (feet still plant on the ground)
                        var bend = BendAt(info.pivot);
                        var lb = flexOn ? Mul(body, bend) : body;
                        if (ik && !info.dangle) { if (flexOn) bodyInv = lb.inverse; m = Mul(lb, LegIK(info, ctx, lb, spot)); if (flexOn) bodyInv = body.inverse; }
                        else m = Mul(lb, LegFK(info, ctx));
                        if (flexOn) info.shinLocal = Mul(bend, info.shinLocal);
                    }
                    else if (info.kind == "shin" && info.parent != null && info.parent.shinSet)
                        m = Mul(body, info.parent.shinLocal);
                    else if (info.kind == "head")
                        m = info.shinSet ? Mul(body, info.shinLocal) : body;
                    else if (CreatureBuilder.IsChainSegment(info.kind))
                    {   // a limb chain's segment turns at its joint, riding on the segment before (or the head)
                        var onSeg = info.parent != null && info.parent.shinSet ? info.parent.shinLocal : BendAt(info.pivot);
                        info.shinLocal = Mul(onSeg, About(info.pivot, SegLocal(info, ctx)));
                        info.shinSet = true;
                        m = Mul(body, info.shinLocal);
                    }
                    else if (info.kind == "prong" && info.parent != null && info.parent.shinSet)
                    {   // a claw prong rides on its segment; the holding hand's close round what it holds
                        float cl = holding != null && info.parent.chain == heldChain ? curl : 0f;
                        m = Mul(Mul(body, info.parent.shinLocal), ProngTurn(info, cl));
                        prongs.Add((p, p.count, info.parent));
                    }
                    else if (info.hasPivot && info.kind != "body")
                    {
                        var on = info.parent != null && info.parent.kind == "head" && info.parent.shinSet ? info.parent.shinLocal : BendAt(info.pivot);
                        m = Mul(body, Mul(on, About(info.pivot, LimbLocal(info, ctx))));
                        if (info.kind == "leg" && fold > 0f) m = Mul(m, FoldAt(info.pivot, fold));
                    }
                    else if (info.kind != "body" && flexOn) m = Mul(body, BendAt(p.mesh.bounds.center));
                    if (watched && pi < watchMats.Length) watchMats[pi] = watchInv * m;
                    if (hidden) continue;
                    if (p.count == p.matrices.Length) { Array.Resize(ref p.matrices, p.matrices.Length * 2); Array.Resize(ref p.recol, p.matrices.Length); Array.Resize(ref p.flexA, p.matrices.Length); Array.Resize(ref p.flexB, p.matrices.Length); }
                    var tint = a.id == watchId && partTint != null ? partTint(info) : Vector4.zero;
                    p.recol[p.count] = tint.w > 0f ? tint : recol;
                    bool isBody = info.kind == "body", isHead = info.kind == "head";
                    p.flexA[p.count] = isBody ? bodyFlexA : isHead ? jawFlexA : Vector4.zero;
                    p.flexB[p.count] = isBody ? bodyFlexB : isHead ? jawFlexB : Vector4.zero;
                    if (watched && partHi != null)
                    {   // the studio's glow and strain, packed in the free z: strain in hundredths (whole part), glow the fraction
                        var hi = partHi(info);
                        if (hi.x > 0f || hi.y > 0f) p.flexB[p.count].z = Mathf.Floor(Mathf.Clamp01(hi.y) * 100f) + Mathf.Clamp01(hi.x) * 0.99f;
                    }
                    if (rec) pose.rec.Add(new RecPart { p = p, m = m, recol = p.recol[p.count], flexA = p.flexA[p.count], flexB = p.flexB[p.count] });
                    p.matrices[p.count++] = m;
                }
                foreach (var p in list) if (p.info.kind == "leg" || p.info.kind == "head" || CreatureBuilder.IsChainSegment(p.info.kind)) p.info.shinSet = false;
                Lp(5, ref lt);
                if (holding != null && !hidden)
                {
                    if (pickT >= 0f && grasping == null)
                    {   // picking it up: the hand reaches down to it (IK), closes on it, and lifts it
                        float reach = Trap(pickT, 0f, PickReach, PickGrab + 0.06f, PickDur);
                        Array.Copy(heldPart, armPart, Mathf.Min(heldPart.Length, armPart.Length));
                        Array.Copy(heldSlot, armSlot, Mathf.Min(heldSlot.Length, armSlot.Length));
                        SolveArm(holding, body, heldItem.Pos + heldItem.Pos.normalized * 0.05f, reach, pose);
                    }
                    if (pickT >= 0f && pickT < PickGrab) world.cover?.DrawItem(heldItem, heldItem.m);   // still on the ground
                    else DrawHeld(holding, body, tr.S, pose);
                }
                if (playerEating)
                {
                    // the hand: out to the fruit, then back to just in front of the mouth with it
                    if (grasping != null)
                    {
                        var dir = pose.mouthW - pose.neckW;
                        var atMouth = pose.mouthW + (dir.sqrMagnitude > 1e-8f ? dir.normalized : Q0 * Vector3.right) * pose.fruit.r * 1.1f;
                        SolveArm(grasping, body, Vector3.Lerp(pose.fruit.p, atMouth, ef.toMouth), ef.hand, pose);
                    }
                    DrawEatenFruit(pose, ef);
                }
                else DrawCarried(a, pose, tr, camD);
                Lp(6, ref lt);
            }
            RunDeferred();
            drawCount++;
            spotsOk = false; spotsList = null;
            EvoFrameProf.Lap(EvoFrameProf.C_LOOP, ref fp);
            UpdateEatenHide();
            if (data.HasLife) DrawDying(tick, cameraTarget, camPos, lod2);
            DrawEffects(dt, submit);
            UploadGlow(camPos);
            EvoFrameProf.Lap(EvoFrameProf.C_EFFECTS, ref fp);

            rp.camera = null;
            if (submit)
            {
                Submit(parts);
                Submit(partsLo);
                Submit(partsMid);
            }
            EvoFrameProf.Lap(EvoFrameProf.C_SUBMIT, ref fp);

            // forget animals not seen for a while (keeps memory flat when scrubbing)
            if (poses.Count > 30000)
            {
                var dead = new List<int>();
                foreach (var kv in poses) if (now - kv.Value.lastSeen > 5f) dead.Add(kv.Key);
                foreach (int id in dead) poses.Remove(id);
            }
        }

        // ------------------------------------------------------------ morphing bodies
        /// <summary>Swap in finished meshes, then start rebuilds for species whose genome has moved on.
        /// Distant (light) bodies are kept up to date for every species on screen; detailed ones only
        /// for species with animals near the camera.</summary>
        void UpdateShapes(float tick)
        {
            for (int round = 0; round < (synchronous ? 3 : 1); round++)
            {
                Collect(false);
                // personal bodies first (the one you control is always on screen), then the species round-robin
                // personal bodies first (the one you control is always on screen), then the morphs, then the species round-robin
                int extra = PersonalSlots + MorphSlots, total = ns + extra;
                for (int q = 0; q < total * 3 && forge.Running < maxBuilds; q++)
                {
                    int lod = q % 3;                                                  // lod 0 = light, 1 = detailed, 2 = middle
                    int s = q < extra * 3 ? ns + q / 3 : (scanStart + (q - extra * 3) / 3) % Mathf.Max(1, ns);
                    if (s >= ns + extra || (q >= extra * 3 && ns == 0)) continue;
                    bool morph = s >= MorphBase;
                    bool personal = s >= ns && !morph;
                    bool wanted = lod == 0 ? (visibleCounts[s] > 0 || builtGenes[s][0] == null) : lod == 2 ? midCounts[s] > 0 : nearCounts[s] > 0 || (personal && visibleCounts[s] > 0);
                    if (keepBuilt.Count > 0 && lod != 2 && keepBuilt.Contains(s)) wanted = true;
                    if (personal && studioFast && lod != 0) continue;          // the detailed (and middle) body waits until you let go
                    if (!wanted || forge.IsBuilding(s, lod)) continue;
                    if (!GenomeFor(s, tick, genomeTmp)) continue;
                    var shape = slotShape != null ? (morph ? slotShape[morphSpecies[s - MorphBase]] : slotShape[s]) : null;   // a morph wears its species' shape
                    int stamp = shape != null ? shape.stamp : 0;
                    if (!NeedsRebuild(builtGenes[s][lod], genomeTmp, personal && exactPersonal) && builtShape[s, lod] == stamp) continue;
                    int seed = personal ? personalSeed[s - ns] : morph ? (morphSeed[s - MorphBase] >= 0 ? morphSeed[s - MorphBase] : data.species[morphSpecies[s - MorphBase]].seed) : data.species[s].seed;   // a morph keeps its species' design taste
                    string name = personal ? personalName[s - ns] : morph ? data.species[morphSpecies[s - MorphBase]].name + " (morph " + (s - MorphBase) + ")" : data.species[s].name;
                    forge.Request(s, lod, genomeTmp, seed, lod == 1 ? hiCells : lod == 2 ? midCells : loCells, data.geneIndex, name, shape);
                    builtShape[s, lod] = stamp;
                    builtGenes[s][lod] = (float[])genomeTmp.Clone();   // claimed; replaced again by the result
                }
                scanStart = (scanStart + 1) % Mathf.Max(1, ns);
                if (!synchronous) break;
                Collect(true);
            }
        }

        bool NeedsRebuild(float[] built, float[] now, bool exact = false)
        {
            if (built == null) return true;
            if (exact) { for (int i = 0; i < now.Length; i++) if (Mathf.Abs(built[i] - now[i]) > 1e-5f) return true; return false; }
            for (int i = 0; i < now.Length; i++)
            {
                float a = built[i], b = now[i];
                bool colour = i == iR || i == iG || i == iB;
                if (Mathf.Abs(a - b) > (colour ? colourStep : morphStep)) return true;
            }
            // counts that are rounded (legs, eyes) flip exactly when they cross .5
            foreach (var n in new[] { "legs", "eyes" })
                if (data.geneIndex.TryGetValue(n, out int k) && Mathf.Round(built[k]) != Mathf.Round(now[k])) return true;
            return false;
        }

        void Collect(bool wait)
        {
            finished.Clear();
            forge.Poll(finished, wait);
            foreach (var r in finished)
            {
                var target = r.lod == 1 ? parts : r.lod == 2 ? partsMid : partsLo;
                // a personal body built for someone it no longer shows (swapped to another animal meanwhile): drop it
                // (in the studio a body a step behind is still shown: the next build is already queued, and throwing each one
                // away while you drag would leave the old body standing until you stopped)
                bool stale = r.species >= MorphBase
                    ? morphSpecies[r.species - MorphBase] < 0 || NeedsRebuild(r.genes, morphGenes[r.species - MorphBase])
                    : r.species >= ns && (personalId[r.species - ns] < 0 || (!exactPersonal && NeedsRebuild(r.genes, personalGenes[r.species - ns])));
                if (stale)
                {
                    foreach (var kv in r.parts) if (Application.isPlaying) UnityEngine.Object.Destroy(kv.Value); else UnityEngine.Object.DestroyImmediate(kv.Value);
                    builtGenes[r.species][r.lod] = null;
                    continue;
                }
                foreach (var old in target[r.species])
                {
                    EvoBRG.Current?.Forget(old.mesh);
                    if (Application.isPlaying) UnityEngine.Object.Destroy(old.mesh); else UnityEngine.Object.DestroyImmediate(old.mesh);
                }
                var list = new List<Part>(r.parts.Count);
                foreach (var kv in r.parts) list.Add(new Part { info = kv.Key, mesh = kv.Value });
                target[r.species] = list;
                builtGenes[r.species][r.lod] = r.genes;
                if (watchId >= 0 && r.species == watchSpecies && r.lod != 2)
                {
                    if (r.lod == 1) watchHiDone = r.genes; else watchLoDone = r.genes;
                    watchHiBehind = watchHiDone == null || (watchLoDone != null && NeedsRebuild(watchHiDone, watchLoDone, true))
                                    || (builtShape != null && builtShape[r.species, 1] != builtShape[r.species, 0]);   // or an older custom shape
                }
            }
        }

        /// <summary>Build every species' bodies for this tick and wait (for stills).</summary>
        public void Settle(float tick)
        {
            if (!procedural) return;
            bool was = synchronous; synchronous = true;
            UpdateShapes(tick);
            synchronous = was;
        }

        public void Dispose()
        {
            forge?.Dispose();
            DisposeVoices();
        }

        public float limbMotion = 1f;          // scales the idle sway of tails, trunks, tentacles, antennae, claws, fins

        struct Ctx
        {
            public AnimalState a;
            public Pose pose;
            public Traits tr;
            public float walkAmt, light;
            public bool swimming, floating, still;
            public float fold, cycle;          // legs folded away (0..1); ground covered by one stride cycle
            public float dt;                   // real seconds this frame (a foot's own swing progress)
            public int sp;
        }

        [ThreadStatic] static Matrix4x4 bodyInv;           // (per pose worker, as the flex curve)

        // ------------------------------------------------------------ parts posed on worker threads
        /// <summary>Most animals' parts (not the watched, held, holding or studio ones) are placed after the main loop, on
        /// several threads at once: the loop records what each needs (Defer), the workers pose them, each with its own
        /// scratch (PartInfo.PoseSlot) and flex curve, and the results go into the parts' lists in the same order of
        /// animals. The same matrices as posing them in the loop. Off: in the loop, one at a time (as before).</summary>
        public static bool parallelPose = true;
        struct DeferredPose
        {
            public List<Part> list; public Pose pose; public Ctx ctx; public EvoWorld.Spot spot;
            public Matrix4x4 body, headLocal; public Vector3 trunkScale; public Vector4 recol;
            public bool ik, rec, headSet; public float fold; public PartInfo head;
            public bool flexOn; public float fa, fc, fv, fcx, finvL, fcy; public Vector4 bodyFlexA, bodyFlexB, jawFlexA, jawFlexB;
            public int outStart, outCount;
        }
        DeferredPose[] dRecs = new DeferredPose[256];
        int dCount, dTotal;
        Part[] dPart = new Part[4096]; Matrix4x4[] dM = new Matrix4x4[4096]; Vector4[] dFA = new Vector4[4096], dFB = new Vector4[4096];

        void Defer(List<Part> list, Pose pose, in Ctx ctx, in EvoWorld.Spot spot, in Matrix4x4 body, Vector3 trunkScale, Vector4 recol,
                   bool ik, bool rec, float fold, PartInfo head)
        {
            if (dCount == dRecs.Length) Array.Resize(ref dRecs, dCount * 2);
            foreach (var p in list)
            {
                p.info.EnsureScratch();
                if (!ReferenceEquals(p.centreOf, p.mesh)) { p.centre = p.mesh.bounds.center; p.centreOf = p.mesh; }
            }
            ref var d = ref dRecs[dCount++];
            d.list = list; d.pose = pose; d.ctx = ctx; d.spot = spot; d.body = body; d.trunkScale = trunkScale; d.recol = recol;
            d.ik = ik; d.rec = rec; d.fold = fold; d.head = head; d.headSet = false;
            if (head != null) { d.headSet = head.shinSet; d.headLocal = head.shinLocal; head.shinSet = false; }   // (moved to the worker's copy)
            d.flexOn = flexOn; d.fa = fa; d.fc = fc; d.fv = fv; d.fcx = fcx; d.finvL = finvL; d.fcy = fcy;
            d.bodyFlexA = bodyFlexA; d.bodyFlexB = bodyFlexB; d.jawFlexA = jawFlexA; d.jawFlexB = jawFlexB;
            d.outStart = dTotal; d.outCount = 0; dTotal += list.Count;
        }

        /// <summary>Food on its way home, in its jaws, along its head.</summary>
        void DrawCarried(in AnimalState a, Pose pose, in Traits tr, float camD)
        {
            if (carrying.Count == 0 || !pose.mouthOk || pose.act != 0 || camD >= legHideDistance || world.nests == null || !carrying.TryGetValue(a.id, out bool meat)) return;
            var dir = pose.mouthW - pose.neckW;
            if (dir.sqrMagnitude <= 1e-8f) return;
            var cUp = pose.mouthW.normalized;
            var fwd = dir.normalized;
            float sc = Mathf.Clamp(tr.S * 0.9f, 0.35f, 1.6f);
            var at = pose.mouthW + fwd * (0.05f * sc) - cUp * (0.04f * sc);
            // the haunch held across the jaws (its +X sideways), the bundle hanging under the chin
            var cRot = Quaternion.LookRotation(fwd, cUp);      // (the models' +X, along the haunch, lands sideways)
            if (carryFish.Contains(a.id)) world.nests.DrawFishCarried(Matrix4x4.TRS(at, cRot, Vector3.one * sc));
            else world.nests.DrawCarry(meat, camD < 30f, Matrix4x4.TRS(meat ? at : at - cUp * (0.06f * sc), cRot, Vector3.one * sc));
        }

        void RunDeferred()
        {
            if (dCount == 0) return;
            if (dPart.Length < dTotal)
            {
                int n = Mathf.NextPowerOfTwo(dTotal);
                dPart = new Part[n]; dM = new Matrix4x4[n]; dFA = new Vector4[n]; dFB = new Vector4[n];
            }
            // (the main thread's own flex curve and scratch slot, as the loop left them)
            bool sOn = flexOn; float sa = fa, sc = fc, sv = fv, scx = fcx, sl = finvL, scy = fcy;
            Vector4 sbA = bodyFlexA, sbB = bodyFlexB, sjA = jawFlexA, sjB = jawFlexB; var sInv = bodyInv;
            int W = Mathf.Min(Mathf.Clamp(Environment.ProcessorCount - 1, 1, PartInfo.PoseSlots), dCount);
            if (W <= 1) PoseChunk(0, 0, dCount);
            else
            {
                int nRec = dCount;
                System.Threading.Tasks.Parallel.For(0, W, c => PoseChunk(c, c * nRec / W, (c + 1) * nRec / W));
            }
            PartInfo.PoseSlot = 0;
            flexOn = sOn; fa = sa; fc = sc; fv = sv; fcx = scx; finvL = sl; fcy = scy;
            bodyFlexA = sbA; bodyFlexB = sbB; jawFlexA = sjA; jawFlexB = sjB; bodyInv = sInv;
            // into the parts' lists, animal by animal in the loop's order
            for (int r = 0; r < dCount; r++)
            {
                ref var d = ref dRecs[r];
                for (int k = 0; k < d.outCount; k++)
                {
                    int o = d.outStart + k; var p = dPart[o];
                    if (p.count == p.matrices.Length) { Array.Resize(ref p.matrices, p.matrices.Length * 2); Array.Resize(ref p.recol, p.matrices.Length); Array.Resize(ref p.flexA, p.matrices.Length); Array.Resize(ref p.flexB, p.matrices.Length); }
                    p.recol[p.count] = d.recol; p.flexA[p.count] = dFA[o]; p.flexB[p.count] = dFB[o];
                    p.matrices[p.count++] = dM[o];
                    dPart[o] = null;
                }
                d.list = null; d.pose = null; d.head = null; d.ctx = default;
            }
            dCount = 0; dTotal = 0;
        }

        void PoseChunk(int slot, int from, int to)
        {
            PartInfo.PoseSlot = slot;
            for (int r = from; r < to; r++) PoseDeferred(ref dRecs[r]);
        }

        /// <summary>The part loop of Draw for an ordinary animal (no studio, holding, grasping or watching): the same matrices.</summary>
        void PoseDeferred(ref DeferredPose d)
        {
            flexOn = d.flexOn; fa = d.fa; fc = d.fc; fv = d.fv; fcx = d.fcx; finvL = d.finvL; fcy = d.fcy;
            bodyFlexA = d.bodyFlexA; bodyFlexB = d.bodyFlexB; jawFlexA = d.jawFlexA; jawFlexB = d.jawFlexB;
            var body = d.body; var ctx = d.ctx; var spot = d.spot; var list = d.list;
            if (d.ik) bodyInv = body.inverse;
            if (d.head != null) { d.head.shinLocal = d.headLocal; d.head.shinSet = d.headSet; }
            int o = d.outStart;
            foreach (var p in list)
            {
                var info = p.info;
                bool isLeg = info.kind == "leg" || info.kind == "shin";
                if (isLeg && d.fold >= 0.995f) continue;
                Matrix4x4 m = body;
                if (info.kind == "body" && d.trunkScale != Vector3.one) m = Mul(body, About(p.centre, Matrix4x4.Scale(d.trunkScale)));
                if (info.kind == "leg" && info.ik)
                {
                    var bend = BendAt(info.pivot);
                    var lb = flexOn ? Mul(body, bend) : body;
                    if (d.ik && !info.dangle) { if (flexOn) bodyInv = lb.inverse; m = Mul(lb, LegIK(info, ctx, lb, spot)); if (flexOn) bodyInv = body.inverse; }
                    else m = Mul(lb, LegFK(info, ctx));
                    if (flexOn) info.shinLocal = Mul(bend, info.shinLocal);
                }
                else if (info.kind == "shin" && info.parent != null && info.parent.shinSet)
                    m = Mul(body, info.parent.shinLocal);
                else if (info.kind == "head")
                    m = info.shinSet ? Mul(body, info.shinLocal) : body;
                else if (CreatureBuilder.IsChainSegment(info.kind))
                {
                    var onSeg = info.parent != null && info.parent.shinSet ? info.parent.shinLocal : BendAt(info.pivot);
                    info.shinLocal = Mul(onSeg, About(info.pivot, SegLocal(info, ctx)));
                    info.shinSet = true;
                    m = Mul(body, info.shinLocal);
                }
                else if (info.kind == "prong" && info.parent != null && info.parent.shinSet)
                    m = Mul(Mul(body, info.parent.shinLocal), ProngTurn(info, 0f));
                else if (info.hasPivot && info.kind != "body")
                {
                    var on = info.parent != null && info.parent.kind == "head" && info.parent.shinSet ? info.parent.shinLocal : BendAt(info.pivot);
                    m = Mul(body, Mul(on, About(info.pivot, LimbLocal(info, ctx))));
                    if (info.kind == "leg" && d.fold > 0f) m = Mul(m, FoldAt(info.pivot, d.fold));
                }
                else if (info.kind != "body" && flexOn) m = Mul(body, BendAt(p.centre));
                bool isBody = info.kind == "body", isHead = info.kind == "head";
                var fA = isBody ? bodyFlexA : isHead ? jawFlexA : Vector4.zero;
                var fB = isBody ? bodyFlexB : isHead ? jawFlexB : Vector4.zero;
                if (d.rec) d.pose.rec.Add(new RecPart { p = p, m = m, recol = d.recol, flexA = fA, flexB = fB });
                dPart[o] = p; dM[o] = m; dFA[o] = fA; dFB[o] = fB; o++;
            }
            d.outCount = o - d.outStart;
            foreach (var p in list) if (p.info.kind == "leg" || p.info.kind == "head" || CreatureBuilder.IsChainSegment(p.info.kind)) p.info.shinSet = false;
        }

        /// <summary>Checks: set to compare the next frame's batched spots with SpotAt one at a time (result in spotCheck).</summary>
        public static bool checkSpots;
        /// <summary>Profiling A/B: pose matrices by Unity's full products instead of Mul / About.</summary>
        public static bool unityMatrices;
        public static string spotCheck;

        string CheckSpots(List<AnimalState> animals, Vector3 camTarget)
        {
            float dg = 0f, dt = 0f, ds = 0f, dq = 0f, du = 0f; int wetDiff = 0, n = animals.Count;
            for (int i = 0; i < n; i++)
            {
                var m = world.SpotAt(animals[i], camTarget); var b = animalSpots[i];
                dg = Mathf.Max(dg, Mathf.Abs(m.ground - b.ground)); dt = Mathf.Max(dt, Mathf.Abs(m.terrain - b.terrain));
                ds = Mathf.Max(ds, Mathf.Abs(m.surf - b.surf)); dq = Mathf.Max(dq, Quaternion.Angle(m.q, b.q));
                du = Mathf.Max(du, (m.up - b.up).magnitude + (m.origin - b.origin).magnitude + Mathf.Abs(m.baseR - b.baseR));
                if (m.wet != b.wet) wetDiff++;
            }
            // Mul / About against Unity's products, on random poses
            var rng = new System.Random(3); float dm = 0f, rel = 0f;
            Matrix4x4 Rnd() => Matrix4x4.TRS(new Vector3((float)rng.NextDouble() * 400f - 200f, (float)rng.NextDouble() * 400f - 200f, (float)rng.NextDouble() * 400f - 200f),
                                             Quaternion.Euler((float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f),
                                             Vector3.one * (0.2f + 2f * (float)rng.NextDouble()));
            for (int i = 0; i < 2000; i++)
            {
                var A = Rnd(); var B = Rnd(); var P = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble()) * 3f;
                bool was = unityMatrices; unityMatrices = false;
                var m1 = Mul(A, B); var a1 = About(P, B); unityMatrices = was;
                var m2 = A * B; var a2 = Matrix4x4.Translate(P) * B * Matrix4x4.Translate(-P);
                for (int q = 0; q < 16; q++) { dm = Mathf.Max(dm, Mathf.Abs(m1[q] - m2[q])); rel = Mathf.Max(rel, Mathf.Abs(a1[q] - a2[q])); }
            }
            return $"Mul vs * max diff {dm:G3}, About vs T*m*T {rel:G3}; {n} animals: max |ground| {dg:G3} m, terrain {dt:G3}, surf {ds:G3}, frame {dq:G3} deg, up/origin {du:G3}, wet differs {wetDiff}";
        }
        // this frame's spots, one per animal in the list Draw was given (EvoWorld.SpotsAt), while its loop runs
        EvoWorld.Spot[] animalSpots;
        bool spotsOk;
        List<AnimalState> spotsList;

        /// <summary>What an animal's mouth goes for (world): the fruit on the nearest plant, the nearest carcass, the
        /// water's edge, or the animal it's biting. Falls back to the ground just ahead (a carcass that has sunk away,
        /// water on a flat run).</summary>
        bool FindTarget(in AnimalState a, int act, in EvoWorld.Spot spot, Vector3 bodyPos, Vector3 fw, in Traits tr,
                        List<AnimalState> animals, Vector3 camTarget, Vector3 mouth, out Vector3 t, out int tgtId)
        {
            tgtId = -1;
            float reach = 1.2f + 1.5f * tr.S;
            t = Vector3.zero;
            var up = data.IsPlanet ? bodyPos.normalized : Vector3.up;
            if (act == 1)
            {
                // a real fruit: the one nearest its mouth (low ones first); the old crown spot where none is known
                if (world.plants == null) return false;
                if (world.plants.PickFruit(mouth, reach + 2f, -1, up, 0.6f, out var pick)) { t = pick.p; return true; }
                return world.plants.NearestFruit(bodyPos, reach + 2f, out t);
            }
            if (act == 2)
            {
                float best = (reach + 2f) * (reach + 2f); t = Vector3.zero; bool found = false;
                foreach (var c in corpses) { float d2 = (c - bodyPos).sqrMagnitude; if (d2 < best) { best = d2; t = c + up * 0.12f * tr.S; found = true; } }
                if (found) return true;
            }
            else if (act == 3 && data.IsPlanet)
            {
                // the water's edge: look round the animal, nearest first, starting straight ahead
                var side = Vector3.Cross(up, fw).normalized;
                foreach (float r in new[] { 0.8f, 1.6f, 2.6f, 3.6f })
                    for (int q = 0; q < 8; q++)
                    {
                        float ang = (q % 2 == 0 ? 1 : -1) * ((q + 1) / 2) * Mathf.PI / 4f;
                        var pq = bodyPos + (fw * Mathf.Cos(ang) + side * Mathf.Sin(ang)) * r * Mathf.Max(0.6f, tr.S);
                        var sq = world.SpotAt(pq);
                        if (sq.wet) { t = world.At(sq, sq.surf); return true; }
                    }
            }
            else if (act == 4)
            {
                float best = (reach + 2f) * (reach + 2f); t = Vector3.zero; bool found = false;
                bool pre = spotsOk && ReferenceEquals(animals, spotsList);
                for (int oi = 0; oi < animals.Count; oi++)
                {
                    var o = animals[oi];
                    if (o.id == a.id || o.species >= traits.Length) continue;
                    var so = pre ? animalSpots[oi] : world.SpotAt(o, camTarget);
                    var po = world.At(so, so.ground + 0.45f * traits[o.species].S);
                    float d2 = (po - bodyPos).sqrMagnitude;
                    if (d2 < best) { best = d2; t = po; found = true; tgtId = o.id; }
                }
                if (found) return true;
            }
            // the ground just ahead
            var g = bodyPos + fw * (0.6f * tr.S + 0.4f);
            if (data.IsPlanet) t = g.normalized * (world.BaseR + world.HeightP(g));
            else t = new Vector3(g.x, spot.ground, g.z);
            return act == 2 || act == 3;
        }

        /// <summary>The head turning at the base of the neck: reaching for what it's eating, drinking or biting (with a
        /// rhythm for each: nibbling, tearing, lapping, snapping), otherwise looking about when it stands and nodding
        /// with its stride when it walks.</summary>
        Matrix4x4 HeadLocal(PartInfo info, in Ctx c, in Matrix4x4 body, int id)
        {
            var pose = c.pose;
            Vector3 N = info.pivot, M = info.foot;
            float t = pose.bobPhase + (id % 97) * 0.37f, gp = pose.gait * Mathf.PI * 2f, k = limbMotion;
            float still = 1f - pose.stepAmt;
            var idle = Ax(Mathf.Sin(t * 0.37f) * 14f * still * k + Mathf.Sin(t * 1.3f) * 2f * k, Vector3.up)
                     * Ax(Mathf.Sin(t * 0.53f + 1f) * 5f * still * k + Mathf.Sin(gp * 2f) * 3.5f * pose.stepAmt
                          + Mathf.Sin(pose.breathPh) * 3f * pose.exert * still, Vector3.forward);    // panting: the head bobs with each breath
            // idle life: looking at something (a scent on the ground, a herd-mate, a stranger, the camera) with its own
            // rhythm (sniffing, a curious tilt, a growl's tremble), or just the rhythm (a shake, a yawn)
            if (pose.lookAmt > 0.001f)
            {
                var aimL = Quaternion.identity;
                if (pose.lookPt)
                {
                    var T = body.inverse.MultiplyPoint3x4(pose.lookW);
                    aimL = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(M - N, T - N), 75f);
                }
                idle = Quaternion.Slerp(idle, aimL * pose.lookRhythm, pose.lookAmt);
            }
            var q = idle;
            if (pose.actW > 0.001f && pose.hasTgt)
            {
                var T = body.inverse.MultiplyPoint3x4(pose.tgt);
                float tt = pose.actTime, amt = 1f;
                Quaternion rhythm = Quaternion.identity;
                switch (pose.act)
                {
                    case 1:   // at the fruit: reach and snap, then pull back head up and chew (EvoCreatures.Eating)
                        amt = pose.eatAmt;
                        rhythm = Ax(pose.eatRaise - pose.eatChomp * 11f + pose.eatChew * 5f, Vector3.forward)
                               * Ax(pose.eatChew * 3f, Vector3.right);
                        break;
                    case 2:   // tearing at a carcass: tug up and shake
                        amt = 0.92f + 0.08f * Mathf.Sin(tt * 3f);
                        rhythm = Ax(Mathf.Abs(Mathf.Sin(tt * 2.5f)) * 9f, Vector3.forward) * Ax(Mathf.Sin(tt * 9f) * 6f * Mathf.Abs(Mathf.Sin(tt * 2.5f)), Vector3.up);
                        break;
                    case 3:   // lapping at the water
                        rhythm = Ax(Mathf.Sin(tt * 9f) * 2.5f, Vector3.forward);
                        break;
                    case 4:   // fighting: the head darts in with each attack and shakes with the grip (EvoCreatures.Fight)
                        amt = 0.25f + 0.75f * pose.fightStrike;
                        rhythm = Ax(pose.fightShake, Vector3.up) * Ax(-8f * (1f - pose.fightStrike) * pose.fightW, Vector3.forward);   // head low between
                        break;
                }
                var aim = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(M - N, T - N), 65f);
                aim = Quaternion.Slerp(Quaternion.identity, aim, amt) * rhythm;
                q = Quaternion.Slerp(idle, aim, pose.actW);
            }
            if (pose.flinchHead != 0f) q = Ax(pose.flinchHead, Vector3.up) * q;   // a blow: the head whips away
            return About(N, R(q));
        }

        static float Hash01(int a, int b)
        {
            unchecked { uint h = (uint)(a * 374761393 + b * 668265263); h = (h ^ (h >> 13)) * 1274126177u; return ((h ^ (h >> 16)) & 0xffffff) / 16777215f; }
        }

        /// <summary>Shrinks a leg toward its hip (folding away with distance).</summary>
        static Matrix4x4 FoldAt(Vector3 pivot, float fold) => About(pivot, Matrix4x4.Scale(Vector3.one * Mathf.Max(0.001f, 1f - fold)));

        /// <summary>The light (distant) leg: the thigh swings at the hip, the shin bends back as the foot lifts.</summary>
        Matrix4x4 LegFK(PartInfo info, in Ctx c)
        {
            var thigh = About(info.pivot, LimbLocal(info, c));
            if (c.fold > 0f) thigh = Mul(thigh, FoldAt(info.pivot, c.fold));
            float bend;
            if (c.swimming) bend = -15f - 15f * Mathf.Sin(c.pose.swim + info.phase + 1.2f);
            else if (c.a.flying || c.floating || c.a.burrowed) bend = -35f;                // tucked
            else
            {   // in step with the gait the near legs walk: the knee folds as the foot swings through, more at a gallop,
                // and stays a little bent under the weight while planted
                GaitSwing(info, c, out float up);
                bend = -(8f * (1f - up) + (28f + 22f * c.pose.gallop) * up) * c.pose.stepAmt;
            }
            info.shinLocal = Mul(thigh, About(info.knee, R(Ax(bend, Vector3.forward))));
            info.shinSet = true;
            return thigh;
        }

        /// <summary>The near leg, by two-bone IK: the foot goes where the stride puts it, on the ground under it
        /// (planet runs follow the terrain foot by foot), and hip and knee turn to reach it. The knee keeps bending
        /// the way it was built (forward, back, or high like an insect's). Where the foot goes is a small step machine
        /// (EvoCreatures.Gait): the gait's phase lifts each foot in its turn; a lifted foot keeps its own swing, so it
        /// always comes down (stopping mid-stride finishes the step); a planted one stretched to the end of its reach
        /// snaps a quick step forward instead of pulling the leg straight.</summary>
        Matrix4x4 LegIK(PartInfo info, in Ctx c, in Matrix4x4 body, in EvoWorld.Spot spot)
        {
            Vector3 H = info.pivot, K = info.knee, F = info.foot;
            float a = (K - H).magnitude, b = (F - K).magnitude;
            if (a < 1e-4f || b < 1e-4f) return LegFK(info, c);
            var pose = c.pose;
            int li = info.pair * 2 + (info.side > 0 ? 0 : 1);
            if (li >= pose.feet.Length) return LegFK(info, c);
            ref var ft = ref pose.feet[li];
            Stride(info, c, out float phAbs, out float duty, out float D, out float liftH);
            float ph = phAbs - Mathf.Floor(phAbs);
            float s = body.lossyScale.x;
            float legLen = (a + b) * s;
            // the planted foot's travel kept inside what the leg reaches from the hip (with the knee still bent)
            {
                float reach = 0.94f * (a + b), hy = H.y - F.y, hz = H.z - F.z;
                float halfX = Mathf.Sqrt(Mathf.Max(0f, reach * reach - hy * hy - hz * hz)) - Mathf.Abs(F.x - H.x);
                D = Mathf.Min(D, 2f * Mathf.Max(0.08f * (a + b), halfX));
            }
            var sp = spot; var bm = body;
            // a body-space spot (x forward, z out) on the ground under it, raised by the foot's own height
            Vector3 Ground(float x, float z, float above)
            {
                var w = bm.MultiplyPoint3x4(new Vector3(x, 0f, z));
                if (data.IsPlanet) { var up = w.normalized; return up * (world.BaseR + world.HeightP(w) + above); }
                return new Vector3(w.x, sp.ground + above, w.z);
            }
            Vector3 Up(Vector3 w) => data.IsPlanet ? w.normalized : Vector3.up;
            Vector3 footW;
            int pairs2 = Mathf.Max(1, speciesPairs[c.sp] * 2);
            bool fidgetMe = pose.fidget >= 0f && pose.fidgetLeg % pairs2 == li;
            bool moving = pose.stepAmt > 0.05f;
            int n = Mathf.FloorToInt(phAbs - duty);                 // lift-offs its phase has passed
            if (!ft.init)
            {   // new up close (or scrubbed): down where the stride has it, or part way through its swing
                ft.fidget = false; ft.snap = false; ft.n = n;
                ft.swing = moving && ph >= duty;
                if (ft.swing) { ft.u = (ph - duty) / (1f - duty); ft.from = Ground(F.x - D * 0.5f, F.z, F.y * s); }
                else ft.plant = Ground(F.x + D * (0.5f - Mathf.Min(ph, duty) / duty), F.z, F.y * s);
            }
            if (fidgetMe)
            {
                // a single step on the spot: lift, move back under the hip, set down
                if (!ft.fidget) { ft.from = ft.swing ? ft.land : ft.plant; ft.fidget = true; }
                var home = Ground(F.x, F.z, F.y * s);
                float u = Mathf.Clamp01(pose.fidget), e = u * u * (3f - 2f * u);
                footW = Vector3.Lerp(ft.from, home, e) + Up(home) * (Mathf.Sin(u * Mathf.PI) * 0.14f * legLen);
                ft.plant = home; ft.swing = false; ft.snap = false; ft.n = Mathf.Max(ft.n, n);
            }
            else
            {
                ft.fidget = false;
                if (!ft.swing && moving)
                {
                    // its turn in the gait: lift. Or stretched to the end of its reach (a burst of speed, a sharp turn,
                    // the replay jumping ahead): snap a quick step now, if enough of the others are down to stand on
                    bool go = n > ft.n;
                    if (!go && (ft.plant - body.MultiplyPoint3x4(H)).sqrMagnitude > 0.985f * 0.985f * legLen * legLen
                        && Swinging(pose, pairs2) < Mathf.Max(1, pairs2 / 2))
                        go = ft.snap = true;
                    if (go) { ft.swing = true; ft.u = 0f; ft.from = ft.plant; ft.n = Mathf.Max(ft.n, n); }
                }
                if (!ft.swing)
                {
                    // planted: the foot stays where it came down, however the body moves or turns above it
                    var ideal = Ground(F.x + D * (0.5f - Mathf.Min(ph, duty) / duty), F.z, F.y * s);
                    // dragged further than the leg can follow (very fast replay, a jump in position): let it slip along
                    var off = ft.plant - ideal;
                    if (off.magnitude > 0.9f * legLen) ft.plant = ideal + off.normalized * 0.9f * legLen;
                    // standing and twisted out of place by a turn: step it back under the body
                    if (pose.stepAmt < 0.05f && pose.fidget < 0f && off.magnitude > 0.3f * legLen)
                    {
                        pose.fidget = 0f; pose.fidgetLeg = li; pose.fidgetT = 1f + Hash01(li, drawCount) * 3f;
                    }
                    footW = ft.plant;
                }
                else
                {
                    // lifted: its own swing. A gait step follows the phase (never going back); stopping, or a snapped
                    // step, it carries on at its own pace, so it always comes down
                    float u = ft.u;
                    if (ft.snap) u += c.dt / 0.16f;
                    else
                    {
                        if (n > ft.n) u = 1f;                                       // a whole stride went by: down now
                        else if (ph >= duty) u = Mathf.Max(u, (ph - duty) / (1f - duty));
                        else u += c.dt / 0.08f;                                     // the gait has it down: catch up
                        u += c.dt / 0.3f * (1f - pose.stepAmt);                     // slowing to a stop: finish the step
                    }
                    ft.u = u = Mathf.Min(u, 1f);
                    // where it lands follows a turn as it happens; a step finishing as it stops still lifts a little
                    var land = Ground(F.x + D * 0.5f, F.z, F.y * s);
                    float hgt = Mathf.Max(liftH * s, (ft.snap ? 0.12f : 0.08f) * legLen);
                    // the foot comes up before it swings through, and is set down at the end (not dragged)
                    float e = Smooth(0.05f, 0.9f, u);
                    footW = Vector3.Lerp(ft.from, land, e) + Up(land) * (Mathf.Sin(Mathf.Pow(u, 0.75f) * Mathf.PI) * hgt);
                    ft.land = land;
                    if (u >= 1f) { ft.swing = false; ft.snap = false; ft.plant = land; footW = land; }
                }
            }
            if (pose.scratchW > 0.001f && li == pose.scratchLeg)
            {
                // idle: this hind foot comes up to scratch at the flank, raking quickly once it's there
                float sw = pose.scratchW, e = sw * sw * (3f - 2f * sw), r = a + b, osc = Mathf.Sin(pose.clock * 44f);
                var at = pose.idle == IdDig || pose.idle == IdWork ? pose.scratchLocal         // digging: the stroke is the motion (EvoCreatures.Idle)
                       : pose.scratchLocal + new Vector3(osc * 0.1f * r, Mathf.Abs(osc) * 0.05f * r, 0f) * Smooth(0.6f, 1f, sw);
                footW = Vector3.Lerp(footW, body.MultiplyPoint3x4(at), e);
            }
            ft.init = true;
            var T = bodyInv.MultiplyPoint3x4(footW);
            // two bones: hip -> knee (a), knee -> foot (b)
            var dv = T - H;
            float d = Mathf.Clamp(dv.magnitude, Mathf.Abs(a - b) + 1e-3f, (a + b) * 0.999f);
            var u0 = (F - H).normalized;
            var u1 = dv.sqrMagnitude > 1e-8f ? dv.normalized : u0;
            T = H + u1 * d;
            var p0 = (K - H) - u0 * Vector3.Dot(K - H, u0);
            if (p0.sqrMagnitude < 1e-8f) p0 = Vector3.right - u0 * Vector3.Dot(Vector3.right, u0);
            p0.Normalize();
            var q = Quaternion.FromToRotation(u0, u1);
            var p1 = q * p0; p1 = (p1 - u1 * Vector3.Dot(p1, u1)).normalized;
            float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
            var K1 = H + u1 * (a * cosA) + p1 * (a * Mathf.Sqrt(1f - cosA * cosA));
            var n0 = Vector3.Cross(u0, p0); var n1 = Vector3.Cross(u1, p1);
            var rt = Quaternion.LookRotation((K1 - H).normalized, n1) * Quaternion.Inverse(Quaternion.LookRotation((K - H).normalized, n0));
            var rs = Quaternion.LookRotation((T - K1).normalized, n1) * Quaternion.Inverse(Quaternion.LookRotation((F - K).normalized, n0));
            info.shinLocal = Matrix4x4.Translate(K1) * R(rs) * Matrix4x4.Translate(-K);
            info.shinSet = true;
            return Matrix4x4.Translate(H) * R(rt) * Matrix4x4.Translate(-H);
        }

        static Matrix4x4 R(Quaternion q) => Matrix4x4.Rotate(q);

        /// <summary>a * b for affine matrices (bottom row 0 0 0 1, as every pose matrix here is): Unity's product without
        /// the terms that are zero (about half the work under Mono).</summary>
        static Matrix4x4 Mul(in Matrix4x4 a, in Matrix4x4 b)
        {
            if (unityMatrices) return a * b;
            Matrix4x4 r;
            r.m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20;
            r.m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21;
            r.m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22;
            r.m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m02 * b.m23 + a.m03;
            r.m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20;
            r.m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21;
            r.m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22;
            r.m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m12 * b.m23 + a.m13;
            r.m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20;
            r.m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21;
            r.m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22;
            r.m23 = a.m20 * b.m03 + a.m21 * b.m13 + a.m22 * b.m23 + a.m23;
            r.m30 = 0f; r.m31 = 0f; r.m32 = 0f; r.m33 = 1f;
            return r;
        }

        /// <summary>Translate(p) * m * Translate(-p) for an affine m: m turning (or scaling) about p.</summary>
        static Matrix4x4 About(Vector3 p, Matrix4x4 m)
        {
            if (unityMatrices) return Matrix4x4.Translate(p) * m * Matrix4x4.Translate(-p);
            float x = m.m00 * p.x + m.m01 * p.y + m.m02 * p.z, y = m.m10 * p.x + m.m11 * p.y + m.m12 * p.z, z = m.m20 * p.x + m.m21 * p.y + m.m22 * p.z;
            m.m03 += p.x - x; m.m13 += p.y - y; m.m23 += p.z - z;
            return m;
        }
        static Quaternion Ax(float deg, Vector3 axis) => Quaternion.AngleAxis(deg, axis);

        /// <summary>One segment of a limb chain about its joint (info.pair = which segment): a tail sends a wave down its
        /// length (a sculling beat when swimming), a head chain sways and twitches, an arm is held ready and rises and
        /// falls with the stride, its later joints flexing a little.</summary>
        Matrix4x4 SegLocal(PartInfo info, in Ctx c)
        {
            var pose = c.pose; float t = pose.bobPhase, ph = info.phase, k = limbMotion, w = pose.stepAmt, s = info.pair;
            float gp = pose.gait * Mathf.PI * 2f;
            switch (info.kind)
            {
                case "segtail":
                {
                    k *= 1f - 0.8f * Mathf.Max(pose.tailStiff, pose.cower);    // held still: wary, growling, lying down, cowering
                    float a = c.swimming ? Mathf.Sin(pose.swim - s * 0.8f) * 11f
                            : Mathf.Sin(t * 1.6f - s * 0.7f) * 4f * (1f - w) + Mathf.Sin(gp - s * 0.7f) * 6f * w;
                    a += Mathf.Sin(pose.clock * 17f - s * 0.9f) * 12f * pose.wag;   // a wag: greeting, sniffing, shaking off
                    a += Mathf.Sin(pose.clock * 11f - s * 0.6f) * 14f * pose.fightW / Mathf.Max(0.2f, k);   // lashing in a fight
                    return R(Ax(a * k, Vector3.up) * Ax((Mathf.Sin(t * 0.9f - s * 0.5f) * 2f + (pose.hop >= 0 && s == 0 ? -14f * Mathf.Sin(pose.hop * Mathf.PI) : 0f)) * k, Vector3.forward));
                }
                case "seghead":
                    return R(Ax(Mathf.Sin(t * 1.3f + ph + s * 0.6f) * 5f * k, Vector3.forward)
                           * Ax(Mathf.Sin(t * 0.9f + ph * 1.3f + s * 0.4f) * 4f * info.side * k, Vector3.up));
                default:
                {
                    float lift = s == 0 ? Mathf.Sin(t * 0.9f + ph) * 5f * (1f - w) + Mathf.Sin(gp + ph) * 7f * w
                               : Mathf.Sin(t * 1.1f + ph + s) * 4f;
                    // a fight: arms raised as it rears, then a slash down (EvoCreatures.Fight)
                    lift += (s == 0 ? 55f * pose.swipeRaise - 70f * pose.swipeSlash : 15f * pose.swipeRaise - 25f * pose.swipeSlash) / Mathf.Max(0.2f, k);
                    // the arm holding the player's stick or rock: up overhead, then a hard chop down (EvoCreatures.Fight club)
                    if (info.chain >= 0 && info.chain == heldChain)
                        lift += (s == 0 ? 75f * pose.clubRaise - 95f * pose.clubSwing : 25f * pose.clubRaise - 30f * pose.clubSwing) / Mathf.Max(0.2f, k);
                    return R(Ax(lift * k, Vector3.forward) * Ax(Mathf.Sin(t * 0.6f + ph) * 3f * info.side * k, Vector3.up));
                }
            }
        }

        /// <summary>Local motion of a limb about its pivot. Model axes: +x forward, +y up, +z side.
        /// Rotations about up = sway sideways, about forward(z) = lift/drop, about right(x) = roll out.</summary>
        Matrix4x4 LimbLocal(PartInfo info, in Ctx c)
        {
            var pose = c.pose; float t = pose.bobPhase, ph = info.phase, sd = info.side, k = limbMotion, w = pose.stepAmt;
            float gp = pose.gait * Mathf.PI * 2f;      // gait phase: everything that moves with the stride uses it
            float sw = c.swimming ? 2f : 1f;
            switch (info.kind)
            {
                case "leg":
                {
                    float swing;
                    if (c.swimming) swing = Mathf.Sin(pose.swim + ph) * 20f;                   // paddling, faster when swimming faster
                    else if (c.floating) swing = Mathf.Sin(t * 1.1f + ph) * 7f + 6f;           // dangling under a gas sac
                    else if (c.a.burrowed) swing = 25f;                                        // tucked in
                    else swing = GaitSwing(info, c, out _) * legSwing * (1f + 0.35f * pose.gallop) * w;   // in step with the gait
                    return R(Ax(swing, Vector3.forward));
                }
                case "wing":
                {
                    float flap;
                    if (c.a.flying) flap = Mathf.Sin(pose.flap) * 40f;                         // beats faster at speed
                    else if (c.tr.glider && w > 0.3f) flap = Mathf.Lerp(-12f, 22f, w) + Mathf.Sin(t * 7f) * 5f * w;   // small wings glide while it runs
                    else flap = -12f + Mathf.Sin(t * 0.8f) * 2f;
                    return R(Ax(flap * sd, Vector3.right));
                }
                case "tail" when info.upDown:   // horizontal flukes: a slow lift and dip, an up-and-down beat when swimming
                    k *= 1f - 0.8f * pose.tailStiff;
                    return R(Ax(Mathf.Sin(t * 0.9f) * 3f * k, Vector3.up)
                           * Ax((c.swimming ? Mathf.Sin(pose.swim) * 20f : Mathf.Sin(t * 1.6f) * 4f * (1f - w) + Mathf.Sin(gp) * 6f * w + Mathf.Sin(pose.clock * 14f) * 10f * pose.wag) * k
                                + (pose.hop >= 0 ? -18f * Mathf.Sin(pose.hop * Mathf.PI) : 0f), Vector3.forward));
                case "tail":       // lazy side-to-side, livelier when walking, a sculling beat when swimming; wags, or held still
                    k *= 1f - 0.8f * Mathf.Max(pose.tailStiff, pose.cower);
                    return R(Ax((c.swimming ? Mathf.Sin(pose.swim) * 14f : Mathf.Sin(t * 1.6f) * 5f * (1f - w) + Mathf.Sin(gp) * 9f * w + Mathf.Sin(pose.clock * 17f) * 22f * pose.wag + Mathf.Sin(pose.clock * 11f) * 30f * pose.fightW) * k, Vector3.up)
                           * Ax(Mathf.Sin(t * 0.9f) * 3f * k + (pose.hop >= 0 ? -18f * Mathf.Sin(pose.hop * Mathf.PI) : 0f), Vector3.forward));
                case "trunk":      // slow swing and curl
                    return R(Ax(Mathf.Sin(t * 0.8f) * 6f * k, Vector3.up) * Ax(Mathf.Sin(t * 1.1f + 0.7f) * 7f * k, Vector3.forward));
                case "tentacle":   // each one writhes on its own phase
                    return R(Ax(Mathf.Sin(t * 1.7f * sw + ph) * 10f * sw * k, Vector3.forward) * Ax(Mathf.Sin(t * 1.25f + ph * 1.7f) * 8f * sd * k, Vector3.right));
                case "antenna":    // quick little twitches
                    return R(Ax(Mathf.Sin(t * 2.6f + ph) * 6f * sd * k, Vector3.right)
                           * Ax((Mathf.Sin(t * 1.9f + ph) + 0.5f * Mathf.Sin(t * 5.3f + ph)) * 4f * k, Vector3.forward));
                case "claw":       // held ready, rising and falling a little (more with each step)
                    return R(Ax((Mathf.Sin(t * 0.9f + ph) * 5f * (1f - w) + Mathf.Sin(gp + ph) * 7f * w) * k, Vector3.forward)
                           * Ax(Mathf.Sin(t * 0.6f + ph) * 4f * sd * k, Vector3.up));
                case "fin":        // gentle fanning on land, paddling strokes in water
                    return R(Ax((c.swimming ? Mathf.Sin(pose.swim) * 25f : Mathf.Sin(t * 1.8f) * 7f) * sd * k, Vector3.right));
                case "stalk":      // eyes on stalks look around
                    return R(Ax(Mathf.Sin(t * 1.4f + ph) * 9f * k, Vector3.forward) * Ax(Mathf.Sin(t * 1.05f + ph * 1.3f) * 8f * sd * k, Vector3.right)
                           * Ax(Mathf.Sin(t * 0.6f + ph) * 12f * k, Vector3.up));
                case "ear":        // slow turning, with a quick flick now and then
                {
                    float flick = Mathf.Max(0f, Mathf.Sin(t * 0.45f + ph * 3.1f) - 0.93f) * 300f;
                    return R(Ax((Mathf.Sin(t * 0.7f + ph) * 7f + flick) * sd * k, Vector3.right) * Ax(Mathf.Sin(t * 0.5f + ph) * 10f * k, Vector3.up));
                }
                case "leaf":       // spread to the sun when standing still in daylight, sway in the breeze
                {
                    var radial = new Vector3(Mathf.Cos(ph), 0f, Mathf.Sin(ph));
                    var axis = Vector3.Cross(Vector3.up, radial);
                    float open = pose.leafOpen * 28f - (1f - pose.leafOpen) * 10f * w;
                    return R(Ax(open + Mathf.Sin(t * 1.2f + ph * 2f) * 4f * k, axis));
                }
                case "sac":        // breathing pulse; deeper while floating
                {
                    float s = 1f + Mathf.Sin(t * (c.floating ? 1.0f : 1.4f)) * (c.floating ? 0.08f : 0.04f) * k;
                    return Matrix4x4.Scale(new Vector3(s, s * 1.03f, s));
                }
                case "dig":        // scrape at the ground while standing still on land, tucked when burrowed
                {
                    float ang = c.a.burrowed ? 20f
                              : c.still && !c.swimming ? Mathf.Sin(t * 7f + ph) * 22f + 8f
                              : Mathf.Sin(gp + ph) * 12f * w;
                    return R(Ax(ang * k, Vector3.forward));
                }
                case "jumpleg":    // kick out through a leap; small idle shift otherwise
                {
                    float ang = pose.hop >= 0 ? -55f * Mathf.Sin(pose.hop * Mathf.PI) : Mathf.Sin(gp) * 8f * w + Mathf.Sin(t * 0.7f) * 2f;
                    return R(Ax(ang, Vector3.forward));
                }
                case "jaw":        // the lower jaw swings open at its hinge (EvoCreatures.Flex works out how far)
                    return R(Ax(-pose.jaw, Vector3.forward));
                case "filter":     // jaw opens and sieves in water, barely moves on land
                {
                    float ang = c.swimming || (c.floating && c.a.speed > 0) ? -(8f + 7f * (0.5f + 0.5f * Mathf.Sin(t * 1.6f))) : -1.5f * (0.5f + 0.5f * Mathf.Sin(t * 0.7f));
                    return R(Ax(ang * k, Vector3.forward));
                }
                case "frill":      // folded at rest, flares open when it runs (or squirts ink), flutters
                {
                    float s = Mathf.Clamp(pose.frillAmt, 0.4f, 1.2f) + Mathf.Sin(t * 3.1f) * 0.02f * k;
                    return Matrix4x4.Scale(new Vector3(1f, s, s));
                }
                case "eggs":       // the clutch jiggles as it walks
                {
                    float s = 1f + Mathf.Sin(t * 2.2f) * 0.02f * k;
                    return R(Ax(Mathf.Sin(gp) * 4f * w + Mathf.Sin(t * 1.3f) * 1.5f, Vector3.right)) * Matrix4x4.Scale(Vector3.one * s);
                }
                case "roots":      // reach into the ground when it stands still, pull up when it walks
                {
                    float r = Mathf.Clamp01(pose.rootAmt);
                    return R(Ax(Mathf.Sin(t * 1.5f) * 4f * (1f - r) * k, Vector3.right)) * Matrix4x4.Scale(new Vector3(1f, 0.25f + 0.8f * r, 1f));
                }
                default:
                    return Matrix4x4.identity;
            }
        }

        // ------------------------------------------------------------ per-species traits
        struct Traits
        {
            public float S, floatHeight, jump;
            public float diet, social;     // 0 plant-eater .. 1 meat-eater; how much it seeks company (idle life)
            public bool glider;
        }

        float[][] spGenes;
        Traits[] traits;
        int iSize = -1, iGas = -1, iWings = -1, iJump = -1, iGlow = -1, iBlen = -1, iDepth = -1, iFat = -1, iDiet = -1, iSocial = -1;

        // ------------------------------------------------------------ glow lights (bioluminescence, alarm calls)
        // Up to MaxGlow small lights, nearest the camera first, uploaded as shader globals (EvoGlowLights.hlsl):
        // glowing animals light their surroundings (most at night), alarm calls throw out a quick warm flash.
        const int MaxGlow = 64;
        public float glowLightRadius = 5f, glowLightIntensity = 1.4f, callFlashIntensity = 2.2f;
        readonly Vector4[] glowPos = new Vector4[MaxGlow], glowCol = new Vector4[MaxGlow];
        struct GlowCand { public float d2; public Vector4 pos, col; }
        struct RecPart { public Part p; public Matrix4x4 m; public Vector4 recol, flexA, flexB; }
        /// <summary>Animals past lodDistance are posed every other frame; between, their last parts are drawn moved with
        /// them (the time skipped is caught up on the next pose, so nothing slows).</summary>
        public static bool halfRateFar = true;
        /// <summary>Past quarterDistance, posed only every 4th frame (each on its own slot, so the work spreads evenly).</summary>
        public static bool quarterRateFar = true;
        public static float quarterDistance = 70f;
        public static bool midLod = true;               // the middle detail level (off: detailed out to lodDistance, as before)
        int drawNo;
        public static long statReplayed;
        readonly List<GlowCand> glowCands = new List<GlowCand>(256);
        static readonly int GlowPosId = Shader.PropertyToID("_EvoGlowPos"), GlowColId = Shader.PropertyToID("_EvoGlowCol"),
                            GlowCountId = Shader.PropertyToID("_EvoGlowCount");
        static readonly Color GlowColour = EvoPalette.Get(18), CallColour = EvoPalette.Get(17);

        /// <summary>The globe bend (EvoCurve.hlsl) applied to a world point, so lights and picking match the drawing.</summary>
        public static Vector3 Curved(Vector3 p)
        {
            float k = Shader.GetGlobalFloat("_EvoCurve");
            if (k <= 0f) return p;
            Vector4 c = Shader.GetGlobalVector("_EvoCurveCenter");
            float dx = p.x - c.x, dz = p.z - c.z;
            p.y -= (dx * dx + dz * dz) * k;
            return p;
        }

        /// <summary>A light from outside the animals (EvoFire: flames, lava), for this frame: at pos (Unity, unbent),
        /// reaching radius, in col (its brightness folded in). priority under 1 wins over animals the same distance away.
        /// Call before Draw.</summary>
        public void AddGlow(Vector3 pos, float radius, Color col, float priority = 1f)
        {
            if (glowCands.Count >= 1024) return;
            glowCands.Add(new GlowCand { d2 = (pos - lastCamPos).sqrMagnitude * priority, pos = new Vector4(pos.x, pos.y, pos.z, radius),
                                         col = new Vector4(col.r, col.g, col.b, 0) });
        }
        Vector3 lastCamPos;

        void UploadGlow(Vector3 camPos)
        {
            lastCamPos = camPos;
            // alarm calls: a bright flash that fades through the ring effect
            foreach (var p in puffs)
            {
                if (p.kind != FxCall) continue;
                float u = Mathf.Clamp01(p.age / FxLife[FxCall]);
                float f = (1f - u) * (1f - u) * callFlashIntensity;
                glowCands.Add(new GlowCand { d2 = (p.pos - camPos).sqrMagnitude * 0.5f, pos = new Vector4(p.pos.x, p.pos.y, p.pos.z, 7f * p.size),
                                             col = new Vector4(CallColour.r * f, CallColour.g * f, CallColour.b * f, 0) });
            }
            glowCands.Sort((x, y) => x.d2.CompareTo(y.d2));
            int n = Mathf.Min(MaxGlow, glowCands.Count);
            for (int i = 0; i < n; i++)
            {
                var gp = glowCands[i].pos; var cp = Curved(new Vector3(gp.x, gp.y, gp.z));
                glowPos[i] = new Vector4(cp.x, cp.y, cp.z, gp.w); glowCol[i] = glowCands[i].col;
            }
            for (int i = n; i < MaxGlow; i++) { glowPos[i] = Vector4.zero; glowCol[i] = Vector4.zero; }
            Shader.SetGlobalVectorArray(GlowPosId, glowPos);
            Shader.SetGlobalVectorArray(GlowColId, glowCol);
            Shader.SetGlobalFloat(GlowCountId, n);
            glowCands.Clear();
        }

        void InitTraits()
        {
            int total = data.species.Count + PersonalSlots + MorphSlots;
            spGenes = new float[total][];
            traits = new Traits[total];
            for (int i = 0; i < total; i++) spGenes[i] = new float[data.geneNames.Count];
            InitVoiceGenes(total);
            data.geneIndex.TryGetValue("size", out iSize); data.geneIndex.TryGetValue("gas_sac", out iGas);
            data.geneIndex.TryGetValue("wings", out iWings); data.geneIndex.TryGetValue("jump_legs", out iJump);
            if (!data.geneIndex.TryGetValue("glow", out iGlow)) iGlow = -1;
            if (!data.geneIndex.ContainsKey("size")) iSize = -1;
            if (!data.geneIndex.ContainsKey("gas_sac")) iGas = -1;
            if (!data.geneIndex.ContainsKey("wings")) iWings = -1;
            if (!data.geneIndex.ContainsKey("jump_legs")) iJump = -1;
            if (!data.geneIndex.TryGetValue("body_len", out iBlen)) iBlen = -1;
            if (!data.geneIndex.TryGetValue("body_depth", out iDepth)) iDepth = -1;
            if (!data.geneIndex.TryGetValue("fat", out iFat)) iFat = -1;
            if (!data.geneIndex.TryGetValue("diet", out iDiet)) iDiet = -1;
            if (!data.geneIndex.TryGetValue("social", out iSocial)) iSocial = -1;
            if (!data.geneIndex.TryGetValue("r", out iR) || !data.geneIndex.TryGetValue("g", out iG) || !data.geneIndex.TryGetValue("b", out iB)) iR = iG = iB = -1;
        }

        void SpeciesTraits(int s, float tick)
        {
            var g = spGenes[s];
            if (!GenomeFor(s, tick, g)) return;
            float G(int i) => i >= 0 && i < g.Length ? g[i] : 0f;
            float S = Mathf.Pow(Mathf.Max(0.3f, iSize >= 0 ? G(iSize) : 1f), 0.6f) * bodyScale;
            float gas = G(iGas), wings = G(iWings);
            traits[s] = new Traits
            {
                S = S,
                floatHeight = gas >= 1f ? Mathf.Clamp((gas - 0.8f) * 0.6f, 0.1f, 1.2f) * S : 0f,   // matches GAS_FLOAT in the sim
                glider = wings > 0.05f && wings < 0.7f,                                        // below WING_FLIGHT (0.7): glides
                jump = G(iJump),
                diet = Mathf.Clamp01(G(iDiet)),
                social = Mathf.Clamp01(G(iSocial)),
            };
            VoiceTraits(s, g);
        }

        // ------------------------------------------------------------ effects: burrow mounds and ink clouds
        Mesh moundMesh;
        Matrix4x4[] moundMatrices = new Matrix4x4[64];
        int moundCount;
        const int FxInk = 0, FxBlood = 1, FxDust = 2, FxSpirit = 3, FxBirth = 4, FxCall = 5, FxSplash = 6, FxHit = 7, FxKinds = 8;
        static readonly float[] FxLife = { 1.6f, 0.9f, 1.4f, 2.2f, 0.8f, 1.1f, 0.75f, 0.35f };
        public const float YoungTicks = 500f;     // the sim's YOUNG
        struct Puff { public Vector3 pos; public float age, size; public int kind; public Quaternion q; }   // q: local frame (up = q * y)
        readonly List<Puff> puffs = new List<Puff>();
        readonly Matrix4x4[][] fxMatrices = new Matrix4x4[FxKinds][];
        readonly int[] fxCount = new int[FxKinds];
        Mesh[] fxMesh;

        static Mesh FlatMesh(Prim p, Color c0, Color c1, float lowerCut, int seed)
        {
            var rng = new System.Random(seed);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            for (int i = 0; i < p.t.Length; i += 3)
            {
                Vector3 a = p.v[p.t[i]], b = p.v[p.t[i + 1]], cc = p.v[p.t[i + 2]];
                if ((a.y + b.y + cc.y) / 3f < lowerCut) continue;
                var nn = Vector3.Cross(b - a, cc - a).normalized;
                Color32 col = Color.Lerp(c0, c1, (float)rng.NextDouble());
                int o = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); n.Add(nn); n.Add(nn); n.Add(nn); c.Add(col); c.Add(col); c.Add(col);
                t.Add(o); t.Add(o + 1); t.Add(o + 2);
            }
            var m = new Mesh();
            m.SetVertices(v); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateBounds();
            return m;
        }

        void AddMound(Matrix4x4 m)
        {
            if (moundCount == moundMatrices.Length) Array.Resize(ref moundMatrices, moundCount * 2);
            moundMatrices[moundCount++] = m;
        }

        void Spawn(int kind, Vector3 pos, float size) => Spawn(kind, pos, size, Quaternion.identity);

        void Spawn(int kind, Vector3 pos, float size, Quaternion q)
        {
            if (puffs.Count < 600) puffs.Add(new Puff { pos = pos, age = 0f, size = size, kind = kind, q = q });
        }

        void AddFx(int kind, Matrix4x4 m)
        {
            if (fxMatrices[kind] == null) fxMatrices[kind] = new Matrix4x4[64];
            if (fxCount[kind] == fxMatrices[kind].Length) Array.Resize(ref fxMatrices[kind], fxCount[kind] * 2);
            fxMatrices[kind][fxCount[kind]++] = m;
        }

        // ------------------------------------------------------------ birth and death
        const float BirthTicks = 40f;
        const int KillTicks = 50, NaturalTicks = 90;
        readonly HashSet<int> deathFx = new HashSet<int>();

        static float EaseOutBack(float u)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(u - 1f, 3) + c1 * Mathf.Pow(u - 1f, 2);
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        /// <summary>Animals that died in the last few ticks: killed ones are knocked over with a burst of red,
        /// starved ones slump down in a puff of dust, old ones lie down as pale wisps rise; then they sink away.</summary>
        readonly List<Vector3> corpses = new List<Vector3>();   // where the dead lie (last frame), for scavengers to eat at

        void DrawDying(float tick, Vector3 cameraTarget, Vector3 camPos, float lod2)
        {
            corpses.Clear();
            int t = Mathf.FloorToInt(tick);
            data.DeathRange(t - NaturalTicks, t, out int from, out int to);
            if (to - from > 3000) from = to - 3000;           // fast-forwarding: only the latest few thousand
            for (int k = from; k < to; k++)
            {
                int id = data.deathIds[k], died = data.deathTicks[k];
                int cause = data.cause[id];
                if (cause == Sim.SimRun.CAUSE_REMADE) continue;      // remade at the den: it lives on in its new body, no corpse
                bool killed = cause == 3;
                float dur = killed ? KillTicks : NaturalTicks;
                float u = (tick - died) / dur;
                if (u < 0f || u >= 1f) continue;
                if (!data.LastSeen(id, died, out var a)) continue;
                if (a.species >= parts.Length) continue;
                if (highlightSpecies >= 0 && a.species != highlightSpecies) continue;
                var tr = traits[a.species];
                var spot = world.SpotAt(a, cameraTarget);
                float ground = spot.ground;
                var pos = world.At(spot, ground);
                bool near = (pos - camPos).sqrMagnitude <= lod2;
                corpses.Add(pos);                                  // every death leaves a carcass
                if (cullOffscreen && a.species < speciesRad.Length)
                {
                    float rr = speciesRad[a.species] * bodyScale;
                    if (!EvoCull.Visible(world.At(spot, ground + 0.5f * rr), rr)) { deathFx.Add(id); continue; }   // out of view: no body, no puff
                }
                var list = near ? parts[a.species] : partsLo[a.species];
                if (list.Count == 0) list = near ? partsLo[a.species] : parts[a.species];
                if (list.Count == 0) continue;
                float top = list[0].info.kind == "body" ? list[0].mesh.bounds.max.y * bodyScale : 0.8f * tr.S;
                float face = poses.TryGetValue(id, out var pz) ? pz.face : a.moveHeading;
                float roll, hopUp, sink, squash = 1f;
                if (killed)
                {
                    float hit = Mathf.Clamp01(u * 2.5f);
                    roll = 90f * (1f - (1f - hit) * (1f - hit));
                    hopUp = Mathf.Sin(hit * Mathf.PI) * 0.35f * tr.S;
                    sink = Smooth(0.55f, 1f, u) * top * 1.15f;
                }
                else
                {
                    roll = 90f * Smooth(0f, 0.45f, u);
                    hopUp = 0f;
                    squash = Mathf.Lerp(1f, 0.75f, Smooth(0.1f, 0.5f, u));
                    sink = Smooth(0.5f, 1f, u) * top * 1.15f;
                }
                if (deathFx.Add(id))
                {
                    int kind = killed ? FxBlood : cause == 1 ? FxDust : FxSpirit;
                    Spawn(kind, world.At(spot, ground + top * 0.5f), tr.S, spot.q);
                }
                var rot = Quaternion.AngleAxis(-face * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(roll * ((id & 1) == 0 ? 1 : -1), Vector3.right);
                var body = Matrix4x4.TRS(world.At(spot, ground + hopUp - sink), spot.q * rot, new Vector3(1f, squash, 1f) * bodyScale);
                foreach (var p in list)
                {
                    if (p.count == p.matrices.Length) { Array.Resize(ref p.matrices, p.matrices.Length * 2); Array.Resize(ref p.recol, p.matrices.Length); Array.Resize(ref p.flexA, p.matrices.Length); Array.Resize(ref p.flexB, p.matrices.Length); }
                    p.recol[p.count] = Vector4.zero;
                    p.flexA[p.count] = p.flexB[p.count] = Vector4.zero;
                    p.matrices[p.count++] = body;
                }
            }
            if (deathFx.Count > 20000) deathFx.Clear();
        }

        void DrawEffects(float dt, bool submit)
        {
            if (moundMesh == null)
            {
                moundMesh = FlatMesh(Prim.Icosphere(1), EvoPalette.Get(3, 0f), EvoPalette.Get(4, 0f), -0.1f, 3);
                var ico = Prim.Icosphere(1);
                fxMesh = new[]
                {
                    FlatMesh(ico, EvoPalette.Get(0, 0f), EvoPalette.Get(44, 0f), -2f, 5),          // ink
                    FlatMesh(ico, EvoPalette.Get(14, 0.25f), EvoPalette.Get(15, 0.35f), -2f, 6),    // blood (a little glow)
                    FlatMesh(ico, EvoPalette.Get(38, 0f), EvoPalette.Get(8, 0f), -2f, 7),         // dust
                    FlatMesh(ico, EvoPalette.Get(8, 0.6f), EvoPalette.Get(9, 0.8f), -2f, 8),                  // pale wisps
                    FlatMesh(ico, EvoPalette.Get(28, 0.7f), EvoPalette.Get(9, 0.9f), -2f, 9),                // birth sparkles
                    FlatMesh(Prim.Icosphere(0), EvoPalette.Get(18, 0.9f), EvoPalette.Get(28, 1f), -2f, 10), // alarm call ring
                    FlatMesh(Prim.Icosphere(0), EvoPalette.Get(40, 0.15f), EvoPalette.Get(9, 0.3f), -2f, 11), // water shaken off
                    FlatMesh(Prim.Icosphere(0), EvoPalette.Get(9, 0.7f), EvoPalette.Get(28, 0.9f), -2f, 12),  // a blow landing
                };
            }
            Array.Clear(fxCount, 0, FxKinds);
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                var p = puffs[i];
                p.age += dt;
                float life = FxLife[p.kind];
                if (p.age > life) { puffs.RemoveAt(i); continue; }
                puffs[i] = p;
                float u = p.age / life;
                switch (p.kind)
                {
                    case FxInk:        // billows out, drifts up a little and shrinks away
                    {
                        float grow = Mathf.Sin(Mathf.Min(1f, u * 1.6f) * Mathf.PI * 0.5f) * (1f - Mathf.Pow(u, 3f));
                        for (int b = 0; b < 9; b++)
                        {
                            float a = b * 2.399f + p.pos.x;
                            float r = 0.25f + 0.9f * u * (0.6f + 0.4f * ((b * 7) % 5) / 4f);
                            var off = new Vector3(Mathf.Cos(a) * r, 0.15f + 0.12f * (b % 3) + 0.35f * u, Mathf.Sin(a) * r) * p.size;
                            AddFx(FxInk, Matrix4x4.TRS(p.pos + p.q * off, p.q * Quaternion.Euler(b * 37 + u * 90, b * 53, 0), Vector3.one * (0.16f + 0.08f * (b % 3)) * grow * p.size));
                        }
                        break;
                    }
                    case FxBlood:      // a quick burst of red droplets that arc out and fall
                        for (int b = 0; b < 10; b++)
                        {
                            float a = b * 2.399f + p.pos.z;
                            float sp = 0.8f + 0.5f * ((b * 3) % 4) / 3f;
                            var off = new Vector3(Mathf.Cos(a) * sp * u * 1.4f, (1.6f * u - 2.2f * u * u) * sp, Mathf.Sin(a) * sp * u * 1.4f) * p.size;
                            AddFx(FxBlood, Matrix4x4.TRS(p.pos + p.q * off, p.q, Vector3.one * 0.07f * (1f - u * 0.6f) * p.size));
                        }
                        break;
                    case FxDust:       // a low ring of dust that spreads and settles
                        for (int b = 0; b < 8; b++)
                        {
                            float a = b * 0.785f + p.pos.x;
                            var off = new Vector3(Mathf.Cos(a) * (0.3f + 0.9f * u), 0.1f + 0.15f * Mathf.Sin(u * Mathf.PI), Mathf.Sin(a) * (0.3f + 0.9f * u)) * p.size;
                            AddFx(FxDust, Matrix4x4.TRS(p.pos + p.q * (off - Vector3.up * 0.3f * p.size), p.q * Quaternion.Euler(b * 40, b * 70, 0),
                                                        new Vector3(1.3f, 0.5f, 1.3f) * 0.11f * Mathf.Sin(u * Mathf.PI) * p.size));
                        }
                        break;
                    case FxSpirit:     // a few pale glowing motes drift slowly upward
                        for (int b = 0; b < 5; b++)
                        {
                            float a = b * 1.256f + p.pos.z;
                            var off = new Vector3(Mathf.Cos(a + u * 2f) * 0.3f, u * 1.6f + b * 0.12f, Mathf.Sin(a + u * 2f) * 0.3f) * p.size;
                            AddFx(FxSpirit, Matrix4x4.TRS(p.pos + p.q * off, p.q, Vector3.one * 0.05f * Mathf.Sin(u * Mathf.PI) * p.size));
                        }
                        break;
                    case FxCall:       // a ring of glowing beads spreads out and fades (twice, like a pulse)
                        for (int ring = 0; ring < 2; ring++)
                        {
                            float uu = u * 1.25f - ring * 0.25f;
                            if (uu <= 0f || uu >= 1f) continue;
                            float rad = (0.4f + 3.2f * uu) * p.size;
                            for (int b = 0; b < 18; b++)
                            {
                                float a = b * 0.349f + ring * 0.17f;
                                AddFx(FxCall, Matrix4x4.TRS(p.pos + p.q * new Vector3(Mathf.Cos(a) * rad, 0.1f * Mathf.Sin(uu * Mathf.PI), Mathf.Sin(a) * rad), p.q,
                                                            Vector3.one * 0.06f * (1f - uu) * p.size));
                            }
                        }
                        break;
                    case FxSplash:     // drops flung out sideways from a shaking body, arcing down
                        for (int b = 0; b < 14; b++)
                        {
                            float a = b * 2.399f + p.pos.x * 3f;
                            float sp = 0.7f + 0.6f * ((b * 5) % 7) / 6f;
                            var off = new Vector3(Mathf.Cos(a) * sp * u * 1.6f, (0.9f * u - 1.8f * u * u) * sp + 0.1f * Mathf.Sin(a * 2f), Mathf.Sin(a) * sp * u * 1.6f) * p.size;
                            AddFx(FxSplash, Matrix4x4.TRS(p.pos + p.q * off, p.q, Vector3.one * 0.045f * (1f - u * 0.5f) * p.size));
                        }
                        break;
                    case FxHit:        // a blow lands: pale shards burst out fast and are gone, round a quick flash
                    {
                        float e = 1f - u;
                        for (int b = 0; b < 9; b++)
                        {
                            float a = b * 2.399f + p.pos.y * 5f, el = 0.5f * Mathf.Sin(b * 1.7f);
                            var dir = new Vector3(Mathf.Cos(a) * Mathf.Cos(el), Mathf.Sin(el) + 0.25f, Mathf.Sin(a) * Mathf.Cos(el));
                            var off = dir * (0.15f + 0.9f * Mathf.Sqrt(u)) * p.size;
                            AddFx(FxHit, Matrix4x4.TRS(p.pos + p.q * off, p.q * Quaternion.LookRotation(dir), new Vector3(0.025f, 0.025f, 0.11f * e) * p.size));
                        }
                        AddFx(FxHit, Matrix4x4.TRS(p.pos, p.q, Vector3.one * 0.18f * Mathf.Sin(Mathf.Min(1f, u * 3f) * Mathf.PI) * p.size));
                        break;
                    }
                    case FxBirth:      // bright little sparkles pop outward
                        for (int b = 0; b < 7; b++)
                        {
                            float a = b * 0.898f + p.pos.x;
                            var off = new Vector3(Mathf.Cos(a), 0.6f + 0.3f * Mathf.Sin(b), Mathf.Sin(a)) * (0.2f + 0.5f * u) * p.size;
                            AddFx(FxBirth, Matrix4x4.TRS(p.pos + p.q * off, p.q, Vector3.one * 0.05f * (1f - u) * p.size));
                        }
                        break;
                }
            }
            if (!submit) return;
            for (int s = 0; s < moundCount; s += 1023)
            {
                int c = Mathf.Min(1023, moundCount - s);
                var r = rp; r.worldBounds = EvoCull.InstanceBounds(moundMatrices, s, c, moundMesh.bounds);
                Graphics.RenderMeshInstanced(r, moundMesh, 0, moundMatrices, c, s);
            }
            for (int k = 0; k < FxKinds; k++)
                for (int s = 0; s < fxCount[k]; s += 1023)
                {
                    int c = Mathf.Min(1023, fxCount[k] - s);
                    var r = rp; r.worldBounds = EvoCull.InstanceBounds(fxMatrices[k], s, c, fxMesh[k].bounds);
                    Graphics.RenderMeshInstanced(r, fxMesh[k], 0, fxMatrices[k], c, s);
                }
        }

        /// <summary>Could this animal (its body, its shadow, the light it glows) show on screen this frame?</summary>
        bool OnScreen(in AnimalState a, in EvoWorld.Spot spot, in Traits tr, float birthScaleMax)
        {
            float r = (a.species < speciesRad.Length ? speciesRad[a.species] : 1f) * birthScaleMax + 0.2f;
            float h = a.flying ? 3.5f : tr.floatHeight > 0f ? tr.floatHeight + 0.3f : 0f;
            if (a.leaping) r += 0.9f * tr.S;
            if (data.IsPlanet)
            {   // round the back of the globe (as the plants): the frustum reaches through the planet
                var cp = EvoCull.CamPos; var gp = world.At(spot, spot.ground);
                if ((gp - cp).sqrMagnitude > 1600f && Vector3.Dot(gp.normalized, cp) < data.planet.R * 0.97f) return false;
            }
            if (EvoCull.Visible(world.At(spot, spot.ground + h + 0.5f * r), r)) return true;
            // a glowing animal lights the ground round it: the light can be on screen when the animal isn't
            if (iGlow >= 0 && iGlow < spGenes[a.species].Length && spGenes[a.species][iGlow] >= 0.1f)
                return EvoCull.Visible(world.At(spot, spot.ground + h), glowLightRadius * 1.2f * tr.S, false);
            return false;
        }

        int mpbUsed;

        // profiling: the animal loop's parts (EvoFrameProfile), only while EvoFrameProf is on
        public static readonly long[] loopT = new long[14]; public static int loopN;
        public static readonly string[] loopNames = { "cull", "gait+pose", "eat targets", "idle+fight", "flex+head+lean", "part matrices", "held+eaten", "culled onscreen-test+rest", "[pre: pose+died]", "[SpotAt]", "[fight tgt]", "[fruit tgt]", "[water/carcass tgt]", "far replay" };
        static void Lp(int i, ref long t) { if (!EvoFrameProf.on) return; long n = System.Diagnostics.Stopwatch.GetTimestamp(); loopT[i] += n - t; t = n; }

        public static bool skipSubmit;                     // profiling only: leave the parts undrawn (EvoFrameProfile -profAlt)

        void Submit(List<Part>[] lists)
        {
            if (skipSubmit) return;
            if (EvoBRG.Use)
            {   // one BatchRendererGroup for every part (EvoBRG): each instance with its colour and flex
                var brg = EvoBRG.Current;
                for (int s = 0; s < lists.Length; s++)
                {
                    if (lists != parts && ReferenceEquals(lists[s], parts[s])) continue;
                    foreach (var p in lists[s])
                    {
                        if (p.count == 0) continue;
                        int g = brg.Group(p.mesh, material, true, 1.5f, 0.5f);       // flex bends within the part
                        brg.AddRange(g, p.matrices, p.recol, p.flexA, p.flexB, p.count);
                        EvoFrameProf.Draw(EvoFrameProf.D_CREATURES, p.count);
                    }
                }
                return;
            }
            if (lists == parts) mpbUsed = 0;
            for (int s = 0; s < lists.Length; s++)
            {
                if (lists != parts && ReferenceEquals(lists[s], parts[s])) continue;   // same list, already drawn
                foreach (var p in lists[s])
                    for (int start = 0; start < p.count; start += 1023)
                    {
                        int n = Mathf.Min(1023, p.count - start);
                        // each draw call gets its own block holding its instances' recolours (the call keeps a copy)
                        if (mpbUsed == mpbs.Length) { Array.Resize(ref mpbs, Mathf.Max(64, mpbs.Length * 2)); Array.Resize(ref mpbLen, mpbs.Length); }
                        int li = sizedArrays ? 0 : ArrLens.Length - 1; while (ArrLens[li] < n) li++;
                        int len = ArrLens[li];
                        var recolBuf = recolArr[li] ??= new Vector4[len];
                        var flexABuf = flexAArr[li] ??= new Vector4[len];
                        var flexBBuf = flexBArr[li] ??= new Vector4[len];
                        var mpb = mpbs[mpbUsed] ??= new MaterialPropertyBlock();
                        if (mpbLen[mpbUsed] != len) { mpb.Clear(); mpbLen[mpbUsed] = len; }   // an array's length is fixed until Clear
                        mpbUsed++;
                        // entries past n belong to no instance (the call draws n): left as they were
                        Array.Copy(p.recol, start, recolBuf, 0, n);
                        mpb.SetVectorArray(RecolId, recolBuf);
                        Array.Copy(p.flexA, start, flexABuf, 0, n); Array.Copy(p.flexB, start, flexBBuf, 0, n);
                        mpb.SetVectorArray(FlexAId, flexABuf); mpb.SetVectorArray(FlexBId, flexBBuf);
                        var r = rp; r.matProps = mpb; r.worldBounds = EvoCull.InstanceBounds(p.matrices, start, n, p.mesh.bounds, 0.5f, 1.5f);   // flex bends within the part
                        Graphics.RenderMeshInstanced(r, p.mesh, 0, p.matrices, n, start); EvoFrameProf.Draw(EvoFrameProf.D_CREATURES, n);
                    }
            }
        }

        /// <summary>World position of an animal (for the camera to follow / pick).</summary>
        public Vector3 WorldPos(in AnimalState a, Vector3 cameraTarget)
        {
            var spot = world.SpotAt(a, cameraTarget);
            return world.At(spot, spot.ground + (a.flying ? 3f : 0f));
        }

        public void ResetPoses() { poses.Clear(); deathFx.Clear(); puffs.Clear(); nearPrev.Clear(); nearNow.Clear(); nearIndex.Clear(); }
    }
}
