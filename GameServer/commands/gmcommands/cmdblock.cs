using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[Cmd(
		"&cmdblock",
		ePrivLevel.GM,
		"Command to block specific accounts from using specific commands.",
		"/cmdblock <accountname> <commandname> - block a command for an account",
		"/cmdblock <accountname> <commandname> remove - remove a command block",
		"/cmdblock <accountname> list - list all blocked commands for an account",
		"/cmdblock <accountname> clear - remove all command blocks for an account")]
	public class CmdBlockCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string accountName = args[1];

			// Verify the account exists
			var account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
			if (account == null)
			{
				DisplayMessage(client, $"Account '{accountName}' not found.");
				return;
			}

			// Prevent blocking higher privilege accounts
			if (client.Account.PrivLevel < account.PrivLevel)
			{
				DisplayMessage(client, "Your privilege level is not high enough to block commands for this account.");
				return;
			}

			// Handle list command
			if (args.Length == 3 && args[2].ToLower() == "list")
			{
				var blockedCommands = CommandBlocklist.GetBlockedCommands(accountName);
				if (blockedCommands.Count == 0)
				{
					DisplayMessage(client, $"Account '{accountName}' has no blocked commands.");
				}
				else
				{
					DisplayMessage(client, $"Blocked commands for account '{accountName}':");
					foreach (var cmd in blockedCommands.OrderBy(c => c))
					{
						DisplayMessage(client, $"  - {cmd}");
					}
				}
				return;
			}

			// Handle clear command
			if (args.Length == 3 && args[2].ToLower() == "clear")
			{
				int count = CommandBlocklist.RemoveAllCommandBlocks(accountName);
				if (count > 0)
				{
					DisplayMessage(client, $"Removed all command blocks for account '{accountName}' ({count} commands unblocked).");
					log.Warn($"{client.Player.Name} cleared all command blocks for account '{accountName}' ({count} blocks removed)");
				}
				else
				{
					DisplayMessage(client, $"Account '{accountName}' had no blocked commands.");
				}
				return;
			}

			// Handle add/remove command block
			if (args.Length < 3)
			{
				DisplaySyntax(client);
				return;
			}

			string commandName = args[2].ToLower();

			// Remove leading / or & if present
			if (commandName.StartsWith("/") || commandName.StartsWith("&"))
				commandName = commandName.Substring(1);

			// Check if this is a remove operation
			bool isRemove = args.Length > 3 && args[3].ToLower() == "remove";

			if (isRemove)
			{
				if (CommandBlocklist.RemoveCommandBlock(accountName, commandName))
				{
					DisplayMessage(client, $"Account '{accountName}' can now use command '{commandName}'.");
					log.Warn($"{client.Player.Name} unblocked command '{commandName}' for account '{accountName}'");
				}
				else
				{
					DisplayMessage(client, $"Command '{commandName}' was not blocked for account '{accountName}'.");
				}
			}
			else
			{
				if (CommandBlocklist.AddCommandBlock(accountName, commandName))
				{
					DisplayMessage(client, $"Account '{accountName}' has been blocked from using command '{commandName}'.");

					// Notify the account's online players
					var targetClient = ClientService.Instance.GetClientFromAccountName(accountName);
					if (targetClient != null && targetClient.IsPlaying)
					{
						targetClient.Out.SendMessage($"You have been blocked from using the command '/{commandName}' by staff member {client.Player.Name}.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
					}

					log.Warn($"{client.Player.Name} blocked command '{commandName}' for account '{accountName}'");
				}
				else
				{
					DisplayMessage(client, $"Command '{commandName}' is already blocked for account '{accountName}'.");
				}
			}
		}
	}
}
