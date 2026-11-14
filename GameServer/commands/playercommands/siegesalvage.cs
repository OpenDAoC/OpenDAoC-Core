using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&siegesalvage",
		ePrivLevel.Player,
		"Salvage your realm's targeted siege engine or build site for 75% of the supplies put into it",
		"/siegesalvage - salvage your target")]
	public class SiegeSalvageCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "siegesalvage"))
				return;

			GameObject target = client.Player.TargetObject;

			if (target is not ISupplyInvested)
			{
				client.Out.SendMessage("Target a siege engine or siege build site of your realm first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			SiegeRecoveryService.RequestSalvage(client.Player, target);
		}
	}
}
