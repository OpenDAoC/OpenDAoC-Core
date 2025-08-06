using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_UseInfiltrationPotion : QuestStepGen
    {
        public DbItemTemplate InfiltrationPotion { get; set; }
        public GameNPC TargetMob { get; set; }

        public QuestStepGen_UseInfiltrationPotion(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.UseItem;
            Debug($"UseInfiltrationPotion step starting generation");

            // Find a suitable mob to infiltrate
            TargetMob = FindInfiltrationTarget(potentialStepEnemies, QuestGen.LevelRange);
            if (TargetMob == null)
            {
                Debug($"Can't find suitable infiltration target for {QuestGen.LevelRange.Min}-{QuestGen.LevelRange.Max}");
                return null;
            }

            // Create infiltration potion
            InfiltrationPotion = CreateInfiltrationPotion(TargetMob);
            if (InfiltrationPotion == null)
            {
                Error($"Failed to create infiltration potion for {TargetMob.Name}");
                return null;
            }

            DbZone targetZone = QuestGen.GetZone(TargetMob.CurrentRegionID, TargetMob.X, TargetMob.Y);
            if (targetZone == null)
            {
                Error($"Can't find zone for target mob {TargetMob.CurrentRegionID}");
                return null;
            }

            string description = $"Use the {InfiltrationPotion.Name} to disguise yourself as a {TargetMob.Name} and infiltrate their territory.";
            this.ExpMult = 2.0;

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
                RepeatNo = 1
            };

            // Create trigger for using the infiltration potion
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Item.Id_nb == \"{InfiltrationPotion.Id_nb}\"",
                    Target = InfiltrationPotion.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.AdvanceQuestStep.ToString()
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.CustomClass.ToString(),
                        Data = "TriggerResultHandler_InfiltrationPotion",
                        Data2 = TargetMob.Model.ToString()
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.DestroyItem.ToString(),
                        Data = InfiltrationPotion.Id_nb
                    }
                }
            });

            if (QuestGen.FirstStepTarget == null)
            {
                QuestGen.FirstStepTarget = TargetMob;
            }

            return DBStep;
        }

        private GameNPC FindInfiltrationTarget(List<GameNPC> potentialStepEnemies, LevelRange levelRange)
        {
            potentialStepEnemies.Shuffle();

            var potentials = potentialStepEnemies.Where(a => 
                a.Level >= levelRange.Min && 
                a.Level <= levelRange.Max && 
                a.Realm == (byte)eRealm.None && 
                a.Name == a.Name.ToLower() &&
                !string.IsNullOrEmpty(a.Name) &&
                a.Model > 0 // Must have a valid model to infiltrate
            ).ToList();

            if (potentials.Count == 0)
            {
                return null;
            }

            return potentials.First();
        }

        private DbItemTemplate CreateInfiltrationPotion(GameNPC targetMob)
        {
            try
            {
                string itemId = "infiltration_potion_" + Guid.NewGuid().ToString("N")[..16];
                
                var template = new DbItemTemplate
                {
                    Id_nb = itemId,
                    Name = $"Potion of {targetMob.Name} Form",
                    Level = targetMob.Level,
                    Item_Type = (int)eInventorySlot.FirstBackpack,
                    Object_Type = (int)eObjectType.Magical,
                    Quality = 100,
                    Durability = 100,
                    MaxDurability = 100,
                    Weight = 1,
                    Model = 1375, // Potion model
                    Color = 0,
                    Price = 0,
                    PackageID = "QuestGenerated",
                    IsPickable = true,
                    IsDropable = false,
                    IsTradable = false,
                    Description = $"A magical potion that will temporarily transform you into a {targetMob.Name}. Use this to blend in with their kind.",
                    ClassType = typeof(DbItemTemplate).FullName
                };

                // Save to database
                GameServer.Database.AddObject(template);
                Debug($"Created infiltration potion: {template.Name} (ID: {template.Id_nb})");
                return template;
            }
            catch (Exception ex)
            {
                Error($"Error creating infiltration potion: {ex.Message}");
                return null;
            }
        }
    }
} 