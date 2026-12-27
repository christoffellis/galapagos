using System.Collections.Generic;
using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Your own raids (TRIBAL.md section 14; hold V, Raid): the same war as the neighbours'. Up to PartyMost of your fit gather at
    /// your fire, then march on the tribe you picked. They keep with you while you walk with them, and go for the larder by
    /// themselves once it's near, or if you stay home. The tribe remembers it for a year (Tribe.grudgeAt: Decide).</summary>
    public sealed partial class EvoTribes
    {
        public const int RaidFewest = 3;                 // fewer fit than this: no raid
        const double LedFrom = 20.0, LedWith = 35.0, LedTo = 14.0;     // you lead them when you're this far from home, this near them, and further than this from the larder
        /// <summary>Whom you're raiding (null: nobody), and how it's going, for the HUD.</summary>
        public Tribe raidFoe;
        public string RaidLine { get; private set; } = "";
        long raidAt, raidLasts, marchAt, lootAt; int raidParty, raidLost, foeDeadWas; readonly Dictionary<int, (long id, long born)> raiders = new Dictionary<int, (long, long)>(); double raidLoot; bool raidLed;      // (who's gone on it: slot, id, born)

        /// <summary>Your people who'd go on a raid now: of the war party, grown and fit.</summary>
        public static int YourParty(in SimKernel k, out double x, out double y, out double z)
        {
            int n = 0; x = y = z = 0;
            for (int j = 0; j < SimKernel.MAXN; j++)
            {
                if (!k.alive[j] || k.VillageOf(j) != SimKernel.VIL_PLAYER || !k.WarParty(j) || k.energy[j] <= SimKernel.WAR_BROKEN * k.stats[j * SimKernel.NS + 3]) continue;
                n++; x += k.pos[j * 3]; y += k.pos[j * 3 + 1]; z += k.pos[j * 3 + 2];
            }
            if (n > 0) { double l = SimPlanet.R / System.Math.Max(1e-6, System.Math.Sqrt(x * x + y * y + z * z)); x *= l; y *= l; z *= l; }
            return n;
        }

        /// <summary>The order: raid t.</summary>
        public void StartRaid(ref SimKernel k, Tribe t, long tick)
        {
            lock (sync)
            {
                order = SimKernel.ORDER_RAID; k.homeOrder = order; ordersGiven++;
                raidFoe = t; raidAt = tick; marchAt = 0; lootAt = 0; raidLoot = 0; raidLed = false; raidLost = 0; raiders.Clear(); foeDeadWas = t.warDead;
                k.tribeStolen[SimKernel.LOOT_PLAYER] = 0.0;
                raidParty = YourParty(k, out _, out _, out _);
                raidLasts = MusterTicks + RaidMax + (long)(12.0 * SimPlanet.Dist3(k.homeX, k.homeY, k.homeZ, t.hx, t.hy, t.hz));
                RaidLine = $"Raid the {t.name}  ·  gathering";
            }
        }

        /// <summary>Raiders dead since the last look (only them: not those who fell at home, nor of old age), and who has joined since.</summary>
        int Fallen(in SimKernel k, long tick)
        {
            int n = 0; gone_.Clear();
            foreach (var r in raiders) if (!k.alive[r.Key] || k.ids[r.Key] != r.Value.id) { if (tick - r.Value.born <= SimKernel.MAX_AGE) n++; gone_.Add(r.Key); }      // (a newborn may have its slot already)
            foreach (int j in gone_) raiders.Remove(j);
            for (int j = 0; j < SimKernel.MAXN; j++)
                if (k.alive[j] && k.VillageOf(j) == SimKernel.VIL_PLAYER && k.WarParty(j)) raiders[j] = (k.ids[j], tick - k.age[j]);
            raidParty = System.Math.Max(raidParty, raiders.Count);
            return n;
        }
        readonly List<int> gone_ = new List<int>();

        /// <summary>Every village step: how the raid goes. Returns the order for the sim (SimKernel.VO_*).</summary>
        int RaidStep(ref SimKernel k, long tick)
        {
            int v = SimKernel.VIL_PLAYER;
            k.tribeHome[At(v, SimKernel.V_PARTY)] = System.Math.Min(SimKernel.WAR_SHARE, PartyMost / (double)System.Math.Max(1, vGrown[v]));
            raidLed = false;
            if (order != SimKernel.ORDER_RAID || raidFoe == null)
            {
                if (raidFoe != null && marchAt > 0) raidFoe.peaceAt = tick;
                raidFoe = null; k.tribeHome[At(v, SimKernel.V_FOE)] = 0.0; return SimKernel.VO_NONE;
            }
            var t = raidFoe;
            raidLoot += k.tribeStolen[SimKernel.LOOT_PLAYER]; if (raidLoot > 0.0 && lootAt == 0) lootAt = tick;       // (from the first food they stay RaidMax at most)
            k.tribeStolen[SimKernel.LOOT_PLAYER] = 0.0;
            raidLost += Fallen(k, tick); int lost = raidLost, theirs = t.warDead - foeDeadWas, fit = YourParty(k, out double cx, out double cy, out double cz);
            bool gone = t.pop == 0 || !tribes.Contains(t) || !Larder(k, t.slot, out _, out _, out _);
            bool rich = raidLoot >= RaidEnough * System.Math.Max(1, raidParty), broken = lost > System.Math.Max(1.0, RaidLosses * raidParty) || (marchAt > 0 && fit == 0);
            if (gone || rich || broken || tick - raidAt > raidLasts || (lootAt > 0 && tick - lootAt > RaidMax))
            {
                news.Add(gone ? $"The {t.name} are gone: your raiders come home"
                       : $"Your raid on the {t.name}: {(broken ? "beaten back" : rich ? "a rich haul" : raidLoot >= 5.0 ? "over" : "given up")}. {raidLoot:0} food, {lost} of yours and {theirs} of theirs dead");
                if (marchAt > 0) t.peaceAt = tick;           // (its own back at you comes after a rest: Decide)
                raidFoe = null; order = SimKernel.ORDER_FREE; k.homeOrder = order; k.tribeHome[At(v, SimKernel.V_FOE)] = 0.0;
                return SimKernel.VO_NONE;
            }
            k.tribeHome[At(v, SimKernel.V_FOE)] = t.slot + 1;
            Larder(k, t.slot, out double lx, out double ly, out double lz);
            int lead = Leads(k); bool you = lead >= 0 && k.alive[lead];
            double px = 0, py = 0, pz = 0, out_ = 0;
            if (you) { px = k.pos[lead * 3]; py = k.pos[lead * 3 + 1]; pz = k.pos[lead * 3 + 2]; out_ = SimPlanet.Dist3(px, py, pz, k.homeX, k.homeY, k.homeZ); }
            double far = SimPlanet.Dist3(fit > 0 ? cx : k.homeX, fit > 0 ? cy : k.homeY, fit > 0 ? cz : k.homeZ, lx, ly, lz);
            if (marchAt == 0)
            {
                if (tick - raidAt < MusterTicks && out_ < LedFrom)
                {
                    int a = At(v, SimKernel.V_HEARTH); Put(ref k, v, SimKernel.V_GOAL, k.tribeHome[a], k.tribeHome[a + 1], k.tribeHome[a + 2]);
                    RaidLine = $"Raid the {t.name}  ·  gathering, {fit} strong";
                    return SimKernel.VO_MUSTER;
                }
                marchAt = tick; t.grudgeAt = tick; t.raidedBy += 3;
            }
            raidLed = you && fit > 0 && out_ > LedFrom && SimPlanet.Dist3(px, py, pz, cx, cy, cz) < LedWith && SimPlanet.Dist3(px, py, pz, lx, ly, lz) > LedTo;
            if (raidLed) Put(ref k, v, SimKernel.V_GOAL, px, py, pz); else Put(ref k, v, SimKernel.V_GOAL, lx, ly, lz);
            RaidLine = $"Raid the {t.name}  ·  {(raidLed ? "with you, " : "")}{fit} strong" + (raidLoot > 0.5 ? $"  ·  {raidLoot:0} food taken" : $"  ·  {far:0} m to go") + (lost > 0 ? $"  ·  {lost} lost" : "");
            return SimKernel.VO_MARCH;
        }
    }
}
