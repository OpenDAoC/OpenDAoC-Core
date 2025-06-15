using System;
using System.Linq;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;


namespace DOL.GS.Scripts
{
    [CmdAttribute(
        "&predator",
        ePrivLevel.Player,
        "Join the hunt or view your current prey", "/predator join", "/predator prey", "/predator abandon")]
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
            else
            {
                DisplaySyntax(client);
            }
        }
    }
}