namespace EvolutionReplay
{
    /// <summary>Starting points for the voice lab: archetypes of dinosaur and mammal calls. Each is built from the
    /// same knobs creature genes will drive, so they show what range the synth covers.</summary>
    public static class VoicePresets
    {
        delegate void Edit(ref VoiceParams v);

        static VoiceParams V(VoiceModel m, Edit e)
        {
            var v = VoiceParams.Default; v.model = m;
            if (m == VoiceModel.Chirp) { v.drive = 0f; v.roughness = 0f; v.breath = 0.05f; }  // clean whistles
            e(ref v); return v;
        }

        public static CreatureCall[] All() => new[]
        {
            // ---------------- dinosaurs ----------------
            new CreatureCall("Big theropod rumble",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 38; v.glideUp = 3; v.glideDown = 6; v.peakAt = 0.35f; v.size = 4.5f; v.mouth = 0.15f;
                    v.vowel = 0.2f; v.jaw = 0.3f; v.boom = 0.7f; v.roughness = 0.5f; v.growl = 0.3f; v.breath = 0.25f;
                    v.pureness = 0.1f; v.drive = 0.3f; v.duration = 2.6f; v.attack = 0.12f; v.release = 0.4f; v.seed = 3; })),
                VoiceLayer.Of(V(VoiceModel.Growl, (ref VoiceParams v) => {
                    v.pitch = 26; v.size = 4.5f; v.mouth = 0.2f; v.breath = 0.4f; v.roughness = 0.6f; v.jitter = 0.6f;
                    v.duration = 2.4f; v.attack = 0.2f; v.release = 0.4f; v.glideUp = 0; v.glideDown = 3; v.seed = 4; }), 0.55f, 0.15f)),

            new CreatureCall("Crested honker",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 85; v.glideUp = 2; v.glideDown = 4; v.peakAt = 0.3f; v.size = 3f; v.tube = 0.8f;
                    v.mouth = 0.4f; v.vowel = 0.25f; v.pureness = 0.35f; v.vibratoRate = 4; v.vibratoDepth = 0.3f;
                    v.roughness = 0.1f; v.duration = 1.6f; v.calls = 2; v.gap = 0.35f; v.callDrift = 1.5f; v.seed = 5; }))),

            new CreatureCall("Small raptor shriek",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 900; v.glideUp = 6; v.glideDown = 10; v.peakAt = 0.3f; v.size = 0.5f; v.mouth = 0.9f;
                    v.vowel = 0.8f; v.jaw = 0.5f; v.roughness = 0.6f; v.breath = 0.4f; v.jitter = 0.5f; v.drive = 0.5f;
                    v.duration = 0.7f; v.attack = 0.05f; v.release = 0.4f; v.seed = 6; })),
                VoiceLayer.Of(V(VoiceModel.Click, (ref VoiceParams v) => {
                    v.pitch = 14; v.size = 0.6f; v.mouth = 0.8f; v.pureness = 0.3f; v.jitter = 0.5f; v.roughness = 0.4f;
                    v.duration = 0.5f; v.attack = 0.01f; v.release = 0.2f; v.glideUp = 0; v.glideDown = 0; v.seed = 7; }), 0.45f, 0.65f)),

            new CreatureCall("Sauropod boom",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 24; v.glideUp = 1; v.glideDown = 3; v.size = 6f; v.mouth = 0.05f; v.boom = 1f;
                    v.pureness = 0.5f; v.breath = 0.1f; v.roughness = 0.15f; v.vowel = 0.1f; v.duration = 2.2f;
                    v.attack = 0.25f; v.release = 0.45f; v.calls = 2; v.gap = 0.8f; v.callDrift = 1f; v.seed = 8; }))),

            new CreatureCall("Duckbill murmur",
                VoiceLayer.Of(V(VoiceModel.Murmur, (ref VoiceParams v) => {
                    v.pitch = 70; v.glideUp = 1; v.glideDown = 2; v.size = 2.5f; v.mouth = 0.3f; v.tube = 0.4f;
                    v.pureness = 0.3f; v.breath = 0.3f; v.jitter = 0.5f; v.syllables = 3.5f; v.duration = 3f;
                    v.attack = 0.15f; v.release = 0.3f; v.seed = 9; }))),

            new CreatureCall("Beak clatter",
                VoiceLayer.Of(V(VoiceModel.Click, (ref VoiceParams v) => {
                    v.pitch = 18; v.glideUp = -8; v.glideDown = 0; v.peakAt = 0.9f; v.size = 1.6f; v.mouth = 0.7f;
                    v.pureness = 0.6f; v.jitter = 0.3f; v.roughness = 0.2f; v.duration = 1.4f; v.attack = 0.02f;
                    v.release = 0.2f; v.seed = 10; }))),

            // ---------------- mammals ----------------
            new CreatureCall("Big cat roar",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 180; v.glideUp = 5; v.glideDown = 9; v.peakAt = 0.3f; v.size = 1.6f; v.vowel = 0.4f;
                    v.jaw = 0.8f; v.mouth = 0.8f; v.roughness = 0.7f; v.growl = 0.3f; v.breath = 0.3f; v.drive = 0.4f;
                    v.duration = 1.6f; v.attack = 0.08f; v.release = 0.45f; v.seed = 11; })),
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 120; v.glideUp = 0; v.glideDown = 3; v.size = 1.6f; v.vowel = 0.3f; v.mouth = 0.5f;
                    v.roughness = 0.5f; v.breath = 0.5f; v.duration = 0.45f; v.calls = 3; v.gap = 0.25f;
                    v.callDrift = 1f; v.attack = 0.1f; v.release = 0.5f; v.seed = 12; }), 0.6f, 1.75f)),

            new CreatureCall("Wolf howl",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 420; v.glideUp = 7; v.glideDown = 5; v.peakAt = 0.25f; v.pureness = 0.75f; v.size = 0.9f;
                    v.vowel = 0.2f; v.jaw = 0.6f; v.mouth = 0.7f; v.vibratoRate = 5; v.vibratoDepth = 0.25f;
                    v.breath = 0.1f; v.roughness = 0f; v.jitter = 0.15f; v.duration = 3f; v.attack = 0.15f; v.release = 0.25f; v.seed = 13; }))),

            new CreatureCall("Elk bugle",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 1100; v.glideUp = 12; v.glideDown = 14; v.peakAt = 0.4f; v.pureness = 0.85f; v.size = 1.8f;
                    v.breath = 0.35f; v.roughness = 0.15f; v.mouth = 0.8f; v.duration = 2.2f; v.release = 0.3f; v.seed = 14; })),
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 140; v.glideUp = 3; v.glideDown = 4; v.size = 1.8f; v.roughness = 0.6f; v.breath = 0.3f;
                    v.mouth = 0.6f; v.duration = 2.2f; v.seed = 15; }), 0.35f)),

            new CreatureCall("Elephant trumpet",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 450; v.glideUp = 4; v.glideDown = 3; v.peakAt = 0.25f; v.size = 2f; v.tube = 0.6f; v.tubeTune = 3f;
                    v.roughness = 0.5f; v.breath = 0.3f; v.drive = 0.5f; v.mouth = 0.9f; v.duration = 1.5f; v.seed = 16; }))),

            new CreatureCall("Bear growl",
                VoiceLayer.Of(V(VoiceModel.Growl, (ref VoiceParams v) => {
                    v.pitch = 55; v.glideUp = 2; v.glideDown = 3; v.size = 1.8f; v.roughness = 0.6f; v.breath = 0.5f;
                    v.mouth = 0.4f; v.pureness = 0.4f; v.vowel = 0.3f; v.jitter = 0.6f; v.duration = 2f; v.seed = 17; })),
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 95; v.size = 1.8f; v.roughness = 0.8f; v.growl = 0.7f; v.breath = 0.4f; v.mouth = 0.4f;
                    v.vowel = 0.3f; v.duration = 1.8f; v.seed = 18; }), 0.6f, 0.15f)),

            new CreatureCall("Deer barks",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 300; v.glideUp = 2; v.glideDown = 5; v.peakAt = 0.2f; v.size = 1.2f; v.roughness = 0.4f;
                    v.breath = 0.5f; v.mouth = 0.8f; v.drive = 0.3f; v.duration = 0.22f; v.attack = 0.05f; v.release = 0.6f;
                    v.calls = 3; v.gap = 0.5f; v.seed = 19; }))),

            new CreatureCall("Ape hoots",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 380; v.glideUp = 5; v.glideDown = 2; v.peakAt = 0.6f; v.pureness = 0.55f; v.size = 1.1f;
                    v.vowel = 0.1f; v.jaw = 0.7f; v.breath = 0.35f; v.duration = 0.28f; v.attack = 0.2f; v.release = 0.4f;
                    v.calls = 7; v.gap = 0.09f; v.callDrift = -1.2f; v.seed = 20; }))),

            new CreatureCall("Hyena whoop",
                VoiceLayer.Of(V(VoiceModel.Voice, (ref VoiceParams v) => {
                    v.pitch = 600; v.glideUp = 12; v.glideDown = 2; v.peakAt = 0.85f; v.pureness = 0.7f; v.size = 1f;
                    v.vowel = 0.2f; v.jaw = 0.6f; v.breath = 0.15f; v.duration = 1.1f; v.release = 0.15f;
                    v.calls = 3; v.gap = 0.6f; v.callDrift = 0.5f; v.seed = 21; }))),

            new CreatureCall("Cat purr",
                VoiceLayer.Of(V(VoiceModel.Growl, (ref VoiceParams v) => {
                    v.pitch = 26; v.glideUp = 0; v.glideDown = 0; v.size = 1.2f; v.pureness = 0.6f; v.jitter = 0.1f;
                    v.roughness = 0.1f; v.breath = 0.2f; v.mouth = 0f; v.vowel = 0.1f; v.syllables = 0.8f; v.duration = 3f;
                    v.attack = 0.1f; v.release = 0.1f; v.seed = 22; }))),

            // ---------------- birds, insects, frogs and gentle calls ----------------
            new CreatureCall("Songbird warble",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 3200; v.glideUp = 5; v.glideDown = 7; v.peakAt = 0.4f; v.pureness = 0.85f; v.jitter = 0.7f;
                    v.breath = 0.05f; v.vibratoDepth = 0; v.duration = 0.07f; v.attack = 0.15f; v.release = 0.3f;
                    v.calls = 9; v.gap = 0.03f; v.repeats = 2; v.repeatGap = 1.2f; v.space = 0.35f; v.seed = 31; }))),

            new CreatureCall("Two-note whistle",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 3600; v.glideUp = 0.5f; v.glideDown = 1f; v.pureness = 0.95f; v.jitter = 0f; v.breath = 0.03f;
                    v.vibratoDepth = 0; v.duration = 0.32f; v.attack = 0.15f; v.release = 0.3f; v.calls = 2; v.gap = 0.08f;
                    v.callDrift = 3f; v.repeats = 3; v.repeatGap = 1f; v.space = 0.35f; v.seed = 32; }))),

            new CreatureCall("Trilling wren",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 4400; v.glideUp = 4; v.glideDown = 2; v.peakAt = 0.5f; v.pureness = 0.9f; v.jitter = 0.5f;
                    v.vibratoDepth = 0; v.duration = 0.05f; v.attack = 0.1f; v.release = 0.3f; v.calls = 3; v.gap = 0.05f;
                    v.space = 0.3f; v.seed = 33; })),
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 3800; v.glideUp = 0; v.glideDown = -3; v.peakAt = 0.1f; v.pureness = 0.8f; v.jitter = 0.1f;
                    v.vibratoRate = 38; v.vibratoDepth = 3.5f; v.duration = 1f; v.attack = 0.05f; v.release = 0.15f;
                    v.space = 0.3f; v.seed = 34; }), 0.85f, 0.38f)),

            new CreatureCall("Dove coo",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 520; v.glideUp = 2; v.glideDown = 3; v.peakAt = 0.35f; v.pureness = 0.85f; v.jitter = 0.3f;
                    v.breath = 0.08f; v.vibratoDepth = 0; v.duration = 0.4f; v.attack = 0.3f; v.release = 0.45f;
                    v.calls = 3; v.gap = 0.12f; v.repeats = 2; v.repeatGap = 0.9f; v.space = 0.4f; v.seed = 35; }))),

            new CreatureCall("Owl hoots",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 380; v.glideUp = 1.5f; v.glideDown = 2; v.peakAt = 0.3f; v.pureness = 0.8f; v.jitter = 0.2f;
                    v.breath = 0.2f; v.vibratoDepth = 0; v.duration = 0.35f; v.attack = 0.2f; v.release = 0.5f;
                    v.calls = 3; v.gap = 0.25f; v.space = 0.6f; v.seed = 36; }))),

            new CreatureCall("Cricket",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 4600; v.glideUp = 0; v.glideDown = 0.3f; v.pureness = 0.9f; v.jitter = 0f; v.breath = 0f;
                    v.vibratoDepth = 0; v.duration = 0.018f; v.attack = 0.2f; v.release = 0.3f; v.calls = 4; v.gap = 0.022f;
                    v.repeats = 8; v.repeatGap = 0.45f; v.space = 0.2f; v.seed = 37; }))),

            new CreatureCall("Frog croaks",
                VoiceLayer.Of(V(VoiceModel.Growl, (ref VoiceParams v) => {
                    v.pitch = 90; v.glideUp = 2; v.glideDown = 1; v.size = 0.8f; v.mouth = 0.3f; v.vowel = 0.3f;
                    v.pureness = 0.6f; v.breath = 0.1f; v.roughness = 0.2f; v.jitter = 0.2f; v.duration = 0.12f;
                    v.attack = 0.1f; v.release = 0.3f; v.calls = 2; v.gap = 0.06f; v.repeats = 4; v.repeatGap = 0.7f;
                    v.space = 0.3f; v.seed = 38; }))),

            new CreatureCall("Hatchling peeps",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 1700; v.glideUp = 6; v.glideDown = 3; v.peakAt = 0.6f; v.pureness = 0.65f; v.jitter = 0.3f;
                    v.breath = 0.12f; v.vibratoDepth = 0; v.duration = 0.1f; v.attack = 0.2f; v.release = 0.4f;
                    v.calls = 4; v.gap = 0.18f; v.space = 0.15f; v.seed = 39; }))),

            new CreatureCall("Small dino chirrup",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 1400; v.glideUp = 4; v.glideDown = 2; v.peakAt = 0.4f; v.pureness = 0.6f; v.jitter = 0.4f;
                    v.vibratoRate = 45; v.vibratoDepth = 2f; v.roughness = 0.15f; v.duration = 0.25f; v.attack = 0.1f;
                    v.release = 0.3f; v.calls = 3; v.gap = 0.1f; v.space = 0.25f; v.seed = 40; }))),

            new CreatureCall("Long-neck song",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 180; v.glideUp = 7; v.glideDown = 5; v.peakAt = 0.5f; v.pureness = 0.7f; v.jitter = 0.1f;
                    v.vibratoRate = 3; v.vibratoDepth = 0.3f; v.breath = 0.05f; v.duration = 2.5f; v.attack = 0.3f;
                    v.release = 0.4f; v.space = 0.9f; v.seed = 41; }))),

            new CreatureCall("Dawn chorus",
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 3200; v.glideUp = 5; v.glideDown = 7; v.peakAt = 0.4f; v.pureness = 0.85f; v.jitter = 0.7f;
                    v.vibratoDepth = 0; v.duration = 0.07f; v.calls = 9; v.gap = 0.03f; v.repeats = 3; v.repeatGap = 1.4f;
                    v.space = 0.45f; v.seed = 51; })),
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 3600; v.glideUp = 0.5f; v.glideDown = 1f; v.pureness = 0.95f; v.jitter = 0f; v.vibratoDepth = 0;
                    v.duration = 0.32f; v.calls = 2; v.gap = 0.08f; v.callDrift = 3f; v.repeats = 2; v.repeatGap = 1.6f;
                    v.space = 0.6f; v.seed = 52; }), 0.5f, 0.9f),
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 4600; v.glideUp = 0; v.glideDown = 0.3f; v.pureness = 0.9f; v.jitter = 0f; v.breath = 0f;
                    v.vibratoDepth = 0; v.duration = 0.018f; v.calls = 4; v.gap = 0.022f; v.repeats = 10;
                    v.repeatGap = 0.45f; v.space = 0.3f; v.seed = 53; }), 0.25f, 0f),
                VoiceLayer.Of(V(VoiceModel.Chirp, (ref VoiceParams v) => {
                    v.pitch = 520; v.glideUp = 2; v.glideDown = 3; v.peakAt = 0.35f; v.pureness = 0.85f; v.jitter = 0.3f;
                    v.vibratoDepth = 0; v.duration = 0.4f; v.attack = 0.3f; v.release = 0.45f; v.calls = 3; v.gap = 0.12f;
                    v.space = 0.7f; v.seed = 54; }), 0.4f, 2.2f)),
        };
    }
}
