using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Turns a quest's configured giver into an in-world accept/decline entry point.</summary>
public static class QuestDirectorOfferService
{
    public static bool TryOffer(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null) return false;
        IReadOnlyList<QuestDirectorDefinition> offers = Available(player, npc);
        if (offers.Count == 0) return false;
        ShowOffer(player, npc, offers, 0);
        return true;
    }

    private static void ShowOffer(GamePlayer player, GameNPC npc, IReadOnlyList<QuestDirectorDefinition> offers, int index)
    {
        if (index < 0 || index >= offers.Count) return;
        QuestDirectorDefinition offer = offers[index];

        string questId = offer.Id;
        int version = offer.Version;
        string firstInstruction = offer.Steps.Count > 0 ? offer.Steps[0].Description : string.Empty;
        string position = offers.Count > 1 ? $"Quest {index + 1} of {offers.Count}\n\n" : string.Empty;
        string prompt = $"{position}{offer.Name}\n\n{offer.Summary}";
        if (!string.IsNullOrWhiteSpace(firstInstruction)) prompt += $"\n\nFirst step: {firstInstruction}";
        prompt += "\n\nDo you accept this quest?";
        player.Out.SendCustomDialog(prompt, (respondingPlayer, response) =>
        {
            if (response != 0x01)
            {
                if (QuestDirectorRegistry.TryGet(questId, out QuestDirectorDefinition declined) && declined.Version == version)
                    QuestDirectorActionExecutor.Execute(respondingPlayer, null, declined.OnDecline, false);
                if (index + 1 < offers.Count) ShowOffer(respondingPlayer, npc, offers, index + 1);
                return;
            }
            if (!npc.IsWithinRadius(respondingPlayer, WorldMgr.INTERACT_DISTANCE))
            {
                respondingPlayer.Out.SendMessage("You are too far away from the quest giver.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if (!QuestDirectorRegistry.TryGet(questId, out QuestDirectorDefinition current) || current.Version != version)
            {
                respondingPlayer.Out.SendMessage("That quest changed while its offer was open. Speak to the giver again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if (!QuestDirectorRegistry.CanStart(questId, respondingPlayer, out string error))
            {
                respondingPlayer.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            QuestDirectorRuntimeState runtime = QuestDirectorRegistry.CreateRuntime(questId, respondingPlayer);
            respondingPlayer.Out.SendMessage(
                $"Quest accepted: {current.Name} — {runtime.CurrentStep?.Description ?? runtime.CurrentStepId}",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        });
    }

    private static IReadOnlyList<QuestDirectorDefinition> Available(GamePlayer player, GameNPC npc)
    {
        IReadOnlyList<QuestDirectorDefinition> npcOffers = QuestDirectorRegistry.GetByGiver(npc.InternalID);
        IReadOnlyList<QuestDirectorDefinition> directorOffers = npc.Brain is NpcDirectorBrain director
            ? QuestDirectorRegistry.GetByGiver(director.DefinitionId) : Array.Empty<QuestDirectorDefinition>();
        if (npcOffers.Count == 0 && directorOffers.Count == 0) return Array.Empty<QuestDirectorDefinition>();
        List<QuestDirectorDefinition> result = new();
        HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
        AddAvailable(player, npcOffers, result, added);
        AddAvailable(player, directorOffers, result, added);
        result.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void AddAvailable(GamePlayer player, IReadOnlyList<QuestDirectorDefinition> definitions, List<QuestDirectorDefinition> result, HashSet<string> added)
    {
        for (int i = 0; i < definitions.Count; i++)
            if (added.Add(definitions[i].Id) && QuestDirectorRegistry.CanStart(definitions[i].Id, player, out _))
                result.Add(definitions[i]);
    }
}
