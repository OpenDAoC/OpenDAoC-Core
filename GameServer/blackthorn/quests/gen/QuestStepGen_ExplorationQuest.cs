using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Multi-step quest generator for exploration quests:
    /// Step 1: Enter an ExplorationAreaControllerNPC area
    /// Step 2: Use /search command in the area
    /// Step 3: Report back to an NPC with findings
    /// </summary>
    public class QuestStepGen_ExplorationQuest : QuestStepGen
    {
        public QuestStepGen_ExplorationQuest(QuestGen questGen) : base(questGen)
        {
        }

        public ExplorationAreaControllerNPC TargetArea { get; set; }
        public DbMob ReportBackNPC { get; set; }

        /// <summary>
        /// Generate the first step - enter the exploration area
        /// </summary>
        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.EnterNPCArea;
            Debug($"ExplorationQuest step 1 starting generation");

            // Find a suitable exploration area
            var explorationArea = FindSuitableExplorationArea(QuestGen.LevelRange);
            if (explorationArea == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find suitable exploration area");
                return null;
            }

            TargetArea = explorationArea;

            DbZone areaZone = QuestGen.GetZone(TargetArea.CurrentRegionID, TargetArea.X, TargetArea.Y);
            if (areaZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for exploration area {TargetArea.CurrentRegionID}");
                return null;
            }

            Zone areaGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == areaZone.ZoneID);
            if (areaGameZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find game zone for exploration area {TargetArea.CurrentRegionID}");
                return null;
            }

            if (areaGameZone.IsRvR)
            {
                // Disable exploration quests in RvR areas
                return null;
            }

            // Set experience multiplier for exploration step
            ExpMult = 2.0; // Exploration gives good experience

            // Find the nearest town to provide better location context
            string locationDescription = areaGameZone.Description;
            var nearestTown = DynamicQuestGenService.FindNearestTownInfluenceController((ushort)TargetArea.CurrentRegionID, TargetArea.X, TargetArea.Y, TargetArea.Z);
            
            if (nearestTown != null)
            {
                double distanceToTown = nearestTown.GetDistanceTo(new Point3D(TargetArea.X, TargetArea.Y, TargetArea.Z));
                
                if (distanceToTown <= 10000) // Within 10k units of town
                {
                    locationDescription = nearestTown.Name;
                }
                else // Outside 10k units, show direction from town
                {
                    var townPoint = new Point2D(nearestTown.X, nearestTown.Y);
                    var areaPoint = new Point2D(TargetArea.X, TargetArea.Y);
                    ushort heading = townPoint.GetHeading(areaPoint);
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

            // Create engaging quest descriptions for exploration
            var descriptions = new[]
            {
                $"Travel to the mysterious area known as {TargetArea.Name} {locationDescription} and begin your exploration!",
                $"Journey to {TargetArea.Name} {locationDescription} - strange reports have been coming from that region!",
                $"Venture into the unexplored territory of {TargetArea.Name} {locationDescription} to investigate recent disturbances!",
                $"Seek out the enigmatic location called {TargetArea.Name} {locationDescription} and discover what secrets it holds!",
                $"Locate and enter the area known as {TargetArea.Name} {locationDescription} - your reconnaissance mission begins there!"
            };
            
            string description = descriptions[new Random().Next(descriptions.Length)];

            int xOffset = TargetArea.X - (areaZone.OffsetX * 8192);
            int yOffset = TargetArea.Y - (areaZone.OffsetY * 8192);
            int zoneID = areaZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = 1
            };

            // Create trigger for entering the area
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Area != null && args.Area.Name == \"{TargetArea.Name}\"",
                    Target = TargetArea.Name,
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
                // Use a dummy mob for the area location - create a temporary one for quest generation
                QuestGen.FirstStepTarget = new GameNPC()
                {
                    Name = TargetArea.Name,
                    Level = (byte)((QuestGen.LevelRange.Min + QuestGen.LevelRange.Max) / 2),
                    CurrentRegionID = TargetArea.CurrentRegionID,
                    X = TargetArea.X,
                    Y = TargetArea.Y,
                    Z = TargetArea.Z,
                    InternalID = TargetArea.InternalID
                };
            }

            return DBStep;
        }

        /// <summary>
        /// Generate the second step - use /search command
        /// </summary>
        public DBRewardQuestStep GenerateSearchStep()
        {
            var searchDescriptions = new[]
            {
                $"Now that you've reached {TargetArea.Name}, use the /search command to thoroughly investigate the area for hidden clues!",
                $"Conduct a detailed search of {TargetArea.Name} using the /search command - there may be evidence of recent activity!",
                $"Use your investigative skills and the /search command to examine {TargetArea.Name} for anything suspicious or valuable!",
                $"Search {TargetArea.Name} methodically with the /search command to uncover whatever secrets this place holds!",
                $"The exploration continues - use /search to scour {TargetArea.Name} for important discoveries!"
            };

            string description = searchDescriptions[new Random().Next(searchDescriptions.Length)];

            DbZone areaZone = QuestGen.GetZone(TargetArea.CurrentRegionID, TargetArea.X, TargetArea.Y);
            int xOffset = TargetArea.X - (areaZone.OffsetX * 8192);
            int yOffset = TargetArea.Y - (areaZone.OffsetY * 8192);

            var searchStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = areaZone.ZoneID,
                Dirty = true,
                RepeatNo = 1
            };

            return searchStep;
        }

        /// <summary>
        /// Generate the third step - report back to NPC
        /// </summary>
        public DBRewardQuestStep GenerateReportBackStep(DbMob reportNPC)
        {
            ReportBackNPC = reportNPC;

            var reportDescriptions = new[]
            {
                $"Return to {reportNPC.Name} and provide a full report of your exploration and search of {TargetArea.Name}!",
                $"Bring your findings from {TargetArea.Name} back to {reportNPC.Name} - they're waiting for your reconnaissance report!",
                $"Report back to {reportNPC.Name} with details of what you discovered during your investigation of {TargetArea.Name}!",
                $"Complete your mission by delivering your exploration report of {TargetArea.Name} to {reportNPC.Name}!",
                $"Share the results of your search at {TargetArea.Name} with {reportNPC.Name} to conclude this important mission!"
            };

            string description = reportDescriptions[new Random().Next(reportDescriptions.Length)];

            DbZone npcZone = QuestGen.GetZone(reportNPC.Region, reportNPC.X, reportNPC.Y);
            int xOffset = reportNPC.X - (npcZone.OffsetX * 8192);
            int yOffset = reportNPC.Y - (npcZone.OffsetY * 8192);

            var reportStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = npcZone.ZoneID,
                Dirty = true,
                RepeatNo = 1
            };

            return reportStep;
        }

        /// <summary>
        /// Create triggers for the search step
        /// </summary>
        public GS.DBTriggerXResults CreateSearchTriggers()
        {
            return new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = EPlayerAction.UseCommand.GetStringValue(),
                    CustomActionPredicate = $"args => args.Command.ToLower() == \"search\"",
                    Target = "search",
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
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = $"You have thoroughly searched {TargetArea.Name} and made some interesting discoveries!"
                    }
                }
            };
        }

        /// <summary>
        /// Create triggers for the report back step
        /// </summary>
        public GS.DBTriggerXResults CreateReportBackTriggers()
        {
            return new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = EPlayerAction.InteractWithNPC.GetStringValue(),
                    CustomActionPredicate = $"args => args.NPC != null && args.NPC.Name == \"{ReportBackNPC.Name}\"",
                    Target = ReportBackNPC.Name,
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
                        Type = ETriggerResult.SayToPlayer.ToString(),
                        Data = $"You have successfully reported your findings from {TargetArea.Name} to {ReportBackNPC.Name}!"
                    }
                }
            };
        }

        private ExplorationAreaControllerNPC FindSuitableExplorationArea(LevelRange levelRange)
        {
            // Get all exploration areas from the world
            var allAreas = WorldMgr.GetNPCsByType(typeof(ExplorationAreaControllerNPC), QuestGen.Region.ID)
                .Cast<ExplorationAreaControllerNPC>()
                .ToList();

            if (allAreas.Count == 0)
            {
                Debug($"No exploration areas found in region {QuestGen.Region.ID}");
                return null;
            }

            // Filter areas suitable for the level range
            var suitableAreas = allAreas.Where(area => 
            {
                // Check if area name is already used in current quest steps
                if (QuestGen.AllDbSteps.Exists(step => step.Description.Contains(area.Name)))
                {
                    return false;
                }

                // Ensure area has a valid name
                if (string.IsNullOrEmpty(area.Name))
                {
                    return false;
                }

                // You might want to add level-based filtering here if areas have level requirements
                return true;
            }).ToList();

            if (suitableAreas.Count == 0)
            {
                Debug($"No suitable exploration areas found for level range {levelRange.Min}-{levelRange.Max}");
                return null;
            }

            // Return a random suitable area
            return suitableAreas[new Random().Next(suitableAreas.Count)];
        }
    }
} 