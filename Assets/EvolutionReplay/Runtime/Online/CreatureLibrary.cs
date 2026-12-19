using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace EvolutionReplay.Online
{
    /// <summary>The creature library behind the dialogs: the built-in starts, the player's own animals (saves on this
    /// machine merged with what their account holds) and the marketplace (everyone's published creatures, paged). Saving
    /// always writes locally; signed in, it also uploads (a private draft, published if asked). Signed-out saves can be
    /// uploaded later, one by one.</summary>
    public sealed class CreatureLibrary
    {
        public readonly List<CreatureRecord> builtIns = CreatureCodec.BuiltIns();
        public readonly List<CreatureRecord> mine = new List<CreatureRecord>();
        public readonly List<CreatureRecord> market = new List<CreatureRecord>();
        public const int PageSize = 15;              // fills whole rows of 3 or of 5 tiles
        public int marketPage = 1, marketTotal;
        public string marketQuery = "";
        public bool mineLoading, marketLoading, marketLoaded;
        public string mineError, marketError;
        int marketReq, mineReq;

        public CreatureLibrary()
        {
            GalapagosAuth.Changed += () => { ReloadMine(); marketLoaded = false; };
        }

        public int MarketPages => Math.Max(1, (marketTotal + PageSize - 1) / PageSize);

        /// <summary>Uploaded to the account that's signed in now (a save uploaded from another account counts as local only).</summary>
        public static bool OnMyAccount(CreatureRecord r) => r.cloudId != null && GalapagosAuth.SignedIn && (r.ownerId == null || r.ownerId == GalapagosAuth.UserId);

        // ------------------------------------------------------------ my animals
        public void ReloadMine()
        {
            mine.Clear();
            mine.AddRange(LocalCreatureStore.LoadAll());
            mineError = null;
            if (GalapagosAuth.SignedIn) _ = PullMine();
        }

        async Task PullMine()
        {
            int req = ++mineReq;
            mineLoading = true;
            var r = await CreaturesApi.Mine(1, 100, true);
            if (req != mineReq) return;
            mineLoading = false;
            if (!r.Ok) { mineError = r.status == 401 ? null : r.error; return; }
            var items = MiniJson.Get(r.Obj, "items") as List<object>;
            int total = MiniJson.I(MiniJson.Get(r.Obj, "total"));
            var seen = new HashSet<string>();
            string me = GalapagosAuth.UserId;
            foreach (var it in items ?? new List<object>())
            {
                if (!(it is Dictionary<string, object> o)) continue;
                string id = MiniJson.S(MiniJson.Get(o, "id"));
                seen.Add(id);
                var local = mine.Find(x => x.cloudId == id);
                if (local != null)
                {   // the account is the truth for what's published; the local copy keeps its genome (saved here)
                    bool changed = local.published != (MiniJson.Get(o, "is_published") is bool b && b) || local.ownerId != me;
                    local.published = MiniJson.Get(o, "is_published") is bool b2 && b2;
                    local.ownerId = me;
                    if (changed) LocalCreatureStore.Save(local);
                }
                else mine.Add(CreatureRecord.FromApi(o));   // uploaded from another machine: listed from the account
            }
            if (total <= 100)
                foreach (var l in mine)
                    if (l.localId != null && l.cloudId != null && l.ownerId == me && !seen.Contains(l.cloudId))
                    {   // deleted from the account elsewhere: it's only here now
                        l.cloudId = null; l.published = false; LocalCreatureStore.Save(l);
                    }
            mine.Sort((a, b) => string.CompareOrdinal(b.updatedAt ?? "", a.updatedAt ?? ""));
        }

        /// <summary>Save an animal: locally, and to the account when signed in (published if asked). Returns null when it
        /// worked, else what went wrong (a local save that couldn't upload says so, the local copy is kept).</summary>
        public async Task<string> Save(CreatureRecord r, bool publish)
        {
            r.updatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            if (!LocalCreatureStore.Save(r)) return "Couldn't save on this computer (is the disk full?).";
            if (!mine.Contains(r)) mine.Insert(0, r);
            if (!GalapagosAuth.SignedIn) return null;
            r.published = publish;
            string err = await Upload(r);
            return err == null ? null : "Saved on this computer, but the upload failed: " + err;
        }

        /// <summary>Send a save to the account (create, or update its copy there), with its publish state.</summary>
        public async Task<string> Upload(CreatureRecord r)
        {
            if (!GalapagosAuth.SignedIn) return "Sign in to upload.";
            if (r.body == null) return "This creature has no data to upload.";
            ApiResult res;
            if (OnMyAccount(r))
            {
                res = await CreaturesApi.Update(r.cloudId, r.ToApi(false));
                if (res.status == 404) { r.cloudId = null; return await Upload(r); }   // gone from the account: upload anew
                if (res.Ok) { var p = await CreaturesApi.Publish(r.cloudId, r.published); if (!p.Ok) res = p; }
            }
            else
            {
                res = await CreaturesApi.Create(r.ToApi(true));
                if (res.Ok && res.Obj != null) { r.cloudId = MiniJson.S(MiniJson.Get(res.Obj, "id")); r.ownerId = GalapagosAuth.UserId; }
            }
            if (!res.Ok) return res.error;
            if (r.localId != null) LocalCreatureStore.Save(r);
            return null;
        }

        public async Task<string> SetPublished(CreatureRecord r, bool on)
        {
            if (!OnMyAccount(r)) return "Upload it first.";
            var res = await CreaturesApi.Publish(r.cloudId, on);
            if (!res.Ok) return res.error;
            r.published = on;
            if (r.localId != null) LocalCreatureStore.Save(r);
            marketLoaded = false;
            return null;
        }

        /// <summary>Delete an animal everywhere it's yours: from the account (if uploaded there) and this computer.</summary>
        public async Task<string> Delete(CreatureRecord r)
        {
            if (OnMyAccount(r))
            {
                var res = await CreaturesApi.Delete(r.cloudId);
                if (!res.Ok && res.status != 404) return res.error;
                marketLoaded = false;
            }
            LocalCreatureStore.Delete(r);
            mine.Remove(r);
            return null;
        }

        // ------------------------------------------------------------ the marketplace
        public void Browse(string query, int page)
        {
            marketQuery = query ?? ""; marketPage = Math.Max(1, page);
            _ = PullMarket();
        }

        async Task PullMarket()
        {
            int req = ++marketReq;
            marketLoading = true; marketError = null;
            var r = await CreaturesApi.Browse(marketPage, PageSize, marketQuery);
            if (req != marketReq) return;
            marketLoading = false; marketLoaded = true;
            market.Clear();
            if (!r.Ok) { marketError = r.error; return; }
            marketTotal = MiniJson.I(MiniJson.Get(r.Obj, "total"));
            foreach (var it in MiniJson.Get(r.Obj, "items") as List<object> ?? new List<object>())
                if (it is Dictionary<string, object> o) market.Add(CreatureRecord.FromApi(o));
        }

        /// <summary>A record with its brain and body (a marketplace entry is listed without them). Null + a message on failure.</summary>
        public async Task<(CreatureRecord rec, string error)> WithData(CreatureRecord r)
        {
            if (r.HasData) return (r, null);
            if (r.cloudId == null) return (null, "This creature has no data.");
            var res = await CreaturesApi.Get(r.cloudId);
            if (!res.Ok || res.Obj == null) return (null, res.status == 404 ? "It's no longer available." : res.error);
            CreatureRecord.FromApi(res.Obj, r);
            return r.body != null ? (r, null) : (null, "It came without a body.");
        }
    }
}
