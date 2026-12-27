using System.Collections.Generic;
using EvolutionReplay.Online;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>The online creature library in the game (galapagos-backend; Online/):
    ///   main menu: an account chip (sign in, create an account, sign out: the session is kept between runs) and the
    ///     starting species card (the classic kinds, the founding species, your animals, the marketplace). A chosen species
    ///     takes the place of one founding pocket and you hatch as one of them (SimConfig.custom, SimRun.Custom).
    ///   the den studio (K): Save (your design as drawn now) and Load (a saved animal becomes the draft, paid for when
    ///     the studio closes, like any edit).
    ///   watching: Save on the followed animal's card; Spawn population and Your animals on the panel.
    ///   playing (paused, P): save yourself, spawn a population, your animals.
    /// Saving works signed out (on this computer); publishing needs an account. While a dialog is up the game keys, the
    /// camera and the studio's hands stay out of it, and the world waits.</summary>
    public sealed partial class EvoReplayDirector
    {
        EvoOnlineUI online;
        CreatureRecord startSpecies;          // the menu's pick (null: the classic "any animal of creatureKind")
        bool onlinePaused;

        EvoOnlineUI Online
        {
            get
            {
                if (online != null) return online;
                online = new EvoOnlineUI { notify = OnlineNotify, onChoose = ChooseStart, onLoad = LoadIntoDesign, onSpawn = SpawnPopulation, onHost = NetHost, onJoin = NetJoin, onLeave = NetLeave,
                                             worlds = SavedWorlds, onSaveWorld = SaveWorld, onOpenWorld = OpenWorld, onDeleteWorld = DeleteWorld };
                GalapagosAuth.Warm();
                return online;
            }
        }

        bool OnlineOpen => online != null && online.Open;

        void OnlineNotify(string m) { if (menuOpen || data == null) online.Toast(m); else Notify(m); }

        void OnGUI()
        {
            OnGUIMain();
            if (!menuOpen && !loading && revealStart < 0f) NetGUI();
            if (online != null && !menuOpen && !loading && revealStart < 0f) online.Draw();
            // the frame is painted: the sim may run on (its thread) until the next Update takes it back
            if (Event.current.type == EventType.Repaint) ReleaseLive(Time.deltaTime, 1);
        }

        /// <summary>Each frame (Update): a dialog up holds the keys and the camera, shows the pointer in the studio (which
        /// hides it), and pauses the world until it closes.</summary>
        void OnlineFrame()
        {
            bool open = OnlineOpen;
            if (rig != null) rig.keysBlocked = open;
            if (creatorOpen && studioPhase == StudioPhase.Up) Cursor.visible = open;
            if (open && !Together && !onlinePaused && liveRun != null && playing && !creatorOpen && !menuOpen) { onlinePaused = true; playing = false; }
            else if (!open && onlinePaused) { onlinePaused = false; playing = true; }
        }

        // ------------------------------------------------------------ the main menu
        void ChooseStart(CreatureRecord r)
        {
            if (r.anyOfKind.HasValue) { startSpecies = null; creatureKind = r.anyOfKind.Value; return; }
            startSpecies = r;
            var k = r.Kind;
            creatureKind = k == CreatureKind.Predator ? PlayerKind.Predator : k == CreatureKind.BottomFeeder ? PlayerKind.BottomFeeder : PlayerKind.Grazer;
        }

        CreatureRecord StartChoiceRecord => startSpecies ?? Online.lib.builtIns.Find(b => b.anyOfKind == creatureKind);

        /// <summary>The starting species card on the menu: what you'll hatch as, and Change.</summary>
        void MenuSpeciesCard(Rect r, Color tint, float u)
        {
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, 16 * u, tint, hover ? 0.7f : 0.35f, u, 1.2f);
            float d = 34 * u;
            var ic = new Rect(r.x + 22 * u, r.center.y - d * 0.5f, d, d);
            if (CreaturePortraits.Has(startSpecies))
            {   // the species itself, in a little window (the kind's icon until its picture is made)
                float p = r.height - 14 * u;
                ic = new Rect(r.x + 8 * u, r.y + 7 * u, p, p);
                MR(ic, new Color(1f, 1f, 1f, 0.14f), 12 * u);
                var tex = Online.portraits.Get(startSpecies);
                if (tex != null && Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(ic, tex, ScaleMode.ScaleToFit, true, 0f, new Color(1f, 1f, 1f, menuAlpha), 0f, 0f);
                else if (tex == null) Icon(new Rect(ic.center.x - d * 0.5f, ic.center.y - d * 0.5f, d, d), KindIcon(creatureKind), 0.5f);
            }
            else Icon(ic, KindIcon(creatureKind), hover ? 1f : 0.8f);
            float tx = ic.xMax + 20 * u, tw = r.width - (tx - r.x) - 110 * u;
            string name = startSpecies != null ? startSpecies.name : KindName(creatureKind);
            string desc = startSpecies == null ? KindBlurb(creatureKind)
                        : startSpecies.founder >= 0 ? $"A founding species · {KindName(creatureKind).ToLowerInvariant()}"
                        : startSpecies.Mine ? $"Your animal · {CreatureCodec.KindLabel(startSpecies.Kind).ToLowerInvariant()}"
                        : $"By {(string.IsNullOrEmpty(startSpecies.ownerName) ? "a player" : startSpecies.ownerName)} · {CreatureCodec.KindLabel(startSpecies.Kind).ToLowerInvariant()}";
            GUI.Label(new Rect(tx, r.y + 14f * u, tw, 30 * u), name, mKindName);
            GUI.Label(new Rect(tx, r.y + 46f * u, tw, 22 * u), desc, mKindDesc);
            var cr = new Rect(r.xMax - 104 * u, r.center.y - 20 * u, 88 * u, 40 * u);
            MR(cr, new Color(1, 1, 1, hover ? 0.16f : 0.08f), 20 * u);
            GUI.Label(cr, "Change", new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(16 * u), normal = { textColor = EvoUI.Paper } });
            if (GUI.Button(r, GUIContent.none, GUIStyle.none) && menuClosingAt < 0f)
            {
                Online.chosen = StartChoiceRecord;
                Online.OpenLibrary(LibraryMode.Choose);
            }
        }

        /// <summary>The account on the menu, top right: Sign in, or who you are.</summary>
        void MenuAccountChip(float W, Color tint, float u)
        {
#if UNITY_EDITOR
            float right = W - 28 * u;
#else
            float right = W - 156 * u;                 // (left of the fullscreen and quit buttons)
#endif
            // the profile button: your initial in a disc and your display name (or a nudge to choose one); signed out, Sign in
            bool signedIn = GalapagosAuth.SignedIn;
            string name = GalapagosAuth.DisplayName;
            string label = !signedIn ? "Sign in" : name ?? "Choose a display name";
            var st = new GUIStyle(mButton) { fontSize = Mathf.RoundToInt(16 * u) };
            float disc = 30 * u;
            float w = Mathf.Min(340 * u, st.CalcSize(new GUIContent(label)).x + 44 * u + (signedIn ? disc + 8 * u : 0f));
            var r = new Rect(right - w, 28 * u, w, 48 * u);
            bool hover = r.Contains(Event.current.mousePosition) && menuClosingAt < 0f;
            Glass(r, r.height * 0.5f, tint, hover ? 1f : 0f, u);
            var text = new GUIStyle(st) { normal = { textColor = EvoUI.Paper } };
            if (signedIn)
            {
                var d = new Rect(r.x + 10 * u, r.center.y - disc * 0.5f, disc, disc);
                MR(d, name != null ? new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.9f) : new Color(1f, 1f, 1f, 0.22f), disc * 0.5f);
                string ini = name != null ? char.ToUpperInvariant(name[0]).ToString() : "?";
                GUI.Label(d, ini, new GUIStyle(text) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(15 * u) });
                GUI.Label(new Rect(d.xMax, r.y, r.xMax - d.xMax, r.height), label, text);
            }
            else GUI.Label(r, label, text);
            if (GUI.Button(r, new GUIContent("", signedIn ? "Your profile" : "Sign in or create an account"), GUIStyle.none) && menuClosingAt < 0f) Online.OpenAccount();
        }

        /// <summary>The menu's dialogs and toast, last (MenuGUI).</summary>
        void MenuOnlineDraw() { if (online != null) online.Draw(); }

        /// <summary>The live run's settings: the starting species, in place of a founding pocket.</summary>
        CustomFounder StartFounder() => CreatureCodec.Founder(startSpecies);

        /// <summary>Once the world is made: the starting species' custom shape on each of its founders.</summary>
        void ApplyStartShapes()
        {
            if (liveRun == null || startSpecies == null || liveRun.customIds.Count == 0) return;
            var sh = CreatureCodec.Shape(startSpecies.body);
            if (sh != null) foreach (var id in liveRun.customIds) { var c = sh.Clone(); c.line = false; possess.shapes[id] = c; }
            possess.Watch(liveRun);
        }

        /// <summary>The best-fed living founder of the starting species (its id), if any is left.</summary>
        bool PickStartBody(out int id)
        {
            id = -1;
            if (startSpecies == null || liveRun == null || liveRun.customIds.Count == 0) return false;
            ref var k = ref liveRun.k;
            var want = new HashSet<long>(liveRun.customIds);
            double best = double.MinValue;
            for (int i = 0; i < SimKernel.MAXN; i++)
            {
                if (!k.alive[i] || !want.Contains(k.ids[i])) continue;
                double cap = k.stats[i * SimKernel.NS + 3], fed = cap > 0 ? k.energy[i] / cap : k.energy[i];
                if (fed > best) { best = fed; id = (int)k.ids[i]; }
            }
            return id >= 0;
        }

        // ------------------------------------------------------------ saving
        /// <summary>A record of a living animal: its genome, its inherited brain, its custom shape, its lineage's taste.</summary>
        CreatureRecord RecordOfAnimal(int animalId, double[] rowOverride = null, CreatureBlueprint shapeOverride = null)
        {
            if (liveRun == null) return null;
            SettleLive();
            ref var k = ref liveRun.k;
            int s = -1;
            for (int i = 0; i < SimKernel.MAXN; i++) if (k.alive[i] && k.ids[i] == animalId) { s = i; break; }
            if (s < 0) return null;
            var row = rowOverride;
            if (row == null) { row = new double[SimKernel.NG]; for (int q = 0; q < row.Length; q++) row[q] = k.genes[s * SimKernel.NG + q]; }
            var w = new float[SimKernel.NW];
            for (int q = 0; q < w.Length; q++) w[q] = k.gbrain[s * SimKernel.NW + q];
            int sp = data.SpeciesOf(animalId);
            int seed = sp >= 0 && sp < data.species.Count ? data.species[sp].seed : 0;
            return new CreatureRecord { body = CreatureCodec.Body(row, shapeOverride ?? possess.ShapeOf(animalId), seed), brain = CreatureCodec.Brain(w) };
        }

        string SpeciesNameOf(int animalId)
        {
            int sp = data != null ? data.SpeciesOf(animalId) : -1;
            return sp >= 0 && sp < data.species.Count && !string.IsNullOrEmpty(data.species[sp].name) ? data.species[sp].name : "Animal";
        }

        /// <summary>Save an animal in the world (the one you follow, or yourself).</summary>
        void OpenSaveAnimal(int animalId)
        {
            string sp = SpeciesNameOf(animalId);
            bool me = possess.Active && animalId == possess.id;
            Online.OpenSave(me ? $"You (#{animalId}), as you are now" : $"#{animalId}, one of the {sp}", sp, () => RecordOfAnimal(animalId));
        }

        /// <summary>Save the den studio's design as drawn now (its limbs, features and shape) with your brain.</summary>
        void OpenSaveDesign()
        {
            if (!creatorOpen || draft == null || possess.Slot < 0) return;
            string sp = SpeciesNameOf(possess.id);
            Online.OpenSave("Your design, as it stands in the studio", sp + " design", () =>
            {
                var row = possess.design.Designed(draft, null, draftFeat);
                var sh = draftShape.Clone(); sh.line = false;
                var rec = RecordOfAnimal(possess.id, row, sh);
                if (rec != null) rec.body = CreatureCodec.Body(row, sh, SpeciesSeed());
                return rec;
            });
        }

        // ------------------------------------------------------------ loading into the studio
        /// <summary>A saved animal becomes the studio's draft: its limbs as edits on your body, its features and colour,
        /// its shape. Nothing is paid until the studio closes (then only what your limbs can afford is kept). Ctrl+Z undoes.</summary>
        void LoadIntoDesign(CreatureRecord r)
        {
            if (!creatorOpen || draft == null || r?.body == null) { Notify("Open the den studio (K) to load an animal into your design"); return; }
            PushUndo();
            var row = CreatureCodec.GenesFor(r.body, SpeciesSeed());
            possess.design.DraftFrom(row, draft, draftFeat);
            draftShape.CopyFrom(CreatureCodec.Shape(r.body) ?? new CreatureBlueprint());
            draftShape.line = true;
            featSel = -1; creatorDirty = true;
            Notify($"Loaded \"{r.name}\": close the studio to pay for what your limbs can afford · Ctrl+Z undoes");
        }

        // ------------------------------------------------------------ spawning
        void OpenSpawn()
        {
            Online.spawnWhere = possess.Active ? "near you" : "where the camera is looking";
            Online.OpenLibrary(LibraryMode.Spawn);
        }

        void SpawnPopulation(CreatureRecord r, int n)
        {
            if (liveRun == null) { OnlineNotify("Spawning needs a live world"); return; }
            if (Guest) { Notify("Only the host can do that"); return; }
            var f = CreatureCodec.Founder(r);
            if (f == null) { Notify($"\"{r.name}\" can't be spawned"); return; }
            double[] near;
            if (possess.Active && possess.Slot >= 0)
            {
                ref var k = ref liveRun.k; int s = possess.Slot;
                near = new[] { k.pos[s * 3], k.pos[s * 3 + 1], k.pos[s * 3 + 2] };
            }
            else { var t = EvoPlanet.ToSim(rig.target); near = new double[] { t.x, t.y, t.z }; }
            var ids = liveRun.Spawn(f, near, n);
            if (ids.Count == 0) { Notify("The world is full: there's no room for more animals"); return; }
            var sh = CreatureCodec.Shape(r.body);
            if (sh != null) foreach (var id in ids) { var c = sh.Clone(); c.line = false; possess.shapes[id] = c; }
            if (!possess.Active) possess.Watch(liveRun);
            data.PullLive(liveRun);
            Notify(ids.Count < n ? $"{ids.Count} {r.name} released (the world is nearly full)" : $"{ids.Count} {r.name} released");
            if (!possess.Active) rig.followId = (int)ids[0];
        }

        // ------------------------------------------------------------ in-game buttons
        Rect StudioSaveRect => new Rect(Screen.width - 76f - 200f, 22f, 96f, 36f);
        Rect StudioLoadRect => new Rect(Screen.width - 76f - 96f, 22f, 90f, 36f);

        bool OverStudioButtons(Vector2 gui) => StudioSaveRect.Contains(gui) || StudioLoadRect.Contains(gui);

        /// <summary>The den studio's Save and Load, top right beside the K.</summary>
        void StudioOnlineButtons()
        {
            if (studioPhase != StudioPhase.Up) return;
            if (EvoUI.Button(StudioSaveRect, "Save", EvoUI.Paper)) OpenSaveDesign();
            if (EvoUI.Button(StudioLoadRect, "Load", EvoUI.Paper)) Online.OpenLibrary(LibraryMode.Load);
            EvoUI.Round(StudioSaveRect, EvoUI.Hairline, 18f, 1f); EvoUI.Round(StudioLoadRect, EvoUI.Hairline, 18f, 1f);
        }

        /// <summary>The watching panel's Menu drawer: worlds, animals, playing together, the account, and how to get about.
        /// Returns its height.</summary>
        float HudMenu(float x, float y, float w)
        {
            float y0 = y;
            if (liveRun != null)
            {
                var soft = new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, 0.07f);
                float bw = (w - 8f) * 0.5f; int n = 0;
                // two to a row, in order (a guest has fewer)
                bool Item(string text)
                {
                    var r = new Rect(x + (n % 2) * (bw + 8f), y + (n / 2) * 38f, bw, 30f); n++;
                    return EvoUI.Button(r, text, soft, EvoUI.centreSmall);
                }
                if (!Guest && Item("Save / open world")) OpenWorlds();
                if (Item(EvolutionReplay.Net.EvoNet.Current?.code is string code ? $"Together: {code}" : "Play together")) Online.OpenTogether();
                if (!Guest && Item("Spawn population")) OpenSpawn();
                if (Item("Your animals")) Online.OpenLibrary(LibraryMode.Manage);
                if (Item(GalapagosAuth.SignedIn ? "Profile" : "Sign in")) Online.OpenAccount();
                y += (n + 1) / 2 * 38f + 2f;
            }
            GUI.Label(new Rect(x, y, w, 18), "drag: orbit  ·  wheel: zoom  ·  WASD: move", EvoUI.small);
            GUI.Label(new Rect(x, y + 18f, w, 18), liveRun != null ? "click an animal: follow  ·  then Enter: play as it" : "click an animal: follow", EvoUI.small);
            return y + 36f - y0;
        }

        /// <summary>Playing, paused: save yourself, spawn a population, your animals.</summary>
        void PauseOnlineRow(Rect r, float y)
        {
            float gap = 10f, bw = Mathf.Min(170f, (r.width - 40f - 3 * gap) / 4f), x = r.center.x - (4 * bw + 3 * gap) * 0.5f;
            var glass = new Color(1f, 1f, 1f, 0.14f);
            if (EvoUI.Button(new Rect(x, y, bw, 34f), "Save this animal", glass, EvoUI.centreLight)) OpenSaveAnimal(possess.id);
            if (!Guest && EvoUI.Button(new Rect(x + bw + gap, y, bw, 34f), "Spawn population", glass, EvoUI.centreLight)) OpenSpawn();
            if (EvoUI.Button(new Rect(x + 2 * (bw + gap), y, bw, 34f), "Your animals", glass, EvoUI.centreLight)) Online.OpenLibrary(LibraryMode.Manage);
            if (EvoUI.Button(new Rect(x + 3 * (bw + gap), y, bw, 34f), "Play together", glass, EvoUI.centreLight)) Online.OpenTogether();
            if (!Guest && EvoUI.Button(new Rect(r.xMax - 172f, r.y + 20f, 152f, 34f), "Save / open world", glass, EvoUI.centreLight)) OpenWorlds();
        }
    }
}
