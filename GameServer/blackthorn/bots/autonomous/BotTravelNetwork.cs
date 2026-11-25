using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    public enum TravelLegKind
    {
        /// <summary>Walk to <see cref="TravelLeg.Landing"/>.</summary>
        Walk,
        /// <summary>Stand at a teleporter (<see cref="TravelLeg.Board"/>) and ask it for <see cref="TravelLeg.Option"/>.</summary>
        Teleport,
        /// <summary>Stand at a stable master and ride the horse route whose ticket is <see cref="TravelLeg.Option"/>.</summary>
        Horse,
        /// <summary>Use the Personal Bind Recall Stone where the party stands.</summary>
        Recall,
        /// <summary>Walk into a dungeon entrance or exit (<see cref="TravelLeg.Board"/>, named <see cref="TravelLeg.Option"/>).</summary>
        ZonePoint
    }

    /// <summary>One hop of a journey. Walk legs have no board; the others start at <see cref="Board"/> and end at <see cref="Landing"/>.</summary>
    public readonly record struct TravelLeg(TravelLegKind Kind, WorldPoint Board, WorldPoint Landing, string Option = null, float Cost = 0);

    /// <summary>
    /// A way of getting from one place to another that is not walking, open to every member of a party.
    /// <paramref name="Cost"/> is the time it takes, counted as walking distance.
    /// </summary>
    public readonly record struct TravelLink(TravelLegKind Kind, WorldPoint Board, WorldPoint Landing, string Option, float Cost);

    /// <summary>
    /// One thing to do on a planned route, walks to each board spelled out: <paramref name="Distance"/>
    /// is the straight distance walked (0 for a port, ride or recall), <paramref name="Cost"/> the time
    /// it takes counted as walking distance (walks a bit longer than the straight line).
    /// </summary>
    public readonly record struct TravelStep(TravelLegKind Kind, WorldPoint From, WorldPoint To, string Option, float Distance, float Cost)
    {
        public float Seconds => Cost / BotTravelNetwork.WalkSpeed;
    }

    /// <summary>
    /// Finds the quickest journey over foot, teleporters, horse routes and the recall stone (cheapest
    /// path over the places they start and end at). Walking between two places counts their straight
    /// distance, and only within a region. Pure: the links passed in are already only the ones the
    /// whole party can take, so whatever it returns, everyone can follow.
    /// </summary>
    public static class BotTravelNetwork
    {
        /// <summary>Gathering, paying and the portal spell, counted as this much walking.</summary>
        public const float TeleportOverhead = 2500;
        /// <summary>Buying tickets, mounting and dismounting.</summary>
        // Was 2000: rides then won for almost any trip (27k rides to 59k kills). Waiting for the ticket,
        // mount and the slow road count for about 40 seconds of walking.
        public const float HorseOverhead = 9000;
        /// <summary>Standing still through the recall cast.</summary>
        public const float RecallOverhead = 3000;
        /// <summary>Bots walk (and sprint) at roughly this speed; rides are costed against it.</summary>
        public const float WalkSpeed = 220;
        /// <summary>Paths are longer than the straight line; walking legs are counted a bit longer than that.</summary>
        public const float WalkDetour = 1.2f;
        /// <summary>A journey must beat walking by this much to be worth the bother.</summary>
        public const float MinimumSaving = 1500;

        public static float WalkCost(WorldPoint from, WorldPoint to) => from.DistanceTo(to) * WalkDetour;

        /// <summary>A planned route's whole cost from <paramref name="from"/>, walks to each board included.</summary>
        public static float Total(IReadOnlyList<TravelLeg> legs, WorldPoint from)
        {
            float total = 0;
            foreach (TravelStep step in Steps(legs, from))
                total += step.Cost;
            return total;
        }

        /// <summary>A planned route from <paramref name="from"/> step by step: each walk to a board, then the port, ride, door or walk.</summary>
        public static List<TravelStep> Steps(IReadOnlyList<TravelLeg> legs, WorldPoint from)
        {
            List<TravelStep> steps = new();
            WorldPoint at = from;
            foreach (TravelLeg leg in legs)
            {
                if (leg.Kind is TravelLegKind.Teleport or TravelLegKind.Horse or TravelLegKind.ZonePoint)
                {
                    float toBoard = at.DistanceTo(leg.Board);
                    if (toBoard > 0)
                        steps.Add(new TravelStep(TravelLegKind.Walk, at, leg.Board, null, toBoard, WalkCost(at, leg.Board)));
                }
                steps.Add(leg.Kind == TravelLegKind.Walk
                    ? new TravelStep(TravelLegKind.Walk, at, leg.Landing, null, at.DistanceTo(leg.Landing), WalkCost(at, leg.Landing))
                    : new TravelStep(leg.Kind, leg.Kind == TravelLegKind.Recall ? at : leg.Board, leg.Landing, leg.Option, 0, leg.Cost));
                at = leg.Landing;
            }
            return steps;
        }

        /// <summary>
        /// The legs to take, ending with a walk to <paramref name="to"/>, or null when there is no way
        /// at all (another region nothing leads to). A plain walk is a single Walk leg.
        /// </summary>
        public static List<TravelLeg> Plan(WorldPoint from, WorldPoint to, IReadOnlyList<TravelLink> links, TravelLink? recall = null)
        {
            // Nodes: 0 = start, 1 = goal, then each link's board and landing.
            List<WorldPoint> nodes = new() { from, to };
            int linkCount = links?.Count ?? 0;
            int recallIndex = recall.HasValue ? linkCount : -1;
            int total = linkCount + (recall.HasValue ? 1 : 0);
            TravelLink LinkAt(int i) => i == recallIndex ? recall.Value : links[i];
            for (int i = 0; i < total; i++)
            {
                TravelLink link = LinkAt(i);
                nodes.Add(i == recallIndex ? from : link.Board);
                nodes.Add(link.Landing);
            }

            int count = nodes.Count;
            float[] best = new float[count];
            int[] previous = new int[count];
            // How each node was reached: -1 on foot, otherwise the link taken.
            int[] via = new int[count];
            bool[] done = new bool[count];
            Array.Fill(best, float.PositiveInfinity);
            Array.Fill(previous, -1);
            Array.Fill(via, -1);
            best[0] = 0;

            PriorityQueue<int, float> pending = new();
            pending.Enqueue(0, 0);
            while (pending.TryDequeue(out int node, out float cost))
            {
                if (done[node] || cost > best[node])
                    continue;
                done[node] = true;
                if (node == 1)
                    break;

                // On foot to anywhere in the same region.
                for (int next = 0; next < count; next++)
                {
                    if (done[next])
                        continue;
                    float walk = WalkCost(nodes[node], nodes[next]);
                    if (float.IsPositiveInfinity(walk))
                        continue;
                    Relax(node, next, cost + walk, -1);
                }

                // A link from its board (the recall's board is where the party starts).
                if (node >= 2 && node % 2 == 0)
                    Relax(node, node + 1, cost + LinkAt((node - 2) / 2).Cost, (node - 2) / 2);
            }

            if (float.IsPositiveInfinity(best[1]))
                return null;

            List<TravelLeg> legs = new();
            for (int node = 1; previous[node] >= 0; node = previous[node])
            {
                if (via[node] < 0)
                {
                    // Walks between consecutive points are one leg; a walk onto a board is folded into boarding.
                    if (legs.Count > 0 && legs[^1].Kind == TravelLegKind.Walk)
                        continue;
                    legs.Add(new TravelLeg(TravelLegKind.Walk, default, nodes[node], Cost: WalkCost(nodes[previous[node]], nodes[node])));
                }
                else
                {
                    TravelLink link = LinkAt(via[node]);
                    legs.Add(new TravelLeg(link.Kind, link.Board, link.Landing, link.Option, link.Cost));
                }
            }
            legs.Reverse();
            // Boarding legs walk to their own board first, so a walk that only leads there is dropped.
            legs.RemoveAll(leg => leg.Kind == TravelLegKind.Walk && leg.Landing != to);
            if (legs.Count == 0 || legs[^1].Kind != TravelLegKind.Walk)
                legs.Add(new TravelLeg(TravelLegKind.Walk, default, to));

            // Not worth it unless it clearly beats walking.
            float walkOnly = WalkCost(from, to);
            if (legs.Count > 1 && best[1] > walkOnly - MinimumSaving)
                return new List<TravelLeg> { new(TravelLegKind.Walk, default, to, Cost: walkOnly) };
            return legs;

            void Relax(int node, int next, float cost, int link)
            {
                if (cost >= best[next])
                    return;
                best[next] = cost;
                previous[next] = node;
                via[next] = link;
                pending.Enqueue(next, cost);
            }
        }
    }
}
