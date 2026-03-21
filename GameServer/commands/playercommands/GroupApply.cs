using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&activity",
        new string[] { "&activity" },
        ePrivLevel.Player,
        "Activity management commands",
        "/activity apply <code>")]
    public class FindActivityCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (args[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                ListScheduledGroups(client);
                return;
            }

            if (args.Length < 3 || !args[1].Equals("apply", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

            string code = args[2];
            if (code.Length != 5 || !code.All(char.IsDigit))
            {
                DisplayMessage(client, "The LFG code must be a 5-digit number.");
                return;
            }

            var player = client.Player;
            var posting = LFGPostingService.Instance.GetAllPostings()
                .FirstOrDefault(p => p.DBPosting.ExternalCode == code);

            if (posting == null)
            {
                DisplayMessage(client, $"No active LFG posting found with code {code}.");
                return;
            }

            // Check if player is already in the group
            if (posting.GroupMemberIds.Contains(player.InternalID))
            {
                DisplayMessage(client, "You are already in this group.");
                return;
            }

            // Default to the first available role for now, or "Any" if no roles defined
            var role = posting.Roles.FirstOrDefault();
            if (role == null)
            {
                DisplayMessage(client, "This posting has no roles defined.");
                return;
            }

            // We need to call the logic in RequestToJoinRole or LFGPostingService
            // Since RequestToJoinRole is an API handler, let's see if we can reuse logic
            // For now, let's manually trigger the notification logic we just added
            
            try 
            {
                // Create the join request in DB
                var request = new DbLfgJoinRequest()
                {
                    ObjectId = Guid.NewGuid().ToString(),
                    PostingId = posting.DBPosting.ObjectId,
                    CharacterId = player.InternalID,
                    CharacterName = player.Name,
                    AccountName = client.Account.Name,
                    PostingRoleId = role.DBRole.ObjectId,
                    CreatedAt = DateTime.UtcNow,
                    Dirty = true
                };
                GameServer.Database.AddObject(request);
                role.JoinRequests.Add(request);

                // Notify the leader (reusing the logic we added to RequestToJoinRole)
                // Since NotifyLeaderOfJoinRequest is private in RequestToJoinRole, 
                // we should probably move it to LFGPostingService for reuse.
                // But for a quick implementation, I'll duplicate the notification call here
                // or better, I'll make it public in RequestToJoinRole.
                
                // Let's assume we'll make it public or move it.
                // For now, I'll just send the message directly here to satisfy the requirement.
                
                var leaderCharacter = GameServer.Database.FindObjectByKey<DbCoreCharacter>(posting.DBPosting.CreatorCharacterId);
                if (leaderCharacter != null)
                {
                    string message = $"[LFG] {player.Name} (L{player.Level}) has requested to join your group via code {code} for the {role.DBRole.Role} role.";
                    
                    var leaderPlayer = ClientService.Instance.GetClientFromAccountName(leaderCharacter.AccountName)?.Player;
                    if (leaderPlayer != null)
                    {
                        leaderPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        var notification = new DBPendingIngameMessage
                        {
                            ObjectId = Guid.NewGuid().ToString(),
                            OwnerID = leaderCharacter.ObjectId,
                            Category = "lfg_request",
                            Message = message,
                            CreatedAt = DateTime.UtcNow,
                            Dirty = true
                        };
                        GameServer.Database.AddObject(notification);
                    }

                    // Discord
                    var accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(leaderCharacter.AccountName);
                    if (accountSettings != null && !string.IsNullOrEmpty(accountSettings.DiscordID))
                    {
                        System.Threading.Tasks.Task.Run(async () =>
                        {
                            await DiscordGatewayService.SendDirectMessage(accountSettings.DiscordID, message);
                        });
                    }
                }

                DisplayMessage(client, $"Successfully applied to {posting.DBPosting.CreatorName}'s group (Code: {code}).");
            }
            catch (Exception ex)
            {
                DisplayMessage(client, "An error occurred while applying to the group.");
            }
        }

        private void ListScheduledGroups(GameClient client)
        {
            var realm = client.Player.Realm;
            var scheduledPostings = LFGPostingService.Instance.GetAllPostings()
                .Where(p => !p.IsExpired() && p.TimeType == eLFGTimeType.Scheduled && (eRealm)p.DBPosting.Realm == realm)
                .OrderBy(p => p.DBPosting.StartTime)
                .ToList();

            if (scheduledPostings.Count == 0)
            {
                DisplayMessage(client, "There are no scheduled groups for your realm.");
                return;
            }

            DisplayMessage(client, "Upcoming Scheduled Groups:");
            foreach (var posting in scheduledPostings)
            {
                string activity = ((eLFGActivityType)posting.DBPosting.ActivityType).ToString();
                string time = posting.DBPosting.StartTime.ToLocalTime().ToString("MMM dd HH:mm");
                string leader = posting.DBPosting.CreatorName;
                string code = posting.DBPosting.ExternalCode;
                string objective = string.IsNullOrWhiteSpace(posting.DBPosting.Objective) ? "" : $" - {posting.DBPosting.Objective}";

                DisplayMessage(client, $"[{code}] {time} | {activity} (Leader: {leader}){objective}");
            }
            DisplayMessage(client, "Use '/group apply <code>' to request to join a group.");
        }
    }
}
