using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.API.Realtime
{
    internal static class LauncherHubConnectionStore
    {
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> ConnectionsByToken =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> ConnectionsByAccount =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.OrdinalIgnoreCase);

        private static readonly ConcurrentDictionary<string, string> AccountByConnection =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, string> TokenByConnection =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> OpenWindowsByConnection =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal);

        public static void AddConnection(string accountName, string token, string connectionId)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrEmpty(normalizedAccountName) || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(connectionId))
            {
                return;
            }

            ConcurrentDictionary<string, byte> tokenConnections = ConnectionsByToken.GetOrAdd(
                token,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));

            tokenConnections[connectionId] = 0;

            ConcurrentDictionary<string, byte> accountConnections = ConnectionsByAccount.GetOrAdd(
                normalizedAccountName,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));

            accountConnections[connectionId] = 0;
            AccountByConnection[connectionId] = normalizedAccountName;
            TokenByConnection[connectionId] = token;
        }

        public static void RemoveConnection(string connectionId)
        {
            if (string.IsNullOrEmpty(connectionId))
            {
                return;
            }

            if (!AccountByConnection.TryRemove(connectionId, out string accountName))
            {
                return;
            }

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

            if (!ConnectionsByToken.TryGetValue(token, out ConcurrentDictionary<string, byte> tokenConnections))
            {
                return;
            }

            tokenConnections.TryRemove(connectionId, out _);
            if (tokenConnections.IsEmpty)
            {
                ConnectionsByToken.TryRemove(token, out _);
            }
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

            return accountConnections.Keys.ToArray();
        }

        public static IReadOnlyCollection<string> GetConnectionsForToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return Array.Empty<string>();
            }

            if (!ConnectionsByToken.TryGetValue(token, out ConcurrentDictionary<string, byte> tokenConnections))
            {
                return Array.Empty<string>();
            }

            return tokenConnections.Keys.ToArray();
        }

        public static IReadOnlyCollection<string> GetConnectionsForTokenWithOpenWindow(string token, string windowName)
        {
            if (string.IsNullOrWhiteSpace(windowName))
            {
                return Array.Empty<string>();
            }

            string normalizedWindowName = NormalizeWindowName(windowName);
            return GetConnectionsForToken(token)
                .Where(connectionId => ConnectionHasOpenWindow(connectionId, normalizedWindowName))
                .ToArray();
        }

        public static bool HasOpenWindowForToken(string token, string windowName)
        {
            return GetConnectionsForTokenWithOpenWindow(token, windowName).Count > 0;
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
                return;
            }

            openWindows.TryRemove(normalizedWindowName, out _);
            if (openWindows.IsEmpty)
            {
                OpenWindowsByConnection.TryRemove(connectionId, out _);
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
            return ConnectionsByToken.Keys.ToArray();
        }

        public static int CountConnections()
        {
            return ConnectionsByToken.Values.Sum(tokenConnections => tokenConnections.Count);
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
