using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The field journal: the road toward a kind that could found a village. Four pillars fill in any order from
    /// entries, each worked out from what is really happening in the sim (nothing is found or bought):
    /// - Social: your young grow up, your kind gathers round you, answers your rally call, hears your alarm.
    /// - Hands: claws, a trunk or tentacles (the parts that could one day handle things) grow in your line.
    /// - Range: biomes visited (a little), and settled (a lot): a home where your kind has bred.
    /// - a fourth pillar, still to be decided (shown greyed).
    /// When all are full your kind is ready to settle: the hook for a later village stage.</summary>
    public sealed class EvoJournal
    {
        public enum Pillar { Social, Hands, Range, Fourth }
        public static readonly string[] PillarNames = { "Social", "Hands", "Range", "To come" };
        public const int PillarCount = 4;
        const float PillarFull = 100f;

        public sealed class Entry
        {
            public string key, title;
            public Pillar pillar;
            public float points;
            public bool done, noted;            // noted: seen but not done yet (a biome visited, not settled)
        }

        public readonly List<Entry> entries = new List<Entry>();
        readonly Dictionary<string, Entry> byKey = new Dictionary<string, Entry>();
        public readonly List<string> news = new List<string>();
        public bool readyAnnounced;

        // ---------------------------------------------------------------- biomes
        public enum Biome { Polar, Mountain, Desert, Jungle, Shore, Temperate }
        public static readonly string[] BiomeNames = { "polar snow", "mountains", "desert", "jungle", "shoreline", "temperate land" };

        /// <summary>The biome at a point, from the planet's temperature, rain, height and water (thresholds to tune).</summary>
        public static Biome BiomeAt(ReplayData data, SimRun run, double sx, double sy, double sz, float tick)
        {
            var pU = EvoPlanet.ToUnity(new Vector3((float)sx, (float)sy, (float)sz));
            float elev = data.ElevationAt(pU);
            float T = data.planet.Temperature(pU, tick, elev);
            float rain = data.planet.Weather(pU, tick).y;
            int wc = SimPlanet.CellOf(sx, sy, sz, SimKernel.NWW);
            float wsd = run.k.wsd[wc], fresh = run.k.fresh[wc];
            if (T < 0.18f) return Biome.Polar;
            if (elev > 14f) return Biome.Mountain;
            if (wsd > -5f) return Biome.Shore;                      // in or right beside water
            if (rain < 0.35f && -fresh > 40f) return Biome.Desert;   // dry, and far from fresh water
            if (T > 0.62f && rain > 0.6f) return Biome.Jungle;
            return Biome.Temperate;
        }

        // ---------------------------------------------------------------- homes and settlements
        // A home grows through nests: animals bound to it lay their eggs there (SimKernel, HOME_NEST), and the ground
        // round it turns into a nesting ground (EvoGroundMemory.Nesting, EvoGroundCover). Stages:
        //   camp (just made) -> nesting ground (2 broods of your kind) -> colony (5 broods, 3 young born) ->
        //   settlement (10 broods, 8 born, 6 of your kind living there). A brood is a clutch laid within 20 of home, or a
        //   live-born litter there. A colony counts as settling its biome.
        public static readonly string[] StageNames = { "camp", "nesting ground", "colony", "settlement" };
        static readonly int[] StageNests = { 0, 2, 5, 10 }, StageBirths = { 0, 0, 3, 8 }, StageLiving = { 0, 0, 0, 6 };
        public sealed class Home
        {
            public double x, y, z; public Biome biome; public int births, living, stage;
            public Color colour = Color.white;     // the founder's colour (its aurora is in it)
            public readonly HashSet<long> nests = new HashSet<long>();
            public bool settled => stage >= 2;
            /// <summary>What it needs for the next stage ("3/5 nests · 1/3 born"), or null at the top.</summary>
            public string Next()
            {
                if (stage >= 3) return null;
                int s = stage + 1;
                var l = new List<string> { $"{Mathf.Min(nests.Count, StageNests[s])}/{StageNests[s]} broods" };
                if (StageBirths[s] > 0) l.Add($"{Mathf.Min(births, StageBirths[s])}/{StageBirths[s]} born");
                if (StageLiving[s] > 0) l.Add($"{Mathf.Min(living, StageLiving[s])}/{StageLiving[s]} living here");
                return string.Join(" · ", l);
            }
        }
        public readonly List<Home> homes = new List<Home>();
        public Home current;
        public const double HomeRadius = 20.0; const double LivingRadius = 25.0;

        public void SetHome(double x, double y, double z, Biome b)
        {
            current = new Home { x = x, y = y, z = z, biome = b };
            homes.Add(current);
        }

        public EvoJournal()
        {
            Add("young", "A young one of yours grew up", Pillar.Social, 25);
            Add("kin3", "Three of your kind around you", Pillar.Social, 12);
            Add("kin6", "Six of your kind around you", Pillar.Social, 18);
            Add("kin10", "Ten of your kind around you: a herd", Pillar.Social, 25);
            Add("rally3", "Three answered your call", Pillar.Social, 12);
            Add("rally6", "Six answered your call", Pillar.Social, 18);
            Add("rally10", "Ten answered your call", Pillar.Social, 25);
            Add("alarm", "Your alarm call warned your kind", Pillar.Social, 15);
            Add("settlement", "A settlement: your kind lives and breeds in one place", Pillar.Social, 25);
            Add("nestground", "A nesting ground at your home", Pillar.Range, 10);
            Add("hands1", "A grasping part buds in your line (claws, trunk or tentacles)", Pillar.Hands, 30);
            Add("hands2", "Grasping parts take hold in your line", Pillar.Hands, 35);
            Add("hands3", "Strong grasping parts in your line", Pillar.Hands, 35);
            Add("fire", "Fire: you carried a flame on a stick", Pillar.Hands, 30);
            Add("hearth", "A hearth by your home", Pillar.Hands, 25);
            for (int b = 0; b < BiomeNames.Length; b++)
            {
                Add("visit" + b, "Walked the " + BiomeNames[b], Pillar.Range, 5);
                Add("settle" + b, "Settled the " + BiomeNames[b], Pillar.Range, 25);
            }
        }

        void Add(string key, string title, Pillar p, float pts)
        {
            var e = new Entry { key = key, title = title, pillar = p, points = pts };
            entries.Add(e); byKey[key] = e;
        }

        public void Done(string key)
        {
            if (!byKey.TryGetValue(key, out var e) || e.done) return;
            e.done = true; e.noted = false;
            news.Add($"Journal · {e.title}  (+{PillarNames[(int)e.pillar]})");
        }

        void Note(string key) { if (byKey.TryGetValue(key, out var e) && !e.done) e.noted = true; }

        public float Fill(Pillar p)
        {
            if (p == Pillar.Fourth) return 0f;
            float s = 0f;
            foreach (var e in entries) if (e.pillar == p && e.done) s += e.points;
            return Mathf.Clamp01(s / PillarFull);
        }

        public bool Ready => Fill(Pillar.Social) >= 1f && Fill(Pillar.Hands) >= 1f && Fill(Pillar.Range) >= 1f;   // the fourth joins later

        float nextCheck;

        /// <summary>A few times a second: what the host and its line have managed (see the entries).</summary>
        public void Update(SimRun run, ReplayData data, EvoLineage line, int hostSlot, float tick)
        {
            ref var k = ref run.k;
            // births near the current home (every frame, so none are missed)
            if (current != null)
                foreach (int i in line.newKin)
                {
                    double d = SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], current.x, current.y, current.z);
                    if (d > HomeRadius) continue;
                    current.births++;
                    // a live-born litter is a brood too (live bearers build no nests): one per mother per 200 ticks.
                    // Live-born young start 35% grown (SimKernel LIVE_GROWN; hatchlings start smaller)
                    double g0 = k.grow0[i];
                    if (g0 > 0.33 && g0 < 0.37) current.nests.Add(-(k.parent[i] * 100000L + run.tick / 200) - 1);
                }
            if (Time.realtimeSinceStartup < nextCheck || hostSlot < 0) return;
            nextCheck = Time.realtimeSinceStartup + 0.25f;

            var b = BiomeAt(data, run, k.pos[hostSlot * 3], k.pos[hostSlot * 3 + 1], k.pos[hostSlot * 3 + 2], tick);
            Done("visit" + (int)b);
            Note("settle" + (int)b);

            long kin = k.soc[hostSlot * SimKernel.NSOC + 6];         // SOC_KIN: look-alikes within KIN_NEAR
            if (kin >= 3) Done("kin3");
            if (kin >= 6) Done("kin6");
            if (kin >= 10) Done("kin10");

            // the home: the nests of your kind round it (any of your line, or of your species), who lives there
            int hostSpecies = data.SpeciesOf((int)k.ids[hostSlot]);
            if (current != null)
            {
                for (int q = 0; q < SimKernel.NNEST; q++)
                {
                    if (k.neggs[q] <= 0 || current.nests.Contains(k.nuid[q])) continue;
                    int owner = (int)k.nowner[q];
                    if (!line.InLine(owner) && data.SpeciesOf(owner) != hostSpecies) continue;
                    if (SimPlanet.Dist3(k.npos[q * 3], k.npos[q * 3 + 1], k.npos[q * 3 + 2], current.x, current.y, current.z) > HomeRadius) continue;
                    current.nests.Add(k.nuid[q]);
                }
                current.living = 0;
            }
            // the line: grown young, and the biggest grasping part
            double hands = 0.0;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i]) continue;
                if (current != null && (line.InLine((int)k.ids[i]) || data.SpeciesOf((int)k.ids[i]) == hostSpecies)
                    && SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], current.x, current.y, current.z) <= LivingRadius) current.living++;
                if (!line.InLine((int)k.ids[i])) continue;
                int g = i * SimKernel.NG;
                hands = System.Math.Max(hands, System.Math.Max(k.genes[g + 20], System.Math.Max(k.genes[g + 19], k.genes[g + 27])));
                if (line.GenOf((int)k.ids[i]) >= 1 && k.age[i] >= EvoLineage.Grown) Done("young");
            }
            if (hands >= 0.15) Done("hands1");
            if (hands >= 0.3) Done("hands2");
            if (hands >= 0.5) Done("hands3");

            if (current != null) Grow(current);
            if (Ready && !readyAnnounced) { readyAnnounced = true; news.Add("Your kind is ready to settle down: the village stage awaits"); }
        }

        /// <summary>A home moves up a stage once it has the nests, births and residents for it (it never moves down).</summary>
        void Grow(Home h)
        {
            while (h.stage < 3)
            {
                int s = h.stage + 1;
                if (h.nests.Count < StageNests[s] || h.births < StageBirths[s] || h.living < StageLiving[s]) break;
                h.stage = s;
                string where = BiomeNames[(int)h.biome];
                if (s == 1) { news.Add($"Your home is a nesting ground now ({where})"); Done("nestground"); }
                if (s == 2) { news.Add($"Your home is a colony: your kind has settled the {where}"); Done("settle" + (int)h.biome); }
                if (s == 3) { news.Add($"Your home is a settlement: your kind lives and breeds here"); Done("settlement"); }
            }
        }

        public void Rallied(int n)
        {
            if (n >= 3) Done("rally3");
            if (n >= 6) Done("rally6");
            if (n >= 10) Done("rally10");
        }
    }
}
