using System.Numerics;
using DOL.Database;

namespace DOL.GS.Bots
{
    /// <summary>Old Thidranki: autobots hunt enemy players instead of monsters, and trade in Ethereal Orbs.</summary>
    public sealed partial class BotBrain
    {
        private const int EnemyPlayerScanRadius = 2500;
        private const int RaidEnemyPlayerScanRadius = 1000;
        private const int RoamRadius = 7000;
        private const long ThidrankiReleaseMilliseconds = 15_000;

        private GamePlayer _enemyPlayer;
        private long _nextEnemyScan;
        private Vector3? _roamGoal;
        private long _roamUntil;
        private const long StragglerWaitMilliseconds = 15_000;
        private long _stragglerWaitSince;
        private GameNPC _orbConjurer;
        private long _nextOrbCheck;

        private bool InThidranki => Party != null && ThidrankiWarfront.In(_bot);

        private bool IsEnemyPlayer(GameLiving target) => target is GamePlayer player && player != _bot
            && player.Realm != _bot.Realm && player.IsAlive && !player.IsStealthed
            && player.ObjectState == GameObject.eObjectState.Active && player.CurrentRegion == _bot.CurrentRegion
            && GameServer.ServerRules.IsAllowedToAttack(_bot, player, true);

        private GamePlayer FindEnemyPlayer()
        {
            if (!InThidranki)
                return null;
            int radius = _realmObjective?.Phase == BotObjectivePhase.Attacking ? RaidEnemyPlayerScanRadius : EnemyPlayerScanRadius;
            if (IsEnemyPlayer(_enemyPlayer) && _bot.IsWithinRadius(_enemyPlayer, radius + 500))
                return _enemyPlayer;
            _enemyPlayer = null;
            long now = GameLoop.GameLoopTime;
            if (now < _nextEnemyScan)
                return null;
            _nextEnemyScan = now + 750;

            int bestScore = int.MinValue;
            foreach (GamePlayer player in _bot.GetPlayersInRadius((ushort) radius))
            {
                if (!IsEnemyPlayer(player))
                    continue;
                // Nearest first, finishing off the wounded, and whoever is on the group.
                int score = -(int) _bot.GetDistanceTo(player) - player.HealthPercent * 10;
                if (player.TargetObject is BotPlayer { Party: { } party } && party == Party)
                    score += 1500;
                if (score > bestScore)
                {
                    bestScore = score;
                    _enemyPlayer = player;
                }
            }
            return _enemyPlayer;
        }

        /// <summary>The party leader's plan in Thidranki: roam the field looking for a fight.</summary>
        private bool ThinkThidrankiRoam(long elapsed, long now)
        {
            foreach (BotPlayer member in Party.Members)
            {
                if (!member.IsAlive)
                    continue;
                // Rest up first; a stretched-out group waits for its stragglers.
                if (member.HealthPercent < 60 || (member.MaxMana > 0 && member.ManaPercent < 30))
                    return false;
                if (member != _bot && member.CurrentRegion == _bot.CurrentRegion && !member.IsWithinRadius(_bot, 1500))
                {
                    // Wait a little, then go back for them: a straggler stuck on terrain never catches up on its own.
                    if (_stragglerWaitSince == 0)
                        _stragglerWaitSince = now;
                    if (now - _stragglerWaitSince < StragglerWaitMilliseconds)
                    {
                        _lastDecision = $"thidranki roam: waiting for {member.Name}";
                        StopMoving();
                        return true;
                    }
                    _lastDecision = $"thidranki roam: walking back to {member.Name}";
                    LastTactic = $"regrouping with {member.Name}";
                    StandUp();
                    WalkTo(new Vector3(member.X, member.Y, member.Z), 300, elapsed);
                    return true;
                }
            }
            _stragglerWaitSince = 0;
            _lastDecision = "thidranki roam";

            Vector3 here = new(_bot.X, _bot.Y, _bot.Z);
            if (_roamGoal == null || now >= _roamUntil || Vector2.Distance(new Vector2(here.X, here.Y), new Vector2(_roamGoal.Value.X, _roamGoal.Value.Y)) <= 300)
            {
                _roamGoal = PickRoamPoint(here);
                _roamUntil = now + 3 * 60_000;
            }
            if (_roamGoal == null)
                return false;
            StandUp();
            if (_bot.IsSprinting)
                _bot.Sprint(false);
            LastTactic = "roaming Old Thidranki for enemies";
            WalkTo(_roamGoal.Value, 150, elapsed);
            return true;
        }

        private Vector3? PickRoamPoint(Vector3 here)
        {
            DOL.GS.Keeps.AbstractGameKeep keep = ThidrankiWarfront.CentralKeep;
            Vector3 centre = keep != null ? new Vector3(keep.X, keep.Y, keep.Z) : here;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Vector3 around = centre + new Vector3(Util.Random(-RoamRadius, RoamRadius), Util.Random(-RoamRadius, RoamRadius), 0);
                Zone zone = _bot.CurrentRegion?.GetZone((int) around.X, (int) around.Y);
                if (zone == null)
                    continue;
                Vector3? point = PathfindingProvider.Instance.GetRandomPoint(zone, around, 1500, PathfindingProvider.Instance.DefaultFilters);
                if (point != null && !ThidrankiWarfront.NearEnemyEntry(_bot.Realm, point.Value))
                    return point;
            }
            return null;
        }

        /// <summary>Carrying an Ethereal Orb: walk to the realm's Orb Conjurer and trade it in.</summary>
        private bool TryHandInOrb(long elapsed, long now)
        {
            if (!InThidranki || Fighting || _realmObjective != null || now < _nextOrbCheck)
                return false;
            DbInventoryItem orb = null;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (ThidrankiWarfront.IsOrb(item))
                {
                    orb = item;
                    break;
                }
            }
            if (orb == null)
            {
                _orbConjurer = null;
                _nextOrbCheck = now + 5000;
                return false;
            }
            if (_orbConjurer == null || _orbConjurer.ObjectState != GameObject.eObjectState.Active)
                _orbConjurer = ThidrankiWarfront.NearestConjurer(_bot);
            if (_orbConjurer == null)
            {
                _nextOrbCheck = now + 30_000;
                return false;
            }
            StandUp();
            if (!_bot.IsWithinRadius(_orbConjurer, 250))
            {
                LastTactic = $"taking an Ethereal Orb to {_orbConjurer.Name}";
                WalkTo(new Vector3(_orbConjurer.X, _orbConjurer.Y, _orbConjurer.Z), 150, elapsed);
                return true;
            }
            StopMoving();
            Face(_orbConjurer);
            LastTactic = $"handing an Ethereal Orb to {_orbConjurer.Name}";
            ThidrankiWarfront.QueueOrbHandIn(_bot, _orbConjurer, orb);
            _nextOrbCheck = now + 2000;
            return true;
        }
    }
}
