// The save file's own format (SimRun.Save, ReplayData.Save, EvoPossession.Save, EvoReplayDirector.Save).
//
// Two parts:
// - the graph (SaveGraph): managed state, walked field by field and written by name, so a field added later is simply
//   missing from an older save (it keeps the value a new world gives it) and one that was taken away is stepped over.
//   Everything a class holds is saved unless SaveRules.Skip names it (it's worked out again, or only matters on screen)
//   or it is of a kind that can't be saved (delegates, files, tasks, meshes, native arrays).
// - the store (SaveStore): the kernel's arrays, by name. Animals are written only for the slots someone lives in.
//
// What keeps it small: numbers are stored as floats (the sim's doubles carry far more digits than matter), bytes of equal
// weight go together (Shuffle: the high bytes of similar numbers are alike), whole numbers as steps from the one before;
// and genomes and brains, most of the file, as what differs from the most alike animal already written (Relatives): kin
// share most of theirs. Then the lot is deflated. exact: no rounding at all, for checking that a loaded world runs on as
// the saved one would have (SaveCheck).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using EvolutionReplay.Net;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay.Sim
{
    // ==================================================================================================== arrays of numbers
    /// <summary>Arrays of plain numbers, packed for deflate.</summary>
    static class SavePack
    {
        public static readonly Dictionary<Type, (string sig, int size)> Prim = new Dictionary<Type, (string, int)>
        {
            [typeof(bool)] = ("b1", 1), [typeof(byte)] = ("u1", 1), [typeof(sbyte)] = ("i1", 1), [typeof(short)] = ("i2", 2), [typeof(ushort)] = ("u2", 2),
            [typeof(int)] = ("i4", 4), [typeof(uint)] = ("u4", 4), [typeof(long)] = ("i8", 8), [typeof(ulong)] = ("u8", 8), [typeof(float)] = ("f4", 4), [typeof(double)] = ("f8", 8),
        };
        public static int SizeOf(string sig) => sig[1] - '0';

        /// <summary>Past this a float no longer holds every whole number (ids, ticks): such an array stays double.</summary>
        const double FloatWhole = 1.6e7;

        public static void Write(NetWriter o, Array a, bool exact)
        {
            int n = a.Length; var t = a.GetType().GetElementType(); int size = Prim[t].size;
            o.V(n);
            bool narrow = false;
            if (t == typeof(double))
            {
                if (a.Rank > 1) { var flat = new double[n]; Buffer.BlockCopy(a, 0, flat, 0, n * 8); a = flat; }
                var d = (double[])a; narrow = !exact;
                for (int i = 0; i < n && narrow; i++) if (!(Math.Abs(d[i]) < FloatWhole) && !double.IsNaN(d[i]) && !double.IsInfinity(d[i])) narrow = false;
                o.U8(narrow ? 4 : 8);
                if (narrow) { var f = new float[n]; for (int i = 0; i < n; i++) f[i] = (float)d[i]; a = f; size = 4; }
            }
            var b = new byte[n * size];
            if (t == typeof(int)) { var v = new int[n]; Buffer.BlockCopy(a, 0, v, 0, n * 4); int p = 0; for (int i = 0; i < n; i++) { int c = v[i]; v[i] = unchecked(c - p); p = c; } a = v; }
            else if (t == typeof(long)) { var v = new long[n]; Buffer.BlockCopy(a, 0, v, 0, n * 8); long p = 0; for (int i = 0; i < n; i++) { long c = v[i]; v[i] = unchecked(c - p); p = c; } a = v; }
            Buffer.BlockCopy(a, 0, b, 0, b.Length);
            var s = Shuffle(b, size, false); o.Raw(s, s.Length);
        }

        public static Array Read(NetReader r, Type t)
        {
            int n = r.V(), size = Prim[t].size, stored = size;
            if (t == typeof(double)) { stored = r.U8(); if (stored != 4 && stored != 8) throw NetReader.Bad("number size"); }
            if (n < 0 || (long)n * stored > r.Left) throw NetReader.Bad("array length");
            var s = new byte[n * stored]; r.Raw(s, s.Length);
            var b = Shuffle(s, stored, true);
            if (t == typeof(double) && stored == 4)
            {
                var f = new float[n]; Buffer.BlockCopy(b, 0, f, 0, b.Length);
                var d = new double[n]; for (int i = 0; i < n; i++) d[i] = f[i];
                return d;
            }
            var a = Array.CreateInstance(t, n);
            Buffer.BlockCopy(b, 0, a, 0, b.Length);
            // (by the type asked for: to the runtime a uint[] is an int[] too)
            if (t == typeof(int)) { var v = (int[])a; for (int i = 1; i < n; i++) v[i] = unchecked(v[i] + v[i - 1]); }
            else if (t == typeof(long)) { var l = (long[])a; for (int i = 1; i < n; i++) l[i] = unchecked(l[i] + l[i - 1]); }
            return a;
        }

        public static void Skip(NetReader r, string sig)
        {
            int n = r.V(), size = sig == "f8" ? r.U8() : SizeOf(sig);
            if (n < 0 || (long)n * size > r.Left) throw NetReader.Bad("array length");
            r.Raw(new byte[n * size], n * size);
        }

        /// <summary>All the numbers' first bytes, then all their second ones, and so on (back: the other way).</summary>
        public static byte[] Shuffle(byte[] a, int size, bool back)
        {
            if (size == 1) return a;
            int n = a.Length / size; var o = new byte[a.Length];
            for (int p = 0; p < size; p++)
            {
                int at = p * n;
                if (back) for (int i = 0, j = p; i < n; i++, j += size) o[j] = a[at + i];
                else for (int i = 0, j = p; i < n; i++, j += size) o[at + i] = a[j];
            }
            return o;
        }
    }

    // ==================================================================================================== managed state
    /// <summary>What of a class isn't saved. Anything not named here is (if its kind can be).</summary>
    public static class SaveRules
    {
        static readonly Dictionary<Type, HashSet<string>> skip = new Dictionary<Type, HashSet<string>>();
        public static void Skip(Type t, string names)
        {
            lock (skip)
            {
                if (!skip.TryGetValue(t, out var s)) skip[t] = s = new HashSet<string>();
                foreach (var n in names.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)) s.Add(n);
            }
        }
        public static bool Skipped(FieldInfo f) { lock (skip) return skip.TryGetValue(f.DeclaringType, out var s) && s.Contains(f.Name); }
        /// <summary>The names skipped of a class (SaveCheck: each must still exist).</summary>
        public static List<string> Names(Type t) { lock (skip) return skip.TryGetValue(t, out var s) ? new List<string>(s) : new List<string>(); }
        public static List<Type> Types { get { lock (skip) return new List<Type>(skip.Keys); } }
    }

    static class SaveTypes
    {
        static readonly Dictionary<Type, int> Raw = new Dictionary<Type, int>
        {
            [typeof(Vector2)] = 2, [typeof(Vector3)] = 3, [typeof(Vector4)] = 4, [typeof(Quaternion)] = 4, [typeof(Color)] = 4, [typeof(Matrix4x4)] = 16,
        };
        static readonly Dictionary<Type, string> sigs = new Dictionary<Type, string>();
        static readonly Dictionary<Type, List<(string name, string sig, FieldInfo f)>> fields = new Dictionary<Type, List<(string, string, FieldInfo)>>();

        /// <summary>How a type is written, as a short text (null: it can't be). Primitives "i4", raw floats "r3", array "[x",
        /// 2-D array "Mx", list "Lx", set "Hx", dictionary "Dxy", nullable "Nx", text "s", class "C{name}", struct "T{name}".</summary>
        public static string Sig(Type t)
        {
            lock (sigs)
            {
                if (sigs.TryGetValue(t, out var s)) return s;
                return sigs[t] = Make(t);
            }
        }

        static string Make(Type t)
        {
            if (t.IsEnum) return Sig(Enum.GetUnderlyingType(t));
            if (SavePack.Prim.TryGetValue(t, out var p)) return p.sig;
            if (t == typeof(string)) return "s";
            if (Raw.TryGetValue(t, out int n)) return "r" + (char)('a' + n);
            if (t.IsArray) { var e = Sig(t.GetElementType()); return e == null || t.GetArrayRank() > 2 || (t.GetArrayRank() == 2 && !SavePack.Prim.ContainsKey(t.GetElementType())) ? null : (t.GetArrayRank() == 2 ? "M" : "[") + e; }
            if (t.IsGenericType)
            {
                var g = t.GetGenericTypeDefinition(); var a = t.GetGenericArguments();
                if (g == typeof(List<>)) return One("L", a[0]);
                if (g == typeof(HashSet<>)) return One("H", a[0]);
                if (g == typeof(Nullable<>)) return One("N", a[0]);
                if (g == typeof(Dictionary<,>)) { string k = Sig(a[0]), v = Sig(a[1]); return k == null || v == null ? null : "D" + k + v; }
            }
            if (t.IsAbstract || t.IsInterface || t.IsPointer || t.IsPrimitive || typeof(Delegate).IsAssignableFrom(t) || typeof(UnityEngine.Object).IsAssignableFrom(t)) return null;
            string ns = t.Namespace ?? "";
            bool ours = ns.StartsWith("EvolutionReplay", StringComparison.Ordinal) && !ns.StartsWith("EvolutionReplay.Net", StringComparison.Ordinal);
            bool plain = t.IsValueType && ns.StartsWith("System", StringComparison.Ordinal) && t.IsGenericType && (t.Name.StartsWith("ValueTuple", StringComparison.Ordinal) || t.Name.StartsWith("KeyValuePair", StringComparison.Ordinal));
            if (!ours && !plain && t != typeof(System.Random)) return null;
            if (plain) foreach (var a in t.GetGenericArguments()) if (Sig(a) == null) return null;
            return (t.IsValueType ? "T{" : "C{") + t + "}";
        }
        static string One(string p, Type a) { var s = Sig(a); return s == null ? null : p + s; }

        /// <summary>The fields saved of a class, those it inherits too.</summary>
        public static List<(string name, string sig, FieldInfo f)> Fields(Type t)
        {
            lock (fields)
            {
                if (fields.TryGetValue(t, out var l)) return l;
                l = new List<(string, string, FieldInfo)>();
                for (var b = t; b != null && b != typeof(object) && b != typeof(ValueType); b = b.BaseType)
                    foreach (var f in b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (SaveRules.Skipped(f)) continue;
                        var s = Sig(f.FieldType);
                        if (s != null) l.Add((f.Name, s, f));
                    }
                return fields[t] = l;
            }
        }
        public static int RawFloats(string sig) => sig[1] - 'a';
    }

    sealed class SaveSame : IEqualityComparer<object>
    {
        bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
        int IEqualityComparer<object>.GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }

    /// <summary>Writes managed objects by their fields (see the top of the file). The same object met twice is written once.</summary>
    public sealed class SaveGraphWriter
    {
        public readonly NetWriter o = new NetWriter();
        readonly bool exact;
        readonly Dictionary<object, int> seen = new Dictionary<object, int>(new SaveSame());
        readonly HashSet<string> known = new HashSet<string>();
        /// <summary>Set to learn what takes the room (SaveCheck): bytes per field of the objects at the top.</summary>
        public Dictionary<string, int> sizes;
        int depth;
        public SaveGraphWriter(bool exact) { this.exact = exact; }

        /// <summary>Anything whose kind can be saved.</summary>
        public void Put<T>(T v) => Value(typeof(T), v);

        void Value(Type t, object v)
        {
            if (t.IsEnum) { t = Enum.GetUnderlyingType(t); v = Convert.ChangeType(v, t); }
            if (SavePack.Prim.ContainsKey(t)) { Number(t, v); return; }
            if (t == typeof(string)) { o.Bool(v != null); if (v != null) o.Str((string)v); return; }
            switch (v)
            {
                case Vector2 a when t == typeof(Vector2): o.F32(a.x); o.F32(a.y); return;
                case Vector3 a when t == typeof(Vector3): o.Vec(a); return;
                case Vector4 a when t == typeof(Vector4): o.F32(a.x); o.F32(a.y); o.F32(a.z); o.F32(a.w); return;
                case Quaternion a when t == typeof(Quaternion): o.F32(a.x); o.F32(a.y); o.F32(a.z); o.F32(a.w); return;
                case Color a when t == typeof(Color): o.F32(a.r); o.F32(a.g); o.F32(a.b); o.F32(a.a); return;
                case Matrix4x4 a when t == typeof(Matrix4x4): for (int i = 0; i < 16; i++) o.F32(a[i]); return;
            }
            string sig = SaveTypes.Sig(t) ?? throw new InvalidOperationException("save: can't write a " + t);
            char c = sig[0];
            if (c == 'T') { Fields(t, v); return; }
            if (c == 'C')
            {
                if (v == null) { o.V(0); return; }
                if (seen.TryGetValue(v, out int id)) { o.V(id); return; }
                if (v.GetType() != t) throw new InvalidOperationException($"save: a {v.GetType()} in a field for {t}");
                seen[v] = id = seen.Count + 1; o.V(id);
                Fields(t, v); return;
            }
            o.Bool(v != null);
            if (v == null) return;
            switch (c)
            {
                case 'N': Value(t.GetGenericArguments()[0], v); return;
                case 'M': { var a = (Array)v; o.V(a.GetLength(0)); o.V(a.GetLength(1)); SavePack.Write(o, a, exact); return; }
                case '[':
                {
                    var a = (Array)v; var e = t.GetElementType();
                    if (SavePack.Prim.ContainsKey(e)) { SavePack.Write(o, a, exact); return; }
                    o.V(a.Length); foreach (var x in a) Value(e, x);
                    return;
                }
                case 'L':
                {
                    var l = (IList)v; var e = t.GetGenericArguments()[0];
                    if (SavePack.Prim.ContainsKey(e)) { var a = Array.CreateInstance(e, l.Count); l.CopyTo(a, 0); SavePack.Write(o, a, exact); return; }
                    o.V(l.Count); foreach (var x in l) Value(e, x);
                    return;
                }
                case 'H':
                {
                    var e = t.GetGenericArguments()[0]; var l = new List<object>(); foreach (var x in (IEnumerable)v) l.Add(x);
                    o.V(l.Count); foreach (var x in l) Value(e, x);
                    return;
                }
                case 'D':
                {
                    var d = (IDictionary)v; var a = t.GetGenericArguments(); o.V(d.Count);
                    foreach (DictionaryEntry x in d) { Value(a[0], x.Key); Value(a[1], x.Value); }
                    return;
                }
            }
        }

        void Number(Type t, object v)
        {
            if (t == typeof(bool)) o.Bool((bool)v);
            else if (t == typeof(byte)) o.U8((byte)v);
            else if (t == typeof(sbyte)) o.U8((sbyte)v);
            else if (t == typeof(short)) o.S16((short)v);
            else if (t == typeof(ushort)) o.U16((ushort)v);
            else if (t == typeof(int)) o.I32((int)v);
            else if (t == typeof(uint)) o.I32(unchecked((int)(uint)v));
            else if (t == typeof(float)) o.F32((float)v);
            else
            {
                long l = v is double d ? BitConverter.DoubleToInt64Bits(d) : v is ulong u ? unchecked((long)u) : (long)v;
                o.I32(unchecked((int)l)); o.I32((int)(l >> 32));
            }
        }

        void Fields(Type t, object v)
        {
            var fs = SaveTypes.Fields(t);
            if (known.Add(t.ToString())) { o.V(fs.Count); foreach (var f in fs) { o.Str(f.name); o.Str(f.sig); } }
            depth++;
            foreach (var f in fs)
            {
                int at = o.len;
                Value(f.f.FieldType, f.f.GetValue(v));
                if (sizes != null && depth == 1) sizes[t.Name + "." + f.name] = o.len - at;
            }
            depth--;
        }
    }

    /// <summary>Reads what SaveGraphWriter wrote. Into what's there already where it can't be replaced (readonly fields).</summary>
    public sealed class SaveGraphReader
    {
        readonly NetReader r;
        readonly List<object> seen = new List<object> { null };
        readonly Dictionary<string, List<(string name, string sig, FieldInfo f)>> known = new Dictionary<string, List<(string, string, FieldInfo)>>();
        const int MaxText = 1 << 20;
        public SaveGraphReader(NetReader r) { this.r = r; }

        public T Get<T>() => (T)Value(typeof(T), null);
        /// <summary>Into this object (its fields that weren't saved stay as they are).</summary>
        public void Into<T>(T into) where T : class => Value(typeof(T), into);

        object Value(Type t, object into)
        {
            if (t.IsEnum) return Enum.ToObject(t, Number(Enum.GetUnderlyingType(t)));
            if (SavePack.Prim.ContainsKey(t)) return Number(t);
            if (t == typeof(string)) return r.Bool() ? r.Str(MaxText) : null;
            if (t == typeof(Vector2)) return new Vector2(r.F32(), r.F32());
            if (t == typeof(Vector3)) return new Vector3(r.F32(), r.F32(), r.F32());
            if (t == typeof(Vector4)) return new Vector4(r.F32(), r.F32(), r.F32(), r.F32());
            if (t == typeof(Quaternion)) return new Quaternion(r.F32(), r.F32(), r.F32(), r.F32());
            if (t == typeof(Color)) return new Color(r.F32(), r.F32(), r.F32(), r.F32());
            if (t == typeof(Matrix4x4)) { var m = new Matrix4x4(); for (int i = 0; i < 16; i++) m[i] = r.F32(); return m; }
            string sig = SaveTypes.Sig(t) ?? throw NetReader.Bad("type " + t);
            char c = sig[0];
            if (c == 'T') { object b = Activator.CreateInstance(t); Fields(t, t.ToString(), b); return b; }
            if (c == 'C')
            {
                int id = r.V();
                if (id < seen.Count) { if (id < 0) throw NetReader.Bad("object"); return seen[id]; }
                if (id != seen.Count) throw NetReader.Bad("object");
                var v = into ?? Create(t);
                seen.Add(v); Fields(t, t.ToString(), v);
                return v;
            }
            if (!r.Bool()) return null;
            switch (c)
            {
                case 'N': return Value(t.GetGenericArguments()[0], null);
                case 'M':
                {
                    int w = r.V(), h = r.V(); var e = t.GetElementType(); var flat = SavePack.Read(r, e); int size = SavePack.Prim[e].size;
                    if (w < 0 || h < 0 || (long)w * h != flat.Length) throw NetReader.Bad("grid");
                    if (into is Array m) { if (m.GetLength(1) == h) Buffer.BlockCopy(flat, 0, m, 0, Math.Min(m.Length, flat.Length) * size); return m; }
                    var a = Array.CreateInstance(e, w, h); Buffer.BlockCopy(flat, 0, a, 0, flat.Length * size); return a;
                }
                case '[':
                {
                    var e = t.GetElementType(); Array a;
                    if (SavePack.Prim.ContainsKey(e)) a = SavePack.Read(r, e);
                    else { int n = Many(); var l = new List<object>(); for (int i = 0; i < n; i++) l.Add(Value(e, null)); a = Array.CreateInstance(e, n); for (int i = 0; i < n; i++) a.SetValue(l[i], i); }
                    if (into is Array had) { Array.Copy(a, had, Math.Min(a.Length, had.Length)); return had; }      // (as many as both have: a list of kinds may have grown)
                    return a;
                }
                case 'L':
                {
                    var l = (IList)(into ?? Activator.CreateInstance(t)); var e = t.GetGenericArguments()[0]; l.Clear();
                    if (SavePack.Prim.ContainsKey(e)) { foreach (var x in SavePack.Read(r, e)) l.Add(x); return l; }
                    for (int n = Many(); n > 0; n--) l.Add(Value(e, null));
                    return l;
                }
                case 'H':
                {
                    var s = into ?? Activator.CreateInstance(t); var e = t.GetGenericArguments()[0]; int n = Many();
                    if (s is HashSet<long> hl) { hl.Clear(); for (; n > 0; n--) hl.Add((long)Value(e, null)); return s; }
                    if (s is HashSet<int> hi) { hi.Clear(); for (; n > 0; n--) hi.Add((int)Value(e, null)); return s; }
                    t.GetMethod("Clear").Invoke(s, null); var add = t.GetMethod("Add"); var one = new object[1];
                    for (; n > 0; n--) { one[0] = Value(e, null); add.Invoke(s, one); }
                    return s;
                }
                default:
                {
                    var d = (IDictionary)(into ?? Activator.CreateInstance(t)); var a = t.GetGenericArguments(); d.Clear();
                    for (int n = Many(); n > 0; n--) { var k = Value(a[0], null); d[k] = Value(a[1], null); }
                    return d;
                }
            }
        }

        int Many() { int n = r.V(); if (n < 0 || n > r.Left) throw NetReader.Bad("count"); return n; }

        static object Create(Type t) =>
            t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null ? Activator.CreateInstance(t, true) : FormatterServices.GetUninitializedObject(t);

        object Number(Type t)
        {
            if (t == typeof(bool)) return r.Bool();
            if (t == typeof(byte)) return (byte)r.U8();
            if (t == typeof(sbyte)) return (sbyte)r.S8();
            if (t == typeof(short)) return (short)r.S16();
            if (t == typeof(ushort)) return (ushort)r.U16();
            if (t == typeof(int)) return r.I32();
            if (t == typeof(uint)) return unchecked((uint)r.I32());
            if (t == typeof(float)) return r.F32();
            uint lo = unchecked((uint)r.I32()); long l = (long)r.I32() << 32 | lo;
            return t == typeof(double) ? BitConverter.Int64BitsToDouble(l) : t == typeof(ulong) ? (object)unchecked((ulong)l) : l;
        }

        /// <summary>The fields as the save lists them, each with ours of that name and kind (null: we have none).</summary>
        List<(string name, string sig, FieldInfo f)> Schema(string name, Type t)
        {
            if (known.TryGetValue(name, out var l)) return l;
            l = new List<(string, string, FieldInfo)>();
            var ours = t != null ? SaveTypes.Fields(t) : null;
            for (int n = Many(); n > 0; n--)
            {
                string fn = r.Str(MaxText), fs = r.Str(MaxText);
                l.Add((fn, fs, ours?.Find(q => q.name == fn && q.sig == fs).f));
            }
            return known[name] = l;
        }

        void Fields(Type t, string name, object v)
        {
            foreach (var f in Schema(name, t))
            {
                if (f.f == null) { int at = 0; Skip(f.sig, ref at); continue; }
                var into = f.f.IsInitOnly && !f.f.FieldType.IsValueType && f.f.FieldType != typeof(string) ? f.f.GetValue(v) : null;
                var x = Value(f.f.FieldType, into);
                if (into == null || !ReferenceEquals(into, x)) f.f.SetValue(v, x);
            }
        }

        /// <summary>Step over a value of a kind given by its text (a field we no longer have).</summary>
        void Skip(string sig, ref int at)
        {
            char c = sig[at];
            if (c >= 'a' && c <= 'z' && c != 's' && c != 'r')
            {
                int n = sig[at + 1] - '0'; at += 2; for (; n > 0; n--) r.U8();
                return;
            }
            switch (c)
            {
                case 's': at++; if (r.Bool()) r.Str(MaxText); return;
                case 'r': for (int n = sig[at + 1] - 'a'; n > 0; n--) r.I32(); at += 2; return;
                case 'T': case 'C':
                {
                    int e = sig.IndexOf('}', at); string name = sig.Substring(at + 2, e - at - 2); at = e + 1;
                    if (c == 'C') { int id = r.V(); if (id < seen.Count) return; if (id != seen.Count) throw NetReader.Bad("object"); seen.Add(null); }
                    foreach (var f in Schema(name, typeof(SaveCodecAnchor).Assembly.GetType(name))) { int q = 0; Skip(f.sig, ref q); }
                    return;
                }
            }
            int inner = at + 1, end = inner; End(sig, ref end); if (c == 'D') { at = end; End(sig, ref at); } else at = end;
            if (!r.Bool()) return;
            string es = sig.Substring(inner, end - inner);
            bool prim = es.Length == 2 && es[0] != 'r';
            if (c == 'M') { r.V(); r.V(); SavePack.Skip(r, es); return; }
            if ((c == '[' || c == 'L') && prim) { SavePack.Skip(r, es); return; }
            for (int n = c == 'N' ? 1 : Many(); n > 0; n--) { int q = inner; Skip(sig, ref q); if (c == 'D') Skip(sig, ref q); }
        }

        /// <summary>Past the kind that starts at at.</summary>
        static void End(string sig, ref int at)
        {
            char c = sig[at];
            if (c == 's') { at++; return; }
            if (c >= 'a' && c <= 'z') { at += 2; return; }
            if (c == 'T' || c == 'C') { at = sig.IndexOf('}', at) + 1; return; }
            at++; End(sig, ref at); if (c == 'D') End(sig, ref at);
        }
    }
    static class SaveCodecAnchor { }

    // ==================================================================================================== the kernel's arrays
    /// <summary>Named arrays: filled on the sim's thread (Add copies), packed on any (Write).</summary>
    public sealed class SaveStore
    {
        /// <summary>How an array is laid out: Plain; Rows: a row per living animal, stored column by column; Gene, Brain: rows
        /// stored as what differs from a relative's (Relatives); Lived: as what differs from the same row of the first Brain.</summary>
        public enum Kind { Plain, Rows, Gene, Brain, Lived }
        public sealed class Item { public string name; public Kind kind; public int w; public Array a; }
        public readonly List<Item> items = new List<Item>();
        readonly Dictionary<string, Item> byName = new Dictionary<string, Item>();
        public Dictionary<string, int> sizes;                    // (SaveCheck: packed bytes of each, on its own)

        public void Add(string name, Array a, Kind kind = Kind.Plain, int w = 1) { var it = new Item { name = name, a = a, kind = kind, w = w }; items.Add(it); byName.Add(name, it); }
        public Item Find(string name) => byName.TryGetValue(name, out var i) ? i : null;

        static readonly Type[] Types = { typeof(bool), typeof(byte), typeof(int), typeof(uint), typeof(long), typeof(float), typeof(double) };

        static ushort Half(float f) => (ushort)math.f32tof16(f);

        public void Write(NetWriter o, bool exact)
        {
            // each brain (inherited; then the mates' and the clutches'), and the genome that goes with it
            var brains = items.FindAll(i => i.kind == Kind.Brain); var genes = items.FindAll(i => i.kind == Kind.Gene);
            int nw = brains.Count > 0 ? brains[0].w : 1, ng = genes.Count > 0 ? genes[0].w : 1, rows = 0;
            foreach (var b in brains) rows += b.a.Length / nw;
            var all = new float[(long)rows * nw]; int at = 0;
            foreach (var b in brains) { Array.Copy(b.a, 0, all, at, b.a.Length); at += b.a.Length; }
            var kin = Relatives(all, rows, nw);
            o.V(items.Count);
            foreach (var it in items)
            {
                int from = o.len;
                o.Str(it.name); o.U8((int)it.kind); o.V(it.w); o.U8(Array.IndexOf(Types, it.a.GetType().GetElementType()));
                if (it.kind == Kind.Plain) SavePack.Write(o, it.a, exact);
                else if (it.kind == Kind.Rows) SavePack.Write(o, Turn(it.a, it.w, false), exact);
                if (sizes != null && it.kind <= Kind.Rows) sizes[it.name] = SaveFile.Squeeze(o.buf, from, o.len - from).Length;
            }
            // the genomes and brains, all rows of a kind together
            o.V(rows); SavePack.Write(o, kin, true);
            int gl = o.len; int gr = 0; foreach (var g in genes) gr += g.a.Length / ng;
            if (gr != rows) throw new InvalidOperationException("save: a genome for each brain");
            var gd = new double[(long)rows * ng]; at = 0; foreach (var g in genes) { Array.Copy(g.a, 0, gd, at, g.a.Length); at += g.a.Length; }
            if (exact) { var v = new long[gd.Length]; Buffer.BlockCopy(gd, 0, v, 0, gd.Length * 8); for (int i = rows - 1; i >= 0; i--) if (kin[i] >= 0) for (int q = 0; q < ng; q++) v[i * ng + q] ^= v[kin[i] * ng + q]; Bytes(o, v, 8); }
            else { var v = new int[gd.Length]; for (int i = 0; i < v.Length; i++) v[i] = BitConverter.SingleToInt32Bits((float)gd[i]); for (int i = rows - 1; i >= 0; i--) if (kin[i] >= 0) for (int q = 0; q < ng; q++) v[i * ng + q] ^= v[kin[i] * ng + q]; Bytes(o, v, 4); }
            if (sizes != null) sizes["(genomes)"] = SaveFile.Squeeze(o.buf, gl, o.len - gl).Length;
            int bl = o.len; WriteBrains(o, all, exact, (i, q) => kin[i] >= 0 ? kin[i] * nw + q : -1, all, rows, nw);
            if (sizes != null) sizes["(brains)"] = SaveFile.Squeeze(o.buf, bl, o.len - bl).Length;
            foreach (var it in items)
                if (it.kind == Kind.Lived)
                {
                    int ll = o.len; WriteBrains(o, (float[])it.a, exact, (i, q) => i * nw + q, all, it.a.Length / nw, nw);
                    if (sizes != null) sizes["(" + it.name + ")"] = SaveFile.Squeeze(o.buf, ll, o.len - ll).Length;
                }
        }

        static void WriteBrains(NetWriter o, float[] a, bool exact, Func<int, int, int> of, float[] than, int rows, int nw)
        {
            var v4 = exact ? new int[a.Length] : null; var v2 = exact ? null : new ushort[a.Length];
            System.Threading.Tasks.Parallel.For(0, rows, i =>
            {
                int r = of(i, 0);
                for (int q = 0; q < nw; q++)
                {
                    int c = i * nw + q;
                    if (exact) v4[c] = BitConverter.SingleToInt32Bits(a[c]) ^ (r >= 0 ? BitConverter.SingleToInt32Bits(than[r + q]) : 0);
                    else v2[c] = (ushort)(Half(a[c]) ^ (r >= 0 ? Half(than[r + q]) : 0));
                }
            });
            if (exact) Bytes(o, v4, 4); else Bytes(o, v2, 2);
        }
        static void Bytes(NetWriter o, Array a, int size) { var b = new byte[a.Length * size]; Buffer.BlockCopy(a, 0, b, 0, b.Length); o.Raw(SavePack.Shuffle(b, size, false), b.Length); }
        static byte[] Bytes(NetReader r, long n, int size) { if (n * size > r.Left) throw NetReader.Bad("rows"); var b = new byte[n * size]; r.Raw(b, b.Length); return SavePack.Shuffle(b, size, true); }

        public static SaveStore Read(NetReader r, bool exact)
        {
            var s = new SaveStore(); int n = r.Count(4096), nw = 1, ng = 1; bool any = false;
            var counts = new List<(string name, Kind kind, int w)>();
            for (; n > 0; n--)
            {
                string name = r.Str(); var kind = (Kind)r.U8(); int w = r.V(), t = r.U8();
                if (w <= 0 || w > 1 << 20 || t >= Types.Length) throw NetReader.Bad("array " + name);
                if (kind <= Kind.Rows) { var a = SavePack.Read(r, Types[t]); s.Add(name, kind == Kind.Rows ? Turn(a, w, true) : a, kind, w); }
                else { counts.Add((name, kind, w)); any = true; if (kind == Kind.Gene) ng = w; else nw = w; }
            }
            int rows = r.V(); var kin = (int[])SavePack.Read(r, typeof(int));
            if (rows < 0 || kin.Length != rows || !any) throw NetReader.Bad("rows");
            for (int i = 0; i < rows; i++) if (kin[i] < -1 || kin[i] >= i) throw NetReader.Bad("relative");
            var gd = new double[(long)rows * ng];
            if (exact) { var v = new long[gd.Length]; Buffer.BlockCopy(Bytes(r, gd.Length, 8), 0, v, 0, gd.Length * 8); for (int i = 0; i < rows; i++) if (kin[i] >= 0) for (int q = 0; q < ng; q++) v[i * ng + q] ^= v[kin[i] * ng + q]; Buffer.BlockCopy(v, 0, gd, 0, gd.Length * 8); }
            else { var v = new int[gd.Length]; Buffer.BlockCopy(Bytes(r, gd.Length, 4), 0, v, 0, gd.Length * 4); for (int i = 0; i < rows; i++) if (kin[i] >= 0) for (int q = 0; q < ng; q++) v[i * ng + q] ^= v[kin[i] * ng + q]; for (int i = 0; i < gd.Length; i++) gd[i] = BitConverter.Int32BitsToSingle(v[i]); }
            var raw = ReadBrains(r, rows, nw, exact, i => kin[i], null);
            var all = Floats(raw, exact);
            // back into their own arrays: how many rows each has comes from the slot lists beside them ("<name>#", Rows)
            int ga = 0, ba = 0;
            foreach (var (name, kind, w) in counts)
            {
                int m = s.Find(name + "#")?.a.Length ?? throw NetReader.Bad("no rows for " + name);
                if (kind == Kind.Gene) { if ((ga + m) > rows) throw NetReader.Bad(name); var a = new double[m * ng]; Array.Copy(gd, ga * ng, a, 0, a.Length); ga += m; s.Add(name, a, kind, w); }
                else if (kind == Kind.Brain) { if ((ba + m) > rows) throw NetReader.Bad(name); var a = new float[m * nw]; Array.Copy(all, ba * nw, a, 0, a.Length); ba += m; s.Add(name, a, kind, w); }
                else { if (m > rows) throw NetReader.Bad(name); s.Add(name, Floats(ReadBrains(r, m, nw, exact, i => i, raw), exact), kind, w); }
            }
            return s;
        }

        /// <summary>Rows as their bits, each undone against row of(i) (of than, or of those already read).</summary>
        static int[] ReadBrains(NetReader r, int rows, int nw, bool exact, Func<int, int> of, int[] than)
        {
            var v = new int[(long)rows * nw]; var b = Bytes(r, v.Length, exact ? 4 : 2);
            if (exact) Buffer.BlockCopy(b, 0, v, 0, b.Length); else for (int i = 0; i < v.Length; i++) v[i] = b[i * 2] | b[i * 2 + 1] << 8;
            for (int i = 0; i < rows; i++) { int k = of(i); if (k >= 0) for (int q = 0; q < nw; q++) v[i * nw + q] ^= (than ?? v)[k * nw + q]; }
            return v;
        }
        static float[] Floats(int[] v, bool exact)
        {
            var f = new float[v.Length];
            for (int i = 0; i < f.Length; i++) f[i] = exact ? BitConverter.Int32BitsToSingle(v[i]) : math.f16tof32((uint)v[i]);
            return f;
        }

        /// <summary>For each brain the most alike one before it (-1: none is alike), judged by a sample of its weights: near
        /// kin share most of theirs to the bit.</summary>
        static int[] Relatives(float[] a, int rows, int nw)
        {
            const int S = 48;
            var key = new ushort[rows * S]; var kin = new int[rows];
            for (int i = 0; i < rows; i++) for (int s = 0; s < S; s++) key[i * S + s] = Half(a[i * nw + s * nw / S + (s * 7) % Math.Max(1, nw / S)]);
            System.Threading.Tasks.Parallel.For(0, rows, i =>
            {
                int best = -1, most = 3;
                for (int j = i - 1; j >= 0; j--)
                {
                    int n = 0; for (int s = 0; s < S; s++) if (key[i * S + s] == key[j * S + s]) n++;
                    if (n > most) { most = n; best = j; if (n == S) break; }
                }
                kin[i] = best;
            });
            return kin;
        }

        /// <summary>Rows of w to columns (back: columns to rows).</summary>
        static Array Turn(Array a, int w, bool back)
        {
            if (w == 1) return a;
            int n = a.Length / w, size = SavePack.Prim[a.GetType().GetElementType()].size;
            if (n * w != a.Length) throw NetReader.Bad("rows");
            var b = new byte[a.Length * size]; Buffer.BlockCopy(a, 0, b, 0, b.Length); var o = new byte[b.Length];
            for (int i = 0; i < n; i++)
                for (int q = 0; q < w; q++)
                {
                    int x = (i * w + q) * size, y = (q * n + i) * size;
                    if (back) for (int c = 0; c < size; c++) o[x + c] = b[y + c]; else for (int c = 0; c < size; c++) o[y + c] = b[x + c];
                }
            var t = Array.CreateInstance(a.GetType().GetElementType(), a.Length); Buffer.BlockCopy(o, 0, t, 0, o.Length);
            return t;
        }
    }

    // ==================================================================================================== the file
    /// <summary>What the list of saves shows of one, at the front of the file.</summary>
    public sealed class SaveInfo
    {
        public string name = "", species = "", stage = "";
        public int seed, animals, generation;
        public long tick, when;                       // when: UTC ticks
        public string path; public long bytes;        // (not in the file)
        public DateTime When => new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Ticks, when)), DateTimeKind.Utc).ToLocalTime();
    }

    public static class SaveFile
    {
        const int Magic = 0x53504C47;                 // "GLPS"
        public const int Version = 1;
        public const string Ext = ".galapagos";
        const long MaxBody = 1L << 30;

        public static byte[] Squeeze(byte[] b, int from, int n)
        {
            using var ms = new MemoryStream();
            using (var z = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(b, from, n);
            return ms.ToArray();
        }

        public static byte[] Build(SaveInfo i, byte[] body, int len)
        {
            var o = new NetWriter();
            o.I32(Magic); o.V(Version);
            o.Str(i.name); o.Str(i.species); o.Str(i.stage); o.I32(i.seed); o.V(i.animals); o.V(i.generation);
            o.I32((int)i.tick); o.I32((int)(i.tick >> 32)); o.I32((int)i.when); o.I32((int)(i.when >> 32));
            var z = Squeeze(body, 0, len);
            o.V(z.Length); o.I32(Check(z)); o.Raw(z, z.Length);
            return o.ToArray();
        }

        static int Check(byte[] b) { uint h = 2166136261; foreach (var x in b) h = (h ^ x) * 16777619; return unchecked((int)h); }

        static SaveInfo Head(NetReader r)
        {
            if (r.Left < 8 || r.I32() != Magic) throw new InvalidDataException("This isn't a saved world.");
            int v = r.V();
            if (v != Version) throw new InvalidDataException(v > Version ? "This world was saved by a newer version of the game." : "This world was saved by an older version of the game.");
            long L() { uint lo = unchecked((uint)r.I32()); return (long)r.I32() << 32 | lo; }
            return new SaveInfo { name = r.Str(), species = r.Str(), stage = r.Str(), seed = r.I32(), animals = r.V(), generation = r.V(), tick = L(), when = L() };
        }

        /// <summary>The front of a file only.</summary>
        public static SaveInfo Peek(string path)
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[Math.Min(f.Length, 4096)]; int n = 0, k; while (n < b.Length && (k = f.Read(b, n, b.Length - n)) > 0) n += k;
            var i = Head(new NetReader(b, 0, n)); i.path = path; i.bytes = f.Length;
            return i;
        }

        public static byte[] Open(byte[] file, out SaveInfo info)
        {
            var r = new NetReader(file); info = Head(r);
            int n = r.V(), sum = r.I32();
            if (n != r.Left) throw new InvalidDataException("The saved world is cut short.");
            var z = r.Rest();
            if (Check(z) != sum) throw new InvalidDataException("The saved world is damaged.");
            using var d = new DeflateStream(new MemoryStream(z), CompressionMode.Decompress); using var ms = new MemoryStream();
            var tmp = new byte[1 << 16]; int k; while ((k = d.Read(tmp, 0, tmp.Length)) > 0) { if (ms.Length + k > MaxBody) throw NetReader.Bad("too big"); ms.Write(tmp, 0, k); }
            return ms.ToArray();
        }

        /// <summary>Whole or not at all: beside the old one first, then in its place.</summary>
        public static void Store(string path, byte[] file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp"; File.WriteAllBytes(tmp, file);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }
}
