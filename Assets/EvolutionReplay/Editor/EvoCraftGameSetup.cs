using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EvolutionReplay.Editor
{
    /// <summary>The craft table as its own game (EvoCraftGame): its scene, and a batch check that it runs with nothing of
    /// the creature sim loaded.</summary>
    public static class EvoCraftGameSetup
    {
        public const string ScenePath = "Assets/EvolutionReplay/EvoCraftTable.unity";

        [MenuItem("Tools/Evolution/Craft Table Game/Create or Reset Scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Craft Table Game");
            var game = go.AddComponent<EvoCraftGame>();
            game.vertexLit = Shader.Find("Evolution/VertexLit");
            game.flame = Shader.Find("Evolution/Flame");
            go.AddComponent<AudioListener>();          // (the table's camera is made at run time)
            RenderSettings.ambientLight = new Color(0.08f, 0.07f, 0.06f);
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[CraftGame] scene saved: {ScenePath} (vertexLit {game.vertexLit != null}, flame {game.flame != null})");
        }

        [MenuItem("Tools/Evolution/Craft Table Game/Open Scene")]
        public static void OpenScene()
        {
            if (!File.Exists(ScenePath)) CreateScene();
            else if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>Batch: open the scene alone, boot the game, run some frames and render one still to -evoOut. Fails if
        /// anything of the sim is in the scene or the table didn't build.</summary>
        public static void Verify()
        {
            string outDir = "D:/Unity Projects/_claude_scratch/craftgame";
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-evoOut") outDir = args[i + 1];
            Directory.CreateDirectory(outDir);
            int code = 0;
            try
            {
                if (!File.Exists(ScenePath)) CreateScene();
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var roots = SceneManager.GetActiveScene().GetRootGameObjects();
                Debug.Log($"[CraftGame] scene roots: {string.Join(", ", System.Array.ConvertAll(roots, r => r.name))}");
                if (Object.FindObjectsByType<EvoReplayDirector>(FindObjectsSortMode.None).Length > 0) throw new System.Exception("the sim's director is in the scene");
                var game = Object.FindFirstObjectByType<EvoCraftGame>();
                if (game == null) throw new System.Exception("no EvoCraftGame in the scene");
                var table = game.Boot();
                for (int f = 0; f < 30; f++) table.Frame(1f / 60f);
                table.TestSpawn(EvoCraft.Mat.Stone, new Vector3(-0.2f, 0f, 0f), 0f, 0, EvoCraft.Wet.Plain);
                table.TestSpawn(EvoCraft.Mat.Twig, new Vector3(0.25f, 0f, 0.05f), 20f, 0, EvoCraft.Wet.Plain);
                for (int f = 0; f < 30; f++) table.Frame(1f / 60f);
                table.TestFrame();
                Camera cam = null;
                foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (c.name == "Evo Craft Camera") cam = c;
                if (cam == null) throw new System.Exception("the table's camera wasn't made");
                var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt; cam.aspect = 16f / 9f; table.TestFrame();
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                RenderTexture.active = null; cam.targetTexture = null;
                File.WriteAllBytes(Path.Combine(outDir, "craft_game.png"), tex.EncodeToPNG());
                int all = Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                Debug.Log($"[CraftGame] OK: pieces {table.TestPieces()}, objects {all}, directors 0");
                Object.DestroyImmediate(game.gameObject);   // (its OnDestroy saves and tears the table down)
            }
            catch (System.Exception e) { Debug.LogError($"[CraftGame] FAIL: {e}"); code = 1; }
            Debug.Log("[CraftGame] DONE");
            EditorApplication.Exit(code);
        }
    }
}
