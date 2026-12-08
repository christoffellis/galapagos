using System;

namespace EvolutionReplay
{
    /// <summary>One sound in a layered call: a voice model, how loud it is in the mix, and when it starts.</summary>
    [Serializable]
    public struct VoiceLayer
    {
        public bool on;
        /// <summary>Loudness in the mix, 0..1 (each layer is normalised first, so this is a true balance).</summary>
        public float gain;
        /// <summary>Seconds after the call starts before this layer comes in.</summary>
        public float delay;
        public VoiceParams voice;

        public static VoiceLayer Of(VoiceParams v, float gain = 1f, float delay = 0f) =>
            new VoiceLayer { on = true, gain = gain, delay = delay, voice = v };
    }

    /// <summary>A full creature call: layers mixed together, such as a roar over a growl, or chatter with a murmur
    /// under it.</summary>
    [Serializable]
    public sealed class CreatureCall
    {
        public string name = "Call";
        public VoiceLayer[] layers = Array.Empty<VoiceLayer>();

        public CreatureCall() { }
        public CreatureCall(string name, params VoiceLayer[] layers) { this.name = name; this.layers = layers; }

        public CreatureCall Clone()
        {
            var c = new CreatureCall { name = name, layers = (VoiceLayer[])layers.Clone() };
            return c;
        }

        /// <summary>Mono samples in -0.9..0.9. Thread-safe; cache the result.</summary>
        public float[] Render(int sampleRate = 44100)
        {
            float[] mix = Array.Empty<float>();
            foreach (var L in layers)
            {
                if (!L.on || L.gain <= 0f) continue;
                var s = CreatureVoice.Render(L.voice, sampleRate);
                int off = (int)(Math.Max(0f, L.delay) * sampleRate);
                if (off + s.Length > mix.Length) Array.Resize(ref mix, off + s.Length);
                for (int i = 0; i < s.Length; i++) mix[off + i] += s[i] * L.gain;
            }
            float m = 0f;
            for (int i = 0; i < mix.Length; i++) m = Math.Max(m, Math.Abs(mix[i]));
            if (m > 1e-9f) { float k = 0.9f / m; for (int i = 0; i < mix.Length; i++) mix[i] *= k; }
            return mix;
        }
    }
}
