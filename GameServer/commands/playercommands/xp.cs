using DOL.GS.PacketHandler;
using DOL.GS.Effects;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&xp",
		ePrivLevel.Player,
		"toggle receiving experience points",
		"/xp <on/off>")]
	public class XPCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static bool GroupHasActiveDownLevel(GamePlayer player)
		{
			if (player?.Group == null)
				return false;

			foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
			{
				if (EffectListService.GetEffectOnTarget(groupMember, eEffect.DownLevel) != null)
					return true;
			}

			return false;
		}

		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			if (IsSpammingCommand(client.Player, "xp"))
				return;

			if (args[1].ToLower().Equals("on"))
			{
				client.Player.GainXP = true;
				client.Out.SendMessage("Your xp flag is ON. You will gain experience points. Use '/xp off' to stop gaining experience points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
			else if (args[1].ToLower().Equals("off"))
			{
				if (GroupHasActiveDownLevel(client.Player))
				{
					client.Player.GainXP = true;
					client.Out.SendMessage("You cannot use '/xp off' while someone in your group is using /downlevel.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					return;
				}

				client.Player.GainXP = false;
				client.Out.SendMessage("Your xp flag is OFF. You will no longer gain experience points. Use '/xp on' to start gaining experience points again.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
		}
	}
}
