using Blackthorn.GS.NpcDirector;

namespace DOL.GS.Commands;

[Cmd(
    "&npcdirector",
    ePrivLevel.GM,
    "Validates and reloads XML NPC Director encounters.",
    "/npcdirector reload",
    "/npcdirector status",
    "/npcdirector spawn <definition-id>")]
public sealed class NpcDirectorCommandHandler : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        if (client == null || !client.IsPlaying)
            return;

        if (args.Length == 2 && args[1].Equals("reload", System.StringComparison.OrdinalIgnoreCase))
        {
            NpcDirectorRegistry.ReloadAndRebind(out string result);
            DisplayMessage(client, result);
            return;
        }

        if (args.Length == 2 && args[1].Equals("status", System.StringComparison.OrdinalIgnoreCase))
        {
            DisplayMessage(client, $"NPC Director has {NpcDirectorRegistry.Count} binding(s) loaded from '{NpcDirectorRegistry.DirectoryPath}'.");
            return;
        }

        if (args.Length == 3 && args[1].Equals("spawn", System.StringComparison.OrdinalIgnoreCase))
        {
            if (NpcDirectorRegistry.TrySpawn(args[2], client.Player, out GameNPC npc, out string error))
                DisplayMessage(client, $"Spawned '{npc.Name}' from NPC Director definition '{args[2]}'.");
            else
                DisplayMessage(client, error);
            return;
        }

        DisplaySyntax(client);
    }
}
