using System;
using System.Collections.Generic;
using Blackthorn.GS.QuestDirector;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands;

[Cmd("&directorquest", ePrivLevel.Player, "Show or abandon your active Quest Director quests.", "/directorquest", "/directorquest <quest id>", "/directorquest abandon <quest id>")]
public sealed class DirectorQuestCommandHandler : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        GamePlayer player = client?.Player;
        if (player == null || IsSpammingCommand(player, "directorquest")) return;
        if (args.Length == 1)
        {
            IReadOnlyList<QuestDirectorRuntimeState> runtimes = QuestDirectorNpcBehaviorService.GetRuntimes(player);
            List<string> active = new();
            for (int i = 0; i < runtimes.Count; i++)
                if (runtimes[i].Status is QuestDirectorRuntimeStatus.Active or QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending)
                    active.Add($"{runtimes[i].QuestId} — {runtimes[i].BoundDefinition.Name}");
            player.Out.SendMessage(
                active.Count == 0 ? "You have no active Quest Director quests." : "Active Quest Director quests:\n" + string.Join("\n", active) + "\nUse /directorquest <quest id> for details.",
                eChatType.CT_System,
                eChatLoc.CL_PopupWindow);
            return;
        }
        if (args.Length == 2)
        {
            if (!QuestDirectorNpcBehaviorService.TryGetRuntime(player, args[1], out QuestDirectorRuntimeState runtime))
            {
                DisplayMessage(client, $"Quest '{args[1]}' is not active.");
                return;
            }
            player.Out.SendMessage(runtime.GetPlayerStatusText(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            return;
        }
        if (args.Length == 3 && args[1].Equals("abandon", StringComparison.OrdinalIgnoreCase))
        {
            string questId = args[2];
            if (!QuestDirectorNpcBehaviorService.TryGetRuntime(player, questId, out QuestDirectorRuntimeState runtime) || runtime.Status != QuestDirectorRuntimeStatus.Active)
            {
                DisplayMessage(client, $"Quest '{questId}' is not active.");
                return;
            }
            player.Out.SendCustomDialog($"Abandon {runtime.BoundDefinition.Name}? Your current progress will be lost.", (respondingPlayer, response) =>
            {
                if (response != 0x01) return;
                QuestDirectorNpcBehaviorService.Abandon(respondingPlayer, questId, out string message);
                respondingPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            });
            return;
        }
        DisplaySyntax(client);
    }
}
