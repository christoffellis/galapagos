using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The authored parts (Blender, object-gen: D:\Programming\Python\object-gen\models\evo) that plants and
    /// ground cover are assembled from. Every GLB under any Resources/EvoModels folder is read once and each mesh
    /// becomes a <see cref="Prim"/> by its glTF mesh name, so the gene-driven builders keep working as before (one
    /// merged, vertex-coloured mesh per look, instanced) with hand-made shapes in place of spheres and cones.
    ///
    /// Colours come from the material names, "Role_NN" with NN an <see cref="EvoPalette"/> index, or (close-up parts,
    /// where in-between shades read better) "Role_hRRGGBB" with a free sRGB colour:
    ///   - Leaves, Grass, Bark, Fruit are tinted: they take the colour the builder passes (the plant's genes, the
    ///     climate), keeping the palette ramp's light and shade as a soft painted gradient;
    ///   - every other role keeps its own palette colour (flowers, rock, crystal, fungi, litter, moss...);
    ///   - Glow glows at night (vertex alpha), Shine and Lichen faintly; Flame (fire and lava) glows fully.
    /// Each part keeps the size and origin it was authored with: crowns, lobes and fruit in the unit sphere,
    /// trunks in the unit cylinder (y -1..1), conifer tiers in the unit cone, everything else at real size on y = 0.
    /// Names ending in _Far are the cheap versions drawn far off (plants past EvoPlants.NearDist; nests, eggs, homes and
    /// fruit past their close-up range); the name without it is the detailed one.</summary>
    public sealed class EvoParts
    {
        /// <summary>Pass as the colour to keep a part's own palette colours (no tint).</summary>
        public static readonly Color Own = new Color(1, 1, 1, 0);

        readonly Dictionary<string, Prim> parts = new Dictionary<string, Prim>();
        public int Count => parts.Count;

        public Prim Get(string name) => name != null && parts.TryGetValue(name, out var p) ? p : null;

        /// <summary>A part, its far version when far (falling back to the near one), or the fallback when missing.</summary>
        public Prim Get(string name, bool far, Prim fallback = null) => (far ? Get(name + "_Far") : null) ?? Get(name) ?? fallback;

        static bool Tinted(string role) => role == "Leaves" || role == "Grass" || role == "Bark" || role == "Fruit";

        /// <summary>The surface detail a material role gets in the shader (EvoWorld.MeshBuilder.Surface*; 0 plain).</summary>
        static byte SurfaceOf(string role) => role switch
        {
            "Bark" or "Twig" or "Trunk" => EvoWorld.MeshBuilder.SurfaceBark,
            "Wood" => EvoWorld.MeshBuilder.SurfaceWood,
            "Rock" or "Stone" => EvoWorld.MeshBuilder.SurfaceRock,
            "Litter" => EvoWorld.MeshBuilder.SurfaceLitter,
            "Moss" => EvoWorld.MeshBuilder.SurfaceMoss,
            "Straw" => EvoWorld.MeshBuilder.SurfaceStraw,
            "Earth" => EvoWorld.MeshBuilder.SurfaceEarth,
            "Mud" or "Daub" => EvoWorld.MeshBuilder.SurfaceDaub,
            "Thatch" => EvoWorld.MeshBuilder.SurfaceThatch,
            "Leafthatch" => EvoWorld.MeshBuilder.SurfaceLeafThatch,
            "Wicker" => EvoWorld.MeshBuilder.SurfaceWicker,
            "Pole" => EvoWorld.MeshBuilder.SurfacePole,
            "Hide" => EvoWorld.MeshBuilder.SurfaceHide,
            _ => 0,
        };

        static float GlowOf(string role) => role == "Flame" ? 1f : role == "Glow" ? 0.75f : role == "Lichen" ? 0.35f : role == "Shine" ? 0.22f : 0f;

        /// <summary>"Leaves_31" (glTFast may add " (Instance)" etc.) -> role "Leaves", palette index 31, its colour;
        /// "Rock_h8a7f9c" -> role "Rock", a free colour (idx -2). No colour: idx -1, grey.</summary>
        static void ParseMaterial(string name, out string role, out int idx, out Color col)
        {
            role = name; idx = -1; col = Color.gray;
            int sp = name.IndexOf(' '); if (sp > 0) name = name.Substring(0, sp);
            int us = name.LastIndexOf('_');
            if (us <= 0) return;
            string tail = name.Substring(us + 1);
            if (int.TryParse(tail, out int i)) { role = name.Substring(0, us); idx = i; col = EvoPalette.Get(i); }
            else if (tail.Length == 7 && tail[0] == 'h' && ColorUtility.TryParseHtmlString("#" + tail.Substring(1), out var c))
            { role = name.Substring(0, us); idx = -2; col = c; }
        }

        public static EvoParts Load()
        {
            var lib = new EvoParts();
            foreach (var go in Resources.LoadAll<GameObject>("EvoModels")) lib.AddFrom(go);
            return lib;
        }

        /// <summary>Only these model files (Resources/EvoModels/name), e.g. "EvoCraft" for the standalone craft table.</summary>
        public static EvoParts Load(params string[] files)
        {
            var lib = new EvoParts();
            foreach (var f in files)
            {
                var go = Resources.Load<GameObject>("EvoModels/" + f);
                if (go != null) lib.AddFrom(go); else Debug.LogWarning($"EvoParts: no model EvoModels/{f}");
            }
            return lib;
        }

        void AddFrom(GameObject go)
        {
            var lib = this;
            {
                var root = go.transform;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh; var mr = mf.GetComponent<MeshRenderer>();
                    if (mesh == null || mr == null || lib.parts.ContainsKey(mesh.name)) continue;
                    if (!mesh.isReadable) { Debug.LogWarning($"EvoParts: mesh {mesh.name} is not readable, skipped"); continue; }
                    var p = Convert(mesh, mr.sharedMaterials, root.worldToLocalMatrix * mf.transform.localToWorldMatrix);
                    if (p != null) lib.parts[mesh.name] = p;
                }
            }
        }

        static Prim Convert(Mesh mesh, Material[] mats, Matrix4x4 node)
        {
            // keep the node's rotation and scale (axis conversion), not where it was laid out in the file
            node.SetColumn(3, new Vector4(0, 0, 0, 1));
            var nodeN = node.inverse.transpose;
            var src = mesh.vertices; var srcN = mesh.normals;
            int nv = src.Length;
            var v = new Vector3[nv]; var n = new Vector3[nv];
            for (int i = 0; i < nv; i++)
            {
                v[i] = node.MultiplyPoint3x4(src[i]);
                n[i] = srcN != null && srcN.Length == nv ? nodeN.MultiplyVector(srcN[i]).normalized : Vector3.up;
            }
            var col = new Color[nv]; var shade = new float[nv]; var glow = new float[nv]; var chan = new byte[nv]; var kind = new byte[nv];
            for (int i = 0; i < nv; i++) { col[i] = Color.magenta; shade[i] = -1f; }

            // which material each vertex belongs to, and the reference colour per tinted role: the role's most used shade
            var tris = new List<int>();
            var subRole = new string[mesh.subMeshCount]; var subIdx = new int[mesh.subMeshCount]; var subTris = new int[mesh.subMeshCount];
            var subCol = new Color[mesh.subMeshCount];
            // per tinted role, the colour it uses most (by triangles): its shades are taken relative to that one
            var roleArea = new Dictionary<string, Dictionary<Color, int>>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var m = mats != null && mats.Length > 0 ? mats[Mathf.Min(s, mats.Length - 1)] : null;
                ParseMaterial(m != null ? m.name : "Other", out subRole[s], out subIdx[s], out subCol[s]);
                subTris[s] = (int)mesh.GetIndexCount(s) / 3;
                if (!Tinted(subRole[s]) || subIdx[s] == -1) continue;
                if (!roleArea.TryGetValue(subRole[s], out var d)) roleArea[subRole[s]] = d = new Dictionary<Color, int>();
                d.TryGetValue(subCol[s], out int a); d[subCol[s]] = a + subTris[s];
            }
            var refLuma = new Dictionary<string, float>();
            foreach (var kv in roleArea)
            {
                Color best = Color.gray; int most = -1;
                foreach (var e in kv.Value) if (e.Value > most) { most = e.Value; best = e.Key; }
                refLuma[kv.Key] = Mathf.Max(0.02f, EvoPalette.Luma(best));
            }
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var t = mesh.GetTriangles(s);
                tris.AddRange(t);
                var c = subCol[s];
                bool tint = Tinted(subRole[s]) && refLuma.ContainsKey(subRole[s]);
                float sh = tint ? EvoPalette.Luma(c) / refLuma[subRole[s]] : -1f, gl = GlowOf(subRole[s]);
                byte cb = subRole[s] == "Bark" ? (byte)1 : (byte)0, sk = SurfaceOf(subRole[s]);
                foreach (int k in t) { col[k] = c; shade[k] = sh; glow[k] = gl; chan[k] = cb; kind[k] = sk; }
            }
            // soften the painted bands of tinted surfaces: average the shade where split vertices meet (material seams)
            var acc = new Dictionary<Vector3Int, (float sum, int count)>();
            Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 2000f), Mathf.RoundToInt(p.y * 2000f), Mathf.RoundToInt(p.z * 2000f));
            for (int i = 0; i < nv; i++)
            {
                if (shade[i] < 0) continue;
                var k = Key(v[i]); acc.TryGetValue(k, out var a); acc[k] = (a.sum + shade[i], a.count + 1);
            }
            for (int i = 0; i < nv; i++)
                if (shade[i] >= 0) { var a = acc[Key(v[i])]; shade[i] = a.sum / a.count; }

            float y0 = float.MaxValue, y1 = float.MinValue;
            var mean = Vector3.zero;
            foreach (var p in v) { y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y); mean += p; }
            // which way it reaches along the ground (authored along +x in Blender; the importer may mirror it)
            var reach = new Vector3(mean.x, 0f, mean.z);
            reach = reach.sqrMagnitude > 1e-8f ? reach.normalized : Vector3.right;
            return new Prim { v = v, n = n, t = tris.ToArray(), c = col, tint = shade, glow = glow, ch = chan, mat = kind, y0 = y0, y1 = y1, reach = reach, smooth = true };
        }
    }
}
