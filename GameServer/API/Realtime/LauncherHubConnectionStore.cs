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
                return;
            }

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
    }
}