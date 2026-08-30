using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
	/// <summary>
	/// Service managing all scouting posts in the game world
	/// </summary>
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

		// Loads all posts from database and adds to world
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

		// Registers post in service (thread-safe)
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

		// Unregisters post from service (thread-safe)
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

		// Gets post by ID
		public GameScoutingPost GetPost(int postID)
		{
			lock (_lock)
			{
				_posts.TryGetValue(postID, out var post);
				return post;
			}
		}

		// Gets all posts in a region
		public List<GameScoutingPost> GetPostsByRegion(ushort region)
		{
			lock (_lock)
			{
				if (_postsByRegion.TryGetValue(region, out var posts))
					return new List<GameScoutingPost>(posts);

				return new List<GameScoutingPost>();
			}
		}

		// Gets all posts
		public List<GameScoutingPost> GetAllPosts()
		{
			lock (_lock)
			{
				return new List<GameScoutingPost>(_posts.Values);
			}
		}

		// Gets all posts linked to a keep
		public List<GameScoutingPost> GetPostsLinkedToKeep(int keepID)
		{
			lock (_lock)
			{
				return _posts.Values.Where(p => p.LinkedKeepID == keepID).ToList();
			}
		}

		// Gets the guard respawn multiplier granted by the posts linked to a keep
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

		// Gets friendly posts for a player's realm in their region
		public List<GameScoutingPost> GetFriendlyPostsInRegion(GamePlayer player)
		{
			return GetPostsByRegion(player.CurrentRegionID)
				.Where(p => p.Realm == player.Realm)
				.ToList();
		}

		// Event: Post captured by realm
		public void OnPostCaptured(GameScoutingPost post, eRealm oldRealm, eRealm newRealm, GamePlayer capturer)
		{
			log.Info($"[SCOUTING POST] {post.PostName} (ID: {post.PostID}) captured by {capturer?.Name ?? "Unknown"}: {oldRealm} -> {newRealm}");

			BroadcastToRegion(post, $"{post.PostName} has been captured by {GlobalConstants.RealmToName(newRealm)}!", eChatType.CT_Important);

			// Award frontier participation
			if (capturer is BTPlayer btPlayer)
				FrontierParticipationService.PlayerCapturesScoutingPost(btPlayer);
		}

		// Event: Post decayed to neutral
		public void OnPostDecayed(GameScoutingPost post, eRealm oldRealm)
		{
			log.Info($"[SCOUTING POST] {post.PostName} (ID: {post.PostID}) decayed to neutral from {oldRealm}");
		}

		// Broadcasts message to all players in post's region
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
			// Check all owned posts for friendly players in refresh radius
			List<GameScoutingPost> allPosts = GetAllPosts();

			foreach (var post in allPosts)
			{
				// Skip neutral posts
				if (post.Realm == eRealm.None)
					continue;

				// Check for friendly players within refresh radius
				var friendlyPlayers = post.GetPlayersInRadius((ushort)post.RefreshRadius)
					.Where(p => p.Realm == post.Realm && p.IsAlive && p.ObjectState == GameObject.eObjectState.Active)
					.ToList();

				if (friendlyPlayers.Count == 0)
					continue;

				// Check if the post can be refreshed
				// Use the first friendly player found to trigger the refresh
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
			var reports = GetIntelForPlayer(player);

			if (reports.Count == 0)
			{
				player.Out.SendMessage("No friendly scouting posts in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int observerGroupSize = player is BTPlayer btPlayer
				? btPlayer.GetScoutingEffectiveGroupSize()
				: (player.Group?.MemberCount ?? 1);

			// Collect all sightings with their post names into a flat list
			var allSightings = reports
				.SelectMany(r => r.Sightings.Select(s => new { Sighting = s, PostName = r.PostName }))
				.OrderBy(x => x.Sighting.DistanceUnits)
				.ToList();

			player.Out.SendMessage("=== Scouting Report ===", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Detecting enemy groups of {observerGroupSize} or more players", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			// Show player's location relative to nearest friendly post
			var nearestPost = reports
				.Select(r => new { Report = r, Post = GetFriendlyPostsInRegion(player).FirstOrDefault(p => p.PostName == r.PostName) })
				.Where(x => x.Post != null)
				.OrderBy(x => player.GetDistanceTo(x.Post))
				.FirstOrDefault();

			if (nearestPost?.Post != null)
			{
				double distToPost = player.GetDistanceTo(nearestPost.Post);
				ushort headingToPlayer = nearestPost.Post.GetHeading(player);
				headingToPlayer = (ushort)((headingToPlayer + 2048) % 4096); // Invert to get direction from post to player
				string playerDirection = GetCardinalDirection(headingToPlayer);
				string playerDistance = GetRoughDistance(distToPost);
				player.Out.SendMessage($"You are currently {playerDistance} to the {playerDirection} of {nearestPost.Post.PostName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (allSightings.Count == 0)
			{
				player.Out.SendMessage("No threats detected", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				foreach (var item in allSightings)
				{
					var sighting = item.Sighting;
					string message = $"- {sighting.GroupSizeDescription}, {sighting.Distance} to the {sighting.Direction} of {item.PostName}";

					if (!string.IsNullOrEmpty(sighting.Landmark))
					{
						message += $" ({sighting.Landmark})";
					}

					player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}

			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Total: {allSightings.Count} enemy group(s) detected", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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

			// Group all unique enemies by their actual group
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

			// Process grouped enemies - assign each to the closest post
			foreach (var group in groupedEnemies)
			{
				int groupSize = group.Key.MemberCount;

				// Only show groups of equal size or larger than observer's group
				if (groupSize >= observerGroupSize)
				{
					// Use the leader or first member as reference point
					var reference = group.Key.Leader ?? group.Value.First();

					// Find the closest friendly post to this group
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

			// Build the final reports
			foreach (var post in friendlyPosts)
			{
				var postReport = new ScoutingIntelReport
				{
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
				EnemyRealm = enemy.Realm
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
				// Check proximity to keeps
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
		public string PostName { get; set; }
		public eRealm PostRealm { get; set; }
		public List<EnemySighting> Sightings { get; set; }
	}

	/// <summary>
	/// A single enemy group sighting
	/// </summary>
	public class EnemySighting
	{
		public int GroupSize { get; set; }
		public string GroupSizeDescription { get; set; }
		public string Direction { get; set; }
		public string Distance { get; set; }
		public int DistanceUnits { get; set; }
		public string Landmark { get; set; }
		public eRealm EnemyRealm { get; set; }
	}

	#endregion
}
