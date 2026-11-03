using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_CollectFromStaticItem : QuestStepGen
    {
        public DbItemTemplate CollectibleTemplate { get; set; }
        public List<QuestCollectibleItem> GeneratedItems { get; set; } = new List<QuestCollectibleItem>();

        public QuestStepGen_CollectFromStaticItem(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.InteractWithObject;
            Debug($"CollectFromStaticItem step starting generation");

            // Generate a unique collectible item template
            CollectibleTemplate = GenerateCollectibleItemTemplate();
            if (CollectibleTemplate == null)
            {
                Debug($"Failed to generate collectible item template");
                return null;
            }

            // Find a good location based on available enemies (near monster camps)
            GameNPC centerMob = FindCenterMob(potentialStepEnemies, QuestGen.LevelRange);
            if (centerMob == null)
            {
                Debug($"Can't find suitable center mob for collectible placement");
                return null;
            }

            DbZone collectZone = QuestGen.GetZone(centerMob.CurrentRegionID, centerMob.X, centerMob.Y);
            if (collectZone == null)
            {
                Error($"Can't find zone for center mob {centerMob.CurrentRegionID}");
                return null;
            }

            Zone collectGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == collectZone.ZoneID);
            if (collectGameZone == null)
            {
                Error($"Can't find game zone for center mob {centerMob.CurrentRegionID}");
                return null;
            }

            if (collectGameZone.IsRvR)
            {
                // Disable collectible quests in frontiers
                return null;
            }

            // Determine collectible type and count
            var typeAndCount = DetermineCollectibleTypeAndCount();
            int collectibleType = typeAndCount.Item1;
            int collectCount = typeAndCount.Item2;

            // Generate static collectible items around the area
            if (!GenerateStaticItems(centerMob, collectibleType, collectCount))
            {
                Debug($"Failed to generate static items");
                return null;
            }

            // Set experience multiplier (collection is more challenging)
            ExpMult = 2.0;

            string description = $"Collect {collectCount} {CollectibleTemplate.Name} from around {collectGameZone.Description}!";

            int xOffset = centerMob.X - (collectZone.OffsetX * 8192);
            int yOffset = centerMob.Y - (collectZone.OffsetY * 8192);
            int zoneID = collectZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = (ushort)collectCount
            };

            // Create trigger for collecting the specific item template
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target is QuestCollectibleItem && ((QuestCollectibleItem)args.Target).CollectibleTemplate.Id_nb == \"{CollectibleTemplate.Id_nb}\"",
                    Target = "QuestCollectibleItem",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.AdvanceQuestStep.ToString()
                    }
                }
            });

            if (QuestGen.FirstStepTarget == null)
            {
                QuestGen.FirstStepTarget = centerMob;
            }

            return DBStep;
        }

        private DbItemTemplate GenerateCollectibleItemTemplate()
        {
            // Create a unique item template with GUID
            string itemId = "quest_collectible_" + Guid.NewGuid().ToString("N")[..16];
            
            var template = new DbItemTemplate
            {
                Id_nb = itemId,
                Name = "Collectible Item", // Will be updated based on type
                Level = QuestGen.LevelRange.Min,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Object_Type = (int)eObjectType.GenericItem,
                Quality = 100,
                Durability = 100,
                MaxDurability = 100,
                Weight = 1,
                Model = 1311, // Default model, will be updated
                Color = 0,
                Price = 0,
                PackageID = "QuestGenerated",
                IsPickable = true,
                IsDropable = true,
                IsTradable = false,
                Description = "A collectible item for quest completion.",
                ClassType = typeof(DbItemTemplate).FullName
            };

            // Save to database
            GameServer.Database.AddObject(template);
            return template;
        }

        private Tuple<int, int> DetermineCollectibleTypeAndCount()
        {
            // Randomly determine collectible type (1-4)
            int collectibleType = Util.Random(1, 4);
            
            // Determine count based on level range (3-6 items)
            int collectCount = Util.Random(3, 6);
            
            return new Tuple<int, int>(collectibleType, collectCount);
        }

        private bool GenerateStaticItems(GameNPC centerMob, int collectibleType, int collectCount)
        {
            try
            {
                Region region = WorldMgr.GetRegion(centerMob.CurrentRegionID);
                if (region == null) return false;

                // Update the template name based on type
                UpdateTemplateForType(collectibleType);

                // Generate 6-8 collectible spots around the center location
                int spotsToGenerate = Math.Max(collectCount + 2, 8); // At least 8 spots, or count + 2
                
                for (int i = 0; i < spotsToGenerate; i++)
                {
                    // Random position within 3000 units of center mob
                    int angle = Util.Random(0, 360);
                    int distance = Util.Random(1000, 3000);
                    
                    int x = centerMob.X + (int)(Math.Cos(angle * Math.PI / 180) * distance);
                    int y = centerMob.Y + (int)(Math.Sin(angle * Math.PI / 180) * distance);
                    int z = centerMob.Z;

                    // Create the collectible item
                    QuestCollectibleItem collectible = new QuestCollectibleItem();
                    collectible.CollectibleTemplate = CollectibleTemplate;
                    collectible.QuestCollectibleType = collectibleType;
                    collectible.SetAppearanceFromType();
                    
                    collectible.X = x;
                    collectible.Y = y;
                    collectible.Z = z;
                    collectible.Heading = (ushort)Util.Random(0, 4095);
                    collectible.CurrentRegionID = centerMob.CurrentRegionID;
                    collectible.Realm = eRealm.None;

                    // Save to database for persistence
                    collectible.SaveIntoDatabase();
                    
                    // Add to world
                    collectible.AddToWorld();
                    
                    GeneratedItems.Add(collectible);
                }

                Debug($"Generated {spotsToGenerate} collectible items of type {collectibleType}");
                return true;
            }
            catch (Exception ex)
            {
                Error($"Error generating static items: {ex.Message}");
                return false;
            }
        }

        private void UpdateTemplateForType(int collectibleType)
        {
            switch (collectibleType)
            {
                case 1: // Herbs
                    CollectibleTemplate.Name = "Medicinal Herbs";
                    CollectibleTemplate.Description = "Fresh herbs with healing properties.";
                    break;
                case 2: // Ore
                    CollectibleTemplate.Name = "Mineral Ore";
                    CollectibleTemplate.Description = "Valuable mineral ore from deep deposits.";
                    break;
                case 3: // Artifacts
                    CollectibleTemplate.Name = "Ancient Relic";
                    CollectibleTemplate.Description = "A mysterious artifact from ancient times.";
                    break;
                case 4: // Crystals
                    CollectibleTemplate.Name = "Energy Crystal";
                    CollectibleTemplate.Description = "A crystal pulsing with magical energy.";
                    break;
            }
            
            // Update in database
            GameServer.Database.SaveObject(CollectibleTemplate);
        }

        private GameNPC FindCenterMob(List<GameNPC> potentialStepEnemies, LevelRange levelRange)
        {
            potentialStepEnemies.Shuffle();

            var potentials = potentialStepEnemies.Where(a => 
                a.Level >= levelRange.Min && 
                a.Level <= levelRange.Max && 
                a.Realm == (byte)eRealm.None && 
                a.Name == a.Name.ToLower()
            ).ToList();

            foreach (GameNPC potential in potentials)
            {
                // Check global used mobs first
                if (QuestGen.IsMobNameUsed(potential.Name))
                {
                    Debug($"skip {potential.Name} -- already used globally FindCenterMob");
                    continue;
                }

                // Make sure there are enough nearby mobs to create a "camp" feeling
                List<GameNPC> nearbyMobs = potentialStepEnemies.Where(a => 
                    a.Name == potential.Name && 
                    a.GetDistanceTo(potential) < 2000
                ).ToList();

                if (nearbyMobs.Count >= 3) // At least 3 mobs nearby
                {
                    // Add the mob to global used list
                    QuestGen.AddUsedMobName(potential.Name);
                    return potential;
                }
            }

            // Fallback to any suitable mob
            var fallback = potentials.Where(a => !QuestGen.IsMobNameUsed(a.Name)).FirstOrDefault();
            if (fallback != null)
            {
                QuestGen.AddUsedMobName(fallback.Name);
            }
            return fallback;
        }

        public void CleanupGeneratedItems()
        {
            // Remove generated items from world and database if quest generation fails
            foreach (var item in GeneratedItems)
            {
                try
                {
                    item.RemoveFromWorld();
                    if (item.InternalID != null)
                    {
                        var dbMob = GameServer.Database.FindObjectByKey<DbMob>(item.InternalID);
                        if (dbMob != null)
                        {
                            GameServer.Database.DeleteObject(dbMob);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Error($"Error cleaning up generated item: {ex.Message}");
                }
            }
            
            // Clean up the item template
            if (CollectibleTemplate != null)
            {
                try
                {
                    GameServer.Database.DeleteObject(CollectibleTemplate);
                }
                catch (Exception ex)
                {
                    Error($"Error cleaning up collectible template: {ex.Message}");
                }
            }
            
            GeneratedItems.Clear();
        }
    }
} 