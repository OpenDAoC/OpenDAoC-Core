using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Entry notices for battle radii, independent of keep map areas and siege state.</summary>
    internal static class SiegeControlAreaNotifications
    {
        private sealed class PlayerAreas
        {
            public HashSet<object> Previous = new();
            public HashSet<object> Current = new();

            public void Visit(GamePlayer player, object area, string name)
            {
                Current.Add(area);
                if (!Previous.Contains(area))
                    player.Out.SendMessage($"You have entered {name}'s area of control.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private sealed class RegionAreas
        {
            public ICollection<AbstractGameKeep> Keeps;
            public List<GameSupplyCamp> Camps;
            public List<GameScoutingPost> Posts;
        }

        // Weak keys let disconnected player objects and their entry state be collected.
        private static readonly ConditionalWeakTable<GamePlayer, PlayerAreas> _players = new();
        private static readonly Dictionary<ushort, RegionAreas> _regions = new();

        public static void Tick()
        {
            // Take one snapshot per occupied region, rather than per player.
            _regions.Clear();
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                // Bots, fake players and dummies have no client to read the notice: with 19,000 autobots this
                // walk was 6 ms on one tick every second, nearly all of it for them.
                if (player.Client is Commands.FakeClient)
                    continue;

                if (player.ObjectState != GameObject.eObjectState.Active || player.CurrentRegion == null)
                {
                    if (_players.TryGetValue(player, out PlayerAreas inactiveAreas))
                    {
                        inactiveAreas.Previous.Clear();
                        inactiveAreas.Current.Clear();
                    }
                    continue;
                }

                ushort region = player.CurrentRegionID;
                if (!_regions.TryGetValue(region, out RegionAreas regionAreas))
                {
                    regionAreas = new RegionAreas
                    {
                        Keeps = GameServer.KeepManager.GetKeepsOfRegion(region),
                        Camps = SupplyCampService.Instance.GetCampsByRegion(region),
                        Posts = ScoutingPostService.Instance.GetPostsByRegion(region)
                    };
                    _regions.Add(region, regionAreas);
                }

                PlayerAreas areas = _players.GetValue(player, static _ => new PlayerAreas());
                areas.Current.Clear();

                if (Properties.KEEP_SIEGE_RADIUS > 0)
                {
                    long radiusSquared = (long)Properties.KEEP_SIEGE_RADIUS * Properties.KEEP_SIEGE_RADIUS;
                    foreach (AbstractGameKeep keep in regionAreas.Keeps)
                    {
                        // Keep kill credit and blueprint access use horizontal distance.
                        long dx = (long)player.X - keep.X;
                        long dy = (long)player.Y - keep.Y;
                        if (dx * dx + dy * dy <= radiusSquared)
                            areas.Visit(player, keep, keep.Name);
                    }
                }

                if (Properties.CAMP_SIEGE_RADIUS > 0)
                {
                    foreach (GameSupplyCamp camp in regionAreas.Camps)
                    {
                        if (camp.ObjectState == GameObject.eObjectState.Active
                            && player.GetDistanceTo(camp) <= Properties.CAMP_SIEGE_RADIUS)
                            areas.Visit(player, camp, camp.CampName);
                    }

                    foreach (GameScoutingPost post in regionAreas.Posts)
                    {
                        if (post.ObjectState == GameObject.eObjectState.Active
                            && player.GetDistanceTo(post) <= Properties.CAMP_SIEGE_RADIUS)
                            areas.Visit(player, post, post.PostName);
                    }
                }

                (areas.Previous, areas.Current) = (areas.Current, areas.Previous);
            }
        }
    }
}
