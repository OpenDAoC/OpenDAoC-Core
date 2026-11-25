using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.GS.Movement;
using DOL.GS.Scripts;

namespace DOL.GS.Bots
{
    /// <summary>
    /// The teleporters, horse routes and recall stones a party could use, read from the world. A link
    /// is offered only when every living member can take it: the destination unlocked for each, every
    /// member able to pay, every recall stone ready and every bind point in the same place. So the
    /// party never splits up on the way.
    /// </summary>
    internal static class BotTravelOptions
    {
        public const string RecallStoneId = "Personal_Bind_Recall_Stone";
        /// <summary>Bind points further apart than this are not "the same place" for the recall.</summary>
        public const int BindSpread = 1500;
        /// <summary>A port or ride that lands this close to where it starts goes nowhere.</summary>
        private const float PointlessHop = 2000;
        private const long HorseRouteRefreshMilliseconds = 10 * 60_000;

        internal sealed record HorseRoute(WorldPoint Board, WorldPoint Landing, string Ticket, long Price, float Cost);

        private static readonly Dictionary<eRealm, (long At, List<HorseRoute> Routes)> _horseRoutes = new();

        /// <summary>
        /// Every teleport and horse ride all of <paramref name="members"/> can take now; with
        /// <paramref name="ignoreLimits"/>, also those still locked or too dear for them.
        /// </summary>
        internal static List<TravelLink> For(IReadOnlyList<GamePlayer> members, eRealm realm, bool ignoreLimits = false)
        {
            List<GamePlayer> living = members.Where(member => member is { IsAlive: true }).ToList();
            List<TravelLink> links = new();
            if (living.Count == 0)
                return links;
            // Staff use any realm's teleporters and stables, everything unlocked and free, as the NPCs allow them.
            bool staff = living.All(member => member.Client?.Account?.PrivLevel > (uint) ePrivLevel.Player);
            foreach (eRealm network in staff ? new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia } : new[] { realm })
            {
                AddTeleports(living, network, staff || ignoreLimits, links);
                AddHorseRoutes(living, network, staff || ignoreLimits, links);
            }
            // Dungeon doors: the way in and out of every dungeon the party may enter.
            links.AddRange(BotDungeons.Links(living, realm));
            return links;
        }

        private static readonly Dictionary<eRealm, (long At, List<TravelLink> Links)> _realmLinks = new();

        /// <summary>
        /// Every teleport (all unlocked), horse route and dungeon door of a realm, for planning
        /// without a player (quest rewards). Cached like the horse routes.
        /// </summary>
        internal static List<TravelLink> ForRealm(eRealm realm)
        {
            long now = GameLoop.GameLoopTime;
            lock (_realmLinks)
            {
                if (_realmLinks.TryGetValue(realm, out var cached) && now - cached.At < HorseRouteRefreshMilliseconds && cached.Links.Count > 0)
                    return cached.Links;
            }

            List<GamePlayer> nobody = new();
            List<TravelLink> links = new();
            AddTeleports(nobody, realm, true, links);
            AddHorseRoutes(nobody, realm, true, links);
            links.AddRange(BotDungeons.Links(nobody, realm));
            lock (_realmLinks)
                _realmLinks[realm] = (now, links);
            return links;
        }

        private static void AddTeleports(List<GamePlayer> living, eRealm realm, bool unlimited, List<TravelLink> links)
        {
            List<WorldPoint> boards = UnlockTeleporter.GetRealmTeleporters(realm)
                .Where(npc => npc.ObjectState == GameObject.eObjectState.Active && npc.CurrentRegion is { IsInstance: false })
                .Select(npc => new WorldPoint(npc.CurrentRegionID, new Vector3(npc.X, npc.Y, npc.Z), string.IsNullOrEmpty(npc.GuildName) ? npc.Name : $"{npc.Name} <{npc.GuildName}>"))
                .ToList();
            if (boards.Count == 0)
                return;

            // Places unlocked for everyone, and affordable for everyone.
            IEnumerable<string> shared = unlimited ? UnlockTeleporter.GetFreeLocations(realm).Concat(UnlockTeleporter.GetUnlockableLocations(realm)) : null;
            if (!unlimited)
                foreach (GamePlayer member in living)
                {
                    List<string> unlocked = UnlockTeleporter.GetUnlockedLocations(member, realm);
                    shared = shared == null ? unlocked : shared.Intersect(unlocked);
                }

            foreach (string name in shared!.Distinct())
            {
                if (name.Equals("Housing", StringComparison.OrdinalIgnoreCase))
                    continue;
                DbTeleport port = WorldMgr.GetTeleportLocation(realm, $":{name}");
                if (port == null || port.RegionID == 0 && port.X == 0 && port.Y == 0)
                    continue;
                Region region = WorldMgr.GetRegion((ushort) port.RegionID);
                if (region == null || region.IsDisabled || region.IsInstance)
                    continue;
                if (!unlimited && living.Any(member => member.GetCurrentMoney() < (member is BTPlayer bt ? UnlockTeleporter.GetSilverCostForLocation(bt, name) : 0) * 100L))
                    continue;

                WorldPoint landing = new((ushort) port.RegionID, new Vector3(port.X, port.Y, port.Z), name);
                foreach (WorldPoint board in boards)
                    if (board.DistanceTo(landing) > PointlessHop)
                        links.Add(new TravelLink(TravelLegKind.Teleport, board, landing, name, BotTravelNetwork.TeleportOverhead));
            }
        }

        private static void AddHorseRoutes(List<GamePlayer> living, eRealm realm, bool unlimited, List<TravelLink> links)
        {
            long poorest = unlimited ? long.MaxValue : living.Min(member => member.GetCurrentMoney());
            foreach (HorseRoute route in HorseRoutes(realm))
                if (route.Price <= poorest)
                    links.Add(new TravelLink(TravelLegKind.Horse, route.Board, route.Landing, route.Ticket, route.Cost));
        }

        /// <summary>The realm's stable masters' routes, from their tickets' paths. Cached: they don't move.</summary>
        internal static List<HorseRoute> HorseRoutes(eRealm realm)
        {
            long now = GameLoop.GameLoopTime;
            lock (_horseRoutes)
            {
                if (_horseRoutes.TryGetValue(realm, out var cached) && now - cached.At < HorseRouteRefreshMilliseconds)
                    return cached.Routes;
            }

            List<HorseRoute> routes = new();
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (region == null || region.IsInstance || region.IsDisabled)
                    continue;
                foreach (GameObject obj in region.Objects)
                {
                    if (obj is not GameStableMaster master || master is GameBoatStableMaster || master.Realm != realm
                        || master.ObjectState != GameObject.eObjectState.Active || master.TradeItems == null)
                        continue;
                    WorldPoint board = new(region.ID, new Vector3(master.X, master.Y, master.Z), master.Name);
                    foreach (MerchantRow row in master.TradeItems.GetAllMerchantData())
                    {
                        DbItemTemplate ticket = row?.DbItemTemplate;
                        if (ticket == null || GameStableMaster.IsGroupLeaderFlightTicket(ticket))
                            continue;
                        PathPoint path = MovementMgr.LoadPath(ticket.Id_nb);
                        if (path == null)
                            continue;
                        if (RideCost(path, out PathPoint last) is not float cost)
                            continue;
                        WorldPoint landing = new(region.ID, new Vector3(last.X, last.Y, last.Z), ticket.Name);
                        if (board.DistanceTo(landing) <= PointlessHop)
                            continue;
                        routes.Add(new HorseRoute(board, landing, ticket.Id_nb, ticket.Price, cost));
                    }
                }
            }

            lock (_horseRoutes)
                _horseRoutes[realm] = (now, routes);
            return routes;
        }

        /// <summary>A ride's time, counted as walking distance, and where it ends.</summary>
        internal static float? RideCost(PathPoint first, out PathPoint last)
        {
            last = first;
            float seconds = 0;
            int points = 0;
            for (PathPoint point = first; point?.Next != null && points < 10_000; point = point.Next, points++)
            {
                float speed = point.Next.MaxSpeed > 0 ? Math.Min(point.Next.MaxSpeed, NpcMovementComponent.MAX_SPEED_FOR_CLIENT) : 1500;
                seconds += Vector2.Distance(new(point.X, point.Y), new(point.Next.X, point.Next.Y)) / speed;
                last = point.Next;
            }
            return points == 0 ? null : seconds * BotTravelNetwork.WalkSpeed + BotTravelNetwork.HorseOverhead;
        }

        /// <summary>
        /// The recall stone, when every living member has one ready, may use it here, and is bound
        /// to the same spot.
        /// </summary>
        internal static TravelLink? Recall(IReadOnlyList<GamePlayer> members, WorldPoint here)
        {
            List<GamePlayer> living = members.Where(member => member is { IsAlive: true }).ToList();
            if (living.Count == 0)
                return null;
            GamePlayer first = living[0];
            Region region = first.CurrentRegion;
            Zone zone = first.CurrentZone;
            if (region == null || zone == null || region.IsInstance || region.ID == 497)
                return null;
            if ((zone.IsRvR || zone.ID == OldThidranki.ZoneId) && GameServer.Instance.Configuration.ServerType != EGameServerType.GST_PvE)
                return null;

            WorldPoint bind = new((ushort) first.BindRegion, new Vector3(first.BindXpos, first.BindYpos, first.BindZpos), "bind");
            if (first.BindRegion <= 0 || WorldMgr.GetRegion(bind.Region) == null)
                return null;
            foreach (GamePlayer member in living)
            {
                WorldPoint theirs = new((ushort) member.BindRegion, new Vector3(member.BindXpos, member.BindYpos, member.BindZpos));
                if (theirs.DistanceTo(bind) > BindSpread || ReadyStone(member) == null)
                    return null;
            }
            if (here.DistanceTo(bind) <= PointlessHop)
                return null;
            return new TravelLink(TravelLegKind.Recall, here, bind, RecallStoneId, BotTravelNetwork.RecallOverhead);
        }

        /// <summary>The member's recall stone, if it is off cooldown.</summary>
        internal static DbInventoryItem ReadyStone(GamePlayer member)
        {
            foreach (DbInventoryItem item in member.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (item?.Id_nb == RecallStoneId)
                    return item.CanUseAgainIn <= 0 ? item : null;
            return null;
        }
    }
}
