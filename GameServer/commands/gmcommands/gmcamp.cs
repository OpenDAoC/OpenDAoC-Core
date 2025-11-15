using System.Linq;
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
		"/gmcamp list - List all camps in region",
		"/gmcamp addguard <campID> <tier> <index> - Add guard template at your location",
		"/gmcamp addbarricade <campID> <tier> <modelID> - Add barricade template at your location",
		"/gmcamp reload <campID> - Reload camp templates from database")]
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

				case "addguard":
					AddGuardTemplate(player, args);
					break;

				case "addbarricade":
					AddBarricadeTemplate(player, args);
					break;

				case "reload":
					ReloadCamp(player, args);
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
				GuardSlots = "0,0,0",
				BarricadeSlots = "0,0,0",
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
				player.Out.SendMessage("NOTE: This command is deprecated. Use /gmcamp guard and /gmcamp barricade commands instead.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

			for (byte i = 0; i < tier; i++)
			{
				camp.GuardSlots[i] = 1;
				camp.BarricadeSlots[i] = 1;
				camp.SpawnGuard(i);
				camp.SpawnBarricade(i, 1);
			}

			camp.SaveToDatabase();

			player.Out.SendMessage($"Set {camp.CampName} slots (unlocked {tier} guard and barricade slots).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				int guardsUnlocked = camp.GuardSlots.Count(s => s == 1);
				int barricadesUnlocked = camp.BarricadeSlots.Count(s => s > 0);
				player.Out.SendMessage($"  [{camp.CampID}] {camp.CampName} - {camp.Realm} - Guards:{guardsUnlocked}/3 Barricades:{barricadesUnlocked}/3 - {camp.CurrentSupplies}/{camp.SupplyCapacity} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void AddGuardTemplate(GamePlayer player, string[] args)
		{
			if (args.Length < 5)
			{
				player.Out.SendMessage("Usage: /gmcamp addguard <campID> <tier> <index>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !byte.TryParse(args[3], out byte tier) || !byte.TryParse(args[4], out byte index))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (tier < 1 || tier > 3)
			{
				player.Out.SendMessage("Tier must be 1-3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (index > 2)
			{
				player.Out.SendMessage("Guard index must be 0-2.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				RequiredTier = tier,
				GuardIndex = index,
				SpawnX = player.X,
				SpawnY = player.Y,
				SpawnZ = player.Z,
				SpawnHeading = player.Heading,
				IsAlive = false
			};

			GameServer.Database.AddObject(guardTemplate);

			player.Out.SendMessage($"Added guard template (Tier {tier}, Index {index}) to {camp.CampName} at your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void AddBarricadeTemplate(GamePlayer player, string[] args)
		{
			if (args.Length < 5)
			{
				player.Out.SendMessage("Usage: /gmcamp addbarricade <campID> <tier> <modelID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int campID) || !byte.TryParse(args[3], out byte tier) || !ushort.TryParse(args[4], out ushort modelID))
			{
				player.Out.SendMessage("Invalid parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (tier < 1 || tier > 3)
			{
				player.Out.SendMessage("Tier must be 1-3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetCamp(campID);
			if (camp == null)
			{
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var barricadeTemplate = new DbSupplyCampBarricade
			{
				CampID = campID,
				RequiredTier = tier,
				ModelID = modelID,
				X = player.X,
				Y = player.Y,
				Z = player.Z,
				Heading = player.Heading,
				Name = $"Tier {tier} Barricade"
			};

			GameServer.Database.AddObject(barricadeTemplate);

			player.Out.SendMessage($"Added barricade template (Tier {tier}, Model {modelID}) to {camp.CampName} at your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use '/gmcamp reload <campID>' to refresh templates.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ReloadCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /gmcamp reload <campID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
			camp.BarricadeTemplates.Clear();

			player.Out.SendMessage($"Reloaded templates for {camp.CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}