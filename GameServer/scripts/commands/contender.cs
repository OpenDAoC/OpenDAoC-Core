using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;


namespace DOL.GS.Scripts
{
    [CmdAttribute(
        "&contender",
        ePrivLevel.Player,
        "Join the hunt or view your current prey. Use '/contender help' for all commands.")]
    public class ContenderCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private int amount;
        private GamePlayer killerPlayer;
        
        public void OnCommand(GameClient client, string[] args)
        {
            
            if (IsSpammingCommand(client.Player, "Contender"))
                return;

            if (args.Length < 2)
            {
                ShowAvailableCommands(client);
                return;
            }

            if (args[1] == "help")
            {
                ShowAvailableCommands(client);
                return;
            }

            if (args[1] == "info")
            {
                // Show comprehensive contender status - available to all players
                client.Out.SendCustomTextWindow("Hunt Status", ContenderStatusBuilder.GetHuntInfo(client.Player));
            }
            else if (args[1] == "prey")
            {
                if (!ContenderHuntState.IsActiveHunter(client.Player))
                {
                    if (ContenderHuntState.IsPlayerQueued(client.Player))
                    {
                        client.Out.SendMessage("You are queued to join the hunt soon!", eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        client.Out.SendMessage("You are not a part of the hunt!", eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }

                    return;
                }

                client.Out.SendCustomTextWindow("Your Prey", ContenderStatusBuilder.GetActivePrey(client.Player));
            }
            else if (args[1] == "join")
            {
                // Check if player is already queued or active in the contender system
                if (ContenderHuntState.IsPlayerQueued(client.Player) || ContenderHuntState.PlayerIsActive(client.Player))
                {
                    client.Out.SendMessage("You are already part of the hunt! Use '/contender prey' to check your status.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }

                if (client.Player.LevelToUse < 50)
                {
                    client.Out.SendMessage("You must be level 50 to join the hunt!", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                // Darkness Falls is prohibited
                if (client.Player.CurrentZone.ID == 249)
                {
                    client.Out.SendMessage("The Taskmaster's reach does not extend into these cursed depths.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }

                // AddPlayer will check for Taskmaster and valid hunting area
                ContenderRoster.AddPlayer(client.Player);
            }
            else if (args[1] == "reset" && client.Account.PrivLevel > 1)
            {
                ContenderService.FullReset();
            }
            else if (args[1] == "insert" && client.Account.PrivLevel > 1)
            {
                ContenderMatchmaker.MatchPlayers();
            }
            else if (args[1] == "status" && client.Account.PrivLevel > 1)
            {
                client.Out.SendCustomTextWindow("Active Hunts", ContenderStatusBuilder.GetStatus());
            }
            else if (args[1] == "testcards" && client.Account.PrivLevel > 1)
            {
                int cardCount = 3; // Default to 3 cards
                if (args.Length > 2 && int.TryParse(args[2], out int requestedCount))
                {
                    cardCount = Math.Min(Math.Max(requestedCount, 1), 10); // Limit between 1-10
                }
                
                var testResults = ContenderCallingCards.CreateTestDeathLocations(client.Player, cardCount);
                
                client.Out.SendMessage($"✓ Created {testResults.CardsCreated} test calling cards in {client.Player.CurrentZone.Description}!", 
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    
                client.Out.SendMessage($"Cards placed at nearby NPC locations for optimal accessibility. Move around to discover them!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                if (testResults.ExampleCard != null)
                {
                    client.Out.SendMessage($"Example: {testResults.ExampleCard}", 
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                
                client.Out.SendMessage("Decorative objects will be visible until you discover each card.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                client.Out.SendMessage("Use '/contender cards' to view nearby cards or join the hunt to see discovery messages.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                // Update visibility for the admin who created the cards
                // No longer needed - death locations handle their own visibility
            }
            else if (args[1] == "abandon" || args[1] == "leave")
            {
                if (!ContenderHuntState.IsActiveHunter(client.Player) && !ContenderHuntState.IsPlayerQueued(client.Player))
                {
                    client.Out.SendMessage("You are not a part of the hunt.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                ContenderRoster.AbandonHunt(client.Player);
            }
            else if (args[1] == "reputation")
            {
                // Only allow active contender players or admins to view reputation
                if (!ContenderHuntState.PlayerIsActive(client.Player) && !ContenderHuntState.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to view reputation information.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                client.Out.SendCustomTextWindow("Hunter Reputation", ContenderReputation.GetReputationStatus(client.Player));
            }
            else if (args[1] == "cards")
            {
                // Only allow active contender players or admins to view calling cards
                if (!ContenderHuntState.PlayerIsActive(client.Player) && !ContenderHuntState.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to view calling cards.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                client.Out.SendCustomTextWindow("Hunt Records", ContenderCallingCards.GetDeathLocationStatus(client.Player));
            }
            else if (args[1] == "message")
            {
                // Only allow active contender players or admins to manage calling card messages
                if (!ContenderHuntState.PlayerIsActive(client.Player) && !ContenderHuntState.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to manage calling card messages.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                if (args.Length < 3)
                {
                    // Show available options
                    client.Out.SendCustomTextWindow("Calling Card Messages", ContenderCallingCards.GetCallingCardOptions(client.Player));
                    return;
                }

                string messageInput = args[2];
                
                // Only allow template selection by number
                if (int.TryParse(messageInput, out int templateNumber))
                {

                    if (ContenderCallingCards.SelectCallingCardTemplate(client.Player, templateNumber))
                    {
                        client.Out.SendMessage($"Calling card message #{templateNumber} selected successfully!",
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        client.Out.SendMessage("Invalid message number. Use '/contender message' to see available options.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    client.Out.SendMessage("You can only select from pre-set messages. Use '/contender message' to see available options.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            // ========== GM MODERATION COMMANDS ==========
            else if (args[1] == "abuse" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 3)
                {
                    client.Out.SendMessage("Usage: /contender abuse <playername>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var abuseStats = ContenderAbuseTracker.GetAbuseStatistics(targetPlayer);
                client.Out.SendCustomTextWindow($"Moderation Record: {targetPlayer.Name}", abuseStats);
            }
            else if (args[1] == "ban" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 4)
                {
                    client.Out.SendMessage("Usage: /contender ban <playername> <hours> (use 0 for permanent ban)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!int.TryParse(args[3], out int hours) || hours < 0)
                {
                    client.Out.SendMessage("Invalid duration. Use positive number for hours or 0 for permanent ban.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                bool success = ContenderAbuseTracker.ManualBanPlayer(targetPlayer, hours, client.Player.Name);
                if (success)
                {
                    string banType = hours == 0 ? "permanently banned" : $"banned for {hours} hours";
                    client.Out.SendMessage($"{targetPlayer.Name} has been {banType} from the contender system.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Notify the banned player if online
                    if (ContenderHuntState.PlayerIsActive(targetPlayer) || ContenderHuntState.IsPlayerQueued(targetPlayer))
                    {
                        string message = hours == 0
                            ? $"You have been permanently banned from the contender system by {client.Player.Name}."
                            : $"You have been banned from the contender system for {hours} hours by {client.Player.Name}.";
                        targetPlayer.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    client.Out.SendMessage("Failed to ban player. Check logs for details.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (args[1] == "unban" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 3)
                {
                    client.Out.SendMessage("Usage: /contender unban <playername>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                bool success = ContenderAbuseTracker.ManualUnbanPlayer(targetPlayer, client.Player.Name);
                if (success)
                {
                    client.Out.SendMessage($"{targetPlayer.Name} has been unbanned from the contender system.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Notify the player if online
                    targetPlayer.Out.SendMessage($"Your contender system ban has been lifted by {client.Player.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    client.Out.SendMessage($"{targetPlayer.Name} is not currently banned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (args[1] == "note" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 4)
                {
                    client.Out.SendMessage("Usage: /contender note <playername> <note text>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Combine remaining args as the note text
                string noteText = string.Join(" ", args.Skip(3));

                bool success = ContenderAbuseTracker.AddAdminNote(targetPlayer, client.Player.Name, noteText);
                if (success)
                {
                    client.Out.SendMessage($"Admin note added to {targetPlayer.Name}'s record.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    client.Out.SendMessage("Failed to add admin note. Check logs for details.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                ShowAvailableCommands(client);
            }
        }

        private void ShowAvailableCommands(GameClient client)
        {
            var commands = new List<string>();
            bool isGM = client.Account.PrivLevel > 1;

            commands.Add("CONTENDER SYSTEM COMMANDS");
            commands.Add("");
            commands.Add("Player Commands:");
            commands.Add("  /contender info - View hunt status and statistics");
            commands.Add("  /contender join - Join the hunt (a group leader brings the whole group)");
            commands.Add("  /contender prey - View your current prey");
            commands.Add("  /contender leave - Leave the hunt (a member leaves the group instead)");
            commands.Add("  /contender abandon - Leave the hunt");
            commands.Add("  /contender reputation - View your hunter reputation");
            commands.Add("  /contender cards - View nearby calling cards");
            commands.Add("  /contender message [number] - Select calling card message");
            commands.Add("  /contender help - Show this help");

            if (isGM)
            {
                commands.Add("");
                commands.Add("GM Commands:");
                commands.Add("  /contender abuse <playername> - View ban status and admin notes");
                commands.Add("  /contender ban <playername> <hours> - Ban account (0 = permanent)");
                commands.Add("  /contender unban <playername> - Remove ban from account");
                commands.Add("  /contender note <playername> <text> - Add admin notes");
                commands.Add("  /contender reset - Full system reset");
                commands.Add("  /contender insert - Force player matching");
                commands.Add("  /contender status - View active hunts");
                commands.Add("  /contender testcards [count] - Create test calling cards");
            }

            client.Out.SendCustomTextWindow("Contender System Help", commands);
        }
    }
}