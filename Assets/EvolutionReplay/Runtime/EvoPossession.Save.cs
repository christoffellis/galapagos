using System.Collections.Generic;
using EvolutionReplay.Sim;
using UnityEngine;

namespace EvolutionReplay
{
    /// <summary>A saved world: the player's side of it. Who you are, your line, journal, quests and limb levels, your home and
    /// village with its walls, paths and huts, and the tribes. Saved field by field (SaveGraph), so a new building or a new
    /// thing to know is saved without a word here; what's named below is only of the moment (keys, menus, a wall half laid,
    /// undo) or is timed by the real clock, and starts afresh.</summary>
    public sealed partial class EvoPossession
    {
        static bool saveRules;
        public static void SaveRulesOnce()
        {
            if (saveRules) return;
            saveRules = true;
            SaveRules.Skip(typeof(EvoPossession), @"id slot wantFly frozen notices journal quests hooked shapesAt levelsAt species gameOver showShape lastX lastY lastZ curTurn curSpeed
                eatT eatFood storing eatUid paused breedPending prevPreg prevNest pendingMate qHeld qDone homeMadeAt gatherT gatherAt selected tabHeld tabSwapped nearby
                pendingSpecies pendingSince choosing chooseAlive deathMsg choices choiceIds choiceText choice refGenes geneMap bodyBuf showAs nearTmp prevPos prevHdir prevIds
                sampleParts chaseDir burnWas burnWarnT perilProbe
                menuFromNest slots menuPage menuIcons menuNames menuAbout menuSlotLock menuNeed menuOpen menuClosedAt menuHover menuClick menuLock buildAuto building
                larderMadeAt larderT larderGatherAt campMadeAt campT campGatherAt torchMadeAt unlockAll shapeFirst shapeUndos shapeRedos doorOf doorQ doorHas doorW
                cover fire gLook hearthMadeAt hearthT hearthGatherAt throwSpeed thrownLast throwT
                moveTo moveRun moveBest moveStuckT markerAt markerT markerGone previewing guest breedAskedAt campSeen outpostMadeAt popCountAt
                askOut partOut acting orderBy callBy tribeFire storeKnown partSent partSeq layoutSeq campLater layoutAt campForced treePickFor treeAtFor
                townTool townSel townHeld middenNow woodNow woodFromNow middenUp woodUp treeKeep treeKeepAt draftWas draftWasClosed penWas weirDownNow townBlock others moved townUndo townRedo
                orderOpen orderClosedAt vHeld orderHover orderClick orderLock raidPick tribeCheckAt hutMadeAt hutNextAt treePick wallKind wallDraft wallDraftColor wallDraftClosed wallVersion
                <Crafting>k__BackingField <shaping>k__BackingField <Planning>k__BackingField <EatSerial>k__BackingField <EatPlant>k__BackingField");
            SaveRules.Skip(typeof(EvoTribes), "playerTribeAt watched learnAt keepAt slotOf news fishing fishFrom ways waysV waysHad onWays gone_");
            SaveRules.Skip(typeof(EvoLineage), "lastScan news newKin");
            SaveRules.Skip(typeof(EvoJournal), "entries byKey news nextCheck");
            SaveRules.Skip(typeof(EvoQuests), "list byKey news lineAt");
            SaveRules.Skip(typeof(EvoCreatorDesign), "tmp");
        }

        /// <summary>Why the world can't be saved this moment (null: it can).</summary>
        public string CantSave => choosing ? "Choose who you'll be next first" : null;

        /// <summary>With the sim settled.</summary>
        public void SaveWrite(SaveGraphWriter g, SimRun run)
        {
            SaveRulesOnce();
            lock (tribes.sync)
            {
                g.Put(Active && AliveIn(run) ? id : -1);
                g.Put(tribes.PlayerTribe);
                g.Put(this);
                // the journal and the quests by name: their wording and rewards are the game's
                g.Put(journal);
                var e = new List<(string, bool, bool)>(); foreach (var x in journal.entries) if (x.done || x.noted) e.Add((x.key, x.done, x.noted));
                g.Put(e);
                g.Put(quests);
                var q = new List<(string, int, bool)>(); foreach (var x in quests.list) if (x.done || x.have > 0) q.Add((x.key, x.have, x.done));
                g.Put(q);
            }
        }

        /// <summary>Into a player who's no one yet, once the sim is loaded. Returns the id of the animal you were (-1: watching).</summary>
        public int SaveRead(SaveGraphReader g, SimRun run, ReplayData data)
        {
            SaveRulesOnce();
            int was = g.Get<int>(); bool tribe = g.Get<bool>();
            lock (tribes.sync)
            {
                g.Into(this);
                g.Into(journal);
                foreach (var (key, done, noted) in g.Get<List<(string, bool, bool)>>()) { var x = journal.entries.Find(y => y.key == key); if (x != null) { x.done = done; x.noted = noted; } }
                g.Into(quests);
                foreach (var (key, have, done) in g.Get<List<(string, int, bool)>>()) { var x = quests.list.Find(y => y.key == key); if (x != null) { x.have = have; x.done = done; } }
                tribes.playerTribeAt = tribe ? 0f : -1f;
            }
            // everything was built long ago
            Old(torchMadeAt, torches.Count); Old(hutMadeAt, huts.Count); Old(outpostMadeAt, outposts.Count);
            for (int c = 0; c < campMadeAt.Length; c++) campMadeAt[c] = -1000f;
            homeMadeAt = hearthMadeAt = larderMadeAt = -1f;
            wallVersion++;
            // back into your body, with what you held (taking a body over drops it)
            var hand = held; float lit = torchLeft, all = torchAll; bool knew = everLit; held = default; torchLeft = 0f;
            double weapon = run.k.ctrlWeapon, reach = run.k.ctrlWeaponReach;
            if (was >= 0 && TakeOver(run, data, was)) { held = hand; torchLeft = lit; torchAll = all; everLit = knew; run.k.ctrlWeapon = weapon; run.k.ctrlWeaponReach = reach; return was; }
            Watch(run);
            return -1;
        }
        static void Old(List<float> made, int n) { made.Clear(); for (int i = 0; i < n; i++) made.Add(-1000f); }
    }
}
