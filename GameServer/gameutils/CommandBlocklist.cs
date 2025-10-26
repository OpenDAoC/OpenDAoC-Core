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
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
	/// <summary>
	/// CommandBlocklist manages which accounts are blocked from using specific commands
	/// </summary>
	public class CommandBlocklist
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(CommandBlocklist));

		/// <summary>
		/// In-memory cache of blocklist entries for performance
		/// Key: AccountName, Value: List of blocked command names
		/// </summary>
		private static Dictionary<string, HashSet<string>> _blocklistCache = new Dictionary<string, HashSet<string>>();
		private static bool _cacheInitialized = false;
		private static readonly object _cacheLock = new object();

		protected CommandBlocklist()
		{
		}

		/// <summary>
		/// Initialize the blocklist cache from the database
		/// </summary>
		private static void InitializeCache()
		{
			lock (_cacheLock)
			{
				if (_cacheInitialized)
					return;

				_blocklistCache.Clear();
				var allBlocks = GameServer.Database.SelectAllObjects<DbAccountXCommandBlocklist>();

				foreach (var block in allBlocks)
				{
					if (!_blocklistCache.ContainsKey(block.AccountName))
						_blocklistCache[block.AccountName] = new HashSet<string>();

					_blocklistCache[block.AccountName].Add(block.CommandName.ToLower());
				}

				_cacheInitialized = true;

				if (log.IsInfoEnabled)
					log.Info($"Command blocklist cache initialized with {allBlocks.Count} entries for {_blocklistCache.Count} accounts");
			}
		}

		/// <summary>
		/// Check if an account is blocked from using a specific command
		/// </summary>
		/// <param name="accountName">Account name to check</param>
		/// <param name="commandName">Command name (without leading / or &)</param>
		/// <returns>True if the account is blocked from using this command</returns>
		public static bool IsCommandBlocked(string accountName, string commandName)
		{
			if (string.IsNullOrEmpty(accountName) || string.IsNullOrEmpty(commandName))
				return false;

			if (!_cacheInitialized)
				InitializeCache();

			lock (_cacheLock)
			{
				if (_blocklistCache.ContainsKey(accountName))
				{
					return _blocklistCache[accountName].Contains(commandName.ToLower());
				}
			}

			return false;
		}

		/// <summary>
		/// Check if a GameClient is blocked from using a specific command
		/// </summary>
		/// <param name="client">GameClient to check</param>
		/// <param name="commandName">Command name (without leading / or &)</param>
		/// <returns>True if the client's account is blocked from using this command</returns>
		public static bool IsCommandBlocked(GameClient client, string commandName)
		{
			if (client?.Account == null)
				return false;

			return IsCommandBlocked(client.Account.Name, commandName);
		}

		/// <summary>
		/// Add a command block for an account
		/// </summary>
		/// <param name="accountName">Account name</param>
		/// <param name="commandName">Command name (without leading / or &)</param>
		/// <returns>True if the block was added successfully</returns>
		public static bool AddCommandBlock(string accountName, string commandName)
		{
			if (string.IsNullOrEmpty(accountName) || string.IsNullOrEmpty(commandName))
				return false;

			commandName = commandName.ToLower();

			// Check if block already exists
			var existing = DOLDB<DbAccountXCommandBlocklist>.SelectObject(
				DB.Column("AccountName").IsEqualTo(accountName)
				.And(DB.Column("CommandName").IsEqualTo(commandName))
			);

			if (existing != null)
				return false; // Already exists

			// Create new block entry
			var block = new DbAccountXCommandBlocklist(accountName, commandName);
			GameServer.Database.AddObject(block);

			// Update cache
			if (!_cacheInitialized)
				InitializeCache();

			lock (_cacheLock)
			{
				if (!_blocklistCache.ContainsKey(accountName))
					_blocklistCache[accountName] = new HashSet<string>();

				_blocklistCache[accountName].Add(commandName);
			}

			if (log.IsInfoEnabled)
				log.Info($"Added command block: Account '{accountName}' blocked from command '{commandName}'");

			return true;
		}

		/// <summary>
		/// Remove a command block for an account
		/// </summary>
		/// <param name="accountName">Account name</param>
		/// <param name="commandName">Command name (without leading / or &)</param>
		/// <returns>True if the block was removed successfully</returns>
		public static bool RemoveCommandBlock(string accountName, string commandName)
		{
			if (string.IsNullOrEmpty(accountName) || string.IsNullOrEmpty(commandName))
				return false;

			commandName = commandName.ToLower();

			var block = DOLDB<DbAccountXCommandBlocklist>.SelectObject(
				DB.Column("AccountName").IsEqualTo(accountName)
				.And(DB.Column("CommandName").IsEqualTo(commandName))
			);

			if (block == null)
				return false;

			GameServer.Database.DeleteObject(block);

			// Update cache
			lock (_cacheLock)
			{
				if (_blocklistCache.ContainsKey(accountName))
				{
					_blocklistCache[accountName].Remove(commandName);

					// Clean up empty entries
					if (_blocklistCache[accountName].Count == 0)
						_blocklistCache.Remove(accountName);
				}
			}

			if (log.IsInfoEnabled)
				log.Info($"Removed command block: Account '{accountName}' can now use command '{commandName}'");

			return true;
		}

		/// <summary>
		/// Remove all command blocks for an account
		/// </summary>
		/// <param name="accountName">Account name</param>
		/// <returns>Number of blocks removed</returns>
		public static int RemoveAllCommandBlocks(string accountName)
		{
			if (string.IsNullOrEmpty(accountName))
				return 0;

			var blocks = DOLDB<DbAccountXCommandBlocklist>.SelectObjects(
				DB.Column("AccountName").IsEqualTo(accountName)
			);

			int count = 0;
			foreach (var block in blocks)
			{
				GameServer.Database.DeleteObject(block);
				count++;
			}

			// Update cache
			lock (_cacheLock)
			{
				if (_blocklistCache.ContainsKey(accountName))
					_blocklistCache.Remove(accountName);
			}

			if (log.IsInfoEnabled && count > 0)
				log.Info($"Removed all command blocks for account '{accountName}' ({count} blocks removed)");

			return count;
		}

		/// <summary>
		/// Get all blocked commands for an account
		/// </summary>
		/// <param name="accountName">Account name</param>
		/// <returns>List of blocked command names</returns>
		public static List<string> GetBlockedCommands(string accountName)
		{
			if (string.IsNullOrEmpty(accountName))
				return new List<string>();

			if (!_cacheInitialized)
				InitializeCache();

			lock (_cacheLock)
			{
				if (_blocklistCache.ContainsKey(accountName))
					return _blocklistCache[accountName].ToList();
			}

			return new List<string>();
		}

		/// <summary>
		/// Refresh the cache from the database
		/// </summary>
		public static void RefreshCache()
		{
			lock (_cacheLock)
			{
				_cacheInitialized = false;
				InitializeCache();
			}
		}
	}
}
