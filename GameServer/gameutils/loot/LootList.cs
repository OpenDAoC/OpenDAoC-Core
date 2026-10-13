/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Microsoft.Extensions.Caching.Memory;

namespace DOL.GS
{
	/// <summary>
	/// List containing all possible candidates for loot drop
	/// </summary>
	public class LootList
	{

      
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
			Init();
        }
        private static IMemoryCache _cache;
		public static void Init()
		{
            //LootListMatrix = new ConcurrentDictionary<string, ItemPropertyMatrix>();
            //preload here maybe?
            _cache = new MemoryCache(new MemoryCacheOptions()); 

        }
        /// <summary>
        /// number of random items to drop
        /// </summary>
        public int DropCount { get; set; }
        public string LootListID { get; internal set; }

        /// <summary>
        /// m_dropCount items will be chosen from randomitemdrops list depending on their chance, to drop for mob loot
        /// </summary>
        private readonly List<LootEntry> m_randomItemDrops;

		/// <summary>
		/// Items in fixed drop list will ALWAYS drop for mob loot
		/// </summary>
		private readonly List<DbItemTemplate> m_fixedItemDrops;

		public readonly List<DbItemTemplate> m_setItems;

		/// <summary>
		/// Items that have already won a roll of their own and drop in addition to the normal
		/// result, rather than competing for one of its slots.
		/// </summary>
		private readonly List<DbItemTemplate> m_bonusItemDrops;

		public IReadOnlyList<DbItemTemplate> BonusItems => m_bonusItemDrops;


        public LootList() : this(1) { }

		public int ItemListCount
		{
			get;
			set;
		}

		public LootList(int dropCount)
		{
			DropCount = dropCount;
			m_fixedItemDrops = new List<DbItemTemplate>(2);
			m_randomItemDrops = new List<LootEntry>(15);
			m_setItems = new List<DbItemTemplate>();
			m_bonusItemDrops = new List<DbItemTemplate>(1);
		}

		/// <summary>
		/// Adds dropCount pieces of this item to the list of fixed drops.
		/// </summary>
		/// <param name="loot"></param>
		public void AddFixed(DbItemTemplate loot, int dropCount)
		{
			for (int drop = 0; drop < dropCount; drop++)
				m_fixedItemDrops.Add(loot);
		}

		public void AddRandom(double chance, DbItemTemplate loot, int count = 1)
		{
			LootEntry entry = new LootEntry(chance, loot, count);
			m_randomItemDrops.Add(entry);
        }

		/// <summary>
		/// Adds an item that has already won its own roll and drops on top of whatever the normal
		/// pass produces. Used by the set generator, which has no per item chance for a bonus to
		/// scale and so rolls separately, and which builds its own result rather than going through
		/// <see cref="GetLoot"/>.
		/// </summary>
		public void AddBonus(DbItemTemplate loot)
		{
			if (loot != null)
				m_bonusItemDrops.Add(loot);
		}

        public void AddToSet(DbItemTemplate loot, int dropCount)
        {
			for (int drop = 0; drop < dropCount; drop++)
			{
				m_setItems.Add(loot);
			}
        }


        /// <summary>
        /// Merges two list into one big list, containing items of both and having the bigger dropCount
        /// </summary>
        /// <param name="list"></param>
        public void AddAll(LootList list)
		{
			if (list.m_randomItemDrops != null)
			{
				m_randomItemDrops.AddRange(list.m_randomItemDrops);
			}

			if (list.m_fixedItemDrops != null)
			{
				m_fixedItemDrops.AddRange(list.m_fixedItemDrops);
			}

			if (list.m_bonusItemDrops != null)
			{
				m_bonusItemDrops.AddRange(list.m_bonusItemDrops);
			}

			if (list.DropCount > DropCount)
				DropCount = list.DropCount;
		}
        private static Random rng = new Random();
        /// <summary>
        /// Returns a list of DbItemTemplates chosen from Random and Fixed loot.
        /// </summary>
        /// <returns></returns>
        public List<DbItemTemplate> GetLoot()
		{
			List<DbItemTemplate> loot = new List<DbItemTemplate>(m_fixedItemDrops.Count + m_bonusItemDrops.Count + DropCount);
			loot.AddRange(m_fixedItemDrops);
			loot.AddRange(m_bonusItemDrops);

            if (DropCount > 0)
            {
                // Big logic change. The intended flow of the original code was to iterate over the drop list
                // DropCount times, each iteration doing the following:
                // 1.) clear lootCandidates array
                // 2.) for each loot item in m_randomItemDrops roll D100 against frequency
                // 3.) each winner gts into lootCandidates array
                // 4.) pick one random winner out of lootCandidates, add to the returned loot list
                // The bug reported was caused by the loot.Add being outside the main loop. only
                // the last winner made it into the loot array that is returned.
                // There is a secondary defect that surfaces once the loop issue is fixed. There is
                // a high chance of duplicate items dropping. This is counter to live game server
                // behavior.
                //
                // New logic iterates once accross m_randomItemDrops, rolling D100 against frequency.
                // Winner items are placed into lootCandidates. Once that loop is complete, we enter
                // into a second loop. In each iteration, we select one random winner from lootCandidates,
                // add it the to returned loot array, then remove it from lootCandidates. This avoids
                // code-induced duplicates. I imagine that ArrayList.RemoveAt() is a little expensive on cpu
                // cycles as it has to collapse the array each time an item is removed. A second option is
                // to build a matching array of booleans, set all to false, and each time a winner is copied
                // to loot, set the value in the matching array at the same index value to true. This introduces
                // the need for a nested loop to avoid true values in the matching array, and if not coded properly,
                // will hang the server as it loops an infinite number of times. The third option is to ignore
                // all of this, say that dupes are o.k., pull loot.Add inside the main loop of the old code
                // and move on.

                // new logic
                var lootCandidates = new List<LootEntry>();
                foreach (LootEntry lootEntry in m_randomItemDrops)
                {
                    // Rolled against a continuous draw rather than Util.Random(1, 100) so a
                    // fractional chance is not silently rounded away. A whole numbered chance keeps
                    // exactly the probability it had before.
                    if (Util.RandomDouble() * 100.0 < lootEntry.Chance)
                        lootCandidates.Add(lootEntry);
                }
                // At this point, the candidate list is filled with items that passed
                // the %chance to drop, so we need to put DropCount of them into the return loot object.
                //
                // Initial control thought is to use the ArrayList.RemoveAt method and change the loop control
                // to include a check on lootCandidates.Count. This assumes that the removeAt function re-builds
                // the array and updates ArrayList.Count. If not, we'll be throwing exceptions like mad.

                // copy random winners to returned loot list

                if (lootCandidates.Count > 0)
                {
                    /*
                    for (int i = 0; (i < DropCount && lootCandidates.Count != 0); i++)
                    {
                        int tmpidx = Util.Random(lootCandidates.Count - 1);
                        loot.Add(lootCandidates[tmpidx].ItemTemplate);
                        if (--(lootCandidates[tmpidx].Count) <= 0)
                            lootCandidates.RemoveAt(tmpidx);
                    }*/
                    for (int i = 0; (i < lootCandidates.Count); i++)
                    {
                        int tmpidx = Util.Random(lootCandidates.Count - 1);

                       
                        for (int count = 1; count <= lootCandidates[tmpidx].Count; count++)
                        {
                            loot.Add(lootCandidates[tmpidx].ItemTemplate);
                        }
                        lootCandidates.RemoveAt(tmpidx);
                        /*
                        if (--(lootCandidates[tmpidx].Count) <= 0)
                        {
                            lootCandidates.RemoveAt(tmpidx);
                        }*/
                    }

                }
            }
            return loot;
		}

        /// <summary>
        /// Generate exploration kill items for eligible mobs and add them to loot
        /// Items only drop from mobs in echoed camps
        /// </summary>
        /// <param name="loot">The existing loot list to add exploration items to</param>
        /// <param name="killedMob">The mob that was killed</param>
        /// <param name="killer">The killer (should be a player or player's pet)</param>
        public static void AddExplorationKillItems(List<DbItemTemplate> loot, GameNPC killedMob, GameObject killer)
        {
            if (killedMob == null || killer == null || loot == null)
                return;

            // Find the actual player (killer might be a pet)
            GamePlayer player = null;
            if (killer is GamePlayer gamePlayer)
            {
                player = gamePlayer;
            }
            else if (killer is GameNPC npc && npc.Brain is IControlledBrain controlledBrain)
            {
                player = controlledBrain.GetPlayerOwner();
            }

            if (player == null)
                return;

            // Check if this mob is in an echoed camp
            if (!EchoService.Instance.IsEchoed(killedMob) || killedMob.IsNamed)
                return;

            if (!Util.Chance(20)) return;
            // Check if this mob qualifies for exploration drops (rare mob check when enabled)
            // Named mobs are always eligible, non-named mobs must be rare
            //if (killedMob.CurrentZone != null && !MobDeathTrackingService.IsRareMob(killedMob.CurrentZone.ID, killedMob.Name) && !killedMob.IsNamed)
             //   return;

            // Create the exploration kill item
            ExplorationKillItem explorationItem = ExplorationKillItem.CreateFromMob(killedMob);
            if (explorationItem?.Template != null)
            {
                loot.Add(explorationItem.Template);
                
                // Notify player of the exploration reward
                player.Out.SendMessage($"You found an exploration trophy: {explorationItem.Name}!", 
                    eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Add zone exploration tomes to loot with 0.5% drop chance
        /// Monsters drop tomes for their current zone
        /// </summary>
        /// <param name="loot">The existing loot list to add zone tomes to</param>
        /// <param name="killedMob">The mob that was killed</param>
        /// <param name="killer">The killer (should be a player or player's pet)</param>
        public static void AddZoneTomeItems(List<DbItemTemplate> loot, GameNPC killedMob, GameObject killer)
        {
            if (killedMob == null || killer == null || loot == null)
                return;

            // Find the actual player (killer might be a pet)
            GamePlayer player = null;
            if (killer is GamePlayer gamePlayer)
            {
                player = gamePlayer;
            }
            else if (killer is GameNPC npc && npc.Brain is IControlledBrain controlledBrain)
            {
                player = controlledBrain.GetPlayerOwner();
            }

            if (player == null)
                return;

            // Check 0.5% drop chance
            double dropChance = killedMob.IsNamed ? 0.015 : 0.005;
            if (!Util.Chance(dropChance))
                return;

            // Get the zone where the mob was killed
            Zone mobZone = killedMob.CurrentZone;
            if (mobZone == null || string.IsNullOrEmpty(mobZone.Description) || mobZone.Description == "default")
                return;

            if (killedMob.CurrentRegionID == Keeps.DefaultKeepManager.DEFAULT_FRONTIERS_REGION)
                return;

            string tomeId =  $"zonetome_{mobZone.ID}";

            // Try to get the tome template from database
            DbItemTemplate tomeTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(tomeId);
            if (tomeTemplate != null)
            {
                loot.Add(tomeTemplate);
                
                // Notify player of the rare drop
                string tomeName = $"Tome of {mobZone.Description}";
                player.Out.SendMessage($"You found a rare zone tome: {tomeName}!", 
                    eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

	/// <summary>
	/// Container class for entries in the randomdroplist
	/// </summary>
	internal class LootEntry
	{
		/// <summary>
		/// Percent chance this entry drops. Fractional because a bonus that scales an existing
		/// chance rather than adding to it lands between whole points: a realm standing holder
		/// taking 5% more of a chance of 5 is on 5.25, which an integer would round straight back
		/// to the unmodified value. Whole numbers roll exactly as they always did.
		/// </summary>
		public readonly double Chance;
		public readonly DbItemTemplate ItemTemplate;
		public int Count;

		public LootEntry(double chance, DbItemTemplate item, int count)
		{
			Chance = chance;
			ItemTemplate = item;
			Count = count;
		}
	}
}