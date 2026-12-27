// Parallel interactions (SimConfig.parallelInteract): PhaseB, the part of a tick where animals eat, fight, die and breed,
// run side by side instead of one animal after another.
//
// Space is cut into cubes TILE units wide, coloured by the parity of their x, y and z index (8 colours). Two cubes of
// the same colour are at least TILE apart, and everything PhaseB(i) touches (plants, carcasses, nests and stores in its
// reach, its prey, its parent, a nest's guards) lies within ~12 units of i, so all the tiles of one colour can run at
// once without touching the same thing. The colours run one after another; within a tile the animals go in slot order.
// What reaches further, or is shared by the whole world, waits for TileMerge (serial, in tile order): births and lays
// (free slots and nest slots), carcasses and dropped seeds (ring buffers), new stores (store slots), what a mate pays,
// and freeing a far-off nest owner. Each tile counts its own totals (xstat, food eaten ...) and events; TileMerge adds
// them up in tile order. Dice come from each animal's own stream (PR: the run seed, the tick and its id), so the result
// doesn't depend on which thread ran what: the same seed gives the same run.
//
// Compared with the serial PhaseB (parallelInteract off) the model is the same, with these differences: the order in
// which animals act (tile by tile, not slot by slot), the dice, young being born and nests laid at the end of the tick,
// a mate's search reading the others as they were after moving (alive0, age0, energy0), and story throttles (glob 0-3)
// per tile within a tick.
using Unity.Collections;
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        public const int OP_CARCASS = 1, OP_SEED = 2, OP_DELIVER = 3, OP_LAY = 4, OP_MATEPAY = 5, OP_NESTCLEAR = 6, OP_STORE = 7, OPW = 7;
        public const double TILE = 32.0;
        public const int TD = 2 * ((int)(SimPlanet.R / TILE) + 2), TH = TD / 2, TH3 = TH * TH * TH, NTILE = 8 * TH3;   // TD * TILE / 2 > R (22 at R 316)
        public const int EV_PER = 10, OP_PER = 12, NX = 18, NFK = 16;     // NX: every xstat slot (SimRun allocates xstat to match)

        // Storage, packed into a few arrays: every NativeArray field makes each job struct that carries the kernel bigger,
        // and Mono refuses to pass one over ~10 KB.
        //   alive0: per animal, alive when PhaseB began (FindMate and the alarm lesson read it in parB)
        //   tInt:  pbTile (per animal: the tile it ended PhaseA in) | tCount, tFill (per tile rank) | tOrder (the animals, by
        //          tile) | colStart (the occupied tiles of each colour) | per occupied tile (rank order, so by colour):
        //          its first animal in tOrder, how many, its event and op slots in the pools, and how many it used
        //   tLong: age0 (per animal, at the start of PhaseB) | glob per tile | the tiles' events
        //   tDbl:  energy0 (per animal, after PhaseA) | xstat, food_kind, meat_eaten, plankG per tile | the tiles' ops
        [NativeDisableParallelForRestriction] public NativeArray<bool> alive0;
        [NativeDisableParallelForRestriction] public NativeArray<int> tInt;
        [NativeDisableParallelForRestriction] public NativeArray<long> tLong;
        [NativeDisableParallelForRestriction] public NativeArray<double> tDbl;
        [NativeDisableParallelForRestriction] public NativeArray<float> scratchPool;
        [NativeDisableParallelForRestriction] public NativeArray<double> opBuf;      // a tile's own slice of the ops
        int nOp, opCap;
        const int OCCMAX = NTILE < MAXN ? NTILE : MAXN;     // occupied tiles: at most one per animal
        const int EVN = EV_PER * MAXN + 16 * OCCMAX, OPN = OP_PER * MAXN + 8 * OCCMAX;
        const int I_TILE = 0, I_COUNT = MAXN, I_FILL = I_COUNT + NTILE, I_ORDER = I_FILL + NTILE, I_COL = I_ORDER + MAXN, I_OCC = I_COL + 16,
                  I_END = I_OCC + 8 * NTILE;
        const int O_A = 0, O_N = 1, O_EV = 2, O_EVC = 3, O_OP = 4, O_OPC = 5, O_EVN = 6, O_OPN = 7;     // per occupied tile fields
        const int L_AGE = 0, L_GLOB = MAXN, L_EV = L_GLOB + NTILE * 6, L_END = L_EV + EVN * 3;
        const int D_E0 = 0, D_X = MAXN, D_FOOD = D_X + NTILE * NX, D_MEAT = D_FOOD + NTILE * NFK, D_PLANK = D_MEAT + NTILE,
                  D_OP = D_PLANK + NTILE * 2, D_END = D_OP + OPN * OPW;
        int Occ(int f, int t) => tInt[I_OCC + f * NTILE + t];
        void SetOcc(int f, int t, int v) => tInt[I_OCC + f * NTILE + t] = v;
        /// <summary>The first occupied tile of colour c (c = 8: how many are occupied), after TilePartition.</summary>
        public int ColStart(int c) => tInt[I_COL + c];
        long Age0(int j) => tLong[L_AGE + j];
        double Energy0(int j) => tDbl[D_E0 + j];

        public void AllocTiles(Allocator P)
        {
            alive0 = new NativeArray<bool>(MAXN, P);
            tInt = new NativeArray<int>(I_END, P); tLong = new NativeArray<long>(L_END, P); tDbl = new NativeArray<double>(D_END, P);
            scratchPool = new NativeArray<float>(NTILE * NI, P);
            opBuf = new NativeArray<double>(1, P);          // a placeholder (jobs need every container made); RunTile gives each tile its slice
        }

        // ---------------------------------------------------------------- an animal's own dice (splitmix64)
        static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        static ulong PrSeed(ulong seed, long tick, long id) => Mix(seed ^ Mix((ulong)tick * 0x100000001B3UL ^ Mix((ulong)id)));
        double PR()
        {
            prs += 0x9E3779B97F4A7C15UL;
            ulong z = prs;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / 9007199254740992.0);
        }
        /// <summary>PhaseB's dice: the animal's own stream in parB, the sim's otherwise.</summary>
        double Rnd() => parB ? PR() : rng.Random();

        // ---------------------------------------------------------------- deferred work
        void Op(int type, long a, long b = 0, double v = 0.0) => OpAt(type, a, b, v, 0.0, 0.0, 0.0);
        void OpAt(int type, long a, long b, double v, double x, double y, double z)
        {
            if (nOp >= opCap) return;                    // can't happen: OP_PER per animal is more than PhaseB makes
            int o = nOp++ * OPW;
            opBuf[o] = type; opBuf[o + 1] = a; opBuf[o + 2] = b; opBuf[o + 3] = v; opBuf[o + 4] = x; opBuf[o + 5] = y; opBuf[o + 6] = z;
        }

        public static int TileRank(double x, double y, double z)
        {
            const double off = TD * TILE * 0.5;
            int tx = math.clamp((int)math.floor((x + off) / TILE), 0, TD - 1);
            int ty = math.clamp((int)math.floor((y + off) / TILE), 0, TD - 1);
            int tz = math.clamp((int)math.floor((z + off) / TILE), 0, TD - 1);
            int c = (tx & 1) | (ty & 1) << 1 | (tz & 1) << 2;
            return c * TH3 + ((tx >> 1) * TH + (ty >> 1)) * TH + (tz >> 1);
        }

        /// <summary>Sort the living animals into their tiles (by colour, then tile, then slot) and give each occupied tile
        /// its share of the pools.</summary>
        public void TilePartition()
        {
            for (int t = 0; t < NTILE; t++) tInt[I_COUNT + t] = 0;
            for (int i = 0; i < MAXN; i++) if (alive[i]) tInt[I_COUNT + tInt[I_TILE + i]]++;
            int no = 0, a = 0, ev = 0, op = 0;
            for (int c = 0; c < 8; c++)
            {
                tInt[I_COL + c] = no;
                for (int t = c * TH3, e = t + TH3; t < e; t++)
                {
                    int n = tInt[I_COUNT + t];
                    if (n == 0) continue;
                    SetOcc(O_A, no, a); SetOcc(O_N, no, n); tInt[I_FILL + t] = a;
                    SetOcc(O_EV, no, ev); SetOcc(O_EVC, no, EV_PER * n + 16); ev += EV_PER * n + 16;
                    SetOcc(O_OP, no, op); SetOcc(O_OPC, no, OP_PER * n + 8); op += OP_PER * n + 8;
                    a += n; no++;
                }
            }
            tInt[I_COL + 8] = no;
            for (int i = 0; i < MAXN; i++) if (alive[i]) tInt[I_ORDER + tInt[I_FILL + tInt[I_TILE + i]]++] = i;
        }

        /// <summary>One occupied tile's PhaseB, on a copy of the kernel whose shared tallies, events, dice and scratch are
        /// the tile's own.</summary>
        public void RunTile(int t)
        {
            var k = this;
            int na = Occ(O_N, t), evc = Occ(O_EVC, t);
            k.ev_buf = tLong.GetSubArray(L_EV + Occ(O_EV, t) * 3, evc * 3); k.nEv = 0; k.nEvMax = evc - 2 * na - 8;
            k.opBuf = tDbl.GetSubArray(D_OP + Occ(O_OP, t) * OPW, Occ(O_OPC, t) * OPW); k.nOp = 0; k.opCap = Occ(O_OPC, t);
            k.xstat = tDbl.GetSubArray(D_X + t * NX, NX); for (int q = 0; q < NX; q++) k.xstat[q] = 0.0;
            k.food_kind = tDbl.GetSubArray(D_FOOD + t * NFK, food_kind.Length); for (int q = 0; q < food_kind.Length; q++) k.food_kind[q] = 0.0;
            k.meat_eaten = tDbl.GetSubArray(D_MEAT + t, 1); k.meat_eaten[0] = 0.0;
            k.plankG = tDbl.GetSubArray(D_PLANK + t * 2, 2); k.plankG[0] = plankG[0]; k.plankG[1] = 0.0;
            k.glob = tLong.GetSubArray(L_GLOB + t * 6, 6); for (int q = 0; q < 6; q++) k.glob[q] = glob[q];
            k.scratchIn = scratchPool.GetSubArray(t * NI, NI);
            for (int q = Occ(O_A, t), e = q + na; q < e; q++)
            {
                int i = tInt[I_ORDER + q];
                if (k.alive[i]) k.PhaseB(i);
            }
            SetOcc(O_EVN, t, k.nEv); SetOcc(O_OPN, t, k.nOp);
        }

        /// <summary>After the tiles, in tile order: their events and tallies, then the deferred work (whose events follow),
        /// then the nests and the plankton share, as InteractAll ends.</summary>
        public void TileMerge()
        {
            parB = false;                                   // from here on, drops and births happen at once
            nEv = 0; nEvMax = ev_buf.Length / 3 - 8; freeFrom = 0;
            int no = ColStart(8);
            for (int t = 0; t < no; t++)
            {
                int eo = L_EV + Occ(O_EV, t) * 3, en = Occ(O_EVN, t);
                for (int e = 0; e < en && nEv < ev_buf.Length / 3; e++)
                {
                    ev_buf[nEv * 3] = tLong[eo + e * 3]; ev_buf[nEv * 3 + 1] = tLong[eo + e * 3 + 1]; ev_buf[nEv * 3 + 2] = tLong[eo + e * 3 + 2];
                    nEv++;
                }
                for (int q = 0; q < NX; q++) xstat[q] += tDbl[D_X + t * NX + q];
                for (int q = 0; q < food_kind.Length; q++) food_kind[q] += tDbl[D_FOOD + t * NFK + q];
                meat_eaten[0] += tDbl[D_MEAT + t];
                plankG[1] += tDbl[D_PLANK + t * 2 + 1];
                for (int q = 0; q < 4; q++) glob[q] = math.max(glob[q], tLong[L_GLOB + t * 6 + q]);
            }
            for (int t = 0; t < no; t++)
            {
                int oo = D_OP + Occ(O_OP, t) * OPW, on = Occ(O_OPN, t);
                for (int o = 0; o < on; o++)
                {
                    int b = oo + o * OPW;
                    int type = (int)tDbl[b];
                    long a = (long)tDbl[b + 1], bb = (long)tDbl[b + 2];
                    double v = tDbl[b + 3], x = tDbl[b + 4], y = tDbl[b + 5], z = tDbl[b + 6];
                    switch (type)
                    {
                        case OP_CARCASS: DropCarcassNow(x, y, z, v); break;
                        case OP_SEED: DropSeedNow(x, y, z, a, bb); break;
                        case OP_MATEPAY: energy[(int)a] -= v; break;
                        case OP_NESTCLEAR: if (neggs[(int)a] <= 0 && OwnerHere((int)a, out int os)) nestOf[os] = -1; break;
                        case OP_STORE: NewStoreNow((int)a, x, y, z, v); break;
                        case OP_DELIVER: Deliver((int)a); break;
                        case OP_LAY: TryLay((int)a, (int)bb); break;
                    }
                }
            }
            NestTick();
            plankG[0] = math.min(1.0, PLANK_SUPPLY / math.max(1e-9, plankG[1])); plankG[1] = 0.0;
            nEvOut[0] = nEv; nEvOut[1] = CountAlive();
        }

        /// <summary>A load left at a new store (OP_STORE), as Stores does it serially: into a store there (one made earlier
        /// this tick, say), else into the first free slot; with no slot free the animal keeps its load.</summary>
        void NewStoreNow(int i, double tx, double ty, double tz, double amount)
        {
            int best = -1, free = -1, meat = LoadMeat(i); double bd = STORE_MERGE;
            int hi = (int)glob[5];
            for (int s = 0; s < hi; s++)
            {
                if (storeFood[s] > 0.0)
                {
                    if (storeMeat[s] != meat) continue;                   // meat and fruit are kept apart
                    double d = Dist3(storePos[s * 3], storePos[s * 3 + 1], storePos[s * 3 + 2], tx, ty, tz);
                    if (d < bd) { bd = d; best = s; }
                }
                else if (free < 0) free = s;
            }
            if (free < 0 && hi < NSTORE) free = hi;
            int q = best >= 0 ? best : free;
            if (q < 0) { carry[i] += amount; return; }
            if (best < 0)
            {
                storePos[q * 3] = tx; storePos[q * 3 + 1] = ty; storePos[q * 3 + 2] = tz; storeEaten[q] = 0.0; storeMeat[q] = (byte)meat;
                for (int c = 0; c < 3; c++) storeCol[q * 3 + c] = genes[i * NG + 12 + c];
            }
            storeFood[q] += amount;
            if (q >= glob[5]) glob[5] = q + 1;
        }

        /// <summary>parB's whole interaction step on one thread (for the profiler's ablation, which times PhaseB alone).</summary>
        public void InteractTilesSerial()
        {
            TilePartition();
            for (int t = 0, n = ColStart(8); t < n; t++) RunTile(t);
            TileMerge();
        }
    }
}
