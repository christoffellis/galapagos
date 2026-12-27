using System;
using System.Net;
using LiteNetLib.Layers;

namespace EvolutionReplay.Net
{
    /// <summary>Learns this socket's address as the internet sees it (STUN, RFC 5389), over the game's own socket: the
    /// router's mapping that answers is the one a guest will reach us through. It sits under LiteNetLib as a packet layer:
    /// a probe goes out as a STUN request, and answers never reach the library.</summary>
    sealed class NetStun : PacketLayerBase
    {
        public static readonly string[] Servers = { "stun.cloudflare.com:3478", "stun.l.google.com:19302" };
        /// <summary>What a probe is sent as (SendUnconnectedMessage), so the buffer has room for the request: replaced here.</summary>
        public static readonly byte[] Probe = new byte[32];
        const uint Cookie = 0x2112A442;

        readonly byte[] txn = Guid.NewGuid().ToByteArray();              // 12 used: an answer must carry them back
        volatile IPEndPoint[] servers = Array.Empty<IPEndPoint>();
        /// <summary>Our address as the internet sees it (null until a server answers).</summary>
        public volatile IPEndPoint seen;

        public NetStun() : base(0) { }
        public void Use(IPEndPoint[] at) => servers = at;
        bool IsServer(IPEndPoint e) { foreach (var s in servers) if (s.Port == e.Port && s.Address.Equals(e.Address)) return true; return false; }

        public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
        {
            if (length < 20 || !IsServer(endPoint)) return;
            Array.Clear(data, offset, 20);
            data[offset + 1] = 1;                                        // a binding request, no attributes
            for (int i = 0; i < 4; i++) data[offset + 4 + i] = (byte)(Cookie >> 24 - 8 * i);
            Buffer.BlockCopy(txn, 0, data, offset + 8, 12);
            length = 20;
        }

        public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length)
        {
            if (!IsServer(endPoint)) return;
            var at = Parse(data, length, txn);
            if (at != null) seen = at;
            length = 0;                                                  // (nothing else comes from there)
        }

        /// <summary>The mapped IPv4 address in a STUN answer to our request, or null.</summary>
        public static IPEndPoint Parse(byte[] d, int n, byte[] txn)
        {
            if (n < 20 || d[0] != 1 || d[1] != 1) return null;
            for (int i = 0; i < 4; i++) if (d[4 + i] != (byte)(Cookie >> 24 - 8 * i)) return null;
            for (int i = 0; i < 12; i++) if (d[8 + i] != txn[i]) return null;
            for (int o = 20; o + 4 <= n;)
            {
                int type = d[o] << 8 | d[o + 1], len = d[o + 2] << 8 | d[o + 3], v = o + 4;
                if (v + len > n) return null;
                if ((type == 0x0020 || type == 0x0001) && len >= 8 && d[v + 1] == 1)
                {   // XOR-MAPPED-ADDRESS (or, from old servers, the plain one)
                    bool x = type == 0x0020;
                    int port = (d[v + 2] << 8 | d[v + 3]) ^ (x ? (int)(Cookie >> 16) : 0);
                    var ip = new byte[4];
                    for (int i = 0; i < 4; i++) ip[i] = (byte)(d[v + 4 + i] ^ (x ? (byte)(Cookie >> 24 - 8 * i) : 0));
                    return new IPEndPoint(new IPAddress(ip), port);
                }
                o = v + (len + 3 & ~3);
            }
            return null;
        }
    }
}
