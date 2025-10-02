using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    /// <summary>
    /// Manager for creating and managing realm-wide tasks
    /// </summary>
    public static class RealmWideTaskManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        static RealmWideTaskManager()
        {
            // Initialize the quest in database on first access
            RealmWideTask.InitializeRealmWideTask();
        }
        /// <summary>
        /// Creates a kill mobs objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillMobsObjective(eRealm realm, string mobType, int targetCount, ConColor minColor, bool addToExisting = true)
        {
            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.KillMobs,
                MobType = mobType,
                TargetCount = targetCount,
                RealmCurrentCount = 0,
                MinColor = minColor
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created KillMobs objective for realm {realm}: {mobType} x{targetCount}");
            
            return objective;
        }

        /// <summary>
        /// Creates a kill guards objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillGuardsObjective(eRealm realm, int targetCount, bool addToExisting = true)
        {
            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.KillGuards,
                TargetCount = targetCount,
                RealmCurrentCount = 0
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created KillGuards objective for realm {realm}: {targetCount} guards");
            
            return objective;
        }

        /// <summary>
        /// Creates a scout area objective for a realm
        /// Example: Scout "Mile Gates" where players need to stay in the area to earn points
        /// </summary>
        public static RealmWideObjective CreateScoutAreaObjective(eRealm realm, string areaName, int targetCount = 500, bool addToExisting = true)
        {
            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.ScoutArea,
                AreaName = areaName,
                TargetCount = targetCount,
                RealmCurrentCount = 0
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created ScoutArea objective for realm {realm}: {areaName} - {targetCount} points");
            
            return objective;
        }

        /// <summary>
        /// Creates a kill named mob objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillNamedObjective(eRealm realm, string namedMobName, int targetCount, bool addToExisting = true)
        {
            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.KillNamed,
                MobType = namedMobName,
                TargetCount = targetCount,
                RealmCurrentCount = 0,
                IsNamed = true
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created KillNamed objective for realm {realm}: {namedMobName} x{targetCount}");
            
            return objective;
        }

        /// <summary>
        /// Gives realm-wide tasks to all players in a realm (supports multiple objectives)
        /// </summary>
        public static void GiveRealmWideTaskToRealm(eRealm realm)
        {
            var objectives = RealmWideTask.GetRealmObjectives(realm);
            if (objectives == null || objectives.Count == 0)
            {
                log.Warn($"No objectives found for realm {realm}");
                return;
            }

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.Realm == realm && player is BTPlayer btPlayer)
                {
                    // Check if player already has the quest
                    var existingQuest = btPlayer.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                    
                    if (existingQuest == null)
                    {
                        // Give the quest to the player
                        GiveRealmWideTaskToPlayer(btPlayer);
                        Console.WriteLine($"Existingquest null");
                    }
                    else
                    {
                        // Update existing quest with new objectives
                        Console.WriteLine($"Existingquest nah nahh \"Did the Nazis ask the Jews to leave? Kindly leave, go?\"");
                        existingQuest.Objectives = objectives;
                        if (existingQuest.CurrentGoal is Step_RealmWideObjectives step)
                        {
                          //  step.Objectives = objectives;
                        }
                    }

                    // Notify player
                    player.Out.SendMessage($"REALM OBJECTIVES UPDATED: {objectives.Count} active objective(s)!", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                }
            }

            log.Info($"Realm-wide tasks assigned to realm {realm} with {objectives.Count} objectives");
        }

        /// <summary>
        /// Adds a single objective to a realm and notifies players
        /// </summary>
        public static void AddObjectiveToRealm(eRealm realm, RealmWideObjective objective)
        {
            RealmWideTask.AddRealmObjective(realm, objective);
            
            // Notify players
            string objectiveType = objective.ObjectiveType switch
            {
                RealmObjectiveType.KillMobs => $"Kill {objective.MobType}",
                RealmObjectiveType.KillGuards => "Kill enemy guards",
                RealmObjectiveType.ScoutArea => $"Scout {objective.AreaName}",
                RealmObjectiveType.KillNamed => string.IsNullOrEmpty(objective.MobType) ? "Kill named enemies" : $"Kill {objective.MobType}",
                _ => "Complete objective"
            };

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.Realm == realm && player is BTPlayer btPlayer)
                {
                    var existingQuest = btPlayer.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                    if (existingQuest != null)
                    {
                        existingQuest.Objectives = RealmWideTask.GetRealmObjectives(realm);
                        if (existingQuest.CurrentGoal is Step_RealmWideObjectives step)
                        {
                         //   step.Objectives = existingQuest.Objectives;
                        }
                    }

                    player.Out.SendMessage($"NEW REALM OBJECTIVE: {objectiveType}!", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Gives a realm-wide task to a specific player
        /// </summary>
        public static void GiveRealmWideTaskToPlayer(BTPlayer player)
        {
            try
            {
                Console.WriteLine($"GiveRealmWideTaskToPlayer 1s"); 
                // Check if player already has the quest
                var existingQuest = player.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask);
                if (existingQuest != null)
                {
                    log.Debug($"Player {player.Name} already has RealmWideTask");
                    return;
                }

                // Get the quest template from cache
                var questTemplate = GameObject.DataQuestCache.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                if (questTemplate == null)
                {
                    log.Error("RealmWideTask template not found in cache");
                    return;
                }
                Console.WriteLine($"GiveRealmWideTaskToPlayer 3");

                // Create quest instance for player
                var charQuest = new DbCharacterXRewardQuest
                {
                    Character_ID = player.QuestPlayerID,
                    DataQuestID = RealmWideTask.REALM_TASK_QUEST_ID,
                    Step = 1,
                    Count = 1
                };

                var realmQuest = new RealmWideTask(player, charQuest, questTemplate);
                var realmObjectives = RealmWideTask.GetRealmObjectives(player.Realm);

                if (realmObjectives != null && realmObjectives.Count > 0)
                {
                    realmQuest.Objectives = realmObjectives;
                }

                player.AddQuest(realmQuest);
                player.OnQuestsChanged();
                
                log.Info($"Gave RealmWideTask to player {player.Name}");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to give RealmWideTask to player {player.Name}: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Example method to set up multiple objectives: Kill Guards AND Scout Mile Gates
        /// </summary>
        public static void CreateMultipleObjectivesExample(eRealm realm)
        {
            // Clear any existing objectives first
            RealmWideTask.ClearRealmObjectives(realm);

            // Create multiple objectives
            CreateKillGuardsObjective(realm, 50, addToExisting: false); // First one replaces
            CreateScoutAreaObjective(realm, "Mile Gates", 500, addToExisting: true); // Add to existing

            // Give tasks to all players in the realm
            GiveRealmWideTaskToRealm(realm);

            log.Info($"Created multiple objectives for realm {realm}: Kill Guards + Scout Mile Gates");
        }

        /// <summary>
        /// Example: Set up "Scout Mile Gates" objective only
        /// </summary>
        public static void CreateScoutMileGatesObjective(eRealm realm)  
        {
            RealmWideTask.ClearRealmObjectives(realm);
            CreateScoutAreaObjective(realm, "Mile Gates", 500, addToExisting: false);
            GiveRealmWideTaskToRealm(realm);
        }

        /// <summary>
        /// Example method to create random objectives for all realms (1-3 objectives per realm)
        /// </summary>
        public static void CreateRandomObjectivesForAllRealms()
        {
            var realms = new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };
            var random = new Random();

            foreach (var realm in realms)
            {
                // Clear existing objectives
                RealmWideTask.ClearRealmObjectives(realm);

                // Randomly decide how many objectives (1-3)
                int objectiveCount = random.Next(1, 4);
                var usedTypes = new HashSet<RealmObjectiveType>();

                for (int i = 0; i < objectiveCount; i++)
                {
                    RealmObjectiveType objType;
                    // Ensure no duplicate objective types
                    do
                    {
                        objType = (RealmObjectiveType)random.Next(4);
                    } while (usedTypes.Contains(objType));

                    usedTypes.Add(objType);

                    switch (objType)
                    {
                        case RealmObjectiveType.KillMobs:
                            CreateKillMobsObjective(realm, "Undead", 100, ConColor.GREEN, addToExisting: i > 0);
                            break;
                        case RealmObjectiveType.KillGuards:
                            CreateKillGuardsObjective(realm, 50, addToExisting: i > 0);
                            break;
                        case RealmObjectiveType.ScoutArea:
                            CreateScoutAreaObjective(realm, "Mile Gates", 500, addToExisting: i > 0);
                            break;
                        case RealmObjectiveType.KillNamed:
                            CreateKillNamedObjective(realm, "", 5, addToExisting: i > 0);
                            break;
                    }
                }

                GiveRealmWideTaskToRealm(realm);
            }

            log.Info("Random objectives created for all realms");
        }
    }
}

