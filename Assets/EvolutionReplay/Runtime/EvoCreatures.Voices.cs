using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Animal calls (EvoVoices, CreatureVoiceGenes): each species' voice is made from its genes, and animals
    /// call when idle life gives them a reason and when the sim says they raise the alarm.
    /// <list type="bullet">
    /// <item>Alarm: the sim's alarm call (the same moment the ring of light goes out).</item>
    /// <item>Growling at a smaller stranger: a threat. Greeting a herd-mate or eyeing a newcomer: a greeting.</item>
    /// <item>Lying down to rest, or yawning after a stretch: a purr, murmur or coo.</item>
    /// <item>Otherwise, now and then: its song, more often the more social it is, and at its time of day (birds at
    /// dawn and dusk, insects and frogs at night). An animal staring at a bigger one keeps quiet.</item>
    /// </list>
    /// Like idle life it is presentation only: nothing goes back to the sim.</summary>
    public sealed partial class EvoCreatures
    {
        [Tooltip("Animals call: songs, greetings, growls and alarms, each species' voice made from its genes")]
        public bool voices = true;
        [Tooltip("Volume of the animals' calls")]
        [Range(0f, 1f)] public float voiceVolume = 0.8f;
        [Tooltip("How chatty idle animals are: 1 = default")]
        public float voiceChatter = 1f;

        EvoVoices voice;
        VoiceGenes[] spVoice;
        int[] voiceIdx;
        readonly float[] voiceTmp = new float[VoiceGenes.Names.Length];
        bool voicesLive;
        float voiceTick;

        void InitVoiceGenes(int total)
        {
            spVoice = new VoiceGenes[total];
            voiceIdx = new int[VoiceGenes.Names.Length];
            for (int i = 0; i < voiceIdx.Length; i++)
                voiceIdx[i] = data.geneIndex.TryGetValue(VoiceGenes.Names[i], out int k) ? k : -1;
        }

        void VoiceTraits(int s, float[] g)
        {
            if (spVoice == null || s >= spVoice.Length) return;
            for (int i = 0; i < voiceIdx.Length; i++)
            {
                int k = voiceIdx[i];
                voiceTmp[i] = k >= 0 && k < g.Length ? g[k] : (i == 0 ? 1f : 0f);
            }
            spVoice[s] = VoiceGenes.FromValues(voiceTmp);
        }

        void BeginVoices(Camera cam, float tick, float dtTicks, bool submit)
        {
            voiceTick = tick;
            voicesLive = voices && submit && dtTicks > 0f && Application.isPlaying && !Application.isBatchMode && spVoice != null;
            // the den studio: the world is paused (no idle calls) but the animal on the paper still answers your hand (Call)
            bool studio = studioLife != null && voices && submit && Application.isPlaying && !Application.isBatchMode && spVoice != null;
            if (!voicesLive && !studio) return;
            voice ??= new EvoVoices();
            voice.volume = voiceVolume;
            voice.Frame(cam);
        }

        bool Young(int id)
        {
            int bornAt = data.BornAt(id);
            return bornAt > 0 && voiceTick - bornAt < YoungTicks;
        }

        void AlarmVoice(in AnimalState a, Vector3 pos, float S)
        {
            if (!voicesLive || a.species >= spVoice.Length) return;
            voice.Say(a.id, spVoice[a.species], CallKind.Alarm, pos, S, Young(a.id), Hash01(a.id, (int)voiceTick));
        }

        /// <summary>Called when idle life picks something new for an animal: maybe it calls.</summary>
        void IdleVoice(in AnimalState a, Pose pose, in Traits tr, Vector3 O, int kind, float light)
        {
            if (!voicesLive || a.species >= spVoice.Length) return;
            var g = spVoice[a.species];
            CallKind ck; float p;
            switch (kind)
            {
                case IdGreet:   ck = CallKind.Greet; p = 0.6f; break;
                case IdCurious: ck = CallKind.Greet; p = 0.25f; break;
                case IdGrowl:   ck = CallKind.Threat; p = 0.8f; break;
                case IdRest:    ck = CallKind.Rest; p = 0.45f; break;
                case IdStretch: ck = CallKind.Rest; p = 0.35f; break;
                case IdWary:    return;                                    // frozen, staring: quiet
                default:
                    ck = CallKind.Song;
                    p = (0.05f + 0.3f * tr.social) * CreatureVoiceGenes.SongTime(CreatureVoiceGenes.KindOf(g), light);
                    break;
            }
            if (Rnd(pose) >= p * voiceChatter) return;
            var up = data.IsPlanet ? O.normalized : Vector3.up;
            voice.Say(a.id, g, ck, O + up * (0.5f * tr.S), tr.S, Young(a.id), Rnd(pose));
        }

        /// <summary>The den studio: the watched animal calls now (its own voice, from where it stands), even with the world
        /// paused. False if its voice isn't made yet (Prewarm), it called too recently, or voices are off.</summary>
        public bool Call(CallKind kind, float rnd01)
        {
            if (voice == null || spVoice == null || watchSlot < 0 || watchSlot >= spVoice.Length || watchFrame < Time.frameCount - 2) return false;
            var pos = watchBody.MultiplyPoint3x4(new Vector3(0f, 0.5f, 0f));
            return voice.Say(watchId, spVoice[watchSlot], kind, pos, watchS, Young(watchId), rnd01);
        }

        /// <summary>The den studio: start making the watched animal's calls (a few at a time), so its first answers aren't lost.</summary>
        public void PrewarmCalls()
        {
            if (voice == null || spVoice == null || watchSlot < 0 || watchSlot >= spVoice.Length) return;
            var g = spVoice[watchSlot];
            voice.Prewarm(g, CallKind.Greet); voice.Prewarm(g, CallKind.Threat); voice.Prewarm(g, CallKind.Rest); voice.Prewarm(g, CallKind.Song);
        }

        void DisposeVoices()
        {
            voice?.Dispose(); voice = null;
        }
    }
}
