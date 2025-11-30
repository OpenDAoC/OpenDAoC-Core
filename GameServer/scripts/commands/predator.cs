using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;


namespace DOL.GS.Scripts
{
    [CmdAttribute(
        "&predator",
        ePrivLevel.Player,
        "Join the hunt or view your current prey. Use '/predator help' for all commands.")]
    public class PredatorCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private int amount;
        private GamePlayer killerPlayer;
        
        public void OnCommand(GameClient client, string[] args)
        {
            
            if (IsSpammingCommand(client.Player, "Predator"))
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
                // Show comprehensive predator status - available to all players
                client.Out.SendCustomTextWindow("Hunt Status", PredatorService.GetHuntInfo(client.Player));
            }
            else if (args[1] == "prey")
            {
                if (!PredatorService.IsActiveHunter(client.Player))
                {
                    if (PredatorService.IsPlayerQueued(client.Player))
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

                client.Out.SendCustomTextWindow("Your Prey", PredatorService.GetActivePrey(client.Player));
            }
            else if (args[1] == "join")
            {
                // Check if player is already queued or active in the predator system
                if (PredatorService.IsPlayerQueued(client.Player) || PredatorService.PlayerIsActive(client.Player))
                {
                    client.Out.SendMessage("You are already part of the hunt! Use '/predator prey' to check your status.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }

                if (client.Player.LevelToUse < 50)
                {
                    client.Out.SendMessage("You must be level 50 to join the hunt!", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                if (client.Player.Group != null && client.Player.Group.GetPlayersInTheGroup().Count > 0)
                {
                    client.Out.SendMessage("The mightiest predators hunt alone! Leave your group to join the hunt.", eChatType.CT_Important,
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
                PredatorService.AddPlayer(client.Player);
            }
            else if (args[1] == "reset" && client.Account.PrivLevel > 1)
            {
                PredatorService.FullReset();
            }
            else if (args[1] == "insert" && client.Account.PrivLevel > 1)
            {
                PredatorService.MatchPlayers();  
            }
            else if (args[1] == "status" && client.Account.PrivLevel > 1)
            {
                client.Out.SendCustomTextWindow("Active Hunts", PredatorService.GetStatus());
            }
            else if (args[1] == "testcards" && client.Account.PrivLevel > 1)
            {
                int cardCount = 3; // Default to 3 cards
                if (args.Length > 2 && int.TryParse(args[2], out int requestedCount))
                {
                    cardCount = Math.Min(Math.Max(requestedCount, 1), 10); // Limit between 1-10
                }
                
                var testResults = PredatorService.CreateTestDeathLocations(client.Player, cardCount);
                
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
                    
                client.Out.SendMessage("Use '/predator cards' to view nearby cards or join the hunt to see discovery messages.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                // Update visibility for the admin who created the cards
                // No longer needed - death locations handle their own visibility
            }
            else if (args[1] == "abandon")
            {
                if (!PredatorService.IsActiveHunter(client.Player) && !PredatorService.IsPlayerQueued(client.Player))
                {
                    client.Out.SendMessage("You are not a part of the hunt.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                PredatorService.AbandonHunt(client.Player);
            }
            else if (args[1] == "reputation")
            {
                // Only allow active predator players or admins to view reputation
                if (!PredatorService.PlayerIsActive(client.Player) && !PredatorService.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to view reputation information.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                client.Out.SendCustomTextWindow("Hunter Reputation", PredatorService.GetReputationStatus(client.Player));
            }
            else if (args[1] == "cards")
            {
                // Only allow active predator players or admins to view calling cards
                if (!PredatorService.PlayerIsActive(client.Player) && !PredatorService.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to view calling cards.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                client.Out.SendCustomTextWindow("Hunt Records", PredatorService.GetDeathLocationStatus(client.Player));
            }
            else if (args[1] == "message")
            {
                // Only allow active predator players or admins to manage calling card messages
                if (!PredatorService.PlayerIsActive(client.Player) && !PredatorService.IsPlayerQueued(client.Player) && client.Account.PrivLevel <= 1)
                {
                    client.Out.SendMessage("You must be participating in the hunt to manage calling card messages.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
                if (args.Length < 3)
                {
                    // Show available options
                    client.Out.SendCustomTextWindow("Calling Card Messages", PredatorService.GetCallingCardOptions(client.Player));
                    return;
                }

                string messageInput = args[2];
                
                // Only allow template selection by number
                if (int.TryParse(messageInput, out int templateNumber))
                {

                    if (PredatorService.SelectCallingCardTemplate(client.Player, templateNumber))
                    {
                        client.Out.SendMessage($"Calling card message #{templateNumber} selected successfully!",
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        client.Out.SendMessage("Invalid message number. Use '/predator message' to see available options.",
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    client.Out.SendMessage("You can only select from pre-set messages. Use '/predator message' to see available options.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            // ========== GM ABUSE TRACKING COMMANDS ==========
            else if (args[1] == "abuse" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 3)
                {
                    client.Out.SendMessage("Usage: /predator abuse <playername>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var abuseStats = PredatorService.GetAbuseStatistics(targetPlayer);
                client.Out.SendCustomTextWindow($"Abuse Record: {targetPlayer.Name}", abuseStats);
            }
            else if (args[1] == "kills" && client.Account.PrivLevel > 1)
            {
                int limit = 20; // Default
                if (args.Length > 2 && int.TryParse(args[2], out int requestedLimit))
                {
                    limit = Math.Min(Math.Max(requestedLimit, 1), 100); // Limit between 1-100
                }

                var recentKills = PredatorService.GetRecentSuspiciousKills(limit);
                client.Out.SendCustomTextWindow("Recent Suspicious Kills", recentKills);
            }
            else if (args[1] == "ban" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 4)
                {
                    client.Out.SendMessage("Usage: /predator ban <playername> <hours> (use 0 for permanent ban)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

                bool success = PredatorService.ManualBanPlayer(targetPlayer, hours, client.Player.Name);
                if (success)
                {
                    string banType = hours == 0 ? "permanently banned" : $"banned for {hours} hours";
                    client.Out.SendMessage($"{targetPlayer.Name} has been {banType} from the predator system.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Notify the banned player if online
                    if (PredatorService.PlayerIsActive(targetPlayer) || PredatorService.IsPlayerQueued(targetPlayer))
                    {
                        string message = hours == 0
                            ? $"You have been permanently banned from the predator system by {client.Player.Name}."
                            : $"You have been banned from the predator system for {hours} hours by {client.Player.Name}.";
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
                    client.Out.SendMessage("Usage: /predator unban <playername>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                bool success = PredatorService.ManualUnbanPlayer(targetPlayer, client.Player.Name);
                if (success)
                {
                    client.Out.SendMessage($"{targetPlayer.Name} has been unbanned from the predator system.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Notify the player if online
                    targetPlayer.Out.SendMessage($"Your predator system ban has been lifted by {client.Player.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    client.Out.SendMessage($"{targetPlayer.Name} is not currently banned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (args[1] == "clear" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 3)
                {
                    client.Out.SendMessage("Usage: /predator clear <playername>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                string targetName = args[2];
                GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out _);

                if (targetPlayer == null)
                {
                    client.Out.SendMessage($"Player '{targetName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                bool success = PredatorService.ClearViolations(targetPlayer, client.Player.Name);
                if (success)
                {
                    client.Out.SendMessage($"All violations cleared for {targetPlayer.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Notify the player if online
                    targetPlayer.Out.SendMessage($"Your predator violation record has been cleared by {client.Player.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    client.Out.SendMessage($"No violations found for {targetPlayer.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (args[1] == "note" && client.Account.PrivLevel > 1)
            {
                if (args.Length < 4)
                {
                    client.Out.SendMessage("Usage: /predator note <playername> <note text>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

                bool success = PredatorService.AddAdminNote(targetPlayer, client.Player.Name, noteText);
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

            commands.Add("PREDATOR SYSTEM COMMANDS");
            commands.Add("");
            commands.Add("Player Commands:");
            commands.Add("  /predator info - View hunt status and statistics");
            commands.Add("  /predator join - Join the hunt");
            commands.Add("  /predator prey - View your current prey");
            commands.Add("  /predator abandon - Leave the hunt");
            commands.Add("  /predator reputation - View your hunter reputation");
            commands.Add("  /predator cards - View nearby calling cards");
            commands.Add("  /predator message [number] - Select calling card message");
            commands.Add("  /predator help - Show this help");

            if (isGM)
            {
                commands.Add("");
                commands.Add("GM Commands:");
                commands.Add("  /predator abuse <playername> - View abuse record");
                commands.Add("  /predator kills [limit] - View recent suspicious kills");
                commands.Add("  /predator ban <playername> <hours> - Ban account (0 = permanent)");
                commands.Add("  /predator unban <playername> - Remove ban from account");
                commands.Add("  /predator clear <playername> - Clear violations");
                commands.Add("  /predator note <playername> <text> - Add admin notes");
                commands.Add("  /predator reset - Full system reset");
                commands.Add("  /predator insert - Force player matching");
                commands.Add("  /predator status - View active hunts");
                commands.Add("  /predator testcards [count] - Create test calling cards");
            }

            client.Out.SendCustomTextWindow("Predator System Help", commands);
        }
    }
}