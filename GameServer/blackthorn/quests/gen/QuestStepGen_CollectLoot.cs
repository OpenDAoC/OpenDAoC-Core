using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_CollectLoot : QuestStepGen
    {
        public QuestStepGen_CollectLoot(QuestGen questGen) : base(questGen)
        {
        }

        public GameNPC SourceMob { get; set; }
        public DbItemTemplate LootItem { get; set; }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.LootItem;
            Debug($"CollectLoot step has {potentialStepEnemies.Count} potentialStepEnemies");

            // Find a mob that has loot
            var mobWithLoot = FindMobWithLoot(currentSteps, potentialStepEnemies, QuestGen.LevelRange);
            if (mobWithLoot == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find mob with suitable loot");
                return null;
            }

            SourceMob = mobWithLoot.Item1;
            LootItem = mobWithLoot.Item2;

            DbZone sourceZone = QuestGenBase.GetZone(SourceMob.CurrentRegionID, SourceMob.X, SourceMob.Y);
            if (sourceZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for source mob {SourceMob.CurrentRegionID}");
                return null;
            }

            Zone sourceGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == sourceZone.ZoneID);
            if (sourceGameZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find game zone for source mob {SourceMob.CurrentRegionID}");
                return null;
            }

            if (sourceGameZone.IsRvR)
            {
                // Disable loot collection quests in frontiers
                return null;
            }

            // Set experience multiplier for collection step
            ExpMult = 5; // Collection is more challenging than simple kill

            byte questLevel = SourceMob.Level;

            // Find the nearest town to provide better location context
            string locationDescription = sourceGameZone.Description;
            var nearestTown = DynamicQuestGenService.FindNearestTownInfluenceController((ushort)SourceMob.CurrentRegionID, SourceMob.X, SourceMob.Y, SourceMob.Z);
            
            if (nearestTown != null)
            {
                double distanceToTown = nearestTown.GetDistanceTo(new Point3D(SourceMob.X, SourceMob.Y, SourceMob.Z));
                
                if (distanceToTown <= 10000) // Within 10k units of town
                {
                    locationDescription = nearestTown.Name;
                }
                else // Outside 10k units, show direction from town
                {
                    var townPoint = new Point2D(nearestTown.X, nearestTown.Y);
                    var sourceMobPoint = new Point2D(SourceMob.X, SourceMob.Y);
                    ushort heading = townPoint.GetHeading(sourceMobPoint);
                    string direction = BTUtils.GetDirectionFromHeading(heading);
                    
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

            // Create more engaging quest descriptions based on item quantity
            string[] descriptions;
            
            if (LootItem.PackSize > 1)
            {
                // Multiple items - use plural descriptions
                descriptions = new[]
                {
                    $"Hunt down {SourceMob.Name}s lurking {locationDescription} and retrieve their {LootItem.Name}!",
                    $"The {SourceMob.Name}s {locationDescription} possess the {LootItem.Name} you need - slay them and collect it!",
                    $"Venture {locationDescription} and eliminate {SourceMob.Name}s to obtain the required {LootItem.Name}!",
                    $"Track down {SourceMob.Name}s {locationDescription} and gather the {LootItem.Name} from their remains!",
                    $"The {LootItem.Name} needed for your task can only be found on {SourceMob.Name}s {locationDescription}!"
                };
            }
            else
            {
                // Single item - use singular descriptions
                descriptions = new[]
                {
                    $"Hunt down the {SourceMob.Name} lurking {locationDescription} and retrieve the {LootItem.Name}!",
                    $"A {SourceMob.Name} {locationDescription} possesses the {LootItem.Name} you need - slay it and collect it!",
                    $"Venture {locationDescription} and eliminate a {SourceMob.Name} to obtain the required {LootItem.Name}!",
                    $"Track down a {SourceMob.Name} {locationDescription} and gather the {LootItem.Name} from its remains!",
                    $"The {LootItem.Name} needed for your task can only be found on a {SourceMob.Name} {locationDescription}!"
                };
            }
            
            string description = descriptions[new Random().Next(descriptions.Length)];

            int xOffset = SourceMob.X - (sourceZone.OffsetX * 8192);
            int yOffset = SourceMob.Y - (sourceZone.OffsetY * 8192);
            int zoneID = sourceZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = 1 // Only need one item
            };

            // Create trigger for looting the required item
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Item.Id_nb == \"{LootItem.Id_nb}\"",
                    Target = SourceMob.Name,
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

            // Create trigger for damaging the source mob - adds immersive combat dialogue
            var combatMessages = new[]
            {
                $"You'll never take my {LootItem.Name} while I still draw breath!",
                $"My precious {LootItem.Name} will die with me before I let you have it!",
                $"That {LootItem.Name} you seek? You'll have to pry it from my cold, dead fingers!",
                $"This {LootItem.Name} is mine! Over my dead body will you claim it!",
                $"You want my {LootItem.Name}? Then you'll have to kill me for it!",
                $"My {LootItem.Name} stays with me until my final breath - come and take it!",
                $"Think you can just waltz in and take my {LootItem.Name}? Think again!",
                $"The only way you're getting my {LootItem.Name} is if you finish what you started!",
                $"My {LootItem.Name} and I are bound together - death is the only separator!",
                $"You'll find my {LootItem.Name} much harder to take when I'm still using it against you!"
            };

            var randomMessage = combatMessages[new Random().Next(combatMessages.Length)];
            var cooldownDuration = new Random().Next(30, 90); // 5-15 seconds

            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = EPlayerAction.DamageEnemy.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target != null && args.Target.Name != null && args.Target.Name.ToLower() == \"{SourceMob.Name.ToLower()}\"",
                    Target = SourceMob.Name,
                    AllowAdd = true,
                    Chance = 25,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.CooldownTrigger.ToString(),
                        Data = cooldownDuration.ToString()
                    },
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.NPCSay.ToString(),
                        Data = randomMessage
                    }
                }
            });

            if (QuestGen.FirstStepTarget == null)
            {
                QuestGen.FirstStepTarget = SourceMob;
            }

            return DBStep;
        }

        private Tuple<GameNPC, DbItemTemplate> FindMobWithLoot(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, LevelRange levelrange)
        {
            potentialStepEnemies.Shuffle();

            var potentials = potentialStepEnemies.Where(a => 
                a.Level >= levelrange.Min && 
                a.Level <= levelrange.Max && 
                a.Realm == (byte)eRealm.None && 
                a.Name == a.Name.ToLower()
            ).ToList();

            foreach (GameNPC potential in potentials)
            {
                // Check global used mobs first
                if (QuestGenBase.IsMobNameUsed(potential.Name))
                {
                    Debug($"skip {potential.Name} -- already used globally");
                    continue;
                }

                // Skip if this mob is already used in other steps
                if (currentSteps.Exists(a => a.DBStep.Description.Contains($" {potential.Name}s ") || a.DBStep.Description.Contains($" {potential.Name} ")))
                {
                    Debug($"skip {potential.Name} -- already exists in currentSteps");
                    continue;
                }

                // Get the mob's loot list
                string lootListId = !string.IsNullOrEmpty(potential.LootListID) ? potential.LootListID : potential.Name.ToLower();
                var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId);
                
                if (lootList == null || lootList.Count == 0)
                {
                    Debug($"No loot found for {potential.Name}");
                    continue;
                }

                // Find a suitable item from the loot list
                var suitableLoot = FindSuitableLootItem(lootList.Values, currentSteps);
                if (suitableLoot != null)
                {
                    // Add the mob to global used list
                    QuestGenBase.AddUsedMobName(potential.Name);
                    return new Tuple<GameNPC, DbItemTemplate>(potential, suitableLoot);
                }
            }

            return null;
        }

        private DbItemTemplate FindSuitableLootItem(IEnumerable<DbLootTemplate> lootTemplates, List<QuestStepGen> currentSteps)
        {
            foreach (var lootTemplate in lootTemplates.OrderByDescending(l => l.Chance))
            {
                DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                
                if (item == null) continue;

                // Skip if this item is already used in another quest step
                if (currentSteps.Exists(a => a.DBStep.Description.Contains(item.Name)))
                {
                    continue;
                }

                // Prefer items with higher drop chance and reasonable value
                if (lootTemplate.Chance >= 20 && item.Price > 0)
                {
                    return item;
                }
            }

            // If no high-chance items found, try any item
            foreach (var lootTemplate in lootTemplates)
            {
                DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                
                if (item == null) continue;

                // Skip if this item is already used in another quest step
                if (currentSteps.Exists(a => a.DBStep.Description.Contains(item.Name)))
                {
                    continue;
                }

                return item;
            }

            return null;
        }


    }
} 