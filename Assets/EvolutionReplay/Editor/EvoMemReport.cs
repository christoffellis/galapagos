// Where a SimRun's memory goes: managed arrays (and lists / dictionaries of them) reachable from the run within a few
// levels, and the kernel's NativeArrays. Logged by SimMenu.ProfileLive with -profMem 1.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EvolutionReplay.Sim;

namespace EvolutionReplay.Editor
{
    public static class EvoMemReport
    {
        sealed class RefEq : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }
        public static void Run(SimRun run, Action<string> log)
        {
            var rows = new List<(string name, long bytes)>();
            var seen = new HashSet<object>(new RefEq());
            Walk(run, "run", 0, rows, seen);
            // the kernel: NativeArrays (native memory, not the GC heap)
            long native = 0;
            object boxed = run.k;
            foreach (var f in typeof(SimKernel).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                var t = f.FieldType;
                if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(Unity.Collections.NativeArray<>)) continue;
                var v = f.GetValue(boxed);
                if (!(bool)t.GetProperty("IsCreated").GetValue(v)) continue;
                int len = (int)t.GetProperty("Length").GetValue(v);
                long b = (long)len * System.Runtime.InteropServices.Marshal.SizeOf(t.GetGenericArguments()[0]);
                native += b; rows.Add(("native k." + f.Name, b));
            }
            long managed = rows.Where(r => !r.name.StartsWith("native")).Sum(r => r.bytes);
            log($"MEM managed arrays reachable {managed / 1048576.0:0} MB, kernel native {native / 1048576.0:0} MB, GC heap {GC.GetTotalMemory(true) / 1048576} MB");
            foreach (var r in rows.OrderByDescending(r => r.bytes).Take(45))
                log($"MEM {r.bytes / 1048576.0,8:0.0} MB  {r.name}");
        }

        static long Size(object o, out string what)
        {
            what = null;
            if (o is Array a)
            {
                var et = a.GetType().GetElementType();
                if (et.IsPrimitive) { what = et.Name + "[" + a.Length + "]"; return (long)a.Length * System.Runtime.InteropServices.Marshal.SizeOf(et); }
                return 0;
            }
            return 0;
        }

        static void Walk(object o, string path, int depth, List<(string, long)> rows, HashSet<object> seen)
        {
            if (o == null || depth > 4 || !seen.Add(o)) return;
            var t = o.GetType();
            if (t.IsPrimitive || o is string || t.IsPointer) return;
            if (o is Array a)
            {
                long b = Size(o, out var what);
                if (b > 0) { rows.Add((path + " " + what, b)); return; }
                long sum = 0; int n = 0;
                foreach (var e in a) { if (e == null) continue; n++; if (e is Array ea) sum += Size(ea, out _); else { var sub = new List<(string, long)>(); Walk(e, path, depth + 1, sub, seen); sum += sub.Sum(x => x.Item2); } }
                if (sum > 0) rows.Add((path + $" (array of {n})", sum));
                return;
            }
            if (o is IDictionary d)
            {
                long sum = 0; int n = 0;
                foreach (DictionaryEntry e in d) { n++; var sub = new List<(string, long)>(); Walk(e.Value, path, depth + 1, sub, seen); sum += sub.Sum(x => x.Item2); }
                sum += n * 48L;
                rows.Add((path + $" (dict of {n})", sum));
                return;
            }
            if (o is IList l && t.IsGenericType)
            {
                long sum = 0; int n = 0;
                foreach (var e in l) { n++; if (e == null) continue; var sub = new List<(string, long)>(); Walk(e, path, depth + 1, sub, seen); sum += sub.Sum(x => x.Item2); }
                sum += n * 8L;
                rows.Add((path + $" (list of {n})", sum));
                return;
            }
            if (t.IsValueType) return;
            if (t.Namespace == null || !(t.Namespace.StartsWith("EvolutionReplay"))) return;
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (f.FieldType.IsPrimitive || f.FieldType == typeof(SimKernel)) continue;
                object v; try { v = f.GetValue(o); } catch { continue; }
                Walk(v, path + "." + f.Name, depth + 1, rows, seen);
            }
        }
    }
}
