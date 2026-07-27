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
using DOL.Database;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace DOL.GS
{
	/// <summary>
	/// Enum of all crafting skill (related to client file)
	/// </summary>
	public enum eCraftingSkill : int
	{
		NoCrafting = 0,
		WeaponCrafting = 1,
		ArmorCrafting = 2,
		SiegeCrafting = 3,
		Alchemy = 4,
		MetalWorking = 6,
		LeatherCrafting = 7,
		ClothWorking = 8,
		GemCutting = 9,
		HerbalCrafting = 10,
		Tailoring = 11,
		Fletching = 12,
		SpellCrafting = 13,
		WoodWorking = 14,
		BasicCrafting = 15,
		_Last = 15,
	}

	public class SalvageMaterial
	{
		public SalvageMaterial(eRealm realm, SalvageMaterialType type, string id_nb, int tier)
		{
			this.Realm = realm;
			this.Id_nb = id_nb;
			this.Tier = tier;
			this.Type = type;
		}
        public eRealm Realm
		{
			get;
			set;
		}
		public string Id_nb
		{
			get;
			set;
		}
		public int Tier
		{
			get;
			set;
		}

		public SalvageMaterialType Type
		{
			get;
			set;
		}
    }
	public enum SalvageMaterialType
	{
		Cloth = 0,
		Leather = 1,
		Strips = 2,
		Wood = 3,
		Metal = 4,


	}
	/// <summary>
	/// Description r�sum�e de CraftingMgr.
	/// </summary>
	public class CraftingMgr
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// Hold all crafting skill
		/// </summary>
		protected static AbstractCraftingSkill[] m_craftingskills = new AbstractCraftingSkill[(int)eCraftingSkill._Last];

		private static readonly object m_craftedItemsCacheLock = new object();
		private static Dictionary<string, DbCraftedItem> m_craftedItemsByIdNb = new Dictionary<string, DbCraftedItem>(StringComparer.OrdinalIgnoreCase);
		private static Dictionary<eCraftingSkill, List<DbCraftedItem>> m_craftedItemsBySkill = new Dictionary<eCraftingSkill, List<DbCraftedItem>>();
		private static ConcurrentDictionary<(eCraftingSkill Skill, int MaxLevel, int MinLevel), List<DbCraftedItem>> m_craftedItemsBySkillLevelRange = new();
		private static bool m_craftedItemsCacheLoaded;

		/// <summary>
		/// get a crafting skill by the enum index
		/// </summary>
		/// <param name="skill"></param>
		/// <returns></returns>
		public static AbstractCraftingSkill getSkillbyEnum(eCraftingSkill skill)
		{
			if (skill == eCraftingSkill.NoCrafting) return null;
			return m_craftingskills[(int)skill - 1] as AbstractCraftingSkill;
        }
        public static string GetSkillFriendlyName(eCraftingSkill skill)
		{
			switch (skill)
			{
				case eCraftingSkill.ArmorCrafting:
					return "Armorcrafting";
                case eCraftingSkill.WeaponCrafting:
                    return "Weaponcrafting";
                case eCraftingSkill.SpellCrafting:
                    return "Spellcrafting";
                case eCraftingSkill.Tailoring:
                    return "Tailoring";
                default:
					return skill.ToString();
			}
		}

        /// <summary>
        /// Initialize the crafting system
        /// </summary>
        /// <returns></returns>
        public static bool Init()
		{
			// skill
			m_craftingskills[(int)eCraftingSkill.ArmorCrafting - 1] = new ArmorCrafting();
			m_craftingskills[(int)eCraftingSkill.Fletching - 1] = new Fletching();
			m_craftingskills[(int)eCraftingSkill.SiegeCrafting - 1] = new SiegeCrafting();
			m_craftingskills[(int)eCraftingSkill.Tailoring - 1] = new Tailoring();
			m_craftingskills[(int)eCraftingSkill.WeaponCrafting - 1] = new WeaponCrafting();

			m_craftingskills[(int)eCraftingSkill.ClothWorking - 1] = new ClothWorking();
			m_craftingskills[(int)eCraftingSkill.GemCutting - 1] = new GemCutting();
			m_craftingskills[(int)eCraftingSkill.HerbalCrafting - 1] = new HerbalCrafting();
			m_craftingskills[(int)eCraftingSkill.LeatherCrafting - 1] = new LeatherCrafting();
			m_craftingskills[(int)eCraftingSkill.MetalWorking - 1] = new MetalWorking();
			m_craftingskills[(int)eCraftingSkill.WoodWorking - 1] = new WoodWorking();
			m_craftingskills[(int)eCraftingSkill.BasicCrafting - 1] = new BasicCrafting();

			//Advanced skill
			m_craftingskills[(int)eCraftingSkill.Alchemy - 1] = new Alchemy();
			m_craftingskills[(int)eCraftingSkill.SpellCrafting - 1] = new SpellCrafting();

			ReloadCraftedItemCache();

			return true;
		}

		public static void ReloadCraftedItemCache()
		{
			List<DbCraftedItem> recipes = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();

			Dictionary<string, DbCraftedItem> craftedItemsByIdNb = recipes
				.Where(recipe => !string.IsNullOrWhiteSpace(recipe.Id_nb))
				.GroupBy(recipe => recipe.Id_nb, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(
					group => group.Key,
					group => group.OrderByDescending(recipe => recipe.CraftingLevel).First(),
					StringComparer.OrdinalIgnoreCase);

			Dictionary<eCraftingSkill, List<DbCraftedItem>> craftedItemsBySkill = recipes
				.GroupBy(recipe => (eCraftingSkill)recipe.CraftingSkillType)
				.ToDictionary(
					group => group.Key,
					group => group.OrderByDescending(recipe => recipe.CraftingLevel).ToList());

			lock (m_craftedItemsCacheLock)
			{
				Volatile.Write(ref m_craftedItemsByIdNb, craftedItemsByIdNb);
				Volatile.Write(ref m_craftedItemsBySkill, craftedItemsBySkill);
				Volatile.Write(ref m_craftedItemsBySkillLevelRange, new ConcurrentDictionary<(eCraftingSkill Skill, int MaxLevel, int MinLevel), List<DbCraftedItem>>());
				Volatile.Write(ref m_craftedItemsCacheLoaded, true);
			}
		}

		public static DbCraftedItem GetCraftedItemRecipeByIdNb(string idNb)
		{
			if (string.IsNullOrWhiteSpace(idNb))
				return null;

			EnsureCraftedItemCache();

			Dictionary<string, DbCraftedItem> recipesByIdNb = Volatile.Read(ref m_craftedItemsByIdNb);
			recipesByIdNb.TryGetValue(idNb, out DbCraftedItem recipe);
			return recipe;
		}

		public static DbCraftedItem FindCraftedItemForSkillLevel(eCraftingSkill skill, int maxLevel, int minLevel = 0)
		{
			EnsureCraftedItemCache();

			Dictionary<eCraftingSkill, List<DbCraftedItem>> recipesBySkill = Volatile.Read(ref m_craftedItemsBySkill);
			if (!recipesBySkill.TryGetValue(skill, out List<DbCraftedItem> recipes))
				return null;

			return recipes.FirstOrDefault(recipe => recipe.CraftingLevel <= maxLevel && recipe.CraftingLevel >= minLevel);
		}

		public static List<DbCraftedItem> FindCraftedItemsForSkillLevel(eCraftingSkill skill, int maxLevel, int minLevel = 0)
		{
			EnsureCraftedItemCache();

			ConcurrentDictionary<(eCraftingSkill Skill, int MaxLevel, int MinLevel), List<DbCraftedItem>> rangeCache = Volatile.Read(ref m_craftedItemsBySkillLevelRange);
			List<DbCraftedItem> cachedRecipes = rangeCache.GetOrAdd((skill, maxLevel, minLevel), key =>
			{
				Dictionary<eCraftingSkill, List<DbCraftedItem>> recipesBySkill = Volatile.Read(ref m_craftedItemsBySkill);
				if (!recipesBySkill.TryGetValue(key.Skill, out List<DbCraftedItem> recipes))
					return [];

				return recipes
					.Where(recipe => recipe.CraftingLevel <= key.MaxLevel && recipe.CraftingLevel >= key.MinLevel)
					.ToList();
			});

			return cachedRecipes.Count == 0 ? [] : new List<DbCraftedItem>(cachedRecipes);
		}

		private static void EnsureCraftedItemCache()
		{
			if (Volatile.Read(ref m_craftedItemsCacheLoaded))
				return;

			lock (m_craftedItemsCacheLock)
			{
				if (!Volatile.Read(ref m_craftedItemsCacheLoaded))
					ReloadCraftedItemCache();
			}
		}

		#region Global craft functions

		/// <summary>
		/// Return the crafting skill which created the item
		/// </summary>
		public static eCraftingSkill GetCraftingSkill(DbInventoryItem item)
		{
			return GetCraftingSkill(item.Object_Type);
        }
        public static eCraftingSkill GetCraftingSkill(int objectType)
        {

            switch (objectType)
            {
                case (int)eObjectType.Cloth:
                case (int)eObjectType.Leather:
                    return eCraftingSkill.Tailoring;

                case (int)eObjectType.Studded:
                case (int)eObjectType.Reinforced:
                case (int)eObjectType.Chain:
                case (int)eObjectType.Scale:
                case (int)eObjectType.Plate:
                    return eCraftingSkill.ArmorCrafting;

                // all weapon
                case (int)eObjectType.Axe:
                case (int)eObjectType.Blades:
                case (int)eObjectType.Blunt:
                case (int)eObjectType.CelticSpear:
                case (int)eObjectType.CrushingWeapon:
                case (int)eObjectType.Flexible:
                case (int)eObjectType.Hammer:
                case (int)eObjectType.HandToHand:
                case (int)eObjectType.LargeWeapons:
                case (int)eObjectType.LeftAxe:
                case (int)eObjectType.Piercing:
                case (int)eObjectType.PolearmWeapon:
                case (int)eObjectType.Scythe:
                case (int)eObjectType.Shield:
                case (int)eObjectType.SlashingWeapon:
                case (int)eObjectType.Spear:
                case (int)eObjectType.Sword:
                case (int)eObjectType.ThrustWeapon:
                case (int)eObjectType.TwoHandedWeapon:
                    return eCraftingSkill.WeaponCrafting;

                case (int)eObjectType.CompositeBow:
                case (int)eObjectType.Crossbow:
                case (int)eObjectType.Fired:
                case (int)eObjectType.Instrument:
                case (int)eObjectType.Longbow:
                case (int)eObjectType.RecurveBow:
                case (int)eObjectType.Staff:
                    return eCraftingSkill.Fletching;

                case (int)eObjectType.AlchemyTincture:
                case (int)eObjectType.Poison:
                    return eCraftingSkill.Alchemy;

                case (int)eObjectType.SpellcraftGem:
                    return eCraftingSkill.SpellCrafting;

                case (int)eObjectType.SiegeBalista:
                case (int)eObjectType.SiegeCatapult:
                case (int)eObjectType.SiegeCauldron:
                case (int)eObjectType.SiegeRam:
                case (int)eObjectType.SiegeTrebuchet:
                    return eCraftingSkill.SiegeCrafting;

                default:
                    return eCraftingSkill.NoCrafting;
            }
        }

        /// <summary>
        /// Return the crafting skill needed to work on the item
        /// </summary>
        public static eCraftingSkill GetSecondaryCraftingSkillToWorkOnItem(DbInventoryItem item)
		{
			if (item.PackageID == "trashloot")
			{
				return DOL.GS.SalvageCalc.TrashLootSalvageCalculator.GetCraftSkillForLoot(item);
            }
			switch (item.Object_Type)
			{
				case (int)eObjectType.Cloth:
					return eCraftingSkill.ClothWorking;

				case (int)eObjectType.Leather:
				case (int)eObjectType.Studded:
					return eCraftingSkill.LeatherCrafting;

				// all weapon
				case (int)eObjectType.Axe:
				case (int)eObjectType.Blades:
				case (int)eObjectType.Blunt:
				case (int)eObjectType.CelticSpear:
				case (int)eObjectType.CrushingWeapon:
				case (int)eObjectType.Flexible:
				case (int)eObjectType.Hammer:
				case (int)eObjectType.HandToHand:
				case (int)eObjectType.LargeWeapons:
				case (int)eObjectType.LeftAxe:
				case (int)eObjectType.Piercing:
				case (int)eObjectType.PolearmWeapon:
				case (int)eObjectType.Scythe:
				case (int)eObjectType.Shield:
				case (int)eObjectType.SlashingWeapon:
				case (int)eObjectType.Spear:
				case (int)eObjectType.Sword:
				case (int)eObjectType.ThrustWeapon:
				case (int)eObjectType.TwoHandedWeapon:
				// all other armor
				case (int)eObjectType.Chain:
				case (int)eObjectType.Plate:
				case (int)eObjectType.Reinforced:
				case (int)eObjectType.Scale:
					return eCraftingSkill.MetalWorking;

				case (int)eObjectType.CompositeBow:
				case (int)eObjectType.Crossbow:
				case (int)eObjectType.Fired:
				case (int)eObjectType.Instrument:
				case (int)eObjectType.Longbow:
				case (int)eObjectType.RecurveBow:
				case (int)eObjectType.Staff:
					return eCraftingSkill.WoodWorking;
				
				case (int)eObjectType.Magical:
					return getRealMagicalSecondary(item.Item_Type);

				default:
					return eCraftingSkill.NoCrafting;
			}
		}

		private static eCraftingSkill getRealMagicalSecondary(int itemType)
		{
			switch(itemType)
			{
                case (int)eInventorySlot.LeftRing:
                case (int)eInventorySlot.RightRing:
                case (int)eInventorySlot.LeftBracer:
                case (int)eInventorySlot.RightBracer:
                case (int)eInventorySlot.Jewelry:
                case (int)eInventorySlot.Neck:
					return eCraftingSkill.MetalWorking;
				case (int)eInventorySlot.Cloak:
					return eCraftingSkill.ClothWorking;
				case (int)eInventorySlot.Waist:
					return eCraftingSkill.LeatherCrafting;
				default:
					return eCraftingSkill.NoCrafting;
            }
		}

		/// <summary>
		/// Return the approximative craft level of the item
		/// </summary>
		public static int GetItemCraftLevel(DbInventoryItem item)
        {
            return Math.Max(1, (item.Level * 20) - 100);
            switch (item.Object_Type)
			{
				case (int)eObjectType.Cloth:
				case (int)eObjectType.Leather:
				case (int)eObjectType.Studded:
				case (int)eObjectType.Chain:
				case (int)eObjectType.Plate:
				case (int)eObjectType.Reinforced:
				case (int)eObjectType.Scale:
					{
						int baseLevel = 15 + item.Level * 20; // gloves
						switch (item.Item_Type)
						{
							case (int)eInventorySlot.HeadArmor: // head
								return baseLevel + 15;

							case (int)eInventorySlot.FeetArmor: // feet
								return baseLevel + 30;

							case (int)eInventorySlot.LegsArmor: // legs
								return baseLevel + 50;

							case (int)eInventorySlot.ArmsArmor: // arms
								return baseLevel + 65;

							case (int)eInventorySlot.TorsoArmor: // torso
								return baseLevel + 80;

							default:
								return baseLevel;
						}
					}

				case (int)eObjectType.Axe:
				case (int)eObjectType.Blades:
				case (int)eObjectType.Blunt:
				case (int)eObjectType.CelticSpear:
				case (int)eObjectType.CrushingWeapon:
				case (int)eObjectType.Flexible:
				case (int)eObjectType.Hammer:
				case (int)eObjectType.HandToHand:
				case (int)eObjectType.LargeWeapons:
				case (int)eObjectType.LeftAxe:
				case (int)eObjectType.Piercing:
				case (int)eObjectType.PolearmWeapon:
				case (int)eObjectType.Scythe:
				case (int)eObjectType.Shield:
				case (int)eObjectType.SlashingWeapon:
				case (int)eObjectType.Spear:
				case (int)eObjectType.Sword:
				case (int)eObjectType.ThrustWeapon:
				case (int)eObjectType.TwoHandedWeapon:

				case (int)eObjectType.CompositeBow:
				case (int)eObjectType.Crossbow:
				case (int)eObjectType.Fired:
				case (int)eObjectType.Instrument:
				case (int)eObjectType.Longbow:
				case (int)eObjectType.RecurveBow:
				case (int)eObjectType.Staff:
				case (int)eObjectType.Magical:
					return 15 + (item.Level - 1) * 20;

				default:
					return 0;
			}
		}

        #endregion


        public static int GetPlayerLevelForRecipe(int level)
        {
            //10 = 100
            return (level * 20) - 100;



            // (recipeLevel - 100) / 20
            /*
			 * 15 = -115 / 20 = -20
			 * 
			 * 200 = 5
			 * 
			 * 
			 */

        }


		public static long GetXPGainForRecipe(BTPlayer player, Recipe recipe, AbstractCraftingSkill skill)
        {
            var recipeLevel = recipe.Level;
			var playerLevel = player.Level;
            var con = skill.GetItemCon(player.GetCraftingSkillValue(skill.eSkill), recipeLevel);
			if (con < ConColor.Green) // no xp for items that are grey to your trade skill
			{
				return 0;
			}

			int pl = Math.Max(recipeLevel / 20, 1);
            if (pl > playerLevel)
			{
				pl = playerLevel;
			}

			// Intended to prevent people from always PLing their 1-20 toons and making it a ghost town
			// Players under 20 get xp as if killing greens
            if (playerLevel < Properties.CRAFTING_XP_PLAYER_LEVEL_BOTTOM_TIER)
            {
                var greenConMobLevel = CharacterConLevelGrid.GetLevelFromCharacterConLevel(player.Level, (int)ConColor.Green);
                if (pl > greenConMobLevel)
                    pl = greenConMobLevel;
            }
			// Players under 40 get axp as if kill blues
			else if (playerLevel < Properties.CRAFTING_XP_PLAYER_LEVEL_MIDDLE_TIER)
            {
                var blueConMobConLevel = CharacterConLevelGrid.GetLevelFromCharacterConLevel(player.Level, (int)ConColor.Blue);
                if (pl > blueConMobConLevel)
                    pl = blueConMobConLevel;
            }

			long xp = GameServer.ServerRules.GetExperienceForLiving(pl) * 2;

			// Apply modification based on base crafting time
			// We use the base crafting time, which is before any reductions from con, speed bonuses, etc.
			// Then we divide it by the base multiplier, because each tier (100, 200, etc) adds 1 second to the time.
			// By dividing it by the base multiplier, we can compare it to a single number and determine "this is fast" / "this is slow"
            double craftingTime = skill.GetBaseCraftingTime(player, recipe, out var baseMultiplier);
            if (baseMultiplier > 0)
                craftingTime /= baseMultiplier;

            craftingTime /= Properties.BASE_CRAFTING_TIME_FOR_XP_CALCULATION_SECS;

            // Examples:
            // Recipe 115 weapon (dagger) = 5 seconds (pre any bonuses etc)
            // Base multiplier = 2;
            // 5 / 2 = 2.5 seconds after factoring out increase from rank
            // 2.4 / 3 (base time) = .83% of xp

            // 315 weapon = 11s / base (4) = 2.75
            // 2.75 / 3 = 91%

            // 240 bow = 21s
            // Base multiplier = 3
            // 21 / 3 = 7
            // 7 / 3 = 2.33x

            // clamp the crafting speed multiplier between the min and max (0.5 and 3) to prevent too low or crazy high values we didn't anticipate.
            craftingTime = Math.Clamp(craftingTime, Properties.MIN_CRAFTING_XP_MULTIPLIER, Properties.MAX_CRAFTING_XP_MULTIPLIER);

            xp = (long)(xp * craftingTime);

            return xp;
		}


    }
}
