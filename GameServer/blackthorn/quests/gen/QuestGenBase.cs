using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Scripts.discord;
using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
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
        public DbMob FirstStepTarget = null;
        public DbMob QuestGiver { get; set; }

        // Constants
        protected const int maxQuestsPerRange = 4;
        protected static readonly HttpClient _httpClient = new HttpClient();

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
                
                List<DBTrigger> questTriggers = GameServer.Database.SelectObjects<DBTrigger>(DB.Column("OwnerType").IsEqualTo("quest_step")).ToList();
                List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
                
                var activeQuests = allDbQuests.Where(q => q.EndTime.Year == 1 || DateTime.UtcNow < q.EndTime).ToList();
                var activeQuestSteps = GameServer.Database.SelectAllObjects<DBRewardQuestStep>()
                    .Where(step => activeQuests.Exists(quest => quest.ID == step.QuestID))
                    .ToList();
                
                questTriggers = questTriggers.Where(trigger => 
                    activeQuestSteps.Exists(step => step.ID.ToString() == trigger.OwnerID)).ToList();
                
                foreach (var trigger in questTriggers)
                {
                    if (!string.IsNullOrEmpty(trigger.Target) && trigger.Type == EPlayerAction.KillMob.GetStringValue())
                    {
                        s_globalUsedMobNames.Add(trigger.Target);
                        Debug($"Loaded existing used mob: {trigger.Target}");
                    }
                }
                
                Debug($"Initialized global used mobs tracking with {s_globalUsedMobNames.Count} mobs");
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
                Console.WriteLine(msg);
            }
        }

        public static void Error(string msg)
        {
            if (ENABLE_DEBUG)
            {
                Console.WriteLine($"QuestGen Error:");
                Console.WriteLine($"ERROR: QuestGen Error: {msg}");
                Console.WriteLine(" ");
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
            var startCriteria = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(quest.StartObject);
            return BTUtils.DoesNPCMatchStartCriteria(startCriteria, npc.Name, npc.ObjectId, npc.GetType().FullName, npc.Region, quest.ID.ToString());
        }

        public static bool IsQuestStepOk(DbMob npc)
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
            if (string.IsNullOrEmpty(npc.ObjectId)) return false;

            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.PEACE)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;

            return true;
        }

        public static bool IsQuestGiverOk(DbMob npc)
        {
            List<Type> ignoreList = new List<Type>()
            {
                typeof(GameGuard),
                typeof(GameTrainingDummy),
                typeof(ExplorationAreaControllerNPC),
                typeof(ExploratonAreaControllerNPC),
                typeof(TeleportPoint),
            };

            if (ignoreList.Exists(a => a.FullName == npc.ClassType)) return false;
            if (npc.Name.StartsWith("ambient")) return false;
            if (npc.Name.Contains("horse")) return false;
            if (string.IsNullOrEmpty(npc.ObjectId)) return false;

            DOL.GS.GameNPC.eFlags flags = (DOL.GS.GameNPC.eFlags)npc.Flags;

            if (flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS)) return false;

            return true;
        }

        #endregion

        #region Quest Giver Finding Methods

        public static DbMob FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, DbMob killTarget, List<DbMob> potentialGivers, List<DBRewardQuest> allDbQuests)
        {
            DbMob questGiver = null;

            Point3D killTargetPoint = new Point3D(killTarget.X, killTarget.Y, killTarget.Z);
            potentialGivers.Shuffle();
            questGiver = potentialGivers.FirstOrDefault(a => new Point3D(a.X, a.Y, a.Z).GetDistanceTo(killTargetPoint) < maxDistance &&
                    allDbQuests.Where(q => DoesQuestMatchNPC(q, a) && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
                    potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5);

            return questGiver;
        }

        public static DbMob FindDungeonQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, DbMob killTarget, List<DBRewardQuest> allDbQuests)
        {
            DbMob questGiver = null;
            foreach (var zonepoint in allZonePoints.Where(a => a.TargetRegion == killTarget.Region))
            {
                DbZone zonePointZone = GetZone(zonepoint.SourceRegion, zonepoint.SourceX, zonepoint.SourceY);
                if (zonePointZone == null)
                {
                    Debug($"Cant find zone for {zonepoint.Id} {allDbZones.Count} allDbZones");
                    continue;
                }
                List<DbMob> potentialGivers = null;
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
            }
            return questGiver;
        }

        #endregion

        #region Quest Saving and Rewards

        protected static int SaveQuestIntoDB(DBRewardQuest dbQuest, DbMob questGiver, List<DBRewardQuestStep> questSteps, List<DbItemTemplate> optionalItems)
        {
            dbQuest.Creator = $"Generator";
            string uuid = System.Guid.NewGuid().ToString().Replace("-", "");
            string sql = "insert into rewardquest (Name, StartObject, Summary, StoryText, AcceptText, MaxCount, MinLevel, MaxLevel, RewardMoney, RewardXP, FinishType, Type, StartTime, Metadata, UUID, NumberOfOptionalRewards, Creator) values (";
            sql += $"'{GameServer.Database.Escape(dbQuest.Name)}', '{GameServer.Database.Escape(dbQuest.StartObject)}', '{GameServer.Database.Escape(dbQuest.Summary)}', '{GameServer.Database.Escape(dbQuest.StoryText)}',  '{GameServer.Database.Escape(dbQuest.AcceptText)}',";
            sql += $" {dbQuest.MaxCount}, {dbQuest.MinLevel}, {dbQuest.MaxLevel}, {dbQuest.RewardMoney}, {dbQuest.RewardXP}, {dbQuest.FinishType}, {(int)EQuestType.DynamicTimed}, now(), '{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbQuest.Metadata))}', '{uuid}', {dbQuest.NumberOfOptionalRewards}, '{GameServer.Database.Escape(dbQuest.Creator)}'";
            sql += ");";
            Debug(sql);
            GameServer.Database.ExecuteNonQuery(sql);
            DBRewardQuest questInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
            if (questInDb == null) return 0;
            int insertedQuestId = questInDb.ID;

            foreach (var dbstep in questSteps)
            {
                dbstep.QuestID = insertedQuestId;
                string stepSql = "insert into rewardqueststep (QuestID, Description, StepType, RepeatNo, XOffset, YOffset, ZoneID) values (";
                stepSql += $"{dbstep.QuestID}, '{GameServer.Database.Escape(dbstep.Description)}', 3, {dbstep.RepeatNo}, {dbstep.XOffset}, {dbstep.YOffset}, {dbstep.ZoneID}";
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
                    ItemTemplateID = item.Id_nb,
                    IsOptional = true
                };
                GameServer.Database.AddObject(reward);
            }

            return questInDb.ID;
        }

        public static List<DbItemTemplate> GetQuestRewards(DbMob killTarget, List<DbMob> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients)
        {
            var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(killTarget.LootListID.ToLower());
            var lootItems = new List<DbItemTemplate>();
            if (lootList != null && lootList.Values.Count > 0)
            {
                lootItems.AddRange(lootList.Values.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a.ItemTemplateID)).Where(A => Math.Abs(A.Level - killTarget.Level) <= 3));
            }
            List<string> lootListsAdded = new List<string>()
            {
                killTarget.LootListID.ToLower()
            };
            int tries = 0;
            foreach (DbMob npc in potentialStepEnemies)
            {
                if (Math.Abs(npc.Level) - killTarget.Level >= 5) continue;

                if (lootListsAdded.Contains(npc.LootListID.ToLower())) continue;
                var otherNpcLootlist = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID.ToLower());
                if (otherNpcLootlist != null && otherNpcLootlist.Values != null)
                {
                    lootItems.AddRange(otherNpcLootlist.Values.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a.ItemTemplateID)).Where(A => Math.Abs(A.Level - killTarget.Level) <= 3));
                    lootListsAdded.Add(npc.LootListID.ToLower());
                    if (lootItems.Count > 10) break;
                }
            }
            lootItems.Shuffle();
            List<DbItemTemplate> addedItems = new List<DbItemTemplate>();
            foreach (var item in lootItems)
            {
                if (GlobalConstants.IsArmor(item.Object_Type))
                {
                    int currentArmorCount = addedItems.Where(a => GlobalConstants.IsArmor(item.Object_Type)).ToList().Count;
                    if (currentArmorCount < 1)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (GlobalConstants.IsWeapon(item.Object_Type))
                {

                    int currentWeaponCount = addedItems.Where(a => GlobalConstants.IsWeapon(item.Object_Type)).ToList().Count;
                    if (currentWeaponCount < 1)
                    {
                        addedItems.Add(item);
                    }
                }
                else if (item.Object_Type == (int)eObjectType.Magical)
                {
                    int currentJewelryCount = addedItems.Where(a => a.Object_Type == (int)eObjectType.Magical).ToList().Count;
                    if (currentJewelryCount < 1)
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
                    addedItems.Add(alchemyIngredients.FirstOrDefault());
                }
            }
            addedItems = addedItems.OrderBy(a => a.Object_Type).ToList();
            return addedItems;
        }

        public static async Task<QuestInfo> GetQuestInfo(string startnpc, string zone, string race, string target, int count)
        {
            if (_httpClient == null)
            {
                return null;
            }
            if (race == "Unknown") race = "";
            string url = $"https://dol-db-editor-production.up.railway.app/api/ai/killquest?startnpc={startnpc}&zone={zone}&race={race}&target={target}&count={count}";
            try
            {
                var result = await _httpClient.GetStringAsync(url);
                if (result.Contains("quests"))
                {
                    WebhookMessage.LogError($"Quest gen api returned quests? weird");
                    Console.WriteLine("Quests is weird");
                    return null;
                }
                QuestInfoWrapper obj = Newtonsoft.Json.JsonConvert.DeserializeObject<QuestInfoWrapper>(result);
                return obj.quest;
            }
            catch (Exception ex)
            {
                log.Error($"Something went wrong getting quest info, url {url}");
                return null;
            }
        }

        #endregion

        /// <summary>
        /// Abstract method that each quest type must implement
        /// </summary>
        public abstract Task<DBRewardQuest> Generate(List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs);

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