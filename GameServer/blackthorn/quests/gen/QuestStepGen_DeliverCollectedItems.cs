using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_DeliverCollectedItems : QuestStepGen
    {
        public DbMob TargetNPC { get; set; }
        public DbItemTemplate ItemToDeliver { get; set; }
        public int RequiredCount { get; set; } = 1;

        public QuestStepGen_DeliverCollectedItems(QuestGen questGen) : base(questGen)
        {
        }

        public QuestStepGen_DeliverCollectedItems(QuestGen questGen, DbItemTemplate itemToDeliver, int requiredCount) : base(questGen)
        {
            this.ItemToDeliver = itemToDeliver;
            this.RequiredCount = requiredCount;
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
        {
            this.ActionType = EPlayerAction.GiveItemToNPC;
            Debug($"DeliverCollectedItems step for item {ItemToDeliver?.Name}");

            if (ItemToDeliver == null)
            {
                Error($"No item to deliver specified");
                return null;
            }

            // Find the collect static item step to get the collection location
            var collectStep = currentSteps.OfType<QuestStepGen_CollectFromStaticItem>().FirstOrDefault();
            if (collectStep == null)
            {
                Error($"No collect static item step found - delivery step must come after collection step");
                return null;
            }

            // Use the collection area as reference for finding NPCs
            var collectionLocation = collectStep.GeneratedItems.FirstOrDefault();
            if (collectionLocation == null)
            {
                Error($"No collection location found");
                return null;
            }

            // Find a friendly NPC to give the items to
            TargetNPC = FindTargetNPC(collectionLocation, regionPotentialGiversNPCs);
            if (TargetNPC == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find suitable NPC to give collected items to");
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
            ExpMult = 1.5; // Delivery is moderate difficulty

            string description = $"Bring {RequiredCount} {ItemToDeliver.Name} to {TargetNPC.Name} in {targetGameZone.Description}!";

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

            // Create trigger for giving the collected items to the NPC
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{TargetNPC.Name}\" && args.Item.Id_nb == \"{ItemToDeliver.Id_nb}\" && args.Player.Inventory.CountItemTemplate(\"{ItemToDeliver.Id_nb}\", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) >= {RequiredCount}",
                    Target = TargetNPC.Name,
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
                        Data = $"{TargetNPC.Name} looks at you expectantly. \"Ah, you're here about the {ItemToDeliver.Name}! I'm still waiting for you to bring me {RequiredCount} of them. Come back when you have what I need!\""
                    }
                }
            });

            return DBStep;
        }

        private DbMob FindTargetNPC(QuestCollectibleItem collectionLocation, List<DbMob> regionPotentialGiversNPCs)
        {
            // Find NPCs in the same region as the collection area
            var sameRegionNPCs = regionPotentialGiversNPCs.Where(npc => npc.Region == collectionLocation.CurrentRegionID).ToList();
            
            if (sameRegionNPCs.Count == 0)
            {
                return null;
            }

            // Prefer NPCs that are at a reasonable distance from the collection area
            var sortedNPCs = sameRegionNPCs
                .Select(npc => new { 
                    NPC = npc, 
                    Distance = collectionLocation.GetDistanceTo(new Point3D(npc.X, npc.Y, npc.Z))
                })
                .Where(x => x.Distance > 2000 && x.Distance < 30000) // Not too close, not too far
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