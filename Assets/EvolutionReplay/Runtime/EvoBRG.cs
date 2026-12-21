using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>The planet's many small meshes (creature parts, plants, L-trees, ground cover) drawn through one
    /// BatchRendererGroup instead of a Graphics.RenderMeshInstanced call per mesh. Such a call builds a batch, uploads its
    /// instances and culls them for the camera and each shadow cascade, every frame: ~40-50 us of main-thread work each,
    /// whatever it holds, and a frame made ~500 of them (with the pooled renderers that stood in for single meshes, ~4000
    /// draw calls). Here meshes and materials are registered once, every instance of the frame goes up in one buffer, and
    /// the culling (a Burst job per view: the camera, each shadow cascade) hands Unity draw commands straight away.
    ///
    /// Per frame: BeginFrame (the director, with EvoCull.Begin), then the owners ask Group(mesh, material, ...) and Add
    /// their instances; the upload happens as rendering begins. The shader reads the instance's matrix and its _EvoGrow,
    /// _EvoRecol, _EvoFlexA/B from the buffer (Evolution/VertexLit's DOTS_INSTANCING_ON variants, EvoInstProps.hlsl), so
    /// the picture is the one the instanced calls drew. A mesh about to be destroyed must be Forgotten first.
    ///
    /// Off (enabled false, or no raw-buffer support): the owners draw as before (EvoFrameProfile -profAlt nobrg).</summary>
    public sealed unsafe class EvoBRG : IDisposable
    {
        public static bool enabled = true;
        /// <summary>This frame's renderer, if the owners should use it.</summary>
        public static EvoBRG Current { get; private set; }
        public static bool Use => enabled && Current != null && Current.ready;

        // the buffer: a zeroed header (what an unset property reads), then each property's array for the capacity
        const int Header = 16;                            // floats
        const int FloatsPerInstance = 12 + 12 + 1 + 4 + 4 + 4;
        static readonly int IdO2W = Shader.PropertyToID("unity_ObjectToWorld"), IdW2O = Shader.PropertyToID("unity_WorldToObject"),
                            IdGrow = Shader.PropertyToID("_EvoGrow"), IdRecol = Shader.PropertyToID("_EvoRecol"),
                            IdFlexA = Shader.PropertyToID("_EvoFlexA"), IdFlexB = Shader.PropertyToID("_EvoFlexB");

        struct GroupInfo
        {
            public BatchMeshID mesh; public BatchMaterialID mat; public int shadows;
            public int start, count;                      // this frame's instances, after the upload's sort
            public int tris;                              // (stats)
        }

        // ---- stats (profiling only, off by default): what each view draws, per mesh
        /// <summary>Collect per-mesh draw stats (statTable). statPx: a camera instance under this many pixels across counts as tiny.</summary>
        public static bool stats;
        public static float statPx = 2f;
        /// <summary>Per mesh name (digits as #): [0] camera instances, [1] camera tris, [2] tiny camera instances,
        /// [3] tiny camera tris, [4] shadow instances (one per cascade drawn into), [5] shadow tris. Summed over frames.</summary>
        public static readonly Dictionary<string, long[]> statTable = new Dictionary<string, long[]>();
        public static int statFrames;
        NativeArray<long> gstat;
        float statPxScale;

        void FoldStats()
        {
            if (!gstat.IsCreated) return;
            statFrames++;
            for (int g = 0; g < groups.Length && g * 6 + 5 < gstat.Length; g++)
            {
                bool any = false;
                for (int q = 0; q < 6; q++) any |= gstat[g * 6 + q] != 0;
                if (!any) continue;
                string nm = groupMesh[g] != null ? System.Text.RegularExpressions.Regex.Replace(groupMesh[g].name, "[0-9]+", "#") : "?";
                if (!statTable.TryGetValue(nm, out var row)) statTable[nm] = row = new long[6];
                for (int q = 0; q < 6; q++) { row[q] += gstat[g * 6 + q]; gstat[g * 6 + q] = 0; }
            }
        }

        BatchRendererGroup brg;
        GraphicsBuffer gpu;
        BatchID batch;
        int capacity;
        bool ready;

        readonly Dictionary<Mesh, BatchMeshID> meshes = new Dictionary<Mesh, BatchMeshID>();
        readonly Dictionary<Material, BatchMaterialID> mats = new Dictionary<Material, BatchMaterialID>();
        readonly Dictionary<(int mesh, int mat, bool sh), int> groupOf = new Dictionary<(int, int, bool), int>();
        readonly List<Mesh> groupMesh = new List<Mesh>();
        NativeList<GroupInfo> groups;
        NativeList<float4> groupBounds;                   // xyz local centre, w local radius
        NativeList<float2> groupPad;                      // x radius multiplier (animation), y pad (world units)

        // this frame's instances, as added
        NativeList<float4x4> iMat;
        NativeList<float> iGrow;
        NativeList<float4> iRecol, iFlexA, iFlexB;
        NativeList<int> iGroup;
        // after the upload: culling spheres in buffer order, and the staging copy of the buffer
        NativeArray<float4> spheres;
        NativeArray<float> staging;
        int uploaded = -1, uploadedN = -1, count, beganAt = int.MinValue;
        JobHandle culls;
        int frame;

        public int Instances => count;
        public int Groups => groups.IsCreated ? groups.Length : 0;
        /// <summary>Draw commands handed to Unity over all views since the last read (profiling).</summary>
        public static int statViews;

        public EvoBRG()
        {
            if (!SystemInfo.supportsComputeShaders || BatchRendererGroup.BufferTarget != BatchBufferTarget.RawBuffer) return;
            brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
            brg.SetGlobalBounds(new Bounds(Vector3.zero, Vector3.one * 1e5f));
            groups = new NativeList<GroupInfo>(256, Allocator.Persistent);
            groupBounds = new NativeList<float4>(256, Allocator.Persistent);
            groupPad = new NativeList<float2>(256, Allocator.Persistent);
            iMat = new NativeList<float4x4>(8192, Allocator.Persistent);
            iGrow = new NativeList<float>(8192, Allocator.Persistent);
            iRecol = new NativeList<float4>(8192, Allocator.Persistent);
            iFlexA = new NativeList<float4>(8192, Allocator.Persistent);
            iFlexB = new NativeList<float4>(8192, Allocator.Persistent);
            iGroup = new NativeList<int>(8192, Allocator.Persistent);
            Grow(16384);
            RenderPipelineManager.beginContextRendering += OnBeginRendering;
            ready = true;
            Current = this;
        }

        public void Dispose()
        {
            if (!ready) return;
            ready = false;
            RenderPipelineManager.beginContextRendering -= OnBeginRendering;
            culls.Complete();
            if (Current == this) Current = null;
            brg.RemoveBatch(batch);
            foreach (var id in meshes.Values) brg.UnregisterMesh(id);
            foreach (var id in mats.Values) brg.UnregisterMaterial(id);
            meshes.Clear(); mats.Clear(); groupOf.Clear(); groupMesh.Clear();
            brg.Dispose();
            gpu?.Dispose(); gpu = null;
            groups.Dispose(); groupBounds.Dispose(); groupPad.Dispose();
            if (gstat.IsCreated) gstat.Dispose();
            iMat.Dispose(); iGrow.Dispose(); iRecol.Dispose(); iFlexA.Dispose(); iFlexB.Dispose(); iGroup.Dispose();
            if (spheres.IsCreated) spheres.Dispose();
            if (staging.IsCreated) staging.Dispose();
        }

        void Grow(int need)
        {
            int cap = Mathf.Max(capacity, 1024);
            while (cap < need) cap *= 2;
            if (cap == capacity && gpu != null) return;
            culls.Complete();
            if (gpu != null) { brg.RemoveBatch(batch); gpu.Dispose(); }
            capacity = cap;
            gpu = new GraphicsBuffer(GraphicsBuffer.Target.Raw, Header + FloatsPerInstance * cap, 4);
            gpu.SetData(new float[Header]);
            var md = new NativeArray<MetadataValue>(6, Allocator.Temp);
            md[0] = new MetadataValue { NameID = IdO2W, Value = 0x80000000u | (uint)(4 * OffO2W) };
            md[1] = new MetadataValue { NameID = IdW2O, Value = 0x80000000u | (uint)(4 * OffW2O) };
            md[2] = new MetadataValue { NameID = IdGrow, Value = 0x80000000u | (uint)(4 * OffGrow) };
            md[3] = new MetadataValue { NameID = IdRecol, Value = 0x80000000u | (uint)(4 * OffRecol) };
            md[4] = new MetadataValue { NameID = IdFlexA, Value = 0x80000000u | (uint)(4 * OffFlexA) };
            md[5] = new MetadataValue { NameID = IdFlexB, Value = 0x80000000u | (uint)(4 * OffFlexB) };
            batch = brg.AddBatch(md, gpu.bufferHandle);
            md.Dispose();
            if (spheres.IsCreated) spheres.Dispose();
            if (staging.IsCreated) staging.Dispose();
            spheres = new NativeArray<float4>(cap, Allocator.Persistent);
            staging = new NativeArray<float>(Header + FloatsPerInstance * cap, Allocator.Persistent);
        }

        // where each property's array starts (floats; the capacity is a multiple of 1024, so float4 arrays stay 16-byte aligned)
        int OffO2W => Header;
        int OffW2O => Header + 12 * capacity;
        int OffGrow => Header + 24 * capacity;
        int OffRecol => Header + 25 * capacity;
        int OffFlexA => Header + 29 * capacity;
        int OffFlexB => Header + 33 * capacity;

        // ------------------------------------------------------------ the owners
        /// <summary>Start a frame: last frame's instances go.</summary>
        public void BeginFrame()
        {
            if (!ready) return;
            culls.Complete();
            if (stats) FoldStats();
            frame++; beganAt = Time.frameCount;
            var mc = Camera.main;
            statPxScale = (mc != null ? mc.pixelHeight : Screen.height) * 0.5f;
            iMat.Clear(); iGrow.Clear(); iRecol.Clear(); iFlexA.Clear(); iFlexB.Clear(); iGroup.Clear();
            if (frame % 300 == 0) Purge();
        }

        /// <summary>The group to Add a mesh's instances to (this frame). radiusMul and pad widen its culling sphere for what
        /// the shader moves past the vertices (flexing, swaying, breathing).</summary>
        public int Group(Mesh mesh, Material mat, bool shadows, float radiusMul = 1f, float pad = 0.5f)
        {
            if (!meshes.TryGetValue(mesh, out var mid)) meshes[mesh] = mid = brg.RegisterMesh(mesh);
            if (!mats.TryGetValue(mat, out var tid)) mats[mat] = tid = brg.RegisterMaterial(mat);
            var key = ((int)mid.value, (int)tid.value, shadows);
            if (!groupOf.TryGetValue(key, out int g))
            {
                g = groups.Length;
                groupOf[key] = g;
                groups.Add(new GroupInfo { mesh = mid, mat = tid, shadows = shadows ? 1 : 0, tris = (int)(mesh.GetIndexCount(0) / 3) });
                var b = mesh.bounds;
                groupBounds.Add(new float4(b.center.x, b.center.y, b.center.z, b.extents.magnitude));
                groupPad.Add(new float2(radiusMul, pad));
                groupMesh.Add(mesh);
            }
            else groupPad[g] = new float2(radiusMul, pad);
            return g;
        }

        public void Add(int group, in Matrix4x4 m, float grow = 1f)
        {
            iMat.Add(m); iGrow.Add(grow); iRecol.Add(default); iFlexA.Add(default); iFlexB.Add(default); iGroup.Add(group);
        }

        // ---- kept blocks: instances an owner builds once (when what they show changes) and hands over each frame in one copy
        /// <summary>Instances kept from frame to frame (AddBlock): each run of them a mesh, material and culling padding
        /// (Begin), each instance a matrix and a _EvoGrow value; colour and flex are zero. Built on the main thread.</summary>
        public sealed class Block
        {
            internal Matrix4x4[] mat = new Matrix4x4[8];
            internal float[] grow = new float[8];
            internal int[] group = new int[8];
            internal int n;
            internal readonly List<(Mesh mesh, Material mat, bool sh, float rmul, float pad, int start)> segs = new List<(Mesh, Material, bool, float, float, int)>();
            internal EvoBRG owner; internal int gen = -1;
            public int Count => n;
            public void Clear() { n = 0; segs.Clear(); owner = null; gen = -1; }
            /// <summary>The next instances are this mesh's (as Group's arguments).</summary>
            public void Begin(Mesh mesh, Material material, bool shadows, float radiusMul = 1f, float pad = 0.5f)
            {
                segs.Add((mesh, material, shadows, radiusMul, pad, n)); owner = null;
            }
            public void Add(in Matrix4x4 m, float g = 1f)
            {
                if (n == mat.Length) { int c = n * 2; System.Array.Resize(ref mat, c); System.Array.Resize(ref grow, c); System.Array.Resize(ref group, c); }
                mat[n] = m; grow[n] = g; n++;
            }
        }
        int layoutGen;                                    // bumped when group indices change (Purge's compaction, a mesh dropped)

        /// <summary>This frame: the block's instances, in one copy (its groups looked up again only when the layout changed).
        /// False (nothing added) if one of its meshes or materials is gone: the owner should build it again.</summary>
        public bool AddBlock(Block b)
        {
            if (b == null || b.n == 0) return true;
            for (int s = 0; s < b.segs.Count; s++) if (b.segs[s].mesh == null || b.segs[s].mat == null) return false;   // (destroyed)
            if (b.owner != this || b.gen != layoutGen)
            {
                for (int s = 0; s < b.segs.Count; s++)
                {
                    var sg = b.segs[s];
                    int e = s + 1 < b.segs.Count ? b.segs[s + 1].start : b.n;
                    int g = Group(sg.mesh, sg.mat, sg.sh, sg.rmul, sg.pad);
                    for (int i = sg.start; i < e; i++) b.group[i] = g;
                }
                b.owner = this; b.gen = layoutGen;
            }
            int n = b.n, o = Reserve(n);
            fixed (Matrix4x4* s0 = b.mat) UnsafeUtility.MemCpy((float4x4*)iMat.GetUnsafePtr() + o, s0, 64L * n);
            fixed (float* s1 = b.grow) UnsafeUtility.MemCpy((float*)iGrow.GetUnsafePtr() + o, s1, 4L * n);
            fixed (int* s2 = b.group) UnsafeUtility.MemCpy((int*)iGroup.GetUnsafePtr() + o, s2, 4L * n);
            UnsafeUtility.MemClear((float4*)iRecol.GetUnsafePtr() + o, 16L * n);
            UnsafeUtility.MemClear((float4*)iFlexA.GetUnsafePtr() + o, 16L * n);
            UnsafeUtility.MemClear((float4*)iFlexB.GetUnsafePtr() + o, 16L * n);
            return true;
        }

        // ---- bulk adds: a mesh's instances in one copy (one capacity/safety check per list, not six per instance)
        public static bool bulk = true;                  // (off: one Add per instance, as before; EvoFrameProfile -profAlt nobulk)
        int Reserve(int n)
        {
            int o = iMat.Length, e = o + n;
            iMat.ResizeUninitialized(e); iGrow.ResizeUninitialized(e); iRecol.ResizeUninitialized(e);
            iFlexA.ResizeUninitialized(e); iFlexB.ResizeUninitialized(e); iGroup.ResizeUninitialized(e);
            return o;
        }
        void FillPlain(int o, int n, int group, float grow)
        {
            float* gr = (float*)iGrow.GetUnsafePtr() + o; int* gp = (int*)iGroup.GetUnsafePtr() + o;
            for (int i = 0; i < n; i++) { gr[i] = grow; gp[i] = group; }
            UnsafeUtility.MemClear((float4*)iRecol.GetUnsafePtr() + o, 16L * n);
            UnsafeUtility.MemClear((float4*)iFlexA.GetUnsafePtr() + o, 16L * n);
            UnsafeUtility.MemClear((float4*)iFlexB.GetUnsafePtr() + o, 16L * n);
        }
        /// <summary>Add(group, m[i], grow) for i in [start, start + n).</summary>
        public void AddRange(int group, Matrix4x4[] m, int start, int n, float grow = 1f)
        {
            if (n <= 0) return;
            if (!bulk) { for (int i = 0; i < n; i++) Add(group, m[start + i], grow); return; }
            int o = Reserve(n);
            fixed (Matrix4x4* src = &m[start]) UnsafeUtility.MemCpy((float4x4*)iMat.GetUnsafePtr() + o, src, 64L * n);
            FillPlain(o, n, group, grow);
        }
        /// <summary>Add(group, l[i]) for each matrix of the list (grow: each instance's growth, clamped to 0..1, or 1).</summary>
        public void AddRange(int group, List<Matrix4x4> l, List<float> grow = null)
        {
            int n = l.Count;
            if (n <= 0) return;
            if (!bulk) { for (int i = 0; i < n; i++) Add(group, l[i], grow != null ? Mathf.Clamp01(grow[i]) : 1f); return; }
            int o = Reserve(n);
            var dm = (Matrix4x4*)iMat.GetUnsafePtr() + o;
            for (int i = 0; i < n; i++) dm[i] = l[i];
            FillPlain(o, n, group, 1f);
            if (grow != null) { float* gr = (float*)iGrow.GetUnsafePtr() + o; for (int i = 0; i < n; i++) gr[i] = math.saturate(grow[i]); }
        }
        /// <summary>Add(group, m[i], recol[i], flexA[i], flexB[i]) for i in [0, n).</summary>
        public void AddRange(int group, Matrix4x4[] m, Vector4[] recol, Vector4[] flexA, Vector4[] flexB, int n)
        {
            if (n <= 0) return;
            if (!bulk) { for (int i = 0; i < n; i++) Add(group, m[i], recol[i], flexA[i], flexB[i]); return; }
            int o = Reserve(n);
            fixed (Matrix4x4* s0 = m) UnsafeUtility.MemCpy((float4x4*)iMat.GetUnsafePtr() + o, s0, 64L * n);
            fixed (Vector4* s1 = recol) UnsafeUtility.MemCpy((float4*)iRecol.GetUnsafePtr() + o, s1, 16L * n);
            fixed (Vector4* s2 = flexA) UnsafeUtility.MemCpy((float4*)iFlexA.GetUnsafePtr() + o, s2, 16L * n);
            fixed (Vector4* s3 = flexB) UnsafeUtility.MemCpy((float4*)iFlexB.GetUnsafePtr() + o, s3, 16L * n);
            float* gr = (float*)iGrow.GetUnsafePtr() + o; int* gp = (int*)iGroup.GetUnsafePtr() + o;
            for (int i = 0; i < n; i++) { gr[i] = 1f; gp[i] = group; }
        }

        public void Add(int group, in Matrix4x4 m, in Vector4 recol, in Vector4 flexA, in Vector4 flexB)
        {
            iMat.Add(m); iGrow.Add(1f); iRecol.Add(recol); iFlexA.Add(flexA); iFlexB.Add(flexB); iGroup.Add(group);
        }

        /// <summary>A mesh about to be destroyed (or no longer drawn): unregistered, its groups dropped.</summary>
        public void Forget(Mesh mesh)
        {
            if (!ready || mesh == null || !meshes.TryGetValue(mesh, out var id)) return;
            culls.Complete();
            meshes.Remove(mesh);
            DropGroups(id);
            brg.UnregisterMesh(id);
        }

        void DropGroups(BatchMeshID id)
        {
            layoutGen++;
            var dead = new List<(int, int, bool)>();
            foreach (var kv in groupOf) if (kv.Key.mesh == (int)id.value) dead.Add(kv.Key);
            foreach (var k in dead)
            {
                int g = groupOf[k]; groupOf.Remove(k);
                var gi = groups[g]; gi.mesh = BatchMeshID.Null; groups[g] = gi; groupMesh[g] = null;
            }
        }

        /// <summary>Meshes destroyed without a Forget; and the group list compacted when it's mostly dead (no group index
        /// outlives a frame, so they can be renumbered between frames).</summary>
        void Purge()
        {
            var gone = new List<Mesh>();
            foreach (var kv in meshes) if (kv.Key == null) gone.Add(kv.Key);
            foreach (var m in gone) { var id = meshes[m]; meshes.Remove(m); DropGroups(id); brg.UnregisterMesh(id); }
            int live = groupOf.Count;
            if (groups.Length < 512 || live * 2 > groups.Length) return;
            var keys = new List<(int, int, bool)>(groupOf.Keys);
            var ng = new NativeList<GroupInfo>(live + 64, Allocator.Persistent);
            var nb = new NativeList<float4>(live + 64, Allocator.Persistent);
            var np = new NativeList<float2>(live + 64, Allocator.Persistent);
            var nm = new List<Mesh>(live + 64);
            foreach (var k in keys)
            {
                int g = groupOf[k];
                groupOf[k] = ng.Length;
                ng.Add(groups[g]); nb.Add(groupBounds[g]); np.Add(groupPad[g]); nm.Add(groupMesh[g]);
            }
            groups.Dispose(); groupBounds.Dispose(); groupPad.Dispose();
            groups = ng; groupBounds = nb; groupPad = np;
            layoutGen++;
            groupMesh.Clear(); groupMesh.AddRange(nm);
        }

        // ------------------------------------------------------------ upload
        void OnBeginRendering(ScriptableRenderContext ctx, List<Camera> cams)
        {
            if (!ready || (uploaded == frame && uploadedN == iMat.Length)) return;   // (more may come after an early render)
            uploaded = frame; uploadedN = iMat.Length;
            culls.Complete();
            int n = iMat.Length;
            count = n;
            int ng = groups.Length;
            for (int g = 0; g < ng; g++) { var gi = groups[g]; gi.count = 0; groups[g] = gi; }
            if (n == 0) return;
            Grow(n);
            // sort by group: each group's instances contiguous (its draw commands index ranges of them)
            var cnt = new NativeArray<int>(ng, Allocator.TempJob);
            var dest = new NativeArray<int>(n, Allocator.TempJob);
            var job = new SortJob { group = iGroup.AsArray(), cnt = cnt, dest = dest, groups = groups.AsArray() };
            job.Run();
            new PackJob
            {
                mat = iMat.AsArray(), grow = iGrow.AsArray(), recol = iRecol.AsArray(), flexA = iFlexA.AsArray(), flexB = iFlexB.AsArray(),
                group = iGroup.AsArray(), dest = dest, bounds = groupBounds.AsArray(), pad = groupPad.AsArray(),
                o2w = OffO2W, w2o = OffW2O, gr = OffGrow, rc = OffRecol, fa = OffFlexA, fb = OffFlexB,
                staging = staging, spheres = spheres,
                curve = EvoCull.Curve, curveCentre = EvoCull.CurveCentre,
            }.Schedule(n, 256).Complete();
            cnt.Dispose(); dest.Dispose();
            gpu.SetData(staging, OffO2W, OffO2W, 12 * n);
            gpu.SetData(staging, OffW2O, OffW2O, 12 * n);
            gpu.SetData(staging, OffGrow, OffGrow, n);
            gpu.SetData(staging, OffRecol, OffRecol, 4 * n);
            gpu.SetData(staging, OffFlexA, OffFlexA, 4 * n);
            gpu.SetData(staging, OffFlexB, OffFlexB, 4 * n);
        }

        [BurstCompile]
        struct SortJob : IJob
        {
            [ReadOnly] public NativeArray<int> group;
            public NativeArray<int> cnt, dest;
            public NativeArray<GroupInfo> groups;
            public void Execute()
            {
                for (int i = 0; i < group.Length; i++) cnt[group[i]]++;
                int s = 0;
                for (int g = 0; g < groups.Length; g++)
                {
                    var gi = groups[g]; gi.start = s; gi.count = cnt[g]; groups[g] = gi;
                    s += cnt[g]; cnt[g] = gi.start;
                }
                for (int i = 0; i < group.Length; i++) dest[i] = cnt[group[i]]++;
            }
        }

        [BurstCompile]
        struct PackJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float4x4> mat;
            [ReadOnly] public NativeArray<float> grow;
            [ReadOnly] public NativeArray<float4> recol, flexA, flexB;
            [ReadOnly] public NativeArray<int> group, dest;
            [ReadOnly] public NativeArray<float4> bounds;
            [ReadOnly] public NativeArray<float2> pad;
            public int o2w, w2o, gr, rc, fa, fb;
            [NativeDisableParallelForRestriction] public NativeArray<float> staging;
            [NativeDisableParallelForRestriction] public NativeArray<float4> spheres;
            public float curve; public float3 curveCentre;

            public void Execute(int i)
            {
                int d = dest[i];
                var m = mat[i];
                var inv = math.inverse(m);
                Pack(o2w + 12 * d, m);
                Pack(w2o + 12 * d, inv);
                staging[gr + d] = grow[i];
                Put(rc + 4 * d, recol[i]); Put(fa + 4 * d, flexA[i]); Put(fb + 4 * d, flexB[i]);
                // its culling sphere: the mesh's, moved and scaled, grown for what the shader moves (EvoCull.InstanceBounds)
                var b = bounds[group[i]]; var pd = pad[group[i]];
                float sc = math.sqrt(math.max(math.lengthsq(m.c0.xyz), math.max(math.lengthsq(m.c1.xyz), math.lengthsq(m.c2.xyz))));
                float r = b.w * pd.x * sc + pd.y;
                var c = math.mul(m, new float4(b.xyz, 1f)).xyz;
                if (curve > 0f)
                {   // the shader drops each vertex by d^2 * curve (flat runs, EvoCurve.hlsl)
                    float dx = c.x - curveCentre.x, dz = c.z - curveCentre.z, d2 = dx * dx + dz * dz;
                    c.y -= d2 * curve;
                    r += 2f * math.sqrt(d2) * curve * r + r * r * curve;
                }
                spheres[d] = new float4(c, r);
            }

            void Pack(int o, float4x4 m)
            {   // float3x4, column by column (what DOTS instancing reads as unity_ObjectToWorld)
                staging[o] = m.c0.x; staging[o + 1] = m.c0.y; staging[o + 2] = m.c0.z;
                staging[o + 3] = m.c1.x; staging[o + 4] = m.c1.y; staging[o + 5] = m.c1.z;
                staging[o + 6] = m.c2.x; staging[o + 7] = m.c2.y; staging[o + 8] = m.c2.z;
                staging[o + 9] = m.c3.x; staging[o + 10] = m.c3.y; staging[o + 11] = m.c3.z;
            }

            void Put(int o, float4 v) { staging[o] = v.x; staging[o + 1] = v.y; staging[o + 2] = v.z; staging[o + 3] = v.w; }
        }

        // ------------------------------------------------------------ culling
        JobHandle OnPerformCulling(BatchRendererGroup rg, BatchCullingContext ctx, BatchCullingOutput output, IntPtr user)
        {
            if (!ready || count == 0 || uploaded != frame || beganAt != Time.frameCount) return default;   // (a frame the owners skipped: nothing)
            bool light = ctx.viewType == BatchCullingViewType.Light;
            if (ctx.viewType != BatchCullingViewType.Camera && !light) return default;   // (editor picking, outlines)
            int ng = groups.Length, n = count;
            int nSplit = Mathf.Clamp(ctx.cullingSplits.Length, 1, 4);
            var outp = (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
            int maxCmd = Mathf.Min(ng * ((1 << nSplit) - 1), n) + 2;
            outp->drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<BatchDrawCommand>() * maxCmd, UnsafeUtility.AlignOf<long>(), Allocator.TempJob);
            outp->drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<BatchDrawRange>() * 2, UnsafeUtility.AlignOf<long>(), Allocator.TempJob);
            outp->visibleInstances = (int*)UnsafeUtility.Malloc(4 * n, UnsafeUtility.AlignOf<int>(), Allocator.TempJob);
            outp->drawCommandCount = 0; outp->drawRangeCount = 0; outp->visibleInstanceCount = 0;
            outp->instanceSortingPositions = null; outp->instanceSortingPositionFloatCount = 0;
            statViews++;
            long* gs = null;
            if (stats)
            {
                if (!gstat.IsCreated || gstat.Length < ng * 6) { culls.Complete(); if (gstat.IsCreated) { FoldStats(); gstat.Dispose(); } gstat = new NativeArray<long>(Mathf.NextPowerOfTwo(ng * 6 + 6), Allocator.Persistent); }
                gs = (long*)gstat.GetUnsafePtr();
            }
            float fov = ctx.lodParameters.fieldOfView;
            var h = new CullJob
            {
                gstat = gs, pads = groupPad.AsArray(), camPos = ctx.lodParameters.cameraPosition,
                pxScale = light || ctx.lodParameters.isOrthographic ? 0f : statPxScale / math.tan(math.radians(fov) * 0.5f), tinyPx = statPx,
                planes = ctx.cullingPlanes, splits = ctx.cullingSplits, nSplit = nSplit, light = light,
                spheres = spheres, groups = groups.AsArray(), batch = batch, count = n, output = outp,
                masks = new NativeArray<byte>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory),
            }.Schedule();
            culls = JobHandle.CombineDependencies(culls, h);
            return h;
        }

        [BurstCompile]
        struct CullJob : IJob
        {
            [ReadOnly] public NativeArray<Plane> planes;
            [ReadOnly] public NativeArray<CullingSplit> splits;
            [ReadOnly] public NativeArray<float4> spheres;
            [ReadOnly] public NativeArray<GroupInfo> groups;
            [DeallocateOnJobCompletion] public NativeArray<byte> masks;
            public int nSplit, count;
            public bool light;
            public BatchID batch;
            [NativeDisableUnsafePtrRestriction] public BatchCullingOutputDrawCommands* output;
            [NativeDisableUnsafePtrRestriction] public long* gstat;
            [ReadOnly] public NativeArray<float2> pads;
            public float3 camPos;
            public float pxScale, tinyPx;

            public void Execute()
            {
                var o = output;
                int cmd = 0, vis = 0, ranges = 0;
                int* per = stackalloc int[16];
                for (int pass = 0; pass < 2; pass++)
                {
                    if (light && pass == 1) break;                       // shadow maps: casters only
                    int begin = cmd;
                    for (int g = 0; g < groups.Length; g++)
                    {
                        var gi = groups[g];
                        if (gi.count == 0 || gi.mesh == BatchMeshID.Null || (gi.shadows == 1) != (pass == 0)) continue;
                        for (int k = 0; k < 16; k++) per[k] = 0;
                        int e = gi.start + gi.count;
                        long sInst = 0, sTiny = 0, sCasc = 0;
                        for (int i = gi.start; i < e; i++)
                        {
                            int m = Mask(spheres[i]);
                            masks[i] = (byte)m;
                            per[m]++;
                            if (gstat != null && m != 0)
                            {
                                sInst++; sCasc += math.countbits(m);
                                if (pxScale > 0f)
                                {   // the instance's own size (the culling sphere less its padding) across the screen
                                    var s = spheres[i]; var pd = pads[g];
                                    float r = math.max(0f, s.w - pd.y) / math.max(1e-3f, pd.x);
                                    float d = math.max(0.1f, math.distance(s.xyz, camPos));
                                    if (2f * r / d * pxScale < tinyPx) sTiny++;
                                }
                            }
                        }
                        if (gstat != null && sInst > 0)
                        {
                            long* row = gstat + g * 6;
                            if (light) { System.Threading.Interlocked.Add(ref row[4], sCasc); System.Threading.Interlocked.Add(ref row[5], sCasc * gi.tris); }
                            else
                            {
                                System.Threading.Interlocked.Add(ref row[0], sInst); System.Threading.Interlocked.Add(ref row[1], sInst * gi.tris);
                                System.Threading.Interlocked.Add(ref row[2], sTiny); System.Threading.Interlocked.Add(ref row[3], sTiny * gi.tris);
                            }
                        }
                        for (int m = 1; m < 16; m++)
                        {
                            if (per[m] == 0) continue;
                            o->drawCommands[cmd++] = new BatchDrawCommand
                            {
                                visibleOffset = (uint)vis, visibleCount = (uint)per[m], batchID = batch,
                                materialID = gi.mat, meshID = gi.mesh, submeshIndex = 0,
                                splitVisibilityMask = (ushort)m, flags = BatchDrawCommandFlags.None, sortingPosition = 0,
                            };
                            for (int i = gi.start; i < e; i++) if (masks[i] == m) o->visibleInstances[vis++] = i;
                        }
                    }
                    if (cmd > begin)
                    {
                        o->drawRanges[ranges++] = new BatchDrawRange
                        {
                            drawCommandsBegin = (uint)begin, drawCommandsCount = (uint)(cmd - begin),
                            filterSettings = new BatchFilterSettings
                            {
                                renderingLayerMask = 0xffffffff, layer = 0, motionMode = MotionVectorGenerationMode.Camera,
                                shadowCastingMode = pass == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off,
                                receiveShadows = true, staticShadowCaster = false, allDepthSorted = false,
                            },
                        };
                    }
                }
                o->drawCommandCount = cmd; o->visibleInstanceCount = vis; o->drawRangeCount = ranges;
            }

            int Mask(float4 s)
            {
                if (splits.Length == 0)
                {
                    for (int p = 0; p < planes.Length; p++)
                        if (math.dot((float3)planes[p].normal, s.xyz) + planes[p].distance < -s.w) return 0;
                    return 1;
                }
                int mask = 0;
                for (int k = 0; k < nSplit; k++)
                {
                    var sp = splits[k];
                    bool inside = true;
                    for (int p = sp.cullingPlaneOffset, pe = sp.cullingPlaneOffset + sp.cullingPlaneCount; p < pe; p++)
                    {
                        var pl = planes[p];
                        if (math.dot((float3)pl.normal, s.xyz) + pl.distance < -s.w) { inside = false; break; }
                    }
                    if (inside) mask |= 1 << k;
                }
                return mask;
            }
        }
    }
}
