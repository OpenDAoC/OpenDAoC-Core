using System.Collections.Generic;
using DOL.AI.Brain;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        internal const int PlayerRetaliationRange = 3500;
        internal const int PlayerRetaliationMemoryMilliseconds = 30_000;
        // AttackService can deliver attacks on different members concurrently.
        private readonly object _playerAggressionLock = new();
        private volatile Dictionary<GamePlayer, long> _playerAggressors;
        private volatile GamePlayer _playerRetaliationTarget;

        internal void RecordPlayerAttack(BotPlayer victim, AttackData attack)
        {
            if (victim.Party != this || attack == null || !attack.CausesCombat || !attack.IsHit || !attack.GeneratesAggro)
                return;
            GamePlayer player = attack.Attacker as GamePlayer;
            if (player == null && attack.Attacker is GameNPC { Brain: IControlledBrain pet })
                player = pet.GetPlayerOwner();
            if (player == null || player.Realm == eRealm.None || player.Realm == victim.Realm
                || !GameServer.ServerRules.IsAllowedToAttack(victim, player, true, ignoreAttackerDeath: true))
                return;

            lock (_playerAggressionLock)
            {
                _playerAggressors ??= new Dictionary<GamePlayer, long>();
                _playerAggressors[player] = GameLoop.GameLoopTime;
            }
        }

        // Only registered attackers qualify; there is no nearby-player scan or proactive PvP.
        internal GamePlayer PlayerRetaliationTarget(BotPlayer member)
        {
            if (_playerAggressors == null || member.Party != this || !member.IsAlive)
                return null;
            lock (_playerAggressionLock)
            {
                long now = GameLoop.GameLoopTime;
                foreach (KeyValuePair<GamePlayer, long> entry in _playerAggressors)
                {
                    if (!IsPlayerThreatNearby(entry.Key, entry.Value, now))
                    {
                        // Dictionary removal during enumeration is supported on the server's .NET runtime.
                        _playerAggressors.Remove(entry.Key);
                        if (_playerRetaliationTarget == entry.Key)
                            _playerRetaliationTarget = null;
                    }
                }
                // Keep a stable shared focus when another enemy joins the fight.
                if (_playerRetaliationTarget == null)
                {
                    foreach (KeyValuePair<GamePlayer, long> entry in _playerAggressors)
                    {
                        _playerRetaliationTarget = entry.Key;
                        break;
                    }
                }
                GamePlayer target = _playerRetaliationTarget;
                return target != null && target.CurrentRegion == member.CurrentRegion
                    && GameServer.ServerRules.IsAllowedToAttack(member, target, true) ? target : null;
            }
        }

        internal bool IsPlayerRetaliationTarget(GameLiving target) => target != null && target == _playerRetaliationTarget;

        internal int CountPlayerAggressorsNear(BotPlayer bot, GameObject center, int radius, bool countCenter)
        {
            if (_playerAggressors == null) return 0;
            lock (_playerAggressionLock)
            {
                int count = 0;
                foreach (KeyValuePair<GamePlayer, long> entry in _playerAggressors)
                {
                    GamePlayer player = entry.Key;
                    if (player.IsAlive && player.ObjectState == GameObject.eObjectState.Active && player.CurrentRegion == bot.CurrentRegion
                        && ((countCenter && player == center) || player.InCombat) && center.IsWithinRadius(player, radius)
                        && GameServer.ServerRules.IsAllowedToAttack(bot, player, true))
                        count++;
                }
                return count;
            }
        }

        private bool IsPlayerThreatNearby(GamePlayer player, long attackedAt, long now)
        {
            if (!player.IsAlive || player.ObjectState != GameObject.eObjectState.Active || player.CurrentRegion == null
                || (now - attackedAt > PlayerRetaliationMemoryMilliseconds && !player.InCombat))
                return false;
            foreach (BotPlayer member in _members)
            {
                if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active
                    && member.CurrentRegion == player.CurrentRegion && member.IsWithinRadius(player, PlayerRetaliationRange)
                    && GameServer.ServerRules.IsAllowedToAttack(member, player, true))
                    return true;
            }
            return false;
        }
    }
}
