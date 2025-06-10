using DOL.Database;
using DOL.GS;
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

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<DbMob> potentialStepEnemies, List<DbMob> regionPotentialGiversNPCs)
        {
            this.ActionType = EPlayerAction.KillMob;
            Debug($"Killstep has {potentialStepEnemies.Count} potentialStepEnemies");

            EnemyToKill enemyToKill = PickEnemyToKill(currentSteps, potentialStepEnemies, QuestGen.MaxRange, QuestGen.MinLevel, QuestGen.MaxLevel, QuestGen.LevelRange);
            if (enemyToKill == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find enemytokill");
                return null;
            }
            int count = enemyToKill.Count;
            if (count == 1)
            {
                ExpMult = 3;
            }
            DbMob killTarget = enemyToKill.Mob;

            DbZone killTargetZone = QuestGen.GetZone(killTarget.Region, killTarget.X, killTarget.Y);
            if (killTargetZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for killtarget {killTarget.Region}");
                return null;
            }
            Zone killTargetGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == killTargetZone.ZoneID);

            if (killTargetZone == null)
            {
                Error($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find game zone for killtarget {killTarget.Region}");
                return null;
            }
            if (killTargetGameZone.IsRvR)
            {
                //Disable kill target quests in frontiers
                return null;
            }
            DbZone randomMobZone = QuestGen.GetZone(killTarget.Region, killTarget.X, killTarget.Y);
            if (randomMobZone == null)
            {
                Debug($"{QuestGen.LevelRange.Min}>{QuestGen.LevelRange.Max}: Can't find zone for randomMobZone {killTarget.Region}");
                return null;
            }
            byte questLevel = killTarget.Level;
            string description = "";
            int xOffset = 0;
            int yOffset = 0;
            int zoneID = 0;
            description = $"Slay {killTarget.Name}s in {killTargetGameZone.Description}!";
            if (count == 1)
            {
                description = $"Slay {killTarget.Name} in {killTargetGameZone.Description} count0!";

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
                RepeatNo = (ushort)count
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
            return DBStep;

        }

        EnemyToKill PickEnemyToKill(List<QuestStepGen> currentSteps, List<DbMob> potentialStepEnemies, int maxRange, byte minLevel, byte maxLevel, LevelRange levelrange)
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
                        if (this.QuestGen.AllDbSteps.Exists(a => a.Description.Contains($" {potential.Name} ")))
                        {
                            continue;
                        }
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
                foreach (DbMob potential in potentials)
                {

               //     Console.WriteLine($"Checking {potential.Name} - already got {this.QuestGen.AllDbSteps.Count} total steps");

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
                    List<DbMob> sameNamedPotentials = potentialStepEnemies.Where(a => a.Name == potential.Name && a.GetDistanceTo(potential) < (WorldMgr.VISIBILITY_DISTANCE * 4)).ToList();
                    if (sameNamedPotentials.Count < 6)
                    {
                        Debug($"snp fail: {sameNamedPotentials.Count} nearby for {potential.Name}");
                        continue;
                    }


                    int count = Util.Random(5, 12);
                    if (potential.Level < 10)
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
