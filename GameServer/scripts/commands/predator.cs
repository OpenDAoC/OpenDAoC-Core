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
        "Join the hunt or view your current prey", "/predator join", "/predator prey", "/predator abandon", "/predator reputation", "/predator cards", "/predator message")]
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
                DisplaySyntax(client);
                return;
            }
            
            if (args[1] == "prey")
            {
                if (!PredatorService.PlayerIsActive(client.Player))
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

                if (client.Player.Level < 50)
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

                AbstractArea area = client.Player.CurrentZone.GetAreasOfSpot(client.Player.X, client.Player.Y, client.Player.Z)
                    .FirstOrDefault() as AbstractArea;

                //if user is not in an RvR zone, or is in DF
                if ((!client.Player.CurrentZone.IsRvR 
                     && area is not {Description: "Druim Ligen"}) 
                    || client.Player.CurrentZone.ID == 249)
                {
                    client.Out.SendMessage("You must be in an Old Frontiers zone to join the hunt.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                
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
                if (!PredatorService.PlayerIsActive(client.Player))
                {
                    client.Out.SendMessage("You are not a part of the hunt.", eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                    return;
                }
                PredatorService.DisqualifyPlayer(client.Player);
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
            else
            {
                DisplaySyntax(client);
            }
        }
    }
}