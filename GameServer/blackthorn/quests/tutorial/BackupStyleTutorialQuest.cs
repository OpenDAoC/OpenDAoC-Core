using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.ServerProperties;
using DOL.GS.Trainer;
using System;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_LearnBackupStyle), Order = 1)]
    public class BackupStyleTutorialQuest : BlackthornQuest
    {
        public const int BACKUP_STYLE_TUTORIAL_QUEST_ID = 888890;

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public BackupStyleTutorialQuest(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
        }

        public BackupStyleTutorialQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override string Story
        {
            get
            {
                return "Your trainer wants you to learn how automatic backup styles work. Set one up with /backupstyle so you always have a low-cost style ready when your preferred chain fails or you run short on endurance.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Use /backupstyle set, then use one of your anytime styles to save it as an automatic backup for your current weapon setup.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is GameTrainer;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player))
                return false;

            if (!Properties.ALLOW_AUTO_BACKUP_STYLES)
                return false;

            if (giver is not GameTrainer trainer)
                return false;

            if (trainer.TrainedClass != (eCharacterClass)player.CharacterClass.ID)
                return false;

            if (player.styleComponent?.HasStyles() != true)
                return false;

            return player.styleComponent.AutomaticBackupStyleMap.Count == 0;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!GoalsCompleted())
                return false;

            return npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        const string uuid = "BackupStyleTutorialQuest";
        public static void InitializeBackupStyleTutorialQuest()
        {
            return;
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(new EnhancementTutorialQuest(existingQuest));

                    return;
                }


                var dbQuest = new DBRewardQuest
                {
                    ID = BACKUP_STYLE_TUTORIAL_QUEST_ID,
                    Name = "Combat Lesson: Backup Styles",
                    Category = "Introduction",
                    StartObject = "{}",
                    Summary = "Learn how to save an automatic backup style with /backupstyle.",
                    StoryText = "Your trainer wants you to learn how automatic backup styles work. Set one up with /backupstyle so you always have a low-cost style ready when your preferred chain fails or you run short on endurance.",
                    AcceptText = "Use /backupstyle set, then use one of your anytime styles. Return to me after you have saved a backup style.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "BackupStyleTutorialQuest",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(BackupStyleTutorialQuest).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = BACKUP_STYLE_TUTORIAL_QUEST_ID,
                    Description = "Configure an automatic backup style",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new BackupStyleTutorialQuest(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize BackupStyleTutorialQuest: {ex.Message}", ex);
            }
        }
    }

    public class Step_LearnBackupStyle : BlackthornQuestStep
    {
        public Step_LearnBackupStyle(BTPlayer player, BackupStyleTutorialQuest quest)
            : base(player, quest)
        {
            Current = 0;
            Target = 1;
        }

        public override string Description
        {
            get
            {
                if (Current >= Target)
                    return $"Return to your class trainer for your reward. ({Current}/{Target})";

                return "Use /backupstyle set, then use an anytime style to save it as your automatic backup. You can review saved backups with /backupstyle list.";
            }
        } 

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.ConfigureBackupStyle)
                Quest.AdvanceQuestStep();
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return Current >= Target && target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }
}