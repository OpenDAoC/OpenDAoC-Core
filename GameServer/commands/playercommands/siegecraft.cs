namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&siegecraft",
		ePrivLevel.Player,
		"Lists the siege recipes; buy one in the window to build it",
		"/siegecraft")]
	public class SiegecraftCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (client.Player == null || IsSpammingCommand(client.Player, "siegecraft"))
				return;

			SiegecraftWindow.Open(client.Player);
		}
	}
}
