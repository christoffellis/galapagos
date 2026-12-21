using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EvolutionReplay
{
    public sealed partial class EvoWorld
    {
        /// <summary>Off: SpotsAt declines and callers use SpotAt one at a time (profiling A/B).</summary>
        public static bool spotJobs = true;

        Vector3[] spotPos;

        /// <summary>Planet: where each animal stands (spots[i] for animals[i]), all at once in a Burst job across the
        /// worker threads: the same as SpotAt(a.p) for each (to float rounding). False (nothing filled) on the flat
        /// world or before the ground is built.</summary>
        public unsafe bool SpotsAt(List<AnimalState> animals, ref Spot[] spots)
        {
            if (!spotJobs || !Planet || grid == null || animals == null) return false;
            int n = animals.Count;
            if (spots == null || spots.Length < n) spots = new Spot[Mathf.NextPowerOfTwo(Mathf.Max(n, 256))];
            if (spotPos == null || spotPos.Length < spots.Length) spotPos = new Vector3[spots.Length];
            if (n == 0) return true;
            for (int i = 0; i < n; i++) spotPos[i] = animals[i].p;
            float[] stand = lvStand, sd = builtSd, still = builtStill, surf = builtSurf;
            fixed (Vector3* pos = spotPos)
            fixed (Spot* outS = spots)
            fixed (float* g = grid, st = stand, sdp = sd, stl = still, sf = surf)
            {
                new SpotJob
                {
                    pos = pos, outS = outS, grid = g, stand = st, sd = sdp, still = stl, surf = sf,
                    PG = PG, lvN = lvN, nw = data.waterNW, baseR = BaseR
                }.Schedule(n, 64).Complete();
            }
            return true;
        }

        /// <summary>SpotAt(Vector3) for many points: HeightP, WetP, SurfP and the local frame, as EvoWorld and EvoPlanet
        /// compute them (Mathf.Atan2 is done in doubles there too).</summary>
        [BurstCompile]
        unsafe struct SpotJob : IJobParallelFor
        {
            [NativeDisableUnsafePtrRestriction] public Vector3* pos;
            [NativeDisableUnsafePtrRestriction] public Spot* outS;
            [NativeDisableUnsafePtrRestriction] public float* grid, stand, sd, still, surf;
            public int PG, lvN, nw;
            public float baseR;

            const float QP = 3.14159274f / 4f;

            public void Execute(int i)
            {
                float3 pU = pos[i];
                float3 s = new float3(pU.x, pU.z, pU.y);                     // EvoPlanet.ToSim
                float t = Height(s);
                float stv = stand == null ? float.NaN : stand[CellOf(s, lvN)];
                bool wet;
                if (stand == null) wet = sd != null && Sample(sd, s, nw) > 0f;
                else if (!float.IsNaN(stv)) wet = true;
                else wet = still != null && Sample(still, s, nw) <= 0f && sd != null && Sample(sd, s, nw) > 0f;
                float sv = t;
                if (wet) sv = !float.IsNaN(stv) ? stv : surf == null ? WaterLevel : Sample(surf, s, nw);
                // EvoPlanet.Frame / FrameRotation
                float len = math.length(pU);
                float3 up = len > 1e-5f ? pU / len : float3.zero;
                float3 su = new float3(up.x, up.z, up.y);
                float3 e = math.cross(new float3(0, 0, 1), su);
                if (math.lengthsq(e) < 1e-10f) e = new float3(1, 0, 0);
                e = math.normalize(e);
                float3 nn = math.cross(su, e);
                float3 north = new float3(nn.x, nn.z, nn.y);
                quaternion q = quaternion.LookRotationSafe(north, up);
                outS[i] = new Spot
                {
                    origin = Vector3.zero, up = up, q = new Quaternion(q.value.x, q.value.y, q.value.z, q.value.w), baseR = baseR,
                    terrain = t, surf = sv, wet = wet, ground = wet ? math.max(t, sv - 0.45f) : t
                };
            }

            float Height(float3 s)
            {
                int f = FaceCoords(s, PG, out float fi, out float fj);
                int i = math.clamp((int)math.floor(fi), 0, PG - 1), j = math.clamp((int)math.floor(fj), 0, PG - 1);
                float u = math.saturate(fi - i), v = math.saturate(fj - j);
                float a = GP(f, i, j), b = GP(f, i + 1, j), c = GP(f, i, j + 1), d = GP(f, i + 1, j + 1);
                return u + v <= 1 ? a + u * (b - a) + v * (c - a) : d + (1 - u) * (c - d) + (1 - v) * (b - d);
            }

            float GP(int f, int i, int j) { int PS = PG + 1; return grid[(f * PS + math.clamp(i, 0, PG)) * PS + math.clamp(j, 0, PG)]; }

            static int FaceOf(float3 s)
            {
                float ax = math.abs(s.x), ay = math.abs(s.y), az = math.abs(s.z);
                if (ax >= ay && ax >= az) return s.x > 0 ? 0 : 1;
                if (ay >= az) return s.y > 0 ? 2 : 3;
                return s.z > 0 ? 4 : 5;
            }

            // EvoPlanet.Faces
            static void Axes(int f, out float3 n, out float3 a, out float3 b)
            {
                switch (f)
                {
                    case 0: n = new float3(1, 0, 0); a = new float3(0, 1, 0); b = new float3(0, 0, 1); break;
                    case 1: n = new float3(-1, 0, 0); a = new float3(0, 0, 1); b = new float3(0, 1, 0); break;
                    case 2: n = new float3(0, 1, 0); a = new float3(0, 0, 1); b = new float3(1, 0, 0); break;
                    case 3: n = new float3(0, -1, 0); a = new float3(1, 0, 0); b = new float3(0, 0, 1); break;
                    case 4: n = new float3(0, 0, 1); a = new float3(1, 0, 0); b = new float3(0, 1, 0); break;
                    default: n = new float3(0, 0, -1); a = new float3(0, 1, 0); b = new float3(1, 0, 0); break;
                }
            }

            static int FaceCoords(float3 s, int N, out float fi, out float fj)
            {
                int f = FaceOf(s);
                Axes(f, out var a0, out var a1, out var a2);
                float pn = math.dot(s, a0), pu = math.dot(s, a1), pv = math.dot(s, a2);
                fi = ((float)math.atan2((double)pu, (double)pn) / (2 * QP) + 0.5f) * N;
                fj = ((float)math.atan2((double)pv, (double)pn) / (2 * QP) + 0.5f) * N;
                return f;
            }

            static int CellOf(float3 s, int N)
            {
                int f = FaceCoords(s, N, out float fi, out float fj);
                int i = math.clamp((int)fi, 0, N - 1), j = math.clamp((int)fj, 0, N - 1);
                return f * N * N + i * N + j;
            }

            static float Sample(float* field, float3 s, int N)
            {
                int f = FaceCoords(s, N, out float fi, out float fj);
                fi -= 0.5f; fj -= 0.5f;
                int i = (int)math.floor(fi), j = (int)math.floor(fj);
                float u = math.saturate(fi - i), v = math.saturate(fj - j);
                int i0 = math.clamp(i, 0, N - 1), i1 = math.clamp(i + 1, 0, N - 1), j0 = math.clamp(j, 0, N - 1), j1 = math.clamp(j + 1, 0, N - 1);
                int o = f * N * N;
                return math.lerp(math.lerp(field[o + i0 * N + j0], field[o + i1 * N + j0], u),
                                 math.lerp(field[o + i0 * N + j1], field[o + i1 * N + j1], u), v);
            }
        }
    }
}
