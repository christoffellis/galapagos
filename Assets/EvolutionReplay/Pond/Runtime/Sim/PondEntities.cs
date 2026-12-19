using System;

namespace EvolutionReplay.Pond.Sim
{
    public enum DeathCause { None, Starved, Killed, Old, Stranded }

    /// <summary>One swimming creature. Body size grows from a hatchling to the adult size its genes set.</summary>
    public sealed class Creature
    {
        public int id, species, generation, parentA = -1, parentB = -1, kids;
        public long born;
        public PondGenome gen;
        public V3 pos, vel;
        public float yaw, pitch;               // heading
        public float energy, health, ret, ca, cr;
        public float grown;                    // 0..1 of adult size
        public float hurt;                     // recent damage (decays), a brain input
        public float noise;                    // slow random drift, a brain input (spontaneous activity)
        public float lifespan;                 // ticks
        public int biteTimer, mateTimer;
        public float speed;
        public bool dead; public DeathCause cause;
        public bool signalling;                // showing it is ready to mate (others sense it)
        public long lastBite = -1000, lastMate = -1000;
        public int lastPrey = -1; public long lastPreyTick = -1000;   // the creature it last bit, and when (diagnostics)   // for the view (jaw snap, courtship)
        public float eyeFn = 1, spikeFn = 1, muscleFn = 1; // part function left by the nutrient stores (1 = full)
        public readonly float[] inp = new float[PondBrain.NI], hid = new float[PondBrain.NH], outv = new float[PondBrain.NO];
        public Leaf leafT; public Meat meatT; public Creature otherT, mateT;   // what it sensed last tick (the inspector)
        public float sight;
        public bool male;                      // sexes: a pair is one of each; females choose (PondGenome.Appeal), males show
        public bool player;                    // the player's creature (PondGame): input, not its brain, drives it
        public bool visitor;                     // a sea immigrant: hunts the pool at high water, never breeds here, goes back out on the ebb
        public V3 pulled;                      // how far its bites' latches pulled it since the view last looked (the view glides it; no effect on the sim)
        public int dashT, dashCd;              // burst ticks left, and ticks until the next can start
        public int dry;                        // ticks out of the water (stranded by the tide); gills fail at PondConfig.strandTicks

        // derived from genes and growth (Refresh)
        public float adultLen, len, mass, m75, m23, maxE, baseE, maxH;   // baseE: the tank without the gorge surplus

        public V3 Forward => new V3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));
        public V3 Mouth => pos + Forward * (0.5f * len);
        public bool Mature(PondConfig c) => grown >= c.maturity;

        public void Refresh(PondConfig c)
        {
            adultLen = c.minLen + (c.maxLen - c.minLen) * gen[PondGenome.Size];
            len = adultLen * (0.25f + 0.75f * grown);
            float r = len / 0.05f;
            mass = r * r * r;
            m75 = MathF.Pow(mass, 0.75f); m23 = MathF.Pow(mass, 2f / 3f);
            baseE = c.storeK * mass; maxE = baseE * (1 + c.gorge * gen.MeatGain); maxH = mass;
        }
        public float AdultMass(PondConfig c) { float r = (c.minLen + (c.maxLen - c.minLen) * gen[PondGenome.Size]) / 0.05f; return r * r * r; }
        public float RetFill(PondConfig c) => ret / (c.retCap * mass);
        public float CaFill(PondConfig c) => ca / (c.caCap * mass);
        public float CrFill(PondConfig c) => cr / (c.crCap * mass);
    }

    /// <summary>Meat in the water: a carcass (sinks, is eaten bite by bite, rots into the sediment) or an egg clutch
    /// member (meat to others until it hatches).</summary>
    public sealed class Meat
    {
        public int id;
        public V3 pos;
        public float energy, energy0, ret, ca, cr;
        public float size;                     // drawn size (body length for a carcass, egg diameter)
        public bool egg, dead, onFloor;
        public long hatchAt;
        public PondGenome child;
        public int species, generation, parentA, parentB;
        public float childGrown;
        public float hue;                      // the carcass's skin colour (view)
        public int killer = -1;                // who killed it (-1: died of something else)
        public bool plankton;                  // a plankton speck (high tide): drifts, anyone can eat it, gone at dieAt
        public long dieAt;
        public int dry;                        // an egg out of the water: ticks drying (it dies at PondConfig.strandTicks)
    }
}
