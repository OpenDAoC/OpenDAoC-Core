using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public class PredatorService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        
        // Collections
        private static readonly List<GamePlayer> _queuedPlayers = new();
        private static readonly List<PredatorBounty> _bounties = new();
        public static Dictionary<GamePlayer, long> PlayersOnCooldown = new();
        public static Dictionary<GamePlayer, long> HunterMessagingCooldowns = new();
        public static Dictionary<GamePlayer, long> OutOfBoundsTracking = new();
        public static Dictionary<GamePlayer, long> OutOfBoundsMessagingCooldowns = new();
    
        // Timing variables
        private static long lastMatchTick = 0;
        private static long lastResetTick = 0;
        private static long lastBoundsCheck = 0;
        private static long preyTrackMessageCooldown = 45;
        private static long outofBoundsMessageCooldown = 10;
        private static long boundsCheckInterval = 5;
        
        public static void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (lastMatchTick + Properties.PREDATOR_MATCH_INTERVAL * 1000 <= currentTime) // seconds
            {
                try
                {
                    FillWaitingPlayers(); //make a new bounty for any players waiting in the queue
                    MatchPlayers(); //fill any empty Prey values with a randomly chosen player from another realm
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to match players: {e}");
                }
                lastMatchTick = currentTime;
            }

            if (lastResetTick + Properties.PREDATOR_RESET_INTERVAL * 60000 <= currentTime) // minutes
            {
                try
                {
                    FullReset();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to reset PredatorManager: {e}");
                }
                lastResetTick = currentTime;
            }

            var bountiesToRemove = new List<PredatorBounty>();

            foreach (var bounty in _bounties)
            {
                try
                {
                    if (!HunterMessagingCooldowns.ContainsKey(bounty.Predator))
                        HunterMessagingCooldowns.Add(bounty.Predator, 0);

                    if (HunterMessagingCooldowns[bounty.Predator] + preyTrackMessageCooldown * 1000 <= currentTime)
                    {
                        BroadcastPreyMessage(bounty.Predator);
                        HunterMessagingCooldowns[bounty.Predator] = currentTime + (Util.Random(2000) - 1000);
                    }

                    if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
                    {
                        // Check if player is invalid (offline, dead, etc.)
                        if (!IsPlayerValid(bounty.Predator))
                        {
                            log.Info($"[PREDATOR] Disqualifying player {bounty.Predator.Name} ({bounty.Predator.Realm}) - Player invalid (offline/dead/disconnected)");
                            CleanupAndDisqualifyPlayer(bounty.Predator, "You have been removed from the hunt due to connection issues.");
                            bountiesToRemove.Add(bounty);
                            continue;
                        }

                        // Check if player is out of bounds
                        if (IsPlayerOutOfBounds(bounty.Predator))
                        {
                            // Initialize tracking if this is the first time out of bounds
                            if (!OutOfBoundsTracking.ContainsKey(bounty.Predator))
                            {
                                OutOfBoundsTracking[bounty.Predator] = currentTime;
                                log.Info($"[PREDATOR] Player {bounty.Predator.Name} ({bounty.Predator.Realm}) went out of bounds in {bounty.Predator.CurrentZone?.Description ?? "Unknown Zone"}");
                            }

                            TimeSpan timeLeft = TimeSpan.FromMilliseconds(
                                Properties.PREDATOR_OUT_OF_BOUNDS_TIMEOUT * 1000 -
                                (currentTime - OutOfBoundsTracking[bounty.Predator])
                            );

                            if (timeLeft.TotalMilliseconds <= 0)
                            {
                                // Time has expired, remove player and add to cooldown
                                log.Info($"[PREDATOR] Disqualifying player {bounty.Predator.Name} ({bounty.Predator.Realm}) - Out of bounds timeout ({Properties.PREDATOR_OUT_OF_BOUNDS_TIMEOUT}s exceeded)");
                                
                                bounty.Predator.Out.SendMessage(
                                    "You have strayed from the hunting grounds for too long. Your connection to nature's primal forces fades.",
                                    eChatType.CT_Important,
                                    eChatLoc.CL_SystemWindow);

                                CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                bountiesToRemove.Add(bounty);
                            }
                            else if (OutOfBoundsMessagingCooldowns.GetValueOrDefault(bounty.Predator, 0) + outofBoundsMessageCooldown * 1000 <= currentTime)
                            {
                                SendOutOfBoundsMessage(bounty.Predator, timeLeft);
                                OutOfBoundsMessagingCooldowns[bounty.Predator] = currentTime;
                            }
                        }
                        else
                        {
                            // Player is back in bounds, clear out of bounds tracking
                            if (OutOfBoundsTracking.ContainsKey(bounty.Predator))
                            {
                                log.Info($"[PREDATOR] Player {bounty.Predator.Name} ({bounty.Predator.Realm}) returned to valid hunting grounds");
                                OutOfBoundsTracking.Remove(bounty.Predator);
                                OutOfBoundsMessagingCooldowns.Remove(bounty.Predator);
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to message hunter: {e}");
                }

                // Helper method to format and send the message
                static void SendOutOfBoundsMessage(GamePlayer player, TimeSpan timeLeft)
                {
                    string message = $"You are out of bounds. You have {timeLeft.Minutes}m {timeLeft.Seconds}s to return to the hunt.";
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            // Update bounds check timestamp after processing all bounties
            if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
            {
                lastBoundsCheck = currentTime;
            }

                          foreach (var bounty in bountiesToRemove)
              {
                  RemovePlayer(bounty.Predator);
              }
          }
        
        public static void FullReset()
        {
            log.Info($"[PREDATOR] Performing full reset - {_bounties.Count} active hunters, {_queuedPlayers.Count} queued players");
            
            //if anyone is currently hunting, put them back in the queue if they're still valid
            foreach (var active in _bounties)
            {
                if (IsPlayerValid(active.Predator) && !_queuedPlayers.Contains(active.Predator))
                {
                    _queuedPlayers.Add(active.Predator);
                }
                else if (!IsPlayerValid(active.Predator))
                {
                    log.Info($"[PREDATOR] Not re-queueing invalid player {active.Predator?.Name ?? "Unknown"} during reset");
                }
            }

            _bounties.Clear();
            
            // Clean up invalid players from queue
            CleanupQueuedPlayers();
            
            FillWaitingPlayers();
            MatchPlayers();
            
            log.Info($"[PREDATOR] Reset completed - {_bounties.Count} active hunters, {_queuedPlayers.Count} queued players");
        }
        
        public static void FillWaitingPlayers()
        {
            if (_queuedPlayers.Count < 1)
                return;
            
            // First, clean up any invalid players from the queue
            CleanupQueuedPlayers();
            
            if (_queuedPlayers.Count < 1)
                return;
                
            List<GamePlayer> playersToRemove = new List<GamePlayer>();

            foreach (var queuedPlayer in _queuedPlayers)
            {
                // Double-check player is still valid before creating bounty
                if (IsPlayerValid(queuedPlayer) && GetBountyForPredator(queuedPlayer) == null)
                {
                    _bounties.Add(new PredatorBounty(queuedPlayer, null));
                    log.Info($"[PREDATOR] Moved {queuedPlayer.Name} ({queuedPlayer.Realm}) from queue to active hunt");
                }
                else if (!IsPlayerValid(queuedPlayer))
                {
                    log.Info($"[PREDATOR] Skipping invalid queued player {queuedPlayer?.Name ?? "Unknown"}");
                }
                playersToRemove.Add(queuedPlayer);
            }
            
            foreach (var player in playersToRemove)
            {
                _queuedPlayers.Remove(player);
            }
        }
        
        public static void MatchPlayers()
        {
            // Get all active predators grouped by realm
            var predatorsByRealm = _bounties
                .Where(b => IsPlayerValid(b.Predator))
                .GroupBy(b => b.Predator.Realm)
                .ToDictionary(g => g.Key, g => g.ToList());

            if (predatorsByRealm.Count < 2)
            {
                // Need at least 2 realms to create cross-realm matches
                return;
            }

            // Create optimized cross-realm assignments
            CreateOptimalCrossRealmChains(predatorsByRealm);
        }

        private static void CreateOptimalCrossRealmChains(Dictionary<eRealm, List<PredatorBounty>> predatorsByRealm)
        {
            var realms = predatorsByRealm.Keys.ToList();
            
            // Clear existing prey assignments to rebuild optimal chains
            foreach (var bounty in _bounties)
            {
                bounty.Prey = null;
            }

            // Assign prey for each realm from the other two realms randomly
            foreach (var currentRealm in realms)
            {
                var hunters = predatorsByRealm[currentRealm];
                
                // Get all potential prey from the other realms (not current realm)
                var availablePrey = predatorsByRealm
                    .Where(kvp => kvp.Key != currentRealm)
                    .SelectMany(kvp => kvp.Value.Select(b => b.Predator))
                    .Where(p => IsPlayerValid(p))
                    .ToList();

                if (!availablePrey.Any())
                    continue;

                // Randomize both hunters and available prey
                hunters = hunters.OrderBy(_ => Guid.NewGuid()).ToList();
                availablePrey = availablePrey.OrderBy(_ => Guid.NewGuid()).ToList();

                // Assign prey to hunters from this realm
                for (int i = 0; i < hunters.Count; i++)
                {
                    var hunter = hunters[i];
                    
                    // Try to find a suitable prey using weighted random selection
                    var assignedPrey = SelectOptimalPreyRandomly(hunter, availablePrey);
                    
                    if (assignedPrey != null)
                    {
                        // Only assign if not creating a mutual hunt (A hunts B, B hunts A)
                        if (!WouldCreateMutualHunt(hunter.Predator, assignedPrey))
                        {
                            hunter.Prey = assignedPrey;
                            
                            // Notify the predator of their new prey
                            hunter.Predator.Out.SendMessage(
                                $"You catch the scent of {hunter.Prey.Name} on the wind, guiding you to {hunter.Prey.CurrentZone.Description}. Let the hunt begin!", 
                                eChatType.CT_ScreenCenterSmaller_And_CT_System, 
                                eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }

            // Second pass: assign remaining hunters using fallback logic
            var unassignedHunters = _bounties.Where(b => b.Prey == null).ToList();
            foreach (var hunter in unassignedHunters)
            {
                var fallbackPrey = FindBestPreyMatchFallback(hunter);
                if (fallbackPrey != null)
                {
                    hunter.Prey = fallbackPrey;
                    hunter.Predator.Out.SendMessage(
                        $"You catch the scent of {hunter.Prey.Name} on the wind, guiding you to {hunter.Prey.CurrentZone.Description}. Let the hunt begin!", 
                        eChatType.CT_ScreenCenterSmaller_And_CT_System, 
                        eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static GamePlayer SelectOptimalPreyRandomly(PredatorBounty hunter, List<GamePlayer> availablePrey)
        {
            if (!availablePrey.Any())
                return null;

            // Score all potential prey and create weighted selection
            var scoredPrey = availablePrey.Select(prey => new
            {
                Player = prey,
                Score = CalculateBalancedPreyScore(hunter.Predator, prey)
            })
            .Where(x => x.Score > -999) // Filter out invalid players
            .ToList();

            if (!scoredPrey.Any())
                return null;

            // Normalize scores to positive values for weighted selection
            double minScore = scoredPrey.Min(x => x.Score);
            var normalizedPrey = scoredPrey.Select(x => new
            {
                x.Player,
                Weight = Math.Max(1, x.Score - minScore + 100) // Ensure positive weights
            }).ToList();

            // Weighted random selection - higher scores have better chance
            double totalWeight = normalizedPrey.Sum(x => x.Weight);
            double randomValue = Util.RandomDouble() * totalWeight;
            
            double currentWeight = 0;
            foreach (var prey in normalizedPrey)
            {
                currentWeight += prey.Weight;
                if (randomValue <= currentWeight)
                {
                    return prey.Player;
                }
            }

            // Fallback to first valid prey if weighted selection fails
            return normalizedPrey.First().Player;
        }

        private static bool WouldCreateMutualHunt(GamePlayer hunter, GamePlayer potentialPrey)
        {
            // Check if the potential prey is already hunting the hunter
            return IsHunting(potentialPrey, hunter);
        }

        private static GamePlayer FindBestPreyMatchFallback(PredatorBounty bounty)
        {
            var availablePlayers = _bounties
                .Select(b => b.Predator)
                .Where(p => p != bounty.Predator)
                .Where(p => p.Realm != bounty.PrimaryRealm)
                .Where(p => IsPlayerValid(p))
                .ToList();

            if (!availablePlayers.Any())
                return null;

            // Score each potential prey with improved balanced scoring
            var scoredPrey = availablePlayers.Select(player => new
            {
                Player = player,
                Score = CalculateBalancedPreyScore(bounty.Predator, player)
            }).ToList();

            // Sort by score (higher is better) and get the best match
            return scoredPrey.OrderByDescending(x => x.Score).First().Player;
        }
        
        private static double CalculateBalancedPreyScore(GamePlayer hunter, GamePlayer potentialPrey)
        {
            // Check if either player is offline or invalid
            if (!IsPlayerValid(hunter))
            {
                RemovePlayer(hunter);
                return -9999;
            }

            if (!IsPlayerValid(potentialPrey))
            {
                RemovePlayer(potentialPrey);
                return -9999;
            }
           
            double score = 100; // Base score

            // Heavily penalize if the prey is already hunting the hunter (mutual hunt)
            if (IsHunting(potentialPrey, hunter))
                score -= 1000;

            // Light penalty if the prey is already being hunted (we want balanced distribution)
            if (IsBeingHunted(potentialPrey))
                score -= 100; // Reduced from 500 to allow better distribution

            // Bonus if the prey isn't hunting anyone yet
            if (!HasActivePrey(potentialPrey))
                score += 150;

            // Bigger bonus if the prey isn't being hunted yet
            if (!IsBeingHunted(potentialPrey))
                score += 200;

            // Penalty based on how many hunters this prey already has
            int hunterCount = GetHuntersFor(potentialPrey).Count;
            score -= hunterCount * 50;

            // Add randomness to prevent static patterns
            score += Util.RandomDouble() * 50;

            return score;
        }

        public static void AddPlayer(GamePlayer player)
        {
            if (PlayersOnCooldown.Keys.Contains(player))
            {
                if (PlayersOnCooldown[player] + Properties.PREDATOR_ABUSE_TIMEOUT * 60000 >=
                    GameLoop.GameLoopTime)
                {
                    long timeLeft = Math.Abs(Properties.PREDATOR_ABUSE_TIMEOUT * 60000 + PlayersOnCooldown[player] -
                                             GameLoop.GameLoopTime);
                    player.Out.SendMessage("You recently abandoned the hunt. " +
                                           "Your body needs " + TimeSpan.FromMilliseconds(timeLeft).Minutes + "m "
                                           + TimeSpan.FromMilliseconds(timeLeft).Seconds + "s" +
                                           " to recover before you may rejoin.", eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is on cooldown for {TimeSpan.FromMilliseconds(timeLeft).Minutes}m {TimeSpan.FromMilliseconds(timeLeft).Seconds}s");
                    return;
                }
                PlayersOnCooldown.Remove(player);
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) cooldown expired, allowing rejoin");
            }
            
            if (!_queuedPlayers.Contains(player) && !PlayerIsActive(player))
            {
                _queuedPlayers.Add(player);
                player.Out.SendMessage("You tune your senses to the pulse of nature. New prey is sure to arrive soon.", eChatType.CT_ScreenCenterSmaller_And_CT_System,
                    eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) joined the hunt queue from {player.CurrentZone?.Description ?? "Unknown Zone"}");
            }
            else if (PlayerIsActive(player))
            {
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is already active");
            }
            else if (_queuedPlayers.Contains(player))
            {
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is already queued");
            }
        }

        public static void RemovePlayer(GamePlayer player)
        {
            if (player == null) return;
            
            bool wasQueued = _queuedPlayers.Remove(player);
            bool wasActive = false;
            
            // Check if they're a predator in any bounty
            var predatorBounty = GetBountyForPredator(player);
            if (predatorBounty != null)
            {
                _bounties.Remove(predatorBounty);
                wasActive = true;
                log.Info($"[PREDATOR] Removed {player.Name} ({player.Realm}) as active predator");
            }
    
            // Check if they're prey in any bounty
            var preyBounties = _bounties.Where(b => b.Prey == player).ToList();
            foreach (var bounty in preyBounties)
            {
                bounty.Prey = null; // Remove them as prey
                wasActive = true;
                log.Info($"[PREDATOR] Removed {player.Name} ({player.Realm}) as prey for {bounty.Predator.Name}");
                
                // Try to find a new prey for this predator
                var bestPrey = FindBestPreyMatchFallback(bounty);
                if (bestPrey != null)
                {
                    bounty.Prey = bestPrey;
                    bounty.Predator.Out.SendMessage($"Your prey had fled the frontiers. Your sights turn instead to {bestPrey.Name} in {bestPrey.CurrentZone.Description}.", eChatType.CT_ScreenCenterSmaller_And_CT_System, eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] Reassigned {bounty.Predator.Name}'s target to {bestPrey.Name}");
                }
                else
                {
                    log.Info($"[PREDATOR] Could not find replacement prey for {bounty.Predator.Name}");
                }
            }
            
            // Clean up all tracking for this player
            HunterMessagingCooldowns.Remove(player);
            OutOfBoundsTracking.Remove(player);
            OutOfBoundsMessagingCooldowns.Remove(player);
            
            if (wasQueued || wasActive)
            {
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) completely removed from predator system");
            }
        }
        
        private static void CleanupAndDisqualifyPlayer(GamePlayer player, string customMessage)
        {
            // Add to cooldown to prevent immediate rejoin
            PlayersOnCooldown[player] = GameLoop.GameLoopTime;
            
            // Clean up tracking dictionaries
            OutOfBoundsTracking.Remove(player);
            OutOfBoundsMessagingCooldowns.Remove(player);
            HunterMessagingCooldowns.Remove(player);
            
            // Send custom message if provided
            if (!string.IsNullOrEmpty(customMessage) && player.Client != null && player.Client.IsPlaying)
            {
                try
                {
                    player.Out.SendMessage(customMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                catch (Exception ex)
                {
                    log.Warn($"[PREDATOR] Failed to send message to disqualified player {player.Name}: {ex.Message}");
                }
            }
        }

        private static void CleanupQueuedPlayers()
        {
            var invalidPlayers = _queuedPlayers.Where(p => !IsPlayerValid(p)).ToList();
            foreach (var invalidPlayer in invalidPlayers)
            {
                _queuedPlayers.Remove(invalidPlayer);
                log.Info($"[PREDATOR] Removed invalid player {invalidPlayer?.Name ?? "Unknown"} from queue");
            }
        }

        public static void DisqualifyPlayer(GamePlayer player)
        {
            log.Info($"[PREDATOR] Manually disqualifying player {player.Name} ({player.Realm}) - User abandoned hunt");
            CleanupAndDisqualifyPlayer(player, null);
            RemovePlayer(player);
        }
        
        public static bool PlayerIsActive(GamePlayer player)
        {
            return (_bounties.FirstOrDefault(bounty => bounty.Predator == player) != null ||
                    _bounties.FirstOrDefault(bounty => bounty.Prey == player) != null);
        }
        

        


        public static List<GamePlayer> GetQueuedPlayers()
        {
            return _queuedPlayers;
        }
        
        public static bool IsPlayerQueued(GamePlayer player)
        {
            return _queuedPlayers.Contains(player);
        }
        
        private static bool IsPlayerValid(GamePlayer player)
        {
            if (player == null) return false;
            if (!player.IsAlive) return false;
            if (player.Client?.Account == null) return false;
            if (!player.Client.IsPlaying) return false;

            return true;
        }

        private static bool IsPlayerOutOfBounds(GamePlayer player)
        {
            AbstractArea area = player.CurrentZone.GetAreasOfSpot(player.X, player.Y, player.Z)
                .FirstOrDefault() as AbstractArea;

            //if user is not in an RvR zone, or is in DF
            if ((!player.CurrentZone.IsRvR
                 && area is not {Description: "Druim Ligen"})
                || player.CurrentZone.ID == 249)
                return true;
            
            // Check if player is near a friendly keep
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (keep.Realm == player.Realm && player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z))< 3000)
                    return true;
            }
            
            return false;
        }

        private static bool IsHunting(GamePlayer predator, GamePlayer prey)
        {
            var bounty = _bounties.FirstOrDefault(b => b.Predator == predator);
            return bounty?.Prey == prey;
        }

        private static bool IsBeingHunted(GamePlayer player)
        {
            return _bounties.Any(b => b.Prey == player);
        }

        private static bool HasActivePrey(GamePlayer player)
        {
            var bounty = _bounties.FirstOrDefault(b => b.Predator == player);
            return bounty?.Prey != null;
        }
        
        public static void PreyKillsPredator(PredatorBounty bounty)
        {
            if (bounty?.Prey == null || bounty.Predator == null) return;

            GamePlayer predator = bounty.Predator;
            GamePlayer prey = bounty.Prey;
    
            // Calculate damage proportions using the same logic as AbstractServerRules
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage) 
                ? predatorDamage / prey.XPGainers.Values.Sum()
                : 0;
    
            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.XPGainers.Values.Sum()
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";
            
            foreach (var activeBounty in _bounties)
            {
                activeBounty.Predator.Out.SendMessage(
                    $"A primal roar echoes throughout {locationMessage} as {prey.Name} triumphs over their hunter!",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            // Award full reward to prey for successful defense
            int preyReward = (int)(bounty.Reward * preyDamagePercent);
            prey.GainRealmPoints(preyReward , false, false);
            prey.Out.SendMessage(
                $"You receive {preyReward} realm points for defeating your hunter!", 
                eChatType.CT_Important, 
                eChatLoc.CL_SystemWindow);
                
            //Award partial to killer based on damage dealt
            int predatorReward = (int)(bounty.Reward * predatorDamagePercent * .75);
            predator.GainRealmPoints(predatorReward, false, false);
            predator.Out.SendMessage(
                $"Your hunt fails, but you receive {predatorReward} realm points for your efforts!", 
                eChatType.CT_Important, 
                eChatLoc.CL_SystemWindow);

            bounty.KillStreak = 0;
        }

        public static void PredatorKillsPrey(PredatorBounty bounty)
        {
            if (bounty?.Prey == null || bounty.Predator == null) return;

            GamePlayer predator = bounty.Predator;
            GamePlayer prey = bounty.Prey;
    
            // Calculate damage proportions using the same logic as AbstractServerRules
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage) 
                ? predatorDamage / prey.XPGainers.Values.Sum() * (1 - (double)predator.Health / predator.MaxHealth)
                : 0;
    
            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.XPGainers.Values.Sum() * (1 - (double)prey.Health / prey.MaxHealth)
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";
            
            // Broadcast kill message to all active hunters
            foreach (var activeBounty in _bounties)
            {
                activeBounty.Predator.Out.SendMessage(
                    $"A primal roar echoes throughout {locationMessage} as {predator.Name} claims their prey!", 
                    eChatType.CT_System, 
                    eChatLoc.CL_SystemWindow);
            }

            // Award scaled reward to predator based on damage
            int predatorReward = (int)(bounty.Reward * predatorDamagePercent);
            if (predatorReward > 0)
            {
                predator.GainRealmPoints(predatorReward, false, false);
                predator.Out.SendMessage(
                    $"You receive {predatorReward} realm points for slaying your prey!", 
                    eChatType.CT_Important, 
                    eChatLoc.CL_SystemWindow);
            }

            // Award scaled reward to prey based on their damage to predator
            int preyReward = (int)(bounty.Reward * preyDamagePercent * .85);  //max 85% of reward for defense
            if (preyReward > 0)
            {
                prey.GainRealmPoints(preyReward, false, false);
                prey.Out.SendMessage(
                    $"You receive {preyReward} realm points for a valiant defense!", 
                    eChatType.CT_Important, 
                    eChatLoc.CL_SystemWindow);
            }

            bounty.KillStreak++;
            bounty.Prey = null;
        }
        
        private static void BroadcastPreyMessage(GamePlayer player)
        {
            var activeBounty = _bounties.FirstOrDefault(b => b.Predator == player);
            if (activeBounty == null) return;
            if (activeBounty.Prey == null) return;
            if (!activeBounty.Prey.IsAlive) return;
            if(activeBounty.Prey.CurrentZone != activeBounty.Predator.CurrentZone) return;
            if (activeBounty.Predator.InCombat && activeBounty.Prey.InCombat) return;
            
            
            if(activeBounty.Predator.GetDistanceTo(activeBounty.Prey) > WorldMgr.VISIBILITY_DISTANCE)
                activeBounty.Predator.Out.SendMessage($"You sense your prey to the {GetCardinalDirection(activeBounty.Prey.GetHeading(activeBounty.Predator))}", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            else
            {
                activeBounty.Predator.Out.SendMessage($"Your prey is {activeBounty.Predator.GetDistanceTo(activeBounty.Prey):N0} units {GetCardinalDirection(activeBounty.Prey.GetHeading(activeBounty.Predator))}!", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                if (!IsHunting(activeBounty.Prey, activeBounty.Predator))
                    activeBounty.Prey.Out.SendMessage($"You sense eyes upon you! Your hunter is nearby.", eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            }
        }
        
        public static string GetCardinalDirection(ushort heading)
        {
            // Each cardinal direction covers 512 units (4096 / 8)
            // North     = 3840 - 4096 & 0 - 256     (Center at 0/4096)
            // Northeast = 256 - 768                  (Center at 512)
            // East      = 768 - 1280                (Center at 1024)
            // Southeast = 1280 - 1792               (Center at 1536)
            // South     = 1792 - 2304               (Center at 2048)
            // Southwest = 2304 - 2816               (Center at 2560)
            // West      = 2816 - 3328               (Center at 3072)
            // Northwest = 3328 - 3840               (Center at 3584)

            if (heading > 3840 || heading <= 256)
                return "N";
            if (heading > 256 && heading <= 768)
                return "NE";
            if (heading > 768 && heading <= 1280)
                return "E";
            if (heading > 1280 && heading <= 1792)
                return "SE";
            if (heading > 1792 && heading <= 2304)
                return "S";
            if (heading > 2304 && heading <= 2816)
                return "SW";
            if (heading > 2816 && heading <= 3328)
                return "W";
            if (heading > 3328 && heading <= 3840)
                return "NW";
        
            return "Unknown"; // Default fallback
        }
        
        public static PredatorBounty GetBountyForPredator(GamePlayer predator)
        {
            return _bounties.FirstOrDefault(bounty => bounty.Predator == predator);
        }

        public static List<GamePlayer> GetHuntersFor(GamePlayer prey)
        {
            return _bounties.Where(bounty => bounty.Prey == prey).Select(bounty => bounty.Predator).ToList();
        }

        public static IEnumerable<PredatorBounty> GetBountiesNeedingPrey()
        {
            return _bounties.Where(bounty => bounty.Prey == null);
        }
        
        public static IEnumerable<PredatorBounty> GetAllBounties()
        {
            return _bounties;
        }
        
        public static List<GamePlayer> GetUnhunted()
        {
            var huntedPrey = _bounties.Where(b => b.Prey != null).Select(b => b.Prey).ToList();
            return _bounties.Select(b => b.Predator).Where(p => !huntedPrey.Contains(p)).ToList();
        }

        public static List<GamePlayer> GetOverhunted()
        {
            return _bounties.GroupBy(b => b.Prey)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
        }
        
        public static IList<string> GetStatus()
        {
            List<string> temp = new List<string>();
            temp.Clear();
        
            temp.Add($"Active Hunters: {_bounties.Count} | Queued: {GetQueuedPlayers().Count} | Unhunted: {GetUnhunted().Count} | Overhunted: {GetOverhunted().Count} \n");

            foreach (var activeBounty in _bounties)
            {
                temp.Add($"Predator: {activeBounty.Predator?.Name} | Prey: {activeBounty.Prey?.Name} | Reward: {activeBounty.Reward}");
            }

            return temp;
        }
        
        public static IList<string> GetActivePrey(GamePlayer predator)
        {
            if (!PlayerIsActive(predator)) return null;

            List<string> temp = new List<string>();
            temp.Clear();

            PredatorBounty activeBounty = _bounties.First(x => x.Predator == predator);

            if (activeBounty.Prey == null)
            {
                temp.Add($"Your senses sharpen, but your primal instincts do not detect any valid prey.\n" +
                         $"\n" +
                         $"Please standby and a new target will be chosen soon.");
            }
            else
            {
                GamePlayer prey = activeBounty.Prey;

                temp.Add($"Your senses sharpen, and primal instincts guide you to the location of your prey. \n" +
                         $"\n" +
                         $"Name: {prey.Name}\n" +
                         $"Race: {prey.RaceName}\n" +
                         $"Location: {prey.CurrentZone.Description}\n" +
                         $"Direction: {GetCardinalDirection(prey.GetHeading(predator))}\n" +
                         $"\n The hairs on the back of your neck make you feel as though you are being watched. Beware, hunter.");
            }

            return temp;
        }
        
    }
    
    public class PredatorBounty
    {
        public GamePlayer Predator;
        public GamePlayer Prey;
        public int Reward;
        public eRealm PrimaryRealm => Predator.Realm;
        public int KillStreak = 0;

        public PredatorBounty(GamePlayer predator, GamePlayer prey)
        {
            Predator = predator;
            Prey = prey;
            Reward = Properties.PREDATOR_BASE_REWARD;
        }
    }
}