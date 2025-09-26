using DOL.GS.PacketHandler;
using DOL.Database;
using System; // Added for Random
using Blackthorn.GS;

namespace DOL.GS
{
    public class Taskmaster_BT : GameNPC
    {
        public Taskmaster_BT() : base()
        {
            // Set some basic properties to ensure proper functioning
            this.Level = 50;
            this.Model = 98; // A reasonable default model (guard-like NPC)
            this.Size = 75;
            this.MaxSpeedBase = 0;
            this.RespawnInterval = -1; // No auto-respawn, managed by service
            this.Flags = GameNPC.eFlags.PEACE; // Cannot be attacked
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player)) return false;

            if (player == null || !player.Client.IsPlaying) return false;
            
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer == null) return false;

            if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt == this)
            {
                TaskmasterQuest currentTask = TaskmasterService.GetPlayerTask(btPlayer);

                if (currentTask != null)
                {
                    if (currentTask.CurrentTaskPoints >= TaskmasterQuest.MAX_TASK_POINTS)
                    {
                        SayTo(btPlayer, "Well done, warrior! You have completed your task. I am granting your rewards now.");
                        TaskmasterService.CompletePlayerTask(btPlayer, this);
                        SayTo(btPlayer, "You may accept another task by selecting [Accept Task].");
                    }
                    else
                    {
                        SayTo(btPlayer, $"You are currently on a task. You have {currentTask.CurrentTaskPoints}/{TaskmasterQuest.MAX_TASK_POINTS} points. Keep up the effort!");
                        SayTo(btPlayer, "You can [Cancel Task] or [Cash In Bounty Points].");
                    }
                }
                else
                {
                    // Player has no task, offer one or BP cash-in
                    SayTo(btPlayer, "Greetings, warrior. Your realm needs your aid.");
                    SayTo(btPlayer, "You may [Accept Task] or [Cash In Bounty Points].");
                }
                return true;
            }
            else
            {
                SayTo(btPlayer, "I have no business with you at this moment.");
                return false;
            }
        }
        
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source == null || !(source is GamePlayer player))
                return false;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer == null) return false;

            if (!IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
            {
                SayTo(btPlayer, "You are too far away to interact with me.");
                return false;
            }

            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt != this)
            {
                SayTo(btPlayer, "I have no business with you at this moment.");
                return false;
            }

            switch (text.ToLower())
            {
                case "accept task":
                    var existingTask = TaskmasterService.GetPlayerTask(btPlayer);
                    if (existingTask != null)
                    {
                        SayTo(btPlayer, "You already have a task.");
                    }
                    else
                    {
                        TaskmasterService.CreatePlayerTask(btPlayer);
                        SayTo(btPlayer, "Your task has been assigned. Good luck.");
                    }
                    break;

                case "cancel task":
                    var taskToCancel = TaskmasterService.GetPlayerTask(btPlayer);
                    if (taskToCancel == null)
                    {
                        SayTo(btPlayer, "You do not have a task to cancel.");
                    }
                    else
                    {
                        TaskmasterService.CancelPlayerTask(btPlayer);
                        SayTo(btPlayer, "Your task has been cancelled as requested.");
                    }
                    break;
                
                case "cash in bounty points":
                    HandleBPCashIn(btPlayer);
                    break;

                default:
                    return false;
            }

            return true;
        }

        // Called when BP cash-in happens via this NPC.
        private void HandleBPCashIn(BTPlayer player)
        {
            if (player == null || !player.Client.IsPlaying) return;

            if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt == this)
            {
                if (player.FrontierParticipant == null)
                {
                    SayTo(player, "I am unable to access your bounty point records at this time.");
                    log.Warn($"Player {player.Name} tried to cash in BPs with Taskmaster but has no FrontierParticipant object.");
                    return;
                }

                CashInBountyForPlayer(player, this);
            }
            else
            {
                SayTo(player, "Bounty points cannot be cashed in with me at this time.");
            }
        }

        public static void CashInBountyForPlayer(BTPlayer player, GameNPC npc)
        {
            if (player.FrontierParticipant?.PersonalBountyPool > 0)
            {
                npc.SayTo(player, "You have cashed in your bounty point bonus!"); // rewards will be displayed by the functions below
                var bountyToAward = player.FrontierParticipant.PersonalBountyPool;
                player.GainBountyPoints(bountyToAward, false); // This makes the pooled BPs liquid.
                player.FrontierParticipant.ResetBountyPool(); // Clears PersonalBountyPool.
                FrontierParticipationService.PlayerBountyCashIn(player, bountyToAward); // Updates TotalEffort.
            }
            else
            {
                npc.SayTo(player, "You have no bounty points in your personal pool to cash in.");
            }
        }
    }
}