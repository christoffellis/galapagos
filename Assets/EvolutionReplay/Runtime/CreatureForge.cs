using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace EvolutionReplay
{
    /// <summary>Builds creature meshes from genes in the background (Burst jobs on worker threads).
    /// Request() returns at once; Poll() hands back finished meshes when their jobs are done.</summary>
    public sealed class CreatureForge : IDisposable
    {
        /// <summary>Steps out along the normal for the CG skin's crease darkening (CreatureMesher.ShadeJob); 0 turns it off.</summary>
        public static int cavitySteps = 5;
        public sealed class Result
        {
            public int species, lod;
            public float[] genes;
            public List<KeyValuePair<PartInfo, Mesh>> parts = new List<KeyValuePair<PartInfo, Mesh>>();
        }

        sealed class GroupWork
        {
            public PartInfo info;
            public NativeArray<float> P, ctx;
            public NativeList<float3> v0, vp, verts, normals, joinN;
            public NativeList<int> own, outOwn, tris;
            public NativeList<int3> rawTris, clipTris;
            public NativeList<float> f, joinW;
            public NativeList<byte> soft, keep;
            public NativeList<Color32> colours;
            public NativeList<float4> skinUV, surfUV;
            public NativeReference<int> baseNew;

            public void Dispose()
            {
                P.Dispose(); ctx.Dispose(); v0.Dispose(); vp.Dispose(); verts.Dispose(); normals.Dispose(); joinN.Dispose();
                own.Dispose(); outOwn.Dispose(); tris.Dispose(); rawTris.Dispose(); clipTris.Dispose();
                f.Dispose(); joinW.Dispose(); soft.Dispose(); keep.Dispose(); colours.Dispose(); skinUV.Dispose(); surfUV.Dispose(); baseNew.Dispose();
            }
        }

        /// <summary>Fillet width where a part meets its neighbour group: a fraction of the part's own thickness.</summary>
        static float JoinRadius(float[] rows, float extent)
        {
            int np = rows.Length / CreatureShape.Np;
            if (np == 0) return 1e-4f;
            var th = new float[np];
            for (int i = 0; i < np; i++)
            {
                int o = i * CreatureShape.Np;
                if (rows[o] == 3f) th[i] = float.MaxValue;   // paint: no thickness (sorted to the end)
                else if (rows[o] == 1f) th[i] = 0.5f * (rows[o + 7] + rows[o + 8]);
                else { float a = rows[o + 9], b = rows[o + 10], c = rows[o + 11]; th[i] = math.max(math.min(a, b), math.min(math.max(a, b), c)); }
            }
            Array.Sort(th);
            float med = np % 2 == 1 ? th[np / 2] : 0.5f * (th[np / 2 - 1] + th[np / 2]);
            return math.max(1e-4f, math.min(0.04f * extent, 0.7f * med));
        }

        sealed class Work
        {
            public int species, lod;
            public float[] genes;
            public string name;
            public readonly List<GroupWork> groups = new List<GroupWork>();
            public JobHandle handle;
            public double started;
            public Vector4 skinStyle;
            public Vector4 spot;          // the body's spot colour (sRGB) and amount, for the per-pixel mottling
            public float hipY;            // where the coat's regions change (CreatureBuilder.RegionSurface)
        }

        readonly List<Work> running = new List<Work>();
        public int Running => running.Count;
        public double lastBuildMs, avgBuildMs;     // wall time from request to finished meshes
        public int built;
        /// <summary>Each species' part designs as last built ("legs hoof; horns antler; ..."), for the UI.</summary>
        public readonly Dictionary<int, string> designs = new Dictionary<int, string>();

        public bool IsBuilding(int species, int lod)
        {
            foreach (var w in running) if (w.species == species && w.lod == lod) return true;
            return false;
        }

        /// <summary>Start building a creature. cells = detail: edges are about (creature size / cells) long.</summary>
        public void Request(int species, int lod, float[] genes, int seed, int cells, Dictionary<string, int> geneIndex, string name, CreatureBlueprint custom = null)
        {
            var g = (float[])genes.Clone();
            Func<string, float> raw = n => geneIndex.TryGetValue(n, out int i) && i < g.Length ? g[i] : (n == "coat" ? -1f : 0f);   // coat -1: the run has no coat gene
            if (!geneIndex.ContainsKey(Sim.LimbChains.NameOf(0, Sim.LimbChains.N))) raw = CreatureBuilder.WithChains(raw);   // a run from before the limb chains
            var shape = CreatureBuilder.Build(raw, seed, null, custom);
            designs[species] = shape.design;
            RequestShape(species, lod, g, shape, cells, name);
        }

        /// <summary>Start building a creature from a shape made elsewhere (the tide pool's PondBody): the same mesher, the
        /// same CG skin. genes is only handed back with the result.</summary>
        public void RequestShape(int species, int lod, float[] genes, CreatureShape shape, int cells, string name)
        {
            var g = genes;
            // grid step from the whole creature's size, like mesh.py
            float3 cmin = new float3(1e9f), cmax = new float3(-1e9f); float rmax = 0;
            foreach (var r in shape.rows)
            {
                var c = new float3(r[32], r[33], r[34]);
                cmin = math.min(cmin, c); cmax = math.max(cmax, c); rmax = math.max(rmax, r[35]);
            }
            float extent = math.cmax(cmax - cmin + 2 * rmax);
            float e = extent / cells;          // target edge length: each part gets as many triangles as its size needs

            var w = new Work { species = species, lod = lod, genes = g, name = name, started = Time.realtimeSinceStartupAsDouble,
                               skinStyle = new Vector4(shape.skinStyle.x, shape.skinStyle.y, shape.skinStyle.z, shape.skinStyle.w),
                               spot = new Vector4(Mathf.Pow(Mathf.Clamp01(shape.spotColour.x), 1f / 2.2f), Mathf.Pow(Mathf.Clamp01(shape.spotColour.y), 1f / 2.2f),
                                                  Mathf.Pow(Mathf.Clamp01(shape.spotColour.z), 1f / 2.2f), shape.spotAmount), hipY = shape.hipY };
            var handles = new NativeList<JobHandle>(shape.groups.Count, Allocator.Temp);
            // neighbours to flow into: attached parts flow into the body; the body flows into its tail and trunk
            float[] bodyRows = shape.GroupRows(0);
            var flow = new List<float>();
            for (int gi = 1; gi < shape.groups.Count; gi++)
                if (shape.groups[gi].kind == "tail" || shape.groups[gi].kind == "trunk"
                    || (shape.groups[gi].kind == "segtail" && shape.groups[gi].pair == 0)) flow.AddRange(shape.GroupRows(gi));
            float[] flowRows = flow.ToArray();
            // the head flows into the body at the neck and into its trunk; parts on the head join the head
            float[] headRows = Array.Empty<float>();
            var headFlow = new List<float>(bodyRows);
            for (int gi = 1; gi < shape.groups.Count; gi++)
                if (shape.groups[gi].kind == "head") headRows = shape.GroupRows(gi);
                else if (shape.groups[gi].kind == "trunk") headFlow.AddRange(shape.GroupRows(gi));
            float[] headCtx = headFlow.ToArray();
            for (int gi = 0; gi < shape.groups.Count; gi++)
            {
                float[] rows = shape.GroupRows(gi);
                int np = rows.Length / CreatureShape.Np;
                if (np == 0) continue;
                // shins swing at the knee on their own: no fillet into the body (it would bend with them)
                var kindG = shape.groups[gi].kind;
                float[] ctxRows = gi == 0 ? flowRows : kindG == "shin" || (CreatureBuilder.IsChainSegment(kindG) && shape.groups[gi].pair > 0) ? Array.Empty<float>() : kindG == "head" ? headCtx
                                : shape.groups[gi].parent != null && shape.groups[gi].parent.kind == "head" && headRows.Length > 0 ? headRows : bodyRows;
                int nCtx = ctxRows.Length / CreatureShape.Np;
                float kJoin = JoinRadius(gi == 0 ? flowRows : rows, extent);
                var gw = new GroupWork
                {
                    info = shape.groups[gi],
                    P = new NativeArray<float>(rows, Allocator.Persistent),
                    ctx = new NativeArray<float>(ctxRows, Allocator.Persistent),
                    v0 = new NativeList<float3>(4096, Allocator.Persistent), vp = new NativeList<float3>(4096, Allocator.Persistent),
                    verts = new NativeList<float3>(4096, Allocator.Persistent), normals = new NativeList<float3>(4096, Allocator.Persistent),
                    joinN = new NativeList<float3>(4096, Allocator.Persistent),
                    own = new NativeList<int>(4096, Allocator.Persistent), outOwn = new NativeList<int>(4096, Allocator.Persistent),
                    tris = new NativeList<int>(16384, Allocator.Persistent),
                    rawTris = new NativeList<int3>(8192, Allocator.Persistent), clipTris = new NativeList<int3>(8192, Allocator.Persistent),
                    f = new NativeList<float>(4096, Allocator.Persistent), joinW = new NativeList<float>(4096, Allocator.Persistent),
                    soft = new NativeList<byte>(4096, Allocator.Persistent), keep = new NativeList<byte>(8192, Allocator.Persistent),
                    colours = new NativeList<Color32>(4096, Allocator.Persistent),
                    skinUV = new NativeList<float4>(4096, Allocator.Persistent),
                    surfUV = new NativeList<float4>(4096, Allocator.Persistent),
                    baseNew = new NativeReference<int>(Allocator.Persistent),
                };
                var gen = new CreatureMesher.PartGenJob { P = gw.P, nPrim = np, e = e, v0 = gw.v0, vp = gw.vp, own = gw.own, tris = gw.rawTris, f = gw.f, soft = gw.soft }
                    .Schedule();
                var proj = new CreatureMesher.ProjectJob { P = gw.P, nPrim = np, e = e, vp = gw.vp.AsDeferredJobArray() }
                    .Schedule(gw.vp, 64, gen);
                var margin = new CreatureMesher.MarginJob
                {
                    P = gw.P, nPrim = np, vp = gw.vp.AsDeferredJobArray(), own = gw.own.AsDeferredJobArray(),
                    f = gw.f.AsDeferredJobArray(), soft = gw.soft.AsDeferredJobArray(),
                }.Schedule(gw.vp, 64, proj);
                var clip = new CreatureMesher.ClipJob
                {
                    e = e, vp = gw.vp, v0 = gw.v0, own = gw.own, f = gw.f.AsDeferredJobArray(), soft = gw.soft.AsDeferredJobArray(),
                    rawTris = gw.rawTris.AsDeferredJobArray(), outTris = gw.clipTris, keep = gw.keep, baseNew = gw.baseNew,
                }.Schedule(margin);
                var projNew = new CreatureMesher.ProjectNewJob { P = gw.P, nPrim = np, e = e, vp = gw.vp, baseNew = gw.baseNew }.Schedule(clip);
                var finish = new CreatureMesher.FinishJob
                {
                    P = gw.P, nPrim = np, e = e, vp = gw.vp.AsDeferredJobArray(), v0 = gw.v0.AsDeferredJobArray(),
                    tris = gw.clipTris.AsDeferredJobArray(), keep = gw.keep.AsDeferredJobArray(),
                }.Schedule(gw.clipTris, 64, projNew);
                var compact = new CreatureMesher.CompactJob
                {
                    vp = gw.vp.AsDeferredJobArray(), own = gw.own.AsDeferredJobArray(), tris = gw.clipTris.AsDeferredJobArray(), keep = gw.keep.AsDeferredJobArray(),
                    verts = gw.verts, normals = gw.normals, joinN = gw.joinN, outOwn = gw.outOwn, outTris = gw.tris, joinW = gw.joinW, colours = gw.colours,
                    skinUV = gw.skinUV, surfUV = gw.surfUV,
                }.Schedule(finish);
                var join = new CreatureMesher.JoinJob
                {
                    P = gw.P, nPrim = np, ctx = gw.ctx, nCtx = nCtx, k = kJoin, e = e,
                    verts = gw.verts.AsDeferredJobArray(), joinN = gw.joinN.AsDeferredJobArray(), joinW = gw.joinW.AsDeferredJobArray(),
                }.Schedule(gw.verts, 64, compact);
                var shade = new CreatureMesher.ShadeJob
                {
                    P = gw.P, nPrim = np, ctx = gw.ctx, nCtx = nCtx, h = e, sc = shape.sceneScale, spotAmt = shape.spotAmount, seed = shape.noiseSeed,
                    spotCol = shape.spotColour, snapIters = 0, own = gw.outOwn.AsDeferredJobArray(),
                    skin = CreatureBuilder.RegionSkin(shape.skin, gw.info.kind), skinUV = gw.skinUV.AsDeferredJobArray(), surfUV = gw.surfUV.AsDeferredJobArray(), pixelSpots = true, cavitySteps = cavitySteps,
                    joinW = gw.joinW.AsDeferredJobArray(), joinN = gw.joinN.AsDeferredJobArray(),
                    verts = gw.verts.AsDeferredJobArray(), normals = gw.normals.AsDeferredJobArray(), colours = gw.colours.AsDeferredJobArray(),
                }.Schedule(gw.verts, 64, join);
                handles.Add(shade);
                w.groups.Add(gw);
            }
            w.handle = JobHandle.CombineDependencies(handles.AsArray());
            handles.Dispose();
            running.Add(w);
            JobHandle.ScheduleBatchedJobs();
        }

        /// <summary>Collect finished builds (wait = block until everything running is done).</summary>
        public void Poll(List<Result> done, bool wait = false)
        {
            for (int i = running.Count - 1; i >= 0; i--)
            {
                var w = running[i];
                if (!wait && !w.handle.IsCompleted) continue;
                w.handle.Complete();
                var res = new Result { species = w.species, lod = w.lod, genes = w.genes };
                int k = 0;
                foreach (var gw in w.groups)
                {
                    int nv = gw.verts.Length;
                    if (nv > 0 && gw.tris.Length > 0)
                    {
                        var m = new Mesh { name = $"{w.name} {gw.info.kind} {k++}", indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                        m.SetVertices(gw.verts.AsArray());
                        m.SetNormals(gw.normals.AsArray());
                        m.SetColors(gw.colours.AsArray());
                        m.SetUVs(0, gw.skinUV.AsArray());        // skin texture mix for the shader
                        // how it's worn and the spot colour (sRGB) and how much, painted per pixel: by region (the pattern
                        // on the back, a plain belly and lower legs, scales coarser on the shanks: CreatureBuilder.RegionSurface)
                        var style = new Vector4[nv];
                        var spot = new Vector4[nv];
                        var vv = gw.verts.AsArray(); var nn = gw.normals.AsArray();
                        for (int q = 0; q < nv; q++)
                        {
                            style[q] = w.skinStyle; spot[q] = w.spot;
                            CreatureBuilder.RegionSurface(gw.info.kind, vv[q], nn[q], w.hipY, ref style[q], ref spot[q]);
                        }
                        m.SetUVs(1, style);
                        m.SetUVs(2, gw.surfUV.AsArray());        // cavity, spec, pattern (the CG skin)
                        m.SetUVs(3, spot);
                        m.SetIndices(gw.tris.AsArray(), MeshTopology.Triangles, 0);
                        m.RecalculateBounds();
                        res.parts.Add(new KeyValuePair<PartInfo, Mesh>(gw.info, m));
                    }
                    gw.Dispose();
                }
                running.RemoveAt(i);
                done.Add(res);
                lastBuildMs = (Time.realtimeSinceStartupAsDouble - w.started) * 1000;
                built++;
                avgBuildMs += (lastBuildMs - avgBuildMs) / built;
            }
        }

        public void Dispose()
        {
            foreach (var w in running)
            {
                w.handle.Complete();
                foreach (var gw in w.groups) gw.Dispose();
            }
            running.Clear();
        }
    }
}
