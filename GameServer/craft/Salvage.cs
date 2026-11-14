using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.GS.Services;
using DOL.Language;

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
		protected const string SALVAGED_SIEGE_WEAPON = "SALVAGED_SIEGE_WEAPON";
		protected const string SIEGE_SALVAGE_MATERIALS = "SIEGE_SALVAGE_MATERIALS";

		#endregion

		public static void StopWork(GamePlayer player, bool runAutoTrinket = true)
		{
			bool wasSalvaging = IsSalvaging(player);

            player.TempProperties.SetProperty(SALVAGE_QUEUE, null);
			EnhanceComplete.TryCancelScheduledEnhancement(player);
            player.CraftTimer?.Stop();
            player.Out.SendCloseTimerWindow();

			// An interrupted run still leaves the materials salvaged so far in the backpack, so trinket those.
			if (wasSalvaging && runAutoTrinket)
				AutoTrinket.OnSalvageComplete(player);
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

            if (string.IsNullOrEmpty(salvageYield.MaterialId_nb))
			{
				player.Out.SendMessage($"No material set for this item {item.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return 0;
			}

			player.Stealth(false);
            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.BeginSalvage", item.Template.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

            double ms = (double)salvageYield.Count * 200;
			if (ms < 1000)
				ms = 1000;

			int seconds = (int)Math.Floor(ms / 1000);

			player.Out.SendTimerWindow(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.Salvaging", item.Name), seconds);
            player.CraftTimer = new(player, Proceed);
            player.CraftTimer.Properties.SetProperty(AbstractCraftingSkill.PLAYER_CRAFTER, player);
			player.CraftTimer.Properties.SetProperty(SALVAGED_ITEM, item);
			player.CraftTimer.Properties.SetProperty(SALVAGE_YIELD, salvageYield);

            player.CraftTimer.Start(seconds * 1000);
			return 1;
		}
		
		public static int BeginWorkList(GamePlayer player, List<DbInventoryItem> itemList)
		{
			EnhanceComplete.TryCancelScheduledEnhancement(player);
			player.CraftTimer?.Stop();
			player.Out.SendCloseTimerWindow();

			if (itemList != null)
			{
				for (int i = itemList.Count - 1; i >= 0; i--)
				{
					if (!IsAllowedToBeginWork(player, itemList[i]))
						itemList.RemoveAt(i);
				}
			}

			player.TempProperties.SetProperty(SALVAGE_QUEUE, itemList);
			return BeginNextQueued(player, itemList);
		}

		private static int BeginNextQueued(GamePlayer player, List<DbInventoryItem> itemList)
		{
			while (itemList != null && itemList.Count > 0)
			{
				if (BeginWork(player, itemList[0]) > 0)
					return 1;

				itemList.RemoveAt(0);
			}

			player.TempProperties.SetProperty(SALVAGE_QUEUE, null);
			return 0;
		}

		/// <summary>
		/// Begin salvaging a siege weapon
		/// </summary>
		/// <param name="player"></param>
		/// <param name="siegeWeapon"></param>
		public static void BeginWork(GamePlayer player, GameSiegeWeapon siegeWeapon)
		{
			if (siegeWeapon == null)
				return;

			GameSiegeWeapon currentSalvage = player.CraftTimer?.Properties.GetProperty<GameSiegeWeapon>(SALVAGED_SIEGE_WEAPON);

			if (currentSalvage != null)
			{
				StopSiegeSalvage(player, true);
				return;
			}

			if (player.GetCraftingSkillValue(eCraftingSkill.SiegeCrafting) == -1)
			{
				player.Out.SendMessage("You must be a siege weapon crafter to salvage one.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.Realm != siegeWeapon.Realm)
			{
				player.Out.SendMessage("You cannot salvage another realm's siege weapon!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.IsCrafting || player.IsSalvagingOrRepairing)
			{
				string message = LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.IsAllowedToBeginWork.EndCurrentAction");
				player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (string.IsNullOrEmpty(siegeWeapon.ItemId))
			{
				SendNotWorthMessage(player);
				return;
			}

			var recipe = DOLDB<DbCraftedItem>.SelectObject(DB.Column("Id_nb").IsEqualTo(siegeWeapon.ItemId));
			List<DbCraftedXItem> rawMaterials = null;

			if (recipe == null)
			{
				if (log.IsDebugEnabled)
					log.Debug($"{nameof(DbCraftedItem)} is null for '{siegeWeapon.ItemId}'");

				SendNotWorthMessage(player);
				return;
			}

			rawMaterials = DOLDB<DbCraftedXItem>.SelectObjects(DB.Column("CraftedItemId_nb").IsEqualTo(recipe.Id_nb));

			if (rawMaterials == null || rawMaterials.Count == 0)
			{
				if (log.IsDebugEnabled)
					log.Debug($"No raw materials found for '{siegeWeapon.ItemId}'");

				SendNotWorthMessage(player);
				return;
			}

			// Fixed 10 seconds duration for now.
			const int DURATION = 10;

			player.Out.SendMessage("You begin to salvage the siege weapon.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendTimerWindow("Salvaging Siege Weapon", DURATION);

			player.CraftTimer = new(player, ProceedSiege);
			player.CraftTimer.Properties.SetProperty(AbstractCraftingSkill.PLAYER_CRAFTER, player);
			player.CraftTimer.Properties.SetProperty(SALVAGED_SIEGE_WEAPON, siegeWeapon);
			player.CraftTimer.Properties.SetProperty(SIEGE_SALVAGE_MATERIALS, rawMaterials);
			player.CraftTimer.Start(DURATION * 1000);

			static void SendNotWorthMessage(GamePlayer player)
			{
				player.Out.SendMessage("This salvage would not yield any material.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static void StopSiegeSalvage(GamePlayer player, bool sendMessage)
		{
			if (player == null)
				return;

			player.CraftTimer?.Stop();
			player.CraftTimer = null;
			player.Out.SendCloseTimerWindow();

			if (sendMessage)
				player.Out.SendMessage("You stop salvaging the siege weapon.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

			if (player == null || itemToSalvage == null || yield == null)
				return 0;

			int materialCount = yield.Count;

			if (materialCount == 0)
				return 0;

			List<DbInventoryItem> itemList = player.TempProperties.GetProperty<List<DbInventoryItem>>(SALVAGE_QUEUE);

			DbItemTemplate rawMaterial = null;

			if (string.IsNullOrEmpty(yield.MaterialId_nb) == false)
			{
				rawMaterial = GameServer.Database.FindObjectByKey<DbItemTemplate>(yield.MaterialId_nb);
			}

			if (rawMaterial == null)
			{
				if (log.IsErrorEnabled)
					log.Error($"Raw material not found: '{yield.MaterialId_nb}'");

				return 0;
			}

			player.CraftTimer?.Stop();
			player.Out.SendCloseTimerWindow();
			bool auditHighUtilitySalvage = AuditLogService.IsHighUtility(itemToSalvage);
			object salvagedItemAuditSnapshot = auditHighUtilitySalvage ? AuditLogService.SnapshotItem(itemToSalvage) : null;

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

			player.Inventory.BeginChanges();
			int granted = GrantSalvageMaterial(player, rawMaterial, materialCount);
			player.Inventory.CommitChanges();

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

			if (granted > 0)
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.Proceed.GetBackMaterial", granted, rawMaterial.Name, itemToSalvage.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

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

            
            if (itemList == null)
			{
				// Single item salvage, it never goes through the queue so it is finished right here.
				AutoTrinket.OnSalvageComplete(player);
				return 0;
			}

			player.CraftTimer?.Stop();
			player.CraftTimer = null;
			if (itemList.Count > 0)
			{
				var firstItem = itemList[0];
				if (firstItem.Count == 0 || firstItem.OwnerID == null)
				{
					itemList.RemoveAt(0);
				}

				// The next item runs on its own new CraftTimer. This timer is finished: returning
				// non-zero would reschedule it (cancelling the Stop above) and the stale timer would
				// fire again, stop the new timer and fail on the already salvaged item.
				if (BeginNextQueued(player, itemList) > 0)
					return 0;
			}

			player.TempProperties.SetProperty(SALVAGE_QUEUE, null);
			AutoTrinket.OnSalvageComplete(player);
			return 0;
		}

		protected static int ProceedSiege(ECSGameTimer timer)
		{
			GamePlayer player = timer.Properties.GetProperty<GamePlayer>(AbstractCraftingSkill.PLAYER_CRAFTER);
			GameSiegeWeapon siegeWeapon = timer.Properties.GetProperty<GameSiegeWeapon>(SALVAGED_SIEGE_WEAPON);
			List<DbCraftedXItem> rawMaterials = timer.Properties.GetProperty<List<DbCraftedXItem>>(SIEGE_SALVAGE_MATERIALS);

			StopSiegeSalvage(player, false);

			if (player == null || siegeWeapon == null)
				return 0;

			// Guard against the weapon having been destroyed/removed by other means while the salvage timer was running.
			if (siegeWeapon.ObjectState is not GameObject.eObjectState.Active)
			{
				player.Out.SendMessage("The siege weapon is no longer available to salvage.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return 0;
			}

			siegeWeapon.ReleaseControl();
			siegeWeapon.RemoveFromWorld();

			if (rawMaterials != null)
			{
				foreach (DbCraftedXItem craftedMaterial in rawMaterials)
				{
					if (craftedMaterial == null || craftedMaterial.Count < 1)
						continue;

					DbItemTemplate rawMaterial = GameServer.Database.FindObjectByKey<DbItemTemplate>(craftedMaterial.IngredientId_nb);

					if (rawMaterial == null)
					{
						if (log.IsErrorEnabled)
							log.Error($"Raw material '{craftedMaterial.IngredientId_nb}' not found for '{craftedMaterial.CraftedItemId_nb}'");

						continue;
					}

					int granted = GrantSalvageMaterial(player, rawMaterial, craftedMaterial.Count);

					if (granted > 0)
					{
						string message = LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.Proceed.GetBackMaterial", granted, rawMaterial.Name, siegeWeapon.Name);
						player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					}

					int remaining = craftedMaterial.Count - granted;

					if (remaining > 0)
					{
						GameInventoryItem item = GameInventoryItem.Create(rawMaterial);
						item.Count = remaining;
						_ = player.CreateItemOnTheGround(item);
						InventoryLogging.LogInventoryAction(siegeWeapon, "(ground)", eInventoryActionType.Other, rawMaterial, item.Count);
					}
				}
			}

			return 0;
		}

		protected static int GrantSalvageMaterial(GamePlayer player, DbItemTemplate rawMaterial, int materialCount)
		{
			if (player == null || rawMaterial == null || materialCount < 1)
				return 0;

			int count = materialCount;
			int granted = materialCount;

			lock (player.Inventory.Lock)
			{
				// Try to fill existing partial stacks.
				foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					if (item == null || item.Id_nb != rawMaterial.Id_nb || item.Count >= item.MaxCount)
						continue;

					int countFree = item.MaxCount - item.Count;
					int amountToAdd = Math.Min(count, countFree);

					if (player.Inventory.AddCountToStack(item, amountToAdd))
					{
						InventoryLogging.LogInventoryAction("(salvage)", player, eInventoryActionType.Craft, item.Template, amountToAdd);
						count -= amountToAdd;

						if (count <= 0)
							return granted;
					}
				}

				// If we still have materials left, place them in an empty slot.
				if (count > 0)
				{
					GameInventoryItem newItem = GameInventoryItem.Create(rawMaterial);
					newItem.Count = count;
				
					if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newItem))
						InventoryLogging.LogInventoryAction("(salvage)", player, eInventoryActionType.Craft, newItem.Template, count);
					else
						return materialCount - count;
				}
			}

			return granted;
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

			if (ItemLock.IsBlocked(player, item, "salvaged", mute))
				return false;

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
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.NoSalvage", item.Name + ". This item is indestructible."), eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Salvage.BeginWork.NoSalvage", item.Name + ". You do not have the required secondary skill."), eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

            if (string.IsNullOrEmpty(salvageYield.MaterialId_nb))
            {
                player.Out.SendMessage($"No material set for this item {item.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
            }

            if (salvageYield.Count < 1)
            {
                player.Out.SendMessage($"You wouldn't get any materials for salvaging {item.Template.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

            if (item.Description?.Contains("Atlas ROG", StringComparison.Ordinal) == true)
	            maxCount = 2;

            maxCount = SalvageCalculator.ApplyWornSalvageBonus((int)maxCount, GameInventoryItem.GetSalvageWornPercent(item));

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

			salvageYield.Count = maxCount;
			return salvageYield.Count;
		}

		#endregion
	}
}
