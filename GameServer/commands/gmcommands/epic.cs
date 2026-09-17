using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands;

[Cmd(
    "&epic",
    ePrivLevel.GM,
    "Epic quest navigation commands.",
    "/epic jump - jump to the next actionable epic quest objective",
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

        if (args.Length != 2 || !args[1].Equals("jump", System.StringComparison.OrdinalIgnoreCase))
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

        if (!QuestDirectorNavigationService.TryResolveNextTarget(
                player,
                out QuestDirectorNavigationTarget target,
                out string message))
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
