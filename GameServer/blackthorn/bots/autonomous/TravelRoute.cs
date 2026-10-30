using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>A place in the world: a teleporter NPC, or where a teleporter sends you.</summary>
    public readonly record struct WorldPoint(ushort Region, Vector3 Position, string Name = null)
    {
        public float DistanceTo(WorldPoint other) => Region == other.Region ? Vector2.Distance(new(Position.X, Position.Y), new(other.Position.X, other.Position.Y)) : float.PositiveInfinity;
    }

    public enum TravelKind
    {
        /// <summary>Walk straight there.</summary>
        Walk,
        /// <summary>Walk to a teleporter, port to the destination nearest the goal, walk the rest.</summary>
        Teleporter,
        /// <summary>No way to walk or port there (another region with no teleporter): move directly.</summary>
        Direct
    }

    public readonly record struct TravelPlan(TravelKind Kind, WorldPoint Teleporter = default, WorldPoint PortDestination = default, float Cost = 0);

    /// <summary>
    /// Chooses how a party gets somewhere: on foot, or by walking to a teleporter and taking the
    /// port that lands nearest the goal, whichever is shorter on foot. Pure.
    /// </summary>
    public static class TravelRoute
    {
        /// <summary>Gathering at the porter and porting, counted as this much walking; short trips stay on foot.</summary>
        public const float PortOverhead = 8000;
        /// <summary>Teleporters further than this away are not worth walking to.</summary>
        public const float MaxWalkToTeleporter = 12000;

        public static TravelPlan Plan(WorldPoint from, WorldPoint to, IReadOnlyList<WorldPoint> teleporters, IReadOnlyList<WorldPoint> destinations)
        {
            float walk = from.DistanceTo(to);
            TravelPlan best = float.IsPositiveInfinity(walk) ? new TravelPlan(TravelKind.Direct, Cost: float.PositiveInfinity) : new TravelPlan(TravelKind.Walk, Cost: walk);

            WorldPoint? porter = null;
            float toPorter = float.PositiveInfinity;
            foreach (WorldPoint teleporter in teleporters)
            {
                float distance = from.DistanceTo(teleporter);
                if (distance < toPorter && distance <= MaxWalkToTeleporter)
                {
                    toPorter = distance;
                    porter = teleporter;
                }
            }

            if (porter == null)
                return best;

            foreach (WorldPoint destination in destinations)
            {
                float cost = toPorter + PortOverhead + destination.DistanceTo(to);
                if (cost < best.Cost)
                    best = new TravelPlan(TravelKind.Teleporter, porter.Value, destination, cost);
            }

            return best;
        }

        /// <summary>The next point to walk to on a long straight trip: at most <paramref name="legLength"/> ahead.</summary>
        public static Vector3 NextLeg(Vector3 from, Vector3 goal, float legLength)
        {
            Vector3 delta = goal - from;
            float length = new Vector2(delta.X, delta.Y).Length();
            if (length <= legLength)
                return goal;
            return from + delta * (legLength / length);
        }
    }
}
