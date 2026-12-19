using System;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>What the player asks of their creature this tick: the heading to swim toward (absolute yaw and pitch,
    /// radians, the sim's convention: yaw 0 = +z, pitch up positive), how hard to swim (0..1) and whether to bite.</summary>
    public struct PlayerInput
    {
        public float yaw, pitch, thrust;
        public bool bite;
        public bool dash;                      // a burst (taken once: PondGame.Control clears it)
    }

    /// <summary>The survival game on top of the sim. The player is an ordinary Creature (same body, metabolism, nutrients,
    /// bites, damage) whose brain outputs are replaced by the player's input. Game-side only: the controls, DNA (earned by
    /// eating, spent on the body), no old age, and a respawn as a fresh tadpole after death (banked DNA kept). The player
    /// is no species: it never mates and the species analysis leaves it out (its body is drawn on its own).
    /// Pure C# like the rest of Sim/, so the harness can play it.</summary>
    public sealed class PondGame
    {
        public const int PlayerSpecies = -2;

        readonly PondSim sim;
        public Creature player;                // the current body (null between a death and the respawn)
        public PlayerInput input;
        public float dna;                      // banked, to spend
        public float dnaEarned;                // all ever earned
        public int deaths, kills, lives = 1;
        public long respawnAt = -1;
        public DeathCause lastDeath;
        public int bodyVersion;                // bumped whenever the player's body changes (the view rebuilds its mesh)
        /// <summary>Your body's design (the studio's free shaping): looks only, kept across deaths.</summary>
        public readonly PondShape shape = new PondShape();
        public long started;

        // the tadpole every life starts as (Traits' start levels): a tail, an omnivore's jaw, nothing else
        public float startGrown = 0.5f;
        public float hue = 0.83f, hue2 = 0.3f;  // orange-gold (MakePalette squeezes the gene: 0.83 -> h 0.07; reads gold under the teal water), no dark back mark (the chase camera sees the back): no AI kind starts near it, so none mistakes the player for kin

        // DNA: per unit of energy actually taken in, by food; a kill pays a bonus by the prey's mass (the bot maxed out
        // on kills at 25: hatchlings are easy prey)
        public float dnaLeaf = 6f, dnaMeat = 6f, dnaEgg = 5f, dnaPlankton = 6f, dnaKill = 6f;

        // out of the water (the escape): breath and moisture, 1 full .. 0 gone (then it hurts)
        public float breath = 1f, moisture = 1f;
        public bool won; public long wonTick = -1;
        /// <summary>Fired when an escape trait unlocks (the HUD's toast): its index in Traits.</summary>
        public event Action<int> Unlocked;
        readonly bool[] unlockSeen = new bool[16];
        public int respawnTicks = 100;

        public PondGame(PondSim sim)
        {
            this.sim = sim;
            started = sim.tick;
            Spawn();
        }

        public bool Alive => player != null && !player.dead;

        public PondGenome Tadpole()
        {
            float T(int i) => Traits[i].Value(Traits[i].start);
            var g = PondGenome.Founder(sim.rng, T(5), T(6), T(0), T(1), T(2), T(3), hue, hue2, 0.5f, 0f, T(4));
            g.m[0] += 1f;                      // markers far from everyone's: never mistaken for a mate
            return g;
        }

        /// <summary>A fresh tadpole in the deepest open water (away from the bank and the walls).</summary>
        public void Spawn()
        {
            var w = sim.world; var cfg = sim.cfg;
            float bx = 0, bz = 0, best = -1;
            for (int i = 0; i < 60; i++)
            {
                float x = (float)sim.rng.Uniform(0.4, Math.Max(0.5, w.bankX0 - 0.4)), z = (float)sim.rng.Uniform(0.4, cfg.width - 0.4);
                float deep = w.water - w.FloorY(x, z);
                if (deep > best) { best = deep; bx = x; bz = z; }
            }
            float y = w.FloorY(bx, bz) + 0.5f * MathF.Max(0.02f, best);
            var c = sim.NewCreature(Tadpole(), new V3(bx, y, bz), startGrown, 0, -1, -1);
            c.player = true;
            c.species = PlayerSpecies;
            c.lifespan = float.MaxValue;       // no old age
            c.energy = 0.8f * c.maxE;
            c.mateTimer = int.MaxValue / 2;
            player = c;
            respawnAt = -1;
            breath = moisture = 1f;
            for (int t = 0; t < Traits.Length; t++) level[t] = Traits[t].start;   // a new life: upgrades lost
            bodyVersion++;
        }

        /// <summary>After the brains ran: the player's outputs come from the input instead. Steering turns toward the
        /// asked heading as hard as the fins allow (the same turn rates as every creature).</summary>
        public void Control()
        {
            if (!Alive) return;
            var c = player; var o = c.outv;
            float dy = input.yaw - c.yaw;
            while (dy > MathF.PI) dy -= 2 * MathF.PI;
            while (dy < -MathF.PI) dy += 2 * MathF.PI;
            o[PondBrain.OYaw] = Math.Clamp(dy * 4f, -1f, 1f);
            // Move levels pitch by itself (pitch' = 0.7 out x turn - 0.8 pitch): ask for the pitch plus what levelling takes back
            float scale = MathF.Sqrt(c.len / 0.05f);
            float turn = (sim.cfg.turnBase + sim.cfg.turnFins * c.gen[PondGenome.Fins] * c.muscleFn) / scale;
            float tp = Math.Clamp(input.pitch, -1.05f, 1.05f);
            o[PondBrain.OPitch] = Math.Clamp(((tp - c.pitch) * 4f + 0.8f * c.pitch) / (0.7f * turn), -1f, 1f);
            o[PondBrain.OThrust] = Math.Clamp(input.thrust, 0f, 1f);
            o[PondBrain.OBite] = input.bite ? 1f : -1f;
            o[PondBrain.OMate] = -1f;
            if (input.dash) { input.dash = false; sim.TryDash(c); }
        }

        /// <summary>After the tick: breath and moisture on land, the win, unlocks; notice a death, respawn when it's time.</summary>
        public void AfterStep()
        {
            if (won) return;
            var cfg = sim.cfg;
            if (Alive)
            {
                var c = player;
                if (c.dry > 0)
                {   // on the sand: breath runs out (lungs hold more), the skin dries (thick skin slower; wet sand, night slower)
                    breath -= cfg.dt / (cfg.airTime * (1f + cfg.lungTime * Lungs));
                    float rate = (0.4f + 0.6f * sim.sun) * (sim.WetSand(c.pos.x, c.pos.z) ? cfg.wetSand : 1f);
                    moisture -= cfg.dt * rate / (cfg.dryTime * (1f + cfg.skinTime * Skin));
                    breath = MathF.Max(0, breath); moisture = MathF.Max(0, moisture);
                    if (breath <= 0 || moisture <= 0)
                    {
                        c.health -= cfg.exposeHurt * c.maxH * ((breath <= 0 ? 1 : 0) + (moisture <= 0 ? 1 : 0));
                        c.hurt = MathF.Max(c.hurt, 0.3f);
                        if (c.health <= 0) sim.Kill(c, DeathCause.Stranded);
                    }
                }
                else
                {   // back in the water: a gulp and a soak
                    breath = MathF.Min(1, breath + cfg.dt / 1.5f);
                    moisture = MathF.Min(1, moisture + cfg.dt / 2.5f);
                }
                // the crest of the bank: the sea. Escaped!
                if (!c.dead && cfg.bankWidth > 0 && c.pos.x >= cfg.width - 0.05f)
                {
                    won = true; wonTick = sim.tick;
                    c.dead = true; c.cause = DeathCause.None;           // gone to sea (no carcass)
                    return;
                }
            }
            for (int t = 0; t < Traits.Length; t++)
                if (Traits[t].unlockTides > 0 && !unlockSeen[t] && Tides >= Traits[t].unlockTides) { unlockSeen[t] = true; Unlocked?.Invoke(t); }
            if (player != null && player.dead && respawnAt < 0)
            {
                deaths++; lastDeath = player.cause;
                respawnAt = sim.tick + respawnTicks;
            }
            if (respawnAt >= 0 && sim.tick >= respawnAt) { lives++; Spawn(); }
        }

        // ---- the body's traits, bought with DNA (the K studio). Each is a gene in steps; every level is a real body
        // part with its real upkeep (PondSim.Live), so a bigger body eats more and needs its nutrients.

        public sealed class Trait
        {
            public string name, does, upkeep;
            public int gene, start, max;
            public bool slider;                    // a choice, not more of something: each step either way costs its price
            public int unlockTides;                // an escape trait: it can be bought after this many tides (gene -1: player only)
            public float v0, step;                 // gene value = v0 + step x level
            public int[] price;                    // DNA for level l -> l + 1
            public float Value(int l) => v0 + step * l;
        }

        static readonly int[] Prices = { 15, 30, 50, 80, 120 };
        static readonly int[] EscapePrices = { 25, 40, 65, 100, 140 };   // (before Traits: statics start in order)
        public static readonly Trait[] Traits =
        {
            new Trait { name = "Tail",   gene = PondGenome.Tail,   v0 = 0f,   step = 0.2f,  start = 2, max = 5, price = Prices,
                        does = "top speed",                           upkeep = "creatine" },
            new Trait { name = "Fins",   gene = PondGenome.Fins,   v0 = 0f,   step = 0.2f,  start = 0, max = 5, price = Prices,
                        does = "turning, holding depth, the Shift burst", upkeep = "creatine" },
            new Trait { name = "Eyes",   gene = PondGenome.Eyes,   v0 = 0f,   step = 0.2f,  start = 0, max = 5, price = Prices,
                        does = "how far you see, in the dark too",    upkeep = "retinol" },
            new Trait { name = "Spikes", gene = PondGenome.Spikes, v0 = 0f,   step = 0.2f,  start = 0, max = 5, price = Prices,
                        does = "bite damage, and hurts what bites you", upkeep = "calcium" },
            new Trait { name = "Armor",  gene = PondGenome.Armor,  v0 = 0f,   step = 0.2f,  start = 0, max = 5, price = Prices,
                        does = "less damage taken; heavy (slower)",   upkeep = "calcium" },
            new Trait { name = "Size",   gene = PondGenome.Size,   v0 = 0.25f, step = 0.15f, start = 0, max = 5, price = new[] { 25, 45, 70, 100, 140 },
                        does = "tougher, bigger bites, eat bigger prey", upkeep = "more food" },
            new Trait { name = "Jaw",    gene = PondGenome.Diet,   v0 = 0.1f, step = 0.2f,  start = 2, max = 4, price = new[] { 10, 10, 10, 10 }, slider = true,
                        does = "plants (left) .. flesh (right)",      upkeep = "" },
            // the escape: yours alone (no gene: the pool's creatures can't evolve them)
            new Trait { name = "Legs",   gene = -1, v0 = 0f, step = 0.2f, start = 0, max = 5, price = EscapePrices, unlockTides = 2,
                        does = "walk over the sand (no legs: you flop)", upkeep = "" },
            new Trait { name = "Thick skin", gene = -1, v0 = 0f, step = 0.2f, start = 0, max = 5, price = EscapePrices, unlockTides = 3,
                        does = "dry out slower out of the water",     upkeep = "" },
            new Trait { name = "Lungs",  gene = -1, v0 = 0f, step = 0.2f, start = 0, max = 5, price = EscapePrices, unlockTides = 3,
                        does = "breathe longer out of the water",     upkeep = "" },
        };
        public const int LegsT = 7, SkinT = 8, LungsT = 9;
        public float Legs => Traits[LegsT].Value(level[LegsT]);
        public float Skin => Traits[SkinT].Value(level[SkinT]);
        public float Lungs => Traits[LungsT].Value(level[LungsT]);
        /// <summary>Tides survived: full tide cycles since the run began (unlocks the escape traits).</summary>
        public int Tides => sim.cfg.TideOn ? (int)((sim.tick - started) / sim.cfg.tidePeriod) : 0;
        public bool Locked(int t) => Traits[t].unlockTides > 0 && Tides < Traits[t].unlockTides;
        public readonly int[] level = new int[Traits.Length];
        /// <summary>Lowering a level gives back this share of what it cost (all of it if bought in this studio visit).</summary>
        public float refund = 0.5f;
        readonly int[] visitStart = new int[Traits.Length];

        /// <summary>Can the studio open now? Not mid-fight (bitten in the last ~3 s), not stranded, not dead.</summary>
        public bool CanUpgrade => Alive && player.hurt < 0.05f && player.dry == 0;

        public void BeginVisit() { Array.Copy(level, visitStart, level.Length); }

        /// <summary>DNA one level up costs (Cannot at the top; negative for a slider stepping back toward where this
        /// visit started: the step is undone, its cost given back).</summary>
        public int PriceUp(int t)
        {
            int l = level[t];
            if (l >= Traits[t].max || Locked(t)) return Cannot;
            int p = Traits[t].price[l];
            return Traits[t].slider && l < visitStart[t] ? -p : p;
        }
        public const int Cannot = int.MinValue;
        /// <summary>DNA back for one level down (negative: what the step costs, for a slider like the jaw); Cannot at 0.</summary>
        public int RefundDown(int t)
        {
            int l = level[t];
            if (l <= 0) return Cannot;
            int paid = Traits[t].price[l - 1];
            if (l > visitStart[t]) return paid;                       // bought this visit: undone for free
            return Traits[t].slider ? -paid : (int)(paid * refund);
        }
        public bool Raise(int t)
        {
            int p = PriceUp(t);
            if (!Alive || p == Cannot || dna < p) return false;
            dna -= p; level[t]++; Rebuild(); return true;
        }
        public bool Lower(int t)
        {
            int r = RefundDown(t);
            if (!Alive || r == Cannot || dna + r < 0) return false;
            dna += r; level[t]--; Rebuild(); return true;
        }

        /// <summary>Remake the player in place with its levels: a new genome (same markers and colours), the same share
        /// of growth, energy, health and stores in the new body.</summary>
        void Rebuild()
        {
            var c = player; var cfg = sim.cfg;
            float fe = c.energy / c.maxE, fh = c.health / c.maxH, fr = c.RetFill(cfg), fc = c.CaFill(cfg), fk = c.CrFill(cfg);
            var g = c.gen.Clone();
            for (int t = 0; t < Traits.Length; t++) if (Traits[t].gene >= 0) g[Traits[t].gene] = Math.Clamp(Traits[t].Value(level[t]), 0f, 1f);
            c.gen = g;
            c.Refresh(cfg);
            c.energy = fe * c.maxE; c.health = fh * c.maxH;
            c.ret = fr * cfg.retCap * c.mass; c.ca = fc * cfg.caCap * c.mass; c.cr = fk * cfg.crCap * c.mass;
            bodyVersion++;
        }

        // ---- DNA, from PondSim's eating
        internal void AteLeaf(float energy) => Earn(energy * dnaLeaf);
        internal void AteMeat(float energy, bool egg, bool plankton) => Earn(energy * (plankton ? dnaPlankton : egg ? dnaEgg : dnaMeat));
        internal void Killed(Creature prey) { kills++; Earn(dnaKill * prey.mass); }

        public event Action<float> Earned;     // the view floats a "+DNA" over the player
        void Earn(float d)
        {
            if (d <= 0) return;
            dna += d; dnaEarned += d;
            Earned?.Invoke(d);
        }
    }
}
