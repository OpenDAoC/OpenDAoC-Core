using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&autogroup",
        ePrivLevel.Player,
        "Manage your autogroup settings and queue",
        "/autogroup queue [rvr|pve|thid] | leave | help | leader [on|off] | stealth [on|off] | lowerlevel [on|off] | size [small|full]")]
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

            switch (args[1].ToLower())
            {
                case "queue":
                    // Require explicit group type specification
                    if (args.Length < 3)
                    {
                        client.Out.SendMessage("You must specify a queue type. Use: /autogroup queue rvr, /autogroup queue pve [anylevel], or /autogroup queue thid", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    eAutoGroupType groupType;
                    bool anyLevel = false;

                    switch (args[2].ToLower())
                    {
                        case "rvr":
                            groupType = eAutoGroupType.RvR;
                            break;
                        case "pve":
                            groupType = eAutoGroupType.PvE;
                            // Check for optional 'anylevel' parameter
                            if (args.Length >= 4 && args[3].ToLower() == "anylevel")
                            {
                                anyLevel = true;
                            }
                            break;
                        case "thid":
                            groupType = eAutoGroupType.Thid;
                            break;
                        default:
                            client.Out.SendMessage("Invalid group type. Use: /autogroup queue rvr, /autogroup queue pve [anylevel], or /autogroup queue thid", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                    }

                    // Validate eligibility for the chosen type
                    if (groupType == eAutoGroupType.RvR && client.Player.Level < 10)
                    {
                        client.Out.SendMessage("You must be level 10 or higher to use RvR autogroup.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    if (groupType == eAutoGroupType.Thid)
                    {
                        if (client.Player.Level < 10 || client.Player.Level > 35)
                        {
                            client.Out.SendMessage("You must be between level 10 and 35 to use Thidranki autogroup.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (client.Player.RealmLevel > 35)
                        {
                            client.Out.SendMessage("You must be realm rank 3L5 or lower to use Thidranki autogroup.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                    }

                    // Set anylevel property if specified
                    if (anyLevel)
                    {
                        client.Player.TempProperties.SetProperty("pve_autogroup_anylevel", true);
                        client.Out.SendMessage("You will be eligible to join PvE groups of any level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        client.Player.TempProperties.RemoveProperty("pve_autogroup_anylevel");
                    }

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
                                client.Out.SendMessage($"Queueing group as looking for more members in {groupType} queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                AutoGroupService.QueueGroup(client.Player.Group, groupType);
                            }else
                            {
                                client.Out.SendMessage("You must be the group leader to enroll your group in the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }
                    }
                    AutoGroupService.QueuePlayer(client.Player, groupType);
                    break;

                case "leader":
                    HandleLeaderCommand(client, args);
                    break;

                case "help":
                    DisplaySyntax(client);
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
            client.Out.SendMessage("/autogroup queue [rvr|pve|thid] - Join the autogroup queue for RvR, PvE, or Thidranki.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup queue pve anylevel - Join PvE queue and match with groups of any level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leave - Leave the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup help - Show this help message.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Autogroup Leader Only:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup leader [on|off] - Opt in or out of being an autogroup leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup stealth [on|off] - (RvR only) Toggle whether the autogroup should fill with stealth classes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/autogroup lowerlevel [on|off] - (RvR only) Toggle whether the autogroup should allow players between level 35 and 49.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                        AutoGroupService.UpdateLeaderChoice(client.Player, false);
                        GameServer.Database.SaveObject(leaderChoice);
                    }
                    break;
            }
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