using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.Language;
using NLog.Targets;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace DOL.GS
{
	/// <summary>
	/// The class holding all salvage functions
	/// </summary>
	public class Salvage
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		#region Declaration

		/// <summary>
		/// The SalvageYield entry for the item being salvaged
		/// </summary>
		protected const string SALVAGE_YIELD = "SALVAGE_YIELD";

		/// <summary>
		/// The item being salvaged
		/// </summary>
		protected const string SALVAGED_ITEM = "SALVAGED_ITEM";
		
		protected const string SALVAGE_QUEUE = "SALVAGE_QUEUE";

		#endregion

		public static void StopWork(GamePlayer player)
		{
            player.TempProperties.SetProperty(SALVAGE_QUEUE, null);
			EnhanceComplete.TryCancelScheduledEnhancement(player);
            player.CraftTimer?.Stop();
            player.Out.SendCloseTimerWindow();
        }
		public static bool IsSalvaging(GamePlayer player)
		{

            IList<DbInventoryItem> itemList = player.TempProperties.GetProperty<IList<DbInventoryItem>>(SALVAGE_QUEUE, null);
			if (itemList == null || itemList.Count == 0)
			{
				return false;
			}
			return true;
        }

		#region First call function and callback

		/// <summary>
		/// Begin salvaging an inventory item
		/// </summary>
		/// <param name="item"></param>
		/// <param name="player"></param>
		/// <returns></returns>
		public static int BeginWork(GamePlayer player, DbInventoryItem item)
		{
            DbSalvageYield salvageYield = null;
            DbInventoryItem salvageBasis = item;

            if (!IsAllowedToBeginWork(player, item))
			{
				return 0;
            }
            // int salvageLevel = CraftingMgr.GetItemCraftLevel(item) / 100;
            // if(salvageLevel > 9) salvageLevel = 9; // max 9

            var sCalc = new SalvageCalculator();
            var returnSalvage = sCalc.GetSalvage(player, salvageBasis);

            if (item.PackageID == "trashloot")
            {
                returnSalvage = new TrashLootSalvageCalculator().GetSalvage(player, item);
            }
            else if (item.PackageID == "darknessfallsmerchants")
            {
                returnSalvage = new DarknessFallsSalvageCalculator().GetSalvage(player, item);
            }
            salvageYield = new DbSalvageYield();
            salvageYield.Count = returnSalvage.Count;
            salvageYield.MaterialId_nb = returnSalvage.ID;

            if (salvageYield.MaterialId_nb == string.Empty)
			{
				player.Out.SendMessage($"No material set for this item {item.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return 0;
			}

            // Calculate a penalty based on players secondary crafting skill level
            eCraftingSkill skill = CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis);
            var tiersBelow = Math.Max((CraftingMgr.GetItemCraftLevel(salvageBasis) - player.GetCraftingSkillValue(skill)) / 100.0f, 0);

            salvageYield.Count = salvageYield.Count < 1 ? 0 : GetYieldPenalty(player, skill, salvageBasis, salvageYield.Count, tiersBelow);
            
			/* empty commented out 20th sept, we now do this check in IsAllowedToSalvage
			 * if (salvageYield.Count < 1)
            {
                player.Out.SendMessage($"Your {skill} is so low that you wouldn't get any materials for salvaging {item.Template.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }*/

            if (tiersBelow > 0)
            {
                player.Out.SendMessage($"Your {skill} is too low to salvage {item.Template.Name} efficiently and so you will obtain fewer materials.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

			player.Stealth(false);
            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.BeginSalvage", item.Template.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Increase the time it takes to salvage based on how many tiers below the player is from the item they are salvaging
            // Plus a base time of 200ms per item in the salvage yield
            double ms = (double)salvageYield.Count * 200 + 1000 * tiersBelow * Properties.CRAFTING_SALVAGE_EXTRA_TIME_SECONDS;
			if (ms < 1000)
				ms = 1000;

			int seconds = (int)Math.Floor(ms / 1000);

			player.Out.SendTimerWindow(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.Salvaging", item.Name), seconds);
            player.CraftTimer = new ECSGameTimer(player)
            {
                Callback = new ECSGameTimer.ECSTimerCallback(Proceed)
            };
            player.CraftTimer.Properties.SetProperty(AbstractCraftingSkill.PLAYER_CRAFTER, player);
			player.CraftTimer.Properties.SetProperty(SALVAGED_ITEM, item);
			player.CraftTimer.Properties.SetProperty(SALVAGE_YIELD, salvageYield);

            player.CraftTimer.Start(seconds * 1000);
			return 1;
		}
		
        private static int GetYieldPenalty(GamePlayer player, eCraftingSkill skill, DbInventoryItem item, int salvageCount, float tiersBelowItemSkill)
        {
			if (skill == eCraftingSkill.GemCutting)
			{
				return 1; //For now, gemcutting always gives 1 mat
			}
            int returnCount = salvageCount;

            if (tiersBelowItemSkill > 0)
            {
                // for every 1 tier below the item skill, reduce the salvage yield by 30%
                float penalizedAmount = returnCount * (1 - tiersBelowItemSkill * Properties.CRAFTING_SALVAGE_TIER_PENALTY_PERCENT);
                returnCount = (int)Math.Floor(penalizedAmount);
                if (salvageCount > 0 && penalizedAmount > 0)
                {
                    // Keep a non-zero salvage result when the player is still eligible and the penalty
                    // only rounded a fractional remainder below 1.
                    returnCount = Math.Max(returnCount, 1);
                }
                returnCount = Math.Max(returnCount, 0);

                if (player.Client.Account.PrivLevel != 1)
                {
                    player.Out.SendDebugMessage($"SkillBelow = true - Returning only {returnCount} out of {salvageCount} due to {tiersBelowItemSkill} tiers below item skill and a {Properties.CRAFTING_SALVAGE_TIER_PENALTY_PERCENT}% penalty per lower tier.");
                }
            }
            else
            {
                if (player.Client.Account.PrivLevel != 1)
                {
                    player.Out.SendDebugMessage($"SkillBelow = false - Returning full amount: {returnCount}" );
                }
            }
            
            return returnCount;
        }
		
		public static int BeginWorkList(GamePlayer player, IList<DbInventoryItem> itemList)
		{
			player.TempProperties.SetProperty(SALVAGE_QUEUE,itemList);
			EnhanceComplete.TryCancelScheduledEnhancement(player);
			player.CraftTimer?.Stop();
			player.Out.SendCloseTimerWindow();
			if (itemList == null || itemList.Count == 0) return 0;
			return BeginWork(player, itemList[0]);
		}

		/// <summary>
		/// Begin salvaging a siege weapon
		/// </summary>
		/// <param name="player"></param>
		/// <param name="siegeWeapon"></param>
		/// <returns></returns>
		public static int BeginWork(GamePlayer player, GameSiegeWeapon siegeWeapon)
		{
			if (siegeWeapon == null)
				return 0;
			// Galenas
			siegeWeapon.ReleaseControl();
			siegeWeapon.RemoveFromWorld();
			bool error = false;
			var recipe = DOLDB<DbCraftedItem>.SelectObject(DB.Column("Id_nb").IsEqualTo(siegeWeapon.ItemId));

			if (recipe == null)
            {
				player.Out.SendMessage("Error retrieving salvage data!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				log.Error("Salvage Siege Error: DBCraftedItem is null for" + siegeWeapon.ItemId);
				return 1;
            }

			var rawMaterials = DOLDB<DbCraftedXItem>.SelectObjects(DB.Column("CraftedItemId_nb").IsEqualTo(recipe.Id_nb));

			if (rawMaterials == null || rawMaterials.Count == 0)
            {
				player.Out.SendMessage("No raw materials provided for this siege weapon!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				log.Error("Salvage Siege Error: No Raw Materials found for " + siegeWeapon.ItemId);
				return 1;
            }

            if (player.IsCrafting || player.IsSalvagingOrRepairing)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.IsAllowedToBeginWork.EndCurrentAction"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }
			DbInventoryItem item;
			DbItemTemplate template;
			foreach (DbCraftedXItem material in rawMaterials)
			{
				template = GameServer.Database.FindObjectByKey<DbItemTemplate>(material.IngredientId_nb);

				if (template == null)
				{
					player.Out.SendMessage("Missing raw material " + material.IngredientId_nb + "!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					log.Error("Salvage Siege Error: Raw Material not found " + material.IngredientId_nb);
					return 1;
				}

				item = GameInventoryItem.Create(template);
				item.Count = material.Count;
				if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
				{
					error = true;
					break;
				}
				InventoryLogging.LogInventoryAction("(salvage)", player, eInventoryActionType.Craft, item.Template, item.Count);
			}

			if (error)
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.NoRoom"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return 1;
		}

		/// <summary>
		/// Called when craft time is finished
		/// </summary>
		/// <param name="timer"></param>
		/// <returns></returns>
		protected static int Proceed(ECSGameTimer timer)
		{
			BTPlayer player = timer.Properties.GetProperty<BTPlayer>(AbstractCraftingSkill.PLAYER_CRAFTER);
			DbInventoryItem itemToSalvage = timer.Properties.GetProperty<DbInventoryItem>(SALVAGED_ITEM);
			DbSalvageYield yield = timer.Properties.GetProperty<DbSalvageYield>(SALVAGE_YIELD);
			IList<DbInventoryItem> itemList = player.TempProperties.GetProperty<IList<DbInventoryItem>>(SALVAGE_QUEUE);
			int materialCount = yield.Count;

			if (player == null || itemToSalvage == null || yield == null || materialCount == 0)
			{
				player.Out.SendMessage("Error retrieving salvage data for this item!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				log.Error("Salvage: There was a problem getting back salvage info from the craft timer.");
				return 0;
			}

			DbItemTemplate rawMaterial = null;

			if (string.IsNullOrEmpty(yield.MaterialId_nb) == false)
			{
				rawMaterial = GameServer.Database.FindObjectByKey<DbItemTemplate>(yield.MaterialId_nb);
			}

			if (rawMaterial == null)
			{
				player.Out.SendMessage("Error finding the raw material needed to salvage this item!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				log.Error("Salvage: Error finding raw material " + yield.MaterialId_nb);
				return 0;
			}

			player.CraftTimer?.Stop();
			player.Out.SendCloseTimerWindow();
			bool auditHighUtilitySalvage = AuditLogService.IsHighUtility(itemToSalvage);
			object salvagedItemAuditSnapshot = auditHighUtilitySalvage ? AuditLogService.SnapshotItem(itemToSalvage) : null;

			/*
			if (!player.Inventory.RemoveItem(itemToSalvage)) // clean the free of the item to salvage
			{
				player.Out.SendMessage("Error finding the item to salvage!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				return 0;
            }*/

			if (itemToSalvage.Count <= 1)
            {
				itemToSalvage.AddBreadcrumb($"salvaging");
                if (!player.Inventory.RemoveItem(itemToSalvage)) // clean the free of the item to salvage
                {
                    player.Out.SendMessage("Error finding the item to salvage!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return 0;
                }
                
                // Mark item as deleted in database
                QualityAssessmentService.MarkItemAsDeleted(itemToSalvage);
            } 
            else
			{
                if (!player.Inventory.RemoveCountFromStack(itemToSalvage, 1)) // clean the free of the item to salvage
                {
                    player.Out.SendMessage("Error finding the item to salvage!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return 0;
                }
                
                // Mark item as deleted in database if entire stack was removed
                if (itemToSalvage.Count == 0)
                {
                    QualityAssessmentService.MarkItemAsDeleted(itemToSalvage);
                }
            }
            InventoryLogging.LogInventoryAction(player, "(salvage)", eInventoryActionType.Craft, itemToSalvage.Template, itemToSalvage.Count);

			Dictionary<int, int> changedSlots = new Dictionary<int, int>(5); // value: < 0 = new item count; > 0 = add to old
			lock (player.Inventory.Lock)
			{
				int count = materialCount;
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item == null) continue;
					if (item.Id_nb != rawMaterial.Id_nb) continue;
					if (item.Count >= item.MaxCount) continue;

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

				if(count > 0) // Add new object
				{
					eInventorySlot firstEmptySlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
					changedSlots.Add((int)firstEmptySlot, -count); // Create the item in the free slot (always at least one)
				}
				
			}

			DbInventoryItem newItem;

			player.Inventory.BeginChanges();
			Dictionary<int, int>.Enumerator enumerator = changedSlots.GetEnumerator();
			while (enumerator.MoveNext())
			{
				KeyValuePair<int, int> de = enumerator.Current;
				int countToAdd = de.Value;
				if(countToAdd > 0)	// Add to exiting item
				{
					newItem = player.Inventory.GetItem((eInventorySlot)de.Key);
					player.Inventory.AddCountToStack(newItem, countToAdd);
					InventoryLogging.LogInventoryAction("(salvage)", player, eInventoryActionType.Craft, newItem.Template, countToAdd);
				}
				else
				{
					newItem = GameInventoryItem.Create(rawMaterial);
					newItem.Count = -countToAdd;
					player.Inventory.AddItem((eInventorySlot)de.Key, newItem);
					InventoryLogging.LogInventoryAction("(salvage)", player, eInventoryActionType.Craft, newItem.Template, newItem.Count);
				}
			}

            DbInventoryItem salvageBasis = itemToSalvage;
            eCraftingSkill skill = CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis);
			if (itemToSalvage.PackageID == "trashloot") {
                skill = TrashLootSalvageCalculator.GetCraftSkillForLoot(itemToSalvage);
                if (player.GetCraftingSkillValue(skill) < 500)
				{
					player.GainCraftingSkill(skill, 1);
				}
			}
			else if (skill != eCraftingSkill.BasicCrafting)
			{
                //if (player.GetCraftingSkillValue(skill) < (0.75 * CraftingMgr.GetItemCraftLevel(item)))
                int min = (int)(0.75 * CraftingMgr.GetItemCraftLevel(salvageBasis));
				int max = salvageBasis.Level * 25;
				if (player.GetCraftingSkillValue(skill) < max)
				{
					player.GainCraftingSkill(skill, 1);
				}
            } 
			else
			{
				player.Say($"this item has no skillz");
            }
            player.Out.SendUpdateCraftingSkills();

            player.Inventory.CommitChanges();
			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.Proceed.GetBackMaterial", materialCount, rawMaterial.Name, itemToSalvage.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			if (auditHighUtilitySalvage)
			{
				AuditLogService.Record(player, AuditLogService.HighUtilityItemSalvaged, new
				{
					player = AuditLogService.SnapshotPlayer(player),
					item = salvagedItemAuditSnapshot,
					material = AuditLogService.SnapshotItem(rawMaterial),
					materialCount,
					craftSkill = skill.ToString()
				});
			}

            player.Notify(GamePlayerEvent.SalvageItem, player, new SalvageEventArgs(itemToSalvage));
			player.OnDoAction(EPlayerAction.SalvageItem, new SalvageEventArgs(itemToSalvage));

            
            if (itemList == null) return 0;
			player.CraftTimer?.Stop();
			player.CraftTimer = null;
			if (itemList.Count > 0)
			{
				var firstItem = itemList[0];
				if (firstItem.Count == 0 || firstItem.OwnerID == null)
				{
					itemList.RemoveAt(0);
				}
				BeginWorkList(player, itemList);
			}

			return 1;
		}
		
		#endregion
		
		#region Requirement check

		/// <summary>
		/// Check if the player can begin to salvage an item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		public static bool IsAllowedToBeginWork(GamePlayer player, DbInventoryItem item, bool mute = false)
		{
			DbInventoryItem salvageBasis = item;

			if (!ServerProperties.Properties.SALVAGE_ENABLED)
			{
				player.Out.SendMessage($"Salvaging is temporarily disabled!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
				return false;
			}
			if (item is BlackthornPattern) return false;

            /*
			if (player.InCombat && !player.IsSitting)
			{
				if (!mute)
					player.Out.SendMessage("You can't salvage while in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}*/

            //DbSalvageYield salvageYield = null;

           // var whereClause = WhereClause.Empty;


            if (item.SalvageYieldID > 0)
            {
                return false; 
            } 

            if (item.IsNotLosingDur || item.IsIndestructible)
			{
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.NoSalvage", item.Name + ".  This item is indestructible"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (item.Level < 1)
			{
				if (!mute)
					player.Out.SendMessage("This item cannot be salvaged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}
            // using negative numbers to indicate item cannot be salvaged
            if (item.SalvageYieldID < 0)
			{
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client, "Salvage.BeginWork.NoSalvage", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}
			
			if (item.SlotPosition < (int)eInventorySlot.FirstBackpack || item.SlotPosition > (int)eInventorySlot.LastBackpack)
			{
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.IsAllowedToBeginWork.BackpackItems"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			eCraftingSkill skill = CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(salvageBasis);
			if (skill == eCraftingSkill.NoCrafting && item.PackageID != "trashloot")
			{
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.NoSalvage", item.Name + ".  You do not have the required secondary skill"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (player.IsCrafting || player.IsSalvagingOrRepairing)
			{
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.IsAllowedToBeginWork.EndCurrentAction"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

            // Original logic, commented out for new logic below
            //if (player.GetCraftingSkillValue(skill) < (0.75 * CraftingMgr.GetItemCraftLevel(item)) && item.PackageID != "trashloot"

            // https://linear.app/blackthorn/issue/BLA-533/
            // Items 4 or more tiers below the player's crafting skill level will not be salvageable.
            // Example: level 50 = 1000 - 100 = 900... 900 - 400 = 500, so player must have at least 500 crafting skill to salvage item of level 50
            if (item.PackageID != "trashloot" && CraftingMgr.GetItemCraftLevel(salvageBasis) - Properties.CRAFTING_SKILL_DIFFERENCE_TO_SALVAGE > player.GetCraftingSkillValue(skill) && skill != eCraftingSkill.GemCutting)
            {
				if (!mute)
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.IsAllowedToBeginWork.NotEnoughSkill", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}


			//I hate having to make a new calc just to check if we can salvage
            var sCalc = new SalvageCalculator();

            var returnSalvage = sCalc.GetSalvage(player, salvageBasis);
            if (item.PackageID == "trashloot")
            {
                returnSalvage = new TrashLootSalvageCalculator().GetSalvage(player, item);
            }
            DbSalvageYield salvageYield = new DbSalvageYield();
            salvageYield.Count = returnSalvage.Count;
            salvageYield.MaterialId_nb = returnSalvage.ID;

            if (salvageYield.MaterialId_nb == string.Empty)
            {
                player.Out.SendMessage($"No material set for this item {item.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
            }

            // Calculate a penalty based on players secondary crafting skill level
            var tiersBelow = Math.Max((CraftingMgr.GetItemCraftLevel(salvageBasis) - player.GetCraftingSkillValue(skill)) / 100.0f, 0);

            salvageYield.Count = salvageYield.Count < 1 ? 0 : GetYieldPenalty(player, skill, salvageBasis, salvageYield.Count, tiersBelow);
            if (salvageYield.Count < 1)
            {
               	player.Out.SendMessage($"Your {skill} is so low that you wouldn't get any materials for salvaging {item.Template.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
            }
				

            return true;
		}
		
		public static bool IsAllowedToBeginWorkSilent(GamePlayer player, DbInventoryItem item)
		{
			return IsAllowedToBeginWork(player, item, true);
		}
		
		#endregion

		#region Calcul functions

        /// <summary>
        /// Calculate the count per Object_Type
        /// </summary>
        public static int GetCountForSalvage(DbInventoryItem item, DbItemTemplate rawMaterial)
        {
            long maxCount = 0;

			if (rawMaterial == null)
				return 0;

            #region Weapons

            switch ((eObjectType)item.Object_Type)
            {
                case eObjectType.RecurveBow:
                case eObjectType.CompositeBow:
                case eObjectType.Longbow:
                case eObjectType.Crossbow:
                case eObjectType.Staff:
                case eObjectType.Fired:
                    maxCount += 36;
                    break;
                case eObjectType.Thrown:
                case eObjectType.CrushingWeapon:
                case eObjectType.SlashingWeapon:
                case eObjectType.ThrustWeapon:
                case eObjectType.Flexible:
                case eObjectType.Blades:
                case eObjectType.Blunt:
                case eObjectType.Piercing:
                case eObjectType.Sword:
                case eObjectType.Hammer:
                case eObjectType.LeftAxe:
                case eObjectType.Axe:
                case eObjectType.HandToHand:
                    {
                        int dps = item.DPS_AF;
                        if (dps > 520)
                            maxCount += 10;
                        else
                            maxCount += 5;
                        break;
                    }
                case eObjectType.TwoHandedWeapon:
                case eObjectType.PolearmWeapon:
                case eObjectType.LargeWeapons:
                case eObjectType.CelticSpear:
                case eObjectType.Scythe:
                case eObjectType.Spear:
                    {
                        int dps = item.DPS_AF;
                        if (dps > 520)
                            maxCount += 15;
                        else
                            maxCount += 10;
                    }
                    break;
                case eObjectType.Shield:
                    switch (item.Type_Damage)
                    {
                        case 1:
                            maxCount += 5;
                            break;
                        case 2:
                            maxCount += 8;
                            break;
                        case 3:
                            maxCount += 12;
                            break;
                        default:
                            maxCount += 5;
                            break;
                    }
                    break;
                case eObjectType.Instrument:
                    switch (item.Type_Damage)
                    {
                        case 1:
                            maxCount += 5;
                            break;
                        case 2:
                            maxCount += 8;
                            break;
                        case 3:
                            maxCount += 12;
                            break;
                        default:
                            maxCount += 5;
                            break;

                    }
                    break;

                #endregion Weapons

            #region Armor

                case eObjectType.Cloth:
                case eObjectType.Leather:
                case eObjectType.Reinforced:
                case eObjectType.Studded:
                case eObjectType.Scale:
                case eObjectType.Chain:
                case eObjectType.Plate:
                    switch (item.Item_Type)
                    {
                        case Slot.HELM:
                            maxCount += 12;
                            break;
                        case Slot.TORSO:
                            maxCount += 17;
                            break;
                        case Slot.LEGS:
                            maxCount += 15;
                            break;

                        case Slot.ARMS:
                            maxCount += 10;
                            break;

                        case Slot.HANDS:
                            maxCount += 6;
                            break;
                        case Slot.FEET:
                            maxCount += 5;
                            break;
                        default:
                            maxCount += 5;
                            break;
                    }
                    break;
            }
        #endregion Armor

            #region Modifications

            if (maxCount < 1)
                maxCount = (int)(item.Price * 0.45 / rawMaterial.Price);

            int toadd = 0;

            if (item.Quality > 97 && !item.IsCrafted)
                for (int i = 97; i < item.Quality;)
                {
                    toadd += 3;
                    i++;
                }

            if (item.Price > 300000 && !item.IsCrafted)
            {
                long i = item.Price / 100000;
                toadd += (int)i;
            }

            if (toadd > 0)
                maxCount += toadd;

            #region SpecialFix MerchantList

            if (item.Bonus8 > 0)
                if (item.Bonus8Type == 0 || item.Bonus8Type.ToString() == string.Empty)
                    maxCount = item.Bonus8;

            #endregion SpecialFix MerchantList

            if (item.Condition != item.MaxCondition && item.Condition < item.MaxCondition)
            {
                long usureoverall = (maxCount * ((item.Condition / 5) / 1000)) / 100; // assume that all items have 50000 base con
                maxCount = usureoverall;
            }

            if (item.Description.Contains("Atlas ROG"))
	            maxCount = 2;

            if (maxCount < 1)
                maxCount = 1;
            else if (maxCount > 500)
                maxCount = 500;

            #endregion Modifications

            return (int)maxCount;
        }

		/// <summary>
		/// Return the material yield for this salvage.
		/// </summary>
		public static int GetMaterialYield(GamePlayer player, DbInventoryItem item, DbSalvageYield salvageYield, DbItemTemplate rawMaterial)
		{
            int maxCount;

			if (rawMaterial == null)
				return 0;

			if (ServerProperties.Properties.USE_NEW_SALVAGE)
			{
				maxCount = GetCountForSalvage(item, rawMaterial);
			}
			else
			{
				maxCount = (int)(item.Price * 0.45 / rawMaterial.Price); // crafted item return max 45% of the item value in material

				if (item.IsCrafted)
				{
					maxCount = (int)Math.Ceiling((double)maxCount / 2);
				}
				
				
			}

			int playerPercent = player.GetCraftingSkillValue(CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(item)) * 100 / CraftingMgr.GetItemCraftLevel(item);

			if (playerPercent > 100)
			{
				playerPercent = 100;
			}
			else if (playerPercent < 75)
			{
				playerPercent = 75;
			}

			int minCount = (int)(((maxCount - 1) / 25f) * playerPercent) - ((3 * maxCount) - 4); //75% => min = 1; 100% => min = maxCount;

			salvageYield.Count = Util.Random(minCount, maxCount);
			return salvageYield.Count;
		}

		#endregion
	}
}
