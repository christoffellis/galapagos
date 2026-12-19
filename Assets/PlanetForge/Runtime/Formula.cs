using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace PlanetForge
{
    /// <summary>A value in a formula: a scalar or a 3-vector. Scalars broadcast against vectors.</summary>
    public struct FVal
    {
        public float x, y, z;
        public bool vec;

        public static FVal S(float s) => new FVal { x = s, y = s, z = s };
        public static FVal V(float x, float y, float z) => new FVal { x = x, y = y, z = z, vec = true };
        public static FVal V(Vector3 v) => V(v.x, v.y, v.z);
        public Vector3 v3 => new Vector3(x, y, z);
        /// <summary>The scalar reading: a vector reads as its x (use length() for magnitude).</summary>
        public float s => x;
    }

    /// <summary>Per-thread evaluation state: where we are, the body's seed and the formula's local variables.</summary>
    public sealed class FormulaContext
    {
        public Vector3 p;           // normalised position (direction on the unit sphere for shape formulas)
        public float h, depth;      // shape height at this direction, depth below the surface (radius units)
        public float seed;
        public FVal[] locals = new FVal[16];
    }

    /// <summary>
    /// A small formula language compiled to closures. Statements separate with ';' or newlines; `name = expr`
    /// defines a local; the last expression is the result.
    /// Operators: + - * / % ^ (power), comparisons (give 0/1), &amp;&amp; || !, c ? a : b, .x .y .z on vectors.
    /// Variables: p x y z r n lat lon h depth seed pi tau e.
    /// Functions: see <see cref="Help"/>.
    /// </summary>
    public sealed class Formula
    {
        public readonly string source;
        public readonly string error;
        readonly Func<FormulaContext, FVal> fn;
        public bool ok => fn != null;
        public int localCount { get; private set; }

        public const string Help =
            "Variables  p (vec)  x y z  r=|p|  n=p/|p|  lat lon  h (surface height)  depth  seed  pi tau e\n" +
            "Math       sin cos tan asin acos atan atan2 abs sign floor ceil fract mod sqrt exp log pow\n" +
            "           min max clamp saturate mix lerp step smoothstep sq\n" +
            "Vectors    vec(a,b,c) length dot cross normalize   v.x v.y v.z\n" +
            "Noise      noise(p) fbm(p,oct,gain) ridged(p,oct) turb(p,oct) warp(p,amt)\n" +
            "           cells(p) cellid(p) craters(p,density) rand(p) bands(v,n)\n" +
            "Logic      a<b a>=b a==b !a a&&b a||b  c ? a : b   if(c,a,b)\n" +
            "Locals     k = fbm(p*3); k*0.1 + ridged(p*6)*0.03";

        Formula(string src, Func<FormulaContext, FVal> f, string err, int locals)
        { source = src; fn = f; error = err; localCount = locals; }

        public static Formula Compile(string src)
        {
            try
            {
                var parser = new Parser(src ?? "");
                var f = parser.Program();
                return new Formula(src, f, null, parser.locals.Count);
            }
            catch (FormulaException ex) { return new Formula(src, null, ex.Message, 0); }
        }

        public FVal EvalValue(FormulaContext c) => fn(c);
        public float Eval(FormulaContext c)
        {
            float v = fn(c).x;
            return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
        }

        // ------------------------------------------------------------------------------------------------ parsing

        sealed class FormulaException : Exception { public FormulaException(string m) : base(m) { } }

        enum T { Num, Id, Op, End }
        struct Tok { public T t; public string s; public float n; public int at; }

        sealed class Parser
        {
            readonly List<Tok> toks = new List<Tok>();
            int i;
            public readonly Dictionary<string, int> locals = new Dictionary<string, int>();

            public Parser(string src) { Lex(src); }

            void Lex(string s)
            {
                int k = 0;
                while (k < s.Length)
                {
                    char c = s[k];
                    if (c == '\n' || c == ';') { toks.Add(new Tok { t = T.Op, s = ";", at = k }); k++; continue; }
                    if (char.IsWhiteSpace(c)) { k++; continue; }
                    if (c == '#') { while (k < s.Length && s[k] != '\n') k++; continue; }   // comment
                    if (char.IsDigit(c) || (c == '.' && k + 1 < s.Length && char.IsDigit(s[k + 1])))
                    {
                        int st = k;
                        while (k < s.Length && (char.IsDigit(s[k]) || s[k] == '.')) k++;
                        if (k < s.Length && (s[k] == 'e' || s[k] == 'E') && k + 1 < s.Length &&
                            (char.IsDigit(s[k + 1]) || ((s[k + 1] == '-' || s[k + 1] == '+') && k + 2 < s.Length && char.IsDigit(s[k + 2]))))
                        {
                            k += 2; while (k < s.Length && char.IsDigit(s[k])) k++;
                        }
                        if (!float.TryParse(s.Substring(st, k - st), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                            throw new FormulaException($"bad number at {st}");
                        toks.Add(new Tok { t = T.Num, n = v, at = st });
                        continue;
                    }
                    if (char.IsLetter(c) || c == '_')
                    {
                        int st = k;
                        while (k < s.Length && (char.IsLetterOrDigit(s[k]) || s[k] == '_')) k++;
                        toks.Add(new Tok { t = T.Id, s = s.Substring(st, k - st), at = st });
                        continue;
                    }
                    string two = k + 1 < s.Length ? s.Substring(k, 2) : null;
                    if (two == "<=" || two == ">=" || two == "==" || two == "!=" || two == "&&" || two == "||" || two == "**")
                    {
                        toks.Add(new Tok { t = T.Op, s = two == "**" ? "^" : two, at = k }); k += 2; continue;
                    }
                    if ("+-*/%^(),.<>!?:=".IndexOf(c) >= 0) { toks.Add(new Tok { t = T.Op, s = c.ToString(), at = k }); k++; continue; }
                    throw new FormulaException($"unexpected '{c}' at {k}");
                }
                toks.Add(new Tok { t = T.End, at = s.Length });
            }

            Tok Peek => toks[i];
            Tok PeekAt(int o) => toks[Math.Min(i + o, toks.Count - 1)];
            bool IsOp(string s) => Peek.t == T.Op && Peek.s == s;
            void Expect(string s)
            {
                if (!IsOp(s)) throw new FormulaException($"expected '{s}' at {Peek.at}");
                i++;
            }

            public Func<FormulaContext, FVal> Program()
            {
                var stmts = new List<Func<FormulaContext, FVal>>();
                while (true)
                {
                    while (IsOp(";")) i++;
                    if (Peek.t == T.End) break;
                    if (Peek.t == T.Id && PeekAt(1).t == T.Op && PeekAt(1).s == "=")
                    {
                        string name = Peek.s; i += 2;
                        if (Builtins.IsVariable(name)) throw new FormulaException($"'{name}' is a built-in variable");
                        var e = Expr();
                        if (!locals.TryGetValue(name, out int slot))
                        {
                            slot = locals.Count;
                            if (slot >= 16) throw new FormulaException("too many locals (16 max)");
                            locals[name] = slot;
                        }
                        int sl = slot;
                        stmts.Add(c => { c.locals[sl] = e(c); return c.locals[sl]; });
                    }
                    else
                    {
                        var e = Expr();
                        stmts.Add(e);
                    }
                    if (Peek.t != T.End && !IsOp(";")) throw new FormulaException($"unexpected '{Peek.s ?? Peek.n.ToString(CultureInfo.InvariantCulture)}' at {Peek.at}");
                }
                if (stmts.Count == 0) throw new FormulaException("empty formula");
                if (stmts.Count == 1) return stmts[0];
                var arr = stmts.ToArray();
                return c =>
                {
                    FVal v = default;
                    for (int k = 0; k < arr.Length; k++) v = arr[k](c);
                    return v;
                };
            }

            Func<FormulaContext, FVal> Expr() => Ternary();

            Func<FormulaContext, FVal> Ternary()
            {
                var c = Or();
                if (!IsOp("?")) return c;
                i++;
                var a = Expr();
                Expect(":");
                var b = Expr();
                return ctx => c(ctx).x != 0f ? a(ctx) : b(ctx);
            }

            Func<FormulaContext, FVal> Or()
            {
                var l = And();
                while (IsOp("||")) { i++; var a = l; var b = And(); l = c => FVal.S(a(c).x != 0f || b(c).x != 0f ? 1f : 0f); }
                return l;
            }

            Func<FormulaContext, FVal> And()
            {
                var l = Cmp();
                while (IsOp("&&")) { i++; var a = l; var b = Cmp(); l = c => FVal.S(a(c).x != 0f && b(c).x != 0f ? 1f : 0f); }
                return l;
            }

            Func<FormulaContext, FVal> Cmp()
            {
                var l = Add();
                while (Peek.t == T.Op && (Peek.s == "<" || Peek.s == ">" || Peek.s == "<=" || Peek.s == ">=" || Peek.s == "==" || Peek.s == "!="))
                {
                    string op = Peek.s; i++;
                    var a = l; var b = Add();
                    switch (op)
                    {
                        case "<": l = c => FVal.S(a(c).x < b(c).x ? 1f : 0f); break;
                        case ">": l = c => FVal.S(a(c).x > b(c).x ? 1f : 0f); break;
                        case "<=": l = c => FVal.S(a(c).x <= b(c).x ? 1f : 0f); break;
                        case ">=": l = c => FVal.S(a(c).x >= b(c).x ? 1f : 0f); break;
                        case "==": l = c => FVal.S(Mathf.Approximately(a(c).x, b(c).x) ? 1f : 0f); break;
                        default: l = c => FVal.S(!Mathf.Approximately(a(c).x, b(c).x) ? 1f : 0f); break;
                    }
                }
                return l;
            }

            Func<FormulaContext, FVal> Add()
            {
                var l = Mul();
                while (IsOp("+") || IsOp("-"))
                {
                    bool plus = Peek.s == "+"; i++;
                    var a = l; var b = Mul();
                    l = plus ? (Func<FormulaContext, FVal>)(c => Ops.Bin(a(c), b(c), (u, v) => u + v))
                             : c => Ops.Bin(a(c), b(c), (u, v) => u - v);
                }
                return l;
            }

            Func<FormulaContext, FVal> Mul()
            {
                var l = Unary();
                while (IsOp("*") || IsOp("/") || IsOp("%"))
                {
                    string op = Peek.s; i++;
                    var a = l; var b = Unary();
                    if (op == "*") l = c => Ops.Bin(a(c), b(c), (u, v) => u * v);
                    else if (op == "/") l = c => Ops.Bin(a(c), b(c), (u, v) => v == 0f ? 0f : u / v);
                    else l = c => Ops.Bin(a(c), b(c), Ops.Mod);
                }
                return l;
            }

            Func<FormulaContext, FVal> Unary()
            {
                if (IsOp("-")) { i++; var a = Unary(); return c => Ops.Un(a(c), u => -u); }
                if (IsOp("+")) { i++; return Unary(); }
                if (IsOp("!")) { i++; var a = Unary(); return c => FVal.S(a(c).x == 0f ? 1f : 0f); }
                return Pow();
            }

            Func<FormulaContext, FVal> Pow()
            {
                var b = Postfix();
                if (!IsOp("^")) return b;
                i++;
                var e = Unary();   // right-associative, binds tighter than unary minus on its left
                return c => Ops.Bin(b(c), e(c), Ops.Pow);
            }

            Func<FormulaContext, FVal> Postfix()
            {
                var e = Primary();
                while (IsOp("."))
                {
                    i++;
                    if (Peek.t != T.Id) throw new FormulaException($"expected x, y or z after '.' at {Peek.at}");
                    string comp = Peek.s; i++;
                    var a = e;
                    switch (comp)
                    {
                        case "x": e = c => FVal.S(a(c).x); break;
                        case "y": e = c => FVal.S(a(c).y); break;
                        case "z": e = c => FVal.S(a(c).z); break;
                        default: throw new FormulaException($"unknown component .{comp}");
                    }
                }
                return e;
            }

            Func<FormulaContext, FVal> Primary()
            {
                var t = Peek;
                if (t.t == T.Num) { i++; var v = FVal.S(t.n); return c => v; }
                if (IsOp("("))
                {
                    i++; var e = Expr(); Expect(")"); return e;
                }
                if (t.t == T.Id)
                {
                    i++;
                    if (IsOp("("))
                    {
                        i++;
                        var args = new List<Func<FormulaContext, FVal>>();
                        if (!IsOp(")"))
                        {
                            args.Add(Expr());
                            while (IsOp(",")) { i++; args.Add(Expr()); }
                        }
                        Expect(")");
                        return Builtins.Call(t.s, args.ToArray(), t.at);
                    }
                    if (locals.TryGetValue(t.s, out int slot)) return c => c.locals[slot];
                    var vfn = Builtins.Variable(t.s);
                    if (vfn == null) throw new FormulaException($"unknown name '{t.s}' at {t.at}");
                    return vfn;
                }
                if (t.t == T.End) throw new FormulaException("formula ends too early");
                throw new FormulaException($"unexpected '{t.s}' at {t.at}");
            }
        }

        // ------------------------------------------------------------------------------------------------ runtime

        static class Ops
        {
            public static FVal Un(FVal a, Func<float, float> f) =>
                a.vec ? FVal.V(f(a.x), f(a.y), f(a.z)) : FVal.S(f(a.x));

            public static FVal Bin(FVal a, FVal b, Func<float, float, float> f) =>
                a.vec || b.vec ? FVal.V(f(a.x, b.x), f(a.y, b.y), f(a.z, b.z)) : FVal.S(f(a.x, b.x));

            public static FVal Tri(FVal a, FVal b, FVal c, Func<float, float, float, float> f) =>
                a.vec || b.vec || c.vec ? FVal.V(f(a.x, b.x, c.x), f(a.y, b.y, c.y), f(a.z, b.z, c.z)) : FVal.S(f(a.x, b.x, c.x));

            public static float Mod(float a, float b) => b == 0f ? 0f : a - b * Mathf.Floor(a / b);
            public static float Pow(float a, float b) => a < 0f && b != Mathf.Round(b) ? -Mathf.Pow(-a, b) : Mathf.Pow(a, b);
            public static float Smooth(float e0, float e1, float x)
            {
                if (e0 == e1) return x < e0 ? 0f : 1f;
                float t = Mathf.Clamp01((x - e0) / (e1 - e0));
                return t * t * (3f - 2f * t);
            }
        }

        static class Builtins
        {
            static readonly HashSet<string> vars = new HashSet<string> { "p", "x", "y", "z", "r", "n", "lat", "lon", "h", "depth", "seed", "pi", "tau", "e" };
            public static bool IsVariable(string s) => vars.Contains(s);

            public static Func<FormulaContext, FVal> Variable(string s)
            {
                switch (s)
                {
                    case "p": return c => FVal.V(c.p);
                    case "x": return c => FVal.S(c.p.x);
                    case "y": return c => FVal.S(c.p.y);
                    case "z": return c => FVal.S(c.p.z);
                    case "r": return c => FVal.S(c.p.magnitude);
                    case "n": return c => FVal.V(c.p.sqrMagnitude > 1e-12f ? c.p.normalized : Vector3.up);
                    case "lat": return c => { float m = c.p.magnitude; return FVal.S(m > 1e-6f ? Mathf.Asin(Mathf.Clamp(c.p.y / m, -1f, 1f)) : 0f); };
                    case "lon": return c => FVal.S(Mathf.Atan2(c.p.z, c.p.x));
                    case "h": return c => FVal.S(c.h);
                    case "depth": return c => FVal.S(c.depth);
                    case "seed": return c => FVal.S(c.seed);
                    case "pi": return c => FVal.S(Mathf.PI);
                    case "tau": return c => FVal.S(2f * Mathf.PI);
                    case "e": return c => FVal.S(2.7182818f);
                }
                return null;
            }

            static void Arity(string name, Func<FormulaContext, FVal>[] a, int min, int max, int at)
            {
                if (a.Length < min || a.Length > max)
                    throw new FormulaException(min == max ? $"{name}() takes {min} argument{(min == 1 ? "" : "s")} (at {at})"
                                                          : $"{name}() takes {min}-{max} arguments (at {at})");
            }

            static Vector3 Seeded(FVal v, FormulaContext c) =>
                new Vector3(v.x + c.seed * 17.31f, (v.vec ? v.y : 0f) + c.seed * 31.77f, (v.vec ? v.z : 0f) + c.seed * 11.13f);

            public static Func<FormulaContext, FVal> Call(string name, Func<FormulaContext, FVal>[] a, int at)
            {
                Func<FormulaContext, FVal> U(Func<float, float> f) { Arity(name, a, 1, 1, at); var x = a[0]; return c => Ops.Un(x(c), f); }
                Func<FormulaContext, FVal> B(Func<float, float, float> f) { Arity(name, a, 2, 2, at); var x = a[0]; var y = a[1]; return c => Ops.Bin(x(c), y(c), f); }
                Func<FormulaContext, FVal> Tr(Func<float, float, float, float> f) { Arity(name, a, 3, 3, at); var x = a[0]; var y = a[1]; var z = a[2]; return c => Ops.Tri(x(c), y(c), z(c), f); }
                float Opt(FormulaContext c, int k, float def) => a.Length > k ? a[k](c).x : def;

                switch (name)
                {
                    case "sin": return U(Mathf.Sin);
                    case "cos": return U(Mathf.Cos);
                    case "tan": return U(Mathf.Tan);
                    case "asin": return U(v => Mathf.Asin(Mathf.Clamp(v, -1f, 1f)));
                    case "acos": return U(v => Mathf.Acos(Mathf.Clamp(v, -1f, 1f)));
                    case "atan": return U(Mathf.Atan);
                    case "abs": return U(Mathf.Abs);
                    case "sign": return U(v => v > 0f ? 1f : v < 0f ? -1f : 0f);
                    case "floor": return U(Mathf.Floor);
                    case "ceil": return U(Mathf.Ceil);
                    case "fract": return U(v => v - Mathf.Floor(v));
                    case "sqrt": return U(v => Mathf.Sqrt(Mathf.Max(v, 0f)));
                    case "exp": return U(Mathf.Exp);
                    case "log": return U(v => v > 0f ? Mathf.Log(v) : -80f);
                    case "saturate": return U(Mathf.Clamp01);
                    case "sq": return U(v => v * v);
                    case "atan2": return B(Mathf.Atan2);
                    case "mod": return B(Ops.Mod);
                    case "pow": return B(Ops.Pow);
                    case "min": return B(Mathf.Min);
                    case "max": return B(Mathf.Max);
                    case "step": return B((e, v) => v >= e ? 1f : 0f);
                    case "clamp": return Tr((v, lo, hi) => Mathf.Clamp(v, lo, hi));
                    case "mix":
                    case "lerp": return Tr((x, y, t) => x + (y - x) * t);
                    case "smoothstep": return Tr(Ops.Smooth);
                    case "if":
                    {
                        Arity(name, a, 3, 3, at); var q = a[0]; var x = a[1]; var y = a[2];
                        return c => q(c).x != 0f ? x(c) : y(c);
                    }
                    case "vec":
                    {
                        Arity(name, a, 1, 3, at);
                        if (a.Length == 1) { var s = a[0]; return c => { var v = s(c); return FVal.V(v.x, v.y, v.z); }; }
                        if (a.Length == 2) { var s0 = a[0]; var s1 = a[1]; return c => FVal.V(s0(c).x, s1(c).x, 0f); }
                        var ax = a[0]; var ay = a[1]; var az = a[2];
                        return c => FVal.V(ax(c).x, ay(c).x, az(c).x);
                    }
                    case "length": { Arity(name, a, 1, 1, at); var v = a[0]; return c => { var q = v(c); return FVal.S(q.vec ? q.v3.magnitude : Mathf.Abs(q.x)); }; }
                    case "normalize": { Arity(name, a, 1, 1, at); var v = a[0]; return c => { var q = v(c); return q.vec ? FVal.V(q.v3.normalized) : FVal.S(Mathf.Sign(q.x)); }; }
                    case "dot": { Arity(name, a, 2, 2, at); var u = a[0]; var v = a[1]; return c => FVal.S(Vector3.Dot(u(c).v3, v(c).v3)); }
                    case "cross": { Arity(name, a, 2, 2, at); var u = a[0]; var v = a[1]; return c => FVal.V(Vector3.Cross(u(c).v3, v(c).v3)); }

                    case "noise": { Arity(name, a, 1, 1, at); var v = a[0]; return c => FVal.S(ForgeNoise.Perlin(Seeded(v(c), c))); }
                    case "fbm":
                    {
                        Arity(name, a, 1, 3, at); var v = a[0];
                        return c => FVal.S(ForgeNoise.Fbm(Seeded(v(c), c), (int)Opt(c, 1, 5f), Opt(c, 2, 0.5f)));
                    }
                    case "ridged": { Arity(name, a, 1, 2, at); var v = a[0]; return c => FVal.S(ForgeNoise.Ridged(Seeded(v(c), c), (int)Opt(c, 1, 5f))); }
                    case "turb": { Arity(name, a, 1, 2, at); var v = a[0]; return c => FVal.S(ForgeNoise.Turbulence(Seeded(v(c), c), (int)Opt(c, 1, 5f))); }
                    case "cells": { Arity(name, a, 1, 1, at); var v = a[0]; return c => FVal.S(ForgeNoise.Cells(Seeded(v(c), c), out _)); }
                    case "cellid": { Arity(name, a, 1, 1, at); var v = a[0]; return c => { ForgeNoise.Cells(Seeded(v(c), c), out float id); return FVal.S(id); }; }
                    case "craters": { Arity(name, a, 1, 2, at); var v = a[0]; return c => FVal.S(ForgeNoise.Craters(Seeded(v(c), c), Opt(c, 1, 3f))); }
                    case "rand": { Arity(name, a, 1, 1, at); var v = a[0]; return c => FVal.S(ForgeNoise.Hash(Seeded(v(c), c))); }
                    case "warp":
                    {
                        Arity(name, a, 1, 2, at); var v = a[0];
                        return c =>
                        {
                            var q = Seeded(v(c), c); float amt = Opt(c, 1, 0.5f);
                            var w = new Vector3(ForgeNoise.Fbm(q + new Vector3(5.2f, 1.3f, 2.8f), 4, 0.5f),
                                                ForgeNoise.Fbm(q + new Vector3(1.7f, 9.2f, 4.1f), 4, 0.5f),
                                                ForgeNoise.Fbm(q + new Vector3(8.3f, 2.8f, 7.7f), 4, 0.5f));
                            return FVal.V(v(c).v3 + w * amt);
                        };
                    }
                    case "bands":
                    {
                        Arity(name, a, 2, 2, at); var v = a[0]; var nb = a[1];
                        return c => { float k = Mathf.Max(1f, nb(c).x); float s = v(c).x * k; return FVal.S(Mathf.Floor(s) / k); };
                    }
                }
                throw new FormulaException($"unknown function '{name}' at {at}");
            }
        }
    }
}
