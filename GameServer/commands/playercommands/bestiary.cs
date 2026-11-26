using BlackthornLauncher;
using DOL.GS.API.Realtime;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [CmdAttribute("&bestiary", ePrivLevel.Player, "Open your bestiary: the monsters you have discovered.", "/bestiary", "/bestiary list [page]")]
    public class BestiaryCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            // "/bestiary" opens the BTUI window; "/bestiary list [page]" (or no launcher) keeps the text list.
            if (!WantsTextList(args))
            {
                string token = BlackthornWebSocket.GetClientToken(client);
                if (!string.IsNullOrWhiteSpace(token))
                {
                    _ = LauncherSignalRNotifier.NotifyOpenWindowAsync(token, "Bestiary");
                    return;
                }
            }

            ShowList(client, args);
        }

        internal static bool WantsTextList(string[] args) =>
            args.Length > 1 && (args[1].Equals("list", System.StringComparison.OrdinalIgnoreCase) || int.TryParse(args[1], out _));

        private void ShowList(GameClient client, string[] args)
        {
            const int pageSize = 12;
            int page = 1;
            int pageArg = args.Length > 1 && args[1].Equals("list", System.StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            if (args.Length > pageArg + 1 || (args.Length == pageArg + 1 && (!int.TryParse(args[pageArg], out page) || page < 1)))
            {
                DisplaySyntax(client);
                return;
            }
            if (IsSpammingCommand(client.Player, "bestiary"))
                return;

            var names = Bestiary.GetDiscoveries(client.Player.DBCharacter);
            if (names.Count == 0)
            {
                DisplayMessage(client, "Your bestiary is empty. Right-click a fallen monster to dig through its remains and discover it.");
                return;
            }
            int pages = (names.Count + pageSize - 1) / pageSize;
            if (page > pages)
            {
                DisplayMessage(client, $"Choose a bestiary page from 1 to {pages}.");
                return;
            }
            int start = (page - 1) * pageSize;
            var lines = names.GetRange(start, System.Math.Min(pageSize, names.Count - start));
            if (page < pages)
                lines.Add($"Next: /bestiary list {page + 1}");
            client.Out.SendCustomTextWindow($"Bestiary ({names.Count}) - {page}/{pages}", lines);
        }
    }
}
