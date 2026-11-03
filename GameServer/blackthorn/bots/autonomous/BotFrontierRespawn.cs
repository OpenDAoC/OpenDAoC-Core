using System.Collections.Generic;
using System.Numerics;
using DOL.Database;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    internal static class BotFrontierRespawn
    {
        internal static bool IsFrontier(Zone zone) => zone != null && (zone.IsOF || (zone.IsRvR && !zone.IsBG && !zone.IsDungeon && zone.ZoneRegion.IsFrontier));

        internal static bool TryResolve(WorldPoint origin, eRealm realm, out WorldPoint destination)
        {
            Region region = WorldMgr.GetRegion(origin.Region);
            if (!IsFrontier(region?.GetZone((int)origin.Position.X, (int)origin.Position.Y)))
            {
                destination = default;
                return false;
            }
            // Both sources are already loaded caches. Border keep names are the native teleport keys.
            string[] keys = realm switch
            {
                eRealm.Albion => AlbionBorders,
                eRealm.Midgard => MidgardBorders,
                eRealm.Hibernia => HiberniaBorders,
                _ => System.Array.Empty<string>()
            };
            List<DbTeleport> borders = new(keys.Length);
            foreach (string key in keys)
            {
                DbTeleport teleport = WorldMgr.GetTeleportLocation(realm, ":" + key);
                if (teleport != null) borders.Add(teleport);
            }
            WorldPoint? selected = Select(origin, realm, GameServer.KeepManager.GetAllKeeps(), borders);
            destination = selected.GetValueOrDefault();
            return selected.HasValue;
        }

        /// <summary>Fallback when no friendly keep or border keep serves the region: the bot's own bind point.</summary>
        internal static bool TryBind(GamePlayer bot, out WorldPoint destination)
        {
            destination = new WorldPoint((ushort) bot.BindRegion, new Vector3(bot.BindXpos, bot.BindYpos, bot.BindZpos), "bind");
            return bot.BindRegion > 0 && WorldMgr.GetRegion(destination.Region) != null;
        }

        private static readonly string[] AlbionBorders = { "Castle Sauvage", "Snowdonia Fortress" };
        private static readonly string[] MidgardBorders = { "Svasud Faste", "Vindsaul Faste" };
        private static readonly string[] HiberniaBorders = { "Druim Ligen", "Druim Cain" };

        internal static WorldPoint? Select(WorldPoint origin, eRealm realm, IEnumerable<AbstractGameKeep> keeps, IEnumerable<DbTeleport> borders)
        {
            WorldPoint? best = null;
            double bestDistance = double.MaxValue;
            foreach (AbstractGameKeep keep in keeps)
            {
                if (keep is not GameKeep || keep.IsPortalKeep || keep.Realm != realm || keep.Region != origin.Region
                    || keep.CurrentRegion == null || keep.CurrentZone == null || keep.IsUnderSiege)
                    continue;
                double distance = DistanceSquared(origin.Position, keep.X, keep.Y);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = new WorldPoint(keep.Region, new Vector3(keep.X, keep.Y, keep.Z), keep.Name);
                }
            }
            if (best.HasValue) return best;
            bool bestSameRegion = false;
            foreach (DbTeleport border in borders)
            {
                if (border.Realm != (int)realm || WorldMgr.GetRegion((ushort)border.RegionID)?.GetZone(border.X, border.Y) == null)
                    continue;
                bool sameRegion = border.RegionID == origin.Region;
                double distance = DistanceSquared(origin.Position, border.X, border.Y);
                if (!best.HasValue || (sameRegion && !bestSameRegion) || (sameRegion == bestSameRegion && distance < bestDistance))
                {
                    bestSameRegion = sameRegion;
                    bestDistance = distance;
                    best = new WorldPoint((ushort)border.RegionID, new Vector3(border.X, border.Y, border.Z), border.TeleportID);
                }
            }
            return best;
        }

        private static double DistanceSquared(Vector3 origin, int x, int y)
        {
            double dx = origin.X - x;
            double dy = origin.Y - y;
            return dx * dx + dy * dy;
        }
    }
}
