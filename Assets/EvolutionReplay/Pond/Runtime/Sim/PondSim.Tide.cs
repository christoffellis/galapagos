using System;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>What the high tide brings in over the bank, and the sand it leaves behind:
    /// plankton: specks of food drifting in from the bank side while the water is high, food for anyone (a plant gut or a
    ///   meat gut gets it as well as the other), with a little carotene and chalk; they drift with the current and die off.
    /// sea immigrants: with each high tide a few creatures of the open sea come in over the bank: big-jawed hunters, more
    ///   of them and tougher (bigger, spikier, more armour) with every tide. Real creatures with the founders' instincts,
    ///   their own colour and a lineage of their own (marker 1 far off): they hunt, breed and may settle.
    /// the player on land (PondGame's escape): walking or flopping over the sand where the input points, and the sand
    ///   the water has just left (wet: it dries you slower).</summary>
    public sealed partial class PondSim
    {
        float plankAcc;
        /// <summary>Sea creatures that have come in, all told.</summary>
        public int arrived, left;
        public const float SeaMarker = 3f;                // their lineage's marker 1 offset (FromSea)
        public const float SeaHue = 0.6f;

        /// <summary>One of the sea's lineage (an immigrant or its young): marker 1 stays far from the pool's (it drifts slowly).</summary>
        public static bool FromSea(Creature c) => c.gen.m[1] > SeaMarker * 0.5f;

        /// <summary>How high the water is in its range (0 low .. 1 high).</summary>
        float HighWater => cfg.TideOn ? (world.water - cfg.depth * cfg.tideLow) / (cfg.depth * (1 - cfg.tideLow)) : 1f;

        void Plankton()
        {
            float hi = HighWater;
            if (hi < 0.75f) return;
            plankAcc += cfg.plankton * (hi - 0.75f) / 0.25f;
            int have = 0; foreach (var m in meat) if (m.plankton) have++;
            while (plankAcc >= 1f)
            {
                plankAcc -= 1f;
                if (have >= cfg.planktonMax) continue;
                // in from the sea: over the bank and the near water
                float x0 = cfg.bankWidth > 0 ? world.bankX0 - 0.9f : 0.3f, x1 = cfg.bankWidth > 0 ? world.bankX0 + 0.2f : cfg.width - 0.3f;
                float x = (float)rng.Uniform(x0, x1), z = (float)rng.Uniform(0.2, cfg.width - 0.2);
                float fy = world.FloorY(x, z);
                if (fy > world.water - 0.04f) continue;
                float y = (float)rng.Uniform(fy + 0.02f, world.water - 0.015f);
                meat.Add(new Meat { id = nextMeat++, pos = new V3(x, y, z), energy = cfg.planktonEnergy, energy0 = cfg.planktonEnergy,
                                    ret = cfg.planktonRet, ca = cfg.planktonCa, size = 0.004f, plankton = true,
                                    dieAt = tick + (long)(cfg.planktonLife * rng.Uniform(0.6, 1.4)), hue = 0.45f, species = -1 });
                have++;
            }
        }

        /// <summary>A plankton speck's tick: it drifts (the current, a slow wander, a little spreading in from the bank),
        /// stays in the water, and is gone at its time or once left on the sand.</summary>
        void DriftPlankton(Meat m)
        {
            if (tick >= m.dieAt) { m.dead = true; return; }
            var cur = PondLSystems.Current(tick * cfg.dt);
            float a = (m.id * 1.37f + tick * 0.013f) % 6.2832f;
            float dx = cur.x * 0.3f + MathF.Cos(a) * 0.004f - 0.002f, dz = cur.z * 0.3f + MathF.Sin(a) * 0.004f;
            float dy = MathF.Sin(a * 1.7f) * 0.002f;
            m.pos = new V3(Math.Clamp(m.pos.x + dx * cfg.dt, 0.03f, cfg.width - 0.03f), m.pos.y + dy * cfg.dt, Math.Clamp(m.pos.z + dz * cfg.dt, 0.03f, cfg.width - 0.03f));
            float fy = world.FloorY(m.pos.x, m.pos.z);
            if (fy > world.water - 0.025f) { m.dead = true; return; }            // stranded: dries to nothing
            m.pos.y = Math.Clamp(m.pos.y, fy + 0.01f, world.water - 0.01f);
        }

        /// <summary>The sea's creatures come in just before high water: a few big hunters, tougher every tide.</summary>
        void Immigrants()
        {
            if (!cfg.TideOn || cfg.bankWidth <= 0) return;
            if (tick % cfg.tidePeriod == cfg.tidePeriod * 5 / 12)
            {   // the ebb: the visitors go back out with the water (no carcass; the pool is theirs only at high water)
                foreach (var c in creatures) if (c.visitor && !c.dead) { c.dead = true; c.cause = DeathCause.None; left++; }
                return;
            }
            if (tick % cfg.tidePeriod != cfg.tidePeriod - cfg.tidePeriod / 12) return;     // rising, nearly high
            int tide = (int)(tick / cfg.tidePeriod);
            int alive = 0; foreach (var c in creatures) if (FromSea(c)) alive++;
            if (alive >= cfg.immigrantCap) return;
            int n = Math.Min(cfg.immigrantsMax, cfg.immigrants + tide / 2);
            float k = cfg.immigrantRamp * tide;
            for (int i = 0; i < n && creatures.Count < cfg.maxCreatures; i++)
            {
                var g = PondGenome.Founder(rng, MathF.Min(1, 0.45f + k), 0.85f, 0.8f, 0.45f, MathF.Min(1, 0.45f + k * 0.5f),
                                           MathF.Min(1, 0.25f + k), SeaHue, 0.75f, 0.3f, 0.04f, MathF.Min(0.8f, 0.15f + k));
                g.StripParts(cfg);
                g.m[1] += SeaMarker;                       // a lineage of their own
                // sea hunters chase: prey ahead -> full speed (hidden 11, free in PondBrain.Preseed)
                g.w[PondBrain.WIn(PondBrain.IOtherZ, 11)] = 3f; g.w[PondBrain.WIn(PondBrain.IBias, 11)] = -0.3f;
                g.w[PondBrain.WOut(11, PondBrain.OThrust)] = 1.6f;
                float x = 0, z = 0; bool ok = false;
                for (int tries = 0; tries < 30 && !ok; tries++)
                {
                    x = world.bankX0 - (float)rng.Uniform(0.05, 0.4); z = (float)rng.Uniform(0.3, cfg.width - 0.3);
                    ok = world.FloorY(x, z) < world.water - 0.08f;
                }
                if (!ok) continue;
                var at = new V3(x, (float)rng.Uniform(world.FloorY(x, z) + 0.03f, world.water - 0.03f), z);
                var c = NewCreature(g, at, 0.95f, 0, -1, -1);
                c.energy = cfg.immigrantFed * c.maxE;          // in from the open sea: hungry, so they hunt at once
                c.yaw = -MathF.PI / 2;                      // heading in, away from the sea
                c.visitor = true;
                arrived++;
            }
        }

        /// <summary>Is the sand here still wet (under water within the last wetTicks)?</summary>
        public bool WetSand(float x, float z)
        {
            float fy = world.FloorY(x, z);
            for (int k = 0; k <= 4; k++)
                if (fy < world.Water(Math.Max(0, tick - cfg.wetTicks * k / 4))) return true;
            return false;
        }

        /// <summary>The player out of the water: it goes where the input points, walking with legs or flopping without,
        /// slower uphill. PondGame drains its breath and moisture meanwhile.</summary>
        void Walk(Creature c)
        {
            c.dry++;
            var inp = game.input;
            float legs = game.Legs;
            bool go = inp.thrust > 0.1f;
            float dx = MathF.Sin(inp.yaw), dz = MathF.Cos(inp.yaw);
            float v = (cfg.landFlop + cfg.landLegs * legs) * MathF.Sqrt(c.len / 0.05f) * Math.Clamp(inp.thrust, 0f, 1f);
            bool hop = legs < 0.05f;                         // no legs: hops (the same flop the stranded do), with legs a crawl
            float step = go ? (hop ? ((tick + c.id * 7) % 16 < 5 ? v * 3.2f : 0f) : v) * cfg.dt : 0f;
            if (step > 0)
            {
                float rise = world.FloorY(c.pos.x + dx * 0.02f, c.pos.z + dz * 0.02f) - world.FloorY(c.pos.x, c.pos.z);
                step *= Math.Clamp(1f - rise / 0.02f * 0.6f, 0.45f, 1.3f);    // a slope of 1 up: about half speed
            }
            float m = 0.02f;
            float x = Math.Clamp(c.pos.x + dx * step, m, cfg.width - m), z = Math.Clamp(c.pos.z + dz * step, m, cfg.width - m);
            if (go)
            {
                float dyaw = MathF.Atan2(dx, dz) - c.yaw;
                while (dyaw > MathF.PI) dyaw -= 2 * MathF.PI;
                while (dyaw < -MathF.PI) dyaw += 2 * MathF.PI;
                c.yaw += Math.Clamp(dyaw, -3f * cfg.dt, 3f * cfg.dt);     // turns on the spot, a little at a time
            }
            c.pitch = 0; c.vel = default;
            bool up = hop && step > 0;
            var p = new V3(x, world.FloorY(x, z) + 0.2f * c.len + (up ? 0.01f : 0.002f), z);
            c.speed = (p - c.pos).Len / cfg.dt;
            c.pos = p;
        }

        /// <summary>Death from outside the sim's own rules (the game's: out of breath or dried out on the sand).</summary>
        internal void Kill(Creature c, DeathCause why) => Die(c, why);
    }
}
