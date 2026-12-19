using System;
using System.Globalization;
using System.Reflection;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>Every tunable of the tide pool sim. Units: metres, seconds of sim time (a tick is 1/20 s), energy in
    /// "mass units" (a 5 cm creature has mass 1). Any public field can be overridden from the command line with
    /// -pond&lt;FieldName&gt; value (case-insensitive), e.g. -pondFounders 120 -pondDiet 0.3 (see Apply).</summary>
    public sealed class PondConfig
    {
        // ---- world
        public int seed = 1;
        public float width = 8f, depth = 0.6f;            // the pool: width x width across, depth from floor (y 0) to surface
        public float dt = 0.05f;                          // seconds per tick (20 Hz)
        public int dayTicks = 2400;                       // one day/night cycle (2 minutes at 1x)
        public float moon = 0.04f;                        // light at night, before depth
        public float lightAtten = 0.45f;                  // light falls by e every this many metres of depth
        public float floorBump = 0.08f;                   // floor relief (sand ridges, rocks)
        public float rimRock = 0.45f;                     // rim boulders' mean radius (m): the pool's broken rock wall
        public float rockDensity = 0.25f;                 // boulders on the floor per m^2 (some break the surface)
        public float stoneDensity = 1.0f;                 // small stones per m^2
        public float seepDensity = 0.3f;                  // chalk seeps on the floor (calcium), per m^2
        public float seepRadius = 0.35f;                  // sediment calcium around a seep
        public float plumeRadius = 0.14f;                 // the dissolved-calcium plume above a seep
        public float plumeUptake = 0.0012f;               // calcium a tick per mass^0.75 inside a plume (as through gills)
        public float sedimentCa = 0.12f, sedimentN = 0.5f; // background sediment calcium and fertility

        // ---- tide and the sand bank (all 0 = off: the sandbox's still pool, byte for byte as before)
        public int tidePeriod = 0;                        // ticks from high water to high water (the run starts at high)
        public float tideLow = 0.35f;                     // low water as a share of depth (depth is high water)
        public float bowl = 0f;                           // the floor rises toward the walls by this x depth at the edge (r^2): a falling tide shrinks the pool
        public float bankWidth = 0f;                      // a sand bank along the +x edge this wide (m), rising to bankCrest x depth: the way out to sea
        public float bankCrest = 1.25f;
        public int strandTicks = 400;                     // out of water this long and a gill breather suffocates (eggs dry out)
        public float strandFlop = 0.04f;                  // m/s a stranded creature flops downhill, in hops
        public float leafDry = 0.0003f;                   // fullness a tick a leaf out of the water loses

        // ---- high tide: plankton and sea immigrants (0 = off)
        public float plankton = 0f;                       // plankton specks drifting in a tick at high water (from the bank side)
        public float planktonEnergy = 0.35f, planktonRet = 0.03f, planktonCa = 0.03f;
        public int planktonLife = 1600, planktonMax = 400;
        public int immigrants = 0;                        // sea creatures coming in over the bank with each high tide ...
        public int immigrantsMax = 7;                     // ... one more every second tide, up to this
        public int immigrantCap = 40;                     // none come while this many of the sea's lineage live in the pool
        public float immigrantRamp = 0.05f;               // each tide they come bigger, spikier and better armoured
        public float immigrantFed = 0.45f;                // their tank on arrival (hungry: they hunt from the start)

        // ---- the player out of water (the escape): PondGame's legs, thick skin and lungs
        public float landFlop = 0.01f, landLegs = 0.05f;  // m/s over sand (x sqrt(length / 5 cm)): flopping, + legs x this
        public float airTime = 8f, lungTime = 3f;         // seconds of breath out of water, x (1 + lungTime x lungs)
        public float dryTime = 10f, skinTime = 2f;        // seconds of moisture on dry sand in full sun, x (1 + skinTime x skin)
        public float wetSand = 0.5f;                      // sand the water left within wetTicks dries you this much slower ...
        public int wetTicks = 600;                        // ... (and the night: 0.4 of the sun's rate)
        public float exposeHurt = 0.03f;                  // health share a tick once breath or moisture is gone

        // ---- plants
        public float plantDensity = 4.4f;                 // founding plants per m^2
        public float maxPlantDensity = 10f;               // plants per m^2 at most (spores need free floor)
        public float[] kindMix = { 0.3f, 0.25f, 0.25f, 0.2f };   // ribbon kelp, fan fern, sea lettuce, whorl stalk
        public float leafEnergy = 1.0f;                   // energy in a full, reference-size leaf
        public float leafGrow = 0.0016f;                  // fullness a tick at full light and fertility
        public float leafRetinol = 0.10f;                 // retinol (from carotene) in a full leaf in full sun
        public float leafCalcium = 0.08f;                 // calcium in a full leaf rooted on rich sediment (1.0)
        public int spreadEvery = 400;                     // ticks between a plant's chances to spread a spore
        public float spreadRange = 0.45f;
        public float spreadChance = 0.25f;                // per chance, times the plant's average leaf fullness
        public int plantLife = 40000;                     // mean lifespan in ticks
        public int starveTicks = 4000;                    // a plant with almost no leaves this long dies
        public float plantDrawN = 0.0004f;                // sediment fertility used per unit of leaf growth

        // ---- creatures
        public float founderDensity = 4.7f;               // founding creatures per m^2
        public int maxCreatures = 2500;                   // a compute guard, not meant to bind
        public float founderDiet = 0.1f;                  // the diet slider for the main founders (0 plants .. 1 meat)
        public float hunterShare = 0.1f;                  // share of founders that are meat eaters
        public float hunterDiet = 0.85f;
        public float founderSize = 0.35f, founderTail = 0.35f, founderFins = 0.3f, founderEyes = 0.3f, founderSpikes = 0.1f;
        public float minLen = 0.02f, maxLen = 0.10f;      // adult body length from the size gene
        public float storeK = 14f;                        // energy store = storeK x mass ...
        public float gorge = 0.6f;                        // ... x (1 + gorge x meat gain): meat eaters gorge, then fast
        public float basal = 0.0018f;                     // energy a tick x mass^0.75 (Kleiber)
        public float moveCost = 0.002f;                   // energy a tick x mass x (speed / reference speed)^2
        public float partCost = 0.0006f;                  // energy a tick x mass^0.75 x part size (tissue upkeep)
        public float vBase = 0.05f, vTail = 0.22f;        // top speed in body-length-scaled m/s
        public float turnBase = 1.4f, turnFins = 3.2f;    // rad/s
        public float sink = 0.006f;                       // m/s sinking with no fins working (fins hold depth)
        public float touchRange = 0.14f;                  // lateral line (water movement) and touch, all round, eyes or not: how hunters find prey in dim water
        public float eyeRange = 0.37f;                    // extra sight range at eyes 1 in full light
        public float rearBlind = -0.55f;                  // eyes see only where dot(forward, dir) > this
        public float lifeTicks = 9000f;                   // lifespan x mass^0.25
        public float maturity = 0.95f;                    // grown share at which a creature can breed
        public float growRate = 0.0012f;                  // grown share a tick while well fed
        public float growCost = 1.4f;                     // energy per unit of grown share x adult mass

        // ---- nutrients: stores hold cap x mass; upkeep a tick x mass^0.75 x part size
        public float retCap = 1f, caCap = 1f, crCap = 1f;
        public float eyeUpkeep = 0.00022f;                // retinol
        public float spikeUpkeep = 0.00022f;              // calcium
        public float muscleUpkeep = 0.0001f;              // creatine, for tail + fins
        public float crSynth = 0.0002f;                   // creatine made a tick x mass when below half full ...
        public float crSynthCost = 5f;                    // ... at this much energy per unit (poor: meat is far cheaper)
        public float deficient = 0.2f;                    // below this store fill a part loses function
        public float minFunction = 0.15f;                 // what an empty store leaves of a part's function
        public float meatCreatine = 0.25f;                // creatine in a carcass's muscle, x mass x (tail + fins)
        public float spikeCalcium = 0.3f;                 // calcium in spikes, x mass x spikes
        public float armorUpkeep = 0.00018f;              // calcium, x armor (plates are bone: they need the same mineral as spikes)
        public float armorCalcium = 0.3f;                 // calcium in the plates, x mass x armor

        // ---- armor and the dash
        public float founderArmor = 0f;
        public int presetParts = 0;                       // 1: the fixed part genes (tail, fins, eyes, spikes, armor) exist and evolve as sliders;
                                                          // 0: they are locked at 0 for every sim creature (founders, offspring, sea visitors), so the body is bare
                                                          // (the player's bought traits still apply: PondGame.Traits)
        public float armorBlock = 0.6f;                   // damage taken x (1 - this x armor x its calcium function)
        public float armorDrag = 0.3f;                    // top speed / (1 + this x armor): plates are heavy
        public int dashTicks = 12, dashCool = 80;         // a burst lasts 0.6 s, then 4 s before the next
        public float dashBoost = 2f;                      // top speed x (1 + this x fins x muscle function) in a burst
        public float dashEnergy = 0.15f;                  // energy x mass a burst costs ...
        public float dashCreatine = 0.04f;                // ... and creatine x mass (muscle fuel)
        public float startle = 1f;                        // 1: bitten, a creature with fins bursts away (a hard-wired reflex)

        // ---- eating and fighting
        public float biteSize = 0.12f;                    // energy taken a bite x mass^(2/3)
        public float leafReachLen = 0.25f, leafReachLip = 0.008f;   // a leaf bite: mouth within half the blade + this x length + lip (m)
        public float biteEvery = 4;                       // ticks between bites
        public float biteDamage = 0.4f;                   // health a bite x mass^(2/3), x (1 + spikeDamage x spikes)
        public float spikeDamage = 1.5f;
        public float thorns = 0.6f;                       // damage back on a biter, x the victim's spikes x its own bite
        public float meatPerMass = 12f;                   // carcass meat = this x mass + half the energy left (flesh is rich: what makes hunting pay)
        public float meatSink = 0.012f;                   // m/s carcasses and eggs sink
        public float decay = 0.0015f;                     // share of a carcass that rots away a tick (into the sediment)
        public float heal = 0.0015f;                      // health a tick (share of max) while energy above a third
        public float carrionMinMeat = 0.1f;               // meat gain below this: a plant gut can't use a carcass (eggs are soft, anyone eats them)
        public float plantMinGain = 0.02f;                // plant gain at or below this: leaves aren't worth a bite (a meat gut)
        public float attackMinMeat = 0.05f;               // meat gain below this: the jaw can't tear flesh at all
        public float gutCurve = 1f;                       // plant gain (1 - diet)^this, meat gain diet^this (1 = an even trade, so diet can drift a step at a time)
        public float jawFull = 0.5f;                      // meat gain of a full hunter's jaw: below it, bites hurt and prey may weigh in
                                                          // proportion (a weak jaw nips hatchlings), so hunting can evolve a step at a time
        public float preySense = 0f;                      // m: a meat eater feels prey moving this close by its lateral line, any direction (0 = sight only)
        public float huntSated = 0.9f;                    // attacks only below this share of a full tank (> 1: kills when full too)
        public float preyMaxRatio = 1.6f;                 // won't attack creatures more than this x its own mass
        public float killGulp = 0.5f;                     // a kill: the killer swallows this share of the body at once (the rest sinks as a carcass)
        public float preyLatch = 0.6f;                    // a bite pulls the hunter this share of the way onto its prey (0 = nips)

        // ---- breeding
        public float mateEnergy = 0.55f;                  // energy fill to be ready
        public float mateNutrient = 0.2f;                 // every nutrient fill to be ready
        public float mateInvest = 0.33f;                  // share of the energy store each parent puts into the clutch
        public int mateCooldown = 450;
        public int minClutch = 1, maxClutch = 8;
        public int hatchTicks = 150;
        public float hatchMinGrown = 0.15f, hatchMaxGrown = 0.6f;
        public float carrionSense = 0.5f;                 // carcasses are smelled this far (eggs only by sight)
        public float mateSense = 0.6f;                    // ready look-alikes are sensed this far by smell (pheromones), eyes or not
        public float eggKin = 1f;                         // 1: eggs that look like its own kind are not food
        public float mateChoice = 0.75f;                  // how picky a female is: she accepts a male with 1 - this x (1 - his appeal)
        public float showDrag = 0.6f;                     // a male's flowing fins: top speed / (1 + this x showy)
        public float showSight = 0.4f;                    // a male's bright gradient: hunters see him from (1 + this x contrast) x as far
        public float mateReach = 0.6f;                    // spawning distance x the pair's summed lengths (+1 cm): in water close is enough
        public float mateCap = 0.16f;                     // genetic distance at which mating fails (fertility fades from 70% of it)

        // ---- genome
        public float geneSigma = 0.04f, markerSigma = 0.03f;
        public float geneJump = 0.03f, geneJumpSigma = 0.25f;  // now and then a gene takes a big step (chance per gene per birth): rare large-effect mutations
        public float founderDietSpread = 0.15f;                // founders' diets vary by this (sd) round founderDiet: variation to select from
        public float brainRate = 0.05f, brainSigma = 0.12f;

        // ---- bookkeeping
        public int censusEvery = 200;
        public int speciesEvery = 500;
        public float speciesCross = 0.1f;                 // a group splits in two when the halves' mean fertility across is below this
        public float speciesRatio = 0.25f;                // ...and below this x the halves' own mean fertility (a spread-out cloud isn't cut)
        public float speciesKeep = 2f;                    // ...or below this x that when the halves already carry different species ids
        public int speciesHold = 3;                       // a new split must pass this many checks in a row before it counts
        public int speciesMin = 6;                        // the smallest group that counts as a species of its own

        public PondConfig Clone() => (PondConfig)MemberwiseClone();

        public bool TideOn => tidePeriod > 0;

        /// <summary>The survival game's pool: 4x4 m, a bowl floor that a falling tide shrinks into sub-pools, a sand bank
        /// on the +x side out to the sea, a 3 minute tide.</summary>
        public void Survival()
        {
            width = 4f;
            tidePeriod = 3600;
            bowl = 0.7f;
            bankWidth = 1.0f;
            // no resident hunters: low tide crowds prey into the sub-pools and residents eat them out, then starve (harness:
            // 0.04 died out in seeds 1-3 within 7 tides; 0 grew 120-190 -> 270-635 over 10). Predators come in with high tide.
            hunterShare = 0f;
            plankton = 0.12f;
            gutCurve = 1.25f;                              // (1 = scavenging spreads in this food-poor pool until it starves: 6/6 runs; 1.25: hunters evolve and cycle)
            preySense = 0.6f;                              // the few hunters here (sea visitors) must find prey in a crowded, cluttered pool
            immigrants = 3;
        }

        // counts from the densities and the pool's area, so the pool-size slider scales everything
        public float Area => width * width;
        public int Seeps => Math.Max(1, (int)MathF.Round(seepDensity * Area));
        public int Plants => (int)MathF.Round(plantDensity * Area);
        public int MaxPlants => (int)MathF.Round(maxPlantDensity * Area);
        public int Founders => (int)MathF.Round(founderDensity * Area);

        /// <summary>Overrides from command-line style args: -pondFounders 120. Arrays take comma-separated values.</summary>
        public void Apply(string[] args)
        {
            if (args == null) return;
            foreach (var a in args) if (string.Equals(a, "-pondSurvival", StringComparison.OrdinalIgnoreCase)) Survival();   // the preset first: fields after it override
            var fields = typeof(PondConfig).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (!args[i].StartsWith("-pond", StringComparison.OrdinalIgnoreCase)) continue;
                string name = args[i].Substring(5);
                foreach (var f in fields)
                {
                    if (!string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    string v = args[i + 1];
                    if (f.FieldType == typeof(int)) f.SetValue(this, int.Parse(v, CultureInfo.InvariantCulture));
                    else if (f.FieldType == typeof(float)) f.SetValue(this, float.Parse(v, CultureInfo.InvariantCulture));
                    else if (f.FieldType == typeof(float[]))
                    {
                        var parts = v.Split(',');
                        var a = new float[parts.Length];
                        for (int k = 0; k < a.Length; k++) a[k] = float.Parse(parts[k], CultureInfo.InvariantCulture);
                        f.SetValue(this, a);
                    }
                }
            }
        }
    }
}
