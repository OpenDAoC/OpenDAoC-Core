using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS
{
    /// <summary>
    /// Enhanced RvR Player Corpse with random interaction mechanics - spawns when a player dies in RvR, can only be looted by players under level 50
    /// </summary>
    public class RvRPlayerCorpse : GameNPC
    {
        private bool _hasBeenLooted = false;
        private readonly object _lootLock = new();
        private string _deadPlayerName = "";
        private string _deadPlayerRealm = "";
        private int _deadPlayerLevel = 1;
        private ECSGameTimer _lootTimer;
        private GamePlayer _currentLooter;

        // Static cache for base skull templates to avoid database duplication
        private static readonly Dictionary<string, DbItemTemplate> _skullTemplateCache = new();
        private static readonly object _templateCacheLock = new();

        public const int LOOT_TIME_SECONDS = 2; // Time to loot in seconds
        public const int CORPSE_DESPAWN_TIME = 300000; // 5 minutes until corpse disappears
        public const int SKULL_WEIGHT = 250; // Heavy skulls - players can only carry a few, so weight is 25.0

        /// <summary>
        /// Override visibility - only players level 49 and below can see this corpse
        /// </summary>
        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer player)
            {
                // Only visible to players level 49 and below
                return (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM || player.Level <= 49) && base.IsVisibleTo(checkObject);
            }
            
            // Not visible to NPCs or other objects
            return false;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // Only players under level 50 can loot RvR corpses
            if (player.Level >= 50 && !(player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM))
            {
                player.Out.SendMessage("You cannot loot fallen warriors.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Prevent self-looting
            if (player.Name == _deadPlayerName)
            {
                player.Out.SendMessage("You cannot loot your own corpse.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // No grey/green con looting
            int conLevel = ConLevels.GetCharacterConLevel(player.Level, _deadPlayerLevel);
            if (conLevel <= (int)ConColor.GREEN)
            {
                player.Out.SendMessage("This warrior was too weak to be worth looting.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Check if already looted
            lock (_lootLock)
            {
                if (_hasBeenLooted)
                {
                    player.Out.SendMessage("This corpse has already been looted.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                // Check if someone else is already looting
                if (_currentLooter != null && _currentLooter != player)
                {
                    player.Out.SendMessage($"{_currentLooter.Name} is already looting this corpse.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                StartLooting(player);
            }

            return true;
        }

        private void StartLooting(GamePlayer player)
        {
            _currentLooter = player;

            player.Out.SendMessage($"You begin looting {_deadPlayerName}...",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Start timer for looting
            _lootTimer = new ECSGameTimer(this, timer => CompleteLoot(timer, player), LOOT_TIME_SECONDS * 1000);
        }

        private static readonly Dictionary<string, DbItemTemplate> _preloadedTemplates = new();

        [ScriptLoadedEvent]
        public static void PreloadSkullTemplates(DOLEvent e, object sender, EventArgs args)
        {
            // Pre-create and cache all skull templates on server start
            string[] realms = { "albion", "midgard", "hibernia" };

            foreach (string realm in realms)
            {
                string skullId = $"rvr_player_skull_{realm}";
                var template = GameServer.Database.FindObjectByKey<DbItemTemplate>(skullId);

                if (template != null)
                {
                    _preloadedTemplates[skullId] = template;
                }
            }
        }

        private int CompleteLoot(ECSGameTimer timer, GamePlayer player)
        {
            lock (_lootLock)
            {
                if (_hasBeenLooted || _currentLooter != player)
                    return 0;

                // Check if player is still close enough
                if (player.GetDistance(this) > 150)
                {
                    player.Out.SendMessage("You are too far from the corpse.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    _currentLooter = null;
                    return 0;
                }

                // Mark as looted first
                _hasBeenLooted = true;

                // Random interaction outcome based on player level vs corpse level (DeadBodyLoot mechanics)
                ProcessRandomInteraction(player);

                _currentLooter = null;
            }

            return 0;
        }

        private void ProcessRandomInteraction(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                player.Out.SendMessage($"You find a badly damaged item on the corpse of {_deadPlayerName}! A Keep Artisan might be able to restore the item to its former glory.",
                        eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                GivenBrokenItemToPlayer(player);
                new ECSGameTimer(this, RemoveCorpse, 3000);
                return;
            }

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
                /*case 0: // Spawn hostile undead + disease
                    player.Out.SendMessage("As you touch the corpse, dark magic surges through it!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Flags ^= eFlags.PEACE;
                    new ECSGameTimer(this, timer => SpawnRitual(timer, player), 500);
                    new ECSGameTimer(this, timer => CastDisease(timer, player), 1000);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(3500, 4000));
                    break;
                */
                case 0: // Nothing happens
                    player.Out.SendMessage("The corpse crumbles to dust as you search it.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    new ECSGameTimer(this, RemoveCorpse, Util.Random(2500, 3000));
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

                case 5: // Standard skull or broken item loot
                    if (player.Level >= 50)
                    {
                        player.Out.SendMessage($"You find a badly damaged item on the corpse of {_deadPlayerName}! A Keep Artisan might be able to restore the item to its former glory.",
                                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GivenBrokenItemToPlayer(player);
                    }
                    else
                    {
                        player.Out.SendMessage($"You have obtained the skull of {_deadPlayerName}!",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GiveSkullToPlayer(player);
                        BroadcastLootMessage(player);
                        new ECSGameTimer(this, RemoveCorpse, 3000);
                    }
                    break;

                case 6: // Skull or broken item + speed buff
                    if (player.Level >= 50)
                    {
                        player.Out.SendMessage($"You find a badly damaged item on the corpse of {_deadPlayerName}! A Keep Artisan might be able to restore the item to its former glory.",
                                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GivenBrokenItemToPlayer(player);
                    }
                    else
                    {
                        player.Out.SendMessage($"You obtain {_deadPlayerName}'s skull and feel empowered by their warrior spirit!",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GiveSkullToPlayer(player);
                    }
                    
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

                case 7: // Multiple skulls or broken items(rare)
                    if (player.Level >= 50)
                    {
                        player.Out.SendMessage($"You find a few badly damaged items on the corpse of {_deadPlayerName}! A Keep Artisan might be able to restore them to their former glory.",
                                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GivenBrokenItemToPlayer(player);
                        GivenBrokenItemToPlayer(player);
                        if (Util.Chance(5))
                            GivenBrokenItemToPlayer(player);
                        if (Util.Chance(1))
                            GivenBrokenItemToPlayer(player);
                    }
                    else
                    {
                        player.Out.SendMessage($"You find not only {_deadPlayerName}'s skull, but trophies they had collected!",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        GiveSkullToPlayer(player);


                        // 1% chance for a second skull
                        if (Util.Chance(1))
                            GiveRandomSkull(player);
                        BroadcastLootMessage(player);
                    }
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

        private void BroadcastLootMessage(GamePlayer player)
        {
            foreach (GamePlayer nearby in GetPlayersInRadius(1000))
            {
                if (nearby != player)
                {
                    nearby.Out.SendMessage($"{player.Name} has looted the corpse of {_deadPlayerName}.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        #region DeadBodyLoot-inspired Methods

        public int CastDisease(ECSGameTimer timer, GamePlayer player)
        {
            if (player.TargetObject != null && IsAlive)
            {
                castingComponent.RequestCastSpell(CursedPlague, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), null, player, false);
            }
            return 0;
        }

        public int SpawnRitual(ECSGameTimer gameTimer, GameLiving player)
        {
            GameNPC effect = new GameNPC();
            effect.Name = "dark necromantic energy";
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
            
            new ECSGameTimer(this, timer => EffectDies(timer, effect), 2000);
            new ECSGameTimer(this, timer => SpawnUndeadCorpse(timer, player), 2000);
            return 0;
        }

        public int SpawnUndeadCorpse(ECSGameTimer timer, GameLiving player)
        {
            GameNPC corpse = new GameNPC();
            corpse.Name = $"Vengeful Spirit of {_deadPlayerName}";
            corpse.Model = 446;
            corpse.Level = (byte)Math.Max(1, _deadPlayerLevel - 5);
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
            brain.AggroRange = 800; // Smaller range for RvR
            brain.AggroLevel = 100;
            
            // Register for the death event to give skull when undead corpse dies
            GameEventMgr.AddHandler(corpse, GameLivingEvent.Dying, new DOLEventHandler(OnUndeadCorpseDying));
            
            corpse.AddToWorld();

            if (player.IsAlive)
            {
                corpse.StartAttack(player);
                if (player is GamePlayer gp)
                {
                    gp.Out.SendMessage($"The vengeful spirit of {_deadPlayerName} rises to attack you!",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            return 0;
        }

        /// <summary>
        /// Handle undead corpse death - give skull to killer
        /// </summary>
        private void OnUndeadCorpseDying(DOLEvent e, object sender, EventArgs args)
        {
            if (!(sender is GameNPC undeadCorpse) || !(args is DyingEventArgs dyingArgs))
                return;

            // Remove the event handler to prevent memory leaks
            GameEventMgr.RemoveHandler(undeadCorpse, GameLivingEvent.Dying, new DOLEventHandler(OnUndeadCorpseDying));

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

        private void SpawnAndMoveGhosts(GameLiving player, int numberOfGhosts = 3)
        {
            if (player == null)
                return;
            
            for (int i = 0; i <= numberOfGhosts; i++)
            {
                GameNPC ghost = new GameNPC();
                ghost.Name = $"spirit of {_deadPlayerRealm}";
                ghost.Model = 902;
                ghost.Level = (byte)Math.Max(1, _deadPlayerLevel);
                ghost.RespawnInterval = -1;
                ghost.CurrentRegion = this.CurrentRegion;
                ghost.CurrentRegionID = this.CurrentRegionID;
                ghost.Flags = eFlags.GHOST | eFlags.FLYING;
                ghost.Heading = Heading;
                ghost.X = X;
                ghost.Y = Y;
                ghost.Z = Z;
                ghost.MaxSpeedBase = 220;
                StandardMobBrain brain = new StandardMobBrain();
                ghost.SetOwnBrain(brain);
                ghost.AddToWorld();
                
                // Move ghosts around
                int targetX = X + Util.Random(-2000, 2000);
                int targetY = Y + Util.Random(-2000, 2000);
                int targetZ = Z;
                Point3D point = new(targetX, targetY, targetZ);
                ghost.WalkTo(point, 220);
                
                // Remove ghosts after a short time
                new ECSGameTimer(this, timer => EffectDies(timer, ghost), Util.Random(3000, 6000));
            }
        }

        public int EffectDies(ECSGameTimer timer, GameNPC effect)
        {
            effect.Die(this);
            return 0;
        }

        #endregion

        #region Reward Methods

        private void GiveRandomSkull(GamePlayer player)
        {
            // Create a skull from a random realm
            string[] realms = { "Albion", "Midgard", "Hibernia" };
            string randomRealm = realms[Util.Random(0, realms.Length - 1)];
            
            string baseSkullId = $"rvr_player_skull_{randomRealm.ToLower()}";
            DbItemTemplate baseTemplate = GetOrCreateBaseSkullTemplate(baseSkullId);
            
            if (baseTemplate != null)
            {
                DbItemUnique uniqueSkull = new DbItemUnique(baseTemplate)
                {
                    // Create a unique ID for this specific skull
                    Id_nb = $"rvr_skull_unknown_{randomRealm.ToLower()}_{DateTime.Now.Ticks}",
                    Name = $"Skull of Unknown {randomRealm} Warrior",
                    Description = $"An old skull from a {randomRealm} warrior. Its origins are mysterious.",
                    // Mark for database persistence
                    AllowAdd = true,
                    Dirty = true
                };

                // Save the unique skull to database BEFORE creating inventory item
                try
                {
                    GameServer.Database.AddObject(uniqueSkull);
                    
                    GameInventoryItem skull = GameInventoryItem.Create(uniqueSkull);
                    if (skull != null)
                    {
                        skull.Creator = "Unknown Warrior";
                        if (player.ReceiveItem(this, skull))
                        {
                            player.Out.SendMessage($"You also found an old {randomRealm} skull!",
                                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error saving random unique skull to database: {ex.Message}");
                }
            }
        }

        #endregion

        #region Spells

        private Spell m_CursedPlague;
        private Spell CursedPlague
        {
            get
            {
                if (m_CursedPlague == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 0;
                    spell.RecastDelay = 0;
                    spell.ClientEffect = 4375;
                    spell.Icon = 4375;
                    spell.Name = "Corpse Rot";
                    spell.Message1 = "You feel diseased from touching the corrupted corpse!";
                    spell.Message2 = "{0} looks sickened from the corpse!";
                    spell.Message3 = "You feel healthy again.";
                    spell.Message4 = "{0} looks healthy again.";
                    spell.TooltipId = 4375;
                    spell.Radius = 0;
                    spell.Range = 350;
                    spell.Duration = 30; // Shorter duration for RvR
                    spell.SpellID = 11830;
                    spell.Target = "Enemy";
                    spell.Type = "Disease";
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    spell.DamageType = (int)eDamageType.Energy;
                    m_CursedPlague = new Spell(spell, 1);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_CursedPlague);
                }
                return m_CursedPlague;
            }
        }

        #endregion

        #region Original RvRPlayerCorpse Methods

        private bool GivenBrokenItemToPlayer(GamePlayer player)
        {
            if(player.Client.Account.PrivLevel < (uint)ePrivLevel.GM)
                return false;

            DbItemTemplate selectedItem = GetBrokenItemTemplate(player.Realm);
            if (selectedItem == null)
                return false;

            GameInventoryItem item = GameInventoryItem.Create(selectedItem);

            if (player.ReceiveItem(this, item))
                return true;
            else
            {
                // Fallback: drop item on ground
                WorldInventoryItem worldItem = player.CreateItemOnTheGround(item);
                if (worldItem != null)
                {
                    worldItem.AddOwner(player);
                    player.Out.SendMessage("Your inventory is full, the broken item has been placed on the ground.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
            }

            return false; 
        }

        private DbItemTemplate GetBrokenItemTemplate(eRealm playerRealm)
        {
            IList<DbItemTemplate> candidates = 
                GameServer.Instance.IDatabase.SelectObjects<DbItemTemplate>(
                    DB.Column("Object_Type").IsEqualTo<int>((int)eObjectType.BrokenItemLowTier)
                    .And(DB.Column("Realm").IsIn<int>([0, ((int)playerRealm)])));

            return candidates.ElementAt(Util.Random(0, candidates.Count - 1));
        }

        private bool GiveSkullToPlayer(GamePlayer player)
        {
            // Get or create base template (cached to avoid duplicates)
            string baseSkullId = $"rvr_player_skull_{_deadPlayerRealm.ToLower()}";
            
            DbItemTemplate baseTemplate = GetOrCreateBaseSkullTemplate(baseSkullId);
            if (baseTemplate == null)
                return false;

            // Create in-memory unique skull WITH database persistence
            DbItemUnique uniqueSkull = new DbItemUnique(baseTemplate)
            {
                // Create a unique ID for this specific skull
                Id_nb = $"rvr_skull_{_deadPlayerName}_{DateTime.Now.Ticks}",
                // Customize the unique skull
                Name = $"Skull of {_deadPlayerName}",
                Model = 540, // Skull model
                Description = $"The skull of {_deadPlayerName} (Level {_deadPlayerLevel}) from {_deadPlayerRealm}. A trophy from the battlefield. The skull can be exchanged for rewards at a keep lord.",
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
                Name = $"{_deadPlayerRealm} Warrior Skull",
                Level = 1,
                Object_Type = (int)eObjectType.GenericItem,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Weight = SKULL_WEIGHT, // Heavy skulls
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
                Description = "A heavy skull of a fallen warrior that can be exchanged for rewards at the keep lord.",
                Realm = 0, // All realms can use
                AllowAdd = false
            };

            try
            {
                // Only save base templates to database (3 total: alb, mid, hib)
                GameServer.Database.AddObject(template);
                return template;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating skull template: {ex.Message}");
                return null;
            }
        }

        public void InitializeCorpse(GamePlayer deadPlayer)
        {
            _deadPlayerName = deadPlayer.Name;
            _deadPlayerRealm = deadPlayer.Realm.ToString();
            _deadPlayerLevel = deadPlayer.Level;

            // Set corpse properties
            Name = $"Corpse of {_deadPlayerName}";
            GuildName = $"Fallen {_deadPlayerRealm} Warrior";

            // Model based on player race and gender
            Model = GetCorpseModelForRace((eRace)deadPlayer.Race, deadPlayer.Gender);

            Level = (byte)Math.Max(1, deadPlayer.Level - 5); // Slightly lower than player level
            Realm = eRealm.None; // Neutral
            Flags = eFlags.PEACE | eFlags.DONTSHOWNAME;

            // Position at dead player location
            X = deadPlayer.X;
            Y = deadPlayer.Y;
            Z = deadPlayer.Z;
            Heading = deadPlayer.Heading;
            CurrentRegionID = deadPlayer.CurrentRegionID;

            // Timer for automatic disappearance
            new ECSGameTimer(this, RemoveCorpse, CORPSE_DESPAWN_TIME);
        }

        /// <summary>
        /// Gets the appropriate corpse model based on player race and gender
        /// </summary>
        private ushort GetCorpseModelForRace(eRace race, eGender gender)
        {
            bool isFemale = gender == eGender.Female;

            return race switch
            {
                // Albion races
                eRace.Briton => isFemale ? (ushort)2061 : (ushort)1946,
                eRace.Avalonian => isFemale ? (ushort)2066 : (ushort)1946, 
                eRace.Highlander => (ushort)1944, 
                eRace.Saracen => (ushort)1947, 
                eRace.Inconnu => isFemale ? (ushort)2061 : (ushort)1946, 
                eRace.HalfOgre => (ushort)1945, 

                // Midgard races
                eRace.Norseman => isFemale ? (ushort)2064 : (ushort)1948,
                eRace.Troll => (ushort)1949, 
                eRace.Dwarf => (ushort)1950, 
                eRace.Kobold => isFemale ? (ushort)2062 : (ushort)1948, 
                eRace.Frostalf => (ushort)1951, 
                eRace.Valkyn => isFemale ? (ushort)2064 : (ushort)1948, 

                // Hibernia races
                eRace.Celt => isFemale ? (ushort)2060 : (ushort)1952,
                eRace.Firbolg => (ushort)1953, 
                eRace.Elf => isFemale ? (ushort)2063 : (ushort)1954,
                eRace.Lurikeen => isFemale ? (ushort)2063 : (ushort)1954, 
                eRace.Sylvan => isFemale ? (ushort)2063 : (ushort)1954, 
                eRace.Shar => (ushort)1955, 

                // Default fallback based on realm
                _ => _deadPlayerRealm switch
                {
                    "Albion" => isFemale ? (ushort)2061 : (ushort)1946, // Briton
                    "Midgard" => isFemale ? (ushort)2064 : (ushort)1948, // Norse  
                    "Hibernia" => isFemale ? (ushort)2060 : (ushort)1952, // Celt
                    _ => (ushort)1946 // Default to Briton male
                }
            };
        }

        public override bool AddToWorld()
        {
            SetOwnBrain(new StandardMobBrain());
            RespawnInterval = -1; // Don't respawn

            return base.AddToWorld();
        }

        private int RemoveCorpse(ECSGameTimer timer)
        {
            if (IsAlive)
            {
                Delete();
            }
            return 0;
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            var messages = new List<string>();

            if (player.Level >= 50)
            {
                messages.Add("You are too experienced to loot fallen warriors.");
            }
            else if (_hasBeenLooted)
            {
                messages.Add("This corpse has already been looted.");
            }
            else
            {
                messages.Add($"The corpse of {_deadPlayerName}, a Level {_deadPlayerLevel} {_deadPlayerRealm} warrior.");
                messages.Add("You could try to take their skull as a trophy... but beware of what may happen.");
            }

            return messages;
        }

        #endregion

        #region Static Corpse Spawning Event Handler

public const int CORPSE_SPAWN_DELAY = 25000; // 25 seconds delay before corpse spawns

/// <summary>
/// Initialize the death event handler when the script loads
/// </summary>
[ScriptLoadedEvent]
public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
{
    // Register for player death events
    GameEventMgr.AddHandler(GameLivingEvent.Dying, new DOLEventHandler(OnPlayerDying));
}

/// <summary>
/// Remove the death event handler when the script unloads
/// </summary>
[ScriptUnloadedEvent]
public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
{
    // Unregister the player death event
    GameEventMgr.RemoveHandler(GameLivingEvent.Dying, new DOLEventHandler(OnPlayerDying));
}

/// <summary>
/// Handle player death events
/// </summary>
private static void OnPlayerDying(DOLEvent e, object sender, EventArgs args)
{
    if (!(sender is GamePlayer deadPlayer))
        return;

    if (!(args is DyingEventArgs dyingArgs))
        return;

    // Check if death occurred in RvR zone
    if (deadPlayer.CurrentZone == null || !deadPlayer.CurrentZone.IsRvR)
        return;

    // Check if killed by another player
    GameObject killer = dyingArgs.Killer;
    GamePlayer killerPlayer = null;

    if (killer is GamePlayer)
    {
        killerPlayer = killer as GamePlayer;
    }
    else if (killer is GameNPC npc && npc.Brain is IControlledBrain brain)
    {
        killerPlayer = brain.GetPlayerOwner();
    }

    // Only spawn if killed by another player from a different realm
    if (killerPlayer == null || killerPlayer.Realm == deadPlayer.Realm)
        return;

    // Check if there are players under level 50 nearby from enemy realms
    var nearbyLowLevelPlayers = deadPlayer.GetPlayersInRadius(2000)
        .Where(p => p.Level < 50 && p.Realm != deadPlayer.Realm && p.IsAlive)
        .ToList();

    if (!nearbyLowLevelPlayers.Any())
        return;

    // Start spawn timer instead of spawning immediately
    StartCorpseSpawnTimer(deadPlayer);
}

/// <summary>
/// Start the timer to spawn the corpse after a delay
/// </summary>
private static void StartCorpseSpawnTimer(GamePlayer deadPlayer)
{
    try
    {
        // Create a timer that will spawn the corpse after 25 seconds
        new ECSGameTimer(deadPlayer, timer => SpawnPlayerCorpse(timer, deadPlayer), CORPSE_SPAWN_DELAY);
    }
    catch (Exception ex)
    {
        // Log error
        Console.WriteLine($"Error starting corpse spawn timer: {ex.Message}");
    }
}

/// <summary>
/// Timer callback to spawn the player corpse
/// </summary>
private static int SpawnPlayerCorpse(ECSGameTimer timer, GamePlayer deadPlayer)
{
    try
    {
        // Check if the player is still dead and in the same region
        if (deadPlayer == null || deadPlayer.IsAlive || deadPlayer.CurrentRegion == null)
            return 0;

        // Re-check if there are still players under level 50 nearby from enemy realms
        var nearbyLowLevelPlayers = deadPlayer.GetPlayersInRadius(2000)
            .Where(p => p.Level < 50 && p.Realm != deadPlayer.Realm && p.IsAlive)
            .ToList();

        if (!nearbyLowLevelPlayers.Any())
        {
            // No eligible players nearby anymore, don't spawn corpse
            return 0;
        }

        RvRPlayerCorpse corpse = new RvRPlayerCorpse();
        corpse.InitializeCorpse(deadPlayer);

        if (corpse.AddToWorld())
        {
            // Notify nearby low-level players that corpse has spawned
            var nearbyPlayers = deadPlayer.GetPlayersInRadius(1500)
                .Where(p => p.Level < 50 && p.Realm != deadPlayer.Realm)
                .ToList();

            foreach (var player in nearbyPlayers)
            {
                player.Out.SendMessage($"The corpse of {deadPlayer.Name} materializes before you.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
    catch (Exception ex)
    {
        // Log error
        Console.WriteLine($"Error spawning RvR corpse: {ex.Message}");
    }

    return 0; // Timer only fires once
}

/// <summary>
/// Spawn the player corpse (legacy method - now used by timer)
/// </summary>
private static void SpawnPlayerCorpse(GamePlayer deadPlayer)
{
    // This method is now replaced by the timer callback version
    // Keeping for backward compatibility if needed elsewhere
    SpawnPlayerCorpse(null, deadPlayer);
}

#endregion
    }

    /// <summary>
    /// Keep Lord Handler for skull rewards
    /// </summary>
    public static class KeepLordSkullRewardHandler
    {
        public static bool HandleSkullTurnIn(GamePlayer player, GameNPC keepLord, GameInventoryItem skull)
        {
            // Check if it's an RvR skull (check both base template and unique template IDs)
            if (!skull.Id_nb.StartsWith("rvr_player_skull_") && 
                !skull.Template.Id_nb.StartsWith("rvr_player_skull_") &&
                !skull.Id_nb.StartsWith("rvr_skull_") && 
                !skull.Template.Id_nb.StartsWith("rvr_skull_"))
                return false;

            // Check if keep lord belongs to player's realm
            if (keepLord.Realm != player.Realm)
            {
                player.Out.SendMessage("This keep lord will not accept skulls from you.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Rewards based on player level
            GiveSkullReward(player, skull);

            return true;
        }

        private static void GiveSkullReward(GamePlayer player, GameInventoryItem skull)
        {
            // Remove skull from inventory
            player.Inventory.RemoveItem(skull);

            int rewardLevel = Math.Min((int)player.Level, 49);

            // RR diminishing returns: 100% at RR1L0, scales to 10% at RR3L5, stays 10% after
            double rrMultiplier = 1.0;
            int realmLevel = player.RealmLevel;

            if (realmLevel >= 26)
                rrMultiplier = 0.10;
            else if (realmLevel > 0)
                rrMultiplier = Math.Max(0.10, 1.0 - (realmLevel / 25.0 * 0.9));

            long baseRealmPoints = (long)(rewardLevel * 12);
            long realmPoints = (long)(baseRealmPoints * rrMultiplier);
            player.GainRealmPoints(realmPoints);

            long baseExperience = (long)(rewardLevel * 50);
            long experience = (long)(baseExperience * rrMultiplier);
            player.GainExperience(eXPSource.Other, experience);

            if (Util.Chance(50))
            {
                int goldAmount = Math.Max(5, Math.Min(10, rewardLevel / 5 + 5));
                long baseMoney = Money.GetMoney(0, 0, goldAmount, 0, 0);
                long money = (long)(baseMoney * rrMultiplier);
                player.AddMoney(EMoneySource.SkullReward, money);
                player.Out.SendMessage($"You additionally receive {Money.GetShortString(money)}!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if (rrMultiplier < 1.0)
            {
                int rrRank = (realmLevel / 10) + 1;
                int rrLevel = realmLevel % 10;
                player.Out.SendMessage($"Your Realm Rank (RR{rrRank}L{rrLevel}) has reduced these rewards to {(int)(rrMultiplier * 100)}%.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if (Util.Chance(5))
            {
               // GiveRareReward(player, rewardLevel);
            }
        }
    }
}

// Add the CorpseBrain from DeadBodyLoot.cs
namespace DOL.AI.Brain
{
    public class CorpseBrain : StandardMobBrain
    {
        public CorpseBrain() : base()
        {
            AggroLevel = 100;
            AggroRange = 800; // Smaller range for RvR
            ThinkInterval = 1500;
        }

        public override void Think()
        {
            if (Body.InCombatInLast(20 * 1000) == false && Body.InCombatInLast(25 * 1000) && !HasAggro)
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