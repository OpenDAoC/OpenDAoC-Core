using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Bots;
using DOL.GS.Quests;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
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
        private const string PlayerAvailableQuestSnapshotCacheKey = "GET_QUESTS_AVAILABLE_SNAPSHOT";
        private static long _availableQuestCatalogVersion = 1;
        internal static readonly ConcurrentDictionary<QuestRewardListCacheKey, AppQuestRewardItemDto[]> QuestRewardDtoCache = new();

        private static float GetQuestOfferExperiencePercent(RewardQuestTemplate quest, int playerLevel, bool capQuestXpToPlayerLevel)
        {
            bool capRewardToPlayerLevel = capQuestXpToPlayerLevel
                || quest.IsInFieldQuest
                || playerLevel < quest.Level;

            // The native quest-offer packet serializes this value as a byte. Keep the BT
            // catalog on the same representation without changing the actual XP reward.
            return (byte)quest.ExperiencePercent(playerLevel, capRewardToPlayerLevel);
        }

        private readonly record struct AreaQuestPolygonKey(ushort ZoneId, int PolygonIndex);
        internal readonly record struct QuestRewardListCacheKey(long QuestCatalogVersion, long TemplateVersion, int QuestId, bool Optional, int RewardSignature);
        internal readonly record struct QuestMapMarkerSummary(int QuestId, ushort ZoneId, int X, int Y, int RecommendedLevel, bool IsAreaQuest);
        internal static long AvailableQuestCatalogVersion => Volatile.Read(ref _availableQuestCatalogVersion);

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
            List<PlayerRewardQuestProgress> rewardQuests = new List<PlayerRewardQuestProgress>(player.QuestList.Keys.Count);
            foreach (AbstractQuest quest in player.QuestList.Keys)
            {
                if (quest is PlayerRewardQuestProgress rewardQuest)
                {
                    rewardQuests.Add(rewardQuest);
                }
            }

            rewardQuests.Sort((left, right) => string.Compare(left?.Name, right?.Name, StringComparison.Ordinal));

            List<BTUIQuest> btQuests = new List<BTUIQuest>(rewardQuests.Count + 1);
            foreach (PlayerRewardQuestProgress dataQuest in rewardQuests)
            {
                if (dataQuest == null) continue;
                //if (dataQuest is MobTypeQuest) continue;

                if (dataQuest.Category == "ingameonly") continue;

                /*if (dataQuest.StartObject == null)
                {
                    dataQuest.StartObject = dataQuest.FindStartNPC();
                }*/
                //dataQuest.LoadTriggers(); dont do this, bad perf

                BTUIQuest btQuest = new BTUIQuest(dataQuest, player, refreshActiveGoals: false);
                if (btQuest.Markers == null)
                {
                    btQuest.Markers = new List<BTUIMapMarker>();
                }
                BTUIQuest.AddQuestGiverFinishMarkers(btQuest.Markers, dataQuest);
                btQuests.Add(btQuest);

            }
            // Removed fake quest as this is less applicable now since there are lots of sources that tell players about BT Tasks
            // if (true) 
            // {
            //     BTUIQuest mobTypeContainerQuest = new BTUIQuest()
            //     {
            //         ID = 9999990,
            //         Name = $"Mob Slaying Tasks",
            //         CustomDesign = $"mobslaying",
            //         Steps = new List<BTUIQuestStep>(),
            //         Markers = new List<BTUIMapMarker>()
            //     };
            //     btQuests.Add(mobTypeContainerQuest);
            // }

            List<int> questIdsToHide = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");
            if (questIdsToHide == null) questIdsToHide = new List<int>();
            List<BTUIQuest> btFinishedQuests = new List<BTUIQuest>();
            foreach (AbstractQuest quest in player.GetFinishedQuests())
            {
                if (quest is not PlayerRewardQuestProgress rewardQuest)
                {
                    continue;
                }

                bool shouldShow =
                    questIdsToHide.Contains(rewardQuest.ID) ||
                    INTRODUCTION_QUEST_IDs.Contains(rewardQuest.ID) ||
                    string.Equals(rewardQuest.Category, "Introduction", StringComparison.OrdinalIgnoreCase);
                if (!shouldShow)
                {
                    continue;
                }

                btFinishedQuests.Add(new BTUIQuest(rewardQuest, player, refreshActiveGoals: false));
            }

            foreach (var qq in btFinishedQuests)
            {
                qq.IsFinished = true;
                if (qq.Steps == null)
                    continue;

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
            QuestRewardDtoCache.Clear();
        }

        internal static IReadOnlyList<QuestMapMarkerSummary> GetAvailableQuestMarkerSummaries(eRealm realm, int playerLevel, bool capQuestXpToPlayerLevel = false)
        {
            long version = Volatile.Read(ref _availableQuestCatalogVersion);
            string cacheKey = $"AVAILABLE_QUEST_MARKERS_{version}_{(int)realm}_{playerLevel}_{capQuestXpToPlayerLevel}";
            return BTCache.GetOrUpdate(cacheKey, () => BuildAvailableQuestMarkerSummaries(realm, playerLevel, capQuestXpToPlayerLevel), AvailableQuestCacheSeconds);
        }

        internal static string GetChatLinkQuestName(BTPlayer player, int questId)
        {
            // Reuse the player's existing ID indexes; do not copy the journal
            // or construct steps/rewards/markers just to read a single name.
            var progress = player.FindRewardQuestProgress(questId, finished: false);
            if (progress != null && progress.Category != "ingameonly") return progress.Name;
            progress = player.FindRewardQuestProgress(questId, finished: true);
            if (progress != null)
            {
                var hiddenIds = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");
                if (hiddenIds?.Contains(questId) == true || INTRODUCTION_QUEST_IDs.Contains(questId) ||
                    string.Equals(progress.Category, "Introduction", StringComparison.OrdinalIgnoreCase)) return progress.Name;
            }
            // Quest Director journal rows are indexed by instance identity, not by
            // numeric ID, and their offers are not in the DataQuest catalog below.
            string directorName = GetChatLinkDirectorQuestName(player, questId);
            if (directorName != null) return directorName;
            // Build one ID index per existing catalog/version, not per share.
            long version = Volatile.Read(ref _availableQuestCatalogVersion);
            string key = $"CHAT_LINK_QUESTS_{version}_{(int)player.Realm}_{player.Level}";
            var byId = BTCache.GetOrUpdate(key, () =>
            {
                var index = new Dictionary<int, AvailableQuestCatalogEntry>();
                foreach (var entry in GetAvailableQuestCatalogEntries(player.Realm, player.Level, false)) index[entry.Quest.ID] = entry;
                return index;
            }, AvailableQuestCacheSeconds);
            if (byId.TryGetValue(questId, out var available) &&
                !IsDynamicTimedQuestExpired(available.QuestType, available.EndTime) &&
                DailyQuestRotationManager.IsActiveForRealm(available.Template, player.Realm)) return available.Quest.Name;
            return null;
        }

        private static string GetChatLinkDirectorQuestName(BTPlayer player, int questId)
        {
            foreach (AbstractQuest quest in player.QuestList.Keys)
            {
                if (quest is QuestDirectorJournalQuest directorQuest && directorQuest.ID == questId)
                    return directorQuest.Name;
            }
            foreach (QuestDirectorDefinition definition in QuestDirectorRegistry.Definitions)
            {
                if (QuestDirectorOfferService.GetClientQuestId(definition.Id) != questId) continue;
                return QuestDirectorRegistry.CanStart(definition.Id, player) ? definition.Name : null;
            }
            return null;
        }

        public static List<BTUIQuest> GetAvailableQuests(eRealm realm, int playerLevel, bool capQuestXpToPlayerLevel = false, BTPlayer player = null)
        {
            if (player != null)
            {
                return BuildAvailableQuestsFromCatalog(realm, playerLevel, capQuestXpToPlayerLevel, player, null, null);
            }

            IReadOnlyList<AvailableQuestCatalogEntry> catalogEntries = GetAvailableQuestCatalogEntries(realm, playerLevel, capQuestXpToPlayerLevel);
            List<BTUIQuest> availableQuests = new List<BTUIQuest>(catalogEntries.Count);
            foreach (AvailableQuestCatalogEntry entry in catalogEntries)
            {
                if (IsDynamicTimedQuestExpired(entry.QuestType, entry.EndTime))
                {
                    continue;
                }

                // No player to test against here, so only the realm-wide half of the rule applies.
                if (!DailyQuestRotationManager.IsActiveForRealm(entry.Template, realm))
                {
                    continue;
                }

                availableQuests.Add(entry.Quest);
            }

            return availableQuests;
        }

        internal static List<BTUIQuest> GetAvailableQuests(
            eRealm realm,
            int playerLevel,
            bool capQuestXpToPlayerLevel,
            BTPlayer player,
            HashSet<int> ownedQuestIds,
            HashSet<int> finishedQuestIds)
        {
            return GetPlayerAvailableQuestSnapshot(
                realm,
                playerLevel,
                capQuestXpToPlayerLevel,
                player,
                ownedQuestIds,
                finishedQuestIds).AvailableQuests;
        }

        private static IReadOnlyList<QuestMapMarkerSummary> BuildAvailableQuestMarkerSummaries(eRealm realm, int playerLevel, bool capQuestXpToPlayerLevel)
        {
            var markers = new List<QuestMapMarkerSummary>();
            HashSet<ushort> validRegionIds = GetValidRegionIds(realm);

            foreach (RewardQuestTemplate questTemplate in GameObject.DataQuestCache)
            {
                RewardQuestTemplate quest = questTemplate;
                int stage = 0;
                try
                {
                    if (quest is RealmWideTask) continue;
                    if (IsDynamicTimedQuestExpired(quest.Type, quest.EndTime))
                    {
                        continue;
                    }
                    if (!quest.IsAllowedForRealm(realm))
                    {
                        continue;
                    }

                    // Keep map markers in step with the available list: a daily that is not this
                    // window's pick should not be pinned on the map either.
                    if (!DailyQuestRotationManager.IsActiveForRealm(quest, realm))
                    {
                        continue;
                    }

                    stage = 1;
                    EnsureQuestGiversResolved(quest);

                    float expReward = GetQuestOfferExperiencePercent(quest, playerLevel, capQuestXpToPlayerLevel);
                    if (expReward <= 0 && !string.Equals(quest.RewardQuestType, "task", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    bool isAreaQuest = IsAreaQuest(quest);
                    int recommendedLevel = quest.DBDataQuest?.RecommendedLevel ?? 0;

                    stage = 3;
                    foreach (GameObject giver in quest.Givers)
                    {
                        if (giver == null)
                        {
                            log.Error($"Quest {quest.Name} has null giver?");
                            continue;
                        }

                        stage = 4;
                        if (giver.CurrentZone == null)
                        {
                            continue;
                        }

                        Zone zone = WorldMgr.GetZone(giver.CurrentZone.ID);
                        if (zone?.ZoneRegion == null || !validRegionIds.Contains(zone.ZoneRegion.ID))
                        {
                            continue;
                        }

                        markers.Add(new QuestMapMarkerSummary(
                            quest.ID,
                            giver.CurrentZone.ID,
                            giver.X - giver.CurrentZone.XOffset,
                            giver.Y - giver.CurrentZone.YOffset,
                            recommendedLevel,
                            isAreaQuest));
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Error during available quest marker loop: {ex.Message} - {quest.Name}, stage {stage}");
                }
            }

            return markers;
        }

        private static IReadOnlyList<AvailableQuestCatalogEntry> GetAvailableQuestCatalogEntries(
            eRealm realm,
            int playerLevel,
            bool capQuestXpToPlayerLevel,
            int? questQualificationLevel = null)
        {
            long version = Volatile.Read(ref _availableQuestCatalogVersion);
            int levelForQualification = questQualificationLevel ?? playerLevel;
            string cacheKey = $"AVAILABLE_QUESTS_CATALOG_ENTRIES_{version}_{(int)realm}_{playerLevel}_{levelForQualification}_{capQuestXpToPlayerLevel}";
            return BTCache.GetOrUpdate(
                cacheKey,
                () => BuildAvailableQuestCatalogEntries(realm, playerLevel, levelForQualification, capQuestXpToPlayerLevel),
                AvailableQuestCacheSeconds);
        }

        private static IReadOnlyList<AvailableQuestCatalogEntry> BuildAvailableQuestCatalogEntries(
            eRealm realm,
            int playerLevel,
            int questQualificationLevel,
            bool capQuestXpToPlayerLevel)
        {
            IEnumerable<RewardQuestTemplate> validQuests = GameObject.DataQuestCache;
            //validQuests = validQuests.Where(a => a.Name.Contains("Fallen Kin")).ToList();
            List<AvailableQuestCatalogEntry> availableQuests = new List<AvailableQuestCatalogEntry>();
            HashSet<ushort> validRegionIds = GetValidRegionIds(realm);

            foreach (var quest in validQuests)
            {
                int stage = 0;
                try
                { 
                    if (quest is RealmWideTask) continue;
                    if (questQualificationLevel < quest.Level || questQualificationLevel > quest.MaxLevel)
                        continue;

                    if (IsDynamicTimedQuestExpired(quest.Type, quest.EndTime))
                    {
                        continue;
                    }
                    if (!quest.IsAllowedForRealm(realm))
                    {
                        continue;
                    }
                    stage = 1;

                    EnsureQuestGiversResolved(quest);

                    BTUIQuest questTemplate = quest.GetOrBuildBTUIQuestTemplate();
                    float expReward = GetQuestOfferExperiencePercent(quest, playerLevel, capQuestXpToPlayerLevel);
                    // Currently we don't include rewardless quests, but tasks still need to surface.
                    if (expReward <= 0 && !string.Equals(questTemplate.Type, "task", StringComparison.OrdinalIgnoreCase)) continue;

                    bool isAreaQuest = IsAreaQuest(quest);
                    List<AvailableQuestMarker> markers = new List<AvailableQuestMarker>();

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
                        int markerX = giver.X - giver.CurrentZone.XOffset;
                        int markerY = giver.Y - giver.CurrentZone.YOffset;
                        Zone giverZone = WorldMgr.GetZone(giver.CurrentZone.ID);
                        if (giverZone?.ZoneRegion == null || !validRegionIds.Contains(giverZone.ZoneRegion.ID))
                        {
                            continue;
                        }

                        markers.Add(new AvailableQuestMarker(
                            giver.CurrentZone.ID,
                            markerX,
                            markerY,
                            new BTUIMapMarker()
                        {
                            id = $"quest_{quest.ID}",
                            name = $"{quest.Name}",
                            type = EMapMarkerType.QuestAccept.GetStringValue(),
                            objectId = giver.InternalID,
                            x = markerX,
                            y = markerY,
                            z = giver.Z,
                            zoneId = giver.CurrentZone.ID,
                            questId = quest.ID,
                            metadata = isAreaQuest ? BTUIQuest.AreaQuestMarkerMetadata : null
                        }));
                    }
                    stage = 6;

                    stage = 8;
                    stage = 10;
                    List<BTUIQuestStep> startSteps = BuildAvailableQuestStartSteps(quest, isAreaQuest, out bool skipQuest);
                    if (skipQuest)
                    {
                        continue;
                    }

                    stage = 11;
                    BTUIQuest availableQuest = questTemplate.CreateAvailableQuest(
                        expReward,
                        quest.EffectiveRewardXPForLevel(playerLevel, capQuestXpToPlayerLevel),
                        startSteps,
                        BuildMarkerList(markers));

                    Zone zone = quest.Zone;
                    if (zone?.ZoneRegion == null)
                    {
                        log.Error($"GetQuests No zone for {quest.Name}");
                        continue;
                    }
                    bool isQuestValid = validRegionIds.Contains(zone.ZoneRegion.ID);
                    if (!isQuestValid)
                    {

                        continue;
                    }
                    availableQuests.Add(new AvailableQuestCatalogEntry(availableQuest, markers.ToArray(), isAreaQuest, quest.Type, quest.EndTime, quest));
                }
                catch (Exception ex)
                {
                    log.Error($"Error during GetQuests loop: {ex.Message} - {quest.Name}, stage {stage}");
                }
            }
            return availableQuests;
        }

        private static List<BTUIQuest> BuildAvailableQuestsFromCatalog(
            eRealm realm,
            int playerLevel,
            bool capQuestXpToPlayerLevel,
            BTPlayer player,
            HashSet<int> ownedQuestIds,
            HashSet<int> finishedQuestIds)
        {
            IReadOnlyList<AvailableQuestCatalogEntry> catalogEntries = GetAvailableQuestCatalogEntries(
                realm,
                playerLevel,
                capQuestXpToPlayerLevel,
                RewardQuestBase.GetQuestQualificationLevel(player));
            List<BTUIQuest> availableQuests = new List<BTUIQuest>(catalogEntries.Count);

            foreach (AvailableQuestCatalogEntry entry in catalogEntries)
            {
                if (IsDynamicTimedQuestExpired(entry.QuestType, entry.EndTime))
                {
                    continue;
                }

                // A rotating daily is only listed on the day its category actually offers it, and only
                // to a player who has not already used that category up. Without this the launcher
                // advertises the whole pool, none of which can be picked up.
                if (!DailyQuestRotationManager.IsOfferable(entry.Template, player))
                {
                    continue;
                }

                if (ownedQuestIds != null && ownedQuestIds.Contains(entry.Quest.ID))
                {
                    continue;
                }

                // A daily rotation quest is meant to come round again, so having finished it once
                // never takes it off the list. How many times it may still be done this window is
                // the rotation gate's business, and it was asked above.
                if (finishedQuestIds != null
                    && finishedQuestIds.Contains(entry.Quest.ID)
                    && entry.Template is not { IsDailyRotationQuest: true })
                {
                    continue;
                }

                // The shared catalog only knows realm/level/world data. Match the same
                // per-player qualification used by NPC indicators and quest interaction.
                // Area quests are started by field triggers rather than NPC offers.
                if (!entry.IsAreaQuest && !CanOfferQuestToPlayer(entry.Template, player))
                {
                    continue;
                }

                availableQuests.Add(entry.Quest);
            }

            // Quest Director definitions deliberately do not live in DataQuestCache: their
            // runtime and persistence are Director-owned. Project eligible definitions into
            // the launcher catalog here so BTMap can advertise them before acceptance.
            foreach (QuestDirectorDefinition definition in QuestDirectorRegistry.Definitions)
            {
                int questId = QuestDirectorOfferService.GetClientQuestId(definition.Id);
                if (ownedQuestIds != null && ownedQuestIds.Contains(questId)) continue;
                if (finishedQuestIds != null && finishedQuestIds.Contains(questId)) continue;
                BTUIQuest directorQuest = QuestDirectorOfferService.BuildAvailableCatalogQuest(
                    player, definition, capQuestXpToPlayerLevel);
                if (directorQuest != null) availableQuests.Add(directorQuest);
            }

            return availableQuests;
        }

        private static bool CanOfferQuestToPlayer(RewardQuestTemplate quest, BTPlayer player)
        {
            if (quest == null || player == null || quest.Givers == null)
            {
                return false;
            }

            foreach (GameObject giver in quest.Givers)
            {
                if (giver == null)
                {
                    continue;
                }

                if (giver is GameNPC npc && npc.HasQuestTemplateTarget(quest))
                {
                    continue;
                }

                if (quest.CheckQuestQualification(giver, player))
                {
                    return true;
                }
            }

            return false;
        }

        private static AvailableQuestResponseSnapshot GetPlayerAvailableQuestSnapshot(
            eRealm realm,
            int playerLevel,
            bool capQuestXpToPlayerLevel,
            BTPlayer player,
            HashSet<int> ownedQuestIds,
            HashSet<int> finishedQuestIds)
        {
            long questStateVersion = player.QuestStateVersion;
            long explorationStateVersion = player.ExplorationStateVersion;
            long catalogVersion = Volatile.Read(ref _availableQuestCatalogVersion);
            int effectivePlayerLevel = player.LevelToUse;
            EBolsterType bolsterType = player.BolsterType;
            bool cacheSnapshot = player is not BotPlayer;
            AvailableQuestResponseSnapshot cachedSnapshot = cacheSnapshot
                ? player.TempProperties.GetProperty<AvailableQuestResponseSnapshot>(PlayerAvailableQuestSnapshotCacheKey)
                : null;
            if (cachedSnapshot != null
                && cachedSnapshot.QuestStateVersion == questStateVersion
                && cachedSnapshot.ExplorationStateVersion == explorationStateVersion
                && cachedSnapshot.AvailableQuestCatalogVersion == catalogVersion
                && cachedSnapshot.Realm == realm
                && cachedSnapshot.PlayerLevel == playerLevel
                && cachedSnapshot.EffectivePlayerLevel == effectivePlayerLevel
                && cachedSnapshot.BolsterType == bolsterType
                && cachedSnapshot.CapQuestXpToPlayerLevel == capQuestXpToPlayerLevel)
            {
                return cachedSnapshot;
            }

            List<BTUIQuest> availableQuests = BuildAvailableQuestsFromCatalog(
                realm,
                playerLevel,
                capQuestXpToPlayerLevel,
                player,
                ownedQuestIds,
                finishedQuestIds);

            AvailableQuestResponseSnapshot snapshot = new(
                questStateVersion,
                explorationStateVersion,
                catalogVersion,
                realm,
                playerLevel,
                effectivePlayerLevel,
                bolsterType,
                capQuestXpToPlayerLevel,
                availableQuests);

            if (cacheSnapshot
                && snapshot.QuestStateVersion == player.QuestStateVersion
                && snapshot.ExplorationStateVersion == player.ExplorationStateVersion)
            {
                player.TempProperties.SetProperty(PlayerAvailableQuestSnapshotCacheKey, snapshot);
            }

            return snapshot;
        }

        /// <summary>
        /// Releases per-player launcher snapshots when a bot leaves the world. These snapshots are
        /// intentionally retained while a player is active, but must not survive a bot lifecycle.
        /// </summary>
        internal static void ClearPlayerQuestSnapshots(BTPlayer player)
        {
            if (player == null)
                return;

            player.TempProperties.RemoveProperty(PlayerQuestSnapshotCacheKey);
            player.TempProperties.RemoveProperty(PlayerAvailableQuestSnapshotCacheKey);
        }

        /// <summary>
        /// Gets the quest ids needed to filter a catalog without constructing the full launcher
        /// journal. Bots already keep a compact projected journal, so retaining a second full
        /// BTUIQuest graph in TempProperties is unnecessary.
        /// </summary>
        internal static void GetPlayerQuestIds(
            BTPlayer player,
            out HashSet<int> ownedQuestIds,
            out HashSet<int> finishedQuestIds)
        {
            ownedQuestIds = new HashSet<int>();
            finishedQuestIds = new HashSet<int>();
            List<int> questIdsToHide = player.TempProperties.GetProperty<List<int>>("QUEST_IDS_TO_HIDE");

            foreach (AbstractQuest quest in player.QuestList.Keys)
            {
                if (quest is PlayerRewardQuestProgress rewardQuest && rewardQuest.Category != "ingameonly")
                    ownedQuestIds.Add(rewardQuest.ID);
            }

            foreach (AbstractQuest quest in player.GetFinishedQuests())
            {
                if (quest is not PlayerRewardQuestProgress rewardQuest)
                    continue;

                finishedQuestIds.Add(rewardQuest.ID);
                if (questIdsToHide?.Contains(rewardQuest.ID) == true
                    || INTRODUCTION_QUEST_IDs.Contains(rewardQuest.ID)
                    || string.Equals(rewardQuest.Category, "Introduction", StringComparison.OrdinalIgnoreCase))
                {
                    ownedQuestIds.Add(rewardQuest.ID);
                }
            }
        }

        private static bool IsDynamicTimedQuestExpired(EQuestType questType, DateTime endTime)
        {
            return questType == EQuestType.DynamicTimed &&
                endTime.Year > 1 &&
                DateTime.UtcNow.AddMinutes(2) > endTime;
        }

        private static List<BTUIMapMarker> BuildMarkerList(List<AvailableQuestMarker> markers)
        {
            if (markers == null || markers.Count == 0)
            {
                return BTUIQuest.EmptyMarkers;
            }

            List<BTUIMapMarker> markerList = new List<BTUIMapMarker>(markers.Count);
            foreach (AvailableQuestMarker marker in markers)
            {
                markerList.Add(marker.Marker);
            }

            return markerList;
        }

        private static List<BTUIQuestStep> BuildAvailableQuestStartSteps(RewardQuestBase quest, bool isAreaQuest, out bool skipQuest)
        {
            skipQuest = false;
            if (quest.Givers.Count > 0)
            {
                string desc = $"Talk to {quest.Givers[0]?.Name} to start the quest";

                if (isAreaQuest)
                {
                    if (quest.Goals.Count > 0)
                    {
                        desc = quest.Goals[0].Description;
                    }
                    else
                    {
                        desc = "Enter the immediate area to start the quest.";
                    }
                }

                if (!isAreaQuest && quest.Givers[0] is GameNPC npc && npc.CurrentZone != null)
                {
                    string location = QuestDirectorNavigationService.DescribeDestination(
                        npc, npc.CurrentRegionID, npc.X, npc.Y, npc.Z, includeZoneWithArea: false);
                    desc = $"Talk to {npc.Name} in {location} to start the quest";
                }

                return new List<BTUIQuestStep>(1)
                {
                    new BTUIQuestStep()
                    {
                        Current = 0,
                        Max = 1,
                        Description = desc,
                        isComplete = false,
                        ID = 9999
                    }
                };
            }

            if (quest is TaskmasterQuest)
            {
                skipQuest = true;
                return BTUIQuest.EmptySteps;
            }

            string str = "str";
            if (quest.StartCriteria != null)
            {
                foreach (var kvp in quest.StartCriteria)
                {
                    str += $"{kvp.Key} {kvp.Value} ";
                }
            }
            log.Error($"{quest.Name} does not have a giver set. {quest.StartCriteria?.Count ?? 0} startcriteria {str}");
            return BTUIQuest.EmptySteps;
        }

        private static bool IsAreaQuestMarkerVisible(
            BTPlayer player,
            ushort zoneId,
            int zoneX,
            int zoneY,
            Dictionary<AreaQuestPolygonKey, bool> visibilityCache)
        {
            if (player == null)
            {
                return true;
            }

            int polygonIndex = GetExplorationPolygons.FindPolygonIndex(zoneId, zoneX, zoneY);
            if (polygonIndex < 0)
            {
                return false;
            }

            var cacheKey = new AreaQuestPolygonKey(zoneId, polygonIndex);
            if (visibilityCache != null && visibilityCache.TryGetValue(cacheKey, out bool visible))
            {
                return visible;
            }

            visible = ExplorationProgressService.HasAnyExplored(
                player,
                GetExplorationPolygons.GetHostileMobExaminedKeysForPolygon(zoneId, polygonIndex));
            visibilityCache?.Add(cacheKey, visible);
            return visible;
        }

        private static HashSet<ushort> GetValidRegionIds(eRealm realm)
        {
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

            HashSet<ushort> validRegionIds = new HashSet<ushort>();
            foreach (NPCArea_ZonePoint zonePoint in NPCArea_ZonePoint.AllZonePoints)
            {
                if (zonePoint.CurrentRegionID != (int)startRegion || zonePoint.jumpToNPCs == null)
                {
                    continue;
                }

                foreach (GameNPC jumpNpc in zonePoint.jumpToNPCs)
                {
                    validRegionIds.Add(jumpNpc.CurrentRegionID);
                }
            }

            validRegionIds.Add((ushort)startRegion);
            return validRegionIds;
        }

        internal static bool IsAreaQuest(RewardQuestBase quest)
        {
            return quest is AreaQuest || string.Equals(quest?.DBDataQuest?.ClassType, typeof(AreaQuest).FullName, StringComparison.Ordinal);
        }

        private static void EnsureQuestGiversResolved(RewardQuestBase quest)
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

            string[] ids = internalId.Split(',', StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawId in ids)
            {
                string id = rawId.Trim();
                if (id.Length == 0)
                {
                    continue;
                }

                GameNPC npc = WorldMgr.GetNPCByInternalID(id);
                if (npc == null)
                {
                    continue;
                }

                if (!quest.Givers.Contains(npc))
                {
                    quest.Givers.Add(npc);
                }
                if (!npc.RewardQuestTemplates.Contains(quest.Template))
                {
                    npc.AddRewardQuestTemplate(quest.Template);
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

            // A caller that sends the version it last read (autobots poll every 10 s) gets "unchanged"
            // while the quest state is the same, as a real player's cached snapshot is reused. Building,
            // serializing and re-reading the full journal with every marker for thousands of bots was
            // most of the server's allocation in a production gc-verbose trace. Time Trial progress is
            // not part of the quest state version, so a trial journal is always sent in full.
            bool inTrial = TimeTrialService.Instance.TryGetJournalProgress(player, out TimeTrialJournalProgress trial);
            bool versioned = c.Request.Headers.ContainsKey(QuestVersionHeader);
            if (versioned && !inTrial && long.TryParse(c.Request.Headers[QuestVersionHeader], out long knownVersion)
                && knownVersion == player.QuestStateVersion)
            {
                await c.Response.WriteAsJsonAsync(new GetQuestsResponse { success = true, unchanged = true, questStateVersion = knownVersion });
                return;
            }

            QuestResponseSnapshot snapshot = GetPlayerQuestSnapshot(player);
            List<BTUIQuest> btQuests = snapshot.PlayerQuests;
            if (inTrial)
            {
                btQuests = new List<BTUIQuest>(snapshot.PlayerQuests.Count + 1)
                {
                    CreateTimeTrialQuest(player, trial)
                };
                btQuests.AddRange(snapshot.PlayerQuests);
            }
            //quest level 18-20
            //player level 21


            await c.Response.WriteAsJsonAsync(new GetQuestsResponse
            {
                success = true,
                quests = btQuests,
                questStateVersion = versioned && !inTrial ? snapshot.QuestStateVersion : null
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

        internal static QuestResponseSnapshot GetPlayerQuestSnapshot(BTPlayer player)
        {
            long questStateVersion = player.QuestStateVersion;
            bool cacheSnapshot = player is not BotPlayer;
            QuestResponseSnapshot cachedSnapshot = cacheSnapshot
                ? player.TempProperties.GetProperty<QuestResponseSnapshot>(PlayerQuestSnapshotCacheKey)
                : null;
            if (cachedSnapshot?.QuestStateVersion == questStateVersion)
            {
                return cachedSnapshot;
            }

            List<BTUIQuest> playerQuests = GetPlayerQuests(player);
            HashSet<int> ownedQuestIds = new HashSet<int>();
            foreach (BTUIQuest quest in playerQuests)
            {
                ownedQuestIds.Add(quest.ID);
            }

            HashSet<int> finishedQuestIds = new HashSet<int>();
            foreach (AbstractQuest quest in player.GetFinishedQuests())
            {
                if (quest is PlayerRewardQuestProgress rewardQuest)
                {
                    finishedQuestIds.Add(rewardQuest.ID);
                }
            }

            QuestResponseSnapshot snapshot = new(questStateVersion, playerQuests, ownedQuestIds, finishedQuestIds);
            if (cacheSnapshot && snapshot.QuestStateVersion == player.QuestStateVersion)
            {
                player.TempProperties.SetProperty(PlayerQuestSnapshotCacheKey, snapshot);
            }

            return snapshot;
        }

        private static BTUIQuest CreateTimeTrialQuest(BTPlayer player, TimeTrialJournalProgress trial)
        {
            bool clear = trial.ObjectiveType == "kill_all_mobs";
            bool waves = trial.ObjectiveType == "wave_survival";
            int current = waves ? trial.WavesCompleted : trial.KilledMobs;
            int target = waves ? trial.WaveCount : clear ? trial.TotalMobs : 0;
            string progress = TimeTrialService.DescribeJournalProgress(trial.ObjectiveType,
                trial.KilledMobs, trial.TotalMobs, trial.WavesCompleted, trial.WaveCount);
            return new BTUIQuest
            {
                ID = TimeTrialService.JournalQuestId,
                Name = $"Time Trial: {trial.DisplayName}",
                Description = TimeTrialService.DescribeForJournal(trial.ObjectiveType),
                Category = "Time Trial",
                Type = "timetrial",
                IsTimeTrial = true,
                Position = int.MinValue,
                CurrentStepId = 1,
                ActiveStepIds = new List<int> { 1 },
                PlayerHas = true,
                Zone = player.CurrentZone?.Description,
                ZoneId = player.CurrentZone?.ZoneSkinID,
                Markers = new List<BTUIMapMarker>(),
                Steps = new List<BTUIQuestStep>
                {
                    new() { ID = 1, Description = progress, Current = current, Max = target,
                        isActive = true, isComplete = false }
                }
            };
        }
        internal sealed class QuestResponseSnapshot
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

        private sealed class AvailableQuestCatalogEntry
        {
            public AvailableQuestCatalogEntry(BTUIQuest quest, AvailableQuestMarker[] markers, bool isAreaQuest, EQuestType questType, DateTime endTime, RewardQuestTemplate template)
            {
                Quest = quest;
                Markers = markers ?? Array.Empty<AvailableQuestMarker>();
                IsAreaQuest = isAreaQuest;
                QuestType = questType;
                EndTime = endTime;
                Template = template;
            }

            public BTUIQuest Quest { get; }

            /// <summary>
            /// The world template this entry was built from. Kept so per-player filtering can ask
            /// questions the cached catalogue cannot answer on its own, such as whether a rotating
            /// daily is currently on offer to this particular player.
            /// </summary>
            public RewardQuestTemplate Template { get; }
            public AvailableQuestMarker[] Markers { get; }
            public bool IsAreaQuest { get; }
            public EQuestType QuestType { get; }
            public DateTime EndTime { get; }
        }

        private sealed class AvailableQuestMarker
        {
            public AvailableQuestMarker(ushort zoneId, int x, int y, BTUIMapMarker marker)
            {
                ZoneId = zoneId;
                X = x;
                Y = y;
                Marker = marker;
            }

            public ushort ZoneId { get; }
            public int X { get; }
            public int Y { get; }
            public BTUIMapMarker Marker { get; }
        }

        private sealed class AvailableQuestResponseSnapshot
        {
            public AvailableQuestResponseSnapshot(
                long questStateVersion,
                long explorationStateVersion,
                long availableQuestCatalogVersion,
                eRealm realm,
                int playerLevel,
                int effectivePlayerLevel,
                EBolsterType bolsterType,
                bool capQuestXpToPlayerLevel,
                List<BTUIQuest> availableQuests)
            {
                QuestStateVersion = questStateVersion;
                ExplorationStateVersion = explorationStateVersion;
                AvailableQuestCatalogVersion = availableQuestCatalogVersion;
                Realm = realm;
                PlayerLevel = playerLevel;
                EffectivePlayerLevel = effectivePlayerLevel;
                BolsterType = bolsterType;
                CapQuestXpToPlayerLevel = capQuestXpToPlayerLevel;
                AvailableQuests = availableQuests;
            }

            public long QuestStateVersion { get; }
            public long ExplorationStateVersion { get; }
            public long AvailableQuestCatalogVersion { get; }
            public eRealm Realm { get; }
            public int PlayerLevel { get; }
            public int EffectivePlayerLevel { get; }
            public EBolsterType BolsterType { get; }
            public bool CapQuestXpToPlayerLevel { get; }
            public List<BTUIQuest> AvailableQuests { get; }
        }

        /// <summary>Request header with the quest state version the caller last read.</summary>
        internal const string QuestVersionHeader = "BT-Quest-Version";

        /// <summary>Request header with the <see cref="CatalogStateToken"/> the caller last read.</summary>
        internal const string CatalogVersionHeader = "BT-Catalog-Version";

        /// <summary>
        /// Everything a player's available-quest catalog is keyed on. Read it before building the catalog.
        /// It follows the quests held and finished (<see cref="BTPlayer.QuestSetVersion"/>), not their
        /// progress: a questing bot's progress moved before nearly every one-minute poll, so the "unchanged"
        /// reply was almost never sent and each poll rebuilt, sent and parsed the whole catalog (about 100 KB).
        /// </summary>
        internal static string CatalogStateToken(BTPlayer player, bool capQuestXpToPlayerLevel) =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{player.QuestSetVersion}.{player.ExplorationStateVersion}.{AvailableQuestCatalogVersion}.{(int) player.Realm}.{player.Level}.{player.LevelToUse}.{(int) player.BolsterType}.{(capQuestXpToPlayerLevel ? 1 : 0)}");

        private sealed class GetQuestsResponse
        {
            public bool success { get; set; }
            public List<BTUIQuest> quests { get; set; }
            // Only for callers that send QuestVersionHeader; the launcher's response is unchanged.
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
            public bool unchanged { get; set; }
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public long? questStateVersion { get; set; }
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

    internal sealed class AreaQuestMarkerMetadata
    {
        public bool isAreaQuest { get; set; } = true;
        public string questType { get; set; } = "AreaQuest";
    }

    public class BTUIQuest
    {
        internal static readonly AreaQuestMarkerMetadata AreaQuestMarkerMetadata = new();
        internal static readonly List<int> EmptyActiveStepIds = new(0);
        internal static readonly List<BTUIQuestStep> EmptySteps = new(0);
        internal static readonly List<BTUIMapMarker> EmptyMarkers = new(0);

        public BTUIQuest()
        {

        }

        internal static BTUIQuest CreateCatalogTemplate(RewardQuestBase quest)
        {
            DBRewardQuest dbQuest = quest.DBDataQuest;
            bool isAreaQuest = GetQuests.IsAreaQuest(quest);

            return new BTUIQuest
            {
                ID = quest.ID,
                Name = quest.Name,
                Description = quest.QuestLogDescription,
                Steps = EmptySteps,
                CurrentStepId = -1,
                ActiveStepIds = EmptyActiveStepIds,
                IsLocked = false,
                ExpReward = 0,
                ExperienceReward = 0,
                MoneyReward = quest.RewardMoney,
                RewardBP = dbQuest?.RewardBP ?? 0,
                RewardRP = dbQuest?.RewardRP ?? 0,
                RewardCLXP = dbQuest?.RewardCLXP ?? 0,
                FinalRewardCount = quest.FinalRewards?.Count ?? 0,
                OptionalRewardCount = quest.OptionalRewards?.Count ?? 0,
                NumOptionalRewardsChoice = quest.NumOptionalRewardsChoice,
                FinishType = quest.FinishType,
                IsComplete = false,
                Position = quest.Position,
                MinLevel = quest.Level,
                MaxLevel = quest.MaxLevel,
                RecommendedLevel = dbQuest?.RecommendedLevel ?? 0,
                CustomDesign = quest.CustomDesign,
                Type = quest.RewardQuestType,
                IsAreaQuest = isAreaQuest,
                PlayerHas = false,
                Zone = quest.Zone?.Description,
                ZoneId = quest.Zone?.ID,
                Category = quest.Zone?.Description ?? quest.Category ?? "Blackthorn",
                Markers = EmptyMarkers,
                FinalRewards = GetCachedQuestRewardItems(quest, optional: false),
                OptionalRewards = GetCachedQuestRewardItems(quest, optional: true)
            };
        }

        internal BTUIQuest CreateAvailableQuest(float expReward, long experienceReward, List<BTUIQuestStep> steps, List<BTUIMapMarker> markers)
        {
            return new BTUIQuest
            {
                ID = ID,
                Name = Name,
                Description = Description,
                Steps = steps ?? EmptySteps,
                CurrentStepId = steps != null && steps.Count > 0 ? steps[0].ID : -1,
                ActiveStepIds = EmptyActiveStepIds,
                IsLocked = false,
                ExpReward = expReward,
                ExperienceReward = experienceReward,
                MoneyReward = MoneyReward,
                RewardBP = RewardBP,
                RewardRP = RewardRP,
                RewardCLXP = RewardCLXP,
                FinalRewardCount = FinalRewardCount,
                OptionalRewardCount = OptionalRewardCount,
                NumOptionalRewardsChoice = NumOptionalRewardsChoice,
                FinishType = FinishType,
                IsComplete = false,
                Position = Position,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                RecommendedLevel = RecommendedLevel,
                CustomDesign = CustomDesign,
                Type = Type,
                IsAreaQuest = IsAreaQuest,
                IsFinished = false,
                PlayerHas = false,
                Zone = Zone,
                ZoneId = ZoneId,
                Category = Zone ?? Category ?? "Blackthorn",
                Markers = markers ?? EmptyMarkers,
                FinalRewards = FinalRewards,
                OptionalRewards = OptionalRewards
            };
        }

        internal BTUIQuest CopyWithAvailableMarkers(List<BTUIMapMarker> markers)
        {
            return new BTUIQuest
            {
                ID = ID,
                Name = Name,
                Description = Description,
                Steps = Steps ?? EmptySteps,
                CurrentStepId = CurrentStepId,
                ActiveStepIds = ActiveStepIds ?? EmptyActiveStepIds,
                IsLocked = IsLocked,
                ExpReward = ExpReward,
                ExperienceReward = ExperienceReward,
                MoneyReward = MoneyReward,
                RewardBP = RewardBP,
                RewardRP = RewardRP,
                RewardCLXP = RewardCLXP,
                FinalRewardCount = FinalRewardCount,
                OptionalRewardCount = OptionalRewardCount,
                NumOptionalRewardsChoice = NumOptionalRewardsChoice,
                FinishType = FinishType,
                IsComplete = IsComplete,
                Position = Position,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                RecommendedLevel = RecommendedLevel,
                CustomDesign = CustomDesign,
                Type = Type,
                IsAreaQuest = IsAreaQuest,
                IsFinished = IsFinished,
                PlayerHas = PlayerHas,
                Zone = Zone,
                ZoneId = ZoneId,
                Category = Category,
                Storyline = Storyline,
                Markers = markers ?? EmptyMarkers,
                FinalRewards = FinalRewards,
                OptionalRewards = OptionalRewards
            };
        }

        public BTUIQuest(PlayerRewardQuestProgress quest, GamePlayer player, bool refreshActiveGoals = true) {
            if (refreshActiveGoals)
            {
                quest.RefreshActiveGoals();
            }

            HashSet<int> activeGoalIds = GetActiveGoalIdsForRead(quest);
            bool isQuestDirector = quest is QuestDirectorJournalQuest;
            ID = quest.ID;
            Name = quest.Name;
            Description = quest.QuestLogDescription;
            Steps = new List<BTUIQuestStep>();
            CurrentStepId = quest.CurrentGoal == null ? -1 :  quest.CurrentGoal.ID;
            ActiveStepIds = new List<int>(activeGoalIds.Count);
            foreach (int activeGoalId in activeGoalIds)
            {
                ActiveStepIds.Add(activeGoalId);
            }
            IsLocked = quest.IsLocked; 
            ExpReward = quest.ExperiencePercent(player);
            ExperienceReward = quest.EffectiveRewardXP(player);
            MoneyReward = quest.RewardMoney;
            RewardBP = quest.DBDataQuest.RewardBP;
            RewardRP = quest.DBDataQuest.RewardRP;
            RewardCLXP = quest.DBDataQuest.RewardCLXP;
            FinalRewardCount = quest.FinalRewards.Count;
            // Quest Director owns the completion transaction, but BTMap must still be able to
            // present the completed state and submit the player's reward choice. The API route
            // delegates that submission back to the Director instead of calling legacy TryFinish.
            OptionalRewardCount = quest.OptionalRewards.Count;
            NumOptionalRewardsChoice = quest.NumOptionalRewardsChoice;
            FinishType = isQuestDirector ? (int)eQuestFinishType.Button : quest.FinishType;
            IsComplete = quest.CheckGoalsCompleted();
            Position = quest.Position;
            MinLevel = quest.Level;
            MaxLevel = quest.MaxLevel;
            RecommendedLevel = quest.DBDataQuest.RecommendedLevel;
            CustomDesign = quest.CustomDesign; 
            Type = quest.RewardQuestType;
            IsAreaQuest = GetQuests.IsAreaQuest(quest);

            Zone = quest.Zone?.Description;
            ZoneId = quest.Zone?.ID;
            Category = quest.Category;
            Storyline = (quest as global::Blackthorn.GS.QuestDirector.QuestDirectorJournalQuest)?.Storyline;

            FinalRewards = GetCachedQuestRewardItems(quest, optional: false);
            OptionalRewards = GetCachedQuestRewardItems(quest, optional: true);

            foreach (var goal in quest.Goals)
            {
                string btuiDescription = goal.BTUIStepDescription;

                var step = new BTUIQuestStep()
                {
                    ID = goal.ID,
                    Description = btuiDescription ?? goal.Description ?? goal.BaseDescription ?? "",
                    Current = goal.Current,
                    Max = goal.Target,
                    isComplete = goal.Type == DQRQuestGoal.GoalType.InteractFinish ? true : quest.IsGoalSatisfied(goal),
                    isActive = activeGoalIds.Contains(goal.ID),
                    GoalGroup = goal.GoalGroup
                };
                step.TownInfluenceRewards = new List<TownInfluenceReward>();
                if (goal.Triggers != null)
                {
                    foreach (Trigger trigger in goal.Triggers)
                    {
                        if (trigger?.TriggerResults == null)
                        {
                            continue;
                        }

                        foreach (TriggerResult result in trigger.TriggerResults)
                        {
                            if (result.ResultType != ETriggerResult.GiveInfluence)
                            {
                                continue;
                            }

                            step.TownInfluenceRewards.Add(new TownInfluenceReward()
                            {
                                Name = result.DBTriggerResult.Data,
                                Value = int.Parse(result.DBTriggerResult.Data2)
                            });
                        }
                    }
                }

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
            Markers = BuildQuestMarkers(quest, IsAreaQuest, activeGoalIds);
        }

        /// <summary>
        /// Builds the marker set the launcher renders for an owned quest: the quest's own markers plus the
        /// map markers of every currently active goal. Shared by the quest fetch and the realtime quest
        /// progress push so advancing a step yields the same markers over either path.
        /// </summary>
        internal static List<BTUIMapMarker> BuildQuestMarkers(PlayerRewardQuestProgress quest)
        {
            List<BTUIMapMarker> markers = BuildQuestMarkers(quest, GetQuests.IsAreaQuest(quest), GetActiveGoalIdsForRead(quest));
            AddQuestGiverFinishMarkers(markers, quest);
            return markers;
        }

        /// <summary>
        /// Appends the quest's configured turn-in markers, falling back to its givers. Owned quests carry these on top of their goal
        /// markers; the quest fetch and the realtime progress push must both include them so either path
        /// yields the same marker set.
        /// </summary>
        internal static void AddQuestGiverFinishMarkers(List<BTUIMapMarker> target, PlayerRewardQuestProgress quest)
        {
            if (target == null) return;

            // A quest may end at somebody other than its giver. Resolve the configured finishers
            // from the world index so launcher navigation and headless players get the real turn-in.
            bool addedFinisher = false;
            if (quest.FinisherInternalIDs != null)
                foreach (string internalId in quest.FinisherInternalIDs)
                    addedFinisher |= AddFinishMarker(NpcMgr.GetNPCByInternalID(internalId));
            if (addedFinisher || quest.Givers == null) return;

            foreach (GameObject giver in quest.Givers)
                AddFinishMarker(giver);

            bool AddFinishMarker(GameObject giver)
            {
                if (giver?.CurrentZone == null)
                    return false;

                target.Add(new BTUIMapMarker()
                {
                    id = $"quest_{quest.ID}_finish",
                    name = $"{giver.Name}",
                    type = EMapMarkerType.QuestFinish.GetStringValue(),
                    objectId = giver.InternalID,
                    x = giver.X - (giver.CurrentZone.XOffset),
                    y = giver.Y - (giver.CurrentZone.YOffset),
                    z = giver.Z,
                    zoneId = giver.CurrentZone.ID,
                    questId = quest.ID,
                });
                return true;
            }
        }

        private static List<BTUIMapMarker> BuildQuestMarkers(PlayerRewardQuestProgress quest, bool isAreaQuest, ICollection<int> activeGoalIds)
        {
            List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
            RewardQuestTemplate template = quest.QuestTemplate;
            if (template == null)
            {
                return markers;
            }

            AddMarkersForRead(markers, template.MarkersForRead, isAreaQuest);
            bool addedActiveMarkers = false;
            if (template.Goals != null)
            {
                foreach (DQRQuestGoal goal in template.Goals)
                {
                    if (!activeGoalIds.Contains(goal.ID))
                    {
                        continue;
                    }

                    if (goal.MapMarkers == null || goal.MapMarkers.Count == 0)
                    {
                        continue;
                    }

                    AddMarkersForRead(markers, goal.MapMarkers, isAreaQuest);
                    addedActiveMarkers = true;
                }
            }

            if (!addedActiveMarkers && quest.CurrentGoal != null)
            {
                DQRQuestGoal templateGoal = template.GetGoalById(quest.CurrentGoal.ID);
                if (templateGoal?.MapMarkers != null)
                {
                    AddMarkersForRead(markers, templateGoal.MapMarkers, isAreaQuest);
                }
            }

            return markers;
        }

        private static void AddMarkersForRead(List<BTUIMapMarker> target, IEnumerable<BTUIMapMarker> source, bool isAreaQuest)
        {
            if (source == null)
            {
                return;
            }

            foreach (BTUIMapMarker marker in source)
            {
                target.Add(GetMarkerForRead(marker, isAreaQuest));
            }
        }

        private static BTUIMapMarker GetMarkerForRead(BTUIMapMarker marker, bool isAreaQuest)
        {
            if (marker == null)
            {
                return null;
            }

            if (!isAreaQuest ||
                marker.metadata != null ||
                marker.type != EMapMarkerType.QuestAccept.GetStringValue())
            {
                return marker;
            }

            return marker.CloneWithMetadata(AreaQuestMarkerMetadata);
        }

        private static IReadOnlyList<AppQuestRewardItemDto> GetCachedQuestRewardItems(RewardQuestBase quest, bool optional)
        {
            List<DbItemTemplate> source = optional ? quest.OptionalRewards : quest.FinalRewards;
            if (source == null || source.Count == 0)
            {
                return Array.Empty<AppQuestRewardItemDto>();
            }

            long catalogVersion = GetQuests.AvailableQuestCatalogVersion;
            long templateVersion = AppInventoryItemDtoCache.TemplateVersion;
            var cacheKey = new GetQuests.QuestRewardListCacheKey(catalogVersion, templateVersion, quest.ID, optional, GetRewardSignature(source));
            return GetQuests.QuestRewardDtoCache.GetOrAdd(cacheKey, _ => BuildQuestRewardItems(source));
        }

        private static int GetRewardSignature(List<DbItemTemplate> source)
        {
            unchecked
            {
                int hash = 17;
                foreach (DbItemTemplate template in source)
                {
                    hash = (hash * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(template?.Id_nb ?? string.Empty);
                }

                return hash;
            }
        }

        private static AppQuestRewardItemDto[] BuildQuestRewardItems(List<DbItemTemplate> source)
        {
            var rewards = new List<AppQuestRewardItemDto>(source.Count);
            foreach (DbItemTemplate template in source)
            {
                AppQuestRewardItemDto reward = AppInventoryItemDtoCache.CreateQuestRewardItem(template);
                if (reward != null)
                {
                    rewards.Add(reward);
                }
            }

            return rewards.Count == 0 ? Array.Empty<AppQuestRewardItemDto>() : rewards.ToArray();
        }

        private static HashSet<int> GetActiveGoalIdsForRead(PlayerRewardQuestProgress quest)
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
                HashSet<int> activeGoalIds = new HashSet<int>();
                foreach (DQRQuestGoal goal in quest.Goals)
                {
                    if (goal.Type != DQRQuestGoal.GoalType.InteractFinish && !quest.IsGoalSatisfied(goal))
                    {
                        activeGoalIds.Add(goal.ID);
                    }
                }

                return activeGoalIds;
            }

            DQRQuestGoal currentGoal = quest.CurrentGoal;
            if (currentGoal == null || quest.IsGoalSatisfied(currentGoal))
            {
                return new HashSet<int>();
            }

            HashSet<int> currentGoalIds = new HashSet<int> { currentGoal.ID };

            // Alternative goals run alongside the current one so the player can progress either path.
            if (currentGoal.GoalGroup > 0)
            {
                foreach (DQRQuestGoal goal in quest.Goals)
                {
                    if (goal.GoalGroup == currentGoal.GoalGroup && !quest.IsGoalSatisfied(goal))
                    {
                        currentGoalIds.Add(goal.ID);
                    }
                }
            }

            return currentGoalIds;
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
        public bool IsTimeTrial { get; set; }
        /// <summary>Quest Director chain name; BTMap labels the quest with it.</summary>
        public string Storyline { get; set; }
        public bool IsAreaQuest
        {
            get;
            set;
        }
        public bool IsFinished { get; set; }
        public bool PlayerHas { get; internal set; }
        public string Zone { get; internal set; }
        public ushort? ZoneId { get; internal set; }

        public List<BTUIMapMarker> Markers
        {
            get;
            set;
        }
        public IReadOnlyList<AppQuestRewardItemDto> FinalRewards
        {
            get;
            set;
        }
        public IReadOnlyList<AppQuestRewardItemDto> OptionalRewards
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
        /// <summary>
        /// Alternative goal group. 0 = individually required. Steps sharing a non-zero group are
        /// alternatives - completing any one of them satisfies all of them.
        /// </summary>
        public int GoalGroup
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
