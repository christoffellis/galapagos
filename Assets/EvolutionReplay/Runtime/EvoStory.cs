using System.Collections.Generic;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>Story mode: a director that hunts through the sim's log of notable moments (pack hunts, ambushes,
    /// ink escapes, herds confusing a hunter, alarm calls, litters, kills), jumps to just before one, follows the
    /// animal at the heart of it, slows down for the moment itself and captions it. Then on to the next,
    /// preferring rarer moments and not repeating the same kind back to back.</summary>
    public sealed class EvoStory
    {
        public bool active;
        public string caption, subcaption;
        public float captionAlpha;
        public float approachSpeed = 40f, momentSpeed = 9f, afterSpeed = 30f;   // ticks per second
        public int searchAhead = 8000;                                          // how far ahead to look for the next moment

        readonly ReplayData data;
        readonly EvoCameraRig rig;
        readonly System.Random rng = new System.Random(11);
        StoryEvent cur; bool haveCur;
        int lastType = -1, followMissing;
        float shotYawSpeed;

        public EvoStory(ReplayData data, EvoCameraRig rig) { this.data = data; this.rig = rig; }

        public bool Available => data.story != null && data.story.Length > 0;

        static float Weight(int type) => type switch
        {
            StoryEvent.Pack => 10f, StoryEvent.Ambush => 9f, StoryEvent.Ink => 7f, StoryEvent.Confused => 6f,
            StoryEvent.Litter => 5f, StoryEvent.Alarm => 4f, StoryEvent.Raid => 8f, StoryEvent.Hatch => 5f,
            StoryEvent.PlantFrontier => 4f, StoryEvent.RiverSeed => 3f, StoryEvent.FarSeed => 3f, StoryEvent.PlantForm => 12f,
            StoryEvent.Wildfire => 9f, StoryEvent.Eruption => 14f, _ => 1.5f,
        };

        static float Lead(int type) => type switch
        {
            StoryEvent.Litter => 25f, StoryEvent.Alarm => 50f, StoryEvent.Hatch => 30f, StoryEvent.Raid => 60f, StoryEvent.Ink => 90f, StoryEvent.Confused => 90f,
            StoryEvent.PlantFrontier => 20f, StoryEvent.RiverSeed => 20f, StoryEvent.FarSeed => 20f, StoryEvent.PlantForm => 20f,
            StoryEvent.Wildfire => 20f, StoryEvent.Eruption => 30f, _ => 140f,
        };

        /// <summary>Who the camera follows: the hunter for kills, the one that got away for escapes,
        /// the caller or the parent otherwise.</summary>
        static int Subject(in StoryEvent e) => e.IsPlace ? -1 : e.type == StoryEvent.Kill || e.type == StoryEvent.Pack || e.type == StoryEvent.Ambush ? e.b : e.a;

        public void Start() { active = Available; haveCur = false; caption = null; }
        public void Stop() { active = false; haveCur = false; caption = null; }

        string Name(int id)
        {
            int s = data.SpeciesOf(id);
            return s >= 0 && s < data.species.Count ? data.species[s].name : "creature";
        }

        static string NestName(int t) => t == NestRecord.Den ? "den" : t == NestRecord.Spawn ? "spawning bed" : t == NestRecord.Mound ? "mound nest" : "tree nest";

        static string A(string w) => w.Length > 0 && "AEIOUaeiou".IndexOf(w[0]) >= 0 ? "an " + w : "a " + w;

        string Caption(in StoryEvent e, out string sub)
        {
            sub = $"day {e.tick / 600:N0}";
            if (e.type == StoryEvent.Wildfire) { sub = $"wildfire · {e.extra:N0} patches burning · " + sub; return "Lightning sets the land alight: a wildfire spreads"; }
            if (e.type == StoryEvent.Eruption) { sub = $"eruption · {e.extra} lava flows · " + sub; return "A volcano erupts, and lava runs down its slopes"; }
            if (e.IsPlant)
            {
                string kind = "plant";
                if (data.HasPlantGenes && e.a >= 0 && e.a < data.plantLives.Length)
                {
                    int k = data.PlantAt(e.a, e.tick + 1).kind;
                    if (k < data.bushKinds.Count) kind = data.bushKinds[k] == "bush" ? "berry bush" : data.bushKinds[k] == "nut" ? "nut tree"
                        : data.bushKinds[k] == "thorn" ? "thornbush" : data.bushKinds[k] == "tree" ? "fruit tree" : data.bushKinds[k];
                }
                string how = e.b == 0 ? "on the wind" : e.b == 1 ? "by an animal" : e.b == 2 ? "on a runner" : "down a river";
                switch (e.type)
                {
                    case StoryEvent.PlantFrontier:
                        sub = $"plant frontier · {Mathf.Asin(Mathf.Min(1f, e.extra / 1000f)) * Mathf.Rad2Deg:0}° from the equator · " + sub;
                        return $"A hardy {kind} takes root nearer the pole than any before";
                    case StoryEvent.PlantForm:
                        sub = "a new plant form · " + sub;
                        return e.extra == 8 ? $"The first mangrove: a {kind} with roots standing in the water"
                             : e.extra == 9 ? $"The first jungle giant: a {kind} with huge leaves"
                             : $"The first succulent: a {kind} that stores its own water";
                    case StoryEvent.RiverSeed:
                        sub = $"seed carried {e.extra} units downstream · " + sub;
                        return $"A {kind} seed washes ashore and takes root";
                    default:
                        sub = $"seed carried {e.extra} units {how} · " + sub;
                        return $"A {kind} sprouts far from its parent";
                }
            }
            string a = Name(e.a), b = e.b >= 0 ? Name(e.b) : "";
            switch (e.type)
            {
                case StoryEvent.Pack: sub = "pack hunt · " + sub; return $"{b}s gang up on {A(a)}";
                case StoryEvent.Ambush: sub = "ambush · " + sub; return $"{A(b)} bursts from its burrow and takes {A(a)}";
                case StoryEvent.Ink: sub = "ink escape · " + sub; return $"{A(a)} squirts ink in {A(b)}'s face and gets away";
                case StoryEvent.Confused: sub = "safety in numbers · " + sub; return $"The {a} herd mills and dodges: the {b} misses";
                case StoryEvent.Alarm: sub = $"alarm call · {e.extra} relatives close by · " + sub; return $"{A(a)} raises the alarm";
                case StoryEvent.Litter: sub = "new family · " + sub; return $"{A(a)} has a litter of {e.extra}";
                case StoryEvent.Hatch: sub = $"hatching · {NestName(e.b)} · " + sub; return $"A clutch of {e.extra} {a}s hatches";
                case StoryEvent.Raid: sub = $"nest raid · " + sub; return $"{A(a)} raids {A(b)}'s {NestName(e.extra)}";
                default: sub = "the hunt · " + sub; return $"{A(b)} runs down {A(a)}";
            }
        }

        bool PickNext(float tick, out float seekTo)
        {
            seekTo = tick;
            var st = data.story;
            int i0 = data.StoryIndex(tick + 160f);
            float best = -1f; int bi = -1;
            for (int i = i0; i < st.Length && st[i].tick < tick + searchAhead; i++)
            {
                if (st[i].tick - Lead(st[i].type) < data.EarliestTick + data.every || st[i].tick > data.LastTick - 2 * data.every) continue;
                float w = Weight(st[i].type) * (st[i].type == lastType ? 0.25f : 1f);
                if (st[i].type == StoryEvent.Alarm) w *= Mathf.Min(2f, 0.4f + st[i].extra * 0.2f);   // big herds are better
                if (st[i].type == StoryEvent.Litter) w *= Mathf.Min(1.5f, st[i].extra * 0.5f);
                w *= 0.6f + 0.8f * (float)rng.NextDouble();                                       // a little variety
                w *= 1f - 0.5f * (st[i].tick - tick) / searchAhead;                               // nearer is better
                if (w > best) { best = w; bi = i; }
                if (i - i0 > 3000) break;
            }
            if (bi < 0) return false;
            cur = st[bi]; haveCur = true; lastType = cur.type;
            seekTo = cur.tick - Lead(cur.type);
            caption = Caption(cur, out subcaption);
            captionAlpha = 0f; followMissing = 0;
            // frame the shot: close, low, slowly circling
            rig.cinematic = false;
            rig.followId = Subject(cur);
            if (data.IsPlanet) rig.LookAt(cur.p, 10f + (float)rng.NextDouble() * 6f);
            else rig.LookAt(cur.x, cur.y, 10f + (float)rng.NextDouble() * 6f);
            rig.distance = 9f + (float)rng.NextDouble() * 5f;
            rig.pitch = 16f + (float)rng.NextDouble() * 14f;
            if (cur.type == StoryEvent.Eruption) { rig.distance = 45f + (float)rng.NextDouble() * 15f; rig.pitch = 14f + (float)rng.NextDouble() * 8f; }   // the whole mountain
            else if (cur.type == StoryEvent.Wildfire) { rig.distance = 18f + (float)rng.NextDouble() * 8f; rig.pitch = 22f + (float)rng.NextDouble() * 10f; }   // the fire front
            rig.yaw = (float)rng.NextDouble() * 360f;
            shotYawSpeed = ((float)rng.NextDouble() < 0.5f ? -1f : 1f) * (4f + 4f * (float)rng.NextDouble());
            return true;
        }

        /// <summary>Advance the replay clock in story mode (it decides the pace). Returns the new tick.</summary>
        public float Advance(float tick, float dt, List<AnimalState> animals)
        {
            if (!active) return tick;
            if (!haveCur)
            {
                if (!PickNext(tick, out float seek)) { tick += approachSpeed * 20f * dt; return tick; }   // nothing ahead: fast-forward
                return seek;
            }
            float rel = tick - cur.tick;
            float speed = rel < -30f ? approachSpeed : rel < 25f ? momentSpeed : afterSpeed;
            tick += speed * dt;
            rig.yaw += shotYawSpeed * dt;
            // fade the caption in as the moment nears, out after
            float target = rel > -Lead(cur.type) * 0.6f && rel < 110f ? 1f : 0f;
            captionAlpha = Mathf.MoveTowards(captionAlpha, target, dt * 2f);
            // the subject has gone (died off-camera, or never showed up): move on
            bool seen = cur.IsPlace;                                       // plant and fire shots have no animal to lose
            if (!seen) foreach (var a in animals) if (a.id == rig.followId) { seen = true; break; }
            followMissing = seen ? 0 : followMissing + 1;
            if (rel > 140f || (followMissing > 30 && rel < 0f) || (followMissing > 30 && rel > 60f)) { haveCur = false; captionAlpha = 0f; }
            return tick;
        }
    }
}
