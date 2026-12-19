using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlanetForge
{
    /// <summary>Owns the GPU particle state and runs ForgeSim.compute. See the compute file for the physics.</summary>
    public sealed class ForgeSim : IDisposable
    {
        public const int BondSlots = PlanetBuilder.BondSlots;
        public const int HashSize = 1 << 19;
        public const int GravRes = 48;
        public const int VolRes = 192;
        public const int SpawnReserve = 8192;

        readonly ComputeShader cs;
        readonly int kHashClear, kInsert, kGravClear, kGravBin, kGravCompact, kGravity, kForces, kIntegrate, kVolClear, kVolSplat, kVolResolve;

        public GraphicsBuffer particles, derivs, grav, bonds, props, head, next, posR, anchors, gAcc, gCells, gCount, volAcc;
        public RenderTexture volume;
        public int capacity;        // buffer size
        public int count;           // particles in use (built + spawned so far)
        int builtCount, spawnCursor;
        public float particleRadius = 0.5f;
        public float domainSize = 200f;
        public double simTime;
        public int lastSubsteps;
        public bool timeLimited;    // substep cap reached: the sim runs slower than asked

        public ForgeSim(ComputeShader shader)
        {
            cs = shader;
            kHashClear = cs.FindKernel("HashClear"); kInsert = cs.FindKernel("Insert");
            kGravClear = cs.FindKernel("GravClear"); kGravBin = cs.FindKernel("GravBin");
            kGravCompact = cs.FindKernel("GravCompact"); kGravity = cs.FindKernel("Gravity");
            kForces = cs.FindKernel("Forces"); kIntegrate = cs.FindKernel("Integrate");
            kVolClear = cs.FindKernel("VolClear"); kVolSplat = cs.FindKernel("VolSplat"); kVolResolve = cs.FindKernel("VolResolve");
        }

        public bool ready => particles != null && count > 0;

        public void Load(BuildResult r)
        {
            ReleaseParticleBuffers();
            builtCount = r.count;
            count = r.count;
            spawnCursor = 0;
            capacity = Mathf.Max(256, r.count + SpawnReserve);
            particleRadius = r.particleRadius;
            domainSize = r.domainSize;
            simTime = 0;

            int stride = System.Runtime.InteropServices.Marshal.SizeOf<GpuParticle>();
            particles = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, stride);
            derivs = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 48);
            grav = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 16);
            bonds = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity * BondSlots, 4);
            props = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 4);
            next = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 4);
            posR = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 16);
            anchors = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 16);
            var anc = new Vector4[capacity];
            if (r.anchors != null) Array.Copy(r.anchors, anc, Mathf.Min(r.anchors.Length, capacity));
            anchors.SetData(anc);

            var init = new GpuParticle[capacity];
            Array.Copy(r.particles, init, r.count);
            particles.SetData(init);
            var b = new int[capacity * BondSlots];
            for (int i = 0; i < b.Length; i++) b[i] = -1;
            Array.Copy(r.bonds, b, r.bonds.Length);
            bonds.SetData(b);
            derivs.SetData(new float[capacity * 12]);
            grav.SetData(new Vector4[capacity]);
            var neg = new int[capacity]; for (int i = 0; i < capacity; i++) neg[i] = -1;
            props.SetData(neg); next.SetData(neg);

            if (head == null)
            {
                head = new GraphicsBuffer(GraphicsBuffer.Target.Structured, HashSize, 4);
                gAcc = new GraphicsBuffer(GraphicsBuffer.Target.Structured, GravRes * GravRes * GravRes * 4, 4);
                gCells = new GraphicsBuffer(GraphicsBuffer.Target.Structured, GravRes * GravRes * GravRes, 16);
                gCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 4, 4);
                volAcc = new GraphicsBuffer(GraphicsBuffer.Target.Structured, VolRes * VolRes * VolRes, 4);
                volume = new RenderTexture(VolRes, VolRes, 0, RenderTextureFormat.RFloat)
                {
                    dimension = TextureDimension.Tex3D, volumeDepth = VolRes, enableRandomWrite = true,
                    wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "ForgeShadowVolume",
                };
                volume.Create();
            }
            BindAll();
        }

        /// <summary>Appends particles (e.g. a projectile) into the spawn reserve, recycling it round-robin.
        /// Bond indices in `b` are local to `p` and get offset here.</summary>
        public void Spawn(GpuParticle[] p, int[] b, Vector4[] anc = null)
        {
            if (!ready || p.Length == 0 || p.Length > SpawnReserve) return;
            if (spawnCursor + p.Length > SpawnReserve) spawnCursor = 0;
            int start = builtCount + spawnCursor;
            var bb = new int[b.Length];
            for (int i = 0; i < b.Length; i++) bb[i] = b[i] < 0 ? -1 : b[i] + start;
            particles.SetData(p, 0, start, p.Length);
            bonds.SetData(bb, 0, start * BondSlots, bb.Length);
            if (anc != null) anchors.SetData(anc, 0, start, anc.Length);
            spawnCursor += p.Length;
            count = Mathf.Max(count, start + p.Length);
        }

        void BindAll()
        {
            int[] all = { kHashClear, kInsert, kGravClear, kGravBin, kGravCompact, kGravity, kForces, kIntegrate, kVolClear, kVolSplat, kVolResolve };
            foreach (int k in all)
            {
                cs.SetBuffer(k, "_P", particles); cs.SetBuffer(k, "_D", derivs); cs.SetBuffer(k, "_Grav", grav);
                cs.SetBuffer(k, "_Bonds", bonds); cs.SetBuffer(k, "_Prop", props); cs.SetBuffer(k, "_Head", head);
                cs.SetBuffer(k, "_Next", next); cs.SetBuffer(k, "_PosR", posR); cs.SetBuffer(k, "_GAcc", gAcc); cs.SetBuffer(k, "_GCells", gCells);
                cs.SetBuffer(k, "_GCount", gCount); cs.SetBuffer(k, "_VolAcc", volAcc);
                cs.SetTexture(k, "_Vol", volume);
            }
        }

        public Vector3 domainOrigin => Vector3.one * (-domainSize * 0.5f);

        void SetParams(ForgeSettings s, float dt)
        {
            float w = Mathf.Max(5f, s.stiffness);
            cs.SetInt("_Count", count);
            cs.SetInt("_HashMask", HashSize - 1);
            cs.SetFloat("_Cell", particleRadius * 2f * 1.31f);
            cs.SetFloat("_Dt", dt);
            cs.SetFloat("_W", w); cs.SetFloat("_W2", w * w);
            cs.SetFloat("_Zeta", Mathf.Clamp(s.damping, 0f, 1.5f));
            cs.SetFloat("_BondZeta", 0.2f); cs.SetFloat("_BondStiff", 1f);
            cs.SetFloat("_Shear", 0.6f); cs.SetFloat("_TanRatio", 1f);
            cs.SetFloat("_Mu", s.friction);
            cs.SetFloat("_CohS", s.cohesion); cs.SetFloat("_CohL", s.liquidCohesion);
            cs.SetFloat("_AdhRange", 0.15f);
            cs.SetFloat("_StickV", s.stickSpeed);
            cs.SetFloat("_BondBreak", s.bondStrength);
            cs.SetFloat("_HeatGain", s.heatGain);
            cs.SetFloat("_Cond", s.conduction);
            cs.SetFloat("_Rad", s.radiation);
            cs.SetFloat("_TBg", s.ambientTemp);
            cs.SetFloat("_MaxSpeed", 400f);
            cs.SetFloat("_G", s.gravity);
            float gCell = domainSize / GravRes;
            cs.SetFloat("_GCell", gCell);
            cs.SetFloat("_Eps2", (0.6f * gCell) * (0.6f * gCell));
            cs.SetVector("_GOrigin", domainOrigin);
            cs.SetInt("_GRes", GravRes);
            cs.SetVector("_VOrigin", domainOrigin);
            cs.SetFloat("_VVoxel", domainSize / VolRes);
            cs.SetInt("_VRes", VolRes);
        }

        static int Groups(int n, int size) => Mathf.Max(1, (n + size - 1) / size);

        /// <summary>The largest stable substep: stiff contacts with up to ~12 neighbours.</summary>
        public float MaxStableDt(ForgeSettings s) => 0.5f / (Mathf.Max(5f, s.stiffness) * Mathf.Sqrt(12f));

        /// <summary>Advances the simulation by `frameDt * timeScale` seconds of sim time (fewer if the substep cap bites).</summary>
        public void Advance(ForgeSettings s, float frameDt)
        {
            if (!ready) return;
            float want = Mathf.Min(frameDt, 1f / 20f) * s.timeScale;
            if (want <= 0f) return;
            float dtMax = MaxStableDt(s);
            int n = Mathf.CeilToInt(want / dtMax);
            timeLimited = n > s.maxSubsteps;
            n = Mathf.Clamp(n, 1, Mathf.Max(1, s.maxSubsteps));
            float dt = timeLimited ? dtMax : want / n;
            lastSubsteps = n;
            SetParams(s, dt);

            // once per frame: gravity field from the mass grid
            cs.SetInt("_ClearCount", GravRes * GravRes * GravRes * 4);
            cs.Dispatch(kGravClear, Groups(GravRes * GravRes * GravRes * 4, 256), 1, 1);
            cs.Dispatch(kGravBin, Groups(count, 128), 1, 1);
            cs.Dispatch(kGravCompact, Groups(GravRes * GravRes * GravRes, 256), 1, 1);
            cs.Dispatch(kGravity, Groups(count, 128), 1, 1);

            for (int k = 0; k < n; k++)
            {
                cs.SetInt("_ClearCount", HashSize);
                cs.Dispatch(kHashClear, Groups(HashSize, 256), 1, 1);
                cs.Dispatch(kInsert, Groups(count, 128), 1, 1);
                cs.Dispatch(kForces, Groups(count, 128), 1, 1);
                cs.Dispatch(kIntegrate, Groups(count, 128), 1, 1);
            }
            simTime += dt * n;
        }

        /// <summary>Rebuilds the occupancy volume used for shadows; call once per rendered frame.</summary>
        public void UpdateVolume(ForgeSettings s)
        {
            if (!ready) return;
            SetParams(s, 0.001f);
            int v3 = VolRes * VolRes * VolRes;
            cs.SetInt("_ClearCount", v3);
            cs.Dispatch(kVolClear, Groups(v3, 256), 1, 1);
            cs.Dispatch(kVolSplat, Groups(count, 128), 1, 1);
            cs.Dispatch(kVolResolve, VolRes / 4, VolRes / 4, VolRes / 4);
        }

        void ReleaseParticleBuffers()
        {
            particles?.Release(); derivs?.Release(); grav?.Release(); bonds?.Release(); props?.Release(); next?.Release();
            posR?.Release(); anchors?.Release();
            particles = derivs = grav = bonds = props = next = posR = anchors = null;
        }

        public void Dispose()
        {
            ReleaseParticleBuffers();
            head?.Release(); gAcc?.Release(); gCells?.Release(); gCount?.Release(); volAcc?.Release();
            head = gAcc = gCells = gCount = volAcc = null;
            if (volume != null) { volume.Release(); ForgeView.Kill(volume); volume = null; }
        }
    }
}
