using System;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.Database;

namespace DOL.GS.Quests
{
    /// <summary>
    /// World-owned reward quest definition. NPCs and global caches store this type.
    /// It has no player, character quest row, or mutable player progress.
    /// </summary>
    public class RewardQuestTemplate : RewardQuestBase, IEquatable<RewardQuestTemplate>
    {
        private static readonly IReadOnlyList<BTUIMapMarker> s_emptyMarkers = Array.Empty<BTUIMapMarker>();
        private List<BTUIMapMarker> m_markers;

        protected internal RewardQuestTemplate(
            DBRewardQuest definition,
            List<DBRewardQuestStep> steps,
            Type progressType = null)
            : base(definition, steps)
        {
            ProgressType = progressType != null && typeof(PlayerRewardQuestProgress).IsAssignableFrom(progressType)
                ? progressType
                : typeof(PlayerRewardQuestProgress);

            Template = this;
            LoadTriggers();
        }

        /// <summary>The runtime type created after a player accepts this template.</summary>
        internal Type ProgressType { get; }

        /// <summary>World-owned map metadata. Player progress objects never copy this collection.</summary>
        public List<BTUIMapMarker> Markers
        {
            get => m_markers ??= new List<BTUIMapMarker>();
            set => m_markers = value;
        }

        internal IReadOnlyList<BTUIMapMarker> MarkersForRead => m_markers ?? s_emptyMarkers;

        internal DQRQuestGoal GetGoalById(int goalId)
        {
            for (int index = 0; index < Goals.Count; index++)
            {
                DQRQuestGoal goal = Goals[index];
                if (goal != null && goal.ID == goalId)
                {
                    return goal;
                }
            }

            return null;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            return base.CheckQuestQualification(giver, player)
                && DailyQuestRotationManager.IsOfferable(template: this, player: player)
                && RewardQuestTemplateRules.Check(ProgressType, giver, player);
        }

        public bool Equals(RewardQuestTemplate other) =>
            other != null && ID == other.ID && string.Equals(DBDataQuest?.ObjectId, other.DBDataQuest?.ObjectId, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as RewardQuestTemplate);

        public override int GetHashCode() => HashCode.Combine(ID, DBDataQuest?.ObjectId);
    }

    /// <summary>
    /// Offer-side rules belonging to scripted quest types. These run against a
    /// template and player without constructing unaccepted player progress.
    /// </summary>
    internal static class RewardQuestTemplateRules
    {
        public static bool Check(Type progressType, GameObject giver, GamePlayer player)
        {
            if (progressType == null || progressType == typeof(PlayerRewardQuestProgress))
                return true;

            if (progressType == typeof(BackupStyleTutorialQuest))
                return DOL.GS.ServerProperties.Properties.ALLOW_AUTO_BACKUP_STYLES
                    && TrainerMatchesPlayer(giver, player)
                    && player.styleComponent?.HasStyles() == true
                    && player.styleComponent.AutomaticBackupStyleMap.Count == 0;

            if (progressType == typeof(EnhancementTutorialQuest))
                return EnhancementTutorialQuest.MatchesCraftingMaster(giver, player);

            if (progressType == typeof(IntroductionToThidrankiQuest))
            {
                DbBattleground battleground = IntroductionToThidrankiQuest.GetThidrankiBattleground();
                return giver is GameHealer
                    && battleground != null
                    && player.Level >= battleground.MinLevel
                    && player.Level <= battleground.MaxLevel
                    && (battleground.MaxRealmLevel <= 0 || player.RealmLevel <= battleground.MaxRealmLevel);
            }

            Type prerequisite = GetScriptedPrerequisite(progressType);
            if (prerequisite != null && player.HasFinishedQuest(prerequisite) == 0)
                return false;

            int prerequisiteId = GetLegacyEpicPrerequisiteId(progressType);
            if (prerequisiteId > 0 && !HasFinishedRewardQuest(player, prerequisiteId))
                return false;

            if (progressType == typeof(Quest_TW_ListOfDenial))
                return giver is GameNPC lady && lady.Name == "Lady Winchell";

            if (progressType == typeof(Quest_TW_PassageToEternityIV))
                return (player.CharacterClass.ID == (int)eCharacterClass.Cleric
                        || player.CharacterClass.ID == (int)eCharacterClass.Paladin)
                    && giver is GameNPC roben
                    && roben.Name == "Roben Fraomar";

            if (progressType == typeof(Quest_TW_ScuraTragedia)
                || progressType == typeof(Quest_TW_LaMortiParla)
                || progressType == typeof(Quest_TW_AnimareIIMorti)
                || progressType == typeof(Quest_TW_LegionePerso))
                return giver is GameNPC vismer && vismer.Name == "Master Vismer";

            if (progressType == typeof(Quest_TW_SymbolOfTheBrokenIV))
                return player.Level >= 50
                    && giver is GameNPC esmond
                    && esmond.Name == "Veteran Guardsman Esmond";

            if (typeof(BlackthornQuest).IsAssignableFrom(progressType)
                && IsTrainerOfferedScript(progressType))
                return TrainerMatchesPlayer(giver, player);

            return true;
        }

        private static Type GetScriptedPrerequisite(Type progressType)
        {
            if (progressType == typeof(Quest_TW_ListOfDenial)) return typeof(Quest_TW_ChurchAid);
            if (progressType == typeof(Quest_TW_AbolishmentOfSacrifice)) return typeof(Quest_TW_ListOfDenial);
            if (progressType == typeof(Quest_TW_DeserterAmano)) return typeof(Quest_TW_AbolishmentOfSacrifice);
            if (progressType == typeof(Quest_TW_PointOfReason)) return typeof(Quest_TW_DeserterAmano);
            if (progressType == typeof(Quest_TW_ChainsOfDeath)) return typeof(Quest_TW_PointOfReason);
            if (progressType == typeof(Quest_TW_DepartedFellowship)) return typeof(Quest_TW_ChainsOfDeath);
            if (progressType == typeof(Quest_TW_PassageToEternity)) return typeof(Quest_TW_DepartedFellowship);
            if (progressType == typeof(Quest_TW_PassageToEternityII)) return typeof(Quest_TW_PassageToEternity);
            if (progressType == typeof(Quest_TW_PassageToEternityIII)) return typeof(Quest_TW_PassageToEternityII);
            if (progressType == typeof(Quest_TW_PassageToEternityIV)) return typeof(Quest_TW_PassageToEternityIII);
            return null;
        }

        private static int GetLegacyEpicPrerequisiteId(Type progressType)
        {
            if (progressType == typeof(Quest_TW_Wisdom)) return 8002;
            if (progressType == typeof(Quest_TW_ScuraTragedia)) return 8004;
            if (progressType == typeof(Quest_TW_LaMortiParla)) return 8005;
            if (progressType == typeof(Quest_TW_AnimareIIMorti)) return 8006;
            if (progressType == typeof(Quest_TW_LegionePerso)) return 8007;
            if (progressType == typeof(Quest_TW_ArcOfAges)) return 8008;
            if (progressType == typeof(Quest_TW_SymbolOfTheBroken)) return 8009;
            if (progressType == typeof(Quest_TW_SymbolOfTheBrokenII)) return 8010;
            if (progressType == typeof(Quest_TW_SymbolOfTheBrokenIII)) return 8011;
            if (progressType == typeof(Quest_TW_SymbolOfTheBrokenIV)) return 8012;
            return 0;
        }

        private static bool IsTrainerOfferedScript(Type progressType)
        {
            return progressType == typeof(Quest_TW_ChurchAid)
                || progressType == typeof(Quest_TW_AbolishmentOfSacrifice)
                || progressType == typeof(Quest_TW_DeserterAmano)
                || progressType == typeof(Quest_TW_PointOfReason)
                || progressType == typeof(Quest_TW_ChainsOfDeath)
                || progressType == typeof(Quest_TW_DepartedFellowship)
                || progressType == typeof(Quest_TW_PassageToEternity)
                || progressType == typeof(Quest_TW_PassageToEternityII)
                || progressType == typeof(Quest_TW_PassageToEternityIII)
                || progressType == typeof(Quest_TW_StonesOfPower)
                || progressType == typeof(Quest_TW_Wisdom)
                || progressType == typeof(Quest_TW_ArcOfAges)
                || progressType == typeof(Quest_TW_SymbolOfTheBroken)
                || progressType == typeof(Quest_TW_SymbolOfTheBrokenII)
                || progressType == typeof(Quest_TW_SymbolOfTheBrokenIII);
        }

        private static bool TrainerMatchesPlayer(GameObject giver, GamePlayer player)
        {
            return giver is GameTrainer trainer
                && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        private static bool HasFinishedRewardQuest(GamePlayer player, int questId)
        {
            return player.HasFinishedRewardQuest(questId);
        }
    }
}
