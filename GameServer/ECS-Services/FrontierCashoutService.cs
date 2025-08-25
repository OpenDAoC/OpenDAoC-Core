using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class FrontierCashoutService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Dictionary<string, FrontierParticipantHolder> _participants = new();
        public static long lastCleanupTick = 0;
        private static readonly Lock _lock = new();

        public static FrontierCashoutService Instance { get; }

        static FrontierCashoutService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (lastCleanupTick + Properties.FRONTIER_PARTICPANT_CLEANUP_INTERVAL * 60000 <= GameLoop.GameLoopTime)
            {
                try
                {
                    CleanupExpiredParticipants();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to clean up expired participants: {e}");
                }
                lastCleanupTick = GameLoop.GameLoopTime;
            }
        }
        
        public static void AddParticipant(string playerId, FrontierParticipant participant)
        {
            lock (_lock)
            {
                _participants[playerId] = new FrontierParticipantHolder(participant);
            }
        }

        public static void RemoveParticipant(string playerId)
        {
            lock (_lock)
            {
                _participants.Remove(playerId);
            }
        }

        public static FrontierParticipant GetParticipant(string playerId)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(playerId))
                {
                    log.Info($"PlayerId is null for GetParticipant, maybe bots?");
                    return null;
                }
                if (_participants.TryGetValue(playerId, out var holder))
                {
                    if (!holder.IsExpired())
                    {
                        return holder.Participant;
                    }
                    else
                    {
                        _participants.Remove(playerId);
                    }
                }
            }

            return null;
        }

        private static void CleanupExpiredParticipants()
        {
            lock (_lock)
            {
                var expiredKeys = _participants.Where(p => p.Value != null && p.Value.IsExpired()).Select(p => p.Key).ToList();
                foreach (var key in expiredKeys)
                {
                    _participants.Remove(key);
                }
            }
        }
    }
    
    public class FrontierParticipantHolder
    {
        public FrontierParticipant Participant { get; set; }
        public DateTime DisconnectTime { get; set; }

        public FrontierParticipantHolder(FrontierParticipant participant)
        {
            Participant = participant;
            DisconnectTime = DateTime.UtcNow;
        }

        public bool IsExpired()
        {
            return (DateTime.UtcNow - DisconnectTime).TotalMinutes > 30;
        }
    }
}