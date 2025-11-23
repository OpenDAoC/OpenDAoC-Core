using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSupplyMaster : GameNPC
	{
		public override void OnAfterAddToWorld()
		{
			base.OnAfterAddToWorld();
			GuildName = "Supply Master";
		}

		private AbstractGameKeep GetAssociatedKeep(GamePlayer player)
		{
			AbstractGameKeep keep = GameServer.KeepManager.GetKeepCloseToSpot(CurrentRegionID, player, 5000);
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
				"[Buy Siege Blueprints]");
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
