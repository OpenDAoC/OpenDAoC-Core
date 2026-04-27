using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using Google.Api;
using log4net;
using NLog.Filters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;

namespace Blackthorn.GS
{
    public class GroupQuestObjective
    {
        public string MobType { get; set; }
        public int TargetCount { get; set; }
        public int CurrentCount { get; set; }
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public bool IsNamed { get; set; }
        public bool IsCreatureType { get; set; }
        public string Description => IsNamed ? $"Kill {TargetCount} {MobType}" : $"Kill {TargetCount} {MinColor.ToString().ToLower()}+ {MobType}s";
        
        public bool IsComplete => CurrentCount >= TargetCount;

        public List<GameNPC> Creatures { get; set; }
        public ConColor MinColor
        {
            get;
            set;
        }


        public bool MatchesMob(GamePlayer killer, GameNPC npc)
        {
            if (npc == null || killer.Group == null) return false;
            if (npc.BTBodyTypes == null || npc.BTBodyTypes.Count == 0) return false;

            if (!npc.BTBodyTypes.Contains(MobType)) return false;

            BTPlayer highestLevelPlayer = null;
            foreach (var grpMember in killer.Group.GetPlayersInTheGroup())
            {
                if (highestLevelPlayer == null || grpMember.LevelToUse > highestLevelPlayer.LevelToUse)
                {
                    highestLevelPlayer = grpMember as BTPlayer;
                }
            }
            ConColor color = (ConColor)ConLevels.GetCharacterConLevel(highestLevelPlayer.LevelToUse, npc.LevelToUse);
            if (color < MinColor)
            {
                foreach (var grpMember in killer.Group.GetPlayersInTheGroup())
                {
                    grpMember.Out.SendMessage($"You must kill monsters that are at least {MinColor.ToString().ToLower()} to {highestLevelPlayer.Name}!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                }
                return false;
            }

            return true;
                
        }
    }

    /// <summary>
    /// Group task quest that is shared across all group members and generates objectives dynamically
    /// </summary>
    [QuestStep(typeof(Step_GroupTaskObjectives), Order = 1)]
    public class GroupTaskQuest : BlackthornQuest
    {
        public const int GROUP_TASK_QUEST_ID = 888888; // Special quest ID for group task quests
        
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public GroupQuestObjective Objective
        {
            get;
            set;
        }
        public Group AssociatedGroup { get; set; }
        public DateTime CreatedAt { get; set; }

        // Load from database (on initial server load, player doesn't exist)
        public GroupTaskQuest(DBRewardQuest dataQuest) : base(dataQuest)
        {
        }

        // Player is getting the quest
        public GroupTaskQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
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
                return "Your group has been assigned an objective based on your collective strength. Work together to complete this task.";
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

        /// <summary>
        /// Initialize the GroupTaskQuest in the database if it doesn't exist
        /// </summary>
        public static void InitializeGroupTaskQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.FindObjectByKey<DBRewardQuest>(GROUP_TASK_QUEST_ID);
                if (existingQuest != null)
                {
                    log.Debug("GroupTaskQuest already exists in database");
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = GROUP_TASK_QUEST_ID,
                    Name = "Group Task Assignment",
                    StartObject = "{}",
                    Summary = "Complete group objectives generated based on your party's levels and nearby monsters.",
                    StoryText = "Your group has been assigned a series of objectives based on your collective strength. Work together to complete these tasks.",
                    AcceptText = "Your group task has been assigned. Work together to complete the objectives.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0, // XP will be calculated dynamically
                    RewardRP = 0, // RP will be calculated dynamically
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "GroupTaskService",
                    NumberOfOptionalRewards = 0,
                     
                    ClassType = typeof(GroupTaskQuest).FullName
                };

              //  GameServer.Database.AddObject(dbQuest);
                /*

                // Add a single step for the group objectives
                var dbStep = new DBRewardQuestStep
                {
                    QuestID = GROUP_TASK_QUEST_ID,
                    Description = "Complete all group objectives",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0, 
                };

                GameServer.Database.AddObject(dbStep);*/

                // Add to cache
                var questInstance = new GroupTaskQuest(dbQuest);
                GameObject.AddDataQuestToCache(questInstance);

                log.Info("GroupTaskQuest initialized in database");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize GroupTaskQuest: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// The main step that handles group task objectives
    /// </summary>
    public class Step_GroupTaskObjectives : BlackthornQuestStep
    {
        private GroupTaskQuest GroupQuest => Quest as GroupTaskQuest;

        public GroupQuestObjective Objective
        {
            get;
            set;
        }

        public Step_GroupTaskObjectives(BTPlayer player, GroupTaskQuest quest) : base(player, quest)
        {
            Target = 1; // Complete all objectives
            Current = 0;
        }


        public override string Description
        {
            get
            {
                if (Objective == null)
                    return "Waiting for group objectives to be generated...";

                if (Current >= Target)
                    return "All group objectives completed!.";

                var objectiveDescription = 
                    $"{Objective.Description} ({Current}/{Target})";

                return objectiveDescription;
            }
        }

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private bool TryResolveObjective(BTPlayer btPlayer)
        {
            if (Objective != null)
                return true;

            Objective = GroupQuest?.Objective ?? btPlayer?.Group?.GroupTaskQuest?.Objective;
            if (Objective == null)
                return false;

            Target = Objective.TargetCount;
            return true;
        }

        public override void OnGroupLeaderKillMob(EnemyKilledEventArgs args)
        {
            if (Current >= Target) return;

            if (args.Target is GameNPC npc && GroupQuest != null)
            {
                var btPlayer = Quest.QuestPlayer as BTPlayer;
                if (btPlayer == null) return;

                // Only process if player is in a group
                if (btPlayer.Group == null)
                {
                    btPlayer.Out.SendMessage("You must be in a group to receive credit for group objectives.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!TryResolveObjective(btPlayer))
                {
                    log.Error($"GroupTaskQuest {Quest.QuestPlayer.Name} has null objective on kill; aborting stale quest instance");
                    GroupQuest.AbortQuest();
                    btPlayer.OnQuestsChanged();
                    return;
                }
                if (Objective.MatchesMob(btPlayer, npc))
                {
                    this.Quest.AdvanceQuestStep();
                    if (Current >= Target)
                    {
                        bool finished = GroupQuest.TryFinish(new List<string>());

                        Quest.QuestPlayer.Out.SendMessage("Group quest completed! Rewards have been distributed.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    }


                    foreach (var player in btPlayer.Group.GetPlayersInTheGroup())
                    {
                        if (player.Name == Quest.QuestPlayer.Name) continue;
                        GroupTaskQuest groupTask = player.QuestList.Keys.FirstOrDefault(a => a is GroupTaskQuest) as GroupTaskQuest;
                        if (groupTask == null)
                        {
                            log.Error($"GroupTaskQuest, {player.Name} is missing group task quest on advance");
                            continue;
                        }
                        groupTask.AdvanceQuestStep();
                        if (groupTask.CurrentGoal?.Current < this.Current)
                        {
                            //Just in case, set the groupmembers current to the leader's current, to avoid desync
                            groupTask.CurrentGoal.Current = this.Current;
                        }
                        if (groupTask.CurrentGoal?.Current >= groupTask.CurrentGoal?.Target)
                        {
                            bool finished = groupTask.TryFinish(new List<string>());
                            if (finished)
                            {
                                player.Out.SendMessage("Group quest completed! Rewards have been distributed.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }

                    if (Current >= Target)
                    {
                        GroupTaskQuestManager.CreateGroupTaskQuest(btPlayer.Group);
                    }

                }
                else
                {
                }
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
            //return (target is GameMerchant || target is GameTrainer) && Current >= Target;
        }
    }
}
