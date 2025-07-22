using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_DeliverItem : QuestStepGen
    {
        public DbMob TargetNPC { get; set; }
        public DbItemTemplate ItemToDeliver { get; set; }

        public QuestStepGen_DeliverItem(QuestGen questGen) : base(questGen)
        {
        }

        public QuestStepGen_DeliverItem(QuestGen questGen, DbMob sourceMob, DbItemTemplate itemToDeliver) : base(questGen)
        {
            this.ItemToDeliver = itemToDeliver;
            // We'll find the target NPC based on the source mob location
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<DbMob> potentialStepEnemies, DbMob questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.GiveItemToNPC;
            Debug($"DeliverItem step for item {ItemToDeliver?.Name}");

            if (ItemToDeliver == null)
            {
                Error($"No item to deliver specified");
                return null;
            }

            // Find the collect loot step to get the source mob
            var collectStep = currentSteps.OfType<QuestStepGen_CollectLoot>().FirstOrDefault();
            if (collectStep == null)
            {
                Error($"No collect loot step found - delivery step must come after collection step");
                return null;
            }

            DbMob sourceMob = collectStep.SourceMob;

            // Find a friendly NPC to give the item to
            TargetNPC = null;// FindTargetNPC(sourceMob, regionPotentialGiversNPCs);
            if (TargetNPC == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find suitable NPC to give item to");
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
            ExpMult = 1.0; // Delivery is standard difficulty

            // Find the nearest town to provide better location context
            string locationDescription = targetGameZone.Description;
            var nearestTown = DynamicQuestGenService.FindNearestTownInfluenceController((ushort)TargetNPC.Region, TargetNPC.X, TargetNPC.Y, TargetNPC.Z);
            
            if (nearestTown != null)
            {
                double distanceToTown = nearestTown.GetDistanceTo(new Point3D(TargetNPC.X, TargetNPC.Y, TargetNPC.Z));
                
                if (distanceToTown <= 10000) // Within 10k units of town
                {
                    locationDescription = $"in {nearestTown.Name}";
                }
                else // Outside 10k units, show direction from town
                {
                    var townPoint = new Point2D(nearestTown.X, nearestTown.Y);
                    var targetNPCPoint = new Point2D(TargetNPC.X, TargetNPC.Y);
                    ushort heading = townPoint.GetHeading(targetNPCPoint);
                    string direction = DynamicQuestGenService.GetDirectionFromHeading(heading);
                    
                    // Add distance descriptor based on distance from town
                    string distanceDescriptor = "";
                    if (distanceToTown < 20000) // Under 20k = close
                    {
                        distanceDescriptor = "close ";
                    }
                    else if (distanceToTown < 30000) // Under 30k = nearby
                    {
                        distanceDescriptor = "nearby ";
                    }
                    else // Over 30k = far
                    {
                        distanceDescriptor = "far ";
                    }
                    
                    locationDescription = $"{distanceDescriptor}to the {direction} of {nearestTown.Name}";
                }
            }
            else
            {
                locationDescription = $"in {targetGameZone.Description}";
            }

            string description = $"Bring the {ItemToDeliver.Name} to {TargetNPC.Name} {locationDescription}!";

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
                RepeatNo = 1, // Only need to deliver one item, 
          
            };

            // Create trigger for talking to the NPC without the required item
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = EPlayerAction.InteractWithNPC.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{TargetNPC.Name}\" && (args.Source as BTPlayer).Inventory.CountItemTemplate(\"{ItemToDeliver.Id_nb}\", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < 1",
                    Target = TargetNPC.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = $"Ah, you're here about the {ItemToDeliver.Name}! I'm still waiting for you to bring it to me. Come back when you have what I need!"
                    }
                }
            });

            // Create trigger for giving the item to the NPC
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{TargetNPC.Name}\" && args.Item.Id_nb == \"{ItemToDeliver.Id_nb}\"",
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
                        Type = ETriggerResult.DestroyItem.ToString(),
                        Data = ItemToDeliver.Id_nb
                    }
                }
            });

            return DBStep;
        }

        private DbMob FindTargetNPC(DbMob sourceMob, DbMob questGiver)
        {
            // Find NPCs in the same region as the source mob
            var sameRegionNPCs = new List<DbMob>();// regionPotentialGiversNPCs.Where(npc => npc.Region == sourceMob.Region).ToList();
            
            if (sameRegionNPCs.Count == 0)
            {
                return null;
            }

            // Prefer NPCs that are relatively close but not too close to the source mob
            var sortedNPCs = sameRegionNPCs
                .Select(npc => new { 
                    NPC = npc, 
                    Distance = sourceMob.GetDistanceTo(npc) 
                })
                .Where(x => x.Distance > 5000 && x.Distance < 50000) // Not too close, not too far
                .OrderBy(x => x.Distance)
                .ToList();

            if (sortedNPCs.Count > 0)
            {
                return sortedNPCs.First().NPC;
            }

            // Fallback to any NPC in the region
            return sameRegionNPCs.OrderBy(x => Util.Random(1, 1000)).FirstOrDefault();
        }
    }
} 