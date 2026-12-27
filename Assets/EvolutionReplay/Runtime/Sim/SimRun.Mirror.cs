// Playing together (Runtime/Net): the host's sim runs; a guest's SimRun is a mirror of it. The host writes what each tick
// changed (MirrorTick, on whichever thread ticked), the guest applies it (MirrorApply) in place of simulating, and everything
// that reads the run (the view, EvoPossession, the replay data) works on the mirror as on a run of its own.
//   - the animals: births and deaths as they come, with genes (the guest derives the stats). Where each one is and what it's
//     doing: every tick near the guest's view, a rotating share of the far ones, which glide in between.
//   - the guest's own animal: all the numbers its HUD shows, every tick.
//   - the feed (LiveFeed: story, deaths, nests, plants, water epochs) as the host's own replay data gets it.
//   - everything else (plants, nests, carcasses, stores, camp) by comparison: MirrorChan holds what was last sent of a kernel
//     array and sends the entries that differ, a slice of the array each tick.
// A guest joining gets it all at once (MirrorFull). A message is untrusted: every index and count is checked (NetReader).
using System;
using System.Collections.Generic;
using EvolutionReplay.Net;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using static EvolutionReplay.Sim.SimTables;

namespace EvolutionReplay.Sim
{
    public sealed partial class SimRun
    {
        /// <summary>This run mirrors another's (a guest's): it never simulates.</summary>
        public bool mirror;
        /// <summary>Host: called at the end of every tick, on the thread that ran it.</summary>
        public Action mirrorTicked;

        /// <summary>What a guest looks at (sim space), and the animal it plays (-1: none).</summary>
        public struct MirrorView { public double x, y, z; public int slot; public long id; }

        // ---------------------------------------------------------------- kernel arrays sent by comparison
        sealed unsafe class MirrorChan
        {
            const int F64 = 0, I64 = 1, I32 = 2, U8 = 3;
            readonly void* p; readonly int kind, rows, w, parts; readonly double q;     // q: rounded to steps of q (0: as a float)
            int[] sent;

            MirrorChan(void* p, int kind, int len, int w, int parts, double q) { this.p = p; this.kind = kind; rows = len / w; this.w = w; this.parts = parts; this.q = q; }
            public static MirrorChan Of(NativeArray<double> a, int w, int parts, double q = 0, int len = -1) => new MirrorChan(a.GetUnsafePtr(), F64, len < 0 ? a.Length : len, w, parts, q);
            public static MirrorChan Of(NativeArray<long> a, int parts) => new MirrorChan(a.GetUnsafePtr(), I64, a.Length, 1, parts, 0);
            public static MirrorChan Of(NativeArray<int> a, int parts) => new MirrorChan(a.GetUnsafePtr(), I32, a.Length, 1, parts, 0);
            public static MirrorChan Of(NativeArray<byte> a, int parts) => new MirrorChan(a.GetUnsafePtr(), U8, a.Length, 1, parts, 0);

            int Wire(int i)
            {
                switch (kind)
                {
                    case F64: double v = ((double*)p)[i]; return q > 0 ? (int)Math.Round(v / q) : BitConverter.SingleToInt32Bits((float)v);
                    case I64: return (int)((long*)p)[i];
                    case I32: return ((int*)p)[i];
                    default: return ((byte*)p)[i];
                }
            }
            bool Float => kind == F64 && q <= 0;

            /// <summary>Write the entries that changed since last sent, of this tick's slice (part &lt; 0: the whole array). full: against
            /// zeroes instead, for a guest who has nothing, leaving what was sent alone.</summary>
            public void Write(NetWriter o, int index, int part, bool full)
            {
                sent ??= new int[rows * w];
                int from = 0, to = rows * w;
                if (part >= 0) { part %= parts; from = (int)((long)rows * part / parts) * w; to = (int)((long)rows * (part + 1) / parts) * w; }
                int last = 0; bool any = false;
                for (int i = from; i < to; i++)
                {
                    if (Wire(i) == (full ? 0 : sent[i])) continue;
                    int e = i + 1, same = 0;                                  // a run: on until 3 in a row are unchanged
                    for (int j = i + 1; j < to && same < 3; j++) if (Wire(j) != (full ? 0 : sent[j])) { e = j + 1; same = 0; } else same++;
                    if (!any) { o.V(index + 1); any = true; }
                    o.V(e - i); o.V(i - last); last = e;
                    for (int j = i; j < e; j++)
                    {
                        int v = Wire(j);
                        if (!full) sent[j] = v;
                        if (Float) o.I32(v); else o.Z(v);
                    }
                    i = e - 1;
                }
                if (any) o.V(0);
            }

            public void Read(NetReader r)
            {
                int at = 0, n, size = rows * w;
                while ((n = r.Count(size)) > 0)
                {
                    at += r.Count(size);
                    if (at > size - n) throw NetReader.Bad("run past the array");
                    for (int e = at + n; at < e; at++)
                    {
                        if (Float) { ((double*)p)[at] = r.Num(); continue; }
                        int v = r.Z();
                        switch (kind)
                        {
                            case F64: ((double*)p)[at] = v * q; break;
                            case I64: ((long*)p)[at] = v; break;
                            case I32: ((int*)p)[at] = v; break;
                            default: ((byte*)p)[at] = (byte)v; break;
                        }
                    }
                }
            }

            public void Zero() => UnsafeUtility.MemClear(p, (long)rows * w * (kind == F64 || kind == I64 ? 8 : kind == I32 ? 4 : 1));
        }

        MirrorChan[] mChans;
        NativeArray<double> mScal;                                          // the kernel's camp numbers, as an array
        const int MSCAL = 32;

        void MirrorInit()
        {
            if (mChans != null) return;
            mScal = new NativeArray<double>(MSCAL, Allocator.Persistent);
            const int PL = 25, NE = 20, CA = 5, ST = 5, CM = 10;             // how many ticks each group takes to go round (rows of one group go together)
            mChans = new[]
            {
                MirrorChan.Of(mScal, 1, 1),
                MirrorChan.Of(k.bpos, 3, PL), MirrorChan.Of(k.bkind, PL), MirrorChan.Of(k.bvig, 1, PL, 0.05), MirrorChan.Of(k.bfallow, PL),
                MirrorChan.Of(k.bfh, 1, PL, 0.05), MirrorChan.Of(k.buid, PL), MirrorChan.Of(k.berries, 1, PL, 0.1),
                MirrorChan.Of(k.nowner, NE), MirrorChan.Of(k.npos, 3, NE), MirrorChan.Of(k.neggs, NE), MirrorChan.Of(k.nuid, NE),
                MirrorChan.Of(k.ntype, NE), MirrorChan.Of(k.ntime, 1, NE, 20.0), MirrorChan.Of(k.ngenes, NG, NE),
                MirrorChan.Of(k.cpos, 3, CA), MirrorChan.Of(k.cmeat, 1, CA, 0.1), MirrorChan.Of(k.cborn, CA),
                MirrorChan.Of(k.storePos, 3, ST), MirrorChan.Of(k.storeFood, 1, ST, 0.1), MirrorChan.Of(k.storeCol, 3, ST),
                MirrorChan.Of(k.storeEaten, 1, ST, 0.1), MirrorChan.Of(k.storeMeat, ST),
                MirrorChan.Of(k.campAt, 3, CM), MirrorChan.Of(k.campPts, 1, CM),
                MirrorChan.Of(k.tribeMode, CM), MirrorChan.Of(k.tribeHome, 1, CM, 0, SimKernel.VA_AT), MirrorChan.Of(k.tribeStolen, 1, CM, 0.1),
            };
        }

        void MirrorDispose() { if (mScal.IsCreated) mScal.Dispose(); mChans = null; }

        // the kernel's own fields a viewer reads (the player's home and camp), in and out of mScal
        void MirrorScalars(bool put)
        {
            int i = 0; var a = mScal; ref var s = ref k;
            void D(ref double v) { if (put) v = a[i]; else a[i] = v; i++; }
            void N(ref int v) { if (put) v = (int)a[i]; else a[i] = v; i++; }
            void B(ref bool v) { if (put) v = a[i] != 0.0; else a[i] = v ? 1.0 : 0.0; i++; }
            B(ref s.homeOn); D(ref s.homeX); D(ref s.homeY); D(ref s.homeZ);
            B(ref s.larderOn); D(ref s.larderX); D(ref s.larderY); D(ref s.larderZ);
            N(ref s.homeOrder); D(ref s.homeGoalX); D(ref s.homeGoalY); D(ref s.homeGoalZ);
            D(ref s.campColR); D(ref s.campColG); D(ref s.campColB);
            N(ref s.torchN); N(ref s.wallN); N(ref s.wallGate1); B(ref s.hearthOn); N(ref s.hutN); N(ref s.outN); N(ref s.campMask); B(ref s.homeFull);
            if (put)
            {   // (counts the viewer loops to)
                s.torchN = Lim(s.torchN); s.wallN = Lim(s.wallN); s.hutN = Lim(s.hutN); s.outN = Lim(s.outN);
                k.glob[5] = Math.Max(0, Math.Min(SimKernel.NSTORE, (long)a[i]));
            }
            else a[i] = k.glob[5];
        }
        static int Lim(int n) => Math.Max(0, Math.Min(n, 64));

        // ---------------------------------------------------------------- host: the shared part of a tick
        long[] mKnown;                                                      // the animal in each slot, as sent (-1 none)
        int mStory, mEvents, mDeaths, mKills, mBirths, mPlants, mNests, mBush, mWater; object mRedo;

        /// <summary>An animal changed in place (its genes, not its id): send it again.</summary>
        void MirrorAgain(int slot) { if (mKnown != null) mKnown[slot] = -2; }

        /// <summary>What everyone gets of this tick: births and deaths, the feed since last time, and what changed in the
        /// arrays (this tick's slice; all: everything, so a guest who joins now starts level with the rest).</summary>
        public void MirrorShared(NetWriter o, bool all)
        {
            MirrorInit(); MirrorScalars(false);
            if (mKnown == null) { mKnown = new long[MAXN]; for (int i = 0; i < MAXN; i++) mKnown[i] = -1; }
            for (int i = 0; i < MAXN; i++)
            {
                long now = k.alive[i] ? k.ids[i] : -1;
                if (now == mKnown[i]) continue;
                mKnown[i] = now;
                WriteAnimal(o, i, now >= 0);
            }
            o.V(0);
            MirrorFeed(o);
            for (int c = 0; c < mChans.Length; c++) mChans[c].Write(o, c, all ? -1 : (int)(tick & 0xffffff), false);
            o.V(0);
        }

        void WriteAnimal(NetWriter o, int i, bool alive)
        {
            o.V(i + 1); o.Bool(alive);
            if (!alive) return;
            o.I32((int)k.ids[i]); o.I32((int)k.parent[i]); o.I32((int)(tick - k.age[i]));
            int gi = i * NG;
            for (int g = 0; g < NG; g++)
            {   // 16 bits over the gene's range
                double span = k.hi[g] - k.lo[g];
                o.U16(span > 0 ? (int)Math.Round(Math.Min(1.0, Math.Max(0.0, (k.genes[gi + g] - k.lo[g]) / span)) * 65535.0) : 0);
            }
            WriteMotion(o, i, 0);
        }

        void ReadAnimal(NetReader r, int i)
        {
            if (!r.Bool()) { k.alive[i] = false; k.nestOf[i] = -1; return; }
            k.ids[i] = r.I32(); k.parent[i] = r.I32(); mBorn[i] = r.I32();
            if (k.ids[i] < 0 || k.ids[i] > MIRROR_MAX_ID) throw NetReader.Bad("animal id");
            int gi = i * NG;
            for (int g = 0; g < NG; g++)
            {
                double span = k.hi[g] - k.lo[g], v = k.lo[g] + r.U16() / 65535.0 * span, whole = Math.Round(v);
                k.genes[gi + g] = Math.Abs(v - whole) <= span / 65535.0 ? whole : v;       // (0 and whole counts come out exact)
            }
            k.alive[i] = true; bornAtArr[i] = mBorn[i]; k.age[i] = Math.Max(0, tick - mBorn[i]);
            k.nestOf[i] = -1; k.preg[i] = 0; k.carry[i] = 0; k.act[i] = 0; k.hyd[i] = 1.0; k.poison[i] = 0; k.painT[i] = -100000; k.aaA[i] = -1; k.adA[i] = 1e9;
            DerivedManaged(i);
            ReadMotion(r, i, true);
        }
        const int MIRROR_MAX_ID = 50_000_000;                              // (the viewer keeps arrays by id: no huge ones)

        // ---------------------------------------------------------------- where an animal is and what it's doing (15 bytes)
        const int M_JOB = 128;                                               // (with the tribe: a villager, its job follows)
        const int M_FLY = 1, M_BURROW = 2, M_HOP = 4, M_INK = 8, M_CALL = 16, M_HOME = 32, M_YOUNG = 64, M_LOAD = 128;
        static readonly int[] M_EVERY = { 1, 4, 20 };                      // ticks between updates: near, middling, far
        const double M_NEAR = 45.0, M_MID = 100.0;

        void WriteMotion(NetWriter o, int i, int far)
        {
            double s = 32767.0 / SimPlanet.R;
            for (int q = 0; q < 3; q++) o.S16((int)Math.Round(k.pos[i * 3 + q] * s));
            for (int q = 0; q < 3; q++) o.U8((int)Math.Round(Math.Max(-1.0, Math.Min(1.0, k.hdir[i * 3 + q])) * 127.0));
            o.U8((int)Math.Max(0, Math.Min(255, k.energy[i] / Math.Max(1e-6, k.stats[i * NS + 3]) * 128.0)));
            o.U8((k.flying[i] ? M_FLY : 0) | (k.burrowed[i] ? M_BURROW : 0) | (k.hop[i] > 0 ? M_HOP : 0) | (k.ink_flash[i] > 0 ? M_INK : 0) | (k.soc[i * NSOC + SOC_CALL] > 0 ? M_CALL : 0)
                 | (k.homeBound[i] ? M_HOME : 0) | (k.preg[i] > 0 || k.nestOf[i] >= 0 ? M_YOUNG : 0) | (k.carry[i] > 0 ? M_LOAD : 0));
            long act = k.act[i];
            o.U8(((act & 255) > 0 ? (int)(act >> 8 & 7) : 0) | far << 3);
            if (k.VillageOf(i) < 0) { o.U8(k.tribeOf[i]); return; }
            int job = k.VillagerDoing(i, out bool there);                  // a villager: its job too (for the poses)
            o.U8(k.tribeOf[i] | M_JOB); o.U8((job & 127) | (there ? 128 : 0));
        }

        double[] mTo; int[] mLeft; long[] mBorn;                            // guest: where each glides to, over how many ticks; its birth
        int[] mMoving; int mMovingN; bool[] mIsMoving;

        void ReadMotion(NetReader r, int i, bool jump)
        {
            double x = r.S16(), y = r.S16(), z = r.S16(), l = Math.Sqrt(x * x + y * y + z * z);
            if (l < 1.0) throw NetReader.Bad("position");
            l = SimPlanet.R / l; mTo[i * 3] = x * l; mTo[i * 3 + 1] = y * l; mTo[i * 3 + 2] = z * l;
            for (int q = 0; q < 3; q++) k.hdir[i * 3 + q] = r.S8() / 127.0;
            k.energy[i] = r.U8() / 128.0 * k.stats[i * NS + 3];
            int f = r.U8(), a = r.U8();
            k.flying[i] = (f & M_FLY) != 0; k.burrowed[i] = (f & M_BURROW) != 0; k.hop[i] = (f & M_HOP) != 0 ? 1 : 0; k.ink_flash[i] = (f & M_INK) != 0 ? 1 : 0;
            k.soc[i * NSOC + SOC_CALL] = (f & M_CALL) != 0 ? 1 : 0; k.homeBound[i] = (f & M_HOME) != 0; k.preg[i] = (f & M_YOUNG) != 0 ? 1 : 0; k.carry[i] = (f & M_LOAD) != 0 ? 1.0 : 0.0;
            k.act[i] = (a & 7) != 0 ? (long)(a & 7) << 8 | 1 : 0;
            int tr = r.U8(), job = (tr & M_JOB) != 0 ? r.U8() : 0, va = SimKernel.VA_AT + i * SimKernel.VS;
            k.tribeOf[i] = Math.Min(SimKernel.NTRIBE, tr & ~M_JOB);
            k.tribeHome[va + SimKernel.A_KIND] = job & 127; k.tribeHome[va + SimKernel.A_THERE] = job >> 7;
            int far = Math.Min(2, a >> 3 & 3);
            if (jump) { for (int q = 0; q < 3; q++) k.pos[i * 3 + q] = mTo[i * 3 + q]; mLeft[i] = 0; k.last_spd[i] = 0; return; }
            mLeft[i] = M_EVERY[far];
            if (!mIsMoving[i]) { mIsMoving[i] = true; mMoving[mMovingN++] = i; }
        }

        // ---------------------------------------------------------------- the feed
        void MirrorFeed(NetWriter o)
        {
            var f = feed;
            o.V(f.births.Count - mBirths); for (; mBirths < f.births.Count; mBirths++) { var b = f.births[mBirths]; o.I32(b.id); o.I32(b.parent); o.I32(b.tick); }
            o.V(f.deaths.Count - mDeaths); for (; mDeaths < f.deaths.Count; mDeaths++) { var d = f.deaths[mDeaths]; o.I32(d.id); o.I32(d.tick); o.U8(d.cause); }
            o.V(f.kills.Count - mKills); for (; mKills < f.kills.Count; mKills++) { o.I32(f.kills[mKills].victim); o.I32(f.kills[mKills].killer); }
            o.V(f.story.Count - mStory);
            for (; mStory < f.story.Count; mStory++) { var s = f.story[mStory]; o.I32(s.tick); o.U8(s.type); o.I32(s.a); o.I32(s.b); o.I32(s.extra); o.F32(s.x); o.F32(s.y); o.Vec(s.p); }
            o.V(f.events.Count - mEvents); for (; mEvents < f.events.Count; mEvents++) { o.I32(f.events[mEvents].Key); o.Str(Cut(f.events[mEvents].Value)); }
            o.V(f.plants.Count - mPlants); for (; mPlants < f.plants.Count; mPlants++) { o.V(f.plants[mPlants].slot); WriteLife(o, f.plants[mPlants].life); }
            o.V(f.nests.Count - mNests); for (; mNests < f.nests.Count; mNests++) WriteNest(o, f.nests[mNests]);
            o.V(f.bushTrack.Count - mBush); for (; mBush < f.bushTrack.Count; mBush++) o.Raw(f.bushTrack[mBush], 3 * NB);
            o.V(f.water.Count - mWater); for (; mWater < f.water.Count; mWater++) WriteWater(o, f.water[mWater]);
            bool redo = f.waterRedo.HasValue && !ReferenceEquals(f.waterRedo.Value.frame, mRedo);
            o.Bool(redo);
            if (redo) { mRedo = f.waterRedo.Value.frame; WriteWater(o, f.waterRedo.Value); }
        }
        static string Cut(string s) => s != null && s.Length > 100 ? s.Substring(0, 100) : s;

        /// <summary>Host: the feed was handed to the viewer and emptied (LiveFeed.Clear); everything in it must have been sent.</summary>
        public void MirrorFeedCleared() { mStory = mEvents = mDeaths = mKills = mBirths = mPlants = mNests = mBush = mWater = 0; mRedo = null; }
        /// <summary>Host: is there anything in the feed the guests haven't had (from the player's own acts between ticks)?</summary>
        public bool MirrorFeedWaiting => feed.births.Count > mBirths || feed.deaths.Count > mDeaths || feed.kills.Count > mKills || feed.story.Count > mStory || feed.events.Count > mEvents
            || feed.plants.Count > mPlants || feed.nests.Count > mNests || feed.bushTrack.Count > mBush || feed.water.Count > mWater
            || (feed.waterRedo.HasValue && !ReferenceEquals(feed.waterRedo.Value.frame, mRedo));

        void ReadFeed(NetReader r)
        {
            var f = feed;
            for (int n = r.Count(MAXN * 4); n > 0; n--) f.births.Add((MirrorId(r), r.I32(), r.I32()));
            for (int n = r.Count(MAXN * 4); n > 0; n--) f.deaths.Add((MirrorId(r), r.I32(), (byte)r.U8()));
            for (int n = r.Count(MAXN * 4); n > 0; n--) f.kills.Add((r.I32(), r.I32()));
            for (int n = r.Count(100000); n > 0; n--) f.story.Add(new StoryEvent { tick = r.I32(), type = r.U8(), a = r.I32(), b = r.I32(), extra = r.I32(), x = r.Num(), y = r.Num(), p = r.Vec() });
            for (int n = r.Count(100000); n > 0; n--) f.events.Add(new KeyValuePair<int, string>(r.I32(), r.Str()));
            for (int n = r.Count(NB * 8); n > 0; n--) { int b = r.Index(NB); f.plants.Add((b, ReadLife(r))); }
            for (int n = r.Count(100000); n > 0; n--) f.nests.Add(ReadNest(r));
            for (int n = r.Count(64); n > 0; n--) { var b = new byte[3 * NB]; r.Raw(b, b.Length); f.bushTrack.Add(b); }
            for (int n = r.Count(16); n > 0; n--) f.water.Add(ReadWater(r));
            if (r.Bool()) f.waterRedo = ReadWater(r);
        }
        static int MirrorId(NetReader r) { int id = r.I32(); if (id < 0 || id > MIRROR_MAX_ID) throw NetReader.Bad("animal id"); return id; }

        readonly System.IO.MemoryStream mTree = new System.IO.MemoryStream();
        public void WriteLife(NetWriter o, in ReplayData.PlantLife l)
        {
            o.I32(l.tick); o.Vec(l.p); o.U8(l.kind); o.U8(l.mode); o.Block(l.g ?? Array.Empty<byte>());
            mTree.SetLength(0);
            if (l.tree != null) using (var w = new System.IO.BinaryWriter(mTree, System.Text.Encoding.UTF8, true)) l.tree.Write(w);
            o.Block(mTree.ToArray());
        }
        public ReplayData.PlantLife ReadLife(NetReader r)
        {
            var l = new ReplayData.PlantLife { tick = r.I32(), p = r.Vec(), kind = (byte)r.U8(), mode = (byte)r.U8(), g = r.Block(256) };
            if (l.g.Length != 0 && l.g.Length != NPG && mLifeGenes >= 0 && l.g.Length != mLifeGenes) throw NetReader.Bad("plant genes");
            var t = r.Block(4096);
            if (t.Length > 0) using (var br = new System.IO.BinaryReader(new System.IO.MemoryStream(t))) l.tree = Trees.TreeGenome.Read(br);
            return l;
        }
        /// <summary>Guest: how many genes a plant's record has (the viewer reads them by index).</summary>
        public int mLifeGenes = -1;

        readonly System.IO.MemoryStream mNest = new System.IO.MemoryStream();
        public void WriteNest(NetWriter o, NestRecord n)
        {
            mNest.SetLength(0);
            using (var w = new System.IO.BinaryWriter(mNest, System.Text.Encoding.UTF8, true)) n.Write(w);
            o.Raw(mNest.GetBuffer(), NestRecord.Bytes);
        }
        public NestRecord ReadNest(NetReader r) { var b = new byte[NestRecord.Bytes]; r.Raw(b, b.Length); return NestRecord.Read(b, 0); }

        public void WriteWater(NetWriter o, (sbyte[] frame, short[] surf, List<ReplayData.DamP> dams, sbyte[] still, float[] rivers) w)
        {
            o.Raw(w.frame, nwc); o.Raw(w.surf, nwc * 2); o.Raw(w.still, nwc);
            o.V(w.dams.Count); foreach (var d in w.dams) { o.Vec(d.p); o.Vec(d.t); o.F32(d.fill); }
            o.V(w.rivers.Length); o.Raw(w.rivers, w.rivers.Length * 4);
        }
        public (sbyte[] frame, short[] surf, List<ReplayData.DamP> dams, sbyte[] still, float[] rivers) ReadWater(NetReader r)
        {
            var fr = new sbyte[nwc]; var su = new short[nwc]; var st = new sbyte[nwc]; var dams = new List<ReplayData.DamP>();
            r.Raw(fr, nwc); r.Raw(su, nwc * 2); r.Raw(st, nwc);
            for (int n = r.Count(100000); n > 0; n--) dams.Add(new ReplayData.DamP { p = r.Vec(), t = r.Vec(), fill = r.Num() });
            var ri = new float[r.Count(4_000_000)]; r.Raw(ri, ri.Length * 4);
            // the guest's own copy of how far each cell is from water (its own body reads it: wet ground, swimming)
            for (int c = 0; c < nwc; c++) { wsd[c] = fr[c] * 0.25f; k.wsd[c] = wsd[c]; }
            return (fr, su, dams, st, ri);
        }

        // ---------------------------------------------------------------- one guest's part of a tick
        /// <summary>The animals round where a guest looks, a share of the rest, and all about its own.</summary>
        public void MirrorFor(NetWriter o, in MirrorView v)
        {
            for (int i = 0; i < MAXN; i++)
            {
                if (!k.alive[i]) continue;
                double dx = k.pos[i * 3] - v.x, dy = k.pos[i * 3 + 1] - v.y, dz = k.pos[i * 3 + 2] - v.z, d2 = dx * dx + dy * dy + dz * dz;
                int far = d2 < M_NEAR * M_NEAR ? 0 : d2 < M_MID * M_MID ? 1 : 2;
                if (far > 0 && (i + tick) % M_EVERY[far] != 0) continue;
                o.V(i + 1); WriteMotion(o, i, far);
            }
            o.V(0);
            int s = v.slot;
            bool own = s >= 0 && s < MAXN && k.alive[s] && k.ids[s] == v.id;
            o.Bool(own);
            if (!own) return;
            o.V(s);
            o.F32(k.energy[s]); o.F32(k.hyd[s]); o.F32(k.poison[s]); o.F32(k.last_spd[s]); o.F32(k.carry[s]);
            o.Z((int)(tick - k.painT[s])); o.Z((int)k.preg[s]); o.Z((int)k.nestOf[s]); o.Z((int)k.pregMateId[s]); o.Z((int)k.soc[s * NSOC + SOC_KIN]); o.Z((int)k.kills[s]);
            o.V((int)k.act[s]); o.Z((int)k.rally[s]);
            int aa = k.aaA[s]; o.Z(aa); o.F32(Math.Min(1e9, k.adA[s]));
            o.Bool(k.callOk[s]);
            for (int q = 0; q < SimKernel.DR; q++) o.F32(k.drain[s * SimKernel.DR + q]);
            // the plant it eats from, exactly (the rest come round every PL ticks)
            int g = k.GuestOf(s), p = g >= 0 && k.Guest(g, SimKernel.GF_EAT) > 0.0 ? (int)k.Guest(g, SimKernel.GF_PLANT) : -1;
            o.V(p + 1); if (p >= 0) o.F32(k.berries[p]);
        }

        void ReadFor(NetReader r)
        {
            int n;
            while ((n = r.Count(MAXN)) > 0) ReadMotion(r, n - 1, false);
            if (!r.Bool()) return;
            int s = r.Index(MAXN);
            k.energy[s] = r.Num(); k.hyd[s] = r.Num(); k.poison[s] = r.Num(); mOwnSpeed = r.Num(); k.carry[s] = r.Num();
            k.painT[s] = tick - r.Z(); k.preg[s] = r.Z(); k.nestOf[s] = Math.Max(-1, Math.Min(NNEST - 1, r.Z())); k.pregMateId[s] = r.Z(); k.soc[s * NSOC + SOC_KIN] = r.Z(); k.kills[s] = r.Z();
            k.act[s] = r.V(); k.rally[s] = r.Z();
            k.aaA[s] = Math.Max(-1, Math.Min(MAXN - 1, r.Z())); k.adA[s] = r.Num();
            k.callOk[s] = r.Bool();
            for (int q = 0; q < SimKernel.DR; q++) k.drain[s * SimKernel.DR + q] = r.Num();
            int p = r.Count(NB) - 1; if (p >= 0) k.berries[p] = r.Num();
            mOwn = s;
        }
        int mOwn = -1; double mOwnSpeed;

        // ---------------------------------------------------------------- guest: apply
        void MirrorAlloc()
        {
            MirrorInit();
            mTo ??= new double[MAXN * 3]; mLeft ??= new int[MAXN]; mBorn ??= new long[MAXN]; mMoving ??= new int[MAXN]; mIsMoving ??= new bool[MAXN];
        }

        void ReadShared(NetReader r)
        {
            int n;
            while ((n = r.Count(MAXN)) > 0) ReadAnimal(r, n - 1);
            ReadFeed(r);
            while ((n = r.Count(mChans.Length)) > 0) mChans[n - 1].Read(r);
            MirrorScalars(true);
        }

        /// <summary>Guest: the host's tick t, in place of one of our own.</summary>
        public void MirrorApply(NetReader r)
        {
            MirrorAlloc();
            tick = r.I32(); k.tick = tick;
            mOwn = -1;
            ReadShared(r);
            ReadFor(r);
            // the far ones glide to where they were last seen, over the ticks until the next word of them
            int keep = 0;
            for (int m = 0; m < mMovingN; m++)
            {
                int i = mMoving[m]; int left = mLeft[i];
                if (left <= 0 || !k.alive[i]) { mIsMoving[i] = false; k.last_spd[i] = 0; continue; }
                double x = k.pos[i * 3], y = k.pos[i * 3 + 1], z = k.pos[i * 3 + 2], t = 1.0 / left;
                double nx = x + (mTo[i * 3] - x) * t, ny = y + (mTo[i * 3 + 1] - y) * t, nz = z + (mTo[i * 3 + 2] - z) * t, l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (l > 1e-6) { l = SimPlanet.R / l; nx *= l; ny *= l; nz *= l; }
                k.pos[i * 3] = nx; k.pos[i * 3 + 1] = ny; k.pos[i * 3 + 2] = nz;
                k.last_spd[i] = SimPlanet.Dist3(nx, ny, nz, x, y, z);
                mLeft[i] = left - 1;
                mMoving[keep++] = i;
            }
            mMovingN = keep;
            if (mOwn >= 0) k.last_spd[mOwn] = mOwnSpeed;
            int pop = 0;
            for (int i = 0; i < MAXN; i++) if (k.alive[i]) { pop++; k.age[i] = Math.Max(0, tick - mBorn[i]); }
            Population = pop;
            if (cfg.replayEvery > 0 && tick % cfg.replayEvery == 0) ReplaySnapshot();
        }

        /// <summary>Guest: a snapshot of now (into the feed).</summary>
        public void MirrorSnapshot() => ReplaySnapshot();

        /// <summary>Guest: news from between the host's ticks (its own acts: a new body, a spawn).</summary>
        public void MirrorNews(NetReader r) { MirrorAlloc(); ReadShared(r); }

        // ---------------------------------------------------------------- a guest joins
        /// <summary>Host, between ticks: everything there is, for a guest whose world was made from the same config.</summary>
        public void MirrorFull(NetWriter o)
        {
            MirrorInit(); MirrorScalars(false);
            o.I32((int)tick);
            var e = new float[nwc]; for (int c = 0; c < nwc; c++) e[c] = (float)water.E[c];
            o.Raw(e, nwc * 4);
            MirrorStand(o, true);
            for (int i = 0; i < MAXN; i++) if (k.alive[i]) WriteAnimal(o, i, true);
            o.V(0);
            for (int c = 0; c < mChans.Length; c++) mChans[c].Write(o, c, -1, true);
            o.V(0);
            MirrorFire(o);
        }

        public void MirrorFullRead(NetReader r)
        {
            MirrorAlloc(); Settle(); SettleWater();
            tick = r.I32(); k.tick = tick;
            if (tick < 0) throw NetReader.Bad("tick");
            MirrorLand(r, true);
            MirrorStandRead(r);
            for (int i = 0; i < MAXN; i++) { k.alive[i] = false; mLeft[i] = 0; }
            feed.Clear();
            foreach (var c in mChans) c.Zero();
            int n;
            while ((n = r.Count(MAXN)) > 0) ReadAnimal(r, n - 1);
            while ((n = r.Count(mChans.Length)) > 0) mChans[n - 1].Read(r);
            MirrorScalars(true);
            MirrorFireRead(r);
        }

        // ---------------------------------------------------------------- the land and the standing water (when they change)
        float[] mLand, mStand; int mLandV = -1, mStandV = -1;

        /// <summary>Host: the ground heights that changed since last sent (nothing written, false: none).</summary>
        public bool MirrorLandChanged(NetWriter o)
        {
            if (mLand == null) { mLand = new float[nwc]; for (int c = 0; c < nwc; c++) mLand[c] = (float)water.E[c]; mLandV = TerraVersion; return false; }
            if (mLandV == TerraVersion) return false;
            mLandV = TerraVersion;
            int last = 0; bool any = false;
            for (int c = 0; c < nwc; c++)
            {
                float v = (float)water.E[c];
                if (v == mLand[c]) continue;
                mLand[c] = v; any = true; o.V(c - last + 1); o.F32(v); last = c;
            }
            o.V(0);
            return any;
        }

        /// <summary>Guest: the ground (whole: every cell; else the changed ones).</summary>
        public void MirrorLand(NetReader r, bool whole)
        {
            var cells = new List<int>();
            if (whole)
                for (int c = 0; c < nwc; c++) { double v = Ground(r); if (Math.Abs(water.E[c] - v) > 1e-4) { water.E[c] = v; cells.Add(c); } }
            else
            {
                int n, c = 0;
                while ((n = r.Count(nwc)) > 0) { c += n - 1; if (c >= nwc) throw NetReader.Bad("cell"); water.E[c] = Ground(r); cells.Add(c); }
            }
            GroundChanged(cells);
        }
        static double Ground(NetReader r) { float v = r.Num(); if (Math.Abs(v) > 1000f) throw NetReader.Bad("height"); return v; }

        /// <summary>Host: the standing water's level where it changed since last sent (whole: all of it, for one joining).</summary>
        public bool MirrorStand(NetWriter o, bool whole)
        {
            if (water.stand == null) water.RefreshStand();
            var st = water.stand;
            if (!whole)
            {
                if (mStand == null) { mStand = (float[])st.Clone(); mStandV = water.standVersion; return false; }
                if (mStandV == water.standVersion) return false;
                mStandV = water.standVersion;
            }
            int last = 0; bool any = false;
            for (int c = 0; c < nwc; c++)
            {
                float v = st[c];
                if (whole ? float.IsNaN(v) : v == mStand[c] || (float.IsNaN(v) && float.IsNaN(mStand[c]))) continue;
                if (!whole) mStand[c] = v;
                any = true; o.V(c - last + 1); o.F32(v); last = c;
            }
            o.V(0);
            return any;
        }

        void MirrorStandRead(NetReader r)
        {
            if (water.stand == null) water.RefreshStand();
            var lv = new float[nwc]; for (int i = 0; i < nwc; i++) lv[i] = float.NaN;
            int n, c = 0;
            while ((n = r.Count(nwc)) > 0) { c += n - 1; if (c >= nwc) throw NetReader.Bad("cell"); lv[c] = (float)Ground(r); }
            for (int i = 0; i < nwc; i++) water.MirrorLevel(i, lv[i]);
            water.standVersion++;
        }

        /// <summary>Guest: the standing water that changed.</summary>
        public void MirrorStandChanged(NetReader r)
        {
            int n, c = 0;
            while ((n = r.Count(nwc)) > 0)
            {
                c += n - 1; if (c >= nwc) throw NetReader.Bad("cell");
                float v = r.F32(); if (float.IsInfinity(v) || Math.Abs(v) > 1000f) throw NetReader.Bad("level");
                water.MirrorLevel(c, v);
            }
            water.standVersion++;
        }

        // ---------------------------------------------------------------- fire
        /// <summary>Host: what burns, which volcanoes erupt, and where they are.</summary>
        public void MirrorFire(NetWriter o)
        {
            o.I32((int)FireAt); o.I32(FireErupting);
            o.V(FireN); for (int i = 0; i < FireN; i++) o.I32(FireCells[i]);
            o.V(VolcanoVents.Length); foreach (int c in VolcanoVents) o.V(c);
            o.V(CraterCells.Length); foreach (int c in CraterCells) o.V(c);
        }

        public void MirrorFireRead(NetReader r)
        {
            FireAt = r.I32(); FireErupting = r.I32();
            int n = r.Count(nwc);
            if (FireCells.Length < n) FireCells = new int[Math.Max(64, n * 2)];
            for (int i = 0; i < n; i++) { int v = r.I32(); if (v < 0 || v >> 2 >= nwc) throw NetReader.Bad("fire cell"); FireCells[i] = v; }
            FireN = n;
            var vv = new int[r.Count(31)]; for (int i = 0; i < vv.Length; i++) vv[i] = r.Index(nwc);
            var cc = new int[r.Count(nwc)]; for (int i = 0; i < cc.Length; i++) cc[i] = r.Index(nwc);
            VolcanoVents = vv; CraterCells = cc;
        }
    }
}
