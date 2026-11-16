using System;
using BlackthornLauncher;
using DOL.Database;

namespace DOL.GS
{
	/// <summary>
	/// Character select pages: each realm has <see cref="Count"/> pages of 10 slots
	/// (page 2 is account slots +10). The page is per account, kept in the
	/// "CharacterPage" custom param and loaded into <see cref="GameClient.CharacterPage"/>.
	///
	/// The launcher's character select patch switches page from the screen itself:
	/// its character overview request (1.124+) carries <see cref="RequestMarker"/>
	/// and the page after the realm byte, and the overview tells it the page shown
	/// in the header's third int (<see cref="OverviewWord"/>), which the client
	/// reads but never uses.
	/// </summary>
	public static class CharacterPages
	{
		public const int Count = 2;
		public const byte RequestMarker = 0x50; // 'P'
		private const uint OverviewMarker = 0x50470000; // "PG"

		public static bool IsValid(int page) => page >= 1 && page <= Count;

		/// <summary>The overview header word: marker, page count, current page.</summary>
		public static uint OverviewWord(GameClient client)
		{
			return OverviewMarker | ((uint)Count << 8) | (uint)Math.Clamp(client.CharacterPage, 1, Count);
		}

		/// <summary>
		/// Switches the client's page and saves it at once (deferring to disconnect
		/// could lose it if the player reconnects first). Call on the game loop.
		/// </summary>
		public static void Set(GameClient client, int page)
		{
			if (!IsValid(page) || client.Account == null)
				return;

			client.CharacterPage = page;

			// DbAccountXCustomParam is loaded with the account (AutoLoad); update the
			// loaded row, or add one and extend the loaded array so the disconnect
			// save does not insert it a second time.
			var existing = Array.Find(client.Account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
			if (existing != null)
			{
				existing.Value = page.ToString();
				GameServer.Database.SaveObject(existing);
			}
			else
			{
				var newParam = new DbAccountXCustomParam(client.Account.Name, "CharacterPage", page.ToString());
				GameServer.Database.AddObject(newParam);
				var current = client.Account.CustomParams ?? [];
				var extended = new DbAccountXCustomParam[current.Length + 1];
				Array.Copy(current, extended, current.Length);
				extended[current.Length] = newParam;
				client.Account.CustomParams = extended;
			}

			BlackthornWebSocket.PushAccountHomeUpdate(client.Account.Name);
		}
	}
}
