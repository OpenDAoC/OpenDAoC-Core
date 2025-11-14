using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&gmcamp",
		ePrivLevel.GM,
		"GM supply camp commands",
		"/gmcamp create <name> <realm> - Create camp at your location",
		"/gmcamp setcapacity <campID> <amount> - Set camp supply capacity",
		"/gmcamp setrate <campID> <rate> - Set camp generation rate",
		"/gmcamp addsupplies <campID> <amount> - Add supplies to camp",
		"/gmcamp settier <campID> <0-3> - Set camp tier",
		"/gmcamp reset <campID> - Reset camp to tier 0",
		"/gmcamp list - List all camps in region")]
	public class GMCampCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string subcommand = args[1].ToLower();

			switch (subcommand)
			{
				case "create":
					CreateCamp(player, args);
					break;

				case "setcapacity":
					SetCapacity(player, args);
					break;

				case "setrate":
					SetGenerationRate(player, args);
					break;

				case "addsupplies":
					AddSupplies(player, args);
					break;

				case "settier":
					SetTier(player, args);
					break;

				case "reset":
					ResetCamp(player, args);
					break;

				case "list":
					ListCamps(player);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void CreateCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /gmcamp create <name> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			string name = args[2];
			string realmStr = args[3].ToLower();

			eRealm realm = realmStr switch
			{
				"albion" or "alb" or "1" => eRealm.Albion,
				"midgard" or "mid" or "2" => eRealm.Midgard,
				"hibernia" or "hib" or "3" => eRealm.Hibernia,
				_ => eRealm.None
			};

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
				Model = 665,
				Realm = (byte)realm,
				OriginalRealm = (byte)realm,
				CurrentTier = 0,
				UpgradeProgress = 0,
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
				player.Out.SendMessage("Usage: /gmcamp setcapacity <campID> <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				player.Out.SendMessage("Usage: /gmcamp setrate <campID> <rate>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				player.Out.SendMessage("Usage: /gmcamp addsupplies <campID> <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

		private void SetTier(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /gmcamp settier <campID> <0-3>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !byte.TryParse(args[3], out byte tier))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (tier > 3)
			{
				player.Out.SendMessage("Tier must be 0-3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.ResetUpgrades();

			for (byte t = 1; t <= tier; t++)
			{
				camp.UpgradeToTier(t);
			}

			player.Out.SendMessage($"Set {camp.CampName} to Tier {tier}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ResetCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /gmcamp reset <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

			player.Out.SendMessage($"Reset {camp.CampName} to Tier 0.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				player.Out.SendMessage($"  [{camp.CampID}] {camp.CampName} - {camp.Realm} - Tier {camp.CurrentTier} - {camp.CurrentSupplies}/{camp.SupplyCapacity} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}
	}
}