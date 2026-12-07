using UnityEngine;

namespace EvolutionReplay
{
    public sealed partial class EvoWorld
    {
        /// <summary>The kinds of water fish keep to (EvoFlocks). A lagoon is quiet, sheltered water: any lake (standing
        /// water above sea level, the caldera lake among them) and the warm sea shallows (under 1.6 m) where the coral grows.
        /// The ocean is the rest of the sea; a river is the inside of a river's channel.</summary>
        public enum WaterKind { None, Ocean, Lagoon, River }

        public const float LagoonShallows = 1.6f;

        /// <summary>Planet: what water is at a point, its surface height and the bed under it (both above BaseR).
        /// None where there's no water, or too little to swim in.</summary>
        public WaterKind WaterAt(Vector3 pU, out float surf, out float bed)
        {
            var p = pU.normalized * BaseR;
            bed = HeightP(p); surf = bed;
            var ri = builtRivers;
            if (ri != null && ri.Nearest(p, 0f, out float d, out float r, out float lev) && d < r * 0.85f && lev - bed > 0.12f)
            { surf = lev; return WaterKind.River; }
            if (StillDistance(p) <= 0.3f) return WaterKind.None;
            surf = SurfP(p);
            if (surf - bed < 0.2f) return WaterKind.None;
            if (surf > WaterLevel + 0.15f) return WaterKind.Lagoon;                         // a lake
            if (surf - bed < LagoonShallows && EvoPlanet.MeanTemperature(p, bed) > 0.45f) return WaterKind.Lagoon;   // warm shallows
            return WaterKind.Ocean;
        }

        /// <summary>Planet: where a ray first meets the ground or the water's surface (marched, then bisected).</summary>
        public bool RayToSurface(Ray ray, out Vector3 hit, float maxDist = 600f)
        {
            hit = default;
            if (!Planet) return false;
            float R0 = BaseR;
            bool Below(float t) { var q = ray.origin + ray.direction * t; return q.magnitude <= R0 + WaterOrGroundP(q); }
            if (Below(0f)) return false;
            float prev = 0f, t1 = 0.25f;
            while (t1 < maxDist)
            {
                if (Below(t1))
                {
                    float a = prev, b = t1;
                    for (int k = 0; k < 14; k++) { float m = (a + b) * 0.5f; if (Below(m)) b = m; else a = m; }
                    var q = ray.origin + ray.direction * b;
                    hit = q.normalized * (R0 + WaterOrGroundP(q));
                    return true;
                }
                prev = t1;
                t1 += Mathf.Max(0.2f, t1 * 0.015f);
            }
            return false;
        }
    }
}
