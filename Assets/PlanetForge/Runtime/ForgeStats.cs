using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlanetForge
{
    /// <summary>Reads the particle and bond buffers back a couple of times a second (asynchronously) and summarises them:
    /// bodies (connected components of the bond graph), the largest body's centre, temperatures, phases, energy.</summary>
    public sealed class ForgeStats
    {
        public int alive, bondCount, molten, vapor, bodies, fragments, largest;
        public float maxTemp, meanTemp, kinetic;
        public Vector3 focus;            // centre of mass of the largest body
        public bool hasFocus;
        public float interval = 1f;

        float timer;
        int generation, request;
        volatile int pendingParts;   // readbacks + analysis in flight; the arrays are not touched again until it is 0
        GpuParticle[] P = new GpuParticle[0];
        int[] B = new int[0];
        int[] parent = new int[0], size = new int[0];
        int n;

        public void Reset() { timer = 0; hasFocus = false; generation++; pendingParts = 0; }

        /// <summary>Blocking readback, for batch tools (async callbacks do not run in edit-mode batch runs).</summary>
        public void ReadNow(ForgeSim sim)
        {
            if (!sim.ready) return;
            generation++; pendingParts = 0;
            n = sim.count;
            if (P.Length < n) P = new GpuParticle[n];
            if (B.Length < n * ForgeSim.BondSlots) B = new int[n * ForgeSim.BondSlots];
            sim.particles.GetData(P, 0, 0, n);
            sim.bonds.GetData(B, 0, 0, n * ForgeSim.BondSlots);
            Analyse(n);
        }

        public void Tick(ForgeSim sim, float dt, bool force = false)
        {
            if (!sim.ready) return;
            timer -= dt;
            if ((timer > 0 && !force) || pendingParts > 0) return;
            timer = interval;
            n = sim.count;
            if (P.Length < n) P = new GpuParticle[n];
            int nb = n * ForgeSim.BondSlots;
            if (B.Length < nb) B = new int[nb];
            int gen = generation, req = ++request, cnt = n;
            pendingParts = 3;   // two readbacks, then the analysis on a worker thread
            void Arrived()
            {
                if (Interlocked.Decrement(ref arrivals) > 0) return;
                Task.Run(() => { try { Analyse(cnt); } finally { pendingParts = 0; } });
            }
            arrivals = 2;
            AsyncGPUReadback.Request(sim.particles, cnt * 64, 0, r =>
            {
                if (gen != generation || req != request) { pendingParts = 0; return; }
                if (r.hasError) { pendingParts = 0; return; }
                NativeArray<GpuParticle>.Copy(r.GetData<GpuParticle>(), 0, P, 0, cnt);
                Arrived();
            });
            AsyncGPUReadback.Request(sim.bonds, nb * 4, 0, r =>
            {
                if (gen != generation || req != request) { pendingParts = 0; return; }
                if (r.hasError) { pendingParts = 0; return; }
                NativeArray<int>.Copy(r.GetData<int>(), 0, B, 0, nb);
                Arrived();
            });
        }

        int arrivals;

        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }

        void Analyse(int cnt)
        {
            if (parent.Length < cnt) { parent = new int[cnt]; size = new int[cnt]; }
            int a = 0, bc = 0, mo = 0, va = 0; float mx = 0; double sumT = 0, ke = 0;
            for (int i = 0; i < cnt; i++)
            {
                parent[i] = i; size[i] = 0;
                var p = P[i];
                if ((p.flags & 1) == 0) continue;
                a++;
                if (p.temp > mx) mx = p.temp;
                sumT += p.temp;
                ke += 0.5 * p.mass * p.vel.sqrMagnitude;
                if (p.temp >= Materials.Vapor(p.comp)) va++;
                else if (p.temp >= Materials.Melt(p.comp)) mo++;
            }
            for (int i = 0; i < cnt; i++)
            {
                if ((P[i].flags & 1) == 0) continue;
                for (int k = 0; k < ForgeSim.BondSlots; k++)
                {
                    int j = B[i * ForgeSim.BondSlots + k];
                    if (j <= i || j >= cnt) continue;
                    bc++;
                    int ri = Find(i), rj = Find(j);
                    if (ri != rj) parent[ri] = rj;
                }
            }
            for (int i = 0; i < cnt; i++) if ((P[i].flags & 1) != 0) size[Find(i)]++;
            int bodiesN = 0, frags = 0, bestRoot = -1, bestSize = 0;
            for (int i = 0; i < cnt; i++)
            {
                if (size[i] == 0) continue;
                if (size[i] >= 40) bodiesN++; else frags++;
                if (size[i] > bestSize) { bestSize = size[i]; bestRoot = i; }
            }
            if (bestRoot >= 0 && bestSize < a / 20)
            {
                // nothing solid of note (all melt, or rubble): follow the centre of mass instead
                Vector3 c = Vector3.zero; double m = 0;
                for (int i = 0; i < cnt; i++) if ((P[i].flags & 1) != 0) { c += P[i].pos * P[i].mass; m += P[i].mass; }
                if (m > 0) { focus = c / (float)m; hasFocus = true; }
            }
            else if (bestRoot >= 0)
            {
                // the largest body's centre of mass
                Vector3 c = Vector3.zero; double m = 0;
                for (int i = 0; i < cnt; i++)
                    if ((P[i].flags & 1) != 0 && Find(i) == bestRoot) { c += P[i].pos * P[i].mass; m += P[i].mass; }
                if (m > 0) { focus = c / (float)m; hasFocus = true; }
            }
            alive = a; bondCount = bc; molten = mo; vapor = va; bodies = bodiesN; fragments = frags; largest = bestSize;
            maxTemp = mx; meanTemp = a > 0 ? (float)(sumT / a) : 0; kinetic = (float)ke;
        }
    }
}
