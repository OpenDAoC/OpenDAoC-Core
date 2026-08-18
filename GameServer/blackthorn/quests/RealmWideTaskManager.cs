using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using NLog.Targets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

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
        }
        /// <summary>
        /// Creates a kill mobs objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillMobsObjective(eRealm realm, bool addToExisting = true)
        {
            List<ushort> zoneIds = new List<ushort>()
            {
                214
            };
            try
            {
                zoneIds = DOL.GS.ServerProperties.Properties.REALM_TASK_ZONE_IDS.Split(';').Where(a => a.Length > 0).Select(a => ushort.Parse(a)).ToList();
            }
            catch (Exception ex)
            {
                log.Error($"CreateKillGuardsObjective failed to parse realm_task_zone_ids serverprop '{DOL.GS.ServerProperties.Properties.REALM_TASK_ZONE_IDS}' - {ex.Message}");
            }

            List<GameNPC> potentialTargets = new List<GameNPC>();
            string chosenBodyType = "";
            int chosenBodyTypeCount = 0;
            foreach (ushort zoneId in zoneIds)
            {
                List<GameNPC> zoneNPCs = NpcMgr.GetNPCOfZoneID(zoneId).ToList();
                zoneNPCs.Shuffle();
                Dictionary<string, List<GameNPC>> monstersByBodyType = new Dictionary<string, List<GameNPC>>();
                foreach (GameNPC npc in zoneNPCs)
                {
                    if (npc.Realm != eRealm.None) continue;
                    if (npc.Level < 45) continue;
                    foreach (string bodyType in npc.BTBodyTypes)
                    {

                        if (!monstersByBodyType.ContainsKey(bodyType))
                        {
                            monstersByBodyType[bodyType] = new List<GameNPC>();
                        }
                        monstersByBodyType[bodyType].Add(npc);
                    }


                }
                monstersByBodyType = monstersByBodyType.Where(a => a.Value.Count >= 40).ToDictionary(a => a.Key, a => a.Value);
   
                if (monstersByBodyType.Count > 0)
                {
                    chosenBodyType = monstersByBodyType.FirstOrDefault().Key;
                    chosenBodyTypeCount = monstersByBodyType.FirstOrDefault().Value.Count;
                    foreach (var npc in monstersByBodyType.FirstOrDefault().Value)
                    {
                    }
                }
            }

            var realmPlayersInOF = ClientService.Instance.GetPlayersInOldFrontiers(realm);
            int countToKill = (int)Math.Max(25, realmPlayersInOF.Count * DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_KILL_MOBS_COUNT_PER_PLAYER_MULT);

            log.Info($"CreateKillMobsObjective - {realmPlayersInOF.Count} players in OF for {realm}, countToKill {countToKill}");

            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.KillMobs,
                MobType = chosenBodyType,
                TargetCount = countToKill,
                RealmCurrentCount = 0,
                MinColor = ConColor.Green
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created KillMobs objective for realm {realm}: {chosenBodyType} x{countToKill}");
            
            return objective;
        }

        /// <summary>
        /// Creates a kill guards objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillGuardsObjective(eRealm realm, int targetCount, bool addToExisting = true)
        {

            AbstractGameKeep keepToAttack = null;
            foreach (var keep in GameServer.KeepManager.GetFrontierKeeps())
            {
                if (keep.Realm != realm && !keep.IsPortalKeep && keep.CurrentZone != null && ZoneIds.Contains(keep.CurrentZone.ID))
                {
                    keepToAttack = keep;
                }
            }
            if (keepToAttack == null)
            {
                log.Info($"CreateKillGuardsObjective - no keep to attack for {realm}!");
                return null;
            }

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
        public static RealmWideObjective CreateScoutAreaObjective(eRealm realm, string areaName, bool addToExisting = true)
        {
            var realmPlayersInOF = ClientService.Instance.GetPlayersInOldFrontiers(realm);
            //12 per player default
            int pointsToGet = (int)Math.Max(120, realmPlayersInOF.Count * DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_SCOUT_AREA_COUNT_PER_PLAYER_MULT);
           // pointsToGet = 1;

            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.ScoutArea,
                AreaName = areaName,
                TargetCount = pointsToGet,
                RealmCurrentCount = 0
            };

            if (addToExisting)
                RealmWideTask.AddRealmObjective(realm, objective);
            else
            {
                var objectives = new List<RealmWideObjective> { objective };
                RealmWideTask.SetRealmObjectives(realm, objectives);
            }

            log.Info($"Created ScoutArea objective for realm {realm}: {areaName} - {pointsToGet} points");
            
            return objective;
        }
        public static List<ushort> ZoneIds = new List<ushort>()
        {
            214
        };
        public static string REALM_TASK_ZONES_DESCRIPTION = "Emain Macha";

        /// <summary>
        /// Creates a kill named mob objective for a realm
        /// </summary>
        public static RealmWideObjective CreateKillNamedObjective(eRealm realm, bool addToExisting = true)
        {
            
            GameNPC target = null;
            foreach (ushort zoneId in ZoneIds)
            {
                List<GameNPC> zoneNPCs = NpcMgr.GetNPCOfZoneID(zoneId).ToList();
                zoneNPCs.Shuffle();
                foreach (GameNPC npc in zoneNPCs)
                {
                    if (npc.Realm == eRealm.None && npc.IsNamed && npc.Level >= DOL.GS.ServerProperties.Properties.REALM_TASK_REWARD_KILL_NAMED_MIN_LEVEL)
                    {
                        target = npc;
                        break;
                    }
                }
            }
            if (target == null) return null;

            var objective = new RealmWideObjective
            {
                ObjectiveType = RealmObjectiveType.KillNamed,
                MobType = target.Name,
                TargetCount = 1,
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

            log.Info($"Created KillNamed objective for realm {realm}: {target.Name} x1");
            
            return objective;
        }

        /// <summary>
        /// Gives realm-wide tasks to all players in a realm (supports multiple objectives)
        /// </summary>
        public static void GiveRealmWideTaskToRealm(eRealm realm)
        {
            if (!DOL.GS.ServerProperties.Properties.REALM_TASK_ENABLED) return;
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
                    var existingQuest = btPlayer.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                    if (existingQuest != null)
                    {
                        existingQuest.CharDataQuest.Count = 0;
                        existingQuest.AbortQuest();
                    }
                    GiveRealmWideTaskToPlayer(player as BTPlayer);

                    //player.Out.SendMessage($"REALM OBJECTIVES UPDATED: {objectives.Count} active objective(s)!", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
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
            if (!DOL.GS.ServerProperties.Properties.REALM_TASK_ENABLED) return;
            try
            {
                // Check if player already has the quest
                var existingQuest = player.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask);
                if (existingQuest != null)
                {
                    log.Debug($"Player {player.Name} already has RealmWideTask");
                    return;
                }

                // Get the quest template from cache
                RewardQuestTemplate questTemplate = GameObject.DataQuestCache
					.FirstOrDefault(template => template.ID == RealmWideTask.REALM_TASK_QUEST_ID);
                if (questTemplate == null)
                {
                    log.Error("RealmWideTask template not found in cache");
                    return;
                }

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
            CreateKillGuardsObjective(realm, 25, addToExisting: false); // First one replaces
            CreateScoutAreaObjective(realm, "Mile Gates"); // Add to existing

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
            CreateScoutAreaObjective(realm, "Mile Gates");
            GiveRealmWideTaskToRealm(realm);
        }

        /// <summary>
        /// Example method to create random objectives for all realms (1-3 objectives per realm)
        /// </summary>
        public static void CreateRandomObjectivesForRealm(eRealm realm)
        {
            try
            {
                ZoneIds = DOL.GS.ServerProperties.Properties.REALM_TASK_ZONE_IDS.Split(';').Where(a => !string.IsNullOrEmpty(a)).Select(a => ushort.Parse(a)).ToList();
            }
            catch (Exception ex)
            {
                log.Error($"CreateRandomObjectivesForRealm failed to parse realm_task_zone_ids serverprop '{DOL.GS.ServerProperties.Properties.REALM_TASK_ZONE_IDS}' - {ex.Message}");
            }
            REALM_TASK_ZONES_DESCRIPTION = DOL.GS.ServerProperties.Properties.REALM_TASK_ZONES_DESCRIPTION;
            var random = new Random();

            // Clear existing objectives
            RealmWideTask.ClearRealmObjectives(realm);

            // Randomly decide how many objectives (1-3)
            int objectiveCount = 2;
            var usedTypes = new HashSet<RealmObjectiveType>();

            int created = 0;
            for (int attempts = 1; attempts <= 100; attempts++)
            {
                if (created >= objectiveCount) break;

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
                        CreateKillMobsObjective(realm);
                        created += 1;
                        break;
                    case RealmObjectiveType.KillGuards:
                        {
                            var objective = CreateKillGuardsObjective(realm, 50);
                            if (objective == null)
                            {
                                continue;
                            }
                            created += 1;
                            break;
                        }
                    case RealmObjectiveType.ScoutArea:
                        CreateScoutAreaObjective(realm, "Mile Gates");
                        created += 1;
                        break;
                    case RealmObjectiveType.KillNamed:
                        {
                            var objective = CreateKillNamedObjective(realm);
                            if (objective == null)
                            {
                                //This probably needs to be fixed, if a named isnt in any of the zones it could cause isues?
                                log.Error($"Failed to create named objective for {realm}");
                                continue;
                            }
                            created += 1;
                            break;
                        }
                }
            }

            GiveRealmWideTaskToRealm(realm);

            log.Info($"Random objectives created for {realm}");
        }
    }
}

