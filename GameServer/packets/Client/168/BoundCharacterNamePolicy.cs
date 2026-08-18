using System;
using System.Collections.Generic;

namespace DOL.GS.PacketHandler.Client.v168
{
    /// <summary>
    /// Character names that are reserved for specific accounts.
    /// Add entries here when a character name must be bound to one account.
    /// </summary>
    internal static class BoundCharacterNamePolicy
    {
        private static readonly IReadOnlyDictionary<string, string> Bindings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Monty"] = "warande"
            };

        public static bool IsAllowed(string characterName, string accountName)
        {
            return !Bindings.TryGetValue(characterName ?? string.Empty, out string boundAccount)
                || string.Equals(boundAccount, accountName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
