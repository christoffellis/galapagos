using System.IO;
using EvolutionReplay.Net;

namespace EvolutionReplay.Sim
{
    public static partial class RunPrepare
    {
        /// <summary>The species as the live analysis knows them, with the records it hasn't read yet (SimRun.Flush first).</summary>
        public static void SaveLive(SaveGraphWriter g, string run, LiveAnalysis la)
        {
            lock (la)
            {
                g.Put(la);
                g.Put(ReadShared(Path.Combine(run, "lineage.bin"), -1, RecordSize(SimTables.NG), la.linOff));
                g.Put(ReadShared(Path.Combine(run, "matings.bin"), -1, 12, la.matOff));
                g.Put(File.Exists(Path.Combine(run, "converts.bin")) ? ReadShared(Path.Combine(run, "converts.bin"), -1, 8, 0) : new byte[0]);
            }
        }

        /// <summary>Back into a run just made (its own records so far are dropped).</summary>
        public static LiveAnalysis LoadLive(SaveGraphReader g, SimRun run)
        {
            var la = new LiveAnalysis(new LiveSlots());
            g.Into(la); la.linOff = la.matOff = 0;
            var dead = g.Get<byte[]>(); var mated = g.Get<byte[]>(); var conv = g.Get<byte[]>();
            if (dead.Length % RecordSize(SimTables.NG) != 0) dead = new byte[0];     // (from before a gene was added)
            run.LoadRecords(dead, mated, conv);
            return la;
        }
    }
}
