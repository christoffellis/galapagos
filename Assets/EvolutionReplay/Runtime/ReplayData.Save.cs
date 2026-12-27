using System;
using System.Collections.Generic;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A saved world (SimRun.Save): what the viewer keeps beside the sim. As for a guest who joins (MirrorWrite), but
    /// the water comes from the sim itself, and a plant still growing shares its genome with the sim's own tree.</summary>
    public sealed partial class ReplayData
    {
        /// <summary>Between ticks, with everything pulled (PullLive).</summary>
        public void SaveWrite(NetWriter o, SimRun run)
        {
            int bl = bushTrackCh * run.NB;
            bool sampled = bushTrackCount > bushTrackBase; o.Bool(sampled);
            if (sampled) { var bt = new byte[bl]; Buffer.BlockCopy(bushTrack, (bushTrackCount - 1 - bushTrackBase) * bl, bt, 0, bl); o.Block(bt); }
            for (int b = 0; b < run.NB; b++)
            {
                var l = plantLives[b][plantLives[b].Count - 1];
                bool own = l.tree != null && ReferenceEquals(l.tree, run.TreeAt(b));
                if (own) l.tree = null;
                o.Bool(own); run.WriteLife(o, l);
            }
            o.V(nestById.Count);
            foreach (var n in nestById.Values)
            {
                var s = EvoPlanet.ToSim(n.p); var c = (Color32)n.colour;
                run.WriteNest(o, new NestRecord { tick = n.laid, id = n.id, owner = n.owner, what = NestRecord.Laid, type = (byte)n.type, eggs = (byte)n.EggsAt(float.MaxValue),
                                                  x = s.x, y = s.y, z = s.z, height = n.height, colour = c.r | c.g << 8 | c.b << 16 });
            }
            MirrorSpecies(o, run);
            o.V(customNames.Count); foreach (var n in customNames) { o.I32(n.Key); o.Str(n.Value); }
        }

        /// <summary>After SimRun.LoadState, with the water it gave back.</summary>
        public void SaveRead(NetReader r, SimRun run, (sbyte[] frame, short[] surf, List<DamP> dams, sbyte[] still, float[] rivers) water)
        {
            for (int c = 0; c < waterCells && c < elevation.Length; c++) elevation[c] = (float)run.water.E[c];
            int bl = bushTrackCh * run.NB;
            var bt = r.Bool() ? r.Block(bl) : null; if (bt != null && bt.Length != bl) throw NetReader.Bad("plant sample");
            var lives = new PlantLife[run.NB];
            for (int b = 0; b < run.NB; b++) { bool own = r.Bool(); lives[b] = run.ReadLife(r); if (own) lives[b].tree = run.TreeAt(b); }
            var laid = new List<NestRecord>(); for (int n = r.Count(100000); n > 0; n--) laid.Add(run.ReadNest(r));
            JumpTo(run, water, bt, lives, laid);
            MirrorSpecies(r);
            customNames.Clear(); for (int n = r.Count(100000); n > 0; n--) { int k = r.I32(); customNames[k] = r.Str(); }
        }
    }
}
