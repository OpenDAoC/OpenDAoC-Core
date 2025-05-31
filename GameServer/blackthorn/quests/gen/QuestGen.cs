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
    public class QuestGen
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static bool ENABLE_DEBUG = false;

        static bool running = false;

        public QuestGen(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps)
        {
            this.LevelRange = levelRange;
            this.AllDbSteps = allDbSteps;
        }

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


        const int maxQuestsPerRange = 4;
        public Region Region = null;

        public int MaxRange = 1000;
        public byte MinLevel = 1;
        public byte MaxLevel = 50;
        public LevelRange LevelRange = null;
        public List<DBRewardQuestStep> AllDbSteps = null;
        public DbMob FirstStepTarget = null;

        public DbMob QuestGiver
        {
            get;
            set;
        }
        public virtual async Task<DBRewardQuest> Generate(List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
        { 
            if (allZonePoints == null)
            { 
                allZonePoints = GameServer.Database.SelectAllObjects<DbZonePoint>().ToList();
            }
            MinLevel = (byte)LevelRange.Min;
            MaxLevel = (byte)LevelRange.Max;
            int MaxRange = MinLevel >= 15 ? 100000 : 20000;

            if (MinLevel >= 40)
            {
                MaxRange = 100000;
            }
            if (Region.IsDungeon)
            {
                MaxRange = 20000;
            }

            int stepCount = Util.Random(1, 2);
            stepCount = 2;
            List<QuestStepGen> steps = new();
            double expMult = 0;
            
            // Randomly decide between a kill quest, delivery quest, or kill-loot-return quest
            int questTypeRoll = Util.Random(1, 100);
            bool isDeliveryQuest = questTypeRoll <= 40; // 40% chance for delivery quest
            bool isKillLootReturnQuest = questTypeRoll > 40 && questTypeRoll <= 70; // 30% chance for kill-loot-return quest
            /*
            if (isDeliveryQuest)
            {
                // Generate a delivery quest with 2 steps
                QuestStepGen_DeliverItem deliveryStep = new QuestStepGen_DeliverItem(this);
                DBRewardQuestStep firstStep = deliveryStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
                if (firstStep == null)
                {
                    // Fall back to kill quest if delivery quest generation fails
                    isDeliveryQuest = false;
                }
                else
                {
                    // Add the first step
                    steps.Add(deliveryStep);
                    expMult += 1.5; // Delivery quests give slightly more experience
                    
                    // Generate and add the second step
                    DBRewardQuestStep secondStep = deliveryStep.GenerateSecondStep();
                    if (secondStep == null)
                    {
                        Error("Failed to generate second step of delivery quest");
                        return null;
                    }
                    
                    // Create a new QuestStepGen for the second step
                    QuestStepGen secondStepGen = new QuestStepGen(this)
                    {
                        ActionType = EPlayerAction.GiveItemToNPC,
                        DBStep = secondStep,
                        DBTrigger = deliveryStep.DBTrigger,
                        DBTriggerResults = deliveryStep.DBTriggerResults
                    };
                    
                    steps.Add(secondStepGen);
                    expMult += 1.5;
                }
            }
            */
            // If it's a kill-loot-return quest
            /*
            if (isKillLootReturnQuest)
            {
                QuestStepGen_KillLootReturn killLootReturnQuest = new QuestStepGen_KillLootReturn(this);
                DBRewardQuestStep firstStep = killLootReturnQuest.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
                if (firstStep == null)
                {
                    // Fall back to kill quest if kill-loot-return quest generation fails
                    isKillLootReturnQuest = false;
                }
                else
                {
                    // Add the first step - Kill the monster
                    steps.Add(killLootReturnQuest);
                    expMult += 1.5;
                    
                    // Generate and add the second step - Loot the skull
                    DBRewardQuestStep secondStep = killLootReturnQuest.GenerateSecondStep();
                    if (secondStep == null)
                    {
                        Error("Failed to generate second step of kill-loot-return quest");
                        return null;
                    }
                    
                    // Create a new QuestStepGen for the second step
                    QuestStepGen secondStepGen = new QuestStepGen(this)
                    {
                        ActionType = EPlayerAction.UseItem,
                        DBStep = secondStep,
                        DBTrigger = killLootReturnQuest.DBTrigger,
                        DBTriggerResults = killLootReturnQuest.DBTriggerResults
                    };
                    
                    steps.Add(secondStepGen);
                    expMult += 1.5;
                    
                    // Generate and add the third step - Return the skull to the questgiver
                    DBRewardQuestStep thirdStep = killLootReturnQuest.GenerateThirdStep();
                    if (thirdStep == null)
                    {
                        Error("Failed to generate third step of kill-loot-return quest");
                        return null;
                    }
                    
                    // Create a new QuestStepGen for the third step
                    QuestStepGen thirdStepGen = new QuestStepGen(this)
                    {
                        ActionType = EPlayerAction.GiveItemToNPC,
                        DBStep = thirdStep,
                        DBTrigger = killLootReturnQuest.DBTrigger,
                        DBTriggerResults = killLootReturnQuest.DBTriggerResults
                    };
                    
                    steps.Add(thirdStepGen);
                    expMult += 2.0; // Extra reward for completing all three steps
                }
            }
            */
            // If not a delivery quest or kill-loot-return quest, or if those generation failed, create a kill quest
            if (true) //!isDeliveryQuest && !isKillLootReturnQuest)
            {
                for (int i = 0; i < stepCount; i++)
                {
                    QuestStepGen_KillMob killMobStep = new QuestStepGen_KillMob(this);
                    DBRewardQuestStep dbStep = killMobStep.Generate(steps, potentialStepEnemies, regionPotentialGiversNPCs);
                    if (dbStep == null)
                    {
                        break;
                    }
                    expMult += killMobStep.ExpMult;
                    steps.Add(killMobStep);
                }
            }
            
            if (steps.Count != stepCount)
            {
                Error($"Something went wrong, we wanted {stepCount} but only got {steps.Count}");
                return null;
            }
            
            foreach (var step in steps)
            {
                this.AllDbSteps.Add(step.DBStep);
            }
            if (FirstStepTarget == null)
            {
                Error($"FirstStepTarget is null, but got {steps.Count} steps");
                return null;
            }
             
            var dbRegion = allDbRegions.Where(a => a.RegionID == Region.ID).FirstOrDefault();
            if (dbRegion == null)
            {
                Error($"No region found for {Region.ID}");
                return null;
            }
            List<DBRewardQuest> allDbQuests = GameServer.Database.SelectAllObjects<DBRewardQuest>().ToList();
            switch (Region.IsDungeon)
            {
                case false:
                    for (int distance = 20000; distance <= 100000; distance += 10000)
                    {
                        QuestGiver = FindNormalQuestGiver(distance, MinLevel, MaxLevel, allZonePoints, FirstStepTarget, regionPotentialGiversNPCs, allDbQuests);

                        if (QuestGiver != null) break;
                    }
                    break;
                case true:

                    Debug($"grabbing dungeon for {Region.ID}");
                    for (int maxDungeonDistance = 20000; maxDungeonDistance <= 100000; maxDungeonDistance += 10000)
                    {
                        QuestGiver = FindDungeonQuestGiver(maxDungeonDistance, MinLevel, MaxLevel, allZonePoints, FirstStepTarget, allDbQuests);
                        if (QuestGiver != null) break;
                    }
                    break;
            }
            if (QuestGiver == null)
            {
                //Error($"No quest giverff in {zone.ID} {region.Description}");
                return null;
            }
            QuestGiver = QuestGiver;

            foreach (var step in steps)
            {
                var townInfluence = DynamicQuestGenService.FindTownInfluenceController(QuestGiver.Region, QuestGiver.X, QuestGiver.Y, QuestGiver.Z);
                if (townInfluence == null)
                {
                    log.Info($"cant find towninfluence for {QuestGiver.Name}");
                    continue;
                }
                log.Info($"Found towninfluence for {QuestGiver.Name} {townInfluence.Name}");
                if (step.DBTriggerXResults.Count > 0)
                {
                    log.Info($"inserting towninfluence for {QuestGiver.Name} {townInfluence.Name}");
                    step.DBTriggerXResults.FirstOrDefault().Results.Add(new DBTriggerResult()
                    {
                        Type = ETriggerResult.GiveInfluence.GetStringValue(),
                        Data = townInfluence.Name,
                        Data2 = "10"
                    });
                }
            }
            DbZone questGiverZone = GetZone(QuestGiver.Region, QuestGiver.X, QuestGiver.Y);
            if (questGiverZone == null)
            {
                return null;
            }

            List<string> alchemyIngredientsIds = new List<string>() {
                "Ancient_Troll_Blood", "Ancient_Giant_Blood", "ancient_crushed_focus_stone", "ancient_mirror", "ancient_pure_mercury"
            };
            List<DbItemTemplate> alchemyIngredients = alchemyIngredientsIds.Select(a => GameServer.Database.FindObjectByKey<DbItemTemplate>(a)).ToList();

            DbZone killTargetZone = QuestGen.GetZone(FirstStepTarget.Region, FirstStepTarget.X, FirstStepTarget.Y);
            DBRewardQuest dbQuest = new DBRewardQuest()
            {
                Name = "newnameneeded",
                StartObjectID = QuestGiver.ObjectId,
                Summary = "summary",
                MaxCount = 1,
                MinLevel = MinLevel,
                MaxLevel = MaxLevel,
                FinishText = $"Quest complete!",
                FinishType = (int)eQuestFinishType.Button, 
                FinishNPC = "",
                StartQuestOnFinish = 0,
                LastTimeRowUpdated = DateTime.UtcNow, 
                AcceptText = "",
                StartTime = DateTime.UtcNow,
                Metadata = new QuestMetadata()
                {
                    ZoneID = killTargetZone.ZoneID,
                    Realm = (byte)QuestGiver.Realm,
                    GiverName = QuestGiver.Name,
                    GiverZone = questGiverZone.Name,

                },
            };
            string questName = "unknown quest";
            string race = ((eRace)QuestGiver.Race).ToString();
            for (int i = 1; i <= 20; i++)
            {
                var questInfo = await GetQuestInfo(QuestGiver.Name, questGiverZone.Name, race, FirstStepTarget.Name, steps[0].DBStep.RepeatNo);
                if (questInfo == null)
                {
                    Console.WriteLine($"noooo :(");
                    WebhookMessage.LogError($"Questinfo null:(");
                }
                else
                {
                    Debug($"Woo got {questInfo.name}");
                    questName = questInfo.name;
                    dbQuest.Name = questName;
                    dbQuest.StoryText = questInfo.story;
                    dbQuest.Summary = questInfo.story;
                }
                if (allDbQuests.Exists(b => b.Name == dbQuest.Name))
                {
                    Debug($"There's already a quest called {dbQuest.Name}, trying to generate (loop {i})");
                    
                } else
                {
                    break;
                }
            }

            dbQuest.NumberOfOptionalRewards = 1;
            List<DbItemTemplate> optionalItems = GetQuestRewards(FirstStepTarget, potentialStepEnemies, alchemyIngredients);
            

            dbQuest.StoryText = dbQuest.Summary;

            int questLevel = FirstStepTarget.Level;

            if (dbQuest.MaxLevel < 5)
            {
                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * stepCount * 3 * expMult);
            }
            else
            {

                dbQuest.RewardXP = (long)(GameServer.ServerRules.GetExperienceForLiving(questLevel) * stepCount * 2 * expMult);
            }

            int moneyLvl = questLevel + 1;
            if (moneyLvl < 1) moneyLvl = 1;
            int minLoot = 2 + ((moneyLvl * moneyLvl * moneyLvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);
            moneyCount = (long)(moneyCount * expMult);
            dbQuest.RewardMoney = moneyCount;

            //  Debug("Story " + dbQuest.StoryText);

            int insertedQuestId = SaveQuestIntoDB(dbQuest, QuestGiver, steps.Select(A => A.DBStep).ToList(), optionalItems);
            if (insertedQuestId == 0)
            {
                Error($"Failed to insert quest into db");
                return null;
            }
            Console.WriteLine($"Inserting stuff");
            List<DBRewardQuestStep> insertedSteps = GameServer.Database.SelectObjectsRaw<DBRewardQuestStep>($"QuestID = {insertedQuestId}");
            foreach (var step in steps)
            {
                Console.WriteLine($"Inserting stuff 2");
                foreach (DBTriggerXResults dbTriggerXResults in step.DBTriggerXResults)
                {
                    dbTriggerXResults.Trigger.ObjectId = System.Guid.NewGuid().ToString();
                    DBRewardQuestStep newDbStep = insertedSteps.FirstOrDefault(a => a.Description == step.DBStep.Description);
                    dbTriggerXResults.Trigger.OwnerID = newDbStep.ID.ToString();

                    Console.WriteLine($"Inserting stuff 3 " + dbTriggerXResults.Trigger.ObjectId);
                    GameServer.Database.AddObject(dbTriggerXResults.Trigger);

                    Console.WriteLine($"Inserting stuff 4 " + dbTriggerXResults.Trigger.ObjectId);
                   // DBTrigger insertedTrigger = GameServer.Database.SelectObjectsRaw<DBTrigger>($"`Target` = '{GameServer.Database.Escape(step.DBTrigger.Target)}' order by LastTimeRowUpdated desc limit 1").FirstOrDefault();
                    Console.WriteLine($"Inserting stuff 4 done");
                    foreach (var result in dbTriggerXResults.Results)
                    {
                        result.ObjectId = System.Guid.NewGuid().ToString();
                        result.TriggerID = dbTriggerXResults.Trigger.ObjectId;
                        if (result.Type == ETriggerResult.AdvanceQuestStep.GetStringValue())
                        {
                            result.Data = newDbStep.ID.ToString();
                        }
                        GameServer.Database.AddObject(result);
                    }
                    Console.WriteLine($"Inserting stuff 5, added results");

                    Trigger trigger = new Trigger(dbTriggerXResults.Trigger, dbTriggerXResults.Results);
                    trigger.Load();
                    TriggerManager.AddTrigger(trigger);
                }
            }

            Debug($"Generated {questName} level {dbQuest.MinLevel} - {dbQuest.MaxLevel} in {killTargetZone.Name}");
            return dbQuest;

        }
        static List<DbZone> allDbZones = null;
        static List<DbRegion> allDbRegions = null;
        static List<DbZonePoint> allZonePoints = null;



        public virtual void InsertIntoDatabase()
        {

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

        static int SaveQuestIntoDB(DBRewardQuest dbQuest, DbMob questGiver, List<DBRewardQuestStep> questSteps, List<DbItemTemplate> optionalItems)
        {
            string uuid = System.Guid.NewGuid().ToString().Replace("-", "");
            string sql = "insert into rewardquest (Name, StartObjectID, Summary, StoryText, AcceptText, MaxCount, MinLevel, MaxLevel, RewardMoney, RewardXP, FinishType, Type, StartTime, Metadata, UUID, NumberOfOptionalRewards) values (";
            sql += $"'{GameServer.Database.Escape(dbQuest.Name)}', '{GameServer.Database.Escape(dbQuest.StartObjectID)}', '{GameServer.Database.Escape(dbQuest.Summary)}', '{GameServer.Database.Escape(dbQuest.StoryText)}',  '{GameServer.Database.Escape(dbQuest.AcceptText)}',";
            sql += $" {dbQuest.MaxCount}, {dbQuest.MinLevel}, {dbQuest.MaxLevel}, {dbQuest.RewardMoney}, {dbQuest.RewardXP}, {dbQuest.FinishType}, {(int)EQuestType.DynamicTimed}, now(), '{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbQuest.Metadata))}', '{uuid}', {dbQuest.NumberOfOptionalRewards}";
            sql += ");";
            Console.WriteLine(sql);
            Debug(sql);
            GameServer.Database.ExecuteNonQuery(sql);
            DBRewardQuest questInDb = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid).And(DB.Column("StartObjectID").IsEqualTo(questGiver.ObjectId)));
            if (questInDb == null) return 0;
            int insertedQuestId = questInDb.ID;

            foreach (var dbstep in questSteps)
            {
                dbstep.QuestID = insertedQuestId;
                string stepSql = "insert into rewardqueststep (QuestID, Description, StepType, RepeatNo, XOffset, YOffset, ZoneID) values (";
                //stepSql += $"{dbstep.QuestID}, '{GameServer.Database.Escape(dbstep.Description)}', 3, {dbstep.RepeatNo}, {dbstep.XOffset}, {dbstep.YOffset}, {dbstep.ZoneID}, '{GameServer.Database.Escape(Newtonsoft.Json.JsonConvert.SerializeObject(dbstep.Requirement))}', '{GameServer.Database.Escape(dbstep.RequirementType)}'";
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


        public static bool RangesOverlap(int x1, int y1, int x2, int y2)
        {
            // Check if the ranges (x1, y1) and (x2, y2) overlap
            return x1 <= y2 && x2 <= y1;
        }


        public static DbMob FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, DbMob killTarget, List<DbMob> potentialGivers, List<DBRewardQuest> allDbQuests)
        {
            DbMob questGiver = null;

            Point3D killTargetPoint = new Point3D(killTarget.X, killTarget.Y, killTarget.Z);
            potentialGivers.Shuffle();
            questGiver = potentialGivers.FirstOrDefault(a => new Point3D(a.X, a.Y, a.Z).GetDistanceTo(killTargetPoint) < maxDistance &&
                    allDbQuests.Where(q => q.StartObjectID == a.ObjectId && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
                    potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5);

            /*
            Dictionary<string, int> questGiverIdXCount = new Dictionary<string, int>();
            foreach (var giver in potentialGivers)
            {
                questGiverIdXCount.Add(giver.ObjectId, )
            }*/
            return questGiver;
        }

        static Dictionary<int, List<DbMob>> regionIdXGivers = new Dictionary<int, List<DbMob>>();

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
        static List<string> NAME_PREFIXES = new List<string>()
        {
            "A favor for {name}",
            "A request from {name}",
            "Orders from {name}",

        };
        static List<string> NAME_POSTFIXES = new List<string>()
        {
            "{name}'s orders",
            "{name}'s request",
            "{name}'s demands",
        };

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
         allDbQuests.Where(q => q.StartObjectID == a.ObjectId && RangesOverlap(q.MinLevel, q.MaxLevel, minLevel, maxLevel)).ToList().Count < 2 &&
         potentialGivers.Where(f => f.Name == a.Name).ToList().Count < 5).FirstOrDefault();

                if (questGiver != null)
                {
                    Debug($"Found questgiver at maxDisntance {maxDistance}");
                    return questGiver;
                }

            }
            return questGiver;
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



        private static HttpClient _httpClient = new HttpClient();
        public static async Task<QuestInfo> GetQuestInfo(string startnpc, string zone, string race, string target, int count)
        {
            if (_httpClient == null)
            {
                _httpClient = new HttpClient();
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
    }
}
