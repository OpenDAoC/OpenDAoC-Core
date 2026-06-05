using System;
using Blackthorn.GS.Tasks;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class TriggerResultHandler_GrantBtTaskTutorialContract : TriggerResultHandler
    {
        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (player == null)
            {
                return;
            }

            MobTypeTaskHandler.GrantTutorialContract(player);
            player.Out.SendMessage("Training Task assigned: slay 3 eligible creatures that grant task credit.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }
}
