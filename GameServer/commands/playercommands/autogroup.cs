using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&autogroup",
        ePrivLevel.Player,
        "Manage your autogroup settings and queue",
        "/autogroup queue | leave | help | leader [on|off] | stealth [on|off] | lowerlevel [on|off] | size [small|full]")]
    public class AutogroupCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        const string customKey = "autogroup_leader";

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (client.Player.Level < 35)
            {
                client.Out.SendMessage("You must be level 35 or higher to use the autogroup system.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            switch (args[1].ToLower())
            {
                case "queue":
                    if(client.Player.Group != null)
                    {
                        if (client.Player.Group is AutoGroup)
                        {
                            client.Out.SendMessage("You are already in an autogroup.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;    
                        }
                        else
                        {
                            if(client.Player.Group.Leader == client.Player)
                            {
                                client.Out.SendMessage("Queueing group as looking for more members.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                AutoGroupService.QueueGroup(client.Player.Group);
                            }else
                            {
                                client.Out.SendMessage("You must be the group leader to enroll your group in the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }
                    }
                    AutoGroupService.QueuePlayer(client.Player);
                    break;

                case "leader":
                    HandleLeaderCommand(client, args);
                    break;

                case "help":
                    HandleHelpCommand(client);
                    break;
                
                case "stealth":
                    HandleStealthCommand(client, args);
                    break;
                
                case "lowerlevel":
                    HandleLowbieCommand(client, args);
                    break;
                
                case "size":
                    HandleGroupSizeCommand(client, args);
                    break;
                
                case "leave":
                    if(client.Player.Group is AutoGroup ag && client.Player.Group.Leader == client.Player)
                        AutoGroupService.DequeueGroup(ag);
                    else if(client.Player.Group == null)
                        AutoGroupService.DequeuePlayer(client.Player);
                    break;

                default:
                    DisplaySyntax(client);
                    break;
            }
        }
        
        private void DisplaySyntax(GameClient client)
        {
            client.Out.SendMessage("Usage: /autogroup <command>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Commands:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup queue - Join the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leave - Leave the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup help - Show this help message.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Autogroup Leader Only:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leader [on|off] - Opt in or out of being an autogroup leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup stealth [on|off] - Toggle whether the autogroup should fill with stealth classes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup lowerlevel [on|off] - Toggle whether the autogroup should allow players between level 35 and 49.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup size [small|full] - Set the maximum size of the autogroup to 4 (small) or 8 (full).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        private void HandleGroupSizeCommand(GameClient client, string[] args)
        {
            if(client.Player.Group == null)
            {
                client.Out.SendMessage("You are not in a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(client.Player.Group is not AutoGroup ag || client.Player.Group.Leader != client.Player)
            {
                client.Out.SendMessage("You must be the leader of an autogroup to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args.Length < 3)
            {
                client.Out.SendMessage("Usage: /autogroup size [small | full]. Sets the maximum size of the autogroup to 4 (small) or 8 (full).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args[2].ToLower().Equals("small"))
            {
                client.Out.SendMessage("Desired group size set to 4.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.DesiredGroupSize = 4;
            }
            else if(args[2].ToLower().Equals("full"))
            {
                client.Out.SendMessage("Desired group size set to 8.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.DesiredGroupSize = 8;
            }
            else
            {
                client.Out.SendMessage("Invalid group size.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
        private void HandleStealthCommand(GameClient client, string[] args)
        {
            if(client.Player.Group == null)
            {
                client.Out.SendMessage("You are not in a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(client.Player.Group is not AutoGroup ag || client.Player.Group.Leader != client.Player)
            {
                client.Out.SendMessage("You must be the leader of an autogroup to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args.Length < 3)
            {
                client.Out.SendMessage("Usage: /autogroup stealth [on|off]. Toggles whether the autogroup should fill with stealth classes", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args[2].ToLower() == "on")
            {
                client.Out.SendMessage("Stealthers will now be added to the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.WantsStealthers = true;
            }
            else if(args[2].ToLower() == "off")
            {
                client.Out.SendMessage("Stealthers will no longer be added to the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.WantsStealthers = false;
            }
        }

        private void HandleLeaderCommand(GameClient client, string[] args)
        {
            var leaderChoice = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(DB.Column("DOLCharactersObjectId").IsEqualTo(client.Player.ObjectId).And(DB.Column("KeyName").IsEqualTo(customKey)));
            if (leaderChoice == null)
            {
                leaderChoice = new DbCoreCharacterXCustomParam
                {
                    DOLCharactersObjectId = client.Player.ObjectId,
                    KeyName = customKey,
                    Value = "0"
                };
                GameServer.Database.AddObject(leaderChoice);
            }

            if (args.Length < 3)
            {
                client.Out.SendMessage($"Type '/autogroup leader on' to opt in to autogrouping as a leader, or '/autogroup leader off' to opt out.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"Your current setting is: {(leaderChoice?.Value == "1" ? "true" : "false")}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            switch (args[2].ToLower())
            {
                case "on":
                    if (leaderChoice.Value == "0")
                    {
                        client.Out.SendMessage("You will now be considered as a possible leader for autogroup formation.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        leaderChoice.Value = "1";
                        AutoGroupService.UpdateLeaderChoice(client.Player, true);
                        GameServer.Database.SaveObject(leaderChoice);
                    }
                    break;

                case "off":
                    if (leaderChoice.Value == "1")
                    {
                        client.Out.SendMessage("You will no longer be considered as a possible leader for autogroup formation.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        leaderChoice.Value = "0";
                        AutoGroupService.UpdateLeaderChoice(client.Player, true);
                        GameServer.Database.SaveObject(leaderChoice);
                    }
                    break;
            }
        }
        
        
        private void HandleHelpCommand(GameClient client)
        {
            client.Out.SendMessage("Usage: /autogroup <command>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Commands:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup queue - Join the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leave - Leave the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup help - Show this help message.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Autogroup Leader Only:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leader [on|off] - Opt in or out of being an autogroup leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup stealth [on|off] - Toggle whether the autogroup should fill with stealth classes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup lowerlevel [on|off] - Toggle whether the autogroup should allow players between level 35 and 49.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup size [small|full] - Set the maximum size of the autogroup to 4 (small) or 8 (full).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("An autogroup accrues bonuses to RP and BP over time, up to a maximum of 10%.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("The group leader is considered the cornerstone of the group. The leader will have control over some group formation parameters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Changing the group leader will halve the group's RP and BP bonuses, which will continue accruing from the new midpoint.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        private void HandleLowbieCommand(GameClient client, string[] args)
        {
            if(client.Player.Group == null)
            {
                client.Out.SendMessage("You are not in a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(client.Player.Group is not AutoGroup ag || client.Player.Group.Leader != client.Player)
            {
                client.Out.SendMessage("You must be the leader of an autogroup to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args.Length < 3)
            {
                client.Out.SendMessage("Usage: /autogroup lowerlevel [on|off]. Toggles whether the autogroup should allow players between level 35 and 49.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if(args[2].ToLower() == "on")
            {
                client.Out.SendMessage("Players level 35-49 will now be considered for addition to the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.WantsLowbies = true;
            }
            else if(args[2].ToLower() == "off")
            {
                client.Out.SendMessage("Players level 35-49 will no longer be considered for addition to the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                ag.WantsLowbies = false;
            }
            else
            {
                client.Out.SendMessage("Invalid input.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
    }
}