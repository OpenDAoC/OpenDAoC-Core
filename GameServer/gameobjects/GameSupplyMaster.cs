using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSupplyMaster : GameNPC
	{
		public override bool AddToWorld(){
            
            base.AddToWorld();
			// Find associated keep and configure appearance
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(CurrentRegionID, this, 10000);
			ConfigureAppearance(keep);
            return true;
        }

		/// <summary>
		/// Refreshes the Supply Master's appearance based on the associated keep's realm
		/// Called when keep ownership changes
		/// </summary>
		public void RefreshAppearance()
		{
			RemoveFromWorld();
			AddToWorld();
		}

		private void ConfigureAppearance(AbstractGameKeep keep)
		{
			// Set name based on realm and keep
			string keepName = keep?.Name ?? "Frontier";

			// Always use the keep's realm
			if (keep != null)
				Realm = keep.Realm;

			switch (Realm)
			{
				case eRealm.Albion:
					Name = $"{keepName}'s Quartermaster";
					// Random Albion model
					if (Gender == eGender.Male)
						Model = (ushort)(Util.Random(0, 1) == 0 ? 32 : 39); // Briton or Highlander Male
					else
						Model = (ushort)(Util.Random(0, 1) == 0 ? 35 : 43); // Briton or Highlander Female
					Inventory = ClothingMgr.Albion_Merchant.CloneTemplate();
					break;

				case eRealm.Midgard:
					Name = $"{keepName}'s Huskarl";
					// Random Midgard model
					if (Gender == eGender.Male)
						Model = (ushort)(Util.Random(0, 1) == 0 ? 503 : 185); // Norse or Dwarf Male
					else
						Model = (ushort)(Util.Random(0, 1) == 0 ? 507 : 193); // Norse or Dwarf Female
					Inventory = ClothingMgr.Midgard_Merchant.CloneTemplate();
					break;

				case eRealm.Hibernia:
					Name = $"{keepName}'s Warden";
					// Random Hibernia model
					if (Gender == eGender.Male)
						Model = (ushort)(Util.Random(0, 1) == 0 ? 302 : 286); // Celt or Firbolg Male
					else
						Model = (ushort)(Util.Random(0, 1) == 0 ? 310 : 294); // Celt or Firbolg Female
					Inventory = ClothingMgr.Hibernia_Merchant.CloneTemplate();
					break;

				default:
					Name = $"{keepName}'s Quartermaster";
					Model = 32; // Default Briton
					Inventory = ClothingMgr.Albion_Merchant.CloneTemplate();
					break;
			}

			GuildName = "Supply Master";

			// Convert template to actual inventory
			if (Inventory is GameNpcInventoryTemplate template)
				Inventory = new GameNPCInventory(template);
		}

		private AbstractGameKeep GetAssociatedKeep(GamePlayer player)
		{
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(CurrentRegionID, player, 5000);
			if (keep == null || keep.Realm != player.Realm)
				return null;
			return keep;
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (player.Realm != Realm)
			{
				player.Out.SendMessage("The Supply Master ignores you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			AbstractGameKeep keep = GetAssociatedKeep(player);
			if (keep == null)
			{
				player.Out.SendMessage("This Supply Master is not associated with a friendly keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			ShowMainMenu(player, keep);
			return true;
		}

		private void ShowMainMenu(GamePlayer player, AbstractGameKeep keep)
		{
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);

			SayTo(player, $"Greetings, defender of {keep.Name}!\n\n" +
				$"Keep Supplies: {keepSupplies}/{keepCapacity}\n" +
				$"Your Supplies: {playerSupplies}\n" +
				$"Your Bounty Points: {player.BountyPoints}\n\n" +
				"How may I assist you?\n\n" +
				"[Deposit Supplies]\n" +
				"[Buy Siege Blueprints]\n" +
				"[Explanation]");
		}

		private void DepositSupplies(GamePlayer player, AbstractGameKeep keep)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int spaceAvailable = keepCapacity - keepSupplies;

			if (playerSupplies == 0)
			{
				SayTo(player, "You don't have any supplies to deposit.");
				return;
			}

			if (spaceAvailable == 0)
			{
				SayTo(player, "The keep's supply storage is full!");
				return;
			}

			int amount = System.Math.Min(playerSupplies, spaceAvailable);

			if (SupplyCurrency.RemoveSupplies(player, amount))
			{
				KeepSupplyStorage.AddSupplies(keep, amount);

				// Only award contribution for supplies the player actually brought in.
				if (player is BTPlayer btPlayer && btPlayer.FrontierParticipant.RecordKeepSupplyDeposit(amount) > 0)
					FrontierParticipationService.PlayerSuppliesKeep(btPlayer);

				SayTo(player, $"You deposited {amount} supplies into {keep.Name}'s storage.");
			}
			else
			{
				SayTo(player, "Failed to deposit supplies.");
			}
		}

		private void ShowBlueprintMenu(GamePlayer player)
		{
			string menu = $"Your Bounty Points: {player.BountyPoints}\n\n" +
				"=== Ranged Siege ===\n" +
				$"[Ballista Blueprint] - {GetBPCost(eObjectType.SiegeBalista)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeBalista)} supplies)\n" +
				$"[Catapult Blueprint] - {GetBPCost(eObjectType.SiegeCatapult)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeCatapult)} supplies)\n" +
				$"[Trebuchet Blueprint] - {GetBPCost(eObjectType.SiegeTrebuchet)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeTrebuchet)} supplies)\n\n" +
				"=== Battering Rams ===\n" +
				$"[Mini Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 0)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 0)} supplies, 2 riders)\n" +
				$"[Light Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 1)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 1)} supplies, 6 riders)\n" +
				$"[Medium Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 2)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 2)} supplies, 8 riders)\n" +
				$"[Heavy Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 3)} BP ({GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 3)} supplies, 12 riders)\n\n" +
				"[Back to Main Menu]";

			SayTo(player, menu);
		}

		private int GetBPCost(eObjectType siegeType, byte level = 0)
		{
			return GameSiegeBuildSite.GetSupplyCost(siegeType, level) * Properties.SUPPLY_SIEGE_BLUEPRINT_BP_MULTIPLIER;
		}

		private void ShowExplanation(GamePlayer player)
		{
			SayTo(player, "=== Supply System Overview ===\n\n" +
				"SUPPLY CAMPS are scattered throughout the frontier. Your realm must capture and hold these camps to generate supplies. " +
				"Visit a friendly supply camp and interact with it to withdraw supplies - you can carry up to 10 at a time.\n\n" +
				"TRANSPORTING SUPPLIES: Once you have supplies, bring them to a friendly keep and speak with me. " +
				"Select 'Deposit Supplies' to transfer all your carried supplies into the keep's storage.\n\n" +
				"KEEP SUPPLY GENERATION: Keeps also passively generate supplies over time. " +
				"The amount a keep generates depends on how many supply camps your realm controls in that keep's own frontier - more camps there means faster generation for every keep you hold there. " +
				"Supply lines do not cross frontiers: a keep you have captured in an enemy frontier is fed only by the camps you hold in that same frontier, not by your home camps. " +
				"Until you take camps alongside it, a captured keep generates nothing and must be supplied by hand.\n\n" +
				"USING SUPPLIES: Keep supplies have two primary uses:\n" +
				"• SIEGE CONSTRUCTION - Purchase a blueprint from me with Bounty Points, place it near your target, then contribute supplies to complete construction.\n" +
				"• KEEP REPAIR - Supplies are consumed when repairing damaged keep doors and walls. Ensure your keep has adequate supplies before coming under attack.");
		}

		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (!base.WhisperReceive(source, text))
				return false;

			GamePlayer player = source as GamePlayer;
			if (player == null)
				return false;

			if (player.Realm != Realm)
				return false;

			AbstractGameKeep keep = GetAssociatedKeep(player);
			if (keep == null)
				return false;

			string lowerText = text.ToLower();

			// Main menu options
			if (lowerText == "deposit supplies")
			{
				DepositSupplies(player, keep);
				return true;
			}
			else if (lowerText == "buy siege blueprints")
			{
				ShowBlueprintMenu(player);
				return true;
			}
			else if (lowerText == "back to main menu")
			{
				ShowMainMenu(player, keep);
				return true;
			}
			else if (lowerText == "explanation")
			{
				ShowExplanation(player);
				return true;
			}

			// Blueprint purchases
			else if (lowerText.Contains("ballista blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeBalista, 0);
				return true;
			}
			else if (lowerText.Contains("catapult blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeCatapult, 0);
				return true;
			}
			else if (lowerText.Contains("trebuchet blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeTrebuchet, 0);
				return true;
			}
			else if (lowerText.Contains("mini ram blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeRam, 0);
				return true;
			}
			else if (lowerText.Contains("light ram blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeRam, 1);
				return true;
			}
			else if (lowerText.Contains("medium ram blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeRam, 2);
				return true;
			}
			else if (lowerText.Contains("heavy ram blueprint"))
			{
				PurchaseBlueprint(player, eObjectType.SiegeRam, 3);
				return true;
			}

			return true;
		}

		private void PurchaseBlueprint(GamePlayer player, eObjectType siegeType, byte level)
		{
			int bpCost = GetBPCost(siegeType, level);

			if (player.BountyPoints < bpCost)
			{
				SayTo(player, $"You need {bpCost} Bounty Points to purchase this blueprint. You only have {player.BountyPoints}.");
				return;
			}

			if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
			{
				SayTo(player, "Your inventory is full!");
				return;
			}

			GameSiegeBlueprint blueprint = GameSiegeBlueprint.Create(siegeType, level);
			if (blueprint == null)
			{
				SayTo(player, "Failed to create blueprint!");
				return;
			}

			if (!player.RemoveBountyPoints(bpCost, $"You purchase a {blueprint.Name} for {bpCost} Bounty Points."))
			{
				SayTo(player, "Failed to complete purchase!");
				return;
			}

			player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint);
			SayTo(player, $"Use the blueprint to place a build site where players can contribute supplies.");
		}
	}
}
