using System;
using System.Collections.Generic;
using System.Threading;
using DOL.Database;

namespace DOL.GS.Services
{
    /// <summary>
    /// Persistent, in-memory-cached routing for public Discord notification groups.
    /// Gameplay senders only read immutable channel snapshots; Discord commands update
    /// the database and replace the snapshots.
    /// </summary>
    public static class DiscordNotificationRoutingService
    {
        public const string ServerGroup = "server";
        public const string RvrGroup = "rvr";
        public const string PveGroup = "pve";
        public const string AllRealmFilter = "all";

        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            typeof(DiscordNotificationRoutingService));
        private static readonly object Sync = new();
        private static readonly Dictionary<string, DBDiscordNotificationRoute> RoutesByKey =
            new(StringComparer.OrdinalIgnoreCase);
        private const string ServerAllRealmKey = "server\nall";
        private const string RvrAllRealmKey = "rvr\nall";
        private const string PveAlbionRealmKey = "pve\nalbion";
        private const string PveHiberniaRealmKey = "pve\nhibernia";
        private const string PveMidgardRealmKey = "pve\nmidgard";

        private static Dictionary<string, IReadOnlyList<string>> _channelIdsByGroup =
            new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, IReadOnlyList<string>> _channelIdsByGuildAndGroup =
            new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, IReadOnlyList<string>> _channelIdsByGroupAndRealm =
            new(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        public static void Load()
        {
            try
            {
                lock (Sync)
                {
                    if (Volatile.Read(ref _loaded))
                        return;

                    IList<DBDiscordNotificationRoute> rows =
                        GameServer.Database.SelectAllObjects<DBDiscordNotificationRoute>();
                    var routes = new Dictionary<string, DBDiscordNotificationRoute>(StringComparer.OrdinalIgnoreCase);

                    foreach (DBDiscordNotificationRoute row in rows)
                    {
                        if (row == null || string.IsNullOrEmpty(row.GuildId) ||
                            string.IsNullOrEmpty(row.NotificationGroup) || string.IsNullOrEmpty(row.ChannelId))
                            continue;

                        routes[MakeKey(row.GuildId.Trim(), NormalizeGroup(row.NotificationGroup), row.ChannelId.Trim())] = row;
                    }

                    RoutesByKey.Clear();
                    foreach (KeyValuePair<string, DBDiscordNotificationRoute> pair in routes)
                        RoutesByKey[pair.Key] = pair.Value;

                    RebuildSnapshotsLocked();
                    Volatile.Write(ref _loaded, true);
                }
            }
            catch (Exception exception)
            {
                Log.Error("Could not load Discord notification routes", exception);
            }
        }

        /// <summary>
        /// Returns an immutable snapshot of all configured channel IDs for a group.
        /// This method never queries the database and is safe for gameplay event paths.
        /// </summary>
        public static IReadOnlyList<string> GetChannelIds(string notificationGroup)
        {
            if (string.IsNullOrEmpty(notificationGroup))
                return Array.Empty<string>();

            Dictionary<string, IReadOnlyList<string>> snapshot = Volatile.Read(ref _channelIdsByGroup);
            return snapshot.TryGetValue(NormalizeGroup(notificationGroup), out IReadOnlyList<string> channelIds)
                ? channelIds
                : Array.Empty<string>();
        }

        public static bool HasSubscribers(string notificationGroup, eRealm realm)
        {
            return GetChannelIds(notificationGroup, realm).Count != 0;
        }

        public static IReadOnlyList<string> GetChannelIds(string guildId, string notificationGroup)
        {
            if (string.IsNullOrEmpty(guildId) || string.IsNullOrEmpty(notificationGroup))
                return Array.Empty<string>();

            Dictionary<string, IReadOnlyList<string>> snapshot = Volatile.Read(ref _channelIdsByGuildAndGroup);
            string key = MakeKey(guildId, NormalizeGroup(notificationGroup));
            return snapshot.TryGetValue(key, out IReadOnlyList<string> channelIds)
                ? channelIds
                : Array.Empty<string>();
        }

        /// <summary>
        /// Returns channels configured for a group and realm. An all-realm route
        /// is included in every realm-specific snapshot. This method never queries
        /// the database and is safe for gameplay event paths.
        /// </summary>
        public static IReadOnlyList<string> GetChannelIds(string notificationGroup, eRealm realm)
        {
            if (string.IsNullOrEmpty(notificationGroup))
                return Array.Empty<string>();

            if (realm == eRealm.None)
                return GetChannelIds(notificationGroup);

            Dictionary<string, IReadOnlyList<string>> snapshot = Volatile.Read(ref _channelIdsByGroupAndRealm);
            string key = GetRealmSnapshotKey(NormalizeGroup(notificationGroup), realm);
            return snapshot.TryGetValue(key, out IReadOnlyList<string> channelIds)
                ? channelIds
                : Array.Empty<string>();
        }

        /// <summary>
        /// Gets the configured PvE realm filter for a guild channel. Returns null
        /// when PvE is disabled in that channel. This is an administrative/status
        /// lookup and is not used by gameplay event paths.
        /// </summary>
        public static string GetChannelRealmFilter(string guildId, string notificationGroup, string channelId)
        {
            if (string.IsNullOrEmpty(guildId) || string.IsNullOrEmpty(notificationGroup) || string.IsNullOrEmpty(channelId))
                return null;

            EnsureLoaded();
            lock (Sync)
            {
                string key = MakeKey(guildId.Trim(), NormalizeGroup(notificationGroup), channelId.Trim());
                if (!RoutesByKey.TryGetValue(key, out DBDiscordNotificationRoute route) ||
                    route == null || !route.Enabled)
                    return null;

                return NormalizeRealmFilter(route.Realm);
            }
        }

        /// <summary>
        /// Removes every notification route for a channel that Discord reports as
        /// deleted. Database ownership stays inside the routing service so the
        /// notification delivery path never accesses the database directly.
        /// </summary>
        public static bool RemoveChannelRoutes(string channelId)
        {
            if (string.IsNullOrWhiteSpace(channelId))
                return false;

            try
            {
                EnsureLoaded();
                lock (Sync)
                {
                    string cleanChannelId = channelId.Trim();
                    List<string> keysToRemove = null;
                    foreach (KeyValuePair<string, DBDiscordNotificationRoute> pair in RoutesByKey)
                    {
                        if (pair.Value == null ||
                            !string.Equals(pair.Value.ChannelId?.Trim(), cleanChannelId, StringComparison.Ordinal))
                            continue;

                        (keysToRemove ??= new List<string>()).Add(pair.Key);
                    }

                    if (keysToRemove == null)
                        return false;

                    foreach (string key in keysToRemove)
                    {
                        if (RoutesByKey.TryGetValue(key, out DBDiscordNotificationRoute route))
                            GameServer.Database.DeleteObject(route);
                        RoutesByKey.Remove(key);
                    }

                    RebuildSnapshotsLocked();
                    return true;
                }
            }
            catch (Exception exception)
            {
                Log.Error($"Could not remove Discord notification routes for channel {channelId}", exception);
                return false;
            }
        }

        public static bool ToggleChannel(
            string guildId,
            string notificationGroup,
            string channelId,
            string updatedBy,
            out bool enabled,
            out string error)
        {
            return ToggleChannel(
                guildId,
                notificationGroup,
                channelId,
                AllRealmFilter,
                updatedBy,
                out enabled,
                out error);
        }

        public static bool ToggleChannel(
            string guildId,
            string notificationGroup,
            string channelId,
            string realmFilter,
            string updatedBy,
            out bool enabled,
            out string error)
        {
            enabled = false;
            error = null;
            if (string.IsNullOrEmpty(guildId) || string.IsNullOrEmpty(notificationGroup) || string.IsNullOrEmpty(channelId))
            {
                error = "A guild, notification group, and channel are required.";
                return false;
            }

            try
            {
                EnsureLoaded();
                lock (Sync)
                {
                    string cleanGuildId = guildId.Trim();
                    string cleanGroup = NormalizeGroup(notificationGroup);
                    string cleanChannelId = channelId.Trim();
                    string cleanRealmFilter = AllRealmFilter;
                    if (cleanGroup == PveGroup && !TryNormalizeRealmFilter(realmFilter, out cleanRealmFilter))
                    {
                        error = "Realm must be All, Albion, Hibernia, or Midgard.";
                        return false;
                    }
                    string key = MakeKey(cleanGuildId, cleanGroup, cleanChannelId);
                    if (RoutesByKey.TryGetValue(key, out DBDiscordNotificationRoute route) && route.Enabled)
                    {
                        string currentRealmFilter = NormalizeRealmFilter(route.Realm);
                        if (cleanGroup == PveGroup &&
                            !string.Equals(currentRealmFilter, cleanRealmFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            route.Realm = cleanRealmFilter;
                            route.UpdatedBy = updatedBy ?? string.Empty;
                            route.UpdatedAt = DateTime.UtcNow;
                            route.Dirty = true;
                            GameServer.Database.SaveObject(route);
                            RebuildSnapshotsLocked();
                            enabled = true;
                            return true;
                        }

                        GameServer.Database.DeleteObject(route);
                        RoutesByKey.Remove(key);
                        RebuildSnapshotsLocked();
                        return true;
                    }

                    if (route == null)
                    {
                        route = new DBDiscordNotificationRoute
                        {
                            ObjectId = Guid.NewGuid().ToString(),
                            GuildId = cleanGuildId,
                            NotificationGroup = cleanGroup,
                            ChannelId = cleanChannelId,
                            Realm = cleanRealmFilter,
                            Enabled = true,
                            UpdatedBy = updatedBy ?? string.Empty,
                            UpdatedAt = DateTime.UtcNow
                        };
                        GameServer.Database.AddObject(route);
                        RoutesByKey[key] = route;
                    }
                    else
                    {
                        route.NotificationGroup = cleanGroup;
                        route.ChannelId = cleanChannelId;
                        route.Realm = cleanRealmFilter;
                        route.Enabled = true;
                        route.UpdatedBy = updatedBy ?? string.Empty;
                        route.UpdatedAt = DateTime.UtcNow;
                        route.Dirty = true;
                        GameServer.Database.SaveObject(route);
                    }

                    RebuildSnapshotsLocked();
                    enabled = true;
                    return true;
                }
            }
            catch (Exception exception)
            {
                error = exception.Message;
                Log.Error($"Could not save Discord notification route for {notificationGroup} in guild {guildId}", exception);
                return false;
            }
        }

        private static void EnsureLoaded()
        {
            if (!Volatile.Read(ref _loaded))
                Load();
        }

        private static string MakeKey(string guildId, string notificationGroup) =>
            $"{guildId}\n{notificationGroup}";

        private static string MakeKey(string guildId, string notificationGroup, string channelId) =>
            $"{guildId}\n{notificationGroup}\n{channelId}";

        private static string MakeRealmKey(string notificationGroup, string realm) =>
            $"{notificationGroup}\n{realm}";

        private static string NormalizeGroup(string notificationGroup)
        {
            if (string.Equals(notificationGroup, "activity", StringComparison.OrdinalIgnoreCase))
                return PveGroup;

            if (notificationGroup == ServerGroup ||
                notificationGroup == RvrGroup ||
                notificationGroup == PveGroup)
                return notificationGroup;

            return notificationGroup.Trim().ToLowerInvariant();
        }

        private static string NormalizeRealm(eRealm realm) => realm switch
        {
            eRealm.Albion => "albion",
            eRealm.Hibernia => "hibernia",
            eRealm.Midgard => "midgard",
            _ => AllRealmFilter
        };

        private static string NormalizeRealmFilter(string realmFilter)
        {
            return TryNormalizeRealmFilter(realmFilter, out string normalized)
                ? normalized
                : AllRealmFilter;
        }

        private static bool TryNormalizeRealmFilter(string realmFilter, out string normalized)
        {
            if (string.IsNullOrWhiteSpace(realmFilter))
            {
                normalized = AllRealmFilter;
                return true;
            }

            switch (realmFilter.Trim().ToLowerInvariant())
            {
                case AllRealmFilter:
                    normalized = AllRealmFilter;
                    return true;
                case "albion":
                    normalized = "albion";
                    return true;
                case "hibernia":
                    normalized = "hibernia";
                    return true;
                case "midgard":
                    normalized = "midgard";
                    return true;
                default:
                    normalized = null;
                    return false;
            }
        }

        private static void RebuildSnapshotsLocked()
        {
            var channelsByGroup = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var channelsByGuildAndGroup = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var channelsByGroupAndRealm = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (DBDiscordNotificationRoute route in RoutesByKey.Values)
            {
                if (route == null || !route.Enabled || string.IsNullOrEmpty(route.GuildId) ||
                    string.IsNullOrEmpty(route.NotificationGroup) || string.IsNullOrEmpty(route.ChannelId))
                    continue;

                string group = NormalizeGroup(route.NotificationGroup);
                string channelId = route.ChannelId.Trim();
                AddUnique(channelsByGroup, group, channelId);
                AddUnique(channelsByGuildAndGroup,
                    MakeKey(route.GuildId.Trim(), group), channelId);

                if (group != PveGroup)
                {
                    AddUnique(channelsByGroupAndRealm,
                        MakeRealmKey(group, AllRealmFilter), channelId);
                    continue;
                }

                string realmFilter = NormalizeRealmFilter(route.Realm);
                if (realmFilter == AllRealmFilter)
                {
                    AddUnique(channelsByGroupAndRealm,
                        MakeRealmKey(group, "albion"), channelId);
                    AddUnique(channelsByGroupAndRealm,
                        MakeRealmKey(group, "hibernia"), channelId);
                    AddUnique(channelsByGroupAndRealm,
                        MakeRealmKey(group, "midgard"), channelId);
                }
                else
                {
                    AddUnique(channelsByGroupAndRealm,
                        MakeRealmKey(group, realmFilter), channelId);
                }
            }

            var groupSnapshot = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<string>> pair in channelsByGroup)
                groupSnapshot[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());

            var guildSnapshot = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<string>> pair in channelsByGuildAndGroup)
                guildSnapshot[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());

            var groupRealmSnapshot = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<string>> pair in channelsByGroupAndRealm)
                groupRealmSnapshot[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());

            Volatile.Write(ref _channelIdsByGroup, groupSnapshot);
            Volatile.Write(ref _channelIdsByGuildAndGroup, guildSnapshot);
            Volatile.Write(ref _channelIdsByGroupAndRealm, groupRealmSnapshot);
        }

        private static string GetRealmSnapshotKey(string group, eRealm realm)
        {
            if (group == ServerGroup)
                return ServerAllRealmKey;

            if (group == RvrGroup)
                return RvrAllRealmKey;

            if (group == PveGroup)
            {
                return realm switch
                {
                    eRealm.Albion => PveAlbionRealmKey,
                    eRealm.Hibernia => PveHiberniaRealmKey,
                    eRealm.Midgard => PveMidgardRealmKey,
                    _ => PveAlbionRealmKey
                };
            }

            return MakeRealmKey(group, NormalizeRealm(realm));
        }

        private static void AddUnique(
            Dictionary<string, List<string>> values,
            string key,
            string channelId)
        {
            if (!values.TryGetValue(key, out List<string> channels))
            {
                channels = new List<string>();
                values[key] = channels;
            }

            foreach (string existingChannelId in channels)
            {
                if (string.Equals(existingChannelId, channelId, StringComparison.Ordinal))
                    return;
            }

            channels.Add(channelId);
        }
    }
}
