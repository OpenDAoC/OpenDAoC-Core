using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using DOL.GS.Housing;

namespace DOL.GS
{
    public class PlayerObjectCache
    {
        private readonly ConcurrentDictionary<ushort, uint> _knownPlayers = new();

        public readonly Dictionary<GameNPC, ClientService.CachedNpcValues> NpcUpdateCache = new();
        public readonly Dictionary<GameStaticItem, ClientService.CachedItemValues> ItemUpdateCache = new();
        public readonly Dictionary<GameDoorBase, long> DoorUpdateCache = new();
        public readonly Dictionary<House, long> HouseUpdateCache = new();
        public readonly HashSet<GameNPC> NpcInRangeCache = new();
        public readonly HashSet<GameStaticItem> ItemInRangeCache = new();
        public readonly HashSet<GameDoorBase> DoorInRangeCache = new();
        public readonly HashSet<House> HouseInRangeCache = new();
        public readonly Lock NpcUpdateCacheLock = new();
        public readonly Lock ItemUpdateCacheLock = new();
        public readonly Lock DoorUpdateCacheLock = new();
        public readonly Lock HouseUpdateCacheLock = new();

        public void Clear()
        {
            _knownPlayers.Clear();
            NpcUpdateCache.Clear();
            ItemUpdateCache.Clear();
            DoorUpdateCache.Clear();
            HouseUpdateCache.Clear();
            NpcInRangeCache.Clear();
            ItemInRangeCache.Clear();
            DoorInRangeCache.Clear();
            HouseInRangeCache.Clear();
        }

        public bool IsPlayerKnown(GamePlayer player)
        {
            if (!TryGetPlayerSessionId(player, out ushort sessionId))
                return false;

            if (!_knownPlayers.TryGetValue(sessionId, out uint sequence))
                return false;

            // The player is assumed to be known if its broadcast sequence has not advanced by more than one update.
            if (player.movementComponent.BroadcastSequence - sequence <= 1)
                return true;

            _knownPlayers.TryRemove(new(sessionId, sequence));
            return false;
        }

        public void SetPlayerKnown(GamePlayer player)
        {
            if (TryGetPlayerSessionId(player, out ushort sessionId))
                _knownPlayers[sessionId] = player.movementComponent.BroadcastSequence;
        }

        public void SetPlayerUnknown(GamePlayer player)
        {
            if (TryGetPlayerSessionId(player, out ushort sessionId))
                _knownPlayers.TryRemove(sessionId, out _);
        }

        private static bool TryGetPlayerSessionId(GamePlayer player, out ushort sessionId)
        {
            GameClient client = player?.Client;

            if (client == null)
            {
                sessionId = 0;
                return false;
            }

            sessionId = client.SessionID;
            return sessionId != 0;
        }
    }
}
