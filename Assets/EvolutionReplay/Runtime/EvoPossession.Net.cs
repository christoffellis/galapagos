using System.Collections.Generic;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Playing together (Runtime/Net). A guest plays an animal of the host's kind with this same class, run against
    /// a mirror of the host's sim: its keys go to the host (EvoReplayDirector.Net), and what only the host may do (the
    /// hands, crafting, the studio) is left out; building and orders it asks the host for (EvoPossession.Together). The host's
    /// home, village and neighbours come here from it.</summary>
    public sealed partial class EvoPossession
    {
        /// <summary>We're a guest in someone's game.</summary>
        public bool guest;
        /// <summary>Guest: we became this animal (-1: let go).</summary>
        public System.Action<int> became;
        const float GuestBreedWait = 2.5f; float breedAskedAt;

        /// <summary>The keys go to something else for now (a dialog, the journal, the studio) while the world runs on: hands off.</summary>
        public void Idle(SimRun run) { Neutral(ref run.k); curTurn = curSpeed = 0; EndMove(); eatT = -1f; EatPlant = -1; }

        /// <summary>Guest, each frame: the season at home (for the HUD).</summary>
        void GuestStep(SimRun run)
        {
            ref var k = ref run.k;
            if (k.homeOn) seasonLean = Season.Lean(k, k.homeX, k.homeY, k.homeZ, run.tick, out seasonDays, out seasonal);
        }

        // ------------------------------------------------------------ the home and the village
        static void Pts(NetWriter o, List<Vector3> l) { o.V(l.Count); foreach (var p in l) o.Vec(p); }
        static void Pts(NetReader r, List<Vector3> l, int most = 4096) { l.Clear(); for (int n = r.Count(most); n > 0; n--) l.Add(r.Vec()); }
        static void Opt(NetWriter o, Vector3? v) { o.Bool(v.HasValue); if (v.HasValue) o.Vec(v.Value); }
        static Vector3? Opt(NetReader r) => r.Bool() ? r.Vec() : (Vector3?)null;
        static void Col(NetWriter o, Color c) { o.F32(c.r); o.F32(c.g); o.F32(c.b); }
        static Color Col(NetReader r) => new Color(r.Num(), r.Num(), r.Num());

        /// <summary>Host: all a guest sees of the home and the village.</summary>
        public void NetCamp(SimRun run, NetWriter o)
        {
            var h = journal.current;
            o.Bool(h != null);
            if (h != null) { o.F32(h.x); o.F32(h.y); o.F32(h.z); o.U8((int)h.biome); o.V(h.births); o.V(h.living); o.U8(h.stage); Col(o, h.colour); }
            o.Bool(tribes.PlayerTribe); o.U8(tribes.order); o.V(TribePop); o.V(Families); o.V(HutsWanted);
            o.V(tribes.KnowersAlive(run.k)); o.Str(tribes.order == SimKernel.ORDER_RAID ? tribes.RaidLine : ""); o.Str(tribes.PlayerTribe ? "" : EvoTribes.TribeReady(this, run, Living));
            o.Bool(TribeFire); o.Bool(StoreKnown(run.k)); o.Bool(unlockAll);
            o.Bool(hearthOn); o.Bool(hearthLit); o.Bool(larderOn);
            Pts(o, felled);
            o.V(woodCleared.Count); foreach (var w in woodCleared) { o.Vec(w.p); o.F32(w.r); }
            NetParts(o);
        }

        bool campSeen;
        /// <summary>Guest: the host's home and village as they are now. What's new since last time goes up as it does for the host.</summary>
        public void NetCamp(SimRun run, NetReader r)
        {
            if (townHeld) { campLater = r.Rest(); return; }        // (something of the village is in hand: when it's put down)
            float now = Time.realtimeSinceStartup, fresh = campSeen ? now : -1000f; campSeen = true;
            if (r.Bool())
            {
                double x = r.Num(), y = r.Num(), z = r.Num(); var b = (EvoJournal.Biome)Mathf.Min(r.U8(), EvoJournal.BiomeNames.Length - 1);
                var h = journal.current;
                if (h == null || h.x != x || h.y != y || h.z != z) { journal.SetHome(x, y, z, b); h = journal.current; homeMadeAt = fresh < 0f ? -1f : now; }
                h.births = r.V(); h.living = r.V(); h.stage = Mathf.Min(3, r.U8()); h.colour = Col(r);
            }
            else journal.current = null;
            bool tribe = r.Bool(); if (tribe != tribes.PlayerTribe) tribes.playerTribeAt = tribe ? Mathf.Max(0f, fresh) : -1f;
            tribes.order = Mathf.Min(r.U8(), EvoTribes.OrderNames.Length - 1); TribePop = r.V(); Families = r.V(); HutsWanted = r.V();
            FireKnowers = r.V(); RaidNow = r.Str(); TribeNeeds = r.Str(); if (TribeNeeds.Length == 0) TribeNeeds = null;
            tribeFire = r.Bool(); storeKnown = r.Bool(); unlockAll = r.Bool();
            bool was = hearthOn; hearthOn = r.Bool(); hearthLit = r.Bool(); if (hearthOn && !was) hearthMadeAt = fresh < 0f ? -1f : now;
            was = larderOn; larderOn = r.Bool(); if (larderOn && !was) larderMadeAt = fresh < 0f ? -1f : now;
            int trees = felled.Count + woodCleared.Count;
            Pts(r, felled);
            woodCleared.Clear(); for (int n = r.Count(4096); n > 0; n--) woodCleared.Add((r.Vec(), r.Num()));
            if (felled.Count + woodCleared.Count != trees) wallVersion++;
            NetParts(run, r, fresh);
        }
        static void Made(List<float> at, int n, float now) { while (at.Count > n) at.RemoveAt(at.Count - 1); while (at.Count < n) at.Add(now); }

        // ------------------------------------------------------------ the neighbours
        public void NetTribes(NetWriter o)
        {
            lock (tribes.sync)
            {
                o.V(tribes.tribes.Count);
                foreach (var t in tribes.tribes)
                {
                    o.V(t.slot); o.Str(t.name); o.V(t.gen); o.V(t.lineage); o.Z((int)t.born); o.Z((int)t.settledAt); o.F32(t.r); o.F32(t.g); o.F32(t.b); o.F32(t.hx); o.F32(t.hy); o.F32(t.hz);
                    o.U8(t.mode); o.Z(t.rival); o.V(t.pop); o.V(t.young); o.F32(t.food); o.F32(t.fed); o.V(t.raidsOnYou);
                }
            }
        }

        public void NetTribes(NetReader r)
        {
            lock (tribes.sync)
            {
                var old = new List<EvoTribes.Tribe>(tribes.tribes); tribes.tribes.Clear();
                for (int n = r.Count(SimKernel.NTRIBE); n > 0; n--)
                {
                    int slot = r.Index(SimKernel.NTRIBE); string name = r.Str(60);
                    var t = old.Find(q => q.slot == slot && q.name == name) ?? new EvoTribes.Tribe { slot = slot, name = name };   // (the same one: its camp's look is kept by it)
                    t.gen = r.V(); t.lineage = r.V(); t.born = r.Z(); t.settledAt = r.Z(); t.r = r.Num(); t.g = r.Num(); t.b = r.Num(); t.hx = r.Num(); t.hy = r.Num(); t.hz = r.Num();
                    t.mode = r.U8(); t.rival = r.Z(); t.pop = r.V(); t.young = r.V(); t.food = r.Num(); t.fed = r.Num(); t.raidsOnYou = r.V();
                    tribes.tribes.Add(t);
                }
            }
        }

        // ------------------------------------------------------------ custom shapes
        public static void NetShape(NetWriter o, long id, CreatureBlueprint s)
        {
            o.V((int)id); o.Bool(s.line);
            foreach (var q in s.bend) { o.S16((int)(q.x * 32767f)); o.S16((int)(q.y * 32767f)); o.S16((int)(q.z * 32767f)); o.S16((int)(q.w * 32767f)); }
            foreach (float f in s.rootFree) o.F32(f);
            foreach (float f in s.rootSide) o.F32(f);
            foreach (var v in s.spine) o.Vec(v);
        }

        public void NetShape(NetReader r)
        {
            int of = r.V(); var s = new CreatureBlueprint { line = r.Bool() };
            for (int i = 0; i < s.bend.Length; i++)
            {
                var q = new Quaternion(r.S16() / 32767f, r.S16() / 32767f, r.S16() / 32767f, r.S16() / 32767f);
                s.bend[i] = Quaternion.Dot(q, q) > 0.5f ? Quaternion.Normalize(q) : Quaternion.identity;
            }
            for (int i = 0; i < s.rootFree.Length; i++) s.rootFree[i] = r.Num();
            for (int i = 0; i < s.rootSide.Length; i++) s.rootSide[i] = r.Num();
            for (int i = 0; i < s.spine.Length; i++) s.spine[i] = r.Vec();
            s.Touch(); shapes[of] = s;
        }

        // ------------------------------------------------------------ the host's side of a guest's breeding
        /// <summary>Host: will the animal in slot j breed with the guest's in slot s, standing where they are?</summary>
        public bool Accepts(in SimKernel k, int s, int j) =>
            j >= 0 && j < SimKernel.MAXN && j != s && k.alive[j] && Refuses(k, s, j) == null
            && SimPlanet.Dist3(k.pos[s * 3], k.pos[s * 3 + 1], k.pos[s * 3 + 2], k.pos[j * 3], k.pos[j * 3 + 1], k.pos[j * 3 + 2]) < 6.0 + k.genes[s * SimKernel.NG] + k.genes[j * SimKernel.NG];
    }
}
