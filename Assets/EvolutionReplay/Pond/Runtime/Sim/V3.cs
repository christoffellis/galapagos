using System;

namespace EvolutionReplay.Pond.Sim
{
    /// <summary>A small float vector for the pond sim core (no UnityEngine here, so the core builds in a plain dotnet
    /// harness). World axes: x, z across the pool, y up; the floor is near 0 and the surface at PondConfig.depth.</summary>
    public struct V3
    {
        public float x, y, z;
        public V3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static readonly V3 Zero = new V3(0, 0, 0), Up = new V3(0, 1, 0);
        public static V3 operator +(V3 a, V3 b) => new V3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static V3 operator -(V3 a) => new V3(-a.x, -a.y, -a.z);
        public static V3 operator *(V3 a, float k) => new V3(a.x * k, a.y * k, a.z * k);
        public static V3 operator *(float k, V3 a) => new V3(a.x * k, a.y * k, a.z * k);
        public static float Dot(V3 a, V3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public float Len => MathF.Sqrt(x * x + y * y + z * z);
        public float Len2 => x * x + y * y + z * z;
        public V3 Norm { get { float l = Len; return l > 1e-9f ? this * (1f / l) : new V3(0, 0, 1); } }
        public static V3 Lerp(V3 a, V3 b, float t) => a + (b - a) * t;
        /// <summary>Rotate v about the unit axis k by angle a (Rodrigues).</summary>
        public static V3 Rotate(V3 v, V3 k, float a)
        {
            float c = MathF.Cos(a), s = MathF.Sin(a);
            return v * c + Cross(k, v) * s + k * (Dot(k, v) * (1 - c));
        }
        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
    }
}
