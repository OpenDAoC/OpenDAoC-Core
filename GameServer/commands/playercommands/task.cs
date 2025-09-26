using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&task",
        ePrivLevel.Player,
        "Displays task information and allows task management.",
        "/task [info|cancel|abort]")]
    public class TaskCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "task"))
                return;

            if (client.Player == null || !client.Player.IsAlive)
                return;

            // Check for Taskmaster tasks first (higher priority)
            var btPlayer = client.Player as BTPlayer;
            if (btPlayer != null)
            {
                TaskmasterQuest taskmasterTask = TaskmasterService.GetPlayerTask(btPlayer);

                // If the player has a Taskmaster task, handle it with the Taskmaster system
                if (taskmasterTask != null || (args.Length >= 2 && args[1].ToLower() == "cancel"))
                {
                    HandleTaskmasterTask(btPlayer, taskmasterTask, args);
                    return;
                }
            }

            // Fall back to legacy task system if no Taskmaster task exists
            HandleLegacyTask(client.Player, args);
        }

        private void HandleTaskmasterTask(BTPlayer player, TaskmasterQuest task, string[] args)
        {
            // Default to "info" if no argument is provided or just "/task"
            string subCommand = args.Length < 2 ? "info" : args[1].ToLower();

            switch (subCommand)
            {
                case "info":
                    DisplayTaskmasterInfo(player, task);
                    break;
                case "cancel":
                    if (task == null)
                    {
                        player.Out.SendMessage("You don't have an active task to cancel.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        TaskmasterService.CancelPlayerTask(player);
                    }

                    break;
                default:
                    DisplaySyntax(player.Client);
                    break;
            }
        }

        private void HandleLegacyTask(GamePlayer player, string[] args)
        {
            if (args.Length > 1 && args[1].ToLower() == "abort")
            {
                if (player.GameTask != null && player.GameTask.TaskActive)
                    player.GameTask.ExpireTask();
            }
            else
            {
                if (player.GameTask != null)
                    player.GameTask.CheckTaskExpired();

                AbstractTask task = player.GameTask;

                if (task != null && task.TaskActive)
                {
                    var messages = new List<string>();
                    messages.Add("You are on " + task.Name);
                    messages.Add("What to do: " + task.Description);
                    messages.Add(" ");
                    messages.Add("Task will expire at " + task.TimeOut.ToShortTimeString());
                    messages.Add("You have done " + task.TasksDone + " tasks out of " + AbstractTask.MaxTasksDone(player.Level) + " until now.");
                    player.Out.SendCustomTextWindow("Tasks (Snapshot)", messages);
                }
                else if (task != null && task.TasksDone >= AbstractTask.MaxTasksDone(player.Level))
                {
                    player.Out.SendMessage("You can do no more tasks at your current level", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("You have currently no pending task", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private void DisplayTaskmasterInfo(BTPlayer player, TaskmasterQuest task)
        {
            if (task == null)
            {
                player.Out.SendMessage("You don't have an active task. Speak with the Taskmaster to receive one.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Create a list of strings to display
            var taskInfo = new List<string>();

            taskInfo.Add("Your Current Task:\n");
            taskInfo.Add($"Progress: {task.CurrentTaskPoints}/{TaskmasterQuest.MAX_TASK_POINTS} points\n");
            var step = task.CurrentGoal as Step_TaskmasterObjectives;
            if (step != null)
            {
                taskInfo.Add($"Started: {(DateTime.UtcNow - step.StartTime).ToString(@"hh\:mm\:ss")} ago");
                taskInfo.Add($"Taskmaster Location: {GlobalConstants.RealmToName(step.TaskmasterRealm)}");
                taskInfo.Add($"Group Size: {step.GroupSizeAtTaskStart}");
            }

            taskInfo.Add("\nHow to earn points:");

            // Add point earning info based on group size
            if (step != null)
            {
                switch (step.GroupSizeAtTaskStart)
                {
                    case TaskGroupSize.Solo:
                        taskInfo.Add("- Defeating enemy players: 50 points");
                        taskInfo.Add("- Killing enemy guards: 50 points");
                        taskInfo.Add($"- Killing high level mobs (level 45+): Earn 50 points for every 25 kills ({step.GetKillCount(TaskKillType.Mob45Solo)}/25)");
                        taskInfo.Add("- Killing named creatures (level 45-54): 25 points");
                        taskInfo.Add("- Killing named creatures (level 55-59): 50 points");
                        taskInfo.Add("- Killing named creatures (level 60+): 100 points");
                        taskInfo.Add("- Conquering a keep lord: 100 points");
                        break;
                    case TaskGroupSize.Small:
                        taskInfo.Add("- Defeating enemy players: 50 points");
                        taskInfo.Add("- Killing enemy guards: 25 points");
                        taskInfo.Add($"- Killing high level mobs (level 50+): Earn 50 points for every 50 kills ({step.GetKillCount(TaskKillType.Mob50Small)}/50)");
                        taskInfo.Add("- Killing named creatures (level 55-59): 25 points");
                        taskInfo.Add("- Killing named creatures (level 60+): 50 points");
                        taskInfo.Add("- Conquering a keep lord: 100 points");
                        break;
                    case TaskGroupSize.Medium:
                        taskInfo.Add("- Defeating enemy players: 50 points");
                        taskInfo.Add("- Killing enemy guards: 10 points");
                        taskInfo.Add($"- Killing high level mobs (level 55+): Earn 50 points for every 75 kills ({step.GetKillCount(TaskKillType.Mob55Medium)}/75)");
                        taskInfo.Add("- Killing named creatures (level 60+): 25 points");
                        taskInfo.Add("- Conquering a keep lord: 100 points");
                        break;
                    case TaskGroupSize.Large:
                        taskInfo.Add("- Defeating enemy players: 50 points");
                        taskInfo.Add("- Killing enemy guards: 5 points");
                        taskInfo.Add($"- Killing high level mobs (level 55+): Earn 50 points for every 100 kills ({step.GetKillCount(TaskKillType.Mob55Large)}/100)");
                        taskInfo.Add("- Conquering a keep lord: 100 points");
                        break;
                }
            }

            taskInfo.Add("\nNote: You must remain in the appropriate group size to earn points.");

            if (task.CurrentTaskPoints >= TaskmasterQuest.MAX_TASK_POINTS)
            {
                taskInfo.Add("\nYour task is COMPLETE! Return to the Taskmaster to claim your reward.");
            }
            else
            {
                taskInfo.Add("\nUse '/task cancel' to cancel your current task.");
            }

            player.Out.SendCustomTextWindow("Taskmaster Assignment", taskInfo);
        }
    }
}