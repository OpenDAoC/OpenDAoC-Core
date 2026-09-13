using System;
using DOL.Database;
using DOL.Events;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Adds to the amount of power regenerated over time.
    /// Serenity adds 1% of total power pool per ability level.
    /// Bonus scales dynamically whenever player's max mana changes (buffs, gear, level).
    /// </summary>
    public class AtlasOF_SerenityAbility : RAPropertyEnhancer
    {
        private int m_cachedMaxMana = 0;
        private int m_cachedBonus = 0;
        private long m_lastRecalcTime = 0; // Timestamp of last recalculation
        private const long RECALC_THROTTLE_MS = 10000; // 10 seconds in milliseconds

        public AtlasOF_SerenityAbility(DbAbility dba, int level) : base(dba, level, eProperty.PowerRegenerationAmount) { }

        /// <summary>
        /// Calculate the amount as 1% of player's max mana per ability level
        /// </summary>
        private int CalculateAmountForPlayer(GameLiving living, int abilityLevel)
        {
            if (living is not GamePlayer player || abilityLevel < 1)
                return 0;

            // 1% of max mana per ability level
            return Math.Max(1, (int)(player.MaxMana * 0.01 * abilityLevel));
        }

        public override bool CheckRequirement(GamePlayer player)
        {
            return true;
        }

        public override int CostForUpgrade(int level)
        {
            return AtlasRAHelpers.GetCommonUpgradeCostFor5LevelsRA(level);
        }

        public override int GetAmountForLevel(int level)
        {
            return level switch
            {
                1 => 1,
                2 => 2,
                3 => 3,
                4 => 4,
                5 => 5,
                _ => 0,
            };
        }

        public override void Activate(GameLiving living, bool sendUpdates)
        {
            if (m_activeLiving == null)
            {
                m_cachedMaxMana = (living as GamePlayer)?.MaxMana ?? 0;
                m_cachedBonus = CalculateAmountForPlayer(living, Level);
                m_lastRecalcTime = Environment.TickCount64;
                living.AbilityBonus[eProperty.PowerRegenerationAmount] += m_cachedBonus;
                m_activeLiving = living;

                // Subscribe to events that might affect MaxMana
                if (living is GamePlayer player)
                {
                    GameEventMgr.AddHandler(player, GamePlayerEvent.LevelUp, new DOLEventHandler(OnPlayerLevelUp));
                    GameEventMgr.AddHandler(player, GamePlayerEvent.UseSlot, new DOLEventHandler(OnPlayerPropertyMayHaveChanged));
                    GameEventMgr.AddHandler(player, GamePlayerEvent.UseAbility, new DOLEventHandler(OnPlayerPropertyMayHaveChanged));
                }

                if (sendUpdates) SendUpdates(living);
            }
        }

        public override void Deactivate(GameLiving living, bool sendUpdates)
        {
            if (m_activeLiving != null)
            {
                living.AbilityBonus[eProperty.PowerRegenerationAmount] -= m_cachedBonus;

                // Unsubscribe from events
                if (living is GamePlayer player)
                {
                    GameEventMgr.RemoveHandler(player, GamePlayerEvent.LevelUp, new DOLEventHandler(OnPlayerLevelUp));
                    GameEventMgr.RemoveHandler(player, GamePlayerEvent.UseSlot, new DOLEventHandler(OnPlayerPropertyMayHaveChanged));
                    GameEventMgr.RemoveHandler(player, GamePlayerEvent.UseAbility, new DOLEventHandler(OnPlayerPropertyMayHaveChanged));
                }

                if (sendUpdates) SendUpdates(living);
                m_activeLiving = null;
            }
        }

        public override void OnLevelChange(int oldLevel, int newLevel = 0)
        {
            if (newLevel == 0)
                newLevel = Level;

            if (m_activeLiving != null)
            {
                int oldAmount = CalculateAmountForPlayer(m_activeLiving, oldLevel);
                int newAmount = CalculateAmountForPlayer(m_activeLiving, newLevel);
                m_activeLiving.AbilityBonus[eProperty.PowerRegenerationAmount] += newAmount - oldAmount;
                m_cachedBonus = newAmount;
                m_cachedMaxMana = (m_activeLiving as GamePlayer)?.MaxMana ?? 0;
                m_lastRecalcTime = Environment.TickCount64;
                SendUpdates(m_activeLiving);
            }
        }

        /// <summary>
        /// Recalculate the bonus if MaxMana has changed.
        /// Uses throttling to prevent excessive recalculations.
        /// </summary>
        private void RecalculateBonus(bool force = false)
        {
            if (m_activeLiving is not GamePlayer player)
                return;

            // Throttle recalculations: only allow once every 10 seconds
            if (!force)
            {
                long currentTime = Environment.TickCount64;
                if (currentTime - m_lastRecalcTime < RECALC_THROTTLE_MS)
                    return;
                m_lastRecalcTime = currentTime;
            }

            int newMaxMana = player.MaxMana;
            if (newMaxMana == m_cachedMaxMana)
                return; // No change in MaxMana, no need to recalculate

            m_cachedMaxMana = newMaxMana;
            int newBonus = CalculateAmountForPlayer(player, Level);
            int difference = newBonus - m_cachedBonus;

            if (difference != 0)
            {
                player.AbilityBonus[eProperty.PowerRegenerationAmount] += difference;
                m_cachedBonus = newBonus;
                SendUpdates(player);
            }
        }

        /// <summary>
        /// Handle LevelUp events - recalculate immediately (no throttle)
        /// </summary>
        private void OnPlayerLevelUp(DOLEvent e, object sender, EventArgs args)
        {
            RecalculateBonus(force: true);
        }

        /// <summary>
        /// Handle UseSlot and UseAbility events - recalculate with throttle
        /// </summary>
        private void OnPlayerPropertyMayHaveChanged(DOLEvent e, object sender, EventArgs args)
        {
            RecalculateBonus(force: false);
        }
    }
}
