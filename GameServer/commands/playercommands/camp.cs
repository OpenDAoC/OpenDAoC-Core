using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&camp",
		ePrivLevel.GM,
		"GM supply camp management",
		"/camp create <name> <realm> - Create camp at your location",
		"/camp delete <campID> - Delete a supply camp",
		"/camp move <campID> - Move camp to your location",
		"/camp list - List all camps in region",
		"/camp info <campID> - Show detailed camp info",
		"/camp setrealm <campID> <realm> - Change camp realm",
		"/camp addguard <campID> <index> - Add guard template at your location",
		"/camp reload <campID> - Reload guard templates from database",
		"/camp reset <campID> - Respawn crate, guards and merchant, clear capture immunity")]
	public class CampCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			GamePlayer player = client.Player;

			switch (args[1].ToLower())
			{
				case "create":
					CreateCamp(player, args);
					break;

				case "delete":
					DeleteCamp(player, args);
					break;

				case "move":
					MoveCamp(player, args);
					break;

				case "list":
					ListCamps(player);
					break;

				case "info":
					ShowCampInfo(player, args);
					break;

				case "setrealm":
					SetRealm(player, args);
					break;

				case "addguard":
					AddGuardTemplate(player, args);
					break;

				case "reload":
					ReloadCamp(player, args);
					break;

				case "reset":
					ResetCamp(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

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

		private static GameSupplyCamp GetCamp(GamePlayer player, string[] args, int argIndex)
		{
			if (args.Length <= argIndex || !int.TryParse(args[argIndex], out int campID))
			{
				player.Out.SendMessage("Invalid camp ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return null;
			}

			GameSupplyCamp camp = SupplyCampService.Instance.GetCamp(campID);

			if (camp == null)
				player.Out.SendMessage($"Camp {campID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return camp;
		}

		private void CreateCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /camp create <name> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				CaptureRadius = 500
			};

			GameServer.Database.AddObject(dbCamp);

			var camp = new GameSupplyCamp();
			camp.LoadFromDatabase(dbCamp);
			camp.AddToWorld();

			SupplyCampService.Instance.RegisterCamp(camp);

			player.Out.SendMessage($"Created supply camp: {name} (ID: {dbCamp.CampID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void DeleteCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			string campName = camp.CampName;
			int campID = camp.CampID;

			SupplyCampService.Instance.UnregisterCamp(camp);
			camp.RemoveFromWorld();

			var dbCamp = GameServer.Database.SelectObject<DbSupplyCamp>(DB.Column("CampID").IsEqualTo(campID));
			if (dbCamp != null)
				GameServer.Database.DeleteObject(dbCamp);

			player.Out.SendMessage($"Deleted supply camp: {campName} (ID: {campID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void MoveCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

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
				player.Out.SendMessage($"  [{camp.CampID}] {camp.CampName} - {camp.Realm} - Guards:{camp.Guards.Count} - Immunity:{camp.GetCaptureImmunityRemaining()}s", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void ShowCampInfo(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			player.Out.SendMessage($"=== {camp.CampName} (ID: {camp.CampID}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Current Realm: {GlobalConstants.RealmToName(camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Original Realm: {GlobalConstants.RealmToName(camp.OriginalRealm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Location: {camp.X}, {camp.Y}, {camp.Z}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Region: {camp.CurrentRegionID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Capture Radius: {camp.CaptureRadius}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Guard Templates: {camp.GuardTemplates.Count} - Alive: {camp.Guards.Count}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Crate Health: {camp.Crate?.Health ?? 0}/{camp.Crate?.MaxHealth ?? 0}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Capture Immunity: {camp.GetCaptureImmunityRemaining()}s", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Last Captured: {camp.LastCaptureTime}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Distance from you: {player.GetDistanceTo(camp):F0} units", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void SetRealm(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /camp setrealm <campID> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			eRealm realm = ParseRealm(args[3].ToLower());

			if (realm == eRealm.None)
			{
				player.Out.SendMessage("Invalid realm. Use: albion, midgard, or hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.Realm = realm;
			camp.Reset();

			player.Out.SendMessage($"Set {camp.CampName} realm to {GlobalConstants.RealmToName(realm)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void AddGuardTemplate(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /camp addguard <campID> <index>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			if (!byte.TryParse(args[3], out byte guardIndex))
			{
				player.Out.SendMessage("Invalid guard index.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var guardTemplate = new DbSupplyCampGuard
			{
				CampID = camp.CampID,
				GuardIndex = guardIndex,
				SpawnX = player.X,
				SpawnY = player.Y,
				SpawnZ = player.Z,
				SpawnHeading = player.Heading
			};

			GameServer.Database.AddObject(guardTemplate);

			camp.LoadGuardTemplates();
			camp.SpawnGuard(guardIndex);

			player.Out.SendMessage($"Added guard template {guardIndex} to {camp.CampName} at your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ReloadCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			camp.LoadGuardTemplates();
			camp.DespawnAllGuards();
			camp.SpawnAllGuards();

			player.Out.SendMessage($"Reloaded templates for {camp.CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ResetCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			camp.Reset();

			player.Out.SendMessage($"Reset {camp.CampName}: crate, guards and merchant respawned, capture immunity cleared.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
