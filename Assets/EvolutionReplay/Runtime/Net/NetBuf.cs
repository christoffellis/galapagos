using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace EvolutionReplay.Net
{
    /// <summary>A message being written: little-endian, with variable-length ints (most counts and gaps fit a byte).</summary>
    public sealed class NetWriter
    {
        public byte[] buf = new byte[4096];
        public int len;
        public void Clear() => len = 0;
        void Need(int n) { if (len + n > buf.Length) Array.Resize(ref buf, Math.Max(buf.Length * 2, len + n)); }
        public void U8(int v) { Need(1); buf[len++] = (byte)v; }
        public void Bool(bool v) => U8(v ? 1 : 0);
        public void U16(int v) { Need(2); buf[len++] = (byte)v; buf[len++] = (byte)(v >> 8); }
        public void S16(int v) => U16(v & 0xffff);
        public void I32(int v) { Need(4); buf[len++] = (byte)v; buf[len++] = (byte)(v >> 8); buf[len++] = (byte)(v >> 16); buf[len++] = (byte)(v >> 24); }
        public void F32(float v) => I32(BitConverter.SingleToInt32Bits(v));
        public void F32(double v) => F32((float)v);
        /// <summary>An unsigned int, 7 bits a byte.</summary>
        public void V(int v) { uint u = (uint)v; while (u >= 128) { U8((int)(u & 127 | 128)); u >>= 7; } U8((int)u); }
        /// <summary>A signed int, small either way of zero being short.</summary>
        public void Z(int v) => V(v << 1 ^ v >> 31);
        public void Vec(Vector3 v) { F32(v.x); F32(v.y); F32(v.z); }
        public void Str(string s) { var b = Encoding.UTF8.GetBytes(s ?? ""); V(b.Length); Raw(b, b.Length); }
        public void Raw(Array a, int bytes) { Need(bytes); Buffer.BlockCopy(a, 0, buf, len, bytes); len += bytes; }
        public void Block(byte[] b) { V(b.Length); Raw(b, b.Length); }
        public byte[] ToArray() { var b = new byte[len]; Buffer.BlockCopy(buf, 0, b, 0, len); return b; }
    }

    /// <summary>A message being read. It came over the network: every read is checked against its end, every count against
    /// a limit the caller gives, and anything wrong throws (the session drops that peer).</summary>
    public sealed class NetReader
    {
        readonly byte[] b; int at; readonly int end;
        public NetReader(byte[] bytes, int from = 0, int count = -1) { b = bytes; at = from; end = count < 0 ? bytes.Length : from + count; }
        public int Left => end - at;
        public static Exception Bad(string what) => new InvalidDataException("bad message: " + what);
        void Need(int n) { if (n < 0 || at + n > end) throw Bad("too short"); }
        public int U8() { Need(1); return b[at++]; }
        public bool Bool() => U8() != 0;
        public int U16() { Need(2); int v = b[at] | b[at + 1] << 8; at += 2; return v; }
        public int S16() => (short)U16();
        public int S8() => (sbyte)U8();
        public int I32() { Need(4); int v = b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24; at += 4; return v; }
        public float F32() => BitConverter.Int32BitsToSingle(I32());
        /// <summary>A float that must be a real number.</summary>
        public float Num() { float f = F32(); if (float.IsNaN(f) || float.IsInfinity(f)) throw Bad("not a number"); return f; }
        public int V() { uint u = 0; for (int s = 0; s < 35; s += 7) { int c = U8(); u |= (uint)(c & 127) << s; if (c < 128) return (int)u; } throw Bad("long int"); }
        public int Z() { uint u = (uint)V(); return (int)(u >> 1) ^ -(int)(u & 1); }
        /// <summary>A count or an index below a limit.</summary>
        public int Count(int max) { int v = V(); if (v < 0 || v > max) throw Bad($"count {v} of {max}"); return v; }
        public int Index(int size) { int v = V(); if (v < 0 || v >= size) throw Bad($"index {v} of {size}"); return v; }
        public Vector3 Vec() => new Vector3(Num(), Num(), Num());
        public string Str(int max = 400) { int n = Count(max); Need(n); var s = Encoding.UTF8.GetString(b, at, n); at += n; return s; }
        public void Raw(Array a, int bytes) { Need(bytes); Buffer.BlockCopy(b, at, a, 0, bytes); at += bytes; }
        public byte[] Rest() { var a = new byte[Left]; Raw(a, a.Length); return a; }
        public byte[] Block(int max) { var a = new byte[Count(max)]; Raw(a, a.Length); return a; }
    }

    public static class NetZip
    {
        public static byte[] Pack(byte[] src, int len)
        {
            using var ms = new MemoryStream(len / 3 + 64);
            using (var z = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(src, 0, len);
            return ms.ToArray();
        }

        /// <summary>Unpack, refusing anything that swells past max bytes.</summary>
        public static byte[] Unpack(byte[] src, int from, int count, int max)
        {
            using var z = new DeflateStream(new MemoryStream(src, from, count, false), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var tmp = new byte[1 << 16]; int n;
            while ((n = z.Read(tmp, 0, tmp.Length)) > 0) { if (ms.Length + n > max) throw NetReader.Bad("too big"); ms.Write(tmp, 0, n); }
            return ms.ToArray();
        }
    }
}
