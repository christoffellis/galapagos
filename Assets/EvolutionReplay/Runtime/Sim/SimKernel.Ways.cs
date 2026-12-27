// Ways over the water (TRIBAL.md section 17): the player's huts out on a lake are reached by walkways (EvoNests.Ways makes the
// points, EvoTribes.Village brings them in). A villager bound for one goes to the foot of its way and along it, point by
// point, and back the same way. No ways (WAYN 0: nothing on the water): nothing here runs.
using Unity.Mathematics;
using static EvolutionReplay.Sim.SimPlanet;

namespace EvolutionReplay.Sim
{
    public unsafe partial struct SimKernel
    {
        // at the end of tribeHome: how many points, then each: x, y, z and the point it leads to on the way ashore (always an
        // earlier one; -1 at the bank); then for each animal the point it last passed + 1, 0 off the ways
        public const int NWAY = 160, WAYN_AT = VA_AT + MAXN * VS, WAY_AT = WAYN_AT + 1, ONWAY_AT = WAY_AT + NWAY * 4;
        const double WAY_PASS = 0.3, WAY_FOOT = 0.7, WAY_OF = 1.1;

        double WayD(int k, double x, double y, double z) => Dist3(tribeHome[WAY_AT + k * 4], tribeHome[WAY_AT + k * 4 + 1], tribeHome[WAY_AT + k * 4 + 2], x, y, z);
        int WayTo(int k) => (int)tribeHome[WAY_AT + k * 4 + 3];
        /// <summary>The nearest point of the ways within r, bank points left out, or -1.</summary>
        public int WayNear(double x, double y, double z, double r)
        {
            int n = (int)tribeHome[WAYN_AT], b = -1;
            for (int k = 0; k < n; k++) { if (WayTo(k) < 0) continue; double d = WayD(k, x, y, z); if (d < r) { r = d; b = k; } }
            return b;
        }
        /// <summary>Which point comes after `at` on the way to point t (-1: ashore)? -1 at the bank, `at` itself when that's t.</summary>
        int WayNext(int at, int t)
        {
            for (int k = t; k >= at; k = WayTo(k)) { if (k == at) return at; if (WayTo(k) == at) return k; }        // (it's further out: t's own line passes here)
            return WayTo(at);
        }

        /// <summary>Where villager i heads now on its way to (tx, ty, tz): there, or the next point of the ways. True while it's on
        /// the boards.</summary>
        bool WayAim(int i, double px, double py, double pz, ref double tx, ref double ty, ref double tz)
        {
            int o = ONWAY_AT + i, n = (int)tribeHome[WAYN_AT], at = (int)tribeHome[o] - 1, t = WayNear(tx, ty, tz, WAY_OF);
            if (at >= n || (at >= 0 && WayD(at, px, py, pz) > 4.0)) at = -1;                      // (carried off, or they've changed)
            if (at < 0)
            {   // off them: in a hut it's on them already; else to the foot of the way it wants
                at = WayNear(px, py, pz, 0.6);
                if (at < 0)
                {
                    tribeHome[o] = 0.0; if (t < 0) return false;
                    int foot = t; while (WayTo(foot) >= 0) foot = WayTo(foot);
                    if (WayD(foot, px, py, pz) > WAY_FOOT) { Way(foot, ref tx, ref ty, ref tz); return false; }
                    at = foot;
                }
                else if (t < 0 && !WayEnd(at)) { tribeHome[o] = 0.0; return false; }              // (only swimming by under one)
            }
            for (int q = 0; q < 3; q++)
            {
                int to = WayNext(at, t);
                if (to < 0) { tribeHome[o] = 0.0; if (t < 0) return false; int foot = t; while (WayTo(foot) >= 0) foot = WayTo(foot); Way(foot, ref tx, ref ty, ref tz); return false; }      // ashore
                if (to == at) { tribeHome[o] = at + 1; return true; }                             // it's come to where it's going: the last step by itself
                if (WayD(to, px, py, pz) > WAY_PASS) { tribeHome[o] = at + 1; Way(to, ref tx, ref ty, ref tz); return true; }
                at = to;
            }
            tribeHome[o] = at + 1; Way(at, ref tx, ref ty, ref tz); return true;
        }
        void Way(int k, ref double x, ref double y, ref double z) { x = tribeHome[WAY_AT + k * 4]; y = tribeHome[WAY_AT + k * 4 + 1]; z = tribeHome[WAY_AT + k * 4 + 2]; }
        /// <summary>Is a point the inside of a hut (no other leads to it)?</summary>
        bool WayEnd(int k) { int n = (int)tribeHome[WAYN_AT]; for (int q = k + 1; q < n; q++) if (WayTo(q) == k) return false; return true; }
    }
}
