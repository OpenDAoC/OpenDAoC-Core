using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using Blackthorn.GS.SpellDirector;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands;

[Cmd("&spelldirector", ePrivLevel.GM, "Reloads and reports XML Spell Director spells.", "/spelldirector reload", "/spelldirector status")]
public sealed class SpellDirectorCommand : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        if (client == null || !client.IsPlaying) return;
        if (args.Length == 2 && args[1].Equals("reload", System.StringComparison.OrdinalIgnoreCase))
        {
            SpellDirectorRegistry.Reload(NpcDirectorRegistry.CollectEmbeddedSpells(NpcDirectorRegistry.Definitions, QuestDirectorRegistry.Definitions), out string message);
            DisplayMessage(client, message);
            return;
        }
        if (args.Length == 2 && args[1].Equals("status", System.StringComparison.OrdinalIgnoreCase))
        {
            DisplayMessage(client, $"Spell Director: {SpellDirectorRegistry.Count} definition(s), path '{SpellDirectorRegistry.DirectoryPath}'.");
            return;
        }
        DisplaySyntax(client);
    }
}
