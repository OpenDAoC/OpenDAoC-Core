using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.GS.Services;
using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestFinalizationConfig
    {
        public string FinishText { get; set; } = "Quest complete!";
        public double XpMultiplier { get; set; } = 1.0;
        public double MoneyMultiplier { get; set; } = 1.0;
        public double XpStepMultiplier { get; set; } = 1; // For levels >= 5
        public Func<string, string, string, string, int, Task<QuestInfo>> QuestInfoProvider { get; set; }
        public Func<string, string, string, string, object, Task<QuestInfo>> CustomQuestInfoProvider { get; set; }
        public object CustomQuestInfoData { get; set; }
        public Func<GameNPC, List<GameNPC>, List<DbItemTemplate>, List<DbItemTemplate>> RewardProvider { get; set; }
        public Action<int, object> PostQuestSaveAction { get; set; }
        public string TownInfluenceAmount { get; set; } = null; // null means use default logic
        public int QuestLevel { get; set; } = 0; // 0 means use FirstStepTarget.Level
        public string QuestInfoTargetName { get; set; } = null; // null means use FirstStepTarget.Name
    }

    public abstract class QuestGenBase
    {
        protected static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static bool ENABLE_DEBUG = false;

        // Global tracking of used mob names across all quest generation
        private static readonly HashSet<string> s_globalUsedMobNames = new HashSet<string>();
        private static readonly object s_usedMobNamesLock = new object();

        // Static collections for shared data
        protected static List<DbZone> allDbZones = null;
        protected static List<DbRegion> allDbRegions = null;
        protected static List<DbZonePoint> allZonePoints = null;
        protected static Dictionary<int, List<DbMob>> regionIdXGivers = new Dictionary<int, List<DbMob>>();

        // Instance properties
        public Region Region = null;
        public int MaxRange = 1000;
        public byte MinLevel = 1;
        public byte MaxLevel = 50;
        public LevelRange LevelRange = null;
        public List<DBRewardQuestStep> AllDbSteps = null;
        public GameNPC FirstStepTarget = null;
        public GameNPC QuestGiver { get; set; }

        // Constants
        protected const int maxQuestsPerRange = 4;
        protected static readonly HttpClient _httpClient = new HttpClient();
        
        // OpenAI Configuration
        private static readonly string OPENAI_API_URL = "https://api.openai.com/v1/chat/completions";

        public QuestGenBase(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps)
        {
            this.LevelRange = levelRange;
            this.AllDbSteps = allDbSteps;
        }

        #region Global Mob Tracking Methods

        /// <summary>
        /// Initialize the global used mob names tracking with existing quest data
        /// </summary>
        public static void InitializeGlobalUsedMobs()
        {
            lock (s_usedMobNamesLock)
            {
                s_globalUsedMobNames.Clear();
                var quests = GameObject.DataQuestCache.ToList();
                foreach (var quest in quests)
                {
                    if (quest.Type == EQuestType.DynamicTimed && quest.EndTime.Year > 1 && DateTime.UtcNow.AddMinutes(2) > quest.EndTime)
                    {
                        continue;
                    }
                    if (quest.Goals != null)
                    {
                        foreach (var step in quest.Goals)
                        {
                            var killTriggers = step.Triggers.Where(a => a.PlayerAction == EPlayerAction.KillMob).ToList();
                            foreach (var trigger in step.Triggers)
                            {
                                if (trigger.PlayerAction != EPlayerAction.KillMob) continue;
                                if (trigger.DBTrigger?.Target == null) continue;
                                s_globalUsedMobNames.Add(trigger.DBTrigger.Target);
                            }
                        }
                    }
                } 
                
                log.Info($"Initialized global used mobs tracking with {s_globalUsedMobNames.Count} mobs");
            }
        }

        public static bool IsMobNameUsed(string mobName)
        {
            lock (s_usedMobNamesLock)
            {
                return s_globalUsedMobNames.Contains(mobName);
            }
        }

        public static void AddUsedMobName(string mobName)
        {
            lock (s_usedMobNamesLock)
            {
                s_globalUsedMobNames.Add(mobName);
                Debug($"Added mob to global used list: {mobName}");
            }
        }

        public static void ClearGlobalUsedMobs()
        {
            lock (s_usedMobNamesLock)
            {
                s_globalUsedMobNames.Clear();
                Debug($"Cleared global used mobs tracking");
            }
        }

        public static int GetGlobalUsedMobCount()
        {
            lock (s_usedMobNamesLock)
            {
                return s_globalUsedMobNames.Count;
            }
        }

        public static List<string> GetGlobalUsedMobNames()
        {
            lock (s_usedMobNamesLock)
            {
                return new List<string>(s_globalUsedMobNames);
            }
        }

        public static bool RemoveUsedMobName(string mobName)
        {
            lock (s_usedMobNamesLock)
            {
                bool removed = s_globalUsedMobNames.Remove(mobName);
                if (removed)
                {
                    Debug($"Removed mob from global used list: {mobName}");
                }
                return removed;
            }
        }

        #endregion

        #region Utility Methods

        public static void Debug(string msg)
        {
            if (ENABLE_DEBUG)
            {
                log.Info(msg);
            }
        }

        public static void Error(string msg)
        {
            if (ENABLE_DEBUG)
            { 
                log.Error($"QuestGen Error:");
                log.Error($"ERROR: QuestGen Error: {msg}");
            }
        }

        public static DbZone GetZone(int regionId, int x, int y)
        {
            if (allDbZones == null)
            {
                allDbZones = GameServer.Database.SelectAllObjects<DbZone>().ToList();
                allDbRegions = GameServer.Database.SelectAllObjects<DbRegion>().ToList();
            }
            int zoneX = (int)(Math.Floor((double)x / 8192));
            int zoneY = (int)(Math.Floor((double)y / 8192));

            foreach (var zone in allDbZones)
            {
                if (zone.RegionID != regionId) continue;
                bool satX = zoneX >= zone.OffsetX && zoneX < zone.OffsetX + zone.Width;
                bool satY = zoneY >= zone.OffsetY && zoneY < zone.OffsetY + zone.Height;
                if (satX && satY)
                {
                    return zone;
                }
            }
            return null;
        }

        public static bool RangesOverlap(int x1, int y1, int x2, int y2)
        {
            return x1 <= y2 && x2 <= y1;
        }

        /// <summary>
        /// Check if a quest can be started by the given NPC based on the StartObject JSON criteria
        /// </summary>
        /// <param name="quest">The quest to check</param>
        /// <param name="npc">The NPC to check against</param>
        /// <returns>True if the NPC matches ALL of the quest's start criteria</returns>
        public static bool DoesQuestMatchNPC(DBRewardQuest quest, DbMob npc)
        {
            //this might be really slow if we're deserializing a lot
            var startCriteria = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(Newtonsoft.Json.JsonConvert.SerializeObject(quest.StartObject));
            return BTUtils.DoesNPCMatchStartCriteria(startCriteria, npc.Name, npc.ObjectId, npc.GetType().FullName, npc.Region, quest.ID.ToString());
        }

        public static bool IsQuestStepOk(GameNPC npc)
        {
            List<Type> ignoreList = new List<Type>()
            {
                typeof(GameGuard),
                typeof(GameTrainingDummy),
                typeof(ExplorationAreaControllerNPC),
                typeof(ExploratonAreaControllerNPC),
                typeof(TeleportPoint),
                typeof(GameTrainingDummy),
                typeof(DPSDummy),
                typeof(HealDummy),
                typeof(HitbackDummy),
                typeof(ZonePointTarget),
                typeof(NPCArea_ZonePoint)
            };
            if (ignoreList.Exists(a => a.FullName == npc.ClassType)) return false;
            if (npc.Name.StartsWith("ambient")) return false;
            if (npc.Name.Contains("horse")) return false;
            if (string.IsNullOrEmpty(npc.InternalID)) return false;

            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.PEACE)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;

            return true;
        }

        public static bool IsQuestGiverOk(GameNPC npc)
        {
            if (npc == null || IsKeepQuestGiver(npc) || IsDailyQuestGiver(npc) || IsTimedSpawn(npc)) return false;

            List<Type> ignoreList = new List<Type>()
            {
                typeof(GameGuard),
                typeof(GameHastener),
                typeof(GameTrainingDummy),
                typeof(ExplorationAreaControllerNPC),
                typeof(ExploratonAreaControllerNPC),
                typeof(TeleportPoint),
                typeof(RoamingScoutNPC)
            };
            if (npc.Brain != null && npc.Brain is ControlledMobBrain) return false;


            if (ignoreList.Exists(a => a.FullName == npc.ClassType)) return false;
            if (npc.Name.StartsWith("ambient")) return false;
            if (npc.Name.Contains("horse")) return false;
            if (string.IsNullOrEmpty(npc.InternalID)) return false;

            if (npc.Name == "Viking Dreng") return false;
            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;

            return true;
        }

        /// <summary>
        /// NPCs that hide themselves part of the time (NightSpawn, DaySpawn, other HideableNpc mobs).
        /// A generated quest bound to one stays on the map while the NPC is gone, e.g. a task handed
        /// to the night-only roane Resa in Lough Derg had no giver in daytime. Their flags only show
        /// CANTTARGET while hidden, so the flag checks miss them when a task is generated at night.
        /// </summary>
        public static bool IsTimedSpawn(GameNPC npc) => npc is HideableNpc;

        /// <summary>
        /// NPCs marked with the Daily Quest guild are reserved for the daily quest system.
        /// They must not receive generated non-daily quests.
        /// </summary>
        public static bool IsDailyQuestGiver(GameNPC npc) =>
            npc != null && string.Equals(npc.GuildName, "Daily Quest", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Keep staff must not offer generated quests, even when their keep has no registered area.
        /// </summary>
        public static bool IsKeepQuestGiver(GameNPC npc)
        {
            if (npc == null) return false;
            if (npc is GameKeepGuard || npc is RelicTempleLord) return true;

            // Some production supply masters are plain GameNPCs (e.g. Dun Scathaig's Warden).
            if (string.Equals(npc.GuildName, "Supply Master", StringComparison.OrdinalIgnoreCase)) return true;

            // GameSupplyMaster is loaded from server scripts, so it cannot be referenced directly.
            for (Type type = npc.GetType(); type != null; type = type.BaseType)
            {
                if (type.FullName == "DOL.GS.GameSupplyMaster") return true;
            }

            return IsInsideKeep(npc);
        }

        public static bool IsInsideKeep(GameNPC npc)
        {
            var areas = npc?.CurrentAreas;
            if (areas == null) return false;
            foreach (IArea area in areas)
            {
                if (area is KeepArea) return true;
            }
            return false;
        }

        #endregion

        #region Quest Giver Finding Methods

        public static GameNPC FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<GameNPC> potentialGivers, List<DBRewardQuest> allDbQuests)
        {
            GameNPC questGiver = null;
            /*
            Point3D killTargetPoint = new Point3D(killTarget.X, killTarget.Y, killTarget.Z);
            potentialGivers.Shuffle();
            questGiver = potentialGivers.FirstOrDefault(a => new Point3D(a.X, a.Y, a.Z).GetDistanceTo(killTargetPoint) < maxDistance &&
                    allDbQuests.Where(q => DoesQuestMatchNPC(q, a) && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
                    potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5);

            */
            return questGiver;
        }

        public static GameNPC FindDungeonQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<DBRewardQuest> allDbQuests)
        {
            GameNPC questGiver = null;
            /*
            foreach (var zonepoint in allZonePoints.Where(a => a.TargetRegion == killTarget.CurrentRegionID))
            {
                DbZone zonePointZone = GetZone(zonepoint.SourceRegion, zonepoint.SourceX, zonepoint.SourceY);
                if (zonePointZone == null)
                {
                    Debug($"Cant find zone for {zonepoint.Id} {allDbZones.Count} allDbZones");
                    continue;
                }
                List<GameNPC> potentialGivers = null;
                if (!regionIdXGivers.ContainsKey(zonepoint.SourceRegion))
                {
                    potentialGivers = GameServer.Database.SelectObjects<DbMob>(DB.Column("Region").IsEqualTo(zonepoint.SourceRegion).And(DB.Column("Realm").IsGreaterThan(0))).Where(a => IsQuestGiverOk(a)).ToList();
                    regionIdXGivers.Add(zonepoint.SourceRegion, potentialGivers);
                }
                else
                {
                    potentialGivers = regionIdXGivers[zonepoint.SourceRegion];
                }
                potentialGivers.Shuffle();
                Debug($"has {potentialGivers.Count} potentialGivers");

                questGiver = potentialGivers.Where(a => IsQuestGiverOk(a) && new Point3D(zonepoint.SourceX, zonepoint.SourceY, zonepoint.SourceZ).GetDistanceTo(new Point3D(a.X, a.Y, a.Z)) < maxDistance &&
         allDbQuests.Where(q => DoesQuestMatchNPC(q, a) && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
         potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5).FirstOrDefault();

                if (questGiver != null)
                {
                    Debug($"Found questgiver at maxDisntance {maxDistance}");
                    return questGiver;
                }
            }*/
            return questGiver;
        }

        #endregion

        #region Quest Saving and Rewards

        public static int SaveQuestIntoDB(DBRewardQuest dbQuest, List<DBRewardQuestStep> questSteps, List<DbItemTemplate> optionalItems)
        {
            string uuid = string.IsNullOrWhiteSpace(dbQuest.UUID)
                ? System.Guid.NewGuid().ToString("N")
                : dbQuest.UUID.Trim();
            dbQuest.UUID = uuid;
            string sql = "insert into rewardquest (Name, StartObject, Summary, StoryText, AcceptText, MaxCount, MinLevel, MaxLevel, RewardMoney, RewardXP, Realm, FinishType, Type, StartTime, Metadata, UUID, NumberOfOptionalRewards, Creator, FinishInternalIDs, ClassType, Category, CustomDesign) values (";
            sql += $"'{GameServer.Database.Escape(dbQuest.Name)}', '{GameServer.Database.Escape(dbQuest.StartObject.ToString())}', '{GameServer.Database.Escape(dbQuest.Summary)}', '{GameServer.Database.Escape(dbQuest.StoryText)}',  '{GameServer.Database.Escape(dbQuest.AcceptText)}',";
            sql += $" {dbQuest.MaxCount}, {dbQuest.MinLevel}, {dbQuest.MaxLevel}, {dbQuest.RewardMoney}, {dbQuest.RewardXP}, {dbQuest.Realm}, {dbQuest.FinishType}, {(int)EQuestType.DynamicTimed}, now(), '{GameServer.Database.Escape(System.Text.Json.JsonSerializer.Serialize(dbQuest.Metadata))}', '{uuid}', {dbQuest.NumberOfOptionalRewards}, '{GameServer.Database.Escape(dbQuest.Creator)}', '{dbQuest.FinishInternalIDs}', '{dbQuest.ClassType}', '{dbQuest.Category}', '{dbQuest.CustomDesign}'";
            sql += ");";
            Debug(sql);
            GameServer.Database.ExecuteNonQuery(sql);
            DBRewardQuest questInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
            if (questInDb == null) return 0;
            int insertedQuestId = questInDb.ID;
            dbQuest.ID = insertedQuestId;

            foreach (var dbstep in questSteps)
            {
                dbstep.QuestID = insertedQuestId;
                dbstep.DataQuestCode = uuid;
                string stepSql = "insert into rewardqueststep (QuestID, DataQuestCode, Description, StepType, RepeatNo, XOffset, YOffset, ZoneID) values (";
                stepSql += $"{dbstep.QuestID}, '{GameServer.Database.Escape(dbstep.DataQuestCode)}', '{GameServer.Database.Escape(dbstep.Description)}', {dbstep.StepType}, {dbstep.RepeatNo}, {dbstep.XOffset}, {dbstep.YOffset}, {dbstep.ZoneID}";
                stepSql += ");";
                Debug(stepSql);
                GameServer.Database.ExecuteNonQuery(stepSql);
            }

            // Add the optional rewards to the DBRewardQuestReward table
            foreach (var item in optionalItems)
            {
                var reward = new DBRewardQuestReward
                {
                    QuestID = insertedQuestId,
                    DataQuestCode = uuid,
                    ItemTemplateID = item.Id_nb,
                    IsOptional = true
                };
                GameServer.Database.AddObject(reward);
            }

            return questInDb.ID;
        }

        public static List<DbItemTemplate> GetQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            return GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients, RealmUtil.GetRealmForRegionId(killTarget.CurrentRegionID));
        }

        public static List<DbItemTemplate> GetQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients, int rewardLevel)
        {
            return GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients, RealmUtil.GetRealmForRegionId(killTarget.CurrentRegionID), rewardLevel);
        }

        public static List<DbItemTemplate> GetQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients, eRealm realm)
        {
            return GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients, realm, killTarget.Level);
        }

        private static List<DbItemTemplate> GetQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients, eRealm realm, int rewardLevel)
        {
            if (realm == eRealm.None)
            {
                log.Error($"GetQuestRewards, realm None - {killTarget.Name} in {killTarget.CurrentRegionID}");
                return new List<DbItemTemplate>();
            }
            var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(killTarget.LootListID.ToLower());
            var lootItems = new List<DbItemTemplate>();
            if (lootList != null && lootList.Values.Count > 0)
            {
                AddQuestRewardLootItems(lootList.Values, lootItems, rewardLevel);
            }
            List<string> lootListsAdded = new List<string>()
            {
                killTarget.LootListID.ToLower()
            };
            int tries = 0;
            foreach (GameNPC npc in killTarget.GetNPCsInRadius(60000))
            {
                if (Math.Abs(npc.Level) - killTarget.Level >= 5) continue;

                if (lootListsAdded.Contains(npc.LootListID.ToLower())) continue;
                var otherNpcLootlist = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID.ToLower());
                if (otherNpcLootlist != null && otherNpcLootlist.Values != null)
                {
                    AddQuestRewardLootItems(otherNpcLootlist.Values, lootItems, rewardLevel);
                    lootListsAdded.Add(npc.LootListID.ToLower());
                  //  if (lootItems.Count > 10) break;
                }
            }
            lootItems.Shuffle();
            List<DbItemTemplate> addedItems = new List<DbItemTemplate>();
            foreach (var item in lootItems)
            {
                if (item.Realm != (int)realm) continue;
                if (addedItems.Exists(b => b.Id_nb == item.Id_nb)) continue;
                if (GlobalConstants.IsArmor(item.Object_Type))
                {
                    int currentArmorCount = 0;
                    foreach (DbItemTemplate addedItem in addedItems)
                    {
                        if (GlobalConstants.IsArmor(addedItem.Object_Type))
                        {
                            currentArmorCount++;
                        }
                    }

                    if (currentArmorCount < 2)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (GlobalConstants.IsWeapon(item.Object_Type))
                {

                    int currentWeaponCount = 0;
                    foreach (DbItemTemplate addedItem in addedItems)
                    {
                        if (GlobalConstants.IsWeapon(addedItem.Object_Type))
                        {
                            currentWeaponCount++;
                        }
                    }

                    if (currentWeaponCount < 2)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (item.Object_Type == (int)eObjectType.Magical)
                {
                    int currentJewelryCount = 0;
                    foreach (DbItemTemplate addedItem in addedItems)
                    {
                        if (addedItem.Object_Type == (int)eObjectType.Magical)
                        {
                            currentJewelryCount++;
                        }
                    }

                    if (currentJewelryCount < 2)
                    {
                        addedItems.Add(item);
                    }
                }
            }
            if (killTarget.Level >= 35)
            {
                if (Util.Chance(20))
                {
                    alchemyIngredients.Shuffle();
                    if (alchemyIngredients.Count > 0)
                    {
                        addedItems.Add(alchemyIngredients[0]);
                    }
                }
            }
            addedItems.Sort((left, right) => left.Object_Type.CompareTo(right.Object_Type));
            return addedItems;
        }

        private static void AddQuestRewardLootItems(IEnumerable<DbLootTemplate> lootTemplates, List<DbItemTemplate> lootItems, int targetLevel)
        {
            foreach (DbLootTemplate lootTemplate in lootTemplates)
            {
                DbItemTemplate item = StartDbCache.GetItemTemplate(lootTemplate.ItemTemplateID);
                if (item != null && IsQuestRewardLevelEligible(item.Level, targetLevel))
                {
                    lootItems.Add(item);
                }
            }
        }

        public static bool IsQuestRewardLevelEligible(int itemLevel, int rewardLevel)
        {
            return Math.Abs(itemLevel - rewardLevel) <= 3;
        }

        private static List<DbItemTemplate> GetRealmSafeQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients, eRealm realm, List<DbItemTemplate> candidateRewards)
        {
            if (realm == eRealm.None)
            {
                return candidateRewards ?? new List<DbItemTemplate>();
            }

            List<DbItemTemplate> realmRewards = new();
            if (candidateRewards != null)
            {
                int realmId = (int)realm;
                foreach (DbItemTemplate item in candidateRewards)
                {
                    if (item != null && (item.Realm == 0 || item.Realm == realmId))
                    {
                        realmRewards.Add(item);
                    }
                }
            }

            return realmRewards.Count > 0
                ? realmRewards
                : GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients, realm);
        }

        public static async Task<QuestInfo> GetQuestInfo(string startnpc, string zone, string race, string target, int count, GameNPC firstStepTarget)
        {
            try
            {
                return await GenerateQuestInfo(startnpc, zone, race, target, count, "kill", firstStepTarget);
            }
            catch (Exception ex)
            {
                log.Error($"Something went wrong generating quest info for {startnpc} -> {target}");
                return null;
            }
        }

        public static async Task<QuestInfo> GenerateQuestInfo(string startnpc, string zone, string race, string target, int count, string questType, GameNPC firstStepTarget, int maxStoryChars = 240)
        {
            string apiKey = OpenAiRuntimeSettings.ApiKey;
            if (string.IsNullOrEmpty(apiKey) || apiKey == "fallback")
            {
                Debug("OpenAI API key not configured, using fallback generation");
                return await GenerateFallbackQuestInfo(startnpc, zone, race, target, count, questType);
            }

            if (!OpenAiRuntimeSettings.QuestNarrativesEnabled)
            {
                Debug("OpenAI quest narratives disabled, using fallback generation");
                return await GenerateFallbackQuestInfo(startnpc, zone, race, target, count, questType);
            }

            try
            {
                string prompt = BuildPrompt(startnpc, zone, race, target, count, questType, firstStepTarget, maxStoryChars);
                if (!Directory.Exists($"questdump"))
                {
                    Directory.CreateDirectory("questdump");
                }
                string filekey = $"{target}_{startnpc}";
                File.WriteAllText($"questdump/prompt_{filekey}.txt", prompt);
                return await CallOpenAIAPI(prompt, apiKey, filekey);
            }
            catch (Exception ex)
            {
                log.Error($"Error calling OpenAI API: {ex.Message}");
                return await GenerateFallbackQuestInfo(startnpc, zone, race, target, count, questType);
            }
        }

        /// <summary>
        /// One stage of a multi-step quest arc, as handed to the narrative model.
        /// </summary>
        public sealed class QuestArcObjective
        {
            public string TargetName { get; set; }
            public int Count { get; set; }
            public bool IsNamed { get; set; }
            public string ZoneName { get; set; }
        }

        /// <summary>
        /// A generated multi-step arc: one title, one framing story, and one description per stage.
        /// <see cref="StepDescriptions"/> is aligned by index with the objectives that were passed in,
        /// and may be short or empty when the model misbehaves; callers must supply their own fallback.
        /// </summary>
        public sealed class QuestArcInfo
        {
            public string name { get; set; }
            public string story { get; set; }
            public List<string> steps { get; set; } = new List<string>();
        }

        /// <summary>
        /// Generates a title, framing story, and per-stage objective text for a chained quest.
        /// Returns null when narratives are disabled or the call fails, so the caller falls back
        /// to its own deterministic text rather than shipping half an arc.
        /// </summary>
        public static async Task<QuestArcInfo> GenerateQuestArcInfo(
            string startnpc,
            string zone,
            string race,
            IReadOnlyList<QuestArcObjective> objectives,
            int maxStoryChars = 400)
        {
            if (objectives == null || objectives.Count == 0)
            {
                return null;
            }

            string apiKey = OpenAiRuntimeSettings.ApiKey;
            if (string.IsNullOrEmpty(apiKey) || !OpenAiRuntimeSettings.QuestNarrativesEnabled)
            {
                Debug("OpenAI quest narratives unavailable, skipping arc generation");
                return null;
            }

            try
            {
                string prompt = BuildArcPrompt(startnpc, zone, race, objectives, maxStoryChars);
                if (!Directory.Exists("questdump"))
                {
                    Directory.CreateDirectory("questdump");
                }

                string filekey = $"arc_{objectives[0].TargetName}_{startnpc}";
                File.WriteAllText($"questdump/prompt_{SanitizeFileKey(filekey)}.txt", prompt);

                string raw = await CallOpenAIRaw(
                    prompt,
                    apiKey,
                    SanitizeFileKey(filekey),
                    systemPrompt: "You roleplay as quest givers in Dark Age of Camelot, a low-fantasy Arthurian/Norse/Celtic MMORPG. The 'story' field is always spoken dialogue in first person ('I', 'we', 'my') addressed to the adventurer as 'you' - never third-person narration, and never state your own name. You write multi-stage quests where each stage follows from the last. Return ONLY valid JSON. No markdown, no code blocks.",
                    maxTokens: 700);

                return ParseArcResponse(raw, objectives.Count);
            }
            catch (Exception ex)
            {
                log.Warn($"Quest arc generation failed for {startnpc}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Parses an arc response. Pure and public so the tolerated response shapes are testable.
        /// Returns null when the payload is unusable, which makes the caller fall back.
        /// </summary>
        public static QuestArcInfo ParseArcResponse(string raw, int expectedStepCount)
        {
            string jsonContent = ExtractJsonFromMarkdown(raw);

            try
            {
                dynamic parsed = Newtonsoft.Json.JsonConvert.DeserializeObject(jsonContent);
                if (parsed == null)
                {
                    return null;
                }

                var arc = new QuestArcInfo
                {
                    name = parsed.name?.ToString(),
                    story = parsed.story?.ToString()
                };

                if (parsed.steps != null)
                {
                    foreach (var step in parsed.steps)
                    {
                        // Accept both a bare string and { "description": "..." }.
                        string text = step?.Type == Newtonsoft.Json.Linq.JTokenType.String
                            ? step.ToString()
                            : step?.description?.ToString();

                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            arc.steps.Add(text.Trim());
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(arc.name) || string.IsNullOrWhiteSpace(arc.story))
                {
                    return null;
                }

                if (arc.steps.Count != expectedStepCount)
                {
                    // Title and story are still usable; the caller fills stage text deterministically.
                    Debug($"Quest arc returned {arc.steps.Count} step descriptions, expected {expectedStepCount}");
                }

                return arc;
            }
            catch (Exception ex)
            {
                Debug($"Failed to parse quest arc JSON: {ex.Message}");
                return null;
            }
        }

        private static string SanitizeFileKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "quest";
            }

            var sb = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }

            return sb.ToString();
        }

        private static string BuildArcPrompt(
            string startnpc,
            string zone,
            string race,
            IReadOnlyList<QuestArcObjective> objectives,
            int maxStoryChars)
        {
            string[] arcShapes =
            {
                "the giver underestimates the problem at first, and each stage reveals it runs deeper",
                "the giver is settling a debt or a grudge, and each stage gets closer to the one responsible",
                "the giver is protecting someone specific, and each stage buys that person more time",
                "the giver lost someone to this threat, and each stage walks back the path they took",
                "the giver needs the road or the field usable again, and each stage clears one obstacle",
                "the giver is acting without permission from their betters, and each stage raises the risk"
            };
            string arcShape = arcShapes[Util.Random(0, arcShapes.Length - 1)];

            var prompt = new StringBuilder();
            prompt.AppendLine($"Write a {objectives.Count}-stage MMORPG quest for Dark Age of Camelot.");
            prompt.AppendLine("Return ONLY compact JSON in exactly this shape:");
            prompt.AppendLine("{\"name\":\"...\",\"story\":\"...\",\"steps\":[\"stage 1 text\",\"stage 2 text\"]}");
            prompt.AppendLine($"The steps array MUST contain exactly {objectives.Count} strings, in order.");
            prompt.AppendLine($"Hard limits: name <= 30 chars, story <= {Math.Max(60, maxStoryChars)} chars, each step <= 120 chars.");
            prompt.AppendLine();
            prompt.AppendLine($"Arc shape to follow: {arcShape}.");
            prompt.AppendLine();
            prompt.AppendLine("Context (target names must be kept exactly as written; do NOT write the speaker's own name):");
            prompt.AppendLine($"- You are speaking AS: '{startnpc}'");
            prompt.AppendLine($"- You are standing in: '{zone}'");
            if (!string.IsNullOrEmpty(race) && race != "Unknown")
            {
                prompt.AppendLine($"- Your race: '{race}'");
            }

            prompt.AppendLine();
            prompt.AppendLine("Stages, in order. Each stage's text must describe ONLY that stage's objective:");
            for (int i = 0; i < objectives.Count; i++)
            {
                QuestArcObjective objective = objectives[i];
                string where = string.IsNullOrWhiteSpace(objective.ZoneName) ? "" : $" in '{objective.ZoneName}'";

                if (objective.IsNamed)
                {
                    prompt.AppendLine($"- Stage {i + 1}: slay the single named enemy '{objective.TargetName}'{where}");
                }
                else
                {
                    prompt.AppendLine($"- Stage {i + 1}: kill {Math.Max(1, objective.Count)} of '{objective.TargetName}'{where}");
                }
            }

            prompt.AppendLine();
            prompt.AppendLine("Stage text rules:");
            prompt.AppendLine("- Each stage must state its own target and exact count so a player knows what to do.");
            prompt.AppendLine("- Stage text is an instruction, not narration. Second person imperative.");
            prompt.AppendLine("- Later stages should read as a consequence of the earlier ones, not a repeat.");
            prompt.AppendLine("- The 'story' field is what the giver says when offering the whole quest, before any stage.");
            prompt.AppendLine();
            prompt.AppendLine(BuildWritingRules());
            Debug($"arc prompt: {prompt}");
            return prompt.ToString();
        }

        private static string BuildPrompt(string startnpc, string zone, string race, string target, int count, string questType, GameNPC targetNPC, int maxStoryChars)
        {
            var prompt = new StringBuilder();

            string[] emotionalAngles =
            {
                "a personal loss and grief that needs closure",
                "a plea to protect innocent lives and families",
                "a chance for honor, fame, and battlefield glory",
                "a desperate last hope before disaster",
                "a revenge-driven motive against a hated threat",
                "a duty-bound mission to restore order and safety"
            };
            string emotionalAngle = emotionalAngles[Util.Random(0, emotionalAngles.Length - 1)];

            prompt.AppendLine("Create immersive MMORPG quest text for Dark Age of Camelot.");
            prompt.AppendLine("Return ONLY compact JSON: {\"name\":\"...\",\"story\":\"...\"}");
            prompt.AppendLine($"Hard limits: name <= 30 chars, story <= {Math.Max(60, maxStoryChars)} chars.");
            prompt.AppendLine("Use natural in-world language (no modern slang, no memes).");
            prompt.AppendLine("Emotion to emphasize:");
            prompt.AppendLine($"- {emotionalAngle}");
            prompt.AppendLine();
            prompt.AppendLine("Context (target names must be kept exactly as written; do NOT write the speaker's own name):");
            prompt.AppendLine($"- You are speaking AS: '{startnpc}'");
            prompt.AppendLine($"- You are standing in: '{zone}'");
            if (!string.IsNullOrEmpty(race) && race != "Unknown")
            {
                prompt.AppendLine($"- Your race: '{race}'");
            }

            switch (questType.ToLowerInvariant())
            {
                case "kill":
                    if (targetNPC != null && targetNPC.IsNamed)
                    {
                        prompt.AppendLine($"- Objective: Slay named boss '{target}'");
                    }
                    else
                    {
                        prompt.AppendLine($"- Objective: Kill '{target}' x{Math.Max(1, count)}");
                    }
                    if (targetNPC?.CurrentZone != null)
                    {
                        prompt.AppendLine($"- Target zone: '{targetNPC.CurrentZone.Description}'");
                    }
                    break;
                case "collect":
                    prompt.AppendLine($"- Objective: Collect '{target}' x{Math.Max(1, count)} from enemies");
                    break;
                case "explore":
                    prompt.AppendLine($"- Objective: Explore area '{target}'");
                    break;
                case "deliver":
                    prompt.AppendLine($"- Objective: Deliver or hand in '{target}'");
                    break;
                case "craft":
                    prompt.AppendLine($"- Objective: Craft '{target}' x{Math.Max(1, count)}");
                    break;
                case "infiltrate":
                    prompt.AppendLine($"- Objective: Infiltrate '{target}'");
                    break;
                default:
                    prompt.AppendLine($"- Objective: '{target}'");
                    break;
            }

            prompt.AppendLine();
            prompt.AppendLine(BuildWritingRules());
            Debug($"prompt.ToString() {prompt.ToString()}");
            return prompt.ToString();
        }

        /// <summary>
        /// Shared voice/title rules. Generic AI fantasy titles are the main quality problem, so the
        /// rules lead with concrete examples of good and bad output rather than bare prohibitions.
        /// </summary>
        private static string BuildWritingRules()
        {
            var rules = new StringBuilder();
            rules.AppendLine("Voice (this is the most important rule):");
            rules.AppendLine("- The 'story' is DIALOGUE. The quest giver is speaking out loud, in first person, directly to the adventurer.");
            rules.AppendLine("- Write 'I' and 'we' and 'my'. Address the adventurer as 'you'.");
            rules.AppendLine("- NEVER narrate the giver in third person and NEVER state the giver's own name in the story.");
            rules.AppendLine("- WRONG (third person narration): \"Sydney in Vendo Caverns needs your help. Her sister is trapped inside.\"");
            rules.AppendLine("- RIGHT (first person dialogue): \"My sister is trapped in the caverns, hiding from the Vendo guards. Buy her enough time to get out.\"");
            rules.AppendLine("- Do not open by naming anyone as needing help. Open with what the giver wants, fears, or lost.");
            rules.AppendLine();
            rules.AppendLine("Style:");
            rules.AppendLine("- Ground it in something specific: a named person, a trade, a season, a debt, a wound, a missing thing.");
            rules.AppendLine("- Low fantasy. Villagers, soldiers, farmers, and hunters, not prophecies or chosen ones.");
            rules.AppendLine("- Reference the giver location by name and give the stakes a human cost.");
            rules.AppendLine("- No purple prose. No rhetorical questions. Do not address the reader as 'brave adventurer' or 'hero'.");
            rules.AppendLine();
            rules.AppendLine("Title rules:");
            rules.AppendLine("- Concrete and specific. A place, a trade, an object, a person, or a blunt action.");
            rules.AppendLine("- Never begin with Echo, Echoes, Shadow, Shadows, Darkness, Whisper, or Whispers.");
            rules.AppendLine("- Never use the '<Noun> of the <Noun>' formula.");
            rules.AppendLine("- Do not reuse the target's name verbatim as the whole title.");
            rules.AppendLine("- GOOD titles: 'Salt for the Widow', 'They Took the Mill Road', 'Nine Head of Cattle', 'Cut the Bridge Camp', 'Bram Never Came Home'.");
            rules.AppendLine("- BAD titles: 'Echoes of the Fallen', 'Shadow of the Ancient Wolf', 'The Darkness Within', 'Whispers of the Forest'.");
            rules.AppendLine();
            rules.AppendLine("- Keep quoted names exactly as written. Do not include markdown, explanations, or extra keys.");
            return rules.ToString();
        }

        private static async Task<QuestInfo> CallOpenAIAPI(string prompt, string apiKey, string filekey)
        {
            string raw = await CallOpenAIRaw(
                prompt,
                apiKey,
                filekey,
                systemPrompt: "You roleplay as quest givers in Dark Age of Camelot, a low-fantasy Arthurian/Norse/Celtic MMORPG. The 'story' field is always spoken dialogue in first person ('I', 'we', 'my') addressed to the adventurer as 'you' - never third-person narration, and never state your own name. Return ONLY valid JSON with 'name' and 'story' fields. No markdown, no code blocks.",
                maxTokens: 400);

            string jsonContent = ExtractJsonFromMarkdown(raw);

            // Try to parse as JSON first
            try
            {
                dynamic questData = Newtonsoft.Json.JsonConvert.DeserializeObject(jsonContent);
                return new QuestInfo
                {
                    name = questData.name?.ToString() ?? "Unknown Quest",
                    story = questData.story?.ToString() ?? "A mysterious quest awaits."
                };
            }
            catch
            {
                // If JSON parsing fails, try to extract name and story from text
                return ParseTextResponse(raw);
            }
        }

        /// <summary>
        /// Shared OpenAI chat-completions call. Returns the raw assistant message content.
        /// </summary>
        private static async Task<string> CallOpenAIRaw(string prompt, string apiKey, string filekey, string systemPrompt, int maxTokens)
        {
            var requestBody = new
            {
                model = OpenAiRuntimeSettings.QuestModel,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = prompt }
                },
                max_tokens = maxTokens,
                temperature = 0.9
            };

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(requestBody);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            if (!_httpClient.DefaultRequestHeaders.Contains("Authorization"))
            {
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");
            }

            LogOpenAiCall();
            var response = await _httpClient.PostAsync(OPENAI_API_URL, content);
            var responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new Exception($"OpenAI API error: {response.StatusCode} - {responseContent}");
            }

            File.WriteAllText($"questdump/prompt_response_{filekey}.txt", responseContent);
            dynamic apiResponse = Newtonsoft.Json.JsonConvert.DeserializeObject(responseContent);
            string aiResponse = apiResponse.choices[0].message.content;

            Debug($"AI Response: {aiResponse}");
            return aiResponse;
        }

        private static void LogOpenAiCall([CallerMemberName] string caller = null)
        {
            log.Info($"OpenAI API call from {nameof(QuestGenBase)}.{caller}");
        }

        private static string ExtractJsonFromMarkdown(string response)
        {
            if (string.IsNullOrEmpty(response))
                return response;

            // Check if response contains markdown code blocks
            if (response.Contains("```json"))
            {
                int startIndex = response.IndexOf("```json") + 7; // 7 = length of "```json"
                int endIndex = response.IndexOf("```", startIndex);
                
                if (startIndex > 6 && endIndex > startIndex)
                {
                    string jsonContent = response.Substring(startIndex, endIndex - startIndex).Trim();
                    Debug($"Extracted JSON from markdown: {jsonContent}");
                    return jsonContent;
                }
            }
            else if (response.Contains("```"))
            {
                // Handle generic code blocks without "json" specifier
                int startIndex = response.IndexOf("```") + 3;
                int endIndex = response.IndexOf("```", startIndex);
                
                if (startIndex > 2 && endIndex > startIndex)
                {
                    string content = response.Substring(startIndex, endIndex - startIndex).Trim();
                    // Check if the content looks like JSON (starts with { and ends with })
                    if (content.TrimStart().StartsWith("{") && content.TrimEnd().EndsWith("}"))
                    {
                        Debug($"Extracted JSON from generic code block: {content}");
                        return content;
                    }
                }
            }

            // If no markdown code blocks found, return original response
            return response;
        }

        private static QuestInfo ParseTextResponse(string response)
        {
            var lines = response.Split('\n');
            string name = "Unknown Quest";
            string story = "A mysterious quest awaits.";

            foreach (var line in lines)
            {
                if (line.ToLower().Contains("name:") || line.ToLower().Contains("title:"))
                {
                    name = line.Split(':', 2)[1].Trim().Trim('"').Trim();
                }
                else if (line.ToLower().Contains("story:") || line.ToLower().Contains("description:"))
                {
                    story = line.Split(':', 2)[1].Trim().Trim('"').Trim();
                }
            }

            return new QuestInfo { name = name, story = story };
        }

        private static async Task<QuestInfo> GenerateFallbackQuestInfo(string startnpc, string zone, string race, string target, int count, string questType)
        {
            // Fallback to simple generation if OpenAI is not available
            var questInfo = new QuestInfo();
            
            switch (questType.ToLower())
            {
                case "kill":
                    questInfo.name = $"Threat Elimination";
                    questInfo.story = $"Greetings, adventurer. The local area has become overrun with hostile creatures. I need your help to eliminate {count} of these threats. Your assistance would be greatly appreciated.";
                    break;
                case "collect":
                    questInfo.name = "The Gathering";
                    questInfo.story = $"I am in need of {count} essential materials for an important project. These items are crucial for my work. Can you help me gather them?";
                    break;
                case "explore":
                    questInfo.name = "The Exploration";
                    questInfo.story = "We need someone to explore a specific area that has been largely unmapped. Your mission is to venture into this territory and report back.";
                    break;
                case "deliver":
                    questInfo.name = "The Delivery";
                    questInfo.story = "I have an important package that needs to be delivered safely and quickly. The recipient is expecting this delivery.";
                    break;
                case "craft":
                    questInfo.name = "The Commission";
                    questInfo.story = $"I need a skilled craftsperson to create {count} specialized items for me. The work requires expertise and attention to detail.";
                    break;
                case "infiltrate":
                    questInfo.name = "Covert Mission";
                    questInfo.story = "I need someone skilled in stealth to infiltrate a secure location and gather important information. This mission requires discretion.";
                    break;
                default:
                    questInfo.name = "Unknown Quest";
                    questInfo.story = "A mysterious quest awaits your completion.";
                    break;
            }

            return questInfo;
        }



        #endregion

        /// <summary>
        /// Centralized quest finalization method to eliminate code duplication
        /// </summary>
        protected async Task<QuestGenGenerationAttempt> FinalizeQuestBase(List<QuestStepGen> steps, double expMult, List<GameNPC> potentialStepEnemies, GameNPC questGiver, QuestFinalizationConfig config)
        {
            var dbRegion = allDbRegions.Where(a => a.RegionID == Region.ID).FirstOrDefault();
            if (dbRegion == null)
            {
                Error($"No region found for {Region.ID}");
                return null;
            }
             

            QuestGiver = questGiver;
            if (QuestGiver == null)
            {
                return null;
            }

            // Add town influence
            /*
            foreach (var step in steps)
            {
                var townInfluence = QuestGenTimer.FindTownInfluenceController(QuestGiver.CurrentRegionID, QuestGiver.X, QuestGiver.Y, QuestGiver.Z);
                if (townInfluence == null)
                {
                    log.Info($"cant find towninfluence for {QuestGiver.Name}");
                    continue;
                }
                log.Info($"Found towninfluence for {QuestGiver.Name} {townInfluence.Name}");
                if (step.DBTriggerXResults.Count > 0)
                {
                    log.Info($"inserting towninfluence for {QuestGiver.Name} {townInfluence.Name}");

                    foreach (var advanceTriggers in step.DBTriggerXResults.Where(a => a.Results.Any(b => b.Type == ETriggerResult.AdvanceQuestStep.GetStringValue())))
                    {
                        string influenceAmount = config.TownInfluenceAmount ?? (LevelRange.Min < 20 ? "20" : "10");
                        advanceTriggers.Results.Add(new DBTriggerResult()
                        {
                            Type = ETriggerResult.GiveInfluence.GetStringValue(),
                            Data = townInfluence.Name,
                            Data2 = influenceAmount
                        });
                    }
                    
                    // Add QuestStepFininshed trigger for town influence (if not already present)
                    if (!step.DBTriggerXResults.Any(t => t.Trigger.Type == EPlayerAction.QuestStepFininshed.GetStringValue()))
                    {
                        step.DBTriggerXResults.Add(new DBTriggerXResults()
                        {
                            Trigger = new DBTrigger()
                            {
                                OwnerType = $"quest_step",
                                OwnerID = "",
                                Type = EPlayerAction.QuestStepFininshed.GetStringValue(),
                                CustomActionPredicate = $"args => args.QuestStepID == {{stepid}}",
                                Target = "",
                                AllowAdd = true,
                            },
                            Results = new List<DBTriggerResult>()
                            {
                                new DBTriggerResult()
                                {
                                    Type = ETriggerResult.GiveInfluence.GetStringValue(),
                                    Data = townInfluence.Name,
                                    Data2 = config.TownInfluenceAmount ?? (LevelRange.Min < 20 ? "20" : "10")
                                }, 
                            }
                        });
                    }
                }
            }*/

            DbZone questGiverZone = GetZone(QuestGiver.CurrentRegionID, QuestGiver.X, QuestGiver.Y);
            if (questGiverZone == null)
            {
                return null;
            }

            List<string> alchemyIngredientsIds = new List<string>() {
                "Ancient_Troll_Blood", "Ancient_Giant_Blood", "ancient_crushed_focus_stone", "ancient_mirror", "ancient_pure_mercury"
            };
            List<DbItemTemplate> alchemyIngredients = alchemyIngredientsIds.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a)).ToList();

            DbZone targetZone = GetZone(FirstStepTarget.CurrentRegionID, FirstStepTarget.X, FirstStepTarget.Y);
            DBRewardQuest dbQuest = new DBRewardQuest()
            {
                Name = "newnameneeded",
                StartObject = $"{{\"InternalID\": \"{QuestGiver.InternalID}\"}}",
                Summary = "summary",
                MaxCount = 1,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                Realm = (byte)QuestGiver.Realm,
                FinishText = config.FinishText,
                FinishType = (int)eQuestFinishType.Button, 
                FinishNPC = "",
                StartQuestOnFinish = 0,
                LastTimeRowUpdated = DateTime.UtcNow, 
                AcceptText = "",
                StartTime = DateTime.UtcNow,
                Metadata = new QuestMetadata()
                {
                    ZoneID = targetZone.ZoneID,
                    Realm = (byte)QuestGiver.Realm,
                    GiverName = QuestGiver.Name,
                    GiverZone = questGiverZone.Name,
                },
                FinishInternalIDs = $"{QuestGiver.InternalID}",
              
            };
            log.Info($"QuestGen - Generated quest with giver {QuestGiver.Name} - realm {QuestGiver.Realm}");

            string questName = "unknown quest";
            string race = ((eRace)QuestGiver.Race).ToString();
            string targetName = config.QuestInfoTargetName ?? FirstStepTarget.Name;
            for (int i = 1; i <= 20; i++)
            {
                QuestInfo questInfo = null;
                if (config.CustomQuestInfoProvider != null)
                {
                    questInfo = await config.CustomQuestInfoProvider(QuestGiver.Name, questGiverZone.Name, race, targetName, config.CustomQuestInfoData);
                }
                else
                {
                    questInfo = await config.QuestInfoProvider(QuestGiver.Name, questGiverZone.Name, race, targetName, steps[0].DBStep.RepeatNo);
                }
                
                if (questInfo == null)
                {
                    Debug($"Failed to generate quest info for {QuestGiver.Name}");
                }
                else
                {
                    Debug($"Woo got {questInfo.name}");
                    questName = questInfo.name;
                    dbQuest.Name = questName;
                    dbQuest.StoryText = questInfo.story;
                    dbQuest.Summary = questInfo.story;
                }
                if (QuestManager.DoesQuestExistWithName(questName))
                {
                    Debug($"There's already a quest called {dbQuest.Name}, trying to generate (loop {i})");
                } 
                else
                {
                    break;
                }
            }

            dbQuest.NumberOfOptionalRewards = 1;
            List<DbItemTemplate> optionalItems = config.RewardProvider(FirstStepTarget, potentialStepEnemies, alchemyIngredients);
            optionalItems = GetRealmSafeQuestRewards(FirstStepTarget, potentialStepEnemies, alchemyIngredients, QuestGiver.Realm, optionalItems);

            dbQuest.StoryText = dbQuest.Summary;

            int questLevel = config.QuestLevel > 0 ? config.QuestLevel : FirstStepTarget.Level;

            long livingXp = GameServer.ServerRules.GetExperienceForLiving(questLevel);
            dbQuest.RewardXP = (long)(livingXp * steps.Count * config.XpStepMultiplier * expMult * config.XpMultiplier);

            /*if (questLevel < 20)
            {
                dbQuest.RewardXP = (long)(dbQuest.RewardXP * 0.7);
            }*/
            int nextLevel = Math.Min(50, questLevel + 1);
            long questMaxXp = (GamePlayer.GetExperienceAmountForLevel(nextLevel) - GamePlayer.GetExperienceAmountForLevel(nextLevel - 1)) / 2;
            if (dbQuest.RewardXP > questMaxXp)
            {
                dbQuest.RewardXP = questMaxXp; //limiting quests to 5 bubs of exp
            }
             


            Debug($"RewardXP Debug:\n{MinLevel}-{MaxLevel}\n questLevel:{questLevel}\nstepsCount: {steps.Count},\n expMult: {expMult}\n config.XpMultiplier: {config.XpMultiplier}\n mults: {config.XpStepMultiplier * expMult * config.XpMultiplier} ");

            int moneyLvl = questLevel + 1;
            if (moneyLvl < 1) moneyLvl = 1;
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * expMult * config.MoneyMultiplier);
            dbQuest.RewardMoney = moneyCount;

            log.Info($"Saving quest into database {dbQuest.Name}, rewardXp: {dbQuest.RewardXP}, stepCount: {steps.Count}, xpStepMult: {config.XpStepMultiplier}, expMult: {expMult}, config.XpMultiplier: {config.XpMultiplier}, livingXp: {livingXp:N0}, questLevel: {questLevel}, questMaxXp: {questMaxXp:N0}");

            dbQuest.Creator = $"Generator";
            int insertedQuestId = SaveQuestIntoDB(dbQuest , steps.Select(A => A.DBStep).ToList(), optionalItems);
            if (insertedQuestId == 0)
            {
                Error($"Failed to insert quest into db");
                return null;
            }

            // Call post-save action if provided
            config.PostQuestSaveAction?.Invoke(insertedQuestId, null);
            
            List<DBRewardQuestStep> insertedSteps = GameServer.Database.SelectObjects<DBRewardQuestStep>(DB.Column(nameof(DBRewardQuestStep.DataQuestCode)).IsEqualTo(dbQuest.UUID)).ToList();
            foreach (var step in steps)
            {
                DBRewardQuestStep newDbStep = insertedSteps.FirstOrDefault(a => a.Description == step.DBStep.Description);
                if (newDbStep == null)
                {
                    continue;
                }

                newDbStep.TriggersJson = PlayerRewardQuestProgress.SerializeStepTriggers(
                    newDbStep.ID,
                    step.DBTriggerXResults.Select(triggerData => (triggerData.Trigger, (IEnumerable<DBTriggerResult>)triggerData.Results)));
                GameServer.Database.SaveObject(newDbStep);
            }

            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {targetZone.Name}");
            return new QuestGenGenerationAttempt()
            {
                DBQuest = dbQuest
            };
        }

        /// <summary>
        /// Abstract method that each quest type must implement
        /// </summary>
        public abstract Task<QuestGenGenerationAttempt> Generate(List<GameNPC> potentialStepEnemies, GameNPC questGiver);

        /// <summary>
        /// Get the probability weight for this quest type
        /// </summary>
        public abstract int GetProbabilityWeight(); 

        /// <summary>
        /// Get a descriptive name for this quest type
        /// </summary>
        public abstract string GetQuestTypeName();
    }
} 
