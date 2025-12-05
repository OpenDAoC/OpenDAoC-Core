    using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_KillMob : QuestStepGen
    {
        public QuestStepGen_KillMob(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.KillMob;
            Debug($"Killstep has {potentialStepEnemies.Count} potentialStepEnemies");

            EnemyToKill enemyToKill = PickEnemyToKill(currentSteps, potentialStepEnemies, QuestGen.MaxRange, QuestGen.MinLevel, QuestGen.MaxLevel, QuestGen.LevelRange, ignoreGlobalCheck);
            if (enemyToKill == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find enemytokill");
                return null;
            }
            Debug($"KillMob #1");
            int count = enemyToKill.Count;
            if (count == 1)
            {
                ExpMult = 6;
            } else
            {
                ExpMult = enemyToKill.Count;
            }
 
            GameNPC killTarget = enemyToKill.Mob;
            if (killTarget.CurrentZone.IsDungeon)
            {
                ExpMult *= 2;
            }

            DbZone killTargetZone = QuestGen.GetZone(killTarget.CurrentRegionID, killTarget.X, killTarget.Y);
            if (killTargetZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for killtarget {killTarget.CurrentRegionID}");
                return null;
            }
            Debug($"KillMob #3");
            Zone killTargetGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == killTargetZone.ZoneID);

            if (killTargetZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find game zone for killtarget {killTarget.CurrentRegionID}");
                return null;
            }
            Debug($"KillMob #4");
            /*
            if (killTargetGameZone.IsRvR)
            {
                //Disable kill target quests in frontiers
                Debug($"KillMob zone {killTargetGameZone.Description} is rvr, skipping");
                return null;
            }*/
            DbZone randomMobZone = QuestGen.GetZone(killTarget.CurrentRegionID, killTarget.X, killTarget.Y);
            if (randomMobZone == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for randomMobZone {killTarget.CurrentRegionID}");
                return null;
            }
            Debug($"KillMob #6");
            byte questLevel = killTarget.Level;
            string description = "";
            int xOffset = 0;
            int yOffset = 0;
            int zoneID = 0;

            // Find the nearest town to provide better location context
            string locationDescription = killTargetGameZone.Description;
            var nearestTown = QuestGenTimer.FindNearestTownInfluenceController((ushort)killTarget.CurrentRegionID, killTarget.X, killTarget.Y, killTarget.Z);
            
            if (nearestTown != null)
            {
                double distanceToTown = nearestTown.GetDistanceTo(new Point3D(killTarget.X, killTarget.Y, killTarget.Z));
                
                if (distanceToTown <= 10000) // Within 10k units of town
                {
                    locationDescription = nearestTown.Name;
                }
                else // Outside 10k units, show direction from town
                {
                    var townPoint = new Point2D(nearestTown.X, nearestTown.Y);
                    var killTargetPoint = new Point2D(killTarget.X, killTarget.Y);
                    ushort heading = townPoint.GetHeading(killTargetPoint);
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

            // Create more engaging quest descriptions for multiple targets
            var multipleDescriptions = new[]
            {
                $"Eliminate {count} {killTarget.Name}s terrorizing {locationDescription}!",
                $"Hunt down and destroy {count} {killTarget.Name}s lurking {locationDescription}!",
                $"The {killTarget.Name}s {locationDescription} must be culled - slay {count} of them!",
                $"Venture {locationDescription} and put {count} {killTarget.Name}s to the sword!",
                $"Cleanse the area {locationDescription} of its {killTarget.Name} infestation - kill {count} of them!"
            };
            
            // Create more engaging quest descriptions for single targets  
            var singleDescriptions = new[]
            {
                $"A dangerous {killTarget.Name} stalks the lands {locationDescription} - eliminate this threat!",
                $"Hunt down the fearsome {killTarget.Name} that terrorizes {locationDescription}!",
                $"A powerful {killTarget.Name} has been spotted {locationDescription} - destroy it before it causes more havoc!",
                $"The notorious {killTarget.Name} {locationDescription} must be slain - prove your mettle!",
                $"Seek out and destroy the legendary {killTarget.Name} that haunts {locationDescription}!"
            };
            
            if (count == 1)
            {
                description = singleDescriptions[new Random().Next(singleDescriptions.Length)];
            }
            else
            {
                description = multipleDescriptions[new Random().Next(multipleDescriptions.Length)];
            }
            xOffset = killTarget.X - (randomMobZone.OffsetX * 8192);// * 65536);
            yOffset = killTarget.Y - (randomMobZone.OffsetY * 8192);// * 65536);
            zoneID = randomMobZone.ZoneID;
            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = (ushort)count,
                StepType = (byte)DQRQuestGoal.GoalType.Kill
            };
             
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{killTarget.Name}\"",
                    Target = killTarget.Name,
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
            potentialStepEnemies = potentialStepEnemies.Where(a => a.Name != killTarget.Name).ToList();
            if (QuestGen.FirstStepTarget == null)
            {
                QuestGen.FirstStepTarget = killTarget;
            }
            Debug($"KillMob #10");
            return DBStep;

        }

        EnemyToKill PickEnemyToKill(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, int maxRange, byte minLevel, byte maxLevel, LevelRange levelrange, bool ignoreGlobalCheck = false)
        {
            // foreach (DbMob potential in potentialStepEnemies.Where(a => a.Level >= levelrange.Max - 1 && a.Level <= levelrange.Max))
            potentialStepEnemies.Shuffle();

            string checkType = "default";
            var bosses = potentialStepEnemies.Where(a => a.Level >= levelrange.Max - 1 && a.Level <= levelrange.Max && a.Realm == (byte)eRealm.None && a.Level >= minLevel && a.Level <= maxLevel && a.IsNamed).ToList();

            if (Util.Chance(20) && bosses.Count > 0) //boss
            {
                checkType = "boss";

                 // bosses.Shuffle();

                Debug($"{levelrange.Min}>{levelrange.Max}: GOt {bosses.Count} bosses bossesssss");

                foreach (var potentialGrp in bosses.GroupBy(a => a.Name).Where(A => A.ToList().Count == 1))
                {
                    foreach (var potential in potentialGrp)
                    {
                        // Check global used mobs instead of just current quest steps
                        if (QuestGen.IsMobNameUsed(potential.Name) && !ignoreGlobalCheck)
                        {
                            Debug($"skip {potential.Name} -- already used globally PickEnemyToKill");
                            continue;
                        } 
                        
                        // Add the mob to global used list
                       // QuestGen.AddUsedMobName(potential.Name);
                        
                        return new EnemyToKill()
                        {
                            Mob = potential,
                            Count = 1
                        };
                    }
                }
            }
            else
            {
                checkType = "normal mobs";

                var potentials = potentialStepEnemies.Where(a => a.Level >= levelrange.Min && a.Level <= levelrange.Max && a.Realm == (byte)eRealm.None && a.Level >= minLevel && a.Level <= maxLevel && !a.IsNamed).ToList();
                potentials.Shuffle();
                //Debug($"potentials {potentials.ToList().Count} alrdy {stepNpcs.Count} in there :<");
                Debug($"{levelrange.Min}>{levelrange.Max}: GOt {potentials.Count} potentials ");
                foreach (GameNPC potential in potentials)
                {
                    if (QuestGen.IsMobNameUsed(potential.Name) && !ignoreGlobalCheck)
                    {
                        Debug($"skip {potential.Name} -- already used globally PickEnemyToKillAH  levelRs: {minLevel}-{maxLevel}");
                        continue;
                    }

                    /*
                    if (this.QuestGen.AllDbSteps.Exists(a => a.Description.Contains($" {potential.Name}s ")))
                    {
                        Debug($"skip {potential.Name} -- already exists");
                        continue;
                    }
                    if (currentSteps.Exists(a => a.DBStep.Description.Contains($" {potential.Name}s ")))
                    {
                        Debug($"skip {potential.Name} -- already exists in currentSteps");
                        continue;
                    }*/

                    // List<GameNPC> sameNamedPotentials = potential.GetNPCsInRadius(30000).Where(a => a.Name == potential.Name).ToList();
                    List<GameNPC> sameNamedPotentials = potentialStepEnemies.Where(a => a.Name == potential.Name && a.GetDistanceTo(potential) < (WorldMgr.VISIBILITY_DISTANCE * 6)).ToList();
                    if (sameNamedPotentials.Count < 10)
                    {
                        Debug($"snp fail: {sameNamedPotentials.Count} nearby for {potential.Name}");
                        continue;
                    }


                    int count = Util.Random(8, 11);
                    if (potential.Level < 10)
                    {
                        count = Util.Random(3, 5);
                    }
                    else if (potential.Level < 20)
                    {
                        count = Util.Random(6, 12);
                    }
                    else if (potential.Level < 30)
                    {
                        count = Util.Random(10, 15);
                    }
                    else if (potential.Level < 40)
                    {
                        count = Util.Random(12, 20);
                    } else
                    {
                        count = Util.Random(15, 30);
                    }
                        Debug($"GOT GOT GOT Got mob to kill! {potential.Name}");
                    return new EnemyToKill()
                    {
                        Mob = potential,
                        Count = count
                    };
                }
            }
            return null;
        }

    }
}
