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
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class GuildFinderApi
	{
		internal const string OpenAccess = "Open";
		internal const string PrivateAccess = "Private";

		internal static GuildFinderListingDto ToDto(DbGuildFinderListing listing, string accountName)
		{
			var guild = GuildMgr.GetGuildByGuildID(listing.GuildId);
			var members = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsEqualTo(listing.GuildId));
			var pendingApplications = StartDbCache.GetPendingGuildFinderApplications(listing.GuildId);
			var leaderCharacter = DOLDB<DbCoreCharacter>.FindObjectByKey(listing.LeaderCharacterId);
			var isOwnGuild = leaderCharacter?.AccountName == accountName;
			var hasApplied = pendingApplications.Any(a => a.AccountName == accountName);

			return new GuildFinderListingDto
			{
				id = listing.GuildId,
				name = guild?.Name ?? listing.GuildName,
				leaderName = listing.LeaderName,
				realm = (int)(guild?.Realm ?? (eRealm)0),
				memberCount = members.Count,
				access = listing.Access,
				emblem = guild?.Emblem ?? 0,
				emblemTone = GetEmblemTone((int)(guild?.Realm ?? (eRealm)0)),
				bio = listing.Bio,
				tags = SplitTags(listing.Tags),
				isOwnGuild = isOwnGuild,
				hasApplied = hasApplied,
				pendingApplicants = isOwnGuild
					? pendingApplications.Select(ToApplicantDto).ToList()
					: new List<GuildFinderApplicantDto>()
			};
		}

		internal static GuildFinderApplicantDto ToApplicantDto(DbGuildFinderApplication application)
		{
			var character = DOLDB<DbCoreCharacter>.FindObjectByKey(application.CharacterId);
			return new GuildFinderApplicantDto
			{
				id = application.ObjectId,
				characterName = character?.Name ?? application.CharacterName,
				level = character?.Level ?? 1,
				className = character?.Class.ToString() ?? "Unknown",
				note = application.Note ?? string.Empty
			};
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

		internal static string NormalizeAccess(string access)
		{
			return string.Equals(access, PrivateAccess, StringComparison.OrdinalIgnoreCase)
				? PrivateAccess
				: OpenAccess;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, taskCompletionSource) = state;
				var listings = StartDbCache.GetGuildFinderListings()
					.Select(l => GuildFinderApi.ToDto(l, accountName))
					.OrderBy(l => l.name)
					.ToList();

				await context.Response.WriteAsJsonAsync(new
				{
					success = true,
					guilds = listings,
					count = listings.Count
				});

				taskCompletionSource.SetResult();
			}, (context: c, AccountName, taskCompletionSource));

			await taskCompletionSource.Task;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, player, accountName, dto, taskCompletionSource) = state;
				var character = DOLDB<DbCoreCharacter>.FindObjectByKey(dto.characterId);
				if (character == null || character.AccountName != accountName)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Character not found" });
					taskCompletionSource.SetResult();
					return;
				}

				if (!GuildFinderApi.TryGetOwnedGuild(character, out var guild))
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Only guild leaders can add their guild" });
					taskCompletionSource.SetResult();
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
						CreatedAt = now
					};
				}

				listing.GuildName = guild.Name;
				listing.LeaderCharacterId = character.ObjectId;
				listing.LeaderName = character.Name;
				listing.Bio = dto.bio.Trim();
				listing.Access = GuildFinderApi.NormalizeAccess(dto.access);
				listing.Tags = GuildFinderApi.NormalizeTags(dto.tags);
				listing.UpdatedAt = now;
				if (string.IsNullOrEmpty(listing.ObjectId))
				{
					GameServer.Database.AddObject(listing);
				}
				else
				{
					GameServer.Database.SaveObject(listing);
				}
				StartDbCache.AddOrUpdateGuildFinderListing(listing);

				await context.Response.WriteAsJsonAsync(new
				{
					success = true,
					guild = GuildFinderApi.ToDto(listing, accountName)
				});
				taskCompletionSource.SetResult();
			}, (context: c, Player, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var leader = listing == null ? null : DOLDB<DbCoreCharacter>.FindObjectByKey(listing.LeaderCharacterId);
				if (listing == null || leader?.AccountName != accountName)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "You are not the leader of this guild listing" });
					taskCompletionSource.SetResult();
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

				await context.Response.WriteAsJsonAsync(new { success = true });
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, player, accountName, dto, taskCompletionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var guild = GuildMgr.GetGuildByGuildID(dto.guildId);
				var character = DOLDB<DbCoreCharacter>.FindObjectByKey(dto.characterId);
				if (listing == null || guild == null || listing.Access != GuildFinderApi.OpenAccess)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Guild is not open to all" });
					taskCompletionSource.SetResult();
					return;
				}

				if (character == null || character.AccountName != accountName)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Character not found" });
					taskCompletionSource.SetResult();
					return;
				}

				if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, player))
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Character cannot join this guild" });
					taskCompletionSource.SetResult();
					return;
				}

				await context.Response.WriteAsJsonAsync(new { success = true, guildId = guild.GuildID });
				taskCompletionSource.SetResult();
			}, (context: c, Player, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var character = DOLDB<DbCoreCharacter>.FindObjectByKey(dto.characterId);
				if (listing == null || listing.Access != GuildFinderApi.PrivateAccess)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Guild is not private" });
					taskCompletionSource.SetResult();
					return;
				}

				if (character == null || character.AccountName != accountName || !string.IsNullOrEmpty(character.GuildID))
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Character cannot apply" });
					taskCompletionSource.SetResult();
					return;
				}

				var existing = StartDbCache.GetPendingGuildFinderApplication(dto.guildId, dto.characterId);
				if (existing != null)
				{
					await context.Response.WriteAsJsonAsync(new { success = true, applicationId = existing.ObjectId });
					taskCompletionSource.SetResult();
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

				await context.Response.WriteAsJsonAsync(new { success = true, applicationId = application.ObjectId });
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, player, accountName, dto, taskCompletionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(dto.guildId);
				var leader = listing == null ? null : DOLDB<DbCoreCharacter>.FindObjectByKey(listing.LeaderCharacterId);
				if (listing == null || leader?.AccountName != accountName)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "You are not the leader of this guild listing" });
					taskCompletionSource.SetResult();
					return;
				}

				var application = StartDbCache.GetGuildFinderApplication(dto.applicationId);
				var guild = GuildMgr.GetGuildByGuildID(dto.guildId);
				var character = application == null ? null : DOLDB<DbCoreCharacter>.FindObjectByKey(application.CharacterId);
				if (application == null || guild == null || character == null || !application.IsPending)
				{
					await context.Response.WriteAsJsonAsync(new { success = false, error = "Application not found" });
					taskCompletionSource.SetResult();
					return;
				}

				if (dto.accepted)
				{
					if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, player))
					{
						await context.Response.WriteAsJsonAsync(new { success = false, error = "Character cannot join this guild" });
						taskCompletionSource.SetResult();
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
				await context.Response.WriteAsJsonAsync(new { success = true });
				taskCompletionSource.SetResult();
			}, (context: c, Player, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class GuildFinderListingDto
	{
		public string id { get; set; }
		public string name { get; set; }
		public string leaderName { get; set; }
		public int realm { get; set; }
		public int memberCount { get; set; }
		public string access { get; set; }
		public int emblem { get; set; }
		public string emblemTone { get; set; }
		public string bio { get; set; }
		public List<string> tags { get; set; }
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
		public string access { get; set; }
		public string bio { get; set; }
		public List<string> tags { get; set; }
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
