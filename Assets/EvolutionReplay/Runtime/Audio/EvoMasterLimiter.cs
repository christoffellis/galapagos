using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A soft limiter on the final mix. Unity runs OnAudioFilterRead on the AudioListener's GameObject over
    /// everything you hear. When several calls land on top of the wind and the insects, it turns the whole mix down
    /// smoothly (fast attack, slow release) instead of letting it clip, and rounds off any peak that slips through.
    /// EvoVoices adds it next to the listener. Below the threshold it changes nothing.</summary>
    public sealed class EvoMasterLimiter : MonoBehaviour
    {
        [Range(0.3f, 1f)] public float threshold = 0.7f;

        float env, att, rel;

        void Awake()
        {
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            att = Mathf.Exp(-1f / (0.0015f * sr));
            rel = Mathf.Exp(-1f / (0.35f * sr));
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (channels <= 0) return;
            float th = threshold, a = att, r = rel, e = env;
            const float knee = 0.85f;
            for (int i = 0; i < data.Length; i += channels)
            {
                float peak = 0f;
                for (int c = 0; c < channels; c++) { float x = data[i + c]; if (x < 0f) x = -x; if (x > peak) peak = x; }
                e = peak > e ? a * e + (1f - a) * peak : r * e + (1f - r) * peak;
                float g = e > th ? th / e : 1f;
                for (int c = 0; c < channels; c++)
                {
                    float x = data[i + c] * g, ax = x < 0f ? -x : x;
                    if (ax > knee)                                   // round off what the envelope was too slow for
                    {
                        float over = (ax - knee) / (1f - knee);
                        ax = knee + (1f - knee) * over / (1f + over);
                        x = x < 0f ? -ax : ax;
                    }
                    data[i + c] = x;
                }
            }
            env = e;
        }
    }
}
