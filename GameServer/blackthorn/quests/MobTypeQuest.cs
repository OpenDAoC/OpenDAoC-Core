using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using Google.Api;
using log4net;
using Newtonsoft.Json;
using NLog.Filters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_MobTypeQuest), Order = 1)]
    public class MobTypeQuest : BlackthornQuest
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        public eRealm Realm
        {
            get;
            set;
        }

        // Load from database (on initial server load, player doesn't exist)
        public MobTypeQuest(DBRewardQuest dataQuest) : base(dataQuest)
        {
            QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(dataQuest.Metadata.ToString());
            Realm = (eRealm)metadata.Realm;
        }

        // Player is getting the quest
        public MobTypeQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override long RewardXP  
        {
            get
            {
                if (QuestPlayer == null) return 1;
                return GameServer.ServerRules.GetExperienceForLiving(QuestPlayer.Level) * DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_REWARD_YELLOWS_WORTH;
            }
        }

        public override string Story
        {
            get
            {
                return "story";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "";
                /*
                if (Objectives == null || Objectives.Count == 0)
                    return "Complete group objectives together.";
                    
                var completedCount = Objectives.Count(o => o.IsComplete);
                if (CurrentGoal == null)
                {
                    return $"Goal missing";
                }
                return $"Group objectives completed: {completedCount}/{Objectives.Count}";*/
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Group quests are created automatically when groups form
            return false;
        }

        public override List<DbItemTemplate> FinalRewards => base.FinalRewards;
        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            // Check if all objectives are complete
            return false;
        }

    }

    /// <summary>
    /// The main step that handles group task objectives
    /// </summary>
    public class Step_MobTypeQuest : BlackthornQuestStep
    { 
        public Step_MobTypeQuest(BTPlayer player, MobTypeQuest quest) : base(player, quest)
        {
            Target = 10; // Complete all objectives
            Current = 0;
        }


        public override string Description
        {
            get
            {
                return "fill description";
            }
        }

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
 

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            Advance();
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
            //return (target is GameMerchant || target is GameTrainer) && Current >= Target;
        }
    }
}
