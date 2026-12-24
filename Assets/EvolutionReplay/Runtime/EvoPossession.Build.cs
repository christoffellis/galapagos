using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    public sealed partial class EvoPossession
    {
        // ------------------------------------------------------------ the build menu
        // Your first home is always a nest: hold Q (EvoPossession.RallyKey). Once you have one, holding Q opens a ring of
        // things to build instead (EvoGameHud.BuildMenu): point at one and let go of Q (or click it, or press its key). What
        // can't go here shows greyed, with why. Chosen, it goes up on its own while you stand still (the centre ring fills
        // over HomeHoldSecs); moving off or pressing Q again stops it, and nothing is made.
        //   Nest:   move your home here (your kind settles round it; a building left far behind is abandoned).
        //   Hearth: once you know fire, within HearthRange of home (moved, if you had one).
        //   Larder: once you've carried fruit home, within HearthRange of home: a store pit your kind brings its loads to,
        //           where they keep LARDER_KEEP x longer (SimKernel.larderOn).
        //   The camp (one of each; built again, it moves): what each does is the sim's (SimKernel CAMP_*):
        //     Windbreak (a home):        the cold costs less at home.
        //     Drying rack (fire):        carcasses round it dry into a meat store for your meat eaters.
        //     Grove (food carried home): the fruit plants round it are tended and fruit twice as fast.
        //     Pen (hands, a tribe):      plant eaters that wander in can't get out: prey kept at home.
        //     Fish weir (hands, a tribe, standing in water): its trap fills with fish (a meat store).
        //     Workshop (hands):          stone tools: you and your tribe hit harder.
        //     Marker (a tribe):          your territory: neighbours think twice before raiding you (EvoTribes).
        //     Granary (larder + grove):  stores near it keep 10x longer.
        //   The midden isn't built: it grows by itself where your tribe eats (EvoReplayDirector).
        public enum Build { Nest, Hearth, Larder, Windbreak, Rack, Grove, Pen, Weir, Workshop, Marker, Granary, Torch, Outpost }
        public const int BuildCount = 13, CampFirst = (int)Build.Windbreak, CampLast = (int)Build.Granary;
        public static readonly string[] BuildNames = { "Nest", "Hearth", "Larder", "Windbreak", "Drying rack", "Grove", "Pen", "Fish weir", "Workshop", "Marker", "Granary", "Torch", "Outpost" };
        public static readonly string[] BuildAbout = {
            "move your home here",
            "a fire bed by your home",
            "a store pit: food keeps 4x longer",
            "shelter: the cold costs less round it",
            "carcasses near it dry into meat for your meat eaters",
            "tend the fruit plants round it: twice the fruit",
            "plant eaters that wander in can't get out",
            "its trap fills with fish",
            "stone tools: you and your tribe hit harder",
            "your territory: raiders think twice",
            "a raised store: food near it keeps 10x longer",
            "light at night: hunters keep away, and your land reaches it",
            "a second nest: your tribe spreads out, and can grow bigger" };
        public static readonly EvoIcons.Icon[] BuildIcons = { EvoIcons.Icon.BuildNest, EvoIcons.Icon.BuildHearth, EvoIcons.Icon.BuildLarder,
            EvoIcons.Icon.BuildWindbreak, EvoIcons.Icon.BuildRack, EvoIcons.Icon.BuildGrove, EvoIcons.Icon.BuildPen, EvoIcons.Icon.BuildWeir,
            EvoIcons.Icon.BuildWorkshop, EvoIcons.Icon.BuildMarker, EvoIcons.Icon.BuildGranary, EvoIcons.Icon.BuildTorch, EvoIcons.Icon.BuildOutpost };
        /// <summary>Per camp building (Build - CampFirst): how near and how far from home it may go (m), and how much
        /// ground it takes (m, from its centre: nothing else is built within the two radii).</summary>
        static readonly float[] CampMin = { 2.5f, 4f, 6f, 8f, 0f, 4f, 12f, 4f };
        static readonly float[] CampMax = { 8f, 12f, 25f, 30f, 45f, 12f, 45f, 12f };
        public static readonly float[] CampSize = { 1.5f, 1.2f, 1.6f, 4.6f, 2.2f, 1.2f, 0.6f, 1.0f };
        const float HearthSize = 1.6f, LarderSize = 1.2f;

        // The menu shows at most MenuMax discs: first the categories (only those with something you can build, and Locked
        // if anything isn't known yet), then, picked (click, its key, or point at it a moment), that category's buildings
        // and Back. Locked holds what you haven't unlocked, hidden: a "?" each, pointed at it tells how to get it.
        public const int MenuMax = 5;
        public static readonly string[] CatNames = { "Home", "Stores", "Food", "Tribe", "Locked" };
        static readonly EvoIcons.Icon[] CatIcons = { EvoIcons.Icon.BuildNest, EvoIcons.Icon.BuildLarder, EvoIcons.Icon.BuildGrove, EvoIcons.Icon.BuildMarker, EvoIcons.Icon.BuildLocked };
        static readonly Build[][] CatItems = {
            new[] { Build.Nest, Build.Hearth, Build.Windbreak, Build.Torch },
            new[] { Build.Larder, Build.Rack, Build.Granary },
            new[] { Build.Grove, Build.Pen, Build.Weir },
            new[] { Build.Workshop, Build.Marker, Build.Outpost } };
        const int LockedCat = 4;
        const float DwellOpen = 0.45f;                       // pointing at a category this long opens it
        enum SlotKind { Cat, Item, Back, Hint, Act, Groups }
        /// <summary>The nest's page (the menu opened standing in the nest): its actions (NestActions) and Build (the groups).</summary>
        public const int NestPage = 5;
        bool menuFromNest;
        readonly System.Collections.Generic.List<(SlotKind kind, int v)> slots = new System.Collections.Generic.List<(SlotKind, int)>();
        /// <summary>The page shown: -1 the categories, else the category's index.</summary>
        public int menuPage = -1;
        /// <summary>What the HUD draws now (one entry per disc, at most MenuMax): icon, name, a line about it, why not here.</summary>
        public EvoIcons.Icon[] menuIcons = new EvoIcons.Icon[0];
        public string[] menuNames = new string[0], menuAbout = new string[0], menuSlotLock = new string[0];
        /// <summary>Per building: how to unlock it (null: known). Kept apart from where it may go (menuLock).</summary>
        public readonly string[] menuNeed = new string[BuildCount];
        int dwellSlot = -1; float dwellSince;

        bool menuOpen; float menuClosedAt = -100f;
        /// <summary>The option under the pointer (set by the HUD as it draws the menu), -1 none.</summary>
        public int menuHover = -1;
        /// <summary>Clicked in the menu this frame (by the HUD): picked when the keys are next read.</summary>
        public int menuClick = -1;
        /// <summary>Why each option can't be built where you stand (null: it can).</summary>
        public readonly string[] menuLock = new string[BuildCount];
        public bool BuildMenuOpen => menuOpen;
        /// <summary>The menu is up, or just closed (its click mustn't also send you walking: EvoCameraRig click-to-move).</summary>
        public bool BuildMenuBlocksMouse => menuOpen || Time.realtimeSinceStartup - menuClosedAt < 0.4f || OrderBlocksMouse;
        /// <summary>A build from the menu goes up on its own (not held): see BuildStep.</summary>
        bool buildAuto;
        Build building;

        // the larder: where (sim space, and Unity space for drawing), when it was dug, and the dig in progress
        public bool larderOn;
        public Vector3 larderAt;
        float larderMadeAt = -1f, larderT = -1f;
        Vector3 larderGatherAt;
        public float LarderBuildT => larderMadeAt < 0f ? -1f : Time.realtimeSinceStartup - larderMadeAt;
        public float LarderGatherT => larderT;
        public Vector3 LarderGatherAt => larderGatherAt;
        public const float LarderFromHearth = 3.5f;

        // the camp: one of each building (Unity space, on the ground), which way it faces (away from home), when it went
        // up, and the one going up now
        public readonly bool[] campOn = new bool[SimKernel.NCAMP];
        public readonly Vector3[] campAt = new Vector3[SimKernel.NCAMP];
        readonly float[] campMadeAt = new float[SimKernel.NCAMP];
        float campT = -1f; Vector3 campGatherAt;
        // torches: as many as MaxTorches, anywhere within TorchRange of home (SimKernel.torchAt)
        public const int MaxTorches = SimKernel.NTORCH;
        public const float TorchRange = 35f, TorchSize = 0.5f;
        public readonly System.Collections.Generic.List<Vector3> torches = new System.Collections.Generic.List<Vector3>();
        public readonly System.Collections.Generic.List<float> torchMadeAt = new System.Collections.Generic.List<float>();
        /// <summary>Each torch's flame colour (an index into TorchColors), and the one new torches get (picked in the torch view).</summary>
        public readonly System.Collections.Generic.List<int> torchColor = new System.Collections.Generic.List<int>();
        public int torchColorPick;
        /// <summary>The pen's small torches (on its corner and gate posts): one colour for the whole set (TorchColor), -1 none;
        /// and the one picked while the pen is being laid (kept on Complete).</summary>
        public int penTorch = -1, penTorchPick = -1;
        /// <summary>The flames a torch can burn with: an ordinary fire, then the colours salts and ores give a flame.</summary>
        public static readonly string[] TorchColorNames = { "Fire", "Gold", "Crimson", "Violet", "Blue", "Green" };
        static readonly Color[] TorchColors = { new Color(1f, 0.6f, 0.2f, 0f), new Color(1f, 0.82f, 0.25f, 0.85f), new Color(1f, 0.18f, 0.22f, 0.9f),
            new Color(0.72f, 0.35f, 1f, 0.9f), new Color(0.25f, 0.6f, 1f, 0.9f), new Color(0.35f, 1f, 0.4f, 0.9f) };
        /// <summary>Colour index i as a tint (a = 0: an ordinary flame).</summary>
        public static Color TorchColor(int i) => TorchColors[Mathf.Clamp(i, 0, TorchColors.Length - 1)];
        /// <summary>Colour i as the swatch shows it (the ordinary flame's own orange).</summary>
        public static Color TorchSwatch(int i) { var c = TorchColor(i); c.a = 1f; return c; }

        /// <summary>Seconds since camp building c went up (-1: not up).</summary>
        public float CampBuildT(int c) => !campOn[c] ? -1f : Time.realtimeSinceStartup - campMadeAt[c];
        /// <summary>The camp building going up now (its CAMP_* index; -1 none), seconds in, and where.</summary>
        public int CampGathering => campT >= 0f && building >= Build.Windbreak && building <= Build.Granary ? (int)building - CampFirst : -1;
        /// <summary>A torch going up now (seconds in; -1 none), and where.</summary>
        public float TorchGatherT => campT >= 0f && building == Build.Torch ? campT : -1f;
        public float CampGatherT => campT;
        public Vector3 CampGatherAt => campGatherAt;

        /// <summary>What's being built just now (for the centre ring's icon), or -1.</summary>
        public int BuildingIcon => gatherT >= 0f ? (int)Build.Nest : hearthT >= 0f ? (int)Build.Hearth : larderT >= 0f ? (int)Build.Larder
                                 : campT >= 0f ? (int)building : -1;

        /// <summary>You've carried food home (a larder can be dug).</summary>
        bool StoreKnown(in SimKernel k) => quests.IsDone("carryhome") || k.ctrlUse[SimKernel.CU_STORE] > 0.0;

        void OpenMenu(SimRun run)
        {
            menuFromNest = NestHere(run);
            menuOpen = true; menuHover = -1; menuClick = -1; menuPage = menuFromNest ? NestPage : -1; dwellSlot = -1;
            MenuLocks(run);
        }

        void CloseMenu() { if (menuOpen) menuClosedAt = Time.realtimeSinceStartup; menuOpen = false; menuHover = -1; menuClick = -1; }

        /// <summary>The key that picks disc i in a menu (1-9), as the HUD labels it.</summary>
        public static string BuildKey(int i) => i < 9 ? (i + 1).ToString() : "";

        /// <summary>Q held with the menu up: a number key or a click takes that disc at once (a category opens, a building
        /// is built); pointing at a category a moment opens it; Backspace or a right click goes back; otherwise the
        /// pointer's choice waits for Q's release.</summary>
        void MenuKeys(SimRun run, ReplayData data, UnityEngine.InputSystem.Keyboard kb)
        {
            MenuLocks(run);
            int pick = menuClick;
            var digits = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key };
            var pad = new[] { kb.numpad1Key, kb.numpad2Key, kb.numpad3Key, kb.numpad4Key, kb.numpad5Key };
            for (int i = 0; i < slots.Count && i < MenuMax && pick < 0; i++)
                if (digits[i].wasPressedThisFrame || pad[i].wasPressedThisFrame) pick = i;
            menuClick = -1;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool back = kb.backspaceKey.wasPressedThisFrame || (mouse != null && mouse.rightButton.wasPressedThisFrame);
            if (back && menuPage >= 0 && menuPage != NestPage) { Page(run, -1); return; }
            if (back && menuPage == -1 && menuFromNest) { Page(run, NestPage); return; }
            // dwell: a category pointed at for a moment opens
            int hv = menuHover >= 0 && menuHover < slots.Count && (slots[menuHover].kind == SlotKind.Cat || slots[menuHover].kind == SlotKind.Groups) ? menuHover : -1;
            if (hv != dwellSlot) { dwellSlot = hv; dwellSince = Time.realtimeSinceStartup; }
            else if (hv >= 0 && pick < 0 && Time.realtimeSinceStartup - dwellSince >= DwellOpen) pick = hv;
            if (pick < 0 || pick >= slots.Count) return;
            Take(run, data, pick, false);
        }

        void Page(SimRun run, int page) { menuPage = page; menuHover = -1; dwellSlot = -1; MenuLocks(run); }

        /// <summary>Take disc i: open a category, go back, show a locked one's hint, or build (the menu closes).</summary>
        void Take(SimRun run, ReplayData data, int i, bool released)
        {
            var (kind, v) = slots[i];
            switch (kind)
            {
                case SlotKind.Cat: if (released) notice = "Point at a building as you let go of Q"; else Page(run, v); break;
                case SlotKind.Back: if (!released) Page(run, menuPage == -1 && menuFromNest ? NestPage : -1); break;
                case SlotKind.Groups: if (released) notice = "Point at a group as you let go of Q"; else Page(run, -1); break;
                case SlotKind.Act: CloseMenu(); qDone = true; NestAction(run, v); break;
                case SlotKind.Hint: notice = "Not known yet: " + menuNeed[v]; break;
                case SlotKind.Item: CloseMenu(); qDone = true; Choose(run, data, (Build)v); break;
            }
        }

        /// <summary>Q let go with the menu up: build what the pointer is on, or nothing.</summary>
        void MenuRelease(SimRun run, ReplayData data)
        {
            int pick = menuHover;
            if (pick >= 0 && pick < slots.Count)
            {
                var kind = slots[pick].kind;
                if (kind == SlotKind.Item || kind == SlotKind.Act) { Take(run, data, pick, true); return; }
                CloseMenu();
                if (kind == SlotKind.Hint) notice = "Not known yet: " + menuNeed[slots[pick].v];
                else notice = "Nothing built: open a group, then point at a building as you let go of Q";
                return;
            }
            CloseMenu();
            notice = "Nothing built: point at what to build as you let go of Q";
        }

        /// <summary>The discs for the page shown, from what's known (menuNeed) and what can go here (menuLock).</summary>
        void MenuSlots()
        {
            slots.Clear();
            if (menuPage == NestPage)
            {
                for (int a = 0; a < NestActions.Length; a++) slots.Add((SlotKind.Act, a));
                slots.Add((SlotKind.Groups, 0));
            }
            else if (menuPage < 0)
            {
                for (int c = 0; c < CatItems.Length; c++)
                {
                    bool any = false; foreach (var b in CatItems[c]) if (menuNeed[(int)b] == null) any = true;
                    if (any) slots.Add((SlotKind.Cat, c));
                }
                for (int b = 0; b < BuildCount; b++) if (menuNeed[b] != null) { slots.Add((SlotKind.Cat, LockedCat)); break; }
                if (menuFromNest && slots.Count < MenuMax) slots.Add((SlotKind.Back, 0));
            }
            else if (menuPage == LockedCat)
            {
                for (int b = 0; b < BuildCount && slots.Count < MenuMax - 1; b++) if (menuNeed[b] != null) slots.Add((SlotKind.Hint, b));
                slots.Add((SlotKind.Back, 0));
            }
            else
            {
                foreach (var b in CatItems[menuPage]) if (menuNeed[(int)b] == null) slots.Add((SlotKind.Item, (int)b));
                slots.Add((SlotKind.Back, 0));
            }
            int n = slots.Count;
            if (menuIcons.Length != n) { menuIcons = new EvoIcons.Icon[n]; menuNames = new string[n]; menuAbout = new string[n]; menuSlotLock = new string[n]; }
            for (int i = 0; i < n; i++)
            {
                var (kind, v) = slots[i];
                switch (kind)
                {
                    case SlotKind.Cat:
                        menuIcons[i] = CatIcons[v]; menuNames[i] = CatNames[v]; menuSlotLock[i] = null;
                        int known = 0, hidden = 0;
                        if (v == LockedCat) { for (int b = 0; b < BuildCount; b++) if (menuNeed[b] != null) hidden++; }
                        else foreach (var b in CatItems[v]) if (menuNeed[(int)b] == null) known++;
                        menuAbout[i] = v == LockedCat ? (hidden == 1 ? "1 thing not known yet" : $"{hidden} things not known yet") : known == 1 ? "1 to build" : $"{known} to build";
                        break;
                    case SlotKind.Item:
                        menuIcons[i] = BuildIcons[v]; menuNames[i] = BuildNames[v]; menuAbout[i] = BuildAbout[v]; menuSlotLock[i] = menuLock[v];
                        break;
                    case SlotKind.Back:
                        menuIcons[i] = EvoIcons.Icon.BuildBack; menuNames[i] = "Back"; menuAbout[i] = ""; menuSlotLock[i] = null;
                        break;
                    case SlotKind.Act:
                        menuIcons[i] = NestIcons[v]; menuNames[i] = NestActions[v]; menuAbout[i] = NestAbout[v];
                        menuSlotLock[i] = NestActionOk(v) ? null : "Learn fire first: hold a stick to flames";
                        break;
                    case SlotKind.Groups:
                        menuIcons[i] = EvoIcons.Icon.BuildHammer; menuNames[i] = "Build"; menuAbout[i] = "the building groups"; menuSlotLock[i] = null;
                        break;
                    case SlotKind.Hint:
                        menuIcons[i] = EvoIcons.Icon.BuildUnknown; menuNames[i] = "?"; menuAbout[i] = "To find out: " + menuNeed[v]; menuSlotLock[i] = null;
                        break;
                }
            }
        }

        /// <summary>Something else stands within `size` + its own size of `here` (the hearth, the larder, another camp
        /// building; `self`, the one being placed, doesn't count): its name, or null.</summary>
        string Crowded(Vector3 here, float size, int self, bool skipTorches = false)
        {
            if (hearthOn && (hearthAt - here).magnitude < size + HearthSize) return "your hearth";
            if (larderOn && (larderAt - here).magnitude < size + LarderSize) return "your larder";
            for (int c = 0; c < SimKernel.NCAMP; c++)
                if (c != self && campOn[c] && (campAt[c] - here).magnitude < size + CampSize[c]) return "your " + BuildNames[c + CampFirst].ToLower();
            if (!skipTorches) foreach (var t in torches) if ((t - here).magnitude < size + TorchSize) return "a torch";
            if (NearHut(here, size)) return "a hut";
            return null;
        }

        /// <summary>What can go where you stand, and if not why (MenuLock's strings, null for yes).</summary>
        /// <summary>Testing (F10's tribe kit): every building unlocked, whatever is known.</summary>
        public bool unlockAll;

        void MenuLocks(SimRun run)
        {
            ref var k = ref run.k;
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            double dHome = k.homeOn ? SimPlanet.Dist3(px, py, pz, k.homeX, k.homeY, k.homeZ) : 1e9;
            var here = EvoPlanet.ToUnity(new Vector3((float)px, (float)py, (float)pz));
            bool wet = InWater(k);
            string near;
            // F10's test kit unlocks everything (unlockAll): only where things may go still counts
            bool fireK = FireKnown || unlockAll, storeK = StoreKnown(k) || unlockAll;

            // nest: good ground, and away from the home you have
            if (k.homeOn && dHome < HearthMinFromHome) menuLock[0] = "You're at your home already";
            else menuLock[0] = HomeGround(run, out string why) ? null : why;

            menuNeed[0] = null;
            menuNeed[1] = fireK ? null : "hold a stick to flames to learn fire";
            menuNeed[2] = storeK ? null : "carry fruit home (F when full)";
            // hearth: fire known, near home, not on the nest or the larder
            if (!fireK) menuLock[1] = "Learn fire first: hold a stick to flames";
            else if (dHome > HearthRange) menuLock[1] = $"Only within {HearthRange:0} m of your home";
            else if (dHome < HearthMinFromHome) menuLock[1] = "Too close to the nest: step out a little";
            else if (wet) menuLock[1] = "Too wet for a fire";
            else if (larderOn && (larderAt - here).magnitude < LarderFromHearth) menuLock[1] = "Too close to your larder";
            else menuLock[1] = (near = Crowded(here, HearthSize, -1)) != null && near != "your hearth" && near != "your larder" ? "Too close to " + near : null;

            // larder: food carried home, near home, not on the nest or the fire
            if (!storeK) menuLock[2] = "Carry fruit home first (F when full)";
            else if (dHome > HearthRange) menuLock[2] = $"Only within {HearthRange:0} m of your home";
            else if (dHome < HearthMinFromHome) menuLock[2] = "Too close to the nest: step out a little";
            else if (wet) menuLock[2] = "Too wet for a store pit";
            else if (hearthOn && (hearthAt - here).magnitude < LarderFromHearth) menuLock[2] = "Too close to your hearth";
            else menuLock[2] = (near = Crowded(here, LarderSize, -1)) != null && near != "your hearth" && near != "your larder" ? "Too close to " + near : null;

            // the camp: what it needs first, then where it may go
            bool hands = (HasGrasper(run) || unlockAll), tribe = (tribes.PlayerTribe || unlockAll);
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                // how to unlock it (a hint: it doesn't say what it is)
                string need = c switch
                {
                    SimKernel.CAMP_RACK => fireK ? null : "learn fire",
                    SimKernel.CAMP_GROVE => storeK ? null : "carry fruit home (F when full)",
                    SimKernel.CAMP_PEN => !hands ? "grow a grasping limb" : !tribe ? "become a tribe" : null,
                    SimKernel.CAMP_WEIR => !hands ? "grow a grasping limb" : !tribe ? "become a tribe" : null,
                    SimKernel.CAMP_WORKSHOP => hands ? null : "grow a grasping limb",
                    SimKernel.CAMP_MARKER => tribe ? null : "become a tribe",
                    SimKernel.CAMP_GRANARY => !larderOn && !unlockAll ? "dig a larder" : !campOn[SimKernel.CAMP_GROVE] && !unlockAll ? "tend a grove" : null,
                    _ => null,
                };
                menuNeed[CampFirst + c] = need;
                if (need == null)
                {
                    if (!k.homeOn) need = "Make a home first";
                    else if (dHome > CampMax[c]) need = $"Only within {CampMax[c]:0} m of your home";
                    else if (dHome < CampMin[c]) need = c == SimKernel.CAMP_MARKER ? "Put it out at the edge of your land" : "Too close to the nest: step out a little";
                    else if (c == SimKernel.CAMP_WEIR ? !wet : wet) need = c == SimKernel.CAMP_WEIR ? "Stand in a stream or shallow water" : "Too wet here";
                    else if ((near = Crowded(here, CampSize[c], c)) != null) need = "Too close to " + near;
                }
                menuLock[CampFirst + c] = need;
            }
            // torches: fire known; within reach of home; dry; room
            int ti = (int)Build.Torch;
            menuNeed[ti] = fireK ? null : "learn fire";
            menuLock[ti] = menuNeed[ti] ?? (!k.homeOn ? "Make a home first"
                         : dHome > TorchRange ? $"Only within {TorchRange:0} m of your home"
                         : dHome < 2.5 ? "Too close to the nest: step out a little"
                         : wet ? "Too wet here"
                         : torches.Count >= MaxTorches ? $"All {MaxTorches} torches are up"
                         : (near = Crowded(here, TorchSize, -1)) != null ? "Too close to " + near : null);
            // outposts: a tribe of 8 per outpost, up to NOUT; 25-90 m out, not near a neighbour
            {
                int oi = (int)Build.Outpost;
                menuNeed[oi] = tribe ? null : "become a tribe";
                menuLock[oi] = menuNeed[oi] ?? OutpostWhyNot(run, here, dHome, wet);
            }
            // the weir: measured from the nearest of your nests (home or outpost)
            {
                int wi = CampFirst + SimKernel.CAMP_WEIR;
                if (menuNeed[wi] == null)
                {
                    float dn = NearestNest(run, here);
                    menuLock[wi] = !k.homeOn ? "Make a home first" : dn > WeirReach ? $"Only within {WeirReach:0} m of one of your nests"
                                 : !wet ? "Stand in a stream or shallow water" : (near = Crowded(here, CampSize[SimKernel.CAMP_WEIR], SimKernel.CAMP_WEIR)) != null ? "Too close to " + near : null;
                }
            }
            if (menuPage >= 0 && menuPage != LockedCat && menuPage != NestPage)
            {   // a category left with nothing known (can't happen mid-hold, but a page kept open): back to the groups
                bool any = false; foreach (var b in CatItems[menuPage]) if (menuNeed[(int)b] == null) any = true;
                if (!any) menuPage = -1;
            }
            MenuSlots();
        }

        void Choose(SimRun run, ReplayData data, Build b)
        {
            ref var k = ref run.k;
            MenuLocks(run);
            string no = IsWall(b) ? menuNeed[(int)b] : menuLock[(int)b];   // (a wall's posts are checked one by one)
            if (no != null) { notice = no; return; }
            if (IsWall(b)) { StartWall((int)b - CampFirst); return; }
            if (k.last_spd[slot] > 0.05) { notice = $"Stand still to build a {BuildNames[(int)b].ToLower()}"; return; }
            building = b; buildAuto = true;
            var body = EvoPlanet.ToUnity(new Vector3((float)k.pos[slot * 3], (float)k.pos[slot * 3 + 1], (float)k.pos[slot * 3 + 2]));
            switch (b)
            {
                case Build.Nest: gatherT = 0f; gatherAt = body; break;
                case Build.Hearth: hearthT = 0f; hearthGatherAt = HandsAt(run, out _); break;
                case Build.Larder: larderT = 0f; larderGatherAt = body; break;
                default: campT = 0f; campGatherAt = body; break;
            }
            notice = b == Build.Nest ? "Gathering bedding: stand still" : b == Build.Hearth ? "Building the hearth: stand still"
                   : b == Build.Larder ? "Digging a store pit: stand still" : $"Building the {BuildNames[(int)b].ToLower()}: stand still";
        }

        /// <summary>Each frame: a build chosen from the menu goes on while you stand still.</summary>
        void BuildStep(SimRun run, ReplayData data, float dt)
        {
            if (!buildAuto) return;
            ref var k = ref run.k;
            float t = building == Build.Nest ? gatherT : building == Build.Hearth ? hearthT : building == Build.Larder ? larderT : campT;
            if (t < 0f) { buildAuto = false; return; }
            if (k.last_spd[slot] > 0.05)
            {
                notice = $"You moved off: the {BuildNames[(int)building].ToLower()} wasn't built";
                StopBuild();
                return;
            }
            t += dt;
            if (t < HomeHoldSecs)
            {
                if (building == Build.Nest) gatherT = t; else if (building == Build.Hearth) hearthT = t; else if (building == Build.Larder) larderT = t; else campT = t;
                return;
            }
            var b = building;
            StopBuild();
            if (b == Build.Nest) Rally(run, data, true);
            else if (b == Build.Hearth) { bool moved = hearthOn; BuildHearth(run); if (moved) notice = hearthLit ? "Your hearth is here now, and lit" : "Your hearth is here now: bring a burning stick to light it"; }
            else if (b == Build.Larder) BuildLarder(run);
            else if (b == Build.Torch) BuildTorch(run);
            else if (b == Build.Outpost) BuildOutpost(run);
            else BuildCamp(run, (int)b - CampFirst);
        }

        void StopBuild() { gatherT = -1f; hearthT = -1f; larderT = -1f; campT = -1f; buildAuto = false; }
        bool Building => gatherT >= 0f || hearthT >= 0f || larderT >= 0f || campT >= 0f;

        void BuildLarder(SimRun run)
        {
            ref var k = ref run.k;
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            bool moved = larderOn;
            larderOn = true; larderAt = larderGatherAt; larderMadeAt = Time.realtimeSinceStartup;
            k.larderOn = true; k.larderX = px; k.larderY = py; k.larderZ = pz;
            notice = moved ? "Your larder is here now: your kind will bring food to it"
                           : "A larder by your home: your kind brings food here, and it keeps 4x longer";
        }

        static readonly string[] CampMade = {
            "A windbreak: the cold costs less round it",
            "A drying rack: carcasses brought near it dry into meat that keeps",
            "A grove: the fruit plants round it fruit twice as fast",
            "A pen: plant eaters that wander in stay in",
            "A fish weir: its trap fills with fish while it stands in the water",
            "A workshop: stone tools, so you and your tribe hit harder",
            "A marker: your land. Raiders think twice",
            "A granary: food stored near it keeps 10x longer" };

        void BuildCamp(SimRun run, int c)
        {
            ref var k = ref run.k;
            double px = k.pos[slot * 3], py = k.pos[slot * 3 + 1], pz = k.pos[slot * 3 + 2];
            bool moved = campOn[c];
            campOn[c] = true; campAt[c] = campGatherAt; campMadeAt[c] = Time.realtimeSinceStartup;
            k.campAt[c * 3] = px; k.campAt[c * 3 + 1] = py; k.campAt[c * 3 + 2] = pz;
            k.campMask |= 1 << c;
            int gi = slot * SimKernel.NG;
            k.campColR = k.genes[gi + 12]; k.campColG = k.genes[gi + 13]; k.campColB = k.genes[gi + 14];
            notice = moved ? $"Your {BuildNames[c + CampFirst].ToLower()} is here now" : CampMade[c];
        }

        void BuildTorch(SimRun run)
        {
            ref var k = ref run.k;
            if (torches.Count >= MaxTorches) return;
            int q = torches.Count;
            BuildTorchAt(run, campGatherAt);
            k.campPts[SimKernel.TORCH_AT + q * 3] = k.pos[slot * 3]; k.campPts[SimKernel.TORCH_AT + q * 3 + 1] = k.pos[slot * 3 + 1]; k.campPts[SimKernel.TORCH_AT + q * 3 + 2] = k.pos[slot * 3 + 2];
            notice = q == 0 ? "A torch: light at night. Hunters keep away from it, and your land reaches it" : $"Torch {q + 1} of {MaxTorches}";
        }

        /// <summary>A torch at p (Unity space): drawn there, and in the sim.</summary>
        void BuildTorchAt(SimRun run, Vector3 p, int colour = -1)
        {
            ref var k = ref run.k;
            if (torches.Count >= MaxTorches) return;
            int q = torches.Count;
            torches.Add(p); torchMadeAt.Add(Time.realtimeSinceStartup); torchColor.Add(colour < 0 ? torchColorPick : colour);
            var sp = EvoPlanet.ToSim(p);
            k.campPts[SimKernel.TORCH_AT + q * 3] = sp.x; k.campPts[SimKernel.TORCH_AT + q * 3 + 1] = sp.y; k.campPts[SimKernel.TORCH_AT + q * 3 + 2] = sp.z;
            k.torchN = torches.Count;
        }

        /// <summary>Torches left out of reach of a moved home go out (the rest are kept, in order).</summary>
        void TorchesFollowHome(SimRun run, Vector3 homeU)
        {
            ref var k = ref run.k;
            for (int q = torches.Count - 1; q >= 0; q--)
                if ((torches[q] - homeU).magnitude > TorchRange + 2f) { torches.RemoveAt(q); torchMadeAt.RemoveAt(q); if (q < torchColor.Count) torchColor.RemoveAt(q); }
            for (int q = 0; q < torches.Count; q++)
            {
                var sp = EvoPlanet.ToSim(torches[q]);
                k.campPts[SimKernel.TORCH_AT + q * 3] = sp.x; k.campPts[SimKernel.TORCH_AT + q * 3 + 1] = sp.y; k.campPts[SimKernel.TORCH_AT + q * 3 + 2] = sp.z;
            }
            k.torchN = torches.Count;
        }

        /// <summary>The home moved (Rally): a larder left far behind is abandoned.</summary>
        void LarderFollowsHome(SimRun run, Vector3 homeU)
        {
            if (!larderOn || (larderAt - homeU).magnitude <= HearthRange) return;
            larderOn = false; run.k.larderOn = false;
        }

        /// <summary>The home moved (Rally): camp buildings left out of their reach of it are abandoned.</summary>
        void CampFollowsHome(SimRun run, Vector3 homeU)
        {
            for (int c = 0; c < SimKernel.NCAMP; c++)
            {
                if (!campOn[c] || (campAt[c] - homeU).magnitude <= (c == SimKernel.CAMP_WEIR ? WeirReach + OutpostMax : CampMax[c]) + 2f) continue;
                campOn[c] = false; run.k.campMask &= ~(1 << c);
            }
            WallsFollowHome(run);
            TorchesFollowHome(run, homeU);
            HutsFollowHome(run, homeU);
        }
    }
}
