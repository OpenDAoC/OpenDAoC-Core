using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&travel",
        ePrivLevel.Player,
        "The quickest way from here to an NPC: on foot, teleporters, horse routes and your recall stone.",
        "/travel <npc name> - e.g. /travel Vasudheim")]
    public class TravelCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (player == null)
                return;
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }
            if (IsSpammingCommand(player, "travel"))
                return;

            foreach (string line in Route(player, string.Join(" ", args.Skip(1)).Trim()))
                Say(player, line);
        }

        /// <summary>The /travel answer, a line at a time.</summary>
        public static List<string> Route(GamePlayer player, string wanted)
        {
            List<string> lines = new();
            GameNPC npc = FindNpc(player, wanted, out bool guessed);
            if (npc == null)
            {
                lines.Add($"No NPC called \"{wanted}\" in the world.");
                return lines;
            }

            WorldPoint here = new(player.CurrentRegionID, new Vector3(player.X, player.Y, player.Z), "here");
            WorldPoint goal = new(npc.CurrentRegionID, new Vector3(npc.X, npc.Y, npc.Z), npc.Name);
            GamePlayer[] you = { player };
            List<TravelLink> links = BotTravelOptions.For(you, player.Realm);
            List<TravelLeg> legs = BotTravelNetwork.Plan(here, goal, links, BotTravelOptions.Recall(you, here));

            string where = npc.CurrentZone?.Description ?? npc.CurrentRegion?.Description ?? $"region {npc.CurrentRegionID}";
            lines.Add($"Route to {npc.Name}{(string.IsNullOrEmpty(npc.GuildName) ? "" : $" <{npc.GuildName}>")} in {where}{(guessed ? $" (closest match to \"{wanted}\")" : "")}:");
            if (legs == null)
            {
                lines.Add("No way there you can take from here: no teleporter, horse route, dungeon door or recall stone of yours leads to that region.");
                return lines;
            }

            WorldPoint at = here;
            float total = 0;
            int step = 1;
            foreach (TravelLeg leg in legs)
            {
                if (leg.Kind != TravelLegKind.Walk && leg.Kind != TravelLegKind.Recall && at.DistanceTo(leg.Board) > 200)
                {
                    float walk = BotTravelNetwork.WalkCost(at, leg.Board);
                    total += walk;
                    lines.Add($"{step++}. Walk {Units(at.DistanceTo(leg.Board))} {Heading(at, leg.Board)} to {leg.Board.Name}{Zone(leg.Board)}.");
                }
                total += leg.Kind == TravelLegKind.Walk ? BotTravelNetwork.WalkCost(at, leg.Landing) : leg.Cost;
                lines.Add($"{step++}. " + leg.Kind switch
                {
                    TravelLegKind.Teleport => $"Ask {leg.Board.Name} for [{leg.Option}]{Cost(player, leg.Option)}.",
                    TravelLegKind.Horse => $"Buy \"{leg.Landing.Name}\" from {leg.Board.Name} and ride it{Zone(leg.Landing)}.",
                    TravelLegKind.Recall => $"Use your Personal Bind Recall Stone (bound{Zone(leg.Landing)}).",
                    TravelLegKind.ZonePoint => $"Go through into {leg.Landing.Name ?? "the next region"}.",
                    _ => $"Walk {Units(at.DistanceTo(leg.Landing))} {Heading(at, leg.Landing)} to {npc.Name}."
                });
                at = leg.Landing;
            }

            // A quicker way still locked or too dear: say what it would take.
            List<TravelLeg> open = BotTravelNetwork.Plan(here, goal, BotTravelOptions.For(you, player.Realm, ignoreLimits: true), BotTravelOptions.Recall(you, here));
            if (open != null && Total(open, here) < total - BotTravelNetwork.MinimumSaving)
            {
                HashSet<string> needs = new();
                foreach (TravelLeg leg in open)
                    if (leg.Kind == TravelLegKind.Teleport && !links.Exists(link => link.Kind == TravelLegKind.Teleport && link.Option == leg.Option))
                        needs.Add($"the [{leg.Option}] teleport unlocked (or the money for it)");
                    else if (leg.Kind == TravelLegKind.Horse && !links.Exists(link => link.Kind == TravelLegKind.Horse && link.Option == leg.Option))
                        needs.Add($"money for \"{leg.Landing.Name}\" from {leg.Board.Name}");
                if (needs.Count > 0)
                    lines.Add($"Quicker (about {Minutes(Total(open, here))}) with {string.Join(" and ", needs)}.");
            }

            float walkOnly = BotTravelNetwork.WalkCost(here, goal);
            lines.Add(legs.Count == 1
                ? $"Walking is quickest: about {Minutes(total)}."
                : $"About {Minutes(total)}" + (float.IsPositiveInfinity(walkOnly) ? "." : $", against {Minutes(walkOnly)} on foot."));
            return lines;
        }

        private static float Total(List<TravelLeg> legs, WorldPoint from)
        {
            float total = 0;
            WorldPoint at = from;
            foreach (TravelLeg leg in legs)
            {
                if (leg.Kind is TravelLegKind.Teleport or TravelLegKind.Horse or TravelLegKind.ZonePoint)
                    total += BotTravelNetwork.WalkCost(at, leg.Board);
                total += leg.Kind == TravelLegKind.Walk ? BotTravelNetwork.WalkCost(at, leg.Landing) : leg.Cost;
                at = leg.Landing;
            }
            return total;
        }

        /// <summary>An NPC by name: exact, then by guild title (teleporters are named by place), then partial, then the closest spelling.</summary>
        private static GameNPC FindNpc(GamePlayer player, string wanted, out bool guessed)
        {
            guessed = false;
            List<GameNPC> all = new();
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (region == null || region.IsInstance || region.IsDisabled)
                    continue;
                foreach (GameObject obj in region.Objects)
                    if (obj is GameNPC npc && npc.ObjectState == GameObject.eObjectState.Active && !string.IsNullOrEmpty(npc.Name))
                        all.Add(npc);
            }

            GameNPC Best(IEnumerable<GameNPC> found) => found
                .OrderBy(npc => npc.Realm == player.Realm || npc.Realm == eRealm.None ? 0 : 1)
                .ThenBy(npc => npc.CurrentRegionID == player.CurrentRegionID ? player.GetDistanceTo(npc) : int.MaxValue)
                .FirstOrDefault();

            GameNPC match = Best(all.Where(npc => npc.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)))
                ?? Best(all.Where(npc => wanted.Equals(npc.GuildName, StringComparison.OrdinalIgnoreCase)))
                ?? Best(all.Where(npc => npc.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)));
            if (match != null)
                return match;

            int bestDistance = Math.Max(2, wanted.Length / 3) + 1;
            List<GameNPC> close = new();
            foreach (GameNPC npc in all)
            {
                int distance = Math.Min(Spelling(npc.Name, wanted), string.IsNullOrEmpty(npc.GuildName) ? int.MaxValue : Spelling(npc.GuildName, wanted));
                if (distance < bestDistance) { bestDistance = distance; close.Clear(); }
                if (distance == bestDistance) close.Add(npc);
            }
            guessed = close.Count > 0;
            return Best(close);
        }

        private static int Spelling(string a, string b)
        {
            a = a.ToLowerInvariant(); b = b.ToLowerInvariant();
            int[] previous = Enumerable.Range(0, b.Length + 1).ToArray(), current = new int[b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                (previous, current) = (current, previous);
            }
            return previous[b.Length];
        }

        private static string Cost(GamePlayer player, string place)
            => player.Client?.Account?.PrivLevel <= (uint) ePrivLevel.Player && player is BTPlayer bt && Scripts.UnlockTeleporter.GetSilverCostForLocation(bt, place) is int silver and > 0 ? $" ({silver}s)" : " (free)";

        private static string Zone(WorldPoint point)
        {
            Zone zone = WorldMgr.GetRegion(point.Region)?.GetZone((int) point.Position.X, (int) point.Position.Y);
            return zone == null ? "" : $" in {zone.Description}";
        }

        private static string Units(float distance) => $"{distance:#,0}";

        private static string Heading(WorldPoint from, WorldPoint to)
        {
            if (from.Region != to.Region)
                return "";
            // DAoC maps: x grows east, y grows south.
            double angle = Math.Atan2(to.Position.X - from.Position.X, -(to.Position.Y - from.Position.Y)) * 180 / Math.PI;
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            return names[(int) Math.Round((angle + 360) % 360 / 45) % 8];
        }

        private static string Minutes(float cost)
        {
            double seconds = cost / BotTravelNetwork.WalkSpeed;
            return seconds < 90 ? $"{seconds:0} seconds" : $"{seconds / 60:0.#} minutes";
        }

        private static void Say(GamePlayer player, string text) => player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }
}
