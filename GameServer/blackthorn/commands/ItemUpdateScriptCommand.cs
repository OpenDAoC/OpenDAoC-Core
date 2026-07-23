using DOL.GS.GameEvents;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&itemupdatescript",
        ePrivLevel.Admin,
        "Recalculate and persist one item template price using UpdateItemPrices rules.",
        "/itemupdatescript <id_nb>"
    )]
    public class ItemUpdateScriptCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length != 2)
            {
                DisplaySyntax(client);
                return;
            }

            UpdateItemPrices.UpdateSingleItem(args[1], out string message);
            client.Out.SendMessage(message, eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
        }
    }
}
