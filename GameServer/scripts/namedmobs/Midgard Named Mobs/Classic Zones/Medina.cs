using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    public class Medina : GameGroupBoss
    {
        private static readonly List<int> _spawnedAtHealthPercents = new List<int>();
        private static int medinamult = 2;
        private static int fastspiders = 3;

        public Medina() : base()
        {
            DamageFactor = 1.5;
        }

        public override short MaxSpeedBase => (short)(191 * medinamult);
        public override int MaxHealth => 10000 + Level * 125;

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            int oldHealthPercent = HealthPercent;
            base.TakeDamage(source, damageType, damageAmount, criticalAmount);

            if (!IsAlive || (source is not GamePlayer && source is not GameSummonedPet))
                return;

            int newHealthPercent = HealthPercent;

            for (int healthThreshold = 90; healthThreshold >= 10; healthThreshold -= 10)
            {
                if (oldHealthPercent > healthThreshold && newHealthPercent <= healthThreshold && 
                    !_spawnedAtHealthPercents.Contains(healthThreshold))
                {
                    _spawnedAtHealthPercents.Add(healthThreshold);
                    SpawnMobs();
                    break;
                }
            }
        }

        private void SpawnMobs()
        {
            int mobCount = Util.Random(1, 5);

            string message = mobCount == 1 
                ? $"The great spider {Name} chittering calls, {mobCount} of her young emerge from the depths!"
                : $"With a piercing shriek, {Name} calls {mobCount} spiders to defend her web!";

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
            }

            for (int i = 0; i < mobCount; i++)
            {
                SpawnSingleMob();
            }
        }

        private void SpawnSingleMob()
        {
            var mob = new GameNPC();

            int distance = Util.Random(100, 300);
            double angle = Util.Random(0, 360) * Math.PI / 180;
            
            int spawnX = X + (int)(distance * Math.Cos(angle));
            int spawnY = Y + (int)(distance * Math.Sin(angle));

            mob.X = spawnX;
            mob.Y = spawnY;
            mob.Z = Z;
            mob.CurrentRegion = CurrentRegion;
            mob.Heading = (ushort)Util.Random(0, 4095);

            mob.Level = (byte)Util.Random(48, 50);
            mob.Realm = eRealm.None;

            string[] mobNames = {
                                    "Brood Guardian",
                                    "Web Stalker", 
                                    "Spider Warrior",
                                    "Arachnid Protector",
                                    "Medinas Brood"
                                };
            mob.Name = mobNames[Util.Random(0, mobNames.Length - 1)];
            
            ushort[] mobModels = { 59, 71, 60, 72, 117, 132, 453 };
            mob.Model = mobModels[Util.Random(0, mobModels.Length - 1)];
            mob.Size = (byte)Util.Random(70, 120);

            mob.PackageID = "MedinaSpawn";
            mob.Strength = (short)(mob.Level * 2);
            mob.Constitution = (short)(mob.Level * 2);
            mob.Dexterity = (short)(mob.Level * 2);
            mob.Quickness = (short)(mob.Level * 2);
            mob.Intelligence = (short)(mob.Level * 2);
            mob.Empathy = (short)(mob.Level * 2);
            mob.Piety = (short)(mob.Level * 2);
            mob.Charisma = (short)(mob.Level * 2);

            // fast spiders
            mob.MaxSpeedBase = (short)(191 * fastspiders);
            
            // Enable roaming behavior
            mob.RoamingRange = 500;

            StandardMobBrain brain = new StandardMobBrain();
            brain.AggroLevel = 100;
            brain.AggroRange = 1000;
            mob.SetOwnBrain(brain);

            mob.AddToWorld();
            mob.RespawnInterval = -1;
            (Brain as StandardMobBrain)?.RaidEncounter?.RegisterAdd(mob);

            if (this.Brain is StandardMobBrain medinaBrain && medinaBrain.HasAggro)
            {
                medinaBrain.AddAggroListTo(brain);
            }
            else
            {
                // If Medina doesn't have an aggro list, attack nearby players
                foreach (GamePlayer player in GetPlayersInRadius(1000))
                {
                    if (player.IsAlive && !player.IsStealthed)
                    {
                        brain.AddToAggroList(player, 1);
                    }
                }
            }

            // Start the removal timer with periodic checks
            new ECSGameTimer(mob, new ECSGameTimer.ECSTimerCallback(CheckMobRemoval), 30000);
        }

        private int CheckMobRemoval(ECSGameTimer timer)
        {
            if (timer.Owner is GameNPC mob && mob.IsAlive && mob.ObjectState == GameObject.eObjectState.Active)
            {
                // Check if mob has been out of combat for more than 2 minutes (120 seconds)
                if (!mob.InCombatInLast(120000))
                {
                    mob.RemoveFromWorld();
                    return 0;
                }
                
                // check every 30 seconds
                return 30000;
            }
            
            return 0;
        }

        public override void Die(GameObject killer)
        {
            // reset spawn list when Medina dies
            _spawnedAtHealthPercents.Clear();

            foreach (GameNPC npc in GetNPCsInRadius(2000))
            {
                if (npc != null && npc.IsAlive && 
                    npc.PackageID == "MedinaSpawn")
                {
                    npc.RemoveFromWorld();
                }
            }

            base.Die(killer);
        }

        public override bool AddToWorld()
        {
            // reset spawn list when Medina respawns
            _spawnedAtHealthPercents.Clear();
            this.Model = 453;
            
            return base.AddToWorld();
        }
    }
}
