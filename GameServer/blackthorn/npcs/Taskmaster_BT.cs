using DOL.GS.PacketHandler;
using DOL.Database;
using System; // Added for Random

namespace DOL.GS
{
    public class Taskmaster_BT : GameNPC
    {
        public Taskmaster_BT() : base()
        {
            // Set some basic properties to ensure proper functioning
            this.Level = 50;
            this.Model = 2351; // A reasonable default model (guard-like NPC)
            this.Size = 250;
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
                PlayerTask currentTask = TaskmasterService.GetPlayerTask(btPlayer);

                if (currentTask != null)
                {
                    if (currentTask.IsCompleted)
                    {
                        SayTo(btPlayer, "Well done, warrior! You have completed your task. I am granting your rewards now.");
                        TaskmasterService.CompletePlayerTask(btPlayer, this);
                        SayTo(btPlayer, "You may accept another task by selecting [Accept Task].");
                    }
                    else
                    {
                        SayTo(btPlayer, $"You are currently on a task. You have {currentTask.CurrentPoints}/{PlayerTask.MaxPoints} points. Keep up the effort!");
                        SayTo(btPlayer, "You can [Cancel Task] or [Cash In Bounty Points].");
                    }
                }
                else
                {
                    // Player has no task, offer one or BP cash-in
                    SayTo(btPlayer, "Greetings, warrior. Our realm needs your aid.");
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
        public void HandleBPCashIn(BTPlayer player)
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

                long bpToCashIn = player.FrontierParticipant.PersonalBountyPool;

                if (bpToCashIn > 0)
                {
                    // Define conversion rates
                    long goldPerBp = 100;
                    int bpPerRp = 10; // 1 RP per 10 BP

                    long goldAward = bpToCashIn * goldPerBp;
                    long rpAward = bpToCashIn / bpPerRp; // Integer division

                    string rewardMessage = $"You have cashed in {bpToCashIn} personal bounty points. You receive:";
                    bool rewardedSomething = false;

                    if (goldAward > 0)
                    {
                        player.AddMoney(EMoneySource.TaskReward, Money.GetMoney(0, 0, (int)(goldAward / 10000), (int)((goldAward % 10000) / 100), (int)(goldAward % 100)));
                        rewardMessage += $"\n- {Money.GetString(goldAward)}";
                        rewardedSomething = true;
                    }

                    if (rpAward > 0)
                    {
                        player.GainRealmPoints(rpAward, false); // false to not apply modifiers like BP_RATE again
                        rewardMessage += $"\n- {rpAward} Realm Points";
                        rewardedSomething = true;
                    }

                    player.FrontierParticipant.ResetBountyPool(); // Clear PersonalBountyPool
                    FrontierParticipationService.PlayerBountyCashIn(player, bpToCashIn); // Updates TotalEffort

                    if (rewardedSomething)
                    {
                        SayTo(player, rewardMessage);
                    }
                    else
                    {
                        SayTo(player, "You cashed in your bounty points, but they yielded no direct reward this time. Your effort is noted.");
                    }
                }
                else
                {
                    SayTo(player, "You have no personal bounty points to cash in currently.");
                }
            }
            else
            {
                SayTo(player, "Bounty points cannot be cashed in with me at this time.");
            }
        }

    }
}