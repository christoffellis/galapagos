using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static EvolutionReplay.MiniJson;

namespace EvolutionReplay
{
    /// <summary>One saved moment: every animal alive at that tick.</summary>
    public sealed class Snapshot
    {
        public int tick, n;
        public int[] ids;
        public ushort[] x, y;
        public short[] px, py, pz;        // planet runs: unit position * 32767 (sim space)
        public byte[] heading, flags, energy;
        public Dictionary<int, int> index;
    }

    public sealed class PartInfo
    {
        public string kind;           // body, leg, wing
        public bool hasPivot;
        public Vector3 pivot;
        public float phase, side = 1, length = 1;
        // legs split at the knee (built from genes): the thigh knows its knee and resting foot (body space) and pair
        // index; the shin ("shin") points back at its thigh
        public bool ik;
        public bool upDown;                  // a tail with horizontal flukes: it strokes up and down, not side to side
        public bool dangle;                  // a leg the posture lifted off the ground: it swings (LegFK) instead of stepping
        public Vector3 knee, foot;
        public int pair;
        public PartInfo parent;
        // limb chains (fresh builds only, for the den creator): which chain slot this part belongs to (-1 none), and
        // where a chain segment ends (body space)
        [NonSerialized] public int chain = -1;
        [NonSerialized] public Vector3 tip;
        // a leg's thigh: the joints its shin bends at between the knee and the foot (the hock, a fetlock: body space, on the
        // shin), so the den studio's bones follow the leg as drawn
        [NonSerialized] public Vector3[] mids;
        // scratch: the shin's motion, worked out with its thigh's (also a head's or a chain segment's turn). One copy per
        // pose worker (EvoCreatures poses animals' parts on several threads at once; PoseSlot says which copy this thread uses)
        [NonSerialized] Matrix4x4[] shinL; [NonSerialized] bool[] shinS;
        public ref Matrix4x4 shinLocal { get { if (shinL == null) EnsureScratch(); return ref shinL[PoseSlot]; } }
        public ref bool shinSet { get { if (shinS == null) EnsureScratch(); return ref shinS[PoseSlot]; } }
        /// <summary>Allocate the scratch copies now (on the main thread, before the workers share this part).</summary>
        public void EnsureScratch() { if (shinL == null) { shinS = new bool[PoseSlots]; shinL = new Matrix4x4[PoseSlots]; } }
        [ThreadStatic] public static int PoseSlot;
        public const int PoseSlots = 8;
        public int nv, nt;
        public int oPos, oNrm, oCol, oIdx;
    }

    public sealed class SpeciesInfo
    {
        public int index;
        public string name, common, meshFile, meshFileLo;
        [System.NonSerialized] public string autoName;     // the generated alien name (name, unless the player renamed it)
        public Color colour;
        public float[] pop;
        public int peak, founded;
        public List<string> change = new List<string>();
        public List<PartInfo> parts = new List<PartInfo>();
        public List<PartInfo> partsLo = new List<PartInfo>();     // light meshes for distant animals (may be empty)
        public int seed;              // founder id: fixes the random details of its body (leaf angles, spots)
        public float[] founderGenes;  // genome of the founder (fallback when there are no genome curves)
        public int parent = -1;       // the species it branched from (-1: a root)
    }

    /// <summary>An animal at a moment between two snapshots (positions interpolated).</summary>
    public struct AnimalState
    {
        public int id, species;
        public float x, y;            // sim coordinates (world units), 0..worldSize (flat runs)
        public Vector3 p;             // planet runs: position on the sphere (Unity space, radius R)
        public float speed;           // world units per tick
        public float moveHeading;     // direction of travel (radians, sim convention), valid if moving
        public bool moving, flying;
        public bool steered;          // live: the player is turning it (it turns on the spot, facing moveHeading)
        public bool leaping;          // mid-leap (jumping legs) during this snapshot interval
        public bool inked;            // squirted ink just now
        public bool burrowed;         // dug in (digging claws)
        public bool calling;          // giving an alarm call
        public byte act;              // what it's doing (runs since Nov 2026): 0 nothing, 1 eating from a plant, 2 eating a
                                      // carcass, 3 drinking, 4 biting
        public float energy;          // 0..1
    }

    /// <summary>Reads a run's replay/ folder written by sim.py + replay.py --prepare-only.</summary>
    /// <summary>A notable moment from the sim. a/b are animal ids (a: the one attacked, or the caller /
    /// parent; b: the attacker), extra: group size for calls, litter size for litters.</summary>
    public struct StoryEvent
    {
        public const int Kill = 4, Ink = 5, Alarm = 6, Confused = 7, Pack = 8, Ambush = 9, Litter = 10;
        // nests: Hatch a = one of the hatchlings, b = nest type, extra = how many; Raid a = the raider, b = the parent, extra = nest type
        public const int Hatch = 15, Raid = 16;
        // fire: Wildfire = a wildfire that took hold (p: its front, extra: cells burning); Eruption = a volcano erupts (p: its crater, extra: lava flows)
        public const int Wildfire = 17, Eruption = 18;
        /// <summary>A moment that happens at a place, with no animal to follow (plants, fire).</summary>
        public bool IsPlace => IsPlant || type == Wildfire || type == Eruption;
        // plant moments: a = the plant's slot, b = how its seed got there, extra = latitude x 1000 / distance
        public const int PlantFrontier = 11, RiverSeed = 12, FarSeed = 13, PlantForm = 14;
        public bool IsPlant => type >= PlantFrontier && type <= PlantForm;
        public int tick, type, a, b, extra;
        public float x, y;
        public Vector3 p;              // planet runs: where (Unity space)
    }

    public sealed partial class ReplayData
    {
        public string runDir, replayDir, runName;
        public float worldSize, lakeInner, lakeOuter;
        // planet runs: the world is a sphere (EvoPlanet), water on a cube map of waterNW cells per face edge
        public EvoPlanet planet;
        public bool IsPlanet => planet != null;
        public int waterNW, waterCells;
        public readonly List<Vector3> bushP = new List<Vector3>();      // planet: plant positions (Unity space)
        public readonly List<List<KeyValuePair<int, Vector3>>> bushMovesP = new List<List<KeyValuePair<int, Vector3>>>();
        public struct DamP { public Vector3 p, t; public float fill; }
        public readonly List<List<DamP>> damsP = new List<List<DamP>>();
        public bool[] islandCell;
        public float[] elevation;              // planet: ground height above the radius, per water cell
        public float[] rain;                   // planet: the climate's mean rainfall 0..1, per water cell (runs with the rain map; else null)
        public short[] waterSurfFrames;        // planet: water surface height x 20, per cell per frame
        public sbyte[] stillFrames;            // planet: signed distance to standing water (sea, lakes, ponds) x 4, per cell per frame
        public readonly List<float[]> riverFrames = new List<float[]>();   // planet: the rivers as lines, per frame (PlanetWater.RiverLines)
        readonly Dictionary<int, float[]> decodedStill = new Dictionary<int, float[]>();
        readonly Dictionary<int, List<RiverLine>> decodedRivers = new Dictionary<int, List<RiverLine>>();
        public float waterSurfScale = 0.05f;
        readonly Dictionary<int, float[]> decodedSurf = new Dictionary<int, float[]>();
        // water map (runs with random lakes and streams): signed distance to the shore, > 0 in water
        public float[] waterSd;
        public int waterN;
        public float waterRes = 2f;
        // meandering streams: one water map per epoch (int8, waterScale units), frame k from tick k * waterEvery
        public sbyte[] waterFrames;
        public int waterFrameCount, waterEvery;
        /// <summary>Live play keeps only the last few water epochs: the first one still held (frames before it are gone).</summary>
        public int waterBase;
        public float waterScale = 0.25f;
        public int waterFrame;                 // the frame waterSd holds now
        readonly Dictionary<int, float[]> decodedWater = new Dictionary<int, float[]>();
        // plants over time: where each one is (they die back and sprout elsewhere) and how laden it is
        public readonly List<List<KeyValuePair<int, Vector2>>> bushMoves = new List<List<KeyValuePair<int, Vector2>>>();
        public byte[] bushTrack;               // per sample: fullness[NB] (0..250, 255 dead), vigour[NB]
        // dams on the streams, per water epoch: x, y, angle across the stream, how full the pond behind is
        public readonly List<List<Vector4>> dams = new List<List<Vector4>>();
        // notable moments (kills, pack hunts, ambushes, ink escapes, herds confusing a hunter, alarm calls, litters)
        public StoryEvent[] story = new StoryEvent[0];
        public int bushTrackEvery, bushTrackCount;
        public int bushTrackBase;              // live play: samples before this are dropped (bushTrack starts at this sample)
        /// <summary>Bytes per plant per sample in bushTrack: 2 (fullness, vigour) or 3 (+ size: how grown, which a
        /// suppressed sapling holds; SimRun.GrowSaplings).</summary>
        public int bushTrackCh = 2;
        // life: when each animal (by id) was born and died, and how (0 alive, 1 starved, 2 old age, 3 killed)
        public int[] born, died;
        public byte[] cause;
        public int[] deathTicks, deathIds;     // every death, sorted by tick
        public int every, chunkSnaps, chunkCount, snapshotCount, endTick;
        /// <summary>The tick the species' population curves (SpeciesInfo.pop) end at: the last analysis.</summary>
        public int popEnd;
        public readonly List<SpeciesInfo> species = new List<SpeciesInfo>();
        public byte[] speciesOf;
        // each species' average genome over time: [species][sample][gene], sample k = tick k * genomeEvery
        public float[] genomes;
        public int genomeEvery, genomeSamples;
        public readonly List<string> geneNames = new List<string>();
        public readonly Dictionary<string, int> geneIndex = new Dictionary<string, int>();
        public bool HasGenomes => genomes != null || species.Exists(s => s.founderGenes != null);
        public readonly List<Vector3> bushes = new List<Vector3>();     // x, y (sim), kind index
        // evolving plants (planet runs): every life of each plant slot in order: when it took root, where,
        // its kind, how its seed got there (0 wind, 1 animal, 2 runner, 3 river, 4 start) and its genes
        public struct PlantLife
        {
            public int tick; public Vector3 p; public byte kind, mode; public byte[] g;
            /// <summary>An L-system tree's genome (SimRun.Trees, tree_genomes.bin): the replay regrows the tree from it. Null for other plants.</summary>
            public Trees.TreeGenome tree;
        }
        public List<PlantLife>[] plantLives;
        public readonly List<string> plantGeneNames = new List<string>();
        public float[] plantGeneLo, plantGeneHi;
        public bool HasPlantGenes => plantLives != null;
        public float PlantGene(in PlantLife l, int k) => plantGeneLo[k] + l.g[k] / 255f * (plantGeneHi[k] - plantGeneLo[k]);

        /// <summary>Which life of plant slot b is current at a tick.</summary>
        public int PlantLifeIndex(int b, float tick)
        {
            var l = plantLives[b];
            int lo = 0, hi = l.Count - 1;
            while (lo < hi) { int m = (lo + hi + 1) >> 1; if (l[m].tick <= tick) lo = m; else hi = m - 1; }
            return lo;
        }
        public PlantLife PlantAt(int b, float tick) => plantLives[b][PlantLifeIndex(b, tick)];

        /// <summary>L-system trees (SimRun.Trees): attach each tree's genome to its plant life (same slot and birth tick).</summary>
        void LoadTrees(string runDir)
        {
            string f = Path.Combine(runDir, "tree_genomes.bin");
            if (!File.Exists(f)) return;
            using var br = new BinaryReader(new MemoryStream(ReadShared(f)));
            int n = 0;
            while (br.BaseStream.Position < br.BaseStream.Length)
            {
                int tick; int slot; Trees.TreeGenome g;
                try { tick = br.ReadInt32(); slot = br.ReadInt16(); g = Trees.TreeGenome.Read(br); }
                catch (EndOfStreamException) { break; }       // a live run's file can end mid-record
                if (slot < 0 || slot >= plantLives.Length) continue;
                var lives = plantLives[slot];
                for (int i = lives.Count - 1; i >= 0; i--)
                    if (lives[i].tick == tick) { var l = lives[i]; l.tree = g; lives[i] = l; n++; break; }
            }
            Debug.Log($"[EvolutionReplay] {n} L-system trees");
        }
        public readonly List<string> bushKinds = new List<string>();
        public readonly List<KeyValuePair<int, string>> events = new List<KeyValuePair<int, string>>();
        public readonly List<KeyValuePair<int, string>> unlocks = new List<KeyValuePair<int, string>>();

        readonly Dictionary<int, Snapshot[]> chunks = new Dictionary<int, Snapshot[]>();
        readonly List<int> recent = new List<int>();
        const int MaxCachedChunks = 10;

        public int FirstTick => every;
        public int LastTick => snapshotCount * every;

        public static ReplayData Load(string runDir)
        {
            var r = new ReplayData { runDir = runDir, replayDir = Path.Combine(runDir, "replay") };
            string metaPath = Path.Combine(r.replayDir, "meta.json");
            if (!File.Exists(metaPath))
                throw new FileNotFoundException("No replay/meta.json. Run: python replay.py <run> --prepare-only", metaPath);
            var meta = O(Parse(File.ReadAllText(metaPath)));
            r.runName = S(Get(meta, "run"));
            r.endTick = I(Get(meta, "end")); r.popEnd = r.endTick;
            var world = O(Get(meta, "world"));
            r.worldSize = F(Get(world, "world"));
            r.lakeInner = F(Get(world, "lake_inner"));
            r.lakeOuter = F(Get(world, "lake_outer"));
            var pl = Get(world, "planet");
            EvoPlanet.Warm = 0f;                                  // (a planet run sets its own)
            if (pl != null) r.planet = EvoPlanet.FromJson(O(pl));
            var wat = Get(world, "water");
            if (wat != null)
            {
                var wo = O(wat);
                string wf = Get(wo, "file") != null ? Path.Combine(runDir, S(Get(wo, "file"))) : null;
                if (wf != null && File.Exists(wf))
                {
                    r.waterN = I(Get(wo, "n")); r.waterRes = F(Get(wo, "res"));
                    byte[] wb = ReadShared(wf);
                    r.waterSd = new float[wb.Length / 4];
                    Buffer.BlockCopy(wb, 0, r.waterSd, 0, wb.Length);
                }
                var dl = Get(wo, "dams");
                if (dl != null) foreach (var fd in L(dl))
                {
                    var lst = new List<Vector4>(); var lp = new List<DamP>();
                    foreach (var d in L(fd))
                    {
                        var q = L(d);
                        if (q.Count >= 7)   // planet: x y z, tangent x y z, fill
                            lp.Add(new DamP { p = EvoPlanet.ToUnity(new Vector3(F(q[0]), F(q[1]), F(q[2]))),
                                              t = EvoPlanet.ToUnity(new Vector3(F(q[3]), F(q[4]), F(q[5]))), fill = F(q[6]) });
                        else lst.Add(new Vector4(F(q[0]), F(q[1]), F(q[2]), F(q[3])));
                    }
                    r.dams.Add(lst); r.damsP.Add(lp);
                }
                if (r.planet != null)
                {
                    r.waterNW = I(Get(wo, "nw")); r.waterCells = 6 * r.waterNW * r.waterNW; r.waterRes = F(Get(wo, "res"));
                    r.islandCell = new bool[r.waterCells];
                    var el = Get(wo, "elevation");
                    if (el != null)
                    {
                        string ef = Path.Combine(runDir, S(Get(O(el), "file")));
                        if (File.Exists(ef)) { byte[] eb = ReadShared(ef); r.elevation = new float[eb.Length / 4]; Buffer.BlockCopy(eb, 0, r.elevation, 0, eb.Length); }
                    }
                    var ra = Get(wo, "rain");
                    if (ra != null)
                    {
                        string rf = Path.Combine(runDir, S(Get(O(ra), "file")));
                        if (File.Exists(rf)) { byte[] rb = ReadShared(rf); r.rain = new float[rb.Length / 4]; Buffer.BlockCopy(rb, 0, r.rain, 0, rb.Length); }
                    }
                    var su = Get(wo, "surface");
                    if (su != null)
                    {
                        var suo = O(su);
                        string sf = Path.Combine(runDir, S(Get(suo, "file")));
                        r.waterSurfScale = F(Get(suo, "scale"));
                        if (File.Exists(sf)) { byte[] sb = ReadShared(sf); r.waterSurfFrames = new short[sb.Length / 2]; Buffer.BlockCopy(sb, 0, r.waterSurfFrames, 0, sb.Length); }
                    }
                    var sto = Get(wo, "still");
                    if (sto != null)
                    {
                        string sf = Path.Combine(runDir, S(Get(O(sto), "file")));
                        if (File.Exists(sf)) { byte[] sb = ReadShared(sf); r.stillFrames = new sbyte[sb.Length]; Buffer.BlockCopy(sb, 0, r.stillFrames, 0, sb.Length); }
                    }
                    var rlo = Get(wo, "river_lines");
                    if (rlo != null)
                    {
                        string rf = Path.Combine(runDir, S(Get(O(rlo), "file")));
                        if (File.Exists(rf))
                        {
                            byte[] rb = ReadShared(rf);
                            for (int o = 0; o + 4 <= rb.Length;)
                            {
                                int n = BitConverter.ToInt32(rb, o); o += 4;
                                if (n < 0 || o + n * 4 > rb.Length) break;   // a frame still being written
                                var fl = new float[n]; Buffer.BlockCopy(rb, o, fl, 0, n * 4); o += n * 4;
                                r.riverFrames.Add(fl);
                            }
                        }
                    }
                    var ic = Get(wo, "island_cells");
                    if (ic != null) foreach (var c in L(ic)) { int k = I(c); if (k >= 0 && k < r.waterCells) r.islandCell[k] = true; }
                }
                var fr = Get(wo, "frames");
                if (fr != null)
                {
                    var fo = O(fr);
                    string ff = Path.Combine(runDir, S(Get(fo, "file")));
                    if (File.Exists(ff))
                    {
                        byte[] fb = ReadShared(ff);
                        r.waterFrames = new sbyte[fb.Length];
                        Buffer.BlockCopy(fb, 0, r.waterFrames, 0, fb.Length);
                        r.waterFrameCount = I(Get(fo, "count")); r.waterEvery = I(Get(fo, "every")); r.waterScale = F(Get(fo, "scale"));
                        int cellsPerFrame = r.planet != null ? r.waterCells : r.waterN * r.waterN;
                        r.waterFrameCount = Mathf.Min(r.waterFrameCount, fb.Length / cellsPerFrame);
                        r.waterSd = r.WaterFrame(0); r.waterFrame = 0;
                    }
                }
            }
            var kinds = Get(world, "bush_kinds");
            if (kinds != null) foreach (var k in L(kinds)) r.bushKinds.Add(S(k));
            else r.bushKinds.AddRange(new[] { "bush", "tree", "island", "kelp" });
            foreach (var b in L(Get(world, "bushes")))
            {
                var bl = L(b);
                if (r.planet != null)       // x y z kind
                {
                    r.bushP.Add(EvoPlanet.ToUnity(new Vector3(F(bl[0]), F(bl[1]), F(bl[2]))));
                    r.bushes.Add(new Vector3(0, 0, F(bl[3])));
                }
                else r.bushes.Add(new Vector3(F(bl[0]), F(bl[1]), bl.Count > 2 ? F(bl[2]) : 0));
                r.bushMoves.Add(null); r.bushMovesP.Add(null);
            }
            var mv = Get(world, "bush_moves");
            if (mv != null) foreach (var m in L(mv))
            {
                var ml = L(m); int b = I(ml[1]);
                if (b < 0 || b >= r.bushes.Count) continue;
                if (r.planet != null)
                {
                    if (r.bushMovesP[b] == null) r.bushMovesP[b] = new List<KeyValuePair<int, Vector3>>();
                    r.bushMovesP[b].Add(new KeyValuePair<int, Vector3>(I(ml[0]), EvoPlanet.ToUnity(new Vector3(F(ml[2]), F(ml[3]), F(ml[4])))));
                    continue;
                }
                if (r.bushMoves[b] == null) r.bushMoves[b] = new List<KeyValuePair<int, Vector2>>();
                r.bushMoves[b].Add(new KeyValuePair<int, Vector2>(I(ml[0]), new Vector2(F(ml[2]), F(ml[3]))));
            }
            var pgO = Get(world, "plant_genes");
            if (pgO != null && r.planet != null)
            {
                var po = O(pgO);
                foreach (var n in L(Get(po, "names"))) r.plantGeneNames.Add(S(n));
                var lo = L(Get(po, "lo")); var hi = L(Get(po, "hi"));
                r.plantGeneLo = new float[lo.Count]; r.plantGeneHi = new float[hi.Count];
                for (int k = 0; k < lo.Count; k++) { r.plantGeneLo[k] = F(lo[k]); r.plantGeneHi[k] = F(hi[k]); }
                int ng = lo.Count, nb = r.bushes.Count;
                var init = L(Get(po, "initial"));
                r.plantLives = new List<PlantLife>[nb];
                for (int b = 0; b < nb; b++)
                {
                    var gl = L(init[b]); var g = new byte[ng];
                    for (int k = 0; k < ng; k++) g[k] = (byte)I(gl[k]);
                    r.plantLives[b] = new List<PlantLife> { new PlantLife { tick = -1, p = r.bushP[b], kind = (byte)r.bushes[b].z, mode = 4, g = g } };
                }
                var bo = O(Get(po, "births"));
                string pf = Path.Combine(runDir, S(Get(bo, "file")));
                if (File.Exists(pf))
                {
                    byte[] pb = ReadShared(pf);
                    int rec = I(Get(bo, "record"));
                    for (int o = 0; o + rec <= pb.Length; o += rec)
                    {
                        int slot = BitConverter.ToInt16(pb, o + 4);
                        if (slot < 0 || slot >= nb) continue;
                        var g = new byte[ng];
                        Buffer.BlockCopy(pb, o + 20, g, 0, ng);
                        r.plantLives[slot].Add(new PlantLife
                        {
                            tick = BitConverter.ToInt32(pb, o), mode = pb[o + 6], kind = pb[o + 7], g = g,
                            p = EvoPlanet.ToUnity(new Vector3(BitConverter.ToSingle(pb, o + 8), BitConverter.ToSingle(pb, o + 12), BitConverter.ToSingle(pb, o + 16))),
                        });
                    }
                }
            }
            if (r.plantLives != null) r.LoadTrees(runDir);
            if (r.planet != null) r.LoadNests(runDir);
            if (r.planet != null) r.fire = FireTrack.Load(runDir);
            var storyO = Get(world, "story");
            if (storyO != null)
            {
                var sto = O(storyO);
                string sf = Path.Combine(runDir, S(Get(sto, "file")));
                if (File.Exists(sf))
                {
                    byte[] sb = ReadShared(sf);
                    int rec = r.planet != null ? 32 : 28;      // planet records carry z as well
                    int n = sb.Length / rec;
                    r.story = new StoryEvent[n];
                    for (int i = 0; i < n; i++)
                    {
                        int o = i * rec;
                        r.story[i] = new StoryEvent
                        {
                            tick = BitConverter.ToInt32(sb, o), type = BitConverter.ToInt32(sb, o + 4),
                            a = BitConverter.ToInt32(sb, o + 8), b = BitConverter.ToInt32(sb, o + 12),
                            x = BitConverter.ToSingle(sb, o + 16), y = BitConverter.ToSingle(sb, o + 20),
                            extra = BitConverter.ToInt32(sb, o + rec - 4),
                        };
                        if (rec == 32) r.story[i].p = EvoPlanet.ToUnity(new Vector3(r.story[i].x, r.story[i].y, BitConverter.ToSingle(sb, o + 24)));
                    }
                }
            }
            var bt = Get(world, "bush_track");
            if (bt != null)
            {
                var bto = O(bt);
                string bf = Path.Combine(runDir, S(Get(bto, "file")));
                if (File.Exists(bf))
                {
                    r.bushTrack = ReadShared(bf);
                    r.bushTrackEvery = I(Get(bto, "every"));
                    var ch = Get(bto, "channels");
                    r.bushTrackCh = ch != null ? I(ch) : 2;
                    r.bushTrackCount = Mathf.Min(I(Get(bto, "count")), r.bushTrack.Length / Mathf.Max(1, r.bushTrackCh * r.bushes.Count));
                }
            }
            var ix = O(Get(meta, "index"));
            r.every = I(Get(ix, "every"));
            r.chunkSnaps = I(Get(ix, "chunk_snaps"));
            r.chunkCount = I(Get(ix, "chunks"));
            r.snapshotCount = I(Get(ix, "snapshots"));
            var ev = Get(meta, "events");
            if (ev != null) foreach (var e in L(ev)) { var el = L(e); r.events.Add(new KeyValuePair<int, string>(I(el[0]), S(el[1]))); }
            var un = Get(meta, "unlocks");
            if (un != null) foreach (var u in L(un))
            {
                var ul = L(u); var names = new List<string>();
                if (ul[1] is List<object> nl) foreach (var n in nl) names.Add(S(n)); else names.Add(S(ul[1]));
                r.unlocks.Add(new KeyValuePair<int, string>(I(ul[0]), string.Join("/", names)));
            }
            int si = 0;
            foreach (var so in L(Get(meta, "species")))
            {
                var s = O(so);
                var sp = new SpeciesInfo { index = si++, name = S(Get(s, "name")), common = S(Get(s, "common")),
                                           peak = I(Get(s, "peak")), founded = I(Get(s, "founded")) };
                ColorUtility.TryParseHtmlString(S(Get(s, "colour")), out sp.colour);
                sp.seed = Get(s, "seed") != null ? I(Get(s, "seed")) : sp.index * 977;
                sp.parent = Get(s, "parent") != null ? I(Get(s, "parent")) : -1;
                var fg = Get(s, "genes");
                if (fg != null) { var fl = L(fg); sp.founderGenes = new float[fl.Count]; for (int i = 0; i < fl.Count; i++) sp.founderGenes[i] = F(fl[i]); }
                var pop = L(Get(s, "pop")); sp.pop = new float[pop.Count];
                for (int i = 0; i < pop.Count; i++) sp.pop[i] = F(pop[i]);
                var ch = Get(s, "change");
                if (ch != null) foreach (var c in L(ch)) sp.change.Add(S(c));
                var mesh = Get(s, "mesh");
                if (mesh != null)
                {
                    var m = O(mesh);
                    sp.meshFile = Path.Combine(r.replayDir, S(Get(m, "file")));
                    ParseParts(Get(m, "groups"), sp.parts);
                    if (Get(m, "file_lo") != null)
                    {
                        sp.meshFileLo = Path.Combine(r.replayDir, S(Get(m, "file_lo")));
                        ParseParts(Get(m, "groups_lo"), sp.partsLo);
                    }
                }
                r.species.Add(sp);
            }
            r.speciesOf = ReadShared(Path.Combine(r.replayDir, "species_of.bin"));
            var lifeo = Get(meta, "life");
            if (lifeo != null)
            {
                var lo = O(lifeo);
                string lf = Path.Combine(r.replayDir, S(Get(lo, "file")));
                if (File.Exists(lf))
                {
                    int n = I(Get(lo, "count"));
                    byte[] lb = ReadShared(lf);
                    r.born = new int[n]; r.died = new int[n]; r.cause = new byte[n];
                    Buffer.BlockCopy(lb, 0, r.born, 0, n * 4);
                    Buffer.BlockCopy(lb, n * 4, r.died, 0, n * 4);
                    Buffer.BlockCopy(lb, n * 8, r.cause, 0, n);
                    int nd = 0;
                    for (int i = 0; i < n; i++) if (r.died[i] >= 0) nd++;
                    r.deathTicks = new int[nd]; r.deathIds = new int[nd];
                    int k = 0;
                    for (int i = 0; i < n; i++) if (r.died[i] >= 0) { r.deathTicks[k] = r.died[i]; r.deathIds[k] = i; k++; }
                    Array.Sort(r.deathTicks, r.deathIds);
                }
            }
            var gmo = Get(meta, "genome"); var gm = gmo != null ? O(gmo) : null;
            if (gm != null)
            {
                foreach (var n in L(Get(gm, "genes"))) r.geneNames.Add(S(n));
                string gf = Path.Combine(r.replayDir, S(Get(gm, "file")));
                if (File.Exists(gf))
                {
                    byte[] b = ReadShared(gf);
                    r.genomes = new float[b.Length / 4];
                    Buffer.BlockCopy(b, 0, r.genomes, 0, b.Length);
                    r.genomeEvery = I(Get(gm, "every"));
                    r.genomeSamples = I(Get(gm, "samples"));
                }
            }
            if (r.geneNames.Count == 0)   // runs prepared before genome curves: the sim's gene order at the time
                r.geneNames.AddRange(new[] { "size", "legs", "leg_len", "eyes", "eye_size", "eye_side", "mouth", "diet",
                    "leaf", "wings", "horns", "fat", "r", "g", "b", "shell", "spikes", "fins", "antennae", "trunk", "claws",
                    "glow", "camo", "tail", "gas_sac", "dig_claws", "venom", "tentacles" });
            for (int i = 0; i < r.geneNames.Count; i++) r.geneIndex[r.geneNames[i]] = i;
            return r;
        }

        /// <summary>Signed distance to the shore at sim (x, y), bilinear (> 0 in water). Old ring-lake runs: from the ring.</summary>
        public float WaterSd(float x, float y) => WaterSd(waterSd, x, y);

        public bool WaterMoves => waterFrames != null && waterFrameCount > 1;
        public int WaterFrameAt(float tick) => waterFrames == null ? 0 : Mathf.Clamp(Mathf.FloorToInt(tick / waterEvery), waterBase, waterFrameCount - 1);

        /// <summary>The water map of epoch k as floats (decoded once, a few kept).</summary>
        public float[] WaterFrame(int k)
        {
            if (waterFrames == null) return waterSd;
            lock (decodedWater)
            {
                k = Mathf.Clamp(k, waterBase, waterFrameCount - 1);
                if (decodedWater.TryGetValue(k, out var f)) return f;
                int nn = planet != null ? waterCells : waterN * waterN, o = (k - waterBase) * nn;
                f = new float[nn];
                for (int i = 0; i < nn; i++) f[i] = waterFrames[o + i] * waterScale;
                if (decodedWater.Count > 6) decodedWater.Clear();
                decodedWater[k] = f;
                return f;
            }
        }

        /// <summary>Planet: dams standing at a tick.</summary>
        public List<DamP> DamsAtP(float tick)
        {
            if (damsP.Count == 0 || waterEvery <= 0) return null;
            return damsP[Mathf.Clamp(Mathf.FloorToInt(tick / waterEvery) - waterBase, 0, damsP.Count - 1)];
        }

        /// <summary>A river (or oxbow) as the sim stamps it: points on the sphere (Unity space), radius and surface level.</summary>
        public sealed class RiverLine
        {
            public Vector3[] p; public float[] r, lev;
            // set by the viewer (EvoWorld.SettleMouths): the first point where it runs into a lake, the sea or another
            // river (-1 if none), whether that's a river, and whether it rises from a spring on dry land
            public int mouth = -1; public bool intoRiver, spring;
            public float[] lev0;     // the levels before easing to the mouth (EvoWorld.SettleMouths): rapids come from these
        }

        /// <summary>Planet runs recorded with river lines: rivers are drawn as ribbons, the water surface covers standing water.</summary>
        public bool HasRiverLines => planet != null && stillFrames != null && riverFrames.Count > 0;

        /// <summary>Planet: signed distance to standing water (sea, lakes, ponds) in epoch k, or null for older runs.</summary>
        public float[] StillFrame(int k)
        {
            if (!HasRiverLines) return null;
            lock (decodedStill)
            {
                int nn = waterCells, nf = stillFrames.Length / nn;
                int rel = Mathf.Clamp(k - waterBase, 0, nf - 1); k = rel + waterBase;
                if (decodedStill.TryGetValue(k, out var f)) return f;
                f = new float[nn];
                for (int i = 0; i < nn; i++) f[i] = stillFrames[rel * nn + i] * 0.25f;
                if (decodedStill.Count > 6) decodedStill.Clear();
                decodedStill[k] = f;
                return f;
            }
        }

        /// <summary>Planet: the rivers of epoch k, or null for older runs.</summary>
        public List<RiverLine> RiverFrame(int k)
        {
            if (!HasRiverLines) return null;
            lock (decodedRivers)
            {
                int rel = Mathf.Clamp(k - waterBase, 0, riverFrames.Count - 1); k = rel + waterBase;
                if (decodedRivers.TryGetValue(k, out var l)) return l;
                var fl = riverFrames[rel];
                l = new List<RiverLine>();
                int strips = fl.Length > 0 ? (int)fl[0] : 0, o = 1;
                for (int s = 0; s < strips && o < fl.Length; s++)
                {
                    int n = (int)fl[o++];
                    if (o + n * 5 > fl.Length) break;
                    var rl = new RiverLine { p = new Vector3[n], r = new float[n], lev = new float[n] };
                    for (int i = 0; i < n; i++, o += 5)
                    {
                        rl.p[i] = EvoPlanet.ToUnity(new Vector3(fl[o], fl[o + 1], fl[o + 2]));
                        rl.r[i] = fl[o + 3]; rl.lev[i] = fl[o + 4];
                    }
                    l.Add(rl);
                }
                if (decodedRivers.Count > 6) decodedRivers.Clear();
                decodedRivers[k] = l;
                return l;
            }
        }

        /// <summary>Planet: the water surface heights of epoch k (where wet; just under the ground elsewhere).</summary>
        public float[] WaterSurfFrame(int k)
        {
            if (waterSurfFrames == null) return null;
            lock (decodedSurf)
            {
                k = Mathf.Clamp(k, waterBase, waterFrameCount - 1);
                if (decodedSurf.TryGetValue(k, out var f)) return f;
                int nn = waterCells, rel = Mathf.Min(k - waterBase, waterSurfFrames.Length / nn - 1);
                f = new float[nn];
                for (int i = 0; i < nn; i++) f[i] = waterSurfFrames[rel * nn + i] * waterSurfScale;
                if (decodedSurf.Count > 6) decodedSurf.Clear();
                decodedSurf[k] = f;
                return f;
            }
        }

        /// <summary>Planet: ground elevation at a Unity-space point (bilinear).</summary>
        public float ElevationAt(Vector3 pU) => elevation == null ? 0f : EvoPlanet.Sample(elevation, EvoPlanet.ToSim(pU), waterNW);

        /// <summary>Planet: signed distance to the shore at a Unity-space point (bilinear on the cube map).</summary>
        public float WaterSdP(float[] sd, Vector3 pU) => sd == null ? -100f : EvoPlanet.Sample(sd, EvoPlanet.ToSim(pU), waterNW);

        /// <summary>Planet: a plant's position at a tick (it may have sprouted somewhere new).</summary>
        public Vector3 BushPosP(int b, float tick)
        {
            if (plantLives != null) return PlantAt(b, tick).p;
            var pos = bushP[b];
            var mv = bushMovesP[b];
            if (mv != null) foreach (var m in mv) { if (m.Key <= tick) pos = m.Value; else break; }
            return pos;
        }

        /// <summary>Dams standing at a tick (x, y, angle, fill).</summary>
        public List<Vector4> DamsAt(float tick)
        {
            if (dams.Count == 0 || waterEvery <= 0) return null;
            return dams[Mathf.Clamp(Mathf.FloorToInt(tick / waterEvery) - waterBase, 0, dams.Count - 1)];
        }

        /// <summary>Index of the first story event at or after a tick.</summary>
        public int StoryIndex(float tick)
        {
            int l = 0, h = story.Length;
            while (l < h) { int m = (l + h) >> 1; if (story[m].tick < tick) l = m + 1; else h = m; }
            return l;
        }

        /// <summary>Wettest the ground ever gets at (x, y) over the whole run (so scenery stays off moving banks).</summary>
        public float[] WaterMax()
        {
            if (waterFrames == null) return waterSd;
            int nn = planet != null ? waterCells : waterN * waterN;
            var m = new float[nn];
            for (int i = 0; i < nn; i++) m[i] = -1e9f;
            for (int k = 0; k < waterFrameCount - waterBase; k++)
                for (int i = 0; i < nn; i++) m[i] = Mathf.Max(m[i], waterFrames[k * nn + i] * waterScale);
            return m;
        }

        /// <summary>A plant at a tick: where it stands, how much fruit (0..1), vigour (0..1), whether it is dead,
        /// and how grown it is (0 just sprouted .. 1).</summary>
        public void BushAt(int b, float tick, out Vector2 pos, out float full, out float vigour, out bool dead, out float grown)
        {
            var bp = bushes[b]; pos = new Vector2(bp.x, bp.y);
            var mv = bushMoves[b];
            if (mv != null) foreach (var m in mv) { if (m.Key <= tick) pos = m.Value; else break; }
            full = 0.6f; vigour = 1f; dead = false; grown = 1f;
            if (bushTrack == null || bushTrackCount == 0) return;
            int nb = bushes.Count;
            float fs = tick / bushTrackEvery - 1;       // sample k is tick (k + 1) * every
            int k0 = Mathf.Clamp(Mathf.FloorToInt(fs), bushTrackBase, bushTrackCount - 1), k1 = Mathf.Min(bushTrackCount - 1, k0 + 1);
            float t = Mathf.Clamp01(fs - k0);
            int st = bushTrackCh * nb;
            k0 -= bushTrackBase; k1 -= bushTrackBase;             // (live play: the track starts at bushTrackBase)
            byte a0 = bushTrack[k0 * st + b], a1 = bushTrack[k1 * st + b];
            byte v0 = bushTrack[k0 * st + nb + b], v1 = bushTrack[k1 * st + nb + b];
            dead = (t < 0.5f ? a0 : a1) == 255;
            if (dead) { full = 0; vigour = 0; return; }
            float f0 = a0 == 255 ? 0 : a0 / 250f, f1 = a1 == 255 ? 0 : a1 / 250f;
            full = Mathf.Lerp(f0, f1, t); vigour = Mathf.Lerp(v0, v1, t) / 255f;
            if (bushTrackCh >= 3)
            {
                // the sim's own size (a sapling held back under a canopy stays small); a sprout eases in from 0 at birth
                float s0 = bushTrack[k0 * st + 2 * nb + b] / 250f, s1 = bushTrack[k1 * st + 2 * nb + b] / 250f;
                if (a0 == 255) s0 = 0.15f;
                grown = Mathf.Clamp01(Mathf.Lerp(s0, s1, t));
                return;
            }
            // freshly sprouted: find when it came back (up to a few samples back) and grow it in
            int kk = t < 0.5f ? k0 : k1;
            for (int back = 0; back < 3 && kk - back - 1 >= 0; back++)
                if (bushTrack[(kk - back - 1) * st + b] == 255)
                {
                    float since = tick - (kk + bushTrackBase - back) * bushTrackEvery;    // sample kk-back is its first alive one
                    grown = Mathf.Clamp01(0.15f + since / 900f);
                    break;
                }
        }

        /// <summary>Plant b's size at the latest track sample at or before tick (SimRun.GrowSaplings; 3-channel tracks
        /// only): its size, that sample's tick (-1: the slot was empty then, so the plant is newer than the sample), and
        /// whether it was held back (no growth since the sample before: a sapling under a canopy). The viewer grows it on
        /// from there at the sim's own rate, so plants grow smoothly between samples and at the live edge.</summary>
        public bool SizeSample(int b, float tick, out float size, out float sampleTick, out bool held)
        {
            size = 1f; sampleTick = -1f; held = false;
            if (bushTrack == null || bushTrackCount == 0 || bushTrackCh < 3 || b < 0 || b >= bushes.Count) return false;
            int nb = bushes.Count, st = bushTrackCh * nb;
            int k = Mathf.Clamp(Mathf.FloorToInt(tick / bushTrackEvery) - 1, bushTrackBase, bushTrackCount - 1);   // sample k is tick (k + 1) * every
            float kt = (k + 1) * bushTrackEvery;
            k -= bushTrackBase;
            if (bushTrack[k * st + b] == 255) { size = 0.15f; return true; }
            size = bushTrack[k * st + 2 * nb + b] / 250f;
            sampleTick = Mathf.Min(kt, tick);
            if (k > 0 && bushTrack[(k - 1) * st + b] != 255)
            {
                float prev = bushTrack[(k - 1) * st + 2 * nb + b] / 250f;
                held = size < 0.99f && size <= prev + 0.004f;
            }
            return true;
        }

        public float WaterSd(float[] sd, float x, float y)
        {
            if (sd == null)
            {
                float r = Mathf.Sqrt(Wrap(x - worldSize / 2) * Wrap(x - worldSize / 2) + Wrap(y - worldSize / 2) * Wrap(y - worldSize / 2));
                return Mathf.Min(r - lakeInner, lakeOuter - r);
            }
            int n = waterN;
            float fx = x / waterRes - 0.5f, fy = y / waterRes - 0.5f;
            int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fy);
            float tx = fx - i, ty = fy - j;
            float S(int a, int b) => sd[((a % n + n) % n) * n + ((b % n + n) % n)];
            return Mathf.Lerp(Mathf.Lerp(S(i, j), S(i + 1, j), tx), Mathf.Lerp(S(i, j + 1), S(i + 1, j + 1), tx), ty);
        }

        public bool HasLife => born != null;
        public int BornAt(int id) => born != null && id >= 0 && id < born.Length ? born[id] : -1;
        public int DiedAt(int id) => died != null && id >= 0 && id < died.Length ? died[id] : -1;

        /// <summary>Index range [from, to) in deathTicks of deaths with lo < tick <= hi.</summary>
        public void DeathRange(int lo, int hi, out int from, out int to)
        {
            from = UpperBound(deathTicks, lo); to = UpperBound(deathTicks, hi);
        }

        static int UpperBound(int[] a, int v)
        {
            int l = 0, h = a.Length;
            while (l < h) { int m = (l + h) >> 1; if (a[m] <= v) l = m + 1; else h = m; }
            return l;
        }

        /// <summary>Where an animal was in the last snapshot before it died.</summary>
        public bool LastSeen(int id, int diedTick, out AnimalState st)
        {
            st = default;
            int i = Mathf.Max(0, Mathf.FloorToInt((diedTick - 1 - FirstTick) / (float)every));
            var s = Snap(i);
            if (s == null || !s.index.TryGetValue(id, out int k)) return false;
            if (planet != null)
            {
                var pU = EvoPlanet.ToUnity(new Vector3(s.px[k], s.py[k], s.pz[k]) / 32767f).normalized * planet.R;
                st = new AnimalState { id = id, species = SpeciesOf(id), p = pU, moveHeading = s.heading[k] / 255f * Mathf.PI * 2,
                                       flying = (s.flags[k] & 1) != 0 };
                return true;
            }
            st = new AnimalState { id = id, species = SpeciesOf(id), x = s.x[k] / 65535f * worldSize, y = s.y[k] / 65535f * worldSize,
                                   moveHeading = s.heading[k] / 255f * Mathf.PI * 2, flying = (s.flags[k] & 1) != 0 };
            return true;
        }

        /// <summary>A species' genome at a tick, blended between the two nearest samples.</summary>
        public void GenomeAt(int sp, float tick, float[] dst)
        {
            int ng = geneNames.Count;
            if (genomes == null || genomeSamples == 0)
            {
                var fg = species[sp].founderGenes;
                for (int i = 0; i < ng; i++) dst[i] = fg != null && i < fg.Length ? fg[i] : 0f;
                return;
            }
            float f = Mathf.Clamp(tick / genomeEvery, 0, genomeSamples - 1);
            int a = Mathf.FloorToInt(f), b = Mathf.Min(a + 1, genomeSamples - 1);
            float t = f - a;
            int oa = (sp * genomeSamples + a) * ng, ob = (sp * genomeSamples + b) * ng;
            for (int i = 0; i < ng; i++) dst[i] = Mathf.Lerp(genomes[oa + i], genomes[ob + i], t);
        }

        static void ParseParts(object groups, List<PartInfo> into)
        {
            if (groups == null) return;
            foreach (var go in L(groups))
            {
                var g = O(go);
                var p = new PartInfo
                {
                    kind = S(Get(g, "kind")), nv = I(Get(g, "nv")), nt = I(Get(g, "nt")),
                    oPos = I(Get(g, "o_pos")), oNrm = I(Get(g, "o_nrm")), oCol = I(Get(g, "o_col")), oIdx = I(Get(g, "o_idx")),
                    phase = F(Get(g, "phase")), length = Get(g, "length") != null ? F(Get(g, "length")) : 1f,
                    side = Get(g, "side") != null ? F(Get(g, "side")) : 1f,
                };
                var piv = Get(g, "pivot");
                if (piv != null) { var pl = L(piv); p.hasPivot = true; p.pivot = new Vector3(F(pl[0]), F(pl[1]), F(pl[2])); }
                into.Add(p);
            }
        }

        public int SpeciesOf(int id) => id >= 0 && id < speciesOf.Length ? speciesOf[id] : 255;

        Snapshot[] Chunk(int k)
        {
            if (k < 0 || k >= chunkCount) return null;
            if (chunks.TryGetValue(k, out var c)) return c;
            string p = Path.Combine(replayDir, $"chunk_{k:D5}.bin");
            if (!File.Exists(p)) return null;
            c = ParseChunk(ReadShared(p), planet != null);
            chunks[k] = c;
            recent.Add(k);
            if (recent.Count > MaxCachedChunks) { chunks.Remove(recent[0]); recent.RemoveAt(0); }
            return c;
        }

        static Snapshot[] ParseChunk(byte[] b, bool isPlanet)
        {
            var list = new List<Snapshot>();
            int o = 0;
            while (o + 8 <= b.Length)
            {
                var s = new Snapshot { tick = BitConverter.ToInt32(b, o), n = BitConverter.ToInt32(b, o + 4) };
                o += 8;
                int n = s.n;
                s.ids = new int[n]; Buffer.BlockCopy(b, o, s.ids, 0, 4 * n); o += 4 * n;
                if (isPlanet)
                {
                    s.px = new short[n]; Buffer.BlockCopy(b, o, s.px, 0, 2 * n); o += 2 * n;
                    s.py = new short[n]; Buffer.BlockCopy(b, o, s.py, 0, 2 * n); o += 2 * n;
                    s.pz = new short[n]; Buffer.BlockCopy(b, o, s.pz, 0, 2 * n); o += 2 * n;
                }
                else
                {
                    s.x = new ushort[n]; Buffer.BlockCopy(b, o, s.x, 0, 2 * n); o += 2 * n;
                    s.y = new ushort[n]; Buffer.BlockCopy(b, o, s.y, 0, 2 * n); o += 2 * n;
                }
                s.heading = new byte[n]; Buffer.BlockCopy(b, o, s.heading, 0, n); o += n;
                s.flags = new byte[n]; Buffer.BlockCopy(b, o, s.flags, 0, n); o += n;
                s.energy = new byte[n]; Buffer.BlockCopy(b, o, s.energy, 0, n); o += n;
                s.index = new Dictionary<int, int>(n);
                for (int i = 0; i < n; i++) s.index[s.ids[i]] = i;
                list.Add(s);
            }
            return list.ToArray();
        }

        public Snapshot Snap(int i)
        {
            if (i < 0) return null;
            if (liveChunk != null && i / chunkSnaps == liveChunkIndex)      // live play: the chunk still being written
            {
                int lj = i % chunkSnaps;
                return lj < liveChunk.Count ? liveChunk[lj] : null;
            }
            var c = Chunk(i / chunkSnaps);
            if (c == null) return null;
            int j = i % chunkSnaps;
            return j < c.Length ? c[j] : null;
        }

        public float Wrap(float d)
        {
            float W = worldSize;
            d = (d + W / 2) % W;
            if (d < 0) d += W;
            return d - W / 2;
        }

        /// <summary>Every animal at a (fractional) tick, positions interpolated between snapshots.</summary>
        public void Sample(float tick, List<AnimalState> output)
        {
            output.Clear();
            float u = (tick - FirstTick) / every;
            int i = Mathf.Max(0, Mathf.FloorToInt(u));
            float f = Mathf.Clamp01(u - i);
            var a = Snap(i);
            if (a == null) return;
            var b = Snap(i + 1);
            if (planet != null) { SamplePlanet(a, b, f, output); return; }
            float W = worldSize;
            for (int k = 0; k < a.n; k++)
            {
                int id = a.ids[k];
                float x = a.x[k] / 65535f * W, y = a.y[k] / 65535f * W;
                byte fa = a.flags[k];
                // flags: bit0 flying, bit1 mid-leap, bit2 squirted ink, bit3 burrowed, bit4 alarm call
                var st = new AnimalState { id = id, species = SpeciesOf(id), flying = (fa & 1) != 0, energy = a.energy[k] / 255f,
                                           leaping = (fa & 2) != 0, inked = (fa & 4) != 0, burrowed = (fa & 8) != 0,
                                           calling = (fa & 16) != 0, act = (byte)(fa >> 5) };
                if (b != null && b.index.TryGetValue(id, out int j))
                {
                    byte fb = b.flags[j];
                    if (st.act == 0 || f > 0.5f && (fb >> 5) != 0) st.act = (byte)(fb >> 5);
                    st.leaping |= (fb & 2) != 0;       // a leap is shorter than the snapshot gap: either end counts
                    st.inked |= (fb & 4) != 0;
                    st.calling |= (fb & 16) != 0;
                    if (f > 0.5f) st.burrowed = (fb & 8) != 0;
                    float dx = Wrap(b.x[j] / 65535f * W - x), dy = Wrap(b.y[j] / 65535f * W - y);
                    x += dx * f; y += dy * f;
                    st.speed = Mathf.Sqrt(dx * dx + dy * dy) / every;
                    st.moving = st.speed > 0.02f;
                    st.moveHeading = Mathf.Atan2(dy, dx);
                }
                else if (b != null && f > 0.5f) continue;   // died during this step
                else st.moveHeading = a.heading[k] / 255f * Mathf.PI * 2;
                st.x = (x % W + W) % W; st.y = (y % W + W) % W;
                output.Add(st);
            }
        }

        Vector3 SnapPos(Snapshot s, int k) => EvoPlanet.ToUnity(new Vector3(s.px[k], s.py[k], s.pz[k]) / 32767f).normalized * planet.R;

        /// <summary>Planet: positions slerp along the surface; heading and speed from the movement, in the local
        /// east/north frame of where the animal is.</summary>
        void SamplePlanet(Snapshot a, Snapshot b, float f, List<AnimalState> output)
        {
            for (int k = 0; k < a.n; k++)
            {
                int id = a.ids[k];
                var pa = SnapPos(a, k);
                byte fa = a.flags[k];
                var st = new AnimalState { id = id, species = SpeciesOf(id), flying = (fa & 1) != 0, energy = a.energy[k] / 255f,
                                           leaping = (fa & 2) != 0, inked = (fa & 4) != 0, burrowed = (fa & 8) != 0,
                                           calling = (fa & 16) != 0, act = (byte)(fa >> 5) };
                var p = pa;
                if (b != null && b.index.TryGetValue(id, out int j))
                {
                    byte fb = b.flags[j];
                    if (st.act == 0 || f > 0.5f && (fb >> 5) != 0) st.act = (byte)(fb >> 5);
                    st.leaping |= (fb & 2) != 0; st.inked |= (fb & 4) != 0; st.calling |= (fb & 16) != 0;
                    if (f > 0.5f) st.burrowed = (fb & 8) != 0;
                    var pb = SnapPos(b, j);
                    var d = pb - pa;
                    p = Vector3.Lerp(pa, pb, f).normalized * planet.R;
                    st.speed = d.magnitude / every;
                    st.moving = st.speed > 0.02f;
                    EvoPlanet.Frame(p, out var east, out var north, out _);
                    st.moveHeading = Mathf.Atan2(Vector3.Dot(d, north), Vector3.Dot(d, east));
                }
                else if (b != null && f > 0.5f) continue;   // died during this step
                else st.moveHeading = a.heading[k] / 255f * Mathf.PI * 2;
                st.p = p;
                output.Add(st);
            }
        }
    }
}
