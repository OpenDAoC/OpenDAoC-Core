using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using System.Linq;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&supply",
		ePrivLevel.Player,
		"Manage supplies at keeps and camps",
		"/supply - Show command options",
		"/supply info - Show your current supplies",
		"/supply keeps - Show all friendly keep supply status",
		"/supply camp - Show nearby camp status",
		"/supply deposit <amount> - Deposit supplies at nearby keep",
		"/supply withdraw <amount> - Withdraw supplies from nearby keep or camp",
		"/supply upgrade - Upgrade nearby keep using supplies",
		"/supply guard <slot> - Unlock guard slot at nearby camp (1-3)")]
	public class SupplyCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static readonly string[] GMUsage =
		{
			"/supply create <name> <realm> - Create camp at your location (GM)",
			"/supply setcapacity <campID> <amount> - Set camp supply capacity (GM)",
			"/supply setrate <campID> <rate> - Set camp generation rate (GM)",
			"/supply addsupplies <campID> <amount> - Add supplies to camp (GM)",
			"/supply reset <campID> - Reset camp to base state (GM)",
			"/supply list - List all camps in region (GM)",
			"/supply addguard <campID> <slot> - Add guard template at your location (slot 0-2) (GM)",
			"/supply reload <campID> - Reload camp templates from database (GM)",
			"/supply move <campID> - Move camp to your location (GM)",
			"/supply delete <campID> - Delete a supply camp (GM)",
			"/supply setrealm <campID> <realm> - Change camp realm (GM)",
			"/supply info <campID> - Show detailed camp info (GM)"
		};

		private static bool IsGM(GameClient client)
		{
			return client.Account.PrivLevel >= (uint)ePrivLevel.GM;
		}

		public override void DisplaySyntax(GameClient client)
		{
			base.DisplaySyntax(client);

			if (client?.Player == null || !IsGM(client))
				return;

			foreach (string line in GMUsage)
				client.Player.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		public void OnCommand(GameClient client, string[] args)
		{
			bool isGM = IsGM(client);

			if (!isGM && IsSpammingCommand(client.Player, "supply"))
				return;

			GamePlayer player = client.Player;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string subcommand = args[1].ToLower();

			switch (subcommand)
			{
				case "info":
					if (isGM && args.Length > 2)
						ShowCampInfo(player, args);
					else
						ShowPlayerSupplies(player);
					break;

				case "keeps":
					ShowKeepSupplies(player);
					break;

				case "camp":
					ShowCampStatus(player);
					break;

				case "deposit":
					HandleDeposit(player, args);
					break;

				case "withdraw":
					HandleWithdraw(player, args);
					break;

				case "upgrade":
					HandleUpgrade(player);
					break;

				case "guard":
					HandleGuardSlot(player, args);
					break;

				case "create" when isGM:
					CreateCamp(player, args);
					break;

				case "setcapacity" when isGM:
					SetCapacity(player, args);
					break;

				case "setrate" when isGM:
					SetGenerationRate(player, args);
					break;

				case "addsupplies" when isGM:
					AddSupplies(player, args);
					break;

				case "reset" when isGM:
					ResetCamp(player, args);
					break;

				case "list" when isGM:
					ListCamps(player);
					break;

				case "addguard" when isGM:
					AddGuardTemplate(player, args);
					break;

				case "reload" when isGM:
					ReloadCamp(player, args);
					break;

				case "move" when isGM:
					MoveCamp(player, args);
					break;

				case "delete" when isGM:
					DeleteCamp(player, args);
					break;

				case "setrealm" when isGM:
					SetRealm(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		#region Player Supplies

		private void ShowPlayerSupplies(GamePlayer player)
		{
			int current = SupplyCurrency.GetPlayerSupplies(player);
			int capacity = SupplyCurrency.GetPlayerCapacity(player);
			player.Out.SendMessage($"You are carrying {current}/{capacity} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		#endregion

		#region Keep Commands

		private void ShowKeepSupplies(GamePlayer player)
		{
			var keeps = GameServer.KeepManager.GetAllKeeps()
				.Where(k => k.Realm == player.Realm && k.Region == player.CurrentRegionID)
				.OrderBy(k => k.Name)
				.ToList();

			if (keeps.Count == 0)
			{
				player.Out.SendMessage("No friendly keeps found in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int friendlyCamps = SupplyCampService.Instance.GetCampsByRegion(player.CurrentRegionID)
				.Count(c => c.Realm == player.Realm);

			var output = new System.Collections.Generic.List<string>();
			output.Add("Keep Supply Status");
			output.Add("==================");
			output.Add("");
			output.Add($"Supply camps your realm holds in this frontier: {friendlyCamps}");
			output.Add(friendlyCamps > 0
				? $"Each keep below passively generates {friendlyCamps} supplies per tick."
				: "Keeps here generate no supplies passively - your realm holds no supply camps in this frontier. Capture camps here, or haul supplies in by hand.");
			output.Add("");

			foreach (var keep in keeps)
			{
				int current = KeepSupplyStorage.GetSupplies(keep);
				int max = KeepSupplyStorage.GetCapacity(keep);
				int percent = max > 0 ? (current * 100) / max : 0;

				string status = percent >= 75 ? "High" : percent >= 50 ? "Med" : percent >= 25 ? "Low" : "Critical";

				output.Add($"{keep.Name}:");
				output.Add($"  Supplies: {current}/{max} ({percent}%)");
				output.Add($"  Status: {status}");
				output.Add("");
			}

			player.Out.SendCustomTextWindow("Keep Supplies", output);
		}

		private void HandleDeposit(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply deposit <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("No friendly keep nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!SupplyCurrency.HasEnoughSupplies(player, amount))
			{
				player.Out.SendMessage("You don't have enough supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int keepCurrent = KeepSupplyStorage.GetSupplies(keep);
			int keepSpace = keepCapacity - keepCurrent;

			if (keepSpace <= 0)
			{
				player.Out.SendMessage("The keep supply storage is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toDeposit = System.Math.Min(amount, keepSpace);

			SupplyCurrency.RemoveSupplies(player, toDeposit);
			KeepSupplyStorage.AddSupplies(keep, toDeposit);

			// Only award contribution for supplies the player actually brought in.
			if (player is BTPlayer btPlayer)
				FrontierParticipationService.PlayerSuppliesKeep(btPlayer, toDeposit);

			player.Out.SendMessage($"You deposited {toDeposit} supplies to {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void HandleUpgrade(GamePlayer player)
		{
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("No friendly keep nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (keep.Guild == null)
			{
				player.Out.SendMessage("This keep is not claimed by a guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.Guild != keep.Guild)
			{
				player.Out.SendMessage("Your guild does not own this keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.Guild.HasRank(player, Guild.eRank.Upgrade))
			{
				player.Out.SendMessage("You do not have permission to upgrade keeps for your guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (keep.Level >= ServerProperties.Properties.MAX_KEEP_LEVEL)
			{
				player.Out.SendMessage("This keep is already at maximum level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int supplyCost = AbstractGameKeep.GetUpgradeSupplyCost(keep.Level);
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);

			if (keepSupplies < supplyCost)
			{
				player.Out.SendMessage($"Keep upgrade requires {supplyCost} supplies. Keep has {keepSupplies} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			KeepSupplyStorage.RemoveSupplies(keep, supplyCost);
			keep.ChangeLevel((byte)(keep.Level + 1));

			player.Out.SendMessage($"You upgraded {keep.Name} to level {keep.Level} using {supplyCost} supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Guild.SendMessageToGuildMembers($"{player.Name} upgraded {keep.Name} to level {keep.Level}!", eChatType.CT_Guild, eChatLoc.CL_ChatWindow);
		}

		#endregion

		#region Camp Commands

		private void ShowCampStatus(GamePlayer player)
		{
			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID
			);

			if (camp == null)
			{
				player.Out.SendMessage("No supply camps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMessage($"Supply Camp: {camp.CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Realm: {GlobalConstants.RealmToName(camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Guards: {camp.Guards.Count}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Available Supplies: {camp.CurrentSupplies}/{camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			// Show capture cooldown if active
			int cooldownRemaining = camp.GetCaptureCooldownRemaining();
			if (cooldownRemaining > 0)
			{
				int minutes = cooldownRemaining / 60;
				int seconds = cooldownRemaining % 60;
				string timeStr = minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
				player.Out.SendMessage($"Capture Immunity: {timeStr} remaining", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			player.Out.SendMessage("Guard Slots:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			for (int i = 0; i < camp.GuardSlots.Length; i++)
			{
				string status = camp.GuardSlots[i] == 1 ? "Unlocked" : "Empty";
				player.Out.SendMessage($"  Slot {i + 1}: {status}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void HandleGuardSlot(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply guard <slot>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int slot) || slot < 1 || slot > 3)
			{
				player.Out.SendMessage("Slot must be 1, 2, or 3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID, player.Realm
			);

			if (camp == null)
			{
				player.Out.SendMessage("No friendly supply camps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.IsWithinRadius(camp, camp.CaptureRadius))
			{
				player.Out.SendMessage("You are too far from the camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int slotIndex = slot - 1;
			int cost = camp.GetGuardSlotCost(slotIndex);
			camp.UnlockGuardSlot(player, slotIndex, cost);
		}

		#endregion

		#region Smart Withdraw (Keep or Camp)

		private void HandleWithdraw(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply withdraw <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Check for nearby keep first
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep != null && keep.Realm == player.Realm)
			{
				WithdrawFromKeep(player, keep, amount);
				return;
			}

			// Check for nearby camp
			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID, player.Realm
			);

			if (camp != null && player.IsWithinRadius(camp, camp.CaptureRadius))
			{
				camp.WithdrawSupplies(player, amount);
				return;
			}

			player.Out.SendMessage("No friendly keep or supply camp nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void WithdrawFromKeep(GamePlayer player, AbstractGameKeep keep, int amount)
		{
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			if (keepSupplies < amount)
			{
				player.Out.SendMessage($"The keep only has {keepSupplies} supplies available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
			int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
			int playerSpace = playerCapacity - playerCurrent;

			if (playerSpace <= 0)
			{
				player.Out.SendMessage("You are already at maximum supply capacity!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toWithdraw = System.Math.Min(amount, System.Math.Min(keepSupplies, playerSpace));

			KeepSupplyStorage.RemoveSupplies(keep, toWithdraw);
			SupplyCurrency.AddSupplies(player, toWithdraw);

			if (player is BTPlayer btPlayer)
				btPlayer.FrontierParticipant.RecordKeepSupplyWithdrawal(toWithdraw);

			player.Out.SendMessage($"You withdrew {toWithdraw} supplies from {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		#endregion

		#region GM Camp Commands

		private static eRealm ParseRealm(string realmStr)
		{
			return realmStr switch
			{
				"albion" or "alb" or "1" => eRealm.Albion,
				"midgard" or "mid" or "2" => eRealm.Midgard,
				"hibernia" or "hib" or "3" => eRealm.Hibernia,
				_ => eRealm.None
			};
		}

		private void CreateCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply create <name> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			string name = args[2];
			eRealm realm = ParseRealm(args[3].ToLower());

			if (realm == eRealm.None)
			{
				player.Out.SendMessage("Invalid realm. Use: albion, midgard, or hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var dbCamp = new DbSupplyCamp
			{
				Name = name,
				Region = player.CurrentRegionID,
				X = player.X,
				Y = player.Y,
				Z = player.Z,
				Heading = player.Heading,
				Model = 3411,
				Realm = (byte)realm,
				OriginalRealm = (byte)realm,
				GuardSlots = "0,0,0",
				SupplyCapacity = ServerProperties.Properties.SUPPLY_CAMP_CAPACITY,
				SupplyGenerationRate = ServerProperties.Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK,
				CurrentSupplies = 0,
				CaptureRadius = 500
			};

			GameServer.Database.AddObject(dbCamp);

			var camp = new GameSupplyCamp();
			camp.LoadFromDatabase(dbCamp);
			camp.AddToWorld();

			SupplyCampService.Instance.RegisterCamp(camp);

			player.Out.SendMessage($"Created supply camp: {name} (ID: {dbCamp.CampID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void SetCapacity(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply setcapacity <campID> <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !int.TryParse(args[3], out int capacity))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.SupplyCapacity = capacity;
			camp.SaveToDatabase();

			player.Out.SendMessage($"Set {camp.CampName} capacity to {capacity}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void SetGenerationRate(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply setrate <campID> <rate>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !int.TryParse(args[3], out int rate))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.SupplyGenerationRate = rate;
			camp.SaveToDatabase();

			player.Out.SendMessage($"Set {camp.CampName} generation rate to {rate}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void AddSupplies(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply addsupplies <campID> <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !int.TryParse(args[3], out int amount))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.GenerateSupplies(amount);

			player.Out.SendMessage($"Added {amount} supplies to {camp.CampName}. New total: {camp.CurrentSupplies}/{camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ResetCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply reset <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.ResetUpgrades();
			camp.CurrentSupplies = 0;
			camp.SaveToDatabase();

			player.Out.SendMessage($"Reset {camp.CampName} (cleared all guards).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ListCamps(GamePlayer player)
		{
			var camps = SupplyCampService.Instance.GetCampsByRegion(player.CurrentRegionID);

			if (camps.Count == 0)
			{
				player.Out.SendMessage("No camps in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMessage($"Supply Camps in region {player.CurrentRegionID}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			foreach (var camp in camps)
			{
				int guardsUnlocked = camp.GuardSlots.Count(s => s == 1);
				player.Out.SendMessage($"  [{camp.CampID}] {camp.CampName} - {camp.Realm} - Guards:{guardsUnlocked}/3 - {camp.CurrentSupplies}/{camp.SupplyCapacity} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void AddGuardTemplate(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply addguard <campID> <slot>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !byte.TryParse(args[3], out byte slot))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (slot > 2)
			{
				player.Out.SendMessage("Slot must be 0-2.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var guardTemplate = new DbSupplyCampGuard
			{
				CampID = campID,
				RequiredTier = 0,
				GuardIndex = slot,
				SpawnX = player.X,
				SpawnY = player.Y,
				SpawnZ = player.Z,
				SpawnHeading = player.Heading,
				IsAlive = false
			};

			GameServer.Database.AddObject(guardTemplate);

			player.Out.SendMessage($"Added guard template for slot {slot} to {camp.CampName} at your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ReloadCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply reload <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.LoadGuardTemplates();

			player.Out.SendMessage($"Reloaded templates for {camp.CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void MoveCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply move <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			SupplyCampService.Instance.UnregisterCamp(camp);
			camp.RemoveFromWorld();

			camp.X = player.X;
			camp.Y = player.Y;
			camp.Z = player.Z;
			camp.Heading = player.Heading;
			camp.CurrentRegionID = player.CurrentRegionID;

			camp.AddToWorld();
			camp.SaveToDatabase();
			SupplyCampService.Instance.RegisterCamp(camp);

			player.Out.SendMessage($"Moved {camp.CampName} to your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void DeleteCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply delete <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			string campName = camp.CampName;

			SupplyCampService.Instance.UnregisterCamp(camp);
			camp.RemoveFromWorld();

			var dbCamp = GameServer.Database.SelectObject<DbSupplyCamp>(DB.Column("CampID").IsEqualTo(campID));
			if (dbCamp != null)
				GameServer.Database.DeleteObject(dbCamp);

			player.Out.SendMessage($"Deleted supply camp: {campName} (ID: {campID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void SetRealm(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /supply setrealm <campID> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			eRealm realm = ParseRealm(args[3].ToLower());

			if (realm == eRealm.None)
			{
				player.Out.SendMessage("Invalid realm. Use: albion, midgard, or hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.Realm = realm;
			camp.UpdateBannerRealm();
			camp.SaveToDatabase();

			player.Out.SendMessage($"Set {camp.CampName} realm to {GlobalConstants.RealmToName(realm)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ShowCampInfo(GamePlayer player, string[] args)
		{
			if (!int.TryParse(args[2], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMessage($"=== {camp.CampName} (ID: {camp.CampID}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Current Realm: {GlobalConstants.RealmToName(camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Original Realm: {GlobalConstants.RealmToName(camp.OriginalRealm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Location: {camp.X}, {camp.Y}, {camp.Z}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Region: {camp.CurrentRegionID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Capture Radius: {camp.CaptureRadius}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Supplies: {camp.CurrentSupplies}/{camp.SupplyCapacity} (rate {camp.SupplyGenerationRate})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Guard Slots: {string.Join(",", camp.GuardSlots)} - Total Unlocked: {camp.TotalGuardsUnlocked}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Last Captured: {camp.LastCaptureTime}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Distance from you: {player.GetDistanceTo(camp):F0} units", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		#endregion
	}
}
