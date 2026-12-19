using System;
using System.Collections.Generic;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>The tide pool sim: creatures with inherited brains swim in a shallow 3D slab, eat leaves off L-system
    /// plants or meat, fight, pay nutrient upkeep for their parts (eyes: retinol, spikes: calcium, tail and fins:
    /// creatine), mate with genetically close partners and lay eggs, die and drop everything they carried.
    /// Deterministic for a seed: one RNG, everything in list order. No UnityEngine, so it also runs in a dotnet harness.</summary>
    public sealed partial class PondSim
    {
        public readonly PondConfig cfg;
        public readonly SimRng rng;
        public readonly PondWorld world;
        public long tick;
        public float sun;

        public readonly List<Creature> creatures = new List<Creature>();
        public readonly List<Meat> meat = new List<Meat>();
        public readonly List<Plant> plants = new List<Plant>();
        public readonly List<Leaf> leaves = new List<Leaf>();
        /// <summary>The survival game, when one is being played (null: the sandbox).</summary>
        public PondGame game;
        int nextId = 1, nextPlant = 1, nextMeat = 1;
        bool leavesDirty = true;

        // counters since the last census row
        public int rejections;
        public int births, matings, mateFails, eggsEaten, kills, attacks, attackRepeat;
        public double hFlesh, hKill, hOwnCarrion, hCarrion, hEgg, hLeaf, oCarrion, oEgg, rotted;   // energy flows (diagnostics): h = meat eaters
        public double attackFrac;            // summed share of the victim's health a bite took (diagnostics)
        public readonly int[] deaths = new int[5];
        public long totalBirths;
        /// <summary>Energy ledger since the last census (diagnostics): eaten, and each cost.</summary>
        public double eEaten, eBasal, eParts, eMove, eGrow, eSynth, eHeal, eBreed;

        // 2D spatial hash over the floor (the pool is shallow: a column holds every depth)
        const float Cell = 0.1f;
        readonly int GN;
        readonly int[] cHead, mHead, lHead;
        int[] cNext = new int[256], mNext = new int[256], lNext = new int[1024];

        public PondSim(PondConfig cfg)
        {
            this.cfg = cfg; PondGenome.GutCurve = cfg.gutCurve;
            rng = new SimRng(cfg.seed);
            world = new PondWorld(cfg, rng);
            GN = (int)MathF.Ceiling(cfg.width / Cell) + 1;
            cHead = new int[GN * GN]; mHead = new int[GN * GN]; lHead = new int[GN * GN];
            SeedPlants();
            SeedCreatures();
            species = new PondSpecies(this);
            species.Analyse();
        }

        // ------------------------------------------------------------------ founding

        void SeedPlants()
        {
            float sum = 0; foreach (var k in cfg.kindMix) sum += k;
            for (int i = 0; i < cfg.Plants; i++)
            {
                double u = rng.Random() * sum; int kind = 0;
                for (float c = 0; kind < cfg.kindMix.Length; kind++) { c += cfg.kindMix[kind]; if (u < c) break; }
                kind = Math.Min(kind, PondLSystems.Kinds - 1);
                for (int tries = 0; tries < 20; tries++)
                {
                    float x = (float)rng.Uniform(0.25, cfg.width - 0.25), z = (float)rng.Uniform(0.25, cfg.width - 0.25);
                    if (!RootFree(x, z, 0.18f)) continue;
                    AddPlant(kind, x, z, (float)rng.Uniform(0.5, 1));
                    break;
                }
            }
        }

        bool RootFree(float x, float z, float r)
        {
            if (world.FloorY(x, z) > cfg.depth - 0.12f) return false;          // a rock top at or above the surface
            foreach (var p in plants) { float dx = p.root.x - x, dz = p.root.z - z; if (dx * dx + dz * dz < r * r) return false; }
            return true;
        }

        Plant AddPlant(int kind, float x, float z, float full)
        {
            var p = new Plant { id = nextPlant++, kind = kind, root = new V3(x, world.FloorY(x, z), z), born = tick,
                                deathTick = tick + (long)(cfg.plantLife * rng.Uniform(0.5, 1.5)) };
            p.sed = world.SedIndex(x, z);
            PondLSystems.Grow(p, PondLSystems.All[kind], rng, cfg.depth);   // grown to high water; the tide folds it down (PondLSystems.Tide)
            foreach (var l in p.leaves)
            {
                l.plant = p; l.full = MathF.Min(l.full, full);
                l.ret = cfg.leafRetinol * world.LightAt(1f, l.pos.y);          // carotene follows the light the leaf gets
            }
            plants.Add(p); leavesDirty = true;
            return p;
        }

        void SeedCreatures()
        {
            int hunters = (int)MathF.Round(cfg.Founders * cfg.hunterShare);
            float grazerHue = (float)rng.Uniform(0, 1), hunterHue = (grazerHue + 0.45f) % 1f;
            for (int i = 0; i < cfg.Founders; i++)
            {
                bool hunter = i < hunters;
                var g = PondGenome.Founder(rng, hunter ? Math.Min(1, cfg.founderSize + 0.15f) : cfg.founderSize,
                                           hunter ? cfg.hunterDiet : cfg.founderDiet, hunter ? cfg.founderTail + 0.1f : cfg.founderTail,
                                           cfg.founderFins, hunter ? cfg.founderEyes + 0.1f : cfg.founderEyes, cfg.founderSpikes,
                                           hunter ? hunterHue : grazerHue, hunter ? 0.7f : 0.3f, hunter ? 0.25f : 0.5f, armor: cfg.founderArmor);
                g.StripParts(cfg);
                if (hunter) g.m[0] += 0.3f;      // a separate lineage, not one gene pool with the grazers
                else if (cfg.founderDietSpread > 0f) g.g[PondGenome.Diet] = Math.Clamp(cfg.founderDiet + (float)rng.Normal(0, cfg.founderDietSpread), 0f, 1f);
                float x, z; int tries = 0;
                do { x = (float)rng.Uniform(0.3, cfg.width - 0.3); z = (float)rng.Uniform(0.3, cfg.width - 0.3); }
                while (world.FloorY(x, z) > cfg.depth - 0.12f && ++tries < 50);
                float y = (float)rng.Uniform(world.FloorY(x, z) + 0.05f, cfg.depth - 0.05f);
                var c = NewCreature(g, new V3(x, y, z), (float)rng.Uniform(0.7, 1.0), 0, -1, -1);
                c.energy = c.maxE * 0.9f;
            }
        }

        internal Creature NewCreature(PondGenome g, V3 pos, float grown, int generation, int pa, int pb)
        {
            var c = new Creature { id = nextId++, gen = g, pos = pos, grown = grown, born = tick, generation = generation, parentA = pa, parentB = pb,
                                   yaw = (float)rng.Uniform(0, Math.PI * 2), pitch = 0 };
            c.Refresh(cfg);
            c.health = c.maxH;
            c.ret = 0.6f * cfg.retCap * c.mass; c.ca = 0.6f * cfg.caCap * c.mass; c.cr = 0.6f * cfg.crCap * c.mass;
            c.lifespan = cfg.lifeTicks * MathF.Pow(c.AdultMass(cfg), 0.25f) * (float)rng.Uniform(0.85, 1.15);
            c.mateTimer = cfg.mateCooldown / 3;
            c.male = rng.Random() < 0.5;
            creatures.Add(c);
            return c;
        }

        // ------------------------------------------------------------------ the tick

        public void Step()
        {
            tick++;
            sun = world.Sun(tick);
            world.water = world.Water(tick);
            if (leavesDirty) RebuildLeaves();
            SwayLeaves();
            BuildGrid(creatures.Count, i => creatures[i].pos, cHead, ref cNext);
            BuildGrid(meat.Count, i => meat[i].pos, mHead, ref mNext);

            Prof(0);
            // sense and think touch only each creature's own fields: safe on all cores, same results as serial
            if (parallel && creatures.Count > 64)
                System.Threading.Tasks.Parallel.For(0, creatures.Count, i => { var c = creatures[i]; Sense(c); PondBrain.Forward(c.gen.w, c.inp, c.hid, c.outv); });
            else
                for (int i = 0; i < creatures.Count; i++) { var c = creatures[i]; Sense(c); PondBrain.Forward(c.gen.w, c.inp, c.hid, c.outv); }
            Prof(1);
            game?.Control();
            Prof(2);
            for (int i = 0; i < creatures.Count; i++) Move(creatures[i]);
            for (int i = 0; i < creatures.Count; i++) Act(creatures[i]);
            Prof(3);
            for (int i = 0; i < creatures.Count; i++) Live(creatures[i]);
            Prof(4);
            Meats();
            Plants();
            if (cfg.plankton > 0) Plankton();
            if (cfg.immigrants > 0) Immigrants();
            if (tick % 10 == 0) for (int k = 0; k < 10; k++) world.Relax();
            Prof(5);

            creatures.RemoveAll(c => c.dead);
            meat.RemoveAll(m => m.dead);
            if (plants.RemoveAll(p => p.dead) > 0) leavesDirty = true;

            game?.AfterStep();
            if (tick % cfg.speciesEvery == 0) species.Analyse();
            Prof(6);
            if (tick % cfg.censusEvery == 0) Census();
        }

        /// <summary>Optional phase timing (set profile = true): seconds spent in grids, sense, brain, move+act, live,
        /// meat+plants, species+cleanup.</summary>
        public bool profile;
        public bool parallel = true;
        public readonly double[] prof = new double[7];
        long profT;
        void Prof(int phase)
        {
            if (!profile) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (phase > 0) prof[phase - 1 + (phase == 0 ? 0 : 0)] += (now - profT) / (double)System.Diagnostics.Stopwatch.Frequency;
            profT = now;
        }

        // ------------------------------------------------------------------ grids

        int GCell(float x, float z)
        {
            int i = Math.Clamp((int)(x / Cell), 0, GN - 1), j = Math.Clamp((int)(z / Cell), 0, GN - 1);
            return j * GN + i;
        }

        void BuildGrid(int n, Func<int, V3> at, int[] head, ref int[] next)
        {
            Array.Fill(head, -1);
            if (next.Length < n) next = new int[Math.Max(n, next.Length * 2)];
            for (int i = n - 1; i >= 0; i--)        // reversed so each cell lists ascending indices (stable order)
            {
                var p = at(i); int c = GCell(p.x, p.z);
                next[i] = head[c]; head[c] = i;
            }
        }

        void RebuildLeaves()
        {
            leaves.Clear();
            foreach (var p in plants) foreach (var l in p.leaves) { l.index = leaves.Count; leaves.Add(l); }
            BuildGrid(leaves.Count, i => leaves[i].mid, lHead, ref lNext);   // the blade, not its stalk end on the stem
            leavesDirty = false;
        }

        // ------------------------------------------------------------------ senses

        /// <summary>How far a creature sees: touch and lateral line all round, plus eyes scaled by light. Bigger eyes keep
        /// more of their range in the dark (vis = light^(1 - 0.7 eyes)).</summary>
        public float SightRange(Creature c)
        {
            float light = MathF.Max(0.005f, world.LightAt(sun, c.pos.y));
            float eyes = c.gen[PondGenome.Eyes];
            return cfg.touchRange + cfg.eyeRange * eyes * c.eyeFn * MathF.Pow(light, 1f - 0.7f * eyes);
        }

        bool Seen(Creature c, V3 f, V3 d, float dist, float R)
        {
            if (dist < cfg.touchRange) return true;
            if (dist > R) return false;
            return V3.Dot(f, d) > cfg.rearBlind * dist;
        }

        void Sense(Creature c)
        {
            var inp = c.inp;
            Array.Clear(inp, 0, inp.Length);
            inp[PondBrain.IBias] = 1;
            float R = c.sight = SightRange(c);
            var f = c.Forward;
            var r = V3.Cross(V3.Up, f).Norm;
            var u = V3.Cross(f, r);
            float RS = MathF.Max(MathF.Max(R, cfg.preySense), MathF.Max(cfg.mateSense, cfg.carrionSense));   // smell reaches further than sight: mates, carrion
            float cmg = c.gen.MeatGain;
            float RS2 = RS * RS;
            int gr = (int)MathF.Ceiling(RS / Cell);
            int grL = (int)MathF.Ceiling(R / Cell), grM = (int)MathF.Ceiling(MathF.Max(R, cfg.carrionSense) / Cell);   // each kind only as far as it can be sensed
            int ci = Math.Clamp((int)(c.pos.x / Cell), 0, GN - 1), cj = Math.Clamp((int)(c.pos.z / Cell), 0, GN - 1);
            int i0 = Math.Max(0, ci - gr), i1 = Math.Min(GN - 1, ci + gr), j0 = Math.Max(0, cj - gr), j1 = Math.Min(GN - 1, cj + gr);

            Leaf bl = null; float bld = float.MaxValue, bld2 = float.MaxValue; V3 bldv = default;
            float R2 = R * R;
            Meat bm = null; float bmd = float.MaxValue; V3 bmdv = default;
            Creature bo = null; float bod = float.MaxValue; V3 bodv = default;
            Creature bmt = null; float bmtd = float.MaxValue, bmts = float.MaxValue; V3 bmtv = default;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int cell = j * GN + i;
                    int ring = Math.Max(Math.Abs(i - ci), Math.Abs(j - cj));
                    if (ring <= grL)
                    for (int k = lHead[cell]; k >= 0; k = lNext[k])
                    {
                        var l = leaves[k];
                        if (l.full < 0.15f || (tideOn && l.at.y > world.water)) continue;
                        var d = l.at - c.pos; float d2 = d.Len2;
                        if (d2 >= bld2 || d2 > R2) continue;
                        float dist = MathF.Sqrt(d2);
                        if (Seen(c, f, d, dist, R)) { bl = l; bld = dist; bld2 = d2; bldv = d; }
                    }
                    if (ring <= grM)
                    for (int k = mHead[cell]; k >= 0; k = mNext[k])
                    {
                        var m = meat[k];
                        if (m.dead || (m.egg ? SparesEgg(c, m) : !m.plankton && cmg < cfg.carrionMinMeat)) continue;
                        var d = m.pos - c.pos; float dm2 = d.Len2;
                        if (dm2 >= bmd * bmd) continue;
                        float dist = MathF.Sqrt(dm2);
                        if (dist < bmd && (Seen(c, f, d, dist, R) || (!m.egg && !m.plankton && dist < cfg.carrionSense))) { bm = m; bmd = dist; bmdv = d; }
                    }
                    for (int k = cHead[cell]; k >= 0; k = cNext[k])
                    {
                        var o = creatures[k];
                        if (o == c || o.dead) continue;
                        var d = o.pos - c.pos; float d2o = d.Len2;
                        if (d2o >= RS2 || (d2o >= bod * bod && c.male && d2o >= bmtd * bmtd)) continue;   // (a female weighs every male in range)
                        float dist = MathF.Sqrt(d2o);
                        float look = PondGenome.LookAlike(c.gen, o.gen);
                        if (look < 0.7f) { if (dist < bod && (Seen(c, f, d, dist, o.male ? R * (1 + cfg.showSight * o.gen.ColourShow) : R) || (dist < cfg.preySense && cmg >= cfg.attackMinMeat && CanTake(c, o)))) { bo = o; bod = dist; bodv = d; } }
                        else if (o.signalling && o.male != c.male)
                        {   // a mate of the other sex: a male goes to the nearest; a female to the most striking, then the nearest
                            float sc = c.male ? dist : dist / (0.25f + o.gen.Appeal);
                            if (sc < bmts) { bmt = o; bmts = sc; bmtd = dist; bmtv = d; }
                        }
                    }
                }
            void Dir(V3 d, float dist, int at)
            {
                float k = (0.4f + 0.6f * MathF.Max(0, 1 - dist / R)) / MathF.Max(dist, 1e-4f);
                inp[at] = V3.Dot(d, r) * k; inp[at + 1] = V3.Dot(d, u) * k; inp[at + 2] = V3.Dot(d, f) * k;
            }
            c.leafT = bl; c.meatT = bm; c.otherT = bo; c.mateT = bmt;
            if (bl != null)
            {
                Dir(bldv, bld, PondBrain.ILeafX);
                inp[PondBrain.ILeafNear] = MathF.Max(0, 1 - bld / R);
                inp[PondBrain.ILeafRet] = bl.ret / cfg.leafRetinol;                                  // carotene: orange tint
                inp[PondBrain.ILeafCa] = MathF.Min(1.5f, world.sedCa[bl.plant.sed]);                  // chalk: pink tint
            }
            if (bm != null)
            {
                float RM = MathF.Max(R, cfg.carrionSense);
                float k = (0.4f + 0.6f * MathF.Max(0, 1 - bmd / RM)) / MathF.Max(bmd, 1e-4f);
                inp[PondBrain.IMeatX] = V3.Dot(bmdv, r) * k; inp[PondBrain.IMeatY] = V3.Dot(bmdv, u) * k; inp[PondBrain.IMeatZ] = V3.Dot(bmdv, f) * k;
                inp[PondBrain.IMeatNear] = MathF.Max(0, 1 - bmd / R);    // "near" by sight, as for leaves: smelt far off it must not read as close (it stopped hunters short)
            }
            if (bo != null)
            {
                Dir(bodv, bod, PondBrain.IOtherX);
                inp[PondBrain.IOtherSize] = MathF.Tanh(MathF.Log(bo.mass / c.mass));
                inp[PondBrain.IOtherLook] = PondGenome.LookAlike(c.gen, bo.gen);
            }
            if (bmt != null) { float k = (0.4f + 0.6f * MathF.Max(0, 1 - bmtd / RS)) / MathF.Max(bmtd, 1e-4f);
                               inp[PondBrain.IMateX] = V3.Dot(bmtv, r) * k; inp[PondBrain.IMateY] = V3.Dot(bmtv, u) * k; inp[PondBrain.IMateZ] = V3.Dot(bmtv, f) * k; }
            inp[PondBrain.IEnergy] = MathF.Min(1, c.energy / c.baseE);   // full = the base tank; a gorger's surplus reads as full
            inp[PondBrain.IRet] = MathF.Min(1, c.RetFill(cfg)); inp[PondBrain.ICa] = MathF.Min(1, c.CaFill(cfg)); inp[PondBrain.ICr] = MathF.Min(1, c.CrFill(cfg));
            inp[PondBrain.IDepth] = 1 - c.pos.y / world.water;
            inp[PondBrain.ILight] = world.LightAt(sun, c.pos.y);
            inp[PondBrain.INoise] = Math.Clamp(c.noise, -1.5f, 1.5f);
            inp[PondBrain.IHurt] = c.hurt;
        }

        // ------------------------------------------------------------------ movement

        bool tideOn => cfg.tidePeriod > 0;

        /// <summary>Is there water enough here for this creature to swim? (No: the tide has left it on the sand.)</summary>
        bool Afloat(Creature c, float x, float z) => world.FloorY(x, z) + 0.2f * c.len + 0.005f <= world.water - 0.02f;

        /// <summary>Left on the sand by the tide: it can't swim, it flops downhill toward the water in hops (a reflex every
        /// stranded fish has), and its gills fail (Live counts dry ticks to PondConfig.strandTicks).</summary>
        void Strand(Creature c)
        {
            if (c.player && game != null) { Walk(c); return; }   // the player walks (or flops) where it's told
            c.dry++;
            var (dx, dz) = world.Downhill(c.pos.x, c.pos.z);
            bool hop = (tick + c.id * 7) % 16 < 5;
            float step = hop ? cfg.strandFlop * 3.2f * cfg.dt : 0;
            float m = 0.02f;
            float x = Math.Clamp(c.pos.x + dx * step, m, cfg.width - m), z = Math.Clamp(c.pos.z + dz * step, m, cfg.width - m);
            if (dx != 0 || dz != 0) c.yaw = MathF.Atan2(dx, dz);
            c.pitch = 0; c.vel = default;
            var p = new V3(x, world.FloorY(x, z) + 0.2f * c.len + (hop ? 0.01f : 0.002f), z);
            c.speed = (p - c.pos).Len / cfg.dt;
            c.pos = p;
        }

        void Move(Creature c)
        {
            c.noise += -c.noise * 0.03f + (float)rng.Normal(0, 0.18);       // the wander drive for the next tick
            if (tideOn)
            {
                if (!Afloat(c, c.pos.x, c.pos.z)) { Strand(c); return; }
                if (c.dry > 0) c.dry = Math.Max(0, c.dry - 4);                // back in the water: the gills recover
            }
            var o = c.outv; float dt = cfg.dt;
            float scale = MathF.Sqrt(c.len / 0.05f);
            float turn = (cfg.turnBase + cfg.turnFins * c.gen[PondGenome.Fins] * c.muscleFn) / scale;
            c.yaw += o[PondBrain.OYaw] * turn * dt;
            c.pitch += (o[PondBrain.OPitch] * turn * 0.7f - c.pitch * 0.8f) * dt;     // fish level out by themselves
            c.pitch = Math.Clamp(c.pitch, -1.1f, 1.1f);
            float thrust = MathF.Max(0, o[PondBrain.OThrust]);
            float wound = MathF.Sqrt(Math.Clamp(c.health / c.maxH, 0.05f, 1f));         // the wounded are slower
            float vmax = (cfg.vBase + cfg.vTail * c.gen[PondGenome.Tail] * c.muscleFn) * scale * wound
                         / (1 + cfg.armorDrag * c.gen[PondGenome.Armor])                   // plates weigh you down
                         / (c.male ? 1 + cfg.showDrag * c.gen[PondGenome.Showy] : 1f);    // and a male's long veil fins drag
            if (c.biteTimer > cfg.biteEvery - 3) thrust *= 0.3f;                          // holding on while it bites
            float accel = 4f;
            if (c.dashCd > 0) c.dashCd--;
            if (c.dashT > 0)
            {   // a burst: the fins and tail all out, flat out
                c.dashT--;
                vmax *= 1 + cfg.dashBoost * c.gen[PondGenome.Fins] * c.muscleFn;
                thrust = 1f; accel = 14f;
            }
            var target = c.Forward * (thrust * vmax);
            c.vel = V3.Lerp(c.vel, target, MathF.Min(1, dt * accel));
            float hold = MathF.Min(1, c.gen[PondGenome.Fins] * c.muscleFn * 2.5f);
            var v = c.vel + new V3(0, -cfg.sink * (1 - hold), 0);
            var p = c.pos + v * dt;
            // the pool's walls: slide along them and turn away
            float m = 0.02f;
            if (p.x < m || p.x > cfg.width - m) { p.x = Math.Clamp(p.x, m, cfg.width - m); c.yaw = -c.yaw; c.vel.x = -c.vel.x * 0.3f; }
            if (p.z < m || p.z > cfg.width - m) { p.z = Math.Clamp(p.z, m, cfg.width - m); c.yaw = MathF.PI - c.yaw; c.vel.z = -c.vel.z * 0.3f; }
            float floor = world.FloorY(p.x, p.z) + 0.2f * c.len + 0.005f, top = world.water - 0.01f;
            if (floor > top - 0.01f && c.player && game != null)
            {   // the player swims up onto the shore (sand or rock): out of the water from the next tick (Strand: Walk)
                p.y = world.FloorY(p.x, p.z) + 0.2f * c.len + 0.002f; c.vel = default;
                c.speed = (p - c.pos).Len / dt; c.pos = p;
                return;
            }
            if (floor > top - 0.01f)
            {
                // a rock breaking the surface: no way over it; bump off and turn away
                p.x = c.pos.x; p.z = c.pos.z; c.vel.x *= -0.3f; c.vel.z *= -0.3f;
                c.yaw += (c.id & 1) == 0 ? 1.3f : -1.3f;
                floor = MathF.Min(world.FloorY(p.x, p.z) + 0.2f * c.len + 0.005f, top - 0.01f);
            }
            if (p.y < floor) { p.y = floor; if (c.pitch < 0.15f) c.pitch = 0.15f; if (c.vel.y < 0) c.vel.y = 0; }
            if (p.y > top) { p.y = top; if (c.pitch > -0.1f) c.pitch = -0.1f; if (c.vel.y > 0) c.vel.y = 0; }
            c.speed = (p - c.pos).Len / dt;
            c.pos = p;
            if (c.yaw > MathF.PI) c.yaw -= 2 * MathF.PI; else if (c.yaw < -MathF.PI) c.yaw += 2 * MathF.PI;
        }

        /// <summary>Start a burst (TryDash): fins drive it, so a finless body can't; it burns energy and creatine and
        /// then needs PondConfig.dashCool ticks to recover. The player's Shift, and every creature's startle reflex.</summary>
        internal bool TryDash(Creature c)
        {
            if (c.dead || c.dashCd > 0 || c.dry > 0 || c.gen[PondGenome.Fins] < 0.05f) return false;
            float e = cfg.dashEnergy * c.mass, k = cfg.dashCreatine * c.mass;
            if (c.cr < k || c.energy < 2f * e) return false;
            c.cr -= k; c.energy -= e; eMove += e;
            c.dashT = cfg.dashTicks; c.dashCd = cfg.dashCool;
            return true;
        }

        /// <summary>Armor's share of a hit let through: plates block more the more of them there are, and only as
        /// well as the calcium keeping them hard (the spike function: both are bone).</summary>
        float Through(Creature c) => 1f - cfg.armorBlock * c.gen[PondGenome.Armor] * c.spikeFn;

        // ------------------------------------------------------------------ eating, fighting, mating

        void Act(Creature c)
        {
            if (c.dead) return;
            if (c.biteTimer > 0) c.biteTimer--;
            c.signalling = !c.visitor && c.Mature(cfg) && c.outv[PondBrain.OMate] > 0 && c.mateTimer == 0;   // (a visitor can't breed here: it doesn't court)   // courting: read by others' senses next tick
            if (c.mateTimer > 0) c.mateTimer--;
            if (c.dry > 0) { c.signalling = false; return; }                   // stranded: nothing but flopping
            if (c.outv[PondBrain.OBite] > 0 && c.biteTimer == 0) Bite(c);
            if (c.outv[PondBrain.OMate] > 0 && c.mateTimer == 0) TryMate(c);
        }

        /// <summary>Eggs of its own kind (by look, as live kin are spared) are not food: no creature eats its own
        /// clutch or its neighbours'. -pondeggKin 0 turns it off (then only its own clutch is spared).</summary>
        bool SparesEgg(Creature c, Meat m) => m.parentA == c.id || m.parentB == c.id
                                              || (cfg.eggKin > 0 && PondGenome.LookAlike(c.gen, m.child) >= 0.7f);
        float Reach(Creature c) => 0.35f * c.len + 0.012f;
        /// <summary>How close the mouth must be to a leaf's blade middle to bite it: half the blade as drawn (it shrinks
        /// as it is eaten) and a little lip, so a bite lands on the blade, not on the stem it hangs from.</summary>
        float LeafReach(Creature c, Leaf l) => cfg.leafReachLen * c.len + cfg.leafReachLip + 0.5f * l.size * (0.35f + 0.65f * l.full);

        /// <summary>Carry each leaf's blade with the current (the view draws it there too): PondLSystems.Sway, with the
        /// per-leaf parts (how far up its plant it is) worked out once and the per-plant sines once a tick.</summary>
        void SwayLeaves()
        {
            float t = tick * cfg.dt;
            var cur = PondLSystems.Current(t);
            foreach (var p in plants)
            {
                float ph = PondLSystems.Phase(p);
                float A = t * 0.8f + ph, B = t * 0.53f + ph * 1.7f + 2.0f;
                float sA = MathF.Sin(A), cA = MathF.Cos(A), sB = MathF.Sin(B), cB = MathF.Cos(B);
                float C = t * PondLSystems.SurgeW + ph * 0.35f, D = t * PondLSystems.FlutterW + ph * 2.3f;
                float sC = MathF.Sin(C), cC = MathF.Cos(C), sD = MathF.Sin(D), cD = MathF.Cos(D);
                foreach (var l in p.leaves)
                {
                    if (l.swayK2H < 0)
                    {
                        float k = Math.Clamp((l.mid.y - p.root.y) / MathF.Max(p.height, 1e-3f), 0f, 1f);
                        l.swayK2H = k * k * p.height;
                        l.swayS1 = MathF.Sin(k * 1.6f); l.swayC1 = MathF.Cos(k * 1.6f);
                        l.swayS2 = MathF.Sin(k * 1.1f); l.swayC2 = MathF.Cos(k * 1.1f);
                        l.swayK3H = k * k * k * p.height;
                        l.swayS3 = MathF.Sin(k * 1.5f); l.swayC3 = MathF.Cos(k * 1.5f);
                        l.swayS4 = MathF.Sin(k * 4.2f); l.swayC4 = MathF.Cos(k * 4.2f);
                    }
                    // sin(A - 1.6k), sin(B - 1.1k) by the difference formula
                    float s1 = sA * l.swayC1 - cA * l.swayS1, s2 = sB * l.swayC2 - cB * l.swayS2;
                    float a = 0.12f * l.swayK2H, kk = l.swayK2H;
                    float s3 = sC * l.swayC3 - cC * l.swayS3, s4 = sD * l.swayC4 - cD * l.swayS4;
                    float a3 = PondLSystems.SurgeA * kk, a4 = PondLSystems.FlutterA * l.swayK3H;
                    l.at = new V3(l.mid.x + s1 * a + cur.x * kk + 0.8f * s3 * a3 - 0.6f * s4 * a4, l.mid.y + cur.y * kk,
                                  l.mid.z + s2 * 0.7f * a + cur.z * kk + 0.6f * s3 * a3 + 0.8f * s4 * a4);
                    if (tideOn) l.at = l.at + PondLSystems.Tide(l.mid.y - p.root.y, ph, p.height, p.root.y, world.water);   // folded by the tide
                }
            }
        }

        /// <summary>How much of a hunter's jaw it has (0..1): meat gain over PondConfig.jawFull. Scales bite damage and
        /// the largest prey it takes, so a slightly meat-leaning grazer already gains a little (hatchlings) from it.</summary>
        float Jaw(Creature c) => Math.Clamp(c.gen.MeatGain / cfg.jawFull, 0f, 1f);
        bool CanTake(Creature c, Creature o) => o.mass <= cfg.preyMaxRatio * Jaw(c) * c.mass;

        void Bite(Creature c)
        {
            var mouth = c.Mouth; float reach = Reach(c);
            float bite = cfg.biteSize * c.m23;
            float pg = c.gen.PlantGain, mg = c.gen.MeatGain;
            bool hungry = c.energy < 0.95f * c.maxE;
            // the best thing in reach: a leaf, meat, or (meat eaters only) a smaller stranger
            Leaf bl = null; float blv = 0;
            Meat bm = null; float bmv = 0, bmg = 0;
            Creature bo = null; float bov = 0;
            int gr = 1, ci = Math.Clamp((int)(mouth.x / Cell), 0, GN - 1), cj = Math.Clamp((int)(mouth.z / Cell), 0, GN - 1);
            for (int j = Math.Max(0, cj - gr); j <= Math.Min(GN - 1, cj + gr); j++)
                for (int i = Math.Max(0, ci - gr); i <= Math.Min(GN - 1, ci + gr); i++)
                {
                    int cell = j * GN + i;
                    if (hungry && pg > cfg.plantMinGain)
                        for (int k = lHead[cell]; k >= 0; k = lNext[k])
                        {
                            var l = leaves[k];
                            if (l.full < 0.02f || (l.at - mouth).Len > LeafReach(c, l)) continue;   // the mouth on the blade, not the stem
                            float v = pg * MathF.Min(bite, l.full * l.Energy(cfg));
                            if (v > blv) { blv = v; bl = l; }
                        }
                    if (hungry)
                        for (int k = mHead[cell]; k >= 0; k = mNext[k])
                        {
                            var m = meat[k];
                            if (m.dead || (m.pos - mouth).Len > reach + 0.5f * m.size) continue;
                            // plankton: any gut gets it; eggs: not its own kind's; a carcass needs a meat gut
                            float gain = m.plankton ? MathF.Max(pg, mg) : mg;
                            if (gain <= 0.02f || (m.egg ? SparesEgg(c, m) : !m.plankton && mg < cfg.carrionMinMeat)) continue;
                            float v = gain * MathF.Min(bite * 1.5f, m.energy);
                            if (v > bmv) { bmv = v; bm = m; bmg = gain; }
                        }
                    if (mg >= cfg.attackMinMeat && (c.player || c.energy < cfg.huntSated * c.maxE))
                        for (int k = cHead[cell]; k >= 0; k = cNext[k])
                        {
                            var o = creatures[k];
                            if (o == c || o.dead || !CanTake(c, o)) continue;
                            if ((o.pos - mouth).Len > reach + 0.4f * o.len) continue;
                            if (PondGenome.LookAlike(c.gen, o.gen) >= 0.7f) continue;      // kin by look are spared
                            float v = mg * bite;
                            if (v > bov) { bov = v; bo = o; }
                        }
                }
            if (bl == null && bm == null && bo == null) return;
            c.biteTimer = (int)cfg.biteEvery; c.lastBite = tick;
            if (bo != null && bov >= blv && bov >= bmv) { Attack(c, bo); return; }
            if (bm != null && bmv >= blv) { EatMeat(c, bm, bite * 1.5f, bmg); return; }
            EatLeaf(c, bl, bite, pg);
        }

        void EatLeaf(Creature c, Leaf l, float bite, float pg)
        {
            // it latches on: the mouth pulled most of the way to the blade, so the bite lands on the leaf, not the stem
            // beside it (the view eases the creature there)
            var pull = (l.at - c.Mouth) * 0.7f;
            if (world.FloorY(c.pos.x + pull.x, c.pos.z + pull.z) < c.pos.y + pull.y - 0.005f) { c.pos = c.pos + pull; c.pulled = c.pulled + pull; }
            float E = l.Energy(cfg);
            float take = MathF.Min(bite, l.full * E);
            float frac = take / E;                         // share of a full leaf eaten
            l.full -= frac;
            float absorb = 0.4f + 0.6f * pg;               // nutrients come through even a poor plant gut, partly
            eEaten += MathF.Min(c.maxE - c.energy, take * pg);
            if (c.gen.MeatGain >= cfg.attackMinMeat) hLeaf += take * pg;
            if (c.player) game?.AteLeaf(MathF.Min(c.maxE - c.energy, take * pg));
            c.energy = MathF.Min(c.maxE, c.energy + take * pg);
            c.ret = MathF.Min(cfg.retCap * c.mass, c.ret + frac * l.ret * l.Size2 * absorb);
            c.ca = MathF.Min(cfg.caCap * c.mass, c.ca + frac * cfg.leafCalcium * world.sedCa[l.plant.sed] * l.Size2 * absorb);
        }

        void EatMeat(Creature c, Meat m, float bite, float mg)
        {
            float take = MathF.Min(bite, m.energy);
            float share = take / MathF.Max(m.energy, 1e-6f);
            float absorb = 0.4f + 0.6f * mg;
            eEaten += MathF.Min(c.maxE - c.energy, take * mg);
            if (m.plankton) { }
            else if (mg >= cfg.attackMinMeat) { if (m.egg) hEgg += take * mg; else if (m.killer == c.id) hOwnCarrion += take * mg; else hCarrion += take * mg; }
            else { if (m.egg) oEgg += take; else oCarrion += take; }
            if (c.player) game?.AteMeat(MathF.Min(c.maxE - c.energy, take * mg), m.egg, m.plankton);
            c.energy = MathF.Min(c.maxE, c.energy + take * mg);
            float r = m.ret * share, a = m.ca * share, k = m.cr * share;
            m.ret -= r; m.ca -= a; m.cr -= k; m.energy -= take;
            c.ret = MathF.Min(cfg.retCap * c.mass, c.ret + r * absorb);
            c.ca = MathF.Min(cfg.caCap * c.mass, c.ca + a * absorb);
            c.cr = MathF.Min(cfg.crCap * c.mass, c.cr + k * absorb);
            if (m.energy < 0.02f) { m.dead = true; if (m.egg) eggsEaten++; }
        }

        void Attack(Creature c, Creature o)
        {
            attacks++;
            // it latches on (as a grazer onto a leaf): the jaw stays in the prey, so the next bites land too and a hunt
            // can end in a kill instead of a string of nips the prey heals from
            var pull = (o.pos - c.Mouth) * cfg.preyLatch;
            if (world.FloorY(c.pos.x + pull.x, c.pos.z + pull.z) < c.pos.y + pull.y - 0.005f) { c.pos = c.pos + pull; c.pulled = c.pulled + pull; }
            o.vel = o.vel * 0.5f;                                                      // held: it can't simply swim off
            float dmg = cfg.biteDamage * Jaw(c) * c.m23 * (1 + cfg.spikeDamage * c.gen[PondGenome.Spikes] * c.spikeFn) * Through(o);
            dmg = MathF.Min(dmg, o.health);
            attackFrac += dmg / MathF.Max(1e-4f, o.maxH); if (c.lastPrey == o.id && tick - c.lastPreyTick < 30) attackRepeat++; c.lastPrey = o.id; c.lastPreyTick = tick;
            o.health -= dmg; o.hurt = 1;
            hFlesh += dmg * 2f * c.gen.MeatGain;
            if (c.player) game?.AteMeat(MathF.Min(c.maxE - c.energy, dmg * 2f * c.gen.MeatGain), false, false);
            c.energy = MathF.Min(c.maxE, c.energy + dmg * 2f * c.gen.MeatGain);     // the flesh torn off
            c.health -= cfg.thorns * o.gen[PondGenome.Spikes] * o.spikeFn * cfg.biteDamage * c.m23 * Through(c);   // thorns back
            if (cfg.startle > 0 && !o.player && o.health > 0 && TryDash(o))
            {   // startled: it bursts away from the biter (the latch breaks if it's fast enough)
                var away = o.pos - c.pos;
                o.yaw = MathF.Atan2(away.x, away.z);
            }
            if (o.health <= 0)
            {
                Die(o, DeathCause.Killed); kills++;
                if (c.player) game?.Killed(o);
                // the kill is the hunter's: it swallows a share of the body there and then, before anything else finds it
                var body = meat[meat.Count - 1]; body.killer = c.id;
                float gulp = cfg.killGulp * body.energy, before = c.energy;
                if (gulp > 0) EatMeat(c, body, gulp, c.gen.MeatGain);
                hKill += c.energy - before;
            }
            if (c.health <= 0) Die(c, DeathCause.Killed);
        }

        bool Ready(Creature c) => !c.player && !c.visitor && c.Mature(cfg) && c.mateTimer == 0 && c.energy > cfg.mateEnergy * c.baseE   // a gorger's surplus is spare, not a higher bar
                                  && c.RetFill(cfg) > cfg.mateNutrient && c.CaFill(cfg) > cfg.mateNutrient && c.CrFill(cfg) > cfg.mateNutrient;

        void TryMate(Creature c)
        {
            if (!Ready(c)) return;
            Creature best = null; float bestAp = -1f;
            int ci = Math.Clamp((int)(c.pos.x / Cell), 0, GN - 1), cj = Math.Clamp((int)(c.pos.z / Cell), 0, GN - 1);
            for (int j = Math.Max(0, cj - 1); j <= Math.Min(GN - 1, cj + 1); j++)
                for (int i = Math.Max(0, ci - 1); i <= Math.Min(GN - 1, ci + 1); i++)
                    for (int k = cHead[j * GN + i]; k >= 0; k = cNext[k])
                    {
                        var o = creatures[k];
                        if (o == c || o.dead || o.male == c.male || o.outv[PondBrain.OMate] <= 0 || !Ready(o)) continue;
                        if ((o.pos - c.pos).Len > cfg.mateReach * (c.len + o.len) + 0.01f) continue;
                        if (c.male) { best = o; break; }                         // a male takes the first female in reach...
                        float ap = o.gen.Appeal;                                 // ...a female the most striking male
                        if (best == null || ap > bestAp) { best = o; bestAp = ap; }
                    }
            if (best == null) return;
            var male = c.male ? c : best; var female = c.male ? best : c;
            if (rng.Random() >= 1f - cfg.mateChoice * (1f - male.gen.Appeal))
            {   // she turns him down: both wait a little before courting again
                male.mateTimer = female.mateTimer = cfg.mateCooldown / 8; rejections++;
                return;
            }
            Mate(female, male);
        }

        void Mate(Creature a, Creature b)
        {
            a.mateTimer = b.mateTimer = cfg.mateCooldown;
            a.lastMate = b.lastMate = tick;
            float dist = PondGenome.Distance(a.gen, b.gen);
            float fert = PondGenome.Fertility(dist, cfg.mateCap);
            if (rng.Random() >= fert) { mateFails++; return; }     // too far apart: no viable clutch
            matings++;
            float ea = cfg.mateInvest * a.baseE, eb = cfg.mateInvest * b.baseE;
            a.energy -= ea; b.energy -= eb; eBreed += ea + eb;
            float ra = 0.2f * a.ret, rb = 0.2f * b.ret; a.ret -= ra; b.ret -= rb;           // yolk carries retinol
            float clutchG = 0.5f * (a.gen[PondGenome.Clutch] + b.gen[PondGenome.Clutch]);
            int n = (int)MathF.Round(cfg.minClutch + (cfg.maxClutch - cfg.minClutch) * clutchG);
            n = Math.Max(1, n);
            float eggE = (ea + eb) / n, eggR = (ra + rb) / n;
            var mid = (a.pos + b.pos) * 0.5f;
            for (int e = 0; e < n; e++)
            {
                var child = PondGenome.Cross(a.gen, b.gen, rng, cfg);
                var at = mid + new V3((float)rng.Normal(0, 0.012), (float)rng.Normal(0, 0.006), (float)rng.Normal(0, 0.012));
                float adultMass = AdultMass(child);
                float g0 = Math.Clamp(eggE / (cfg.storeK * adultMass) * 3f, cfg.hatchMinGrown, cfg.hatchMaxGrown);
                meat.Add(new Meat { id = nextMeat++, pos = at, energy = eggE, energy0 = eggE, ret = eggR, egg = true,
                                    size = 0.004f + 0.006f * MathF.Min(1, eggE / 3f), hatchAt = tick + cfg.hatchTicks, child = child,
                                    species = a.species, generation = Math.Max(a.generation, b.generation) + 1, parentA = a.id, parentB = b.id,
                                    childGrown = g0, hue = child[PondGenome.Hue] });
            }
            a.kids += n; b.kids += n;
        }

        float AdultMass(PondGenome g) { float r = (cfg.minLen + (cfg.maxLen - cfg.minLen) * g[PondGenome.Size]) / 0.05f; return r * r * r; }

        // ------------------------------------------------------------------ living costs, growth, death

        float Fn(float fill) => cfg.minFunction + (1 - cfg.minFunction) * MathF.Min(1, fill / cfg.deficient);

        void Live(Creature c)
        {
            if (c.dead) return;
            var g = c.gen;
            float parts = g[PondGenome.Tail] + g[PondGenome.Fins] + g[PondGenome.Eyes] + g[PondGenome.Spikes] + g[PondGenome.Armor];
            float spd = c.speed / 0.1f;
            float b = cfg.basal * c.m75, pc = cfg.partCost * c.m75 * parts, mc = cfg.moveCost * c.mass * spd * spd;
            c.energy -= b + pc + mc;
            eBasal += b; eParts += pc; eMove += mc;
            // nutrient upkeep: each part draws its own store
            c.ret = MathF.Max(0, c.ret - cfg.eyeUpkeep * c.m75 * g[PondGenome.Eyes]);
            c.ca = MathF.Max(0, c.ca - cfg.spikeUpkeep * c.m75 * g[PondGenome.Spikes] - cfg.armorUpkeep * c.m75 * g[PondGenome.Armor]);
            c.cr = MathF.Max(0, c.cr - cfg.muscleUpkeep * c.m75 * (g[PondGenome.Tail] + g[PondGenome.Fins]));
            // creatine can be made, at a poor rate, from energy
            if (c.cr < 0.5f * cfg.crCap * c.mass && c.energy > 0.25f * c.maxE)
            {
                float make = cfg.crSynth * c.mass;
                c.cr += make; c.energy -= make * cfg.crSynthCost; eSynth += make * cfg.crSynthCost;
            }
            // calcium dissolved in a seep's plume, taken up through the gills
            float plume = world.Plume(c.pos);
            if (plume > 0) c.ca = MathF.Min(cfg.caCap * c.mass, c.ca + plume * cfg.plumeUptake * c.m75);
            c.eyeFn = Fn(c.RetFill(cfg)); c.spikeFn = Fn(c.CaFill(cfg)); c.muscleFn = Fn(c.CrFill(cfg));
            // healing
            if (c.health < c.maxH && c.energy > c.maxE / 3)
            {
                float h = MathF.Min(cfg.heal * c.maxH, c.maxH - c.health);
                c.health += h; c.energy -= h * 0.5f; eHeal += h * 0.5f;
            }
            c.hurt *= 0.95f;
            // growing up
            if (c.grown < 1 && c.energy > 0.4f * c.maxE)
            {
                float dg = MathF.Min(cfg.growRate, 1 - c.grown);
                c.energy -= dg * cfg.growCost * c.AdultMass(cfg); eGrow += dg * cfg.growCost * c.AdultMass(cfg);
                float oldMass = c.mass;
                c.grown += dg;
                c.Refresh(cfg);
                float k = c.mass / oldMass;                 // stores and health grow with the body, not refill
                c.health *= k;
            }
            if (c.energy <= 0) Die(c, DeathCause.Starved);
            else if (c.dry > cfg.strandTicks && !(c.player && game != null)) Die(c, DeathCause.Stranded);   // the player's breath is PondGame's
            else if (tick - c.born > c.lifespan) Die(c, DeathCause.Old);
        }

        void Die(Creature c, DeathCause why)
        {
            if (c.dead) return;
            c.dead = true; c.cause = why;
            deaths[(int)why]++;
            var g = c.gen;
            // everything it carried goes into the carcass: meat, stored nutrients, creatine in its muscle, calcium in its spikes
            float e = cfg.meatPerMass * c.mass + 0.5f * MathF.Max(0, c.energy);
            meat.Add(new Meat { id = nextMeat++, pos = c.pos, energy = e, energy0 = e, size = c.len, hue = g[PondGenome.Hue],
                                ret = c.ret, ca = c.ca + cfg.spikeCalcium * c.mass * g[PondGenome.Spikes] + cfg.armorCalcium * c.mass * g[PondGenome.Armor],
                                cr = c.cr + cfg.meatCreatine * c.mass * (g[PondGenome.Tail] + g[PondGenome.Fins]), species = c.species });
        }

        // ------------------------------------------------------------------ meat: sinking, rotting, hatching

        void Meats()
        {
            int n = meat.Count;
            for (int i = 0; i < n; i++)
            {
                var m = meat[i];
                if (m.dead) continue;
                if (m.plankton) { DriftPlankton(m); continue; }
                if (!m.onFloor)
                {
                    m.pos.y -= cfg.meatSink * cfg.dt;
                    float fy = world.FloorY(m.pos.x, m.pos.z) + 0.5f * m.size;
                    if (m.pos.y <= fy) { m.pos.y = fy; m.onFloor = true; }
                }
                if (m.egg)
                {
                    if (tideOn && m.pos.y > world.water) { if (++m.dry > cfg.strandTicks) { m.dead = true; continue; } }   // left on the sand: it dries out
                    if (tick >= m.hatchAt) Hatch(m);
                    continue;
                }
                // rot: a share goes into the sediment under it (fertility from flesh, calcium from spikes and bone)
                float d = cfg.decay;
                int s = world.SedIndex(m.pos.x, m.pos.z);
                world.sedN[s] = MathF.Min(3f, world.sedN[s] + m.energy * d * 0.05f);
                world.sedCa[s] = MathF.Min(3f, world.sedCa[s] + m.ca * d * 0.5f);
                rotted += m.energy * d;
                m.energy -= m.energy * d; m.ca -= m.ca * d; m.cr -= m.cr * d; m.ret -= m.ret * d * 2f;   // retinol breaks down faster
                if (m.energy < 0.15f * m.energy0 || m.energy < 0.05f)
                {
                    rotted += m.energy;
                    world.sedN[s] = MathF.Min(3f, world.sedN[s] + m.energy * 0.05f);
                    world.sedCa[s] = MathF.Min(3f, world.sedCa[s] + m.ca * 0.5f);
                    m.dead = true;
                }
            }
        }

        void Hatch(Meat m)
        {
            m.dead = true;
            if (creatures.Count >= cfg.maxCreatures) return;
            var c = NewCreature(m.child, m.pos + new V3(0, 0.01f, 0), m.childGrown, m.generation, m.parentA, m.parentB);
            c.species = m.species;
            c.energy = MathF.Min(c.maxE, m.energy * 0.9f);
            c.ret = MathF.Min(cfg.retCap * c.mass, m.ret + 0.3f * cfg.retCap * c.mass);
            c.mateTimer = cfg.mateCooldown;
            births++; totalBirths++;
        }

        // ------------------------------------------------------------------ plants

        void Plants()
        {
            for (int pi = 0; pi < plants.Count; pi++)
            {
                var p = plants[pi];
                if (p.dead) continue;
                float fert = Math.Clamp(world.sedN[p.sed] / cfg.sedimentN, 0, 1.6f);
                float used = 0;
                foreach (var l in p.leaves)
                {
                    if (tideOn && l.at.y > world.water) { l.full = MathF.Max(0, l.full - cfg.leafDry); continue; }   // out of the water: it wilts
                    if (l.full >= 1) continue;
                    float light = world.LightAt(sun, l.pos.y);
                    float g = cfg.leafGrow * light * fert * (1.1f - 0.5f * l.full);
                    g = MathF.Min(g, 1 - l.full);
                    l.full += g; used += g * l.Size2;
                }
                world.sedN[p.sed] = MathF.Max(0, world.sedN[p.sed] - used * cfg.plantDrawN);
                float mean = p.MeanFull;
                p.starved = mean < 0.05f ? p.starved + 1 : 0;
                if (p.starved > cfg.starveTicks || tick > p.deathTick)
                {
                    p.dead = true;
                    world.sedN[p.sed] = MathF.Min(3f, world.sedN[p.sed] + 0.1f);
                    continue;
                }
                if ((tick + p.id * 37) % cfg.spreadEvery == 0 && plants.Count < cfg.MaxPlants && rng.Random() < cfg.spreadChance * mean)
                {
                    float a = (float)rng.Uniform(0, Math.PI * 2), r = (float)rng.Uniform(0.12, cfg.spreadRange);
                    float x = p.root.x + r * MathF.Cos(a), z = p.root.z + r * MathF.Sin(a);
                    if (x > 0.2f && z > 0.2f && x < cfg.width - 0.2f && z < cfg.width - 0.2f && RootFree(x, z, 0.15f))
                        AddPlant(p.kind, x, z, 0.1f);
                }
            }
        }
    }
}
