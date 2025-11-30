/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Command handler for /lfgpost - LFG Posting Board commands
    /// </summary>
    [CmdAttribute(
        "&lfgpost",
        ePrivLevel.Player,
        "Manage LFG postings",
        "/lfgpost help - Show all commands",
        "/lfgpost quick [activity] - Quick create posting with defaults",
        "/lfgpost cancel - Cancel your active posting",
        "/lfgpost list [filter] - Browse postings",
        "/lfgpost join <id> - Request to join a posting",
        "/lfgpost info - View your posting details",
        "/lfgpost requests - View pending join requests",
        "/lfgpost accept <player> - Accept a join request",
        "/lfgpost deny <player> - Deny a join request",
        "/lfgpost refresh - Extend posting expiration",
        "/lfgpost update objective <text> - Update objective",
        "/lfgpost update roles <roles> - Update needed roles")]
    public class LFGPostCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            GamePlayer player = client.Player;

            if (args.Length < 2)
            {
                DisplayHelp(player);
                return;
            }

            string subcommand = args[1].ToLower();

            try
            {
                switch (subcommand)
                {
                    case "help":
                        DisplayHelp(player);
                        break;
                    case "quick":
                        HandleQuickCreate(player, args);
                        break;
                    case "cancel":
                        HandleCancel(player);
                        break;
                    case "list":
                        HandleList(player, args);
                        break;
                    case "join":
                        //HandleJoin(player, args);
                        break;
                    case "info":
                        HandleInfo(player);
                        break;
                    case "requests":
                       // HandleRequests(player);
                        break;
                    case "accept":
                        HandleAccept(player, args);
                        break;
                    case "deny":
                        //HandleDeny(player, args);
                        break;
                    case "refresh":
                        HandleRefresh(player);
                        break;
                    case "update":
                        HandleUpdate(player, args);
                        break;
                    default:
                        player.Out.SendMessage($"Unknown command: /lfgpost {subcommand}. Use /lfgpost help for available commands.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        break;
                }
            }
            catch (Exception ex)
            {
                player.Out.SendMessage("An error occurred processing your command. Please try again.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Error($"[LFGPost Command] Error: {ex.Message}", ex);
            }
        }

        #region Command Handlers

        private void HandleQuickCreate(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: /lfgpost quick [activity]",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Example: /lfgpost quick rvr",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Check if player already has a posting
            var existing = LFGPostingService.Instance.GetPlayerPosting(player);
            if (existing != null)
            {
                player.Out.SendMessage($"You already have an active {existing.ActivityType} posting. Cancel it first with /lfgpost cancel",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string activityInput = args[2].ToLower();
            eLFGActivityType activityType = ParseActivityType(activityInput);

            // Create config with smart defaults
            var config = new LFGPostingConfig
            {
                ActivityType = activityType,
                GroupSize = eLFGGroupSize.Full,
                TimeType = eLFGTimeType.Live, // Quick create is always for live groups
                Objective = null,
                NeededRoles = new(),//  new HashSet<eLFGClassRole> { eLFGClassRole.Any },
                MinLevel = Math.Max(1, player.Level - 5),
                MaxLevel = Math.Min(50, player.Level + 5),
                AutosplitCoins = true,
                AutosplitLoot = true
            };

            // Auto-set level range for Thidranki
            if (activityType == eLFGActivityType.Thidranki)
            {
                config.MinLevel = 10;
                config.MaxLevel = 35;
            }

            var character = player.Client?.Account?.GetCharacter(player.InternalID);
            if (character == null)
            {
                player.Out.SendMessage("Failed to retrieve character data.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var posting = LFGPostingService.Instance.CreatePosting(character, config);

            if (posting == null)
            {
                player.Out.SendMessage("Failed to create posting. You may already have an active posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var expiresIn = (int)(posting.ExpiresAt - DateTime.Now).TotalMinutes;
            player.Out.SendMessage($"Quick posting created for {posting.ActivityType}!",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Group Size: Full (8), Level Range: {config.MinLevel}-{config.MaxLevel}, Autosplit: On",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Posting ID: {posting.PostingId.Substring(0, 8)}... | Expires in {expiresIn} minutes",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void HandleCancel(GamePlayer player)
        {
            var posting = LFGPostingService.Instance.GetPlayerPosting(player);
            if (posting == null)
            {
                player.Out.SendMessage("You don't have an active posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (LFGPostingService.Instance.CancelPosting(player))
            {
                player.Out.SendMessage($"Your {posting.ActivityType} posting has been cancelled.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage("Failed to cancel posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void HandleList(GamePlayer player, string[] args)
        {
            Func<LFGPosting, bool> filter = null;

            // Apply filter if specified
            if (args.Length >= 3)
            {
                string filterInput = args[2].ToLower();
                eLFGActivityType activityType = ParseActivityType(filterInput);

                filter = (posting) => posting.ActivityType == activityType;
            }

            var postings = LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm, filter);

            if (postings == null || postings.Count == 0)
            {
                player.Out.SendMessage("No active postings found for your realm.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Limit to first 5 for chat display
            int displayCount = Math.Min(5, postings.Count);

            player.Out.SendMessage($"=== Active LFG Postings ({postings.Count} total) ===",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            for (int i = 0; i < displayCount; i++)
            {
                var posting = postings[i];
                var timeSince = GetTimeSincePosted(posting);
                var shortId = posting.PostingId.Substring(0, 8);
                var creator = posting.GetCreator();
                var creatorInfo = creator != null 
                    ? $"{creator.Name} (L{creator.Level})" 
                    : $"{posting.CreatorName} (Offline)";

                string message = $"[{shortId}] {posting.ActivityType} - {creatorInfo} - {posting.CurrentSize}/{posting.MaxSize} - {timeSince}";

                if (!string.IsNullOrEmpty(posting.Objective))
                {
                    var shortObjective = posting.Objective.Length > 30 ? posting.Objective.Substring(0, 27) + "..." : posting.Objective;
                    message += $" \"{shortObjective}\"";
                }

                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if (postings.Count > 5)
            {
                player.Out.SendMessage($"... and {postings.Count - 5} more. Visit an LFG Posting Board NPC to browse all postings.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            player.Out.SendMessage("Use /lfgpost join <id> to request to join a posting.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /*
        private void HandleJoin(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: /lfgpost join <posting_id>",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Use /lfgpost list to see posting IDs.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string postingIdPrefix = args[2];

            // Find posting by partial ID
            var allPostings = LFGPostingService.Instance.GetPostingsForRealm((eRealm)player.Realm);
            var posting = allPostings.FirstOrDefault(p => p.PostingId.StartsWith(postingIdPrefix, StringComparison.OrdinalIgnoreCase));

            if (posting == null)
            {
                player.Out.SendMessage($"Posting '{postingIdPrefix}' not found.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (LFGPostingService.Instance.SendJoinRequest(player, posting.PostingId, out string errorMessage))
            {
                player.Out.SendMessage($"Join request sent to {posting.CreatorName}! You will be notified when they respond.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage($"Could not send join request: {errorMessage}",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }*/

        private void HandleInfo(GamePlayer player)
        {
            var posting = LFGPostingService.Instance.GetPlayerPosting(player);
            if (posting == null)
            {
                player.Out.SendMessage("You don't have an active posting. Use /lfgpost quick [activity] to create one.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var expiresIn = (int)(posting.ExpiresAt - DateTime.Now).TotalMinutes;
            var shortId = posting.PostingId.Substring(0, 8);

            player.Out.SendMessage($"=== Your {posting.ActivityType} Posting ===",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"ID: {shortId}... | Group: {posting.CurrentSize}/{posting.MaxSize} | Expires in: {expiresIn} min",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (!string.IsNullOrEmpty(posting.Objective))
            {
                player.Out.SendMessage($"Objective: {posting.Objective}",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            /*
            var rolesStr = posting.NeededRoles.Contains(eLFGClassRole.Any)
                ? "Any"
                : string.Join(", ", posting.NeededRoles);
            player.Out.SendMessage($"Looking for: {rolesStr}",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            player.Out.SendMessage($"Level Range: {posting.MinLevel}-{posting.MaxLevel}",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            var pendingCount = LFGPostingService.Instance.GetPendingRequestCount(posting);
            if (pendingCount > 0)
            {
                player.Out.SendMessage($"Pending Requests: {pendingCount} (use /lfgpost requests to view)",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }*/
        }

        /*
        private void HandleRequests(GamePlayer player)
        {
            var posting = LFGPostingService.Instance.GetPlayerPosting(player);
            if (posting == null)
            {
                player.Out.SendMessage("You don't have an active posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var requests = LFGPostingService.Instance.GetPendingRequests(player);
            if (requests.Count == 0)
            {
                player.Out.SendMessage("You have no pending join requests.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"=== Pending Join Requests ({requests.Count}) ===",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            foreach (var request in requests)
            {
                var requestor = request.GetRequestor();
                if (requestor?.ObjectState == GameObject.eObjectState.Active)
                {
                    var timeAgo = (int)(DateTime.Now - request.RequestedAt).TotalMinutes;
                    var timeRemaining = (int)(request.ExpiresAt - DateTime.Now).TotalMinutes;

                    player.Out.SendMessage(
                        $"{requestor.Name} (L{requestor.Level} {requestor.CharacterClass.Name} RR{requestor.RealmLevel}) - {timeAgo}m ago (expires in {timeRemaining}m)",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else if (requestor == null)
                {
                    // Display cached info if player is offline
                    var timeAgo = (int)(DateTime.Now - request.RequestedAt).TotalMinutes;
                    var timeRemaining = (int)(request.ExpiresAt - DateTime.Now).TotalMinutes;

                    player.Out.SendMessage(
                        $"{request.RequestorName} (Offline) - {timeAgo}m ago (expires in {timeRemaining}m)",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            player.Out.SendMessage("Use /lfgpost accept <player> or /lfgpost deny <player>",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }*/

        private void HandleAccept(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: /lfgpost accept <player_name>",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string requestorName = string.Join(" ", args.Skip(2));

            /*
            if (LFGPostingService.Instance.AcceptJoinRequestByName(player, requestorName))
            {
                player.Out.SendMessage($"Accepted join request from {requestorName}. Group invite sent!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage($"Could not find pending request from '{requestorName}'.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }*/
        }

        /*
        private void HandleDeny(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: /lfgpost deny <player_name>",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string requestorName = string.Join(" ", args.Skip(2));

            if (LFGPostingService.Instance.DenyJoinRequestByName(player, requestorName))
            {
                player.Out.SendMessage($"Denied join request from {requestorName}.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage($"Could not find pending request from '{requestorName}'.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        */
        private void HandleRefresh(GamePlayer player)
        {
            var posting = LFGPostingService.Instance.GetPlayerPosting(player);
            if (posting == null)
            {
                player.Out.SendMessage("You don't have an active posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (LFGPostingService.Instance.RefreshPosting(player))
            {
                player.Out.SendMessage("Posting expiration extended by 1 hour!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                if (posting.HasRefreshed)
                {
                    player.Out.SendMessage("You can only refresh a posting once.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("Cannot refresh posting within 30 minutes of creation.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private void HandleUpdate(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: /lfgpost update objective <text>",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("   or: /lfgpost update roles <roles>",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var posting = LFGPostingService.Instance.GetPlayerPosting(player);
            if (posting == null)
            {
                player.Out.SendMessage("You don't have an active posting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string updateType = args[2].ToLower();

            switch (updateType)
            {
                case "objective":
                    if (args.Length < 4)
                    {
                        player.Out.SendMessage("Usage: /lfgpost update objective <text>",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    string objective = string.Join(" ", args.Skip(3));
                    /*
                    if (LFGPostingService.Instance.UpdatePostingObjective(player, objective))
                    {
                        player.Out.SendMessage("Posting objective updated.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }*/
                    break;

                case "roles":
                    /*
                    if (args.Length < 4)
                    {
                        player.Out.SendMessage("Usage: /lfgpost update roles <roles>",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        player.Out.SendMessage("Example: /lfgpost update roles tank support dps",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    string rolesInput = string.Join(" ", args.Skip(3));
                    var roles = ParseClassRoles(rolesInput);
                    if (LFGPostingService.Instance.UpdatePostingRoles(player, roles))
                    {
                        player.Out.SendMessage("Posting roles updated.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }*/
                    break;

                default:
                    player.Out.SendMessage($"Unknown update type: {updateType}",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("Use 'objective' or 'roles'.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;
            }
        }

        #endregion

        #region Helper Methods

        private void DisplayHelp(GamePlayer player)
        {
            player.Out.SendMessage("=== LFG Posting Board Commands ===",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost quick [activity] - Quick create with defaults",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost cancel - Cancel your posting",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost list [filter] - Browse postings",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost join <id> - Request to join posting",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost info - View your posting details",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost requests - View pending join requests",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost accept <player> - Accept a join request",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost deny <player> - Deny a join request",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost refresh - Extend expiration by 1 hour",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost update objective <text> - Update objective",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/lfgpost update roles <roles> - Update needed roles",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private eLFGActivityType ParseActivityType(string input)
        {
            input = input.ToLower();

            if (input.Contains("any")) return eLFGActivityType.Any;
            if (input.Contains("rvr") || input.Contains("pvp")) return eLFGActivityType.RvR;
            if (input.Contains("pve") || input.Contains("leveling")) return eLFGActivityType.PvELeveling;
            if (input.Contains("dragon")) return eLFGActivityType.DragonRaid;
            if (input.Contains("df") || input.Contains("darkness") || input.Contains("falls")) return eLFGActivityType.DarknessFalls;
            if (input.Contains("thid")) return eLFGActivityType.Thidranki;
            if (input.Contains("keep") || input.Contains("siege")) return eLFGActivityType.KeepSiege;
            if (input.Contains("relic")) return eLFGActivityType.RelicRaid;
            if (input.Contains("quest")) return eLFGActivityType.Questing;
            if (input.Contains("other")) return eLFGActivityType.Other;

            // Default to Other if nothing matches
            return eLFGActivityType.Other;
        }
        /*
        private HashSet<eLFGClassRole> ParseClassRoles(string input)
        {
            var roles = new HashSet<eLFGClassRole>();
            input = input.ToLower();

            // If "any" is specified, return just "Any"
            if (input.Contains("any"))
            {
                roles.Add(eLFGClassRole.Any);
                return roles;
            }

            // Parse multiple roles
            if (input.Contains("tank"))
                roles.Add(eLFGClassRole.Tank);
            if (input.Contains("support") || input.Contains("heal"))
                roles.Add(eLFGClassRole.Support);
            if (input.Contains("dps") || input.Contains("damage"))
                roles.Add(eLFGClassRole.DPS);
            if (input.Contains("speed"))
                roles.Add(eLFGClassRole.Speed);
            if (input.Contains("stealth"))
                roles.Add(eLFGClassRole.Stealth);

            // If no roles specified, default to "Any"
            if (roles.Count == 0)
                roles.Add(eLFGClassRole.Any);

            return roles;
        }*/
        private string GetTimeSincePosted(LFGPosting posting)
        {
            var elapsed = DateTime.Now - posting.CreatedAt;

            if (elapsed.TotalMinutes < 1)
                return "just now";
            if (elapsed.TotalMinutes < 60)
                return $"{(int)elapsed.TotalMinutes}m ago";
            if (elapsed.TotalHours < 24)
                return $"{(int)elapsed.TotalHours}h ago";

            return $"{(int)elapsed.TotalDays}d ago";
        }

        #endregion
    }
}