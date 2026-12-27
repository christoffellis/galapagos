using System;
using System.Collections.Generic;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Playing together: what the viewer keeps beside the sim (the water epoch, plants' genomes, nests, species),
    /// handed to a guest who joins, whose own replay data then starts at the host's tick (JumpTo).</summary>
    public sealed partial class ReplayData
    {
        /// <summary>Host, between ticks, with everything pulled (PullLive): all a joining guest's data needs.</summary>
        public void MirrorWrite(NetWriter o, SimRun run)
        {
            // the newest water epoch
            int nn = waterCells, rel = waterFrameCount - 1 - waterBase;
            var w = (frame: new sbyte[nn], surf: new short[nn], dams: damsP[damsP.Count - 1], still: new sbyte[nn], rivers: riverFrames[riverFrames.Count - 1]);
            Buffer.BlockCopy(waterFrames, rel * nn, w.frame, 0, nn);
            Buffer.BlockCopy(waterSurfFrames, (waterSurfFrames.Length / nn - 1) * nn * 2, w.surf, 0, nn * 2);
            Buffer.BlockCopy(stillFrames, (stillFrames.Length / nn - 1) * nn, w.still, 0, nn);
            run.WriteWater(o, w);
            // the newest plant sample (none in a world's first moments), and the plant standing (or last to stand) in each slot
            int bl = bushTrackCh * run.NB; var bt = new byte[bl];
            bool sampled = bushTrackCount > bushTrackBase; o.Bool(sampled);
            if (sampled) { Buffer.BlockCopy(bushTrack, (bushTrackCount - 1 - bushTrackBase) * bl, bt, 0, bl); o.Block(bt); }
            o.V(plantLives[0][0].g?.Length ?? 0);
            foreach (var l in plantLives) run.WriteLife(o, l[l.Count - 1]);
            // the nests with eggs in them
            var up = new List<NestLife>(nestById.Values);
            o.V(up.Count);
            foreach (var n in up)
            {
                var s = EvoPlanet.ToSim(n.p); var c = (Color32)n.colour;
                run.WriteNest(o, new NestRecord { tick = n.laid, id = n.id, owner = n.owner, what = NestRecord.Laid, type = (byte)n.type, eggs = (byte)n.EggsAt(float.MaxValue),
                                                  x = s.x, y = s.y, z = s.z, height = n.height, colour = c.r | c.g << 8 | c.b << 16 });
            }
            MirrorSpecies(o, run);
        }

        public void MirrorRead(NetReader r, SimRun run)
        {
            for (int c = 0; c < waterCells && c < elevation.Length; c++) elevation[c] = (float)run.water.E[c];
            var w = run.ReadWater(r);
            var bt = r.Bool() ? r.Block(bushTrackCh * run.NB) : null; if (bt != null && bt.Length != bushTrackCh * run.NB) throw NetReader.Bad("plant sample");
            run.mLifeGenes = r.Count(256); int own = plantLives[0][0].g?.Length ?? 0; if (run.mLifeGenes != own) throw NetReader.Bad("plant genes");
            var lives = new PlantLife[run.NB]; for (int b = 0; b < run.NB; b++) lives[b] = run.ReadLife(r);
            var laid = new List<NestRecord>(); for (int n = r.Count(100000); n > 0; n--) laid.Add(run.ReadNest(r));
            JumpTo(run, w, bt, lives, laid);
            MirrorSpecies(r);
        }

        /// <summary>Start again at the run's tick, with only what stands now: no history before it.</summary>
        void JumpTo(SimRun run, (sbyte[] frame, short[] surf, List<DamP> dams, sbyte[] still, float[] rivers) w, byte[] bt, PlantLife[] lives, List<NestRecord> laid)
        {
            int T = (int)run.tick;
            // snapshots are found by index (snapshot i is tick (i + 1) * every): the ones before now all show now
            run.MirrorSnapshot(); var now = run.feed.snapshots[run.feed.snapshots.Count - 1]; run.feed.snapshots.Clear();
            snapshotCount = Math.Max(1, T / every);
            chunks.Clear(); recent.Clear(); keptLive.Clear();
            liveChunkIndex = (snapshotCount - 1) / chunkSnaps; liveChunk = new List<Snapshot>(chunkSnaps);
            while (liveChunk.Count < snapshotCount - liveChunkIndex * chunkSnaps) liveChunk.Add(now);
            chunkCount = liveChunkIndex + 1;
            endTick = T; trimmedTo = T;
            story = Array.Empty<StoryEvent>(); events.Clear(); unlocks.Clear(); killer.Clear();
            deathTicks = new int[0]; deathIds = new int[0]; deathCount = 0;
            lock (decodedWater) lock (decodedSurf) lock (decodedStill) lock (decodedRivers)
            {
                decodedWater.Clear(); decodedSurf.Clear(); decodedStill.Clear(); decodedRivers.Clear();
                waterFrameCount = T / waterEvery + 1; waterBase = waterFrameCount - 1;
                waterFrames = w.frame; waterSurfFrames = w.surf; stillFrames = w.still;
                riverFrames.Clear(); riverFrames.Add(w.rivers);
                damsP.Clear(); damsP.Add(w.dams); dams.Clear(); dams.Add(new List<Vector4>());
            }
            waterVersion++;
            bushTrack = bt; bushTrackCount = bt != null ? Math.Max(1, T / bushTrackEvery) : 0; bushTrackBase = Math.Max(0, bushTrackCount - 1);
            for (int b = 0; b < lives.Length; b++) { plantLives[b].Clear(); plantLives[b].Add(lives[b]); }
            nests.Clear(); nestById.Clear();
            laid.Sort((a, b) => a.tick.CompareTo(b.tick));             // (NestIndex searches them by when they were laid)
            foreach (var n in laid) ApplyNest(n);
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!run.k.alive[i]) continue;
                int id = (int)run.k.ids[i]; EnsureId(id);
                if (born != null) { born[id] = T - (int)run.k.age[i]; died[id] = -1; }
            }
        }

        // ------------------------------------------------------------ the species, after each analysis
        public void MirrorSpecies(NetWriter o, SimRun run)
        {
            o.V(species.Count);
            foreach (var s in species)
            {
                o.Str(s.name); o.Str(s.autoName); o.Str(s.common); o.F32(s.colour.r); o.F32(s.colour.g); o.F32(s.colour.b); o.I32(s.seed); o.Z(s.parent); o.V(s.peak); o.V(s.founded);
                Floats(o, s.pop); Floats(o, s.founderGenes);
                o.V(s.change.Count); foreach (var c in s.change) o.Str(c);
            }
            o.V(popEnd);
            // each species' genome now (the curves before it aren't kept by a guest)
            int ng = SimKernel.NG; bool g = genomes != null && genomeSamples > 0;
            o.Bool(g);
            if (g) for (int s = 0; s < species.Count; s++) for (int q = 0; q < ng; q++) o.F32(genomes[(s * genomeSamples + genomeSamples - 1) * ng + q]);
            for (int i = 0; i < SimKernel.MAXN; i++) if (run.k.alive[i]) { o.V((int)run.k.ids[i] + 1); o.U8(SpeciesOf((int)run.k.ids[i])); }
            o.V(0);
        }
        static void Floats(NetWriter o, float[] a) { o.V(a?.Length ?? 0); if (a != null) o.Raw(a, a.Length * 4); }
        static float[] Floats(NetReader r) { var a = new float[r.Count(1_000_000)]; r.Raw(a, a.Length * 4); return a; }

        public void MirrorSpecies(NetReader r)
        {
            if (r.V() != species.Count) throw NetReader.Bad("species");
            foreach (var s in species)
            {
                s.name = r.Str(); s.autoName = r.Str(); s.common = r.Str(); s.colour = new Color(r.Num(), r.Num(), r.Num()); s.seed = r.I32(); s.parent = Mathf.Clamp(r.Z(), -1, species.Count - 1); s.peak = r.V(); s.founded = r.V();
                s.pop = Floats(r); var fg = Floats(r); s.founderGenes = fg.Length == SimKernel.NG ? fg : null;
                s.change.Clear(); for (int n = r.Count(1000); n > 0; n--) s.change.Add(r.Str());
            }
            popEnd = r.V();
            if (r.Bool())
            {
                var g = new float[species.Count * SimKernel.NG]; for (int i = 0; i < g.Length; i++) g[i] = r.Num();
                genomes = g; genomeSamples = 1;
            }
            int id;
            while ((id = r.V()) > 0)
            {
                if (id > 50_000_000) throw NetReader.Bad("animal id");
                EnsureId(id - 1); speciesOf[id - 1] = (byte)Math.Min(r.U8(), species.Count - 1);
            }
        }
    }
}
