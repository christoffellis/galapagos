using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using EvolutionReplay.Online;
using EvolutionReplay.Sim;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;

namespace EvolutionReplay.Net
{
    /// <summary>What a message is (its first byte).</summary>
    public enum Msg : byte
    {
        // host to guest
        World = 1, Join, Tick, News, Land, Stand, Fire, Species, Camp, Tribes, Shapes, Players, Pace, You, Say, Heard,
        // guest to host
        Ready = 40, Hands, Breed, Be, NeedBody, Ask,
    }

    /// <summary>The other end of a connection: on the host one per guest, on a guest the host.</summary>
    public sealed class NetSeat
    {
        internal NetPeer link;
        internal string nonce;
        public int index;                                    // host: which guest (0..)
        public string name;
        public bool joined;                                  // host: it has the world, and gets every tick
        // host: what it plays and looks at
        public int slot = -1; public long id = -1; public int lastSpecies = -1;
        public double[] hands = new double[SimKernel.GF_N];
        public bool breed, wantsWorld, wantsBody; public float bodyAt;
        public double x, y, z; public long callReady;        // (when its voice is rested: EvoPossession.Rally)
        public int Ping => link?.Ping ?? 0;
        public int Backlog => link?.GetPacketsCountInReliableQueue(0, true) ?? 0;
    }

    /// <summary>Playing together, peer to peer. The host's game runs the world; guests connect straight to it over UDP
    /// (LiteNetLib). The backend only introduces them (galapagos-backend, /rooms): the host opens a room and gets a short
    /// code, a guest joins with it, and each learns the other's addresses (its public one from a STUN server, and those on
    /// its own network). Both then send to each other at once, which opens most home routers. There is no relay: where a
    /// network refuses that, the guest is told so.
    /// One session at a time (Current); it outlives a scene load, so a guest can join from inside its own world.</summary>
    public sealed class EvoNet : IDisposable, INetEventListener
    {
        public static EvoNet Current;
        public const int Protocol = 3;                       // changes whenever a message does
        static int Version => Protocol * 1000 + SimKernel.NG;
        public const int MaxGuests = SimKernel.GUESTS;

        public enum Phase { Opening, Up, Over }
        public Phase phase { get; private set; }
        public readonly bool host;
        /// <summary>The room's code (the host's once it's open).</summary>
        public string code { get; private set; }
        /// <summary>Why it ended (Over), or what's wrong with the room while hosting; null: nothing.</summary>
        public string error { get; private set; }
        public readonly string name;
        public readonly List<NetSeat> seats = new List<NetSeat>();
        public NetSeat Host => !host && seats.Count > 0 ? seats[0] : null;

        /// <summary>Messages as they come, on the main thread (Tick).</summary>
        public Action<NetSeat, Msg, NetReader> onMessage;
        /// <summary>A guest arrived or left (host).</summary>
        public Action<NetSeat, bool> onSeat;

        // a guest's messages wait here, in order, until its game takes them (it plays them out at a steady pace)
        public readonly Queue<(Msg type, byte[] body)> inbox = new Queue<(Msg, byte[])>();
        public int ticksWaiting;

        readonly NetManager net; readonly NetStun stun = new NetStun();
        IPEndPoint[] stunAt; float stunNext, pollNext, startedAt; int stunTries;
        string roomKey; bool roomBusy;
        readonly bool direct;                                // no room, no STUN (tests, one machine)
        readonly string nonce = Guid.NewGuid().ToString("N");
        readonly List<(IPEndPoint at, float until)> punching = new List<(IPEndPoint, float)>(); float punchNext;
        bool connecting; readonly List<NetPeer> trying = new List<NetPeer>();

        const int MaxPacket = 48 << 20, MaxFromGuest = 1 << 16;
        const float PollEvery = 4f, StunEvery = 20f, PunchFor = 14f;

        EvoNet(bool host, string name, string code, bool direct)
        {
            this.host = host; this.direct = direct; this.code = code;
            this.name = Clean(name, host ? "Host" : "Guest");
            net = new NetManager(this, stun) { IPv6Enabled = false, UpdateTime = 5, DisconnectTimeout = 20000, ReconnectDelay = 500, MaxConnectAttempts = 24, AutoRecycle = true };
            startedAt = Now;
        }

        static float Now => Time.realtimeSinceStartup;
        /// <summary>A player's name as shown: one short line, no markup.</summary>
        public static string Clean(string s, string otherwise)
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in s ?? "") if (!char.IsControl(c) && c != '<' && c != '>' && b.Length < 20) b.Append(c);
            var t = b.ToString().Trim();
            return t.Length > 0 ? t : otherwise;
        }

        // ------------------------------------------------------------ starting
        public static EvoNet HostGame(string name, int directPort = -1)
        {
            Stop();
            var n = Current = new EvoNet(true, name, directPort >= 0 ? "LOCAL" : null, directPort >= 0);
            if (!n.net.Start(Math.Max(0, directPort))) { n.End("Couldn't open a network port."); return n; }
            if (n.direct) n.phase = Phase.Up; else n.FindStun();
            return n;
        }

        public static EvoNet JoinGame(string code, string name, IPEndPoint directTo = null)
        {
            Stop();
            var n = Current = new EvoNet(false, name, directTo != null ? "LOCAL" : (code ?? "").Trim().ToUpperInvariant(), directTo != null);
            if (!n.net.Start()) { n.End("Couldn't open a network port."); return n; }
            if (n.direct) n.ConnectTo(new List<IPEndPoint> { directTo }); else n.FindStun();
            return n;
        }

        public static void Stop() { var c = Current; Current = null; c?.Dispose(); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Fresh() { Stop(); Application.quitting -= Stop; Application.quitting += Stop; }

        async void FindStun()
        {
            var found = new List<IPEndPoint>();
            try
            {
                foreach (var s in NetStun.Servers)
                {
                    int c = s.IndexOf(':'); string at = s.Substring(0, c); int port = int.Parse(s.Substring(c + 1));
                    try { foreach (var ip in await Dns.GetHostAddressesAsync(at)) if (ip.AddressFamily == AddressFamily.InterNetwork) { found.Add(new IPEndPoint(ip, port)); break; } }
                    catch (SocketException) { }
                }
            }
            catch (Exception e) { Debug.LogWarning("[Net] STUN: " + e.Message); }
            stun.Use(found.ToArray()); stunAt = found.ToArray();
        }

        /// <summary>Where we can be reached: the public address first, then those on our own network.</summary>
        List<object> Endpoints()
        {
            var l = new List<object>();
            var pub = stun.seen;
            if (pub != null) l.Add(pub.ToString());
            foreach (var ip in NetUtils.GetLocalIpList(LocalAddrType.IPv4)) if (l.Count < 8 && !l.Contains(ip + ":" + net.LocalPort)) l.Add(ip + ":" + net.LocalPort);
            return l;
        }

        static List<IPEndPoint> Read(object list)
        {
            var l = new List<IPEndPoint>();
            if (list is List<object> o)
                foreach (var e in o)
                {
                    if (l.Count >= 8 || !(e is string s)) continue;
                    int c = s.LastIndexOf(':');
                    if (c > 0 && IPAddress.TryParse(s.Substring(0, c), out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && int.TryParse(s.Substring(c + 1), out int port) && port > 0 && port < 65536)
                        l.Add(new IPEndPoint(ip, port));
                }
            return l;
        }

        // ------------------------------------------------------------ the room
        async void OpenRoom()
        {
            roomBusy = true;
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Api + "/rooms", new Dictionary<string, object> { ["version"] = Version, ["endpoints"] = Endpoints() });
            roomBusy = false;
            if (phase == Phase.Over) return;
            if (!r.Ok || r.Obj == null)
            {   // (once people are playing, a room that can't be opened only keeps new ones out: tried again later)
                if (phase == Phase.Opening) End(r.error ?? "The server gave no room."); else { error = "No one new can join right now."; pollNext = Now + 15f; }
                return;
            }
            code = MiniJson.S(MiniJson.Get(r.Obj, "code")); roomKey = MiniJson.S(MiniJson.Get(r.Obj, "key"));
            phase = Phase.Up; error = null; pollNext = Now + PollEvery;
        }

        async void PollRoom()
        {
            roomBusy = true; pollNext = Now + PollEvery;
            var r = await GalapagosHttp.Send("POST", $"{GalapagosConfig.Api}/rooms/{code}/poll", new Dictionary<string, object> { ["key"] = roomKey });
            roomBusy = false;
            if (phase == Phase.Over) return;
            if (r.status == 404) { OpenRoom(); return; }              // (it ran out while the computer slept: a new code)
            error = r.Ok ? null : "No one new can join right now.";
            if (r.Ok && MiniJson.Get(r.Obj, "guests") is List<object> gs)
                foreach (var g in gs) foreach (var at in Read(g)) if (punching.Count < 64) punching.Add((at, Now + PunchFor));
        }

        async void JoinRoom()
        {
            roomBusy = true;
            var r = await GalapagosHttp.Send("POST", $"{GalapagosConfig.Api}/rooms/{Uri.EscapeDataString(code)}/join", new Dictionary<string, object> { ["endpoints"] = Endpoints() });
            roomBusy = false;
            if (phase == Phase.Over) return;
            if (!r.Ok || r.Obj == null) { End(r.error ?? "No game with that code."); return; }
            if ((int)MiniJson.Lg(MiniJson.Get(r.Obj, "version")) != Version) { End("The host has a different version of the game."); return; }
            ConnectTo(Read(MiniJson.Get(r.Obj, "endpoints")));
        }

        void ConnectTo(List<IPEndPoint> at)
        {
            if (at.Count == 0) { End("The host can't be reached."); return; }
            connecting = true;
            foreach (var e in at)
            {
                var w = new NetDataWriter(); w.Put(code); w.Put(nonce); w.Put(name); w.Put(Version);
                var p = net.Connect(e, w);
                if (p != null && !trying.Contains(p)) trying.Add(p);
            }
        }

        // ------------------------------------------------------------ each frame
        /// <summary>Main thread, while the sim isn't running (the director, each frame, menu included).</summary>
        public void Tick()
        {
            if (phase == Phase.Over) return;
            net.PollEvents();
            if (phase == Phase.Over || direct) return;
            float now = Now;
            // our public address; asked again now and then, which also keeps the router's mapping open
            if (stunAt != null && now >= stunNext)
            {
                foreach (var s in stunAt) net.SendUnconnectedMessage(NetStun.Probe, s);
                stunTries++; stunNext = now + (stun.seen != null ? StunEvery : 0.5f);
            }
            bool ready = stun.seen != null || (stunAt != null && (stunAt.Length == 0 || stunTries > 8)) || now - startedAt > 10f;    // (no STUN: still fine on one network)
            if (host)
            {
                if (!roomBusy) { if (roomKey == null) { if (ready && now >= pollNext) OpenRoom(); } else if (now >= pollNext) PollRoom(); }
                if (punching.Count > 0 && now >= punchNext)
                {
                    punchNext = now + 0.25f;
                    punching.RemoveAll(p => p.until < now);
                    foreach (var p in punching) net.SendUnconnectedMessage(Hello, p.at);
                }
            }
            else if (!connecting && !roomBusy && ready) JoinRoom();
        }
        static readonly byte[] Hello = { 1 };

        // ------------------------------------------------------------ sending
        /// <summary>Send a message, in order and surely (safe from the sim's thread). Big ones are packed.</summary>
        public void Send(NetSeat to, Msg type, NetWriter w) => Send(to, type, w.buf, w.len);
        void Send(NetSeat to, Msg type, byte[] body, int len)
        {
            if (phase == Phase.Over || to?.link == null) return;
            bool zip = len > 500;
            var b = zip ? NetZip.Pack(body, len) : body; int n = zip ? b.Length : len;
            var m = new byte[n + 1];
            m[0] = (byte)((byte)type | (zip ? 128 : 0));
            Buffer.BlockCopy(b, 0, m, 1, n);
            to.link.Send(m, DeliveryMethod.ReliableOrdered);
            sent += m.Length;
        }
        /// <summary>To every guest who has the world.</summary>
        public void SendAll(Msg type, NetWriter w) { foreach (var s in seats) if (s.joined) Send(s, type, w); }
        /// <summary>Bytes sent so far (diagnostics).</summary>
        public long sent;
        public bool AnyJoined { get { foreach (var s in seats) if (s.joined) return true; return false; } }

        public void Kick(NetSeat s, string why) { var w = new NetDataWriter(); w.Put(why); if (s.link != null) net.DisconnectPeer(s.link, w); }

        // ------------------------------------------------------------ the end
        void End(string why)
        {
            if (phase == Phase.Over) return;
            phase = Phase.Over; error = why;
            if (roomKey != null) { _ = GalapagosHttp.Send("POST", $"{GalapagosConfig.Api}/rooms/{code}/close", new Dictionary<string, object> { ["key"] = roomKey }); roomKey = null; }
            net.Stop(true);
        }
        public void Dispose() => End(null);

        // ------------------------------------------------------------ LiteNetLib
        void INetEventListener.OnConnectionRequest(ConnectionRequest q)
        {
            void No(string why) { var w = new NetDataWriter(); w.Put(why); q.Reject(w); }
            if (!host || !q.Data.TryGetString(out string c) || c != code || !q.Data.TryGetString(out string nn) || nn.Length != 32
                || !q.Data.TryGetString(out string who) || !q.Data.TryGetInt(out int v)) { q.RejectForce(); return; }
            foreach (var s in seats) if (s.nonce == nn) { q.Reject(); return; }              // (it tries several of our addresses; one is enough)
            if (v != Version) { No("The host has a different version of the game."); return; }
            if (seats.Count >= MaxGuests) { No("That game is full."); return; }
            int at = 0; while (seats.Exists(s => s.index == at)) at++;
            var seat = new NetSeat { index = at, name = Clean(who, "Guest"), nonce = nn };
            seat.link = q.Accept(); seat.link.Tag = seat;
            seats.Add(seat);
        }

        void INetEventListener.OnPeerConnected(NetPeer p)
        {
            if (host) { if (p.Tag is NetSeat s) onSeat?.Invoke(s, true); return; }
            if (seats.Count > 0) { net.DisconnectPeerForce(p); return; }
            var h = new NetSeat { link = p, name = "Host" }; p.Tag = h; seats.Add(h);
            foreach (var t in trying) if (t != p) net.DisconnectPeerForce(t);
            trying.Clear();
            phase = Phase.Up;
        }

        void INetEventListener.OnPeerDisconnected(NetPeer p, DisconnectInfo info)
        {
            if (phase == Phase.Over) return;
            if (p.Tag is NetSeat s && seats.Remove(s))
            {
                s.link = null;
                if (host) { onSeat?.Invoke(s, false); return; }
                string why = null; if (info.AdditionalData != null && !info.AdditionalData.EndOfData) info.AdditionalData.TryGetString(out why);
                End(!string.IsNullOrEmpty(why) ? Clip(why) : info.Reason == DisconnectReason.Timeout ? "The connection to the host was lost." : "The host closed the game.");
                return;
            }
            if (host || !trying.Remove(p)) return;
            if (info.Reason == DisconnectReason.ConnectionRejected && info.AdditionalData != null && info.AdditionalData.TryGetString(out var no) && !string.IsNullOrEmpty(no)) { End(Clip(no)); return; }
            if (trying.Count == 0 && seats.Count == 0) End("Couldn't connect. One of the two networks blocks direct connections.");
        }
        static string Clip(string s) => s.Length > 120 ? s.Substring(0, 120) : s;

        void INetEventListener.OnNetworkReceive(NetPeer p, NetPacketReader r, byte channel, DeliveryMethod how)
        {
            if (!(p.Tag is NetSeat s) || r.AvailableBytes < 1) return;
            try
            {
                if (host && r.AvailableBytes > MaxFromGuest) throw NetReader.Bad("too big");           // (a guest has little to say)
                int head = r.GetByte(), n = r.AvailableBytes; var type = (Msg)(head & 127);
                var body = (head & 128) != 0 ? NetZip.Unpack(r.RawData, r.Position, n, host ? MaxFromGuest : MaxPacket) : r.GetRemainingBytes();
                if (host) { onMessage?.Invoke(s, type, new NetReader(body)); return; }
                inbox.Enqueue((type, body)); if (type == Msg.Tick) ticksWaiting++;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] {s.name}: {e.Message}");
                if (host) Kick(s, "The host couldn't read a message."); else End("A message from the host couldn't be read.");
            }
        }

        /// <summary>A guest's game couldn't make sense of a message: leave.</summary>
        public void Broken(Exception e) { Debug.LogException(e); End("The host's world couldn't be read."); }

        void INetEventListener.OnNetworkError(IPEndPoint at, SocketError e) { }
        void INetEventListener.OnNetworkReceiveUnconnected(IPEndPoint at, NetPacketReader r, UnconnectedMessageType t) { }
        void INetEventListener.OnNetworkLatencyUpdate(NetPeer p, int ms) { }
    }
}
