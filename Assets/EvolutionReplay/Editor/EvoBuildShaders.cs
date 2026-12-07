using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    // Keeps the player build able to draw the evolution world.
    // - Most Evo shaders are only reached through Shader.Find, which returns null in a player unless the shader is in
    //   the build: they go into Graphics > Always Included Shaders. Only project shaders: Unity's own built-in ones
    //   (Skybox/Procedural, Hidden/Internal-Colored) live inside unity_builtin_extra, and listing them made the build
    //   fail writing that file ("m_LockCount == 0", "Failed to write file ... unity_builtin_extra"); they are removed.
    // - Creatures, trees, ground cover, flocks and nests draw with Graphics.RenderMeshInstanced on materials made at
    //   runtime. With "Instancing Variants: Strip Unused" no build material has instancing on, so every INSTANCING_ON
    //   variant was stripped and those draws came out empty. Instancing variants are kept instead.
    [InitializeOnLoad]
    public class EvoBuildShaders : IPreprocessBuildWithReport
    {
        const string ShaderFolder = "Assets/EvolutionReplay/Shaders";
        const int InstancingKeepAll = 2;   // GraphicsSettings m_InstancingStripping: 0 strip unused, 1 strip all, 2 keep all
        static readonly string[] RemoveByName = { "Skybox/Procedural", "Hidden/Internal-Colored" };

        static EvoBuildShaders() { EditorApplication.delayCall += () => Apply(false); }

        public int callbackOrder => -100;
        public void OnPreprocessBuild(BuildReport report) { Apply(true); }

        [MenuItem("Evolution/Build/Include Evo Shaders In Build")]
        public static void ApplyFromMenu() { Apply(true); }

        static void Apply(bool log)
        {
            var gs = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
            if (gs == null) return;
            var so = new SerializedObject(gs);
            bool changed = false;

            var strip = so.FindProperty("m_InstancingStripping");
            if (strip != null && strip.intValue != InstancingKeepAll) { strip.intValue = InstancingKeepAll; changed = true; }

            var want = new List<Shader>();
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { ShaderFolder }))
            {
                var sh = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
                if (sh != null) want.Add(sh);
            }
            var arr = so.FindProperty("m_AlwaysIncludedShaders");
            var removed = new List<string>();
            for (int i = arr.arraySize - 1; i >= 0; i--)
            {
                var sh = arr.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (sh == null || System.Array.IndexOf(RemoveByName, sh.name) < 0) continue;
                arr.GetArrayElementAtIndex(i).objectReferenceValue = null;
                arr.DeleteArrayElementAtIndex(i);
                removed.Add(sh.name);
                changed = true;
            }
            var have = new HashSet<Object>();
            for (int i = 0; i < arr.arraySize; i++) have.Add(arr.GetArrayElementAtIndex(i).objectReferenceValue);
            var added = new List<string>();
            foreach (var sh in want)
            {
                if (have.Contains(sh)) continue;
                arr.InsertArrayElementAtIndex(arr.arraySize);
                arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = sh;
                added.Add(sh.name);
                changed = true;
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("[EvoBuildShaders] graphics settings updated: instancing variants kept"
                          + (added.Count > 0 ? "; always included " + string.Join(", ", added) : "")
                          + (removed.Count > 0 ? "; removed built-ins " + string.Join(", ", removed) : ""));
            }
            else if (log) Debug.Log("[EvoBuildShaders] graphics settings already set");
        }
    }
}
