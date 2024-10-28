using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using log4net.Layout;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DOL.GS.Scripts
{
    public class DeadBodyLoot : GameNPC
    {
        private bool interactedWithBody = false;
        private object _lock = new();
        
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
            {
                return false;
            }
            
            lock (_lock)
            {
                if (!interactedWithBody)
                {
                    InteractWithGameLivingObject(player);
                }
            }  

            return true;
        }


        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text)) return false;
            if (!(source is GamePlayer player)) return false;

            return true;
        }

        public override bool AddToWorld()
        {
            string[] nameBody = ["Fedrian", "Ralph", "Zyf", "Thalric", "Aeloria", "Caelum", "Maelis", "Vorath", "Eldric"];
            Random ranName = new Random();
            int iName = ranName.Next(nameBody.Length);
            Name = "Remains of " + nameBody[iName];
            Flags = eFlags.PEACE;
            lock (_lock)
            {
                interactedWithBody = false;
            }
            
            string[] guildBody = ["Soldier", "Guardian", "Peasant", "Throne Guard", "Warder", "Knight", "Defender", "Crusader", "Protector"];
            Random ranGuild = new Random();
            int iGuild = ranGuild.Next(guildBody.Length);
            GuildName = "Fallen " + guildBody[iGuild];
            CurrentSpeed = 0;
            ushort[] IDAlb = { 1946, 1947, 2066, 2262 };
            Random ran = new Random();
            int index = ran.Next(IDAlb.Length);
            Model = IDAlb[index];
            SetOwnBrain(new StandardMobBrain());
            RespawnInterval = 10000;
            
            // loot reward comes from interaction
            
            return base.AddToWorld();
        }

        public void SendReply(GamePlayer player, string msg)
        {
            player.Out.SendMessage(msg, eChatType.CT_Merchant, eChatLoc.CL_PopupWindow);
        }

        public void InteractWithGameLivingObject(GamePlayer player)
        {
            lock (_lock)
            {
                if (!interactedWithBody)
                {
                    interactedWithBody = true;
                }
                else
                {
                    return;
                }
            }
            int possibleInteraction = Util.Random(0, 7);

            if (player.Level <= Level - 10)
            {
                new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => SpawnRitual(timer, player)), 500);
                new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(3500, 4000));
            }
            else
            {
                switch (possibleInteraction)
                {
                    case 0:
                        //Spawn Zombie
                        Flags ^= eFlags.PEACE;
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => SpawnRitual(timer, player)), 500);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => CastDisease(timer, player)), 1000);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(3500, 4000));
                        break;
                    case 1:
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(2500, 3000));
                        break;
                    case 2:
                        Flags ^= eFlags.PEACE;
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => CastDisease(timer, player)), 1000);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(2500, 3000));
                        break;
                    case 3:
                        SpawnAndMoveGhosts(player);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(2500, 3000));
                        break;
                    case 4:
                        GameNPCHelper.CastSpellOnOwnerAndPets(this, player, SkillBase.GetSpellByID(GameHastener.SPEEDOFTHEREALMID), SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells), false);
                        player.Out.SendSpellEffectAnimation(this, player, SkillBase.GetSpellByID(935).ClientEffect, 0, false, 1);
                        Die(player);
                        break;
                    case 5:
                        Flags ^= eFlags.PEACE;
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => CastDisease(timer, player)), 1000);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(2500, 3000));
                        break;
                    case 6:
                        SpawnAndMoveGhosts(player);
                        new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(2500, 3000));
                        break;
                    case 7:
                        GameNPCHelper.CastSpellOnOwnerAndPets(this, player, SkillBase.GetSpellByID(GameHastener.SPEEDOFTHEREALMID), SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells), false);
                        player.Out.SendSpellEffectAnimation(this, player, SkillBase.GetSpellByID(935).ClientEffect, 0, false, 1);
                        Die(player);
                        break;
                    default:
                        break;
                }
            }
        }

        #region Methods
        public int DeadBodyDies(ECSGameTimer timer)
        {
            Die(this);
            return 0;
        }
        public int EffectDies(ECSGameTimer timer, GameNPC effect)
        {
            effect.Die(this);
            return 0;
        }
        public int GhostDies(ECSGameTimer timer, GameNPC ghost)
        {
            ghost.Die(this);
            return 0;
        }
        public int CastDisease(ECSGameTimer timer, GamePlayer player)
        {
            
            if (player.TargetObject != null && IsAlive)
            {
                CastSpell(ZombieDisease, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), player);
            }
            /*else
            {
                Say("targetobject == null");
            }*/
            
            return 0;
        }

        public int SpawnRitual(ECSGameTimer gameTimer, GameLiving player)
        {
            GameNPC effect = new GameNPC();
            effect.Name = "dark crystal effect";
            effect.Model = 1822;
            effect.Size = 100;
            effect.Level = 1;
            effect.Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME;
            effect.RespawnInterval = -1;
            effect.CurrentRegion = this.CurrentRegion;
            effect.CurrentRegionID = this.CurrentRegionID;
            effect.X = X;
            effect.Y = Y;
            effect.Z = Z;
            effect.Heading = Heading;
            StandardMobBrain brain = new StandardMobBrain();
            effect.SetOwnBrain(brain);
            effect.AddToWorld();
            new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => EffectDies(timer, effect)), 2000);
            new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => SpawnUndeadCorpse(timer, player)), 2000);
            return 0;
        }
        public int SpawnUndeadCorpse(ECSGameTimer timer, GameLiving player)
        {
            GameNPC corpse = new GameNPC();
            corpse.Name = "Undead Corpse";
            corpse.Model = 446;
            corpse.Level = (byte)(Level - 1);
            //corpse.Level = (byte)(player.Level - 1);
            corpse.RespawnInterval = -1;
            corpse.CurrentRegion = this.CurrentRegion;
            corpse.CurrentRegionID = this.CurrentRegionID;
            corpse.Heading = Heading;
            corpse.X = X;
            corpse.Y = Y;
            corpse.Z = Z;
            corpse.MaxSpeedBase = 180;
            CorpseBrain brain = new CorpseBrain();
            corpse.SetOwnBrain(brain);
            brain.AggroRange = 1000;
            brain.AggroLevel = 100;
            
            corpse.AddToWorld();

            if (player.IsAlive)
            {
                corpse.StartAttack(player);
            }
            return 0;
        } 
        private void SpawnAndMoveGhosts(GameLiving player, int numberOfGhosts = 6)
        {
            if (player == null)
                return;
            
            for (int i = 0; i <= numberOfGhosts; i++)
            {
                GameNPC ghost = new GameNPC();
                ghost.Name = "lost soul";
                ghost.Model = 902;
                ghost.Level = (byte)(Level + 3);
                ghost.RespawnInterval = -1;
                ghost.CurrentRegion = this.CurrentRegion;
                ghost.CurrentRegionID = this.CurrentRegionID;
                ghost.Flags = eFlags.GHOST | eFlags.FLYING;
                ghost.RespawnInterval = -1;
                ghost.Heading = Heading;
                ghost.X = X;
                ghost.Y = Y;
                ghost.Z = Z;
                ghost.MaxSpeedBase = 220;
                StandardMobBrain brain = new StandardMobBrain();
                ghost.SetOwnBrain(brain);
                ghost.AddToWorld();
                
                if (i == numberOfGhosts)
                {
                    int playerX = player.X;
                    int playerY = player.Y;
                    int playerZ = player.Z;
                    Point3D playerPoint = new(playerX, playerY, playerZ);
                    ghost.WalkTo(playerPoint, 220);
                }
                else
                {
                    int targetX = X + Util.Random(-3000, 3000);
                    int targetY = Y + Util.Random(300, 3000);
                    int targetZ = Z + Util.Random(-3000, 3000);
                    Point3D point = new(targetX, targetY, targetZ);

                   MoveGhostToPosition(ghost, point);
                }
                if (ghost.IsAlive && ghost.IsAtDestination)
                {
                    new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => GhostDies(timer, ghost)), 2000);
                }
            }
        }
        private void MoveGhostToPosition(GameNPC ghost, Point3D point)
        {
            ghost.WalkTo(point, 220);
        }
        #endregion
        
        #region Spells
        private Spell m_ZombieDisease;
        private Spell ZombieDisease
        {
            get
            {
                if (m_ZombieDisease == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 0;
                    spell.RecastDelay = 0;
                    spell.ClientEffect = 4375;
                    spell.Icon = 4375;
                    spell.Name = "Cursed Plague";
                    spell.Message1 = "You are diseased!";
                    spell.Message2 = "{0} is diseased!";
                    spell.Message3 = "You look healthy.";
                    spell.Message4 = "{0} looks healthy again.";
                    spell.TooltipId = 4375;
                    spell.Radius = 850;
                    spell.Range = 0;
                    spell.Duration = 100;
                    spell.SpellID = 11829;
                    spell.Target = "Enemy";
                    spell.Type = "Disease";
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    spell.DamageType = (int)eDamageType.Energy; //Energy DMG Type
                    m_ZombieDisease = new Spell(spell, 1);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_ZombieDisease);
                }
                return m_ZombieDisease;
            }
        }
        #endregion
    }
}

namespace DOL.AI.Brain
{
    public class CorpseBrain : StandardMobBrain
    {
        public CorpseBrain() : base()
        {
            AggroLevel = 100;
            AggroRange = 1000;
            ThinkInterval = 1500;
        }

        public override void Think()
        {
            if (Body.InCombatInLast(30 * 1000) == false && Body.InCombatInLast(35 * 1000) && !HasAggro)
            {
                Body.RespawnInterval = -1;
                Body.Die(Body);
            }

            if (!CheckProximityAggro())
            {
                Body.ReturnToSpawnPoint(NpcMovementComponent.DEFAULT_WALK_SPEED);
            }
        }
    }
}
