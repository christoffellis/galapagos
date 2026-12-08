using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace EvolutionReplay.Editor
{
    /// <summary>Evolution > Creature Voice Lab: pick a preset, change the knobs for each layer, and hear it. Changes
    /// render again automatically; Save writes a WAV.</summary>
    public sealed class CreatureVoiceLab : EditorWindow
    {
        const int SR = 44100;
        CreatureCall[] presets;
        int presetIx;
        CreatureCall call;
        Vector2 scroll;
        readonly List<bool> folds = new List<bool>();
        bool autoPlay = true, dirty;
        double dirtyAt;
        AudioClip clip;
        float[] samples;
        Texture2D wave;
        string status = "";
        bool genesOpen;
        object genes = new VoiceGenes { size = 1f, mouth = 1f, legs = 4f, coat = 0.3f, sigHue = 0.5f, sigAmp = 0.3f };
        CallKind genesKind = CallKind.Song;
        int genesVariant;

        // gene ranges as the sim has them (SimTables)
        static readonly Dictionary<string, Vector2> GeneRanges = new Dictionary<string, Vector2>
        {
            ["size"] = new Vector2(0.5f, 3f), ["neck"] = new Vector2(-1, 1), ["depth"] = new Vector2(-1, 1), ["fat"] = new Vector2(0, 3),
            ["mouth"] = new Vector2(0.2f, 2), ["coat"] = new Vector2(0, 2.5f), ["legs"] = new Vector2(0, 8),
        };

        static readonly Dictionary<string, Vector2> Ranges = new Dictionary<string, Vector2>
        {
            ["pitch"] = new Vector2(15, 9000), ["glideUp"] = new Vector2(-24, 24), ["glideDown"] = new Vector2(-24, 24),
            ["peakAt"] = new Vector2(0.02f, 0.98f), ["vibratoRate"] = new Vector2(0, 150), ["vibratoDepth"] = new Vector2(0, 6),
            ["syllables"] = new Vector2(0, 20), ["size"] = new Vector2(0.15f, 10), ["tubeTune"] = new Vector2(0.25f, 4),
            ["duration"] = new Vector2(0.04f, 10), ["attack"] = new Vector2(0.005f, 0.9f), ["release"] = new Vector2(0.005f, 0.9f),
            ["gap"] = new Vector2(0, 5), ["callDrift"] = new Vector2(-12, 12), ["repeatGap"] = new Vector2(0, 10),
        };

        [MenuItem("Evolution/Creature Voice Lab")]
        static void Open() => GetWindow<CreatureVoiceLab>("Voice Lab");

        void OnEnable()
        {
            presets = VoicePresets.All();
            Load(Mathf.Clamp(presetIx, 0, presets.Length - 1));
            EditorApplication.update += Tick;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            StopAll();
            if (source) DestroyImmediate(source.gameObject);
            if (clip) DestroyImmediate(clip);
            if (wave) DestroyImmediate(wave);
        }

        void Load(int ix)
        {
            presetIx = ix; call = presets[ix].Clone();
            folds.Clear(); for (int i = 0; i < call.layers.Length; i++) folds.Add(i == 0);
            Render(); if (autoPlay) Play();
        }

        void Tick()
        {
            if (dirty && EditorApplication.timeSinceStartup > dirtyAt)
            {
                dirty = false; Render(); if (autoPlay) Play(); Repaint();
            }
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var names = Array.ConvertAll(presets, p => p.name);
                int ix = EditorGUILayout.Popup("Preset", presetIx, names);
                if (ix != presetIx) Load(ix);
                if (GUILayout.Button("Reset", GUILayout.Width(60))) Load(presetIx);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("▶ Play", GUILayout.Height(28))) Play();
                if (GUILayout.Button("■ Stop", GUILayout.Height(28), GUILayout.Width(70))) StopAll();
                if (GUILayout.Button("Save WAV…", GUILayout.Height(28), GUILayout.Width(100))) Save();
                if (GUILayout.Button("Copy C#", GUILayout.Height(28), GUILayout.Width(80))) CopyCode();
                autoPlay = GUILayout.Toggle(autoPlay, "Play on change", GUILayout.Width(110));
            }
            DrawGenes();
            if (wave) GUILayout.Box(wave, GUILayout.Height(70), GUILayout.ExpandWidth(true));
            EditorGUILayout.LabelField(status, EditorStyles.miniLabel);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            for (int i = 0; i < call.layers.Length; i++)
            {
                var L = call.layers[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        L.on = EditorGUILayout.Toggle(L.on, GUILayout.Width(16));
                        folds[i] = EditorGUILayout.Foldout(folds[i], $"Layer {i + 1}: {L.voice.model}", true);
                        if (GUILayout.Button("Solo", GUILayout.Width(45)))
                            for (int j = 0; j < call.layers.Length; j++) call.layers[j].on = j == i;
                        if (GUILayout.Button("✕", GUILayout.Width(22))) { RemoveLayer(i); GUIUtility.ExitGUI(); }
                    }
                    if (folds[i])
                    {
                        L.gain = EditorGUILayout.Slider("Gain", L.gain, 0f, 1f);
                        L.delay = EditorGUILayout.Slider("Delay (s)", L.delay, 0f, 5f);
                        object boxed = L.voice;
                        DrawParams(boxed);
                        L.voice = (VoiceParams)boxed;
                    }
                }
                call.layers[i] = L;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (VoiceModel m in Enum.GetValues(typeof(VoiceModel)))
                    if (GUILayout.Button("+ " + m)) AddLayer(m);
            }
            if (EditorGUI.EndChangeCheck()) { dirty = true; dirtyAt = EditorApplication.timeSinceStartup + 0.35; }
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Make a call from a set of genes, the way a species in the sim gets its voice.</summary>
        void DrawGenes()
        {
            genesOpen = EditorGUILayout.Foldout(genesOpen, "From genes (how a species in the sim gets its voice)", true);
            if (!genesOpen) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                foreach (var f in typeof(VoiceGenes).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var r = GeneRanges.TryGetValue(f.Name, out var rr) ? rr : new Vector2(0, f.Name.StartsWith("sig") || f.Name == "diet" || f.Name == "social" || f.Name == "carrion" ? 1 : 3);
                    f.SetValue(genes, EditorGUILayout.Slider(ObjectNames.NicifyVariableName(f.Name), (float)f.GetValue(genes), r.x, r.y));
                }
                genesKind = (CallKind)EditorGUILayout.EnumPopup("Call", genesKind);
                genesVariant = EditorGUILayout.IntSlider("Take", genesVariant, 0, EvoVoices.Variants - 1);
                var g = (VoiceGenes)genes;
                EditorGUILayout.LabelField("Voice kind", CreatureVoiceGenes.KindOf(g).ToString());
                if (GUILayout.Button("Make call from these genes"))
                {
                    call = CreatureVoiceGenes.Build(g, genesKind, genesVariant);
                    folds.Clear(); for (int i = 0; i < call.layers.Length; i++) folds.Add(i == 0);
                    Render(); if (autoPlay) Play();
                }
            }
        }

        static void DrawParams(object boxed)
        {
            foreach (var f in typeof(VoiceParams).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                string label = ObjectNames.NicifyVariableName(f.Name);
                if (f.FieldType == typeof(VoiceModel))
                    f.SetValue(boxed, EditorGUILayout.EnumPopup(label, (VoiceModel)f.GetValue(boxed)));
                else if (f.FieldType == typeof(int))
                {
                    int x = (int)f.GetValue(boxed);
                    f.SetValue(boxed, f.Name == "calls" ? EditorGUILayout.IntSlider(label, x, 1, 16) :
                                   f.Name == "repeats" ? EditorGUILayout.IntSlider(label, x, 1, 12) : EditorGUILayout.IntField(label, x));
                }
                else if (f.FieldType == typeof(float))
                {
                    var r = Ranges.TryGetValue(f.Name, out var rr) ? rr : new Vector2(0, 1);
                    float x = (float)f.GetValue(boxed);
                    if (f.Name == "pitch")   // log slider: most of the interesting range is low
                    {
                        float lg = EditorGUILayout.Slider(label + " (Hz)", Mathf.Log(x, 2), Mathf.Log(r.x, 2), Mathf.Log(r.y, 2));
                        f.SetValue(boxed, Mathf.Round(Mathf.Pow(2, lg)));
                    }
                    else f.SetValue(boxed, EditorGUILayout.Slider(label, x, r.x, r.y));
                }
            }
        }

        void AddLayer(VoiceModel m)
        {
            var v = VoiceParams.Default; v.model = m;
            if (m == VoiceModel.Click) { v.pitch = 15; v.glideUp = v.glideDown = 0; v.duration = 0.8f; }
            if (m == VoiceModel.Growl) { v.pitch = 40; v.roughness = 0.5f; v.breath = 0.4f; }
            if (m == VoiceModel.Chirp) { v.pitch = 3000; v.pureness = 0.85f; v.duration = 0.08f; v.calls = 6; v.gap = 0.04f; v.jitter = 0.6f; v.space = 0.3f; }
            if (m == VoiceModel.Murmur) { v.pitch = 90; v.mouth = 0.3f; v.duration = 2f; }
            var list = new List<VoiceLayer>(call.layers) { VoiceLayer.Of(v, 0.6f) };
            call.layers = list.ToArray(); folds.Add(true);
            dirty = true; dirtyAt = 0;
        }

        void RemoveLayer(int i)
        {
            var list = new List<VoiceLayer>(call.layers); list.RemoveAt(i);
            call.layers = list.ToArray(); folds.RemoveAt(i);
            dirty = true; dirtyAt = 0;
        }

        void Render()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            samples = call.Render(SR);
            sw.Stop();
            if (clip) DestroyImmediate(clip);
            if (samples.Length == 0) { status = "(no layers on)"; return; }
            clip = AudioClip.Create(call.name, samples.Length, 1, SR, false);
            clip.SetData(samples, 0);
            status = $"{samples.Length / (float)SR:F2} s, rendered in {sw.ElapsedMilliseconds} ms";
            DrawWave();
        }

        void DrawWave()
        {
            const int W = 600, H = 70;
            if (!wave) wave = new Texture2D(W, H, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[W * H];
            var bg = new Color32(30, 30, 34, 255); var fg = new Color32(240, 170, 80, 255);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            int per = Mathf.Max(1, samples.Length / W);
            for (int x = 0; x < W; x++)
            {
                float m = 0f;
                for (int k = x * per; k < Mathf.Min(samples.Length, (x + 1) * per); k++) m = Mathf.Max(m, Mathf.Abs(samples[k]));
                int h = Mathf.RoundToInt(m * (H / 2 - 1));
                for (int y = H / 2 - h; y <= H / 2 + h; y++) px[y * W + x] = fg;
            }
            wave.SetPixels32(px); wave.Apply();
        }

        // ---- playback through a hidden AudioSource (works in edit mode; procedural clips don't play through the
        // editor's internal AudioUtil preview)

        AudioSource source;

        AudioSource Source()
        {
            if (source) return source;
            var go = new GameObject("Voice Lab Player") { hideFlags = HideFlags.HideAndDontSave };
            if (!FindAnyObjectByType<AudioListener>(FindObjectsInactive.Exclude)) go.AddComponent<AudioListener>();
            source = go.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 0f; source.volume = 1f; source.loop = false;
            source.ignoreListenerPause = true; source.ignoreListenerVolume = true; source.bypassListenerEffects = true;
            return source;
        }

        void Play()
        {
            if (!clip) return;
            if (EditorUtility.audioMasterMute) status = "Editor audio is muted: turn off Mute Audio in the Game view toolbar.";
            var s = Source();
            s.Stop(); s.clip = clip; s.Play();
        }

        void StopAll()
        {
            if (source) source.Stop();
        }

        void Save()
        {
            if (samples == null || samples.Length == 0) return;
            string path = EditorUtility.SaveFilePanel("Save call", "D:/Unity Projects/_claude_scratch/voicelab",
                                                      call.name.Replace(' ', '_'), "wav");
            if (string.IsNullOrEmpty(path)) return;
            File.WriteAllBytes(path, CreatureVoice.ToWav(samples, SR));
            status = "Saved " + path;
        }

        /// <summary>Copies the current layers as C# so a tuned sound can go back into VoicePresets.</summary>
        void CopyCode()
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var L in call.layers)
            {
                sb.Append($"// layer gain {L.gain.ToString("0.##", inv)}f delay {L.delay.ToString("0.##", inv)}f\n");
                object b = L.voice;
                foreach (var f in typeof(VoiceParams).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var val = f.GetValue(b);
                    string s = val is float fl ? fl.ToString("0.###", inv) + "f" :
                               val is VoiceModel vm ? "VoiceModel." + vm : val.ToString();
                    sb.Append($"v.{f.Name} = {s}; ");
                }
                sb.Append("\n");
            }
            EditorGUIUtility.systemCopyBuffer = sb.ToString();
            status = "Copied the layers as C# to the clipboard";
        }
    }
}
