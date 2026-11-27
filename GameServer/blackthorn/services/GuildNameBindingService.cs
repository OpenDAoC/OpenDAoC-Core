using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Guild name reservations backed by the GuildNameBinding table.
    /// A bound name can only be used to found a guild by its bound account; every
    /// other account is told the name is taken. Bindings are maintained manually in
    /// the database and are loaded when the server starts, so new rows require a
    /// server restart. GM-created guilds and renames are not checked.
    /// </summary>
    public static class GuildNameBindingService
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static volatile Dictionary<string, string> _bindingsByName = new(StringComparer.OrdinalIgnoreCase);

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _bindingsByName = LoadBindings();
        }

        /// <summary>
        /// Whether this account may found a guild with this name.
        /// Unbound names are always allowed; bound names only by their bound account.
        /// </summary>
        public static bool IsAllowed(string guildName, string accountName)
        {
            return !_bindingsByName.TryGetValue(guildName?.Trim() ?? string.Empty, out string boundAccount)
                || string.Equals(boundAccount, accountName, StringComparison.OrdinalIgnoreCase);
        }

        internal static void SetBindingsForTests(Dictionary<string, string> bindings)
        {
            _bindingsByName = new Dictionary<string, string>(bindings, StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, string> LoadBindings()
        {
            Dictionary<string, string> bindings = new(StringComparer.OrdinalIgnoreCase);

            foreach (DBGuildNameBinding row in GameServer.Database.SelectAllObjects<DBGuildNameBinding>())
            {
                if (string.IsNullOrWhiteSpace(row.GuildName) || string.IsNullOrWhiteSpace(row.AccountName))
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Skipping GuildNameBinding row with empty GuildName or AccountName (ObjectId {row.ObjectId}).");

                    continue;
                }

                bindings[row.GuildName.Trim()] = row.AccountName;
            }

            if (log.IsInfoEnabled)
                log.Info($"Loaded {bindings.Count} guild name binding(s).");

            return bindings;
        }
    }
}
