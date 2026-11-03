using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&scout",
		ePrivLevel.Player,
		"Show your last scouting report, or manage scouting posts (GM)",
		"/scout - Open the window with the last scouting report you received",
		"/scout create <name> <realm> - Create post at your location",
		"/scout list - List all posts in region",
		"/scout report - Show intel from all friendly posts in your region",
		"/scout fake - Send yourself a fake 10-group report (temporary, for testing the window)",
		"/scout delete <postID> - Delete a scouting post",
		"/scout setrealm <postID> <realm> - Change post realm",
		"/scout reset <postID> - Reset post to original realm",
		"/scout info <postID> - Show detailed post info",
		"/scout move <postID> - Move post to your location",
		"/scout link <postID> <keepID> - Link a post to a keep",
		"/scout unlink <postID> - Remove a post's keep link")]
	public class ScoutCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 2 || client.Account.PrivLevel == (uint)ePrivLevel.Player)
			{
				OpenReportWindow(client);
				return;
			}

			GamePlayer player = client.Player;

			switch (args[1].ToLower())
			{
				case "create":
					CreatePost(player, args);
					break;

				case "list":
					ListPosts(player);
					break;

				case "report":
					ShowScoutReport(player);
					break;

				case "fake":
					ScoutingPostService.Instance.DisplayFakeScoutReport(player);
					break;

				case "delete":
					DeletePost(player, args);
					break;

				case "setrealm":
					SetRealm(player, args);
					break;

				case "reset":
					ResetPost(player, args);
					break;

				case "info":
					ShowPostInfo(player, args);
					break;

				case "move":
					MovePost(player, args);
					break;

				case "link":
					LinkPost(player, args);
					break;

				case "unlink":
					UnlinkPost(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void OpenReportWindow(GameClient client)
		{
			if (client.Player is not BTPlayer player || IsSpammingCommand(player, "scoutwindow", 500))
				return;

			if (!ScoutingPostService.OpenScoutReportWindow(player))
				DisplayMessage(client, "Please reconnect using the Blackthorn Launcher to see your scouting report window.");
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

		private static GameScoutingPost GetPost(GamePlayer player, string[] args, int argIndex)
		{
			if (args.Length <= argIndex || !int.TryParse(args[argIndex], out int postID))
			{
				player.Out.SendMessage("Invalid post ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return null;
			}

			GameScoutingPost post = ScoutingPostService.Instance.GetPost(postID);

			if (post == null)
				player.Out.SendMessage($"Post {postID} not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return post;
		}

		private void CreatePost(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /scout create <name> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			string name = args[2];
			eRealm realm = ParseRealm(args[3].ToLower());

			if (realm == eRealm.None)
			{
				player.Out.SendMessage("Invalid realm. Use: albion, midgard, or hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var dbPost = new DbScoutingPost
			{
				Name = name,
				Region = player.CurrentRegionID,
				X = player.X,
				Y = player.Y,
				Z = player.Z,
				Heading = player.Heading,
				Model = 0,
				Realm = (byte)realm,
				OriginalRealm = (byte)realm,
				CaptureRadius = 500
			};

			GameServer.Database.AddObject(dbPost);

			var post = new GameScoutingPost();
			post.LoadFromDatabase(dbPost);
			post.AddToWorld();

			ScoutingPostService.Instance.RegisterPost(post);

			player.Out.SendMessage($"Created scouting post: {name} (ID: {dbPost.PostID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Location: {player.X}, {player.Y}, {player.Z} in region {player.CurrentRegionID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ListPosts(GamePlayer player)
		{
			var posts = ScoutingPostService.Instance.GetPostsByRegion(player.CurrentRegionID);

			if (posts.Count == 0)
			{
				player.Out.SendMessage("No scouting posts in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMessage($"Scouting Posts in region {player.CurrentRegionID}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			foreach (var post in posts)
			{
				double distance = player.GetDistanceTo(post);
				string link = post.LinkedKeepID > 0 ? $" -> Keep {post.LinkedKeepID}" : string.Empty;
				player.Out.SendMessage($"  [{post.PostID}] {post.PostName} - {GlobalConstants.RealmToName(post.Realm)} - {distance:F0} units away{link}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void ShowScoutReport(GamePlayer player)
		{
			if (IsSpammingCommand(player, "scoutreport"))
				return;

			ScoutingPostService.Instance.DisplayScoutReport(player);
		}

		private void DeletePost(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /scout delete <postID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			string postName = post.PostName;
			int postID = post.PostID;

			ScoutingPostService.Instance.UnregisterPost(post);
			post.RemoveFromWorld();

			var dbPost = GameServer.Database.SelectObject<DbScoutingPost>(DB.Column("PostID").IsEqualTo(postID));
			if (dbPost != null)
				GameServer.Database.DeleteObject(dbPost);

			player.Out.SendMessage($"Deleted scouting post: {postName} (ID: {postID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void SetRealm(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /scout setrealm <postID> <realm>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			eRealm realm = ParseRealm(args[3].ToLower());

			if (realm == eRealm.None)
			{
				player.Out.SendMessage("Invalid realm. Use: albion, midgard, or hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			post.Realm = realm;

			if (post.BannerInteractive != null)
				post.BannerInteractive.Realm = realm;

			if (post.BannerVisual != null)
			{
				post.BannerVisual.Model = realm switch
				{
					eRealm.Albion => 464,
					eRealm.Midgard => 465,
					eRealm.Hibernia => 466,
					_ => 464
				};
				post.BannerVisual.Realm = realm;
				post.BannerVisual.Name = $"{GlobalConstants.RealmToName(realm)} Banner";
			}

			post.SaveToDatabase();

			player.Out.SendMessage($"Set {post.PostName} realm to {GlobalConstants.RealmToName(realm)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ResetPost(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /scout reset <postID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			eRealm originalRealm = post.OriginalRealm;
			post.Realm = originalRealm;

			if (post.BannerInteractive != null)
				post.BannerInteractive.Realm = originalRealm;

			if (post.BannerVisual != null)
			{
				post.BannerVisual.Model = originalRealm switch
				{
					eRealm.Albion => 464,
					eRealm.Midgard => 465,
					eRealm.Hibernia => 466,
					_ => 464
				};
				post.BannerVisual.Realm = originalRealm;
				post.BannerVisual.Name = $"{GlobalConstants.RealmToName(originalRealm)} Banner";
			}

			post.SaveToDatabase();

			player.Out.SendMessage($"Reset {post.PostName} to original realm: {GlobalConstants.RealmToName(originalRealm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ShowPostInfo(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /scout info <postID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			player.Out.SendMessage($"=== {post.PostName} (ID: {post.PostID}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Current Realm: {GlobalConstants.RealmToName(post.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Original Realm: {GlobalConstants.RealmToName(post.OriginalRealm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Location: {post.X}, {post.Y}, {post.Z}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Region: {post.CurrentRegionID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Capture Radius: {post.CaptureRadius}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Linked Keep: {GetLinkedKeepDescription(post.LinkedKeepID)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Last Captured: {post.LastCaptureTime}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Distance from you: {player.GetDistanceTo(post):F0} units", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void MovePost(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /scout move <postID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			post.RemoveFromWorld();

			post.X = player.X;
			post.Y = player.Y;
			post.Z = player.Z;
			post.Heading = player.Heading;
			post.CurrentRegionID = player.CurrentRegionID;

			post.AddToWorld();
			post.SaveToDatabase();

			player.Out.SendMessage($"Moved {post.PostName} to your location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void LinkPost(GamePlayer player, string[] args)
		{
			if (args.Length < 4)
			{
				player.Out.SendMessage("Usage: /scout link <postID> <keepID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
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

			post.LinkedKeepID = keepID;
			post.SaveToDatabase();

			player.Out.SendMessage($"Linked {post.PostName} to {keep.Name} (ID: {keep.KeepID}).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void UnlinkPost(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /scout unlink <postID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameScoutingPost post = GetPost(player, args, 2);
			if (post == null)
				return;

			post.LinkedKeepID = 0;
			post.SaveToDatabase();

			player.Out.SendMessage($"Removed the keep link from {post.PostName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
