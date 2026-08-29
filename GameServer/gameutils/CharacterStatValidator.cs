using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    public static class CharacterStatValidator
    {
        public const int PointDistributionBudget = 30;
        private const int CostThreshold1 = 10;
        private const int CostThreshold2 = 15;

        public static bool Validate(DbCoreCharacter character, out int distributedPoints)
        {
            Dictionary<eStat, int> stats = new()
            {
                [eStat.STR] = character.HasStoredBaseStats ? character.BaseStrength : character.Strength,
                [eStat.DEX] = character.HasStoredBaseStats ? character.BaseDexterity : character.Dexterity,
                [eStat.CON] = character.HasStoredBaseStats ? character.BaseConstitution : character.Constitution,
                [eStat.QUI] = character.HasStoredBaseStats ? character.BaseQuickness : character.Quickness,
                [eStat.INT] = character.HasStoredBaseStats ? character.BaseIntelligence : character.Intelligence,
                [eStat.PIE] = character.HasStoredBaseStats ? character.BasePiety : character.Piety,
                [eStat.EMP] = character.HasStoredBaseStats ? character.BaseEmpathy : character.Empathy,
                [eStat.CHR] = character.HasStoredBaseStats ? character.BaseCharisma : character.Charisma
            };

            return Validate(character, stats, out distributedPoints);
        }

        public static bool ValidateCurrentStats(GamePlayer player, out int distributedPoints)
        {
            distributedPoints = 0;

            if (player?.DBCharacter == null || player.CharacterClass == null)
                return false;

            Dictionary<eStat, int> stats = new()
            {
                [eStat.STR] = player.GetBaseStat(eStat.STR),
                [eStat.DEX] = player.GetBaseStat(eStat.DEX),
                [eStat.CON] = player.GetBaseStat(eStat.CON),
                [eStat.QUI] = player.GetBaseStat(eStat.QUI),
                [eStat.INT] = player.GetBaseStat(eStat.INT),
                [eStat.PIE] = player.GetBaseStat(eStat.PIE),
                [eStat.EMP] = player.GetBaseStat(eStat.EMP),
                [eStat.CHR] = player.GetBaseStat(eStat.CHR)
            };

            return ValidateCurrentStats(player, stats, out distributedPoints);
        }

        public static bool ValidateCurrentStats(
            GamePlayer player,
            Dictionary<eStat, int> stats,
            out int distributedPoints)
        {
            distributedPoints = 0;

            if (player?.DBCharacter == null || player.CharacterClass == null)
                return false;

            if (!GlobalConstants.STARTING_STATS_DICT.TryGetValue((eRace)player.Race, out Dictionary<eStat, int> raceStats))
                return false;

            return Validate(
                stats,
                raceStats,
                player.CharacterClass.PrimaryStat,
                player.CharacterClass.SecondaryStat,
                player.CharacterClass.TertiaryStat,
                player.Level,
                out distributedPoints);
        }

        public static bool ValidateBaseStats(
            GamePlayer player,
            Dictionary<eStat, int> stats,
            out int distributedPoints)
        {
            distributedPoints = 0;

            if (player?.DBCharacter == null || player.CharacterClass == null)
                return false;

            if (!GlobalConstants.STARTING_STATS_DICT.TryGetValue((eRace)player.Race, out Dictionary<eStat, int> raceStats))
                return false;

            return Validate(
                stats,
                raceStats,
                player.CharacterClass.PrimaryStat,
                player.CharacterClass.SecondaryStat,
                player.CharacterClass.TertiaryStat,
                player.Level,
                out distributedPoints,
                onlyValidateBaseStats: true);
        }

        public static bool Validate(DbCoreCharacter character, Dictionary<eStat, int> stats, out int distributedPoints,
            bool onlyValidateBaseStats = false)
        {
            ICharacterClass charClass = ScriptMgr.FindCharacterClass(character.Class);
            Dictionary<eStat, int> raceStats = GlobalConstants.STARTING_STATS_DICT[(eRace) character.Race];

            return Validate(
                stats,
                raceStats,
                charClass.PrimaryStat,
                charClass.SecondaryStat,
                charClass.TertiaryStat,
                character.Level,
                out distributedPoints,
                onlyValidateBaseStats);
        }

        public static bool Validate(
            Dictionary<eStat, int> characterStats,
            Dictionary<eStat, int> raceStats,
            eStat primaryStat,
            eStat secondaryStat,
            eStat tertiaryStat,
            int currentLevel,
            out int distributedPoints,
            bool onlyValidateBaseStats = false)
        {
            ArgumentNullException.ThrowIfNull(characterStats);
            ArgumentNullException.ThrowIfNull(raceStats);

            distributedPoints = 0;

            foreach (var entry in raceStats)
            {
                eStat stat = entry.Key;
                int raceAmount = entry.Value;

                if (!characterStats.TryGetValue(stat, out int statAmount))
                {
                    return false;
                }

                int levelAmount = 0;
                if (!onlyValidateBaseStats)
                    levelAmount = GetLevelGrowth(stat, primaryStat, secondaryStat, tertiaryStat, currentLevel);
                int minimumRequired = raceAmount + levelAmount;
                int above = statAmount - minimumRequired;

                if (above < 0)
                {
                    return false;
                }

                distributedPoints += above;
                distributedPoints += Math.Max(0, above - CostThreshold1);
                distributedPoints += Math.Max(0, above - CostThreshold2);
            }
            return distributedPoints == PointDistributionBudget;
        }

        public static int GetLevelGrowth(
            eStat stat,
            eStat primaryStat,
            eStat secondaryStat,
            eStat tertiaryStat,
            int currentLevel)
        {
            int levelAmount = 0;

            for (int level = currentLevel; level > 5; level--)
            {
                if (primaryStat == stat)
                    levelAmount++;

                if (secondaryStat == stat && (level - 6) % 2 == 0)
                    levelAmount++;

                if (tertiaryStat == stat && (level - 6) % 3 == 0)
                    levelAmount++;
            }

            return levelAmount;
        }
    }
}
