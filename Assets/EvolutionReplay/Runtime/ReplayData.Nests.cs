using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>One change to a nest, as the sim writes it to nests.bin (SimRun.NestRec): laid, an egg lost (eaten or
    /// trampled), hatched, or lost (too cold, dried out, its tree died).</summary>
    public struct NestRecord
    {
        public const int Bytes = 36;
        public const byte Laid = 0, EggLost = 1, Hatched = 2, Lost = 3;
        public const byte Den = 0, Spawn = 1, Mound = 2, Tree = 3;
        public int tick, id, owner, colour;
        public byte what, type, eggs, extra;
        public float x, y, z, height;
        public Vector3 p;                    // Unity space (filled by WithUnity / Read)

        public void Write(BinaryWriter w)
        {
            w.Write(tick); w.Write(id); w.Write(what); w.Write(type); w.Write(eggs); w.Write(extra);
            w.Write(x); w.Write(y); w.Write(z); w.Write(owner); w.Write(height); w.Write(colour);
        }

        public NestRecord WithUnity() { var r = this; r.p = EvoPlanet.ToUnity(new Vector3(x, y, z)); return r; }

        public static NestRecord Read(byte[] b, int o) => new NestRecord
        {
            tick = BitConverter.ToInt32(b, o), id = BitConverter.ToInt32(b, o + 4), what = b[o + 8], type = b[o + 9], eggs = b[o + 10], extra = b[o + 11],
            x = BitConverter.ToSingle(b, o + 12), y = BitConverter.ToSingle(b, o + 16), z = BitConverter.ToSingle(b, o + 20),
            owner = BitConverter.ToInt32(b, o + 24), height = BitConverter.ToSingle(b, o + 28), colour = BitConverter.ToInt32(b, o + 32),
        }.WithUnity();
    }

    /// <summary>A nest from laying to its end: where, what kind, its parent's colour, and how many eggs it held when.</summary>
    public sealed class NestLife
    {
        public int id, type, owner, laid, end = int.MaxValue;
        public byte endWhat;                 // NestRecord.Hatched / Lost / EggLost (emptied)
        public Vector3 p;
        public float height;
        public Color colour;
        public readonly List<int> eggTick = new List<int>();
        public readonly List<byte> eggCount = new List<byte>();

        public int EggsAt(float tick)
        {
            int n = 0;
            for (int i = 0; i < eggTick.Count && eggTick[i] <= tick; i++) n = eggCount[i];
            return n;
        }
    }

    public sealed partial class ReplayData
    {
        /// <summary>Every nest in the run, in the order they were laid.</summary>
        public readonly List<NestLife> nests = new List<NestLife>();
        readonly Dictionary<int, NestLife> nestById = new Dictionary<int, NestLife>();
        /// <summary>No nest lasts longer than this (incubation, a cold stall), plus the empty nest left behind.</summary>
        public const int NestMaxLife = 3000;
        public bool HasNests => nests.Count > 0;

        void LoadNests(string runDir)
        {
            string f = Path.Combine(runDir, "nests.bin");
            if (!File.Exists(f)) return;
            byte[] b = ReadShared(f);
            for (int o = 0; o + NestRecord.Bytes <= b.Length; o += NestRecord.Bytes) ApplyNest(NestRecord.Read(b, o));
        }

        public void ApplyNest(in NestRecord r)
        {
            if (r.what == NestRecord.Laid)
            {
                var l = new NestLife
                {
                    id = r.id, type = r.type, owner = r.owner, laid = r.tick, p = r.p, height = r.height,
                    colour = new Color((r.colour & 255) / 255f, (r.colour >> 8 & 255) / 255f, (r.colour >> 16 & 255) / 255f),
                };
                l.eggTick.Add(r.tick); l.eggCount.Add(r.eggs);
                nests.Add(l); nestById[r.id] = l;
                return;
            }
            if (!nestById.TryGetValue(r.id, out var n)) return;
            n.eggTick.Add(r.tick); n.eggCount.Add(r.what == NestRecord.EggLost ? r.eggs : (byte)0);
            if (r.what != NestRecord.EggLost || r.eggs == 0)
            {
                n.end = r.tick; n.endWhat = r.what;
                nestById.Remove(r.id);
            }
        }

        /// <summary>Index of the first nest that could still be standing (or lying empty) at a tick.</summary>
        public int NestIndex(float tick)
        {
            float t0 = tick - NestMaxLife;
            int l = 0, h = nests.Count;
            while (l < h) { int m = (l + h) >> 1; if (nests[m].laid < t0) l = m + 1; else h = m; }
            return l;
        }

        /// <summary>Live play: forget nests long gone (memory stays flat however long it runs).</summary>
        void PruneNests(int before)
        {
            int k = 0;
            while (k < nests.Count && nests[k].laid < before - NestMaxLife && nests[k].end < before) k++;
            if (k > 512) nests.RemoveRange(0, k);
        }
    }
}
