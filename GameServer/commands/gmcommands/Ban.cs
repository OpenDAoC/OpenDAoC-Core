using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&ban",
		ePrivLevel.GM,
		"GMCommands.Ban.Description",
		"GMCommands.Ban.Usage.IP",
		"GMCommands.Ban.Usage.Account",
		"GMCommands.Ban.Usage.Both",
		"#<ClientID> can be used in place of player name.  Use /clientlist to see playing clients."
	)]
	public class BanCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 3)
			{
				DisplaySyntax(client);
				return;
			}

			GameClient gc = null;

			if (args[2].StartsWith("#"))
			{
				try
				{
					int sessionID = Convert.ToInt32(args[2][1..]);
					gc = ClientService.Instance.GetClientBySessionId(sessionID);
				}
				catch
				{
					DisplayMessage(client, "Invalid client ID");
				}
			}
			else
			{
				gc = ClientService.Instance.GetPlayerByExactName(args[2])?.Client;
			}

			var acc = gc != null ? gc.Account : DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsLike(args[2]));
			if (acc == null)
			{
				client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.UnableToFindPlayer"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (client.Account.PrivLevel < acc.PrivLevel)
			{
				DisplayMessage(client, "Your privlevel is not high enough to ban this player.");
				return;
			}

			if (client.Account.Name == acc.Name)
			{
				DisplayMessage(client, "Your can't ban yourself!");
				return;
			}

			try
			{
				int durationDays = 0;
				int reasonLength = Math.Max(0, args.Length - 3);

				// The final numeric argument is the optional duration. Keeping it
				// at the end preserves the existing free-text reason syntax.
				if (args.Length >= 4 && int.TryParse(args[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDurationDays))
				{
					if (parsedDurationDays <= 0)
					{
						DisplayMessage(client, "Ban duration must be a positive number of days. Omit it for a permanent ban.");
						return;
					}

					durationDays = parsedDurationDays;
					reasonLength--;
				}

				DbBans b = new DbBans
				{
					DateBan = DateTime.Now,
					Author = client.Player.Name,
					Ip = acc.LastLoginIP,
					Account = acc.Name,
					DurationDays = durationDays
				};

				if (reasonLength > 0)
					b.Reason = String.Join(" ", args, 3, reasonLength);
				else
					b.Reason = "No Reason.";

				string durationText = durationDays > 0 ? $" for {durationDays} day{(durationDays == 1 ? "" : "s")}" : " permanently";

				switch (args[1].ToLower())
				{
						#region Account
					case "account":
						var acctBans = DOLDB<DbBans>.SelectObjects(DB.Column("Type").IsEqualTo("A").Or(DB.Column("Type").IsEqualTo("B")).And(DB.Column("Account").IsEqualTo(acc.Name)));
						if (HasActiveBan(acctBans))
						{
							client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.AAlreadyBanned"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
							return;
						}

						b.Type = "A";
						client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.ABanned", acc.Name, durationText), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
						break;
						#endregion Account
						#region IP
					case "ip":
						var ipBans = DOLDB<DbBans>.SelectObjects(DB.Column("Type").IsEqualTo("I").Or(DB.Column("Type").IsEqualTo("B")).And(DB.Column("Ip").IsEqualTo(acc.LastLoginIP)));
						if (HasActiveBan(ipBans))
						{
							client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.IAlreadyBanned"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
							return;
						}

						b.Type = "I";
						client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.IBanned", acc.LastLoginIP, durationText), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
						break;
						#endregion IP
						#region Both
					case "both":
						var acctIpBans = DOLDB<DbBans>.SelectObjects(DB.Column("Type").IsEqualTo("B").And(DB.Column("Account").IsEqualTo(acc.Name)).And(DB.Column("Ip").IsEqualTo(acc.LastLoginIP)));
						if (HasActiveBan(acctIpBans))
						{
							client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.BAlreadyBanned"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
							return;
						}

						b.Type = "B";
						client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Ban.BBanned", acc.Name, acc.LastLoginIP, durationText), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
						break;
						#endregion Both
						#region Default
					default:
						{
							DisplaySyntax(client);
							return;
						}
						#endregion Default
				}
				GameServer.Database.AddObject(b);
				DisconnectOnlineAccount(acc.Name, durationDays, client.Player.Name);

				if (log.IsInfoEnabled)
					log.Info($"Ban added [{args[1].ToLower()}]: {acc.Name} ({acc.LastLoginIP}) for {(durationDays > 0 ? $"{durationDays} days" : "permanent")}");
				return;
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("/ban Exception", e);
			}

			// if not returned here, there is an error
			DisplaySyntax(client);
		}

		private static bool HasActiveBan(IEnumerable<DbBans> bans)
		{
			DateTime now = DateTime.Now;
			foreach (DbBans ban in bans)
			{
				if (ban.IsActiveAt(now))
					return true;
			}

			return false;
		}

		private static void DisconnectOnlineAccount(string accountName, int durationDays, string authorName)
		{
			string durationText = durationDays > 0
				? $" for {durationDays} day{(durationDays == 1 ? "" : "s")}"
				: " permanently";
			string message = $"You have been banned{durationText} by {authorName}.";

			List<GameClient> clients = ClientService.Instance.GetClients();
			foreach (GameClient targetClient in clients)
			{
				if (targetClient.Account == null
					|| !targetClient.Account.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase))
					continue;

				targetClient.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				targetClient.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_ChatWindow);
				targetClient.Out.SendPlayerQuit(true);
				targetClient.Disconnect();
			}
		}
	}
}
