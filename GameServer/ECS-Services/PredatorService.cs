using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public class PredatorService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly List<GamePlayer> _queuedPlayers = new();
        private static readonly List<PredatorBounty> _bounties = new();
        public static Dictionary<GamePlayer, long> PlayersOnCooldown = new();
        private static long lastMatchTick = 0;
        private static long lastResetTick = 0;

        public static void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (lastMatchTick + 30000 <= currentTime) // 30 seconds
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

            if (lastResetTick + Properties.PREDATOR_RESET_INTERVAL * 60000 <= currentTime) // 30 minutes
            {
                try
                {
                    PredatorManager.FullReset();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to reset PredatorManager: {e}");
                }
                lastResetTick = currentTime;
            }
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
                    return;
                }
                PlayersOnCooldown.Remove(player);
            }
            
            if (!_queuedPlayers.Contains(player))
            {
                _queuedPlayers.Add(player);
            }
        }

        public static void RemovePlayer(GamePlayer player)
        {
            _queuedPlayers.Remove(player);
        }

        public static List<GamePlayer> GetQueuedPlayers()
        {
            return _queuedPlayers;
        }
        
        public static bool IsPlayerQueued(GamePlayer player)
        {
            return _queuedPlayers.Contains(player);
        }

        public static void ClearQueue()
        {
            _queuedPlayers.Clear();
        }

        public static void FillWaitingPlayers()
        {
            if (_queuedPlayers.Count < 1)
                return;

            foreach (var queuedPlayer in _queuedPlayers)
            {
                if(GetBountyForPredator(queuedPlayer) == null)
                    _bounties.Add(new PredatorBounty(queuedPlayer, null));
            }
        }
        
       public static void MatchPlayers()
       {
              var bountiesNeedingPrey = GetBountiesNeedingPrey().ToList();
              var unhunted = GetUnhunted();
              if (bountiesNeedingPrey.Count < 1 || unhunted.Count < 1)
                return;
              
              foreach (var bounty in bountiesNeedingPrey)
              {
                  //grab the first unhunted enemy player, or any random player if all are hunted already
                  var prey = unhunted.OrderBy(_ => Guid.NewGuid()).FirstOrDefault(p => p.Realm != bounty.PrimaryRealm) ?? _bounties.Select(b => b.Predator).Where(p => p.Realm != bounty.PrimaryRealm).OrderBy(_ => Guid.NewGuid()).FirstOrDefault();
                  if (prey != null)
                  {
                      bounty.Prey = prey;
                      unhunted.Remove(prey);
                  }
              }
       }
        
        public static PredatorBounty GetBountyForPredator(GamePlayer predator)
        {
            return _bounties.FirstOrDefault(bounty => bounty.Predator == predator);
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
        
        public static void FullReset()
        {
            //if anyone is currently hunting, put them back in the queue
            foreach (var active in _bounties)
            {
                if (!IsPlayerQueued(active.Predator)) PredatorService.AddPlayer(active.Predator);
            }

            _bounties.Clear();
            FillWaitingPlayers();
            MatchPlayers();
        }

        public static void OnPreyKilled(PredatorBounty bounty)
        {
            
        }
        
        public static bool PlayerIsActive(GamePlayer player)
        {
            return (_bounties.FirstOrDefault(bounty => bounty.Predator == player) != null ||
                    _bounties.FirstOrDefault(bounty => bounty.Prey == player) != null);
        }

        public static void DisqualifyPlayer(GamePlayer player)
        {
            PlayersOnCooldown.Add(player, GameLoop.GameLoopTime);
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
        }

        public void AddReward(int contributionValue)
        {
            Reward += contributionValue;
        }
    }
}