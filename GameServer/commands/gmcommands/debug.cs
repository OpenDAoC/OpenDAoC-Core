/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using Blackthorn.GS;
using DOL.Language;
using System.Linq;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&debug",
		ePrivLevel.GM,
		"GMCommands.Debug.Description",
		"GMCommands.Debug.Usage")]
	public class DebugCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (client == null || client.Player == null)
			{
				return;
			}

			if (IsSpammingCommand(client.Player, "Debug"))
			{
				return;
			}

			// extra check to disallow all but server GM's
			if (client.Account.PrivLevel < 2)
				return;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}
			if (args[1].ToLower().Equals("on"))
			{
				client.Player.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true);
				client.Player.IsAllowedToFly = true;
				client.Out.SendDebugMode(true);
				DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Debug.ModeON"));
			}
			else if (args[1].ToLower().Equals("off"))
			{
				client.Player.TempProperties.RemoveProperty(GamePlayer.DEBUG_MODE_PROPERTY);
				client.Out.SendDebugMode(false);
				client.Player.IsAllowedToFly = false;
				DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "GMCommands.Debug.ModeOFF"));
			}
			else
			{
				switch (args[1].ToLower())
				{
					case "questgen":
					{
						if (args.Length < 3)
						{
							DisplayMessage(client, "Usage: /debug questgen <status|clear|remove> [mobname]");
							return;
						}

						string subcommand = args[2].ToLower();
						switch (subcommand)
						{
							case "status":
								int usedMobCount = QuestGen.GetGlobalUsedMobCount();
								DisplayMessage(client, $"Quest generation mob tracking: {usedMobCount} mobs currently tracked as used");
								if (usedMobCount > 0)
								{
									var usedMobs = QuestGen.GetGlobalUsedMobNames();
									DisplayMessage(client, $"Used mobs: {string.Join(", ", usedMobs.Take(10))}");
									if (usedMobs.Count > 10)
									{
										DisplayMessage(client, $"... and {usedMobs.Count - 10} more mobs");
									}
								}
								break;

							case "clear":
								QuestGen.ClearGlobalUsedMobs();
								DisplayMessage(client, "Cleared all globally used mob tracking");
								break;

							case "remove":
								if (args.Length < 4)
								{
									DisplayMessage(client, "Usage: /debug questgen remove <mobname>");
									return;
								}
								string mobName = args[3];
								bool removed = QuestGen.RemoveUsedMobName(mobName);
								if (removed)
								{
									DisplayMessage(client, $"Removed '{mobName}' from global used mob tracking");
								}
								else
								{
									DisplayMessage(client, $"'{mobName}' was not found in global used mob tracking");
								}
								break;

							default:
								DisplayMessage(client, "Usage: /debug questgen <status|clear|remove> [mobname]");
								break;
						}
						break;
					}

					case "achievements":
					{
						string sub = args.Length >= 3 ? args[2].ToLower() : "status";
						switch (sub)
						{
							case "status":
								DisplayMessage(client, AchievementGuardService.Instance.GetDebugInfo());
								break;
							case "reset":
							// Runs the exact same path as the Monday RolloverSchedulerService callback:
							// CommitWeek (in-memory + NPC reset) then async DB rollover for all characters.
							AchievementGuardService.ResetWeeklyRps();
							DisplayMessage(client, "[AchievementGuard] Full weekly reset triggered — DB rollover running in background.");
								break;
							default:
								DisplayMessage(client, "Usage: /debug achievements [status|reset]");
								break;
						}
						break;
					}

					case "ofteleporter":
					{
						if (args.Length < 3)
						{
							DisplayMessage(client, "Usage: /debug ofteleporter <status|start>");
							return;
						}

						if (client.Player.TargetObject is not Scripts.OFCeremonyTeleporter teleporter)
						{
							DisplayMessage(client, "You must target an OFCeremonyTeleporter.");
							return;
						}

						switch (args[2].ToLower())
						{
							case "status":
								DisplayMessage(client, teleporter.GetCeremonyDebugInfo());
								break;
							case "start":
								teleporter.ForceStartCeremonyCycle();
								DisplayMessage(client, "Forced OFTeleporter ceremony cycle start.");
								DisplayMessage(client, teleporter.GetCeremonyDebugInfo());
								break;
							default:
								DisplayMessage(client, "Usage: /debug ofteleporter <status|start>");
								break;
						}
						break;
					}
					default:
						DisplaySyntax(client);
						break;
				}
			}
		}
	}
}
