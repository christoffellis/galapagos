// Phase timers for the sim (off by default: one bool test per phase). SimMenu.ProfileLive turns them on and prints
// where each tick's time goes. With them on, the job chain completes after each stage so the stages can be timed apart
// (a little slower than the real chain, but the same results).
using System.Diagnostics;
using System.Text;

namespace EvolutionReplay.Sim
{
    public static class SimProf
    {
        public static bool on;
        public const int PLANTS = 0, GRIDS = 1, SENSE = 2, INTERACT = 3, IMITATE = 4, FORGET = 5, ETHO = 6, PLANT_TICK = 7,
                         FOREST = 8, BUSH_TRACK = 9, WATER = 10, EVENTS = 11, RESEED = 12, REVIVE = 13, SNAPSHOT = 14, CENSUS = 15,
                         BRAIN = 16, W_EVOLVE = 17, W_FIELD = 18, W_STILL = 19, W_RIVERS = 20, W_REST = 21,
                         P_GROW = 22, P_SEEDS = 23, P_ESTABLISH = 24, P_GRID = 25, I_CELLS = 26, I_FIND = 27, I_TEACH = 28, FIRE = 29, N = 30;
        public static readonly string[] names = { "plants", "grids", "sense", "interact", "imitate", "forget", "ethogram", "plantTick",
                                                  "  forestLight", "bushTrack", "water", "events", "reseed", "revive", "snapshot", "census", "brain",
                                                  "  w.evolve", "  w.field", "  w.still", "  w.rivers", "  w.rest",
                                                  "  p.grow", "  p.seeds", "  p.establish", "  p.grid", "  i.cells", "  i.find", "  i.teach", "fire" };
        public static long established;
        public static readonly long[] t = new long[N];
        public static long Now => on ? Stopwatch.GetTimestamp() : 0;

        /// <summary>Add the time since t0 to phase s, and restart t0.</summary>
        public static void Lap(int s, ref long t0)
        {
            if (!on) return;
            long n = Stopwatch.GetTimestamp(); t[s] += n - t0; t0 = n;
        }

        public static void Reset() { for (int i = 0; i < N; i++) t[i] = 0; established = 0; }

        public static string Report(double wallMs)
        {
            var sb = new StringBuilder();
            double sum = 0;
            for (int i = 0; i < N; i++)
            {
                double ms = t[i] * 1000.0 / Stopwatch.Frequency;
                if (i != FOREST && (i < W_EVOLVE || i == FIRE)) sum += ms;
                if (ms >= wallMs * 0.002) sb.Append($"{names[i].Trim()} {ms:0}ms ({ms / wallMs:P0})  ");
            }
            sb.Append($"| established {established} ");
            sb.Append($"| ticked {sum:0}ms of {wallMs:0}ms wall");
            return sb.ToString();
        }
    }
}
