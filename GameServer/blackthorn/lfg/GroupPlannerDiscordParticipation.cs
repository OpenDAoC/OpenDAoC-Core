using System;
using DOL.Database;

namespace DOL.GS;

public static partial class GroupPlannerService
{
    private static PlannerResult ExecuteDiscordParticipant(ulong userId, string displayName, PlannerCommand command)
    {
        if (userId == 0 || command == null) return PlannerResult.Fail("Invalid Discord request.");
        lock (Sync)
        {
            if (command.action == "list") return BrowseForDiscord(userId);
            var posting = LFGPostingService.Instance.GetPostingById(command.postingId);
            if (posting == null || posting.IsExpired()) return PlannerResult.Fail("This group has closed or expired.");
            string identity = userId.ToString();
            if (command.action == "withdraw")
            {
                foreach (var role in posting.Roles)
                    foreach (var request in role.JoinRequests)
                    {
                        if (request.ObjectId != command.requestId || request.DiscordUserId != identity || request.IsRejected) continue;
                        request.AcceptedAt = default;
                        request.RejectedAt = DateTime.UtcNow;
                        GameServer.Database.SaveObject(request);
                        LFGPostingService.Instance.RebuildPostingSnapshots();
                        return PlannerResult.Ok("Your application or reservation was withdrawn.");
                    }
                return PlannerResult.Fail("You can only withdraw your own application.");
            }
            if (command.action != "apply") return PlannerResult.Fail("This action requires the group leader.");
            // A Discord identity alone cannot prove friendship or guild membership.
            if (LfgVisibilityRules.IsRestricted(posting.DBPosting)) return PlannerResult.Fail("This group has closed or expired.");
            foreach (var role in posting.Roles)
                foreach (var request in role.JoinRequests)
                    if (request.DiscordUserId == identity && !request.IsRejected)
                        return PlannerResult.Fail("You already have an application or reservation in this group.");
            var target = FindRole(posting, command.roleId);
            if (target == null) return PlannerResult.Fail("Choose an available place.");
            if (AcceptedCount(target) >= target.DBRole.CountNeeded) return PlannerResult.Fail("This group is full.");
            var name = string.IsNullOrWhiteSpace(displayName) ? "Discord member" : displayName.Trim();
            if (name.Length > 80) name = name[..80];
            var join = new DbLfgJoinRequest
            {
                ObjectId = Guid.NewGuid().ToString(), PostingId = posting.DBPosting.ObjectId,
                PostingRoleId = target.DBRole.ObjectId, DiscordUserId = identity,
                CharacterId = "", AccountName = "", CharacterName = name,
                CreatedAt = DateTime.UtcNow,
                // Discord-only participants always need leader approval because character
                // eligibility is self-arranged rather than verified against a game account.
                AcceptedAt = default
            };
            GameServer.Database.AddObject(join);
            target.JoinRequests.Add(join);
            LFGPostingService.Instance.RebuildPostingSnapshots();
            NotifyCharacter(posting.DBPosting.CreatorCharacterId, $"[LFG] {name} applied through Discord. Review their application in the planner.");
            return PlannerResult.Ok("Application sent using your Discord identity. The leader will review it; arrange your character with them.");
        }
    }

    private static void NotifyRequest(DbLfgJoinRequest request, string message)
    {
        if (!string.IsNullOrEmpty(request.DiscordUserId))
        {
            if (Services.DiscordRuntimeSettings.NotificationsEnabled)
                _ = DiscordGatewayService.SendDirectMessage(request.DiscordUserId, message);
        }
        else NotifyCharacter(request.CharacterId, message);
    }
}
