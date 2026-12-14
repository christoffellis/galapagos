using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>The game's opening, the moment you're put in a body (under 5 s; any key or click skips it).
    ///
    /// The camera starts out in space over the whole planet and dives down to your animal. On the way down it is first
    /// life: a speck of a thing, nothing but colour. Then it evolves in front of you, step by step, into what you are: a
    /// body, senses, limbs, and at last you. Each step is a real body from the creature forge, built from your own genome
    /// with the later genes still at their most primitive (EvoCreatures keeps them built in its intro slots before their
    /// turn), so what grows is your own shape, from your own genes: your eyes, your legs, your colour. A new body arrives
    /// in a burst of sparks and a ring of light, popping in small and overshooting; a counter runs the ages down from
    /// billions of years ago to today; a caption names what each step brought. Then the camera settles in behind you and
    /// the keys are yours.</summary>
    public sealed partial class EvoReplayDirector
    {
        [Tooltip("Live: when you're put in a body at the start, play a short opening (the camera dives from space while your line evolves into you)")]
        public bool playIntro = true;

        const float IntroSecs = 4.8f, IntroDive = 1.8f;
        // when each stage takes over (seconds): first life, a body, senses, limbs, you
        static readonly float[] IntroStageAt = { 0f, 1.7f, 2.3f, 2.9f, 3.5f };
        float introAt = -1f;                   // real time the opening's clock starts (it can start during the reveal)
        bool introOn;
        int introStage, introShown = -1;       // the stage due now, and the body slot drawn (personal slot)
        float introSwapAt = -10f;              // when the drawn body last changed (for its pop)
        float introEndDist;
        readonly List<string> introHeld = new List<string>();        // banners held back until it's over
        readonly string[] introTitle = new string[5], introSub = new string[5];
        float[][] introGenes;
        // out of the water: it starts in the shallows off the nearest shore and is walked up onto land, swimming through
        // the first steps and finding its feet as its limbs come (IntroShore)
        const float IntroWalkAt = 1.0f, IntroAshore = 2.9f;
        bool introWalks; Vector3 introLandU;

        bool IntroOn => introOn;

        /// <summary>After taking over at the start: queue the ancestors' bodies and start the opening.</summary>
        void BeginIntro()
        {
            if (!playIntro || liveRun == null || !data.IsPlanet || !possess.Active || !creatures.procedural || NoGraphicsNow) return;
            ref var k = ref liveRun.k;
            int slot = -1;
            for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i] && k.ids[i] == possess.id) { slot = i; break; }
            if (slot < 0) return;

            // your genome (in the replay's gene order), and the most primitive version of it
            var names = data.geneNames;
            int ng = names.Count, gi = slot * SimKernel.NG;
            var own = new float[ng];
            var stageOf = new int[ng];                     // which step brings this gene (0: never changes)
            var chains = new HashSet<string>(LimbChains.Names());
            for (int i = 0; i < ng; i++)
            {
                if (!SimTables.G.TryGetValue(names[i], out int q)) continue;
                own[i] = (float)k.genes[gi + q];
                stageOf[i] = IntroStageOf(names[i], chains);
            }
            introGenes = new float[4][];
            for (int st = 0; st < 4; st++)
            {
                var g = introGenes[st] = new float[ng];
                for (int i = 0; i < ng; i++)
                {
                    if (stageOf[i] == 0 || stageOf[i] <= st || !SimTables.G.TryGetValue(names[i], out int q)) { g[i] = own[i]; continue; }
                    float lo = (float)SimTables.LO[q];
                    float prim = lo < 0f ? 0f : lo;                        // shape genes (-1..1) at their plainest; the rest at none
                    if (SimTables.IS_COLOUR[q] != 0) prim = Mathf.Lerp(own[i], 0.92f, 0.55f);   // first life: a pale wash of your colour
                    g[i] = prim;
                }
                creatures.SetPersonal(EvoCreatures.IntroBase + st, 0x40000000 + st, g, possess.species);
                creatures.keepBuilt.Add(creatures.PersonalBase + EvoCreatures.IntroBase + st);
            }

            // what each step brought, read from your own genes
            float G(string n) { int i = names.IndexOf(n); return i >= 0 ? own[i] : 0f; }
            int eyes = Mathf.RoundToInt(G("eyes")), legs = Mathf.RoundToInt(G("legs"));
            var sp = possess.species >= 0 && possess.species < data.species.Count ? data.species[possess.species] : null;
            string you = sp != null && !string.IsNullOrEmpty(sp.name) ? sp.name : "You";
            introTitle[0] = "First life"; introSub[0] = "a speck of living colour in the shallows";
            introTitle[1] = "A body"; introSub[1] = G("size") > 1.6f ? "and it grows big" : G("size") < 0.9f ? "small, and quick to feed" : "something to carry it";
            introTitle[2] = eyes > 0 ? "Eyes" : "Senses";
            introSub[2] = eyes > 1 ? $"{eyes} eyes to find food, and to watch" : eyes == 1 ? "one eye, to find its way" : G("antennae") > 0.3f ? "feelers for the world round it" : "a mouth to eat with";
            introTitle[3] = G("wings") >= 0.5f ? "Wings" : G("fins") >= 0.5f && legs == 0 ? "Fins" : legs > 0 ? "Legs" : "A way to move";
            introSub[3] = legs > 0 ? $"{legs} legs, to walk the land" : G("fins") >= 0.5f ? "to swim" : "it creeps, and then it goes";
            introTitle[4] = you;
            introSub[4] = startAsCreature ? KindBlurb(creatureKind) : "this is you now";

            if (banner != null) introHeld.Add(banner);
            introHeld.AddRange(bannerQueue); bannerQueue.Clear(); banner = null;
            SettleLive();                                  // (no tick in flight while it's moved)
            introWalks = IntroShore(slot, out var startS, out var landS);
            if (introWalks)
            {
                possess.Place(liveRun, startS, landS);
                introLandU = EvoPlanet.ToUnity(landS);
            }
            introOn = true; introStage = 0; introShown = -1; introSwapAt = -10f;
            introEndDist = rig.distance;                   // where TakeOver put the camera: we land there
            // the clock starts as the reveal opens (the first frames show the world from space)
            introAt = revealStart >= 0f ? revealStart + RevealSecs * 0.55f : Time.realtimeSinceStartup;
            rig.hold = true; rig.pitch = 88f; rig.distance = data.planet.R * 3.2f;
            possess.frozen = true;
            creatures.introId = possess.id; creatures.introScale = 0.5f;
        }

        /// <summary>A way out of the water near the animal (sim space): `start` in the water, `land` up the shore, the
        /// shoreline crossed about when its limbs come (IntroAshore), at the pace it wades and walks. The nearest stretch
        /// of shore with open water off it (not a trickle of a stream) and gentle ground behind; none within reach: false
        /// (the opening plays where it stands).</summary>
        bool IntroShore(int slot, out Vector3 start, out Vector3 land)
        {
            start = land = default;
            ref var k = ref liveRun.k;
            var kc = liveRun.k;                                                // (a copy for the local functions: the arrays are shared)
            int si = slot * SimKernel.NS;
            var p = new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]);
            float R = p.magnitude;
            if (Wet(p) > 0f) return false;                                     // already in the water (a swimmer's world)
            // how far it gets: ticks a second while you play, times its wading and walking pace at the walk (0.6)
            float tps = CtlSpeeds[Mathf.Clamp(controlSpeedIndex, 0, CtlSpeeds.Length - 1)];
            float swim = (float)k.stats[si + 10] * 1.5f * 0.6f * tps, walk = (float)k.stats[si + 1] * 0.6f * tps;
            float dWater = Mathf.Clamp(swim * (IntroAshore - IntroWalkAt), 1.5f, 7f);
            float dLand = Mathf.Clamp(walk * (IntroSecs - 0.6f - IntroAshore), 1.5f, 6f);

            var n = p / R;
            var e1 = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var e2 = Vector3.Cross(n, e1);
            Vector3 At(Vector3 dir, float s) => (p + dir * s).normalized * R;
            float best = float.MaxValue;
            const int Dirs = 48; const float Reach = 140f, Step = 0.5f;
            for (int d = 0; d < Dirs; d++)
            {
                float a = d * Mathf.PI * 2f / Dirs;
                var dir = e1 * Mathf.Cos(a) + e2 * Mathf.Sin(a);
                float shore = -1f;
                for (float s = Step; s < Mathf.Min(Reach, best); s += Step)
                    if (Wet(At(dir, s)) > 0f) { shore = s; break; }
                if (shore < 0f) continue;
                // open water off it, all the way out to the start (and a little past)
                bool ok = true;
                for (float s = shore + Step; s <= shore + dWater + 1.5f && ok; s += Step) ok = Wet(At(dir, s)) > 0f;
                // dry, gentle ground behind it for the walk up
                for (float s = shore - Step; s >= shore - dLand - 1f && ok; s -= Step) ok = Wet(At(dir, s)) <= 0f && Gentle(At(dir, s));
                if (!ok) continue;
                best = shore;
                start = At(dir, shore + dWater);
                land = At(dir, shore - dLand);
            }
            return best < float.MaxValue;

            float Wet(Vector3 q) => (float)kc.wsd[SimPlanet.CellOf(q.x, q.y, q.z, SimKernel.NWW)];
            bool Gentle(Vector3 q)
            {
                int c = SimPlanet.CellOf(q.x, q.y, q.z, SimKernel.NWW);
                double g0 = kc.grad[c * 3], g1 = kc.grad[c * 3 + 1], g2 = kc.grad[c * 3 + 2];
                return System.Math.Sqrt(g0 * g0 + g1 * g1 + g2 * g2) < 0.58;
            }
        }

        /// <summary>Which step of the opening brings a gene (1 a body, 2 senses, 3 limbs and how it moves, 4 the rest of its
        /// parts; 0 behaviour and the brain: no step, they never show).</summary>
        static int IntroStageOf(string n, HashSet<string> chains)
        {
            switch (n)
            {
                case "size": case "body_len": case "body_depth": case "girth_bias": case "back_arch": case "fat": case "coat":
                case "r": case "g": case "b":
                    return 1;
                case "eyes": case "eye_size": case "eye_side": case "mouth": case "ears": case "antennae": case "eye_stalks":
                case "heat_pits": case "neck_len": case "filter":
                    return 2;
                case "legs": case "leg_len": case "leg_spread": case "leg_bias": case "fins": case "wings": case "jump_legs":
                case "tentacles": case "claws": case "dig_claws": case "trunk": case "tail": case "tail_len":
                    return 3;
                case "leaf": case "horns": case "shell": case "spikes": case "glow": case "camo": case "gas_sac": case "venom":
                case "poison_skin": case "ink": case "frill": case "brood": case "roots":
                    return 4;
            }
            return chains.Contains(n) ? 3 : 0;
        }

        /// <summary>The keys while it plays: any key (or a click) skips it, and is used up doing so. True: it's playing.</summary>
        bool IntroKeys(Keyboard kb)
        {
            if (!introOn) return false;
            float t = Time.realtimeSinceStartup - introAt;
            var ms = Mouse.current;
            bool skip = (kb != null && kb.anyKey.wasPressedThisFrame) || (ms != null && (ms.leftButton.wasPressedThisFrame || ms.rightButton.wasPressedThisFrame));
            if (skip && t > 0.25f) EndIntro();
            return true;
        }

        /// <summary>Each frame, after the animals are sampled and before the camera moves: which body you're drawn with,
        /// how big, and where the camera is.</summary>
        void IntroStep(float dt)
        {
            if (!introOn) return;
            if (!possess.Active || !liveView) { EndIntro(); return; }
            float now = Time.realtimeSinceStartup, t = now - introAt;
            if (t >= IntroSecs) { EndIntro(); return; }
            if (introWalks && t >= IntroWalkAt) { introWalks = false; possess.MoveTo(introLandU, false, marker: false); }   // up out of the water

            // the stage due, and the body drawn: the newest one that's built (an unbuilt step waits for its body)
            int due = 0;
            for (int s = 0; s < IntroStageAt.Length; s++) if (t >= IntroStageAt[s]) due = s;
            int want = due < 4 ? EvoCreatures.IntroBase + due : 0;
            if (want != introShown && creatures.PersonalReady(want))
            {
                if (introShown >= 0) { creatures.introPulse++; introSwapAt = now; }
                introShown = want; introStage = due;
            }
            if (introShown >= 0)
                for (int i = 0; i < animals.Count; i++)
                    if (animals[i].id == possess.id) { var a = animals[i]; a.species = creatures.PersonalBase + introShown; animals[i] = a; break; }

            // it grows through its ancestors; each new one pops in a little small and overshoots
            float grow = Mathf.Lerp(0.5f, 1f, introStage / 4f);
            float p = now - introSwapAt;
            float pop = p < 1.2f ? 1f - 0.35f * Mathf.Exp(-p * 6f) * Mathf.Cos(p * 17f) : 1f;
            creatures.introScale = grow * pop;

            // the camera: straight down from space, then a slow turn round it, then in behind it as the keys come back
            float R = data.planet.R, close = 6.5f;
            if (t < 0f) { rig.distance = R * 3.2f; rig.pitch = 88f; return; }
            if (t < IntroDive)
            {
                float u = Smooth01(t / IntroDive);
                rig.distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(R * 3.2f), Mathf.Log(close), u));
                rig.pitch = Mathf.Lerp(88f, 26f, Smooth01((t - 0.3f) / (IntroDive - 0.3f)));
                rig.yaw += dt * 40f * u;
            }
            else
            {
                float u = Smooth01((t - (IntroSecs - 1.1f)) / 1.1f);      // the last stretch: settle in behind it
                rig.yaw += dt * 34f * (1f - u);
                rig.distance = Mathf.Lerp(close, introEndDist, u);
                rig.pitch = Mathf.Lerp(26f, 18f, u);
                rig.hold = u <= 0f;                                         // and let the camera swing round behind
            }
        }

        static float Smooth01(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }

        void EndIntro()
        {
            if (!introOn) return;
            if (Time.realtimeSinceStartup - introAt < IntroSecs) possess.CancelMove();   // skipped: the keys are yours at once
            introOn = false; introAt = -1f;
            rig.hold = false; rig.distance = introEndDist; rig.pitch = 18f;
            possess.frozen = false;
            creatures.introId = -1; creatures.introScale = 1f;
            creatures.keepBuilt.Clear();
            foreach (var n in introHeld) Notify(n);
            introHeld.Clear();
        }

        /// <summary>The opening's words: thin black bars top and bottom, the ages counting down at the top, and what each
        /// step brought under the animal.</summary>
        void IntroGUI()
        {
            float t = Time.realtimeSinceStartup - introAt;
            float bars = Smooth01(Mathf.Min((t + 0.6f) / 0.5f, (IntroSecs - t) / 0.45f));
            float bh = Screen.height * 0.085f * bars;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.92f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, bh), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0, Screen.height - bh, Screen.width, bh), Texture2D.whiteTexture);
            GUI.color = old;
            if (t < 0f) return;

            // the ages: billions of years ago, down to today as you arrive
            float u = Mathf.Clamp01(t / IntroStageAt[4]);
            double years = 3.8e9 * System.Math.Pow(1.0 - u, 3.2);
            string age = u >= 1f ? "Today" : years >= 1e9 ? $"{years / 1e9:0.0} billion years ago" : years >= 1e6 ? $"{years / 1e6:0} million years ago"
                       : years >= 1e3 ? $"{years / 1e3:0} thousand years ago" : "Today";
            float aa = Mathf.Clamp01(t / 0.4f) * Mathf.Clamp01((IntroSecs - t) / 0.4f);
            EvoUI.Shadowed(new Rect(0, bh + 14f, Screen.width, 30), age, EvoUI.captionSub, EvoPalette.Get(8), aa);

            // what the step brought: it rises in with each stage, the last one held
            int s = Mathf.Clamp(introStage, 0, 4);
            float since = t - IntroStageAt[s];
            float ca = Mathf.Clamp01(since / 0.2f) * Mathf.Clamp01((IntroSecs - t) / 0.35f);
            float lift = (1f - Smooth01(since / 0.3f)) * 12f;
            float cy = Screen.height - bh - 120f + lift;
            EvoUI.Shadowed(new Rect(0, cy, Screen.width, 46), introTitle[s], EvoUI.caption, s == 4 ? EvoUI.Sun : EvoUI.Paper, ca);
            EvoUI.Shadowed(new Rect(0, cy + 46, Screen.width, 26), introSub[s], EvoUI.captionSub, EvoPalette.Get(8), ca);
        }
    }
}
