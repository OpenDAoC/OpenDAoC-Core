using System.Linq;
using DOL.Database;
using DOL.GS.Keeps;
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
		"/camp addguard <campID> <slot> - Set a spawn position at your location (0 = siege merchant, 1 or higher = a guard)",
		"/camp reload <campID> - Reload spawn positions from database and respawn all guards and the merchant",
		"/camp reset <campID> - Respawn guards and merchant, clear capture immunity",
		"/camp link <campID> <keepID> - Link a camp to a keep",
		"/camp unlink <campID> - Remove a camp's keep link")]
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

				case "link":
					LinkCamp(player, args);
					break;

				case "unlink":
					UnlinkCamp(player, args);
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
				ListRegionKeeps(player);
				return;
			}

			player.Out.SendMessage($"Supply Camps in region {player.CurrentRegionID}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			foreach (var camp in camps)
			{
				string link = camp.LinkedKeepID > 0 ? $" -> Keep {camp.LinkedKeepID}" : string.Empty;
				player.Out.SendMessage($"  [{camp.CampID}] {camp.CampName} - {camp.Realm} - Guards:{camp.AliveGuardCount}/{camp.ExpectedGuardCount} - Immunity:{camp.GetCaptureImmunityRemaining()}s{link}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			ListRegionKeeps(player);
		}

		private static void ListRegionKeeps(GamePlayer player)
		{
			var keeps = GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID)
				.Where(k => !k.IsPortalKeep && !k.IsRelic)
				.OrderBy(k => k.KeepID)
				.Select(k => $"{k.KeepID} {k.Name}")
				.ToList();

			if (keeps.Count == 0)
				return;

			player.Out.SendMessage($"Keeps in this region: {string.Join(", ", keeps)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
			player.Out.SendMessage($"Linked Keep: {GetLinkedKeepDescription(camp.LinkedKeepID)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Spawn Rows: {camp.GuardTemplates.Count} - Guards: {camp.AliveGuardCount}/{camp.ExpectedGuardCount} alive - Merchant: {(camp.IsMerchantAlive ? "alive" : "slain")}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Merchant Health: {camp.Merchant?.Health ?? 0}/{camp.Merchant?.MaxHealth ?? 0}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
				player.Out.SendMessage("Usage: /camp addguard <campID> <slot> (0 = siege merchant, 1 or higher = a guard)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			if (!byte.TryParse(args[3], out byte guardIndex))
			{
				player.Out.SendMessage("Invalid slot. Use 0 for the siege merchant, or 1 or higher for a guard.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var existing = GameServer.Database.SelectObjects<DbSupplyCampGuard>(
				DB.Column("CampID").IsEqualTo(camp.CampID).And(DB.Column("GuardIndex").IsEqualTo(guardIndex)));

			foreach (var row in existing)
				GameServer.Database.DeleteObject(row);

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

			if (guardIndex == GameSupplyCamp.MERCHANT_INDEX)
			{
				camp.SpawnMerchant();
				player.Out.SendMessage($"Set the siege merchant position for {camp.CampName} to your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				camp.DespawnAllGuards();
				camp.SpawnAllGuards();
				player.Out.SendMessage($"Set the position of guard {guardIndex} for {camp.CampName} to your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void ReloadCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			camp.LoadGuardTemplates();
			camp.DespawnAllGuards();
			camp.SpawnAllGuards();
			camp.SpawnMerchant();

			player.Out.SendMessage($"Reloaded spawn positions for {camp.CampName}: {camp.Guards.Count} guard(s) and the siege merchant respawned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ResetCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			camp.Reset();

			player.Out.SendMessage($"Reset {camp.CampName}: guards and merchant respawned, capture immunity cleared.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void LinkCamp(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /camp link <campID> <keepID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			if (!int.TryParse(args[3], out int keepID))
			{
				player.Out.SendMessage("Invalid keep ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepID);

			if (keep == null)
			{
				player.Out.SendMessage($"Keep {keepID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.LinkedKeepID = keepID;
			camp.SaveToDatabase();

			player.Out.SendMessage($"Linked {camp.CampName} to {keep.Name} (ID: {keep.KeepID}).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void UnlinkCamp(GamePlayer player, string[] args)
		{
			GameSupplyCamp camp = GetCamp(player, args, 2);
			if (camp == null)
				return;

			camp.LinkedKeepID = 0;
			camp.SaveToDatabase();

			player.Out.SendMessage($"Removed the keep link from {camp.CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private static string GetLinkedKeepDescription(int keepID)
		{
			if (keepID == 0)
				return "none";

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepID);
			return keep != null ? $"{keep.Name} (ID: {keep.KeepID})" : $"unknown keep (ID: {keepID})";
		}
	}
}
