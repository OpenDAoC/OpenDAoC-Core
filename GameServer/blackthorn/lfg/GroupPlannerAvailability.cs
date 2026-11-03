using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS;

public static partial class GroupPlannerService
{
    public static string ActivityCategory(eLFGActivityType activity) => activity switch
    {
        eLFGActivityType.RvR or eLFGActivityType.Thidranki or eLFGActivityType.KeepSiege or eLFGActivityType.RelicRaid => "RvR",
        eLFGActivityType.PvELeveling or eLFGActivityType.DragonRaid or eLFGActivityType.DarknessFalls or eLFGActivityType.Questing => "PvE",
        _ => "PvE / RvR"
    };

    private static bool MatchesAvailability(DbLfgAvailability availability, LFGPosting posting) =>
        availability.EndTime > DateTime.UtcNow && !posting.IsExpired() &&
        availability.Realm == posting.DBPosting.Realm &&
        posting.DBPosting.StartTime >= availability.StartTime && posting.DBPosting.StartTime < availability.EndTime &&
        (availability.ActivityType == 0 || ActivityCategory(posting.ActivityType) == (availability.ActivityType == 1 ? "RvR" : "PvE"));

    private static bool EligibleForAvailability(DbCoreCharacter character, DbLfgAvailability availability) =>
        character.Realm == availability.Realm && SameAccount(character.AccountName, availability.AccountName) &&
        (string.IsNullOrEmpty(availability.CharacterId) || character.ObjectId == availability.CharacterId);

    private static bool EligibleForPosting(DbCoreCharacter character, LFGPosting posting) =>
        character.Realm == posting.DBPosting.Realm && character.Level >= posting.DBPosting.MinLevel &&
        (posting.DBPosting.MaxLevel == 0 || character.Level <= posting.DBPosting.MaxLevel);

    private static bool HasApplication(LFGPosting posting, string accountName)
    {
        foreach (var role in posting.Roles)
            foreach (var request in role.JoinRequests)
                if (!request.IsRejected && SameAccount(request.AccountName, accountName)) return true;
        return false;
    }

    private static PlannerResult ExecuteAvailability(string accountName, Dictionary<string, DbCoreCharacter> owned, PlannerCommand command)
    {
        var now = DateTime.UtcNow;
        if (command.action == "set-availability")
        {
            var start = command.startTime.UtcDateTime;
            if (start < now.AddMinutes(-5) || start > now.AddDays(21))
                return PlannerResult.Fail("Choose a time within the next 21 days.");
            // "From" listings get a bounded six-hour window when no end is supplied.
            var end = command.endTime == default ? start.AddHours(6) : command.endTime.UtcDateTime;
            if (end <= start || end > start.AddHours(24))
                return PlannerResult.Fail("Choose a time within the next 21 days and a window of up to 24 hours.");
            if (command.activityType < 0 || command.activityType > 2) return PlannerResult.Fail("Choose PvE, RvR or either.");
            string characterId = command.characterId ?? "";
            int realm = command.realm;
            if (characterId.Length > 0)
            {
                if (!owned.TryGetValue(characterId, out var character)) return PlannerResult.Fail("Choose one of your characters.");
                realm = character.Realm;
            }
            bool hasRealm = false;
            foreach (var character in owned.Values) if (character.Realm == realm && realm >= 1 && realm <= 3) hasRealm = true;
            if (!hasRealm) return PlannerResult.Fail("Choose a realm where you have a character.");
            int count = 0;
            foreach (var existing in GameServer.Database.SelectObjects<DbLfgAvailability>(DB.Column("AccountName").IsEqualTo(accountName)))
                if (existing.EndTime > now) count++;
            if (count >= 5) return PlannerResult.Fail("You already have five availability listings. Remove one first.");
            var availability = new DbLfgAvailability
            {
                ObjectId = Guid.NewGuid().ToString(), AccountName = accountName, CharacterId = characterId,
                Realm = realm, ActivityType = command.activityType, StartTime = start, EndTime = end
            };
            if (!GameServer.Database.AddObject(availability)) return PlannerResult.Fail("Could not save your availability. Please try again.");
            return PlannerResult.Ok("Availability posted. Leaders can invite you; you choose whether to accept.");
        }
        if (command.action is "accept-offer" or "decline-offer")
        {
            var invitation = GameServer.Database.FindObjectByKey<DbLfgPlannerInvitation>(command.invitationId ?? "");
            if (invitation == null || invitation.ExpiresAt <= now) return PlannerResult.Fail("This invitation has expired or been answered.");
            bool recipient = SameAccount(invitation.RecipientAccount, accountName);
            if (!recipient && (command.action != "decline-offer" || !SameAccount(invitation.LeaderAccount, accountName)))
                return PlannerResult.Fail("This invitation is not yours.");
            if (command.action == "decline-offer")
            {
                invitation.ExpiresAt = now;
                GameServer.Database.SaveObject(invitation);
                return PlannerResult.Ok(recipient ? "Invitation declined." : "Invitation withdrawn.");
            }
            var availability = GameServer.Database.FindObjectByKey<DbLfgAvailability>(invitation.AvailabilityId);
            var posting = LFGPostingService.Instance.GetPostingById(invitation.PostingId);
            if (availability == null || posting == null || !MatchesAvailability(availability, posting) ||
                !SameAccount(availability.AccountName, accountName)) return PlannerResult.Fail("This availability or group is no longer active.");
            var leader = BTUtils.GetPlayer(posting.DBPosting.CreatorCharacterId);
            if (leader == null || !SameAccount(leader.AccountName, invitation.LeaderAccount))
                return PlannerResult.Fail("The group leader changed. Ask the new leader for an invitation.");
            if (!owned.TryGetValue(command.characterId ?? "", out var character) ||
                !EligibleForAvailability(character, availability) || !EligibleForPosting(character, posting))
                return PlannerResult.Fail("Choose an eligible character for this invitation.");
            if (owned.ContainsKey(posting.DBPosting.CreatorCharacterId) || HasApplication(posting, accountName))
                return PlannerResult.Fail("You already lead, applied to or reserved a place in this group.");
            var role = FindRole(posting, invitation.PostingRoleId);
            if (role == null || AcceptedCount(role) >= role.DBRole.CountNeeded)
                return PlannerResult.Fail("There are no places left for this invitation. No place has been reserved.");
            var join = new DbLfgJoinRequest
            {
                ObjectId = Guid.NewGuid().ToString(), PostingId = posting.DBPosting.ObjectId,
                PostingRoleId = role.DBRole.ObjectId, CharacterId = character.ObjectId,
                CharacterName = character.Name, AccountName = accountName, CreatedAt = now, AcceptedAt = now
            };
            if (!GameServer.Database.AddObject(join)) return PlannerResult.Fail("Could not reserve your place. Please try again.");
            role.JoinRequests.Add(join);
            invitation.ExpiresAt = now;
            availability.EndTime = now;
            GameServer.Database.SaveObject(invitation);
            GameServer.Database.SaveObject(availability);
            LFGPostingService.Instance.RebuildPostingSnapshots();
            NotifyCharacter(posting.DBPosting.CreatorCharacterId, $"[LFG] {character.Name} accepted your invitation to {posting.DBPosting.Objective}.");
            NotifyCharacter(character.ObjectId, $"[LFG] Your place in {posting.DBPosting.Objective} is reserved. Open /grp -> Planner for details.");
            return new PlannerResult { success = true, postingId = posting.DBPosting.ObjectId, message = "Invitation accepted. Your place is reserved and this availability listing is closed." };
        }

        var listing = GameServer.Database.FindObjectByKey<DbLfgAvailability>(command.availabilityId ?? "");
        if (listing == null || listing.EndTime <= now) return PlannerResult.Fail("This availability listing has expired or closed.");
        if (command.action == "cancel-availability")
        {
            if (!SameAccount(listing.AccountName, accountName)) return PlannerResult.Fail("You can only remove your own availability.");
            listing.EndTime = now;
            GameServer.Database.SaveObject(listing);
            return PlannerResult.Ok("Availability removed. Invitations for this listing are closed too.");
        }

        var group = LFGPostingService.Instance.GetPostingById(command.postingId);
        if (group == null || !owned.ContainsKey(group.DBPosting.CreatorCharacterId)) return PlannerResult.Fail("Choose a group you lead.");
        if (SameAccount(listing.AccountName, accountName)) return PlannerResult.Fail("You cannot invite yourself.");
        if (!MatchesAvailability(listing, group)) return PlannerResult.Fail("The group must match this player's realm, activity and available time.");
        var targetRole = FindRole(group, command.roleId);
        if (targetRole == null || AcceptedCount(targetRole) >= targetRole.DBRole.CountNeeded) return PlannerResult.Fail("This group has no place available for this invitation.");
        if (HasApplication(group, listing.AccountName)) return PlannerResult.Fail("This player already has an application or reservation in your group.");
        string notifyCharacter = null;
        foreach (var character in GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(listing.AccountName)))
            if (EligibleForAvailability(character, listing) && EligibleForPosting(character, group)) { notifyCharacter = character.ObjectId; break; }
        if (notifyCharacter == null) return PlannerResult.Fail("This player has no eligible character for your group.");
        foreach (var existing in GameServer.Database.SelectObjects<DbLfgPlannerInvitation>(DB.Column("PostingId").IsEqualTo(command.postingId)))
            if (existing.ExpiresAt > now && SameAccount(existing.RecipientAccount, listing.AccountName))
            {
                var previous = GameServer.Database.FindObjectByKey<DbLfgAvailability>(existing.AvailabilityId);
                if (previous?.EndTime > now) return PlannerResult.Fail("You already invited this player to this group.");
            }
        if (!GameServer.Database.AddObject(new DbLfgPlannerInvitation
        {
            ObjectId = Guid.NewGuid().ToString(), AvailabilityId = listing.ObjectId, PostingId = group.DBPosting.ObjectId,
            PostingRoleId = targetRole.DBRole.ObjectId, RecipientAccount = listing.AccountName, LeaderAccount = accountName,
            ExpiresAt = listing.EndTime
        })) return PlannerResult.Fail("Could not send the invitation. Please try again.");
        NotifyCharacter(notifyCharacter, $"[LFG] {group.DBPosting.CreatorName} invited you to {group.DBPosting.Objective}. Accept in /grp -> Planner -> My plans or {DiscordGroupPlanner.WebsiteUrl}?view=mine. A place is reserved only after you accept.");
        return PlannerResult.Ok("Invitation sent. The player must accept before a place is reserved.");
    }

    private static void AddAvailabilityToBoard(PlannerResult result, Dictionary<string, DbCoreCharacter> owned, string accountName, HashSet<int> realms)
    {
        var now = DateTime.UtcNow;
        var active = new Dictionary<string, DbLfgAvailability>();
        var accountCharacters = new Dictionary<string, List<DbCoreCharacter>>(StringComparer.OrdinalIgnoreCase)
        {
            [accountName] = new List<DbCoreCharacter>(owned.Values)
        };
        // Cold, user-requested board read. Query only unexpired rows and reuse each account's character lookup.
        foreach (var listing in GameServer.Database.SelectObjects<DbLfgAvailability>(DB.Column("EndTime").IsGreaterThan(now)))
        {
            if (!realms.Contains(listing.Realm)) continue;
            if (!accountCharacters.TryGetValue(listing.AccountName, out var characters))
            {
                characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(listing.AccountName));
                accountCharacters[listing.AccountName] = characters;
            }
            var item = new PlannerAvailability
            {
                id = listing.ObjectId, realm = listing.Realm, activityCategory = listing.ActivityType == 0 ? "PvE / RvR" : listing.ActivityType == 1 ? "RvR" : "PvE",
                startTime = Utc(listing.StartTime), endTime = Utc(listing.EndTime), isMine = SameAccount(listing.AccountName, accountName),
                anyCharacter = string.IsNullOrEmpty(listing.CharacterId)
            };
            foreach (var character in characters)
                if (EligibleForAvailability(character, listing)) item.characters.Add(DescribeCharacter(character));
            if (item.characters.Count == 0) continue;
            active[listing.ObjectId] = listing;
            result.availability.Add(item);
        }
        result.availability.Sort((a, b) => a.startTime.CompareTo(b.startTime));
        var invitations = GameServer.Database.SelectObjects<DbLfgPlannerInvitation>(DB.Column("RecipientAccount").IsEqualTo(accountName));
        invitations.AddRange(GameServer.Database.SelectObjects<DbLfgPlannerInvitation>(DB.Column("LeaderAccount").IsEqualTo(accountName)));
        foreach (var invitation in invitations)
        {
            if (invitation.ExpiresAt <= now || !active.TryGetValue(invitation.AvailabilityId, out var listing)) continue;
            var posting = LFGPostingService.Instance.GetPostingById(invitation.PostingId);
            if (posting == null || !MatchesAvailability(listing, posting)) continue;
            var role = FindRole(posting, invitation.PostingRoleId);
            if (role == null) continue;
            var creator = BTUtils.GetPlayer(posting.DBPosting.CreatorCharacterId);
            if (creator == null || !SameAccount(creator.AccountName, invitation.LeaderAccount)) continue;
            result.invitations.Add(new PlannerInvitation
            {
                id = invitation.ObjectId, availabilityId = listing.ObjectId, postingId = invitation.PostingId,
                roleId = invitation.PostingRoleId, role = role.DBRole.Role, isRecipient = SameAccount(invitation.RecipientAccount, accountName)
            });
        }
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

public sealed class PlannerAvailability
{
    public string id { get; set; }
    public int realm { get; set; }
    public string activityCategory { get; set; }
    public DateTimeOffset startTime { get; set; }
    public DateTimeOffset endTime { get; set; }
    public bool isMine { get; set; }
    public bool anyCharacter { get; set; }
    public List<PlannerCharacter> characters { get; set; } = new();
}

public sealed class PlannerInvitation
{
    public string id { get; set; }
    public string availabilityId { get; set; }
    public string postingId { get; set; }
    public string roleId { get; set; }
    public string role { get; set; }
    public bool isRecipient { get; set; }
}
