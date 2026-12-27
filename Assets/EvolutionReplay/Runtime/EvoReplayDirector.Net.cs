using System.Collections.Generic;
using EvolutionReplay.Net;
using EvolutionReplay.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EvolutionReplay
{
    /// <summary>Playing together, in the game (Runtime/Net: EvoNet the connection, SimRun.Mirror the world's copy).
    /// The host's game is the world: it goes on as in solo play, sends its guests what every tick changed, and puts their
    /// keys on their animals (SimKernel.Guests). A guest's game makes the same planet from the host's settings, takes the
    /// host's world over it, and from then on plays out the host's ticks in place of its own; its player lives in it through
    /// the same EvoPossession, in an animal of the host's kind. The host sets the pace; nothing but the host's pause stops
    /// the world while anyone else is in it.
    /// Hosting and joining: the menu's and the pause panel's "Play together" (EvoOnlineUI).</summary>
    public sealed partial class EvoReplayDirector
    {
        const float NetMaxRate = 30f;                 // ticks a second while others are here (each is sent)

        /// <summary>We're a guest: the world here mirrors the host's.</summary>
        bool Guest => liveRun != null && liveRun.mirror;
        /// <summary>Someone else is in this world with us.</summary>
        bool Together => EvoNet.Current is EvoNet n && n.phase == EvoNet.Phase.Up && n.seats.Count > 0 && (n.host || Guest);
        static bool GuestSession => EvoNet.Current is EvoNet n && !n.host && n.phase == EvoNet.Phase.Up;

        static string netFarewell;                    // why the last session ended, for the menu to say
        bool hostWhenReady; string hostName;          // the menu's Host: opens once the world is up

        struct NetPlayer { public string name; public int id; public bool me; }
        readonly List<NetPlayer> netPlayers = new List<NetPlayer>();
        readonly NetWriter nw = new NetWriter(), nwShared = new NetWriter();

        // ------------------------------------------------------------ hosting and joining
        void NetHost(string name)
        {
            if (data == null || menuOpen) { hostWhenReady = true; hostName = name; Online.Close(); BeginFromMenu(); return; }
            if (liveRun == null || Guest) return;
            EvoNet.HostGame(name);
        }

        void NetJoin(string code, string name) => EvoNet.JoinGame(code, name);

        void NetLeave()
        {
            bool guest = Guest;
            EvoNet.Stop(); hostWhenReady = false; netPlayers.Clear();
            possess.orderBy = possess.callBy = null; netAsks.Clear();
            if (liveRun != null) liveRun.k.ctrlUse[SimKernel.G_COUNT] = liveRun.k.ctrlUse[SimKernel.G_LEAD] = liveRun.k.ctrlUse[SimKernel.G_CALLER] = 0;
            if (guest) Restart();
        }

        /// <summary>A fresh start of the scene: back to the menu, or (a guest with a host) into its world.</summary>
        static void Restart()
        {
            var s = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            if (s.buildIndex < 0) { UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(s.path, new LoadSceneParameters(LoadSceneMode.Single)); return; }
#endif
            SceneManager.LoadScene(s.buildIndex);
        }

        // ------------------------------------------------------------ each frame
        /// <summary>Update, with the sim settled: the messages, and what goes out besides the ticks.</summary>
        void NetFrame()
        {
            if (netFarewell != null && menuOpen) { Online.OpenTogether(); Online.togetherError = netFarewell; netFarewell = null; }
            if (hostWhenReady && ready && liveRun != null) { hostWhenReady = false; EvoNet.HostGame(hostName); }
            var n = EvoNet.Current;
            if (n == null) return;
            Application.runInBackground = true;           // (the others' world doesn't stop when our window loses focus)
            if (n.host) { n.onMessage = HostMessage; n.onSeat = HostSeat; }
            n.Tick();
            if (n.host) { if (n.phase == EvoNet.Phase.Up && ready && liveRun != null) HostFrame(n); return; }
            // a guest
            if (n.phase == EvoNet.Phase.Over)
            {
                if (loading || !(Guest || netGuestLoad)) return;       // (the loader finds out for itself; or still at the dialog, which says why)
                netFarewell = n.error ?? "The game ended."; EvoNet.Stop(); Restart();
                return;
            }
            if (netGuestLoad && loadError != null) { n.Broken(new System.Exception(loadError)); return; }
            if (Guest) { if (ready) GuestFrame(n); return; }
            if (netGuestLoad || n.inbox.Count == 0) return;
            // the host let us in: into its world, from the menu or in place of ours
            if (menuOpen) { if (menuClosingAt < 0f) { Online.Close(); menuClosingAt = Time.realtimeSinceStartup; } }
            else if (ready) { netGuestLoad = true; Restart(); }
        }
        bool netGuestLoad;                            // this scene is loading (or about to be left for) a host's world

        // ============================================================ host
        SimRun netRun; float netSlowAt, netCampAt; int netFireAt = -1, netFireErupt;
        byte[] netCampWas, netTribesWas, netPlayersWas; string netPaceWas;
        readonly HashSet<long> netShapes = new HashSet<long>();

        void HostSeat(NetSeat s, bool came)
        {
            if (!came) { if (possess.orderBy == s) possess.orderBy = null; if (possess.callBy == s) possess.callBy = null; Notify($"{s.name} left"); return; }
            Notify($"{s.name} is joining");
            nw.Clear(); NetConfig(nw, liveRun.cfg);
            EvoNet.Current.Send(s, Msg.World, nw);
        }

        static string R(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static double P(NetReader r) => double.TryParse(r.Str(40), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v >= 0 && v <= 1 ? v : throw NetReader.Bad("setting");
        static void NetConfig(NetWriter o, SimConfig c)
        {
            o.I32(c.seed); o.I32(c.lifeSeed); o.Str(R(c.predators)); o.Str(R(c.scavengers)); o.Str(R(c.swimmers)); o.I32(c.rampTicks); o.Bool(c.toxins); o.U8((int)c.star);
            foreach (double v in new[] { c.n2, c.o2, c.co2, c.ch4, c.leafLight, c.plantCover }) { o.I32((int)(System.BitConverter.DoubleToInt64Bits(v) >> 32)); o.I32((int)System.BitConverter.DoubleToInt64Bits(v)); }
            o.Bool(c.rainMap);
        }

        static void NetConfig(NetReader r, SimConfig c)
        {
            c.seed = r.I32(); c.lifeSeed = r.I32(); c.predators = P(r); c.scavengers = P(r); c.swimmers = P(r); c.rampTicks = r.I32(); c.toxins = r.Bool(); c.star = (StarType)Mathf.Clamp(r.U8(), 0, System.Enum.GetValues(typeof(StarType)).Length - 1);
            double D() { double v = System.BitConverter.Int64BitsToDouble((long)r.I32() << 32 | (uint)r.I32()); if (double.IsNaN(v) || v < 0 || v > 1e6) throw NetReader.Bad("setting"); return v; }
            c.n2 = D(); c.o2 = D(); c.co2 = D(); c.ch4 = D(); c.leafLight = D(); c.plantCover = System.Math.Min(4.0, D()); c.rainMap = r.Bool();
        }

        void HostFrame(EvoNet n)
        {
            if (netRun != liveRun)
            {
                netRun = liveRun; netShapes.Clear();
                liveRun.mirrorTicked = HostTicked; liveRun.feed.clearing = HostFeedOut;
            }
            // their keys, on their animals
            ref var k = ref liveRun.k; int c = 0, lead = 0, caller = 0;
            foreach (var s in n.seats)
            {
                if (s.id < 0) continue;
                bool alive = k.alive[s.slot] && k.ids[s.slot] == s.id;
                if (alive && possess.Active && s.id == possess.id) { s.id = -1; HostSay(s, "The host lives on in your animal"); HostBody(s); alive = s.id >= 0; }
                if (!alive) continue;
                s.lastSpecies = data.SpeciesOf((int)s.id);
                if (k.homeOn) k.homeBound[s.slot] = true;               // (one of the host's people, whoever made the home and when)
                int at = SimKernel.G_AT + c++ * SimKernel.GF_N;
                if (possess.orderBy == s) lead = c; if (possess.callBy == s) caller = c;
                s.hands[SimKernel.GF_SLOT] = s.slot; s.hands[SimKernel.GF_ID] = s.id; s.hands[SimKernel.GF_BREED] = s.breed ? 1.0 : 0.0;
                for (int f = 0; f < SimKernel.GF_N; f++) k.ctrlUse[at + f] = s.hands[f];
            }
            k.ctrlUse[SimKernel.G_COUNT] = c; k.ctrlUse[SimKernel.G_LEAD] = lead; k.ctrlUse[SimKernel.G_CALLER] = caller;
            if (n.seats.Count == 0) return;
            while (netAsks.Count > 0 && !possess.townHeld)
            {
                var (s, r) = netAsks.Dequeue(); if (!n.seats.Contains(s)) continue;
                try { HostHeeds(s, r); } catch (System.Exception e) { Debug.LogException(e); n.Kick(s, "The host couldn't read a message."); }
            }
            noGraphics = false;
            while (speedIndex > 0 && Speeds[speedIndex] > NetMaxRate) speedIndex--;
            float now = Time.realtimeSinceStartup;
            foreach (var s in n.seats)
            {
                if (!s.joined) { if (s.wantsWorld) try { HostJoin(n, s); } catch (System.Exception e) { Debug.LogException(e); s.joined = false; n.Kick(s, "The host couldn't send its world."); } continue; }
                if (s.id < 0 && s.wantsBody && now >= s.bodyAt) { s.bodyAt = now + 2f; HostBody(s); }
                if (s.Backlog > 6000) n.Kick(s, "Your connection can't keep up with the host's world.");
            }
            if (!n.AnyJoined) return;
            // what changes seldom
            string pace = $"{playing} {liveView} {NetRate:0} {controlSpeedIndex}";
            if (pace != netPaceWas) { netPaceWas = pace; nw.Clear(); NetPace(nw); n.SendAll(Msg.Pace, nw); }
            if (liveRun.FireAt != netFireAt || liveRun.FireErupting != netFireErupt)
            { netFireAt = (int)liveRun.FireAt; netFireErupt = liveRun.FireErupting; nw.Clear(); liveRun.MirrorFire(nw); n.SendAll(Msg.Fire, nw); }
            if (now >= netSlowAt)
            {
                netSlowAt = now + 0.25f;
                nw.Clear(); if (liveRun.MirrorLandChanged(nw)) n.SendAll(Msg.Land, nw);
                nw.Clear(); if (liveRun.MirrorStand(nw, false)) n.SendAll(Msg.Stand, nw);
                nw.Clear(); NetPlayers(nw, n); SendChanged(n, Msg.Players, ref netPlayersWas);
            }
            if (now >= netCampAt)
            {
                netCampAt = now + 0.5f;
                nw.Clear(); possess.NetCamp(liveRun, nw); SendChanged(n, Msg.Camp, ref netCampWas);
                nw.Clear(); possess.NetTribes(nw); SendChanged(n, Msg.Tribes, ref netTribesWas);
                foreach (var kv in possess.shapes)
                    if (netShapes.Add(kv.Key)) { nw.Clear(); EvoPossession.NetShape(nw, kv.Key, kv.Value); n.SendAll(Msg.Shapes, nw); }
            }
        }

        float NetRate => liveView ? CtlSpeeds[Mathf.Clamp(controlSpeedIndex, 0, CtlSpeeds.Length - 1)] : Speeds[speedIndex];
        void NetPace(NetWriter o) { o.Bool(playing); o.F32(NetRate); o.U8(controlSpeedIndex); }

        void NetPlayers(NetWriter o, EvoNet n)
        {
            netPlayers.Clear();
            netPlayers.Add(new NetPlayer { name = n.name, id = possess.Active ? possess.id : -1, me = true });
            foreach (var s in n.seats) if (s.joined) netPlayers.Add(new NetPlayer { name = s.name, id = (int)s.id });
            o.V(netPlayers.Count); foreach (var p in netPlayers) { o.Str(p.name); o.Z(p.id); }
        }

        /// <summary>Send nw to every guest if it isn't what was sent last time.</summary>
        void SendChanged(EvoNet n, Msg type, ref byte[] was)
        {
            if (was != null && was.Length == nw.len) { int i = 0; while (i < nw.len && was[i] == nw.buf[i]) i++; if (i == nw.len) return; }
            was = nw.ToArray(); n.SendAll(type, nw);
        }

        /// <summary>The end of a tick (on whichever thread ran it): it goes out to every guest.</summary>
        void HostTicked()
        {
            var n = EvoNet.Current;
            if (n == null || !n.host || !n.AnyJoined) return;
            var run = netRun;
            nwShared.Clear(); nwShared.I32((int)run.tick); run.MirrorShared(nwShared, false);
            int shared = nwShared.len;
            foreach (var s in n.seats)
            {
                if (!s.joined) continue;
                nwShared.len = shared;
                run.MirrorFor(nwShared, new SimRun.MirrorView { x = s.x, y = s.y, z = s.z, slot = s.slot, id = s.id });
                n.Send(s, Msg.Tick, nwShared);
                if (s.breed) { s.breed = false; s.hands[SimKernel.GF_BREED] = 0.0; }
            }
            for (int g = 0; g < SimKernel.GUESTS; g++) run.k.ctrlUse[SimKernel.G_AT + g * SimKernel.GF_N + SimKernel.GF_BREED] = 0.0;     // (asked for once)
        }

        /// <summary>The feed is about to be emptied into our own data: whatever came in between ticks goes out first.</summary>
        void HostFeedOut()
        {
            var n = EvoNet.Current;
            if (n != null && n.host && n.AnyJoined && netRun.MirrorFeedWaiting) { nwShared.Clear(); netRun.MirrorShared(nwShared, false); n.SendAll(Msg.News, nwShared); }
            netRun.MirrorFeedCleared();
        }

        /// <summary>A guest has made its planet: the world as it is, and from the next tick on it gets them all.</summary>
        void HostJoin(EvoNet n, NetSeat s)
        {
            s.wantsWorld = false;
            data.PullLive(liveRun);
            // the others get everything outstanding first, so what's sent as changes from here on is right for the newcomer too
            nwShared.Clear(); liveRun.MirrorShared(nwShared, true); n.SendAll(Msg.News, nwShared);
            nw.Clear(); if (liveRun.MirrorLandChanged(nw)) n.SendAll(Msg.Land, nw);
            nw.Clear(); if (liveRun.MirrorStand(nw, false)) n.SendAll(Msg.Stand, nw);
            nw.Clear(); liveRun.MirrorFull(nw); data.MirrorWrite(nw, liveRun);
            n.Send(s, Msg.Join, nw);
            s.joined = true; s.wantsBody = true;
            netCampWas = netTribesWas = netPlayersWas = null; netPaceWas = null; netShapes.Clear(); netCampAt = netSlowAt = 0f;
            // nothing of ours holds the world still any more
            if (creatorOpen || journalOpen || possess.choosing || onlinePaused) playing = true;
            Notify($"{s.name} is here");
        }

        void HostSay(NetSeat s, string text) { var w = new NetWriter(); w.Str(text); EvoNet.Current?.Send(s, Msg.Say, w); }

        void HostGive(NetSeat s, int slot)
        {
            ref var k = ref liveRun.k;
            s.slot = slot; s.id = slot >= 0 ? k.ids[slot] : -1; s.breed = false;
            System.Array.Clear(s.hands, 0, s.hands.Length);
            s.hands[SimKernel.GF_BITE] = s.hands[SimKernel.GF_FLY] = s.hands[SimKernel.GF_CALL] = -1.0; s.hands[SimKernel.GF_MANUAL] = 1.0;
            if (slot >= 0)
            {
                s.wantsBody = false; s.lastSpecies = data.SpeciesOf((int)s.id);
                s.x = k.pos[slot * 3]; s.y = k.pos[slot * 3 + 1]; s.z = k.pos[slot * 3 + 2];
                if (k.homeOn) k.homeBound[slot] = true;                 // one of the host's people
            }
        }

        /// <summary>Put a guest in an animal: the nearest grown one of the host's people (or, with no home, of its kind).</summary>
        void HostBody(NetSeat s)
        {
            ref var k = ref liveRun.k;
            if (!possess.Active || possess.Slot < 0) return;            // (the host is no one yet: later)
            int me = possess.Slot, best = -1; double bd = double.MaxValue;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || k.IsPlayer(i) || HostTaken(k.ids[i], s) || k.age[i] < 100) continue;
                if (!(k.homeOn && k.homeBound[i]) && data.SpeciesOf((int)k.ids[i]) != possess.species) continue;
                double d = SimPlanet.Dist3(k.pos[i * 3], k.pos[i * 3 + 1], k.pos[i * 3 + 2], k.pos[me * 3], k.pos[me * 3 + 1], k.pos[me * 3 + 2]);
                if (k.age[i] < EvoLineage.Grown) d += 1000.0;
                if (d < bd) { bd = d; best = i; }
            }
            if (best < 0) return;
            HostGive(s, best);
            HostYou(s);
        }
        void HostYou(NetSeat s) { nw.Clear(); nw.Z((int)s.id); EvoNet.Current.Send(s, Msg.You, nw); }

        /// <summary>Does another player have this animal?</summary>
        bool HostTaken(long id, NetSeat but)
        {
            if (possess.Active && possess.id == id) return true;
            foreach (var o in EvoNet.Current.seats) if (o != but && o.id == id) return true;
            return false;
        }

        /// <summary>A guest's message. Whatever it says is checked: it moves its own animal, and asks to build and lead (HostHeeds).</summary>
        void HostMessage(NetSeat s, Msg type, NetReader r)
        {
            if (type == Msg.Ready) { if (!s.joined) s.wantsWorld = true; return; }
            if (!s.joined || liveRun == null) return;
            ref var k = ref liveRun.k;
            bool alive = s.id >= 0 && k.alive[s.slot] && k.ids[s.slot] == s.id;
            switch (type)
            {
                case Msg.Hands:
                {
                    int of = r.Z();
                    var h = new double[8]; for (int i = 0; i < 5; i++) h[i] = Mathf.Clamp(r.Num(), -1f, 1f);
                    int f = r.U8(), plant = r.V(), uid = r.I32();
                    var look = r.Vec();
                    if (look.sqrMagnitude > 1f) { look = look.normalized * (float)SimPlanet.R; s.x = look.x; s.y = look.y; s.z = look.z; }
                    if (of != s.id) return;                              // (from before it got this body)
                    for (int i = 0; i < 5; i++) s.hands[SimKernel.GF_TURN + i] = h[i];
                    bool eat = (f & 1) != 0 && plant < liveRun.NB;
                    s.hands[SimKernel.GF_EAT] = eat ? 1.0 : 0.0; s.hands[SimKernel.GF_PLANT] = eat ? plant : -1; s.hands[SimKernel.GF_PLANTUID] = uid;
                    s.hands[SimKernel.GF_STORE] = (f & 2) != 0 ? 1.0 : 0.0; s.hands[SimKernel.GF_MANUAL] = (f & 4) != 0 ? 1.0 : 0.0;
                    break;
                }
                case Msg.Breed:
                {
                    int mate = r.Z(), mid = r.Z();
                    if (!alive) return;
                    bool ok = possess.Accepts(k, s.slot, mate) && k.ids[mate] == mid;
                    s.hands[SimKernel.GF_MATE] = ok ? mate : -1; s.hands[SimKernel.GF_MATEID] = ok ? mid : -1; s.breed = true;
                    break;
                }
                case Msg.Be:
                {
                    int id = r.Z();
                    if (id == s.id) return;
                    if (id < 0) { s.id = -1; s.slot = -1; s.wantsBody = false; return; }
                    int at = -1; for (int i = 0; i < SimKernel.MAXN && at < 0; i++) if (k.alive[i] && k.ids[i] == id) at = i;
                    int sp = data.SpeciesOf(id);
                    bool kin = at >= 0 && ((k.homeOn && k.homeBound[at]) || sp == possess.species || sp == s.lastSpecies);
                    if (kin && !HostTaken(id, s)) { HostGive(s, at); return; }
                    HostSay(s, at < 0 ? "It's gone" : !kin ? "Only one of the host's kind" : "Someone else is that one");
                    if (alive) HostYou(s); else { s.id = -1; s.wantsBody = true; s.bodyAt = 0f; }
                    break;
                }
                case Msg.Ask:                                            // (not while something of the village is in our hand)
                    if (possess.townHeld || netAsks.Count > 0) { if (netAsks.Count < 500) netAsks.Enqueue((s, r)); }
                    else HostHeeds(s, r);
                    break;
                case Msg.NeedBody: if (!alive) { s.id = -1; s.wantsBody = true; s.bodyAt = 0f; } break;
            }
        }

        readonly Queue<(NetSeat s, NetReader r)> netAsks = new Queue<(NetSeat, NetReader)>();
        /// <summary>A guest builds, calls or gives an order.</summary>
        void HostHeeds(NetSeat s, NetReader r)
        {
            ref var k = ref liveRun.k;
            possess.Heed(liveRun, data, s, s.id >= 0 && k.alive[s.slot] && k.ids[s.slot] == s.id, r, out var say, out var tell, out int heard, out bool refused);
            foreach (var t in say) HostSay(s, t);
            if (heard > 0) { nw.Clear(); nw.V(heard); nw.Bool(refused); EvoNet.Current.Send(s, Msg.Heard, nw); netCampWas = null; }
            netCampAt = Mathf.Min(netCampAt, Time.realtimeSinceStartup + 0.05f);
            if (tell == null) return;
            Notify(tell);
            foreach (var o in EvoNet.Current.seats) if (o != s && o.joined) HostSay(o, tell);
        }

        void NetSpecies()
        {
            if (!(EvoNet.Current is EvoNet n) || !n.host || !n.AnyJoined) return;
            nw.Clear(); data.MirrorSpecies(nw, liveRun); n.SendAll(Msg.Species, nw);
        }

        // ============================================================ guest
        bool netPlaying; float netRate = 10f; int netYou = int.MinValue; float handsAt; bool netGift;      // (netGift: the host's own doing needs no answer)

        /// <summary>Loading: our world is made; ask for the host's and put it over ours (StartLiveSteps, before anything is built from it).</summary>
        System.Collections.IEnumerator GuestJoinSteps(ReplayData d)
        {
            Phase("Joining the host's world");
            liveRun.mirror = true;
            EvoNet.Current?.Send(EvoNet.Current.Host, Msg.Ready, new NetWriter());
            while (true)
            {
                var n = EvoNet.Current;
                if (n == null || n.phase == EvoNet.Phase.Over) throw new System.Exception(n?.error ?? "The host is gone.");
                if (n.inbox.Count > 0)
                {
                    var (type, body) = n.inbox.Dequeue();
                    if (type == Msg.Tick) n.ticksWaiting--;
                    if (type != Msg.Join) continue;
                    var r = new NetReader(body);
                    liveRun.MirrorFullRead(r); d.MirrorRead(r, liveRun);
                    break;
                }
                yield return null;
            }
            possess.guest = true; possess.became = GuestBecame; possess.toHost = w => EvoNet.Current?.Send(EvoNet.Current.Host, Msg.Ask, w);
            possess.shapes.Clear();
        }

        /// <summary>The settings to make the planet from, as the host sent them.</summary>
        bool GuestConfig(SimConfig c)
        {
            var n = EvoNet.Current;
            if (!GuestSession || n.inbox.Count == 0 || n.inbox.Peek().type != Msg.World) return false;
            NetConfig(new NetReader(n.inbox.Dequeue().body), c);
            c.custom = null; netGuestLoad = true;
            liveSeed = c.seed;
            return true;
        }

        void GuestFrame(EvoNet n)
        {
            GuestPump(n);
            if (Guest) { playing = netPlaying; noGraphics = false; possess.LayoutStep(liveRun); }
            // into the body the host gave us (or keep watching)
            if (netYou != int.MinValue && ready)
            {
                int id = netYou; netYou = int.MinValue;
                if (id < 0) { netGift = true; try { LetGo(null); } finally { netGift = false; } }
                else if (id != possess.id) { rig.followId = id; netGift = true; try { TakeOver(); } finally { netGift = false; } }
            }
        }

        /// <summary>The messages up to the next tick.</summary>
        void GuestPump(EvoNet n)
        {
            try { while (n.phase == EvoNet.Phase.Up && n.inbox.Count > 0 && n.inbox.Peek().type != Msg.Tick) { var (type, body) = n.inbox.Dequeue(); GuestMessage(type, new NetReader(body)); } }
            catch (System.Exception e) { n.Broken(e); }
        }

        /// <summary>Is there a tick to take (always, when the sim is our own)?</summary>
        bool TickWaits => !liveRun.mirror || EvoNet.Current?.ticksWaiting > 0;

        /// <summary>One tick on: the sim's own, or for a guest the host's next (false: it isn't here yet).</summary>
        bool SimTick()
        {
            if (!liveRun.mirror) { liveRun.Tick(); return true; }
            var n = EvoNet.Current;
            if (n == null || n.phase != EvoNet.Phase.Up) return false;
            GuestPump(n);
            if (n.inbox.Count == 0) return false;
            var (_, body) = n.inbox.Dequeue(); n.ticksWaiting--;
            try { liveRun.MirrorApply(new NetReader(body)); return true; }
            catch (System.Exception e) { n.Broken(e); return false; }
        }

        void GuestMessage(Msg type, NetReader r)
        {
            switch (type)
            {
                case Msg.News: liveRun.MirrorNews(r); break;
                case Msg.Land: liveRun.MirrorLand(r, false); TakeTerraChanges(); break;
                case Msg.Stand: liveRun.MirrorStandChanged(r); break;
                case Msg.Fire: liveRun.MirrorFireRead(r); break;
                case Msg.Species: data.PullLive(liveRun); data.MirrorSpecies(r); BuildTimelineTexture(); break;
                case Msg.Camp: possess.NetCamp(liveRun, r); break;
                case Msg.Tribes: possess.NetTribes(r); break;
                case Msg.Shapes: possess.NetShape(r); break;
                case Msg.Players:
                    netPlayers.Clear();
                    for (int c = r.Count(8); c > 0; c--) { var p = new NetPlayer { name = EvoNet.Clean(r.Str(80), "Player"), id = r.Z() }; p.me = possess.Active && p.id == possess.id; netPlayers.Add(p); }
                    break;
                case Msg.Pace: netPlaying = r.Bool(); netRate = Mathf.Clamp(r.Num(), 0.5f, NetMaxRate); controlSpeedIndex = Mathf.Clamp(r.U8(), 0, CtlSpeeds.Length - 1); break;
                case Msg.Heard: possess.LayoutHeard(r.V()); if (r.Bool()) possess.LayoutAgain(); break;
                case Msg.You: netYou = r.Z(); break;
                case Msg.Say: { var t = r.Str(); t = t.Replace('<', ' '); if (t.Length == 0) break; if (possess.Active) possess.notice = t; else Notify(t); break; }
            }
        }

        /// <summary>How fast a guest's playhead runs (ticks a second): the host's pace, a little quicker or slower to keep a
        /// short run of ticks in hand against the network's unevenness.</summary>
        float GuestRate(float aheadTicks)
        {
            float rate = netRate, want = Mathf.Max(1.5f, rate * 0.12f);
            if (!netPlaying) return aheadTicks > 0f ? Mathf.Max(rate, 10f) : 0f;       // (paused: what's left plays out)
            if (aheadTicks > rate * 2f + 10f) return rate * 6f;                          // (a stall: catch up)
            return rate * Mathf.Clamp(1f + 0.5f * (aheadTicks - want) / Mathf.Max(2f, rate * 0.5f), 0.6f, 1.6f);
        }
        float GuestAhead => (EvoNet.Current?.ticksWaiting ?? 0) + (liveRun.tick - tick);

        void GuestBecame(int id)
        {
            var n = EvoNet.Current;
            if (n == null || netGift) return;
            nw.Clear(); nw.Z(id); n.Send(n.Host, Msg.Be, nw);
        }

        /// <summary>Guest, each frame: our keys and where we look, to the host (20 times a second, and at once when a key's effect changes).</summary>
        void GuestHands()
        {
            var n = EvoNet.Current;
            if (n == null || n.phase != EvoNet.Phase.Up) return;
            ref var k = ref liveRun.k; float now = Time.realtimeSinceStartup;
            if (possess.Active && k.ctrlBreedNow)
            {
                nw.Clear(); nw.Z(k.ctrlMateOn ? k.ctrlMateSlot : -1); nw.Z(k.ctrlMateOn ? (int)k.ctrlMateId : -1); n.Send(n.Host, Msg.Breed, nw);
                k.ctrlBreedNow = false; k.ctrlMateOn = false;
            }
            int bits = (k.ctrlEatOn ? 1 : 0) | (k.ctrlStore ? 2 : 0) | (k.ctrlBreedManual ? 4 : 0) | (k.ctrlBite > 0 ? 8 : 0) | (k.ctrlFly > 0 ? 16 : 0) | (k.ctrlCall > 0 ? 32 : 0);
            if (now < handsAt && bits == handsBits) return;
            handsAt = now + 0.05f; handsBits = bits;
            nw.Clear(); nw.Z(possess.Active ? possess.id : -1);
            nw.F32(k.ctrlTurn); nw.F32(k.ctrlSpeed); nw.F32(k.ctrlBite); nw.F32(k.ctrlFly); nw.F32(k.ctrlCall);
            nw.U8(bits & 7); nw.V(k.ctrlEatOn ? k.ctrlEatPlant : 0); nw.I32(k.ctrlEatOn ? (int)k.ctrlEatUid : 0);
            nw.Vec(possess.Active && possess.Slot >= 0 ? new Vector3((float)k.pos[possess.Slot * 3], (float)k.pos[possess.Slot * 3 + 1], (float)k.pos[possess.Slot * 3 + 2]) : EvoPlanet.ToSim(rig.target));
            n.Send(n.Host, Msg.Hands, nw);
        }
        int handsBits = -1;

        /// <summary>Guest: our line has ended; the host finds us another of its kind.</summary>
        void GuestNeedsBody() { var n = EvoNet.Current; if (n == null) return; Notify("You died. Another of your kind is being found"); n.Send(n.Host, Msg.NeedBody, new NetWriter()); }

        // ============================================================ on screen
        GUIStyle netNameStyle;

        /// <summary>The other players' names over their animals, and the room's code while hosting (top left).</summary>
        void NetGUI()
        {
            var n = EvoNet.Current;
            if (n == null || !ready || data == null || cam == null || !showUI || creatorOpen) return;
            EvoUI.Init();
            netNameStyle ??= new GUIStyle(EvoUI.bold) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };
            if (Event.current.type == EventType.Repaint && !journalOpen && (playing || !liveView))       // (not over the panels)
                foreach (var p in netPlayers)
                {
                    if (p.me || p.id < 0 || (possess.Active && p.id == possess.id)) continue;
                    foreach (var a in animals)
                    {
                        if (a.id != p.id) continue;
                        var wp = creatures.WorldPos(a, rig.target);
                        var sp = cam.WorldToScreenPoint(EvoCreatures.Curved(wp + wp.normalized * 2.2f));
                        if (sp.z <= 0 || sp.z > 260f) break;
                        float w = netNameStyle.CalcSize(new GUIContent(p.name)).x + 18f;
                        var r = new Rect(sp.x - w / 2, Screen.height - sp.y - 22f, w, 22f);
                        EvoUI.Round(r, new Color(0.05f, 0.06f, 0.09f, 0.6f), 11f);
                        EvoUI.Shadowed(r, p.name, netNameStyle, EvoUI.Paper, 1f);
                        break;
                    }
                }
            string text = n.phase == EvoNet.Phase.Over ? n.error : n.host ? n.phase == EvoNet.Phase.Opening ? "Opening…" : $"{n.code}  ·  {n.seats.Count + 1}/{EvoNet.MaxGuests + 1}" : $"{n.Host?.Ping ?? 0} ms";
            if (string.IsNullOrEmpty(text) || OnlineOpen || !liveView) return;       // (watching: on the panel's button)
            float tw = Mathf.Min(420f, netNameStyle.CalcSize(new GUIContent(text)).x + 28f);
            var chip = new Rect(16f, 14f, tw, 28f);
            if (EvoUI.Button(chip, text, new Color(0.05f, 0.06f, 0.09f, 0.6f), EvoUI.centreSmallLight)) Online.OpenTogether();
        }
    }
}
