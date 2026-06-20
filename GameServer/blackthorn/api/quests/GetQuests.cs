using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using static Google.Rpc.Context.AttributeContext.Types;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/quests/get", "Get player quests")]
    public class GetQuests : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const long AvailableQuestCacheSeconds = 3600;
        private const string PlayerQuestSnapshotCacheKey = "GET_QUESTS_PLAYER_SNAPSHOT";
        private const int QuestGiverRevealRange = 6000;
        private static long _availableQuestCatalogVersion = 1;

        public static List<int> INTRODUCTION_QUEST_IDs = new List<int>()
        {
            2,
            4,
            9,
            IntroductionToCraftingQuest.INTRODUCTION_TO_CRAFTING_QUEST_ID,
            BackupStyleTutorialQuest.BACKUP_STYLE_TUTORIAL_QUEST_ID
        };

        public static List<BTUIQuest> GetPlayerQuests(BTPlayer player)
        {

            /*
             * 
                Markers.Add(new BTUIMapMarker()
                {
                    id = $"quest_{dataQuest.ID}_finish",
                    name = $"{dataQuest.Name}",
                    type = EMapMarkerType.QuestFinish.GetStringValue(),
                    x = this.StartObject.X - (this.StartObject.CurrentZone.XOffset),
                    y = this.StartObject.Y - (this.StartObject.CurrentZone.YOffset),
                    z = this.StartObject.Z,
                    zoneId = this.StartObject.CurrentZone.ID,
                    questId = dataQuest.ID,
                  
                });
            */
            List<BTUIQuest> btQuests = new List<BTUIQuest>();
            foreach (var quest in player.QuestList.Keys.Where(a => a is DQRewardQ).OrderBy(a => a.Name))
            {
                if (quest == null) continue;
                DQRewardQ dataQuest = quest as DQRewardQ;
                //if (dataQuest is MobTypeQuest) continue;

                if (dataQuest.Category == "ingameonly") continue;

                /*if (dataQuest.StartObject == null)
                {
                    dataQuest.StartObject = dataQuest.FindStartNPC();
                }*/
                //dataQuest.LoadTriggers(); dont do this, bad perf

                BTUIQuest btQuest = new BTUIQuest(dataQuest, player, refreshActiveGoals: false);
                /*
                Console.WriteLine("@@@@@@@@@@@@@@@@@@");
                Console.WriteLine($"allMapMarkers {allMapMarkers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"{btQuest.Name} dataQuest markers {btQuest.Markers.Count}");
                Console.WriteLine($"dataQuest markers {btQuest.Markers.Count}");*/

                if (btQuest.Markers == null)
                {
                    btQuest.Markers = new List<BTUIMapMarker>();
                }
                foreach (var giver in dataQuest.Givers)
                {
                    if (giver.CurrentZone == null) continue;
                    btQuest.Markers.Add(new BTUIMapMarker()
                    {
                        id = $"quest_{dataQuest.ID}_finish",
                        name = $"{giver.Name}",
                        type = EMapMarkerType.QuestFinish.GetStringValue(),
                        x = giver.X - (giver.CurrentZone.XOffset),
                        y = giver.Y - (giver.CurrentZone.YOffset),
                        z = giver.Z,
                        zoneId = giver.CurrentZone.ID,
                        questId = dataQuest.ID,

                    });
                }
                btQuests.Add(btQuest);

            }
            if (true) {
                BTUIQuest mobTypeContainerQuest = new BTUIQuest()
                {
                    ID = 9999990,
                    Name = $"Mob Slaying Tasks",
                    CustomDesign = $"mobslaying",
                    Steps = new List<BTUIQuestStep>(),
                    Markers = new List<BTUIMapMarker>()
                };
                btQuests.Add(mobTypeContainerQuest);

            }

            List<int> questIdsToHide = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");
            if (questIdsToHide == null) questIdsToHide = new List<int>();
            List<BTUIQuest> btFinishedQuests = player.GetFinishedQuests()
                .Where(a => a is DQRewardQ && a is not GroupTaskQuest)
                .Select(a => new BTUIQuest(a as DQRewardQ, player, refreshActiveGoals: false))
                .Where(a =>
                    questIdsToHide.Contains(a.ID) ||
                    INTRODUCTION_QUEST_IDs.Contains(a.ID) ||
                    string.Equals(a.Category, "Introduction", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var qq in btFinishedQuests)
            {
                qq.IsFinished = true;
                foreach (var step in qq.Steps)
                {
                    step.isComplete = true;
                    step.Current = step.Max;
                }
            }

            btQuests.AddRange(btFinishedQuests);

            foreach (BTUIQuest quest in btQuests)
            {
                quest.PlayerHas = true;
                if (string.IsNullOrEmpty(quest.Category))
                {
                    quest.Category = INTRODUCTION_QUEST_IDs.Contains(quest.ID) ? "Introduction" : "Journal";

                    quest.Category = quest.Zone;
                }
                if (string.IsNullOrEmpty(quest.Category))
                {
                    quest.Category = "Blackthorn";
                }

            }
            return btQuests;
        }
         
        public static void InvalidateAvailableQuestCatalog()
        {
            Interlocked.Increment(ref _availableQuestCatalogVersion);
        }

        public static List<BTUIQuest> GetAvailableQuests(eRealm realm, int playerLevel, bool capQuestXpToPlayerLevel = false, BTPlayer player = null)
        {
            if (player != null)
            {
                return BuildAvailableQuests(realm, playerLevel, capQuestXpToPlayerLevel, player);
            }

            long version = Volatile.Read(ref _availableQuestCatalogVersion);
            string cacheKey = $"AVAILABLE_QUESTS_CATALOG_{version}_{(int)realm}_{playerLevel}_{capQuestXpToPlayerLevel}";
            return BTCache.GetOrUpdate(cacheKey, () => BuildAvailableQuests(realm, playerLevel, capQuestXpToPlayerLevel), AvailableQuestCacheSeconds);
        }

        private static List<BTUIQuest> BuildAvailableQuests(eRealm realm, int playerLevel, bool capQuestXpToPlayerLevel, BTPlayer player = null)
        {

            
            var validQuests = GameObject.DataQuestCache.ToList();
            //validQuests = validQuests.Where(a => a.Name.Contains("Fallen Kin")).ToList();
            List<BTUIQuest> availableQuests = new List<BTUIQuest>();

           
            //Console.WriteLine($"{realm} forrr validQuests " + validQuests.Count);

            ERegion startRegion = 0;
            switch (realm)
            {
                case eRealm.Albion:
                    startRegion = ERegion.AlbionMainland;
                    break;
                case eRealm.Midgard:
                    startRegion = ERegion.MidgardMainland;
                    break;
                case eRealm.Hibernia:
                    startRegion = ERegion.HiberniaMainland;
                    break;
            }
            List<ushort> validRegionIds = NPCArea_ZonePoint.AllZonePoints.Where(a => a.CurrentRegionID == (int)startRegion && a.jumpToNPCs != null).SelectMany(a => a.jumpToNPCs).Select(a => a.CurrentRegionID).Distinct().ToList();
            validRegionIds.Add((ushort)startRegion);

            foreach (var quest in validQuests)
            {
                int stage = 0;
                try
                { 
                    if (quest is GroupTaskQuest) continue;
                    if (quest is RealmWideTask) continue;
                    if (quest.Type == EQuestType.DynamicTimed && quest.EndTime.Year > 1 && DateTime.UtcNow.AddMinutes(2) > quest.EndTime)
                    {
                        continue;
                    }
                    if (!quest.IsAllowedForRealm(realm))
                    {
                        continue;
                    }
                    stage = 1;

                    EnsureQuestGiversResolved(quest);

                    BTUIQuest availableQuest = BuildAvailableQuestSummary(quest, playerLevel, capQuestXpToPlayerLevel);
                    // Currently we don't include rewardless quests, but tasks still need to surface.
                    if (availableQuest.ExpReward <= 0 && !string.Equals(availableQuest.Type, "task", StringComparison.OrdinalIgnoreCase)) continue;

                    bool isAreaQuest = quest is AreaQuest || string.Equals(quest.DBDataQuest?.ClassType, typeof(AreaQuest).FullName, StringComparison.Ordinal);

                    stage = 3;
                    foreach (var giver in quest.Givers)
                    {
                        if (giver == null)
                        {
                            log.Error($"Quest {quest.Name} has null giver?");
                            continue;
                        }
                        stage = 4;
                        if (giver.CurrentZone == null) continue;
                        bool revealQuestMarker = IsQuestGiverMarkerVisible(player, giver);
                        if (isAreaQuest && giver.CurrentZone != null)
                        {
                            revealQuestMarker = player == null ||
                                ExplorationProgressService.HasExaminedMonsterInPolygon(
                                    player,
                                    giver.CurrentZone.ID,
                                    giver.X - giver.CurrentZone.XOffset,
                                    giver.Y - giver.CurrentZone.YOffset);
                        }

                        if (!revealQuestMarker)
                        {
                            continue;
                        }

                        availableQuest.Markers.Add(new BTUIMapMarker()
                        {
                            id = $"quest_{quest.ID}",
                            name = $"{quest.Name}",
                            type = EMapMarkerType.QuestAccept.GetStringValue(),
                            x = giver.X - (giver.CurrentZone.XOffset),
                            y = giver.Y - (giver.CurrentZone.YOffset),
                            z = giver.Z,
                            zoneId = giver.CurrentZone.ID,
                            questId = quest.ID,
                            metadata = isAreaQuest ? new
                            {
                                isAreaQuest = true,
                                questType = "AreaQuest"
                            } : null
                        });
                    }
                    stage = 6;

                    availableQuest.PlayerHas = false;
                    availableQuest.Category = availableQuest.Zone;
                    availableQuest.IsLocked = false;

                    stage = 8;
                    stage = 10;
                    if (quest.Givers.Count > 0)
                    {
                        string desc = $"Talk to {quest.Givers[0]?.Name} to start the quest";

                        if (isAreaQuest)
                        {
                            if (quest.Goals.Count > 0)
                            {
                                desc = quest.Goals.FirstOrDefault().Description;
                            } else
                            {
                                desc = "Enter the immediate area to start the quest.";
                            }
                        }
                       /* string desc = isAreaQuest
                            ? quest.de "Enter the immediate area to start the quest."
                            : $"Talk to {quest.Givers[0].Name} to start the quest";*/
                        if (quest.Givers[0] is GameNPC npc)
                        {
                            if (!isAreaQuest && npc.LocalTownController != null)
                            {

                                desc = $"Talk to {npc.Name} in {npc.LocalTownController.Name} to start the quest";
                            }
                            else
                            {
                            }
                        }

                        availableQuest.Steps.Insert(0, new BTUIQuestStep()
                        {
                            Current = 0,
                            Description = desc,
                            isComplete = false,
                            ID = 9999
                        });
                        availableQuest.CurrentStepId = 9999;
                    }
                    else if (quest is TaskmasterQuest)
                    {
                        continue;
                    }
                    else
                    {
                        string str = "str";
                        foreach (var kvp in quest.StartCriteria)
                        {
                            str += $"{kvp.Key} {kvp.Value} ";
                        }
                        log.Error($"{quest.Name} does not have a giver set. {quest.StartCriteria.Count} startcriteria {str}");
                    }
                    stage = 11;
                    availableQuest.IsComplete = false;
                    var zone = WorldMgr.GetZone((ushort)availableQuest.ZoneId);
                    if (zone == null)
                    {
                        log.Error($"GetQuests No zone for {quest.Name}");
                        continue;
                    }
                    bool isQuestValid = validRegionIds.Contains(zone.ZoneRegion.ID);
                    if (!isQuestValid)
                    {

                        //Console.WriteLine($"{quest.Name} not valid {string.Join(',', validRegionIds)} : needs {zone.ZoneRegion.ID} zoneid: ({availableQuest.ZoneId})");
                        continue;
                    }
                    availableQuests.Add(availableQuest);
                }
                catch (Exception ex)
                {
                    log.Error($"Error during GetQuests loop: {ex.Message} - {quest.Name}, stage {stage}");
                }
            }
            return availableQuests;
        }

        private static bool IsQuestGiverMarkerVisible(BTPlayer player, GameObject giver)
        {
            if (player == null)
            {
                return true;
            }

            if (ExplorationProgressService.HasExplored(player, ExplorationProgressService.GetNpcSeenKey(giver)))
            {
                return true;
            }

            return IsQuestGiverClose(player, giver);
        }

        private static bool IsQuestGiverClose(BTPlayer player, GameObject giver)
        {
            if (player == null || giver == null || giver.CurrentRegionID != player.CurrentRegionID)
            {
                return false;
            }

            return player.IsWithinRadius(giver, QuestGiverRevealRange) || giver.GetDistanceTo(player) <= QuestGiverRevealRange;
        }

        private static BTUIQuest BuildAvailableQuestSummary(DQRewardQ quest, int playerLevel, bool capQuestXpToPlayerLevel)
        {
            bool isAreaQuest = quest is AreaQuest || string.Equals(quest.DBDataQuest?.ClassType, typeof(AreaQuest).FullName, StringComparison.Ordinal);

            return new BTUIQuest
            {
                ID = quest.ID,
                Name = quest.Name,
                Description = quest.Story,
                Steps = new List<BTUIQuestStep>(),
                CurrentStepId = -1,
                ActiveStepIds = new List<int>(),
                IsLocked = false,
                ExpReward = quest.ExperiencePercent(playerLevel, capQuestXpToPlayerLevel),
                ExperienceReward = quest.EffectiveRewardXPForLevel(playerLevel, capQuestXpToPlayerLevel),
                MoneyReward = quest.RewardMoney,
                RewardBP = quest.DBDataQuest.RewardBP,
                RewardRP = quest.DBDataQuest.RewardRP,
                RewardCLXP = quest.DBDataQuest.RewardCLXP,
                FinalRewardCount = quest.FinalRewards.Count,
                OptionalRewardCount = quest.OptionalRewards.Count,
                NumOptionalRewardsChoice = quest.NumOptionalRewardsChoice,
                FinishType = quest.FinishType,
                IsComplete = false,
                Position = quest.Position,
                MinLevel = quest.Level,
                MaxLevel = quest.MaxLevel,
                RecommendedLevel = quest.DBDataQuest.RecommendedLevel,
                CustomDesign = quest.CustomDesign,
                Type = quest.RewardQuestType,
                IsAreaQuest = isAreaQuest,
                PlayerHas = false,
                Zone = quest.Zone?.Description,
                ZoneId = quest.Zone?.ID ?? 0,
                Category = quest.Zone?.Description ?? quest.Category ?? "Blackthorn",
                Markers = new List<BTUIMapMarker>(),
                FinalRewards = new List<AppInventoryItem>(),
                OptionalRewards = new List<AppInventoryItem>()
            };
        }

        private static void EnsureQuestGiversResolved(DQRewardQ quest)
        {
            quest.Givers ??= new List<GameObject>();
            if (quest.Givers.Count > 0 || quest.StartCriteria == null || quest.StartCriteria.Count != 1)
            {
                return;
            }

            if (!BTUtils.TryGetStartCriteriaValue(quest.StartCriteria, "InternalID", out object internalIdValue))
            {
                return;
            }

            string internalId = internalIdValue?.ToString();
            if (string.IsNullOrWhiteSpace(internalId))
            {
                return;
            }

            foreach (string id in internalId.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()))
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(id);
                if (npc == null)
                {
                    continue;
                }

                if (!quest.Givers.Contains(npc))
                {
                    quest.Givers.Add(npc);
                }
                if (!npc.DQRewardQList.Contains(quest))
                {
                    npc.DQRewardQList.Add(quest);
                }
            }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
           
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            QuestResponseSnapshot snapshot = GetPlayerQuestSnapshot(player);
            List<BTUIQuest> btQuests = snapshot.PlayerQuests;
            //quest level 18-20
            //player level 21


            bool capQuestXpToPlayerLevel = player.BolsterType == EBolsterType.OldFrontiers && player.Level < player.LevelToUse;
            List<BTUIQuest> availableQuests = GetAvailableQuests(player.Realm, player.Level, capQuestXpToPlayerLevel, player);
            // availableQuests = availableQuests.Where(a => !playerQuestIds.Contains(a.ID) && player.Level <= a.MaxLevel && (int)Math.Abs(a.MaxLevel - player.Level) <= 5).ToList();
            availableQuests = availableQuests.Where(a => !snapshot.OwnedQuestIds.Contains(a.ID) && !snapshot.FinishedQuestIds.Contains(a.ID)).ToList();// && player.Level <= a.MaxLevel && player.Level >= a.MinLevel).ToList();
      

            List<BTUIQuest> newQuestsList = btQuests.ToList();
            newQuestsList.AddRange(availableQuests);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                quests = btQuests,
                allQuests = newQuestsList
                /*
                questsByZone = btQuests.GroupBy(a => a.Zone).Select(a => new ZoneWrapper()
                {
                    ZoneName = a.Key,
                    Quests = a.ToList()
                }),
                availableQuests = availableQuests.GroupBy(a => a.Zone).Select(a => new ZoneWrapper()
                {
                    ZoneName = a.Key,
                    Quests = a.ToList()
                })*/
            });
        }

        private static QuestResponseSnapshot GetPlayerQuestSnapshot(BTPlayer player)
        {
            long questStateVersion = player.QuestStateVersion;
            QuestResponseSnapshot cachedSnapshot = player.TempProperties.GetProperty<QuestResponseSnapshot>(PlayerQuestSnapshotCacheKey);
            if (cachedSnapshot?.QuestStateVersion == questStateVersion)
            {
                return cachedSnapshot;
            }

            List<BTUIQuest> playerQuests = GetPlayerQuests(player);
            HashSet<int> ownedQuestIds = playerQuests.Select(a => a.ID).ToHashSet();
            HashSet<int> finishedQuestIds = player.GetFinishedQuests()
                .Where(a => a is DQRewardQ)
                .Select(a => (a as DQRewardQ).ID)
                .ToHashSet();

            QuestResponseSnapshot snapshot = new(questStateVersion, playerQuests, ownedQuestIds, finishedQuestIds);
            if (snapshot.QuestStateVersion == player.QuestStateVersion)
            {
                player.TempProperties.SetProperty(PlayerQuestSnapshotCacheKey, snapshot);
            }

            return snapshot;
        }
        private sealed class QuestResponseSnapshot
        {
            public QuestResponseSnapshot(long questStateVersion, List<BTUIQuest> playerQuests, HashSet<int> ownedQuestIds, HashSet<int> finishedQuestIds)
            {
                QuestStateVersion = questStateVersion;
                PlayerQuests = playerQuests;
                OwnedQuestIds = ownedQuestIds;
                FinishedQuestIds = finishedQuestIds;
            }

            public long QuestStateVersion { get; }
            public List<BTUIQuest> PlayerQuests { get; }
            public HashSet<int> OwnedQuestIds { get; }
            public HashSet<int> FinishedQuestIds { get; }
        }
    }

    public class ZoneWrapper
    {
        public string ZoneName
        {
            get;
            set;
        }
        public List<BTUIQuest> Quests
        {
            get;
            set;
        }
    }
    public class TownInfluenceReward
    {
        public string Name
        {
            get;set;
        }
        public int Value
        {
            get;
            set;
        }
    }
    public class BTUIQuest
    {
        public BTUIQuest()
        {

        }
        public BTUIQuest(DQRewardQ quest, GamePlayer player, bool refreshActiveGoals = true) {
            if (refreshActiveGoals)
            {
                quest.RefreshActiveGoals();
            }

            HashSet<int> activeGoalIds = GetActiveGoalIdsForRead(quest);
            ID = quest.ID;
            Name = quest.Name;
            Description = quest.Story;
            Steps = new List<BTUIQuestStep>();
            CurrentStepId = quest.CurrentGoal == null ? -1 :  quest.CurrentGoal.ID;
            ActiveStepIds = activeGoalIds.ToList();
            IsLocked = quest.IsLocked; 
            ExpReward = quest.ExperiencePercent(player);
            ExperienceReward = quest.EffectiveRewardXP(player);
            MoneyReward = quest.RewardMoney;
            RewardBP = quest.DBDataQuest.RewardBP;
            RewardRP = quest.DBDataQuest.RewardRP;
            RewardCLXP = quest.DBDataQuest.RewardCLXP;
            FinalRewardCount = quest.FinalRewards.Count;
            OptionalRewardCount = quest.OptionalRewards.Count;
            NumOptionalRewardsChoice = quest.NumOptionalRewardsChoice;
            FinishType = quest.FinishType;
            IsComplete = quest.CheckGoalsCompleted();
            Position = quest.Position;
            MinLevel = quest.Level;
            MaxLevel = quest.MaxLevel;
            RecommendedLevel = quest.DBDataQuest.RecommendedLevel;
            CustomDesign = quest.CustomDesign; 
            Type = quest.RewardQuestType;
            IsAreaQuest = quest is AreaQuest || string.Equals(quest.DBDataQuest?.ClassType, typeof(AreaQuest).FullName, StringComparison.Ordinal);

            Zone = quest.Zone?.Description;
            ZoneId = quest.Zone?.ID ?? 0;
            Category = quest.Category;

            FinalRewards = quest.FinalRewards.Select(template => new AppInventoryItem(template)).ToList();
            OptionalRewards = quest.OptionalRewards.Select(template => new AppInventoryItem(template)).ToList();

            foreach (var goal in quest.Goals)
            {
                string btuiDescription = goal.BTUIStepDescription;

                var step = new BTUIQuestStep()
                {
                    ID = goal.ID,
                    Description = btuiDescription ?? goal.Description ?? goal.BaseDescription ?? "",
                    Current = goal.Current,
                    Max = goal.Target,
                    isComplete = goal.Type == DQRQuestGoal.GoalType.InteractFinish ? true : goal.Current >= goal.Target,
                    isActive = activeGoalIds.Contains(goal.ID)
                };
                step.TownInfluenceRewards = goal.Triggers.SelectMany(a => a.TriggerResults.Where(b => b.ResultType == ETriggerResult.GiveInfluence)).Select(a =>
                {
                    return new TownInfluenceReward()
                    {
                        Name = a.DBTriggerResult.Data,
                        Value = int.Parse(a.DBTriggerResult.Data2)
                    };
                }).ToList();


                Steps.Add(step);
            }

            //temporary workoarund
            if (quest is RealmWideTask realmTask)
            {
                Steps = new List<BTUIQuestStep>();
                foreach (var taskGoal in realmTask.Objectives)
                {
                    Steps.Add(new BTUIQuestStep()
                    {
                        ID = realmTask.CurrentGoal.ID,
                        Description = $"Realm: {taskGoal.Description}",
                        Current = taskGoal.RealmCurrentCount,
                        Max = taskGoal.TargetCount
                    });
                    if (realmTask.QuestPlayer != null)
                    {

                        Steps.Add(new BTUIQuestStep()
                        {
                            Description = $"{realmTask.QuestPlayer.Name}: {taskGoal.Description}",
                            Current = taskGoal.RealmCurrentCount,
                            Max = taskGoal.TargetCount
                        });
                    }
                }
            }
            Markers = quest.MarkersForRead.ToList();
            bool addedActiveMarkers = false;
            foreach (DQRQuestGoal goal in quest.Goals.Where(g => activeGoalIds.Contains(g.ID)))
            {
                if (goal.MapMarkers == null || goal.MapMarkers.Count == 0)
                {
                    continue;
                }

                Markers.AddRange(goal.MapMarkers);
                addedActiveMarkers = true;
            }
            if (!addedActiveMarkers && quest.CurrentGoal?.MapMarkers != null)
            {
                Markers.AddRange(quest.CurrentGoal.MapMarkers);
            }
            if (IsAreaQuest)
            {
                foreach (BTUIMapMarker marker in Markers.Where(m => m.type == EMapMarkerType.QuestAccept.GetStringValue()))
                {
                    marker.metadata ??= new
                    {
                        isAreaQuest = true,
                        questType = "AreaQuest"
                    };
                }
            }

        }
        private static HashSet<int> GetActiveGoalIdsForRead(DQRewardQ quest)
        {
            if (quest.Goals == null || quest.Goals.Count == 0)
            {
                return new HashSet<int>();
            }

            if (quest is AreaQuest areaQuest && !areaQuest.IsAreaActive)
            {
                return new HashSet<int>();
            }

            if (quest.IsInFieldQuest)
            {
                return quest.Goals
                    .Where(g => !g.IsAchieved && g.Type != DQRQuestGoal.GoalType.InteractFinish)
                    .Select(g => g.ID)
                    .ToHashSet();
            }

            DQRQuestGoal currentGoal = quest.CurrentGoal;
            if (currentGoal != null && currentGoal.Current < currentGoal.Target)
            {
                return new HashSet<int> { currentGoal.ID };
            }

            return new HashSet<int>();
        }
        public int ID
        {
            get;
            set;
        }
        public int CurrentStepId
        {
            get;
            set;
        }
        public List<int> ActiveStepIds
        {
            get;
            set;
        } = new();
        public string Name
        {
            get;
            set;
        }
        public string Description
        {
            get;
            set;
        }
        public List<BTUIQuestStep> Steps
        {
            get;
            set;
        }
        public string Category
        {
            get; set;
        }
        public bool IsLocked
        {
            get;
            set;
        }
        public string PlayerRequirementText
        {
            get;
            set;
        }
        public float ExpReward
        {
            get;
            set;
        }
        public long ExperienceReward
        {
            get;
            set;
        }
        public long MoneyReward
        {
            get;
            set;
        }
        public long RewardBP
        {
            get;
            set;
        }
        public long RewardRP
        {
            get;
            set;
        }
        public long RewardCLXP
        {
            get;
            set;
        }
        public int FinalRewardCount
        {
            get;
            set;
        }
        public int OptionalRewardCount
        {
            get;
            set;
        }
        public int NumOptionalRewardsChoice
        {
            get;
            set;
        }
        public int FinishType
        {
            get;
            set;
        }
        public bool IsComplete
        {
            get;
            set;
        }
        public int Position
        {
            get;
            set;
        }
        public int MinLevel
        {
            get;
            set;
        }
        public int MaxLevel
        {
            get;
            set;
        }
        public int RecommendedLevel
        {
            get;
            set;
        }
        public string CustomDesign
        {
            get;
            set;
        }
        public string Type
        {
            get;
            set;
        }
        public bool IsAreaQuest
        {
            get;
            set;
        }
        public bool IsFinished { get; set; }
        public bool PlayerHas { get; internal set; }
        public string Zone { get; internal set; }
        public ushort ZoneId { get; internal set; }

        public List<BTUIMapMarker> Markers
        {
            get;
            set;
        }
        public List<AppInventoryItem> FinalRewards
        {
            get;
            set;
        }
        public List<AppInventoryItem> OptionalRewards
        {
            get;
            set;
        }
    }
    public class BTUIQuestStep
    {
        public int ID
        {
            get;
            set;
        }
        public string Description
        {
            get;
            set;
        }
        public int Current
        {
            get;
            set;
        }
        public int Max
        {
            get;
            set;
        }
        public bool isComplete
        {
            get;
            set;
        }
        public bool isActive
        {
            get;
            set;
        }
        public List<TownInfluenceReward> TownInfluenceRewards
        {
            get;
            set;
        }
    }
}
