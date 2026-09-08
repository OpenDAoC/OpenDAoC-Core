using System;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class RestedExperienceUtil
    {
        private const float HOURS_FOR_FULL_RESTED_BUFFER = 168f;

        // Maximum rested buffer units a player can accumulate.
        public const long MAX_RESTED_BUFFER = 50000;

        // How much larger the pool is for a player holding the RestedIncrease standing bonus.
        public const long RESTED_INCREASE_MULTIPLIER = 2;

        // Base values for buffer drain calculations.
        private const long RP_PER_KILL_ESTIMATE = 1000;
        private const long BP_PER_KILL_ESTIMATE = 100;
        private const int CRAFTING_POINTS_PER_FULL_BUFFER = 125;

        public static float CalculateBonus(double timeInHours)
        {
            if (timeInHours < 0)
                return 0f;

            // Rested bonus now scales linearly with offline time up to one full week.
            float bonus = 500f * (float)(timeInHours / HOURS_FOR_FULL_RESTED_BUFFER);
            return Math.Min(500f, bonus);
        }

        /// <summary>
        /// The largest buffer this player may hold. Realm standing is earned separately in each
        /// realm, so the bonus is read for the realm the character is actually playing rather than
        /// for the account as a whole.
        /// </summary>
        public static long GetMaxRestedBuffer(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.RestedIncrease, value: out _)
                ? MAX_RESTED_BUFFER * RESTED_INCREASE_MULTIPLIER
                : MAX_RESTED_BUFFER;
        }

        /// <summary>
        /// Offline hours needed to fill this player's pool from empty. The pool fills at a fixed
        /// rate per hour, so a larger pool takes proportionally longer rather than filling faster.
        /// </summary>
        public static double GetHoursToFillBuffer(GamePlayer player)
        {
            return HOURS_FOR_FULL_RESTED_BUFFER * ((double) GetMaxRestedBuffer(player) / MAX_RESTED_BUFFER);
        }

        /// <summary>How full this player's pool is, as a percentage of what they may hold.</summary>
        public static double GetBufferPercentage(GamePlayer player)
        {
            if (player?.RestedExperience == null)
                return 0.0;

            double percentage = (player.RestedExperience.RestedBuffer / (double) GetMaxRestedBuffer(player)) * 100.0;

            // A player who gave up the bonus keeps what they had, so the reading can overshoot until it drains.
            return Math.Min(100.0, percentage);
        }

        /// <summary>
        /// Buffer earned by one offline stretch. The rate per hour is fixed, so a player whose pool
        /// is larger keeps earning past the week that fills the base pool rather than filling at
        /// twice the speed.
        /// </summary>
        public static long CalculateBufferToAdd(double timeInHours, long maxBuffer)
        {
            if (timeInHours <= 0)
                return 0;

            double earned = MAX_RESTED_BUFFER * (timeInHours / HOURS_FOR_FULL_RESTED_BUFFER);
            return (long) Math.Min(maxBuffer, earned);
        }

        public static long GetXpForLevel(int level)
        {
            return GameServer.ServerRules.GetExperienceForLiving(level);
        }
        
        public static void ApplyRestedExperience(GamePlayer player)
        {
            if (CharacterModeRules.IsRaceTo50(player))
            {
                return;
            }

            if (player.RestedExperience.LastLogoutTime == DateTime.MinValue)
            {
                return;
            }

            TimeSpan offlineDuration = DateTime.Now - player.RestedExperience.LastLogoutTime;
            long maxBuffer = GetMaxRestedBuffer(player);
            long bufferToAdd = CalculateBufferToAdd(offlineDuration.TotalHours, maxBuffer);

            if (bufferToAdd > 0)
            {
                player.RestedExperience.RestedBuffer += bufferToAdd;
                if (player.RestedExperience.RestedBuffer > maxBuffer)
                {
                    player.RestedExperience.RestedBuffer = maxBuffer;
                }

                player.Out.SendMessage("You have accumulated a rested bonus! You will now receive bonus progression.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
        
        public static long CalculateXPDrain(GamePlayer player, long bonusXP)
        {
            long xpPerKill = GetXpForLevel(player.Level);
            if (xpPerKill == 0) return 0;
            double bufferPerXP = (double)MAX_RESTED_BUFFER / (xpPerKill * 50);
            return (long)(bonusXP * bufferPerXP);
        }

        public static long CalculateRPDrain(long bonusRP)
        {
            double bufferPerRP = (double)MAX_RESTED_BUFFER / (RP_PER_KILL_ESTIMATE * 5);
            return (long)(bonusRP * bufferPerRP);
        }

        public static long CalculateBPDrain(long bonusBP)
        {
            double bufferPerBP = (double)MAX_RESTED_BUFFER / (BP_PER_KILL_ESTIMATE * 50);
            return (long)(bonusBP * bufferPerBP);
        }

        public static long CalculateCraftingDrain(long bonusCraftingPoints)
        {
            double bufferPerPoint = (double)MAX_RESTED_BUFFER / CRAFTING_POINTS_PER_FULL_BUFFER;
            return (long)(bonusCraftingPoints * bufferPerPoint);
        }
    }
} 
