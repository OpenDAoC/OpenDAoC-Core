using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands;

[Cmd(
    "&epic",
    ePrivLevel.GM,
    "Epic quest navigation commands.",
    "/epic jump [quest ID] - jump to an epic objective; choose an ID when several are active",
    "/epic list - list active epic quest IDs",
    "/epic progress - advance the current epic quest step")]
public sealed class EpicCommandHandler : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        if (client?.Player is not BTPlayer player)
            return;

        if (args.Length == 2 && args[1].Equals("progress", System.StringComparison.OrdinalIgnoreCase))
        {
            QuestDirectorNpcBehaviorService.TryProgressCurrentEpic(player, out string progressMessage);
            player.Out.SendMessage(progressMessage, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            return;
        }

        if (args.Length == 2 && args[1].Equals("list", System.StringComparison.OrdinalIgnoreCase))
        {
            var runtimes = QuestDirectorNpcBehaviorService.GetRuntimes(player);
            bool found = false;
            for (int i = 0; i < runtimes.Count; i++)
            {
                var runtime = runtimes[i];
                if (runtime?.BoundDefinition == null || !QuestDirectorNavigationService.IsEpicQuest(runtime.BoundDefinition) ||
                    runtime.Status is not (QuestDirectorRuntimeStatus.Active or QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending)) continue;
                found = true;
                player.Out.SendMessage($"{runtime.BoundDefinition.Id}: {runtime.BoundDefinition.Name}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }
            if (!found) player.Out.SendMessage("You have no active epic quests.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            return;
        }

        if (args.Length is < 2 or > 3 || !args[1].Equals("jump", System.StringComparison.OrdinalIgnoreCase))
        {
            DisplaySyntax(client);
            return;
        }

        if (player.CurrentRegion == null)
        {
            player.Out.SendMessage(
                "You must be in the world before epic navigation can place you.",
                eChatType.CT_Advise,
                eChatLoc.CL_SystemWindow);
            return;
        }

        bool resolved = args.Length == 3
            ? QuestDirectorNavigationService.TryResolveActiveTarget(player, args[2], out QuestDirectorNavigationTarget target, out string message)
            : QuestDirectorNavigationService.TryResolveNextTarget(player, out target, out message);
        if (!resolved)
        {
            player.Out.SendMessage(
                message ?? "No epic travel target is available.",
                eChatType.CT_Advise,
                eChatLoc.CL_SystemWindow);
            return;
        }

        player.MoveTo(target.RegionId, target.X, target.Y, target.Z, target.Heading);
        player.Out.SendMessage(
            $"{target.QuestName}: {target.Action} — {target.Destination}.",
            eChatType.CT_Advise,
            eChatLoc.CL_SystemWindow);
    }
}
