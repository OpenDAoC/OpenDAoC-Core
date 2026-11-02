using System;
using System.Collections.Generic;

namespace DOL.GS.RealmAbilities
{
    public enum RealmAbilityTrainingResult
    {
        Success,
        AlreadyTrained,
        InvalidLevel,
        RequirementsNotMet,
        InsufficientPoints
    }

    /// <summary>The class catalogue and purchase rules used by player trainers and autonomous bots.</summary>
    public static class RealmAbilityTraining
    {
        public static List<RealmAbility> GetAvailableAbilities(GamePlayer player)
        {
            List<RealmAbility> abilities = SkillBase.GetClassRealmAbilities(player.CharacterClass.ID);
            // Preserve the trainer's index order. Rank-five abilities are granted, never bought.
            for (int i = abilities.Count - 1; i >= 0; i--)
                if (abilities[i] is RR5RealmAbility)
                    abilities.RemoveAt(i);
            return abilities;
        }

        public static int GetTrainedLevel(GamePlayer player, string key)
        {
            foreach (RealmAbility ability in player.GetRealmAbilities())
                if (ability.KeyName.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return ability.Level;
            return 0;
        }

        // The ability must come from GetAvailableAbilities, as indexed by the trainer window.
        public static RealmAbilityTrainingResult Check(GamePlayer player, RealmAbility ability, int targetLevel, out int cost)
        {
            cost = 0;
            if (ability is RR5RealmAbility || targetLevel < 1 || targetLevel > ability.MaxLevel)
                return RealmAbilityTrainingResult.InvalidLevel;
            int level = GetTrainedLevel(player, ability.KeyName);
            if (level >= targetLevel)
                return RealmAbilityTrainingResult.AlreadyTrained;
            for (int i = level; i < targetLevel; i++)
                cost += ability.CostForUpgrade(i);
            if (cost < 0)
                return RealmAbilityTrainingResult.InvalidLevel;
            if (!ability.CheckRequirement(player) || !ability.CheckRequirement(player, targetLevel))
                return RealmAbilityTrainingResult.RequirementsNotMet;
            return player.RealmSpecialtyPoints < cost
                ? RealmAbilityTrainingResult.InsufficientPoints : RealmAbilityTrainingResult.Success;
        }

        public static RealmAbilityTrainingResult TryTrain(GamePlayer player, RealmAbility ability, int targetLevel, out int cost)
        {
            RealmAbilityTrainingResult result = Check(player, ability, targetLevel, out cost);
            if (result != RealmAbilityTrainingResult.Success)
                return result;
            foreach (RealmAbility existing in player.GetRealmAbilities())
            {
                if (!existing.KeyName.Equals(ability.KeyName, StringComparison.OrdinalIgnoreCase))
                    continue;
                existing.Level = targetLevel;
                return RealmAbilityTrainingResult.Success;
            }
            ability.Level = targetLevel;
            player.AddRealmAbility(ability, false);
            return RealmAbilityTrainingResult.Success;
        }
    }
}
