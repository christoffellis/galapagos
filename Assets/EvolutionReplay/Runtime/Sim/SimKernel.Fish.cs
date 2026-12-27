// Fishing (TRIBAL.md section 17): some of your foragers fish instead, each at a place of their own: off a deck, off a jetty's
// end, or out in a canoe (its line out is a branch of the ways, SimKernel.Ways). EvoNests.Ways finds the places; who has which,
// how much fish there is and what a catch brings: EvoTribes.Fish. No places (FISHN 0): nothing here runs.
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        // at the end of tribeHome: how many places, what a catch brings now (x a load); then each place: x, y, z, whose it is (slot
        // + 1, 0 nobody's), 1 a canoe's, which way they look; then for each animal its place + 1, and 1 when what it carries is fish
        public const int NFISH = 16, FS = 8, F_WHO = 3, F_BOAT = 4, F_LOOK = 5;
        public const int FISHN_AT = ONWAY_AT + MAXN, FISHY_AT = FISHN_AT + 1, FISH_AT = FISHN_AT + 2, FISHER_AT = FISH_AT + NFISH * FS, CATCH_AT = FISHER_AT + MAXN;
        public const int VK_FISH = 12, VK_LAND = 13;           // at it; bringing the catch home
        public const double FISH_LOAD = 7.0, BOAT_LOAD = 11.0;
        const long FISH_FOR = 50, BOAT_FOR = 80;

        public static double CatchOf(bool boat) => boat ? BOAT_LOAD : FISH_LOAD;
        public static long FishFor(bool boat) => boat ? BOAT_FOR : FISH_FOR;
        /// <summary>Villager i's place to fish (where in tribeHome), or -1.</summary>
        int FishPlace(int i, int v)
        {
            if (v != VIL_PLAYER || tribeHome[FISHN_AT] == 0.0) return -1; int f = (int)tribeHome[FISHER_AT + i] - 1;
            return f >= 0 && f < (int)tribeHome[FISHN_AT] ? FISH_AT + f * FS : -1;
        }
        bool GoFish(int i, int v)
        {
            int f = FishPlace(i, v); if (f < 0) return false;
            VGo(i, VK_FISH, tribeHome[f], tribeHome[f + 1], tribeHome[f + 2]); return true;
        }
        void Catch(int i, int v)
        {
            int f = FishPlace(i, v); if (f < 0) return;         // (the place is gone: nothing)
            carry[i] = CatchOf(tribeHome[f + F_BOAT] != 0.0) * tribeHome[FISHY_AT]; tribeHome[CATCH_AT + i] = 1.0;
        }
    }
}
