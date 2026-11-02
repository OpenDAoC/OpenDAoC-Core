using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.SignalR;

namespace DOL.GS.API.Realtime
{
    internal static class LauncherHubConnectionStore
    {
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> ConnectionsByToken =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal);

        // Serialize membership changes so removing the last connection cannot discard a concurrent add.
        private static readonly object MembershipLock = new object();

        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> ConnectionsByAccount =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.OrdinalIgnoreCase);

        private static readonly ConcurrentDictionary<string, string> AccountByConnection =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, string> TokenByConnection =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> OpenWindowsByConnection =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal);

        // Connections with a map window open (to their account), and how many each account has. Kept up to date by
        // SetWindowOpen and RemoveConnection so the per-position-packet check is one lookup instead of a walk over
        // the account's connections and their windows.
        private static readonly ConcurrentDictionary<string, string> AccountByMapOpenConnection =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, int> MapOpenConnectionCountByAccount =
            new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Lets a connection be closed from outside the hub, e.g. when its token is superseded by a login elsewhere.
        private static readonly ConcurrentDictionary<string, HubCallerContext> ContextByConnection =
            new ConcurrentDictionary<string, HubCallerContext>(StringComparer.Ordinal);

        private const string MapWindowName = "map";
        private const string RealmWarMapWindowName = "realmwarmap";

        public static void AddConnection(string accountName, string token, string connectionId)
        {
            lock (MembershipLock)
            {
                string normalizedAccountName = NormalizeAccountName(accountName);
                if (string.IsNullOrEmpty(normalizedAccountName) || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(connectionId))
                {
                    return;
                }

                ConcurrentDictionary<string, byte> tokenConnections = ConnectionsByToken.GetOrAdd(
                    token, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
                tokenConnections[connectionId] = 0;

                ConcurrentDictionary<string, byte> accountConnections = ConnectionsByAccount.GetOrAdd(
                    normalizedAccountName,
                    _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));

                accountConnections[connectionId] = 0;
                AccountByConnection[connectionId] = normalizedAccountName;
                TokenByConnection[connectionId] = token;
            }
        }

        public static void RemoveConnection(string connectionId)
        {
            lock (MembershipLock)
            {
                if (string.IsNullOrEmpty(connectionId))
                {
                    return;
                }

                ContextByConnection.TryRemove(connectionId, out _);

                if (!AccountByConnection.TryRemove(connectionId, out string accountName))
                {
                    return;
                }

                RemoveMapOpenConnection(connectionId);

                if (!ConnectionsByAccount.TryGetValue(accountName, out ConcurrentDictionary<string, byte> accountConnections))
                {
                    return;
                }

                accountConnections.TryRemove(connectionId, out _);
                if (accountConnections.IsEmpty)
                {
                    ConnectionsByAccount.TryRemove(accountName, out _);
                }

                if (!TokenByConnection.TryRemove(connectionId, out string token))
                {
                    OpenWindowsByConnection.TryRemove(connectionId, out _);
                    return;
                }

                OpenWindowsByConnection.TryRemove(connectionId, out _);

                if (ConnectionsByToken.TryGetValue(token, out ConcurrentDictionary<string, byte> tokenConnections))
                {
                    tokenConnections.TryRemove(connectionId, out _);
                    if (tokenConnections.IsEmpty)
                    {
                        ConnectionsByToken.TryRemove(token, out _);
                    }
                }
            }
        }

        public static void TrackContext(HubCallerContext context)
        {
            if (context?.ConnectionId != null)
            {
                ContextByConnection[context.ConnectionId] = context;
            }
        }

        /// <summary>
        /// Closes every hub connection still authenticated with <paramref name="token"/>. The token is only checked
        /// when a connection opens, so without this a launcher whose token was superseded stays connected (and keeps
        /// receiving account-routed pushes) for as long as it answers keep-alives. A legitimate launcher reconnects
        /// with its current token; a stale one is rejected in OnConnectedAsync.
        /// </summary>
        public static int AbortConnectionsForToken(string token)
        {
            int aborted = 0;
            foreach (string connectionId in GetConnectionsForToken(token))
            {
                if (ContextByConnection.TryGetValue(connectionId, out HubCallerContext context))
                {
                    context.Abort();
                    aborted++;
                }
            }

            return aborted;
        }

        public static IReadOnlyCollection<string> GetConnections(string accountName)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrEmpty(normalizedAccountName))
            {
                return Array.Empty<string>();
            }

            if (!ConnectionsByAccount.TryGetValue(normalizedAccountName, out ConcurrentDictionary<string, byte> accountConnections))
            {
                return Array.Empty<string>();
            }

            return new List<string>(accountConnections.Keys);
        }

        // Allocation free, unlike GetConnections, so it can be used as a gate on the game loop.
        public static bool HasConnectionsForAccount(string accountName)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrEmpty(normalizedAccountName))
            {
                return false;
            }

            return ConnectionsByAccount.TryGetValue(normalizedAccountName, out ConcurrentDictionary<string, byte> connections)
                   && !connections.IsEmpty;
        }

        public static bool HasConnectionsForToken(string token)
        {
            return !string.IsNullOrWhiteSpace(token) &&
                   ConnectionsByToken.TryGetValue(token, out var connections) && !connections.IsEmpty;
        }

        public static IReadOnlyCollection<string> GetConnectionsForToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token) || !ConnectionsByToken.TryGetValue(token, out var connections))
                return Array.Empty<string>();

            return new List<string>(connections.Keys);
        }

        public static IReadOnlyCollection<string> GetConnectionsForTokenWithOpenWindow(string token, string windowName)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(windowName) ||
                !ConnectionsByToken.TryGetValue(token, out var connections))
                return Array.Empty<string>();

            string normalizedWindowName = NormalizeWindowName(windowName);
            var result = new List<string>();
            foreach (string connectionId in connections.Keys)
            {
                if (ConnectionHasOpenWindow(connectionId, normalizedWindowName))
                    result.Add(connectionId);
            }
            return result;
        }

        public static bool HasOpenWindowForToken(string token, string windowName)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(windowName) ||
                !ConnectionsByToken.TryGetValue(token, out var connections))
                return false;

            string normalizedWindowName = NormalizeWindowName(windowName);
            foreach (var connection in connections)
            {
                if (ConnectionHasOpenWindow(connection.Key, normalizedWindowName))
                    return true;
            }
            return false;
        }

        public static bool HasOpenMapWindowForAccount(string accountName)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrEmpty(normalizedAccountName) ||
                !ConnectionsByAccount.TryGetValue(normalizedAccountName, out ConcurrentDictionary<string, byte> connections))
            {
                return false;
            }

            // Runs on every position packet of every player with a launcher, so no walk over the connections here.
            return !connections.IsEmpty &&
                   MapOpenConnectionCountByAccount.TryGetValue(normalizedAccountName, out int mapOpenConnections) &&
                   mapOpenConnections > 0;
        }

        public static void SetWindowOpen(string connectionId, string windowName, bool isOpen)
        {
            if (string.IsNullOrWhiteSpace(connectionId) || string.IsNullOrWhiteSpace(windowName))
            {
                return;
            }

            string normalizedWindowName = NormalizeWindowName(windowName);
            ConcurrentDictionary<string, byte> openWindows = OpenWindowsByConnection.GetOrAdd(
                connectionId,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase));

            if (isOpen)
            {
                openWindows[normalizedWindowName] = 0;
            }
            else
            {
                openWindows.TryRemove(normalizedWindowName, out _);
                if (openWindows.IsEmpty)
                {
                    OpenWindowsByConnection.TryRemove(connectionId, out _);
                }
            }

            if (normalizedWindowName == MapWindowName || normalizedWindowName == RealmWarMapWindowName)
            {
                UpdateMapOpenConnection(connectionId);
            }
        }

        private static void UpdateMapOpenConnection(string connectionId)
        {
            if (!ConnectionHasOpenWindow(connectionId, MapWindowName) && !ConnectionHasOpenWindow(connectionId, RealmWarMapWindowName))
            {
                RemoveMapOpenConnection(connectionId);
                return;
            }

            if (!AccountByConnection.TryGetValue(connectionId, out string accountName) ||
                !AccountByMapOpenConnection.TryAdd(connectionId, accountName))
            {
                return;
            }

            MapOpenConnectionCountByAccount.AddOrUpdate(accountName, 1, static (_, count) => count + 1);

            // RemoveConnection may have run since the account was read; don't leave the account counted for a
            // connection that is gone.
            if (!AccountByConnection.ContainsKey(connectionId))
            {
                RemoveMapOpenConnection(connectionId);
            }
        }

        private static void RemoveMapOpenConnection(string connectionId)
        {
            if (!AccountByMapOpenConnection.TryRemove(connectionId, out string accountName))
            {
                return;
            }

            int remaining = MapOpenConnectionCountByAccount.AddOrUpdate(accountName, 0, static (_, count) => count - 1);
            if (remaining <= 0)
            {
                // Only removes the entry if no other connection of the account opened a map in the meantime.
                MapOpenConnectionCountByAccount.TryRemove(new KeyValuePair<string, int>(accountName, remaining));
            }
        }

        public static string DescribeConnection(string connectionId)
        {
            if (string.IsNullOrWhiteSpace(connectionId))
            {
                return "connection=empty";
            }

            string accountName = AccountByConnection.TryGetValue(connectionId, out string account)
                ? account
                : "unknown";
            bool hasToken = TokenByConnection.ContainsKey(connectionId);
            string openWindows = OpenWindowsByConnection.TryGetValue(connectionId, out ConcurrentDictionary<string, byte> windows)
                ? string.Join(",", windows.Keys.OrderBy(window => window))
                : string.Empty;

            return $"account='{accountName}', hasToken={hasToken}, openWindows=[{openWindows}]";
        }

        public static IReadOnlyCollection<string> GetConnectedTokens()
        {
            return new List<string>(ConnectionsByToken.Keys);
        }

        public static int CountConnections()
        {
            return AccountByConnection.Count;
        }

        private static string NormalizeAccountName(string accountName)
        {
            return accountName?.Trim() ?? string.Empty;
        }

        private static string NormalizeWindowName(string windowName)
        {
            return windowName?.Trim().ToLowerInvariant() ?? string.Empty;
        }

        private static bool ConnectionHasOpenWindow(string connectionId, string normalizedWindowName)
        {
            return OpenWindowsByConnection.TryGetValue(connectionId, out ConcurrentDictionary<string, byte> openWindows) &&
                   openWindows.ContainsKey(normalizedWindowName);
        }
    }
}
