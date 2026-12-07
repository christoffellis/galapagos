using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: each species drawn as up to maxPer bodies, one per body plan its members actually have.
    ///
    /// Every few seconds the living animals of each species are grouped by body plan (the measures mates judge each other
    /// by, SimKernel.BodyPlanDist: size, length, depth, neck, legs, leg length, wings, limb chains, but with every leg and
    /// every limb a full step: what the eye counts first. With mate choice's weights a herd of two- and four-legged
    /// animals stayed one group, drawn on three legs; tried offline on 50k-tick runs, _claude_scratch/ethogram/morphtest.py). A species with
    /// two or more groups of real size gets a body for each, built by EvoCreatures' forge from the group's average genome
    /// (EvoCreatures.SetMorph); a species that is all one build keeps its species body. Each animal is drawn with its
    /// group's body (Slot). Groups keep their body slot from one regrouping to the next, so bodies are rebuilt only when a
    /// group's build has really moved, and an animal changes body only when it is clearly closer to another group.</summary>
    public sealed class EvoMorphs
    {
        public int maxPer = 4;                 // bodies per species at most
        public float every = 2f;               // seconds between regroupings
        public int minMembers = 40;            // a smaller species stays one body
        public int minGroup = 12;              // a group needs this many members ...
        public float minShare = 0.08f;         // ... and this share of its species to get a body
        public float radius = 1.2f;            // the body-plan distance one group spans
        public float rebuildMove = 0.35f;      // a group's centre moves this far before its body is rebuilt
        public float stickiness = 0.3f;        // an animal changes group only when another is this much closer

        const int NF = 8;
        float nextAt = -1f;
        readonly Dictionary<int, int> slotOf = new Dictionary<int, int>();     // animal id -> morph (0..MorphSlots-1)
        readonly Morph[] morphs = new Morph[EvoCreatures.MorphSlots];
        int[] geneMap; float[] genesBuf;

        sealed class Morph { public int species = -1; public readonly float[] centre = new float[NF], built = new float[NF]; public int members; }

        // this regrouping's members, by species
        readonly Dictionary<int, List<int>> bySpecies = new Dictionary<int, List<int>>();   // species -> sim slots
        float[] feat = new float[0];                                                         // per sim slot, NF each

        public EvoMorphs() { for (int m = 0; m < morphs.Length; m++) morphs[m] = new Morph(); }

        /// <summary>The body slot this animal is drawn with, if it belongs to a group with a body that is built.</summary>
        public bool Slot(int id, EvoCreatures cr, out int slot)
        {
            slot = -1;
            if (!slotOf.TryGetValue(id, out int m) || !cr.MorphReady(m)) return false;
            slot = cr.MorphBase + m;
            return true;
        }

        /// <summary>Regroup now and then (call every frame while a live run is on).</summary>
        public void Update(SimRun run, ReplayData data, EvoCreatures cr)
        {
            if (run == null || cr == null || !cr.procedural) return;
            float now = Time.realtimeSinceStartup;
            if (now < nextAt) return;
            nextAt = now + every;
            if (geneMap == null)
            {
                geneMap = new int[data.geneNames.Count]; genesBuf = new float[data.geneNames.Count];
                for (int i = 0; i < geneMap.Length; i++) geneMap[i] = SimTables.G.TryGetValue(data.geneNames[i], out int q) ? q : -1;
            }
            ref var k = ref run.k;
            if (feat.Length != SimKernel.MAXN * NF) feat = new float[SimKernel.MAXN * NF];
            foreach (var l in bySpecies.Values) l.Clear();
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                int sp = data.SpeciesOf((int)k.ids[i]);
                if (sp < 0 || sp >= data.species.Count) continue;
                if (!bySpecies.TryGetValue(sp, out var l)) bySpecies[sp] = l = new List<int>();
                l.Add(i);
                Features(k.genes, i * SimKernel.NG, feat, i * NF);
            }
            slotOf.Clear();
            var used = new bool[morphs.Length];
            // the biggest species first: if the pool runs short, the small ones stay one body
            var order = new List<int>(bySpecies.Keys);
            order.Sort((a, b) => bySpecies[b].Count.CompareTo(bySpecies[a].Count));
            foreach (int sp in order)
            {
                var members = bySpecies[sp];
                if (members.Count < minMembers) continue;
                var groups = GroupsOf(members);
                if (groups.Count < 2) continue;                       // all one build: its species body
                // keep each group on the body slot of the nearest group it was last time
                var slots = new int[groups.Count];
                for (int gI = 0; gI < groups.Count; gI++)
                {
                    int best = -1; float bd = radius;
                    for (int m = 0; m < morphs.Length; m++)
                    {
                        if (used[m] || morphs[m].species != sp) continue;
                        float d = Dist(groups[gI].centre, 0, morphs[m].centre, 0);
                        if (d < bd) { bd = d; best = m; }
                    }
                    if (best < 0) for (int m = 0; m < morphs.Length; m++) if (!used[m] && morphs[m].species < 0) { best = m; break; }
                    if (best < 0) for (int m = 0; m < morphs.Length; m++) if (!used[m] && !InUse(m, order, sp)) { best = m; break; }
                    slots[gI] = best;
                    if (best >= 0) used[best] = true;
                }
                // members: each to its nearest group, staying with its last one unless another is clearly closer
                var sums = new double[groups.Count][];
                var counts = new int[groups.Count];
                for (int gI = 0; gI < groups.Count; gI++) sums[gI] = new double[SimKernel.NG];
                foreach (int i in members)
                {
                    int id = (int)k.ids[i];
                    int near = 0; float nd = float.MaxValue;
                    for (int gI = 0; gI < groups.Count; gI++)
                    {
                        float d = Dist(feat, i * NF, groups[gI].centre, 0);
                        if (slots[gI] >= 0 && prevSlot.TryGetValue(id, out int pm) && pm == slots[gI]) d -= stickiness;
                        if (d < nd) { nd = d; near = gI; }
                    }
                    counts[near]++;
                    var sum = sums[near]; int gi = i * SimKernel.NG;
                    for (int q = 0; q < SimKernel.NG; q++) sum[q] += k.genes[gi + q];
                    if (slots[near] >= 0) slotOf[id] = slots[near];
                }
                for (int gI = 0; gI < groups.Count; gI++)
                {
                    int m = slots[gI];
                    if (m < 0 || counts[gI] == 0) continue;
                    var mo = morphs[m];
                    bool fresh = mo.species != sp;
                    mo.species = sp; mo.members = counts[gI];
                    System.Array.Copy(groups[gI].centre, mo.centre, NF);
                    // the group's average genome, only when its build has moved enough to be worth a new body
                    if (fresh || Dist(mo.centre, 0, mo.built, 0) > rebuildMove)
                    {
                        System.Array.Copy(mo.centre, mo.built, NF);
                        for (int q = 0; q < genesBuf.Length; q++) genesBuf[q] = geneMap[q] < 0 ? 0f : (float)(sums[gI][geneMap[q]] / counts[gI]);
                        cr.SetMorph(m, sp, genesBuf);
                    }
                }
            }
            // groups that are gone: their slots go free
            for (int m = 0; m < morphs.Length; m++)
                if (!used[m] && morphs[m].species >= 0) { morphs[m].species = -1; morphs[m].members = 0; cr.ClearMorph(m); }
            prevSlot.Clear();
            foreach (var kv in slotOf) prevSlot[kv.Key] = kv.Value;
        }

        readonly Dictionary<int, int> prevSlot = new Dictionary<int, int>();

        // a slot held by a bigger species already processed this round can't be taken (they are marked used); one held
        // by a species not seen this round (extinct, or too small now) can
        bool InUse(int m, List<int> order, int sp) => morphs[m].species >= 0 && morphs[m].species != sp && bySpecies.TryGetValue(morphs[m].species, out var l) && l.Count >= minMembers;

        struct Group { public float[] centre; public int n; }

        /// <summary>Groups of a species' members (sim slots): leader clustering at `radius`, each centre settled on its
        /// members a few times; the biggest maxPer groups holding enough of the species.</summary>
        List<Group> GroupsOf(List<int> members)
        {
            var left = new List<int>(members);
            var found = new List<Group>();
            var c = new float[NF];
            while (left.Count > 0)
            {
                System.Array.Copy(feat, left[0] * NF, c, 0, NF);
                for (int it = 0; it < 3; it++)
                {
                    var sum = new float[NF]; int n = 0;
                    foreach (int i in left) if (Dist(feat, i * NF, c, 0) < radius) { for (int f = 0; f < NF; f++) sum[f] += feat[i * NF + f]; n++; }
                    if (n == 0) break;
                    for (int f = 0; f < NF; f++) c[f] = sum[f] / n;
                }
                int kept = 0;
                var rest = new List<int>(left.Count);
                foreach (int i in left) { if (Dist(feat, i * NF, c, 0) < radius) kept++; else rest.Add(i); }
                if (kept == 0) { rest.RemoveAt(0); }
                else found.Add(new Group { centre = (float[])c.Clone(), n = kept });
                left = rest;
            }
            int need = Mathf.Max(minGroup, Mathf.CeilToInt(minShare * members.Count));
            found.RemoveAll(g => g.n < need);
            found.Sort((a, b) => b.n.CompareTo(a.n));
            if (found.Count > maxPer) found.RemoveRange(maxPer, found.Count - maxPer);
            return found;
        }

        /// <summary>An animal's body plan in "one noticeable step" units (as SimKernel.BodyPlanDist, but a leg and a limb
        /// chain count one step each).</summary>
        static void Features(Unity.Collections.NativeArray<double> g, int gi, float[] o, int oi)
        {
            int ch = 0;
            for (int c = 0; c < LimbChains.MAXC; c++) if (g[gi + LimbChains.Off(c)] > 0.5) ch++;
            o[oi + 0] = (float)(g[gi + SimTables.G_SIZE] / 0.35);
            o[oi + 1] = (float)(g[gi + SimTables.G_BODY_LEN] / 0.5);
            o[oi + 2] = (float)(g[gi + SimTables.G_BODY_DEPTH] / 0.6);
            o[oi + 3] = (float)(g[gi + SimTables.G_NECK_LEN] / 0.6);
            o[oi + 4] = (float)g[gi + SimTables.G_LEGS];
            o[oi + 5] = (float)(g[gi + SimTables.G_LEG_LEN] / 0.4);
            o[oi + 6] = (float)(System.Math.Min(g[gi + SimTables.G_WINGS], 1.5) / 0.5);
            o[oi + 7] = ch;
        }

        static float Dist(float[] a, int ai, float[] b, int bi)
        {
            float s = 0f;
            for (int f = 0; f < NF; f++) { float t = a[ai + f] - b[bi + f]; s += t * t; }
            return Mathf.Sqrt(s);
        }

        /// <summary>For the HUD / debugging: how many species are drawn as several bodies, and how many bodies in all.</summary>
        public string Summary
        {
            get
            {
                var sp = new HashSet<int>(); int n = 0;
                foreach (var m in morphs) if (m.species >= 0) { sp.Add(m.species); n++; }
                return n == 0 ? "no morphs" : $"{n} morph bodies over {sp.Count} species";
            }
        }
    }
}
