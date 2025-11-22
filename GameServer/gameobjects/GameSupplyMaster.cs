using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSupplyMaster : GameNPC
	{

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (player.Realm != Realm)
			{
				player.Out.SendMessage("The Supply Master ignores you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepCloseToSpot(CurrentRegionID, player, 5000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("This Supply Master is not associated with a friendly keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			ShowSupplyStatus(player, keep);
			ShowBlueprintMenu(player);
			return true;
		}

		private void ShowSupplyStatus(GamePlayer player, AbstractGameKeep keep)
		{
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);

			player.Out.SendMessage($"=== {keep.Name} Supply Storage ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Keep Supplies: {keepSupplies}/{keepCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Your Supplies: {playerSupplies}/{playerCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use '/keepsupply deposit <amount>' to deposit supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use '/keepsupply withdraw <amount>' to withdraw supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ShowBlueprintMenu(GamePlayer player)
		{
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("=== Siege Blueprints for Sale ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Your Bounty Points: {player.BountyPoints}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			// Ballista
			int ballistaCost = GetBPCost(eObjectType.SiegeBalista);
			int ballistaSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeBalista);
			SayTo(player, $"[Ballista Blueprint] - {ballistaCost} BP ({ballistaSupplies} supplies to build)");

			// Catapult
			int catapultCost = GetBPCost(eObjectType.SiegeCatapult);
			int catapultSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeCatapult);
			SayTo(player, $"[Catapult Blueprint] - {catapultCost} BP ({catapultSupplies} supplies to build)");

			// Trebuchet
			int trebuchetCost = GetBPCost(eObjectType.SiegeTrebuchet, 0);
			int trebuchetSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeTrebuchet);
			SayTo(player, $"[Trebuchet Blueprint] - {trebuchetCost} BP ({trebuchetSupplies} supplies to build)");

			// Rams (tiered costs)
			int miniRamSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 0);
			int lightRamSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 1);
			int mediumRamSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 2);
			int heavyRamSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeRam, 3);
			SayTo(player, $"[Mini Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 0)} BP ({miniRamSupplies} supplies to build)");
			SayTo(player, $"[Light Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 1)} BP ({lightRamSupplies} supplies to build)");
			SayTo(player, $"[Medium Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 2)} BP ({mediumRamSupplies} supplies to build)");
			SayTo(player, $"[Heavy Ram Blueprint] - {GetBPCost(eObjectType.SiegeRam, 3)} BP ({heavyRamSupplies} supplies to build)");

			// Cauldron - temporarily disabled for testing
			// int cauldronCost = GetBPCost(eObjectType.SiegeCauldron);
			// int cauldronSupplies = GameSiegeBuildSite.GetSupplyCost(eObjectType.SiegeCauldron);
			// SayTo(player, $"[Cauldron Blueprint] - {cauldronCost} BP ({cauldronSupplies} supplies to build)");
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

			string lowerText = text.ToLower();

			// Handle blueprint purchases
			if (lowerText.Contains("ballista blueprint"))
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
			// Cauldron - temporarily disabled for testing
			// else if (lowerText.Contains("cauldron blueprint"))
			// {
			// 	PurchaseBlueprint(player, eObjectType.SiegeCauldron, 0);
			// 	return true;
			// }

			return true;
		}

		private void PurchaseBlueprint(GamePlayer player, eObjectType siegeType, byte level)
		{
			int bpCost = GetBPCost(siegeType, level);

			// Check if player has enough BP
			if (player.BountyPoints < bpCost)
			{
				player.Out.SendMessage($"You need {bpCost} Bounty Points to purchase this blueprint. You only have {player.BountyPoints}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Check inventory space
			if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
			{
				player.Out.SendMessage("Your inventory is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Create the blueprint item
			GameSiegeBlueprint blueprint = GameSiegeBlueprint.Create(siegeType, level);
			if (blueprint == null)
			{
				player.Out.SendMessage("Failed to create blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Remove BP and give item
			if (!player.RemoveBountyPoints(bpCost, $"You purchase a {blueprint.Name} for {bpCost} Bounty Points."))
			{
				player.Out.SendMessage("Failed to complete purchase!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint);
			player.Out.SendMessage($"Use the blueprint to place a build site where players can contribute supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
