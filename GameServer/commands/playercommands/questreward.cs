using Blackthorn.GS.QuestDirector;

namespace DOL.GS.Commands;

[Cmd("&questreward", ePrivLevel.Player, "Choose a pending Quest Director reward.", "/questreward <quest id> <item id>")]
public sealed class QuestRewardCommandHandler : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        if (client?.Player == null || IsSpammingCommand(client.Player, "questreward")) return;
        if (args.Length != 3)
        {
            DisplaySyntax(client);
            return;
        }
        QuestDirectorNpcBehaviorService.ChooseReward(client.Player, args[1], args[2], out string message);
        DisplayMessage(client, message);
    }
}
