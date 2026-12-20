using System;
using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Live play: the sim runs inside Unity and the replay data grows as it goes. Each frame PullLive merges
    /// what the sim added (snapshots, births, deaths, story, events, plants, water); every so often ApplySpecies
    /// swaps in a fresh species analysis (names, colours, population and genome curves).</summary>
    public sealed partial class ReplayData
    {
        List<Snapshot> liveChunk;
        int liveChunkIndex = -1;
        // Live play is always in the moment: there is no going back, so only what drawing the present needs is kept
        // (memory stays flat however long the sim runs): the chunk of snapshots being written and the one before it (for
        // the last moments: the dying, interpolation), the current water epoch and the one before, the last few plant
        // samples, and LiveHistoryTicks of deaths, story and events (the survival panel looks back that far).
        public const int LiveKeepChunks = 1, LiveKeepWater = 2, LiveKeepBushSamples = 8, LiveHistoryTicks = 30000;
        int trimmedTo;                              // history before this tick is gone
        readonly List<int> keptLive = new List<int>();

        /// <summary>The earliest tick that can still be shown (live play forgets older snapshots).</summary>
        public int EarliestTick
        {
            get
            {
                if (!IsLive) return FirstTick;
                int first = keptLive.Count > 0 ? keptLive[0] : Math.Max(0, liveChunkIndex);
                return Math.Max(FirstTick, (first * chunkSnaps + 1) * every);
            }
        }
        public bool IsLive { get; private set; }
        int deathCount;

        /// <summary>Read a whole file even while the sim still has it open for writing (live play).</summary>
        static byte[] ReadShared(string path)
        {
            using var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
            var b = new byte[fs.Length]; int o = 0;
            while (o < b.Length) { int r = fs.Read(b, o, b.Length - o); if (r <= 0) break; o += r; }
            if (o < b.Length) Array.Resize(ref b, o);
            return b;
        }

        /// <summary>Switch to live play. The snapshots so far come in again through PullLive (from memory).</summary>
        public void BeginLive()
        {
            IsLive = true;
            snapshotCount = 0; chunkCount = 0; chunks.Clear(); recent.Clear(); keptLive.Clear();
            if (deathTicks == null) { deathTicks = new int[0]; deathIds = new int[0]; }
            deathCount = deathTicks.Length;
        }

        void EnsureId(int id)
        {
            if (id < speciesOf.Length) return;
            int n = Math.Max(id + 1, speciesOf.Length * 3 / 2 + 1024);
            int old = speciesOf.Length;
            Array.Resize(ref speciesOf, n); for (int i = old; i < n; i++) speciesOf[i] = 255;
            if (born != null)
            {
                int ol = born.Length;
                Array.Resize(ref born, n); Array.Resize(ref died, n); Array.Resize(ref cause, n);
                for (int i = ol; i < n; i++) { born[i] = -1; died[i] = -1; }
            }
        }

        /// <summary>Merge everything the sim produced since the last call.</summary>
        public void PullLive(SimRun run)
        {
            var f = run.feed;
            foreach (var s in f.snapshots)
            {
                int k = snapshotCount / chunkSnaps;
                if (k != liveChunkIndex)
                {
                    // the finished chunk stays in memory (nothing is on disk); the oldest beyond the window is dropped
                    if (liveChunk != null && liveChunkIndex >= 0)
                    {
                        chunks[liveChunkIndex] = liveChunk.ToArray(); keptLive.Add(liveChunkIndex);
                        while (keptLive.Count > LiveKeepChunks) { chunks.Remove(keptLive[0]); keptLive.RemoveAt(0); }
                    }
                    liveChunk = new List<Snapshot>(chunkSnaps); liveChunkIndex = k; chunks.Remove(k);
                }
                liveChunk.Add(s);
                snapshotCount++;
                chunkCount = k + 1;
            }
            foreach (var b in f.births)
            {
                EnsureId(b.id);
                speciesOf[b.id] = b.parent >= 0 && b.parent < speciesOf.Length && speciesOf[b.parent] != 255 ? speciesOf[b.parent] : (byte)0;   // until the next analysis
                if (born != null) { born[b.id] = b.tick; died[b.id] = -1; }
            }
            if (f.deaths.Count > 0 && born != null)
            {
                // grown by doubling, not to the exact size every frame (that copied the whole history each time); the room
                // past deathCount holds int.MaxValue ticks, past any real one, so UpperBound and DeathRange never reach it
                int n0 = deathCount, need = n0 + f.deaths.Count;
                if (need > deathTicks.Length)
                {
                    int cap = Math.Max(need, deathTicks.Length * 2 + 256), old = deathTicks.Length;
                    Array.Resize(ref deathTicks, cap); Array.Resize(ref deathIds, cap);
                    for (int i = old; i < cap; i++) deathTicks[i] = int.MaxValue;
                }
                deathCount = need;
                int q = n0;
                foreach (var d in f.deaths)
                {
                    EnsureId(d.id);
                    died[d.id] = d.tick; cause[d.id] = d.cause;
                    deathTicks[q] = d.tick; deathIds[q] = d.id; q++;
                }
            }
            foreach (var kv in f.kills) killer[kv.victim] = kv.killer;
            if (f.story.Count > 0)
            {
                int n0 = story.Length;
                Array.Resize(ref story, n0 + f.story.Count);
                for (int i = 0; i < f.story.Count; i++) story[n0 + i] = f.story[i];
            }
            events.AddRange(f.events);
            if (plantLives != null) foreach (var pl in f.plants) plantLives[pl.slot].Add(pl.life);
            foreach (var nr in f.nests) ApplyNest(nr);
            if (nests.Count > 4096) PruneNests(EarliestTick);
            foreach (var bt in f.bushTrack)
            {
                int kept = bushTrackCount - bushTrackBase;
                if (kept >= 2 * LiveKeepBushSamples)
                {   // drop the oldest: keep the last LiveKeepBushSamples - 1, then this one
                    int drop = kept - (LiveKeepBushSamples - 1);
                    Buffer.BlockCopy(bushTrack, drop * bt.Length, bushTrack, 0, (kept - drop) * bt.Length);
                    bushTrackBase += drop; kept -= drop;
                }
                if (bushTrack == null || bushTrack.Length < (kept + 1) * bt.Length) Array.Resize(ref bushTrack, 2 * LiveKeepBushSamples * bt.Length);
                Buffer.BlockCopy(bt, 0, bushTrack, kept * bt.Length, bt.Length);
                bushTrackCount++;
            }
            foreach (var w in f.water)
            {
                int nn = waterCells;
                int used = (waterFrameCount - waterBase) * nn;
                if (waterFrames == null || waterFrames.Length < used + nn) Array.Resize(ref waterFrames, used + nn);
                Buffer.BlockCopy(w.frame, 0, waterFrames, used, nn);
                if (waterSurfFrames != null)
                {
                    int su = (waterFrameCount - waterBase) * nn;
                    if (waterSurfFrames.Length < su + nn) Array.Resize(ref waterSurfFrames, su + nn);
                    Buffer.BlockCopy(w.surf, 0, waterSurfFrames, su * 2, nn * 2);
                }
                if (stillFrames != null && w.still != null)
                {
                    int sb = stillFrames.Length;
                    Array.Resize(ref stillFrames, sb + nn);
                    Buffer.BlockCopy(w.still, 0, stillFrames, sb, nn);
                    lock (decodedRivers) riverFrames.Add(w.rivers);
                }
                damsP.Add(w.dams); dams.Add(new List<Vector4>());
                waterFrameCount++;
            }
            if (f.water.Count > 0) TrimWater();
            if (f.waterRedo.HasValue) ReplaceNewestWater(f.waterRedo.Value);
            endTick = Mathf.Max(endTick, (int)run.tick);
            f.Clear();
            if (endTick - LiveHistoryTicks - trimmedTo > LiveHistoryTicks / 4) TrimHistory(endTick - LiveHistoryTicks);
        }

        /// <summary>Forget deaths, kills, story, events and plant lives from before a tick (in steps, so it is rare).</summary>
        void TrimHistory(int before)
        {
            trimmedTo = before;
            if (deathTicks != null)
            {
                int cut = UpperBound(deathTicks, before);
                for (int i = 0; i < cut; i++) killer.Remove(deathIds[i]);
                deathTicks = deathTicks[cut..]; deathIds = deathIds[cut..];
                deathCount -= cut;
            }
            int sc = StoryIndex(before);
            if (sc > 0) story = story[sc..];
            events.RemoveAll(e => e.Key < before);
            unlocks.RemoveAll(e => e.Key < before);
            if (plantLives != null)
                foreach (var l in plantLives)
                {   // keep the life that was current at the cut, and everything after
                    int k = 0;
                    while (k + 1 < l.Count && l[k + 1].tick <= before) k++;
                    if (k > 0) l.RemoveRange(0, k);
                }
        }

        /// <summary>Bumped when a held water epoch is replaced (the land was reshaped: SimRun.Terra), so the world rebuilds
        /// its ground and water even though the epoch hasn't moved on.</summary>
        public int waterVersion;

        /// <summary>The water worked out again for the land the player reshaped: it replaces the newest epoch held.</summary>
        void ReplaceNewestWater((sbyte[] frame, short[] surf, List<DamP> dams, sbyte[] still, float[] rivers) w)
        {
            int nn = waterCells;
            lock (decodedWater) lock (decodedSurf) lock (decodedStill) lock (decodedRivers)
            {
                int rel = waterFrameCount - 1 - waterBase;
                if (rel < 0) return;
                if (waterFrames != null && w.frame != null && waterFrames.Length >= (rel + 1) * nn) Buffer.BlockCopy(w.frame, 0, waterFrames, rel * nn, nn);
                if (waterSurfFrames != null && w.surf != null)
                {
                    int sf = waterSurfFrames.Length / nn;
                    if (sf > 0) Buffer.BlockCopy(w.surf, 0, waterSurfFrames, (sf - 1) * nn * 2, nn * 2);
                }
                if (stillFrames != null && w.still != null)
                {
                    int sf = stillFrames.Length / nn;
                    if (sf > 0) Buffer.BlockCopy(w.still, 0, stillFrames, (sf - 1) * nn, nn);
                    if (riverFrames.Count > 0 && w.rivers != null) riverFrames[riverFrames.Count - 1] = w.rivers;
                }
                if (damsP.Count > 0 && w.dams != null) damsP[damsP.Count - 1] = w.dams;
                decodedWater.Clear(); decodedSurf.Clear(); decodedStill.Clear(); decodedRivers.Clear();
            }
            waterVersion++;
        }

        /// <summary>Drop water epochs older than the window (the world's worker thread reads these under the same locks).</summary>
        void TrimWater()
        {
            int nn = waterCells;
            lock (decodedWater) lock (decodedSurf) lock (decodedStill) lock (decodedRivers)
            {
                int drop = waterFrameCount - waterBase - LiveKeepWater;
                if (drop <= 0) return;
                sbyte[] Cut(sbyte[] a) { if (a == null) return null; var b = new sbyte[Math.Max(0, a.Length - drop * nn)]; Buffer.BlockCopy(a, drop * nn, b, 0, b.Length); return b; }
                waterFrames = Cut(waterFrames);
                stillFrames = Cut(stillFrames);
                if (waterSurfFrames != null)
                {
                    var b = new short[Math.Max(0, waterSurfFrames.Length - drop * nn)];
                    Buffer.BlockCopy(waterSurfFrames, drop * nn * 2, b, 0, b.Length * 2);
                    waterSurfFrames = b;
                }
                riverFrames.RemoveRange(0, Math.Min(drop, riverFrames.Count));
                damsP.RemoveRange(0, Math.Min(drop, damsP.Count));
                dams.RemoveRange(0, Math.Min(drop, dams.Count));
                waterBase += drop;
                decodedWater.Clear(); decodedSurf.Clear(); decodedStill.Clear(); decodedRivers.Clear();
            }
        }

        /// <summary>Names the player gave species (their own kind), by the species' founder id (SpeciesInfo.seed): they
        /// outlast every re-analysis. Every other species goes by its generated alien name (RunPrepare.AlienName).</summary>
        public readonly Dictionary<int, string> customNames = new Dictionary<int, string>();
        /// <summary>Live: who killed whom (victim id -> killer id), for the survival panel.</summary>
        public readonly Dictionary<int, int> killer = new Dictionary<int, int>();

        /// <summary>Name a species (the player's own kind).</summary>
        public void NameSpecies(int sp, string name)
        {
            if (sp < 0 || sp >= species.Count) return;
            name = (name ?? "").Trim();
            if (name.Length == 0) { customNames.Remove(species[sp].seed); species[sp].name = species[sp].autoName ?? species[sp].common; return; }
            customNames[species[sp].seed] = name; species[sp].name = name;
        }

        /// <summary>Has the player named this species?</summary>
        public bool IsNamed(int sp) => sp >= 0 && sp < species.Count && customNames.ContainsKey(species[sp].seed);

        /// <summary>A fresh species analysis (from RunPrepare.Analyse on a worker thread) replaces the old one.</summary>
        public void ApplySpecies(RunPrepare.Result r)
        {
            for (int s = 0; s < r.species.Count && s < species.Count; s++)
            {
                var src = r.species[s]; var dst = species[s];
                dst.name = src.name; dst.autoName = src.autoName; dst.common = src.common; dst.colour = src.colour; dst.pop = src.pop;
                dst.peak = src.peak; dst.founded = src.founded; dst.seed = src.seed; dst.founderGenes = src.founderGenes; dst.parent = src.parent;
                dst.change.Clear(); dst.change.AddRange(src.change);
                if (customNames.TryGetValue(dst.seed, out var own)) dst.name = own;     // the player's name for their kind
            }
            // the animals the analysis looked at (the living and the newly dead); ids born after it read the lineage keep
            // their provisional (parent's) species
            for (int i = 0; i < r.speciesOf.Length; i++)
            {
                int id = r.speciesBase + i;
                if (r.speciesOf[i] != 255 && id >= 0 && id < speciesOf.Length) speciesOf[id] = r.speciesOf[i];
            }
            genomes = r.genomes; genomeSamples = r.genomeSamples; genomeEvery = r.genomeEvery; popEnd = r.end;
        }
    }
}
