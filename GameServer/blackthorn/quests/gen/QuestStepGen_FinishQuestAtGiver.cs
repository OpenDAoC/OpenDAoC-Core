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
    public class QuestStepGen_FinishQuestAtGiver : QuestStepGen
    {
        public QuestStepGen_FinishQuestAtGiver(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.InteractWithNPC;
            string locationDescription = questGiver.CurrentZone.Description;
            var nearestTown = questGiver.LocalTownController;


            if (nearestTown != null)
            {
                double distanceToTown = nearestTown.GetDistanceTo(new Point3D(questGiver.X, questGiver.Y, questGiver.Z));

                if (distanceToTown <= 10000) // Within 10k units of town
                {
                    locationDescription = nearestTown.Name;
                }
                else // Outside 10k units, show direction from town
                {
                    var townPoint = new Point2D(nearestTown.X, nearestTown.Y);
                    var killTargetPoint = new Point2D(questGiver.X, questGiver.Y);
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

            /*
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
            };*/
            string description = $"Talk to {questGiver.Name} {locationDescription} to finish this quest, or use /btmap";
            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = 0,
                YOffset = 0,
                ZoneID = 0,
                Dirty = true,
                RepeatNo = (ushort)1,
                StepType = (byte)DQRQuestGoal.GoalType.InteractFinish

            };

            /*
            this.DBTriggerXResults.Add(new GS.DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target.Name == \"{questGiver.Name}\"",
                    Target = questGiver.Name,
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
            });  */
            return DBStep;

        }

        EnemyToKill PickEnemyToKill(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, int maxRange, byte minLevel, byte maxLevel, LevelRange levelrange, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            // foreach (DbMob potential in potentialStepEnemies.Where(a => a.Level >= levelrange.Max - 1 && a.Level <= levelrange.Max))
            potentialStepEnemies.Shuffle();

            string checkType = "default";

            if (Util.Chance(30) && false) //boss
            {
                checkType = "boss";

                var bosses = potentialStepEnemies.Where(a => a.Level >= levelrange.Max - 1 && a.Level <= levelrange.Max && a.Realm == (byte)eRealm.None && a.Level >= minLevel && a.Level <= maxLevel && a.Name != a.Name.ToLower()).ToList();
                // bosses.Shuffle();

                Debug($"{levelrange.Min}>{levelrange.Max}: GOt {bosses.Count} bosses");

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
                        if (this.QuestGen.AllDbSteps.Exists(a => a.Description.Contains($" {potential.Name} ")))
                        {
                            continue;
                        }

                        // Add the mob to global used list
                        QuestGen.AddUsedMobName(potential.Name);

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

                var potentials = potentialStepEnemies.Where(a => a.Level >= levelrange.Min && a.Level <= levelrange.Max && a.Realm == (byte)eRealm.None && a.Level >= minLevel && a.Level <= maxLevel && a.Name == a.Name.ToLower()).ToList();
                potentials.Shuffle();
                //Debug($"potentials {potentials.ToList().Count} alrdy {stepNpcs.Count} in there :<");
                Debug($"{levelrange.Min}>{levelrange.Max}: GOt {potentials.Count} potentials ");
                foreach (GameNPC potential in potentials.OrderBy(a => a.GetDistanceTo(questGiver)))
                {

                    //     Console.WriteLine($"Checking {potential.Name} - already got {this.QuestGen.AllDbSteps.Count} total steps");

                    // Check global used mobs first
                    if (QuestGen.IsMobNameUsed(potential.Name) && !ignoreGlobalCheck)
                    {
                        Debug($"skip {potential.Name} -- already used globally PickEnemyToKillAH");
                        continue;
                    }

                    if (this.QuestGen.AllDbSteps.Exists(a => a.Description.Contains($" {potential.Name}s ")))
                    {
                        Debug($"skip {potential.Name} -- already exists");
                        continue;
                    }
                    if (currentSteps.Exists(a => a.DBStep.Description.Contains($" {potential.Name}s ")))
                    {
                        Debug($"skip {potential.Name} -- already exists in currentSteps");
                        continue;
                    }

                    // List<GameNPC> sameNamedPotentials = potential.GetNPCsInRadius(30000).Where(a => a.Name == potential.Name).ToList();
                    List<GameNPC> sameNamedPotentials = potentialStepEnemies.Where(a => a.Name == potential.Name && a.GetDistanceTo(potential) < (WorldMgr.VISIBILITY_DISTANCE * 4)).ToList();
                    if (sameNamedPotentials.Count < 6)
                    {
                        Debug($"snp fail: {sameNamedPotentials.Count} nearby for {potential.Name}");
                        continue;
                    }

                    // Add the mob to global used list
                    QuestGen.AddUsedMobName(potential.Name);

                    int count = Util.Random(5, 12);
                    if (potential.Level < 10)
                    {
                        count = Util.Random(3, 5);
                    }
                    if (potential.Level < 20)
                    {
                        count = Util.Random(4, 6);
                    }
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
