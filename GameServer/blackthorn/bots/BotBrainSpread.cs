using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        /// <summary>Bots on a dragon/NPC raid keep at least this far from every other bot.</summary>
        internal const float SpreadDistance = 100;
        private const float SpreadSearchRadius = 450;
        private const float SpreadRingStep = 30;
        private const float SpreadArcStep = 60;
        private const int SpreadMaxSnaps = 6;

        private readonly List<GamePlayer> _spreadNearby = new();
        private Vector3? _spreadGoal;
        private long _nextSpreadCheck;

        /// <summary>The free spot this bot is walking to, so other bots don't pick the same one.</summary>
        internal Vector3? SpreadGoal => _spreadGoal;

        /// <summary>Dragon/NPC objectives only: keep raids need bots stacked at gates and doors.</summary>
        private bool SpreadsOut => _realmObjective is { Keep: null };

        /// <summary>
        /// When another bot stands within <see cref="SpreadDistance"/>, walk to the closest free point. With a
        /// target the point stays within <paramref name="maxRange"/> of it (so the bot keeps fighting); without
        /// one it stays inside the rally. Returns true while walking there.
        /// </summary>
        private bool TrySpreadOut(GameLiving target, float maxRange, long elapsed)
        {
            if (!SpreadsOut || _bot.IsCasting || _bot.IsRiding)
            {
                _spreadGoal = null;
                return false;
            }
            long now = GameLoop.GameLoopTime;
            Vector3 here = _bot.movementComponent.PacketPosition;
            if (_spreadGoal is Vector3 goal)
            {
                if (Vector2.DistanceSquared(Flat(here), Flat(goal)) <= 20 * 20)
                    _spreadGoal = null;
                else if (now < _nextSpreadCheck && InSpreadArea(goal, target, maxRange))
                {
                    MoveTowards(goal, 10, elapsed);
                    LastTactic = "spreading out from other bots";
                    return true;
                }
            }
            if (now < _nextSpreadCheck)
                return false;
            _nextSpreadCheck = now + 1000;

            _spreadNearby.Clear();
            _bot.CurrentRegion.GetInRadius(_bot, eGameObjectType.PLAYER, (ushort) (SpreadSearchRadius + SpreadDistance * 2), _spreadNearby);
            int kept = 0;
            for (int i = 0; i < _spreadNearby.Count; i++)
                if (_spreadNearby[i] is BotPlayer other && other != _bot && other.IsAlive
                    && other.ObjectState == GameObject.eObjectState.Active)
                    _spreadNearby[kept++] = other;
            _spreadNearby.RemoveRange(kept, _spreadNearby.Count - kept);

            if (_spreadGoal is Vector3 current && Free(current))
            {
                MoveTowards(current, 10, elapsed);
                LastTactic = "spreading out from other bots";
                return true;
            }
            _spreadGoal = null;
            if (Free(here, ignoreGoals: true))
                return false;

            Vector3? spot = ClosestFreeSpot(here, target, maxRange);
            if (spot == null)
            {
                LastTactic = "no free spot to spread out to";
                return false;
            }
            _spreadGoal = spot;
            MoveTowards(spot.Value, 10, elapsed);
            LastTactic = "spreading out from other bots";
            return true;
        }

        /// <summary>Spread out while fighting, staying within the range this bot's role fights from.
        /// Bots still closing in on the target are left to approach normally.</summary>
        private bool TrySpreadOutInCombat(GameLiving target, long elapsed)
        {
            float range;
            if (_bot.Role == BotRole.Healer || (_bot.Role == BotRole.Caster && (_nukes.Count > 0 || _pbaes.Count > 0)))
                range = 1350;
            else if (_bot.Role == BotRole.Archer && _bot.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                range = Math.Max(ArcherMeleeRange + 50, _bot.attackComponent.AttackRange - 170);
            else
                range = Math.Max(MeleeRange, _bot.attackComponent.AttackRange - 20) - 10;
            if (!_bot.IsWithinRadius(target, (int) range))
            {
                _spreadGoal = null;
                return false;
            }
            return TrySpreadOut(target, range, elapsed);
        }

        private Vector3? ClosestFreeSpot(Vector3 here, GameLiving target, float maxRange)
        {
            // Rings around the bot, nearest first; a per-bot start angle keeps crowded bots from all picking the same side.
            float start = _bot.ObjectID * 2.399963f;
            int snaps = 0;
            for (float radius = SpreadRingStep; radius <= SpreadSearchRadius; radius += SpreadRingStep)
            {
                int count = Math.Max(8, (int) (MathF.Tau * radius / SpreadArcStep));
                for (int i = 0; i < count; i++)
                {
                    float angle = start + MathF.Tau * i / count;
                    Vector3 guess = new(here.X + MathF.Cos(angle) * radius, here.Y + MathF.Sin(angle) * radius, here.Z);
                    if (!InSpreadArea(guess, target, maxRange) || !Free(guess))
                        continue;
                    if (++snaps > SpreadMaxSnaps)
                        return null;
                    Vector3? point = BotParty.SnapToMesh(_bot, guess, 60);
                    if (point.HasValue && InSpreadArea(point.Value, target, maxRange) && Free(point.Value))
                        return point;
                }
            }
            return null;
        }

        private bool InSpreadArea(Vector3 point, GameLiving target, float maxRange)
        {
            if (target != null)
                return Vector3.DistanceSquared(point, new Vector3(target.X, target.Y, target.Z)) <= maxRange * maxRange;
            AutoBotObjective objective = _realmObjective;
            return objective != null && Vector2.DistanceSquared(Flat(point), Flat(objective.Rally.Position)) <= 450 * 450;
        }

        /// <summary>No other bot stands, or is heading, within <see cref="SpreadDistance"/> of the point.</summary>
        private bool Free(Vector3 point, bool ignoreGoals = false)
        {
            Vector2 flat = Flat(point);
            const float min = SpreadDistance * SpreadDistance;
            foreach (GamePlayer player in _spreadNearby)
            {
                BotPlayer other = (BotPlayer) player;
                if (Vector2.DistanceSquared(flat, new Vector2(other.X, other.Y)) < min)
                    return false;
                if (!ignoreGoals && other.Brain?.SpreadGoal is Vector3 claimed && Vector2.DistanceSquared(flat, Flat(claimed)) < min)
                    return false;
            }
            return true;
        }

        private static Vector2 Flat(Vector3 v) => new(v.X, v.Y);
    }
}
