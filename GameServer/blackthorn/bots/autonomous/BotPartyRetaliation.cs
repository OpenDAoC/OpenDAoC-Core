using System.Collections.Generic;
using DOL.AI.Brain;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        internal const int PlayerEnemyScanRange = 3000;
        internal const int PlayerEnemyScanMilliseconds = 500;
        private long _nextPlayerEnemyScan;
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

        // Proximity targets and actual attackers share the party's stable combat focus.
        internal GamePlayer PlayerRetaliationTarget(BotPlayer member)
        {
            if (member.Party != this || !member.IsAlive)
                return null;
            SpotNearbyEnemyPlayer(GameLoop.GameLoopTime);
            if (_playerAggressors == null)
                return null;
            lock (_playerAggressionLock)
            {
                long now = GameLoop.GameLoopTime;
                List<GamePlayer> stalePlayers = null;
                foreach (KeyValuePair<GamePlayer, long> entry in _playerAggressors)
                {
                    if (!IsPlayerThreatNearby(entry.Key, entry.Value, now))
                    {
                        (stalePlayers ??= GameLoop.GetListForTick<GamePlayer>()).Add(entry.Key);
                    }
                }

                if (stalePlayers != null)
                {
                    foreach (GamePlayer stalePlayer in stalePlayers)
                    {
                        _playerAggressors.Remove(stalePlayer);
                        if (_playerRetaliationTarget == stalePlayer)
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
                    && target.IsVisibleTo(member) && member.CanDetect(target)
                    && GameServer.ServerRules.IsAllowedToAttack(member, target, true) ? target : null;
            }
        }

        private void SpotNearbyEnemyPlayer(long now)
        {
            if (Paused || now < _nextPlayerEnemyScan)
                return;
            _nextPlayerEnemyScan = now + PlayerEnemyScanMilliseconds;
            // Keep fighting the shared target rather than rescanning or switching to passers-by.
            GamePlayer focus = _playerRetaliationTarget;
            if (focus != null && IsPlayerThreatNearby(focus, now, now))
                return;

            GamePlayer nearest = null;
            int nearestDistance = int.MaxValue;
            // Thousands of bots are players too, so these scans are crowded: one widened scan per cluster
            // of members instead of one each, then the same per-observer checks for players of another realm.
            foreach (BotPlayer centre in ScanCentres(skipPassive: true))
            {
                foreach (GamePlayer player in centre.GetPlayersInRadius(PlayerEnemyScanRange + ScanClusterRadius))
                {
                    if (!player.IsAlive || player.Realm == eRealm.None)
                        continue;
                    foreach (BotPlayer observer in _members)
                    {
                        if (player.Realm == observer.Realm || !observer.IsAlive || observer.ObjectState != GameObject.eObjectState.Active
                            || observer.CurrentRegion != player.CurrentRegion || observer.Stance == BotStance.Passive
                            || !observer.IsWithinRadius(player, PlayerEnemyScanRange) || !player.IsVisibleTo(observer)
                            || !observer.CanDetect(player) || !GameServer.ServerRules.IsAllowedToAttack(observer, player, true))
                            continue;
                        int distance = observer.GetDistanceTo(player);
                        if (distance < nearestDistance)
                        {
                            nearest = player;
                            nearestDistance = distance;
                        }
                    }
                }
            }
            if (nearest == null)
                return;
            lock (_playerAggressionLock)
            {
                _playerAggressors ??= new Dictionary<GamePlayer, long>();
                _playerAggressors[nearest] = now;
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
                        && player.IsVisibleTo(bot) && bot.CanDetect(player)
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
                    && player.IsVisibleTo(member) && member.CanDetect(player)
                    && GameServer.ServerRules.IsAllowedToAttack(member, player, true))
                    return true;
            }
            return false;
        }
    }
}
