using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_CollectGroundItems : QuestStepGen
    {
        public GameNPC TargetMob { get; set; }
        public DbItemTemplate InfiltrationPotion { get; set; }
        public List<DbItemTemplate> CollectedItems { get; set; } = new List<DbItemTemplate>();
        public List<QuestCollectibleItem> GeneratedGroundItems { get; set; } = new List<QuestCollectibleItem>();

        public QuestStepGen_CollectGroundItems(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.InteractWithObject;
            Debug($"CollectGroundItems step starting generation");

            if (TargetMob == null)
            {
                Error($"No target mob specified for ground item collection");
                return null;
            }

            // Generate collectible items specific to infiltration missions
            var collectibleInfo = DetermineInfiltrationCollectibles();
            int collectibleType = collectibleInfo.Item1;
            int collectCount = collectibleInfo.Item2;

            // Create the collectible item template
            DbItemTemplate collectibleTemplate = CreateCollectibleTemplate(collectibleType);
            if (collectibleTemplate == null)
            {
                Error($"Failed to create collectible template");
                return null;
            }

            CollectedItems.Add(collectibleTemplate);

            // Generate static items on the ground near the target mobs
            bool itemsGenerated = GenerateGroundItems(TargetMob, collectibleType, collectCount, collectibleTemplate);
            if (!itemsGenerated)
            {
                Error($"Failed to generate ground items near {TargetMob.Name}");
                return null;
            }

            DbZone targetZone = QuestGen.GetZone(TargetMob.CurrentRegionID, TargetMob.X, TargetMob.Y);
            if (targetZone == null)
            {
                Error($"Can't find zone for target mob {TargetMob.CurrentRegionID}");
                return null;
            }

            string description = $"While disguised, collect {collectCount} {collectibleTemplate.Name} from the ground near the {TargetMob.Name} camps. Be careful not to break your disguise!";
            this.ExpMult = 2.5;

            int xOffset = TargetMob.X - (targetZone.OffsetX * 8192);
            int yOffset = TargetMob.Y - (targetZone.OffsetY * 8192);
            int zoneID = targetZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = (ushort)collectCount
            };

            // Create trigger for collecting the infiltration items
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target is QuestCollectibleItem && ((QuestCollectibleItem)args.Target).CollectibleTemplate.Id_nb == \"{collectibleTemplate.Id_nb}\" && (args.Source as BTPlayer).TempProperties.Has(\"InfiltrationDisguise\")",
                    Target = "InfiltrationCollectible",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.GiveItem.ToString(),
                        Data = collectibleTemplate.Id_nb
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.AdvanceQuestStep.ToString()
                    }
                }
            });

            // Create trigger to warn if player tries to collect without disguise
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target is QuestCollectibleItem && ((QuestCollectibleItem)args.Target).CollectibleTemplate.Id_nb == \"{collectibleTemplate.Id_nb}\" && !(args.Source as BTPlayer).TempProperties.Has(\"InfiltrationDisguise\")",
                    Target = "InfiltrationCollectible",
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = "You need to be disguised to safely collect these items! The creatures would attack you if they saw your true form."
                    }
                }
            });

            return DBStep;
        }

        private Tuple<int, int> DetermineInfiltrationCollectibles()
        {
            // For infiltration missions, use specific types
            int collectibleType = Util.Random(1, 4); // 1=intel docs, 2=supplies, 3=artifacts, 4=weapons
            int collectCount = Util.Random(3, 6); // Need 3-6 items
            
            return new Tuple<int, int>(collectibleType, collectCount);
        }

        private DbItemTemplate CreateCollectibleTemplate(int collectibleType)
        {
            try
            {
                string itemId = "infiltration_collectible_" + Guid.NewGuid().ToString("N")[..16];
                
                var template = new DbItemTemplate
                {
                    Id_nb = itemId,
                    Level = TargetMob.Level,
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
                    ClassType = typeof(DbItemTemplate).FullName
                };

                // Set name, description and model based on type
                switch (collectibleType)
                {
                    case 1: // Intelligence documents
                        template.Name = "Intelligence Document";
                        template.Description = "A secret document containing valuable intelligence information.";
                        template.Model = 499; // Scroll model
                        break;
                    case 2: // Supplies
                        template.Name = "Supply Cache";
                        template.Description = "A hidden cache of supplies left by enemy forces.";
                        template.Model = 1305; // Box model
                        break;
                    case 3: // Artifacts
                        template.Name = "Enemy Artifact";
                        template.Description = "A mysterious artifact of enemy origin.";
                        template.Model = 1308; // Artifact model
                        break;
                    case 4: // Weapons
                        template.Name = "Enemy Weapon";
                        template.Description = "A weapon dropped by enemy forces.";
                        template.Model = 1309; // Weapon model
                        break;
                    default:
                        template.Name = "Infiltration Item";
                        template.Description = "An item gathered during your infiltration mission.";
                        template.Model = 1311;
                        break;
                }

                // Save to database
                GameServer.Database.AddObject(template);
                Debug($"Created infiltration collectible: {template.Name} (ID: {template.Id_nb})");
                return template;
            }
            catch (Exception ex)
            {
                Error($"Error creating collectible template: {ex.Message}");
                return null;
            }
        }

        private bool GenerateGroundItems(GameNPC centerMob, int collectibleType, int collectCount, DbItemTemplate collectibleTemplate)
        {
            try
            {
                Region region = WorldMgr.GetRegion(centerMob.CurrentRegionID);
                if (region == null) return false;

                // Generate items in a radius around the center mob location
                int baseRadius = 1000; // 1000 units radius
                
                for (int i = 0; i < collectCount; i++)
                {
                    // Generate random position around the center mob
                    double angle = Util.Random(0, 360) * Math.PI / 180;
                    int distance = Util.Random(200, baseRadius);
                    
                    int x = centerMob.X + (int)(Math.Cos(angle) * distance);
                    int y = centerMob.Y + (int)(Math.Sin(angle) * distance);
                    int z = centerMob.Z;

                    // Create the collectible item
                    QuestCollectibleItem groundItem = new QuestCollectibleItem()
                    {
                        CollectibleTemplate = collectibleTemplate,
                        QuestCollectibleType = collectibleType,
                        X = x,
                        Y = y,
                        Z = z,
                        CurrentRegionID = centerMob.CurrentRegionID,
                        Heading = (ushort)Util.Random(0, 4095),
                        Model = (ushort)collectibleTemplate.Model,
                        Name = collectibleTemplate.Name
                    };

                    groundItem.SetAppearanceFromType();
                    groundItem.AddToWorld();
                    
                    GeneratedGroundItems.Add(groundItem);
                    Debug($"Generated ground item {i + 1}/{collectCount}: {groundItem.Name} at ({x}, {y}, {z})");
                }

                return true;
            }
            catch (Exception ex)
            {
                Error($"Error generating ground items: {ex.Message}");
                return false;
            }
        }
    }
} 