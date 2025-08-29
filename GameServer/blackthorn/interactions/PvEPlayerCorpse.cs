using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using log4net.Layout;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;

namespace Blackthorn.GS
{
    public class PvEPlayerCorpse : GameNPC
    {
        private bool interactedWithBody = false;
        private object _lock = new();

        // Add the missing fields that ProcessRandomInteraction expects
        private string _deadPlayerName = "";
        private int _deadPlayerLevel = 1;

        // Static cache for base skull templates to avoid database duplication
        private static readonly Dictionary<string, DbItemTemplate> _skullTemplateCache = new();
        private static readonly object _templateCacheLock = new();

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

            // Set the dead player name for ProcessRandomInteraction
            _deadPlayerName = nameBody[iName];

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

            // Set a random level for the dead player (used in ProcessRandomInteraction)
            _deadPlayerLevel = Util.Random(20, 50);
            Level = (byte)Math.Max(1, _deadPlayerLevel - 5);

            SetOwnBrain(new StandardMobBrain());
            RespawnInterval = 10000;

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
                    nearby.Out.SendMessage($"{player.Name} has discovered something from the remains of {_deadPlayerName}.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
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

            // Use the new ProcessRandomInteraction method instead of the old logic
            ProcessRandomInteraction(player);
        }

        private void ProcessRandomInteraction(GamePlayer player)
        {
            // Determine interaction type based on level difference and chance
            int possibleInteraction = Util.Random(0, 7);

            // Higher level players get better outcomes, lower level get more dangerous
            if (player.Level <= _deadPlayerLevel - 10)
            {
                // Low level player - high chance of danger
                possibleInteraction = Util.Random(0, 2); // Only dangerous outcomes
            }
            else if (player.Level >= _deadPlayerLevel + 5)
            {
                // Higher level player - better rewards
                possibleInteraction = Util.Random(4, 7); // Only good outcomes
            }

            // Check if player has a living pet for buff application
            bool hasPet = player.ControlledBrain?.Body != null &&
                          player.ControlledBrain.Body.IsAlive &&
                          player.GetDistance(player.ControlledBrain.Body) <= 1000;

            switch (possibleInteraction)
            {
                case 0: // Spawn hostile undead + disease
                    player.Out.SendMessage("As you touch the corpse, dark magic surges through it!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Flags ^= eFlags.PEACE;
                    new ECSGameTimer(this, timer => SpawnRitual(timer, player), 500);
                    new ECSGameTimer(this, timer => CastDisease(timer, player), 1000);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(3500, 4000));
                    break;
                
                case 1: // Just disease
                    player.Out.SendMessage("The corpse emanates a foul aura that makes you feel sick.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Flags ^= eFlags.PEACE;
                    new ECSGameTimer(this, timer => CastDisease(timer, player), 1000);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
                    break;

                case 2: // Spawn ghosts
                    player.Out.SendMessage("Restless souls rise from the corpse, seeking vengeance!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    SpawnAndMoveGhosts(player);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
                    break;

                case 3: // Nothing happens
                    player.Out.SendMessage("The corpse crumbles to dust as you search it.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
                    break;

                case 4: // Speed buff
                    player.Out.SendMessage("The spirit of the fallen warrior blesses you with swiftness!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    // Apply speed buff using GameNPCHelper logic but with player as caster
                    ApplySpeedBuffLikeGameNPCHelper(player, hasPet);

                    // If player is in a group, apply buff to nearby group members
                    if (player.Group != null)
                    {
                        foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
                        {
                            // Skip the original player (already buffed above)
                            if (groupMember != player && groupMember.IsAlive &&
                                groupMember.GetDistance(this) <= 1000) // Within 1000 units range
                            {
                                // Check if group member has a pet too
                                bool groupMemberHasPet = groupMember.ControlledBrain?.Body != null &&
                                                       groupMember.ControlledBrain.Body.IsAlive &&
                                                       groupMember.GetDistance(groupMember.ControlledBrain.Body) <= 1000;

                                ApplySpeedBuffLikeGameNPCHelper(groupMember, groupMemberHasPet);
                                groupMember.Out.SendMessage($"The spirit's blessing extends to you through {player.Name}!",
                                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }

                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
                    break;

                case 5: // Standard skull loot
                    player.Out.SendMessage($"You have obtained the skull of {_deadPlayerName}!",
                        eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    GiveSkullToPlayer(player);
                    BroadcastLootMessage(player);
                    new ECSGameTimer(this, RemoveCorpse, 3000);
                    break;

                case 6: // Skull + speed buff
                    player.Out.SendMessage($"You obtain {_deadPlayerName}'s skull and feel empowered by their warrior spirit!",
                        eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    GiveSkullToPlayer(player);

                    // Apply speed buff using GameNPCHelper logic but with player as caster
                    ApplySpeedBuffLikeGameNPCHelper(player, hasPet);

                    // If player is in a group, apply buff to nearby group members
                    if (player.Group != null)
                    {
                        foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
                        {
                            // Skip the original player (already buffed above)
                            if (groupMember != player && groupMember.IsAlive &&
                                groupMember.GetDistance(this) <= 1000) // Within 1000 units range
                            {
                                // Check if group member has a pet too
                                bool groupMemberHasPet = groupMember.ControlledBrain?.Body != null &&
                                                       groupMember.ControlledBrain.Body.IsAlive &&
                                                       groupMember.GetDistance(groupMember.ControlledBrain.Body) <= 1000;

                                ApplySpeedBuffLikeGameNPCHelper(groupMember, groupMemberHasPet);
                                groupMember.Out.SendMessage($"The spirit's blessing extends to you through {player.Name}!",
                                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                    }
                    BroadcastLootMessage(player);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
                    break;

                case 7: // Multiple skulls (rare)
                    player.Out.SendMessage($"You find not only {_deadPlayerName}'s skull, but trophies they had collected!",
                        eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    GiveSkullToPlayer(player);

                    // 1% chance for a second skull
                    if (Util.Chance(1))
                        GiveRandomSkull(player);
                    BroadcastLootMessage(player);
                    new ECSGameTimer(this, RemoveCorpse, 3000);
                    break;
            }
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
    
        private bool GiveSkullToPlayer(GamePlayer player)
        {
            // For PvE corpses, use a single generic skull template
            string baseSkullId = "pve_warrior_skull";

            DbItemTemplate baseTemplate = GetOrCreateBaseSkullTemplate(baseSkullId);
            if (baseTemplate == null)
                return false;

            // Create in-memory unique skull WITH database persistence
            DbItemUnique uniqueSkull = new DbItemUnique(baseTemplate)
            {
                // Create a unique ID for this specific skull
                Id_nb = $"pve_skull_{_deadPlayerName}_{DateTime.Now.Ticks}",
                // Customize the unique skull
                Name = $"Skull of {_deadPlayerName}",
                Model = 540, // Skull model
                Description = $"The skull of {_deadPlayerName} (Level {_deadPlayerLevel}). A grisly memento from the depths. The skull can be exchanged for rewards at any guard.",
                // Mark for database persistence
                AllowAdd = true,
                Dirty = true
            };

            // Save the unique skull to database BEFORE creating inventory item
            try
            {
                GameServer.Database.AddObject(uniqueSkull);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving unique skull to database: {ex.Message}");
                return false;
            }

            // Create inventory item from unique template
            GameInventoryItem skull = GameInventoryItem.Create(uniqueSkull);
            if (skull == null)
                return false;

            // Set additional properties
            skull.Creator = _deadPlayerName;

            // Give item to player
            if (player.ReceiveItem(this, skull))
            {
                return true;
            }
            else
            {
                // Fallback: drop item on ground
                WorldInventoryItem worldItem = player.CreateItemOnTheGround(skull);
                if (worldItem != null)
                {
                    worldItem.AddOwner(player);
                    player.Out.SendMessage("Your inventory is full, the skull has been placed on the ground.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
            }

            return false;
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
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating skull template: {ex.Message}");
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
                GiveSkullToPlayer(killer);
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
                CastSpell(ZombieDisease, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), player);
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