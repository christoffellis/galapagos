// Saving a live world (SaveCodec: the format; EvoReplayDirector.Save: when and how the player does).
//
// The planet isn't saved: it's made again from the same settings, and only what has happened to it since goes in the file
// (ground the player reshaped, grass that was grazed, where the rivers have wandered to). What can be worked out from the
// rest isn't saved either: the animals' stats, the grids, the wetness of the ground, the grown trees (their genomes are;
// they grow again to the same tree). So a load is: make the world, then LoadState over it.
//
// A new array in the kernel must be named here (Kernel, or KernelDerived if it needn't be saved): SaveCheck fails until it
// is. New managed fields are saved on their own (SaveRules).
using System;
using System.Collections.Generic;
using System.IO;
using EvolutionReplay.Net;
using EvolutionReplay.Trees;
using Unity.Collections;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        int landHash;                              // the ground as this planet was made: a save only fits the same one
        bool[] landEdited;                         // the cells reshaped since (GroundChanged)

        static int HashLand(double[] e)
        {
            uint h = 2166136261;
            foreach (var v in e) h = (h ^ unchecked((uint)BitConverter.SingleToInt32Bits((float)Math.Round(v, 2)))) * 16777619;
            return unchecked((int)h);
        }

        static bool saveRules;
        public static void SaveRulesFirst() => SaveRulesOnce();
        static void SaveRulesOnce()
        {
            if (saveRules) return;
            saveRules = true;
            // worked out again on loading, the run's own files and their counts, scratch, and the mirror
            SaveRules.Skip(typeof(SimRun), @"cfg NB leafTable water k nwc island cellTemp wsd fresh landCells anyLand lakeCells warmWater islandCells bpos0 bkind0 bpg0
                founderType rmap riverPts unlocks forms nWframes nBtrack nBirths storyN replaySnaps replayChunks nestRecs eventLog feed writeReplay sprouts foundSpecies
                snapBytes finished tickInFlight mainThreadId landHash landEdited trees customIds
                brainBuf cfKind cfLeft cfUsed cfPocket ethBuf cueX outL outB hidS hunterCol learners
                fireMul fireDamp coarseMark coarseSeen f2c fuel0 nearOn coarseList FireCells FireN FireErupting FireAt
                TerraHold terraLastEdit tMark tGen tChangedMark tChanged tWater tWaterMark tCells tExt tOld tOldMark tOldGen rainMean cellWet waterUse
                mirror mChans mKnown mStory mEvents mDeaths mKills mBirths mPlants mNests mBush mWater mTo mLeft mBorn mMoving mMovingN mIsMoving mLifeGenes mOwn mOwnSpeed mLand mStand mLandV mStandV");
            SaveRules.Skip(typeof(PlanetWater), @"nc C T E G acc down ocean island damLog mark markGen sketch primedField primedLines primedStill
                stand standBody standVersion standDirty standMark smark smarkGen floodQ");
            SaveRules.Skip(typeof(SimConfig), "outDir custom");
        }

        /// <summary>Kernel arrays that aren't saved: worked out again (from the ground, the genes, the settings, each tick), or
        /// only used within a tick.</summary>
        public const string KernelDerived = @"alive stats elev grad wsd wnear fresh nbr leafFit fire partIdx partMass partUpkeep lo hi isPart isColour isMirror isChain
            grid_head grid_next bgrid_head bgrid_next cgrid_head cgrid_next ngrid_head ngrid_next acell ccell bdry bnearw bwet dead_tick ev_buf nEvOut snapBuf seedbuf scratchIn food_kind
            hasParA alarmA seedA pdA newborn pos0 hdir0 ls0 bur0 call0 eatCell eatB eatBn ethIn ethOut ethX alive0 tInt tLong tDbl scratchPool opBuf";

        // ---------------------------------------------------------------- the kernel, in and out
        /// <summary>One walk over the kernel's state, for both ways: writing copies out of the arrays, reading into them.</summary>
        sealed class KernelIO
        {
            public SaveStore s; public bool load, exact; public int[] rows = Array.Empty<int>();
            public readonly HashSet<string> named = new HashSet<string>();
            public readonly List<string> numNames = new List<string>(); public readonly List<double> nums = new List<double>();
            public Dictionary<string, double> had;

            /// <summary>The slots the rows after this are for (animals, nests, carcasses).</summary>
            public int[] Slots(string name, Func<int[]> now, int limit)
            {
                if (!load) { rows = now(); s.Add(name + "#", rows); return rows; }
                rows = s.Find(name + "#")?.a as int[] ?? throw NetReader.Bad(name);
                foreach (int i in rows) if (i < 0 || i >= limit) throw NetReader.Bad(name + " slot");
                return rows;
            }

            /// <summary>A row of w for each of the slots.</summary>
            public void Rows<T>(string name, NativeArray<T> a, int w = 1, SaveStore.Kind kind = SaveStore.Kind.Rows, string slots = null) where T : struct
            {
                named.Add(name);
                if (!load)
                {
                    var b = new T[rows.Length * w];
                    for (int i = 0; i < rows.Length; i++) NativeArray<T>.Copy(a, rows[i] * w, b, i * w, w);
                    if (kind > SaveStore.Kind.Rows) s.Add(name + "#", rows);
                    s.Add(name, b, kind, w); return;
                }
                var it = s.Find(name); if (it == null) return;                // (not in this save: as a new world has it)
                if (!(it.a is T[] c) || c.Length != rows.Length * it.w) throw NetReader.Bad(name);
                int m = Math.Min(w, it.w);
                for (int i = 0; i < rows.Length; i++) NativeArray<T>.Copy(c, i * it.w, a, rows[i] * w, m);
            }

            /// <summary>The whole array.</summary>
            public void All<T>(string name, NativeArray<T> a) where T : struct
            {
                named.Add(name);
                if (!load) { s.Add(name, a.ToArray()); return; }
                var it = s.Find(name);
                if (it?.a.GetType() == typeof(T[]) && it.a is T[] b && b.Length == a.Length) a.CopyFrom(b);     // (another length: laid out differently since, better left)
            }

            public void Num(string name, ref double v) { if (!load) { numNames.Add(name); nums.Add(v); } else if (had.TryGetValue(name, out double x)) v = x; }
            public void Num(string name, ref int v) { double d = v; Num(name, ref d); v = (int)d; }
            public void Num(string name, ref long v) { double d = v; Num(name, ref d); v = (long)d; }
            public void Num(string name, ref bool v) { double d = v ? 1 : 0; Num(name, ref d); v = d != 0; }
        }

        void Kernel(KernelIO io)
        {
            const SaveStore.Kind Gene = SaveStore.Kind.Gene, Brain = SaveStore.Kind.Brain, Lived = SaveStore.Kind.Lived;
            // ---- the animals: the slots someone lives in. (An exact save has every slot, here and below: one born into a dead
            // animal's slot meets what that one left there, its last senses say, until it has its own)
            static int[] Every(int n) { var l = new int[n]; for (int i = 0; i < n; i++) l[i] = i; return l; }
            var live = io.Slots("animals", () => { if (io.exact) return Every(MAXN); var l = new List<int>(); for (int i = 0; i < MAXN; i++) if (k.alive[i]) l.Add(i); return l.ToArray(); }, MAXN);
            if (io.load) { for (int i = 0; i < MAXN; i++) { k.alive[i] = false; k.nestOf[i] = -1; k.preg[i] = 0; k.dead_tick[i] = -1; k.homeBound[i] = false; k.tribeOf[i] = 0; } if (!io.exact) foreach (int i in live) k.alive[i] = true; }
            if (io.exact) { io.All("alive", k.alive); io.All("dead_tick", k.dead_tick); io.Rows("ethIn", k.ethIn, NI); io.Rows("ethOut", k.ethOut, NO); }
            io.Rows("genes", k.genes, NG, Gene); io.Rows("gbrain", k.gbrain, NWB, Brain); io.Rows("brain", k.brain, NWB, Lived);
            io.Rows("ids", k.ids); io.Rows("parent", k.parent); io.Rows("age", k.age); io.Rows("kills", k.kills);
            io.Rows("pos", k.pos, 3); io.Rows("hdir", k.hdir, 3); io.Rows("site", k.site, 3); io.Rows("last_spd", k.last_spd);
            io.Rows("energy", k.energy); io.Rows("hyd", k.hyd); io.Rows("poison", k.poison); io.Rows("toxTaken", k.toxTaken); io.Rows("intake", k.intake); io.Rows("mealAvg", k.mealAvg);
            io.Rows("tstat", k.tstat); io.Rows("held", k.held); io.Rows("drain", k.drain, SimKernel.DR); io.Rows("carry", k.carry);
            io.Rows("filtTake", k.filtTake); io.Rows("filtCell", k.filtCell);
            io.Rows("flying", k.flying); io.Rows("burrowed", k.burrowed); io.Rows("homeBound", k.homeBound); io.Rows("rally", k.rally); io.Rows("tribeOf", k.tribeOf);
            io.Rows("jump_cd", k.jump_cd); io.Rows("hop", k.hop); io.Rows("ink_cd", k.ink_cd); io.Rows("ink_flash", k.ink_flash); io.Rows("blind", k.blind); io.Rows("act", k.act); io.Rows("still", k.still);
            io.Rows("soc", k.soc, NSOC); io.Rows("gut", k.gut, 3);
            io.Rows("grow0", k.grow0); io.Rows("preg", k.preg); io.Rows("pregN", k.pregN); io.Rows("pregE", k.pregE); io.Rows("pregK", k.pregK); io.Rows("pregMate", k.pregMate); io.Rows("pregMateId", k.pregMateId);
            io.Rows("nestOf", k.nestOf); io.Rows("mateWait", k.mateWait);
            io.Rows("aaA", k.aaA); io.Rows("adA", k.adA); io.Rows("attA", k.attA);
            io.Rows("callT", k.callT); io.Rows("callOk", k.callOk); io.Rows("painT", k.painT); io.Rows("lessonFrom", k.lessonFrom); io.Rows("lessonT", k.lessonT); io.Rows("heard", k.heard);
            // what it last saw, called and was about to learn from its meal: looked for again next tick, so only an exact save has it
            io.named.UnionWith(new[] { "scanI", "scanD", "tgtIn", "tgtB", "tgtU", "tgtUsed", "grp", "callCol" });
            if (io.exact)
            {
                io.Rows("scanI", k.scanI, SimKernel.SCI); io.Rows("scanD", k.scanD, SimKernel.SCD); io.Rows("tgtIn", k.tgtIn, NI); io.Rows("tgtB", k.tgtB); io.Rows("tgtU", k.tgtU); io.Rows("tgtUsed", k.tgtUsed);
                io.Rows("grp", k.grp, 4); io.Rows("callCol", k.callCol, 3);
                io.Rows("stats", k.stats, NS);         // (worked out at birth to other last digits than DerivedManaged's)
            }
            else if (io.load) foreach (int i in live) { k.scanD[i * SimKernel.SCD + 12] = 0.0; k.tgtB[i] = -1; k.tgtUsed[i] = true; k.grp[i * 4] = 0f; for (int q = 0; q < 3; q++) k.callCol[i * 3 + q] = 0f; }
            // ---- the mates of those carrying young (their half of the genes to come)
            io.Slots("mates", () => { var l = new List<int>(); foreach (int i in live) if (k.alive[i] && k.pregMate[i] && k.preg[i] > 0) l.Add(i); return l.ToArray(); }, MAXN);
            io.Rows("mateGenes", k.mateGenes, NG, Gene); io.Rows("mateBrain", k.mateBrain, NWB, Brain);
            // ---- the nests with eggs in them
            var nests = io.Slots("nests", () => { if (io.exact) return Every(NNEST); var l = new List<int>(); for (int n = 0; n < NNEST; n++) if (k.neggs[n] > 0) l.Add(n); return l.ToArray(); }, NNEST);
            if (io.load) for (int n = 0; n < NNEST; n++) k.neggs[n] = 0;
            io.Rows("neggs", k.neggs); io.Rows("npos", k.npos, 3); io.Rows("negg", k.negg); io.Rows("ntime", k.ntime); io.Rows("ntemp", k.ntemp); io.Rows("nowner", k.nowner); io.Rows("nslot", k.nslot);
            io.Rows("ntype", k.ntype); io.Rows("nplant", k.nplant); io.Rows("nuid", k.nuid); io.Rows("nstall", k.nstall);
            io.Rows("ngenes", k.ngenes, NG, Gene); io.Rows("nbrain", k.nbrain, NWB, Brain);
            io.All("nest_next", k.nest_next);
            // ---- the carcasses with meat on them
            io.Slots("carcasses", () => { if (io.exact) return Every(SimKernel.NCAR); var l = new List<int>(); for (int c = 0; c < SimKernel.NCAR; c++) if (k.cmeat[c] > 0) l.Add(c); return l.ToArray(); }, SimKernel.NCAR);
            if (io.load) for (int c = 0; c < SimKernel.NCAR; c++) k.cmeat[c] = 0;
            io.Rows("cpos", k.cpos, 3); io.Rows("cmeat", k.cmeat); io.Rows("cborn", k.cborn); io.All("car_next", k.car_next);
            // ---- the plants
            io.All("bkind", k.bkind); io.All("buid", k.buid); io.All("bfallow", k.bfallow); io.All("bpos", k.bpos); io.All("bpg", k.bpg); io.All("belev", k.belev);
            io.All("berries", k.berries); io.All("bfert", k.bfert); io.All("bvig", k.bvig); io.All("bgrow", k.bgrow); io.All("bclim", k.bclim); io.All("bmul", k.bmul); io.All("bval", k.bval);
            io.All("bfh", k.bfh); io.All("bhard", k.bhard); io.All("bleaf", k.bleaf);
            // ---- the grass that was grazed and the water that was filtered (the rest is as it was made: full)
            io.named.Add("grass"); io.named.Add("plankS"); io.named.Add("plankT");
            if (!io.load)
            {
                var c = new List<int>(); var v = new List<double>(); var t = new List<int>();
                for (int i = 0; i < nwc; i++) if (k.grass[i * 3 + 1] >= 0) { double g = SimKernel.GRASS_REGROW * (tick - k.grass[i * 3 + 1]); if (!io.exact && g > 7.0) continue; c.Add(i); v.Add(k.grass[i * 3]); t.Add((int)k.grass[i * 3 + 1]); }
                io.s.Add("grass.cell", c.ToArray()); io.s.Add("grass.left", v.ToArray()); io.s.Add("grass.at", t.ToArray());
                c.Clear(); v.Clear(); t.Clear();
                for (int i = 0; i < nwc; i++) if (k.plankT[i] >= 0) { c.Add(i); v.Add(k.plankS[i]); t.Add((int)k.plankT[i]); }
                io.s.Add("plank.cell", c.ToArray()); io.s.Add("plank.left", v.ToArray()); io.s.Add("plank.at", t.ToArray());
            }
            else
            {
                for (int i = 0; i < nwc; i++) { k.grass[i * 3] = k.grass[i * 3 + 2]; k.grass[i * 3 + 1] = -1.0; k.plankT[i] = -1; }
                (int[] c, double[] v, int[] t) Cells(string n)
                {
                    var c = io.s.Find(n + ".cell")?.a as int[]; var v = io.s.Find(n + ".left")?.a as double[]; var t = io.s.Find(n + ".at")?.a as int[];
                    if (c == null || v == null || t == null || v.Length != c.Length || t.Length != c.Length) throw NetReader.Bad(n);
                    foreach (int i in c) if (i < 0 || i >= nwc) throw NetReader.Bad(n);
                    return (c, v, t);
                }
                var g = Cells("grass"); for (int i = 0; i < g.c.Length; i++) { k.grass[g.c[i] * 3] = g.v[i]; k.grass[g.c[i] * 3 + 1] = g.t[i]; }
                var p = Cells("plank"); for (int i = 0; i < p.c.Length; i++) { k.plankS[p.c[i]] = p.v[i]; k.plankT[p.c[i]] = p.t[i]; }
            }
            io.All("plankG", k.plankG);
            // ---- the stores, the camp, the tribes, and the counts
            io.All("storePos", k.storePos); io.All("storeFood", k.storeFood); io.All("storeCol", k.storeCol); io.All("storeEaten", k.storeEaten); io.All("storeMeat", k.storeMeat);
            io.All("campAt", k.campAt); io.All("campPts", k.campPts); io.All("tribeMode", k.tribeMode); io.All("tribeHome", k.tribeHome); io.All("tribeStolen", k.tribeStolen); io.All("ctrlUse", k.ctrlUse);
            io.All("next_id", k.next_id); io.All("glob", k.glob); io.All("unlock_mask", k.unlock_mask); io.All("crowd", k.crowd); io.All("xstat", k.xstat); io.All("meat_eaten", k.meat_eaten);
            io.All("rng.mt", k.rng.mt); io.All("rng.meta", k.rng.meta); io.All("rng.gauss", k.rng.gauss);
            io.All("clim.phase", k.clim.phase);
            io.Num("homeOn", ref k.homeOn); io.Num("homeX", ref k.homeX); io.Num("homeY", ref k.homeY); io.Num("homeZ", ref k.homeZ); io.Num("homeFull", ref k.homeFull);
            io.Num("larderOn", ref k.larderOn); io.Num("larderX", ref k.larderX); io.Num("larderY", ref k.larderY); io.Num("larderZ", ref k.larderZ);
            io.Num("homeOrder", ref k.homeOrder); io.Num("homeGoalX", ref k.homeGoalX); io.Num("homeGoalY", ref k.homeGoalY); io.Num("homeGoalZ", ref k.homeGoalZ);
            io.Num("campMask", ref k.campMask); io.Num("campColR", ref k.campColR); io.Num("campColG", ref k.campColG); io.Num("campColB", ref k.campColB);
            io.Num("torchN", ref k.torchN); io.Num("wallN", ref k.wallN); io.Num("wallGate1", ref k.wallGate1); io.Num("outN", ref k.outN); io.Num("hutN", ref k.hutN); io.Num("hearthOn", ref k.hearthOn);
            io.Num("ctrlBreedManual", ref k.ctrlBreedManual); io.Num("toxHarm", ref k.toxHarm);
            io.Num("ctrlWeapon", ref k.ctrlWeapon); io.Num("ctrlWeaponReach", ref k.ctrlWeaponReach);
        }

        /// <summary>Kernel arrays this file doesn't know of (SaveCheck): to be named in Kernel or KernelDerived.</summary>
        public List<string> SaveUnnamed()
        {
            var io = new KernelIO { s = new SaveStore(), exact = true }; Kernel(io);
            var der = new HashSet<string>(KernelDerived.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)); var l = new List<string>();
            foreach (var f in typeof(SimKernel).GetFields())
                if (f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(NativeArray<>) && !io.named.Contains(f.Name) && !der.Contains(f.Name)) l.Add(f.Name);
            foreach (var d in der) if (typeof(SimKernel).GetField(d) == null) l.Add(d + " (gone)");
            return l;
        }

        // ---------------------------------------------------------------- the whole
        /// <summary>A copy of the state, taken between ticks on the sim's thread; Write packs it, on any.</summary>
        public sealed class Saved
        {
            internal SaveStore store; internal byte[] graph; internal int graphLen; internal bool exact;
            public Dictionary<string, int> sizes;
            public void Write(NetWriter o)
            {
                o.V(graphLen); o.Raw(graph, graphLen);
                store.sizes = sizes; store.Write(o, exact);
            }
        }

        public Saved SaveState(bool exact = false, Dictionary<string, int> sizes = null)
        {
            if (mirror) throw new InvalidOperationException("Only the host's world can be saved.");
            SaveRulesOnce();
            Settle(); SettleTerra(); FlushTerraWater();
            var g = new SaveGraphWriter(exact) { sizes = sizes };
            g.Put(landHash); g.Put(tick); g.Put((string[])GENES.Clone()); g.Put(new[] { NI, NH, NO }); g.Put(NB);
            // the ground reshaped: how high it is now, and whether it's sea
            var cells = new List<int>(); if (landEdited != null) for (int c = 0; c < nwc; c++) if (landEdited[c]) cells.Add(c);
            var high = new double[cells.Count]; var sea = new bool[cells.Count];
            for (int i = 0; i < high.Length; i++) { high[i] = water.E[cells[i]]; sea[i] = water.ocean[cells[i]]; }
            g.Put(cells.ToArray()); g.Put(high); g.Put(sea);
            // the next epoch's water is being worked out: its rivers have already moved on (StartWater)
            g.Put(waterTask != null);
            g.Put(water); g.Put(water.damLog[water.damLog.Count - 1]);
            g.Put(this);
            // the trees: which slots have one, how well it's lit, and its genome
            var up = new List<int>(); if (trees != null) for (int b = 0; b < NB; b++) if (trees[b] != null) up.Add(b);
            var lit = new double[up.Count]; for (int i = 0; i < lit.Length; i++) lit[i] = trees[up[i]].balance;
            g.Put(up.ToArray()); g.Put(lit);
            int at = g.o.len;
            foreach (int b in up)
            {
                mTree.SetLength(0);
                using (var w = new BinaryWriter(mTree, System.Text.Encoding.UTF8, true)) trees[b].genome.Write(w);
                g.o.V((int)mTree.Length); g.o.Raw(mTree.GetBuffer(), (int)mTree.Length);
            }
            if (sizes != null) sizes["(trees)"] = SaveFile.Squeeze(g.o.buf, at, g.o.len - at).Length;
            var io = new KernelIO { s = new SaveStore(), exact = exact }; Kernel(io);
            g.Put(io.numNames); g.Put(io.nums.ToArray());
            return new Saved { store = io.s, graph = g.o.buf, graphLen = g.o.len, exact = exact };
        }

        /// <summary>The state over this run, made from the save's own settings. Main thread, between ticks. Returns the water as
        /// it now is, for the viewer (ReplayData.SaveRead).</summary>
        public (sbyte[] frame, short[] surf, List<ReplayData.DamP> dams, sbyte[] still, float[] rivers) LoadState(NetReader file, bool exact = false)
        {
            SaveRulesOnce();
            Settle(); SettleWater();
            waterTask = null; water.jobHook = null;
            int gl = file.V(); if (gl < 0 || gl > file.Left) throw NetReader.Bad("state");
            var gb = new byte[gl]; file.Raw(gb, gl);
            var gr = new NetReader(gb); var g = new SaveGraphReader(gr);
            if (g.Get<int>() != landHash) throw new InvalidDataException("This world was saved before the way worlds are made changed, so it can't be made again.");
            long t = g.Get<long>(); var geneNames = g.Get<string[]>(); var net = g.Get<int[]>();
            if (g.Get<int>() != NB) throw new InvalidDataException("This world has a different number of plants now, so it can't be opened.");
            if (net.Length != 3 || net[1] != NH || net[2] != NO || net[0] > NI) throw new InvalidDataException("The animals' brains have changed since this world was saved, so it can't be opened.");
            tick = t; k.tick = t;
            // ---- the ground
            var cells = g.Get<int[]>(); var high = g.Get<double[]>(); var sea = g.Get<bool[]>();
            if (high.Length != cells.Length || sea.Length != cells.Length) throw NetReader.Bad("ground");
            foreach (int c in cells) if (c < 0 || c >= nwc) throw NetReader.Bad("ground");
            for (int i = 0; i < cells.Length; i++) { water.E[cells[i]] = high[i]; water.ocean[cells[i]] = sea[i]; }
            GroundChanged(new List<int>(cells));
            foreach (int c in tWater) tWaterMark[c] = false;
            tWater.Clear();
            // ---- the water, and what this run keeps itself
            bool ahead = g.Get<bool>();
            g.Into(water); water.damLog.Clear(); water.damLog.Add(g.Get<List<double[]>>());
            g.Into(this);
            tick = t;
            // ---- the trees, grown again side by side
            var up = g.Get<int[]>(); var lit = g.Get<double[]>();
            if (lit.Length != up.Length || (up.Length > 0 && trees == null)) throw NetReader.Bad("trees");
            var gs = new TreeGenome[up.Length];
            for (int i = 0; i < up.Length; i++)
            {
                if (up[i] < 0 || up[i] >= NB) throw NetReader.Bad("tree");
                using var br = new BinaryReader(new MemoryStream(gr.Block(1 << 16))); gs[i] = TreeGenome.Read(br);
            }
            if (trees != null)
            {
                Array.Clear(trees, 0, NB);
                System.Threading.Tasks.Parallel.For(0, up.Length, i => trees[up[i]] = new TreeForest.Grown(gs[i], tmodel) { balance = lit[i] });
            }
            // ---- the kernel
            var names = g.Get<List<string>>(); var nums = g.Get<double[]>(); if (names.Count != nums.Length) throw NetReader.Bad("numbers");
            var st = SaveStore.Read(file, exact);
            Genomes(st, geneNames, net[0]);
            var io = new KernelIO { s = st, load = true, exact = exact, had = new Dictionary<string, double>() };
            for (int i = 0; i < nums.Length; i++) io.had[names[i]] = nums[i];
            Kernel(io);
            Population = 0;
            for (int i = 0; i < MAXN; i++) if (k.alive[i]) { Population++; if (!exact) DerivedManaged(i); }
            // ---- what follows from it: the water's fields, the wet and dry ground, where things are
            water.RefreshStand();
            var wn = ComputeWater(water.TakeStanding());
            Array.Copy(wn.nw, wsd, nwc); Array.Copy(wn.nf, fresh, nwc);
            k.wsd.CopyFrom(wn.nw); k.wnear.CopyFrom(wn.nn); k.fresh.CopyFrom(wn.nf);
            RefreshCellSets(); RefreshWet();
            for (int b = 0; b < NB; b++) Habitat(b);
            BuildBgrid(); BuildRiverMap();
            if (cfg.fire)
            {
                FuelBase();
                for (int c = 0; c < nwc; c++) k.fire[c] = fireLv[c];
                RebuildNear(); PublishFire();
            }
            if (ahead) { HookWaterJobs(); var s2 = water.TakeStanding(); waterTask = System.Threading.Tasks.Task.Run(() => ComputeWater(s2)); }
            feed.Clear(); lock (eventLog) eventLog.Clear();
            var dams = new List<ReplayData.DamP>();
            foreach (var d in water.damLog[0])
                dams.Add(new ReplayData.DamP { p = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)d[0], (float)d[1], (float)d[2])), t = EvoPlanet.ToUnity(new UnityEngine.Vector3((float)d[3], (float)d[4], (float)d[5])), fill = (float)d[6] });
            return (wn.qf, wn.qs, dams, wn.qst, wn.rl);
        }

        /// <summary>A save from before a gene or a sense was added: the genes go by name (a new one starts as a founder's), and
        /// new senses, last among the brain's inputs, start unheeded.</summary>
        static void Genomes(SaveStore st, string[] names, int ni)
        {
            bool same = names.Length == NG; for (int q = 0; q < NG && same; q++) same = names[q] == GENES[q];
            foreach (var it in st.items)
            {
                if (it.kind == SaveStore.Kind.Gene && !same)
                {
                    if (it.w != names.Length) throw NetReader.Bad(it.name);
                    var was = (double[])it.a; int n = was.Length / it.w; var a = new double[n * NG];
                    for (int q = 0; q < NG; q++) { int o = Array.IndexOf(names, GENES[q]); for (int i = 0; i < n; i++) a[i * NG + q] = o >= 0 ? was[i * it.w + o] : START[q]; }
                    it.a = a; it.w = NG;
                }
                else if (it.kind >= SaveStore.Kind.Brain && it.w != NWB)
                {
                    int old = ni * NH, now = NI * NH, rest = NWB - now;
                    if (it.w != old + rest) throw NetReader.Bad(it.name);
                    var was = (float[])it.a; int n = was.Length / it.w; var a = new float[n * NWB];
                    for (int i = 0; i < n; i++) { Array.Copy(was, i * it.w, a, i * NWB, old); Array.Copy(was, i * it.w + old, a, i * NWB + now, rest); }
                    it.a = a; it.w = NWB;
                }
            }
        }

        /// <summary>The genome of the tree in this slot (null: none stands there).</summary>
        public TreeGenome TreeAt(int b) => trees != null && trees[b] != null ? trees[b].genome : null;

        // ---------------------------------------------------------------- the run's files the species analysis reads
        /// <summary>The deaths, matings and converts not analysed yet (from a save), as this run's whole record so far.</summary>
        public void LoadRecords(byte[] dead, byte[] mated, byte[] conv)
        {
            foreach (var (w, b) in new[] { (lineage, dead), (matingsF, mated), (convertsF, conv) })
            { w.Flush(); w.BaseStream.SetLength(0); w.BaseStream.Position = 0; w.Write(b); w.Flush(); }
        }
    }
}
