using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&gathering",
        ePrivLevel.Player,
        "Gathering management commands",
        "/gathering list",
        "/gathering apply <code>")]
    public class GatheringCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (!ScheduledLfgGroupCommands.Handle(client, args, this))
            {
                DisplaySyntax(client);
            }
        }
    }

    internal static class ScheduledLfgGroupCommands
    {
        public static bool Handle(GameClient client, string[] args, AbstractCommandHandler commandHandler)
        {
            if (args.Length < 2)
            {
                return false;
            }

            if (args[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                ListScheduledGroups(client, commandHandler);
                return true;
            }

            if (args.Length < 3 || !args[1].Equals("apply", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string code = args[2];
            if (code.Length != 5 || !code.All(char.IsDigit))
            {
                commandHandler.DisplayMessage(client, "The LFG code must be a 5-digit number.");
                return true;
            }

            var player = client.Player;
            var posting = LFGPostingService.Instance.GetAllPostings()
                .FirstOrDefault(p => p.DBPosting.ExternalCode == code);

            if (posting == null)
            {
                commandHandler.DisplayMessage(client, $"No active LFG posting found with code {code}.");
                return true;
            }

            var role = posting.Roles.FirstOrDefault(r => r.DBRole.CountNeeded > r.JoinRequests.Count(q => q.IsAccepted && !q.IsRejected));
            var result = GroupPlannerService.Execute(client.Account.Name, new PlannerCommand
            {
                action = "apply", postingId = posting.DBPosting.ObjectId,
                characterId = player.InternalID, roleId = role?.DBRole.ObjectId
            });
            commandHandler.DisplayMessage(client, result.success ? result.message : result.error);
            return true;
        }

        private static void ListScheduledGroups(GameClient client, AbstractCommandHandler commandHandler)
        {
            var realm = client.Player.Realm;
            var viewer = LfgViewer.ForPlayer(client.Player);
            var scheduledPostings = LFGPostingService.Instance.GetAllPostings()
                .Where(p => !p.IsExpired() && p.TimeType == eLFGTimeType.Scheduled &&
                    (p.DBPosting.Realm == 0 || (eRealm)p.DBPosting.Realm == realm) &&
                    LfgVisibilityRules.CanView(p, viewer))
                .OrderBy(p => p.DBPosting.StartTime)
                .ToList();

            if (scheduledPostings.Count == 0)
            {
                commandHandler.DisplayMessage(client, "There are no scheduled groups for your realm.");
                return;
            }

            commandHandler.DisplayMessage(client, "Upcoming Scheduled Groups:");
            foreach (var posting in scheduledPostings)
            {
                string activity = ((eLFGActivityType)posting.DBPosting.ActivityType).ToString();
                string time = posting.DBPosting.StartTime.ToLocalTime().ToString("MMM dd HH:mm");
                string leader = posting.DBPosting.CreatorName;
                string code = posting.DBPosting.ExternalCode;
                string objective = string.IsNullOrWhiteSpace(posting.DBPosting.Objective) ? "" : $" - {posting.DBPosting.Objective}";

                commandHandler.DisplayMessage(client, $"[{code}] {time} | {activity} (Leader: {leader}){objective}");
            }
            commandHandler.DisplayMessage(client, "Use '/gathering apply <code>' to request to join a group.");
        }
    }
}
