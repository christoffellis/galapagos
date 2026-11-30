using System;
using System.Collections.Generic;
using System.Text;
using Unity.Mathematics;

namespace EvolutionReplay
{
    // ------------------------------------------------------------ the catalogue: every part has several designs
    public enum LegDesign { Padded, Webbed, Hoof, Talon, Column, Jointed }
    public enum HornDesign { Swept, Ram, Antler, Nose, Lyre }
    public enum AntennaDesign { Bulb, Plume, Club, Whip }
    public enum WingDesign { Membrane, Feather, Insect }
    public enum TailDesign { Taper, Club, Fluke, Stinger, Plume }
    public enum FinDesign { Sail, Rayed, Lobed }
    public enum TrunkDesign { Hose, Proboscis, Snorkel }
    public enum ClawDesign { Pincer, Scythe, Mallet }
    public enum SpikeDesign { Cones, Plates, Quills, Studs }
    public enum ShellDesign { Dome, Banded, Spiral, Plated }
    public enum EarDesign { Fan, Long, Round, Tufted }
    public enum FrillDesign { Petals, Shield, Ruff }
    public enum LeafDesign { Oval, Frond, Pad }
    public enum SacDesign { Balloon, Cluster, Bell }
    public enum GlowDesign { Spots, Stripes, Lure }
    public enum TentacleDesign { Plain, Suckered, Fronded }
    public enum JumpDesign { Frog, Cricket }
    public enum DigDesign { Rake, Spade }

    /// <summary>Which design each of a creature's parts is drawn with.</summary>
    public struct CreatureDesign
    {
        public LegDesign legs; public HornDesign horns; public AntennaDesign antennae; public WingDesign wings;
        public TailDesign tail; public FinDesign fins; public TrunkDesign trunk; public ClawDesign claws;
        public SpikeDesign spikes; public ShellDesign shell; public EarDesign ears; public FrillDesign frill;
        public LeafDesign leaves; public SacDesign sac; public GlowDesign glow; public TentacleDesign tentacles;
        public JumpDesign jump; public DigDesign dig;
    }

    /// <summary>How the creature generator knows which design to use for each part.
    ///
    /// Every design scores how well it suits the body it would grow on, from the genes (what it eats, how big and heavy
    /// it is, how long its legs are, its coat, whether it is built for water, armour, venom...), plus a small fixed
    /// bias per lineage from the founder's seed, so related species keep their look and unrelated species with similar
    /// genes still differ. The best score wins. So a long-legged grazer grows hooves and antlers or ram horns, a hunter
    /// talons, a venomous many-legged animal a stinger tail, a furry flier feathers, an armoured one a club tail.
    /// As genes drift a lineage can cross over to another design (its horns curl into a ram's), which is evolution too.
    ///
    /// Everything here is pure (no Unity objects), so the choice is the same on every thread and every machine.</summary>
    public static class CreatureDesigns
    {
        /// <summary>A lineage's fixed taste for one part's designs: -0.5..0.5, from the founder seed.</summary>
        static float Bias(int seed, int part, int design)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)(part + 1) * 0x85EBCA77u ^ (uint)(design + 1) * 0xC2B2AE3Du;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return (h & 0xffff) / 65535f - 0.5f;
            }
        }

        const float Taste = 0.3f;     // how much a lineage's own taste counts against its genes

        static T Pick<T>(int seed, int part, params (T design, float score)[] options)
        {
            T best = options[0].design; float bs = float.MinValue;
            for (int i = 0; i < options.Length; i++)
            {
                float s = options[i].score + Taste * Bias(seed, part, i);
                if (s > bs) { bs = s; best = options[i].design; }
            }
            return best;
        }

        public static CreatureDesign Choose(Func<string, float> g, int seed)
        {
            float size = g("size"), legsG = g("legs"), legLen = g("leg_len"), diet = g("diet"), fat = g("fat");
            float coat = g("coat"); if (coat < 0f) coat = 0.3f + 0.4f * fat;                   // runs without a coat gene
            float herb = 1f - diet, carn = diet;
            float wings = g("wings"), fins = g("fins"), shell = g("shell"), spikes = g("spikes"), venom = g("venom");
            float filt = g("filter"), tent = g("tentacles"), claws = g("claws"), horns = g("horns"), jump = g("jump_legs");
            float glow = g("glow"), ears = g("ears"), frill = g("frill"), pskin = g("poison_skin"), brood = g("brood");
            float leaf = g("leaf"), dig = g("dig_claws"), ant = g("antennae"), tailG = g("tail"), camo = g("camo");
            bool insect = legsG >= 5.5f, legless = legsG < 0.3f;
            float sprawl = legless || insect ? 0f : math.saturate(1.45f - 0.6f * legLen);
            float aqua = math.saturate(0.8f * fins + 0.6f * filt + (legless ? 0.45f : 0f) + 0.2f * tent);
            float big = math.max(0f, size - 1.2f), small = math.max(0f, 1f - size);
            var d = new CreatureDesign();

            d.legs = insect ? LegDesign.Jointed : Pick(seed, 0,
                (LegDesign.Padded, 0.45f),
                (LegDesign.Webbed, 0.0f + 0.8f * aqua + 0.1f * sprawl),
                (LegDesign.Hoof, 0.05f + 1.2f * herb * math.max(0f, legLen - 0.85f) - 0.3f * sprawl - 0.4f * claws - 0.5f * aqua),
                (LegDesign.Talon, 0.05f + 0.75f * carn * (1f - 0.5f * sprawl) + 0.25f * math.min(wings, 1.5f) - 0.4f * aqua),
                (LegDesign.Column, 0.0f + 0.6f * big + 0.25f * fat - 0.35f * math.max(0f, legLen - 1f)));

            d.horns = Pick(seed, 1,
                (HornDesign.Swept, 0.45f + 0.2f * carn),
                (HornDesign.Ram, 0.15f + 0.4f * herb + 0.25f * fat + 0.15f * big),
                (HornDesign.Antler, 0.05f + 0.5f * herb * math.max(0f, legLen - 0.7f) + 0.2f * coat - 0.3f * shell),
                (HornDesign.Nose, 0.05f + 0.35f * big + 0.35f * shell + 0.2f * fat + 0.25f * (horns > 1.4f ? 1f : 0f)),
                (HornDesign.Lyre, 0.2f + 0.25f * ears + 0.25f * frill + 0.15f * small));

            d.antennae = Pick(seed, 2,
                (AntennaDesign.Bulb, 0.15f + 0.8f * math.min(glow, 1.5f)),
                (AntennaDesign.Plume, 0.15f + 0.35f * math.min(wings, 1.5f) + 0.3f * coat),
                (AntennaDesign.Club, 0.35f + 0.15f * small),
                (AntennaDesign.Whip, 0.15f + (insect ? 0.4f : 0f) + 0.3f * carn + 0.2f * math.min(ant, 2f)));

            d.wings = Pick(seed, 3,
                (WingDesign.Membrane, 0.45f - 0.35f * coat + 0.15f * carn),
                (WingDesign.Feather, 0.05f + 0.6f * coat + 0.15f * math.min(wings, 2f)),
                (WingDesign.Insect, 0.05f + (insect ? 0.8f : 0f) + 0.5f * small + 0.2f * math.min(ant, 1.5f)));

            d.tail = Pick(seed, 4,
                (TailDesign.Taper, 0.45f),
                (TailDesign.Club, 0.05f + 0.55f * shell + 0.35f * spikes + 0.15f * big - (legless ? 0.7f : 0f)),
                (TailDesign.Fluke, 0.0f + 0.9f * aqua),
                (TailDesign.Stinger, 0.0f + 0.9f * venom * (insect || claws > 0.3f ? 1f : 0.35f) + 0.15f * claws),
                (TailDesign.Plume, 0.0f + 0.45f * math.min(wings, 1.5f) * coat + 0.1f * math.min(tailG, 2f)));

            d.fins = Pick(seed, 5,
                (FinDesign.Sail, 0.45f),
                (FinDesign.Rayed, 0.1f + 0.45f * carn + 0.4f * spikes + 0.3f * venom),
                (FinDesign.Lobed, 0.05f + 0.45f * (legless ? 0f : 1f) * (1f - 0.5f * aqua) + 0.25f * fat));

            d.trunk = Pick(seed, 6,
                (TrunkDesign.Hose, 0.4f + 0.35f * big),
                (TrunkDesign.Proboscis, 0.1f + 0.5f * small + 0.35f * math.min(wings, 1.5f) + (insect ? 0.3f : 0f)),
                (TrunkDesign.Snorkel, 0.05f + 0.75f * aqua));

            d.claws = Pick(seed, 7,
                (ClawDesign.Pincer, 0.3f + 0.5f * shell + (legsG >= 5.5f ? 0.3f : 0f) + 0.3f * aqua),
                (ClawDesign.Scythe, 0.05f + 0.7f * carn + 0.2f * math.min(wings, 1f) - 0.2f * fat),
                (ClawDesign.Mallet, 0.05f + 0.45f * big + 0.3f * fat + 0.15f * herb));

            d.spikes = Pick(seed, 8,
                (SpikeDesign.Cones, 0.4f),
                (SpikeDesign.Plates, 0.05f + 0.5f * herb * big + 0.25f * math.max(0f, spikes - 1f)),
                (SpikeDesign.Quills, 0.1f + 0.45f * coat + 0.3f * small + 0.2f * venom),
                (SpikeDesign.Studs, 0.05f + 0.55f * shell + 0.25f * fat));

            d.shell = Pick(seed, 9,
                (ShellDesign.Dome, 0.45f),
                (ShellDesign.Banded, 0.1f + 0.5f * sprawl + 0.35f * dig + 0.2f * (legsG >= 3.5f && !insect ? 1f : 0f)),
                (ShellDesign.Spiral, 0.0f + (legless ? 0.6f : 0f) + 0.45f * math.max(0f, 1f - legsG / 2f) + 0.3f * small + 0.2f * aqua),
                (ShellDesign.Plated, 0.1f + 0.35f * big + 0.3f * fat + 0.2f * math.max(0f, shell - 1f)));

            d.ears = Pick(seed, 10,
                (EarDesign.Fan, 0.35f + 0.25f * big),
                (EarDesign.Long, 0.05f + 0.6f * math.min(jump, 1.5f) + 0.35f * herb * (1f - sprawl)),
                (EarDesign.Round, 0.1f + 0.6f * small + 0.15f * fat),
                (EarDesign.Tufted, 0.05f + 0.55f * carn + 0.35f * math.max(0f, coat - 0.5f)));

            d.frill = Pick(seed, 11,
                (FrillDesign.Petals, 0.4f),
                (FrillDesign.Shield, 0.05f + 0.5f * math.min(horns, 1.5f) + 0.25f * herb * big + 0.2f * shell),
                (FrillDesign.Ruff, 0.05f + 0.6f * math.max(venom, pskin) + 0.25f * carn));

            d.leaves = Pick(seed, 12,
                (LeafDesign.Oval, 0.4f),
                (LeafDesign.Frond, 0.1f + 0.4f * math.min(camo, 1.5f) + 0.2f * math.max(0f, leaf - 1f) + 0.15f * coat),
                (LeafDesign.Pad, 0.05f + 0.7f * aqua + 0.2f * fat));

            d.sac = Pick(seed, 13,
                (SacDesign.Balloon, 0.4f),
                (SacDesign.Cluster, 0.1f + 0.4f * math.min(brood, 1.5f) + 0.3f * small),
                (SacDesign.Bell, 0.05f + 0.5f * math.min(tent, 1.5f) + 0.4f * aqua));

            d.glow = Pick(seed, 14,
                (GlowDesign.Spots, 0.4f),
                (GlowDesign.Stripes, 0.1f + 0.4f * math.max(0f, legLen - 1f) + 0.3f * aqua),
                (GlowDesign.Lure, 0.0f + 0.8f * carn * (1f - 0.3f * math.min(ant, 1f)) + 0.2f * aqua));

            d.tentacles = Pick(seed, 15,
                (TentacleDesign.Plain, 0.4f),
                (TentacleDesign.Suckered, 0.1f + 0.6f * carn),
                (TentacleDesign.Fronded, 0.05f + 0.5f * herb * aqua + 0.4f * math.min(filt, 1.5f)));

            d.jump = Pick(seed, 16,
                (JumpDesign.Frog, 0.45f + 0.3f * aqua),
                (JumpDesign.Cricket, 0.1f + (insect ? 0.6f : 0f) + 0.3f * spikes));

            d.dig = Pick(seed, 17,
                (DigDesign.Rake, 0.45f + 0.2f * carn),
                (DigDesign.Spade, 0.15f + 0.4f * big + 0.3f * fat + 0.2f * shell));
            return d;
        }

        /// <summary>The designs of the parts this creature actually has, for cards, captions and debugging
        /// ("legs hoof, horns ram, tail club").</summary>
        public static string Describe(in CreatureDesign d, Func<string, float> g, float show = 0.1f)
        {
            var sb = new StringBuilder();
            void Add(string part, string gene, object design)
            {
                if (gene != null && g(gene) < show) return;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(part).Append(' ').Append(design.ToString().ToLowerInvariant());
            }
            if (g("legs") >= 0.3f) Add("legs", null, d.legs);
            Add("horns", "horns", d.horns); Add("antennae", "antennae", d.antennae); Add("wings", "wings", d.wings);
            Add("tail", null, d.tail); Add("fins", "fins", d.fins); Add("trunk", "trunk", d.trunk); Add("claws", "claws", d.claws);
            Add("spikes", "spikes", d.spikes); Add("shell", "shell", d.shell); Add("ears", "ears", d.ears); Add("frill", "frill", d.frill);
            Add("leaves", "leaf", d.leaves); Add("sac", "gas_sac", d.sac); Add("glow", "glow", d.glow); Add("tentacles", "tentacles", d.tentacles);
            Add("jump legs", "jump_legs", d.jump); Add("dig claws", "dig_claws", d.dig);
            return sb.ToString();
        }
    }
}
