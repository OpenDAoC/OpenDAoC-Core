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

        private int m_tier;

        public eRealm Realm
        {
            get;
            set;
        }
        public string MobType
        {
            get;
            set;
        }
        public virtual int Tier
        {
            get
            {
                if (QuestPlayer == null)
                    return m_tier;
                String propertyValue = GetDQCustomProperty("Tier");
                if (propertyValue == null)
                {
                    Tier = 1;
                    return 1;
                }
                return Int32.Parse(propertyValue);
            }
            set
            {
                if (QuestPlayer == null)
                {
                    m_tier = value;
                }
                else
                {
                    SetDQCustomProperty("Tier", value.ToString());
                    SaveIntoDatabase();
                }
            }
        }

        // Load from database (on initial server load, player doesn't exist)
        public MobTypeQuest(DBRewardQuest dataQuest) : base(dataQuest)
        {
            QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(dataQuest.Metadata.ToString());
            Realm = (eRealm)metadata.Realm;
            MobType = metadata.MobType;
            m_tier = metadata.Tier > 0 ? metadata.Tier : 1; // Default to tier 1 if not set
        }

        // Player is getting the quest
        public MobTypeQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
            if (baseQuest is MobTypeQuest mtq)
            {
                MobType = mtq.MobType;
            }
        }
        
        /// <summary>
        /// Calculate the target based on the tier
        /// Tier 1: 10, Tier 2: 15, Tier 3: 22, etc. (each tier increases by 100%)
        /// </summary>
        public int CalculateTargetForTier()
        {
            if (Tier <= 1) return 10;
            
            double target = 10.0;
            for (int i = 1; i < Tier; i++)
            {
                if (target > 500) continue;
                target *= 2;
            }
            
            return (int)Math.Ceiling(target);
        }

        public override long RewardXP  
        {
            get
            {
                if (QuestPlayer == null) return 1;
                return GameServer.ServerRules.GetExperienceForLiving(QuestPlayer.Level) * 15;// DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_REWARD_YELLOWS_WORTH;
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
        public MobTypeQuest Quest
        {
            get;
            set;
        }
        public Step_MobTypeQuest(BTPlayer player, MobTypeQuest quest) : base(player, quest)
        {
            Quest = quest;
            Target = quest.CalculateTargetForTier();
            Current = 0;
        }


        public override string Description
        {
            get
            {
                return $"[Tier {Quest.Tier}] Kill {Quest.MobType} mobs in RvR zones ({Current}/{Target})";
            }
        }

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
 

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            // Player must be within 1800 units of the dying mob
            if (Quest.QuestPlayer != null && args.Target != null && !Quest.QuestPlayer.IsWithinRadius(args.Target, 1800))
            {
                return;
            }

            // If player is in a Group, verify someone from their GROUP attacked the mob
            // (this prevents battlegroup-only credit from counting)
            if (Quest.QuestPlayer?.Group != null)
            {
                bool groupMemberAttacked = false;
                if (args.Target?.attackComponent?.AttackerTracker != null)
                {
                    foreach (GamePlayer groupMember in Quest.QuestPlayer.Group.GetPlayersInTheGroup())
                    {
                        if (args.Target.attackComponent.AttackerTracker.ContainsAttacker(groupMember))
                        {
                            groupMemberAttacked = true;
                            break;
                        }
                    }
                }

                // If no one in the player's group attacked, don't give credit
                if (!groupMemberAttacked)
                {
                    return;
                }
            }
            else
            {
                // Player is solo (not in a group)
                // If they're in a battlegroup but didn't personally attack, no credit
                BattleGroup battlegroup = Quest.QuestPlayer?.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                if (battlegroup != null)
                {
                    // In a battlegroup without a group - must have personally attacked
                    if (args.Target?.attackComponent?.AttackerTracker != null &&
                        !args.Target.attackComponent.AttackerTracker.ContainsAttacker(Quest.QuestPlayer))
                    {
                        return; // Solo battlegroup player didn't attack - no credit
                    }
                }
            }

            // Get the highest level player attacker to prevent grey con exploit
            // (prevent level 50 killing grey mobs to give level 10 group members credit)
            int highestAttackerLevel = Quest.QuestPlayer.LevelToUse;
            if (args.Target?.attackComponent?.AttackerTracker != null)
            {
                foreach (GameLiving attacker in args.Target.attackComponent.AttackerTracker.Attackers)
                {
                    if (attacker is GamePlayer player && player.LevelToUse > highestAttackerLevel)
                    {
                        highestAttackerLevel = player.LevelToUse;
                    }
                }
            }

            // Check con color based on highest attacker level, not quest player level
            ConColor color = (ConColor)GameObject.GetCharacterConLevel(highestAttackerLevel, args.Target.LevelToUse);
            if (color >= ConColor.BLUE && args.Target is GameNPC npc && npc.BTBodyTypes.Contains(Quest.MobType) && npc.CurrentZone.IsRvR && npc.CurrentRegionID != 238 && npc.CurrentRegionID != 249)
            {
                if (npc.AoEDoTDamageReceivedPercent >= 0.6 && Util.Chance(80))
                {
                    Quest.QuestPlayer?.Out.SendMessage($"{npc.Name} is too feeble to gain task credit from.", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    return;
                }
                Advance();

                // Add player to secondary predator queue when they kill FMS mobs
                if (Quest.QuestPlayer != null && Quest.QuestPlayer.Group == null)
                {
                    PredatorService.AddPlayerToSecondaryQueue(Quest.QuestPlayer);
                }

                // Check if tier is complete
                if (Current >= Target)
                {
                    Quest.QuestPlayer.GainExperience(eXPSource.Quest, Quest.RewardXP);
                    // Increment tier (setter automatically saves to database)
                    Quest.Tier++;

                    // Reset progress and increase target by 50%
                    Current = 0;
                    Target = Quest.CalculateTargetForTier();

                    (Quest.QuestPlayer as BTPlayer).Settings.FrontierMonsterSlayingPoints += 1;
                    Quest.QuestPlayer.Out.SendMessage($"You now have {(Quest.QuestPlayer as BTPlayer).Settings.FrontierMonsterSlayingPoints} frontier slaying points, for more information, use /fms", eChatType.CT_System, eChatLoc.CL_ChatWindow);

                    // Notify player
                    if (Player != null)
                    {
                        Player.Out.SendMessage($"Tier {Quest.Tier - 1} completed! Now on Tier {Quest.Tier} - Kill {Target} {Quest.MobType} mobs.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
            //return (target is GameMerchant || target is GameTrainer) && Current >= Target;
        }
    }
}
