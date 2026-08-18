using System;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class RestedExperienceUtil
    {
        private const float HOURS_FOR_FULL_RESTED_BUFFER = 168f;

        // Maximum rested buffer units a player can accumulate.
        public const long MAX_RESTED_BUFFER = 50000;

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
            float bonusFactor = CalculateBonus(offlineDuration.TotalHours);

            if (bonusFactor > 0)
            {
                float normalizedFactor = bonusFactor / 500f;

                long bufferToAdd = (long)(MAX_RESTED_BUFFER * normalizedFactor);

                player.RestedExperience.RestedBuffer += bufferToAdd;
                if (player.RestedExperience.RestedBuffer > MAX_RESTED_BUFFER)
                {
                    player.RestedExperience.RestedBuffer = MAX_RESTED_BUFFER;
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
