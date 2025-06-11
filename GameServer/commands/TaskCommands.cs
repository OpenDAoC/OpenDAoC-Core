using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&task",
        ePrivLevel.Player,
        "Taskmaster commands.",
        "/task <accept | cancel | cashin>")]
    public class TaskCommands : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player == null || !client.Player.IsAlive)
                return;

            var player = client.Player as BTPlayer;
            if (player == null) return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            var taskmaster = player.TargetObject as Taskmaster_BT;
            if (taskmaster == null || !taskmaster.IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
            {
                player.Out.SendMessage("You must be targeting the Taskmaster to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt != taskmaster)
            {
                player.Out.SendMessage("This Taskmaster is not active.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string command = args[1].ToLower();
            switch (command)
            {
                case "accept":
                    var existingTask = TaskmasterService.GetPlayerTask(player);
                    if (existingTask != null)
                    {
                        player.Out.SendMessage("You already have a task.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        TaskmasterService.CreatePlayerTask(player);
                        taskmaster.SayTo(player, "Your task has been assigned. Good luck.");
                    }
                    break;

                case "cancel":
                    var taskToCancel = TaskmasterService.GetPlayerTask(player);
                    if (taskToCancel == null)
                    {
                        player.Out.SendMessage("You do not have a task to cancel.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        TaskmasterService.CancelPlayerTask(player);
                        taskmaster.SayTo(player, "Your task has been cancelled as requested.");
                    }
                    break;
                
                case "cashin":
                     taskmaster.HandleBPCashIn(player);
                     break;

                default:
                    DisplaySyntax(client);
                    break;
            }
        }
    }
} 