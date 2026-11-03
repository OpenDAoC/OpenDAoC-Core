using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    internal static class GuildWindowApi
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int MaxPins = 100;
        private const int MaxEvents = 40;
        private const int MaxActivity = 80;
        private const int RedisListCacheSeconds = 5;
        private const int MaxRankTitleLength = 24;

        // Server-local time each character left the world during this uptime. Member views built
        // at startup carry the saved LastPlayed; this covers everyone who has logged out since.
        private static readonly ConcurrentDictionary<string, DateTime> LastSeenLocal = new();
        private static readonly TimeSpan LastSeenRetention = TimeSpan.FromHours(1);
        private static readonly System.Threading.Timer LastSeenCleanupTimer = new(
            _ => CleanupExpiredLastSeen(), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));

        // The rights a guild rank can hold, in the order the rank editor shows them.
        internal static readonly (string Key, Func<DbGuildRank, bool> Get, Action<DbGuildRank, bool> Set)[] RankRights =
        {
            ("GcHear", r => r.GcHear, (r, v) => r.GcHear = v),
            ("GcSpeak", r => r.GcSpeak, (r, v) => r.GcSpeak = v),
            ("OcHear", r => r.OcHear, (r, v) => r.OcHear = v),
            ("OcSpeak", r => r.OcSpeak, (r, v) => r.OcSpeak = v),
            ("AcHear", r => r.AcHear, (r, v) => r.AcHear = v),
            ("AcSpeak", r => r.AcSpeak, (r, v) => r.AcSpeak = v),
            ("Invite", r => r.Invite, (r, v) => r.Invite = v),
            ("SelfInvite", r => r.SelfInvite, (r, v) => r.SelfInvite = v),
            ("Promote", r => r.Promote, (r, v) => r.Promote = v),
            ("Remove", r => r.Remove, (r, v) => r.Remove = v),
            ("View", r => r.View, (r, v) => r.View = v),
            ("Emblem", r => r.Emblem, (r, v) => r.Emblem = v),
            ("Alli", r => r.Alli, (r, v) => r.Alli = v),
            ("Buff", r => r.Buff, (r, v) => r.Buff = v),
            ("Claim", r => r.Claim, (r, v) => r.Claim = v),
            ("Upgrade", r => r.Upgrade, (r, v) => r.Upgrade = v),
            ("Release", r => r.Release, (r, v) => r.Release = v),
            ("Dues", r => r.Dues, (r, v) => r.Dues = v),
            ("Withdraw", r => r.Withdraw, (r, v) => r.Withdraw = v),
        };

        internal static void MarkLastSeen(string characterId)
        {
            if (!string.IsNullOrEmpty(characterId))
            {
                LastSeenLocal[characterId] = DateTime.Now;
            }
        }

        private static void CleanupExpiredLastSeen()
        {
            DateTime cutoff = DateTime.Now - LastSeenRetention;
            foreach (KeyValuePair<string, DateTime> entry in LastSeenLocal)
            {
                if (entry.Value <= cutoff)
                    LastSeenLocal.TryRemove(entry.Key, out _);
            }
        }

        internal static async Task<T> ReadDto<T>(HttpContext context)
        {
            using var reader = new StreamReader(context.Request.Body);
            string body = await reader.ReadToEndAsync();
            return JsonConvert.DeserializeObject<T>(body);
        }

        internal static DbCoreCharacter GetViewerCharacter(string accountName, BTPlayer player)
        {
            if (player?.Guild != null && player.DBCharacter != null && !string.IsNullOrWhiteSpace(player.DBCharacter.GuildID))
            {
                return player.DBCharacter;
            }

            GameClient client = ClientService.Instance.GetClientFromAccountName(accountName);
            return client?.Account?.Characters?
                .Where(character => character != null && !string.IsNullOrWhiteSpace(character.GuildID))
                .OrderByDescending(character => character.LastPlayed)
                .FirstOrDefault();
        }

        internal static bool TryGetViewerGuild(string accountName, BTPlayer player, out DbCoreCharacter character, out Guild guild)
        {
            if (player?.Guild != null && player.DBCharacter != null && !string.IsNullOrWhiteSpace(player.GuildID))
            {
                character = player.DBCharacter;
                guild = player.Guild;
                return true;
            }

            character = GetViewerCharacter(accountName, player);
            guild = character == null ? null : GuildMgr.GetGuildByGuildID(character.GuildID);
            return character != null && guild != null;
        }

        internal static GuildWindowRequestContext GetRequestContext(string accountName, BTPlayer player)
        {
            if (!TryGetViewerGuild(accountName, player, out DbCoreCharacter character, out Guild guild))
            {
                return new GuildWindowRequestContext
                {
                    success = false,
                    error = "No guild found for this account"
                };
            }

            return new GuildWindowRequestContext
            {
                success = true,
                guildId = guild.GuildID,
                character = character,
                isLeader = IsLeader(character, guild)
            };
        }

        internal static GuildWindowSnapshotDto BuildSnapshot(string accountName, BTPlayer player)
        {
            GuildWindowSnapshotDto snapshot = BuildLiveSnapshot(accountName, player);
            PopulateRedisFields(snapshot);
            return snapshot;
        }

        internal static GuildWindowSnapshotDto BuildLiveSnapshot(string accountName, BTPlayer player)
        {
            if (!TryGetViewerGuild(accountName, player, out DbCoreCharacter viewerCharacter, out Guild guild))
            {
                return new GuildWindowSnapshotDto
                {
                    success = false,
                    error = "No guild found for this account",
                    members = new List<GuildMemberSummaryDto>(),
                    ranks = new List<GuildRankDto>(),
                    pinnedMessages = new List<GuildPinnedMessageDto>(),
                    activity = new List<GuildActivityEntryDto>(),
                    events = new List<GuildEventDto>()
                };
            }

            Dictionary<string, GuildMgr.GuildMemberView> memberViews = GuildMgr.GetGuildMemberViews(guild) ?? new Dictionary<string, GuildMgr.GuildMemberView>();
            bool canViewDetails = CanViewDetails(viewerCharacter, guild);
            List<GamePlayer> onlineMembers = guild.GetListOfOnlineMembers();
            Dictionary<string, GamePlayer> onlineById = onlineMembers
                .Where(member => !string.IsNullOrWhiteSpace(member.InternalID))
                .GroupBy(member => member.InternalID)
                .ToDictionary(group => group.Key, group => group.First());

            return new GuildWindowSnapshotDto
            {
                success = true,
                guild = new GuildSummaryDto
                {
                    id = guild.GuildID,
                    name = guild.Name,
                    realm = (int)guild.Realm,
                    emblem = guild.Emblem,
                    memberCount = memberViews.Count,
                    onlineCount = onlineMembers.Count,
                    motd = guild.Motd ?? string.Empty,
                    treasury = Money.GetString((long)guild.GetGuildBank()),
                    keepClaim = guild.ClaimedKeeps?.FirstOrDefault()?.Name ?? string.Empty,
                    allianceName = guild.alliance?.DbAlliance?.AllianceName ?? string.Empty,
                    duesOn = guild.IsGuildDuesOn(),
                    duesPercent = guild.GetGuildDuesPercent(),
                    guildHouseNumber = guild.GuildHouseNumber
                },
                viewer = new GuildViewerDto
                {
                    characterId = viewerCharacter.ObjectId,
                    characterName = viewerCharacter.Name,
                    rankLevel = viewerCharacter.GuildRank,
                    isLeader = IsLeader(viewerCharacter, guild),
                    canManageRanks = CanManageRanks(viewerCharacter, guild),
                    canInviteMembers = CanInviteMembers(viewerCharacter, guild),
                    canViewDetails = canViewDetails,
                    canRemoveMembers = CanRemoveMembers(viewerCharacter, guild),
                    canEditRanks = IsLeader(viewerCharacter, guild),
                    canManageEvents = IsLeader(viewerCharacter, guild)
                },
                members = memberViews.Values
                    .OrderByDescending(member => onlineById.ContainsKey(member.InternalID))
                    .ThenBy(member => member.Name)
                    .Select(member => ToMemberDto(member, onlineById, guild, viewerCharacter, canViewDetails))
                    .ToList(),
                ranks = GetRankDtos(guild),
                pinnedMessages = new List<GuildPinnedMessageDto>(),
                activity = new List<GuildActivityEntryDto>(),
                events = new List<GuildEventDto>()
            };
        }

        internal static void PopulateRedisFields(GuildWindowSnapshotDto snapshot)
        {
            if (snapshot?.success != true || snapshot.guild == null || snapshot.viewer == null)
            {
                return;
            }

            snapshot.pinnedMessages = LoadPins(snapshot.guild.id);
            snapshot.activity = LoadActivity(snapshot.guild.id);
            snapshot.events = LoadEvents(snapshot.guild.id)
                    .Where(IsVisibleEvent)
                    .OrderBy(guildEvent => guildEvent.startsAt)
                    .Select(guildEvent => ApplyViewerEventState(guildEvent, snapshot.viewer.characterId))
                    .ToList();
        }

        internal static bool IsLeader(DbCoreCharacter character, Guild guild)
        {
            if (character == null || guild == null || character.GuildID != guild.GuildID)
            {
                return false;
            }

            return character.GuildRank == 0;
        }

        internal static bool CanManageRanks(DbCoreCharacter character, Guild guild)
        {
            DbGuildRank rank = GetCharacterRank(character, guild);
            return rank != null && (rank.RankLevel == 0 || rank.Promote);
        }

        /// <summary>The View right: zone and other member details in the roster.</summary>
        internal static bool CanViewDetails(DbCoreCharacter character, Guild guild)
        {
            DbGuildRank rank = GetCharacterRank(character, guild);
            return rank != null && (rank.RankLevel == 0 || rank.View);
        }

        internal static bool CanRemoveMembers(DbCoreCharacter character, Guild guild)
        {
            DbGuildRank rank = GetCharacterRank(character, guild);
            return rank != null && (rank.RankLevel == 0 || rank.Remove);
        }

        internal static bool CanInviteMembers(DbCoreCharacter character, Guild guild)
        {
            if (guild.IsStartingGuild)
                return false;

            DbGuildRank rank = GetCharacterRank(character, guild);
            return rank != null && (rank.RankLevel == 0 || rank.Invite);
        }

        internal static GuildInviteResult InviteMember(BTPlayer inviter, GuildInviteRequestDto dto)
        {
            if (inviter?.Guild == null || string.IsNullOrWhiteSpace(inviter.GuildID))
            {
                return GuildInviteResult.Fail("You must be in game and in a guild to invite players");
            }

            if (dto == null || string.IsNullOrWhiteSpace(dto.playerName))
            {
                return GuildInviteResult.Fail("Player name is required");
            }

            if (inviter.Guild.IsStartingGuild)
            {
                return GuildInviteResult.Fail("You cannot invite players to a starting guild");
            }

            if (!inviter.Guild.HasRank(inviter, Guild.eRank.Invite))
            {
                return GuildInviteResult.Fail("Your guild rank cannot invite players");
            }

            string playerName = dto.playerName.Trim();
            GamePlayer target = ClientService.Instance.GetPlayerByExactName(playerName);
            if (target == null || target == inviter)
            {
                return GuildInviteResult.Fail("That player cannot be invited");
            }

            if (!GameServer.ServerRules.IsAllowedToGroup(inviter, target, true) ||
                !GameServer.ServerRules.IsAllowedToJoinGuild(target, inviter.Guild))
            {
                return GuildInviteResult.Fail("That player cannot be invited");
            }

            if (target.Guild != null)
            {
                return GuildInviteResult.Fail($"{target.Name} is already in a guild");
            }

            if (!target.IsAlive)
            {
                return GuildInviteResult.Fail($"{target.Name} cannot be invited right now");
            }

            target.Out.SendGuildInviteCommand(inviter, $"{inviter.Name} has invited you to join {inviter.Guild.Name}.");
            inviter.Out.SendMessage($"Guild invite sent to {target.Name}.", eChatType.CT_Guild, eChatLoc.CL_SystemWindow);
            return new GuildInviteResult
            {
                success = true,
                playerName = target.Name
            };
        }

        internal static GuildRankChangeResult ChangeMemberRank(string accountName, BTPlayer player, GuildRankChangeRequestDto dto)
        {
            if (!TryGetViewerGuild(accountName, player, out DbCoreCharacter viewerCharacter, out Guild guild))
            {
                return GuildRankChangeResult.Fail("No guild found for this account");
            }

            if (dto == null || string.IsNullOrWhiteSpace(dto.characterId))
            {
                return GuildRankChangeResult.Fail("Character id is required");
            }

            if (dto.rankLevel < 0 || dto.rankLevel > 9)
            {
                return GuildRankChangeResult.Fail("Guild rank must be between 0 and 9");
            }

            if (!CanManageRanks(viewerCharacter, guild))
            {
                return GuildRankChangeResult.Fail("Your guild rank cannot manage member ranks");
            }

            GamePlayer onlineTarget = guild.GetListOfOnlineMembers()
                .FirstOrDefault(member => member.InternalID == dto.characterId);
            DbCoreCharacter targetCharacter = onlineTarget?.DBCharacter ?? BTUtils.GetPlayer(dto.characterId);

            if (targetCharacter == null || targetCharacter.GuildID != guild.GuildID)
            {
                return GuildRankChangeResult.Fail("That character is not in your guild");
            }

            if (targetCharacter.ObjectId == viewerCharacter.ObjectId)
            {
                return GuildRankChangeResult.Fail("You cannot change your own guild rank here");
            }

            ushort targetRank = onlineTarget?.GuildRank?.RankLevel ?? targetCharacter.GuildRank;
            ushort viewerRank = viewerCharacter.GuildRank;
            if (!CanChangeMemberRank(viewerRank, targetRank, dto.rankLevel))
            {
                return GuildRankChangeResult.Fail("You cannot assign that guild rank");
            }

            DbGuildRank newRank = guild.GetRankByID(dto.rankLevel);
            if (newRank == null)
            {
                return GuildRankChangeResult.Fail("Guild rank not found");
            }

            if (onlineTarget != null)
            {
                onlineTarget.GuildRank = newRank;
                onlineTarget.SaveIntoDatabase();
                GuildMgr.AddPlayerToGuildMemberViews(onlineTarget);
            }
            else
            {
                targetCharacter.GuildRank = (ushort)dto.rankLevel;
                GameServer.Database.SaveObject(targetCharacter);
                GameServer.Database.FillObjectRelations(targetCharacter);
                GuildMgr.AddCharacterToGuildMemberViews(guild, targetCharacter);
            }

            guild.SendMessageToGuildMembers($"{viewerCharacter.Name} changed {targetCharacter.Name}'s guild rank to {newRank.Title}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            Dictionary<string, GuildMgr.GuildMemberView> memberViews = GuildMgr.GetGuildMemberViews(guild);
            GuildMgr.GuildMemberView changedMemberView = null;
            memberViews?.TryGetValue(targetCharacter.ObjectId, out changedMemberView);
            List<GamePlayer> onlineMembers = guild.GetListOfOnlineMembers();
            Dictionary<string, GamePlayer> onlineById = onlineMembers
                .Where(member => !string.IsNullOrWhiteSpace(member.InternalID))
                .GroupBy(member => member.InternalID)
                .ToDictionary(group => group.Key, group => group.First());

            return new GuildRankChangeResult
            {
                success = true,
                member = changedMemberView == null ? null : ToMemberDto(changedMemberView, onlineById, guild, viewerCharacter, CanViewDetails(viewerCharacter, guild))
            };
        }

        internal static void UpsertPin(string guildId, DbCoreCharacter character, string message)
        {
            List<GuildPinnedMessageDto> pins = LoadPins(guildId)
                .Where(pin => pin.characterId != character.ObjectId)
                .ToList();

            pins.Insert(0, new GuildPinnedMessageDto
            {
                id = Guid.NewGuid().ToString("N"),
                characterId = character.ObjectId,
                characterName = character.Name,
                message = message.Trim(),
                createdAt = DateTime.UtcNow
            });

            SaveList(GetPinsKey(guildId), pins.Take(MaxPins));
        }

        internal static void RemovePin(string guildId, string characterId)
        {
            List<GuildPinnedMessageDto> pins = LoadPins(guildId)
                .Where(pin => pin.characterId != characterId)
                .ToList();
            SaveList(GetPinsKey(guildId), pins);
        }

        internal static GuildEventDto CreateEvent(string guildId, DbCoreCharacter creator, CreateGuildEventDto dto)
        {
            List<GuildEventDto> events = LoadEvents(guildId);
            GuildEventDto guildEvent = new GuildEventDto
            {
                id = Guid.NewGuid().ToString("N"),
                title = (dto.title ?? string.Empty).Trim(),
                description = (dto.description ?? string.Empty).Trim(),
                startsAt = dto.startsAt.ToUniversalTime(),
                createdBy = creator.Name,
                attendingCount = 0,
                maybeCount = 0,
                attendees = new List<string>(),
                maybes = new List<string>()
            };

            events.Insert(0, guildEvent);
            SaveList(GetEventsKey(guildId), events.Take(MaxEvents));
            AppendActivity(guildId, "event", creator.Name, $"scheduled {guildEvent.title}.", guildEvent.startsAt);
            return guildEvent;
        }

        internal static GuildEventDto UpdateEvent(string guildId, UpdateGuildEventDto dto)
        {
            List<GuildEventDto> events = LoadEvents(guildId);
            GuildEventDto guildEvent = events.FirstOrDefault(e => e.id == dto.eventId);
            if (guildEvent == null)
            {
                return null;
            }

            guildEvent.title = dto.title.Trim();
            guildEvent.description = (dto.description ?? string.Empty).Trim();
            if (dto.startsAt != default)
            {
                guildEvent.startsAt = dto.startsAt.ToUniversalTime();
            }

            SaveList(GetEventsKey(guildId), events.Take(MaxEvents));
            return guildEvent;
        }

        internal static bool DeleteEvent(string guildId, string eventId)
        {
            List<GuildEventDto> events = LoadEvents(guildId);
            if (events.RemoveAll(e => e.id == eventId) == 0)
            {
                return false;
            }

            SaveList(GetEventsKey(guildId), events);
            return true;
        }

        internal static bool RespondToEvent(string guildId, string characterId, string eventId, string response)
        {
            List<GuildEventDto> events = LoadEvents(guildId);
            GuildEventDto guildEvent = events.FirstOrDefault(e => e.id == eventId);
            if (guildEvent == null)
            {
                return false;
            }

            guildEvent.attendees ??= new List<string>();
            guildEvent.maybes ??= new List<string>();
            guildEvent.attendees.Remove(characterId);
            guildEvent.maybes.Remove(characterId);

            if (string.Equals(response, "attending", StringComparison.OrdinalIgnoreCase))
            {
                guildEvent.attendees.Add(characterId);
            }
            else if (string.Equals(response, "maybe", StringComparison.OrdinalIgnoreCase))
            {
                guildEvent.maybes.Add(characterId);
            }

            guildEvent.attendingCount = guildEvent.attendees.Count;
            guildEvent.maybeCount = guildEvent.maybes.Count;
            SaveList(GetEventsKey(guildId), events.Take(MaxEvents));
            return true;
        }

        internal static void TrackLevelUp(BTPlayer player)
        {
            if (player == null || string.IsNullOrWhiteSpace(player.GuildID))
            {
                return;
            }

            AppendActivity(player.GuildID, "level-up", player.Name, $"reached level {player.Level}.", DateTime.UtcNow);
        }

        internal static void TrackRealmRankUp(BTPlayer player, int previousRealmLevel)
        {
            if (player == null || string.IsNullOrWhiteSpace(player.GuildID))
            {
                return;
            }

            AppendActivity(player.GuildID, "realm-rank", player.Name, $"advanced from {FormatRealmRank(previousRealmLevel)} to {FormatRealmRank(player.RealmLevel)}.", DateTime.UtcNow);
        }

        internal static void TrackNewMember(Guild guild, DbCoreCharacter character)
        {
            if (guild == null || character == null)
            {
                return;
            }

            AppendActivity(guild.GuildID, "new-member", character.Name, "joined the guild.", DateTime.UtcNow);
        }

        private static GuildMemberSummaryDto ToMemberDto(GuildMgr.GuildMemberView member, Dictionary<string, GamePlayer> onlineById, Guild guild, DbCoreCharacter viewerCharacter, bool canViewDetails)
        {
            onlineById.TryGetValue(member.InternalID, out GamePlayer onlinePlayer);
            int.TryParse(member.Level, out int level);
            int.TryParse(member.ClassID, out int classId);
            int.TryParse(member.RealmLevel, out int realmLevel);
            int.TryParse(member.Rank, out int rankLevel);
            DbGuildRank rank = guild?.GetRankByID(rankLevel);
            return new GuildMemberSummaryDto
            {
                id = member.InternalID,
                name = member.Name,
                className = ScriptMgr.FindCharacterClass(classId)?.Name ?? "Unknown",
                level = level,
                realmRank = FormatRealmRank(onlinePlayer?.RealmLevel ?? realmLevel),
                online = onlinePlayer != null,
                note = member.Note ?? string.Empty,
                rankLevel = rankLevel,
                rankTitle = rank?.Title ?? $"Rank {rankLevel}",
                permissions = GetPermissionLabels(rank),
                canChangeRank = CanChangeMemberRank(viewerCharacter?.GuildRank ?? 10, (ushort)rankLevel, rankLevel),
                zone = canViewDetails && onlinePlayer != null ? onlinePlayer.CurrentZone?.Description ?? string.Empty : null,
                lastOnlineMinutes = onlinePlayer != null ? 0 : GetLastOnlineMinutes(member)
            };
        }

        private static int? GetLastOnlineMinutes(GuildMgr.GuildMemberView member)
        {
            DateTime last = LastSeenLocal.TryGetValue(member.InternalID, out DateTime seen) ? seen : member.LastPlayed;
            if (last == default || last == DateTime.MinValue)
            {
                return null;
            }

            return Math.Max(1, (int)(DateTime.Now - last).TotalMinutes);
        }

        internal static GuildActionResult RemoveMember(string accountName, BTPlayer player, GuildMemberActionDto dto)
        {
            if (!TryGetViewerGuild(accountName, player, out DbCoreCharacter viewerCharacter, out Guild guild))
            {
                return GuildActionResult.Fail("No guild found for this account");
            }

            if (dto == null || string.IsNullOrWhiteSpace(dto.characterId))
            {
                return GuildActionResult.Fail("Character id is required");
            }

            DbGuildRank viewerRank = GetCharacterRank(viewerCharacter, guild);
            if (viewerRank == null || !(viewerRank.RankLevel == 0 || viewerRank.Remove))
            {
                return GuildActionResult.Fail("Your guild rank cannot remove members");
            }

            GamePlayer onlineTarget = guild.GetListOfOnlineMembers()
                .FirstOrDefault(member => member.InternalID == dto.characterId);
            DbCoreCharacter targetCharacter = onlineTarget?.DBCharacter ?? BTUtils.GetPlayer(dto.characterId);
            if (targetCharacter == null || targetCharacter.GuildID != guild.GuildID)
            {
                return GuildActionResult.Fail("That character is not in your guild");
            }

            if (targetCharacter.ObjectId == viewerCharacter.ObjectId)
            {
                return GuildActionResult.Fail("Use /gc quit to leave the guild");
            }

            ushort targetRank = onlineTarget?.GuildRank?.RankLevel ?? targetCharacter.GuildRank;
            if (targetRank == 0)
            {
                return GuildActionResult.Fail("The guildmaster cannot be removed");
            }

            if (viewerRank.RankLevel != 0 && targetRank <= viewerRank.RankLevel)
            {
                return GuildActionResult.Fail("You can only remove members below your rank");
            }

            string targetName = targetCharacter.Name;
            guild.SendMessageToGuildMembers($"{viewerCharacter.Name} removed {targetName} from the guild.", eChatType.CT_Guild, eChatLoc.CL_SystemWindow);

            if (onlineTarget != null)
            {
                if (!guild.RemovePlayer(viewerCharacter.Name, onlineTarget))
                {
                    return GuildActionResult.Fail($"Could not remove {targetName}");
                }
            }
            else
            {
                targetCharacter.GuildID = string.Empty;
                targetCharacter.GuildRank = 9;
                GameServer.Database.SaveObject(targetCharacter);
                GuildMgr.RemoveCharacterFromGuildMemberViews(guild, targetCharacter.ObjectId);
            }

            return new GuildActionResult { success = true };
        }

        internal static GuildActionResult UpdateRank(string accountName, BTPlayer player, GuildRankUpdateDto dto)
        {
            if (!TryGetViewerGuild(accountName, player, out DbCoreCharacter viewerCharacter, out Guild guild))
            {
                return GuildActionResult.Fail("No guild found for this account");
            }

            if (!IsLeader(viewerCharacter, guild))
            {
                return GuildActionResult.Fail("Only the guildmaster can edit ranks");
            }

            if (dto == null || dto.rankLevel < 1 || dto.rankLevel > 9)
            {
                return GuildActionResult.Fail("That rank cannot be edited");
            }

            DbGuildRank rank = guild.GetRankByID(dto.rankLevel);
            if (rank == null)
            {
                return GuildActionResult.Fail("Guild rank not found");
            }

            string title = (dto.title ?? string.Empty).Trim();
            if (title.Length > 0)
            {
                rank.Title = title.Length > MaxRankTitleLength ? title[..MaxRankTitleLength] : title;
            }

            if (dto.rights != null)
            {
                foreach (var right in RankRights)
                {
                    if (dto.rights.TryGetValue(right.Key, out bool value))
                    {
                        right.Set(rank, value);
                    }
                }
            }

            GameServer.Database.SaveObject(rank);
            return new GuildActionResult { success = true, rank = ToRankDto(rank) };
        }

        private static List<GuildRankDto> GetRankDtos(Guild guild)
        {
            return guild?.Ranks?
                .Where(rank => rank != null)
                .OrderBy(rank => rank.RankLevel)
                .Select(ToRankDto)
                .ToList() ?? new List<GuildRankDto>();
        }

        private static GuildRankDto ToRankDto(DbGuildRank rank)
        {
            return new GuildRankDto
            {
                level = rank.RankLevel,
                title = rank.Title ?? $"Rank {rank.RankLevel}",
                permissions = GetPermissionLabels(rank),
                rights = RankRights.ToDictionary(right => right.Key, right => right.Get(rank))
            };
        }

        private static DbGuildRank GetCharacterRank(DbCoreCharacter character, Guild guild)
        {
            return character == null || guild == null || character.GuildID != guild.GuildID
                ? null
                : guild.GetRankByID(character.GuildRank);
        }

        private static bool CanChangeMemberRank(ushort viewerRank, ushort targetRank, int newRank)
        {
            if (newRank < 0 || newRank > 9 || targetRank == 0)
            {
                return false;
            }

            if (viewerRank == 0)
            {
                return true;
            }

            return targetRank > viewerRank && newRank >= viewerRank;
        }

        private static List<string> GetPermissionLabels(DbGuildRank rank)
        {
            if (rank == null)
            {
                return new List<string>();
            }

            List<string> permissions = new();
            if (rank.GcHear) permissions.Add("Hear Guild");
            if (rank.GcSpeak) permissions.Add("Speak Guild");
            if (rank.OcHear) permissions.Add("Hear Officer");
            if (rank.OcSpeak) permissions.Add("Speak Officer");
            if (rank.AcHear) permissions.Add("Hear Alliance");
            if (rank.AcSpeak) permissions.Add("Speak Alliance");
            if (rank.Invite) permissions.Add("Invite");
            if (rank.Promote) permissions.Add("Promote");
            if (rank.Remove) permissions.Add("Remove");
            if (rank.Emblem) permissions.Add("Emblem");
            if (rank.View) permissions.Add("View Info");
            if (rank.Claim) permissions.Add("Claim");
            if (rank.Upgrade) permissions.Add("Upgrade");
            if (rank.Release) permissions.Add("Release");
            if (rank.Buff) permissions.Add("Buff");
            if (rank.Dues) permissions.Add("Dues");
            if (rank.Withdraw) permissions.Add("Withdraw");
            if (rank.Alli) permissions.Add("Alliance");
            return permissions;
        }

        private static bool IsVisibleEvent(GuildEventDto guildEvent)
        {
            return guildEvent.startsAt.AddHours(2) > DateTime.UtcNow;
        }

        private static GuildEventDto ApplyViewerEventState(GuildEventDto guildEvent, string characterId)
        {
            List<string> attendees = guildEvent.attendees ?? new List<string>();
            List<string> maybes = guildEvent.maybes ?? new List<string>();
            return new GuildEventDto
            {
                id = guildEvent.id,
                title = guildEvent.title,
                description = guildEvent.description,
                startsAt = guildEvent.startsAt,
                createdBy = guildEvent.createdBy,
                attendingCount = attendees.Count,
                maybeCount = maybes.Count,
                attendees = new List<string>(attendees),
                maybes = new List<string>(maybes),
                isAttending = attendees.Contains(characterId)
            };
        }

        private static void AppendActivity(string guildId, string type, string actorName, string message, DateTime createdAt)
        {
            if (string.IsNullOrWhiteSpace(guildId))
            {
                return;
            }

            GuildActivityEntryDto activity = new GuildActivityEntryDto
            {
                id = Guid.NewGuid().ToString("N"),
                type = type,
                actorName = actorName,
                message = message,
                createdAt = createdAt.ToUniversalTime()
            };

            string key = GetActivityKey(guildId);
            BTCache.Remove(GetListCacheKey<GuildActivityEntryDto>(key));
            if (string.IsNullOrEmpty(Properties.REDIS_URL))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await RedisManager.AddToListAsync(key, JsonConvert.SerializeObject(activity), MaxActivity);
                }
                catch (Exception ex)
                {
                    log.Warn("Failed to append guild activity to Redis.", ex);
                }
            });
        }

        private static List<GuildPinnedMessageDto> LoadPins(string guildId)
        {
            return LoadList<GuildPinnedMessageDto>(GetPinsKey(guildId));
        }

        private static List<GuildActivityEntryDto> LoadActivity(string guildId)
        {
            return LoadList<GuildActivityEntryDto>(GetActivityKey(guildId));
        }

        private static List<GuildEventDto> LoadEvents(string guildId)
        {
            return LoadList<GuildEventDto>(GetEventsKey(guildId));
        }

        private static List<T> LoadList<T>(string key)
        {
            if (string.IsNullOrEmpty(Properties.REDIS_URL))
            {
                return new List<T>();
            }

            return BTCache.GetOrUpdate(GetListCacheKey<T>(key), () =>
            {
                return RedisManager.GetList(key)
                    .Select(TryDeserialize<T>)
                    .Where(item => item != null)
                    .ToList();
            }, RedisListCacheSeconds);
        }

        private static T TryDeserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return default;
            }

            try
            {
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch
            {
                return default;
            }
        }

        private static void SaveList<T>(string key, IEnumerable<T> items)
        {
            if (string.IsNullOrEmpty(Properties.REDIS_URL))
            {
                return;
            }

            BTCache.Remove(GetListCacheKey<T>(key));
            RedisManager.DeleteListAsync(key).GetAwaiter().GetResult();
            List<string> values = items
                .Reverse()
                .Select(item => JsonConvert.SerializeObject(item))
                .ToList();

            if (values.Count > 0)
            {
                RedisManager.AddToListAsync(key, values).GetAwaiter().GetResult();
            }
        }

        private static string GetListCacheKey<T>(string key) => $"guild-window:list:{typeof(T).Name}:{key}";
        private static string FormatRealmRank(int realmLevel)
        {
            int display = Math.Max(10, realmLevel + 10);
            string text = display.ToString();
            return text.Length >= 3
                ? $"{text.Substring(0, text.Length - 1)}L{text[^1]}"
                : $"{text[0]}L{text[^1]}";
        }

        private static string GetPinsKey(string guildId) => $"guild:{guildId}:pins";
        private static string GetEventsKey(string guildId) => $"guild:{guildId}:events";
        private static string GetActivityKey(string guildId) => $"guild:{guildId}:activity";
    }

    [APIRoute(APIMethod.GET, "/guild/window", "Get current account guild window snapshot")]
    public class GetGuildWindowSnapshot : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            TaskCompletionSource<GuildWindowSnapshotDto> snapshotTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, snapshotTask) = state;
                snapshotTask.SetResult(GuildWindowApi.BuildLiveSnapshot(accountName, player));
            }, (AccountName, Player, snapshotTask));

            GuildWindowSnapshotDto snapshot = await snapshotTask.Task;
            GuildWindowApi.PopulateRedisFields(snapshot);
            await c.Response.WriteAsJsonAsync(snapshot);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/pins", "Set current member guild pin")]
    public class UpsertGuildPin : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildPinRequestDto dto = await GuildWindowApi.ReadDto<GuildPinRequestDto>(c);

            if (dto == null || string.IsNullOrWhiteSpace(dto.message))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Message is required" });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<GuildWindowRequestContext> requestTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, requestTask) = state;
                requestTask.SetResult(GuildWindowApi.GetRequestContext(accountName, player));
            }, (AccountName, Player, requestTask));

            GuildWindowRequestContext request = await requestTask.Task;
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            GuildWindowApi.UpsertPin(request.guildId, request.character, dto.message[..Math.Min(dto.message.Length, 120)]);
            await c.Response.WriteAsJsonAsync(new { success = true });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/pins/remove", "Remove current member guild pin")]
    public class RemoveGuildPin : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            TaskCompletionSource<GuildWindowRequestContext> requestTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, requestTask) = state;
                requestTask.SetResult(GuildWindowApi.GetRequestContext(accountName, player));
            }, (AccountName, Player, requestTask));

            GuildWindowRequestContext request = await requestTask.Task;
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            GuildWindowApi.RemovePin(request.guildId, request.character.ObjectId);
            await c.Response.WriteAsJsonAsync(new { success = true });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/events", "Create a guild event")]
    public class CreateGuildEvent : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            CreateGuildEventDto dto = await GuildWindowApi.ReadDto<CreateGuildEventDto>(c);

            if (dto == null || string.IsNullOrWhiteSpace(dto.title))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Event title is required" });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<GuildWindowRequestContext> requestTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, requestTask) = state;
                requestTask.SetResult(GuildWindowApi.GetRequestContext(accountName, player));
            }, (AccountName, Player, requestTask));

            GuildWindowRequestContext request = await requestTask.Task;
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            if (!request.isLeader)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Only guild leaders can create events" });
                taskCompletionSource.SetResult();
                return;
            }

            GuildEventDto guildEvent = GuildWindowApi.CreateEvent(request.guildId, request.character, dto);
            await c.Response.WriteAsJsonAsync(new { success = true, guildEvent });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/events/respond", "Respond to a guild event")]
    public class RespondToGuildEvent : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildEventResponseDto dto = await GuildWindowApi.ReadDto<GuildEventResponseDto>(c);

            if (dto == null || string.IsNullOrWhiteSpace(dto.eventId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Event id is required" });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<GuildWindowRequestContext> requestTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, requestTask) = state;
                requestTask.SetResult(GuildWindowApi.GetRequestContext(accountName, player));
            }, (AccountName, Player, requestTask));

            GuildWindowRequestContext request = await requestTask.Task;
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            bool updated = GuildWindowApi.RespondToEvent(request.guildId, request.character.ObjectId, dto.eventId, dto.response);
            await c.Response.WriteAsJsonAsync(new { success = updated });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/members/rank", "Change a guild member rank")]
    public class ChangeGuildMemberRank : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildRankChangeRequestDto dto = await GuildWindowApi.ReadDto<GuildRankChangeRequestDto>(c);

            TaskCompletionSource<GuildRankChangeResult> changeTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, dto, changeTask) = state;
                changeTask.SetResult(GuildWindowApi.ChangeMemberRank(accountName, player, dto));
            }, (AccountName, Player, dto, changeTask));

            GuildRankChangeResult result = await changeTask.Task;
            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/members/invite", "Invite an online player to the guild")]
    public class InviteGuildMember : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildInviteRequestDto dto = await GuildWindowApi.ReadDto<GuildInviteRequestDto>(c);

            TaskCompletionSource<GuildInviteResult> inviteTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, inviteTask) = state;
                inviteTask.SetResult(GuildWindowApi.InviteMember(player, dto));
            }, (Player, dto, inviteTask));

            GuildInviteResult result = await inviteTask.Task;
            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/members/remove", "Remove a member from the guild")]
    public class RemoveGuildMember : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildMemberActionDto dto = await GuildWindowApi.ReadDto<GuildMemberActionDto>(c);

            TaskCompletionSource<GuildActionResult> removeTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, dto, removeTask) = state;
                removeTask.SetResult(GuildWindowApi.RemoveMember(accountName, player, dto));
            }, (AccountName, Player, dto, removeTask));

            await c.Response.WriteAsJsonAsync(await removeTask.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/ranks/update", "Rename a guild rank and set its rights")]
    public class UpdateGuildRank : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildRankUpdateDto dto = await GuildWindowApi.ReadDto<GuildRankUpdateDto>(c);

            TaskCompletionSource<GuildActionResult> updateTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, dto, updateTask) = state;
                updateTask.SetResult(GuildWindowApi.UpdateRank(accountName, player, dto));
            }, (AccountName, Player, dto, updateTask));

            await c.Response.WriteAsJsonAsync(await updateTask.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/events/update", "Edit a guild event")]
    public class UpdateGuildEvent : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            UpdateGuildEventDto dto = await GuildWindowApi.ReadDto<UpdateGuildEventDto>(c);

            if (dto == null || string.IsNullOrWhiteSpace(dto.eventId) || string.IsNullOrWhiteSpace(dto.title))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Event id and title are required" });
                taskCompletionSource.SetResult();
                return;
            }

            GuildWindowRequestContext request = await GuildEventRoutes.GetLeaderContext(AccountName, Player);
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            GuildEventDto guildEvent = GuildWindowApi.UpdateEvent(request.guildId, dto);
            await c.Response.WriteAsJsonAsync(guildEvent == null
                ? new { success = false, error = "Event not found", guildEvent }
                : new { success = true, error = (string)null, guildEvent });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/guild/events/delete", "Delete a guild event")]
    public class DeleteGuildEvent : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;
            GuildEventResponseDto dto = await GuildWindowApi.ReadDto<GuildEventResponseDto>(c);

            if (dto == null || string.IsNullOrWhiteSpace(dto.eventId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Event id is required" });
                taskCompletionSource.SetResult();
                return;
            }

            GuildWindowRequestContext request = await GuildEventRoutes.GetLeaderContext(AccountName, Player);
            if (!request.success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = request.error });
                taskCompletionSource.SetResult();
                return;
            }

            bool deleted = GuildWindowApi.DeleteEvent(request.guildId, dto.eventId);
            await c.Response.WriteAsJsonAsync(new { success = deleted, error = deleted ? null : "Event not found" });
            taskCompletionSource.SetResult();
        }
    }

    internal static class GuildEventRoutes
    {
        /// <summary>The viewer's guild, failing unless they lead it: events are the guildmaster's to manage.</summary>
        internal static async Task<GuildWindowRequestContext> GetLeaderContext(string accountName, BTPlayer player)
        {
            TaskCompletionSource<GuildWindowRequestContext> requestTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, player, requestTask) = state;
                requestTask.SetResult(GuildWindowApi.GetRequestContext(accountName, player));
            }, (accountName, player, requestTask));

            GuildWindowRequestContext request = await requestTask.Task;
            if (request.success && !request.isLeader)
            {
                return new GuildWindowRequestContext { success = false, error = "Only the guildmaster can manage events" };
            }

            return request;
        }
    }

    internal class GuildWindowRequestContext
    {
        public bool success { get; set; }
        public string error { get; set; }
        public string guildId { get; set; }
        public DbCoreCharacter character { get; set; }
        public bool isLeader { get; set; }
    }

    public class GuildActivityTracker
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player)
            {
                GuildWindowApi.MarkLastSeen(player.InternalID);
            }
        }

        [OnPlayerAction(EPlayerAction.LevelUp)]
        private static void OnPlayerLevelUp(BTPlayer player, LevelUpEventArgs args)
        {
            try
            {
                GuildWindowApi.TrackLevelUp(player);
            }
            catch (Exception ex)
            {
                log.Warn("Failed to append guild level-up activity.", ex);
            }
        }

        [OnPlayerAction(EPlayerAction.RealmRankUp)]
        private static void OnPlayerRealmRankUp(BTPlayer player, RealmRankUpEventArgs args)
        {
            try
            {
                GuildWindowApi.TrackRealmRankUp(player, args.PreviousRealmLevel);
            }
            catch (Exception ex)
            {
                log.Warn("Failed to append guild realm-rank activity.", ex);
            }
        }
    }

    public class GuildWindowSnapshotDto
    {
        public bool success { get; set; }
        public GuildSummaryDto guild { get; set; }
        public GuildViewerDto viewer { get; set; }
        public List<GuildMemberSummaryDto> members { get; set; }
        public List<GuildRankDto> ranks { get; set; }
        public List<GuildPinnedMessageDto> pinnedMessages { get; set; }
        public List<GuildActivityEntryDto> activity { get; set; }
        public List<GuildEventDto> events { get; set; }
        public string error { get; set; }
    }

    public class GuildSummaryDto
    {
        public string id { get; set; }
        public string name { get; set; }
        public int realm { get; set; }
        public int emblem { get; set; }
        public int memberCount { get; set; }
        public int onlineCount { get; set; }
        public string motd { get; set; }
        public string treasury { get; set; }
        public string keepClaim { get; set; }
        public string allianceName { get; set; }
        public bool duesOn { get; set; }
        public long duesPercent { get; set; }
        public int guildHouseNumber { get; set; }
    }

    public class GuildViewerDto
    {
        public string characterId { get; set; }
        public string characterName { get; set; }
        public int rankLevel { get; set; }
        public bool isLeader { get; set; }
        public bool canManageRanks { get; set; }
        public bool canInviteMembers { get; set; }
        public bool canViewDetails { get; set; }
        public bool canRemoveMembers { get; set; }
        public bool canEditRanks { get; set; }
        public bool canManageEvents { get; set; }
    }

    public class GuildMemberSummaryDto
    {
        public string id { get; set; }
        public string name { get; set; }
        public string className { get; set; }
        public int level { get; set; }
        public string realmRank { get; set; }
        public bool online { get; set; }
        public string note { get; set; }
        public int rankLevel { get; set; }
        public string rankTitle { get; set; }
        public List<string> permissions { get; set; }
        public bool canChangeRank { get; set; }
        /// <summary>Current zone; only sent to viewers with the View right, and only while online.</summary>
        public string zone { get; set; }
        /// <summary>0 while online; null when the server does not know.</summary>
        public int? lastOnlineMinutes { get; set; }
    }

    public class GuildRankDto
    {
        public int level { get; set; }
        public string title { get; set; }
        public List<string> permissions { get; set; }
        public Dictionary<string, bool> rights { get; set; }
    }

    public class GuildPinnedMessageDto
    {
        public string id { get; set; }
        public string characterId { get; set; }
        public string characterName { get; set; }
        public string message { get; set; }
        public DateTime createdAt { get; set; }
    }

    public class GuildActivityEntryDto
    {
        public string id { get; set; }
        public string type { get; set; }
        public string actorName { get; set; }
        public string message { get; set; }
        public DateTime createdAt { get; set; }
    }

    public class GuildEventDto
    {
        public string id { get; set; }
        public string title { get; set; }
        public string description { get; set; }
        public DateTime startsAt { get; set; }
        public string createdBy { get; set; }
        public int attendingCount { get; set; }
        public int maybeCount { get; set; }
        public bool isAttending { get; set; }
        public List<string> attendees { get; set; }
        public List<string> maybes { get; set; }
    }

    public class GuildPinRequestDto
    {
        public string message { get; set; }
    }

    public class CreateGuildEventDto
    {
        public string title { get; set; }
        public string description { get; set; }
        public DateTime startsAt { get; set; }
    }

    public class GuildEventResponseDto
    {
        public string eventId { get; set; }
        public string response { get; set; }
    }

    public class GuildRankChangeRequestDto
    {
        public string characterId { get; set; }
        public int rankLevel { get; set; }
    }

    public class GuildRankChangeResult
    {
        public bool success { get; set; }
        public string error { get; set; }
        public GuildMemberSummaryDto member { get; set; }

        public static GuildRankChangeResult Fail(string error)
        {
            return new GuildRankChangeResult
            {
                success = false,
                error = error
            };
        }
    }

    public class UpdateGuildEventDto
    {
        public string eventId { get; set; }
        public string title { get; set; }
        public string description { get; set; }
        public DateTime startsAt { get; set; }
    }

    public class GuildMemberActionDto
    {
        public string characterId { get; set; }
    }

    public class GuildRankUpdateDto
    {
        public int rankLevel { get; set; }
        public string title { get; set; }
        public Dictionary<string, bool> rights { get; set; }
    }

    public class GuildActionResult
    {
        public bool success { get; set; }
        public string error { get; set; }
        public GuildRankDto rank { get; set; }

        public static GuildActionResult Fail(string error)
        {
            return new GuildActionResult
            {
                success = false,
                error = error
            };
        }
    }

    public class GuildInviteRequestDto
    {
        public string playerName { get; set; }
    }

    public class GuildInviteResult
    {
        public bool success { get; set; }
        public string error { get; set; }
        public string playerName { get; set; }

        public static GuildInviteResult Fail(string error)
        {
            return new GuildInviteResult
            {
                success = false,
                error = error
            };
        }
    }
}
