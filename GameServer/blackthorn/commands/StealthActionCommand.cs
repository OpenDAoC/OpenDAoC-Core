using System;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.Events;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    //[Cmd(
    //    "&pickpocket",
    //    ePrivLevel.Player,
    //    "Attempt a pickpocket on a target NPC.",
    //    "/pickpocket"
    //    )]
    public class PickPocketCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "pickpocket"))
                return;

            BTPlayer player = client.Player as BTPlayer;

            // Check if player is alive
            if (!player.IsAlive)
            {
                client.Out.SendMessage("You cannot pickpocket while dead.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Check if player is in combat
            if (player.InCombat)
            {
                client.Out.SendMessage("You cannot pickpocket while in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            TownTheftSystem.TheftType theftType = TownTheftSystem.TheftType.Pickpocket;
            TownTheftSystem.TheftDifficulty difficulty = TownTheftSystem.TheftDifficulty.Medium;

            // Get target NPC
            GameLiving target = client.Player.TargetObject as GameLiving;
            if (target == null || !(target is GameNPC))
            {
                client.Out.SendMessage("You must target an NPC to pickpocket.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GameNPC npc = target as GameNPC;

            // Check distance to target
            if (!player.IsWithinRadius(npc, 128)) // 128 units = close proximity
            {
                client.Out.SendMessage("You must be closer to your target to pickpocket.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GameNPC currentStealthTarget = player.TempProperties.GetProperty<GameNPC>("STEALTH_ACTION_TARGET");
            if (currentStealthTarget != null)
            {
                return;
            }
            // Calculate timer duration based on difficulty
            int timerDuration = GetTimerDuration(difficulty);

            // Display the timer window with appropriate title based on theft type
            string timerTitle = GetTimerTitle(theftType);
            player.Out.SendTimerWindow(timerTitle, timerDuration);
            player.Emote(eEmote.PlayerPrepare);

            // Store the target NPC ID in temp properties
            player.TempProperties.SetProperty("STEALTH_ACTION_TARGET", npc);
            player.TempProperties.SetProperty("STEALTH_ACTION_TYPE", theftType);
            player.TempProperties.SetProperty("STEALTH_ACTION_DIFFICULTY", difficulty);
            player.TempProperties.SetProperty("STEALTH_ACTION_START_TIME", player.CurrentRegion.Time);

            // Schedule the theft attempt after the timer completes
            ECSGameTimer stealthTimer = new ECSGameTimer(player);
            stealthTimer.Callback = new ECSGameTimer.ECSTimerCallback(ProcessTheftAfterTimer);
            stealthTimer.Start(timerDuration * 1000);

            // Store the timer reference in case we need to cancel it
            player.TempProperties.SetProperty("STEALTH_ACTION_TIMER", stealthTimer);

            // Register event handlers to monitor player movement and combat
            GameEventMgr.AddHandler(player, GameLivingEvent.Moving, new DOLEventHandler(OnPlayerMoving));
            GameEventMgr.AddHandler(player, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnPlayerAttacked));
            GameEventMgr.AddHandler(player, GameLivingEvent.AttackFinished, new DOLEventHandler(OnPlayerAttacked));

            // Notify player that the action has begun
            client.Out.SendMessage($"You begin your {theftType.ToString().ToLower()} attempt...",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Processes the theft attempt after the timer completes
        /// </summary>
        private int ProcessTheftAfterTimer(ECSGameTimer timer)
        {
            BTPlayer player = timer.Owner as BTPlayer;
            if (player == null)
                return 0;

            // Retrieve stored data from temp properties
            GameNPC npc = player.TempProperties.GetProperty<GameNPC>("STEALTH_ACTION_TARGET");
            TownTheftSystem.TheftType theftType = player.TempProperties.GetProperty<TownTheftSystem.TheftType>("STEALTH_ACTION_TYPE");
            TownTheftSystem.TheftDifficulty difficulty = player.TempProperties.GetProperty<TownTheftSystem.TheftDifficulty>("STEALTH_ACTION_DIFFICULTY");

            // Clean up temp properties
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TARGET");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TYPE");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_DIFFICULTY");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_START_TIME");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TIMER");

            // Remove event handlers
            GameEventMgr.RemoveHandler(player, GameLivingEvent.Moving, new DOLEventHandler(OnPlayerMoving));
            GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnPlayerAttacked));
            GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackFinished, new DOLEventHandler(OnPlayerAttacked));
 

            // If NPC is no longer valid, abort
            if (npc == null)
            {
                player.Out.SendMessage("Your target is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            // Check if player moved too far from the target
            if (!player.IsWithinRadius(npc, 128))
            {
                player.Out.SendMessage("You moved too far away from your target and failed your pickpocket.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            // Check if player entered combat
            if (player.InCombat)
            {
                player.Out.SendMessage("You entered combat and failed pickpocketting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            player.Out.SendCloseTimerWindow();
            // Attempt the theft
            bool processed = TownInfluenceInteractions.ProcessTheftAttempt(player, npc, theftType, difficulty);

            if (!processed)
            {
                player.Out.SendMessage("You cannot pickpcoket here.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return 0;
        }

        /// <summary>
        /// Gets the timer duration based on difficulty
        /// </summary>
        private int GetTimerDuration(TownTheftSystem.TheftDifficulty difficulty)
        {
            switch (difficulty)
            {
                case TownTheftSystem.TheftDifficulty.Easy:
                    return 3;
                case TownTheftSystem.TheftDifficulty.Medium:
                    return 5;
                case TownTheftSystem.TheftDifficulty.Hard:
                    return 8;
                case TownTheftSystem.TheftDifficulty.VeryHard:
                    return 12;
                default:
                    return 5;
            }
        }

        /// <summary>
        /// Gets the timer title based on theft type
        /// </summary>
        private string GetTimerTitle(TownTheftSystem.TheftType theftType)
        {
            switch (theftType)
            {
                case TownTheftSystem.TheftType.Pickpocket:
                    return "Pickpocketing...";
                case TownTheftSystem.TheftType.ShoplifterItem:
                    return "Shoplifting...";
                case TownTheftSystem.TheftType.Burglary:
                    return "Burglary in progress...";
                default:
                    return "Stealth action...";
            }
        }

        /// <summary>
        /// Handles player movement during a stealth action
        /// </summary>
        private void OnPlayerMoving(DOLEvent e, object sender, EventArgs args)
        {
            BTPlayer player = sender as BTPlayer;
            if (player == null)
                return;

            // Get the target NPC ID and timer
            string npcID = player.TempProperties.GetProperty<string>("STEALTH_ACTION_TARGET");
            ECSGameTimer timer = player.TempProperties.GetProperty<ECSGameTimer>("STEALTH_ACTION_TIMER");

            if (npcID == null || timer == null)
                return;

            // Find the target NPC
            GameNPC npc = null;
            foreach (GameNPC potentialNPC in player.GetNPCsInRadius(256))
            {
                if (potentialNPC.ObjectID.ToString() == npcID)
                {
                    npc = potentialNPC;
                    break;
                }
            }

            // If NPC is not found or player moved too far, cancel the action
            if (npc == null || !player.IsWithinRadius(npc, 128))
            {
                CancelStealthAction(player, "You moved too far away from your target and failed pickpocketting.");
            }
        }

        /// <summary>
        /// Handles player combat during a stealth action
        /// </summary>
        private void OnPlayerAttacked(DOLEvent e, object sender, EventArgs args)
        {
            BTPlayer player = sender as BTPlayer;
            if (player == null)
                return;

            // Check if player is performing a stealth action
            ECSGameTimer timer = player.TempProperties.GetProperty<ECSGameTimer>("STEALTH_ACTION_TIMER");
            if (timer == null)
                return;

            // Cancel the stealth action
            CancelStealthAction(player, "You entered combat and failed pickpocketting.");
        }

        /// <summary>
        /// Cancels an in-progress stealth action
        /// </summary>
        private void CancelStealthAction(BTPlayer player, string message)
        {
            // Get the timer
            ECSGameTimer timer = player.TempProperties.GetProperty<ECSGameTimer>("STEALTH_ACTION_TIMER");
            if (timer == null)
                return;

            // Stop the timer
            timer.Stop();

            // Clean up temp properties
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TARGET");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TYPE");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_DIFFICULTY");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_START_TIME");
            player.TempProperties.RemoveProperty("STEALTH_ACTION_TIMER");

            // Remove event handlers
            GameEventMgr.RemoveHandler(player, GameLivingEvent.Moving, new DOLEventHandler(OnPlayerMoving));
            GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnPlayerAttacked));
            GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackFinished, new DOLEventHandler(OnPlayerAttacked));

            // Notify player
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
