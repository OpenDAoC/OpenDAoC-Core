using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// Simple brain that does nothing - for effect NPCs that should have no AI behavior
    /// </summary>
    public class EffectNPCBrain : ABrain
    {
        public override void Think() { /* Do nothing */ }
        public override void KillFSM() { /* Do nothing */ }

        public override bool Start()
        {
            /* Do nothing */
            return true; }

        public override bool Stop()
        {
            /* Do nothing */
            return true;
        }
    }

    /// <summary>
    /// Effect NPC that accompanies exploration chests - invisible, non-interactable visual effect
    /// </summary>
    public class ExplorationChestEffectNPC : GameNPC
    {
        private GamePlayer _intendedPlayer;
        private ExplorationChest _parentChest;

        public ExplorationChestEffectNPC() : base()
        {
            // Default constructor for proper instantiation
        }

        public void Initialize(GamePlayer intendedPlayer, ExplorationChest parentChest)
        {
            _intendedPlayer = intendedPlayer;
            _parentChest = parentChest;

            // Configure the effect NPC following mob command patterns
            Model = 1275;
            Name = "";
            Level = 1;
            Size = GetEffectSize(intendedPlayer);
            Realm = eRealm.None;
            X = parentChest.X;
            Y = parentChest.Y;
            Z = parentChest.Z;
            
            // Basic stats to prevent issues
            Constitution = 1;
            Strength = 1;
            MaxHealth = 1;
            Health = 1;
            
            // Make it non-interactable and without nameplate
            Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;
            
            // Set brain to prevent any AI behavior
            SetOwnBrain(new EffectNPCBrain());
            
            // Mark as not loaded from script (similar to mob creation pattern)
            LoadedFromScript = true;
        }

        /// <summary>
        /// Override visibility - only the intended player can see this effect NPC
        /// </summary>
        public override bool IsVisibleTo(GameObject player)
        {
            return _intendedPlayer != null && player is GamePlayer gamePlayer && 
                   gamePlayer == _intendedPlayer && _parentChest != null && 
                   !_parentChest.ObjectState.Equals(eObjectState.Deleted) &&
                   base.IsVisibleTo(player);
        }

        /// <summary>
        /// Prevent any interaction
        /// </summary>
        public override bool Interact(GamePlayer player)
        {
            return false;
        }

        /// <summary>
        /// Prevent targeting
        /// </summary>
        public override bool IsAttackable => false;

        /// <summary>
        /// No examine messages
        /// </summary>
        public override IList GetExamineMessages(GamePlayer player)
        {
            return new ArrayList();
        }

        /// <summary>
        /// Override to prevent this NPC from being saved to database
        /// </summary>
        public override void SaveIntoDatabase()
        {
            // Do nothing - this is a temporary effect NPC
        }

        /// <summary>
        /// Override to prevent death processing
        /// </summary>
        public override void Die(GameObject killer)
        {
            // Do nothing - effect NPCs should not die normally
        }

        /// <summary>
        /// Get the appropriate effect size based on whether chest has a unique item
        /// </summary>
        private byte GetEffectSize(GamePlayer player)
        {
            // Larger effect for chests with unique items
            if (_parentChest != null && _parentChest.HasUniqueItem)
                return 35; // Bigger for unique item chests
            else
                return 15; // Standard size for consolation chests
        }
    }

    /// <summary>
    /// Exploration chest that spawns when eligible mobs are killed, containing loot from the mob's loot table
    /// Each chest is personalized for a specific player and only visible to them
    /// </summary>
    public class ExplorationChest : GameStaticItemTimed
    {
        private List<DbItemTemplate> _chestLoot = new();
        private GameNPC _sourceMob;
        private GameObject _killer;
        private GamePlayer _intendedPlayer; // The player this chest is meant for
        private bool _hasBeenLooted = false; // Track if this chest has been opened
        private ExplorationChestEffectNPC _effectNPC; // Visual effect NPC
        private DbItemTemplate _predeterminedUniqueItem; // Predetermined unique item for this chest

        /// <summary>
        /// Returns true if this chest contains a unique item (not a consolation prize)
        /// </summary>
        public bool HasUniqueItem => _predeterminedUniqueItem != null;

        // Static tracking to prevent duplicate rewards
        private static readonly Dictionary<string, HashSet<string>> _playerRewardsToday = new();
        private static readonly object _rewardTrackingLock = new();
        
        public ExplorationChest() : base()
        {
            Model = 3474; // Updated chest model
            Name = "exploration chest";
            RemoveDelay = 600000; // 10 minutes
        }

        public ExplorationChest(GameNPC sourceMob, GameObject killer, GamePlayer intendedPlayer, DbItemTemplate predeterminedUniqueItem = null, uint vanishTicks = 300000) : base(vanishTicks)
        {
            _sourceMob = sourceMob;
            _killer = killer;
            _intendedPlayer = intendedPlayer;
            _predeterminedUniqueItem = predeterminedUniqueItem;
            Model = GetChestModel(); // Set model based on whether chest has unique item
            Name = GetChestName(sourceMob);

            X = sourceMob.X;
            Y = sourceMob.Y;
            Z = sourceMob.Z;
            Heading = sourceMob.Heading;
            CurrentRegion = sourceMob.CurrentRegion;

            // Set the intended player as the only owner
            Owners.Add(intendedPlayer);

            GenerateChestLoot();
        }

        /// <summary>
        /// Override AddToWorld to also spawn the effect NPC
        /// </summary>
        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            // Create and spawn the effect NPC following mob creation patterns
            if (_intendedPlayer != null && _effectNPC == null)
            {
                try
                {
                    _effectNPC = new ExplorationChestEffectNPC();
                    _effectNPC.Initialize(_intendedPlayer, this);
                    
                    // Set position with slight offset from chest
                    _effectNPC.X = X;
                    _effectNPC.Y = Y;
                    _effectNPC.Z = Z;
                    _effectNPC.Heading = Heading;
                    _effectNPC.CurrentRegion = CurrentRegion;
                    
                    // Add to world
                    if (!_effectNPC.AddToWorld())
                    {
                        _effectNPC = null;
                        return true; // Don't fail chest creation if effect NPC fails
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ExplorationChest] Error creating effect NPC: {ex.Message}");
                    _effectNPC = null;
                    // Continue anyway - chest should work without effect
                }
            }

            return true;
        }

        /// <summary>
        /// Override RemoveFromWorld to also remove the effect NPC
        /// </summary>
        public override bool RemoveFromWorld()
        {
            // Remove the effect NPC first
            if (_effectNPC != null)
            {
                try
                {
                    _effectNPC.RemoveFromWorld();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ExplorationChest] Error removing effect NPC: {ex.Message}");
                }
                finally
                {
                    _effectNPC = null;
                }
            }

            return base.RemoveFromWorld();
        }

        /// <summary>
        /// Override Delete to ensure effect NPC is cleaned up
        /// </summary>
        public override void Delete()
        {
            if (_effectNPC != null)
            {
                try
                {
                    _effectNPC.Delete();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ExplorationChest] Error deleting effect NPC: {ex.Message}");
                }
                finally
                {
                    _effectNPC = null;
                }
            }

            base.Delete();
        }

        private string GetChestName(GameNPC sourceMob)
        {
            if (sourceMob.IsNamed)
                return $"{sourceMob.Name}'s treasure";
            else
                return "exploration chest";
        }

        /// <summary>
        /// Get the appropriate chest model based on whether chest has a unique item
        /// </summary>
        private ushort GetChestModel()
        {
            // Larger chest model for unique items, smaller for consolation prizes
            if (_predeterminedUniqueItem != null)
                return 1596; // Large chest model for unique items
            else
                return 3474; // Small chest model for consolation prizes
        }

        /// <summary>
        /// Check if this player has already received rewards from this mob today
        /// </summary>
        public static bool HasPlayerReceivedRewardToday(GamePlayer player, string mobName)
        {
            //For now, return false here; as we don't wanna gate this (for now) - empty oct 9th
            return false;

            lock (_rewardTrackingLock)
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                string playerKey = $"{player.InternalID}_{today}";
                
                if (!_playerRewardsToday.ContainsKey(playerKey))
                    _playerRewardsToday[playerKey] = new HashSet<string>();
                    
                return _playerRewardsToday[playerKey].Contains(mobName.ToLower());
            }
        }

        /// <summary>
        /// Mark this player as having received a reward from this mob today
        /// </summary>
        private void MarkPlayerRewardReceived(GamePlayer player, string mobName)
        {
            lock (_rewardTrackingLock)
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                string playerKey = $"{player.InternalID}_{today}";
                
                if (!_playerRewardsToday.ContainsKey(playerKey))
                    _playerRewardsToday[playerKey] = new HashSet<string>();
                    
                _playerRewardsToday[playerKey].Add(mobName.ToLower());
            }
        }

        /// <summary>
        /// Clean up old reward tracking data (call periodically)
        /// </summary>
        public static void CleanupOldRewardData()
        {
            lock (_rewardTrackingLock)
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                var keysToRemove = _playerRewardsToday.Keys.Where(key => !key.EndsWith(today)).ToList();
                
                foreach (string key in keysToRemove)
                {
                    _playerRewardsToday.Remove(key);
                }
            }
        }

        /// <summary>
        /// Override visibility - only the intended player can see this chest
        /// </summary>
        public override bool IsVisibleTo(GameObject player)
        {
            return _intendedPlayer != null && player is GamePlayer gamePlayer && gamePlayer == _intendedPlayer && base.IsVisibleTo(player);
        }

        private void GenerateChestLoot()
        {
            if (_sourceMob == null || _killer == null || _intendedPlayer == null)
                return;

            // If we have a predetermined unique item, add it
            if (_predeterminedUniqueItem != null)
            {
                _chestLoot.Add(_predeterminedUniqueItem);

                // Full money reward for unique item chests
                DbItemTemplate money = new DbItemTemplate
                {
                    Model = 488,
                    Name = "small bag of coins",
                    Level = 0,
                    Price = CalculateMoneyReward() / 4 //If the chest has an item, 
                };
                _chestLoot.Add(money);
            }
            else
            {
                // Consolation prize: smaller money reward
                _chestLoot.Add(CreateConsolationPrize());
            }
        }

        private DbItemTemplate CreateConsolationPrize()
        {
            return new DbItemTemplate
            {
                Model = 488,
                Name = "bag of coins",
                Level = 0,
                Price = CalculateMoneyReward() // Reduced consolation reward
            };
        }

        private long CalculateMoneyReward()
        {
            if (_sourceMob == null)
                return 100;

            /*
            int level = Math.Max(_sourceMob.Level, (byte) 1);
            long baseAmount = 50 + (level * level * 2);
            
            if (_sourceMob.IsNamed)
                baseAmount *= 3;
                
            return baseAmount + Util.Random(0, (int)(baseAmount * 0.5));*/


            int minLoot = ServerProperties.Properties.LARGECHEST_MULTIPLIER * (_sourceMob.Level * _sourceMob.Level * _sourceMob.Level);
            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * ServerProperties.Properties.MONEY_DROP);
            moneyCount = moneyCount / 5;

            if (CurrentRegionID == 249) // DF
            {
                moneyCount = moneyCount / 4;
            }

            return moneyCount;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // Only the intended player can interact with this chest
            if (player != _intendedPlayer)
            {
                // This shouldn't happen due to IsVisibleTo, but just in case
                return false;
            }

            // Check if already looted
            if (_hasBeenLooted)
            {
                player.Out.SendMessage("The chest is empty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                Delete();
                return true;
            }

            // Lock the chest during interaction
            lock (_pickUpLock)
            {
                if (_chestLoot.Count == 0)
                {
                    player.Out.SendMessage("The chest is empty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Delete();
                    return true;
                }

                // Show loot window or auto-distribute items
                DistributeLoot(player);
                _hasBeenLooted = true;

                // Mark that this player received rewards from this mob ONLY if they got a unique item
                // (not for consolation prizes, so they can still win a unique item on next kill)
                if (_sourceMob != null && _predeterminedUniqueItem != null)
                {
                    MarkPlayerRewardReceived(player, _sourceMob.Name);
                }
            }

            return true;
        }

        private void DistributeLoot(GamePlayer player)
        {
            List<string> lootMessages = new();
            bool inventoryFull = false;

            foreach (DbItemTemplate itemTemplate in _chestLoot.ToList())
            {
                if (GameMoney.IsItemMoney(itemTemplate.Name))
                {
                    // Handle money
                    player.AddMoney(EMoneySource.Exploration, itemTemplate.Price);
                    lootMessages.Add($"You receive {Money.GetString(itemTemplate.Price)}!");
                    _chestLoot.Remove(itemTemplate);
                }
                else
                {
                    // Handle regular items
                    GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                    if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                    {
                        lootMessages.Add($"You receive {item.GetName(1, false)}!");
                        _chestLoot.Remove(itemTemplate);

                        // Broadcast to nearby players that this player received a unique item from the chest
                        List<GamePlayer> nearbyPlayers = player.GetPlayersInRadius(WorldMgr.INFO_DISTANCE);
                        foreach (GamePlayer nearbyPlayer in nearbyPlayers)
                        {
                            if (nearbyPlayer != player)
                            {
                                nearbyPlayer.Out.SendMessage($"{player.Name} receives {item.GetName(1, false)} from the chest!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            }
                        }

                        // Trigger LootItem action
                        if (player is BTPlayer btPlayer)
                        {
                            btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item));
                        }
                    }
                    else
                    {
                        inventoryFull = true;
                        break;
                    }
                }
            }

            // Send loot messages
            foreach (string message in lootMessages)
            {
                player.Out.SendMessage(message, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            if (inventoryFull)
            {
                player.Out.SendMessage("Your inventory is full! Some items remain in the chest.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (_chestLoot.Count == 0)
            {
                // All items taken, remove the chest
                player.Out.SendMessage("You have emptied the exploration chest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                Delete();
            }
        }

        public override TryPickUpResult TryAutoPickUp(IGameStaticItemOwner itemOwner)
        {
            // Exploration chests cannot be auto-picked up
            return TryPickUpResult.DoesNotWant;
        }

        public override TryPickUpResult TryPickUp(GamePlayer source, IGameStaticItemOwner itemOwner)
        {
            return Interact(source) ? TryPickUpResult.Success : TryPickUpResult.DoesNotWant;
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            IList list = base.GetExamineMessages(player);
            
            if (player == _intendedPlayer)
            {
                if (_hasBeenLooted)
                {
                    list.Add("This chest has already been opened.");
                }
                else
                {
                    list.Add("This chest contains treasures from your recent victory.");
                    if (HasPlayerReceivedRewardToday(player, _sourceMob?.Name ?? "unknown"))
                    {
                        list.Add("You have already received full rewards from this creature today.");
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// Create a personalized exploration chest for a specific player
        /// </summary>
        public static ExplorationChest CreateForPlayer(GameNPC mob, GameObject killer, GamePlayer intendedPlayer, DbItemTemplate predeterminedUniqueItem = null)
        {
            if (mob?.CurrentRegion == null || intendedPlayer == null)
                return null;

            try
            {
                ExplorationChest chest = new ExplorationChest(mob, killer, intendedPlayer, predeterminedUniqueItem);
                chest.CurrentRegion = mob.CurrentRegion;
                return chest;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ExplorationChest] Error creating chest for player {intendedPlayer.Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Legacy method for backwards compatibility - creates for killer only
        /// </summary>
        public static ExplorationChest CreateForMob(GameNPC mob, GameObject killer)
        {
            GamePlayer player = killer as GamePlayer;
            if (player == null && killer is GameNPC npc && npc.Brain is IControlledBrain brain)
            {
                player = brain.GetPlayerOwner();
            }
            
            return player != null ? CreateForPlayer(mob, killer, player) : null;
        }
    }
} 