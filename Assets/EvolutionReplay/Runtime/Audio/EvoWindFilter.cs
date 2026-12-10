using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Feeds the audio thread with endless wind (WindSynth). Sits on an AudioSource that loops a silent clip,
    /// so the source is "playing" and Unity asks this filter for samples.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class EvoWindFilter : MonoBehaviour
    {
        public WindSynth synth;

        void OnAudioFilterRead(float[] data, int channels)
        {
            var s = synth;
            if (s == null) { System.Array.Clear(data, 0, data.Length); return; }
            s.Fill(data, channels);
        }
    }
}
