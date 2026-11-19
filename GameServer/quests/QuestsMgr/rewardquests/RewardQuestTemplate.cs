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
            // Quest generation excludes Daily Quest givers, but an older generated quest can
            // still be attached from the persisted cache after a restart. Keep those NPCs
            // limited to their daily rotation templates at offer time as well.
            if (!IsDailyRotationQuest && giver is GameNPC npc && QuestGenBase.IsDailyQuestGiver(npc))
                return false;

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

            return true;
        }

        private static bool TrainerMatchesPlayer(GameObject giver, GamePlayer player)
        {
            return giver is GameTrainer trainer
                && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

    }
}
