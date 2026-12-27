using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The craft table on its own, as a game (TRIBAL.md section 12, scene EvoCraftTable.unity): nothing of the
    /// creature sim runs. The four things the sim's tribe throws over the nest (stone, pebbles, twig, log) are always on
    /// the rim; everything made from them is found at the table and kept between sessions (PlayerPrefs). Esc quits.
    /// F5 forgets everything found (back to the four).</summary>
    public sealed class EvoCraftGame : MonoBehaviour
    {
        // set by the scene (EvoCraftGameSetup), so a player build carries the shaders
        public Shader vertexLit, flame;

        const string SaveKey = "EvoCraftGame.found";
        EvoCraftTable table;
        EvoCraft craft;
        int savedVersion = -1;

        void Start() => Boot();

        /// <summary>Build the table and go in (Start; the editor's check calls it directly).</summary>
        public EvoCraftTable Boot()
        {
            if (table != null) return table;
            Application.targetFrameRate = 60;
            craft = Restore();
            var parts = EvoParts.Load("EvoCraft");
            table = new EvoCraftTable(parts, vertexLit != null ? vertexLit : Shader.Find("Evolution/VertexLit"),
                                      flame != null ? flame : Shader.Find("Evolution/Flame")) { leaveLabel = "Quit" };
            table.Enter(craft);
            savedVersion = craft.version;
            return table;
        }

        void Update()
        {
            if (table == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.f5Key.wasPressedThisFrame) Forget();
            table.Frame(Time.unscaledDeltaTime);
            if (craft.version != savedVersion) Save();
            if (table.wantsClose) Quit();
        }

        void OnGUI() { if (table != null && table.Open) table.DrawGUI(); }

        void OnApplicationQuit() => Save();

        void OnDestroy()
        {
            if (craft != null) Save();
            table?.Exit();
            table?.Dispose();
            table = null;
        }

        /// <summary>A new tribe's knowledge: the four base materials, plus whatever was found before.</summary>
        static EvoCraft Restore()
        {
            var c = new EvoCraft();
            for (int i = 0; i < EvoCraft.MatCount; i++) if (EvoCraft.Base((EvoCraft.Mat)i)) c.Learn((EvoCraft.Mat)i);
            string s = PlayerPrefs.GetString(SaveKey, "");
            // "m:0110...|t:101..." one flag per material and per tool
            foreach (var part in s.Split('|'))
            {
                if (part.Length < 2 || part[1] != ':') continue;
                for (int i = 2; i < part.Length; i++)
                {
                    if (part[i] != '1') continue;
                    int k = i - 2;
                    if (part[0] == 'm' && k < EvoCraft.MatCount) c.Learn((EvoCraft.Mat)k);
                    if (part[0] == 't' && k < EvoCraft.ToolCount) c.LearnTool((EvoCraft.Tool)k);
                }
            }
            return c;
        }

        void Save()
        {
            var sb = new System.Text.StringBuilder("m:");
            foreach (bool k in craft.known) sb.Append(k ? '1' : '0');
            sb.Append("|t:");
            foreach (bool k in craft.tools) sb.Append(k ? '1' : '0');
            PlayerPrefs.SetString(SaveKey, sb.ToString());
            PlayerPrefs.Save();
            savedVersion = craft.version;
        }

        void Forget()
        {
            PlayerPrefs.DeleteKey(SaveKey);
            table.Exit();
            craft = Restore();
            table.Enter(craft);
            savedVersion = craft.version;
            table.say = "A new tribe: only stones, pebbles, twigs and logs"; table.sayAt = Time.realtimeSinceStartup;
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
