using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Colonies: where a species keeps nesting in the same place. Nothing in the sim makes them; they are found
    /// here, from the nests laid lately (ReplayData.nests), and drawn like the player's home (EvoNests.DrawSite) at a
    /// stage that matches their size. Site fidelity (SimKernel.siteFid) is what lets them form: lineages whose brains
    /// evolve the pull back to where they nested return there to nest again.
    /// Every 100 ticks the nests of the last Window ticks are grouped (one species, each within JoinR of its group's
    /// centre; spawning beds left out, they're under water). Colonies then persist from one grouping to the next, so they
    /// don't jump as nests come and go:
    /// - a group matches the colony of its species nearest it (within JoinR); the colony keeps its place and only creeps
    ///   toward the group's centre (at most Creep per update, once it's more than Settle off);
    /// - a colony climbs a stage as soon as it has the nests, and drops one only StageSlack nests below it;
    /// - a colony with no group, or too few nests, lingers Grace updates before it goes;
    /// - a group with no colony becomes one once it has StageNests[0] nests.
    /// Jumping back on the timeline (or far ahead) starts afresh.
    /// A colony is trampled ground: nothing grows within ClearRadius(stage) of it (EvoPlants hides plants there, ground
    /// cover keeps only what lies on the ground, and in live play the sim kills plants there and lets no seed take root:
    /// SimRun.SetClearings). avoidPlants (off) would instead steer its bed onto free ground.</summary>
    public sealed class EvoColonies
    {
        public sealed class Colony
        {
            public int species, nests, stage, eggs, miss;
            internal bool claimed;
            public Vector3 p;                       // Unity space, on the sphere: its anchor (not the nests' raw average)
            public Vector3 origin;                  // where it was first found (never moves: its aurora's key)
        }

        sealed class Group
        {
            public int species, nests, eggs; public Vector3 p, sum; public Colony match;
            public void Add(Vector3 q) { sum += q; nests++; p = sum / nests; }
        }

        public const float Window = 4000f, JoinR = 12f, Creep = 1f, Settle = 3f;
        public const int StageSlack = 3, Grace = 3;
        public const float Clear = 2.2f, FreeSearch = 9f;
        public bool avoidPlants;
        /// <summary>How far round a colony nothing grows: its stone ring plus a little (EvoNests.DrawSite: 2.6 + 0.7 x stage).</summary>
        public static float ClearRadius(int stage) => 3.2f + 0.7f * Mathf.Clamp(stage, 0, 3);
        /// <summary>Bumped whenever the colonies are found again (for anyone mirroring them).</summary>
        public int version;
        // the plants, in 4 m cells (rebuilt each update), to keep beds off trunks
        readonly Dictionary<Vector3Int, List<Vector3>> plantCells = new Dictionary<Vector3Int, List<Vector3>>();
        static Vector3Int CellKey(Vector3 p) => new Vector3Int(Mathf.FloorToInt(p.x / 4f), Mathf.FloorToInt(p.y / 4f), Mathf.FloorToInt(p.z / 4f));

        void IndexPlants(float tick)
        {
            foreach (var l in plantCells.Values) l.Clear();
            for (int b = 0; b < data.bushes.Count; b++)
            {
                var q = data.BushPosP(b, tick);
                if (q.sqrMagnitude < 1f) continue;
                var k = CellKey(q);
                if (!plantCells.TryGetValue(k, out var l)) plantCells[k] = l = new List<Vector3>();
                l.Add(q);
            }
        }

        bool Blocked(Vector3 p)
        {
            var k = CellKey(p);
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (plantCells.TryGetValue(new Vector3Int(k.x + x, k.y + y, k.z + z), out var l))
                            foreach (var q in l) if ((q - p).sqrMagnitude < Clear * Clear) return true;
            return false;
        }

        /// <summary>The nearest spot to p (on the sphere) with no plant within Clear: rings of 12 out to FreeSearch.
        /// None free: p itself.</summary>
        Vector3 FreeSpot(Vector3 p)
        {
            if (!Blocked(p)) return p;
            float R = data.planet.R;
            EvoPlanet.Frame(p, out var east, out var north, out _);
            for (float r = 1.5f; r <= FreeSearch; r += 1.5f)
                for (int q = 0; q < 12; q++)
                {
                    float a = (q + (r % 3f == 0f ? 0.5f : 0f)) / 12f * Mathf.PI * 2f;
                    var c = (p + east * (Mathf.Cos(a) * r) + north * (Mathf.Sin(a) * r)).normalized * R;
                    if (!Blocked(c)) return c;
                }
            return p;
        }
        public static readonly int[] StageNests = { 8, 14, 22, 35 };  // camp, nesting ground, colony, settlement (4 drew ~140 camps by 10k ticks)
        /// <summary>The colonies drawn and browsed (those on dry ground), biggest first.</summary>
        public readonly List<Colony> colonies = new List<Colony>();
        readonly List<Colony> all = new List<Colony>();
        readonly List<Group> groups = new List<Group>();
        readonly ReplayData data;
        float builtTick = float.NegativeInfinity;
        /// <summary>Is this point in water (set by the director from the world): a colony centred there isn't drawn.</summary>
        public System.Func<Vector3, bool> isWet;

        public EvoColonies(ReplayData data) { this.data = data; }

        /// <summary>Group the recent nests again when the playhead has moved on (every 100 ticks).</summary>
        public void Update(float tick)
        {
            if (!data.IsPlanet || Mathf.Abs(tick - builtTick) < 100f) return;
            if (tick < builtTick - 1f || tick - builtTick > 2000f) all.Clear();     // jumped: the colonies' history doesn't apply
            builtTick = tick;
            GroupNests(tick);
            version++;
            if (avoidPlants) IndexPlants(tick);
            float R = data.planet.R;
            groups.Sort((a, b) => b.nests.CompareTo(a.nests));             // bigger groups claim their colony first
            // each group to the colony of its species nearest it
            foreach (var g in groups)
            {
                g.p = g.p.normalized * R;
                Colony best = null; float bd = JoinR * JoinR;
                foreach (var c in all)
                {
                    if (c.species != g.species) continue;
                    float d = (c.p - g.p).sqrMagnitude;
                    if (d < bd) { bd = d; best = c; }
                }
                g.match = best;
            }
            foreach (var c in all) { c.miss++; c.claimed = false; }            // miss cleared below for those still big enough
            foreach (var g in groups)
            {
                var c = g.match;
                if (c != null && c.claimed) c = null;                         // two groups on one colony: the bigger keeps it
                if (c == null)
                {
                    if (g.nests < StageNests[0]) continue;
                    var at = avoidPlants ? FreeSpot(g.p) : g.p;
                    all.Add(c = new Colony { species = g.species, p = at, origin = g.p, miss = 1 });
                }
                c.claimed = true; c.nests = g.nests; c.eggs = g.eggs;
                if (c.nests >= StageNests[0] - StageSlack) c.miss = 0;        // too few: it goes on counting toward Grace
                float off = (g.p - c.p).magnitude;
                if (off > Settle)
                {
                    var next = (c.p + (g.p - c.p) * Mathf.Min(1f, Creep / off)).normalized * R;   // creep, never jump
                    if (!avoidPlants || !Blocked(next)) c.p = next;
                }
                if (avoidPlants && Blocked(c.p)) c.p = FreeSpot(c.p);
                while (c.stage < 3 && c.nests >= StageNests[c.stage + 1]) c.stage++;
                while (c.stage > 0 && c.nests < StageNests[c.stage] - StageSlack) c.stage--;
            }
            all.RemoveAll(c => c.miss > Grace);
            colonies.Clear();
            foreach (var c in all)
                if (isWet == null || !isWet(c.p)) colonies.Add(c);           // nests round a pond: no stone ring in the water
            colonies.Sort((a, b) => b.nests.CompareTo(a.nests));
        }

        /// <summary>The nests of the last Window ticks, grouped by species and place (each joins the nearest group of its
        /// species within JoinR, else starts one).</summary>
        void GroupNests(float tick)
        {
            groups.Clear();
            var ns = data.nests;
            for (int i = data.NestIndex(tick - Window); i < ns.Count; i++)
            {
                var n = ns[i];
                if (n.laid > tick) break;
                if (n.laid < tick - Window || n.type == NestRecord.Spawn) continue;
                int sp = data.SpeciesOf(n.owner);
                if (sp < 0 || sp >= data.species.Count) continue;
                Group best = null; float bd = JoinR * JoinR;
                foreach (var g in groups)
                {
                    if (g.species != sp) continue;
                    float d = (g.p - n.p).sqrMagnitude;
                    if (d < bd) { bd = d; best = g; }
                }
                if (best == null) groups.Add(best = new Group { species = sp });
                best.Add(n.p);
                if (tick < n.end) best.eggs += n.EggsAt(tick);
            }
        }

        /// <summary>Start afresh on the next Update (the run was rewound or reloaded).</summary>
        public void Invalidate() { builtTick = float.NegativeInfinity; all.Clear(); }
    }
}
