using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS;

// All entry points (HTTP, Discord and game commands) dispatch onto the game loop.
// Reservations use the existing LFG tables, so the old LFG window sees the same state.
public static partial class GroupPlannerService
{
    private static readonly object Sync = new();
    public static PlannerResult ExecuteForDiscord(ulong discordUserId, string accountName, PlannerCommand command, string discordName = null)
    {
        if (string.IsNullOrWhiteSpace(accountName)) return ExecuteDiscordParticipant(discordUserId, discordName, command);
        var settings = GameServer.Database.FindObjectByKey<DBAccountSettings>(accountName);
        if (settings?.DiscordID != discordUserId.ToString()) return PlannerResult.Fail("This game account is no longer linked to your Discord user.");
        lock (Sync) return ExecuteCore(accountName, command, discordUserId);
    }

    public static PlannerResult Execute(string accountName, PlannerCommand command)
    {
        // Posted actions can run concurrently. Capacity checks and persistence must be atomic.
        lock (Sync) return ExecuteCore(accountName, command);
    }

    private static PlannerResult ExecuteCore(string accountName, PlannerCommand command, ulong discordUserId = 0)
    {
        if (string.IsNullOrWhiteSpace(accountName)) return PlannerResult.Fail("Sign in to a game account first.");
        if (command == null) return PlannerResult.Fail("Missing request.");
        var characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(accountName));
        var owned = new Dictionary<string, DbCoreCharacter>(StringComparer.OrdinalIgnoreCase);
        foreach (var character in characters) owned[character.ObjectId] = character;
        if (command.action == "list") return List(owned, accountName, discordUserId: discordUserId);
        if (command.action == "create") return Create(owned, accountName, command);
        if (command.action is "set-availability" or "cancel-availability" or "offer" or "accept-offer" or "decline-offer")
            return ExecuteAvailability(accountName, owned, command);

        var posting = LFGPostingService.Instance.GetPostingById(command.postingId);
        if (posting == null || posting.IsExpired()) return PlannerResult.Fail("This group has closed or expired. Refresh the planner.");
        bool isOwner = IsOwner(owned, accountName, posting.DBPosting);
        if (command.action is "chat" or "chat-send") return Chat(posting, accountName, isOwner, command);
        if (command.action == "update") return Update(posting, owned, command, isOwner);
        if (command.action == "apply")
        {
            if (!LfgVisibilityRules.CanView(posting, LfgViewer.ForCharacters(accountName, owned.Values)))
                return PlannerResult.Fail("This group has closed or expired. Refresh the planner.");
            var character = ResolveCharacter(owned, command, out bool typed, out string invalid);
            if (character == null) return PlannerResult.Fail(invalid);
            if (isOwner) return PlannerResult.Fail("You already lead this group.");
            if (character.Realm != posting.DBPosting.Realm) return PlannerResult.Fail("Choose a character from the group's realm.");
            if (character.Level < posting.DBPosting.MinLevel || (posting.DBPosting.MaxLevel > 0 && character.Level > posting.DBPosting.MaxLevel))
                return PlannerResult.Fail("Your character is outside the group's level range.");
            foreach (var role in posting.Roles)
                foreach (var request in role.JoinRequests)
                    if ((SameAccount(request.AccountName, accountName) || discordUserId != 0 && request.DiscordUserId == discordUserId.ToString()) && !request.IsRejected)
                        return PlannerResult.Fail("You already have an application or reservation in this group.");
            var targetRole = FindRole(posting, command.roleId);
            if (targetRole == null) return PlannerResult.Fail("Choose an available role.");
            if (AcceptedCount(targetRole) >= targetRole.DBRole.CountNeeded) return PlannerResult.Fail("There are no places left for this application.");
            var join = new DbLfgJoinRequest
            {
                ObjectId = Guid.NewGuid().ToString(), PostingId = posting.DBPosting.ObjectId,
                PostingRoleId = targetRole.DBRole.ObjectId, CharacterId = character.ObjectId,
                CharacterName = character.Name, AccountName = accountName, CreatedAt = DateTime.UtcNow,
                ClassId = character.Class, Level = character.Level,
                AcceptedAt = posting.DBPosting.GroupingMode == "open" ? DateTime.UtcNow : default
            };
            GameServer.Database.AddObject(join);
            targetRole.JoinRequests.Add(join);
            LFGPostingService.Instance.RebuildPostingSnapshots();
            NotifyCharacter(posting.DBPosting.CreatorCharacterId, $"[LFG] {character.Name} applied to {posting.DBPosting.Objective}. Open /btgrp -> Planner to review.");
            if (join.IsAccepted && posting.DBPosting.StartTime <= DateTime.UtcNow.AddMinutes(10))
                Invite(posting, join);
            return PlannerResult.Ok(join.IsAccepted ? "Your place is reserved." : "Application sent. The leader will review it.");
        }

        if (command.action == "cancel")
        {
            if (!isOwner) return PlannerResult.Fail("Only the group leader can cancel this plan.");
            posting.DBPosting.ExpiresAt = DateTime.UtcNow;
            GameServer.Database.SaveObject(posting.DBPosting);
            LFGPostingService.Instance.RebuildPostingSnapshots();
            foreach (var role in posting.Roles)
                foreach (var request in role.JoinRequests)
                    if (!request.IsRejected) NotifyRequest(request, $"[LFG] {posting.DBPosting.Objective} was cancelled by its leader.");
            return PlannerResult.Ok("Group plan cancelled.");
        }

        foreach (var role in posting.Roles)
        {
            foreach (var request in role.JoinRequests)
            {
                if (request.ObjectId != command.requestId || request.IsRejected) continue;
                if (command.action == "withdraw")
                {
                    if (!(SameAccount(request.AccountName, accountName) || discordUserId != 0 && request.DiscordUserId == discordUserId.ToString())) return PlannerResult.Fail("You can only withdraw your own application.");
                }
                else if (!isOwner) return PlannerResult.Fail("Only the group leader can manage applications.");

                bool wasAccepted = request.IsAccepted;
                if (command.action == "invite") return Invite(posting, request);
                if (command.action == "accept")
                {
                    if (request.IsAccepted) return PlannerResult.Ok("This place is already reserved.");
                    if (AcceptedCount(role) >= role.DBRole.CountNeeded) return PlannerResult.Fail("There are no places left for this application. Remove a reservation first.");
                    foreach (var otherRole in posting.Roles)
                        foreach (var other in otherRole.JoinRequests)
                            if (!other.IsRejected && other.IsAccepted && (string.IsNullOrEmpty(request.DiscordUserId)
                                ? SameAccount(other.AccountName, request.AccountName)
                                : other.DiscordUserId == request.DiscordUserId))
                                return PlannerResult.Fail("This account already has a reserved place.");
                    bool typedApplicant = IsTyped(request.CharacterId);
                    var character = string.IsNullOrEmpty(request.CharacterId) ? null : BTUtils.GetPlayer(request.CharacterId);
                    int appliedLevel = request.Level > 0 ? request.Level : character?.Level ?? 0;
                    if ((typedApplicant || request.Level > 0) && (appliedLevel < posting.DBPosting.MinLevel || (posting.DBPosting.MaxLevel > 0 && appliedLevel > posting.DBPosting.MaxLevel)))
                        return PlannerResult.Fail("This player's level is outside the group's level range.");
                    if (!typedApplicant && string.IsNullOrEmpty(request.DiscordUserId) && (character == null || !SameAccount(character.AccountName, request.AccountName) || character.Realm != posting.DBPosting.Realm ||
                        request.Level <= 0 && (character.Level < posting.DBPosting.MinLevel || (posting.DBPosting.MaxLevel > 0 && character.Level > posting.DBPosting.MaxLevel))))
                        return PlannerResult.Fail("This character is no longer eligible for the group.");
                    request.AcceptedAt = DateTime.UtcNow;
                }
                else if (command.action == "reject" || command.action == "withdraw")
                {
                    request.AcceptedAt = default;
                    request.RejectedAt = DateTime.UtcNow;
                }
                else return PlannerResult.Fail("Unknown planner action.");
                GameServer.Database.SaveObject(request);
                LFGPostingService.Instance.RebuildPostingSnapshots();
                string requestStatus = command.action == "reject" && wasAccepted
                    ? "removed by the group leader"
                    : request.IsAccepted ? "reserved" : "withdrawn or declined";
                NotifyRequest(request, $"[LFG] Your place in {posting.DBPosting.Objective}: {requestStatus}.");
                if (command.action == "withdraw") NotifyCharacter(posting.DBPosting.CreatorCharacterId, $"[LFG] {request.CharacterName} withdrew from {posting.DBPosting.Objective}.");
                if (request.IsAccepted && posting.DBPosting.StartTime <= DateTime.UtcNow.AddMinutes(10))
                    Invite(posting, request);
                return PlannerResult.Ok(request.IsAccepted
                    ? (string.IsNullOrEmpty(request.DiscordUserId) ? "Place reserved. Invite the player when you are both in game." : "Place reserved for the Discord member. Arrange a suitable character with them.")
                    : command.action == "reject" && wasAccepted ? "Accepted player removed." : "Application removed.");
            }
        }
        return PlannerResult.Fail("Application not found. Refresh the planner.");
    }

    private static PlannerResult Create(Dictionary<string, DbCoreCharacter> owned, string accountName, PlannerCommand command)
    {
        var creator = ResolveCharacter(owned, command, out bool typed, out string invalid);
        if (creator == null) return PlannerResult.Fail(invalid);
        if (string.IsNullOrWhiteSpace(command.objective) || command.objective.Trim().Length > 100) return PlannerResult.Fail("Describe the plan in 1–100 characters.");
        if (command.minLevel < 1 || command.maxLevel > 50 || command.minLevel > command.maxLevel || creator.Level < command.minLevel || creator.Level > command.maxLevel)
            return PlannerResult.Fail("Choose levels 1–50, including your leader's level.");
        if (command.activityType < 1 || command.activityType > 9) return PlannerResult.Fail("Choose a valid activity.");
        if (command.startTime.Offset != TimeSpan.Zero) command.startTime = command.startTime.ToUniversalTime();
        var start = command.startTime.UtcDateTime;
        if (start < DateTime.UtcNow.AddMinutes(-5) || start > DateTime.UtcNow.AddDays(21)) return PlannerResult.Fail("Choose a start time within the next 21 days.");
        var end = DateTime.MinValue;
        if (command.endTime != default)
        {
            end = command.endTime.UtcDateTime;
            if (end <= start || end > start.AddHours(24)) return PlannerResult.Fail("Choose an end time after the start, at most 24 hours later.");
        }
        var notes = command.notes?.Trim() ?? "";
        if (notes.Length > 1000) return PlannerResult.Fail("Keep the details under 1000 characters.");
        var discordName = command.discordName?.Trim().TrimStart('@') ?? "";
        if (discordName.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(discordName, @"^[A-Za-z0-9_.]{2,32}(#\d{4})?$"))
            return PlannerResult.Fail("Enter a valid Discord username.");
        if (command.roles == null || command.roles.Count == 0 || command.roles.Count > 7) return PlannerResult.Fail("Add 1–7 available places.");
        var roles = new List<CreateLFGPostingNeededRoleDto>();
        var uniqueRoles = new HashSet<eLFGClassRole>();
        int slots = 0;
        foreach (var role in command.roles)
        {
            if (role == null || !Enum.IsDefined(role.role) || role.countNeeded < 1 || role.countNeeded > 7 || !uniqueRoles.Add(role.role))
                return PlannerResult.Fail("Choose unique roles with 1–7 places each.");
            slots += role.countNeeded;
            roles.Add(role);
        }
        if (slots > 7) return PlannerResult.Fail("A group holds eight players including its leader.");
        string visibilityProblem = LfgVisibilityRules.Validate(command.visibility, creator, typed, out string visibilityGuildId);
        if (visibilityProblem != null) return PlannerResult.Fail(visibilityProblem);
        int active = 0;
        foreach (var existing in LFGPostingService.Instance.GetAllPostingSnapshots())
            if (existing.ExpiresAt > DateTime.UtcNow && (owned.ContainsKey(existing.CreatorCharacterId) || SameAccount(existing.CreatorAccountName, accountName))) active++;
        if (active >= 5) return PlannerResult.Fail("You already lead five active plans. Cancel one before creating another.");
        var posting = LFGPostingService.Instance.CreatePosting(creator, new LFGPostingConfig
        {
            ActivityType = (eLFGActivityType)command.activityType, TimeType = eLFGTimeType.Scheduled,
            Objective = command.objective.Trim(), MinLevel = command.minLevel, MaxLevel = command.maxLevel,
            GroupingMode = "roles", NeededRoles = roles, StartTime = start,
            Visibility = command.visibility, VisibilityGuildId = visibilityGuildId
        });
        if (typed)
        {
            posting.DBPosting.CreatorAccountName = accountName;
        }
        posting.DBPosting.CreatorClass = creator.Class;
        posting.DBPosting.CreatorLevel = creator.Level;
        posting.DBPosting.Notes = notes;
        posting.DBPosting.DiscordName = discordName;
        if (end > DateTime.MinValue)
        {
            posting.DBPosting.EndTime = end;
            posting.DBPosting.ExpiresAt = end;
        }
        GameServer.Database.SaveObject(posting.DBPosting);
        LFGPostingService.Instance.RebuildPostingSnapshots();
        return new PlannerResult { success = true, message = "Group planned. Players can now apply in game, on the website or through Discord.", postingId = posting.DBPosting.ObjectId };
    }

    private static PlannerResult Update(LFGPosting posting, Dictionary<string, DbCoreCharacter> owned, PlannerCommand command, bool isOwner)
    {
        if (!isOwner) return PlannerResult.Fail("Only the group leader can edit this plan.");
        if (command == null) return PlannerResult.Fail("Missing request.");

        string objective = command.objective?.Trim() ?? "";
        if (objective.Length == 0 || objective.Length > 100) return PlannerResult.Fail("Describe the plan in 1-100 characters.");
        if (command.activityType < 1 || command.activityType > 10 || !Enum.IsDefined((eLFGActivityType)command.activityType))
            return PlannerResult.Fail("Choose a valid activity.");
        if (command.minLevel < 1 || command.maxLevel > 50 || command.minLevel > command.maxLevel)
            return PlannerResult.Fail("Choose levels 1-50.");
        if (posting.DBPosting.CreatorLevel > 0 && (posting.DBPosting.CreatorLevel < command.minLevel || posting.DBPosting.CreatorLevel > command.maxLevel))
            return PlannerResult.Fail("The group leader's level must remain inside the level range.");

        var now = DateTime.UtcNow;
        if (command.startTime == default) return PlannerResult.Fail("Choose a start time.");
        var start = (command.startTime.Offset == TimeSpan.Zero ? command.startTime : command.startTime.ToUniversalTime()).UtcDateTime;
        if (start < now.AddMinutes(-5) || start > now.AddDays(21)) return PlannerResult.Fail("Choose a start time within the next 21 days.");

        DateTime end;
        if (command.clearEndTime)
        {
            end = DateTime.MinValue;
        }
        else if (command.endTime != default)
        {
            end = (command.endTime.Offset == TimeSpan.Zero ? command.endTime : command.endTime.ToUniversalTime()).UtcDateTime;
        }
        else if (posting.DBPosting.EndTime > DateTime.MinValue)
        {
            // A partial update still preserves the existing duration when the client
            // only sends a new start time.
            end = start + (posting.DBPosting.EndTime - posting.DBPosting.StartTime);
        }
        else
        {
            end = DateTime.MinValue;
        }
        if (end > DateTime.MinValue && (end <= start || end > start.AddHours(24)))
            return PlannerResult.Fail("Choose an end time after the start, at most 24 hours later.");

        string notes = command.notes == null ? posting.DBPosting.Notes?.Trim() ?? "" : command.notes.Trim();
        if (notes.Length > 1000) return PlannerResult.Fail("Keep the details under 1000 characters.");
        string discordName = command.discordName == null ? posting.DBPosting.DiscordName?.Trim() ?? "" : command.discordName.Trim().TrimStart('@');
        if (discordName.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(discordName, @"^[A-Za-z0-9_.]{2,32}(#\d{4})?$"))
            return PlannerResult.Fail("Enter a valid Discord username.");

        bool typedLeader = IsTyped(posting.DBPosting.CreatorCharacterId);
        DbCoreCharacter leader = null;
        if (!typedLeader)
        {
            if (!owned.TryGetValue(posting.DBPosting.CreatorCharacterId ?? "", out leader))
                leader = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
            if (leader == null) return PlannerResult.Fail("The group leader character is no longer available.");
        }
        string visibilityProblem = LfgVisibilityRules.Validate(command.visibility, leader, typedLeader, out string visibilityGuildId);
        if (visibilityProblem != null) return PlannerResult.Fail(visibilityProblem);

        var requestedRoles = command.roles;
        if (requestedRoles == null || requestedRoles.Count == 0 || requestedRoles.Count > 7)
            return PlannerResult.Fail("Add 1-7 available places.");
        var requestedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requestedRoleValues = new HashSet<eLFGClassRole>();
        int slots = 0;
        foreach (var requested in requestedRoles)
        {
            if (requested == null || !Enum.IsDefined(requested.role) || requested.countNeeded < 1 || requested.countNeeded > 7 || !requestedRoleValues.Add(requested.role))
                return PlannerResult.Fail("Choose unique roles with 1-7 places each.");
            slots += requested.countNeeded;
            if (slots > 7) return PlannerResult.Fail("A group holds eight players including its leader.");
            if (!string.IsNullOrEmpty(requested.id))
            {
                if (!requestedIds.Add(requested.id) || FindRole(posting, requested.id) == null)
                    return PlannerResult.Fail("One of the selected roles no longer belongs to this group.");
            }
        }

        var pendingRequestsToReject = new List<DbLfgJoinRequest>();
        foreach (var existingRole in posting.Roles)
        {
            string existingId = existingRole.DBRole.ObjectId;
            var requested = requestedRoles.FirstOrDefault(role => string.Equals(role.id, existingId, StringComparison.OrdinalIgnoreCase));
            if (requested == null)
            {
                bool hasAccepted = false;
                foreach (var request in existingRole.JoinRequests)
                {
                    if (request.IsRejected) continue;
                    if (request.IsAccepted) hasAccepted = true;
                    else pendingRequestsToReject.Add(request);
                }
                if (hasAccepted) return PlannerResult.Fail("A role with an accepted player cannot be removed. Kick that player first.");
            }
            else if (AcceptedCount(existingRole) > requested.countNeeded)
            {
                return PlannerResult.Fail("A role cannot have fewer places than its accepted players.");
            }
        }

        foreach (var role in posting.Roles)
            foreach (var request in role.JoinRequests)
                if (request.IsAccepted && !request.IsRejected && request.Level > 0 &&
                    (request.Level < command.minLevel || command.maxLevel > 0 && request.Level > command.maxLevel))
                    return PlannerResult.Fail("The level range must continue to include every accepted player.");

        posting.DBPosting.Objective = objective;
        posting.DBPosting.ActivityType = command.activityType;
        posting.DBPosting.MinLevel = command.minLevel;
        posting.DBPosting.MaxLevel = command.maxLevel;
        posting.DBPosting.Notes = notes;
        posting.DBPosting.DiscordName = discordName;
        posting.DBPosting.Visibility = command.visibility;
        posting.DBPosting.VisibilityGuildId = visibilityGuildId;
        posting.DBPosting.StartTime = start;
        posting.DBPosting.EndTime = end;
        posting.DBPosting.ExpiresAt = end > DateTime.MinValue
            ? end
            : (start > now ? start : now).AddHours(Math.Max(1, Properties.LFG_POSTING_EXPIRATION_HOURS));

        foreach (var request in pendingRequestsToReject)
        {
            request.RejectedAt = now;
            GameServer.Database.SaveObject(request);
            NotifyRequest(request, $"[LFG] The role for {posting.DBPosting.Objective} was removed by its leader.");
        }

        var updatedRoles = new List<LFGPostingRoleDto>();
        foreach (var requested in requestedRoles)
        {
            var existing = string.IsNullOrEmpty(requested.id) ? null : FindRole(posting, requested.id);
            if (existing == null)
            {
                var dbRole = new DbLfgPostingRole
                {
                    ObjectId = Guid.NewGuid().ToString(), PostingId = posting.DBPosting.ObjectId,
                    Role = requested.role.ToString(), CountNeeded = requested.countNeeded, Dirty = true
                };
                GameServer.Database.AddObject(dbRole);
                existing = new LFGPostingRoleDto { DBRole = dbRole, JoinRequests = new System.Collections.Concurrent.ConcurrentBag<DbLfgJoinRequest>() };
            }
            else
            {
                existing.DBRole.Role = requested.role.ToString();
                existing.DBRole.CountNeeded = requested.countNeeded;
                GameServer.Database.SaveObject(existing.DBRole);
            }
            updatedRoles.Add(existing);
        }
        foreach (var existing in posting.Roles)
        {
            if (!updatedRoles.Contains(existing)) GameServer.Database.DeleteObject(existing.DBRole);
        }
        posting.Roles = updatedRoles;
        GameServer.Database.SaveObject(posting.DBPosting);
        LFGPostingService.Instance.RebuildPostingSnapshots();

        foreach (var role in posting.Roles)
            foreach (var request in role.JoinRequests)
                if (!request.IsRejected)
                    NotifyRequest(request, $"[LFG] {posting.DBPosting.Objective} was updated. New start: {posting.DBPosting.StartTime.ToLocalTime():g}.");

        return new PlannerResult { success = true, message = "Group plan updated.", postingId = posting.DBPosting.ObjectId };
    }

    // Guest browsing exposes only public group details and capacity, never player
    // availability, invitations, applications, character IDs or roster entries.
    public static PlannerResult BrowseForDiscord(ulong discordUserId = 0)
    {
        lock (Sync) return List(new Dictionary<string, DbCoreCharacter>(), null, browseOnly: true, discordUserId: discordUserId);
    }

    private static PlannerResult List(Dictionary<string, DbCoreCharacter> owned, string accountName, bool browseOnly = false, ulong discordUserId = 0)
    {
        var result = new PlannerResult { success = true, characters = new(), postings = new() };
        var characterDetails = new Dictionary<string, DbCoreCharacter>(owned, StringComparer.OrdinalIgnoreCase);
        var realms = new HashSet<int>();
        foreach (var character in owned.Values)
        {
            realms.Add(character.Realm);
            result.characters.Add(DescribeCharacter(character));
        }
        // Guests (Discord browse without a game account) only ever see public groups.
        var viewer = LfgViewer.ForCharacters(accountName, owned.Values);
        foreach (var posting in LFGPostingService.Instance.GetAllPostings())
        {
            if (posting.IsExpired() || (!browseOnly && !realms.Contains(posting.DBPosting.Realm))) continue;
            if (browseOnly ? LfgVisibilityRules.IsRestricted(posting.DBPosting) : !LfgVisibilityRules.CanView(posting, viewer)) continue;
            bool isOwner = IsOwner(owned, accountName, posting.DBPosting);
            int leaderClassId = posting.DBPosting.CreatorClass;
            if (leaderClassId <= 0)
            {
                leaderClassId = posting.GetCreator()?.CharacterClass?.ID ?? 0;
                if (leaderClassId <= 0 && !string.IsNullOrEmpty(posting.DBPosting.CreatorCharacterId))
                    leaderClassId = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId)?.Class ?? 0;
            }
            var item = new PlannerPosting
            {
                id = posting.DBPosting.ObjectId, objective = posting.DBPosting.Objective, leader = posting.DBPosting.CreatorName,
                leaderClassId = leaderClassId, leaderClassName = leaderClassId > 0 ? ClassName(leaderClassId) : null,
                realm = posting.DBPosting.Realm, activity = posting.ActivityType.ToString(), activityCategory = ActivityCategory(posting.ActivityType), minLevel = posting.DBPosting.MinLevel,
                maxLevel = posting.DBPosting.MaxLevel, startTime = new DateTimeOffset(DateTime.SpecifyKind(posting.DBPosting.StartTime, DateTimeKind.Utc)),
                endTime = posting.DBPosting.EndTime > DateTime.MinValue
                    ? new DateTimeOffset(DateTime.SpecifyKind(posting.DBPosting.EndTime, DateTimeKind.Utc))
                    : (DateTimeOffset?)null,
                notes = posting.DBPosting.Notes ?? "", discordName = posting.DBPosting.DiscordName ?? "",
                isOwner = isOwner, leaderOnline = posting.IsOnline(), code = posting.DBPosting.ExternalCode,
                visibility = LfgVisibilityRules.Parse(posting.DBPosting.Visibility) == LfgVisibility.Everyone ? null : LfgVisibilityRules.Describe(posting.DBPosting.Visibility),
                visibilityFlags = posting.DBPosting.Visibility
            };
            foreach (var role in posting.Roles)
            {
                item.roles.Add(new PlannerRole { id = role.DBRole.ObjectId, name = role.DBRole.Role, capacity = role.DBRole.CountNeeded, accepted = AcceptedCount(role) });
                foreach (var request in role.JoinRequests)
                {
                    if (request.IsRejected) continue;
                    bool discordOnly = !string.IsNullOrEmpty(request.DiscordUserId);
                    bool isMine = discordOnly ? discordUserId != 0 && request.DiscordUserId == discordUserId.ToString() :
                        !string.IsNullOrEmpty(accountName) && SameAccount(request.AccountName, accountName);
                    if (browseOnly && !isMine) continue;
                    // Pending applicants are private to themselves and the leader.
                    if (!isOwner && !isMine && !request.IsAccepted) continue;
                    bool typedApplicant = IsTyped(request.CharacterId);
                    DbCoreCharacter character = null;
                    if (typedApplicant) character = new DbCoreCharacter { Name = request.CharacterName, Class = request.ClassId, Level = request.Level };
                    else if (!discordOnly && !characterDetails.TryGetValue(request.CharacterId, out character))
                    {
                        character = BTUtils.GetPlayer(request.CharacterId);
                        characterDetails[request.CharacterId] = character;
                    }
                    item.requests.Add(new PlannerRequest
                    {
                        id = request.ObjectId, characterName = request.CharacterName, role = role.DBRole.Role,
                        classId = character?.Class ?? 0, level = character?.Level ?? 0,
                        className = discordOnly ? "Discord member" : character == null ? "Character unavailable" : ClassName(character.Class),
                        discordOnly = discordOnly,
                        accepted = request.IsAccepted, isMine = isMine, online = request.GetRequestor()?.Client?.IsPlaying == true
                    });
                }
            }
            result.postings.Add(item);
        }
        result.postings.Sort((a, b) => a.startTime.CompareTo(b.startTime));
        if (!browseOnly) AddAvailabilityToBoard(result, owned, accountName, realms);
        return result;
    }

    private static PlannerResult Invite(LFGPosting posting, DbLfgJoinRequest request)
    {
        if (!request.IsAccepted) return PlannerResult.Fail("Reserve this player's place first.");
        var leader = posting.GetCreator();
        var target = request.GetRequestor();
        if (leader?.Client?.IsPlaying != true || target?.Client?.IsPlaying != true) return PlannerResult.Fail("Both planned characters must be in game to send an invite.");
        if (leader.Group != null && leader.Group.Leader != leader) return PlannerResult.Fail("The planned leader must lead the in-game group.");
        if (target.Group != null) return PlannerResult.Fail("That player is already in a group.");
        if (leader.Group != null && leader.Group.MemberCount >= GameServer.ServerRules.GetGroupCap(leader, target)) return PlannerResult.Fail("Your in-game group is full.");
        if (!GameServer.ServerRules.IsAllowedToGroup(leader, target, false)) return PlannerResult.Fail("Those characters cannot group together.");
        target.Out.SendGroupInviteCommand(leader, $"{leader.Name} invites you to join the planned group.");
        return PlannerResult.Ok($"In-game invitation sent to {target.Name}.");
    }

    // Private room for the leader and accepted players. "chat" returns messages after
    // command.since (all when unset); "chat-send" posts command.text first.
    private static PlannerResult Chat(LFGPosting posting, string accountName, bool isOwner, PlannerCommand command)
    {
        string author = isOwner ? posting.DBPosting.CreatorName : null;
        if (author == null)
            foreach (var role in posting.Roles)
                foreach (var request in role.JoinRequests)
                    if (request.IsAccepted && !request.IsRejected && SameAccount(request.AccountName, accountName))
                        author = request.CharacterName;
        if (author == null) return PlannerResult.Fail("Only the leader and accepted players can use the group chat.");
        if (command.action == "chat-send")
        {
            var text = command.text?.Trim() ?? "";
            if (text.Length == 0 || text.Length > 500) return PlannerResult.Fail("Messages are 1–500 characters.");
            GameServer.Database.AddObject(new DbLfgChatMessage
            {
                ObjectId = Guid.NewGuid().ToString(), PostingId = posting.DBPosting.ObjectId, AccountName = accountName,
                AuthorName = author, Text = text, CreatedAt = DateTime.UtcNow
            });
        }
        var rows = GameServer.Database.SelectObjects<DbLfgChatMessage>(DB.Column("PostingId").IsEqualTo(posting.DBPosting.ObjectId));
        var since = command.since == default ? DateTime.MinValue : command.since.UtcDateTime;
        var result = new PlannerResult { success = true, messages = new() };
        foreach (var row in rows.Where(r => r.CreatedAt > since).OrderBy(r => r.CreatedAt).TakeLast(200))
            result.messages.Add(new PlannerChatMessage
            {
                id = row.ObjectId, author = row.AuthorName, text = row.Text, mine = SameAccount(row.AccountName, accountName),
                leader = string.Equals(row.AuthorName, posting.DBPosting.CreatorName, StringComparison.OrdinalIgnoreCase),
                sentAt = new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc))
            });
        return result;
    }

    // A leader or applicant is either one of the account's characters (picked by id, or a typed
    // name that matches one, so in-game messages and invites still work) or typed-in details.
    private static DbCoreCharacter ResolveCharacter(Dictionary<string, DbCoreCharacter> owned, PlannerCommand command, out bool typed, out string error)
    {
        typed = false;
        error = null;
        if (owned.TryGetValue(command.characterId ?? "", out var picked)) return picked;
        var name = command.characterName?.Trim() ?? "";
        if (name.Length < 2 || name.Length > 24 || !name.All(char.IsLetter))
        {
            error = "Enter a character name of 2-24 letters.";
            return null;
        }
        foreach (var character in owned.Values)
            if (string.Equals(character.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                // Keep the real id (for invites and messages) but use the class and level the
                // player typed; their character may have levelled since, or be a different spec.
                if (command.level is < 1 or > 50 || command.classId <= 0) return character;
                return new DbCoreCharacter
                {
                    ObjectId = character.ObjectId, Name = character.Name, AccountName = character.AccountName,
                    Realm = character.Realm, Class = command.classId, Level = command.level,
                    // Guild/alliance visibility reads the guild from this copy when the leader is offline.
                    GuildID = character.GuildID
                };
            }
        var realm = command.classId is > 0 and <= byte.MaxValue && Enum.IsDefined((eCharacterClass)command.classId)
            ? DOL.GS.Bots.BotRoles.RealmOf((eCharacterClass)command.classId) : eRealm.None;
        if (realm == eRealm.None)
        {
            error = "Choose a class.";
            return null;
        }
        if (command.level < 1 || command.level > 50)
        {
            error = "Enter a level from 1 to 50.";
            return null;
        }
        typed = true;
        return new DbCoreCharacter
        {
            ObjectId = "typed:" + Guid.NewGuid().ToString("N"), Name = char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant(),
            Class = command.classId, Level = command.level, Realm = (int)realm
        };
    }

    internal static bool IsTyped(string characterId) => characterId?.StartsWith("typed:", StringComparison.Ordinal) == true;

    internal static bool IsOwner(Dictionary<string, DbCoreCharacter> owned, string accountName, DbLfgPosting posting) =>
        owned.ContainsKey(posting.CreatorCharacterId ?? "") ||
        !string.IsNullOrEmpty(accountName) && SameAccount(posting.CreatorAccountName, accountName);

    private static bool SameAccount(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string ClassName(int classId) => classId is >= 0 and <= byte.MaxValue
        ? Enum.GetName((eCharacterClass)classId) ?? "Unknown class" : "Unknown class";
    private static PlannerCharacter DescribeCharacter(DbCoreCharacter character)
    {
        string guildId = ClientService.Instance.GetPlayerByID(character.ObjectId)?.GuildID ?? character.GuildID;
        var guild = GuildMgr.GetGuildByGuildID(guildId);
        return new()
        {
            id = character.ObjectId, name = character.Name, level = character.Level,
            classId = character.Class, className = ClassName(character.Class), realm = character.Realm,
            guildName = guild?.Name, inAlliance = guild?.alliance != null
        };
    }
    private static void NotifyCharacter(string characterId, string message)
    {
        if (string.IsNullOrEmpty(characterId) || IsTyped(characterId)) return;
        try
        {
            var player = ClientService.Instance.GetPlayerByID(characterId);
            if (player?.Client?.IsPlaying == true) player.Out.SendMessage(message, eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
            else GameServer.Database.AddObject(new DBPendingIngameMessage
            {
                ObjectId = Guid.NewGuid().ToString(), OwnerID = characterId, Category = "lfg_request", Message = message, CreatedAt = DateTime.UtcNow
            });
            var character = BTUtils.GetPlayer(characterId);
            if (character == null || !Services.DiscordRuntimeSettings.NotificationsEnabled) return;
            var settings = GameServer.Database.FindObjectByKey<DBAccountSettings>(character.AccountName);
            if (!string.IsNullOrEmpty(settings?.DiscordID)) _ = DiscordGatewayService.SendDirectMessage(settings.DiscordID, message);
        }
        catch (Exception exception)
        {
            Logging.LoggerManager.Create(typeof(GroupPlannerService)).Error("Failed to deliver a group planner notification", exception);
        }
    }
    private static LFGPostingRoleDto FindRole(LFGPosting posting, string id)
    {
        foreach (var role in posting.Roles) if (role.DBRole.ObjectId == id) return role;
        return null;
    }
    private static int AcceptedCount(LFGPostingRoleDto role)
    {
        int count = 0;
        foreach (var request in role.JoinRequests) if (request.IsAccepted && !request.IsRejected) count++;
        return count;
    }
}

public sealed class PlannerCommand
{
    public string action { get; set; } = "list";
    public string postingId { get; set; }
    public string characterId { get; set; }
    public string characterName { get; set; }
    public int classId { get; set; }
    public int level { get; set; }
    public string roleId { get; set; }
    public string requestId { get; set; }
    public string objective { get; set; }
    public int activityType { get; set; } = 2;
    public int minLevel { get; set; } = 1;
    public int maxLevel { get; set; } = 50;
    public DateTimeOffset startTime { get; set; }
    public DateTimeOffset endTime { get; set; }
    public bool clearEndTime { get; set; }
    public string notes { get; set; }
    public string discordName { get; set; }
    public string text { get; set; }
    public DateTimeOffset since { get; set; }
    public int realm { get; set; }
    public string availabilityId { get; set; }
    public string invitationId { get; set; }
    public List<CreateLFGPostingNeededRoleDto> roles { get; set; }
    // LfgVisibility flags; 0 lists the group for everyone.
    public int visibility { get; set; }
}
public sealed class PlannerResult
{
    public bool success { get; set; }
    public string error { get; set; }
    public string message { get; set; }
    public string postingId { get; set; }
    public List<PlannerCharacter> characters { get; set; }
    public List<PlannerPosting> postings { get; set; }
    public List<PlannerAvailability> availability { get; set; } = new();
    public List<PlannerInvitation> invitations { get; set; } = new();
    public List<PlannerChatMessage> messages { get; set; }
    public static PlannerResult Fail(string error) => new() { error = error };
    public static PlannerResult Ok(string message) => new() { success = true, message = message };
}
public sealed class PlannerPosting
{
    public string id { get; set; }
    public string objective { get; set; }
    public string leader { get; set; }
    public int leaderClassId { get; set; }
    public string leaderClassName { get; set; }
    public string activity { get; set; }
    public string activityCategory { get; set; }
    public string code { get; set; }
    public int realm { get; set; }
    public int minLevel { get; set; }
    public int maxLevel { get; set; }
    public DateTimeOffset startTime { get; set; }
    public DateTimeOffset? endTime { get; set; }
    public string notes { get; set; }
    public string discordName { get; set; }
    public bool isOwner { get; set; }
    public bool leaderOnline { get; set; }
    // "Friends", "Guild, Alliance"...; null for public groups.
    public string visibility { get; set; }
    public int visibilityFlags { get; set; }
    public List<PlannerRole> roles { get; set; } = new();
    public List<PlannerRequest> requests { get; set; } = new();
}
public sealed class PlannerRole
{
    public string id { get; set; }
    public string name { get; set; }
    public int capacity { get; set; }
    public int accepted { get; set; }
}
public sealed class PlannerRequest
{
    public string id { get; set; }
    public string characterName { get; set; }
    public int classId { get; set; }
    public string className { get; set; }
    public int level { get; set; }
    public string role { get; set; }
    public bool discordOnly { get; set; }
    public bool accepted { get; set; }
    public bool isMine { get; set; }
    public bool online { get; set; }
}

public sealed class PlannerCharacter : AccountCharacterDto
{
    public string className { get; set; }
    public string guildName { get; set; }
    public bool inAlliance { get; set; }
}

public sealed class PlannerChatMessage
{
    public string id { get; set; }
    public string author { get; set; }
    public string text { get; set; }
    public bool mine { get; set; }
    public bool leader { get; set; }
    public DateTimeOffset sentAt { get; set; }
}
