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
        /// <summary>Your camp (live play; set by the director each frame): the hearth (lit 0..1), the work places' middle
        /// (knapping by day), and where your tribe is gathered and how many (the murmur). campOn false: silent.</summary>
        public bool campOn; public Vector3 fireP, workP, crowdP; public float fireLit; public bool workOn; public int crowd;

        const int SR = 44100;
        GameObject root;
        AudioSource windSrc, nightSrc, daySrc, campSrc;
        CampAmbience camp;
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
            camp = new CampAmbience(sr);
            campSrc = Live("Camp", camp);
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

            // the camp: each part by how near the camera's target is, placed left or right of the view
            var fwd = target - camPos; var up = target.sqrMagnitude > 1e-6f ? target.normalized : Vector3.up;
            var right = Vector3.Cross(up, fwd); right = right.sqrMagnitude > 1e-8f ? right.normalized : Vector3.right;
            float Pan(Vector3 p) { var d = p - camPos; return d.sqrMagnitude < 1e-6f ? 0.5f : 0.5f + 0.42f * Vector3.Dot(d.normalized, right); }
            float near = 1f - Smooth(12f, 70f, camDist);            // (from high up the camp is too far to hear)
            float tF = 0f, tT = 0f, tM = 0f;
            if (campOn)
            {
                tF = 0.9f * fireLit * (1f - Smooth(2f, 28f, Vector3.Distance(target, fireP))) * near;
                tT = workOn ? 0.55f * day * (1f - Smooth(4f, 35f, Vector3.Distance(target, workP))) * near : 0f;
                tM = 0.5f * Mathf.Clamp01(crowd / 8f) * (1f - Smooth(4f, 30f, Vector3.Distance(target, crowdP))) * near;
                camp.firePan = Pan(fireP); camp.toolPan = Pan(workP); camp.murmurPan = Pan(crowdP);
            }
            camp.fire = tF * volume; camp.tools = tT * volume; camp.murmur = tM * volume;
        }

        public void Dispose()
        {
            if (!root) return;
            foreach (var s in new[] { windSrc, nightSrc, daySrc, campSrc })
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
