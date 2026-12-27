using System;
using System.Collections.Generic;
using System.IO;
using EvolutionReplay.Net;
using EvolutionReplay.Online;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Saving the world and opening a saved one (the "Your worlds" dialog: EvoOnlineUI.Worlds).
    /// Saving copies the state between ticks, then packs and writes it on a worker, so the game carries on. Opening one goes the way
    /// a guest joins a host: the planet is made again from the save's settings, its first moments run, and then the saved
    /// state goes over it (LoadSteps). From inside a world the scene starts again first.</summary>
    public sealed partial class EvoReplayDirector
    {
        static byte[] openWorld;                         // the saved world to open on the next start (its body, unpacked)
        static SaveInfo openInfo;
        bool openedWorld;                                // this world came from a save
        System.Threading.Tasks.Task saving; string savingName;

        /// <summary>Where the worlds are kept (tests: another folder).</summary>
        public static string WorldsFolder { get => worldsFolder ??= Path.Combine(Application.persistentDataPath, "Galapagos", "Saves"); set => worldsFolder = value; }
        static string worldsFolder;

        // ------------------------------------------------------------ the list
        public static List<SaveInfo> SavedWorlds()
        {
            var l = new List<SaveInfo>();
            if (!Directory.Exists(WorldsFolder)) return l;
            foreach (var f in Directory.GetFiles(WorldsFolder, "*" + SaveFile.Ext))
            {
                try { l.Add(SaveFile.Peek(f)); }
                catch (Exception e) { l.Add(new SaveInfo { name = Path.GetFileNameWithoutExtension(f), path = f, stage = e is InvalidDataException ? e.Message : "Can't be read", animals = -1, when = File.GetLastWriteTimeUtc(f).Ticks }); }
            }
            l.Sort((a, b) => b.when.CompareTo(a.when));
            return l;
        }

        static string WorldPath(string name)
        {
            var s = new System.Text.StringBuilder(); foreach (char c in name.Trim()) s.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c == '.' ? '_' : c);
            string f = s.ToString();
            if (System.Text.RegularExpressions.Regex.IsMatch(f, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) f = "_" + f;
            // another world whose name makes the same file name ("A?" and "A:") isn't written over
            for (int n = 1; ; n++)
            {
                string p = Path.Combine(WorldsFolder, (n == 1 ? f : $"{f} ({n})") + SaveFile.Ext);
                if (!File.Exists(p)) return p;
                try { if (string.Equals(SaveFile.Peek(p).name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return p; } catch (Exception) { }     // (can't be read: leave it be)
            }
        }

        // ------------------------------------------------------------ saving
        void OpenWorlds()
        {
            string name = openInfo != null && openedWorld ? openInfo.name : possess.species >= 0 && data != null && possess.species < data.species.Count ? $"The {data.species[possess.species].name}" : $"World {liveSeed}";
            Online.OpenWorlds(!menuOpen && liveRun != null && !Guest && data != null, name);
        }

        /// <summary>Save this world under a name (over the one of that name). Returns why not, or null.</summary>
        string SaveWorld(string name)
        {
            if (liveRun == null || data == null || Guest) return "Only the host can save this world";
            if (saving != null && !saving.IsCompleted) return "Still saving the last one";
            if (possess.CantSave is string why) return why;
            try
            {
                SettleLive();
                var body = CaptureWorld(name, out var info, false);
                string path = WorldPath(name); savingName = info.name;
                saving = System.Threading.Tasks.Task.Run(() => { var w = body(); SaveFile.Store(path, SaveFile.Build(info, w.buf, w.len)); });
                openInfo = info; openedWorld = true;            // (the next save offers the same name)
                return null;
            }
            catch (Exception e) { Debug.LogException(e); return "The world couldn't be saved: " + e.Message; }
        }

        /// <summary>A copy of everything, now (the sim settled); what comes back packs it, on any thread.</summary>
        Func<NetWriter> CaptureWorld(string name, out SaveInfo info, bool exact)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            data.PullLive(liveRun);
            var state = liveRun.SaveState(exact);
            data.PullLive(liveRun);                              // (what settling the ground added)
            var cfg = new SaveGraphWriter(true); cfg.Put(liveRun.cfg);
            var view = new NetWriter(); data.SaveWrite(view, liveRun);
            liveRun.Flush(out _, out _);
            var g = new SaveGraphWriter(false);
            RunPrepare.SaveLive(g, runFolder, liveAnalysis);
            possess.SaveWrite(g, liveRun);
            g.Put((middenEatenWas, middenFood, middenAt, middenPlaced, middenHome));
            g.Put((woodKept, woodKeptFrom, woodKeptHome, woodKeptOn));
            g.Put((rig.target, rig.yaw, rig.pitch, rig.distance));
            int sp = possess.Active ? possess.species : -1;
            info = new SaveInfo
            {
                name = name.Trim(), seed = liveRun.cfg.seed, tick = liveRun.tick, animals = liveRun.Population, when = DateTime.UtcNow.Ticks,
                species = sp >= 0 && sp < data.species.Count ? data.species[sp].name : "", generation = possess.Active ? Mathf.Max(0, possess.line.GenOf(possess.id)) : 0,
                stage = possess.tribes.PlayerTribe ? "Tribe" : possess.Active ? "Creature" : "Watching",
            };
            Debug.Log($"[EvolutionReplay] world copied to save in {sw.Elapsed.TotalMilliseconds:0} ms");
            return () =>
            {
                var o = new NetWriter();
                void Part(NetWriter p) { o.V(p.len); o.Raw(p.buf, p.len); }
                Part(cfg.o); Part(view); Part(g.o); state.Write(o);
                return o;
            };
        }

        /// <summary>Each frame: has the save finished?</summary>
        void SaveFrame()
        {
            if (openFarewell != null && menuOpen) { OpenWorlds(); Online.worldsError = openFarewell; openFarewell = null; }
            if (saving == null || !saving.IsCompleted) return;
            if (saving.IsFaulted) { Debug.LogException(saving.Exception); OnlineNotify($"\"{savingName}\" couldn't be saved: {saving.Exception.InnerException?.Message}"); }
            else OnlineNotify($"Saved \"{savingName}\"");
            saving = null;
            if (OnlineOpen) Online.WorldsChanged();
        }

        /// <summary>The game closes or the scene goes: let the file finish.</summary>
        void SaveFinish() { try { saving?.Wait(15000); } catch (Exception e) { Debug.LogException(e); } }

        string DeleteWorld(SaveInfo i)
        {
            try { File.Delete(i.path); return null; } catch (Exception e) { return e.Message; }
        }

        // ------------------------------------------------------------ opening
        static string openFarewell;                      // why the last one couldn't be opened, for the menu to say

        /// <summary>Open a saved world: from the menu it begins, from inside another that one ends first. Returns why not, or null.</summary>
        string OpenWorld(SaveInfo i)
        {
            if (menuClosingAt >= 0f && menuOpen) return null;
            byte[] body; SaveInfo info;
            try { SaveFinish(); body = SaveFile.Open(File.ReadAllBytes(i.path), out info); }
            catch (Exception e) { Debug.LogWarning($"[EvolutionReplay] {i.path}: {e.Message}"); return e is InvalidDataException ? e.Message : "It couldn't be read: " + e.Message; }
            openWorld = body; openInfo = info;
            Online.Close();
            if (menuOpen) { liveSeed = info.seed; menuSeedText = liveSeed.ToString(); menuClosingAt = Time.realtimeSinceStartup; return null; }
            if (EvoNet.Current != null) EvoNet.Stop();
            Restart();
            return null;
        }

        static NetReader OpenPart(NetReader r) { int n = r.V(); if (n < 0 || n > r.Left) throw NetReader.Bad("part"); var b = new byte[n]; r.Raw(b, n); return new NetReader(b); }

        NetReader openReader;
        /// <summary>The settings to make the planet from, as saved. False: no world waits to be opened.</summary>
        bool OpenConfig(SimConfig c)
        {
            if (openWorld == null) return false;
            var b = openWorld; openWorld = null; openedWorld = true;       // (once: a failure doesn't try again)
            string dir = c.outDir; int ticks = c.ticks;
            openReader = new NetReader(b);
            SimRun.SaveRulesFirst(); new SaveGraphReader(OpenPart(openReader)).Into(c);
            c.outDir = dir; c.ticks = ticks; c.custom = null; c.live = true;
            liveSeed = c.seed;
            return true;
        }

        System.Collections.IEnumerator LoadSteps(ReplayData d)
        {
            Phase("Waking your world");
            yield return null;
            var r = openReader; openReader = null;
            var view = OpenPart(r); var g = new SaveGraphReader(OpenPart(r));
            var water = liveRun.LoadState(r);
            yield return null;
            liveAnalysis = RunPrepare.LoadLive(g, liveRun);
            d.SaveRead(view, liveRun, water);
            openedAs = possess.SaveRead(g, liveRun, d);
            (middenEatenWas, middenFood, middenAt, middenPlaced, middenHome) = g.Get<(float, float, Vector3, bool, Vector3)>();
            (woodKept, woodKeptFrom, woodKeptHome, woodKeptOn) = g.Get<(Vector3, Vector3, Vector3, bool)>();
            openView = g.Get<(Vector3, float, float, float)>();
        }
        int openedAs = -1; (Vector3 target, float yaw, float pitch, float distance) openView;

        /// <summary>The opened world stands: back to where you were in it.</summary>
        void EnterOpened()
        {
            rig.target = openView.target; rig.yaw = openView.yaw; rig.pitch = openView.pitch; rig.distance = openView.distance;
            tick = liveRun.tick;
            if (openedAs >= 0 && possess.Active)
            {
                rig.followId = openedAs; rig.possessed = true; rig.cinematic = false; story.Stop(); playing = true;
                rig.distance = Mathf.Clamp(rig.distance, 4f, 16f);
            }
            possess.notices.Clear();
            Notify($"Welcome back to \"{openInfo.name}\"");
        }
    }
}
