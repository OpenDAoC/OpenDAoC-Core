using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;
using DOL.GS.SkillHandler;
using DOL.GS.Services;
using log4net.Layout;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Blackthorn.GS
{
    public class PvEPlayerCorpse : GameNPC
    {
        // Static cache for base skull templates to avoid database duplication
        private static readonly Dictionary<string, DbItemTemplate> _skullTemplateCache = new();
        private static readonly object _templateCacheLock = new();


        public static void SpawnCorpse(GameGravestone oldGrave, BTPlayer player)
        {
            if (player is not BotPlayer &&
                DiscordNotificationRoutingService.HasSubscribers(
                    DiscordNotificationRoutingService.PveGroup,
                    player.Realm))
                DiscordGatewayService.TrySendNotificationMessage(
                    DiscordNotificationRoutingService.PveGroup,
                    $"{player.Name}'s remains have spawned in {oldGrave.CurrentZone.Description}",
                    player.Realm,
                    "PvE");

            PvEPlayerCorpse corpse = new PvEPlayerCorpse();
            corpse.Name = $"{player.Name}'s remains";
            corpse.X = oldGrave.X;
            corpse.Y = oldGrave.Y;
            corpse.Z = oldGrave.Z;
            corpse.Level = player.Level; //wrong really, it wont be accurate, as the player's previous grave could be from 10 levels ago, but its ok for now
            corpse.Model = 2262;
            corpse.Heading = oldGrave.Heading;
            corpse.CurrentRegionID = oldGrave.CurrentRegionID;
            corpse.AddToWorld();
            corpse.LoadedFromScript = false;
            corpse.SaveIntoDatabase();


        }



        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
            {
                return false;
            }
            InteractWithGameLivingObject(player);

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
            Flags = eFlags.PEACE;

            CurrentSpeed = 0;
            SetOwnBrain(new StandardMobBrain());
            RespawnInterval = -1;

            return base.AddToWorld();
        }

        public void SendReply(GamePlayer player, string msg)
        {
            player.Out.SendMessage(msg, eChatType.CT_Merchant, eChatLoc.CL_PopupWindow);
        }

        private void BroadcastLootMessage(GamePlayer player)
        {
            foreach (GamePlayer nearby in GetPlayersInRadius(1000))
            {
                if (nearby != player)
                {
                    nearby.Out.SendMessage($"{player.Name} has discovered something from the remains of {Name}.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        string tempPropertiesKey = $"EXAMINING_CORPSE";
        public void InteractWithGameLivingObject(GamePlayer player)
        { 
            if (player.TempProperties.GetProperty<bool>(tempPropertiesKey))
            {
                return;
            }
            player.TempProperties.SetProperty(tempPropertiesKey, true);
            player.Out.SendTimerWindow($"Examining the corpse", 5);

            bool msgBeenSent = false;
            ushort aggroRange = player.CurrentZone.IsDungeon ? (ushort)500: (ushort)1000;
            string remainsPlayerName = Name.Replace("'s remains", "");
            foreach (GameNPC enemy in player.GetNPCsInRadius(aggroRange))
            {
                StandardMobBrain brain = enemy.Brain as StandardMobBrain;
                if (brain == null) continue;
                if (enemy.EchoCamp != null) continue;

                int chance = msgBeenSent ? 20 : 80;
                if (Util.Chance(chance))
                {
                    msgBeenSent = true;
                    foreach (GamePlayer pl in enemy.GetPlayersInRadius(3000))
                    {
                        if (remainsPlayerName == pl.Name)
                        {
                            pl.Out.SendMessage($"I slayed you before, I'll slay you again {pl.Name}!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        }
                        else
                        {
                            pl.Out.SendMessage($"Killing {remainsPlayerName} was easy! but you're next", eChatType.CT_System, eChatLoc.CL_ChatWindow);

                        }
                    }
                }

                if (enemy.Brain is StandardMobBrain b && b.HasAggro) continue;
                if (!GameServer.ServerRules.IsAllowedToAttack(enemy, player, true)) continue;
                if (enemy.Faction != null && enemy.Faction.GetStandingToFaction(player) is Faction.Standing.Friendly) continue;

                brain.AddToAggroList(player, 10);
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                //npc.WalkTo(new Point3D(npc.X, npc.Y, npc.Z), npc.MaxSpeed);
            }


            player.Emote(eEmote.PlayerPickup);
            new ECSGameTimer(player, ProcessRandomInteraction, 5000);
            new ECSGameTimer(player, PickupEmote, 2000);
            new ECSGameTimer(player, PickupEmote, 4000);
        }
        private int PickupEmote(ECSGameTimer timer)
        {
            GamePlayer player = timer.Owner as GamePlayer;
            player.Emote(eEmote.PlayerPickup);
            return 0;
        }
        private int ProcessRandomInteraction(ECSGameTimer timer)
        {
            GamePlayer player = timer.Owner as GamePlayer;
            if (player.InCombat)
            {
                player.Out.SendMessage($"Being in combat has interrupted your examination of the corpse!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                player.Out.SendCloseTimerWindow();
                player.TempProperties.SetProperty(tempPropertiesKey, false);
                return 0;
            }   
            if (this.ObjectState != eObjectState.Active)
            {
                player.Out.SendCloseTimerWindow();
                player.TempProperties.SetProperty(tempPropertiesKey, false);
                return 0;
            }
            player.Out.SendCloseTimerWindow();
            foreach (GamePlayer pl in this.GetPlayersInRadius(1500))
            {
                long expReward = GameServer.ServerRules.GetExperienceForLiving(pl.Level) * 3;
                if (pl.GainXP)
                {
                    pl.GainExperience(new(this, expReward, 0, 0, 0, 0, 0, false, false, eXPSource.Exploration));
                    pl.Out.SendMessage($"You get {expReward:N0} experience from examining the remains of {Name}!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                }
                pl.TempProperties.SetProperty(tempPropertiesKey, false);
            }

            if (player is not BotPlayer &&
                DiscordNotificationRoutingService.HasSubscribers(
                    DiscordNotificationRoutingService.PveGroup,
                    player.Realm))
                DiscordGatewayService.TrySendNotificationMessage(
                    DiscordNotificationRoutingService.PveGroup,
                    $"{player.Name} looted {this.Name}!",
                    player.Realm,
                    "PvE");
            this.RemoveFromWorld();
            this.DeleteFromDatabase();
            return 0;
        }


        /// <summary>
        /// Apply speed buff using the same logic as GameNPCHelper.CastSpellOnOwnerAndPets but with player as caster
        /// </summary>
        private void ApplySpeedBuffLikeGameNPCHelper(GamePlayer target, bool hasPet)
        {
            Spell speedSpell = SkillBase.GetSpellByID(GameHastener.SPEEDOFTHEREALMID);
            SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells);

            if (speedSpell == null || spellLine == null)
                return;

            int spellRange = speedSpell.CalculateEffectiveRange(target);

            // Buff the player (equivalent to sourceNpc.TargetObject = player; sourceNpc.CastSpell)
            if (target.IsWithinRadius(target, spellRange)) // Always true for self
            {
                var playerSpellHandler = ScriptMgr.CreateSpellHandler(target, speedSpell, spellLine);
                playerSpellHandler.StartSpell(target);

                // Send visual effect
                SendBuffEffectToNearbyPlayers(target, SkillBase.GetSpellByID(935).ClientEffect);
            }

            // Buff the main pet (equivalent to sourceNpc.TargetObject = player.ControlledBrain.Body; sourceNpc.CastSpell)
            if (target.ControlledBrain != null)
            {
                var petBody = target.ControlledBrain.Body;
                if (petBody != null && target.IsWithinRadius(petBody, spellRange))
                {
                    var petSpellHandler = ScriptMgr.CreateSpellHandler(target, speedSpell, spellLine);
                    petSpellHandler.StartSpell(petBody);

                    // Send visual effect for pet
                    SendBuffEffectToNearbyPlayers(petBody, SkillBase.GetSpellByID(935).ClientEffect);
                }

                if (petBody?.ControlledNpcList != null)
                {
                    foreach (var subPet in petBody.ControlledNpcList)
                    {
                        if (subPet?.Body != null && target.IsWithinRadius(subPet.Body, spellRange))
                        {
                            var subPetSpellHandler = ScriptMgr.CreateSpellHandler(target, speedSpell, spellLine);
                            subPetSpellHandler.StartSpell(subPet.Body);

                            // Send visual effect for subpet
                            SendBuffEffectToNearbyPlayers(subPet.Body, SkillBase.GetSpellByID(935).ClientEffect);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Sends a buff effect animation to nearby players without any caster animation
        /// </summary>
        private void SendBuffEffectToNearbyPlayers(GameLiving target, ushort effectId)
        {
            // Send effect animation to all nearby players, showing the effect on the target
            // without any caster performing a cast animation
            foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (nearbyPlayer != null && nearbyPlayer.IsAlive)
                {
                    // Send the effect animation directly with target as both caster and target (no cast animation)
                    nearbyPlayer.Out.SendSpellEffectAnimation(target, target, effectId, 0, false, 1);
                }
            }
        }
    
   
        private DbItemTemplate GetOrCreateBaseSkullTemplate(string skullId)
        {
            lock (_templateCacheLock)
            {
                // Check cache first
                if (_skullTemplateCache.TryGetValue(skullId, out DbItemTemplate cachedTemplate))
                {
                    return cachedTemplate;
                }

                // Check database
                DbItemTemplate dbTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(skullId);
                if (dbTemplate != null)
                {
                    _skullTemplateCache[skullId] = dbTemplate;
                    return dbTemplate;
                }

                // Create new base template (ONLY BASE TEMPLATES get saved)
                DbItemTemplate newTemplate = CreateBaseSkullTemplate(skullId);
                if (newTemplate != null)
                {
                    _skullTemplateCache[skullId] = newTemplate;
                }

                return newTemplate;
            }
        }

        private DbItemTemplate CreateBaseSkullTemplate(string skullId)
        {
            var template = new DbItemTemplate
            {
                Id_nb = skullId,
                Name = "Warrior Skull",
                Level = 1,
                Object_Type = (int)eObjectType.GenericItem,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Weight = 250, // Heavy skulls
                Model = 540, // Skull model
                Color = 0,
                Quality = 100,
                Durability = 100,
                MaxDurability = 100,
                Condition = 100,
                MaxCondition = 100,
                MaxCount = 1,
                PackSize = 1,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                Price = 0,
                Description = "A heavy skull of a fallen warrior that can be exchanged for rewards at any guard.",
                Realm = 0, // Neutral - all realms can use
                AllowAdd = false
            };

            try
            {
                // Only save base templates to database
                GameServer.Database.AddObject(template);
                return template;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void GiveRandomSkull(GamePlayer player)
        {
            string[] randomNames = ["Unknown Warrior", "Forgotten Champion", "Lost Crusader", "Ancient Hero"];
            string randomName = randomNames[Util.Random(0, randomNames.Length - 1)];

            player.Out.SendMessage($"You also found an old skull from {randomName}!",
                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }

        #region Methods

        /// <summary>
        /// Handle corpse death - give skull to killer
        /// </summary>
        private void OnCorpseDying(DOLEvent e, object sender, EventArgs args)
        {
            if (!(sender is GameNPC corpse) || !(args is DyingEventArgs dyingArgs))
                return;

            // Remove the event handler to prevent memory leaks
            GameEventMgr.RemoveHandler(corpse, GameLivingEvent.Dying, new DOLEventHandler(OnCorpseDying));

            GamePlayer killer = null;

            // Determine who killed the undead corpse
            if (dyingArgs.Killer is GamePlayer player)
            {
                killer = player;
            }
            else if (dyingArgs.Killer is GameNPC npc && npc.Brain is IControlledBrain brain)
            {
                killer = brain.GetPlayerOwner();
            }

            // Give skull with 50% chance and broadcast message if there's a valid killer
            if (Util.Chance(50) && (killer != null && killer.Level < 50))
            {
                //GiveSkullToPlayer(killer);
                BroadcastLootMessage(killer);
            }
        }

        private int RemoveCorpse(ECSGameTimer timer)
        {
            if (IsAlive)
            {
                Delete();
            }
            return 0;
        }

        public int EffectDies(ECSGameTimer timer, GameNPC effect)
        {
            if (IsAlive)
            {
                effect.Delete();
            }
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
                castingComponent.RequestCastSpell(ZombieDisease, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), null, player, false);
            }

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
            corpse.RespawnInterval = -1;
            corpse.CurrentRegion = this.CurrentRegion;
            corpse.CurrentRegionID = this.CurrentRegionID;
            corpse.Heading = Heading;
            corpse.X = X;
            corpse.Y = Y;
            corpse.Z = Z;
            corpse.MaxSpeedBase = 180;
            CorpsesBrain brain = new CorpsesBrain();
            corpse.SetOwnBrain(brain);
            brain.AggroRange = 1000;
            brain.AggroLevel = 100;

            // Register for the death event to give skull when corpse dies
            GameEventMgr.AddHandler(corpse, GameLivingEvent.Dying, new DOLEventHandler(OnCorpseDying));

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
    public class CorpsesBrain : StandardMobBrain
    {
        public CorpsesBrain() : base()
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
