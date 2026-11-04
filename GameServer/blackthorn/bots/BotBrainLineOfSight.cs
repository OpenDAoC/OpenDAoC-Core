using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Casting at something the server says the bot cannot see only fails with "You can't see your target
    /// from here!", and the bot used to stand and retry that forever. Instead it walks to a nearby navmesh
    /// spot that sees the target and is still in spell range, as a player would step out from a wall.
    /// </summary>
    public sealed partial class BotBrain
    {
        private const int LosSpotHoldMilliseconds = 6000;
        private const int LosSpotArrivedDistance = 40;
        private static readonly float[] LosSearchRadii = { 150, 300, 500, 750 };
        private const int LosSearchDirections = 12;

        private GameObject _losTarget;
        private Vector3? _losSpot;
        private long _losSpotChosenAt;
        private readonly List<Vector3> _losFailedSpots = new();

        /// <summary>
        /// True when <paramref name="spell"/> at <paramref name="target"/> would fail on line of sight; the bot is
        /// then sent towards a spot that sees the target instead of casting.
        /// </summary>
        private bool SeekLineOfSight(Spell spell, GameLiving target)
        {
            if (target == null || target == _bot || !spell.RequiresLosCheck()
                || !ServerLineOfSight.IsAuthoritative(_bot, target) || ServerLineOfSight.HasLineOfSight(_bot, target))
            {
                if (target == _losTarget)
                    ClearLosSpot();
                return false;
            }

            long now = GameLoop.GameLoopTime;
            if (_losTarget != target)
            {
                ClearLosSpot();
                _losTarget = target;
            }

            Vector3 position = _bot.movementComponent.PacketPosition;
            // Reached the spot, or took too long, and still blind: that spot doesn't work (the target moved
            // or the guess was off). Try another.
            if (_losSpot is Vector3 spot && (now - _losSpotChosenAt > LosSpotHoldMilliseconds
                || Vector2.Distance(new(position.X, position.Y), new(spot.X, spot.Y)) <= LosSpotArrivedDistance))
            {
                _losFailedSpots.Add(spot);
                _losSpot = null;
            }

            if (_losSpot == null)
            {
                int range = Math.Max(300, spell.Range - 100);
                _losSpot = FindLineOfSightSpot(position, target, range);
                _losSpotChosenAt = now;
            }

            if (_losSpot is Vector3 goal)
            {
                LastTactic = $"moving for line of sight to {target.Name}";
                MoveTowards(goal, LosSpotArrivedDistance / 2, 0);
            }
            else
            {
                // Nothing around sees it: close in along the navmesh, which bends round whatever is in the way.
                LastTactic = $"closing in for line of sight to {target.Name}";
                MoveTowards(new Vector3(target.X, target.Y, target.Z), 100, 0);
            }
            return true;
        }

        private void ClearLosSpot()
        {
            _losTarget = null;
            _losSpot = null;
            _losFailedSpots.Clear();
        }

        /// <summary>The nearest navmesh point around the bot that sees <paramref name="target"/> and is within <paramref name="range"/> of it.</summary>
        private Vector3? FindLineOfSightSpot(Vector3 position, GameLiving target, int range)
        {
            Zone zone = _bot.CurrentZone;
            Region region = _bot.CurrentRegion;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (zone == null || region == null || pathing == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return null;

            Vector3 targetEye = ServerLineOfSight.EyePosition(target);
            Vector2 toTarget = new(target.X - position.X, target.Y - position.Y);
            float baseAngle = toTarget.LengthSquared() > 1 ? MathF.Atan2(toTarget.Y, toTarget.X) : 0;

            foreach (float radius in LosSearchRadii)
            {
                Vector3? best = null;
                float bestScore = float.MaxValue;
                for (int i = 0; i < LosSearchDirections; i++)
                {
                    float angle = baseAngle + i * MathF.Tau / LosSearchDirections;
                    Vector3 guess = new(position.X + MathF.Cos(angle) * radius, position.Y + MathF.Sin(angle) * radius, position.Z);
                    Vector3? point = pathing.GetClosestPoint(zone, guess, 64, 64, 256, pathing.DefaultFilters);
                    if (point is not Vector3 candidate || WasFailedLosSpot(candidate))
                        continue;
                    float toTargetDistance = Vector2.Distance(new(candidate.X, candidate.Y), new(target.X, target.Y));
                    if (toTargetDistance > range || toTargetDistance < 50)
                        continue;
                    if (!ServerLineOfSight.HasLineOfSight(region, candidate + new Vector3(0, 0, ServerLineOfSight.LivingEyeHeight), targetEye))
                        continue;
                    // Nearest walk first; between equals, the spot nearer the target.
                    float score = Vector3.Distance(position, candidate) + toTargetDistance * 0.25f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }
                if (best != null)
                    return best;
            }
            return null;
        }

        private bool WasFailedLosSpot(Vector3 point)
        {
            foreach (Vector3 failed in _losFailedSpots)
            {
                if (Vector2.Distance(new(failed.X, failed.Y), new(point.X, point.Y)) < 60)
                    return true;
            }
            return false;
        }
    }
}
