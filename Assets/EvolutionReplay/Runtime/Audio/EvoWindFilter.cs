using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Feeds the audio thread with a live synth (WindSynth, NightChorus, DayChorus). Sits on an AudioSource
    /// that loops a silent clip, so the source is "playing" and Unity asks this filter for samples. The synth sets its
    /// own level: the source stays at volume 1.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class EvoWindFilter : MonoBehaviour
    {
        public IAudioSynth synth;

        void OnAudioFilterRead(float[] data, int channels)
        {
            var s = synth;
            if (s == null) { System.Array.Clear(data, 0, data.Length); return; }
            s.Fill(data, channels);
        }
    }
}
