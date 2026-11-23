using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DOL.GS
{
    /// <summary>
    /// AbstractCraftingSkill is the base class for all crafting skill
    /// </summary>
    public abstract class AbstractCraftingSkill
	{
		protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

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

			

			int craftingTime = GetCraftingTime(player, recipe, out int craftingTimeForExperience);
            if (!Properties.GM_CRAFTING_LOGS && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
				craftingTime = 1;
            }
            var chanceToMakeItem = CalculateChanceToMakeItem(player, recipe.Level);
			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.BeginWork", recipe.Product.Name, chanceToMakeItem.ToString()), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
			if (craftingTime > 0)
			{
				player.Out.SendTimerWindow(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.CraftItem.CurrentlyMaking", recipe.Product.Name), craftingTime);


				player.Stealth(false);
			}

			//StartCraftingTimerAndSetCallBackMethod(player, recipe, craftingTime);
			player.craftComponent.StartCraft(recipe, this, craftingTime, craftingTimeForExperience);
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

		public bool TryGetMissingSecondarySkill(GamePlayer player, Recipe recipe, out eCraftingSkill skill,
            out int minimumLevel, out DbItemTemplate material)
        {
            minimumLevel = GetSecondaryCraftingSkillMinimumLevel(recipe);
            skill = eCraftingSkill.NoCrafting;
            material = null;
            if (minimumLevel <= 0) return false;
            foreach (Ingredient ingredient in recipe.IngredientSpan)
            {
                eCraftingSkill required = ingredient.Material.Model switch
                {
                    522 or 537 => eCraftingSkill.ClothWorking,
                    521 => eCraftingSkill.LeatherCrafting,
                    519 => eCraftingSkill.MetalWorking,
                    520 => eCraftingSkill.WoodWorking,
                    _ => eCraftingSkill.NoCrafting
                };
                if (required == eCraftingSkill.NoCrafting || player.GetCraftingSkillValue(required) >= minimumLevel) continue;
                skill = required;
                material = ingredient.Material;
                return true;
            }
            return false;
        }

        public virtual bool CheckSecondCraftingSkillRequirement(GamePlayer player, Recipe recipe)
        {
            if (!TryGetMissingSecondarySkill(player, recipe, out eCraftingSkill skill, out int minimumLevel, out DbItemTemplate material))
                return true;
            string key = skill switch
            {
                eCraftingSkill.ClothWorking => "NoClothworkingSkill",
                eCraftingSkill.LeatherCrafting => "NoLeathercraftingSkill",
                eCraftingSkill.MetalWorking => "NoMetalworkingSkill",
                _ => "NoWoodworkingSkill"
            };
            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                "AbstractCraftingSkill.CheckSecondCraftingSkillRequirement." + key, minimumLevel, material.Name),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        public virtual bool CheckRawMaterials(GamePlayer player, Recipe recipe)
        {
			if (player.IsSimulatedPlayer) return true;

			ArrayList missingMaterials = null;

			lock (player.Inventory.Lock)
			{
				foreach (var ingredient in recipe.Ingredients)
				{
					DbItemTemplate material = ingredient.Material;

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
		protected virtual void CheckForExtraCraftPointsSpell(GamePlayer player, eCraftingSkill skill)
		{
			// Check for active ExtraCraftPoints ability effect
			DOL.GS.ExtraCraftPointsECSAbilityEffect.TryGrantExtraCraftPoints(player, skill);
		}

		public virtual void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			GainSecondaryCraftingSkillPoints(player, recipe);
		}

		public virtual void GainSecondaryCraftingSkillPoints(GamePlayer player, Recipe recipe)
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
			if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.Admin) return true;

			Dictionary<int, int?> dataSlots = new Dictionary<int, int?>(10);

			lock (player.Inventory.Lock)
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
						} else if (item != null)
						{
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

			lock (player.Inventory.Lock)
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


            GameInventoryItem newItem = null;
			GameInventoryItem lastCraftedItem = null; // Track the last item for final messages

			player.Inventory.BeginChanges();

			Dictionary<int, int>.Enumerator enumerator = changedSlots.GetEnumerator();
			while (enumerator.MoveNext())
			{
				KeyValuePair<int, int> slot = enumerator.Current;
				int countToAdd = slot.Value;
				if (countToAdd > 0)	// Add to exiting item
				{
					var existingItem = player.Inventory.GetItem((eInventorySlot)slot.Key);
					if (existingItem != null && player.Inventory.AddCountToStack(existingItem, countToAdd))
					{
						InventoryLogging.LogInventoryAction("(craft)", player, eInventoryActionType.Other, existingItem.Template, countToAdd);
						lastCraftedItem = existingItem as GameInventoryItem; // Track for final messages, cast to GameInventoryItem
						QuestDirectorNpcBehaviorService.Progress(
							player,
							new QuestDirectorObjectiveSignal("collect-item", ItemId: existingItem.Id_nb, Amount: countToAdd));
						// count incremented, continue with next change
						continue;
					}
				}


				bool shouldAutoEnhance = IsPrimaryEnhancementSkill(eSkill) && recipe.Product.Object_Type != (int)eObjectType.Arrow && recipe.Product.Object_Type != (int)eObjectType.Thrown && recipe.Product.Item_Type >= (int)eInventorySlot.MinEquipable && recipe.Product.Item_Type <= (int)eInventorySlot.MaxEquipable;
				
				if (recipe.IsForUniqueProduct == false && !shouldAutoEnhance)
				{
					newItem = GameInventoryItem.Create(product);
				}
				else
				{
					DbItemUnique unique = new DbItemUnique(product);
					newItem = GameInventoryItem.Create(unique);
					newItem.Quality = GetQuality(player, recipe.Level);
					
					// Auto-enhance items crafted with main crafting skills, that are under the max enhance level
					if (shouldAutoEnhance && newItem.Level < Properties.ENHANCE_ITEM_LEVEL_MAX)
					{
						ApplyAutoEnhancement(player, newItem, unique);
					}
				}

				newItem.IsCrafted = true;
				newItem.Creator = player.Name;
				newItem.Count = -countToAdd;
				lastCraftedItem = newItem; // Track for final messages

				// Keep crafting metadata with its item; inventory persistence saves this relation.
				if (!string.IsNullOrEmpty(newItem.Id_nb) && newItem.Item_Type >= (int)eInventorySlot.MinEquipable && newItem.Item_Type <= (int)eInventorySlot.MaxEquipable)
				{
					DbItemData itemData = newItem.ItemData;
					if (itemData == null)
					{
						itemData = new DbItemData
						{
                            ObjectId = newItem.ObjectId,
                            CraftedBy = player.Name,
							AccountCraftedBy = player.AccountName,
							EnhancedBy = string.Empty,
							IsCrafted = true
						};
						
						// Check if player is in a town and record it
						var townController = QuestGenTimer.FindTownInfluenceController(
							player.CurrentRegionID, player.X, player.Y, player.Z);
						if (townController != null)
						{
							itemData.CraftedInTown = townController.Name;
						}
						newItem.ItemData = itemData;
						
						itemData.Dirty = true;
					}
					else
					{
						itemData.CraftedBy = player.Name;
                        itemData.AccountCraftedBy = player.AccountName;
						itemData.IsCrafted = true;
						
						// Check if player is in a town and record it
						var townController = QuestGenTimer.FindTownInfluenceController(
							player.CurrentRegionID, player.X, player.Y, player.Z);
						if (townController != null)
						{
							itemData.CraftedInTown = townController.Name;
						}

						itemData.Dirty = true; 
					}

					// Store original quality and level in metadata
					var metadata = new ItemMetadata
					{
						OriginalQuality = newItem.Quality,
						OriginalLevel = newItem.Level,
						CurrentQuality = newItem.Quality,
						CurrentLevel = newItem.Level,
						CraftedDate = DateTime.UtcNow
					};
					QualityAssessmentService.UpdateItemMetadata(newItem, metadata);
				}

				if (slot.Key > 0)	// Create new item in the backpack
				{
					if (player.Inventory.AddItem((eInventorySlot)slot.Key, newItem))
					{
						QuestDirectorNpcBehaviorService.Progress(
							player,
							new QuestDirectorObjectiveSignal("collect-item", ItemId: newItem.Id_nb, Amount: newItem.Count));
					}
					InventoryLogging.LogInventoryAction("(craft)", player, eInventoryActionType.Craft, newItem.Template, newItem.Count);
				}
				else					// Create new item on the ground
				{
					player.CreateItemOnTheGround(newItem);
					player.Out.SendDialogBox(eDialogCode.SimpleWarning, 0, 0, 0, 0, eDialogType.Ok, true, LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.BackpackFull", product.Name));
				}
			}

			player.Inventory.CommitChanges();

			// [BT] Use the last crafted item for final messages (could be existing item that was added to, or newly created item)
			if (lastCraftedItem != null)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.Successfully", product.Name, lastCraftedItem.Quality), eChatType.CT_Action, eChatLoc.CL_SystemWindow);
				DOL.GS.Tips.TipTriggers.OnItemCrafted(player);

				if (recipe.IsForUniqueProduct && lastCraftedItem.Quality == 100)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.BuildCraftedItem.Masterpiece"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					player.Out.SendPlaySound(eSoundType.Craft, 0x04);
				}
				else
				{
					player.Out.SendPlaySound(eSoundType.Craft, 0x03);
				}

			}
			
		}

		#endregion

		#region Calcul functions
		public virtual int CalculateChanceToMakeItem(GamePlayer player, int craftingLevel)
        {
			int playerSkill = player.GetCraftingSkillValue(m_eskill);
			var con = GetItemCon(playerSkill, craftingLevel);
			int value = 0;

			if (con == ConColor.Purple && craftingLevel - playerSkill > 200)
				return 0;

			switch (con)
			{
				// Chance to MAKE ! (100 - chance to fail)
				case ConColor.Grey:
                    value = 100;
					break;
				case ConColor.Green:
                    value = 100;
                    break;
                case ConColor.Blue:
                    value = 100;
                    break;
                case ConColor.Yellow:
                    value = 100 - 8;
                    break;
                case ConColor.Orange:
                    value = 100 - 16;
                    break;
                case ConColor.Red:
                case ConColor.Purple:
                    value = 100 - 32;
                    break;
                default:
                    value = 0;
                    break;
            }

			//[BT]
			if (player.HasPrimaryCraftingBenefits(m_eskill))
			{
				value = (int)Math.Min(100, Math.Round(value * 1.25, MidpointRounding.AwayFromZero));
			}
			return value;

        }

		/// <summary>
		/// Calculate chance to gain point
		/// </summary>
		public virtual int CalculateChanceToGainPoint(GamePlayer player, int recipeLevel)
		{

			var con = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipeLevel);
			int chance;

			switch (con)
			{
				case ConColor.Grey:
					return 0;
				case ConColor.Green:
					chance = 15;
					break;
				case ConColor.Blue:
					chance = 30;
					break;
				case ConColor.Yellow:
					chance = 45;
					break;
				case ConColor.Orange:
					chance = 55;
					break;
				case ConColor.Red:
				case ConColor.Purple:
					chance = 65;
					break;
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

			//[BT] Primary crafting benefits also apply to chance to gain point, not just chance to make item	
			if (player.HasPrimaryCraftingBenefits(m_eskill))
			{
				chance = (int)Math.Min(100, Math.Round(chance * 1.25, MidpointRounding.AwayFromZero));
			}

			return chance;
		}



        // Get the crafting time before any modification (bonuses, con, ...)
        public virtual int GetBaseCraftingTime(GamePlayer player, Recipe recipe, out double baseMultiplier)
        {
            baseMultiplier = (recipe.Level / 100) + 1;
            if (baseMultiplier < 1) 
                baseMultiplier = 1;

            ushort materialsCount = 0;
            foreach (var ingredient in recipe.Ingredients)
            {
                var countMod = ingredient.Count;
                if (countMod > 100) countMod /= 10;
                    materialsCount += (ushort)countMod;
            }

            var divisorMod = 4;
            int craftingTime = (int)(baseMultiplier * materialsCount / divisorMod);

			if (craftingTime > Properties.MAX_CRAFT_TIME * 2 && player.Client.Account.PrivLevel > 1)
            {
                player.Out.SendMessage($"Reduced {craftingTime} to {Properties.MAX_CRAFT_TIME * 2} (2 times max time)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            craftingTime = Math.Min(craftingTime, Properties.MAX_CRAFT_TIME * 2);

            return craftingTime;
        }

		public virtual int GetCraftingTime(GamePlayer player, Recipe recipe)
		{
			return GetCraftingTime(player: player, recipe: recipe, craftingTimeForExperience: out _);
		}

		/// <summary>
		/// Crafting time in seconds, along with the time the craft would have taken without the
		/// realm standing crafting speed bonus, so faster crafting does not reduce crafting experience.
		/// </summary>
		public virtual int GetCraftingTime(GamePlayer player, Recipe recipe, out int craftingTimeForExperience)
		{
			bool isGm = (ePrivLevel) player.Client.Account.PrivLevel >= ePrivLevel.GM;
			bool trace = isGm && Properties.GM_CRAFTING_LOGS;
			void Trace(string step, int before, double factor, int after)
			{
				if (!trace)
					return;

				string line = $"[CraftTime] {step}: {before}s / {factor:F3} => {after}s";
				log.Info($"{player.Name} {recipe?.Product?.Name}: {line}");
				player.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			if (isGm && !Properties.GM_CRAFTING_LOGS)
			{
				craftingTimeForExperience = 1;
				return 1;
			}

            // the crafting time before any modification
            int craftingTime = GetBaseCraftingTime(player, recipe, out var unused);
			int previous = craftingTime;
			Trace(step: "Base", before: 0, factor: 1.0, after: craftingTime);

			// Player does check for capital city bonus as well
			double craftingSpeed = player.CraftingSpeed;
			craftingTime = (int)(craftingTime / craftingSpeed);
			Trace(step: "Player.CraftingSpeed (buffs/capital city)", before: previous, factor: craftingSpeed, after: craftingTime);
			previous = craftingTime;

			if (recipe != null && player.HasPrimaryCraftingBenefits(recipe.RequiredCraftingSkill) && Properties.PRIMARY_CRAFTING_SPEED_BONUS > 0)
			{
				craftingTime = (int)(craftingTime / Properties.PRIMARY_CRAFTING_SPEED_BONUS);
				Trace(step: "Primary crafting skill", before: previous, factor: Properties.PRIMARY_CRAFTING_SPEED_BONUS, after: craftingTime);
				previous = craftingTime;
			}

			// Tracked separately and truncated exactly as the craft time would be without the standing bonus,
			// rather than scaled back up afterward, which would also scale up every later truncation.
			int experienceTime = craftingTime;

			if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.CraftingSpeed, value: out double standingCraftSpeed) && standingCraftSpeed > 0)
			{
				craftingTime = (int)(craftingTime / standingCraftSpeed);
				Trace(step: "Realm standing CraftingSpeed", before: previous, factor: standingCraftSpeed, after: craftingTime);
				previous = craftingTime;
			}

			//keep bonuses reduction in crafting time
			if (Keeps.KeepBonusMgr.RealmHasBonus(DOL.GS.Keeps.eKeepBonusType.Craft_Timers_5, (eRealm)player.Realm))
			{
				craftingTime = (int)(craftingTime / 1.05);
				experienceTime = (int)(experienceTime / 1.05);
				Trace(step: "Keep bonus Craft_Timers_5", before: previous, factor: 1.05, after: craftingTime);
				previous = craftingTime;
			}
			else if (Keeps.KeepBonusMgr.RealmHasBonus(DOL.GS.Keeps.eKeepBonusType.Craft_Timers_3, (eRealm)player.Realm))
			{
				craftingTime = (int)(craftingTime / 1.03);
				experienceTime = (int)(experienceTime / 1.03);
				Trace(step: "Keep bonus Craft_Timers_3", before: previous, factor: 1.03, after: craftingTime);
				previous = craftingTime;
			}

			var con = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipe.Level);
			double mod = 1.0;
			switch (con)
			{
				case ConColor.Grey:
					mod = 0.4;
					break;
				case ConColor.Green:
					mod = 0.6;
					break;
				case ConColor.Blue:
					mod = 0.8;
					break;
				case ConColor.Yellow:
					mod = 1.0;
					break;
				case ConColor.Orange:
					mod = 1.0;
					break;
				case ConColor.Red:
					mod = 1.0;
					break;
				case ConColor.Purple:
					mod = 1.5;
					break;
			}

			craftingTime = (int)(craftingTime * mod);
			experienceTime = (int)(experienceTime * mod);
			Trace(step: $"Recipe con {con} (multiplied, not divided)", before: previous, factor: 1.0 / mod, after: craftingTime);
			previous = craftingTime;

			var maxCraftingTime = Properties.MAX_CRAFT_TIME;

			int Clamp(int seconds)
			{
				if (seconds < 1)
					return 1;

				if (maxCraftingTime > 0 && seconds > maxCraftingTime)
					return maxCraftingTime;

				return seconds;
			}

			craftingTimeForExperience = Clamp(experienceTime);

			int clamped = Clamp(craftingTime);

			if (clamped != craftingTime)
			{
				craftingTime = clamped;
				Trace(step: craftingTime == 1 ? "Clamp min 1s" : $"Clamp MAX_CRAFT_TIME {maxCraftingTime}s", before: previous, factor: 1.0, after: craftingTime);
			}

			Trace(step: "Final", before: previous, factor: 1.0, after: craftingTime);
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

            double masterpieceChance = 2;
            if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.MasterpieceChance, value: out double standingMasterpiece))
                masterpieceChance += standingMasterpiece;


			if (player.HasPrimaryCraftingBenefits(m_eskill))
				masterpieceChance += 1;

            // legendary
            if (player.GetCraftingSkillValue(m_eskill) >= 1000)
			{
                if (Util.Chance(masterpieceChance * 0.01))
				{
					return 100;	// 2% chance for master piece
				}
				return 96 + Util.Random(3);
			}

			var con = GetItemCon(player.GetCraftingSkillValue(m_eskill), recipeLevel);
			if (con < ConColor.Green)
			{
				if (Util.Chance(masterpieceChance * 0.01))
					return 100; // grey items get 2% chance to be master piece
				return 96 + Util.Random(3); // handle grey items like legendary
			}

			if (con == ConColor.Purple)
				return 96 + Util.Random(2); // 96-98%, no masterpiece

			// this is a type of roulette selection, imagine a roulette wheel where all chances get different sized
			// fields where the ball can drop, the bigger the field, the bigger the chance
			// field size is modulated by item con and can be also 0

			// possible chance allocation scheme for yellow item
			// 99:
			// 98:
			// 97: o
			// 96: oo
			// where one 'o' marks 100 size, this example results in 10% chance for yellow items to be 97% quality

			int delta = (int)con * 100;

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
		public ConColor GetItemCon(int crafterSkill, int itemCraftingLevel)
		{
			int diff = itemCraftingLevel - crafterSkill;
			if (diff <= -50)
				return ConColor.Grey; // grey
			else if (diff <= -31)
				return ConColor.Green; // green
			else if (diff <= -11)
				return ConColor.Blue; // blue
			else if (diff <= 0)
				return ConColor.Yellow; // yellow
			else if (diff <= 19)
				return ConColor.Orange; // orange
			else if (diff <= 49)
				return ConColor.Red; // red
			else
				return ConColor.Purple; // impossible
		}
        #endregion


		public virtual EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false, BTPlayer targetPlayer = null, bool allowDarknessFallsSeals = true)
        {
            EnhancementPreviewResponse response = new EnhancementPreviewResponse();
			if (DarknessFallsMerchantDropService.IsRecoveredDrop(weapon) && !allowDarknessFallsSeals)
			{
				return new EnhancementPreviewResponse
				{
					Skill = eSkill,
					CrafterName = EnhancementManager.GetCrafterName(eSkill),
					DarknessFallsSealEnhancement = true,
					Error = "Recovered Darkness Falls items can only be enhanced with their matching seals."
				};
			}
            //SalvageCalculator calc = new SalvageCalculator();
            //SalvageReturn salvage = calc.GetSalvage(player, weapon, true);

            string crafterName = EnhancementManager.GetCrafterName(this.eSkill);
			var error = CanEnhanceItem(player, weapon, eSkill, silent);
            if (error != null && error is not EnhancementError_SkillTooLow)
            {
				return new EnhancementPreviewResponse()
				{
					Skill = eSkill,
					CrafterName = crafterName,
					Error = error.Error
				};
            }
			targetPlayer ??= player;
			bool usesDarknessFallsSeals = allowDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(player, weapon, eSkill);
			bool requiresMaterials = !usesDarknessFallsSeals && RequiresEnhancementMaterials(player, targetPlayer, eSkill);
			bool grantsSkillRewards = GrantsEnhancementSkillRewards(player, eSkill);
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
                       
					}
					Cone($"{test.Id_nb} v mat: {mat.Id_nb} equals?:{test.Id_nb == mat.Id_nb}, realm: {test.Realm} vs realm:{mat.Realm}");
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
            EnhancementPreview preview = new EnhancementPreview();

            bool boughtOrCrafted = MerchantData.IsSoldOnMerchant(weapon) || weapon.IsCrafted;
            
            // Only show the specific material that the item salvages into
            var requiredMaterial = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == salvage.ID).FirstOrDefault();
            
            if (requiredMaterial != null)
            {
                DbItemTemplate barsDbItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(requiredMaterial.Id_nb);
                List<DbInventoryItem> materialItems = inventoryBars.Where(a => a.Id_nb == requiredMaterial.Id_nb).ToList();

                int playerCraftSkill = player.GetCraftingSkillValue(eSkill);
                int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100) + 1;
                if (playerCraftSkillTier > 9) playerCraftSkillTier = 9;

                int combinedTier = (int)Math.Floor(((double)playerCraftSkillTier + (double)requiredMaterial.Tier) / 2);
                if (combinedTier > 9) combinedTier = 9;

                int itemCraftSkill = weapon.Level * 20;
				
                int itemTier = EnhancementManager.GetSkillTier(itemCraftSkill);
				if (itemTier > 9) itemTier = 9;

                int effectiveTierDifference = itemTier - combinedTier;

				/*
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
				*/
				long xp = 0; //removed xp reward for enhancing
                int totalMaterials = materialItems.Sum(item => item.Count);
                int materialsNeeded = GetEnhancementMaterialCost(salvage.Count);

                preview = new EnhancementPreview()
                {
                    BarsId = requiredMaterial.Id_nb,
                    Name = barsDbItem.Name,
                    Tier = requiredMaterial.Tier,
                    CombinedTier = combinedTier,
                    ItemTier = itemTier,
                    EffectiveTierDifference = effectiveTierDifference,
                    Points = QualityAssessmentService.GetItemThresholds(weapon.Level).levelAndQuality,
					EnhancerSkillPointsOnCompletion = grantsSkillRewards ? QualityAssessmentService.GetEnhancerSkillPointsOnCompletion(player, weapon, eSkill) : 0,
					CrafterSkillPointsOnCompletion = grantsSkillRewards ? QualityAssessmentService.GetCrafterSkillPointsOnCompletion(player, weapon, eSkill) : 0,
                    ExpReward = xp,
					BarsCount = requiresMaterials ? totalMaterials : 0,
					BarsNeeded = requiresMaterials ? materialsNeeded : 0,
                    Model = barsDbItem.Model,
                };

                if (inclBars)
                {
                    preview.Bars = materialItems;
                    preview.Salvage = salvage;
                }

            }

			response.EnhancementMobsRequired = QualityAssessmentService.GetPointsNeededForCompletion(weapon.Level);
            response.Preview = preview;
            response.Skill = eSkill;
            response.CrafterName = crafterName;
			if (error is EnhancementError_SkillTooLow)
				response.Error = error.Error;
			if (allowDarknessFallsSeals)
				ApplyDarknessFallsSealPreview(player, weapon, eSkill, response);
            return response;
        }

		public static void ApplyDarknessFallsSealPreview(BTPlayer player, DbInventoryItem item, eCraftingSkill skill, EnhancementPreviewResponse response)
		{
			if (response == null || item == null)
				return;
			if (!DarknessFallsMerchantDropService.IsRecoveredDrop(item))
				return;

			response.DarknessFallsSealEnhancement = true;
			if (!DarknessFallsSealEnhancementService.TryGetSealCost(item, out string sealId, out int sealCost, out string sealError))
			{
				response.Error = sealError;
				return;
			}

			int sealCount = DarknessFallsSealEnhancementService.CountSeals(player, sealId);

			response.SealCostId = sealId;
			response.SealCostName = DarknessFallsSealEnhancementService.GetSealDisplayName(sealId);
			response.SealCostCount = sealCost;
			response.SealCount = sealCount;

			if (!DarknessFallsSealEnhancementService.IsAvailable(player, item, skill, out string availabilityError))
				response.Error = availabilityError;
		}
		public virtual bool HasItemCraftSkillCheck
		{
			get
			{
				return true;
			}
		}

        public static List<eCraftingSkill> PrimaryEnhancementSkills
        {
            get
            {
                return new()
                {
                    eCraftingSkill.ArmorCrafting,
                    eCraftingSkill.WeaponCrafting,
                    eCraftingSkill.Tailoring,
                    eCraftingSkill.Fletching,
                    eCraftingSkill.Alchemy,
                    eCraftingSkill.SpellCrafting,
                };
            }
        }

        public static bool IsEnhancementSkill(eCraftingSkill skill)
        {
            return PrimaryEnhancementSkills.Contains(skill) || SecondaryEnhancementSkills.Contains(skill);
        }

        public static bool UsesPrimaryEnhancementBenefits(BTPlayer enhancerPlayer, eCraftingSkill skill)
        {
            return enhancerPlayer != null && enhancerPlayer.CraftingPrimarySkill == skill;
        }

        public static bool AllowsBlanketEnhancement(BTPlayer enhancerPlayer, BTPlayer targetPlayer, eCraftingSkill skill)
        {
            if (enhancerPlayer == null || targetPlayer == null)
                return false;

            return !string.Equals(enhancerPlayer.Name, targetPlayer.Name, StringComparison.Ordinal)
                   || UsesPrimaryEnhancementBenefits(enhancerPlayer, skill);
        }

		public static bool RequiresEnhancementMaterials(BTPlayer enhancerPlayer, BTPlayer targetPlayer, eCraftingSkill skill)
		{
			if (enhancerPlayer == null || targetPlayer == null)
				return true;

			return !UsesPrimaryEnhancementBenefits(enhancerPlayer, skill);
		}

        public static int GetEnhancementMaterialCost(int salvageMaterialCount)
        {
            if (salvageMaterialCount <= 0)
                return 0;

            return Math.Max(1, (salvageMaterialCount + 1) / 2);
        }

        public static bool GrantsEnhancementSkillRewards(BTPlayer enhancerPlayer, eCraftingSkill skill)
        {
            return UsesPrimaryEnhancementBenefits(enhancerPlayer, skill);
        }

        public static bool GrantsEnhancementCompletionXp(BTPlayer enhancerPlayer, BTPlayer targetPlayer, eCraftingSkill skill)
        {
            if (enhancerPlayer == null || targetPlayer == null)
                return true;

            return !string.Equals(enhancerPlayer.Name, targetPlayer.Name, StringComparison.Ordinal)
                   || UsesPrimaryEnhancementBenefits(enhancerPlayer, skill);
        }
        public static List<eCraftingSkill> SecondaryEnhancementSkills
        {
            get
            {
				return new();
            }
        }
        public static bool IsEnhanceableItemType(DbInventoryItem item)
        {
            if (item == null)
                return false;

            if (!GlobalConstants.IsArmor(item.Object_Type) && !GlobalConstants.IsWeapon(item.Object_Type) && !GlobalConstants.IsInstrument(item.Object_Type))
                return false;

            // Stackable items (thrown weapons, arrows, ...) share a template and cannot carry per-item state.
            return !item.IsStackable;
        }
        public virtual EnhancementError CanEnhanceItem(GamePlayer player, DbInventoryItem item, eCraftingSkill craftSkill, bool silent = false)
        {
            if (!IsEnhanceableItemType(item))
            {
                return new EnhancementError(eEnhancementError.CanNotBeEnhanced);
            }

            eCraftingSkill itemCraftSkill = CraftingMgr.GetCraftingSkill(item);
			
			if (!IsEnhancementSkill(eSkill))
			{
				return new EnhancementError(eEnhancementError.Unsupported);
			}

            string crafterName = EnhancementManager.GetCrafterName(eSkill);

			if (UsesItemCraftEnhancementSlot(eSkill) && eSkill != itemCraftSkill)
			{
				return new EnhancementError(eEnhancementError.Unsupported);
			}

			if (eSkill == eCraftingSkill.Alchemy && item.ProcSpellID != 0)
			{
				return new EnhancementError(eEnhancementError.AlreadyHasProc);
			}

			// Each crafter adds the enhancement of their main craft, and only that one.
			if (player != null && player.CraftingPrimarySkill != eSkill)
			{
				return new EnhancementError_NotMainCraft(eSkill);
			}

			if (HasEnhancementConflictForSkill(item.ItemData, eSkill))
            {
				return new EnhancementError(eEnhancementError.AlreadyEnhanced);
            }

            if (item.Description?.Contains("Cannot Be Upgraded", StringComparison.Ordinal) == true)
            {
				return new EnhancementError(eEnhancementError.CanNotBeEnhanced);
            }

            // Determine if this is a primary or secondary enhancement skill
            bool isPrimarySkill = IsPrimaryEnhancementSkill(eSkill);
 
            // Check level restrictions (1-48, max 49 after enhancement)
            if (item.Level >= Properties.ENHANCE_ITEM_LEVEL_MAX)
            {
				return new EnhancementError(eEnhancementError.ItemTooHighLevel);
            }
			/*
            if (item.OwnerID != player.ObjectId)
            {
				if (!silent)
				{
					player.Out.SendMessage($"This item is no longer yours!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
				return new EnhancementError(eEnhancementError.NoLongerYours);
            }*/
            if (item.Level < 1)
            {
				if (!silent)
				{
					player.Out.SendMessage($"This item can not be enhanced", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
				return new EnhancementError(eEnhancementError.CanNotBeEnhanced);
            }

			/*
            // Check for appropriate crafting station
            if (!CheckForEnhancementTools(player, item))
            {
				return new EnhancementError(eEnhancementError.NoCraftingStation);
            }*/
			 
            // Check skill requirements - player must be within 200 points of required skill
            int itemCraftSkillLevel = item.Level * 20;
            int playerCraftSkillLevel = player.GetCraftingSkillValue(eSkill);
			if (!silent)
			{
				player.Debug($"itemCraftraft: {itemCraftSkillLevel}, playerCraft: {playerCraftSkillLevel}");
			}

            // Player needs to be within X points of the required skill
            // Unless ENHANCE_NO_TRADESKILL_REQUIREMENT is false
            if (Properties.ENHANCE_NO_SKILL_REQUIREMENT == false && playerCraftSkillLevel < itemCraftSkillLevel - Properties.ENHANCE_SKILL_GAP)
            {
                if (!silent)
                {
                    player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(eSkill)} skill is too low to enhance this item! You need at least {itemCraftSkillLevel - Properties.ENHANCE_SKILL_GAP} skill.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
				return new EnhancementError_SkillTooLow(itemCraftSkillLevel - Properties.ENHANCE_SKILL_GAP, eSkill);
            }

			return null;
        }

		private static bool UsesItemCraftEnhancementSlot(eCraftingSkill skill)
		{
			return skill == eCraftingSkill.WeaponCrafting
				|| skill == eCraftingSkill.ArmorCrafting
				|| skill == eCraftingSkill.Fletching
				|| skill == eCraftingSkill.Tailoring;
		}

		private static bool UsesSpecialEffectEnhancementSlot(eCraftingSkill skill)
		{
			return skill == eCraftingSkill.Alchemy
				|| skill == eCraftingSkill.SpellCrafting;
		}

		private static bool HasEnhancementOfSkill(DbItemData itemData, eCraftingSkill skill)
		{
			if (itemData == null)
				return false;

			if (itemData.BaseEnhancementType == (int)skill)
				return true;

			if (skill == eCraftingSkill.Alchemy && itemData.HasAlchemyEnhancement)
				return true;

			if (skill == eCraftingSkill.SpellCrafting && itemData.HasSpellcraftEnhancement)
				return true;

			ItemMetadata metadata = itemData.GetMetadata();
			return MetadataContainsEnhancementSkill(metadata, skill);
		}

		private static bool HasEnhancementConflictForSkill(DbItemData itemData, eCraftingSkill skill)
		{
			if (itemData == null)
				return false;

			if (HasEnhancementOfSkill(itemData, skill))
				return true;

			return UsesItemCraftEnhancementSlot(skill) && itemData.BaseEnhancementType > 0;
		}

		private static bool MetadataContainsEnhancementSkill(ItemMetadata metadata, eCraftingSkill skill)
		{
			return metadata?.AdditionalData?.CompletedEnhancementTypes?.Contains((int)skill) == true;
		}


        /// <summary>
        /// Check if player has access to appropriate crafting station for enhancement
        /// </summary>
        protected virtual bool CheckForEnhancementTools(GamePlayer player, DbInventoryItem item)
        {
            // Check based on crafting skill type
            switch (eSkill)
            {
                case eCraftingSkill.Tailoring:
                    // Tailoring needs loom
                    foreach (GameStaticItem station in player.GetItemsInRadius(CRAFT_DISTANCE))
                    {
                        if (station.Name.ToLower() == "loom" || station.Model == 497) // Loom
                            return true;
                    }
                    player.Out.SendMessage("You must find a loom to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;

                case eCraftingSkill.WeaponCrafting:
                case eCraftingSkill.ArmorCrafting:
                    // WeaponCrafting and ArmorCrafting need forge
                    foreach (GameStaticItem station in player.GetItemsInRadius(CRAFT_DISTANCE))
                    {
                        if (station.Name.ToLower() == "forge" || station.Model == 478) // Forge
                            return true;
                    }
                    player.Out.SendMessage("You must find a forge to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;

                case eCraftingSkill.Fletching:
                    // Fletching needs lathe
                    foreach (GameStaticItem station in player.GetItemsInRadius(CRAFT_DISTANCE))
                    {
                        if (station.Name.ToLower() == "lathe" || station.Model == 481) // Lathe
                            return true;
                    }
                    player.Out.SendMessage("You must find a lathe to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;

                case eCraftingSkill.SpellCrafting:
                case eCraftingSkill.Alchemy:
                    // SpellCrafting and Alchemy need alchemy table
                    foreach (GameStaticItem station in player.GetItemsInRadius(CRAFT_DISTANCE))
                    {
                        if (station.Name.ToLower() == "alchemy table" || station.Model == 820) // Alchemy Table
                            return true;
                    }
                    player.Out.SendMessage("You must find an alchemy table to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;

                default:
                    return true; // Other skills don't require special stations
            }
        }

        public virtual EnhancementResult HandleEnhancement(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, GameInventoryItem weapon, List<eCraftingSkill> secondarySkills, bool allowDarknessFallsSeals = true)
        {
			if (!CharacterModeRules.CanInteract(enhancerPlayer, playerWithItemBeingEnhanced))
			{
				return new EnhancementResult()
				{
					Error = "Race to 50 characters can only be enhanced by other Race to 50 characters"
				};
			}

			if (weapon == null)
			{
                return new EnhancementResult()
                {
                    Error = $"Missing weapon"
                };
            }
            // Check if player can enhance the item
            EnhancementError enhancementError = CanEnhanceItem(enhancerPlayer, weapon, eSkill, false);
            if (enhancementError != null)
            {
                enhancerPlayer.Out.SendMessage($"Cannot enhance item: {enhancementError.Error}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return new EnhancementResult()
				{
					Error = enhancementError.Error
				};
            }

			EnhancementPreviewResponse previewResponse = PreviewEnhancement(enhancerPlayer, weapon, false, true, playerWithItemBeingEnhanced, allowDarknessFallsSeals);
			if (!string.IsNullOrEmpty(previewResponse?.Error))
			{
				return new EnhancementResult()
				{
					Error = previewResponse.Error
				};
			}

			EnhancementPreview preview = previewResponse?.Preview ?? new EnhancementPreview();
			bool usesDarknessFallsSeals = allowDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, weapon, eSkill);
			bool requiresMaterials = !usesDarknessFallsSeals && RequiresEnhancementMaterials(enhancerPlayer, playerWithItemBeingEnhanced, eSkill);

			// Calculate material cost from the item's salvage value.
            var salvageCalc = new DOL.GS.SalvageCalc.SalvageCalculator();
            var salvageReturn = salvageCalc.GetSalvage(enhancerPlayer, weapon, true);
			int materialsNeeded = requiresMaterials ? GetEnhancementMaterialCost(salvageReturn.Count) : 0;

			if (requiresMaterials)
			{
				// Find appropriate materials in player's inventory
				var materialsInInventory = enhancerPlayer.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
					.Where(item => item.Id_nb == salvageReturn.ID)
					.ToList();

				int totalMaterials = materialsInInventory.Sum(item => item.Count);
				if (totalMaterials < materialsNeeded)
                {
					enhancerPlayer.Out.SendMessage($"You need {materialsNeeded} {salvageReturn.Material} to enhance this item, but you only have {totalMaterials}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return new EnhancementResult()
					{
						Error = $"You need {materialsNeeded} {salvageReturn.Material} to enhance this item, but you only have {totalMaterials}!"
					};
				}
            }

            // Perform instant enhancement
            enhancerPlayer.Out.SendMessage($"You enhance {weapon.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			if (enhancerPlayer.Name != playerWithItemBeingEnhanced.Name)
			{
				string crafterName = EnhancementManager.GetCrafterName(eSkill);
				playerWithItemBeingEnhanced.Out.SendMessage($"{enhancerPlayer.Name}, {crafterName}, enhances your {weapon.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
			EnhancementResult result = CompleteEnhancementInstantly(enhancerPlayer, playerWithItemBeingEnhanced, weapon, secondarySkills, preview, materialsNeeded, requiresMaterials ? salvageReturn.ID : null, usesDarknessFallsSeals);
			if (result?.Success == true)
			{
				// Quest Director: the item owner had an item enhanced, the crafter enhanced one.
				QuestDirectorNpcBehaviorService.Progress(playerWithItemBeingEnhanced, new QuestDirectorObjectiveSignal("use-command", "enhance item"));
				if (!ReferenceEquals(enhancerPlayer, playerWithItemBeingEnhanced))
					QuestDirectorNpcBehaviorService.Progress(enhancerPlayer, new QuestDirectorObjectiveSignal("use-command", "enhance other"));
			}
			return result;
        }

        private EnhancementResult CompleteEnhancementInstantly(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, GameInventoryItem originalItem, List<eCraftingSkill> secondarySkills, EnhancementPreview preview, int materialsNeeded, string materialId, bool usesDarknessFallsSeals)
        {
			//TODO: Determine if/when this is actually called.
            GameInventoryItem removedOriginal = null;
            bool replacementDelivered = false;
            try
            {
				if (!TryGetLiveEnhancementItem(playerWithItemBeingEnhanced, originalItem, out GameInventoryItem liveItem, out string liveItemError))
				{
					return new EnhancementResult
					{
						Success = false,
						Error = liveItemError
					};
				}

                originalItem = liveItem;
				// Preserve the current slot so items moved during the enhancement timer stay in their new valid location.
				eInventorySlot originalSlot = (eInventorySlot)originalItem.SlotPosition;

                // Create enhanced version
                DbItemUnique unique = new DbItemUnique(originalItem.Template);
                unique.Color = originalItem.Color;
                unique.Emblem = originalItem.Emblem;
                DbItemData itemData = originalItem.GetItemData();
                
                // Apply enhancement effects
                EnhancementResult enhanceResult = EnhanceItem(enhancerPlayer, playerWithItemBeingEnhanced, preview, unique, originalItem);
                if (enhanceResult == null)
                {
                    return new EnhancementResult
                    {
                        Success = false,
                        Error = "Enhancement failed"
                    };
                }

                if (!string.IsNullOrEmpty(enhanceResult.Error))
                {
                    return enhanceResult;
                }

				// Replace the live item only after the enhanced version is fully prepared.
				if (!TryRemoveLiveEnhancementItem(playerWithItemBeingEnhanced, originalItem, out liveItem, out liveItemError))
				{
					return new EnhancementResult
					{
						Success = false,
						Error = liveItemError
					};
				}

                originalItem = liveItem;
				removedOriginal = originalItem;
				originalSlot = (eInventorySlot)originalItem.SlotPosition;

                // Remove materials from inventory only after the enhancement step and original item removal succeed.
                int removedSoFar = 0;
                var materialsInInventory = enhancerPlayer.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .Where(item => item.Id_nb == materialId)
                    .ToList();

                foreach (var material in materialsInInventory)
                {
                    int countToRemove = Math.Min(materialsNeeded - removedSoFar, material.Count);
                    enhancerPlayer.Inventory.RemoveCountFromStack(material, countToRemove);
                    removedSoFar += countToRemove;
                    if (removedSoFar >= materialsNeeded) break;
                }

                // Add enhancement description
                if (unique.Description == null)
                {
                    unique.Description = "";
                }
                string crafterName = EnhancementManager.GetCrafterName(eSkill);
                
                // Determine if this is primary or secondary enhancement
				bool isPrimarySkill = IsPrimaryEnhancementSkill(eSkill);
                

                // Cap the level at 49 if enhancement increases it
                if (unique.Level >= Properties.ENHANCE_ITEM_LEVEL_MAX)
                {
                    unique.Level = Properties.ENHANCE_ITEM_LEVEL_MAX;
                }

                GameInventoryItem newItem = GameInventoryItem.Create(unique);
                // Crafted provenance lives on the inventory record, not the unique template.
                newItem.IsCrafted = originalItem.IsCrafted;
                newItem.Creator = originalItem.Creator;
				newItem.CopyBreadcrumbsFrom(originalItem.GetBreadcrumbs());
				newItem.AddBreadcrumb($"Enhanced");


                // Set up item data for the enhanced item
				DbItemData newItemData = CreateEnhancedItemData(unique, enhancerPlayer, playerWithItemBeingEnhanced, itemData, newItem, originalItem, preview);
                newItemData.Dirty = true; // Mark for periodic save
				newItem.ItemData = newItemData;
				if (usesDarknessFallsSeals)
				{
					DarknessFallsSealEnhancementService.MarkActivated(newItem);
				}

				// Delay seal payment until the replacement is completely prepared. If
				// payment fails, restore the original item unchanged.
				if (usesDarknessFallsSeals && !DarknessFallsSealEnhancementService.TryConsumeSeals(enhancerPlayer, originalItem, out string sealError))
				{
					if (!playerWithItemBeingEnhanced.Inventory.AddItem(originalSlot, originalItem)
						&& !playerWithItemBeingEnhanced.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem))
						playerWithItemBeingEnhanced.CreateItemOnTheGround(originalItem);

					return new EnhancementResult
					{
						Success = false,
						Error = sealError
					};
				}

				// Add the replacement item back into the original slot when possible.
				if (!playerWithItemBeingEnhanced.Inventory.AddItem(originalSlot, newItem)
					&& !playerWithItemBeingEnhanced.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newItem))
                {
                    playerWithItemBeingEnhanced.CreateItemOnTheGround(newItem);
                    playerWithItemBeingEnhanced.Out.SendMessage("Your inventory is full, the enhanced item has been placed on the ground!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
				replacementDelivered = true;

				// Persist only after the paid replacement has been delivered. Rewards come as the item awakens.
				GameServer.Database.AddObject(newItemData);
				// The new enhancement joins the item's awakening where it already is.
				QualityAssessmentService.CatchUpAwakening(playerWithItemBeingEnhanced, newItem, newItemData);
                //ItemDataCache.Update(newItemData); // Update cache

				enhancerPlayer.OnDoAction(EPlayerAction.EnhanceItem, new EnhanceEventArgs(newItem, enhancerPlayer, playerWithItemBeingEnhanced, eSkill));

				if (!string.Equals(enhancerPlayer.AccountName, playerWithItemBeingEnhanced.AccountName, StringComparison.OrdinalIgnoreCase))
					RealmStandingService.AwardSource(enhancerPlayer, EStandingSource.EnhanceForOther);

				AuditLogService.Record(playerWithItemBeingEnhanced, AuditLogService.ItemEnhanced, new
				{
					enhancer = AuditLogService.SnapshotPlayer(enhancerPlayer),
					itemOwner = AuditLogService.SnapshotPlayer(playerWithItemBeingEnhanced),
					craftSkill = eSkill.ToString(),
					usesDarknessFallsSeals,
					materialId,
					materialsNeeded,
					originalItem = AuditLogService.SnapshotItem(originalItem),
					enhancedItem = AuditLogService.SnapshotItem(newItem),
					preview = new
					{
						preview?.QualityIncrease,
						preview?.LevelIncrease,
						preview?.Tier,
						preview?.CombinedTier,
						preview?.ItemTier,
						preview?.EffectiveTierDifference,
						preview?.statToAdd,
						preview?.statToAddValue,
						preview?.spellcraftSpellName
					}
				});

                enhancerPlayer.Out.SendMessage($"You have successfully enhanced {originalItem.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                playerWithItemBeingEnhanced.Out.SendMessage(
                    QualityAssessmentService.IsSharedQualityAssessmentCompleted(newItem.ItemData)
                        ? $"{originalItem.Name} has already finished all its stages, so this enhancement works in full now."
                        : $"Wear {originalItem.Name} and defeat green or harder foes: its bonuses unlock in three stages.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                enhanceResult.Success = true;
                return enhanceResult;
            }
            catch (Exception ex)
            {
                if (removedOriginal != null && !replacementDelivered)
                {
                    eInventorySlot restoreSlot = (eInventorySlot)removedOriginal.SlotPosition;
                    if (!playerWithItemBeingEnhanced.Inventory.AddItem(restoreSlot, removedOriginal)
                        && !playerWithItemBeingEnhanced.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, removedOriginal))
                        playerWithItemBeingEnhanced.CreateItemOnTheGround(removedOriginal);
                }
                log.Error($"Error completing enhancement for player {enhancerPlayer.Name}: {ex}");
                enhancerPlayer.Out.SendMessage("An error occurred while enhancing your item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return new EnhancementResult { Success = false, Error = "Enhancement failed" };
            }
        }

		private static bool TryGetLiveEnhancementItem(GamePlayer player, GameInventoryItem requestedItem, out GameInventoryItem liveItem, out string error)
		{
			liveItem = null;
			error = null;

			if (player?.Inventory == null || requestedItem == null || string.IsNullOrEmpty(requestedItem.ObjectId))
			{
				error = "Enhancement item could not be found";
				return false;
			}

			DbInventoryItem currentItem;
			lock (player.Inventory.Lock)
			{
				currentItem = player.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == requestedItem.ObjectId);
				if (currentItem == null)
				{
					error = "The item being enhanced is no longer in your inventory";
					return false;
				}

				if (currentItem.OwnerID != player.InternalID)
				{
					error = "The item being enhanced is no longer owned by the expected character";
					return false;
				}

				eInventorySlot currentSlot = (eInventorySlot)currentItem.SlotPosition;
				if (!GameInventoryObjectExtensions.IsCharacterInventorySlot(currentSlot))
				{
					error = "The item being enhanced must remain in your character inventory";
					return false;
				}

				DbInventoryItem slotItem = player.Inventory.GetItem(currentSlot);
				if (slotItem == null || slotItem.ObjectId != currentItem.ObjectId)
				{
					error = "The item being enhanced moved while the enhancement was completing";
					return false;
				}
			}

			liveItem = currentItem as GameInventoryItem ?? new GameInventoryItem(currentItem);
			return true;
		}

		private static bool TryRemoveLiveEnhancementItem(GamePlayer player, GameInventoryItem requestedItem, out GameInventoryItem liveItem, out string error)
		{
			liveItem = null;
			error = null;

			if (player?.Inventory == null)
			{
				error = "Enhancement item could not be found";
				return false;
			}

			lock (player.Inventory.Lock)
			{
				if (!TryGetLiveEnhancementItem(player, requestedItem, out liveItem, out error))
					return false;

				if (!player.Inventory.RemoveItem(liveItem))
				{
					error = "Enhancement could not replace the original item";
					log.Error($"{error}: player={player.Name}, item={liveItem.Name}, objectId={liveItem.ObjectId}, slot={liveItem.SlotPosition}");
					return false;
				}
			}

			return true;
		}

		private DbItemData CreateEnhancedItemData(DbItemUnique originalItem, GamePlayer enhancer, GamePlayer targetPlayer, DbItemData itemDataToCopy, GameInventoryItem inventoryItem, GameInventoryItem preEnhancementItem, EnhancementPreview preview)
        {
            // Determine if this is primary or secondary enhancement
			bool isPrimarySkill = IsPrimaryEnhancementSkill(eSkill);
			// The item keeps its awakening progress: a new enhancement joins it rather than restarting it.
			long sharedQualityAssessmentXP = QualityAssessmentService.GetSharedQualityAssessmentXP(itemDataToCopy);
			bool sharedQualityAssessmentCompleted = QualityAssessmentService.IsSharedQualityAssessmentCompleted(itemDataToCopy);

            DbItemData itemData = new DbItemData
            {
                ObjectId = inventoryItem.ObjectId,
                QualityAssessmentXP = sharedQualityAssessmentXP,
                CraftedBy = itemDataToCopy?.CraftedBy ?? string.Empty,
                AccountCraftedBy = itemDataToCopy?.AccountCraftedBy ?? string.Empty,
                CraftedInTown = itemDataToCopy?.CraftedInTown ?? string.Empty,
                IsCrafted = itemDataToCopy?.IsCrafted ?? false,
                BoughtInTown = itemDataToCopy?.BoughtInTown ?? string.Empty,
                ItemLevelPreEnhancement = itemDataToCopy?.ItemLevelPreEnhancement ?? originalItem.Level,
				EnhancedBy = itemDataToCopy?.EnhancedBy ?? string.Empty,
				AccountEnhancedBy = itemDataToCopy?.AccountEnhancedBy ?? string.Empty,
				BaseEnhancementType = itemDataToCopy?.BaseEnhancementType ?? 0,
				QualityAssessmentCompleted = itemDataToCopy?.QualityAssessmentCompleted ?? false,
				AlchemyEnhancedBy = itemDataToCopy?.AlchemyEnhancedBy ?? string.Empty,
				AccountAlchemyEnhancedBy = itemDataToCopy?.AccountAlchemyEnhancedBy ?? string.Empty,
				SpellcraftEnhancedBy = itemDataToCopy?.SpellcraftEnhancedBy ?? string.Empty,
				AccountSpellcraftEnhancedBy = itemDataToCopy?.AccountSpellcraftEnhancedBy ?? string.Empty,
				HasAlchemyEnhancement = itemDataToCopy?.HasAlchemyEnhancement ?? false,
				HasSpellcraftEnhancement = itemDataToCopy?.HasSpellcraftEnhancement ?? false,
            };

            // Set enhancement fields based on type
            if (eSkill == eCraftingSkill.Alchemy)
            {
				itemData.AlchemyEnhancedBy = enhancer.Name;
				itemData.AccountAlchemyEnhancedBy = enhancer.AccountName;
				itemData.HasAlchemyEnhancement = true;
            }
            else if (eSkill == eCraftingSkill.SpellCrafting)
            {
				itemData.SpellcraftEnhancedBy = enhancer.Name;
				itemData.AccountSpellcraftEnhancedBy = enhancer.AccountName;
				itemData.HasSpellcraftEnhancement = true;
            }
            else if (isPrimarySkill)
            {
                itemData.EnhancedBy = enhancer.Name;
                itemData.AccountEnhancedBy = enhancer.AccountName;
				itemData.BaseEnhancementType = (int)eSkill;
				itemData.QualityAssessmentXP = sharedQualityAssessmentXP;
				itemData.QualityAssessmentCompleted = sharedQualityAssessmentCompleted;
            }
            else
            {
                itemData.BaseEnhancementType = (int)eSkill;
            }
			QualityAssessmentService.SyncSharedQualityAssessment(itemData);

			ItemMetadata md = itemDataToCopy != null ? itemDataToCopy.GetMetadata() : null;
			if (md == null)
			{
				md = new ItemMetadata();
			}
			if (itemDataToCopy?.QualityAssessmentCompleted == true && itemDataToCopy.BaseEnhancementType > 0)
			{
				AddCompletedEnhancementTypeToMetadata(md, (eCraftingSkill)itemDataToCopy.BaseEnhancementType);
			}
			if (itemDataToCopy?.QualityAssessmentCompleted == true && itemDataToCopy.HasAlchemyEnhancement)
			{
				AddCompletedEnhancementTypeToMetadata(md, eCraftingSkill.Alchemy);
			}
			if (itemDataToCopy?.QualityAssessmentCompleted == true && itemDataToCopy.HasSpellcraftEnhancement)
			{
				AddCompletedEnhancementTypeToMetadata(md, eCraftingSkill.SpellCrafting);
			}

			if (eSkill == eCraftingSkill.SpellCrafting && md.AdditionalData.SpellcraftEnhancementTier <= 0)
			{
				md.AdditionalData.SpellcraftEnhancementTier = SpellCrafting.GetEnhancementTierForLevel(itemData.ItemLevelPreEnhancement > 0 ? itemData.ItemLevelPreEnhancement : originalItem.Level);
				md.AdditionalData.SpellcraftEnhancementPassive = string.Empty;
				md.AdditionalData.SpellcraftEnhancementSpellSlot = null;
				md.AdditionalData.SpellcraftEnhancementStatSlot = 0;
				md.AdditionalData.SpellcraftEnhancementStatProperty = 0;
				md.AdditionalData.SpellcraftEnhancementStatValue = 0;
			}

			// Infusion picks key on the item's first identity, so later enhancements keep offering the same results.
			if (string.IsNullOrEmpty(md.AdditionalData.InfusionSeed))
				md.AdditionalData.InfusionSeed = SpellCrafting.GetSpellcraftEnhancementSourceKey(preEnhancementItem);

			// The replacement item gets a new ObjectId, and an unpinned spellcraft enhancement is resolved by
			// hashing that ObjectId. Pin it against the pre-enhancement identity so the buff cannot change here.
			if (itemData.HasSpellcraftEnhancement || md.AdditionalData.SpellcraftEnhancementTier > 0)
			{
				string spellcraftSourceKey = SpellCrafting.GetSpellcraftEnhancementSourceKey(preEnhancementItem);
				if (string.IsNullOrEmpty(spellcraftSourceKey))
					spellcraftSourceKey = inventoryItem.ObjectId;

				SpellCrafting.PinSpellcraftEnhancementSelection(md, spellcraftSourceKey);
			}

			bool hadEnhancement = QualityAssessmentService.HasAnyEnhancement(itemDataToCopy);

			// Later enhancements keep the level and quality the item had before its first one, so stage gains
			// and the masterpiece roll stay based on the item as it really started.
			if (!hadEnhancement || md.OriginalLevel <= 0)
			{
				md.OriginalLevel = originalItem.Level;
				md.OriginalQuality = originalItem.Quality;
			}
			md.CurrentLevel = originalItem.Level;

			bool grantsSkillRewards = GrantsEnhancementSkillRewards(enhancer as BTPlayer, eSkill);
			bool grantsCompletionXp = GrantsEnhancementCompletionXp(enhancer as BTPlayer, targetPlayer as BTPlayer, eSkill);
			QualityAssessmentService.SetEnhancementRewardPolicy(
				md,
				grantsSkillRewards,
				grantsCompletionXp || (hadEnhancement && md.AdditionalData.EnhancementAwardsCompletionXp));
			RecordAwakening(md.AdditionalData, itemDataToCopy, preview);
			itemData.SetMetadata(md);

			itemData.IsPersisted = true;
            itemData.AllowAdd = true;

            return itemData;
        }

		/// <summary>
		/// Starts the new enhancement at awakening step 0; QualityAssessmentService.CatchUpAwakening then gives it
		/// the steps the item has already reached. A Forge from before step tracking is pinned at the steps it
		/// has already had, so they are not granted again.
		/// </summary>
		private void RecordAwakening(ItemMetadataAdditionalData additionalData, DbItemData previousItemData, EnhancementPreview preview)
		{
			if (previousItemData?.BaseEnhancementType > 0)
				additionalData.ForgeStepsApplied ??= QualityAssessmentService.GetAwakeningStep(previousItemData);

			switch (eSkill)
			{
				case eCraftingSkill.Alchemy:
					additionalData.AlchemyStepsApplied = 0;
					RecordInfusion(additionalData, preview);
					break;
				case eCraftingSkill.SpellCrafting:
					additionalData.SpellcraftStepsApplied = 0;
					RecordInfusion(additionalData, preview);
					break;
				default:
					if (UsesItemCraftEnhancementSlot(eSkill))
						additionalData.ForgeStepsApplied = 0;
					break;
			}
		}

		/// <summary>
		/// Stores exactly what an infusion grants, as previewed, so it can awaken step by step.
		/// </summary>
		protected virtual void RecordInfusion(ItemMetadataAdditionalData additionalData, EnhancementPreview preview)
		{
		}

		private static void AddCompletedEnhancementTypeToMetadata(ItemMetadata metadata, eCraftingSkill skill)
		{
			if (metadata?.AdditionalData == null || skill == eCraftingSkill.NoCrafting || MetadataContainsEnhancementSkill(metadata, skill))
				return;

			metadata.AdditionalData.CompletedEnhancementTypes.Add((int)skill);
		}

        public virtual EnhancementResult EnhanceItem(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, EnhancementPreview preview, DbItemUnique unique, GameInventoryItem originalItem)
        {
            

            return new EnhancementResult()
            {
                // Enhancement marked for later application
            };
        }
        public virtual List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            List<string> messages = new List<string>();
            
            // No immediate enhancement effects message
            string crafterName = EnhancementManager.GetCrafterName(eSkill);
            messages.Add($"Item has been marked for enhancement by {crafterName}!");
            messages.Add("Enhancement bonuses unlock in three stages as you fight.");
            messages.Add("Equip this item and fight green+ level mobs to progress its stages.");
            
            return messages;
        }

        /// <summary>
        /// Determines if a crafting skill is a primary enhancement skill
        /// </summary>
        protected virtual bool IsPrimaryEnhancementSkill(eCraftingSkill skill)
        {
            return skill == eCraftingSkill.WeaponCrafting ||
                   skill == eCraftingSkill.ArmorCrafting ||
                   skill == eCraftingSkill.Fletching ||
				   skill == eCraftingSkill.Tailoring ||
				   skill == eCraftingSkill.SpellCrafting ||
				   skill == eCraftingSkill.Alchemy;
        }

        /// <summary>
        /// Determines if a crafting skill is a secondary enhancement skill
        /// </summary>
        protected virtual bool IsSecondaryEnhancementSkill(eCraftingSkill skill)
        {
			return false;
        }

        /// <summary>
        /// Checks if the item is a staff
        /// </summary>
        protected virtual bool IsStaff(GameInventoryItem item)
        {
            return item.Object_Type == (int)eObjectType.Staff || item.Object_Type == (int)eObjectType.MaulerStaff;
        }

        /// <summary>
        /// Applies the "All Focus" bonus to staves enhanced by fletching, spellcrafting, or alchemy
        /// </summary>
        protected virtual void ApplyStaffFocusBonus(DbItemUnique unique, GameInventoryItem originalItem)
        {
            if (eSkill == eCraftingSkill.Fletching || eSkill == eCraftingSkill.SpellCrafting || eSkill == eCraftingSkill.Alchemy)
            {
                // Find the first empty bonus slot or existing AllFocusLevels bonus
                int focusSlot = -1;
                
                // Check existing bonuses for AllFocusLevels
                for (int i = 0; i < 10; i++)
                {
                    eProperty bonusType = (eProperty)unique.GetBonusType2(i);
                    if (bonusType == eProperty.AllFocusLevels)
                    {
                        focusSlot = i;
                        break;
                    }
                }
                
                // If no existing AllFocusLevels bonus, find first empty slot
                if (focusSlot == -1)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        eProperty bonusType = (eProperty)unique.GetBonusType2(i);
                        if (bonusType == eProperty.Undefined)
                        {
                            focusSlot = i;
                            break;
                        }
                    }
                }
                
                // Apply the focus bonus only if we found a slot
                if (focusSlot != -1)
                {
                    int currentFocusValue = unique.GetBonusAmount(focusSlot);
                    int newFocusValue = Math.Max(currentFocusValue, unique.Level);
                    
                    // Set the bonus type and value
                    unique.SetBonusType(focusSlot, (int)eProperty.AllFocusLevels);
                    unique.SetBonusAmount2(focusSlot, newFocusValue);
                }
            }
        }

        /// <summary>
        /// Applies unique spell effects for spellcraft enhancements
        /// </summary>
        protected virtual void ApplySpellcraftUniqueSpells(GamePlayer player, DbItemUnique unique, GameInventoryItem originalItem)
        {/*
            // Create the spellcraft enhancement spell
            var spell = CreateSpellcraftEnhancementSpell(unique);
            
            // Add the spell to the database if it doesn't exist
            var existingSpell = GameServer.Database.FindObjectByKey<DbSpell>(spell.KeyName);
            if (existingSpell == null)
            {
                GameServer.Database.AddObject(spell);
            }
            
            // Set the spell on the item
            unique.SpellID = spell.ID;
            unique.Charges = 0; // Passive effect
            unique.MaxCharges = 0;
            unique.ProcSpellID = 0;
            unique.ProcChance = 0;
            unique.SpellCharges = 0;
            unique.SpellCharges1 = 0;*/
        }

        /// <summary>
        /// Creates a spellcraft enhancement spell for the given item
        /// </summary>
        protected virtual DbSpell CreateSpellcraftEnhancementSpell(DbItemUnique unique)
        {
			return null;
			/*
            // Generate a unique spell ID based on the item ID
            int spellId = 100000 + Math.Abs(unique.Id_nb.GetHashCode()) % 10000;
            
            var spell = new DbSpell();
            spell.SpellID = spellId;
            spell.KeyName = $"SpellcraftEnhancement_{unique.Id_nb}";
            spell.Name = "Spellcraft Enhancement";
            spell.Description = "Provides unique bonuses that stack with player buffs";
            spell.Type = (int)eSpellType.SpellcraftEnhancement;
            spell.Value = unique.Level; // Pass the item level as the spell value
            spell.Duration = 0; // Permanent while equipped
            spell.Target = "Self";
            spell.SpellGroup = 0;
            spell.EffectGroup = 0;
            spell.Radius = 0;
            spell.Range = 0;
            spell.Power = 0;
            spell.CastTime = 0;
            spell.Damage = 0;
            spell.DamageType = 0;
            spell.Frequency = 0;
            spell.Pulse = 0;
            spell.PulsePower = 0;
            spell.RecastDelay = 0;
            spell.ResurrectHealth = 0;
            spell.ResurrectMana = 0;
            spell.LifeDrainReturn = 0;
            spell.AmnesiaChance = 0;
            spell.Message1 = "";
            spell.Message2 = "";
            spell.Message3 = "";
            spell.Message4 = "";
            spell.InstrumentRequirement = 0;
            spell.Concentration = 0;
            spell.Level = 1;
            spell.Uninterruptible = false;
            spell.MoveCast = true;
            spell.ClientEffect = 0;
            spell.Icon = 0;
            spell.TooltipId = 0;
            spell.PackageID = "";
            spell.SubSpellID = 0;
            spell.MultipleTargets = false;
            spell.AllowBolt = false;
            spell.IsFocus = false;
            spell.IsHarmful = false;
            spell.IsSecondary = false;
            spell.IsPrimary = false;
            spell.SharedTimerGroup = 0;
            spell.IsPulsing = false;
            
            return spell;*/
        }

        /// <summary>
        /// Applies automatic enhancement marking to items crafted with main crafting skills
        /// NOTE: This only marks the item for enhancement - no immediate stat changes are applied
        /// Enhancement effects are applied later during Quality Assessment completion
        /// </summary>
        protected virtual void ApplyAutoEnhancement(GamePlayer player, GameInventoryItem newItem, DbItemUnique unique)
        {
            // Update item description to show enhancement (marking only)
            string crafterName = EnhancementManager.GetCrafterName(eSkill);
            // Create and update item data (marking for enhancement)
            if (!string.IsNullOrEmpty(newItem.Id_nb))
            {
				log.Info($"Auto applying enhancement to {newItem.Id_nb}");
                if (newItem.ItemData == null)
                {
                    newItem.ItemData = new DbItemData
                    {
                        ObjectId = newItem.ObjectId,
                        CraftedBy = player.Name,
                        AccountCraftedBy = player.AccountName,
                        EnhancedBy = player.Name,
                        AccountEnhancedBy = player.AccountName,
                        BaseEnhancementType = (int)eSkill,
                        IsCrafted = true,
                        ItemLevelPreEnhancement = newItem.Level
                    };
                    
                    // Check if player is in a town and record it
                    var townController = QuestGenTimer.FindTownInfluenceController(
                        player.CurrentRegionID, player.X, player.Y, player.Z);
                    if (townController != null)
                    {
                        newItem.ItemData.CraftedInTown = townController.Name;
                    }

                    newItem.ItemData.Dirty = true; // Mark for periodic save
                    //ItemDataCache.Update(newItem.ItemData); // Update cache
                }
                else
                {
                    newItem.ItemData.CraftedBy = player.Name;
                    newItem.ItemData.AccountCraftedBy = player.AccountName;
                    newItem.ItemData.EnhancedBy = player.Name;
                    newItem.ItemData.AccountEnhancedBy = player.AccountName;
                    newItem.ItemData.BaseEnhancementType = (int)eSkill;
                    newItem.ItemData.IsCrafted = true;
                    // Only set ItemLevelPreEnhancement if not already set (preserve original value)
                    if (newItem.ItemData.ItemLevelPreEnhancement == 0)
                    {
                        newItem.ItemData.ItemLevelPreEnhancement = newItem.Level;
                    }
                    
                    // Check if player is in a town and record it
                    var townController = QuestGenTimer.FindTownInfluenceController(
                        player.CurrentRegionID, player.X, player.Y, player.Z);
                    if (townController != null)
                    {
                        newItem.ItemData.CraftedInTown = townController.Name;
                    }

                    newItem.ItemData.Dirty = true; // Mark for periodic save
                    //ItemDataCache.Update(newItem.ItemData); // Update cache
                }

                // Update metadata with enhancement date
                var metadata = QualityAssessmentService.GetItemMetadata(newItem);
                metadata.EnhancedDate = DateTime.UtcNow;
                QualityAssessmentService.UpdateItemMetadata(newItem, metadata);
            }

            // Notify the player - no immediate enhancement effects
            player.Out.SendMessage($"Your crafted {newItem.Name} has been marked for enhancement by {crafterName}! " +
                                  "Enhancement bonuses unlock in three stages as you fight.", 
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

    }
}
