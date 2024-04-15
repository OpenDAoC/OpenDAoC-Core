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
using DOL.Database;
using DOL.Events;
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
            Console.WriteLine("LootList initialized!");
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

		public void AddRandom(int chance, DbItemTemplate loot, int count = 1)
		{
			LootEntry entry = new LootEntry(chance, loot, count);
			m_randomItemDrops.Add(entry);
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
			List<DbItemTemplate> loot = new List<DbItemTemplate>(m_fixedItemDrops.Count + DropCount);
			loot.AddRange(m_fixedItemDrops);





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
                //Console.WriteLine($"We have {m_randomItemDrops.Count} m_randomItemDrops, loot: {loot.Count} and DropCount {DropCount}");
                //Console.WriteLine("m_randomItemDrops.count " + m_randomItemDrops.Count);
                int lootCount = 0;
				if (string.IsNullOrEmpty(LootListID)) {
					LootListID = "";
				}

				string listDropsKey = $"{LootListID}_LATEST_DROPS";
				List<string> listDrops = _cache.Get<List<string>>(listDropsKey);
				if (listDrops == null)
					listDrops = new List<string>();

				int countToCheck = ItemListCount / 2;
				List<string> latestDrops = listDrops.Skip(listDrops.Count - countToCheck).ToList();
				/*
                Console.WriteLine(string.Join(',', latestDrops));

				//How many times has GetLoot() been called on this list?
				string listGenerationsKey = $"b{LootListID}_GENERATIONS";
				int totalListGeneratons = _cache.Get<int>(listGenerationsKey);
				Console.WriteLine($"--- totalListGeneratons: {totalListGeneratons} [{LootListID}] time: {GameLoop.GameLoopTime}");

				string listLastDropTimesKey = $"{LootListID}_LAST_DROPS";
                Dictionary<string, long> listLastDropTimes = _cache.Get<Dictionary<string, long>>(listLastDropTimesKey);
				if (listLastDropTimes == null)
					listLastDropTimes = new Dictionary<string, long>();

                foreach (LootEntry lootEntry in m_randomItemDrops)
				{
					if (!listLastDropTimes.ContainsKey(lootEntry.ItemTemplate.Id_nb))
						listLastDropTimes.Add(lootEntry.ItemTemplate.Id_nb, 0);
                }*/
				/*
                var highest = m_randomItemDrops.Max(a => listLastDropTimes[a.ItemTemplate.Id_nb]);
                foreach (LootEntry lootEntry in m_randomItemDrops.OrderBy(a => listLastDropTimes[a.ItemTemplate.Id_nb]))
                {
					/f*
                    if (latestDrops.Contains(lootEntry.ItemTemplate.Id_nb))
					{
						Console.WriteLine($"Nope, can't drop {lootEntry.ItemTemplate.Name}, already dropped too recently");
						continue;
					}fs*d/
					string itemCacheKey = $"bTOTAL_DROPS_{LootListID}_{lootEntry.ItemTemplate.Id_nb}";
                    int totalItemDrops = _cache.Get<int>(itemCacheKey);
					Console.WriteLine($"totalItemDrops {totalItemDrops} for {lootEntry.ItemTemplate.Id_nb} ({lootEntry.Chance}%)");

					double ratio = (double)totalItemDrops / (double)totalListGeneratons;
					if (ratio > ((double)lootEntry.Chance / 100))
					{

						//Console.WriteLine($"woah! {lootEntry.ItemTemplate.Name} droppin too much! {ratio}, lets chill");
						//continue;
                    }
                    if (lootEntry.Chance >= Util.Random(1, 100) && lootCount < DropCount)
					{
						//lootCandidates.Add(lootEntry);
                        loot.Add(lootEntry.ItemTemplate);
						listDrops.Add(lootEntry.ItemTemplate.Id_nb);
                        lootCount += 1;

						listLastDropTimes[lootEntry.ItemTemplate.Id_nb] = GameLoop.GameLoopTime;

                        _cache.Set(itemCacheKey, ++totalItemDrops);
                    }
				}*/
                // At this point, the candidate list is filled with items that passed
                // the %chance to drop, so we need to put DropCount of them into the return loot object.
                //
                // Initial control thought is to use the ArrayList.RemoveAt method and change the loop control
                // to include a check on lootCandidates.Count. This assumes that the removeAt function re-builds
                // the array and updates ArrayList.Count. If not, we'll be throwing exceptions like mad.

                // copy random winners to returned loot list

                /*
				if (lootCandidates.Count > 0)
				{
					for (int i = 0; i < DropCount && i < lootCandidates.Count; i++)
					{
                        loot.Add(lootCandidates[i].ItemTemplate);
                    }
					
					
					for (int i = 0; (i < DropCount && lootCandidates.Count != 0); i++)
					{
						int tmpidx = Util.Random(lootCandidates.Count - 1);
						loot.Add(lootCandidates[tmpidx].ItemTemplate);
						if (--(lootCandidates[tmpidx].Count) <= 0)
							lootCandidates.RemoveAt(tmpidx);
					}
					
				}*/
            }


            return loot;
		}

    }

	/// <summary>
	/// Container class for entries in the randomdroplist
	/// </summary>
	internal class LootEntry
	{
		public readonly int Chance;
		public readonly DbItemTemplate ItemTemplate;
		public int Count;

		public LootEntry(int chance, DbItemTemplate item, int count)
		{
			Chance = chance;
			ItemTemplate = item;
			Count = count;
		}
	}
}