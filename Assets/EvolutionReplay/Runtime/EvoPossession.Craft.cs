using UnityEngine;
using EvolutionReplay.Sim;

namespace EvolutionReplay
{
    /// <summary>Live play: the craft table (TRIBAL.md section 12). The nest becomes the tribe's craft table once the tribe has
    /// fire: a stick, pebble, stone or log thrown over the nest joins it for good (CatchInNest); "Crafting" on the nest's Q page
    /// opens the table (EvoCraftTable, run by the director). The tribe owns what it finds (craft): not lost with an animal.</summary>
    public sealed partial class EvoPossession
    {
        /// <summary>What your tribe has found it can make.</summary>
        public readonly EvoCraft craft = new EvoCraft();
        /// <summary>At the craft table: your animal stands still and the table has the mouse and keys.</summary>
        public bool Crafting { get; private set; }
        /// <summary>How far from the home's middle a thrown thing counts as in the nest (generous: throwing is hard to aim).</summary>
        public const float NestCatchR = 4.5f;

        /// <summary>The tribe has fire: someone living knows it (or you've lit a stick yourself).</summary>
        public bool TribeFire => FireKnown || unlockAll || tribes.fireKnowers.Count > 0;

        public void StartCraft(SimRun run)
        {
            if (guest) { notice = "Only the host crafts"; return; }
            if (!AtNest(run)) { notice = "Stand in your nest to craft"; return; }
            if (!TribeFire) { notice = "Learn fire first: hold a stick to flames"; return; }
            Crafting = true;
        }

        public void StopCraft()
        {
            if (!Crafting) return;
            Crafting = false;
        }

        /// <summary>Something thrown came to rest: in the nest (with fire), a new kind of material joins the table and the
        /// thing is taken in. True if the nest took it.</summary>
        bool CatchInNest(SimRun run, in EvoGroundCover.Landing l)
        {
            if (l.lit || run == null || !l.rest) return false;
            ref var k = ref run.k;
            if (!k.homeOn) return false;
            var home = EvoPlanet.ToUnity(new Vector3((float)k.homeX, (float)k.homeY, (float)k.homeZ));
            if ((l.at - home).magnitude > NestCatchR) return false;
            if (!EvoCraft.FromItem(l.item.Name, out var m)) return false;
            if (!TribeFire) { notice = $"Your {l.item.Name} lands in the nest. With fire, the nest could become a place to work things"; return false; }
            cover.Take(l.item);
            if (craft.Learn(m)) notice = $"Your {l.item.Name} lands in the nest: {EvoCraft.Names[(int)m]} can now be worked there (hold Q in the nest: Crafting)";
            else notice = $"Your {l.item.Name} lands in the nest (the tribe has {EvoCraft.Names[(int)m]} already)";
            return true;
        }

        /// <summary>Testing (F9 and F10 kits): every material known, so the whole rim is there to play with (tools are still
        /// left to find).</summary>
        public void TestCraftKit() { for (int m = 0; m < EvoCraft.MatCount; m++) craft.Learn((EvoCraft.Mat)m); }
    }
}
