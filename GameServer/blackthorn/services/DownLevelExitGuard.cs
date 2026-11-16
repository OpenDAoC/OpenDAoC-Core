using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Stops a downlevel from being used as an escape. Ending or raising a downlevel turns a
    /// nearly dead low level character back into a full level one, and every downlevel change
    /// that resets damaged pulls sends the mobs home; both must wait until no mob is fighting
    /// the player. "Fighting" is wider than <see cref="GameLiving.InCombatInLast"/>, which only
    /// counts landed hits: a mob that keeps missing, or one the player is running from, still
    /// has them on its aggro list.
    /// </summary>
    public static class DownLevelExitGuard
    {
        private const int ENGAGED_RADIUS = 6000;
        private const int RETRY_INTERVAL = 1000;
        private const string PENDING_END_PROPERTY = "DownLevelExitGuard.PendingEnd";

        public static bool IsEngaged(GamePlayer player, int combatLockoutMilliseconds = DownLevelActivationPolicy.ActiveAdjustmentCombatLockoutMilliseconds)
        {
            if (player.InCombatInLast(combatLockoutMilliseconds))
                return true;

            HashSet<GameLiving> playerAndPets = [player];

            if (player.ControlledBrain?.Body is GameNPC pet)
                playerAndPets.Add(pet);

            foreach (GameNPC npc in player.GetNPCsInRadius(ENGAGED_RADIUS))
            {
                if (!npc.IsAlive || playerAndPets.Contains(npc))
                    continue;

                if (npc.Brain is IControlledBrain controlledBrain && controlledBrain.GetPlayerOwner() == player)
                {
                    if (npc.InCombatInLast(combatLockoutMilliseconds))
                        return true;

                    playerAndPets.Add(npc);
                    continue;
                }

                if (npc.Brain is not StandardMobBrain brain)
                    continue;

                foreach (GameLiving living in playerAndPets)
                {
                    if (brain.IsInAggroList(living))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Ends the player's downlevel now when nothing is fighting them, otherwise keeps it until
        /// nothing is. Returns true when it ended straight away.
        /// </summary>
        public static bool EndWhenDisengaged(GamePlayer player)
        {
            if (!IsEngaged(player))
            {
                CancelPendingEnd(player);
                End(player);
                return true;
            }

            byte heldLevel = player.DownLevelTo;

            if (heldLevel == 0 || EffectListService.GetEffectOnTarget(player, eEffect.DownLevel) == null)
            {
                player.DownLevelTo = 0;
                return true;
            }

            CancelPendingEnd(player);
            ECSGameTimer timer = new(player, timer => Retry(player, heldLevel), RETRY_INTERVAL);
            player.TempProperties.SetProperty(PENDING_END_PROPERTY, timer);
            timer.Start(RETRY_INTERVAL);
            player.Out.SendMessage($"You stay at level {heldLevel} until nothing is fighting you.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            return false;
        }

        public static void CancelPendingEnd(GamePlayer player)
        {
            if (player.TempProperties.GetProperty<ECSGameTimer>(PENDING_END_PROPERTY) is ECSGameTimer timer)
            {
                timer.Stop();
                player.TempProperties.RemoveProperty(PENDING_END_PROPERTY);
            }
        }

        private static int Retry(GamePlayer player, byte heldLevel)
        {
            // Something else took charge of the player's level (a new downlevel, group sync, a
            // dungeon objective, release), so this end no longer applies.
            if (player.ObjectState is not GameObject.eObjectState.Active ||
                !player.IsAlive ||
                player.DownLevelTo != heldLevel ||
                player.Group?.LevelSyncEnabled == true ||
                player is BTPlayer { HeldDownLevel: > 0 } ||
                EffectListService.GetEffectOnTarget(player, eEffect.DownLevel) == null)
            {
                player.TempProperties.RemoveProperty(PENDING_END_PROPERTY);
                return 0;
            }

            if (IsEngaged(player))
                return RETRY_INTERVAL;

            player.TempProperties.RemoveProperty(PENDING_END_PROPERTY);
            End(player);
            return 0;
        }

        private static void End(GamePlayer player)
        {
            EffectListService.GetEffectOnTarget(player, eEffect.DownLevel)?.End();
            player.DownLevelTo = 0;
        }
    }
}
