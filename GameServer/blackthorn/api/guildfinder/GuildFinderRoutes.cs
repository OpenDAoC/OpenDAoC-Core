using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Scripts;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class GuildFinderApi
	{
		internal const string OpenAccess = "Open";
		internal const string PrivateAccess = "Private";

		internal static readonly string[] RvrStyles = { "Small Man", "8v8", "Zerg", "All" };
		internal static readonly string[] Timezones = { "NA", "EU", "Asia" };
		internal static readonly string[] Archetypes = { "Tank", "Support", "Caster", "Stealther", "All" };

		/// <summary>
		/// Every listed guild's members in one query, for <see cref="ToDto"/>. Read on the API thread before the
		/// listing is built on the game loop: a query per guild there, and a scan of every online client for each
		/// leader, held one tick for 108 ms on a full server.
		/// </summary>
		internal static Dictionary<string, List<DbCoreCharacter>> LoadMembers(IReadOnlyCollection<DbGuildFinderListing> listings)
		{
			Dictionary<string, List<DbCoreCharacter>> members = new(StringComparer.OrdinalIgnoreCase);
			List<string> guildIds = listings.Select(l => l.GuildId).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
			foreach (string guildId in guildIds)
				members[guildId] = new List<DbCoreCharacter>();
			if (guildIds.Count == 0)
				return members;

			foreach (DbCoreCharacter character in DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsIn(guildIds)))
				if (character.GuildID != null && members.TryGetValue(character.GuildID, out List<DbCoreCharacter> guildMembers))
					guildMembers.Add(character);
			return members;
		}

		internal static GuildFinderListingDto ToDto(DbGuildFinderListing listing, string accountName,
			IReadOnlyList<DbCoreCharacter> members = null)
		{
			var guild = GuildMgr.GetGuildByGuildID(listing.GuildId);
			members ??= DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsEqualTo(listing.GuildId));
			var pendingApplications = StartDbCache.GetPendingGuildFinderApplications(listing.GuildId);
			// The leader is nearly always one of the members just read; only look further when not.
			var leaderCharacter = members.FirstOrDefault(m => m.ObjectId == listing.LeaderCharacterId)
				?? BTUtils.GetPlayer(listing.LeaderCharacterId);
			var isOwnGuild = leaderCharacter?.AccountName == accountName;
			var hasApplied = pendingApplications.Any(a => a.AccountName == accountName);

			return new GuildFinderListingDto
			{
				id = listing.GuildId,
				name = guild?.Name ?? listing.GuildName,
				leaderName = listing.LeaderName,
				leaderCharacterId = listing.LeaderCharacterId,
				realm = (int)(guild?.Realm ?? (eRealm)0),
				memberCount = members.Count,
				access = listing.Access,
				emblem = guild?.Emblem ?? 0,
				emblemTone = GetEmblemTone((int)(guild?.Realm ?? (eRealm)0)),
				bio = listing.Bio,
				tags = SplitTags(listing.Tags),
				rvrStyle = listing.RvrStyle,
				timezone = listing.Timezone,
				archetype = listing.Archetype,
				activeHoursUtc = ParseActiveHours(listing.ActiveHoursUtc),
				activeDays = ParseActiveDays(listing.ActiveDays),
				createdAt = new DateTimeOffset(listing.CreatedAt, TimeSpan.Zero).ToUnixTimeSeconds(),
				updatedAt = new DateTimeOffset(listing.UpdatedAt, TimeSpan.Zero).ToUnixTimeSeconds(),
				isOwnGuild = isOwnGuild,
				hasApplied = hasApplied,
				pendingApplicants = isOwnGuild
					? pendingApplications.Select(ToApplicantDto).ToList()
					: new List<GuildFinderApplicantDto>()
			};
		}

		internal static GuildFinderApplicantDto ToApplicantDto(DbGuildFinderApplication application)
		{
			var character = BTUtils.GetPlayer(application.CharacterId);
			return new GuildFinderApplicantDto
			{
				id = application.ObjectId,
				characterName = character?.Name ?? application.CharacterName,
				level = character?.Level ?? 1,
				className = character?.Class.ToString() ?? "Unknown",
				note = application.Note ?? string.Empty
			};
		}

		internal static void ApplyLeader(DbGuildFinderListing listing, DbCoreCharacter submitter, string requestedLeaderCharacterId)
		{
			if (!string.IsNullOrWhiteSpace(requestedLeaderCharacterId))
			{
				var requested = BTUtils.GetPlayer(requestedLeaderCharacterId.Trim());
				if (requested != null
					&& string.Equals(requested.AccountName, submitter.AccountName, StringComparison.OrdinalIgnoreCase)
					&& string.Equals(requested.GuildID, listing.GuildId, StringComparison.Ordinal)
					&& requested.GuildRank == 0)
				{
					listing.LeaderCharacterId = requested.ObjectId;
					listing.LeaderName = requested.Name;
					return;
				}
			}

			if (!string.IsNullOrEmpty(listing.LeaderCharacterId))
			{
				var currentLeader = BTUtils.GetPlayer(listing.LeaderCharacterId);
				if (currentLeader != null
					&& string.Equals(currentLeader.GuildID, listing.GuildId, StringComparison.Ordinal)
					&& currentLeader.GuildRank == 0)
				{
					listing.LeaderName = currentLeader.Name;
					return;
				}
			}

			listing.LeaderCharacterId = submitter.ObjectId;
			listing.LeaderName = submitter.Name;
		}

		internal static bool TryGetOwnedGuild(DbCoreCharacter character, out Guild guild)
		{
			guild = null;
			if (character == null || string.IsNullOrEmpty(character.GuildID) || character.GuildRank != 0)
			{
				return false;
			}

			guild = GuildMgr.GetGuildByGuildID(character.GuildID);
			return guild != null;
		}

		internal static bool TryAddCharacterToGuild(DbCoreCharacter character, Guild guild, BTPlayer onlinePlayer)
		{
			if (character == null || guild == null)
			{
				return false;
			}

			if (!string.IsNullOrEmpty(character.GuildID))
			{
				return false;
			}

			if (character.Realm != (int)guild.Realm)
			{
				return false;
			}

			if (onlinePlayer != null && onlinePlayer.InternalID == character.ObjectId)
			{
				return guild.AddPlayer(onlinePlayer);
			}

			character.GuildID = guild.GuildID;
			character.GuildRank = (ushort)(guild.IsStartingGuild ? 8 : 9);
			GameServer.Database.SaveObject(character);
			GuildMgr.AddCharacterToGuildMemberViews(guild, character);
			GuildWindowApi.TrackNewMember(guild, character);
			return true;
		}

		internal static List<string> SplitTags(string tags)
		{
			return (tags ?? string.Empty)
				.Split(',', StringSplitOptions.RemoveEmptyEntries)
				.Select(t => t.Trim())
				.Where(t => t.Length > 0)
				.Take(6)
				.ToList();
		}

		internal static string NormalizeTags(IEnumerable<string> tags)
		{
			return string.Join(", ", (tags ?? Enumerable.Empty<string>())
				.Select(t => (t ?? string.Empty).Trim())
				.Where(t => t.Length > 0)
				.Take(6));
		}

		internal static readonly string[] ActiveDayNames = { "Weekdays", "Weekends" };

		/// <summary>Stored form of the active hours: distinct UTC hours 0-23, ascending, comma separated.</summary>
		internal static string NormalizeActiveHours(IEnumerable<int> hours)
		{
			return string.Join(",", (hours ?? Enumerable.Empty<int>())
				.Where(h => h >= 0 && h <= 23)
				.Distinct()
				.OrderBy(h => h));
		}

		internal static List<int> ParseActiveHours(string stored)
		{
			return (stored ?? string.Empty)
				.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
				.Select(part => int.TryParse(part, out int hour) ? hour : -1)
				.Where(h => h >= 0 && h <= 23)
				.Distinct()
				.OrderBy(h => h)
				.ToList();
		}

		internal static string NormalizeActiveDays(IEnumerable<string> days)
		{
			return string.Join(",", ActiveDayNames.Where(name =>
				(days ?? Enumerable.Empty<string>()).Any(d => string.Equals(d?.Trim(), name, StringComparison.OrdinalIgnoreCase))));
		}

		internal static List<string> ParseActiveDays(string stored)
		{
			return ActiveDayNames.Where(name =>
				(stored ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
					.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
		}

		internal static string NormalizeAccess(string access)
		{
			return string.Equals(access, PrivateAccess, StringComparison.OrdinalIgnoreCase)
				? PrivateAccess
				: OpenAccess;
		}

		internal static string NormalizeRvrStyle(string rvrStyle)
		{
			return RvrStyles.FirstOrDefault(style => string.Equals(style, rvrStyle, StringComparison.OrdinalIgnoreCase))
				?? "All";
		}

		internal static string NormalizeTimezone(string timezone)
		{
			return Timezones.FirstOrDefault(tz => string.Equals(tz, timezone, StringComparison.OrdinalIgnoreCase))
				?? "NA";
		}

		internal static string NormalizeArchetype(string archetype)
		{
			return Archetypes.FirstOrDefault(a => string.Equals(a, archetype, StringComparison.OrdinalIgnoreCase))
				?? "All";
		}

		internal static async Task<T> ReadDto<T>(HttpContext c)
		{
			using var reader = new StreamReader(c.Request.Body);
			var body = await reader.ReadToEndAsync();
			return JsonConvert.DeserializeObject<T>(body);
		}

		private static string GetEmblemTone(int realm)
		{
			return realm switch
			{
				2 => "Midgard",
				3 => "Hibernia",
				_ => "Albion"
			};
		}
	}

	[APIRoute(APIMethod.GET, "/guild-finder/listings", "Get guild finder listings")]
	public class GetGuildFinderListings : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted) return;

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			List<DbGuildFinderListing> rows = StartDbCache.GetGuildFinderListings();
			Dictionary<string, List<DbCoreCharacter>> members = GuildFinderApi.LoadMembers(rows);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, rows, members, completionSource) = state;
				var listings = rows
					.Select(l => GuildFinderApi.ToDto(l, accountName, members.GetValueOrDefault(l.GuildId ?? string.Empty)))
					.OrderBy(l => l.name)
					.ToList();

				completionSource.SetResult(new
				{
					success = true,
					guilds = listings,
					count = listings.Count
				});
			}, (AccountName, rows, members, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.POST, "/guild-finder/register", "Register or update a guild finder listing")]
	public class RegisterGuildFinderListing : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			var dto = await GuildFinderApi.ReadDto<RegisterGuildFinderListingDto>(c);
			if (dto == null || string.IsNullOrWhiteSpace(dto.characterId) || string.IsNullOrWhiteSpace(dto.bio))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (player, accountName, dto, completionSource) = state;
				var character = BTUtils.GetPlayer(dto.characterId);
				if (character == null || character.AccountName != accountName)
				{
					completionSource.SetResult(new { success = false, error = "Character not found" });
					return;
				}

				if (!GuildFinderApi.TryGetOwnedGuild(character, out var guild))
				{
					completionSource.SetResult(new { success = false, error = "Only guild leaders can add their guild" });
					return;
				}

				var listing = StartDbCache.GetGuildFinderListing(guild.GuildID);
				var now = DateTime.UtcNow;
				if (listing == null)
				{
					listing = new DbGuildFinderListing
					{
						GuildId = guild.GuildID,
						GuildName = guild.Name,
						CreatedAt = now,
						AllowAdd = true
					};
				}

				listing.GuildName = guild.Name;
				GuildFinderApi.ApplyLeader(listing, character, dto.leaderCharacterId);
				listing.Bio = dto.bio.Trim();
				listing.Access = GuildFinderApi.NormalizeAccess(dto.access);
				listing.Tags = GuildFinderApi.NormalizeTags(dto.tags);
				listing.RvrStyle = GuildFinderApi.NormalizeRvrStyle(dto.rvrStyle);
				listing.Timezone = GuildFinderApi.NormalizeTimezone(dto.timezone);
				listing.Archetype = GuildFinderApi.NormalizeArchetype(dto.archetype);
				// Older launchers do not send these; leave what is saved alone for them.
				if (dto.activeHoursUtc != null)
					listing.ActiveHoursUtc = GuildFinderApi.NormalizeActiveHours(dto.activeHoursUtc);
				if (dto.activeDays != null)
					listing.ActiveDays = GuildFinderApi.NormalizeActiveDays(dto.activeDays);
				listing.UpdatedAt = now;
				if (!GuildFinderListingPersistence.Save(listing))
				{
					completionSource.SetResult(new { success = false, error = "Could not save the guild listing" });
					return;
				}
				StartDbCache.AddOrUpdateGuildFinderListing(listing);

				completionSource.SetResult(new
				{
					success = true,
					guild = GuildFinderApi.ToDto(listing, accountName)
				});
			}, (Player, AccountName, dto, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.POST, "/guild-finder/remove", "Remove a guild finder listing")]
	public class RemoveGuildFinderListing : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			var dto = await GuildFinderApi.ReadDto<GuildFinderRemoveListingDto>(c);
			if (dto == null || string.IsNullOrWhiteSpace(dto.guildId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var leader = listing == null ? null : BTUtils.GetPlayer(listing.LeaderCharacterId);
				if (listing == null || leader?.AccountName != accountName)
				{
					completionSource.SetResult(new { success = false, error = "You are not the leader of this guild listing" });
					return;
				}

				var applications = DOLDB<DbGuildFinderApplication>.SelectObjects(DB.Column("GuildId").IsEqualTo(listing.GuildId));
				if (applications.Count > 0)
				{
					GameServer.Database.DeleteObject(applications);
				}

				GameServer.Database.DeleteObject(listing);
				StartDbCache.RemoveGuildFinderApplicationsForGuild(listing.GuildId);
				StartDbCache.RemoveGuildFinderListing(listing.GuildId);

				completionSource.SetResult(new { success = true });
			}, (AccountName, dto, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.POST, "/guild-finder/join", "Join an open guild finder guild")]
	public class JoinGuildFinderGuild : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			var dto = await GuildFinderApi.ReadDto<GuildFinderGuildActionDto>(c);
			if (dto == null || string.IsNullOrWhiteSpace(dto.guildId) || string.IsNullOrWhiteSpace(dto.characterId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (player, accountName, dto, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var guild = GuildMgr.GetGuildByGuildID(dto.guildId);
				var character = BTUtils.GetPlayer(dto.characterId);
				if (listing == null || guild == null || listing.Access != GuildFinderApi.OpenAccess)
				{
					completionSource.SetResult(new { success = false, error = "Guild is not open to all" });
					return;
				}

				if (character == null || character.AccountName != accountName)
				{
					completionSource.SetResult(new { success = false, error = "Character not found" });
					return;
				}

				if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, player))
				{
					completionSource.SetResult(new { success = false, error = "Character cannot join this guild" });
					return;
				}

				completionSource.SetResult(new { success = true, guildId = guild.GuildID });
			}, (Player, AccountName, dto, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.POST, "/guild-finder/apply", "Apply to a private guild finder guild")]
	public class ApplyToGuildFinderGuild : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			var dto = await GuildFinderApi.ReadDto<GuildFinderGuildActionDto>(c);
			if (dto == null || string.IsNullOrWhiteSpace(dto.guildId) || string.IsNullOrWhiteSpace(dto.characterId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var character = BTUtils.GetPlayer(dto.characterId);
				if (listing == null || listing.Access != GuildFinderApi.PrivateAccess)
				{
					completionSource.SetResult(new { success = false, error = "Guild is not private" });
					return;
				}

				if (character == null || character.AccountName != accountName || !string.IsNullOrEmpty(character.GuildID))
				{
					completionSource.SetResult(new { success = false, error = "Character cannot apply" });
					return;
				}

				var existing = StartDbCache.GetPendingGuildFinderApplication(dto.guildId, dto.characterId);
				if (existing != null)
				{
					completionSource.SetResult(new { success = true, applicationId = existing.ObjectId });
					return;
				}

				var application = new DbGuildFinderApplication
				{
					GuildId = dto.guildId,
					CharacterId = character.ObjectId,
					CharacterName = character.Name,
					AccountName = accountName,
					Note = dto.note ?? string.Empty,
					CreatedAt = DateTime.UtcNow
				};
				GameServer.Database.AddObject(application);
				StartDbCache.AddOrUpdateGuildFinderApplication(application);
				GuildApplicationNotificationService.NotifyGuildOfApplication(listing, application);

				completionSource.SetResult(new { success = true, applicationId = application.ObjectId });
			}, (AccountName, dto, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	[APIRoute(APIMethod.POST, "/guild-finder/manage-application", "Accept or decline a guild finder application")]
	public class ManageGuildFinderApplication : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			var dto = await GuildFinderApi.ReadDto<ManageGuildFinderApplicationDto>(c);
			if (dto == null || string.IsNullOrWhiteSpace(dto.guildId) || string.IsNullOrWhiteSpace(dto.applicationId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (player, accountName, dto, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var leader = listing == null ? null : BTUtils.GetPlayer(listing.LeaderCharacterId);
				if (listing == null || leader?.AccountName != accountName)
				{
					completionSource.SetResult(new { success = false, error = "You are not the leader of this guild listing" });
					return;
				}

				var application = StartDbCache.GetGuildFinderApplication(dto.applicationId);
				var guild = GuildMgr.GetGuildByGuildID(dto.guildId);
				var character = application == null ? null : BTUtils.GetPlayer(application.CharacterId);
				if (application == null || guild == null || character == null || !application.IsPending)
				{
					completionSource.SetResult(new { success = false, error = "Application not found" });
					return;
				}

				if (dto.accepted)
				{
					if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, player))
					{
						completionSource.SetResult(new { success = false, error = "Character cannot join this guild" });
						return;
					}

					application.AcceptedAt = DateTime.UtcNow;
				}
				else
				{
					application.DeclinedAt = DateTime.UtcNow;
				}

				GameServer.Database.SaveObject(application);
				StartDbCache.AddOrUpdateGuildFinderApplication(application);
				completionSource.SetResult(new { success = true });
			}, (Player, AccountName, dto, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
			taskCompletionSource.SetResult();
		}
	}

	public class GuildFinderListingDto
	{
		public string id { get; set; }
		public string name { get; set; }
		public string leaderName { get; set; }
		public string leaderCharacterId { get; set; }
		public int realm { get; set; }
		public int memberCount { get; set; }
		public string access { get; set; }
		public int emblem { get; set; }
		public string emblemTone { get; set; }
		public string bio { get; set; }
		public List<string> tags { get; set; }
		public string rvrStyle { get; set; }
		public string timezone { get; set; }
		public string archetype { get; set; }
		public List<int> activeHoursUtc { get; set; }
		public List<string> activeDays { get; set; }
		public long createdAt { get; set; }
		public long updatedAt { get; set; }
		public bool isOwnGuild { get; set; }
		public bool hasApplied { get; set; }
		public List<GuildFinderApplicantDto> pendingApplicants { get; set; }
	}

	public class GuildFinderApplicantDto
	{
		public string id { get; set; }
		public string characterName { get; set; }
		public int level { get; set; }
		public string className { get; set; }
		public string note { get; set; }
	}

	public class RegisterGuildFinderListingDto
	{
		public string characterId { get; set; }
		public string leaderCharacterId { get; set; }
		public string access { get; set; }
		public string bio { get; set; }
		public List<string> tags { get; set; }
		public string rvrStyle { get; set; }
		public string timezone { get; set; }
		public string archetype { get; set; }
		/// <summary>UTC hours of the day (0-23) the guild is active. Null leaves the saved value alone.</summary>
		public List<int> activeHoursUtc { get; set; }
		/// <summary>Weekdays and/or Weekends. Null leaves the saved value alone.</summary>
		public List<string> activeDays { get; set; }
	}

	public class GuildFinderRemoveListingDto
	{
		public string guildId { get; set; }
	}

	public class GuildFinderGuildActionDto
	{
		public string guildId { get; set; }
		public string characterId { get; set; }
		public string note { get; set; }
	}

	public class ManageGuildFinderApplicationDto
	{
		public string guildId { get; set; }
		public string applicationId { get; set; }
		public bool accepted { get; set; }
	}

}
