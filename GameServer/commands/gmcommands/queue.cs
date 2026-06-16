using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&queue",
		ePrivLevel.Admin,
		"Controls the launcher queue and runtime player cap.",
		"/queue status",
		"/queue on",
		"/queue off",
		"/queue max <number>")]
	public class QueueCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (client == null || client.Player == null)
			{
				return;
			}

			if (args.Length < 2 || args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
			{
				ShowStatus(client);
				return;
			}

			switch (args[1].ToLowerInvariant())
			{
				case "on":
					LauncherQueueService.Instance.SetQueueEnabled(true);
					client.Out.SendMessage("Launcher queue enabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					ShowStatus(client);
					break;

				case "off":
					LauncherQueueService.Instance.SetQueueEnabled(false);
					client.Out.SendMessage("Launcher queue disabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					ShowStatus(client);
					break;

				case "max":
					if (args.Length < 3 || !int.TryParse(args[2], out int maxPlayers))
					{
						DisplaySyntax(client);
						return;
					}

					LauncherQueueService.Instance.SetMaxPlayers(maxPlayers);
					client.Out.SendMessage($"Max players changed to {maxPlayers}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					ShowStatus(client);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		private static void ShowStatus(GameClient client)
		{
			QueueAdminStatus status = LauncherQueueService.Instance.GetAdminStatus();
			List<string> lines = new()
			{
				$"Queue enabled: {status.QueueEnabled}",
				$"Max players: {FormatMaxPlayers(status.MaxPlayers)}",
				$"Active players: {status.ActiveClients}",
				$"Queued players: {status.QueuedPlayers}",
				$"Ready to enter: {status.ReadyPlayers}",
				$"Total queue entries: {status.TotalEntries}"
			};

			client.Out.SendCustomTextWindow("Launcher Queue Status", lines);
		}

		private static string FormatMaxPlayers(int maxPlayers)
		{
			return maxPlayers < 0 ? "Unlimited" : maxPlayers.ToString();
		}
	}
}
