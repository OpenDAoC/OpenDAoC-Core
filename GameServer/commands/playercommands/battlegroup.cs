using System;
using System.Collections;
using System.Reflection;
using System.Text;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using DOL.Language;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&battlechat",
        new string[] { "&bc", "&bchat" },
        ePrivLevel.Player,
        "Sends a message to the battlegroup chat",
        "/bc <text>")]
    public class BattleGroupCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "battlechat"))
                return;

            BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (mybattlegroup == null)
            {
                client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var isLeader = mybattlegroup.IsBGLeader(client.Player);
            var isModerator = mybattlegroup.IsBGModerator(client.Player);
            if (mybattlegroup.Listen && !isLeader && !isModerator)
            {
                client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.OnlyModerator"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if (args.Length < 2)
            {
                client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Usage"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            StringBuilder text = new StringBuilder(7 + 3 + client.Player.Name.Length + (args.Length - 1) * 8);

            text.Append("[BattleGroup] ");
            text.Append(client.Player.Name);
            text.Append(": \"");
            text.Append(args[1]);
            for (int i = 2; i < args.Length; i++)
            {
                text.Append(" ");
                text.Append(args[i]);
            }
            text.Append("\"");
            var message = text.ToString();
            foreach (GamePlayer ply in mybattlegroup.Members.Keys)
            {
                eChatType type;

                if (isLeader || isModerator)
                {
                    type = eChatType.CT_BattleGroupLeader;
                }
                else
                {
                    type = eChatType.CT_BattleGroup;
                }

                if (ply.IgnoreList.Contains(client.Player)) continue;
                
                ply.Out.SendMessage(message,type, eChatLoc.CL_ChatWindow);
            }
        }
    }

    [CmdAttribute(
        "&battlegroup",
        new string[] { "&bg" },
        ePrivLevel.Player,
        "Battle group command",
        "/bg <option>")]
    public class BattleGroupSetupCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "battlegroup"))
                return;

            if (args.Length < 2)
            {
                PrintHelp(client);
                return;
            }
            switch (args[1].ToLower())
            {
                case "help":
                    {
                        PrintHelp(client);
                    }
                    break;
                case "discord":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.IsBGLeader(client.Player) && !mybattlegroup.IsBGModerator(client.Player))
                        {
                            client.Out.SendMessage("Only the battle group leader or a moderator can set its Discord invite.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3 || !DiscordInviteService.TryBuildInviteUrl(args[2], out _))
                        {
                            client.Out.SendMessage("Usage: /bg discord <Discord invite ID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        mybattlegroup.DiscordID = args[2].Trim();
                        client.Out.SendMessage($"Battle group Discord invite ID set to {mybattlegroup.DiscordID}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "joindisc":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!DiscordInviteService.TryOpenInvite(client.Player, mybattlegroup.DiscordID, out string error))
                        {
                            client.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        client.Out.SendMessage("Opening the battle group Discord invite in your browser.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "invite":
                    {
                        if (client.Player == null)
                            return;

                        if (args.Length < 3 && client.Player.TargetObject is not GamePlayer)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.UsageInvite"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        GamePlayer inviteePlayer = ResolveSubjectPlayer(client, args);

                        if (inviteePlayer == null || !GameServer.ServerRules.IsSameRealm(inviteePlayer, client.Player, true)) // allow priv level>1 to invite anyone
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (client == inviteePlayer.Client)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InviteYourself"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        BattleGroup oldbattlegroup = inviteePlayer.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (oldbattlegroup != null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.PlayerInBattlegroup", inviteePlayer.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        /*if (mybattlegroup == null)
                        {
                            mybattlegroup = new BattleGroup();
                            mybattlegroup.SetBGLeader(client.Player);
                            mybattlegroup.AddBattlePlayer(client.Player, true);
                        }
                        else*/
                        if (mybattlegroup != null && mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderInvite"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup != null && mybattlegroup.IsBanned(inviteePlayer, out string bannedOnName))
                        {
                            client.Out.SendMessage($"{inviteePlayer.Name}'s account is banned from your battle group. Use /bg unban {bannedOnName ?? inviteePlayer.Name} first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        inviteePlayer.TempProperties.SetProperty(JOIN_BATTLEGROUP_PROPERTY, mybattlegroup);
                        inviteePlayer.TempProperties.SetProperty(PLAYER_INVITE_SENDER, client.Player);
                        inviteePlayer.Out.SendCustomDialog(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.JoinBattleGroup", client.Player.Name), new CustomDialogResponse(JoinBattleGroup));
                    }
                    break;
                case "groups":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        StringBuilder text = new StringBuilder(ServerProperties.Properties.BATTLEGROUP_MAX_MEMBER); //create the string builder
                        ArrayList curBattleGroupGrouped = new ArrayList(); //create the arraylist
                        ArrayList curBattleGroupNotGrouped = new ArrayList();
                        int i = 1; //This will list each group in the battle group.
                        text.Length = 0;
                        text.Append("The group structure of your Battle Group:");
                        client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        text.Length = 0;

                        foreach (GamePlayer player in mybattlegroup.Members.Keys)
                        {
                            if (player.Group != null && player.Group.MemberCount > 1)
                            {
                                curBattleGroupGrouped.Add(player);
                            }
                            else
                            {
                                curBattleGroupNotGrouped.Add(player);
                            }
                        }

                        ArrayList ListedPeople = new ArrayList();
                        int firstrun = 0;
                        foreach (GamePlayer grouped in curBattleGroupGrouped)
                        {
                            if (firstrun == 0)
                            {
                                text.Length = 0;
                                text.Append(i);
                                text.Append(") ");
                                i++; 
                                text.Append(grouped.Group.GroupMemberString(grouped));
                                client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                firstrun = 1;
                            }
                            else if (!ListedPeople.Contains(grouped))
                            {
                                text.Length = 0;
                                text.Append(i);
                                text.Append(") ");
                                i++;
                                text.Append(grouped.Group.GroupMemberString(grouped));
                                client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }

                            foreach (GamePlayer gpl in grouped.Group.GetPlayersInTheGroup())
                            {
                                if (mybattlegroup.IsInTheBattleGroup(gpl))
                                    ListedPeople.Add(gpl);
                            }
                        }

                        foreach (GamePlayer nongrouped in curBattleGroupNotGrouped)
                        {
                            text.Length = 0;
                            text.Append(i);
                            text.Append(") ");
                            i++;

                            text.Append(nongrouped.Name + '\n');
                            client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "groupclass":
                    {
                        if (client.Player == null)
                            return;

                        var mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        var text = new StringBuilder(ServerProperties.Properties.BATTLEGROUP_MAX_MEMBER); //create the string builder
                        var curBattleGroupGrouped = new ArrayList(); //create the arraylist
                        var i = 1; //This will list each group in the battle group.
                        text.Length = 0;
                        text.Append("Groups currently in the BG:");
                        client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        text.Length = 0;

                        foreach (GamePlayer player in mybattlegroup.Members.Keys)
                        {
                            if (player.Group is {MemberCount: > 1})
                            {
                                curBattleGroupGrouped.Add(player);
                            }
                        }

                        var ListedPeople = new ArrayList();
                        var firstrun = 0;
                        foreach (GamePlayer grouped in curBattleGroupGrouped)
                        {
                            if (firstrun == 0)
                            {
                                text.Length = 0;
                                text.Append($"{i}) {grouped.Group.GroupMemberClassString()}");
                                client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                i++;
                                firstrun = 1;
                            }
                            else if (!ListedPeople.Contains(grouped))
                            {
                                text.Length = 0;
                                text.Append($"{i}) {grouped.Group.GroupMemberClassString()}");
                                i++;
                                client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }

                            foreach (GamePlayer gpl in grouped.Group.GetPlayersInTheGroup())
                            {
                                if (mybattlegroup.IsInTheBattleGroup(gpl))
                                    ListedPeople.Add(gpl);
                            }
                        }
                    }
                    break;
                
                case "solo":
                    {
                        if (client.Player == null)
                            return;

                        var mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        var text = new StringBuilder(ServerProperties.Properties.BATTLEGROUP_MAX_MEMBER); //create the string builder
                        var curBattleGroupNotGrouped = new ArrayList();
                        var i = 1; //This will list each group in the battle group.
                        text.Length = 0;
                        text.Append("Solo players currently in the BG:");
                        client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        text.Length = 0;

                        foreach (GamePlayer player in mybattlegroup.Members.Keys)
                        {
                            if (player.Group == null)
                            {
                                curBattleGroupNotGrouped.Add(player);
                            }
                        }
                        foreach (GamePlayer nongrouped in curBattleGroupNotGrouped)
                        {
                            text.Length = 0;
                            text.Append(i);
                            text.Append(") ");
                            i++;

                            var nongroupedplayer = mybattlegroup.Members[nongrouped];

                            if (nongroupedplayer == null)
                                continue;

                            var player = nongroupedplayer as GamePlayer;
                            
                            if (mybattlegroup.IsBGLeader(player))
                            {
                                text.Append(" <Leader> ");
                            }
                            else
                            {
                                text.Append(" <Member> ");
                            }
                            
                            text.Append($"{nongrouped.Name}, the level {nongrouped.Level} {nongrouped.CharacterClass.Name} \n");
                            client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;

                case "who":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        int i = 0;
                        StringBuilder text = new StringBuilder(ServerProperties.Properties.BATTLEGROUP_MAX_MEMBER);
                        text.Length = 0;
                        text.Append("Players currently in Battle Group:");
                        client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        foreach (GamePlayer player in mybattlegroup.Members.Keys)
                        {
                            i++;
                            text.Length = 0;
                            text.Append(i);
                            text.Append(") ");

                            if (mybattlegroup.IsBGLeader(player) == true)
                            {
                                text.Append(" <Leader> ");
                            }
                            else if (mybattlegroup.IsBGTreasurer(player) == true)
                            {
                                text.Append(" <Treasurer> ");
                            }
                            else
                            {
                                text.Append(" <Member> ");
                            }

                            text.Append(player.Name);

                            client.Out.SendMessage(text.ToString(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            //TODO: make function formatstring                        
                        }
                    }
                    break;
                case "remove":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3 && client.Player.TargetObject is not GamePlayer)
                        {
                            PrintHelp(client);
                            return;
                        }

                        GamePlayer inviteePlayer = ResolveSubjectPlayer(client, args);

                        if (inviteePlayer == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        mybattlegroup.RemoveBattlePlayer(inviteePlayer);
                    }
                    break;
                case "ban":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3)
                        {
                            PrintHelp(client);
                            return;
                        }

                        GamePlayer bannedPlayer = ClientService.Instance.GetPlayerByPartialName(args[2], out _);

                        if (bannedPlayer == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (bannedPlayer == client.Player)
                        {
                            client.Out.SendMessage("You cannot ban yourself from your own battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.BanPlayer(bannedPlayer))
                        {
                            client.Out.SendMessage($"{bannedPlayer.Name}'s account is already banned from your battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        bannedPlayer.Out.SendMessage("You have been banned from the battle group. None of your characters can rejoin it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        mybattlegroup.SendMessageToBattleGroupMembers($"{bannedPlayer.Name} has been banned from the battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "unban":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3)
                        {
                            PrintHelp(client);
                            return;
                        }

                        // Banned players may be offline, so match against the recorded names rather than resolving a client.
                        string unbanName = String.Join(" ", args, 2, args.Length - 2);

                        if (!mybattlegroup.UnbanPlayer(playerName: unbanName, bannedName: out string bannedName))
                        {
                            client.Out.SendMessage($"No single banned player matching '{unbanName}' was found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        client.Out.SendMessage($"{bannedName}'s account is no longer banned from your battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "leave":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        mybattlegroup.RemoveBattlePlayer(client.Player);
                    }
                    break;
                case "listen":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        mybattlegroup.Listen = !mybattlegroup.Listen;
                        string message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.ListenMode") + (mybattlegroup.Listen ? "on." : "off.");
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break; 
                case "promote":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3 && client.Player.TargetObject is not GamePlayer)
                        {
                            PrintHelp(client);
                            return;
                        }

                        GamePlayer inviteePlayer = ResolveSubjectPlayer(client, args);

                        if (inviteePlayer == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        var message = string.Empty;
                        var isMod = mybattlegroup.IsBGModerator(inviteePlayer);

                        if (!isMod)
                        {
                            mybattlegroup.Moderators.Add(inviteePlayer);
                            message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Moderator", inviteePlayer.Name);

                        }
                        else
                        {
                            mybattlegroup.Moderators.Remove(inviteePlayer);
                            message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.RemoveModerator", inviteePlayer.Name);
                        }
                        
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "makeleader":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3)
                        {
                            PrintHelp(client);
                        }

                        string invitename = String.Join(" ", args, 2, args.Length - 2);
                        GamePlayer inviteePlayer = ClientService.Instance.GetPlayerByPartialName(invitename, out _);

                        if (inviteePlayer == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        mybattlegroup.SetBGLeader(inviteePlayer);
                        mybattlegroup.Members[inviteePlayer] = true;
                        string message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NewLeader", inviteePlayer.Name);
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "public":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        mybattlegroup.IsPublic = true;
                        string message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Public");
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "private":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        mybattlegroup.IsPublic = false;
                        string message = LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Private");
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "join":
                    {
                        if (args.Length < 3)
                        {
                            PrintHelp(client);
                            return;
                        }

                        if (client.Player == null)
                            return;

                        BattleGroup oldbattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (oldbattlegroup != null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.AlreadyInBattlegroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        GamePlayer inviteePlayer = ClientService.Instance.GetPlayerByPartialName(args[2], out _);

                        if (inviteePlayer == null || !GameServer.ServerRules.IsSameRealm(client.Player, inviteePlayer, true)) // allow priv level>1 to join anywhere
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (client == inviteePlayer.Client)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.OwnBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        BattleGroup mybattlegroup = inviteePlayer.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NotBattleGroupMember"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (mybattlegroup.IsBGLeader(inviteePlayer) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NotBattleGroupLeader"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (!mybattlegroup.IsPublic)
                        {
                            if (args.Length == 4 && args[3] == mybattlegroup.Password)
                            {
                                mybattlegroup.AddBattlePlayer(client.Player, false);
                            }
                            else
                            {
                                client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NotPublic"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        else
                            mybattlegroup.AddBattlePlayer(client.Player, false);
                    }
                    break;
                case "password":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Password", mybattlegroup.Password) + mybattlegroup.Password, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args[2] == "clear")
                        {
                            mybattlegroup.Password = string.Empty;
                            return;
                        }
                        mybattlegroup.Password = args[2];
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.PasswordChanged", mybattlegroup.Password) + mybattlegroup.Password, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "count":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup curbattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (curbattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupCount", curbattlegroup.Members.Count), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "info":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        GameLiving bgLeader = mybattlegroup.Leader;
                        client.Out.SendMessage($"BG Leader: {(bgLeader != null ? bgLeader.Name : "None")}", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                        client.Out.SendMessage(GroupLootRollService.FormatLootModeLine(mybattlegroup), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);

                        if (mybattlegroup.Moderators == null || mybattlegroup.Moderators.Count == 0)
                        {
                            client.Out.SendMessage("BG Moderator: None", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {
                            foreach (GamePlayer moderator in mybattlegroup.Moderators)
                                client.Out.SendMessage($"BG Moderator: {moderator.Name}", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                        }

                        client.Out.SendMessage($"BG Count: {mybattlegroup.PlayerCount} Players", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "loot":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.Listen == true && (mybattlegroup.IsBGLeader(client.Player) == false))
                        {
                            client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 3)
                        {
                            client.Out.SendMessage("You should use /bg loot normal, /bg loot treasurer or /bg loot split.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args[2] == "normal" || args[2] == "norm" || args[2] == "n" || args[2] == "N" || args[2] == "Norm" || args[2] == "Normal")
                        {
                            mybattlegroup.SetBGLootType(eBGLootType.Normal);
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattleGroupLootNormal"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            mybattlegroup.SendMessageToBattleGroupMembers(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Autosplit.Off"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (args[2] == "treasurer" || args[2] == "treasure" || args[2] == "t" || args[2] == "T" || args[2] == "Treasurer" || args[2] == "Treasure")
                        {
                            mybattlegroup.SetBGLootType(eBGLootType.Treasurer);
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattleGroupLootTreasurer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            mybattlegroup.SendMessageToBattleGroupMembers(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Autosplit.Off"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (args[2] == "split" || args[2] == "auto" || args[2] == "autosplit" || args[2] == "s" || args[2] == "S" || args[2] == "Split" || args[2] == "Auto" || args[2] == "Autosplit")
                        {
                            mybattlegroup.SetBGLootType(eBGLootType.Split);
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattleGroupLootAutoSplit"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            mybattlegroup.SendMessageToBattleGroupMembers(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Autosplit.On"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                case "lootlevel":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.Listen == true && (mybattlegroup.IsBGLeader(client.Player) == false))
                        {
                            client.Player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length == 3)
                        {
                            int id_level;
                            if (!Int32.TryParse((args[2]), out id_level))
                                return;

                            mybattlegroup.SetBGLootLevelThreshold(id_level);
                        }
                        else if (args.Length != 2)
                            return;

                        int threshold = mybattlegroup.GetBGLootLevelThreshold();
                        string thresholdMessage = threshold > 0
                            ? LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupLootThresholdOn", threshold)
                            : LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupLootThresholdOff");
                        client.Out.SendMessage(thresholdMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "treasurer":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (mybattlegroup.IsBGLeader(client.Player) == false)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        string treasname = String.Join(" ", args, 2, args.Length - 2);
                        GamePlayer treasurer;

                        if (string.IsNullOrEmpty(treasname))
                        {
                            // No name given: act on the current target, or clear the treasurer when nothing is targeted.
                            treasurer = client.Player.TargetObject as GamePlayer;

                            if (treasurer == null)
                            {
                                mybattlegroup.SetBGTreasurer(null);
                                client.Out.SendMessage("There is now no treasurer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }
                        else
                        {
                            treasurer = ClientService.Instance.GetPlayerByExactName(treasname);

                            if (treasurer == null)
                            {
                                client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer", treasname), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }

                        if (treasurer.Realm != client.Player.Realm)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer", treasurer.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.IsInTheBattleGroup(treasurer))
                        {
                            client.Out.SendMessage("This player is not in your battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        mybattlegroup.SetBGTreasurer(treasurer);
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupTreasurerOn", treasurer.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        treasurer.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupTreasurerIsYou"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            ply.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupTreasurerIs", treasurer.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        if (mybattlegroup.GetBGTreasurer() == null)
                        {
                            foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                            {
                                ply.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.BattlegroupTreasurerOff"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }
                    break;
                case "recordstart":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.IsBGLeader(client.Player))
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        
                        if (args.Length < 3)
                        {
                            client.Out.SendMessage("You need to specify a valid max roll value (i.e. /bg recordstart 1000)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        int maxRoll;
                        
                        try
                        {
                            maxRoll = Convert.ToInt32(args[2]);
                        }
                        catch (Exception)
                        {
                            client.Out.SendMessage("You need to specify a valid max roll value (i.e. /bg recordstart 1000)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        
                        mybattlegroup.StartRecordingRolls(maxRoll);
                        
                    }
                    break;
                case "recordstop":
                {
                    if (client.Player == null)
                        return;

                    BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                    if (mybattlegroup == null)
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    if (!mybattlegroup.IsBGLeader(client.Player))
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                        
                    mybattlegroup.StopRecordingRolls();
                    mybattlegroup.ShowRollsWindow(client.Player);
                        
                } 
                    break;
                case "showrolls":
                {
                    if (client.Player == null)
                        return;

                    BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                    if (mybattlegroup == null)
                    {
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    mybattlegroup.ShowRollsWindow(client.Player);

                }
                    break;
                case "broadcast":
                case "bc":
                    {
                        if (client.Player == null)
                            return;

                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (!mybattlegroup.IsBGLeader(client.Player))
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (args.Length < 3)
                        {
                            client.Out.SendMessage("Usage: /bg broadcast <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        StringBuilder text = new StringBuilder();
                        text.Append(args[2]);
                        for (int i = 3; i < args.Length; i++)
                        {
                            text.Append(" ");
                            text.Append(args[i]);
                        }

                        string broadcastMessage = $"[{client.Player.Name}]: {text.ToString()}";

                        foreach (GamePlayer ply in mybattlegroup.Members.Keys)
                        {
                            if (ply.IgnoreList.Contains(client.Player)) continue;
                            ply.Out.SendMessage(broadcastMessage, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;

                case "beam":
                    {
                        if (!ServerProperties.Properties.BATTLEGROUP_BEAM_ENABLED)
                        {
                            client.Out.SendMessage("The beam command is currently disabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                        if (mybattlegroup == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.IsBGLeader(client.Player) && !mybattlegroup.IsBGModerator(client.Player))
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (args.Length < 4)
                        {
                            client.Out.SendMessage("Usage: /bg beam <red|yellow|white|remove> <player>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        string colorArg = args[2].ToLower();
                        int effectID = colorArg switch
                        {
                            "red"            => 159,
                            "white"          => 160,
                            "yellow" or "gold" => 161,
                            "remove"         => 0,
                            _ => -1
                        };
                        if (effectID == -1)
                        {
                            client.Out.SendMessage("Valid colors: red, yellow, white, remove.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        string targetName = string.Join(" ", args, 3, args.Length - 3);
                        GamePlayer target = ClientService.Instance.GetPlayerByPartialName(targetName, out _);
                        if (target == null)
                        {
                            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (!mybattlegroup.IsInTheBattleGroup(target))
                        {
                            client.Out.SendMessage("That player is not in your battle group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (effectID == 0)
                        {
                            mybattlegroup.RemoveBeam(target);
                        }
                        else
                        {
                            mybattlegroup.ApplyBeam(target, effectID);
                        }
                    }
                    break;

                default:
                    {
                        PrintHelp(client);
                    }
                    break;
            }
        }

        /// <summary>
        /// Resolves the player a subcommand acts on: the name arguments when given, otherwise the
        /// command user's current target. Returns null if neither yields a player.
        /// </summary>
        private static GamePlayer ResolveSubjectPlayer(GameClient client, string[] args)
        {
            if (args.Length < 3)
                return client.Player.TargetObject as GamePlayer;

            return ClientService.Instance.GetPlayerByPartialName(String.Join(" ", args, 2, args.Length - 2), out _);
        }

        public void PrintHelp(GameClient client)
        {
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Usage"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Help"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Invite"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Who"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Remove"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Leave"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Listen"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Leader"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.MakeLeader"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Public"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Private"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.JoinPublic"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.JoinPrivate"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.PasswordDisplay"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.PasswordClear"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.PasswordNew"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Count"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Groups"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.GroupClass"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Solo"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Loot"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.Treasurer"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.LootLevel"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.RecordStart"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.RecordStop"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.Help.ShowRolls"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg ban <player> - (Leader) Removes a player and blocks their whole account from rejoining", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg unban <player> - (Leader) Lifts a ban, using the character name it was issued on", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg info - Displays the battlegroup leader, loot mode, moderators and player count", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg broadcast <message> - (Leader) Broadcasts a message to all BG members using center screen notification", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg discord <Discord invite ID> - (Leader/Moderator) Sets the battle group Discord invite", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("/bg joindisc - Opens the battle group Discord invite in your browser", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
            if (ServerProperties.Properties.BATTLEGROUP_BEAM_ENABLED)
            {
                client.Out.SendMessage("/bg beam <red|yellow|white|remove> <player> - (Leader/Moderator) Applies or removes a beam effect on a BG member", eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                return;
            }
        }

        protected const string JOIN_BATTLEGROUP_PROPERTY = "JOIN_BATTLEGROUP_PROPERTY";
        public const string PLAYER_INVITE_SENDER = "PLAYER_INVITE_SENDER";
        public static void JoinBattleGroup(GamePlayer player, byte response)
        {
            /*BattleGroup mybattlegroupinvite = player.TempProperties.GetProperty<BattleGroup>(JOIN_BATTLEGROUP_PROPERTY);
            if (mybattlegroupinvite == null) 
                return;*/

            GamePlayer leader = player.TempProperties.GetProperty<GamePlayer>(PLAYER_INVITE_SENDER);
            if (leader == null)
            {
                player.TempProperties.RemoveProperty(JOIN_BATTLEGROUP_PROPERTY);
                player.TempProperties.RemoveProperty(PLAYER_INVITE_SENDER);
                return;
            }


            BattleGroup mybattlegroup = leader.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (mybattlegroup != null)
            {
                //log.Debug("bg");
                lock (mybattlegroup.Lock)
                {
                    if (mybattlegroup.Members.Count < 1)
                    {
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Scripts.Players.Battlegroup.NoBattleGroup"), eChatType.CT_BattleGroup, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    if (response == 0x01)
                    {
                        mybattlegroup.AddBattlePlayer(player, false);
                    }

                }
            }
            else
            {
                //log.Debug("no bg");
                if (response == 0x01)
                {
                    GamePlayer inviteePlayer = ClientService.Instance.GetPlayerByPartialName(leader.Name, out _);

                    if (inviteePlayer != null)
                    {
                        BattleGroup battlegroup = new BattleGroup();

                        lock (battlegroup.Lock)
                        {
                            battlegroup.SetBGLeader(leader);
                            if (battlegroup.AddBattlePlayer(leader, true))
                                battlegroup.AddBattlePlayer(player, false);
                        }
                    }
                    else
                        player.Client.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Scripts.Players.Battlegroup.NoPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                }
            }
            player.TempProperties.RemoveProperty(JOIN_BATTLEGROUP_PROPERTY);
            player.TempProperties.RemoveProperty(PLAYER_INVITE_SENDER);
        }
    }
}
