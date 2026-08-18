using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&queue",
		ePrivLevel.Admin,
		"Controls the launcher queue and runtime player cap.",
		"/queue status",
		"/queue on",
		"/queue off",
		"/queue max <number>",
		"/queue concurrent <number>",
		"/queue grant <seconds>",
		"/queue stale <seconds>",
		"/queue reconnect <seconds>")]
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
					if (!TryParseInteger(client, args, out int maxPlayers))
						return;

					LauncherQueueService.Instance.SetMaxPlayers(maxPlayers);
					client.Out.SendMessage($"Max players changed to {maxPlayers}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					ShowStatus(client);
					break;

				case "concurrent":
					SetIntegerProperty(client, args, "login_queue_concurrent_logins", "Concurrent login admissions");
					break;

				case "grant":
					SetIntegerProperty(client, args, "login_queue_grant_seconds", "Queue grant seconds");
					break;

				case "stale":
					SetIntegerProperty(client, args, "login_queue_stale_seconds", "Queue stale seconds");
					break;

				case "reconnect":
					SetIntegerProperty(client, args, "login_queue_reconnect_reservation_seconds", "Reconnect reservation seconds");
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
				$"Concurrent login admissions: {FormatConcurrentLogins(ServerProperties.Properties.LOGIN_QUEUE_CONCURRENT_LOGINS)}",
				$"Queue grant seconds: {ServerProperties.Properties.LOGIN_QUEUE_GRANT_SECONDS}",
				$"Queue stale seconds: {ServerProperties.Properties.LOGIN_QUEUE_STALE_SECONDS}",
				$"Reconnect reservation seconds: {ServerProperties.Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS}",
				$"Active players: {status.ActiveClients}",
				$"People in launcher queue: {status.QueuedPlayers}",
				$"People ready to login: {status.ReadyPlayers}",
				$"People currently logging in: {status.LoggingInPlayers}",
				$"Reserved login slots: {status.ReservedPlayerSlots}",
				$"Internal wait-list nodes: {status.WaitListNodes}"
			};

			client.Out.SendCustomTextWindow("Launcher Queue Status", lines);
		}

		private static string FormatMaxPlayers(int maxPlayers)
		{
			return maxPlayers < 0 ? "Unlimited" : maxPlayers.ToString();
		}

		private static string FormatConcurrentLogins(int concurrentLogins)
		{
			if (concurrentLogins < 0)
				return "Disabled";

			return concurrentLogins == 0 ? "0 (blocks all)" : concurrentLogins.ToString();
		}

		private bool TryParseInteger(GameClient client, string[] args, out int value)
		{
			if (args.Length >= 3 && int.TryParse(args[2], out value))
				return true;

			DisplaySyntax(client);
			value = 0;
			return false;
		}

		private void SetIntegerProperty(GameClient client, string[] args, string propertyName, string displayName)
		{
			if (!TryParseInteger(client, args, out int value))
				return;

			if (!LauncherQueueService.Instance.SetIntegerQueueProperty(propertyName, value))
			{
				client.Out.SendMessage($"Failed to change {displayName.ToLowerInvariant()}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			client.Out.SendMessage($"{displayName} changed to {value}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			ShowStatus(client);
		}
	}
}
