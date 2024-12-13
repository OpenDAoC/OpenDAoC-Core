using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;
using DOL.Language;
using log4net;
using static System.Net.Mime.MediaTypeNames;

namespace DOL.GS
{
	/// <summary>
	/// AbstractCraftingSkill is the base class for all crafting skill
	/// </summary>
	public abstract class AbstractCraftingSkill
	{
		protected static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

		private bool finishedCraft = false; 
		#region Declaration
		/// <summary>
		/// the maximum possible range within a player has to be to a forge , lathe ect to craft an item
		/// </summary>
		public const int CRAFT_DISTANCE = 512;

		/// <summary>
		/// The icone number used by this craft.
		/// </summary>
		private byte m_icon;

		/// <summary>
		/// The name show for this craft.
		/// </summary>
		private string m_name;

		/// <summary>
		/// The crafting skill id of this craft
		/// </summary>
		private eCraftingSkill m_eskill;

		/// <summary>
		/// The player currently crafting
		/// </summary>
		public const string PLAYER_CRAFTER = "PLAYER_CRAFTER";

		/// <summary>
		/// The recipe being crafted
		/// </summary>
		public const string RECIPE_BEING_CRAFTED = "RECIPE_BEING_CRAFTED";

		/// <summary>
		/// The list of raw materials for the recipe beign crafted
		/// </summary>
		public const string RECIPE_RAW_MATERIAL_LIST = "RECIPE_RAW_MATERIAL_LIST";

		public const int subSkillCap = 1300;

		public virtual string CRAFTER_TITLE_PREFIX
		{
			get
			{
				return string.Empty;
			}
		}
		public eCraftingSkill eSkill
		{
			get
			{
				return m_eskill;
			}
			set
			{
				m_eskill = value;
			}
		}
		public byte Icon
		{
			get
			{
				return m_icon;
			}
			set
			{
				m_icon = value;
			}
		}
		public string Name
		{
			get
			{
				return m_name;
			}
			set
			{
				m_name = value;
			}
		}
		#endregion

		#region First call function and callback
		public virtual void CraftItem(GamePlayer player, Recipe recipe)
		{
			if (!CanPlayerStartToCraftItem(player, recipe))
            {
                return;
			}

			if (player.IsCrafting)
            {
                StopCraftingCurrentItem(player, recipe.Product);
				return;
			}

			

			int craftingTime = GetCraftingTime(player, recipe);
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
				craftingTime = 0;
            }
            var chanceToMakeItem = CalculateChanceToMakeItem(player, recipe.Level);
			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.BeginWork", recipe.Product.Name, chanceToMakeItem.ToString()), eChatType.CT_Missed, eChatLoc.CL_SystemWindow);
			if (craftingTime > 0)
			{
				player.Out.SendTimerWindow(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.CurrentlyMaking", recipe.Product.Name), craftingTime);


				player.Stealth(false);
			}

			//StartCraftingTimerAndSetCallBackMethod(player, recipe, craftingTime);
			player.craftComponent.StartCraft(recipe, this, craftingTime);
		}

		protected virtual void StartCraftingTimerAndSetCallBackMethod(GamePlayer player, Recipe recipe, int craftingTime)
        {
			//player.CraftTimer = new ECSGameTimer(player);
			//player.CraftTimer.Callback = new ECSGameTimer.ECSTimerCallback(MakeItem);
			//player.CraftTimer.Properties.setProperty(PLAYER_CRAFTER, player);
			//player.CraftTimer.Properties.setProperty(RECIPE_BEING_CRAFTED, recipe);
			//player.CraftTimer.Start(craftingTime * 1000);
		}

		protected virtual void StopCraftingCurrentItem(GamePlayer player, DbItemTemplate itemToCraft)
		{
			//player.CraftTimer.Stop();
			player.craftComponent.StopCraft();
			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.StopWork", itemToCraft.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		protected virtual bool CanPlayerStartToCraftItem(GamePlayer player, Recipe recipe)
		{
			
			player.TempProperties.SetProperty(CraftAction.RECIPE_TO_CRAFT_PROPERTY, recipe);
			
			if (!GameServer.ServerRules.IsAllowedToCraft(player, recipe.Product))
			{
				return false;
			}
			if (!CheckForTools(player, recipe))
            {
                return false;
			}

            if (!CheckSecondCraftingSkillRequirement(player, recipe))
            {
                return false;
			}

            if (!CheckRawMaterials(player, recipe))
            {
                return false;
            }

            if (player.IsMoving || player.IsStrafing)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.MoveAndInterrupt"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

            if (player.InCombat)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.CantCraftInCombat"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}
			
			if (player.IsCasting)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.CantCraftCasting"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
            }


            return true;
		}

		#endregion

		#region Requirement check

		protected virtual bool CheckForTools(GamePlayer player, Recipe recipe)
		{
			return true;
		}

		public virtual bool CheckSecondCraftingSkillRequirement(GamePlayer player, Recipe recipe)
        {
			int minimumLevel = GetSecondaryCraftingSkillMinimumLevel(recipe);

			if (minimumLevel <= 0)
				return true; // no requirement needed

			foreach (var ingredient in recipe.Ingredients)
			{
				DbItemTemplate material = ingredient.Material;

				switch (material.Model)
				{
					case 522:   //"cloth square"
					case 537:   //"heavy thread"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.ClothWorking) < minimumLevel)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckSecondCraftingSkillRequirement.NoClothworkingSkill", minimumLevel, material.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
							break;
						}

					case 521:   //"leather square"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.LeatherCrafting) < minimumLevel)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckSecondCraftingSkillRequirement.NoLeathercraftingSkill", minimumLevel, material.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
							break;
						}

					case 519:   //"metal bars"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.MetalWorking) < minimumLevel)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckSecondCraftingSkillRequirement.NoMetalworkingSkill", minimumLevel, material.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
							break;
						}

					case 520:   //"wooden boards"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.WoodWorking) < minimumLevel)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckSecondCraftingSkillRequirement.NoWoodworkingSkill", minimumLevel, material.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
							break;
						}
				}
			}
			return true;
		}

		public virtual bool CheckRawMaterials(GamePlayer player, Recipe recipe)
        {
			if (player.IsSimulatedPlayer) return true;
			ArrayList missingMaterials = null;

			long totalPrice = 0;
			lock (player.Inventory.LockObject)
			{
				foreach (var ingredient in recipe.Ingredients)
				{
					DbItemTemplate material = ingredient.Material;

					totalPrice += material.Price * ingredient.Count;

					bool result = false;
					int count = ingredient.Count;

					foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
					{
						if (item != null && item.Name == material.Name)
						{
							if (item.Count >= count)
							{
								result = true;
								break;
							}
							else
							{
								count -= item.Count;
							}
						}
					}

					if (result == false)
					{
						if (missingMaterials == null)
						{
							missingMaterials = new ArrayList(5);
						}

						missingMaterials.Add("(" + count + ") " + material.Name);
					}
				}

				if (missingMaterials != null && player.Client.Account.PrivLevel == (uint)ePrivLevel.Player)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckRawMaterial.NoIngredients", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CheckRawMaterial.YouAreMissing", recipe.Product.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					foreach (string materialName in missingMaterials)
					{
						player.Out.SendMessage(materialName, eChatType.CT_Important, eChatLoc.CL_ChatWindow);
					}

					return false;
				}

				return true;
			}
		}

		#endregion

		#region Gain points
		public virtual void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			foreach (var ingredient in recipe.Ingredients)
			{
				DbItemTemplate template = ingredient.Material;

				switch (template.Model)
				{
					case 522:   //"cloth square"
					case 537:   //"heavy thread"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.ClothWorking) < subSkillCap)
							{
								player.GainCraftingSkill(eCraftingSkill.ClothWorking, 1);
							}
							break;
						}

					case 521:   //"leather square"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.LeatherCrafting) < subSkillCap)
							{
								player.GainCraftingSkill(eCraftingSkill.LeatherCrafting, 1);
							}
							break;
						}

					case 519:   //"metal bars"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.MetalWorking) < subSkillCap)
							{
								player.GainCraftingSkill(eCraftingSkill.MetalWorking, 1);
							}
							break;
						}

					case 520:   //"wooden boards"
						{
							if (player.GetCraftingSkillValue(eCraftingSkill.WoodWorking) < subSkillCap)
							{
								player.GainCraftingSkill(eCraftingSkill.WoodWorking, 1);
							}
							break;
						}
				}
				
			}
			player.Out.SendUpdateCraftingSkills();
		}
		#endregion

		#region Use materials and created crafted item
		public virtual bool RemoveUsedMaterials(GamePlayer player, Recipe recipe)
		{
			if (player.IsSimulatedPlayer) return true;
			Dictionary<int, int?> dataSlots = new Dictionary<int, int?>(10);

			lock (player.Inventory.LockObject)
			{
				foreach (var ingredient in recipe.Ingredients)
				{
					DbItemTemplate template = ingredient.Material;

					bool result = false;
					int count = ingredient.Count;

					foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
					{
						if (item != null && item.Name == template.Name)
						{
							if (item.Count >= count)
							{
								if (dataSlots.ContainsKey(item.SlotPosition))
								{
									//dupe ingredients fix
									result = true;
									break; 
								}
								if (item.Count == count)
								{
									dataSlots.Add(item.SlotPosition, null);
								}
								else
								{
									dataSlots.Add(item.SlotPosition, count);
								}
								result = true;
								break;
							}
							else
							{
								dataSlots.Add(item.SlotPosition, null);
								count -= item.Count;
							}
						}
					}
					if (result == false)
					{
						return false;
					}
				}
			}

			player.Inventory.BeginChanges();
			Dictionary<int, int?>.Enumerator enumerator = dataSlots.GetEnumerator();
			while (enumerator.MoveNext())
			{
				KeyValuePair<int, int?> de = enumerator.Current;
				DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)de.Key);
				if (item != null)
				{
					if (!de.Value.HasValue)
					{
						player.Inventory.RemoveItem(item);
					}
					else
					{
						player.Inventory.RemoveCountFromStack(item, de.Value.Value);
					}
					InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, item.Template, de.Value.HasValue ? de.Value.Value : item.Count);
				}
			}
			player.Inventory.CommitChanges();

			return true;//all raw material removed and item created
		}

		public virtual void BuildCraftedItem(GamePlayer player, Recipe recipe)
		{
			var product = recipe.Product;

			Dictionary<int, int> changedSlots = new Dictionary<int, int>(5); // key : > 0 inventory ; < 0 ground || value: < 0 = new item count; > 0 = add to old

			lock (player.Inventory.LockObject)
			{
				int count = product.PackSize < 1 ? 1 : product.PackSize;
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item == null)
						continue;

					if (item.Name.Equals(product.Name) == false)
						continue;
					/*
					if (item.Id_nb.Equals(product.Id_nb) == false)
						continue;*/

					if (!item.IsStackable) continue;

					if (item.Count >= product.MaxCount)
						continue;

					int countFree = item.MaxCount - item.Count;
					if (count > countFree)
					{
						changedSlots.Add(item.SlotPosition, countFree); // existing item should be changed
						count -= countFree;
					}
					else
					{
						changedSlots.Add(item.SlotPosition, count); // existing item should be changed
						count = 0;
						break;
					}
				}

				if (count > 0) // Add new object
				{
					eInventorySlot firstEmptySlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
					if (firstEmptySlot == eInventorySlot.Invalid)
					{
						changedSlots.Add(-1, -count); // Create the item on the ground
					}
					else
					{
						changedSlots.Add((int)firstEmptySlot, -count); // Create the item in the free slot
					}
					count = 0;
				}
			}
			
			DbInventoryItem newItem = null;

			player.Inventory.BeginChanges();

			Dictionary<int, int>.Enumerator enumerator = changedSlots.GetEnumerator();
			while (enumerator.MoveNext())
			{
				KeyValuePair<int, int> slot = enumerator.Current;
				int countToAdd = slot.Value;
				if (countToAdd > 0)	// Add to exiting item
				{
					newItem = player.Inventory.GetItem((eInventorySlot)slot.Key);
					if (newItem != null && player.Inventory.AddCountToStack(newItem, countToAdd))
					{
						InventoryLogging.LogInventoryAction("(craft)", player, eInventoryActionType.Other, newItem.Template, countToAdd);
						// count incremented, continue with next change
						continue;
					}
				}

				if (recipe.IsForUniqueProduct == false)
				{
					newItem = GameInventoryItem.Create(product);
				}
				else
				{
					DbItemUnique unique = new DbItemUnique(product);
					newItem = GameInventoryItem.Create(unique);
					newItem.Quality = GetQuality(player, recipe.Level);
				}

				newItem.IsCrafted = true;
				newItem.Creator = player.Name;
				newItem.Count = -countToAdd;

				if (slot.Key > 0)	// Create new item in the backpack
				{
					player.Inventory.AddItem((eInventorySlot)slot.Key, newItem);
					InventoryLogging.LogInventoryAction("(craft)", player, eInventoryActionType.Craft, newItem.Template, newItem.Count);
				}
				else					// Create new item on the ground
				{
					player.CreateItemOnTheGround(newItem);
					player.Out.SendDialogBox(eDialogCode.SimpleWarning, 0, 0, 0, 0, eDialogType.Ok, true, LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.BackpackFull", product.Name));
				}
			}

			player.Inventory.CommitChanges();

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.Successfully", product.Name, newItem.Quality), eChatType.CT_Missed, eChatLoc.CL_SystemWindow);

			if (recipe.IsForUniqueProduct && newItem.Quality == 100)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.Masterpiece"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				player.Out.SendPlaySound(eSoundType.Craft, 0x04);
			}
			else
			{
				player.Out.SendPlaySound(eSoundType.Craft, 0x03);
			}
			
		}

		#endregion

		#region Calcul functions
		public virtual int CalculateChanceToMakeItem(GamePlayer player, int craftingLevel)
        {
			int con = GetItemCon(player.GetCraftingSkillValue(m_eskill), craftingLevel);
			if (con < -3)
				con = -3;
			if (con > 3)
				con = 3;

			int value = 0;
			switch (con)
			{
				// Chance to MAKE ! (100 - chance to fail)
				case -3:
                    value = 100;
					break;
				case -2:
                    value = 100;
                    break;
                case -1:
                    value = 100;
                    break;
                case 0:
                    value = 100 - 8;
                    break;
                case 1:
                    value = 100 - 16;
                    break;
                case 2:
                    value = 100 - 32;
                    break;
                case 3:
                    value = 0;
                    break;
                default:
                    value = 0;
                    break;
            }
            if (player is BTPlayer btp)
            {
                int rhTier = btp.GetRealmHonorSkillTier(ERealmHonorSkills.Artisan_IncreaseCraftSuccess);
                if (rhTier > 0)
                {
					value += rhTier *= 3;
					if (value > 100) value = 100;
                }
            }
			return value;

        }

		/// <summary>
		/// Calculate chance to gain point
		/// </summary>
		public virtual int CalculateChanceToGainPoint(GamePlayer player, int recipeLevel)
		{
			int con = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipeLevel);
			if (con < -3)
				con = -3;
			if (con > 3)
				con = 3;
			int chance;

			switch (con)
			{
				case -3:
					return 0;
				case -2:
					chance = 15;
					break;
				case -1:
					chance = 30;
					break;
				case 0:
					chance = 45;
					break;
				case 1:
					chance = 55;
					break;
				case 2:
					chance = 65;
					break;
				case 3:
					return 0;
				default:
					return 0;
			}

			// In capital cities bonuses to crafting apply (patch 1.86)
			if (player.CurrentRegion.IsCapitalCity)
			{
				chance += player.CraftingSkillBonus;

				if (chance < 0)
					chance = 0;
				if (chance > 100)
					chance = 100;
			}

			return chance;
		}
		public virtual int GetCraftingTime(GamePlayer player, Recipe recipe)
		{
			if ((ePrivLevel) player.Client.Account.PrivLevel >= ePrivLevel.GM)
				return 0;

			double baseMultiplier = (recipe.Level / 100) + 1;
			if (baseMultiplier < 1) baseMultiplier = 1;

			ushort materialsCount = 0;
			foreach (var ingredient in recipe.Ingredients)
			{
				var countMod = ingredient.Count;
				if (countMod > 100) countMod /= 10;
				materialsCount += (ushort)countMod;
			}

			var divisorMod = 4;
			var loyalDays = LoyaltyManager.GetPlayerRealmLoyalty(player).Days;
			if ( loyalDays > 30) divisorMod++;
			if ( loyalDays > 20) divisorMod++;
			if ( loyalDays > 10) divisorMod++;
			int craftingTime = (int)(baseMultiplier * materialsCount / divisorMod);

			// Player does check for capital city bonus as well
			craftingTime = (int)(craftingTime / player.CraftingSpeed);

			craftingTime = (int)(craftingTime * (1 - (.05 * RelicMgr.GetRelicCount(player.Realm))));

			//keep bonuses reduction in crafting time
			if (Keeps.KeepBonusMgr.RealmHasBonus(DOL.GS.Keeps.eKeepBonusType.Craft_Timers_5, (eRealm)player.Realm))
				craftingTime = (int)(craftingTime / 1.05);
			else if (Keeps.KeepBonusMgr.RealmHasBonus(DOL.GS.Keeps.eKeepBonusType.Craft_Timers_3, (eRealm)player.Realm))
				craftingTime = (int)(craftingTime / 1.03);

			int con = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipe.Level);
			double mod = 1.0;
			switch (con)
			{
				case -3:
					mod = 0.4;
					break;
				case -2:
					mod = 0.6;
					break;
				case -1:
					mod = 0.8;
					break;
				case 0:
					mod = 1.0;
					break;
				case 1:
					mod = 1.0;
					break;
				case 2:
					mod = 1.0;
					break;
				case 3:
					mod = 1.0;
					break;
			}

			craftingTime = (int)(craftingTime * mod);

			var maxCraftingTime = Properties.MAX_CRAFT_TIME;

			if (craftingTime < 1)
				craftingTime = 1;
			else if (maxCraftingTime > 0 && craftingTime > maxCraftingTime)
				craftingTime = maxCraftingTime;
			
			if (player.Client.Account.PrivLevel > 1)
			{
				player.Out.SendMessage($"[DEBUG] Crafting time: {craftingTime}s", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			if (player is BTPlayer btp)
			{
				int rhTier = btp.GetRealmHonorSkillTier(ERealmHonorSkills.Artisan_IncreaseCraftingSpeed);
				if (rhTier > 0)
				{
					Console.WriteLine($"Before {craftingTime} rhTier {rhTier}");
					var tt = (1 + ((double)rhTier * 0.25));
					Console.WriteLine(tt);
					 
                    craftingTime = (int)(craftingTime / (1 + (rhTier * 0.25)));
                    Console.WriteLine($"after {craftingTime}");
                }

            }
			return craftingTime;
		}

		public virtual int GetSecondaryCraftingSkillMinimumLevel(Recipe recipe)
		{
			return 0;
		}

		/// <summary>
		/// Calculate crafted item quality
		/// </summary>
		private int GetQuality(GamePlayer player, int recipeLevel)
		{
            // 2% chance to get masterpiece, 1:6 chance to get 94-99%, if legendary or if grey con
            // otherwise moving the most load towards 94%, the higher the item con to the crafter skill
            //1.87 patch raises min quality to 96%

            int masterpieceChance = 2;
            if (player is BTPlayer btp)
            {
                int rhTier = btp.GetRealmHonorSkillTier(ERealmHonorSkills.Artisan_IncreaseChanceMasterpiece);
                if (rhTier > 0)
                {
                    masterpieceChance += rhTier;
                }
            }

            // legendary
            if (player.GetCraftingSkillValue(m_eskill) >= 1000)
			{
                if (Util.Chance(masterpieceChance))
				{
					return 100;	// 2% chance for master piece
				}
				return 96 + Util.Random(3);
			}

			int delta = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipeLevel);
			if (delta < -2)
			{
				if (Util.Chance(masterpieceChance))
					return 100; // grey items get 2% chance to be master piece
				return 96 + Util.Random(3); // handle grey items like legendary
			}

			// this is a type of roulette selection, imagine a roulette wheel where all chances get different sized
			// fields where the ball can drop, the bigger the field, the bigger the chance
			// field size is modulated by item con and can be also 0

			// possible chance allocation scheme for yellow item
			// 99:
			// 98:
			// 97: o
			// 96: oo
			// where one 'o' marks 100 size, this example results in 10% chance for yellow items to be 97% quality

			delta = delta * 100;

			int[] chancePart = new int[4]; // index ranges from 96%(0) to 99%(5)
			int sum = 0;
			for (int i = 0; i < 4; i++)
			{
				chancePart[i] = Math.Max((4 - i) * 100 - delta, 0);	// 0 minimum
				sum += chancePart[i];
			}

			// selection
			int rand = Util.Random(sum);
			for (int i = 3; i >= 0; i--)
			{
				if (rand < chancePart[i])
					return 96 + i;
				rand -= chancePart[i];
			}

			// if something still not clear contact Thrydon/Blue

			return 96;
		}


		/// <summary>
		/// get item con color compared to crafters skill
		/// </summary>
		/// <param name="crafterSkill"></param>
		/// <param name="itemCraftingLevel"></param>
		/// <returns>-3 grey, -2 green, -1 blue, 0 yellow, 1 orange, 2 red, 3 purple</returns>
		public int GetItemCon(int crafterSkill, int itemCraftingLevel)
		{
			int diff = itemCraftingLevel - crafterSkill;
			if (diff <= -50)
				return -3; // grey
			else if (diff <= -31)
				return -2; // green
			else if (diff <= -11)
				return -1; // blue
			else if (diff <= 0)
				return 0; // yellow
			else if (diff <= 19)
				return 1; // orange
			else if (diff <= 49)
				return 2; // red
			else
				return 3; // impossible
		}
        #endregion


        public virtual EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false)
        {

            string crafterName = EnhancementManager.GetCrafterName(this.eSkill);
			var error = CanEnhanceItem(player, weapon, false, silent);
            if (error != eEnhancementError.None)
            {
                return new EnhancementPreviewResponse()
                {
                    Error = error.GetStringValue()
                };
            }
            SalvageCalculator calc = new SalvageCalculator();
            SalvageReturn salvage = calc.GetSalvage(player, weapon, true);

            // List<DbInventoryItem> tradeItems = player.TradeWindow.TradeItems.ToList();
            //List<DbInventoryItem> tradeItems = player.TradeWindow.TradeItems.ToList();
            //List<SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();
            var inventoryBars = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => EnhancementManager.SALVAGE_MATERIALS.Exists(A => a.Id_nb == A.Id_nb && A.Realm == player.Realm && (int)A.Type == salvage.MaterialType)).ToList();

/*
			var tests = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).ToList();
			foreach ( var test in tests )
			{
				foreach (var mat in EnhancementManager.SALVAGE_MATERIALS)
				{
					if ((int)mat.Realm != test.Realm) continue;
					if (test.Id_nb != "arcanite_metal_bars" && mat.Id_nb != "arcanite_metal_bars") continue;
					if (mat.Type == (SalvageMaterialType)salvage.MaterialType)
					{
						continue;
					}
                    if (mat.Type == (SalvageMaterialType)salvage.MaterialType)
					{
                        Console.WriteLine($"Hittt");
					}
					Console.WriteLine($"{test.Id_nb} v mat: {mat.Id_nb} equals?:{test.Id_nb == mat.Id_nb}, realm: {test.Realm} vs realm:{mat.Realm}");
				}
			} */
            //List <SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => inventoryIdNbs.ContainsKey(A.Id_nb) && A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();

            /*
            DbInventoryItem bars = tradeItems.Where(a => validSalvageMats.Where(b => b.Id_nb == a.Id_nb).FirstOrDefault() != null && a.Count >= salvage.Count).FirstOrDefault();
            if (bars == null)
            {
                string str = $"You are missing materials, you can use one of the following:\n";
                foreach (var mat in validSalvageMats)
                {
                    DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(mat.Id_nb);
                    str += $" {salvage.Count} {item.Name}\n";
                }
                player.Out.SendMessage(str, eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return new EnhancementPreviewResponse()
                {
                    Error = str
                };
            }*/

            //SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
            List<EnhancementPreview> previews = new List<EnhancementPreview>();

            bool boughtOrCrafted = MerchantData.IsSoldOnMerchant(weapon) || weapon.IsCrafted;
            var potentialMaterials = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && (int)a.Type == salvage.MaterialType).ToList();
            foreach (SalvageMaterial bars in potentialMaterials.OrderBy(a => a.Tier))
            {
                DbItemTemplate barsDbItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(bars.Id_nb);
                //SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
              //  DbInventoryItem item = inventoryBars.Where(a => a.Id_nb == bars.Id_nb).FirstOrDefault();
                List< DbInventoryItem> materialItems = inventoryBars.Where(a => a.Id_nb == bars.Id_nb).ToList();


                int playerCraftSkill = player.GetCraftingSkillValue(eSkill);
                int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100) + 1;
                if (playerCraftSkillTier > 9) playerCraftSkillTier = 9;

                int combinedTier = (int)Math.Floor(((double)playerCraftSkillTier + (double)bars.Tier) / 2);
                if (combinedTier > 9) combinedTier = 9;


                int itemCraftSkill = weapon.Level * 20;
				
                int itemTier = EnhancementManager.GetSkillTier(itemCraftSkill);
				if (itemTier > 9) itemTier = 9;

                //combinedTier = 5
                //itemTier = 2
                //effectiveTierDifference = 3
                //effectiveTierDifference2 = -3
                //10 - (-3) = 13


                //combinedTier = 0
                //itemTier = 2
                //effectiveTierDifference = -2
                //effectiveTierDifference2 = 2

                //int effectiveTierDifference = combinedTier - itemTier;
                int effectiveTierDifference = itemTier - combinedTier;


                int points = (10 - effectiveTierDifference);
                if (itemTier < playerCraftSkillTier - 1)
                {
                    points = 0;
                }
                if (points > 10)
                {
					if (!silent)
					{
						player.Out.SendMessage($"[Tip] You can use lower value materials in order to gain the same amount of craft skill points!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					}
                    points = 10;
                }
                if (boughtOrCrafted)
                {
                    points = points / 5;
                }
                else
                { 
                }

                long xp = CraftingMgr.GetXPGainForRecipe(weapon.Level * 20, player.Level) * 5;
				if (boughtOrCrafted)
				{
					xp = 0;
				}
                if (player.Group != null)
                {
                    xp = xp / player.Group.GetPlayersInTheGroup().Count;
                }
                long currentLevelExperience = player.GetExperienceValueForLevel(player.Level + 1) - player.GetExperienceValueForLevel(player.Level);
                long maxXp = currentLevelExperience / 5;

                if (xp > maxXp)
                {
                    xp = maxXp;
                }

                long maxEnhanceExpThisLevel = currentLevelExperience / 2;
                if (player.Settings.EnhanceExpThisLevel + xp > maxEnhanceExpThisLevel)
                {
                    xp = maxEnhanceExpThisLevel - player.Settings.EnhanceExpThisLevel;
					if (!silent)
					{
						player.Out.SendMessage($"You have reached the maximum amount of experience you can gain from enhancing for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
					}
                }
                long maxXpGain = GameServer.ServerRules.GetExperienceForLiving(player.Level) * 1;
				if (xp > maxXpGain) xp = maxXpGain;
                if (xp < 0) xp = 0;

                int neededBars = salvage.Count;
				if (eSkill == eCraftingSkill.Alchemy || eSkill == eCraftingSkill.SpellCrafting)
					neededBars *= 2;

				 
				double expPercentage = (double)xp / (double)currentLevelExperience;
                EnhancementPreview preview = new EnhancementPreview()
                {
                    BarsId = bars.Id_nb,
                    BarsCount = materialItems.Sum(a => a.Count),
                    BarsNeeded = neededBars,
                    Skill = eSkill,
                    ExpReward = xp,
					ExpPercentage = expPercentage,
                    Points = points,
                    Tier = bars.Tier,
                    CombinedTier = combinedTier,
                    ItemTier = itemTier,
                    EffectiveTierDifference = effectiveTierDifference,
                    Name = barsDbItem.Name,
                    Model = barsDbItem.Model
                };
                if (inclBars)
                {
                    preview.Bars = materialItems;
                    preview.Salvage = salvage;
                }
                previews.Add(preview);
            }
            EnhancementPreviewResponse response = new EnhancementPreviewResponse()
            {
                Skill = eSkill,
                CrafterName = crafterName,
                Previews = previews.OrderByDescending(a => a.Tier).ToList()

            };

            return response;
        }
		public virtual bool HasItemCraftSkillCheck
		{
			get
			{
				return true;
			}
		}
        public virtual eEnhancementError CanEnhanceItem(GamePlayer player, DbInventoryItem item, bool ignoreCraftCheck = false, bool silent = false)
        {
            string crafterName = EnhancementManager.GetCrafterName(eSkill);
            if (item.Description.Contains($"Upgraded by {crafterName}"))
            {
                return eEnhancementError.AlreadyEnhanced;
            }
            if (item.Level >= 45)
            { 
				return eEnhancementError.ItemTooHighLevel;

            }

            if (item.OwnerID != player.ObjectId)
            {
				if (!silent)
				{
					player.Out.SendMessage($"This item is no longer yours!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
                return eEnhancementError.NoLongerYours;
            }
            if (item.Level > player.Level + 10)
            {
				if (!silent)
				{
					player.Out.SendMessage($"This item is too powerful for you to enhance!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
                return eEnhancementError.TooPowerful;
            }
            if (item.Level < 1)
            {
				if (!silent)
				{
					player.Out.SendMessage($"This item can not be enhanced", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
                return eEnhancementError.CanNotBeEnhanced;
            }

            eCraftingSkill itemCraftSkill = CraftingMgr.GetCraftingSkill(item);
            if (itemCraftSkill != eSkill && ignoreCraftCheck == false && HasItemCraftSkillCheck)
            {
				if (!silent)
				{
					player.Debug($"You need {itemCraftSkill} to enhance this item");
					player.Out.SendMessage($"You are not trained to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
                return eEnhancementError.NotTrained;
            }


            int itemCraftSkillLevel = item.Level * 20;
            int playerCraftSkillLevel = player.GetCraftingSkillValue(itemCraftSkill);
			if (!silent)
			{
				player.Debug($"itemCraftraft: {itemCraftSkillLevel}, playerCraft: {playerCraftSkillLevel}");
			}

            int itemTier = EnhancementManager.GetSkillTier(itemCraftSkillLevel);
            int playerTier = EnhancementManager.GetSkillTier(playerCraftSkillLevel);
            int diff = 5 - (itemTier - playerTier);
			if (!silent)
			{
				player.Debug($"itemTier: {itemTier}, playerTier: {playerTier}, diff: {diff}");
			}

            //Level 25 item = 500
            //Player has 300 

            //Item = 500 (lvl 25), Player = 500.   Gap  = 5
            //Item = 500 (lvl 25), Player = 300.   Gap = 3
            //Item = 1000 (lvl 50), Player = 50.   Gap = (5 - (10 - 0)) =  (5 - 10) = -5


            //Gap = 5 - (Item - Player)


            return eEnhancementError.None;
        }


        public virtual EnhancementResult HandleEnhancement(BTPlayer player, GameInventoryItem weapon, List<eCraftingSkill> secondarySkills, string barsId)
        {
            EnhancementPreviewResponse previewResponse = PreviewEnhancement(player, weapon, true);
            if (!string.IsNullOrEmpty(previewResponse.Error))
            {
                Console.WriteLine($"Enhancement Error: {previewResponse.Error}");
                return null;
            }
            EnhancementPreview preview = previewResponse.Previews.Where(a => a.BarsId == barsId).FirstOrDefault();
            if (preview == null)
            {
                player.Out.SendMessage($"Something went very wrong", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return null;
            }
            if (preview.BarsCount < preview.BarsNeeded)
            {
                player.Out.SendMessage($"You don't have enough materials! You have {preview.BarsCount}, you need {preview.BarsCount}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return null;
            }



            player.Inventory.RemoveItem(weapon);
			// player.Inventory.RemoveCountFromStack(preview.Bars, preview.BarsNeeded);
			int removedSoFar = 0;
            foreach (var bars in preview.Bars)
			{
				int countToRemove = preview.BarsNeeded;
				if (countToRemove > bars.Count)
				{
					countToRemove = bars.Count;
                }
				removedSoFar += countToRemove;

                player.Inventory.RemoveCountFromStack(bars, countToRemove);
				if (removedSoFar >= preview.BarsNeeded) break;
			}
            DbItemUnique unique = new DbItemUnique(weapon.Template);


			//bool canImproveItem = EnhancementManager.CanImproveItem(player, weapon, craftSkill, out tierGap);






			/*
             * 30 Weaponcraft, Item level 22
             *      playerCraftTier: 1
             *      itemTier: 4
             *      combinedTier: 2
             *      effectiveTierDifference: -2
             *      oldpts: 8
             *      pts: abs(effective) * 2
             *      pts: 4
             *      
             * 250 Weaponcraft, Item level 22
             *      playerCraftTier: 3
             *      itemTier: 4
             *      combinedTier: 3
             *      effectiveTierDifference: -1
             *      oldpts: 9
             *      pts: abs(effective) * 2
             *      pts: 2
             * 
             * 
             * 
             */

			GameInventoryItem originalItem = weapon;
			EnhancementResult enhanceResult = EnhanceItem(player, preview, unique, originalItem);



            if (preview.Points < 0)
            {
                player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(eSkill)} skills are too powerful to gain crafting skill points for enhancing {weapon.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.GainCraftingSkill(player.CraftingPrimarySkill, preview.Points);

                foreach (eCraftingSkill skill in secondarySkills)
                {
                    int secondaryPoints = (int)(preview.Points);
                    player.GainCraftingSkill(skill, secondaryPoints);
                }
                player.Out.SendUpdateCraftingSkills();
            }

            if (unique.Description == null)
            {
                unique.Description = "";
            }

            unique.Description += "\nUpgraded by " + previewResponse.CrafterName + " " + player.Name;
            for (int i = 0; i < 10; i++)
            {
                eProperty iProp = (eProperty)unique.GetBonusType2(i);
                if (iProp.ToString().StartsWith("Focus_") || iProp == eProperty.AllFocusLevels)
                {
                    switch (i)
                    {
                        case 0:
                            unique.Bonus1 = unique.Level;
                            break;
                        case 1:
                            unique.Bonus2 = unique.Level;
                            break;
                        case 2:
                            unique.Bonus3 = unique.Level;
                            break;
                        case 3:
                            unique.Bonus4 = unique.Level;
                            break;
                        case 4:
                            unique.Bonus5 = unique.Level;
                            break;
                        case 5:
                            unique.Bonus6 = unique.Level;
                            break;
                        case 6:
                            unique.Bonus7 = unique.Level;
                            break;
                        case 7:
                            unique.Bonus8 = unique.Level;
                            break;
                        case 8:
                            unique.Bonus9 = unique.Level;
                            break;
                        case 9:
                            unique.Bonus10 = unique.Level;
                            break;
                    }
                }
            }

            GameServer.Database.AddObject(unique);
            DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique as DbItemTemplate);
            if (weapon.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (weapon.Creator != "")
                newInventoryItem.Creator = weapon.Creator;
            newInventoryItem.Count = 1;

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
            player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { newInventoryItem });

            player.Notify(GamePlayerEvent.EnhanceItem, player, new EnhanceEventArgs(weapon));
			player.OnDoAction(EPlayerAction.EnhanceItem, new EnhanceEventArgs(weapon));


            if (player.Group == null)
            {
				long xp = preview.ExpReward;
                long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
                long maxEnhanceExpThisLevel = currentLevelExp / 3;
                if (player.Settings.EnhanceExpThisLevel + xp > maxEnhanceExpThisLevel)
                {
                    xp = maxEnhanceExpThisLevel - player.Settings.EnhanceExpThisLevel;
                    player.Out.SendMessage($"You have reached the maximum amount of experience you can gain from enhancing for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                }
				if (xp > 0)
				{
					player.GainExperience(eXPSource.Enhancing, xp);
				}
            }
            else
            { 
                foreach (GamePlayer p in player.Group.GetPlayersInTheGroup())
                {
					BTPlayer pp = p as BTPlayer;
					long xp = preview.ExpReward;
                    long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
        
                    long maxXpGain = GameServer.ServerRules.GetExperienceForLiving(player.Level) * 5;
   
                    if (xp > maxXpGain)
					{
						xp = maxXpGain; 
					}

					long maxEnhanceExpThisLevel = currentLevelExp / 2;
					if (pp.Settings.EnhanceExpThisLevel + xp > maxEnhanceExpThisLevel)
					{
						xp = maxEnhanceExpThisLevel - pp.Settings.EnhanceExpThisLevel;
						pp.Out.SendMessage($"You have reached the maximum amount of experience you can gain from enhancing for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
					}

					if (xp > 0)
					{
						p.GainExperience(eXPSource.Enhancing, xp);
					}
                }
            }

            player.SaveIntoDatabase();
            foreach (string msg in EnhancementCompletionMessages(player, preview, unique))
            {
                player.Out.SendMessage(msg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            return enhanceResult;
        }
        public virtual EnhancementResult EnhanceItem(GamePlayer player, EnhancementPreview preview, DbItemUnique unique, GameInventoryItem originalItem)

        {
			return new EnhancementResult()
			{

			};
        }
        public virtual List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            return new List<string>() { "Default message" };
        }

    }
}
