using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;
using Newtonsoft.Json;

namespace DOL.GS
{
	public sealed class ScoutingPostService : GameServiceBase
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public static ScoutingPostService Instance { get; }

		static ScoutingPostService()
		{
			Instance = new ScoutingPostService();
		}

		private const double FRIENDLY_POST_RESPAWN_MULTIPLIER = 0.5;
		private const double HOSTILE_POST_RESPAWN_MULTIPLIER = 2.0;

		private readonly Dictionary<int, GameScoutingPost> _posts = new();
		private readonly Dictionary<ushort, List<GameScoutingPost>> _postsByRegion = new();
		private readonly Lock _lock = new();

		private ScoutingPostService()
		{
		}

		public bool Load()
		{
			lock (_lock)
			{
				_posts.Clear();
				_postsByRegion.Clear();

				var dbPosts = GameServer.Database.SelectAllObjects<DbScoutingPost>();

				foreach (var dbPost in dbPosts)
				{
					try
					{
						var post = new GameScoutingPost();
						post.LoadFromDatabase(dbPost);
						post.AddToWorld();

						RegisterPost(post);
					}
					catch (Exception ex)
					{
						log.Error($"Error loading scouting post {dbPost.PostID}: {ex}");
					}
				}

				log.Info($"Loaded {_posts.Count} scouting posts");
				return true;
			}
		}

		public void RegisterPost(GameScoutingPost post)
		{
			lock (_lock)
			{
				_posts[post.PostID] = post;

				if (!_postsByRegion.ContainsKey(post.CurrentRegionID))
					_postsByRegion[post.CurrentRegionID] = new List<GameScoutingPost>();

				_postsByRegion[post.CurrentRegionID].Add(post);
			}
		}

		public void UnregisterPost(GameScoutingPost post)
		{
			lock (_lock)
			{
				_posts.Remove(post.PostID);

				if (_postsByRegion.TryGetValue(post.CurrentRegionID, out var regionPosts))
				{
					regionPosts.Remove(post);
				}
			}
		}

		public GameScoutingPost GetPost(int postID)
		{
			lock (_lock)
			{
				_posts.TryGetValue(postID, out var post);
				return post;
			}
		}

		public List<GameScoutingPost> GetPostsByRegion(ushort region)
		{
			lock (_lock)
			{
				if (_postsByRegion.TryGetValue(region, out var posts))
					return new List<GameScoutingPost>(posts);

				return new List<GameScoutingPost>();
			}
		}

		public List<GameScoutingPost> GetAllPosts()
		{
			lock (_lock)
			{
				return new List<GameScoutingPost>(_posts.Values);
			}
		}

		public List<GameScoutingPost> GetPostsLinkedToKeep(int keepID)
		{
			lock (_lock)
			{
				return _posts.Values.Where(p => p.LinkedKeepID == keepID).ToList();
			}
		}

		public double GetGuardRespawnMultiplier(AbstractGameKeep keep)
		{
			if (keep == null)
				return 1.0;

			List<GameScoutingPost> posts = GetPostsLinkedToKeep(keep.KeepID);

			if (posts.Count == 0)
				return 1.0;

			double multiplier = 1.0;

			foreach (GameScoutingPost post in posts)
			{
				if (post.Realm == eRealm.None)
					continue;

				if (post.Realm == keep.Realm)
					multiplier *= Math.Pow(FRIENDLY_POST_RESPAWN_MULTIPLIER, 1.0 / posts.Count);
				else
					multiplier *= Math.Pow(HOSTILE_POST_RESPAWN_MULTIPLIER, 1.0 / posts.Count);
			}

			return multiplier;
		}

		public List<GameScoutingPost> GetFriendlyPostsInRegion(GamePlayer player)
		{
			return GetPostsByRegion(player.CurrentRegionID)
				.Where(p => p.Realm == player.Realm)
				.ToList();
		}

		public void OnPostCaptured(GameScoutingPost post, eRealm oldRealm, eRealm newRealm, GamePlayer capturer)
		{
			log.Info($"[SCOUTING POST] {post.PostName} (ID: {post.PostID}) captured by {capturer?.Name ?? "Unknown"}: {oldRealm} -> {newRealm}");

			// A Bannerlord's capture reaches the rest of the region ten seconds late, so the post
			// is theirs before an enemy realm reads about it. Anyone standing there sees the banner
			// change at once either way.
			int generation = post.CaptureGeneration;

			BannerlordPolicy.Announce(capturer, post, () =>
			{
				// Another capture in the meantime carries its own announcement, even one that
				// brought the post back to the same realm.
				if (post.CaptureGeneration != generation)
					return;

				BroadcastToRegion(post, $"{post.PostName} has been captured by {GlobalConstants.RealmToName(newRealm)}!", eChatType.CT_Important);
				BTUIMapMarkerService.SendScoutCampMapMarkerUpdate(post);
			});

			if (capturer is BTPlayer btPlayer)
				FrontierParticipationService.PlayerCapturesScoutingPost(btPlayer);
		}

		public void OnPostDecayed(GameScoutingPost post, eRealm oldRealm)
		{
			log.Info($"[SCOUTING POST] {post.PostName} (ID: {post.PostID}) decayed to neutral from {oldRealm}");

			BTUIMapMarkerService.SendScoutCampMapMarkerUpdate(post);
		}

		private void BroadcastToRegion(GameScoutingPost post, string message, eChatType chatType, eRealm? realmFilter = null)
		{
			var region = WorldMgr.GetRegion(post.CurrentRegionID);
			if (region == null)
				return;

			foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(region))
			{
				if (player == null || !player.IsAlive)
					continue;

				if (realmFilter.HasValue && player.Realm != realmFilter.Value)
					continue;

				player.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
			}
		}

		// Service tick - checks for proximity-based refreshes
		public override void Tick()
		{
			List<GameScoutingPost> allPosts = GetAllPosts();

			foreach (var post in allPosts)
			{
				if (post.Realm == eRealm.None)
					continue;

				var friendlyPlayers = post.GetPlayersInRadius((ushort)post.RefreshRadius)
					.Where(p => p.Realm == post.Realm && p.IsAlive && p.ObjectState == GameObject.eObjectState.Active)
					.ToList();

				if (friendlyPlayers.Count == 0)
					continue;

				GamePlayer refresher = friendlyPlayers.FirstOrDefault();
				if (refresher != null && post.CanRefresh(refresher, out _))
				{
					post.OnRefreshed(refresher);
				}
			}
		}

		#region Intel System

		/// <summary>
		/// Displays the scouting report to a player (used by /scout report command and post interaction)
		/// </summary>
		public void DisplayScoutReport(GamePlayer player)
		{
			ScoutReport report = BuildScoutReport(player);

			if (report == null)
			{
				player.Out.SendMessage("No friendly scouting posts in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			DeliverScoutReport(player, report);
		}

		// TEMPORARY: fake report for testing the scout window. Remove along with /scout fake.
		public void DisplayFakeScoutReport(GamePlayer player)
		{
			(int size, string direction, double distance, string landmark, eRealm realm, string post)[] fakes =
			{
				(1, "north", 400, "very close to Midgard keep", eRealm.Midgard, "Hadrian's Watch"),
				(2, "northeast", 1200, string.Empty, eRealm.Hibernia, "Hadrian's Watch"),
				(3, "east", 2000, "near Hibernia keep", eRealm.Hibernia, "Stonehenge Barrows"),
				(4, "southeast", 2600, string.Empty, eRealm.Midgard, "Stonehenge Barrows"),
				(5, "south", 3400, "approaching Albion territory", eRealm.Midgard, "Hadrian's Watch"),
				(6, "southwest", 4200, string.Empty, eRealm.Hibernia, "Pennine Outpost"),
				(7, "west", 5500, "near Midgard keep", eRealm.Midgard, "Pennine Outpost"),
				(8, "northwest", 6800, string.Empty, eRealm.Hibernia, "Stonehenge Barrows"),
				(8, "north", 8200, "approaching Albion territory", eRealm.Midgard, "Pennine Outpost"),
				(2, "east", 11000, string.Empty, eRealm.Hibernia, "Hadrian's Watch")
			};

			List<EnemySighting> sightings = new(fakes.Length);

			foreach (var fake in fakes)
			{
				sightings.Add(new EnemySighting
				{
					GroupSize = fake.size,
					GroupSizeDescription = GetGroupSizeDescription(fake.size),
					Direction = fake.direction,
					Distance = GetRoughDistance(fake.distance),
					DistanceUnits = (int)fake.distance,
					Landmark = fake.landmark,
					EnemyRealm = fake.realm,
					PostName = fake.post
				});
			}

			DeliverScoutReport(player, new ScoutReport
			{
				ReceivedAtUtc = DateTime.UtcNow,
				ObserverGroupSize = 1,
				NearestPostName = "Hadrian's Watch",
				PlayerDistance = GetRoughDistance(900),
				PlayerDirection = "south",
				Sightings = sightings
			});
		}

		private void DeliverScoutReport(GamePlayer player, ScoutReport report)
		{
			SendScoutReportToChat(player, report);

			if (player is BTPlayer btPlayer)
			{
				btPlayer.LastScoutReport = report;

				if (btPlayer.HideScoutReportWindow)
					SendScoutReportUpdate(btPlayer);
				else
					OpenScoutReportWindow(btPlayer);
			}
		}

		/// <summary>
		/// Refreshes the scouting report window in place, without raising it, for a player who has
		/// turned off opening it automatically.
		/// </summary>
		private static void SendScoutReportUpdate(BTPlayer player)
		{
			string token = BlackthornWebSocket.GetPlayerToken(player);

			if (string.IsNullOrEmpty(token))
				return;

			string message = JsonConvert.SerializeObject(new
			{
				Type = BTWebSocketMessageType.ScoutReportUpdate,
				Data = player.LastScoutReport
			});
			_ = BlackthornWebSocket.SendToLauncherAsync(token, message);
		}

		/// <summary>
		/// Sets whether the scouting report window opens by itself when new intel arrives. The report is
		/// always written to chat, and /scout opens the window either way.
		/// </summary>
		public static bool TrySetScoutWindowAutoOpen(string accountName, bool autoOpen, out string error)
		{
			error = string.Empty;
			string normalizedAccountName = accountName?.Trim();

			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				error = "Account not found.";
				return false;
			}

			GameClient client = ClientService.Instance.GetClientFromAccountName(normalizedAccountName);
			DbAccount account = client?.Account ?? GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);

			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			account.HideScoutReportWindow = !autoOpen;
			GameServer.Database.SaveObject(account);
			return true;
		}

		/// <summary>
		/// Shows the player's most recent scouting report in the launcher window without gathering new intel.
		/// Returns false when the player has no launcher connection to show it on.
		/// </summary>
		public static bool OpenScoutReportWindow(BTPlayer player)
		{
			string token = BlackthornWebSocket.GetPlayerToken(player);

			if (string.IsNullOrEmpty(token))
				return false;

			// The payload is never empty, so the launcher always raises the window rather than toggling it away.
			BlackthornWebSocket.PushOpenWindow(
				token: token,
				dto: new WebSocketMessageDto_OpenWindow { WindowName = "ScoutReport" },
				extraData: player.LastScoutReport ?? ScoutReport.None);
			return true;
		}

		private ScoutReport BuildScoutReport(GamePlayer player)
		{
			List<ScoutingIntelReport> reports = GetIntelForPlayer(player);

			if (reports.Count == 0)
				return null;

			List<EnemySighting> sightings = new();
			GameScoutingPost nearestPost = null;
			double nearestDistance = double.MaxValue;

			foreach (ScoutingIntelReport intel in reports)
			{
				sightings.AddRange(intel.Sightings);

				double distance = player.GetDistanceTo(intel.Post);

				if (distance < nearestDistance)
				{
					nearestDistance = distance;
					nearestPost = intel.Post;
				}
			}

			sightings.Sort((a, b) => a.DistanceUnits.CompareTo(b.DistanceUnits));

			// Invert to get direction from post to player
			ushort headingToPlayer = (ushort)((nearestPost.GetHeading(player) + 2048) % 4096);

			return new ScoutReport
			{
				ReceivedAtUtc = DateTime.UtcNow,
				ObserverGroupSize = player is BTPlayer btPlayer
					? btPlayer.GetScoutingEffectiveGroupSize()
					: (player.Group?.MemberCount ?? 1),
				NearestPostName = nearestPost.PostName,
				PlayerDistance = GetRoughDistance(nearestDistance),
				PlayerDirection = GetCardinalDirection(headingToPlayer),
				Sightings = sightings
			};
		}

		private static void SendScoutReportToChat(GamePlayer player, ScoutReport report)
		{
			player.Out.SendMessage("=== Scouting Report ===", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Detecting enemy groups of {report.ObserverGroupSize} or more players", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"You are currently {report.PlayerDistance} to the {report.PlayerDirection} of {report.NearestPostName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (report.Sightings.Count == 0)
			{
				player.Out.SendMessage("No threats detected", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				foreach (EnemySighting sighting in report.Sightings)
				{
					string message = $"- {sighting.GroupSizeDescription}, {sighting.Distance} to the {sighting.Direction} of {sighting.PostName}";

					if (!string.IsNullOrEmpty(sighting.Landmark))
						message += $" ({sighting.Landmark})";

					player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}

			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Total: {report.Sightings.Count} enemy group(s) detected", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Gets consolidated intel from all friendly scouting posts for a player
		/// </summary>
		public List<ScoutingIntelReport> GetIntelForPlayer(GamePlayer player)
		{
			var reports = new List<ScoutingIntelReport>();
			var friendlyPosts = GetFriendlyPostsInRegion(player);

			if (friendlyPosts.Count == 0)
				return reports;

			int observerGroupSize = player is BTPlayer btPlayer
				? GroupSizeCache.GetEffectiveSize(btPlayer)
				: (player.Group?.MemberCount ?? 1);

			// First, collect all unique enemies from all posts to avoid duplicates
			var allEnemiesSet = new HashSet<GamePlayer>();
			foreach (var post in friendlyPosts)
			{
				var enemies = post.GetPlayersInRadius((ushort)Properties.SCOUTING_POST_DETECTION_RANGE)
					.Where(e => e.Realm != player.Realm && e.IsAlive && e.ObjectState == GameObject.eObjectState.Active);

				foreach (var enemy in enemies)
					allEnemiesSet.Add(enemy);
			}

			var groupedEnemies = new Dictionary<Group, List<GamePlayer>>();
			var soloEnemies = new List<GamePlayer>();

			foreach (var enemy in allEnemiesSet)
			{
				if (enemy.Group != null)
				{
					if (!groupedEnemies.ContainsKey(enemy.Group))
						groupedEnemies[enemy.Group] = new List<GamePlayer>();
					groupedEnemies[enemy.Group].Add(enemy);
				}
				else
				{
					soloEnemies.Add(enemy);
				}
			}

			// Dictionary to track which post should report each sighting (the closest one)
			var sightingsByPost = new Dictionary<GameScoutingPost, List<EnemySighting>>();
			foreach (var post in friendlyPosts)
			{
				sightingsByPost[post] = new List<EnemySighting>();
			}

			foreach (var group in groupedEnemies)
			{
				int groupSize = group.Key.MemberCount;

				// Only show groups of equal size or larger than observer's group
				if (groupSize >= observerGroupSize)
				{
					var reference = group.Key.Leader ?? group.Value.First();

					var closestPost = friendlyPosts
						.OrderBy(p => p.GetDistanceTo(reference))
						.FirstOrDefault();

					if (closestPost != null)
					{
						var sighting = CreateSighting(closestPost, reference, groupSize);
						sightingsByPost[closestPost].Add(sighting);
					}
				}
			}

			// Process solo/disbanded enemies.
			// Always report solo enemies as size 1 — the anti-exploit is purely on the
			// observer side (observerGroupSize is cached, so a disbanded observer cannot
			// lower their threshold to see smaller enemies).
			foreach (var solo in soloEnemies)
			{
				if (1 < observerGroupSize) continue;

				var closestPost = friendlyPosts
					.OrderBy(p => p.GetDistanceTo(solo))
					.FirstOrDefault();

				if (closestPost != null)
				{
					var sighting = CreateSighting(closestPost, solo, 1);
					sightingsByPost[closestPost].Add(sighting);
				}
			}

			foreach (var post in friendlyPosts)
			{
				var postReport = new ScoutingIntelReport
				{
					Post = post,
					PostName = post.PostName,
					PostRealm = post.Realm,
					Sightings = sightingsByPost[post]
				};
				reports.Add(postReport);
			}

			return reports;
		}

		private EnemySighting CreateSighting(GameScoutingPost post, GamePlayer enemy, int groupSize)
		{
			double distance = post.GetDistanceTo(enemy);
			ushort heading = post.GetHeading(enemy);
			// Invert heading to show direction from post to enemy (where enemy is located)
			heading = (ushort)((heading + 2048) % 4096);

			return new EnemySighting
			{
				GroupSize = groupSize,
				GroupSizeDescription = GetGroupSizeDescription(groupSize),
				Direction = GetCardinalDirection(heading),
				Distance = GetRoughDistance(distance),
				DistanceUnits = (int)distance,
				Landmark = GetProximityToLandmarks(enemy),
				EnemyRealm = enemy.Realm,
				PostName = post.PostName
			};
		}

		private static string GetGroupSizeDescription(int size)
		{
			return size switch
			{
				1 => "a lone enemy",
				2 => "a pair",
				3 => "a small group",
				4 or 5 => "a medium group",
				6 or 7 => "a large group",
				8 => "a full group",
				_ => "enemies"
			};
		}

		private static string GetRoughDistance(double distance)
		{
			return distance switch
			{
				< 500 => "very close",
				< 1500 => "close",
				< 3000 => "moderate distance",
				< 5000 => "far",
				< 7500 => "very far",
				< 10000 => "distant",
				_ => "extremely distant"
			};
		}

		public static string GetCardinalDirection(ushort heading)
		{
			// Each cardinal direction covers 512 units (4096 / 8)
			if (heading > 3840 || heading <= 256)
				return "north";
			if (heading > 256 && heading <= 768)
				return "northeast";
			if (heading > 768 && heading <= 1280)
				return "east";
			if (heading > 1280 && heading <= 1792)
				return "southeast";
			if (heading > 1792 && heading <= 2304)
				return "south";
			if (heading > 2304 && heading <= 2816)
				return "southwest";
			if (heading > 2816 && heading <= 3328)
				return "west";
			if (heading > 3328 && heading <= 3840)
				return "northwest";

			return "unknown direction";
		}

		private static string GetProximityToLandmarks(GamePlayer enemy)
		{
			try
			{
				var nearbyKeep = GameServer.KeepManager.GetKeepsOfRegion(enemy.CurrentRegionID)
					.Where(keep => enemy.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 5000)
					.OrderBy(keep => enemy.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)))
					.FirstOrDefault();

				if (nearbyKeep != null)
				{
					string realmName = GlobalConstants.RealmToName(nearbyKeep.Realm);
					double distance = enemy.GetDistanceTo(new Point3D(nearbyKeep.X, nearbyKeep.Y, nearbyKeep.Z));

					if (distance < 2000)
						return $"very close to {realmName} keep";
					else if (distance < 3500)
						return $"near {realmName} keep";
					else
						return $"approaching {realmName} territory";
				}

				return string.Empty;
			}
			catch
			{
				return string.Empty;
			}
		}

		#endregion
	}

	#region Intel Data Structures

	/// <summary>
	/// Intel report from a single scouting post
	/// </summary>
	public class ScoutingIntelReport
	{
		public GameScoutingPost Post { get; set; }
		public string PostName { get; set; }
		public eRealm PostRealm { get; set; }
		public List<EnemySighting> Sightings { get; set; }
	}

	/// <summary>
	/// A single enemy group sighting. Exact size and distance stay on the server; the launcher
	/// only receives the same rough descriptions the chat report gives.
	/// </summary>
	public class EnemySighting
	{
		[JsonIgnore]
		public int GroupSize { get; set; }
		public string GroupSizeDescription { get; set; }
		public string Direction { get; set; }
		public string Distance { get; set; }
		[JsonIgnore]
		public int DistanceUnits { get; set; }
		public string Landmark { get; set; }
		public eRealm EnemyRealm { get; set; }
		public string PostName { get; set; }
	}

	/// <summary>
	/// A player's consolidated scouting report, kept as the last one they received and shown in the
	/// launcher's ScoutReport window.
	/// </summary>
	public class ScoutReport
	{
		/// <summary>
		/// Sent when the player has not received a report yet this session.
		/// </summary>
		public static readonly ScoutReport None = new();

		public DateTime ReceivedAtUtc { get; set; }
		public int ObserverGroupSize { get; set; }
		public string NearestPostName { get; set; }
		public string PlayerDistance { get; set; }
		public string PlayerDirection { get; set; }
		public List<EnemySighting> Sightings { get; set; }
	}

	#endregion
}
