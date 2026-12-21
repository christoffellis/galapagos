using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Plays the animals' calls in the world: a pool of 3D audio sources, clips made from each species' genes
    /// (CreatureVoiceGenes) on worker threads and kept, and pacing so the world sounds alive, not like a zoo at feeding
    /// time. Each animal says its species' call through its own throat: a fixed pitch offset from its id, and young
    /// animals squeak higher.
    ///
    /// Against repetition: each call has several takes (CreatureVoiceGenes varies tempo, pitch, length and melody per
    /// take), an animal never repeats the take its species just used, every playback is nudged in pitch and loudness,
    /// and far calls are muffled (air absorbs the highs) as well as quieter. Against the din: idle calls are paced
    /// world-wide, a species doesn't say the same thing twice in quick succession (a herd raises one alarm, not
    /// twenty), alarms have their own cap, and a soft limiter on the listener catches pile-ups.
    ///
    /// A take that isn't made yet is started in the background and another ready take plays in its place.</summary>
    public sealed class EvoVoices : IDisposable
    {
        public float volume = 0.8f;
        /// <summary>How far (world units) a size-1 animal's idle call carries; big animals and alarms carry further.</summary>
        public float hearRange = 45f;
        /// <summary>At most this many idle calls start per second across the whole world (alarms aren't limited).</summary>
        public float idleCallsPerSecond = 1.4f;
        /// <summary>At most this many alarms start per second across the whole world.</summary>
        public float alarmsPerSecond = 2f;
        public const int Variants = 6;            // takes of each call per species

        const int SR = 44100, MaxClips = 320, MaxJobs = 3, PoolSize = 12;

        sealed class Clip { public AudioClip clip; public Task<float[]> job; public float used; public string name; }
        readonly Dictionary<long, Clip> clips = new Dictionary<long, Clip>();
        readonly List<long> pending = new List<long>();

        sealed class Voice { public AudioSource src; public AudioLowPassFilter air; public float pri; }
        Voice[] pool;
        GameObject root;
        Transform listener;
        readonly Dictionary<int, float> nextCall = new Dictionary<int, float>();
        readonly Dictionary<long, float> kindNext = new Dictionary<long, float>();   // a species' next chance at this call
        readonly Dictionary<long, int> lastTake = new Dictionary<long, int>();
        readonly System.Random rng = new System.Random(11);
        float idleNext, alarmNext, pruneAt;

        static float Now => Time.unscaledTime;

        /// <summary>Once a frame: hand finished renders to Unity, make sure someone is listening.</summary>
        public void Frame(Camera cam)
        {
            if (!root)
            {
                root = new GameObject("Evo Voices") { hideFlags = HideFlags.DontSave };
                pool = new Voice[PoolSize];
                for (int i = 0; i < PoolSize; i++)
                {
                    var go = new GameObject("Voice " + i) { hideFlags = HideFlags.DontSave };
                    go.transform.SetParent(root.transform, false);
                    var s = go.AddComponent<AudioSource>();
                    s.playOnAwake = false; s.loop = false; s.spatialBlend = 1f; s.dopplerLevel = 0f; s.spread = 40f;
                    s.rolloffMode = AudioRolloffMode.Logarithmic;
                    var air = go.AddComponent<AudioLowPassFilter>();
                    air.cutoffFrequency = 22000f; air.lowpassResonanceQ = 0.8f;
                    pool[i] = new Voice { src = s, air = air };
                }
            }
            if (!listener)
            {
                var l = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
                if (!l && cam != null) l = cam.gameObject.AddComponent<AudioListener>();
                listener = l ? l.transform : null;
                if (l && !l.GetComponent<EvoMasterLimiter>())
                    l.gameObject.AddComponent<EvoMasterLimiter>().hideFlags = HideFlags.DontSave;
            }
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var c = clips[pending[i]];
                if (!c.job.IsCompleted) continue;
                pending.RemoveAt(i);
                if (c.job.IsFaulted) { Debug.LogWarning($"EvoVoices: {c.name} failed: {c.job.Exception?.GetBaseException().Message}"); continue; }
                var s = c.job.Result;
                if (s.Length == 0) continue;
                c.clip = AudioClip.Create(c.name, s.Length, 1, SR, false);
                c.clip.SetData(s, 0);
                c.job = null;
            }
            if (Now > pruneAt) Prune();
        }

        /// <summary>Starts rendering a species' song and alarm, so its first calls aren't lost.</summary>
        public void Prewarm(in VoiceGenes g)
        {
            Get(g, CallKind.Song, 0); Get(g, CallKind.Alarm, 0);
        }

        /// <summary>Starts rendering every take of one kind of call (a no-op once made or while the workers are busy).</summary>
        public void Prewarm(in VoiceGenes g, CallKind kind)
        {
            for (int v = 0; v < Variants; v++) Get(g, kind, v);
        }

        /// <summary>An animal calls. Returns false if it was too far, called too recently, the world is busy, or its
        /// clip is still being made.</summary>
        public bool Say(int id, in VoiceGenes g, CallKind kind, Vector3 pos, float S, bool young, float rnd01)
        {
            if (volume <= 0f || listener == null || pool == null) return false;
            float now = Now;
            bool alarm = kind == CallKind.Alarm, urgent = alarm || kind == CallKind.Threat;
            float range = hearRange * Mathf.Clamp(0.5f + 0.5f * S, 0.6f, 2.5f) * (alarm ? 1.6f : 1f) * (young ? 0.6f : 1f);
            float d = Vector3.Distance(pos, listener.position);
            if (d > range) return false;
            if (nextCall.TryGetValue(id, out float t) && now < t) return false;
            if (!urgent && now < idleNext) return false;
            if (alarm && now < alarmNext) return false;
            long voiceKey = g.Key(kind, 0);
            if (kindNext.TryGetValue(voiceKey, out float kn) && now < kn) return false;   // its herd-mate just said it

            var c = PickTake(g, kind, voiceKey);
            if (c == null) return false;

            float pri = (alarm ? 3f : kind == CallKind.Threat ? 2f : 1f) / (1f + d / 15f);
            Voice v = null;
            foreach (var p in pool) if (!p.src.isPlaying) { v = p; break; }
            if (v == null)
                foreach (var p in pool) if (p.pri < pri && (v == null || p.pri < v.pri)) v = p;
            if (v == null) return false;

            float gain = kind switch
            {
                CallKind.Alarm => 0.8f, CallKind.Threat => 0.7f, CallKind.Song => 0.65f, CallKind.Greet => 0.5f, _ => 0.4f,
            };
            float jig = (float)rng.NextDouble();
            var s = v.src;
            s.Stop();
            s.transform.position = pos;
            s.clip = c.clip;
            // its own throat (fixed per animal), a squeak when young, and never quite the same pitch twice
            s.pitch = (0.93f + 0.14f * Hash01(id)) * (young ? 1.5f : 1f) * (1f + (jig - 0.5f) * 0.06f);
            s.volume = gain * volume * (0.75f + 0.25f * rnd01);
            s.minDistance = 1f + 2.5f * S;
            s.maxDistance = range;
            // air soaks up the highs with distance: near calls are crisp, far ones soft
            float far = Mathf.Clamp01(d / range);
            v.air.cutoffFrequency = 22000f * Mathf.Pow(2200f / 22000f, Mathf.Pow(far, 0.8f));
            s.Play();
            v.pri = pri;
            c.used = now;

            float len = c.clip.length / Mathf.Max(0.1f, s.pitch);
            nextCall[id] = now + len + (urgent ? 0.8f : 4f + 6f * rnd01);
            float rest = kind switch
            {
                CallKind.Alarm => 2.5f, CallKind.Threat => 1.2f, CallKind.Song => 0.8f, CallKind.Greet => 0.6f, _ => 1.5f,
            };
            kindNext[voiceKey] = now + 0.6f * len + rest * (0.7f + 0.6f * jig);
            if (alarm) alarmNext = now + (0.6f + 0.8f * jig) / Mathf.Max(0.1f, alarmsPerSecond);
            else if (!urgent) idleNext = now + (0.5f + rnd01) / Mathf.Max(0.1f, idleCallsPerSecond);
            return true;
        }

        /// <summary>A take of this call that's ready to play: a fresh one (not the take the species used last, and not
        /// one already sounding), asking for the rest to be made as it goes.</summary>
        Clip PickTake(in VoiceGenes g, CallKind kind, long voiceKey)
        {
            int last = lastTake.TryGetValue(voiceKey, out int l) ? l : -1;
            int want = rng.Next(Variants);
            if (want == last) want = (want + 1 + rng.Next(Variants - 1)) % Variants;
            Get(g, kind, want);                                       // starts it rendering if it isn't yet
            for (int k = 0; k < Variants; k++)
            {
                int vi = (want + k) % Variants;
                if (vi == last && k < Variants - 1) continue;          // the last take only if nothing else is ready
                if (!clips.TryGetValue(g.Key(kind, vi), out var c) || c.clip == null) continue;
                if (Sounding(c.clip) && k < Variants - 1) continue;
                lastTake[voiceKey] = vi;
                return c;
            }
            return null;
        }

        bool Sounding(AudioClip clip)
        {
            foreach (var p in pool) if (p.src.clip == clip && p.src.isPlaying) return true;
            return false;
        }

        Clip Get(in VoiceGenes g, CallKind kind, int variant)
        {
            long key = g.Key(kind, variant);
            if (clips.TryGetValue(key, out var c)) return c;
            if (pending.Count >= MaxJobs) return null;
            var call = CreatureVoiceGenes.Build(g, kind, variant);
            c = new Clip { name = call.name, used = Now, job = Task.Run(() => call.Render(SR)) };
            clips[key] = c; pending.Add(key);
            return c;
        }

        void Prune()
        {
            pruneAt = Now + 10f;
            // forget call timers of animals long since quiet
            if (nextCall.Count > 2000)
            {
                var old = new List<int>();
                foreach (var kv in nextCall) if (kv.Value < Now - 30f) old.Add(kv.Key);
                foreach (var k in old) nextCall.Remove(k);
            }
            if (kindNext.Count > 1000)
            {
                var old = new List<long>();
                foreach (var kv in kindNext) if (kv.Value < Now - 30f) old.Add(kv.Key);
                foreach (var k in old) { kindNext.Remove(k); lastTake.Remove(k); }
            }
            // drop the least recently used clips (species evolve on and leave old voices behind)
            if (clips.Count <= MaxClips) return;
            var list = new List<KeyValuePair<long, Clip>>(clips);
            list.Sort((a, b) => a.Value.used.CompareTo(b.Value.used));
            for (int i = 0; i < list.Count - MaxClips; i++)
            {
                var c = list[i].Value;
                if (c.job != null) continue;                          // still rendering
                if (Sounding(c.clip)) continue;
                Kill(c.clip);
                clips.Remove(list[i].Key);
            }
        }

        static float Hash01(int id)
        {
            uint x = (uint)id * 2654435761u; x ^= x >> 15; x *= 2246822519u; x ^= x >> 13;
            return (x & 0xffffff) / 16777216f;
        }

        static void Kill(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Dispose()
        {
            foreach (var c in clips.Values) Kill(c.clip);
            clips.Clear(); pending.Clear(); kindNext.Clear(); lastTake.Clear();
            Kill(root);
            root = null; pool = null;
        }
    }
}
