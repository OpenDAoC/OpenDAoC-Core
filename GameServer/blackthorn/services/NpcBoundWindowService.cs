using System;
using System.Collections.Generic;
using BlackthornLauncher;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	/// <summary>
	/// Opens a BTUI window on behalf of an NPC and closes it again when the
	/// player walks too far from that NPC, the NPC goes away, or the player
	/// changes region. The launcher is told to close the window by name.
	/// </summary>
	public static class NpcBoundWindowService
	{
		/// <summary>World units between player and NPC beyond which the window closes.</summary>
		public const int DefaultCloseDistance = 200;

		private const int CheckIntervalMs = 500;

		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly object _lock = new();
		private static readonly Dictionary<GamePlayer, Dictionary<string, Session>> _sessions = new();

		static NpcBoundWindowService()
		{
			GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerLeaving);
			GameEventMgr.AddHandler(GamePlayerEvent.RegionChanged, OnPlayerLeaving);
		}

		private sealed class Session
		{
			public GamePlayer Player;
			public GameNPC Npc;
			public string WindowName;
			public int CloseDistance;
			public ECSGameTimer Timer;
		}

		/// <summary>
		/// Opens <paramref name="windowName"/> for the player and keeps it tied to
		/// <paramref name="npc"/>. Opening the same window again from another NPC
		/// moves the tie to that NPC.
		/// </summary>
		public static bool Open(GamePlayer player, GameNPC npc, string windowName, int closeDistance = DefaultCloseDistance, object extraData = null)
		{
			if (player == null || npc == null || string.IsNullOrWhiteSpace(windowName))
				return false;

			string token = BlackthornWebSocket.GetPlayerToken(player);
			if (string.IsNullOrEmpty(token))
			{
				player.Out.SendMessage("Please reconnect to the server using the launcher.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
				return false;
			}

			Track(player, npc, windowName, closeDistance);
			BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow { WindowName = windowName }, extraData);
			return true;
		}

		/// <summary>Closes one tied window now, if the player has it open through an NPC.</summary>
		public static void Close(GamePlayer player, string windowName)
		{
			Session session = Remove(player, windowName);
			if (session != null)
				SendClose(session);
		}

		/// <summary>True when the player currently has this window tied to an NPC.</summary>
		public static bool IsTracked(GamePlayer player, string windowName)
		{
			lock (_lock)
				return player != null
					&& _sessions.TryGetValue(player, out Dictionary<string, Session> windows)
					&& windows.ContainsKey(windowName);
		}

		/// <summary>
		/// Whether a player standing at the given distance, in the same region as a
		/// live NPC, is still close enough to keep the window open.
		/// </summary>
		public static bool IsInRange(GamePlayer player, GameNPC npc, int closeDistance)
		{
			return player != null
				&& npc != null
				&& player.ObjectState == GameObject.eObjectState.Active
				&& npc.ObjectState == GameObject.eObjectState.Active
				&& player.CurrentRegionID == npc.CurrentRegionID
				&& player.IsWithinRadius(npc, closeDistance);
		}

		private static void Track(GamePlayer player, GameNPC npc, string windowName, int closeDistance)
		{
			Session session = new()
			{
				Player = player,
				Npc = npc,
				WindowName = windowName,
				CloseDistance = closeDistance > 0 ? closeDistance : DefaultCloseDistance,
			};

			Session replaced;
			lock (_lock)
			{
				if (!_sessions.TryGetValue(player, out Dictionary<string, Session> windows))
					_sessions[player] = windows = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);

				windows.TryGetValue(windowName, out replaced);
				windows[windowName] = session;
			}

			replaced?.Timer?.Stop();
			session.Timer = new ECSGameTimer(player, _ => Check(session), CheckIntervalMs);
		}

		private static int Check(Session session)
		{
			// A newer open for the same window replaced this one.
			lock (_lock)
			{
				if (!_sessions.TryGetValue(session.Player, out Dictionary<string, Session> windows)
					|| !windows.TryGetValue(session.WindowName, out Session current)
					|| current != session)
					return 0;
			}

			if (IsInRange(session.Player, session.Npc, session.CloseDistance))
				return CheckIntervalMs;

			if (Remove(session.Player, session.WindowName, session) != null)
				SendClose(session);

			return 0;
		}

		private static Session Remove(GamePlayer player, string windowName, Session expected = null)
		{
			if (player == null || string.IsNullOrWhiteSpace(windowName))
				return null;

			Session removed = null;
			lock (_lock)
			{
				if (_sessions.TryGetValue(player, out Dictionary<string, Session> windows)
					&& windows.TryGetValue(windowName, out Session current)
					&& (expected == null || current == expected))
				{
					removed = current;
					windows.Remove(windowName);
					if (windows.Count == 0)
						_sessions.Remove(player);
				}
			}

			removed?.Timer?.Stop();
			return removed;
		}

		private static void SendClose(Session session)
		{
			try
			{
				string token = BlackthornWebSocket.GetPlayerToken(session.Player);
				BlackthornWebSocket.PushCloseWindow(token, session.WindowName);

				if (session.Player.ObjectState == GameObject.eObjectState.Active)
				{
					string npcName = session.Npc?.Name ?? "the NPC";
					session.Player.Out.SendMessage($"You move away from {npcName} and the window closes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
			catch (Exception ex)
			{
				log.Error($"Failed to close window '{session.WindowName}' for '{session.Player?.Name}'", ex);
			}
		}

		private static void OnPlayerLeaving(DOLEvent e, object sender, EventArgs args)
		{
			if (sender is not GamePlayer player)
				return;

			List<Session> sessions = new();
			lock (_lock)
			{
				if (_sessions.TryGetValue(player, out Dictionary<string, Session> windows))
				{
					sessions.AddRange(windows.Values);
					_sessions.Remove(player);
				}
			}

			foreach (Session session in sessions)
			{
				session.Timer?.Stop();
				// A region change leaves the player connected, so their launcher
				// still has the window up. A quit has no launcher left to tell.
				if (e == GamePlayerEvent.RegionChanged)
					SendClose(session);
			}
		}
	}
}
