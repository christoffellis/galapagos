using System.Collections.Generic;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: quests in two waves, each read off the sim (nothing is faked).
    ///   First steps (to the den and the creator): feed, drink, call your kind, have young, make a home, shape your kind.
    ///   Your den (the bloodline and the home): back an heir, grow a limb, a young born to your design, a step for your
    ///   niche (hunter: hunt together · scavenger: eat rotting meat · plant eater: warn your herd), a nesting ground,
    ///   become one of your young, a colony.
    ///   The hands (toward a tribe; a grasping limb comes first): a grasper in your line, pick up a stick or rock, strike
    ///   with it, carry food home, your kind eats from your stores, stores for the lean season, hands across your line
    ///   (half your living line), a settlement.
    /// Every quest counts whenever it happens (a wave-2 step done early is paid for at once); the HUD shows the first one
    /// not done, wave 1 before wave 2 (EvoReplayDirector.QuestCard). Rewards are design points on every limb
    /// (EvoLimbLevels.gift). They belong to the bloodline (heirs keep them).</summary>
    public sealed class EvoQuests
    {
        public sealed class Quest
        {
            public string key, title, how;
            public int wave, need = 1, have, reward;
            public bool done;
        }

        public static readonly string[] WaveNames = { "FIRST STEPS", "YOUR DEN", "THE HANDS", "THE TRIBE" };
        public readonly List<Quest> list = new List<Quest>();
        public readonly List<string> news = new List<string>();
        readonly Dictionary<string, Quest> byKey = new Dictionary<string, Quest>();

        // ---- tuning
        /// <summary>Energy taken from one carcass for it to count as a meal (an animal eaten).</summary>
        const double MealMin = 3.0;
        /// <summary>A carcass this old (ticks) has begun to rot (SimKernel ROT_START).</summary>
        const long RotAge = 300;
        const int Animals = 3, Fruit = 5, Answers = 2, PackBites = 3, RotMeals = 2;
        const int Strikes = 3, LineMin = 4;
        const double LoadHome = 3.0, KinAte = 5.0, LeanStock = 40.0;

        // ---- what's been counted
        int meals, fruit, rotMeals, lastSerial = -1;
        double lastMeat = -1, lastPack = -1, packBites;
        long lastCallT = -1;
        double lastHit = -1; int strikes;
        float lineAt;
        readonly Dictionary<long, double> fedAt = new Dictionary<long, double>();   // energy taken per carcass (born tick x NCAR + slot)
        readonly HashSet<long> counted = new HashSet<long>(), countedRot = new HashSet<long>();
        enum Niche { Plant, Hunter, Scavenger }
        Niche niche = (Niche)(-1);

        public EvoQuests()
        {
            // wave 1: to the den
            Add(0, "feed", "Eat", "", 1, 1);
            Add(0, "drink", "Drink", "Go to the water's edge: you drink on your own when thirsty", 1, 1);
            Add(0, "call", "Call your kind", $"Tap Q near your kind: {Answers} must answer", Answers, 1);
            Add(0, "young", "Have young", "Press B when you're well fed (beside a willing partner, you mate)", 1, 1);
            Add(0, "home", "Make a home", "Hold Q, standing still, on dry flat ground", 1, 2);
            Add(0, "den", "Shape your kind", "At your den, press K: reshape your body", 1, 0);
            // wave 2: the bloodline and the home
            Add(1, "back", "Back your heir", "Tab near your young to pick one out: it carries on your line if you die", 1, 1);
            Add(1, "limb", "Grow a limb", "Use your body (walk, bite, reach, dig): a limb levels up", 1, 1);
            Add(1, "design", "Remade", "Shape a limb at your den and close it (K): you live on in the new body", 1, 1);
            Add(1, "niche", "", "", 1, 1);
            Add(1, "nestground", "A nesting ground", "Breed at your den: 2 broods there", 1, 1);
            Add(1, "become", "Become your young", "Hold Tab on one of your grown young", 1, 1);
            Add(1, "colony", "A colony", "5 broods and 3 born at your den", 1, 3);
            // wave 3: the hands
            Add(2, "grasper", "A grasping hand", "Breed for it, or shape a limb's end into a hand at your den", 1, 1);
            Add(2, "pickup", "Pick up a stick or rock", "G beside one on the ground (only with a grasping limb)", 1, 1);
            Add(2, "strike", "Strike with it", "Bite while you hold a stick or rock: it hits harder", Strikes, 1);
            Add(2, "carryhome", "Carry food home", "F on fruit when you're full: you carry it to your den's stores", 1, 1);
            Add(2, "kineat", "Your kind eats from your stores", "When food is short, your kind eats what was stored at your den", 1, 1);
            Add(2, "stock", "Stores for the lean season", $"Fill your den's stores to {LeanStock:0}", 1, 1);
            Add(2, "handsline", "Hands across your line", $"Half of your living line has a grasping limb (at least {LineMin})", 1, 2);
            Add(2, "settlement", "A settlement", "10 broods, 8 born and 6 of your kind living at your den", 1, 3);
            // wave 4: the tribe (EvoTribes, TRIBAL.md)
            Add(3, "hearthq", "A hearth", "Know fire (hold a stick to flames), then hold Q near home and pick the hearth", 1, 1);
            Add(3, "larder", "A larder", "Carry food home, then hold Q near home and pick the larder", 1, 1);
            Add(3, "tribe", "Become a tribe", $"A hearth, a larder and {EvoTribes.TribePop} of your kind living at home", 1, 3);
            Add(3, "teach", "Teach fire", "Stand with a burning stick (or by your lit hearth) near your people: they learn by watching", 3, 2);
            Add(3, "order", "Lead them", "Hold V and give your tribe an order", 1, 1);
            Add(3, "meet", "Meet the neighbours", "Find another tribe's home", 1, 1);
            Add(3, "lean", "Through the lean season", $"Come out of a lean season with {EvoTribes.TribePop} of your people alive", 1, 3);
            Describe(Niche.Plant);
        }

        /// <summary>Count toward a quest (done once `have` reaches its need).</summary>
        public void Count(string key, int have, EvoLimbLevels levels) { if (byKey.TryGetValue(key, out var q) && have > q.have) Progress(key, have, levels); }

        void Add(int wave, string key, string title, string how, int need, int reward)
        {
            var q = new Quest { wave = wave, key = key, title = title, how = how, need = need, reward = reward };
            list.Add(q); byKey[key] = q;
        }

        /// <summary>The first quest not yet done, wave 1 first (null: all done).</summary>
        public Quest Current { get { foreach (var q in list) if (!q.done) return q; return null; } }
        /// <summary>How many quests of a wave there are, and how many are done.</summary>
        public int WaveCount(int w) { int n = 0; foreach (var q in list) if (q.wave == w) n++; return n; }
        public int WaveDone(int w) { int n = 0; foreach (var q in list) if (q.wave == w && q.done) n++; return n; }

        /// <summary>The steps that fit the body: what a meat eater (hunter or scavenger) or a plant eater does.</summary>
        void Describe(Niche n)
        {
            if (n == niche) return;
            niche = n;
            var q = byKey["feed"];
            if (!q.done)
            {
                if (n != Niche.Plant) { q.title = $"Eat {Animals} animals"; q.how = "Feed at a carcass: your own kill (Space to bite) or one you find"; q.need = Animals; q.have = System.Math.Min(meals, Animals); }
                else { q.title = $"Eat {Fruit} fruit"; q.how = "F beside a plant with fruit"; q.need = Fruit; q.have = System.Math.Min(fruit, Fruit); }
            }
            q = byKey["niche"];
            if (!q.done)
            {
                if (n == Niche.Hunter) { q.title = "Hunt together"; q.how = "Bite prey while your kind is biting it too"; q.need = PackBites; q.have = System.Math.Min((int)packBites, PackBites); }
                else if (n == Niche.Scavenger) { q.title = "Follow the scent"; q.how = "Eat from carcasses that have begun to rot: no one else wants them"; q.need = RotMeals; q.have = System.Math.Min(rotMeals, RotMeals); }
                else { q.title = "Warn your herd"; q.how = "X when a stranger comes close, with 3 of your kind near"; q.need = 1; q.have = 0; }
            }
        }

        /// <summary>Set progress (done once it reaches need); a quest done pays its reward into the limbs' gift.</summary>
        void Progress(string key, int have, EvoLimbLevels levels)
        {
            var q = byKey[key];
            if (q.done) return;
            q.have = System.Math.Min(have, q.need);
            if (q.have < q.need) return;
            q.done = true;
            if (q.reward > 0) levels.gift += q.reward;
            string pts = q.reward > 0 ? $"  ·  +{q.reward} design point{(q.reward > 1 ? "s" : "")} on every limb" : "";
            news.Add($"Done · {q.title}{pts}");
            var next = Current;
            if (next == null) news.Add("Every quest done: your kind has settled. Each limb still levels up as you use it");
            else if (next.wave > q.wave && WaveDone(q.wave) == WaveCount(q.wave))
                news.Add($"{WaveNames[q.wave]} done · now {WaveNames[next.wave]}: {next.title}");
            else if (next.wave == q.wave) news.Add($"Next · {next.title}: {next.how}");
        }

        public void Done(string key, EvoLimbLevels levels) => Progress(key, int.MaxValue, levels);

        /// <summary>Has this quest been done (false for a key there isn't)?</summary>
        public bool IsDone(string key) => byKey.TryGetValue(key, out var q) && q.done;

        /// <summary>A rally call: n of your kind answered.</summary>
        public void Answered(int n, EvoLimbLevels levels) { if (n > byKey["call"].have) Progress("call", n, levels); }

        /// <summary>A few times a second, while you're alive in the sim.</summary>
        public void Update(SimRun run, int slot, int eatSerial, EvoJournal journal, EvoLimbLevels levels, EvoLineage line, bool holding)
        {
            ref var k = ref run.k;
            int gi = slot * SimKernel.NG;
            bool meat = k.genes[gi + 7] > 0.5;
            Describe(!meat ? Niche.Plant : k.genes[gi + SimTables.G_CARRION] >= 0.5 ? Niche.Scavenger : Niche.Hunter);

            // fruit: each new fruit bout (F) is one
            if (lastSerial >= 0 && eatSerial > lastSerial) fruit += eatSerial - lastSerial;
            lastSerial = eatSerial;

            if (k.ctrlUse.IsCreated)
            {
                // animals: energy from carcasses (the sim counts it for the player only) goes to the carcass beside you;
                // one that has given you MealMin is an animal eaten (and a rotting one, for scavengers)
                double now = k.ctrlUse[SimKernel.CU_MEAT];
                double d = lastMeat < 0 ? 0 : now - lastMeat;
                lastMeat = now;
                if (d > 1e-6)
                {
                    long key = NearestCarcass(ref k, slot, out long born);
                    if (key >= 0)
                    {
                        fedAt.TryGetValue(key, out double got);
                        got += d; fedAt[key] = got;
                        if (got >= MealMin && counted.Add(key)) meals++;
                        if (got >= MealMin && run.tick - born >= RotAge && countedRot.Add(key)) rotMeals++;
                    }
                }
                // bites on prey your kind was biting in the same tick
                double pk = k.ctrlUse[SimKernel.CU_PACK];
                if (lastPack >= 0 && pk > lastPack) packBites += pk - lastPack;
                lastPack = pk;
                // strikes: hits landed while holding a stick or rock
                double hit = k.ctrlUse[SimKernel.CU_HIT];
                if (lastHit >= 0 && hit > lastHit + 1e-6 && holding) Progress("strike", ++strikes, levels);
                lastHit = hit;
                if (k.ctrlUse[SimKernel.CU_STORE] >= LoadHome) Done("carryhome", levels);
            }
            Progress("feed", niche != Niche.Plant ? meals : fruit, levels);

            long act = k.act[slot];
            if ((act & 255) > 0 && ((act >> 8) & 7) == 3) Done("drink", levels);
            if (k.preg[slot] > 0 || k.nestOf[slot] >= 0) Done("young", levels);
            if (journal.current != null && k.homeOn) Done("home", levels);

            for (int c = 0; c < LimbChains.MAXC; c++) if (levels.Level(c) >= 1) { Done("limb", levels); break; }
            int stage = 0;
            foreach (var h in journal.homes) stage = System.Math.Max(stage, h.stage);
            if (stage >= 1) Done("nestground", levels);
            if (stage >= 2) Done("colony", levels);
            if (stage >= 3) Done("settlement", levels);

            // the den's stores: what's in them, and what your kind has eaten from them
            if (journal.current != null && k.homeOn && k.storeFood.IsCreated)
            {
                var h = journal.current;
                double food = 0, ate = 0;
                for (int s = 0; s < SimKernel.NSTORE; s++)
                {
                    if (k.storeFood[s] <= 0 && k.storeEaten[s] <= 0) continue;
                    if (SimPlanet.Dist3(k.storePos[s * 3], k.storePos[s * 3 + 1], k.storePos[s * 3 + 2], h.x, h.y, h.z) > EvoJournal.HomeRadius) continue;
                    food += k.storeFood[s]; ate += k.storeEaten[s];
                }
                if (ate >= KinAte) Done("kineat", levels);
                if (food >= LeanStock) Done("stock", levels);
            }

            // hands: in your line, now and then (it measures every limb of everyone in it)
            if (UnityEngine.Time.realtimeSinceStartup >= lineAt)
            {
                lineAt = UnityEngine.Time.realtimeSinceStartup + 2f;
                int n = 0, hands = 0;
                for (int i = 0; i < SimKernel.MAXN; i++)
                {
                    if (!k.alive[i] || !line.InLine((int)k.ids[i])) continue;
                    n++;
                    if (EvoPossession.GraspLimb(k, i) >= 0) hands++;
                }
                if (hands > 0) Done("grasper", levels);
                if (n >= LineMin && hands * 2 >= n) Done("handsline", levels);
            }

            // the niche step
            if (niche == Niche.Hunter) Progress("niche", (int)packBites, levels);
            else if (niche == Niche.Scavenger) Progress("niche", rotMeals, levels);
            else
            {   // a real alarm (fleeing a stranger close by, SimKernel callOk) with 3 of your kind near to hear it
                long ct = k.callT[slot];
                if (ct != lastCallT)
                {
                    if (lastCallT >= 0 && k.callOk[slot] && k.soc[slot * SimKernel.NSOC + 6] >= 3) Done("niche", levels);
                    lastCallT = ct;
                }
            }
        }

        static long NearestCarcass(ref SimKernel k, int slot, out long born)
        {
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            double reach = k.stats[slot * SimKernel.NS + 4] + 3.0, best = reach * reach;
            int bi = -1;
            for (int c = 0; c < SimKernel.NCAR; c++)
            {
                if (k.cmeat[c] <= 0.0 && k.cborn[c] == 0) continue;
                double dx = k.cpos[c * 3] - px, dy = k.cpos[c * 3 + 1] - py, dz = k.cpos[c * 3 + 2] - pz;
                double d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < best) { best = d2; bi = c; }
            }
            born = bi < 0 ? 0 : k.cborn[bi];
            return bi < 0 ? -1 : k.cborn[bi] * SimKernel.NCAR + bi;
        }
    }
}
