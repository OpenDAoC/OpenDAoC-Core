using System;

namespace DOL.GS
{
    /// <summary>
    /// Where one realm stands on relics. Holding both of its own relics and nothing else is the
    /// normal state, and every bonus and penalty measures from there: an enemy relic mounted on one
    /// of the realm's pads counts for it, and one of its own relics mounted by an enemy realm counts
    /// against it. A relic being carried or lying loose counts for nobody.
    /// </summary>
    public readonly struct RealmRelicState
    {
        public RealmRelicState(int enemyStrengthRelics, int enemyMagicRelics, int homeRelicsLost)
        {
            EnemyStrengthRelics = enemyStrengthRelics;
            EnemyMagicRelics = enemyMagicRelics;
            HomeRelicsLost = homeRelicsLost;
        }

        public int EnemyStrengthRelics { get; }
        public int EnemyMagicRelics { get; }
        public int HomeRelicsLost { get; }

        public int EnemyRelics => EnemyStrengthRelics + EnemyMagicRelics;

        public bool IsNormal => EnemyRelics == 0 && HomeRelicsLost == 0;

        public int GetEnemyRelics(eRelicType type)
        {
            return type is eRelicType.Strength ? EnemyStrengthRelics : EnemyMagicRelics;
        }

        /// <summary>What every relic scaled standing bonus is worth to this realm, where 1.0 is unchanged.</summary>
        public double StandingFactor => RelicBonusPolicy.GetStandingFactor(enemyRelics: EnemyRelics, homeRelicsLost: HomeRelicsLost);
    }

    /// <summary>
    /// The rules of what relics are worth, with no world state, so every number can be tested on its
    /// own. <see cref="RelicMgr"/> reads the relics and hands a <see cref="RealmRelicState"/> in.
    ///
    /// Relics pay out in two ways. The flat bonuses are the realm's alone and come only from enemy
    /// relics: more damage against monsters and structures, and stronger guards. The standing factor
    /// scales the realm standing bonuses of everyone playing the realm, up for each enemy relic held
    /// and down for each of its own an enemy holds.
    /// </summary>
    public static class RelicBonusPolicy
    {
        /// <summary>Share added to a standing bonus for each enemy relic the realm holds.</summary>
        public const double StandingGainPerEnemyRelic = 0.20;

        /// <summary>Share taken off a standing bonus for each of the realm's own relics an enemy holds.</summary>
        public const double StandingLossPerHomeRelicLost = 0.10;

        /// <summary>Standing points added to the daily cap for each enemy relic, and taken off for each home relic lost.</summary>
        public const int DailyCapPerRelic = 1;

        /// <summary>
        /// More damage against a monster for each enemy relic of the matching type: Strength for
        /// weapons, Magic for spells.
        /// </summary>
        public const double MonsterDamagePerEnemyRelic = 0.10;

        /// <summary>More damage against a structure for each enemy relic of either type.</summary>
        public const double StructureDamagePerEnemyRelic = 0.10;

        /// <summary>More damage and health for the realm's guards for each enemy relic of either type.</summary>
        public const double GuardBonusPerEnemyRelic = 0.10;

        /// <summary>
        /// The most enemy relics a realm can hold at once: two of each type, and only while it still
        /// holds its own of the same type.
        /// </summary>
        public const int MaxEnemyRelics = 4;

        /// <summary>The largest standing factor a realm can reach.</summary>
        public const double MaxStandingFactor = 1.0 + StandingGainPerEnemyRelic * MaxEnemyRelics;

        public static double GetStandingFactor(int enemyRelics, int homeRelicsLost)
        {
            return 1.0 + StandingGainPerEnemyRelic * Math.Max(0, enemyRelics) - StandingLossPerHomeRelicLost * Math.Max(0, homeRelicsLost);
        }

        /// <summary>
        /// Scales a standing multiplier by its distance from no change, so 1.15 at a factor of 1.2
        /// becomes 1.18 and a 0.5 reduction becomes 0.4. A reduction never passes zero.
        /// </summary>
        public static double ScaleMultiplier(double value, double factor)
        {
            return Math.Max(0.0, 1.0 + (value - 1.0) * factor);
        }

        /// <summary>Scales a standing amount literally, so 3 masterpiece points at a factor of 1.2 become 3.6.</summary>
        public static double ScaleAmount(double value, double factor)
        {
            return value * factor;
        }

        /// <summary>
        /// Scales a share that costs the player, the other way round from a bonus: an enemy relic
        /// shrinks it and a lost home relic grows it, by the same steps.
        /// </summary>
        public static double ScaleCost(double cost, double factor)
        {
            return Math.Max(0.0, cost * (2.0 - factor));
        }

        /// <summary>A whole reward scaled by the factor, rounded down.</summary>
        public static long ScaleReward(long amount, double factor)
        {
            return amount <= 0 || factor <= 0.0 ? 0 : (long) Math.Floor(amount * factor + 1e-9);
        }

        public static int GetDailyCap(int baseCap, in RealmRelicState state)
        {
            return Math.Max(1, baseCap + (state.EnemyRelics - state.HomeRelicsLost) * DailyCapPerRelic);
        }

        /// <summary>
        /// The frontier resource carry cap for a holder of the standing bonus. Only what the bonus
        /// adds above the base cap is scaled, and a part of a resource is never carried.
        /// </summary>
        public static int GetResourceCarryCap(int baseCap, int standingCap, double factor)
        {
            int gained = Math.Max(0, standingCap - baseCap);
            return baseCap + (int) Math.Floor(gained * factor + 1e-9);
        }

        public static double GetMonsterDamageMultiplier(in RealmRelicState state, eRelicType type)
        {
            return 1.0 + MonsterDamagePerEnemyRelic * state.GetEnemyRelics(type);
        }

        public static double GetStructureDamageMultiplier(in RealmRelicState state)
        {
            return 1.0 + StructureDamagePerEnemyRelic * state.EnemyRelics;
        }

        public static double GetGuardMultiplier(in RealmRelicState state)
        {
            return 1.0 + GuardBonusPerEnemyRelic * state.EnemyRelics;
        }

        /// <summary>
        /// How much faster a supply camp generates resources for the realm holding it, where 1.0 is
        /// the ordinary pace. Each enemy relic adds <paramref name="percentPerEnemyRelic"/> to the
        /// rate, so 25% a relic makes a camp of a realm holding two generate half again as fast.
        /// </summary>
        public static double GetCampResourceRateMultiplier(in RealmRelicState state, int percentPerEnemyRelic)
        {
            return 1.0 + Math.Max(0, percentPerEnemyRelic) * 0.01 * state.EnemyRelics;
        }

        /// <summary>The time between two resources a camp generates, at its relic rate. Never below 1 ms.</summary>
        public static int GetCampResourceIntervalMs(int baseIntervalMs, in RealmRelicState state, int percentPerEnemyRelic)
        {
            return Math.Max(1, (int) Math.Round(baseIntervalMs / GetCampResourceRateMultiplier(state, percentPerEnemyRelic)));
        }

        /// <summary>
        /// The share of a keep door or wall's health one resource repair restores, as a percentage:
        /// the base share plus <paramref name="percentPerEnemyRelic"/> for each enemy relic the
        /// repairer's realm holds.
        /// </summary>
        public static int GetRepairPercent(int basePercent, in RealmRelicState state, int percentPerEnemyRelic)
        {
            return basePercent + Math.Max(0, percentPerEnemyRelic) * state.EnemyRelics;
        }
    }
}
