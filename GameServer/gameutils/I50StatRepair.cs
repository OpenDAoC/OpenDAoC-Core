using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Restores i50 characters to their stored base/allocation stats plus the correct
    /// level-based stat growth.
    /// </summary>
    public static class I50StatRepair
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(I50StatRepair));

        private static readonly eStat[] CharacterStats =
        {
            eStat.STR,
            eStat.DEX,
            eStat.CON,
            eStat.QUI,
            eStat.INT,
            eStat.PIE,
            eStat.EMP,
            eStat.CHR
        };

        /// <summary>
        /// Rebuilds the expected level-50 stat values from the stored creation/allocation
        /// values. The expected values are validated before anything is changed. Older
        /// characters without stored base stats use the narrower one-growth fallback.
        /// </summary>
        public static bool TryRepair(GamePlayer player, out int adjustedStatPoints)
        {
            adjustedStatPoints = 0;

            if (player?.DBCharacter == null
                || player.Level != GamePlayer.MAX_LEVEL
                || !player.HasCharacterMode(CharacterMode.I50)
                || player.CharacterClass == null
                || !player.CharacterClass.HasAdvancedFromBaseClass())
            {
                return false;
            }

            if (CharacterStatValidator.ValidateCurrentStats(player, out _))
            {
                return false;
            }

            Dictionary<eStat, int> expectedStats = new();
            Dictionary<eStat, int> correctedStoredBaseStats = null;

            if (player.DBCharacter.HasStoredBaseStats)
            {
                Dictionary<eStat, int> storedBaseStats = GetStoredBaseStats(player.DBCharacter);
                if (CharacterStatValidator.ValidateBaseStats(player, storedBaseStats, out _))
                {
                    foreach (eStat stat in CharacterStats)
                        expectedStats[stat] = storedBaseStats[stat] + GetLevelGrowth(player, stat);
                }
                else
                {
                    correctedStoredBaseStats = new Dictionary<eStat, int>();
                    foreach (eStat stat in CharacterStats)
                    {
                        int growth = GetLevelGrowth(player, stat);
                        if (player.GetBaseStat(stat) != storedBaseStats[stat] + growth)
                            return false;

                        correctedStoredBaseStats[stat] = storedBaseStats[stat] - growth;
                        expectedStats[stat] = storedBaseStats[stat];
                    }

                    if (!CharacterStatValidator.ValidateBaseStats(player, correctedStoredBaseStats, out _))
                        return false;
                }
            }
            else
            {
                foreach (eStat stat in CharacterStats)
                    expectedStats[stat] = player.GetBaseStat(stat) - GetLevelGrowth(player, stat);
            }

            if (!CharacterStatValidator.ValidateCurrentStats(player, expectedStats, out _))
                return false;

            Dictionary<eStat, int> appliedDifferences = new();
            int totalAdjustedStatPoints = 0;
            foreach (eStat stat in CharacterStats)
            {
                int difference = expectedStats[stat] - player.GetBaseStat(stat);
                if (difference < short.MinValue || difference > short.MaxValue)
                    return false;

                appliedDifferences[stat] = difference;
                totalAdjustedStatPoints += Math.Abs(difference);
            }

            if (totalAdjustedStatPoints == 0)
                return false;

            Dictionary<eStat, int> originalStats = new();
            foreach (eStat stat in CharacterStats)
            {
                originalStats[stat] = player.GetBaseStat(stat);
                int difference = appliedDifferences[stat];
                if (difference != 0)
                    player.ChangeBaseStat(stat, (short)difference);
            }

            if (!CharacterStatValidator.ValidateCurrentStats(player, out _))
            {
                foreach (eStat stat in CharacterStats)
                {
                    int difference = appliedDifferences[stat];
                    if (difference != 0)
                        player.ChangeBaseStat(stat, (short)-difference);
                }

                return false;
            }

            if (correctedStoredBaseStats != null)
                StoreBaseStats(player.DBCharacter, correctedStoredBaseStats);

            adjustedStatPoints = totalAdjustedStatPoints;
            player.Health = player.Health;
            player.Mana = player.Mana;

            List<string> changes = new();
            foreach (eStat stat in CharacterStats)
            {
                if (originalStats[stat] != expectedStats[stat])
                    changes.Add($"{stat} {originalStats[stat]}->{expectedStats[stat]}");
            }

            if (correctedStoredBaseStats != null)
            {
                foreach (eStat stat in CharacterStats)
                {
                    if (expectedStats[stat] != correctedStoredBaseStats[stat])
                        changes.Add($"base {stat} {expectedStats[stat]}->{correctedStoredBaseStats[stat]}");
                }
            }

            Log.Info($"Repaired i50 stats for {player.Name} ({player.ObjectId}): {string.Join(", ", changes)}.");
            return adjustedStatPoints > 0;
        }

        private static int GetLevelGrowth(GamePlayer player, eStat stat)
        {
            return CharacterStatValidator.GetLevelGrowth(
                stat,
                player.CharacterClass.PrimaryStat,
                player.CharacterClass.SecondaryStat,
                player.CharacterClass.TertiaryStat,
                player.Level);
        }

        private static Dictionary<eStat, int> GetStoredBaseStats(DbCoreCharacter character)
        {
            return new Dictionary<eStat, int>
            {
                [eStat.STR] = character.BaseStrength,
                [eStat.DEX] = character.BaseDexterity,
                [eStat.CON] = character.BaseConstitution,
                [eStat.QUI] = character.BaseQuickness,
                [eStat.INT] = character.BaseIntelligence,
                [eStat.PIE] = character.BasePiety,
                [eStat.EMP] = character.BaseEmpathy,
                [eStat.CHR] = character.BaseCharisma
            };
        }

        private static void StoreBaseStats(DbCoreCharacter character, Dictionary<eStat, int> stats)
        {
            character.StoreBaseStats(
                stats[eStat.STR],
                stats[eStat.DEX],
                stats[eStat.CON],
                stats[eStat.QUI],
                stats[eStat.INT],
                stats[eStat.PIE],
                stats[eStat.EMP],
                stats[eStat.CHR]);
        }
    }
}
