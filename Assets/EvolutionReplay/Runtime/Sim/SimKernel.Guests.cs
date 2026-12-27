namespace EvolutionReplay.Sim
{
    /// <summary>Playing together (Runtime/Net): the animals the host's guests control. Each one's keys take the place of its
    /// brain's outputs as the host's own do (ctrl*). They sit in the end of ctrlUse, after the host's use counters, one block
    /// of GF_N numbers a guest: Mono passes the kernel by value and won't past ~10 kB, so no new fields. With no guests
    /// (solo play, headless runs) one read of the count is all this costs, and nothing changes.</summary>
    public partial struct SimKernel
    {
        public const int GUESTS = 3;
        public const int GF_SLOT = 0, GF_ID = 1, GF_TURN = 2, GF_SPEED = 3, GF_BITE = 4, GF_FLY = 5, GF_CALL = 6, GF_EAT = 7, GF_PLANT = 8,
            GF_PLANTUID = 9, GF_STORE = 10, GF_MANUAL = 11, GF_BREED = 12, GF_MATE = 13, GF_MATEID = 14, GF_N = 15;
        /// <summary>How many guest blocks are in use, then the blocks; then who gave the tribe's order and who last called it
        /// (0 the host, else 1 + the guest's block).</summary>
        public const int G_COUNT = CU_N, G_AT = CU_N + 1, G_LEAD = G_AT + GUESTS * GF_N, G_CALLER = G_LEAD + 1, CU_LEN = G_CALLER + 1;

        /// <summary>Which guest controls animal i (-1: none). By slot and id, as the host's.</summary>
        public int GuestOf(int i)
        {
            int n = (int)ctrlUse[G_COUNT];
            for (int g = 0; g < n; g++)
                if ((int)ctrlUse[G_AT + g * GF_N + GF_SLOT] == i && (long)ctrlUse[G_AT + g * GF_N + GF_ID] == ids[i]) return g;
            return -1;
        }
        public double Guest(int g, int f) => ctrlUse[G_AT + g * GF_N + f];

        /// <summary>The animal of whoever gave the order (G_LEAD) or the call (G_CALLER): its slot, -1 if it isn't alive.</summary>
        public int Leader(int which)
        {
            int g = (int)ctrlUse[which] - 1, s; long id;
            if (g < 0) { if (!ctrlOn) return -1; s = ctrlSlot; id = ctrlId; }
            else { if (g >= (int)ctrlUse[G_COUNT]) return -1; s = (int)Guest(g, GF_SLOT); id = (long)Guest(g, GF_ID); }
            return s >= 0 && s < MAXN && alive[s] && ids[s] == id ? s : -1;
        }

        /// <summary>Is animal i a player's: the host's or a guest's?</summary>
        public bool IsPlayer(int i) => (ctrlOn && i == ctrlSlot && ids[i] == ctrlId) || GuestOf(i) >= 0;
    }
}
