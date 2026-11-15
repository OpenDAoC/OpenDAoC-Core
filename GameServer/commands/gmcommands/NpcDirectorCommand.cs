using Blackthorn.GS.NpcDirector;
using System.Collections.Generic;

namespace DOL.GS.Commands;

[Cmd(
    "&npcdirector",
    ePrivLevel.GM,
    "Validates and reloads XML NPC Director encounters.",
    "/npcdirector reload",
    "/npcdirector status",
    "/npcdirector spawn <definition-id>",
    "/npcdirector check - teleport to the newest NPC Director NPC you have not visited yet and say what it is for",
    "/npcdirector check reset - forget which NPC Director NPCs you have visited")]
public sealed class NpcDirectorCommandHandler : AbstractCommandHandler, ICommandHandler
{
    private const int MaxReloadMessageLength = 1500;

    public void OnCommand(GameClient client, string[] args)
    {
        if (client == null || !client.IsPlaying)
            return;

        if (args.Length == 2 && args[1].Equals("reload", System.StringComparison.OrdinalIgnoreCase))
        {
            NpcDirectorRegistry.ReloadAndRebind(out string result);
            DirectorObjectRegistry.ReloadAndRespawn(out string objectResult);
            result = $"{result} | {objectResult}";
            foreach (string message in SplitReloadResult(result))
                DisplayMessage(client, message);
            return;
        }

        if (args.Length == 2 && args[1].Equals("status", System.StringComparison.OrdinalIgnoreCase))
        {
            DisplayMessage(client, $"NPC Director has {NpcDirectorRegistry.Count} binding(s) loaded from '{NpcDirectorRegistry.DirectoryPath}'.");
            return;
        }

        if (args.Length >= 2 && args[1].Equals("check", System.StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length == 3 && args[2].Equals("reset", System.StringComparison.OrdinalIgnoreCase))
            {
                NpcDirectorCheck.Reset(client.Player);
                DisplayMessage(client, "NPC Director check list reset; the next /npcdirector check starts from the newest.");
                return;
            }

            foreach (string message in NpcDirectorCheck.Next(client.Player))
                DisplayMessage(client, message);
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

    internal static IEnumerable<string> SplitReloadResult(string result)
    {
        if (string.IsNullOrEmpty(result))
            yield break;

        string[] parts = result.Split(" | ", System.StringSplitOptions.None);
        for (int partIndex = 0; partIndex < parts.Length; partIndex++)
        {
            string part = parts[partIndex];
            for (int offset = 0; offset < part.Length; offset += MaxReloadMessageLength)
                yield return part.Substring(offset, System.Math.Min(MaxReloadMessageLength, part.Length - offset));
        }
    }
}
