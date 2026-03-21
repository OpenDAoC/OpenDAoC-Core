using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Blackthorn.GS
{
    public enum RealmObjectiveType
    {
        KillMobs,
        KillGuards,
        ScoutArea,
        KillNamed
    }
    public class RealmWideObjective
    {
        public RealmObjectiveType ObjectiveType { get; set; }
        public string MobType { get; set; }
        public string AreaName { get; set; } // For scout objectives
        public int TargetCount { get; set; }
        public int RealmCurrentCount { get; set; } // Realm-wide progress
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public bool IsNamed { get; set; }
        public bool IsCreatureType { get; set; }
        public string Description
        {
            get
            {
                switch (ObjectiveType)
                {
                    case RealmObjectiveType.KillMobs:
                        return IsNamed ? $"Find {MobType} and slay them!" : $"Slay {MinColor.ToString().ToLower()}+ {MobType}s";
                    case RealmObjectiveType.KillGuards:
                        return $"Kill {TargetCount} enemy guards";
                    case RealmObjectiveType.ScoutArea:
                        return $"Scout {AreaName}";
                    case RealmObjectiveType.KillNamed:
                        return $"Find {MobType} and slay them!";
                    default:
                        return "Unknown objective";
                }
            }
        }

        public bool IsComplete => RealmCurrentCount >= TargetCount;

        public List<GameNPC> Creatures { get; set; }
        public ConColor MinColor { get; set; }

        // Track individual player contributions
        private Dictionary<string, int> PlayerContributions { get; set; } = new Dictionary<string, int>();

        public int GetPlayerContribution(string playerName)
        {
            return PlayerContributions.ContainsKey(playerName) ? PlayerContributions[playerName] : 0;
        }

        public void AddPlayerContribution(string playerName, int amount = 1)
        {
            if (!PlayerContributions.ContainsKey(playerName))
                PlayerContributions[playerName] = 0;

            PlayerContributions[playerName] += amount;
        }

        public bool MatchesMob(GamePlayer killer, GameNPC npc)
        {
            if (npc == null || killer == null) return false;

            BTPlayer btPlayer = killer as BTPlayer;
            if (btPlayer == null) return false;
            switch (ObjectiveType)
            {
                case RealmObjectiveType.KillMobs:
                    if (npc.BTBodyTypes == null || npc.BTBodyTypes.Count == 0) return false;
                    if (!npc.BTBodyTypes.Contains(MobType)) return false;

                    ConColor color = (ConColor)ConLevels.GetCharacterConLevel(btPlayer.LevelToUse, npc.LevelToUse);
                    if (color < MinColor)
                    {
                        killer.Out.SendMessage($"You must kill monsters that are at least {MinColor.ToString().ToLower()} to you!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                        return false;
                    }
                    return true;

                case RealmObjectiveType.KillGuards:
                    // Check if NPC is a guard from an enemy realm
                    if (npc.Realm == eRealm.None || npc.Realm == killer.Realm) return false;
                    if (npc is not GameGuard && npc is not GameKeepGuard) return false;
                    return true;

                case RealmObjectiveType.KillNamed:
                    // Check if NPC is a named mob (typically has IsNamedBoss flag or specific naming convention)
                    if (!npc.IsNamed) return false;

                    // If a specific named mob is specified, check the name
                    if (!string.IsNullOrEmpty(MobType) && !npc.Name.Equals(MobType, StringComparison.OrdinalIgnoreCase))
                        return false;

                    return true;

                default:
                    return false;
            }
        }

        public bool MatchesArea(NPCArea area)
        {
            if (ObjectiveType != RealmObjectiveType.ScoutArea) return false;
            if (area == null || string.IsNullOrEmpty(AreaName)) return false;

            return area.Name.Equals(AreaName, StringComparison.OrdinalIgnoreCase) ||
                   area.PackageID?.Equals(AreaName, StringComparison.OrdinalIgnoreCase) == true;
        }
    }

    public class RealmWideTask : BlackthornQuest
    {
        public const int REALM_TASK_QUEST_ID = 888889; // Special quest ID for realm-wide task quests

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public List<RealmWideObjective> Objectives { get; set; } = new List<RealmWideObjective>();
        public eRealm Realm { get; set; }
        public DateTime CreatedAt { get; set; }

        // Static shared objectives per realm (now supports multiple objectives)
        private static Dictionary<eRealm, List<RealmWideObjective>> RealmObjectives = new Dictionary<eRealm, List<RealmWideObjective>>();

        public static List<RealmWideObjective> GetRealmObjectives(eRealm realm)
        {
            if (RealmObjectives.ContainsKey(realm))
                return RealmObjectives[realm];
            return new List<RealmWideObjective>();
        }

        public static void SetRealmObjectives(eRealm realm, List<RealmWideObjective> objectives)
        {
            RealmObjectives[realm] = objectives;
        }

        public static void AddRealmObjective(eRealm realm, RealmWideObjective objective)
        {
            if (!RealmObjectives.ContainsKey(realm))
                RealmObjectives[realm] = new List<RealmWideObjective>();

            RealmObjectives[realm].Add(objective);
        }

        public static void RemoveRealmObjective(eRealm realm, RealmWideObjective objective)
        {
            if (RealmObjectives.ContainsKey(realm))
                RealmObjectives[realm].Remove(objective);
        }

        public static void ClearRealmObjectives(eRealm realm)
        {
            if (RealmObjectives.ContainsKey(realm))
                RealmObjectives[realm].Clear();
        }

        // Load from database (on initial server load, player doesn't exist)
        public RealmWideTask(DBRewardQuest dataQuest) : base(dataQuest)
        {
        }

        // Player is getting the quest
        public RealmWideTask(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
            if (questingPlayer != null)
            {
                Realm = questingPlayer.Realm;
                Objectives = GetRealmObjectives(Realm);
            }

            m_goals = new List<DOL.GS.Quests.DQRQuestGoal>();
            foreach (var obj in Objectives)
            {
                Step_RealmWideObjectives step = new Step_RealmWideObjectives(questingPlayer as BTPlayer, this);
                step.Objective = obj; // 1 objective per step
                step.Target = obj.TargetCount;
                m_goals.Add(step);

                
            }
            CurrentGoal = m_goals.FirstOrDefault();

        }

        public override long RewardXP
        {
            get
            {
                if (QuestPlayer == null) return 1;
                return GameServer.ServerRules.GetExperienceForLiving(QuestPlayer.Level) * DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_REWARD_YELLOWS_WORTH;
            }
        }
        public override string Name { get => $"Fight for {GlobalConstants.RealmToName(Realm)}"; set => base.Name = value; }

        public override string Story
        {
            get
            {
                return "Your realm has been issued a critical objective. All citizens are called to contribute to this shared goal.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                if (Objectives == null || Objectives.Count == 0)
                    return "Waiting for realm objectives hmm...";

                string realmName = GlobalConstants.RealmToName(QuestPlayer.Realm);
                string mainText = $"Heroes of {realmName}, the time has come to rise as one";
                string text = mainText + "\n";
                foreach (var goal in Goals)
                {
                    Step_RealmWideObjectives step = goal as Step_RealmWideObjectives;

                    text += $"{step.Objective.Description} in {RealmWideTaskManager.REALM_TASK_ZONES_DESCRIPTION}\n";
                    text += $"{realmName}: {step.Objective.RealmCurrentCount}/{step.Objective.TargetCount}\n";
                    text += $"{QuestPlayer.Name}: {step.Current}\n\n";///{step.Target}\n\n";
                }
                /*
                foreach (var obj in Objectives)
                {
                    text += $"{obj.Description} in {RealmWideTaskManager.REALM_TASK_ZONES_DESCRIPTION}\n";
                    text += $"{realmName}: {obj.RealmCurrentCount}/{obj.TargetCount}\n";
                    text += $"{QuestPlayer.Name}: {CurrentGoal.Current}/{CurrentGoal.Target}\n\n";
                }*/
                return text;

                var currentGoal = CurrentGoal as Step_RealmWideObjectives;
                if (currentGoal != null)
                {
                    int completedCount = Objectives.Count(o => o.IsComplete);
                    return $"Realm Objectives: {completedCount}/{Objectives.Count} complete\nYour contribution: {currentGoal.Current}/{currentGoal.Target}";
                }

                return "Complete realm objectives.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Realm quests are created automatically
            return false;
        }

        public override List<DbItemTemplate> FinalRewards => base.FinalRewards;

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return false;
        }

        /// <summary>
        /// Initialize the RealmWideTask in the database if it doesn't exist
        /// </summary>
        public static void InitializeRealmWideTask()
        {
            try
            {
                var existingQuest = GameServer.Database.FindObjectByKey<DBRewardQuest>(REALM_TASK_QUEST_ID);
                if (existingQuest != null)
                {
                    log.Debug("RealmWideTask already exists in database");
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = REALM_TASK_QUEST_ID,
                    Name = "For the Realm",
                    StartObject = "{}",
                    Summary = "Complete realm-wide objectives by contributing to your realm's shared goal.",
                    StoryText = "Your realm has been issued a critical objective. All citizens are called to contribute to this shared goal.",
                    AcceptText = "Your realm task has been assigned. Contribute to help your realm achieve victory.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0, // XP will be calculated dynamically
                    RewardRP = 0, // RP will be calculated dynamically
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "RealmWideTaskService",
                    NumberOfOptionalRewards = 0,

                    ClassType = typeof(RealmWideTask).FullName
                };

                // Add to cache
                var questInstance = new RealmWideTask(dbQuest);
                GameObject.AddDataQuestToCache(questInstance);

                log.Info("RealmWideTask initialized in database");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize RealmWideTask: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// The main step that handles realm-wide task objectives with individual and realm tracking
    /// </summary>
    public class Step_RealmWideObjectives : BlackthornQuestStep
    {
        public RealmWideObjective Objective
        {
            get;
            set;
        }
        private RealmWideTask RealmQuest => Quest as RealmWideTask;

        public override bool IsActive
        {
            get
            {
                return true;  
            }
        }


        public Step_RealmWideObjectives(BTPlayer player, RealmWideTask quest) : base(player, quest)
        {
            Target = 25; // Individual target for rewards (configurable, increased for multiple objectives)
            Current = 0; // Individual player's contribution
        }

        public override string BTUIStepDescription 
        {
            get 
            {
                return "";
            }
        }
        public override string Description
        {
            get
            {
                if (Objective == null)
                    return "Waiting for realm objectives to be generated...";

                return "";
                var descriptions = new List<string>();
                descriptions.Add($"Your total contribution: {Current}/{Target}\n");

               
                /*foreach (var objective in Objectives)
                {
                    string status = objective.IsComplete ? "[COMPLETE]" : "[IN PROGRESS]";
                    descriptions.Add($"{status} {objective.Description}");
                    descriptions.Add($"  Realm: {objective.RealmCurrentCount}/{objective.TargetCount}\n");
                }


                return string.Join("\n", descriptions);*/
            }
        }

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (!DOL.GS.ServerProperties.Properties.REALM_TASK_ENABLED) return;

            if (args.Target is GameNPC npc && RealmQuest != null && npc.DeathRealmTaskCalculated == false)
            {
                var btPlayer = Quest.QuestPlayer as BTPlayer;
                if (btPlayer == null) return;

                if (Objective == null)
                {
                    log.Warn($"No realm objectives found for realm {btPlayer.Realm}");
                    return;
                }

                // Only process kill objectives
                if (Objective.ObjectiveType != RealmObjectiveType.KillMobs &&
                    Objective.ObjectiveType != RealmObjectiveType.KillGuards &&
                    Objective.ObjectiveType != RealmObjectiveType.KillNamed)
                    return;

                // Check if the mob matches this objective
                if (Objective.MatchesMob(btPlayer, npc))
                {
                    npc.DeathRealmTaskCalculated = true;
                    ProcessContribution(btPlayer, Objective, 1);
                }
            }
        }

        public override void OnStayInsideArea(NPCArea area)
        {
            if (!DOL.GS.ServerProperties.Properties.REALM_TASK_ENABLED) return;
            if (RealmQuest == null) return;

            var btPlayer = Quest.QuestPlayer as BTPlayer;
            if (btPlayer == null) return;
            if (!btPlayer.IsAlive) return;

            // Check if already completed personal goal
            if (Current >= Target)
                return;

            // Only process scout objectives
            if (Objective.ObjectiveType != RealmObjectiveType.ScoutArea)
                return;

            // Check if this is the target area
            if (Objective.MatchesArea(area))
            {
                ProcessContribution(btPlayer, Objective, 1);
            }
        }

        private void ProcessContribution(BTPlayer btPlayer, RealmWideObjective realmObjective, int amount)
        {
            if (btPlayer.CurrentZone == null) return;
            if (!RealmWideTaskManager.ZoneIds.Contains(btPlayer.CurrentZone.ID)) return;
           

            // Increment realm-wide progress
            realmObjective.RealmCurrentCount += amount;
            if (realmObjective.RealmCurrentCount > realmObjective.TargetCount)
            {
                realmObjective.RealmCurrentCount = realmObjective.TargetCount;
            }
            
            //realmObjective.AddPlayerContribution(btPlayer.Name, amount);

            // Notify player
            string contributionType = realmObjective.ObjectiveType switch
            {
                RealmObjectiveType.KillMobs => "Kill",
                RealmObjectiveType.KillGuards => "Guard kill",
                RealmObjectiveType.ScoutArea => "Scout point",
                RealmObjectiveType.KillNamed => "Named kill",
                _ => "Contribution"
            };

            double yellowsExpMult = realmObjective.ObjectiveType switch
            {
                RealmObjectiveType.KillMobs => DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_KILL_MOBS_MULT,
                RealmObjectiveType.KillGuards => DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_KILL_GUARDS_MULT,
                RealmObjectiveType.ScoutArea => DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_SCOUT_AREA_MULT,
                RealmObjectiveType.KillNamed => DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_KILL_NAMED_MULT,
                _ => 1
            };

            //For mob killing, we reward everyone in the area
            if (realmObjective.ObjectiveType == RealmObjectiveType.KillGuards || realmObjective.ObjectiveType == RealmObjectiveType.KillNamed || realmObjective.ObjectiveType == RealmObjectiveType.KillMobs)
            {
                foreach (BTPlayer playerToReward in btPlayer.GetPlayersInRadius(3000))
                {
                    long xpReward = (long)(GameServer.ServerRules.GetExperienceForLiving(playerToReward.Level) * yellowsExpMult);

                    playerToReward.GainExperience(new(playerToReward, xpReward, 0, 0, 0, 0, 0, false, false, eXPSource.Other), false);
                    playerToReward.Out.SendMessage($"You gain {xpReward:N0} experience points for helping your realm in the {realmObjective.Description} Task.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    // Increment player's individual progress

                    var existingQuest = playerToReward.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                    if (existingQuest != null)
                    {
                        for (int i = 0; i < amount; i++)
                        {
                            foreach (Step_RealmWideObjectives goal in existingQuest.Goals)
                            {
                                if (goal.Objective.MobType == realmObjective.MobType)
                                {
                                    goal.Advance();

                                    if ((playerToReward.Group == null || playerToReward.Group.MemberCount <= 1) &&
                                        TaskmasterService.IsTaskmasterActive &&
                                        TaskmasterService.ActiveTaskmasterBt != null &&
                                        playerToReward.GetDistanceTo(TaskmasterService.ActiveTaskmasterBt) <= 25000)
                                    {
                                        // SECONDARY QUEUE DISABLED - All predator participation now opt-in via /predator join
                                        // PredatorService.AddPlayerToSecondaryQueue(playerToReward);
                                    }
                                }
                            }
                        }
                    }

                    playerToReward.Out.SendMessage($"{realmObjective.Description} {realmObjective.RealmCurrentCount}/{realmObjective.TargetCount}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    playerToReward.Out.SendQuestUpdate(this.Quest);
                }
            } else
            {
                //reward individual players for scouting etc
                long xpReward = (long)(GameServer.ServerRules.GetExperienceForLiving(btPlayer.Level) * yellowsExpMult);

                btPlayer.GainExperience(new(btPlayer, xpReward, 0, 0, 0, 0, 0, false, false, eXPSource.Other), false);
                btPlayer.Out.SendMessage($"You gain {xpReward:N0} experience points for helping your realm in the {realmObjective.Description} Task.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                // Increment player's individual progress

                var existingQuest = btPlayer.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                if (existingQuest != null)
                {
                    for (int i = 0; i < amount; i++)
                    {
                        foreach (Step_RealmWideObjectives goal in existingQuest.Goals)
                        {
                            if (goal.Objective.MobType == realmObjective.MobType)
                            {
                                goal.Advance();

                                if ((btPlayer.Group == null || btPlayer.Group.MemberCount <= 1) &&
                                    TaskmasterService.IsTaskmasterActive &&
                                    TaskmasterService.ActiveTaskmasterBt != null &&
                                    btPlayer.GetDistanceTo(TaskmasterService.ActiveTaskmasterBt) <= 25000)
                                {
                                    // SECONDARY QUEUE DISABLED - All predator participation now opt-in via /predator join
                                    // PredatorService.AddPlayerToSecondaryQueue(btPlayer);
                                }
                            }
                        }
                    }
                }

                btPlayer.Out.SendMessage($"{realmObjective.Description} {realmObjective.RealmCurrentCount}/{realmObjective.TargetCount}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                btPlayer.Out.SendQuestUpdate(this.Quest);
            }


            // Check if player reached their individual target
            if (Current >= Target)
            {
                /*
                bool finished = RealmQuest.TryFinish(new List<string>());
                if (finished)
                {
                   // btPlayer.Out.SendMessage("You've reached your contribution goal! Rewa.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }*/
            }

            // Check if realm objective is complete
            if (realmObjective.IsComplete)
            {
                // Broadcast to all players in the realm
                //BroadcastRealmCompletion(btPlayer.Realm, realmObjective);
                
                // Clear the objective and potentially generate a new one
                //RealmWideTask.ClearRealmObjective(btPlayer.Realm);
            }


            
        }

        private void BroadcastRealmCompletion(eRealm realm, RealmWideObjective objective)
        {
            string objectiveText = objective.ObjectiveType switch
            {
                RealmObjectiveType.KillMobs => $"{objective.MobType} hunting objective",
                RealmObjectiveType.KillGuards => "guard elimination objective",
                RealmObjectiveType.ScoutArea => $"{objective.AreaName} scouting objective",
                RealmObjectiveType.KillNamed => string.IsNullOrEmpty(objective.MobType) ? "named enemy elimination objective" : $"{objective.MobType} elimination objective",
                _ => "objective"
            };

            /*
            // Notify all online players of the realm
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.Realm == realm)
                {
                    player.Out.SendMessage(
                        $"REALM OBJECTIVE COMPLETE! The {objectiveText} has been achieved!", 
                        eChatType.CT_ScreenCenterSmaller, 
                        eChatLoc.CL_SystemWindow
                    );
                }
            }*/

            log.Info($"Realm {realm} completed objective: {objective.Description}");
        }

        public override void OnGroupLeaderKillMob(EnemyKilledEventArgs args)
        {
            // Realm tasks use individual kill tracking, not group leader tracking
            // Could be extended to give partial credit to group members
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
        }
    }
}

