using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [CmdAttribute("&bestiary", ePrivLevel.Player, "List the monsters you have discovered.", "/bestiary [page]")]
    public class BestiaryCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            const int pageSize = 12;
            int page = 1;
            if (args.Length > 2 || (args.Length == 2 && (!int.TryParse(args[1], out page) || page < 1)))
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
                lines.Add($"Next: /bestiary {page + 1}");
            client.Out.SendCustomTextWindow($"Bestiary ({names.Count}) - {page}/{pages}", lines);
        }
    }
}
