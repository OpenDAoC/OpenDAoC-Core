using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using System.Linq;
using System.Security.AccessControl;

namespace Blackthorn.GS
{
    [CmdAttribute(
        "&grouptask",
        ePrivLevel.Player,
        "Commands for managing group task quests",
        "/grouptask reroll - Reroll group objectives",
        "/grouptask status - Show current group quest status"
    )]
    public class GroupTaskCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player is not BTPlayer player)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "reroll":
                    HandleReroll(player);
                    break;
                case "status":
                    HandleStatus(player);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void HandleReroll(BTPlayer player)
        {
            if (player.Group == null)
            {
                player.Out.SendMessage("You must be in a group to reroll group objectives.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Group.MemberCount < 2)
            {
                player.Out.SendMessage("Your group needs at least 2 members to have group objectives.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Group.Leader != player)
            {
                player.Out.SendMessage("Only the group leader can reroll objectives.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Check cooldown (prevent spam)
            if (player.TempProperties.GetProperty("LastGroupTaskReroll", 0L) + 30000 > GameLoop.GameLoopTime)
            {
               // player.Out.SendMessage("You must wait before rerolling objectives again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
              //  return;
            }

            foreach (var p in player.Group.GetPlayersInTheGroup())
            {
                var grpQuest = p.QuestList.Keys.FirstOrDefault(a => a is GroupTaskQuest);
                if (grpQuest != null)
                {
                    grpQuest.AbortQuest();
                }    
            }
            player.Group.GroupTaskQuest = null;
            GroupTaskQuestManager.CreateGroupTaskQuest(player.Group);
            player.TempProperties.SetProperty("LastGroupTaskReroll", GameLoop.GameLoopTime);
            /*

            if (player.Group.RerollGroupTaskQuest())
            {
                player.Out.SendQuestListUpdate();
                player.TempProperties.SetProperty("LastGroupTaskReroll", GameLoop.GameLoopTime);
                player.Group.SendMessageToGroupMembers("Group objectives have been rerolled by the leader!", eChatType.CT_Group, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage("Failed to reroll group objectives. Make sure you are in an area with suitable monsters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }*/
        }

        private void HandleStatus(BTPlayer player)
        {
            if (player.Group == null)
            {
                player.Out.SendMessage("You are not in a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var groupQuest = player.Group.GroupTaskQuest;
            if (groupQuest == null)
            {
                if (player.Group.MemberCount < 2)
                {
                    player.Out.SendMessage("Your group needs at least 2 members to have group objectives.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("No active group quest found. Group objectives should be created automatically.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                return;
            }

            player.Out.SendMessage("=== Group Quest Status ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Group Members: {player.Group.MemberCount}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Quest Created: {groupQuest.CreatedAt:HH:mm:ss}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (groupQuest.Objective != null)
            {
                player.Out.SendMessage("Objectives:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                string status = groupQuest.Objective.IsComplete ? "✓ COMPLETE" : $"{groupQuest.Objective.CurrentCount}/{groupQuest.Objective.TargetCount}";
                player.Out.SendMessage($"  • {groupQuest.Objective.Description} - {status}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage("No objectives found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            player.Out.SendQuestListUpdate();
        }
    }
}
