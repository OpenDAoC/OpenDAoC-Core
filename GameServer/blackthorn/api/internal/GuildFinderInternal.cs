using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	internal static class GuildFinderInternalApi
	{
		internal static string GetAccount(dynamic request)
			=> (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim().ToLowerInvariant();

		internal static string GetRawString(dynamic request, string key)
		{
			var value = InternalCommunityTicketsRouteHandler.GetValue(request, key);
			return value as string;
		}

		internal static bool GetBool(dynamic request, string key)
		{
			var value = InternalCommunityTicketsRouteHandler.GetValue(request, key);
			if (value == null) return false;
			return bool.TryParse(value.ToString(), out bool parsed) && parsed;
		}

		internal static int GetInt(dynamic request, string key)
		{
			var value = InternalCommunityTicketsRouteHandler.GetValue(request, key);
			if (value == null) return 0;
			return int.TryParse(value.ToString(), out int parsed) ? parsed : 0;
		}

		internal static List<string> GetStringList(dynamic request, string key)
		{
			var value = InternalCommunityTicketsRouteHandler.GetValue(request, key);
			if (value is IEnumerable<object> items)
			{
				return items.Select(i => i?.ToString() ?? string.Empty).ToList();
			}
			return new List<string>();
		}

		internal static BTPlayer GetOnlinePlayerByCharacterId(string characterId)
		{
			if (string.IsNullOrEmpty(characterId)) return null;

			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				if (player is BTPlayer btPlayer && btPlayer.InternalID == characterId)
				{
					return btPlayer;
				}
			}

			return null;
		}

		internal static bool IsValidGuildName(string name) => GuildMgr.IsValidGuildName(name);

		internal static bool TryAssignGuildLeader(DbCoreCharacter character, Guild guild, BTPlayer onlinePlayer)
		{
			if (onlinePlayer != null && onlinePlayer.InternalID == character.ObjectId)
			{
				return guild.AddPlayer(onlinePlayer, guild.GetRankByID(0));
			}

			character.GuildID = guild.GuildID;
			character.GuildRank = 0;
			GameServer.Database.SaveObject(character);
			GuildMgr.AddCharacterToGuildMemberViews(guild, character);
			GuildWindowApi.TrackNewMember(guild, character);
			return true;
		}

		internal static eRealm? GetEmblemLogoRealm(int logoId)
		{
			if (logoId >= 1 && logoId <= 40) return eRealm.Albion;
			if (logoId >= 41 && logoId <= 80) return eRealm.Midgard;
			if (logoId >= 81 && logoId <= 120) return eRealm.Hibernia;
			if (logoId == 121) return eRealm.Albion;
			if (logoId == 122) return eRealm.Hibernia;
			if (logoId == 123) return eRealm.Midgard;
			if (logoId >= 124 && logoId <= 148) return eRealm.Albion;
			if (logoId >= 149 && logoId <= 173) return eRealm.Hibernia;
			if (logoId >= 174 && logoId <= 198) return eRealm.Midgard;
			if (logoId >= 199 && logoId <= 217) return eRealm.Albion;
			if (logoId >= 218 && logoId <= 236) return eRealm.Midgard;
			if (logoId >= 237 && logoId <= 255) return eRealm.Hibernia;
			return null;
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/listings", "List guild finder listings (website)")]
	public class InternalGuildFinderListingsRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			List<DbGuildFinderListing> rows = StartDbCache.GetGuildFinderListings();
			Dictionary<string, List<DbCoreCharacter>> members = GuildFinderApi.LoadMembers(rows);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, rows, members, completionSource) = state;
				var listings = rows
					.Select(l => GuildFinderApi.ToDto(l, account, members.GetValueOrDefault(l.GuildId ?? string.Empty)))
					.OrderBy(l => l.name)
					.ToList();

				completionSource.SetResult(new { success = true, guilds = listings, count = listings.Count });
			}, (account, rows, members, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/create-guild", "Found a new guild (website)")]
	public class InternalGuildFinderCreateGuildRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string characterId = GuildFinderInternalApi.GetRawString(request, "characterId")?.Trim();
			string guildName = GuildFinderInternalApi.GetRawString(request, "guildName")?.Trim();

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(characterId) || string.IsNullOrWhiteSpace(guildName))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			if (!GuildFinderInternalApi.IsValidGuildName(guildName))
			{
				await c.Response.WriteAsJsonAsync(new
				{
					success = false,
					error = "Guild names may only contain letters and spaces, up to 30 characters."
				});
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, characterId, guildName, completionSource) = state;
				var character = BTUtils.GetPlayer(characterId);
				if (character == null || !string.Equals(character.AccountName, account, StringComparison.OrdinalIgnoreCase))
				{
					completionSource.SetResult(new { success = false, error = "Character not found" });
					return;
				}

				if (!string.IsNullOrEmpty(character.GuildID))
				{
					completionSource.SetResult(new { success = false, error = "This character is already in a guild" });
					return;
				}

				if (GuildMgr.DoesGuildExist(guildName) || !GuildNameBindingService.IsAllowed(guildName, character.AccountName))
				{
					completionSource.SetResult(new { success = false, error = "A guild with that name already exists" });
					return;
				}

				var onlinePlayer = GuildFinderInternalApi.GetOnlinePlayerByCharacterId(characterId);

				long cost = GuildMgr.GuildFormCost;
				long currentMoney = onlinePlayer != null
					? onlinePlayer.GetCurrentMoney()
					: Money.GetMoney(character.Mithril, character.Platinum, character.Gold, character.Silver, character.Copper);
				if (currentMoney < cost)
				{
					completionSource.SetResult(new
					{
						success = false,
						error = $"You need {GuildMgr.GUILD_FORM_COST_GOLD} gold on this character to found a guild"
					});
					return;
				}

				var guild = GuildMgr.CreateGuild((eRealm)character.Realm, guildName, null, character.AccountName);
				if (guild == null)
				{
					completionSource.SetResult(new { success = false, error = "Could not create the guild" });
					return;
				}

				if (onlinePlayer != null)
				{
					onlinePlayer.RemoveMoney(EMoneySink.GuildCreation, guild, cost);
					onlinePlayer.SaveIntoDatabase();
				}
				else
				{
					long remainingMoney = currentMoney - cost;
					character.Mithril = Money.GetMithril(remainingMoney);
					character.Platinum = Money.GetPlatinum(remainingMoney);
					character.Gold = Money.GetGold(remainingMoney);
					character.Silver = Money.GetSilver(remainingMoney);
					character.Copper = Money.GetCopper(remainingMoney);
					GameServer.Database.SaveObject(character);
					MoneyAuditService.RecordOffline(character, "out", "GuildCreation", cost, currentMoney, remainingMoney, guild);
				}

				GuildFinderInternalApi.TryAssignGuildLeader(character, guild, onlinePlayer);

				onlinePlayer?.Out.SendMessage(
					$"You have successfully created the guild {guild.Name}!",
					eChatType.CT_Guild,
					eChatLoc.CL_SystemWindow);

				completionSource.SetResult(new
				{
					success = true,
					guildId = guild.GuildID,
					guildName = guild.Name,
					characterId = character.ObjectId
				});
			}, (account, characterId, guildName, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/leader-characters", "List an account's guild-leader characters (website)")]
	public class InternalGuildFinderLeaderCharactersRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			if (string.IsNullOrWhiteSpace(account))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Account is required" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, completionSource) = state;
				var characters = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(account))
					.Where(character => character.GuildRank == 0 && !string.IsNullOrEmpty(character.GuildID))
					.Select(character =>
					{
						var guild = GuildMgr.GetGuildByGuildID(character.GuildID);
						var existingListing = StartDbCache.GetGuildFinderListing(character.GuildID);
						return new
						{
							characterId = character.ObjectId,
							characterName = character.Name,
							realm = character.Realm,
							guildId = character.GuildID,
							guildName = guild?.Name ?? character.GuildID,
							emblem = guild?.Emblem ?? 0,
							hasListing = existingListing != null,
							isListedLeader = existingListing != null && string.Equals(existingListing.LeaderCharacterId, character.ObjectId, StringComparison.Ordinal)
						};
					})
					.Cast<object>()
					.ToList();

				completionSource.SetResult(new { success = true, characters });
			}, (account, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/register", "Create or update a guild finder listing (website)")]
	public class InternalGuildFinderRegisterRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string characterId = GuildFinderInternalApi.GetRawString(request, "characterId")?.Trim();
			string leaderCharacterId = GuildFinderInternalApi.GetRawString(request, "leaderCharacterId")?.Trim();
			string bio = GuildFinderInternalApi.GetRawString(request, "bio")?.Trim();
			string access = GuildFinderInternalApi.GetRawString(request, "access");
			List<string> tags = GuildFinderInternalApi.GetStringList(request, "tags");
			string rvrStyle = GuildFinderInternalApi.GetRawString(request, "rvrStyle");
			string timezone = GuildFinderInternalApi.GetRawString(request, "timezone");
			string archetype = GuildFinderInternalApi.GetRawString(request, "archetype");

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(characterId) || string.IsNullOrWhiteSpace(bio))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, characterId, leaderCharacterId, bio, access, tags, rvrStyle, timezone, archetype, completionSource) = state;
				var character = BTUtils.GetPlayer(characterId);
				if (character == null || !string.Equals(character.AccountName, account, StringComparison.OrdinalIgnoreCase))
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
						CreatedAt = now
					};
				}

				listing.GuildName = guild.Name;
				GuildFinderApi.ApplyLeader(listing, character, leaderCharacterId);
				listing.Bio = bio.Length > 255 ? bio.Substring(0, 255) : bio;
				listing.Access = GuildFinderApi.NormalizeAccess(access);
				listing.Tags = GuildFinderApi.NormalizeTags(tags);
				listing.RvrStyle = GuildFinderApi.NormalizeRvrStyle(rvrStyle);
				listing.Timezone = GuildFinderApi.NormalizeTimezone(timezone);
				listing.Archetype = GuildFinderApi.NormalizeArchetype(archetype);
				listing.UpdatedAt = now;
				if (!GuildFinderListingPersistence.Save(listing))
				{
					completionSource.SetResult(new { success = false, error = "Could not save the guild listing" });
					return;
				}
				StartDbCache.AddOrUpdateGuildFinderListing(listing);

				completionSource.SetResult(new { success = true, guild = GuildFinderApi.ToDto(listing, account) });
			}, (account, characterId, leaderCharacterId, bio, access, tags, rvrStyle, timezone, archetype, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/set-emblem", "Set a guild's emblem (website)")]
	public class InternalGuildFinderSetEmblemRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string characterId = GuildFinderInternalApi.GetRawString(request, "characterId")?.Trim();
			int emblem = GuildFinderInternalApi.GetInt(request, "emblem");

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(characterId) || emblem <= 0)
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, characterId, emblem, completionSource) = state;
				var character = BTUtils.GetPlayer(characterId);
				if (character == null || !string.Equals(character.AccountName, account, StringComparison.OrdinalIgnoreCase))
				{
					completionSource.SetResult(new { success = false, error = "Character not found" });
					return;
				}

				if (!GuildFinderApi.TryGetOwnedGuild(character, out var guild))
				{
					completionSource.SetResult(new { success = false, error = "Only guild leaders can change their guild's emblem" });
					return;
				}

				int logoId = (emblem & 0x1fe00) >> 9;
				var logoRealm = GuildFinderInternalApi.GetEmblemLogoRealm(logoId);
				if (logoRealm == null || logoRealm != guild.Realm)
				{
					completionSource.SetResult(new { success = false, error = "That emblem is not available for your guild's realm" });
					return;
				}

				bool changingExistingEmblem = guild.Emblem != 0;
				if (changingExistingEmblem)
				{
					var onlinePlayer = GuildFinderInternalApi.GetOnlinePlayerByCharacterId(characterId);
					long cost = GuildMgr.COST_RE_EMBLEM;
					long currentMoney = onlinePlayer != null
						? onlinePlayer.GetCurrentMoney()
						: Money.GetMoney(character.Mithril, character.Platinum, character.Gold, character.Silver, character.Copper);
					if (currentMoney < cost)
					{
						completionSource.SetResult(new
						{
							success = false,
							error = $"You need {Money.GetString(cost)} on this character to change your guild's emblem"
						});
						return;
					}

					if (onlinePlayer != null)
					{
						onlinePlayer.RemoveMoney(EMoneySink.GuildEmblem, guild, cost);
						onlinePlayer.SaveIntoDatabase();
					}
					else
					{
						long remainingMoney = currentMoney - cost;
						character.Mithril = Money.GetMithril(remainingMoney);
						character.Platinum = Money.GetPlatinum(remainingMoney);
						character.Gold = Money.GetGold(remainingMoney);
						character.Silver = Money.GetSilver(remainingMoney);
						character.Copper = Money.GetCopper(remainingMoney);
						GameServer.Database.SaveObject(character);
						MoneyAuditService.RecordOffline(character, "out", "GuildEmblem", cost, currentMoney, remainingMoney, guild);
					}
				}

				guild.Emblem = emblem;
				guild.SaveIntoDatabase();

				var listing = StartDbCache.GetGuildFinderListing(guild.GuildID);
				completionSource.SetResult(new
				{
					success = true,
					emblem = guild.Emblem,
					guild = listing != null ? GuildFinderApi.ToDto(listing, account) : null
				});
			}, (account, characterId, emblem, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/remove", "Remove a guild finder listing (website)")]
	public class InternalGuildFinderRemoveRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string guildId = GuildFinderInternalApi.GetRawString(request, "guildId")?.Trim();

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(guildId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, guildId, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(guildId);
				var leader = listing == null ? null : BTUtils.GetPlayer(listing.LeaderCharacterId);
				if (listing == null || !string.Equals(leader?.AccountName, account, StringComparison.OrdinalIgnoreCase))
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
			}, (account, guildId, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/join", "Join an open guild finder guild (website)")]
	public class InternalGuildFinderJoinRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string guildId = GuildFinderInternalApi.GetRawString(request, "guildId")?.Trim();
			string characterId = GuildFinderInternalApi.GetRawString(request, "characterId")?.Trim();

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(guildId) || string.IsNullOrWhiteSpace(characterId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, guildId, characterId, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(guildId);
				var guild = GuildMgr.GetGuildByGuildID(guildId);
				var character = BTUtils.GetPlayer(characterId);
				if (listing == null || guild == null || listing.Access != GuildFinderApi.OpenAccess)
				{
					completionSource.SetResult(new { success = false, error = "Guild is not open to all" });
					return;
				}

				if (character == null || !string.Equals(character.AccountName, account, StringComparison.OrdinalIgnoreCase))
				{
					completionSource.SetResult(new { success = false, error = "Character not found" });
					return;
				}

				var onlinePlayer = GuildFinderInternalApi.GetOnlinePlayerByCharacterId(characterId);
				if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, onlinePlayer))
				{
					completionSource.SetResult(new { success = false, error = "Character cannot join this guild" });
					return;
				}

				completionSource.SetResult(new { success = true, guildId = guild.GuildID });
			}, (account, guildId, characterId, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/apply", "Apply to a private guild finder guild (website)")]
	public class InternalGuildFinderApplyRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string guildId = GuildFinderInternalApi.GetRawString(request, "guildId")?.Trim();
			string characterId = GuildFinderInternalApi.GetRawString(request, "characterId")?.Trim();
			string note = GuildFinderInternalApi.GetRawString(request, "note")?.Trim() ?? string.Empty;
			if (note.Length > 240) note = note.Substring(0, 240);

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(guildId) || string.IsNullOrWhiteSpace(characterId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, guildId, characterId, note, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(guildId);
				var character = BTUtils.GetPlayer(characterId);
				if (listing == null || listing.Access != GuildFinderApi.PrivateAccess)
				{
					completionSource.SetResult(new { success = false, error = "Guild is not private" });
					return;
				}

				if (character == null || !string.Equals(character.AccountName, account, StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(character.GuildID))
				{
					completionSource.SetResult(new { success = false, error = "Character cannot apply" });
					return;
				}

				var existing = StartDbCache.GetPendingGuildFinderApplication(guildId, characterId);
				if (existing != null)
				{
					completionSource.SetResult(new { success = true, applicationId = existing.ObjectId });
					return;
				}

				var application = new DbGuildFinderApplication
				{
					GuildId = guildId,
					CharacterId = character.ObjectId,
					CharacterName = character.Name,
					AccountName = account,
					Note = note,
					CreatedAt = DateTime.UtcNow
				};
				GameServer.Database.AddObject(application);
				StartDbCache.AddOrUpdateGuildFinderApplication(application);
				GuildApplicationNotificationService.NotifyGuildOfApplication(listing, application);

				completionSource.SetResult(new { success = true, applicationId = application.ObjectId });
			}, (account, guildId, characterId, note, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}

	[APIRoute(APIMethod.POST, "/internal/guild-finder/manage-application", "Accept or decline a guild finder application (website)")]
	public class InternalGuildFinderManageApplicationRouteHandler : InGameRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
				return;
			}

			var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
			string account = GuildFinderInternalApi.GetAccount(request);
			string guildId = GuildFinderInternalApi.GetRawString(request, "guildId")?.Trim();
			string applicationId = GuildFinderInternalApi.GetRawString(request, "applicationId")?.Trim();
			bool accepted = GuildFinderInternalApi.GetBool(request, "accepted");

			if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(guildId) || string.IsNullOrWhiteSpace(applicationId))
			{
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing request data" });
				return;
			}

			TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
			GameLoopService.Instance.Post(static state =>
			{
				var (account, guildId, applicationId, accepted, completionSource) = state;
				var listing = StartDbCache.GetGuildFinderListing(guildId);
				var leader = listing == null ? null : BTUtils.GetPlayer(listing.LeaderCharacterId);
				if (listing == null || !string.Equals(leader?.AccountName, account, StringComparison.OrdinalIgnoreCase))
				{
					completionSource.SetResult(new { success = false, error = "You are not the leader of this guild listing" });
					return;
				}

				var application = StartDbCache.GetGuildFinderApplication(applicationId);
				var guild = GuildMgr.GetGuildByGuildID(guildId);
				var character = application == null ? null : BTUtils.GetPlayer(application.CharacterId);
				if (application == null || guild == null || character == null || !application.IsPending)
				{
					completionSource.SetResult(new { success = false, error = "Application not found" });
					return;
				}

				if (accepted)
				{
					var onlinePlayer = GuildFinderInternalApi.GetOnlinePlayerByCharacterId(application.CharacterId);
					if (!GuildFinderApi.TryAddCharacterToGuild(character, guild, onlinePlayer))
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
			}, (account, guildId, applicationId, accepted, completionSource));

			await c.Response.WriteAsJsonAsync(await completionSource.Task);
		}
	}
}
