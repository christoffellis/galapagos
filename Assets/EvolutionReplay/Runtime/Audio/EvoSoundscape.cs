using System;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The sound of the place itself, under the animals' calls: wind always, crickets on warm nights, buzzing
    /// insects on warm days. What you hear follows the camera:
    /// <list type="bullet">
    /// <item>Insects only near the ground (fading out as the camera climbs), over land, and not in the cold.</item>
    /// <item>Wind everywhere: a breeze down among the animals, stronger and whistling higher up, over open water and
    /// where it's cold, with the weather slowly coming and going.</item>
    /// </list>
    /// All three are made live on the audio thread (EvoWindFilter feeding WindSynth, NightChorus, DayChorus), in stereo,
    /// so nothing ever loops: insects sing in bouts and are replaced by others elsewhere, and the wind's gusts and the
    /// weather wander.</summary>
    public sealed class EvoSoundscape : IDisposable
    {
        public float volume = 0.7f;

        const int SR = 44100;
        GameObject root;
        AudioSource windSrc, nightSrc, daySrc;
        WindSynth wind;
        NightChorus nightSynth;
        DayChorus daySynth;
        float vNight, vDay, vWind, strength = 0.3f;
        float wxA, wxB, wxT;                       // the weather: a slow wander in how windy it is
        readonly System.Random rng = new System.Random(5);

        void Build()
        {
            root = new GameObject("Evo Soundscape") { hideFlags = HideFlags.DontSave };
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : SR;
            AudioSource Live(string name, IAudioSynth synth)
            {
                var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(root.transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.loop = true; s.spatialBlend = 0f; s.volume = 1f; s.priority = 200;
                s.clip = AudioClip.Create(name + " carrier", SR, 1, SR, false);   // silent: the filter writes the sound
                go.AddComponent<EvoWindFilter>().synth = synth;
                s.Play();
                return s;
            }
            wind = new WindSynth(sr) { gain = 0f };
            nightSynth = new NightChorus(sr) { gain = 0f };
            daySynth = new DayChorus(sr) { gain = 0f };
            windSrc = Live("Wind", wind);
            nightSrc = Live("Night insects", nightSynth);
            daySrc = Live("Day insects", daySynth);
            wxA = (float)rng.NextDouble(); wxB = (float)rng.NextDouble();
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        /// <summary>Once a frame: read where the camera is and fade the beds to suit.</summary>
        public void Update(ReplayData data, EvoWorld world, Vector3 target, Vector3 camPos, float tick, float dt)
        {
            if (!root) Build();

            float camDist = Vector3.Distance(camPos, target);
            float daylight, T; bool wet;
            if (data.IsPlanet)
            {
                daylight = data.planet.Daylight(target, tick);
                T = data.planet.Temperature(target, tick, data.ElevationAt(target));
                wet = world.SpotAt(target).wet;
            }
            else
            {
                daylight = Mathf.Max(0f, Mathf.Sin(tick / EvoLighting.DayTicks * Mathf.PI * 2f));
                T = 0.6f; wet = false;
            }
            float ground = 1f - Smooth(18f, 90f, camDist);
            float warm = Smooth(0.15f, 0.45f, T);
            float night = 1f - Smooth(0.04f, 0.2f, daylight), day = Smooth(0.12f, 0.35f, daylight);
            float land = wet ? 0.15f : 1f;

            // weather: a new windiness every couple of minutes, eased between
            if ((wxT += dt / 120f) >= 1f) { wxT -= 1f; wxA = wxB; wxB = (float)rng.NextDouble(); }
            float weather = Mathf.Lerp(wxA, wxB, wxT * wxT * (3f - 2f * wxT));

            float tgtStrength = Mathf.Clamp01(0.15f + 0.5f * Smooth(25f, 250f, camDist) + (wet ? 0.15f : 0f)
                                              + 0.2f * (1f - warm) + 0.3f * (weather - 0.3f));
            strength = Mathf.MoveTowards(strength, tgtStrength, dt * 0.15f);
            wind.strength = strength;
            wind.whistle = Smooth(0.5f, 0.9f, strength);

            float k = dt * 0.35f;
            vNight = Mathf.MoveTowards(vNight, 0.55f * ground * warm * night * land, k);
            vDay = Mathf.MoveTowards(vDay, 0.3f * ground * warm * day * land, k);
            vWind = Mathf.MoveTowards(vWind, 1f, k);
            nightSynth.gain = vNight * volume;
            daySynth.gain = vDay * volume;
            wind.gain = vWind * volume;
        }

        public void Dispose()
        {
            if (!root) return;
            foreach (var s in new[] { windSrc, nightSrc, daySrc })
                if (s && s.clip) Kill(s.clip);
            Kill(root);
            root = null;
        }

        static void Kill(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
