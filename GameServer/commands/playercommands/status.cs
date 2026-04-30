namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&status",
		ePrivLevel.Player,
		"Set or clear your rich friend status.",
		"/status <message>",
		"/status clear")]
	public class StatusCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (client?.Player?.Client?.Account == null)
			{
				return;
			}

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string statusValue = string.Join(" ", args, 1, args.Length - 1);
			if (string.Equals(statusValue, "clear", System.StringComparison.OrdinalIgnoreCase))
			{
				string clearError;
				if (AccountFriendService.TrySetStatus(client.Account.Name, string.Empty, out clearError))
				{
					DisplayMessage(client, "Friend status cleared.");
				}
				else
				{
					DisplayMessage(client, clearError);
				}
				return;
			}

			string error;
			if (AccountFriendService.TrySetStatus(client.Account.Name, statusValue, out error))
			{
				DisplayMessage(client, $"Friend status set to: {statusValue}");
				return;
			}

			DisplayMessage(client, error);
		}
	}
}