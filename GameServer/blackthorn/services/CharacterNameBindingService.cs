using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Character name reservations backed by the CharacterNameBinding table.
    /// A bound name can only be created by its bound account; every other account
    /// is told the name is taken. Bindings are maintained manually in the database
    /// and are loaded when the server starts, so new rows require a server restart.
    /// </summary>
    public static class CharacterNameBindingService
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static volatile Dictionary<string, string> _bindingsByName = new(StringComparer.OrdinalIgnoreCase);

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _bindingsByName = LoadBindings();
        }

        /// <summary>
        /// Whether this account may create a character with this name.
        /// Unbound names are always allowed; bound names only by their bound account.
        /// </summary>
        public static bool IsAllowed(string characterName, string accountName)
        {
            return !_bindingsByName.TryGetValue(characterName ?? string.Empty, out string boundAccount)
                || string.Equals(boundAccount, accountName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether this name is bound to this account, which also exempts the
        /// account from the invalid names filter for that name.
        /// </summary>
        public static bool IsExempt(string characterName, string accountName)
        {
            return _bindingsByName.TryGetValue(characterName ?? string.Empty, out string boundAccount)
                && string.Equals(boundAccount, accountName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Every character name reserved for this account, sorted by name.
        /// </summary>
        public static List<string> GetNamesForAccount(string accountName)
        {
            List<string> names = new();

            if (string.IsNullOrEmpty(accountName))
                return names;

            foreach (KeyValuePair<string, string> binding in _bindingsByName)
            {
                if (string.Equals(binding.Value, accountName, StringComparison.OrdinalIgnoreCase))
                    names.Add(binding.Key);
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        private static Dictionary<string, string> LoadBindings()
        {
            Dictionary<string, string> bindings = new(StringComparer.OrdinalIgnoreCase);

            foreach (DBCharacterNameBinding row in GameServer.Database.SelectAllObjects<DBCharacterNameBinding>())
            {
                if (string.IsNullOrWhiteSpace(row.CharacterName) || string.IsNullOrWhiteSpace(row.AccountName))
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Skipping CharacterNameBinding row with empty CharacterName or AccountName (ObjectId {row.ObjectId}).");

                    continue;
                }

                bindings[row.CharacterName] = row.AccountName;
            }

            if (log.IsInfoEnabled)
                log.Info($"Loaded {bindings.Count} character name binding(s).");

            return bindings;
        }
    }
}
