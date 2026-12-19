using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace EvolutionReplay.Online
{
    /// <summary>Where the online backend lives (galapagos-backend: Supabase Auth + the "api" Edge Function). The key is the
    /// project's publishable key: public by design (row-level security decides what each caller may touch).</summary>
    public static class GalapagosConfig
    {
        public const string Project = "https://mhsptmbvnxzeafyvbtmy.supabase.co";
        public const string Api = Project + "/functions/v1/api";
        public const string Auth = Project + "/auth/v1";
        public const string Rest = Project + "/rest/v1";      // PostgREST: the profile (row-level security: your own row only)
        public const string Key = "sb_publishable_1C0Wwk4XnKP1F6jm5QBNvw_147y7fUm";
        public const int SchemaVersion = 1;      // the creature payload's format (CreatureCodec)
    }

    /// <summary>One HTTP answer: status, body text, the body parsed (MiniJson) and a short human message on failure.</summary>
    public sealed class ApiResult
    {
        public long status;
        public string text;
        public object json;
        public string error;                     // null when it worked
        public bool Ok => error == null;
        public Dictionary<string, object> Obj => json as Dictionary<string, object>;
    }

    /// <summary>The HTTP plumbing: UnityWebRequest wrapped as a Task (continuations come back on the main thread through
    /// Unity's synchronisation context), JSON in and out, the backend's error shape turned into a message.</summary>
    public static class GalapagosHttp
    {
        public static Task<ApiResult> Send(string method, string url, object body = null, string bearer = null, string prefer = null)
        {
            var tcs = new TaskCompletionSource<ApiResult>();
            var req = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 20 };
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body as string ?? MiniJson.Write(body)));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            req.SetRequestHeader("apikey", GalapagosConfig.Key);
            if (!string.IsNullOrEmpty(bearer)) req.SetRequestHeader("Authorization", "Bearer " + bearer);
            if (!string.IsNullOrEmpty(prefer)) req.SetRequestHeader("Prefer", prefer);     // PostgREST (return=representation)
            UnityWebRequestAsyncOperation op;
            try { op = req.SendWebRequest(); }
            catch (Exception e) { req.Dispose(); tcs.SetResult(new ApiResult { error = e.Message }); return tcs.Task; }
            op.completed += _ =>
            {
                var r = new ApiResult { status = req.responseCode, text = req.downloadHandler?.text ?? "" };
                try { if (r.text.Length > 0) r.json = MiniJson.Parse(r.text); } catch { r.json = null; }
                if (req.result == UnityWebRequest.Result.ConnectionError) r.error = "Can't reach the server. Check your connection.";
                else if (r.status < 200 || r.status >= 300) r.error = Message(r);
                req.Dispose();
                tcs.SetResult(r);
            };
            return tcs.Task;
        }

        /// <summary>A readable message from an error body: the API's { error: { message } }, or Supabase Auth's msg /
        /// error_description, else the status.</summary>
        static string Message(ApiResult r)
        {
            if (r.json is Dictionary<string, object> o)
            {
                if (o.TryGetValue("error", out var e) && e is Dictionary<string, object> eo && eo.TryGetValue("message", out var m) && m is string ms) return ms;
                foreach (var k in new[] { "msg", "error_description", "message" })
                    if (o.TryGetValue(k, out var v) && v is string s && s.Length > 0) return Tidy(s);
                if (o.TryGetValue("error", out var es) && es is string ess) return Tidy(ess);
            }
            return r.status switch
            {
                401 => "Your session has expired. Please sign in again.",
                413 => "That creature is too large to upload.",
                0 => "Can't reach the server.",
                _ => $"Something went wrong (HTTP {r.status}).",
            };
        }

        static string Tidy(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
    }

    /// <summary>The player's account: email and password sign-up and sign-in (Supabase Auth). The session (tokens, who)
    /// is kept in a file under persistentDataPath, so it outlives the run, in the editor and in builds alike; the access
    /// token is refreshed before it runs out (about an hour) and once more if the server turns it down.</summary>
    public static class GalapagosAuth
    {
        sealed class Session { public string access, refresh, userId, email, displayName; public long expiresAt; }
        static Session session;
        static bool loaded;
        static Task<bool> refreshing;

        public static event Action Changed;
        public static bool SignedIn { get { Load(); return session != null; } }
        public static string Email { get { Load(); return session?.email; } }
        public static string UserId { get { Load(); return session?.userId; } }
        /// <summary>The public name other players see on your creatures (null: not chosen yet).</summary>
        public static string DisplayName { get { Load(); return string.IsNullOrEmpty(session?.displayName) ? null : session.displayName; } }
        /// <summary>How to name the player in the UI: the display name, else the email.</summary>
        public static string Who => DisplayName ?? Email;

        static string FilePath => Path.Combine(Application.persistentDataPath, "Galapagos", "session.json");

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                var o = MiniJson.O(MiniJson.Parse(File.ReadAllText(FilePath)));
                var s = new Session
                {
                    access = MiniJson.S(MiniJson.Get(o, "access")), refresh = MiniJson.S(MiniJson.Get(o, "refresh")),
                    userId = MiniJson.S(MiniJson.Get(o, "user_id")), email = MiniJson.S(MiniJson.Get(o, "email")),
                    expiresAt = MiniJson.Lg(MiniJson.Get(o, "expires_at")),
                    displayName = MiniJson.Get(o, "display_name") as string,
                };
                if (s.refresh.Length > 0) session = s;
            }
            catch (Exception e) { Debug.LogWarning($"[Galapagos] couldn't read the saved session: {e.Message}"); }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                if (session == null) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
                File.WriteAllText(FilePath, MiniJson.Write(new Dictionary<string, object>
                {
                    ["access"] = session.access, ["refresh"] = session.refresh, ["user_id"] = session.userId,
                    ["email"] = session.email, ["expires_at"] = session.expiresAt, ["display_name"] = session.displayName,
                }));
            }
            catch (Exception e) { Debug.LogWarning($"[Galapagos] couldn't save the session: {e.Message}"); }
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>Take a token response (sign-in, refresh, or sign-up without email confirmation) as the session.</summary>
        static bool Adopt(ApiResult r)
        {
            var o = r.Obj;
            if (o == null || !(MiniJson.Get(o, "access_token") is string at) || at.Length == 0) return false;
            var user = MiniJson.Get(o, "user") as Dictionary<string, object>;
            long exp = MiniJson.Lg(MiniJson.Get(o, "expires_at"));
            var was = session;
            if (exp <= 0) exp = Now + Math.Max(60, MiniJson.Lg(MiniJson.Get(o, "expires_in")));
            session = new Session
            {
                access = at, refresh = MiniJson.S(MiniJson.Get(o, "refresh_token")), expiresAt = exp,
                userId = user != null ? MiniJson.S(MiniJson.Get(user, "id")) : session?.userId,
                email = user != null ? MiniJson.S(MiniJson.Get(user, "email")) : session?.email,
            };
            if (was != null && was.userId == session.userId) session.displayName = was.displayName;   // (a refresh: same player)
            Save();
            return true;
        }

        /// <summary>Sign in. Returns null when it worked, else a message to show.</summary>
        public static async Task<string> SignIn(string email, string password)
        {
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/token?grant_type=password",
                                             new Dictionary<string, object> { ["email"] = email.Trim(), ["password"] = password });
            if (!r.Ok) return r.status == 400 ? FriendlyAuth(r.error, "Wrong email or password.") : r.error;
            if (!Adopt(r)) return "The server answered without a session. Please try again.";
            Changed?.Invoke();
            _ = FetchProfile();
            return null;
        }

        /// <summary>Create an account. needsConfirm: the account exists but the email must be confirmed before signing in.</summary>
        public static async Task<(string error, bool needsConfirm)> SignUp(string email, string password)
        {
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/signup",
                                             new Dictionary<string, object> { ["email"] = email.Trim(), ["password"] = password });
            if (!r.Ok) return (FriendlyAuth(r.error, r.error), false);
            if (Adopt(r)) { Changed?.Invoke(); _ = FetchProfile(); return (null, false); }
            return (null, true);                      // Supabase asks for email confirmation first
        }

        /// <summary>Confirm a new account with the code from its confirmation email (the email template shows {{ .Token }}),
        /// which signs it in: no browser, no redirect. Null when it worked, else a message.</summary>
        public static async Task<string> VerifySignup(string email, string code)
        {
            code = (code ?? "").Replace(" ", "").Trim();
            if (code.Length < 6) return "Enter the code from the email.";
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/verify",
                                             new Dictionary<string, object> { ["type"] = "signup", ["email"] = email.Trim(), ["token"] = code });
            if (!r.Ok)
            {
                string m = (r.error ?? "").ToLowerInvariant();
                return m.Contains("expired") || m.Contains("invalid") || r.status == 403 ? "That code is wrong or has expired. Check it, or send a new email." : r.error;
            }
            if (!Adopt(r)) return "Confirmed. Now sign in.";
            Changed?.Invoke();
            _ = FetchProfile();
            return null;
        }

        /// <summary>Send the confirmation email again. Null when it was sent.</summary>
        public static async Task<string> ResendSignup(string email)
        {
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/resend",
                                             new Dictionary<string, object> { ["type"] = "signup", ["email"] = email.Trim() });
            if (r.Ok) return null;
            return r.status == 429 ? "Please wait a minute before asking for another email." : r.error;
        }

        static string FriendlyAuth(string msg, string fallback)
        {
            if (string.IsNullOrEmpty(msg)) return fallback;
            string m = msg.ToLowerInvariant();
            if (m.Contains("invalid login")) return "Wrong email or password.";
            if (m.Contains("email not confirmed")) return "Please confirm your email first (check your inbox), then sign in.";
            if (m.Contains("already registered") || m.Contains("already been registered")) return "An account with that email already exists. Sign in instead.";
            if (m.Contains("password should be")) return "Password must be at least 6 characters.";
            if (m.Contains("unable to validate email") || m.Contains("invalid format")) return "That doesn't look like an email address.";
            return msg;
        }

        public static void SignOut()
        {
            Load();
            var s = session;
            session = null; Save();
            if (s != null) _ = GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/logout", "{}", s.access);   // best effort
            Changed?.Invoke();
        }

        /// <summary>A valid access token for a signed-in call (refreshed if it runs out within a minute), or null when not
        /// signed in or the session can't be renewed (then the player is signed out).</summary>
        public static async Task<string> Token(bool forceRefresh = false)
        {
            Load();
            if (session == null) return null;
            if (forceRefresh || session.expiresAt - Now < 60)
            {
                refreshing ??= Refresh();
                bool ok;
                try { ok = await refreshing; } finally { refreshing = null; }
                if (!ok) return null;
            }
            return session?.access;
        }

        static async Task<bool> Refresh()
        {
            var s = session;
            if (s == null) return false;
            var r = await GalapagosHttp.Send("POST", GalapagosConfig.Auth + "/token?grant_type=refresh_token",
                                             new Dictionary<string, object> { ["refresh_token"] = s.refresh });
            if (r.Ok && Adopt(r)) return true;
            if (r.status == 400 || r.status == 401 || r.status == 403)
            {   // the refresh token is no good any more: signed out
                session = null; Save(); Changed?.Invoke();
            }
            return false;                              // (offline: keep the session, try again later)
        }

        /// <summary>Renew the session on startup if it's close to running out, and catch up on the display name (silently).</summary>
        public static void Warm() { if (SignedIn) _ = FetchProfile(); }

        // ---- the profile (public.profiles through PostgREST: anyone may read, you may change only your display_name)
        public const int NameMin = 3, NameMax = 32;

        /// <summary>Why a display name can't be used (null: it can): 3 to 32 letters, digits, _ . or -.</summary>
        public static string CheckName(string n)
        {
            n = (n ?? "").Trim();
            if (n.Length < NameMin) return $"At least {NameMin} characters.";
            if (n.Length > NameMax) return $"At most {NameMax} characters.";
            foreach (char c in n)
                if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-')))
                    return c == ' ' ? "No spaces: use _ . or - instead." : "Only letters, digits, _ . and -.";
            return null;
        }

        /// <summary>Read the display name from the server (it may have been set elsewhere). Null when it worked.</summary>
        public static async Task<string> FetchProfile()
        {
            string token = await Token();
            if (token == null || session == null) return "Not signed in.";
            string uid = session.userId;
            var r = await GalapagosHttp.Send("GET", $"{GalapagosConfig.Rest}/profiles?id=eq.{Uri.EscapeDataString(uid)}&select=display_name", null, token);
            if (!r.Ok) return r.error;
            if (session == null || session.userId != uid) return null;          // signed out meanwhile
            string name = r.json is List<object> rows && rows.Count > 0 && rows[0] is Dictionary<string, object> row ? MiniJson.Get(row, "display_name") as string : null;
            if (name != session.displayName) { session.displayName = name; Save(); Changed?.Invoke(); }
            return null;
        }

        /// <summary>Choose your display name. Null when it worked, else a message (taken, not allowed, offline).</summary>
        public static async Task<string> SetDisplayName(string name)
        {
            name = (name ?? "").Trim();
            string bad = CheckName(name);
            if (bad != null) return bad;
            string token = await Token();
            if (token == null || session == null) return "Sign in to choose a display name.";
            string uid = session.userId;
            var r = await GalapagosHttp.Send("PATCH", $"{GalapagosConfig.Rest}/profiles?id=eq.{Uri.EscapeDataString(uid)}",
                                             new Dictionary<string, object> { ["display_name"] = name }, token, "return=representation");
            if (!r.Ok)
            {
                string code = r.Obj != null ? MiniJson.Get(r.Obj, "code") as string : null;
                if (r.status == 409 || code == "23505") return "That name is taken. Try another.";
                if (code == "23514") return "Only letters, digits, _ . and - (3 to 32).";
                return r.error;
            }
            if (!(r.json is List<object> rows) || rows.Count == 0) return "Your profile wasn't found. Sign out and in again.";
            if (session != null && session.userId == uid) { session.displayName = name; Save(); }
            Changed?.Invoke();
            return null;
        }
    }

    /// <summary>The creatures endpoints (galapagos-backend README §5). Signed-in calls carry the token, retried once with a
    /// fresh one on 401.</summary>
    public static class CreaturesApi
    {
        static async Task<ApiResult> Call(string method, string path, object body = null, bool auth = false)
        {
            string token = null;
            if (auth)
            {
                token = await GalapagosAuth.Token();
                if (token == null) return new ApiResult { status = 401, error = "Sign in to do that." };
            }
            else if (GalapagosAuth.SignedIn) token = await GalapagosAuth.Token();   // anonymous reads still say who (own drafts)
            var r = await GalapagosHttp.Send(method, GalapagosConfig.Api + path, body, token);
            if (r.status == 401 && token != null)
            {
                token = await GalapagosAuth.Token(true);
                if (token == null) return auth ? new ApiResult { status = 401, error = "Your session has expired. Please sign in again." }
                                               : await GalapagosHttp.Send(method, GalapagosConfig.Api + path, body, null);
                r = await GalapagosHttp.Send(method, GalapagosConfig.Api + path, body, token);
            }
            return r;
        }

        static string Q(string s) => Uri.EscapeDataString(s ?? "");

        public static Task<ApiResult> Browse(int page, int pageSize, string name, string sort = "newest") =>
            Call("GET", $"/creatures?page={page}&page_size={pageSize}&sort={sort}&include_data=true" +   // the body, for the tiles' portraits
                (string.IsNullOrWhiteSpace(name) ? "" : "&name=" + Q(name.Trim())));
        public static Task<ApiResult> Mine(int page, int pageSize, bool includeData) =>
            Call("GET", $"/creatures/mine?page={page}&page_size={pageSize}&sort=newest&include_data={(includeData ? "true" : "false")}", null, true);
        public static Task<ApiResult> Get(string id) => Call("GET", "/creatures/" + Q(id));
        public static Task<ApiResult> Create(Dictionary<string, object> body) => Call("POST", "/creatures", body, true);
        public static Task<ApiResult> Update(string id, Dictionary<string, object> body) => Call("PATCH", "/creatures/" + Q(id), body, true);
        public static Task<ApiResult> Publish(string id, bool on) => Call("POST", "/creatures/" + Q(id) + (on ? "/publish" : "/unpublish"), "{}", true);
        public static Task<ApiResult> Delete(string id) => Call("DELETE", "/creatures/" + Q(id), null, true);
    }
}
