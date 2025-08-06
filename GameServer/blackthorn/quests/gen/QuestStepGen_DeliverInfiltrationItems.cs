using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_DeliverInfiltrationItems : QuestStepGen
    {
        public DbMob TargetNPC { get; set; }
        public DbItemTemplate ItemToDeliver { get; set; }
        public int RequiredCount { get; set; } = 1;

        public QuestStepGen_DeliverInfiltrationItems(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.GiveItemToNPC;
            Debug($"DeliverInfiltrationItems step for item {ItemToDeliver?.Name}");

            if (ItemToDeliver == null)
            {
                Error($"No item to deliver specified");
                return null;
            }

            // Find the ground collection step to get the collection location
            var collectStep = currentSteps.OfType<QuestStepGen_CollectGroundItems>().FirstOrDefault();
            if (collectStep == null)
            {
                Error($"No ground collection step found - delivery step must come after collection step");
                return null;
            }

            // Find a friendly NPC to give the items to (preferably away from enemy territory)
            TargetNPC = FindTargetNPC(collectStep.TargetMob, questGiver);
            if (TargetNPC == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find suitable NPC to give infiltration items to");
                return null;
            }

            DbZone targetZone = QuestGen.GetZone(TargetNPC.Region, TargetNPC.X, TargetNPC.Y);
            if (targetZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for target NPC {TargetNPC.Region}");
                return null;
            }

            Zone targetGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == targetZone.ZoneID);
            if (targetGameZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find game zone for target NPC {TargetNPC.Region}");
                return null;
            }

            // Set experience multiplier for delivery step
            ExpMult = 2.0; // Higher reward for completing infiltration mission

            string description = $"Return to {TargetNPC.Name} in {targetGameZone.Description} and deliver the {RequiredCount} {ItemToDeliver.Name} you gathered during your infiltration mission!";

            int xOffset = TargetNPC.X - (targetZone.OffsetX * 8192);
            int yOffset = TargetNPC.Y - (targetZone.OffsetY * 8192);
            int zoneID = targetZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = (ushort)RequiredCount
            };

            // Create trigger for successfully delivering all items
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{TargetNPC.Name}\" && args.Item.Id_nb == \"{ItemToDeliver.Id_nb}\" && (args.Source as BTPlayer).Inventory.CountItemTemplate(\"{ItemToDeliver.Id_nb}\", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) >= {RequiredCount}",
                    Target = TargetNPC.Name,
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
                        Data = "TriggerResultHandler_RemoveInfiltration",
                        Data2 = ""
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.DestroyItem.ToString(),
                        Data = ItemToDeliver.Id_nb,
                        Data2 = RequiredCount.ToString()
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = $"Excellent work! Your infiltration mission was a complete success. The intelligence you gathered will be invaluable to our cause."
                    }
                }
            });

            // Create trigger for talking to the NPC without the required items
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = EPlayerAction.InteractWithNPC.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{TargetNPC.Name}\" && (args.Source as BTPlayer).Inventory.CountItemTemplate(\"{ItemToDeliver.Id_nb}\", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < {RequiredCount}",
                    Target = TargetNPC.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = $"I'm waiting for you to bring me {RequiredCount} {ItemToDeliver.Name} from your infiltration mission. The operation isn't complete until you deliver all the intelligence!"
                    }
                }
            });

            return DBStep;
        }

        private DbMob FindTargetNPC(GameNPC infiltrationTarget, GameNPC questGiver)
        {
            // Find NPCs in the same region as the infiltration target
            return null;
            //todo implement
            /*
            var sameRegionNPCs = regionPotentialGiversNPCs.Where(npc => npc.Region == infiltrationTarget.Region).ToList();
            
            if (sameRegionNPCs.Count == 0)
            {
                return null;
            }

            // Prefer NPCs that are at a safe distance from the infiltration area
            var sortedNPCs = sameRegionNPCs
                .Select(npc => new { 
                    NPC = npc, 
                    Distance = Math.Sqrt(Math.Pow(npc.X - infiltrationTarget.X, 2) + Math.Pow(npc.Y - infiltrationTarget.Y, 2))
                })
                .Where(x => x.Distance > 5000 && x.Distance < 50000) // Safe distance from enemy territory
                .OrderBy(x => x.Distance)
                .ToList();

            if (sortedNPCs.Count > 0)
            {
                return sortedNPCs.First().NPC;
            }

            // Fallback to any NPC in the region
            return sameRegionNPCs.OrderBy(x => Util.Random(1, 1000)).FirstOrDefault();*/
        }
    }
} 