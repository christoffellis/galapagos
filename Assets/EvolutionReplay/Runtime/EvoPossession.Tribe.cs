using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play, the tribal stage (TRIBAL.md, EvoTribes): becoming a tribe, orders (hold V), fire passed on by
    /// watching (and lost with the last who knows it), meeting the neighbours, and the lean season.</summary>
    public sealed partial class EvoPossession
    {
        public readonly EvoTribes tribes = new EvoTribes();

        // ------------------------------------------------------------ orders: hold V (once you're a tribe)
        bool orderOpen; float orderClosedAt = -100f, vHeld = -1f;
        public int orderHover = -1, orderClick = -1;
        public bool OrderMenuOpen => orderOpen;
        public static readonly EvoIcons.Icon[] OrderIcons = { EvoIcons.Icon.OrderFree, EvoIcons.Icon.OrderFollow, EvoIcons.Icon.OrderGather, EvoIcons.Icon.OrderGuard, EvoIcons.Icon.OrderRaid };
        public readonly string[] orderLock = new string[5];
        EvoTribes.Tribe raidPick;                    // whom the Raid order would go for just now
        bool OrderBlocksMouse => orderOpen || Time.realtimeSinceStartup - orderClosedAt < 0.4f;

        void OrderKey(SimRun run, Keyboard kb)
        {
            if (kb.vKey.wasPressedThisFrame)
            {
                if (!tribes.PlayerTribe) { notice = "Your kind isn't a tribe yet: " + ((guest ? TribeNeeds : EvoTribes.TribeReady(this, run, Living)) ?? "almost"); return; }
                vHeld = 0f; orderOpen = true; orderHover = -1; orderClick = -1;
            }
            if (!orderOpen) return;
            RaidChoice(run);
            int pick = orderClick; orderClick = -1;
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) pick = 0;
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) pick = 1;
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) pick = 2;
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) pick = 3;
            else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) pick = 4;
            if (!kb.vKey.isPressed && pick < 0) pick = orderHover;
            if (pick < 0 && kb.vKey.isPressed) return;
            orderOpen = false; orderClosedAt = Time.realtimeSinceStartup;
            if (pick < 0) { notice = "No order given"; return; }
            if (orderLock[pick] != null) { notice = orderLock[pick]; return; }
            GiveOrder(run, pick);
        }

        /// <summary>Whom a raid would go for: the camp you're looking at, or the nearest; and why it can't be ordered.</summary>
        void RaidChoice(SimRun run)
        {
            ref var k = ref run.k; raidPick = null;
            var me = EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2])); var up = me.normalized;
            var cam = Camera.main; var look = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, up) : Vector3.zero;
            double best = double.MaxValue, far = 0; int fit;
            lock (tribes.sync)
            {
                foreach (var t in tribes.tribes)
                {
                    if (t.pop == 0) continue;
                    double d = SimPlanet.Dist3(k.pos[slot * 3], k.pos[slot * 3 + 1], k.pos[slot * 3 + 2], t.hx, t.hy, t.hz);
                    if (d > EvoTribes.GrudgeR) continue;
                    var to = Vector3.ProjectOnPlane(EvoPlanet.ToUnity(new Vector3((float)t.hx, (float)t.hy, (float)t.hz)) - me, up);
                    float ang = look.sqrMagnitude > 1e-4f ? Vector3.Angle(look, to) : 180f;
                    double score = ang < 25f ? ang : 1000.0 + d;            // one in view before any other
                    if (score < best) { best = score; raidPick = t; far = d; }
                }
                fit = EvoTribes.YourParty(k, out _, out _, out _);
            }
            EvoTribes.OrderAbout[SimKernel.ORDER_RAID] = raidPick != null ? $"the {raidPick.name}, {raidPick.pop} people, {far:0} m  ·  {fit} go" : "";
            orderLock[SimKernel.ORDER_RAID] = raidPick == null ? "No neighbours near enough" : fit < EvoTribes.RaidFewest ? $"Too few fit to fight: {fit} of {EvoTribes.RaidFewest}" : null;
        }

        void GiveOrder(SimRun run, int o)
        {
            if (guest) { AskHost(Ask.Order, o, o == SimKernel.ORDER_RAID && raidPick != null ? raidPick.slot : 0); return; }
            ref var k = ref run.k; orderBy = acting;
            if (o == SimKernel.ORDER_RAID)
            {
                if (raidPick == null) return;
                tribes.StartRaid(ref k, raidPick, run.tick);
                quests.Done("order", levels);
                notice = $"Raid on the {raidPick.name}: your fighters gather at the fire. Lead the way, or they go without you";
                return;
            }
            tribes.SetOrder(ref k, o, k.pos[slot * 3], k.pos[slot * 3 + 1], k.pos[slot * 3 + 2]);
            quests.Done("order", levels);
            int n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++) if (k.alive[j] && k.homeBound[j]) n++;
            notice = o == SimKernel.ORDER_FOLLOW ? $"Your tribe follows you ({n})" : o == SimKernel.ORDER_GATHER ? $"Your tribe gathers here ({n})"
                   : o == SimKernel.ORDER_GUARD ? $"Your tribe guards home ({n})" : "Your tribe goes about its life";
        }

        /// <summary>Your kind living at home (the journal's count).</summary>
        int Living => journal.current != null ? journal.current.living : 0;

        // ------------------------------------------------------------ each frame (alive)
        float tribeCheckAt; bool wasLean; bool leanSeen;
        /// <summary>The season at home (for the HUD): lean now, days till it changes, and whether home has one.</summary>
        public bool seasonLean, seasonal; public float seasonDays = -1f;

        void TribeStep(SimRun run, ReplayData data, float tick)
        {
            ref var k = ref run.k;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (hearthOn) quests.Done("hearthq", levels);
            if (larderOn) quests.Done("larder", levels);
            // fire, passed on by watching (and kept only while someone knows it)
            var at = HandsAt(run, out _);
            string say = tribes.Knowledge(run, slot, Lit, at, hearthOn && hearthLit, HearthFlameAt, dt);
            if (say != null) notice = say;
            quests.Count("teach", tribes.taught, levels);
            float now = Time.realtimeSinceStartup;
            if (now < tribeCheckAt) return;
            tribeCheckAt = now + 0.5f;
            if (hearthOn && hearthLit && tribes.KnowersAlive(k) == 0)
            {
                hearthLit = false;
                notice = "No one left knows how to keep fire: your hearth has gone cold. Light a stick at a wild fire to bring it back";
            }
            if (!tribes.PlayerTribe && EvoTribes.TribeReady(this, run, Living) == null)
            {
                tribes.Begin(run, now);
                quests.Done("tribe", levels);
                notice = "Your kind has become a tribe. Hold V to lead them; keep fire alive in your people; fill the larder before the lean season";
            }
            bool lean = k.homeOn && (seasonLean = Season.Lean(k, k.homeX, k.homeY, k.homeZ, run.tick, out seasonDays, out seasonal));
            if (!tribes.PlayerTribe) { wasLean = lean; return; }
            lock (tribes.sync)
            {
                string m = tribes.Meet(k, slot);
                if (m != null) { notice = m; quests.Done("meet", levels); }
                foreach (var s in tribes.news) notice = s;
                tribes.news.Clear();
            }
            // the lean season at home: through it with the tribe alive
            if (k.homeOn)
            {
                if (seasonLean && !wasLean) { leanSeen = true; notice = "The lean season has come: little will grow until it passes. Live on your stores"; }
                if (!seasonLean && wasLean && leanSeen)
                {
                    if (Living >= EvoTribes.TribePop) { quests.Done("lean", levels); notice = $"The lean season is over, and your tribe came through it ({Living} at home)"; }
                    else notice = $"The lean season is over ({Living} at home)";
                }
                wasLean = seasonLean;
            }
        }

        /// <summary>Testing (editor: F10): skip to the tribe (a home, hearth and larder here, fire known, kin bound home).</summary>
        public void TestTribeKit(SimRun run, ReplayData data)
        {
            if (run == null || !AliveIn(run)) { notice = "Tribe kit: take over a living animal first"; return; }
            unlockAll = true;                          // (testing: every building in the menu)
            ref var k = ref run.k;
            if (!k.homeOn) Rally(run, data, true);
            everLit = true; tribes.fireKnowers.Add(id);
            TestCraftKit();                            // (the four throwable materials on the craft table)
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            EvoPlanet.Frame(home, out var east, out var north, out _);
            if (!hearthOn) { hearthOn = true; hearthLit = true; hearthAt = home + east * 8f; hearthMadeAt = Time.realtimeSinceStartup; }
            if (!larderOn)
            {
                var lp = home - east * 8f;
                var ls = EvoPlanet.ToSim(lp);
                larderOn = true; larderAt = lp; larderMadeAt = Time.realtimeSinceStartup;
                k.larderOn = true; k.larderX = ls.x; k.larderY = ls.y; k.larderZ = ls.z;
            }
            // your kind near you comes home
            int gi = slot * SimKernel.NG, n = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || j == slot) continue;
                int gj = j * SimKernel.NG;
                double cd = System.Math.Abs(k.genes[gj + 12] - k.genes[gi + 12]) + System.Math.Abs(k.genes[gj + 13] - k.genes[gi + 13]) + System.Math.Abs(k.genes[gj + 14] - k.genes[gi + 14]);
                if (cd >= SimKernel.KIN_CD) continue;
                if (SimPlanet.Dist3(k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2], k.homeX, k.homeY, k.homeZ) > 80.0) continue;
                k.homeBound[j] = true; n++;
            }
            if (!tribes.PlayerTribe) { tribes.Begin(run, Time.realtimeSinceStartup); quests.Done("tribe", levels); }
            // a camp round the home (not the weir: it wants water), each where its rules allow, on dry ground
            (int c, float deg, float r)[] camp = { (SimKernel.CAMP_WINDBREAK, 120f, 5.5f), (SimKernel.CAMP_RACK, 60f, 9f), (SimKernel.CAMP_GROVE, 230f, 14f),
                (SimKernel.CAMP_PEN, 300f, 17f), (SimKernel.CAMP_WORKSHOP, 150f, 9.5f), (SimKernel.CAMP_MARKER, 20f, 24f), (SimKernel.CAMP_GRANARY, 205f, 9f) };
            int placed = 0;
            foreach (var (c, deg, r) in camp)
            {
                if (campOn[c]) continue;
                var p = home + (east * Mathf.Cos(deg * Mathf.Deg2Rad) + north * Mathf.Sin(deg * Mathf.Deg2Rad)) * r;
                var ps = EvoPlanet.ToSim(p);
                campOn[c] = true; campAt[c] = p; campMadeAt[c] = Time.realtimeSinceStartup;
                k.campAt[c * 3] = ps.x; k.campAt[c * 3 + 1] = ps.y; k.campAt[c * 3 + 2] = ps.z;
                k.campMask |= 1 << c; placed++;
            }
            // four torches: two by the home, two out toward the pen and the marker
            if (torches.Count == 0)
                foreach (var (deg, r) in new[] { (90f, 4f), (270f, 4.5f), (320f, 12f), (25f, 18f) })
                {
                    var p = home + (east * Mathf.Cos(deg * Mathf.Deg2Rad) + north * Mathf.Sin(deg * Mathf.Deg2Rad)) * r;
                    var ps = EvoPlanet.ToSim(p); int q = torches.Count;
                    torches.Add(p); torchMadeAt.Add(Time.realtimeSinceStartup); torchColor.Add(0);
                    k.campPts[SimKernel.TORCH_AT + q * 3] = ps.x; k.campPts[SimKernel.TORCH_AT + q * 3 + 1] = ps.y; k.campPts[SimKernel.TORCH_AT + q * 3 + 2] = ps.z;
                }
            k.torchN = torches.Count;
            k.campColR = k.genes[gi + 12]; k.campColG = k.genes[gi + 13]; k.campColB = k.genes[gi + 14];
            notice = $"Tribe kit: everything unlocked; home, hearth, larder, a camp, fire known, {n} of your kind bound home; {tribes.tribes.Count} neighbouring tribes · hold V for orders";
        }
    }
}
