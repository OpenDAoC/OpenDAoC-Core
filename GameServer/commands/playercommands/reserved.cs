using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&reserved",
        ePrivLevel.Player,
        "Lists the character names reserved for your account.",
        "/reserved")]
    public class ReservedCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;

            if (player == null || IsSpammingCommand(player, "reserved"))
                return;

            List<string> names = CharacterNameBindingService.GetNamesForAccount(client.Account?.Name);

            if (names.Count == 0)
            {
                DisplayMessage(client, "Your account has no reserved character names.");
                return;
            }

            // The account's characters are already loaded, so no database lookup is needed.
            HashSet<string> ownNames = new(
                client.Account.Characters?.Where(c => c != null).Select(c => c.Name) ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            List<string> lines = new() { $"Character names reserved for your account ({names.Count}):" };

            foreach (string name in names)
                lines.Add(ownNames.Contains(name) ? $"  {name} - in use by one of your characters" : $"  {name}");

            lines.Add("Only your account can create a character with these names.");

            foreach (string line in lines)
                DisplayMessage(client, line);
        }
    }
}
