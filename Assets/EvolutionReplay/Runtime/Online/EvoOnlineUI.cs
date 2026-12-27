using System;
using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay.Online
{
    /// <summary>What the library is opened for: the main menu's starting species, loading into the den studio's design,
    /// spawning a population into the world, or just looking after your animals.</summary>
    public enum LibraryMode { Manage, Choose, Load, Spawn }

    /// <summary>The online dialogs, drawn over everything (IMGUI, EvoUI's paper look): the account (sign in, create an
    /// account, sign out), saving an animal (name, description, publish), the creature library (built-in, your animals,
    /// the marketplace) and how many to spawn. Each is a GUI.ModalWindow: nothing behind it takes a click while it's up,
    /// and Open tells the director to keep game keys and the camera out of it too. Esc closes (or goes back), Enter
    /// submits, Tab moves between fields. Scaled up with the screen past 1080 lines.</summary>
    public sealed partial class EvoOnlineUI
    {
        public readonly CreatureLibrary lib = new CreatureLibrary();
        public readonly CreaturePortraits portraits = new CreaturePortraits();

        /// <summary>Once a frame from Update (outside OnGUI: the pictures are drawn into textures).</summary>
        public void Tick() => portraits.Tick();
        public void Dispose() => portraits.Dispose();
        enum Mode { None, Account, Save, Library, Spawn, Together, Worlds }
        Mode mode, accountBack;
        public bool Open => mode != Mode.None;

        /// <summary>Messages for the player (the director shows them as banners; on the menu, the dialog's own toast).</summary>
        public Action<string> notify;
        public Action<CreatureRecord> onChoose, onLoad;
        public Action<CreatureRecord, int> onSpawn;
        public CreatureRecord chosen;                    // the menu's current pick (marked in the list)
        public string spawnWhere = "near the camera";

        // account
        bool signUp, confirmSent, busy;
        string email = "", pw = "", pw2 = "", accErr;
        // profile (signed in)
        string profName = "", profErr;
        bool profPrompt;                                   // just signed in without a display name: ask for one
        // waiting for the email confirmation: the code from the email, or the link clicked (then signing in works: tried
        // quietly every few seconds with the password just typed, kept in memory only while this screen is up)
        string code = "", codeErr, codeNote, waitPw;
        float nextTry, resendAt;
        bool trying;
        // save
        string saveSub, saveName = "", saveDesc = "", saveErr;
        bool savePublish;
        Func<CreatureRecord> saveBuild;
        // library
        LibraryMode libMode;
        int tab;                                          // 0 built-in, 1 yours, 2 marketplace
        Vector2 scroll;
        string search = "", libErr;
        CreatureRecord confirmDelete; float confirmUntil;
        readonly HashSet<CreatureRecord> rowBusy = new HashSet<CreatureRecord>();
        // spawn
        CreatureRecord spawnRec;
        int spawnCount = 8;
        static readonly int[] SpawnCounts = { 4, 8, 16, 32 };
        // drawing
        Rect win;
        string pendingFocus;
        bool submit;
        string toast; float toastUntil;
        GUIStyle sLabel, sError, sNote, sTitle, sClose, sRowName, sRowDesc, sTileNameSmall, sMenuItem, sMenuItemDanger, sMenuItemLight;

        const int WinId = 0x6A1A9;
        static float Scale => Mathf.Clamp(Screen.height / 1080f, 1f, 2f);

        // ------------------------------------------------------------ opening
        public void OpenAccount(bool returnToCurrent = false)
        {
            accountBack = returnToCurrent ? mode : Mode.None;
            mode = Mode.Account; accErr = null; pw = pw2 = "";
            if (waitPw == null || GalapagosAuth.SignedIn) confirmSent = false;   // (still waiting on the email: back to that screen)
            profName = GalapagosAuth.DisplayName ?? ""; profErr = null; profPrompt = false;
            pendingFocus = GalapagosAuth.SignedIn ? (profName.Length == 0 ? "profName" : null) : email.Length == 0 ? "email" : "pw";
            if (GalapagosAuth.SignedIn) RefreshProfile();
        }

        /// <summary>The save dialog. build makes the record (its body and brain) when Save is pressed.</summary>
        public void OpenSave(string what, string defaultName, Func<CreatureRecord> build)
        {
            mode = Mode.Save; saveSub = what; saveName = defaultName ?? ""; saveDesc = ""; saveErr = null; savePublish = false;
            saveBuild = build; busy = false; pendingFocus = "saveName";
        }

        public void OpenLibrary(LibraryMode m, int startTab = -1)
        {
            libMode = m; mode = Mode.Library; libErr = null; scroll = Vector2.zero; confirmDelete = null; menuFor = null;
            tab = startTab >= 0 ? startTab : m == LibraryMode.Choose ? 0 : 1;
            lib.ReloadMine();
        }

        public void Close() { mode = Mode.None; busy = false; GUI.FocusControl(null); }

        public void Toast(string msg) { toast = msg; toastUntil = Time.realtimeSinceStartup + 3.5f; }
        void Say(string msg) { if (notify != null) notify(msg); else Toast(msg); }

        // ------------------------------------------------------------ drawing (call last in OnGUI)
        public void Draw()
        {
            EvoUI.Init(); Styles();
            float s = Scale;
            var keep = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float W = Screen.width / s, H = Screen.height / s;
            if (toast != null && Time.realtimeSinceStartup < toastUntil)
            {
                var sz = EvoUI.heading.CalcSize(new GUIContent(toast));
                float a = Mathf.Clamp01((toastUntil - Time.realtimeSinceStartup) / 0.4f);
                EvoUI.Toast(new Rect((W - sz.x - 44f) / 2, 26f, sz.x + 44f, 40f), toast, a);
            }
            if (Open)
            {
                if (Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(0.02f, 0.03f, 0.05f, 0.55f), 0f, 0f);
                var size = mode switch
                {
                    Mode.Account => new Vector2(450f, GalapagosAuth.SignedIn ? 388f : confirmSent ? 420f : signUp ? 452f : 392f),
                    Mode.Save => new Vector2(480f, 452f),
                    Mode.Spawn => new Vector2(430f, 250f),
                    Mode.Together => new Vector2(430f, 400f),
                    Mode.Worlds => new Vector2(620f, Mathf.Min(560f, H - 48f)),
                    _ => new Vector2(Mathf.Min(980f, W - 48f), Mathf.Min(720f, H - 48f)),
                };
                win = new Rect(Mathf.Round((W - size.x) / 2), Mathf.Round((H - size.y) / 2), size.x, size.y);
                EvoUI.Shadow(win, 18f, 2f);
                GUI.ModalWindow(WinId, win, Window, GUIContent.none, GUIStyle.none);
            }
            GUI.matrix = keep;
        }

        void Window(int id)
        {
            var r = new Rect(0, 0, win.width, win.height);
            EvoUI.Round(r, EvoUI.Paper, 18f);
            EvoUI.Round(r, EvoUI.Hairline, 18f, 1f);
            Keys();
            switch (mode)
            {
                case Mode.Account: AccountWin(r); break;
                case Mode.Save: SaveWin(r); break;
                case Mode.Library: LibraryWin(r); break;
                case Mode.Spawn: SpawnWin(r); break;
                case Mode.Together: TogetherWin(r); break;
                case Mode.Worlds: WorldsWin(r); break;
            }
            submit = false;
            if (pendingFocus != null && Event.current.type == EventType.Repaint) { GUI.FocusControl(pendingFocus); pendingFocus = null; }
        }

        /// <summary>Esc closes (back to where the account was opened from), Enter submits (not in the description: a new
        /// line there), Tab goes to the next field.</summary>
        void Keys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown) return;
            string f = GUI.GetNameOfFocusedControl();
            if (e.keyCode == KeyCode.Escape && mode == Mode.Library && menuFor != null) { e.Use(); menuFor = null; return; }
            if (e.keyCode == KeyCode.Escape) { e.Use(); if (mode == Mode.Account && accountBack != Mode.None) mode = accountBack; else if (mode == Mode.Spawn) mode = Mode.Library; else if (!busy) Close(); return; }
            if (e.keyCode == KeyCode.Tab || e.character == '\t')
            {
                e.Use();
                if (e.keyCode != KeyCode.Tab) return;
                string[] order = mode == Mode.Account ? (GalapagosAuth.SignedIn ? new[] { "profName" } : confirmSent ? new[] { "code" } : signUp ? new[] { "email", "pw", "pw2" } : new[] { "email", "pw" })
                               : mode == Mode.Together ? new[] { "netName", "netCode" }
                               : mode == Mode.Worlds ? new[] { "worldName" } : mode == Mode.Save ? new[] { "saveName", "saveDesc" } : new[] { "search" };
                int i = Array.IndexOf(order, f);
                bool back = e.shift;
                pendingFocus = order[((i < 0 ? -1 : i) + (back ? order.Length - 1 : 1) + order.Length) % order.Length];
                return;
            }
            if ((e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && f != "saveDesc") { submit = true; e.Use(); }
            else if (e.character == '\n' && f != "saveDesc") e.Use();
        }

        // ------------------------------------------------------------ account
        void AccountWin(Rect r)
        {
            float x = 32f, w = r.width - 64f, y = 26f;
            CloseButton(r, () => { if (accountBack != Mode.None) mode = accountBack; else Close(); });
            if (GalapagosAuth.SignedIn) { ProfileView(r, x, w, y); return; }
            if (confirmSent) { ConfirmView(r, x, w, y); return; }
            GUI.Label(new Rect(x, y, w, 30f), signUp ? "Create an account" : "Sign in", sTitle); y += 38f;
            GUI.Label(new Rect(x, y, w, 36f), "Back up your animals and publish them to the marketplace.", sNote); y += 44f;
            GUI.Label(new Rect(x, y, w, 18f), "EMAIL", sLabel); y += 20f;
            email = Field("email", new Rect(x, y, w, 40f), email, 254, false, "you@example.com"); y += 52f;
            GUI.Label(new Rect(x, y, w, 18f), "PASSWORD", sLabel); y += 20f;
            pw = Field("pw", new Rect(x, y, w, 40f), pw, 72, true, signUp ? "at least 6 characters" : ""); y += 52f;
            if (signUp)
            {
                GUI.Label(new Rect(x, y, w, 18f), "CONFIRM PASSWORD", sLabel); y += 20f;
                pw2 = Field("pw2", new Rect(x, y, w, 40f), pw2, 72, true); y += 52f;
            }
            if (accErr != null) GUI.Label(new Rect(x, y - 6f, w, 20f), accErr, sError);
            y += 18f;
            GUI.enabled = !busy;
            if (EvoUI.Button(new Rect(x, y, w, 42f), busy ? (signUp ? "Creating account…" : "Signing in…") : signUp ? "Create account" : "Sign in", EvoUI.Teal) || (submit && !busy)) SubmitAccount();
            y += 54f;
            string other = signUp ? "Already have an account? Sign in" : "New here? Create an account";
            if (LinkButton(new Rect(x, y, w, 22f), other)) { signUp = !signUp; accErr = null; pw2 = ""; }
            GUI.enabled = true;
        }

        /// <summary>Signed in: your profile. The display name is what other players see on the animals you publish; it's
        /// checked here as typed (3 to 32 letters, digits, _ . -) and by the server (taken?) on Save.</summary>
        void ProfileView(Rect r, float x, float w, float y)
        {
            string current = GalapagosAuth.DisplayName;
            GUI.Label(new Rect(x, y, w, 30f), "Your profile", sTitle); y += 46f;
            // who: a disc with your initial, your name and email
            var d = new Rect(x, y, 52f, 52f);
            EvoUI.Round(d, current != null ? EvoUI.Teal : EvoUI.Wash, 26f);
            GUI.Label(d, current != null ? char.ToUpperInvariant(current[0]).ToString() : "?", new GUIStyle(sTitle) { alignment = TextAnchor.MiddleCenter, normal = { textColor = current != null ? EvoUI.Paper : EvoUI.Muted } });
            GUI.Label(new Rect(d.xMax + 14f, y + 4f, w - 66f, 24f), current ?? "No display name yet", current != null ? EvoUI.heading : new GUIStyle(EvoUI.heading) { normal = { textColor = EvoUI.Muted } });
            GUI.Label(new Rect(d.xMax + 14f, y + 28f, w - 66f, 20f), GalapagosAuth.Email, EvoUI.small);
            y += 72f;
            GUI.Label(new Rect(x, y, w, 18f), "DISPLAY NAME", sLabel); y += 20f;
            profName = Field("profName", new Rect(x, y, w, 40f), profName, GalapagosAuth.NameMax, false, "e.g. darwin_fan");
            y += 46f;
            string typed = profName.Trim();
            string bad = typed.Length > 0 ? GalapagosAuth.CheckName(typed) : null;
            string hint = profErr ?? bad ?? (profPrompt ? "Choose the name other players see on the animals you publish."
                                                        : "Shown on the animals you publish. 3–32 letters, digits, _ . or -");
            GUI.Label(new Rect(x, y, w, 36f), hint, profErr != null || bad != null ? sError : new GUIStyle(EvoUI.small) { wordWrap = true });
            float by = r.height - 66f;
            GUI.enabled = !busy;
            if (EvoUI.Button(new Rect(x, by, 116f, 38f), "Sign out", EvoUI.Wash)) { GalapagosAuth.SignOut(); Say("Signed out"); profName = ""; }
            bool changed = typed.Length > 0 && !string.Equals(typed, current ?? "", StringComparison.Ordinal);
            if (changed)
            {
                GUI.enabled = !busy && bad == null;
                if (EvoUI.Button(new Rect(x + w - 130f, by, 130f, 38f), busy ? "Saving…" : "Save name", EvoUI.Teal) || (submit && !busy && bad == null)) SubmitProfile(typed);
            }
            else if (EvoUI.Button(new Rect(x + w - 130f, by, 130f, 38f), "Done", EvoUI.Ink) || submit) { if (accountBack != Mode.None) mode = accountBack; else Close(); }
            GUI.enabled = true;
        }

        /// <summary>Waiting for the new account's email confirmation: type the code from the email, or click its link and
        /// come back (signed in by itself: the sign-in is retried quietly while this is up).</summary>
        void ConfirmView(Rect r, float x, float w, float y)
        {
            float now = Time.realtimeSinceStartup;
            if (!busy && !trying && waitPw != null && now >= nextTry) TrySignInQuietly();
            GUI.Label(new Rect(x, y, w, 30f), "Check your inbox", sTitle); y += 42f;
            GUI.Label(new Rect(x, y, w, 44f), $"We sent a confirmation email to {email.Trim()}. Enter the code from it below.", sNote); y += 56f;
            GUI.Label(new Rect(x, y, w, 18f), "CONFIRMATION CODE", sLabel); y += 20f;
            string typed = Field("code", new Rect(x, y, w, 40f), code, 10, false, "123456");
            code = new string(Array.FindAll(typed.ToCharArray(), char.IsDigit));
            y += 46f;
            GUI.Label(new Rect(x, y, w, 36f), codeErr ?? "Clicked the link in the email instead? Just come back here: you'll be signed in automatically.",
                      codeErr != null ? sError : new GUIStyle(EvoUI.small) { wordWrap = true });
            y += 44f;
            GUI.enabled = !busy && code.Length >= 6;
            if (EvoUI.Button(new Rect(x, y, w, 42f), busy ? "Confirming…" : "Confirm and sign in", EvoUI.Teal) || (submit && !busy && code.Length >= 6)) SubmitCode();
            GUI.enabled = !busy;
            y += 54f;
            float wait = resendAt - now;
            if (wait > 0f) GUI.Label(new Rect(x, y, w * 0.5f, 22f), codeNote ?? $"Send again in {Mathf.CeilToInt(wait)}s", EvoUI.small);
            else if (LinkButton(new Rect(x, y, w * 0.5f, 22f), "Send the email again", TextAnchor.MiddleLeft)) Resend();
            if (LinkButton(new Rect(x + w * 0.5f, y, w * 0.5f, 22f), "Back to sign in", TextAnchor.MiddleRight)) { pw = waitPw ?? ""; LeaveConfirm(); signUp = false; pendingFocus = "pw"; }
            GUI.enabled = true;
        }

        void EnterConfirm()
        {
            confirmSent = true; code = ""; codeErr = null; codeNote = null; waitPw = pw;
            nextTry = Time.realtimeSinceStartup + 10f; resendAt = Time.realtimeSinceStartup + 60f;
            pendingFocus = "code";
        }

        void LeaveConfirm() { confirmSent = false; waitPw = null; code = ""; codeErr = null; }

        async void SubmitCode()
        {
            if (busy) return;
            busy = true; codeErr = null;
            string err = await GalapagosAuth.VerifySignup(email, code);
            busy = false;
            if (err != null && !GalapagosAuth.SignedIn) { codeErr = err; pendingFocus = "code"; return; }
            await SignedInFromConfirm();
        }

        async void TrySignInQuietly()
        {
            trying = true;
            string pwNow = waitPw;
            string err = await GalapagosAuth.SignIn(email, pwNow);
            trying = false;
            nextTry = Time.realtimeSinceStartup + 10f;              // (under Supabase's sign-in rate limit)
            if (err == null && confirmSent) await SignedInFromConfirm();
            else if (err != null && !err.Contains("confirm")) nextTry = Time.realtimeSinceStartup + 20f;   // offline or rate-limited: back off
        }

        async System.Threading.Tasks.Task SignedInFromConfirm()
        {
            LeaveConfirm(); signUp = false; pw = pw2 = "";
            Say("Email confirmed: you're signed in");
            await GalapagosAuth.FetchProfile();
            if (mode != Mode.Account) return;
            if (GalapagosAuth.DisplayName == null) { profName = ""; profErr = null; profPrompt = true; pendingFocus = "profName"; return; }
            if (accountBack != Mode.None) mode = accountBack; else Close();
        }

        async void Resend()
        {
            resendAt = Time.realtimeSinceStartup + 60f; codeNote = "Sending…";
            string err = await GalapagosAuth.ResendSignup(email);
            codeNote = null;
            if (err != null) codeErr = err; else { codeErr = null; Say("Sent: check your inbox"); }
        }

        async void RefreshProfile()
        {
            string before = GalapagosAuth.DisplayName;
            await GalapagosAuth.FetchProfile();
            // the server knew a name this computer didn't: show it, unless the player has started typing
            if (mode == Mode.Account && GalapagosAuth.DisplayName != before && (profName.Trim().Length == 0 || profName.Trim() == (before ?? "")))
                profName = GalapagosAuth.DisplayName ?? "";
        }

        async void SubmitProfile(string name)
        {
            if (busy) return;
            busy = true; profErr = null;
            string err = await GalapagosAuth.SetDisplayName(name);
            busy = false;
            if (err != null) { profErr = err; pendingFocus = "profName"; return; }
            profPrompt = false;
            Say($"You're {name} now");
            if (mode == Mode.Account) { if (accountBack != Mode.None) mode = accountBack; else Close(); }
        }

        /// <summary>Why an email address can't be right (null: it looks fine), saying what's wrong (a comma for a dot, a space).</summary>
        static string CheckEmail(string em)
        {
            if (em.Length == 0) return "Enter your email address.";
            if (em.Contains(",")) return "Email addresses can't contain a comma: did you mean a dot?";
            if (em.IndexOf(' ') >= 0) return "Email addresses can't contain spaces.";
            int at = em.IndexOf('@');
            if (at < 1 || at != em.LastIndexOf('@')) return "An email address needs one @, like name@example.com.";
            string domain = em.Substring(at + 1);
            if (domain.IndexOf('.') <= 0 || domain.EndsWith(".") || domain.Contains("..") || em.StartsWith(".") || em.Substring(0, at).EndsWith("."))
                return "That doesn't look like an email address (name@example.com).";
            foreach (char c in em) if (c < 33 || c > 126 || "()<>[]\\;:\"".IndexOf(c) >= 0) return $"Email addresses can't contain \"{c}\".";
            return null;
        }

        async void SubmitAccount()
        {
            string em = email.Trim();
            string bad = CheckEmail(em);
            if (bad != null) { accErr = bad; pendingFocus = "email"; return; }
            if (pw.Length < 6) { accErr = "Password must be at least 6 characters."; pendingFocus = "pw"; return; }
            if (signUp && pw != pw2) { accErr = "The passwords don't match."; pendingFocus = "pw2"; return; }
            busy = true; accErr = null;
            if (signUp)
            {
                var (err, confirm) = await GalapagosAuth.SignUp(em, pw);
                busy = false;
                if (err != null) { accErr = err; return; }
                if (confirm) { EnterConfirm(); pw = pw2 = ""; return; }
                Say("Account created: you're signed in");
            }
            else
            {
                string err = await GalapagosAuth.SignIn(em, pw);
                busy = false;
                if (err != null) { accErr = err; return; }
                Say("Signed in as " + GalapagosAuth.Who);
            }
            pw = pw2 = "";
            await GalapagosAuth.FetchProfile();
            if (mode != Mode.Account) return;
            if (GalapagosAuth.SignedIn && GalapagosAuth.DisplayName == null)
            {   // no display name yet: stay, on the profile, and ask for one (Done or Esc skips it)
                profName = ""; profErr = null; profPrompt = true; pendingFocus = "profName";
                return;
            }
            if (accountBack != Mode.None) mode = accountBack; else Close();
        }

        // ------------------------------------------------------------ save
        void SaveWin(Rect r)
        {
            float x = 32f, w = r.width - 64f, y = 26f;
            CloseButton(r, () => { if (!busy) Close(); });
            GUI.Label(new Rect(x, y, w, 30f), "Save animal", sTitle); y += 34f;
            GUI.Label(new Rect(x, y, w, 20f), saveSub, EvoUI.small); y += 34f;
            GUI.Label(new Rect(x, y, w, 18f), "NAME", sLabel); y += 20f;
            saveName = Field("saveName", new Rect(x, y, w, 40f), saveName, 80, false, "a name for it"); y += 52f;
            GUI.Label(new Rect(x, y, w, 18f), "DESCRIPTION (OPTIONAL)", sLabel); y += 20f;
            saveDesc = Area("saveDesc", new Rect(x, y, w, 84f), saveDesc, 2000, "what makes it special?"); y += 98f;
            bool signedIn = GalapagosAuth.SignedIn;
            GUI.enabled = signedIn && !busy;
            savePublish = Toggle(new Rect(x, y, w, 26f), "Publish to the marketplace", savePublish && signedIn);
            GUI.enabled = !busy;
            y += 30f;
            if (!signedIn)
            {
                GUI.Label(new Rect(x + 36f, y, 170f, 18f), "Publishing needs an account.", EvoUI.small);
                if (LinkButton(new Rect(x + 206f, y, 60f, 18f), "Sign in", TextAnchor.MiddleLeft)) OpenAccount(true);
            }
            else GUI.Label(new Rect(x + 36f, y, w - 36f, 18f), savePublish ? "Everyone can find it and use it." : "Private: only you can see it.", EvoUI.small);
            y += 30f;
            if (saveErr != null) GUI.Label(new Rect(x, y - 4f, w, 20f), saveErr, sError);
            float by = r.height - 66f;
            GUI.Label(new Rect(x, by, w - 250f, 38f), signedIn ? "Saved here and to your account." : "Saved on this computer.", EvoUI.small);
            if (EvoUI.Button(new Rect(x + w - 236f, by, 110f, 38f), "Cancel", EvoUI.Wash)) Close();
            if (EvoUI.Button(new Rect(x + w - 116f, by, 116f, 38f), busy ? "Saving…" : "Save", EvoUI.Teal) || (submit && !busy)) SubmitSave();
            GUI.enabled = true;
        }

        async void SubmitSave()
        {
            if (busy) return;
            string n = saveName.Trim();
            if (n.Length == 0) { saveErr = "Give it a name."; pendingFocus = "saveName"; return; }
            CreatureRecord rec;
            try { rec = saveBuild?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); rec = null; }
            if (rec == null || rec.body == null) { saveErr = "That animal isn't alive any more."; return; }
            rec.name = n; rec.description = saveDesc.Trim();
            busy = true; saveErr = null;
            bool pub = savePublish && GalapagosAuth.SignedIn;
            string err = await lib.Save(rec, pub);
            busy = false;
            if (err != null && rec.localId == null) { saveErr = err; return; }
            Close();
            Say(err ?? (pub ? $"Saved and published \"{n}\"" : $"Saved \"{n}\""));
        }

        // ------------------------------------------------------------ library
        void LibraryWin(Rect r)
        {
            float x = 28f, w = r.width - 56f, y = 22f;
            CloseButton(r, Close);
            string title = libMode switch
            {
                LibraryMode.Choose => "Choose your starting species", LibraryMode.Load => "Load an animal into your design",
                LibraryMode.Spawn => "Spawn a population", _ => "Your animals",
            };
            GUI.Label(new Rect(x, y, w - 220f, 30f), title, sTitle);
            // the account, top right (beside the close button)
            string acc = GalapagosAuth.SignedIn ? GalapagosAuth.Who : "Sign in";
            float aw = Mathf.Min(220f, EvoUI.ChipWidth(acc, 28f));
            if (EvoUI.Chip(new Rect(r.width - 64f - aw, 24f, aw, 28f), acc, false)) OpenAccount(true);      // (a chip clicked returns !on)
            y += 36f;
            string sub = libMode switch
            {
                LibraryMode.Choose => "Your species takes the place of one of the world's founding herds, and you hatch as one of them.",
                LibraryMode.Load => "Its limbs and features become your draft. Closing the studio pays for what your limbs can afford.",
                LibraryMode.Spawn => "A herd of them is released as grown adults, a new founding line.",
                _ => "Saved animals live on this computer; signed in, they're backed up to your account.",
            };
            GUI.Label(new Rect(x, y, w, 20f), sub, EvoUI.small); y += 30f;
            // tabs
            string[] tabs = { "Built-in", $"Your animals{(lib.mine.Count > 0 ? $"  {lib.mine.Count}" : "")}", "Marketplace" };
            float tx = x;
            for (int t = 0; t < tabs.Length; t++)
            {
                float tw = EvoUI.ChipWidth(tabs[t], 32f) + 8f;
                if (EvoUI.Chip(new Rect(tx, y, tw, 32f), tabs[t], tab == t) && tab != t) { tab = t; scroll = Vector2.zero; confirmDelete = null; libErr = null; menuFor = null; }
                tx += tw + 8f;
            }
            SizeToggle(new Rect(x + w - 92f, y, 92f, 32f));
            y += 46f;
            if (tab == 2 && !lib.marketLoaded && !lib.marketLoading) lib.Browse(search, 1);
            // above the list: the account banner (yours) or the search (marketplace)
            if (tab == 1 && !GalapagosAuth.SignedIn)
            {
                var b = new Rect(x, y, w, 40f);
                EvoUI.Round(b, new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.12f), 12f);
                GUI.Label(new Rect(x + 14f, y, w - 140f, 40f), "Saved on this computer only. Sign in to back them up and publish them.", EvoUI.body);
                if (EvoUI.Button(new Rect(x + w - 108f, y + 6f, 96f, 28f), "Sign in", EvoUI.Teal, EvoUI.centreSmallLight)) OpenAccount(true);
                y += 52f;
            }
            else if (tab == 2)
            {
                search = Field("search", new Rect(x, y, w - 112f, 36f), search, 80, false, "search by name");
                if (EvoUI.Button(new Rect(x + w - 100f, y, 100f, 36f), "Search", EvoUI.Ink) || (submit && GUI.GetNameOfFocusedControl() == "search")) lib.Browse(search, 1);
                y += 48f;
            }
            float footer = tab == 2 ? 46f : 18f;
            var list = new Rect(x, y, w, r.height - y - footer);
            ListArea(list);
            if (tab == 2)
            {
                float py = r.height - 40f;
                GUI.enabled = !lib.marketLoading && lib.marketPage > 1;
                if (EvoUI.Button(new Rect(r.width * 0.5f - 130f, py, 36f, 30f), "‹", EvoUI.Wash)) lib.Browse(lib.marketQuery, lib.marketPage - 1);
                GUI.enabled = !lib.marketLoading && lib.marketPage < lib.MarketPages;
                if (EvoUI.Button(new Rect(r.width * 0.5f + 94f, py, 36f, 30f), "›", EvoUI.Wash)) lib.Browse(lib.marketQuery, lib.marketPage + 1);
                GUI.enabled = true;
                GUI.Label(new Rect(r.width * 0.5f - 90f, py, 180f, 30f), $"Page {lib.marketPage} of {lib.MarketPages}  ·  {lib.marketTotal} creature{(lib.marketTotal == 1 ? "" : "s")}", EvoUI.centreSmall);
            }
        }

        List<CreatureRecord> Rows()
        {
            if (tab == 0) return libMode == LibraryMode.Choose ? lib.builtIns : lib.builtIns.FindAll(b => !b.anyOfKind.HasValue);
            return tab == 1 ? lib.mine : lib.market;
        }

        // ---- the grid
        /// <summary>Tiles across: 3 (large pictures) or 5 (more at once). Kept between runs.</summary>
        int Cols
        {
            get { if (cols == 0) cols = PlayerPrefs.GetInt("EvoLibraryCols", 3) == 5 ? 5 : 3; return cols; }
            set { cols = value; PlayerPrefs.SetInt("EvoLibraryCols", value); }
        }
        int cols;
        CreatureRecord menuFor; Rect menuRect;           // a tile's actions menu (Upload, Publish, Delete), in the grid's coordinates
        const float TileGap = 12f;

        /// <summary>The 3 / 5 toggle: two small chips drawn as grids of tiles.</summary>
        void SizeToggle(Rect r)
        {
            for (int k = 0; k < 2; k++)
            {
                int n = k == 0 ? 3 : 5;
                var c = new Rect(r.x + k * (r.width * 0.5f + 2f), r.y, r.width * 0.5f - 2f, r.height);
                bool on = Cols == n;
                if (EvoUI.Chip(c, "", on) && !on) { Cols = n; menuFor = null; }
                // the icon: n columns of two little squares
                float cell = n == 3 ? 5f : 3.4f, gap = n == 3 ? 2f : 1.6f;
                float iw = n * cell + (n - 1) * gap, ih = 2 * cell + gap;
                var col = on ? EvoUI.Paper : EvoUI.InkSoft;
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < 2; j++)
                        EvoUI.Round(new Rect(c.center.x - iw * 0.5f + i * (cell + gap), c.center.y - ih * 0.5f + j * (cell + gap), cell, cell), col, 1f);
                var tip = new GUIContent("", n == 3 ? "Large tiles (3 across)" : "Small tiles (5 across)");
                GUI.Label(c, tip, GUIStyle.none);
            }
        }

        void ListArea(Rect area)
        {
            var rows = Rows();
            string status = null;
            if (tab == 1 && lib.mineLoading && rows.Count == 0) status = "Loading your animals…";
            else if (tab == 2 && lib.marketLoading) status = "Loading the marketplace…";
            else if (tab == 2 && lib.marketError != null) status = lib.marketError;
            else if (tab == 1 && lib.mineError != null && rows.Count == 0) status = lib.mineError;
            else if (rows.Count == 0)
                status = tab == 1 ? "No saved animals yet. Save one in the den studio (K), from the pause menu, or by following an animal and pressing Save."
                       : string.IsNullOrWhiteSpace(lib.marketQuery) ? "Nothing has been published yet. Be the first: save an animal and publish it."
                       : $"Nothing matches \"{lib.marketQuery}\".";
            if (status != null)
            {
                menuFor = null;
                GUI.Label(new Rect(area.x + 40f, area.y + 40f, area.width - 80f, 60f), status, new GUIStyle(sNote) { alignment = TextAnchor.UpperCenter });
                if ((tab == 2 && lib.marketError != null) && EvoUI.Button(new Rect(area.center.x - 50f, area.y + 104f, 100f, 32f), "Retry", EvoUI.Ink)) lib.Browse(lib.marketQuery, lib.marketPage);
                return;
            }
            if (libErr != null) { GUI.Label(new Rect(area.x, area.y - 2f, area.width, 18f), libErr, sError); area.yMin += 20f; }
            int n = Cols;
            float viewW = area.width - 16f;                                   // room for the scroll bar, always (no reflow when it appears)
            float tileW = Mathf.Floor((viewW - TileGap * (n - 1)) / n);
            float picH = Mathf.Round(tileW * (n == 3 ? 0.72f : 0.8f));
            float tileH = picH + (n == 3 ? 62f : 50f);
            int lines = (rows.Count + n - 1) / n;
            float contentH = lines * tileH + Mathf.Max(0, lines - 1) * TileGap + 4f;
            if (menuFor != null && !rows.Contains(menuFor)) menuFor = null;
            var view = new Rect(0, 0, viewW, Mathf.Max(contentH, menuFor != null ? menuRect.yMax + 4f : 0f));
            scroll = GUI.BeginScrollView(area, scroll, view, false, false, GUIStyle.none, contentH > area.height ? GUI.skin.verticalScrollbar : GUIStyle.none);
            bool changed = MenuInput();
            for (int i = 0; i < rows.Count && !changed; i++)
            {
                var tr = new Rect((i % n) * (tileW + TileGap), (i / n) * (tileH + TileGap), tileW, tileH);
                if (tr.yMax < scroll.y - 2f || tr.y > scroll.y + area.height + 2f) continue;   // off screen
                Tile(tr, picH, rows[i], n == 5);
            }
            if (!changed) MenuDraw();
            GUI.EndScrollView();
        }

        /// <summary>One animal: its picture, name and who made it. Clicking it does what the library is open for (choose,
        /// load, spawn); your own have a ⋯ menu (upload, publish, delete).</summary>
        void Tile(Rect r, float picH, CreatureRecord c, bool small)
        {
            var mp = Event.current.mousePosition;
            bool hover = r.Contains(mp) && menuFor == null;
            bool isChosen = libMode == LibraryMode.Choose && chosen != null && chosen.Same(c);
            bool busyRow = rowBusy.Contains(c);
            EvoUI.Round(r, isChosen ? new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, 0.14f) : hover ? EvoUI.Hover : EvoUI.Wash, 14f);
            if (isChosen) EvoUI.Round(r, EvoUI.Teal, 14f, 2f);
            // the picture
            float pad = small ? 5f : 7f;
            var pic = new Rect(r.x + pad, r.y + pad, r.width - pad * 2f, picH - pad);
            EvoUI.Round(pic, new Color(1f, 1f, 1f, 0.55f), 10f);
            var tex = portraits.Get(c);
            if (tex != null)
            {
                float d = Mathf.Min(pic.width, pic.height);
                if (Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(new Rect(pic.center.x - d * 0.5f, pic.center.y - d * 0.5f, d, d), tex, ScaleMode.ScaleToFit, true);
            }
            else if (CreaturePortraits.Has(c) && !portraits.Failed(c))
            {   // being made: three dots breathing
                float t = Time.realtimeSinceStartup;
                for (int k = 0; k < 3; k++)
                {
                    float a = 0.25f + 0.35f * (0.5f + 0.5f * Mathf.Sin(t * 5f - k * 0.9f));
                    EvoUI.Round(new Rect(pic.center.x - 14f + k * 11f, pic.center.y - 3f, 6f, 6f), new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, a), 3f);
                }
            }
            else
            {   // no one body to draw (the classic "any grazer"), or it couldn't be built: its colour
                float d = Mathf.Min(pic.width, pic.height) * 0.42f;
                EvoUI.Dot(new Rect(pic.center.x - d * 0.5f, pic.center.y - d * 0.5f, d, d), c.Colour);
            }
            // over the picture: where it's kept (yours), busy
            if (c.Mine && !small)
            {
                string t = CreatureLibrary.OnMyAccount(c) ? (c.published ? "Published" : "Private") : c.localId != null ? "This computer" : "Account";
                var col = t == "Published" ? EvoUI.Teal : EvoUI.Muted;
                float tw = EvoUI.ChipWidth(t, 18f);
                EvoUI.Round(new Rect(pic.x + 8f, pic.y + 8f, tw, 20f), new Color(1f, 1f, 1f, 0.85f), 10f);
                EvoUI.Tag(new Rect(pic.x + 8f, pic.y + 8f, tw, 20f), t, col);
            }
            if (busyRow) EvoUI.Round(pic, new Color(1f, 1f, 1f, 0.5f), 10f);
            // the ⋯ menu (yours), top right of the picture
            bool hasMenu = c.Mine;
            var dots = new Rect(pic.xMax - 34f, pic.y + 6f, 28f, 28f);
            if (hasMenu && (hover || menuFor == c || small))
            {
                EvoUI.Round(dots, menuFor == c ? EvoUI.Ink : new Color(1f, 1f, 1f, dots.Contains(mp) ? 0.95f : 0.8f), 14f);
                var dc = menuFor == c ? EvoUI.Paper : EvoUI.Ink;
                for (int k = -1; k <= 1; k++) EvoUI.Round(new Rect(dots.center.x - 2f + k * 6f, dots.center.y - 2f, 4f, 4f), dc, 2f);
                if (!busyRow && GUI.Button(dots, new GUIContent("", "More"), GUIStyle.none))
                {
                    if (menuFor == c) menuFor = null;
                    else { menuFor = c; confirmDelete = null; menuRect = new Rect(dots.xMax - 168f, dots.yMax + 4f, 168f, GalapagosAuth.SignedIn ? 84f : 46f); }
                }
            }
            // what clicking it does
            string primary = libMode switch
            {
                LibraryMode.Choose => isChosen ? "Chosen" : "Choose", LibraryMode.Load => "Load", LibraryMode.Spawn => "Spawn…", _ => null,
            };
            if (primary != null && (hover || isChosen) && !busyRow)
            {
                float bh = small ? 26f : 30f, bw = Mathf.Min(pic.width - 16f, small ? 100f : 120f);
                var b = new Rect(pic.center.x - bw * 0.5f, pic.yMax - bh - 8f, bw, bh);
                if (EvoUI.Button(b, primary, isChosen ? EvoUI.Teal : EvoUI.Ink, small ? EvoUI.centreSmallLight : null) && !isChosen) Primary(c);
            }
            if (busyRow) GUI.Label(pic, "…", EvoUI.centre);
            // the words
            float tx = r.x + pad + 2f, tw2 = r.width - pad * 2f - 4f, ty = pic.yMax + (small ? 6f : 8f);
            EvoUI.Dot(new Rect(tx, ty + (small ? 5f : 6f), 10f, 10f), c.Colour);
            GUI.Label(new Rect(tx + 15f, ty, tw2 - 15f, small ? 20f : 24f), new GUIContent(c.name, c.description), small ? sTileNameSmall : sRowName);
            GUI.Label(new Rect(tx, ty + (small ? 20f : 26f), tw2, 18f), Byline(c), sRowDesc);
            // anywhere else on it: the same as its button
            if (primary != null && !isChosen && !busyRow && menuFor == null && GUI.Button(r, GUIContent.none, GUIStyle.none)) Primary(c);
        }

        /// <summary>Who made it: the founding species, you, or the player who published it.</summary>
        static string Byline(CreatureRecord c)
        {
            if (c.anyOfKind.HasValue) return "Any animal of its kind";
            if (c.founder >= 0) return "Founding species";
            bool me = c.Mine || (c.ownerId != null && c.ownerId == GalapagosAuth.UserId);
            if (me) return GalapagosAuth.DisplayName != null ? "by " + GalapagosAuth.DisplayName + " (you)" : "by you";
            return "by " + (string.IsNullOrEmpty(c.ownerName) ? "a player" : c.ownerName);
        }

        /// <summary>The open ⋯ menu's items, top to bottom.</summary>
        List<string> MenuItems(CreatureRecord c)
        {
            var l = new List<string>();
            if (GalapagosAuth.SignedIn) l.Add(!CreatureLibrary.OnMyAccount(c) ? "Upload to my account" : c.published ? "Unpublish" : "Publish to marketplace");
            bool del = confirmDelete == c && Time.realtimeSinceStartup < confirmUntil;
            l.Add(del ? "Click again to delete" : "Delete");
            return l;
        }

        /// <summary>The menu takes its clicks before the tiles under it (drawn after them, on top). A click outside closes
        /// it. True if the list changed.</summary>
        bool MenuInput()
        {
            if (menuFor == null) return false;
            var e = Event.current;
            if (e.type != EventType.MouseDown) return false;
            if (!menuRect.Contains(e.mousePosition))
            {
                menuFor = null;
                e.Use();                                  // (swallowed: a click on the same ⋯ just closes it, doesn't reopen it)
                return false;
            }
            e.Use();
            var c = menuFor;
            var items = MenuItems(c);
            int i = Mathf.Clamp((int)((e.mousePosition.y - menuRect.y - 4f) / 38f), 0, items.Count - 1);
            string it = items[i];
            if (it == "Delete") { confirmDelete = c; confirmUntil = Time.realtimeSinceStartup + 3f; return false; }
            menuFor = null;
            if (it == "Click again to delete") { DoDelete(c); return true; }
            if (it.StartsWith("Upload")) DoUpload(c);
            else DoPublish(c, !c.published);
            return false;
        }

        void MenuDraw()
        {
            if (menuFor == null) return;
            var items = MenuItems(menuFor);
            menuRect.height = items.Count * 38f + 8f;
            EvoUI.Shadow(menuRect, 10f, 1.2f);
            EvoUI.Round(menuRect, EvoUI.Paper, 10f);
            EvoUI.Round(menuRect, EvoUI.Hairline, 10f, 1f);
            var mp = Event.current.mousePosition;
            for (int i = 0; i < items.Count; i++)
            {
                var ir = new Rect(menuRect.x + 4f, menuRect.y + 4f + i * 38f, menuRect.width - 8f, 38f);
                bool danger = items[i].Contains("elete");
                bool armed = items[i].StartsWith("Click again");
                if (armed) EvoUI.Round(ir, EvoUI.Coral, 8f);
                else if (ir.Contains(mp)) EvoUI.Round(ir, EvoUI.Hover, 8f);
                var st = armed ? sMenuItemLight : danger ? sMenuItemDanger : sMenuItem;
                GUI.Label(new Rect(ir.x + 10f, ir.y, ir.width - 20f, ir.height), items[i], st);
            }
        }

        async void Primary(CreatureRecord c)
        {
            rowBusy.Add(c); libErr = null;
            var (rec, err) = await lib.WithData(c);
            rowBusy.Remove(c);
            if (rec == null) { libErr = err; return; }
            switch (libMode)
            {
                case LibraryMode.Choose: chosen = rec; onChoose?.Invoke(rec); Close(); break;
                case LibraryMode.Load: Close(); onLoad?.Invoke(rec); break;
                case LibraryMode.Spawn: spawnRec = rec; mode = Mode.Spawn; break;
            }
        }

        async void DoDelete(CreatureRecord c)
        {
            confirmDelete = null; rowBusy.Add(c);
            string err = await lib.Delete(c);
            rowBusy.Remove(c);
            if (err != null) libErr = err; else Say($"Deleted \"{c.name}\"");
            if (chosen != null && chosen.Same(c)) chosen = null;
        }

        async void DoUpload(CreatureRecord c)
        {
            rowBusy.Add(c); libErr = null;
            c.published = false;
            string err = await lib.Upload(c);
            rowBusy.Remove(c);
            if (err != null) libErr = err; else Say($"Uploaded \"{c.name}\" (private)");
        }

        async void DoPublish(CreatureRecord c, bool on)
        {
            rowBusy.Add(c); libErr = null;
            string err = await lib.SetPublished(c, on);
            rowBusy.Remove(c);
            if (err != null) libErr = err; else Say(on ? $"\"{c.name}\" is on the marketplace" : $"\"{c.name}\" is private again");
        }

        // ------------------------------------------------------------ spawn
        void SpawnWin(Rect r)
        {
            float x = 32f, w = r.width - 64f, y = 26f;
            CloseButton(r, () => mode = Mode.Library);
            GUI.Label(new Rect(x, y, w, 30f), "Spawn " + (spawnRec?.name ?? ""), sTitle); y += 40f;
            GUI.Label(new Rect(x, y, w, 18f), "HOW MANY", sLabel); y += 24f;
            float cx = x;
            foreach (int n in SpawnCounts)
            {
                if (EvoUI.Chip(new Rect(cx, y, 64f, 34f), n.ToString(), spawnCount == n)) spawnCount = n;
                cx += 72f;
            }
            y += 48f;
            GUI.Label(new Rect(x, y, w, 36f), $"They arrive as grown adults {spawnWhere}.", sNote);
            float by = r.height - 62f;
            if (EvoUI.Button(new Rect(x + w - 236f, by, 110f, 38f), "Back", EvoUI.Wash)) mode = Mode.Library;
            if (EvoUI.Button(new Rect(x + w - 116f, by, 116f, 38f), "Spawn", EvoUI.Teal) || submit)
            {
                var rec = spawnRec; int n = spawnCount;
                Close();
                onSpawn?.Invoke(rec, n);
            }
        }

        // ------------------------------------------------------------ widgets
        void Styles()
        {
            if (sLabel != null) return;
            var font = EvoUI.body.font;
            sLabel = new GUIStyle(EvoUI.centreSmall) { alignment = TextAnchor.MiddleLeft, normal = { textColor = EvoUI.InkSoft } };
            sError = new GUIStyle(EvoUI.body) { fontSize = 12, wordWrap = true, normal = { textColor = Color.Lerp(EvoUI.Coral, EvoUI.Ink, 0.25f) } };
            sNote = new GUIStyle(EvoUI.body) { wordWrap = true, normal = { textColor = EvoUI.InkSoft } };
            sTitle = new GUIStyle(EvoUI.title) { fontSize = 22 };
            sClose = new GUIStyle(EvoUI.centre) { fontSize = 18 };
            sRowName = new GUIStyle(EvoUI.heading) { clipping = TextClipping.Clip };
            sRowDesc = new GUIStyle(EvoUI.small) { wordWrap = false, clipping = TextClipping.Clip };
            sTileNameSmall = new GUIStyle(EvoUI.bold) { clipping = TextClipping.Clip, wordWrap = false };
            sMenuItem = new GUIStyle(EvoUI.bold) { alignment = TextAnchor.MiddleLeft };
            sMenuItemDanger = new GUIStyle(sMenuItem) { normal = { textColor = Color.Lerp(EvoUI.Coral, EvoUI.Ink, 0.3f) } };
            sMenuItemLight = new GUIStyle(sMenuItem) { normal = { textColor = EvoUI.Paper } };
        }

        string Field(string name, Rect r, string value, int max, bool password = false, string placeholder = null) =>
            EvoUI.TextInput(name, r, value, max, placeholder, password);

        string Area(string name, Rect r, string value, int max, string placeholder) =>
            EvoUI.TextInput(name, r, value, max, placeholder, area: true);

        /// <summary>A checkbox with its label; returns the new value.</summary>
        bool Toggle(Rect r, string label, bool on)
        {
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            var box = new Rect(r.x, r.y + (r.height - 22f) * 0.5f, 22f, 22f);
            float a = GUI.enabled ? 1f : 0.4f;
            EvoUI.Round(box, on ? new Color(EvoUI.Teal.r, EvoUI.Teal.g, EvoUI.Teal.b, a) : hover ? EvoUI.Hover : EvoUI.Wash, 6f);
            if (!on) EvoUI.Round(box, EvoUI.Hairline, 6f, 1f);
            if (on) EvoUI.Round(new Rect(box.x + 6f, box.y + 6f, 10f, 10f), EvoUI.Paper, 3f);
            GUI.Label(new Rect(r.x + 36f, r.y, r.width - 36f, r.height), label, new GUIStyle(EvoUI.bold) { normal = { textColor = new Color(EvoUI.Ink.r, EvoUI.Ink.g, EvoUI.Ink.b, a) } });
            return GUI.Button(r, GUIContent.none, GUIStyle.none) ? !on : on;
        }

        bool LinkButton(Rect r, string text, TextAnchor align = TextAnchor.MiddleCenter)
        {
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            var st = new GUIStyle(EvoUI.bold) { alignment = align, normal = { textColor = hover ? Color.Lerp(EvoUI.Teal, EvoUI.Ink, 0.4f) : Color.Lerp(EvoUI.Teal, EvoUI.Ink, 0.2f) } };
            GUI.Label(r, text, st);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        void CloseButton(Rect r, Action close)
        {
            if (EvoUI.IconButton(new Rect(r.width - 50f, 20f, 32f, 32f), "×") && !busy) close();
        }
    }

}
