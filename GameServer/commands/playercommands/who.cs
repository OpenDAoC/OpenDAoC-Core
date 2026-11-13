using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using DOL.Database;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&who",
		ePrivLevel.Player,
		"Shows who is online",
		"/who all - list online players",
		"/who <name> - list players with names starting with <name>",
		"/who <guild name> - list players in guilds starting with <guild name>",
		"/who <class name> - list players of class <class>",
		"/who <zone name> - list players in zones starting with <zone name>",
		"/who <level> - list players of level <level>",
		"/who <level> <level> - list players in given level range",
		"/who bg - list players leading a public battlegroup",
		"/who nogroup - list ungrouped players",
		"/who hc - list hardcore players"
	)]
	public class WhoCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public const int MAX_LIST_SIZE = 49;
		public const string MESSAGE_LIST_TRUNCATED = "(Too many matches ({0}).  List truncated.)";
		private const int MAX_RESULT_SIZE = 20;
		private const string MESSAGE_RESULT_TRUNCATED = "Too many results.";
		private const string MESSAGE_NO_MATCHES = "No Matches.";
		protected virtual bool AutobotsOnly => false;

		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "who") && client.Account.PrivLevel == 1)
				return;
			
			int listStart = 1;
			ArrayList filters = null;
			ArrayList clientsList = new ArrayList();
			ArrayList resultMessages = new ArrayList();

			foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
			{
				if (AutobotsOnly
					? otherPlayer is not DOL.GS.Bots.BotPlayer { IsAutonomous: true }
					: otherPlayer is FakePlayer)
					continue;

				bool hidden = otherPlayer.IsAnonymousTo(client.Player);

				if (otherPlayer.Client.Account.PrivLevel > (uint) ePrivLevel.Player && !hidden)
				{
					clientsList.Add(otherPlayer.Client);
					continue;
				}

				if (otherPlayer.Client != client
					&& client.Account.PrivLevel == (uint) ePrivLevel.Player
					&& (hidden || !GameServer.ServerRules.IsSameRealm(otherPlayer, client.Player, true)))
				{
					continue;
				}

				clientsList.Add(otherPlayer.Client);
			}

			// no params
			if (args.Length == 1)
			{
				DisplayOnlineCount(client, clientsList.Count, GameLoop.GameLoopTime);
				string commandName = AutobotsOnly ? "WHOBOT" : "WHO";
				DisplayMessage(client, $"Type /{commandName} HELP for variations on the {commandName} command.");
				return;
			}
			
			// any params passed?
			switch (args[1].ToLower())
			{
				case "all": // display all players, no filter
				{
					filters = null;
					break;
				}
				case "help": // list syntax for the who command
				{
					DisplaySyntax(client);
					return;
				}
				case "staff":
				case "gm":
				case "admin":
				{
					filters = new ArrayList(1);
					filters.Add(new GMFilter());
					break;
				}
				case "en":
				case "cz":
				case "de":
				case "es":
				case "fr":
				case "it":
				{
					filters = new ArrayList(1);
					filters.Add(new LanguageFilter(args[1].ToLower()));
					break;
				}
				case "cg":
				{
					filters = new ArrayList(1);
					filters.Add(new ChatGroupFilter());
					break;
				}
				case "bg":
				{
					filters = new ArrayList(1);
					filters.Add(new BGFilter());
					break;
				}
				case "nogroup":
				{
					filters = new ArrayList();
					filters.Add(new SoloFilter());
					break;
				}
				case "rp":
				{
					filters = new ArrayList(1);
					filters.Add(new RPFilter());
					break;
				}
				case "hc":
				case "hardcore":
				{
					filters = new ArrayList(1);
					filters.Add(new HCFilter());
					break;
				}
				case "frontiers":
				{
					filters = new ArrayList();
					filters.Add(new OldFrontiersFilter(client));
					break;
				}
				case "adv": // Filter for '/advisor' system
				{
					filters = new ArrayList();
					filters.Add(new AdvisorFilter());
					break;
				}
				default:
				{
					filters = new ArrayList();
					AddFilters(filters, args, 1, client);
					break;
				}
			}

			int resultCount = 0;
			HashSet<string> activeLfgCharacterIds = BuildActiveLfgCharacterIds();
			foreach (GameClient clients in clientsList)
			{
				if (clients.Player != null
					&& ApplyFilter(filters, clients.Player))
				{
					resultCount++;
					if (resultMessages.Count < MAX_RESULT_SIZE && resultCount >= listStart)
					{
						resultMessages.Add(resultCount + ") " + FormatLine(clients.Player, client.Account.PrivLevel, client, activeLfgCharacterIds));
					}
				}
			}

			foreach (string str in resultMessages)
			{
				DisplayMessage(client, str);
			}

			DisplayResultCount(client, resultCount, resultMessages.Count, GameLoop.GameLoopTime);

			filters = null;
		}


		private static readonly string[] StandingRankNumerals = { string.Empty, "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };

		private static void AppendStandingRank(StringBuilder result, GamePlayer player)
		{
			if (!RealmStandingService.IsEnabled || player is not BTPlayer { RealmStanding: RealmStandingState standing })
				return;

			int rank = standing.GetRank((int)player.Realm);
			if (rank <= 0 || rank >= StandingRankNumerals.Length)
				return;

			result.Append(" (");
			result.Append(StandingRankNumerals[rank]);
			result.Append(')');
		}

		// make /who line using GamePlayer
		private string FormatLine(GamePlayer player, uint PrivLevel, GameClient source, HashSet<string> activeLfgCharacterIds)
		{

			// /setwho class | trade
			// Sets how the player wishes to be displayed on a /who inquery.
			// Class displays the character's class and level.
			// Trade displays the tradeskill type and level of the character.
			// and it is saved after char logs out


			if (player == null)
			{
				if (log.IsErrorEnabled)
					log.Error("null player in who command");
				return "???";
			}

			StringBuilder result = new StringBuilder(player.Name, 100);
			if (player.GuildName != string.Empty)
			{
				result.Append(" <");
				result.Append(player.GuildName);
				result.Append(">");
			}

			bool targetIsStaff = player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
			if (!targetIsStaff)
			{
				result.Append(" the Level ");
				result.Append(player.Level);
				if (player.ClassNameFlag)
				{
					result.Append(" ");
					result.Append(player.CharacterClass.Name);
				}
				else if (player.CharacterClass != null)
				{
					result.Append(" ");
					AbstractCraftingSkill skill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);
					result.Append(player.CraftTitle.GetValue(source.Player, player));
				}
				else
				{
					if (log.IsErrorEnabled)
						log.Error("no character class spec in who commandhandler for player " + player.Name);
				}

				AppendStandingRank(result: result, player: player);
			}

			bool hideZone = ShouldHideLocation(player, source, GameLoop.GameLoopTime);
			// Read once; the target can zone or log out while the list is being built.
			Zone playerZone = player.CurrentZone;

			if (!targetIsStaff && !hideZone && playerZone != null && GameServer.Instance.Configuration.ServerType != EGameServerType.GST_PvP)
			{
				// If '/who' source is a Player and target is plvl 3, do not return zone description (only return for Admins if Admin is source)
				if (source.Account.PrivLevel == (uint)ePrivLevel.Player && player.Client.Account.PrivLevel == (uint)ePrivLevel.Player || source.Account.PrivLevel == (uint)ePrivLevel.Admin)
				{
					result.Append(" in ");
					result.Append(playerZone.Description);
				}
			}
			else
			{
				if (!targetIsStaff && !hideZone && log.IsErrorEnabled && player.Client.Account.PrivLevel != (uint)ePrivLevel.Admin)
					log.Error("no currentzone in who commandhandler for player " + player.Name);
			}
			ChatGroup mychatgroup = player.TempProperties.GetProperty<ChatGroup>(ChatGroup.CHATGROUP_PROPERTY);
			if (mychatgroup != null && (mychatgroup.Members.Contains(player) || mychatgroup.IsPublic && (bool)mychatgroup.Members[player] == true))
			{
				result.Append(" [CG]");
			}
			BattleGroup mybattlegroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
			if (mybattlegroup != null && (mybattlegroup.Members.Contains(player) || mybattlegroup.IsPublic && (bool)mybattlegroup.Members[player] == true))
			{
				result.Append(" [BG]");
			}
			if (player.IsAnonymous)
			{
				result.Append(" <ANON>");
			}
			if (player is DOL.GS.Bots.BotPlayer { IsAutonomous: true })
			{
				result.Append(" - played ");
				result.Append(GamePlayer.FormatPlayedTime(player.PlayedTime));
			}
			if (player.TempProperties.GetProperty<string>(GamePlayer.AFK_MESSAGE) != null)
			{
				result.Append(" <AFK>");
			}
			if (player.Advisor)
			{
				result.Append(" <ADV>");
			}
			if (player.HCFlag)
			{
				result.Append(" <HC>");
			}
			if (!string.IsNullOrEmpty(player.InternalID) && activeLfgCharacterIds?.Contains(player.InternalID) == true)
			{
				result.Append(" <LFG>");
			}
			if(player.Client.Account.PrivLevel == (uint)ePrivLevel.GM)
			{
				result.Append(" <GM>");
			}
			if(player.Client.Account.PrivLevel == (uint)ePrivLevel.Admin)
			{
				result.Append(" <Admin>");
			}
			if (ServerProperties.Properties.ALLOW_CHANGE_LANGUAGE)
			{
				result.Append(" <" + player.Client.Account.Language + ">");
			}

			return result.ToString();
		}

		internal static bool CanSeeWhoDetails(GameClient source, long currentTime)
		{
			if (source == null)
				return false;

			if (source.Account.PrivLevel != (uint)ePrivLevel.Player)
				return true;

			GamePlayer observer = source.Player;
			return observer != null && observer.EnteredGame
				&& currentTime - observer.EnteredGameTime > 30 * 60 * 1000;
		}

		internal void DisplayOnlineCount(GameClient client, int count, long currentTime)
		{
			if (CanSeeWhoDetails(client, currentTime))
			{
				string noun = AutobotsOnly ? "autobot" : "player";
				DisplayMessage(client, $"{count} {noun}{(count == 1 ? string.Empty : "s")} currently online.");
			}
		}

		internal void DisplayResultCount(GameClient client, int count, int displayed, long currentTime)
		{
			if (count == 0)
				DisplayMessage(client, MESSAGE_NO_MATCHES);
			else if (CanSeeWhoDetails(client, currentTime))
			{
				string noun = AutobotsOnly ? "autobot" : "player";
				string truncated = count > displayed ? $" Showing the first {displayed}." : string.Empty;
				DisplayMessage(client, $"{count} {noun}{(count == 1 ? string.Empty : "s")} matched your search.{truncated}");
			}
			else if (count > MAX_RESULT_SIZE)
				DisplayMessage(client, MESSAGE_RESULT_TRUNCATED);
		}

		internal static bool ShouldHideLocation(GamePlayer player, GameClient source, long currentTime)
		{
			if (source == null || source.Account.PrivLevel != (uint)ePrivLevel.Player || !player.HidesLocationFrom(source.Player))
				return false;

			// The session warmup only lifts automatic RvR redaction, never explicit /anon loc.
			return player.AnonymousMode == eAnonymousMode.Location
				|| !CanSeeWhoDetails(source, currentTime);
		}

		private static HashSet<string> BuildActiveLfgCharacterIds()
		{
			return LiveGroupFinderService.Instance.GetActiveFlaggedCharacterIds();
		}

		private void AddFilters(ArrayList filters, string[] args, int skip, GameClient source)
		{
			for (int i = skip; i < args.Length; i++)
			{
				if (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvP)
					filters.Add(new StringFilter(args[i], source));
				else
				{
					try
					{
						int currentNum = (int) System.Convert.ToUInt32(args[i]);
						int nextNum = -1;
						try
						{
							nextNum = (int) System.Convert.ToUInt32(args[i + 1]);
						}
						catch
						{
						}

						if (nextNum != -1)
						{
							filters.Add(new LevelRangeFilter(currentNum, nextNum));
							i++;
						}
						else
						{
							filters.Add(new LevelFilter(currentNum));
						}
					}
					catch
					{
						filters.Add(new StringFilter(args[i], source));
					}
				}
			}
		}


		private bool ApplyFilter(ArrayList filters, GamePlayer player)
		{
			if (filters == null)
            {
				//[BT]
                // Apply realm timer filter to all general /who queries (no specific filter)
                if (Properties.REALM_SWITCHING_ENABLED && player.CurrentZone?.IsRvR == true && !RealmSwitchingTimer.CanAccessRvR(player))
                {
                    return false; // Exclude players with active timers in RvR zones
                }
                return true;
            }
            foreach (IWhoFilter filter in filters)
			{
				if (!filter.ApplyFilter(player))
					return false;
			}
			return true;
		}


		//Filters

		private class StringFilter : IWhoFilter
		{
			private readonly string m_filterString;
			private readonly GameClient m_source;

			public StringFilter(string str, GameClient source)
			{
				m_filterString = str.ToLower().Trim();
				m_source = source;
			}

			public bool ApplyFilter(GamePlayer player)
			{
				//[BT]
				// Apply realm timer filter for string-based searches
				if (Properties.REALM_SWITCHING_ENABLED && player.CurrentZone?.IsRvR == true && !RealmSwitchingTimer.CanAccessRvR(player))
				{
					return false; // Exclude players with active timers in RvR zones
				}
				if (player.Name.ToLower().Contains(m_filterString))
					return true;
				if (player.GuildName.ToLower().Contains(m_filterString))
					return true;
				if (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvP)
					return false;
				if (player.CharacterClass.Name.ToLower().Contains(m_filterString))
					return true;
				if (!player.ClassNameFlag && player.CharacterClass != null)
				{
					string craftTitle = player.CraftTitle.GetValue(player, player);
					if (!string.IsNullOrEmpty(craftTitle) && craftTitle.ToLower().Contains(m_filterString))
						return true;
				}
				// Matching on zone name would hand back the location the line formatter withholds.
				bool zoneHidden = ShouldHideLocation(player, m_source, GameLoop.GameLoopTime);

				Zone zone = player.CurrentZone;

				if (zone != null && !zoneHidden && zone.Description.IndexOf(m_filterString, StringComparison.OrdinalIgnoreCase) >= 0)
					return true;
				return false;
			}
		}

		private class LevelRangeFilter : IWhoFilter
		{
			private int m_minLevel;
			private int m_maxLevel;

			public LevelRangeFilter(int minLevel, int maxLevel)
			{
				m_minLevel = Math.Min(minLevel, maxLevel);
				m_maxLevel = Math.Max(minLevel, maxLevel);
			}

			public bool ApplyFilter(GamePlayer player)
			{
                //[bt]
                // Apply realm timer filter for level-based searches
                if (Properties.REALM_SWITCHING_ENABLED && player.CurrentZone?.IsRvR == true && !RealmSwitchingTimer.CanAccessRvR(player))
                {
                    return false; // Exclude players with active timers in RvR zones
                }
                if (player.Level >= m_minLevel && player.Level <= m_maxLevel)
					return true;
				return false;
			}
		}

		private class LevelFilter : IWhoFilter
		{
			private int m_level;

			public LevelFilter(int level)
			{
				m_level = level;
			}

			public bool ApplyFilter(GamePlayer player)
			{
                //[bt]
                // Apply realm timer filter for specific level searches
                if (Properties.REALM_SWITCHING_ENABLED && player.CurrentZone?.IsRvR == true && !RealmSwitchingTimer.CanAccessRvR(player))
                {
                    return false; // Exclude players with active timers in RvR zones
                }

                return player.Level == m_level;
			}
		}

		private class GMFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				if(!player.IsAnonymous && player.Client.Account.PrivLevel > (uint)ePrivLevel.Player)
					return true;
				return false;
			}
		}

		private class LanguageFilter : IWhoFilter
		{
			private string m_str;
			public bool ApplyFilter(GamePlayer player)
			{
				if (!player.IsAnonymous && player.Client.Account.Language.ToLower() == m_str)
					return true;
				return false;
			}
			
			public LanguageFilter(string language)
			{
				m_str = language;
			}
		}

		private class ChatGroupFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				ChatGroup cg = player.TempProperties.GetProperty<ChatGroup>(ChatGroup.CHATGROUP_PROPERTY);
				//no chatgroup found
				if (cg == null)
					return false;

				//always show your own cg
				//TODO

				//player is a cg leader, and the cg is public
				if ((bool)cg.Members[player] == true && cg.IsPublic)
					return true;

				return false;
			}
		}

		private class OldFrontiersFilter : IWhoFilter
		{
			private readonly GameClient m_source;

			public OldFrontiersFilter(GameClient source)
			{
				m_source = source;
			}

			public bool ApplyFilter(GamePlayer player)
			{
				Zone zone = player.CurrentZone;

				if (zone == null)
					return false;

				// Listing someone here reveals they are in the frontiers, which is the
				// location a hidden player is withholding.
				if (ShouldHideLocation(player, m_source, GameLoop.GameLoopTime))
					return false;

				if (player.Client.Account.PrivLevel == (uint)ePrivLevel.Admin && zone.IsRvR)
					return false;
				if (player.Client.Account.PrivLevel < (uint)ePrivLevel.Admin && zone.IsRvR && player.CurrentRegion.ID is 1 or 100 or 200)
                {
                    // Only show players in RvR who can actually access RvR (no active realm timer)
                    if (Properties.REALM_SWITCHING_ENABLED && !RealmSwitchingTimer.CanAccessRvR(player))
                    {
                        return false; // Exclude players with active timers
                    }
                    return true;
                }
                return false;
			}
		}

		private class RPFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				return player.RPFlag;
			}
		}

		private class AdvisorFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				return player.Advisor;
			}
		}

		private class HCFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				return player.HCFlag;
			}
		}

		private class SoloFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				if (player.Group == null)
				{
					return true;
				}
				//[BT]
                // Apply realm timer filter for solo player searches
                if (Properties.REALM_SWITCHING_ENABLED && player.CurrentZone?.IsRvR == true && !RealmSwitchingTimer.CanAccessRvR(player))
                {
                    return false; // Exclude players with active timers in RvR zones
                }
                return false;
			}
		}

		private class BGFilter : IWhoFilter
		{
			public bool ApplyFilter(GamePlayer player)
			{
				BattleGroup bg = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
				//no battlegroup found
				if (bg == null)
					return false;

				//always show your own bg
				//TODO

				//player is a bg leader, and the bg is public
				if (bg.Leader == player && bg.IsPublic)
					return true;
				
				return false;
			}
		}

		private interface IWhoFilter
		{
			bool ApplyFilter(GamePlayer player);
		}
	}
}
