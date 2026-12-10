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
    /// A call that isn't made yet is started in the background and skipped this time; the next one plays.</summary>
    public sealed class EvoVoices : IDisposable
    {
        public float volume = 0.8f;
        /// <summary>How far (world units) a size-1 animal's idle call carries; big animals and alarms carry further.</summary>
        public float hearRange = 45f;
        /// <summary>At most this many idle calls start per second across the whole world (alarms aren't limited).</summary>
        public float idleCallsPerSecond = 3f;
        public const int Variants = 2;            // takes of each call per species

        const int SR = 44100, MaxClips = 200, MaxJobs = 3, PoolSize = 14;

        sealed class Clip { public AudioClip clip; public Task<float[]> job; public float used; public string name; }
        readonly Dictionary<long, Clip> clips = new Dictionary<long, Clip>();
        readonly List<long> pending = new List<long>();

        sealed class Voice { public AudioSource src; public float pri; }
        Voice[] pool;
        GameObject root;
        Transform listener;
        readonly Dictionary<int, float> nextCall = new Dictionary<int, float>();
        float idleNext, pruneAt;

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
                    pool[i] = new Voice { src = s };
                }
            }
            if (!listener)
            {
                var l = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
                if (!l && cam != null) l = cam.gameObject.AddComponent<AudioListener>();
                listener = l ? l.transform : null;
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
            bool urgent = kind == CallKind.Alarm || kind == CallKind.Threat;
            float range = hearRange * Mathf.Clamp(0.5f + 0.5f * S, 0.6f, 2.5f) * (kind == CallKind.Alarm ? 1.6f : 1f) * (young ? 0.6f : 1f);
            float d = Vector3.Distance(pos, listener.position);
            if (d > range) return false;
            if (nextCall.TryGetValue(id, out float t) && now < t) return false;
            if (!urgent && now < idleNext) return false;

            var c = Get(g, kind, Mathf.Min(Variants - 1, (int)(rnd01 * Variants)));
            if (c == null || c.clip == null) return false;

            float pri = (kind == CallKind.Alarm ? 3f : kind == CallKind.Threat ? 2f : 1f) / (1f + d / 15f);
            Voice v = null;
            foreach (var p in pool) if (!p.src.isPlaying) { v = p; break; }
            if (v == null)
                foreach (var p in pool) if (p.pri < pri && (v == null || p.pri < v.pri)) v = p;
            if (v == null) return false;

            float gain = kind switch
            {
                CallKind.Alarm => 1f, CallKind.Threat => 0.85f, CallKind.Song => 0.7f, CallKind.Greet => 0.5f, _ => 0.4f,
            };
            var s = v.src;
            s.Stop();
            s.transform.position = pos;
            s.clip = c.clip;
            s.pitch = (0.93f + 0.14f * Hash01(id)) * (young ? 1.5f : 1f) * (1f + (rnd01 - 0.5f) * 0.03f);
            s.volume = gain * volume;
            s.minDistance = 1f + 2.5f * S;
            s.maxDistance = range;
            s.Play();
            v.pri = pri;
            c.used = now;

            float len = c.clip.length / Mathf.Max(0.1f, s.pitch);
            nextCall[id] = now + len + (urgent ? 0.8f : 4f + 6f * rnd01);
            if (!urgent) idleNext = now + (0.5f + rnd01) / Mathf.Max(0.1f, idleCallsPerSecond);
            return true;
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
            // drop the least recently used clips (species evolve on and leave old voices behind)
            if (clips.Count <= MaxClips) return;
            var list = new List<KeyValuePair<long, Clip>>(clips);
            list.Sort((a, b) => a.Value.used.CompareTo(b.Value.used));
            for (int i = 0; i < list.Count - MaxClips; i++)
            {
                var c = list[i].Value;
                if (c.job != null) continue;                          // still rendering
                bool playing = false;
                foreach (var p in pool) if (p.src.clip == c.clip && p.src.isPlaying) playing = true;
                if (playing) continue;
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
            clips.Clear(); pending.Clear();
            Kill(root);
            root = null; pool = null;
        }
    }
}
