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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
		private static Dictionary<string, HashSet<string>> _blocklistCache;
		private static readonly Lock _cacheLock = new();

		protected CommandBlocklist()
		{
		}

		/// <summary>
		/// Initialize the blocklist cache from the database
		/// </summary>
		private static Dictionary<string, HashSet<string>> GetCacheSnapshot()
		{
			var cache = Volatile.Read(ref _blocklistCache);

			if (cache != null)
				return cache;

			lock (_cacheLock)
				return GetCacheSnapshotUnderLock();
		}

		private static Dictionary<string, HashSet<string>> GetCacheSnapshotUnderLock()
		{
			var cache = Volatile.Read(ref _blocklistCache);

			if (cache != null)
				return cache;

			var allBlocks = GameServer.Database.SelectAllObjects<DbAccountXCommandBlocklist>();
			cache = BuildCacheSnapshot(allBlocks);
			Volatile.Write(ref _blocklistCache, cache);

			if (log.IsInfoEnabled)
				log.Info($"Command blocklist cache initialized with {allBlocks.Count} entries for {cache.Count} accounts");

			return cache;
		}

		private static Dictionary<string, HashSet<string>> BuildCacheSnapshot(IEnumerable<DbAccountXCommandBlocklist> blocks)
		{
			var cache = new Dictionary<string, HashSet<string>>();

			foreach (var block in blocks)
			{
				if (!cache.TryGetValue(block.AccountName, out var commands))
				{
					commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					cache[block.AccountName] = commands;
				}

				commands.Add(NormalizeCommandName(block.CommandName));
			}

			return cache;
		}

		private static string NormalizeCommandName(string commandName)
		{
			return commandName.ToLowerInvariant();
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

			var cache = GetCacheSnapshot();

			return cache.TryGetValue(accountName, out var blockedCommands) &&
			       blockedCommands.Contains(NormalizeCommandName(commandName));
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

			commandName = NormalizeCommandName(commandName);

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

			lock (_cacheLock)
			{
				var cache = GetCacheSnapshotUnderLock();
				var updatedCache = new Dictionary<string, HashSet<string>>(cache);

				if (!updatedCache.TryGetValue(accountName, out var commands))
					commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				else
					commands = new HashSet<string>(commands, StringComparer.OrdinalIgnoreCase);

				commands.Add(commandName);
				updatedCache[accountName] = commands;
				Volatile.Write(ref _blocklistCache, updatedCache);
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

			commandName = NormalizeCommandName(commandName);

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
				var cache = Volatile.Read(ref _blocklistCache);

				if (cache != null && cache.TryGetValue(accountName, out var commands))
				{
					var updatedCache = new Dictionary<string, HashSet<string>>(cache);
					var updatedCommands = new HashSet<string>(commands, StringComparer.OrdinalIgnoreCase);
					updatedCommands.Remove(commandName);

					// Clean up empty entries
					if (updatedCommands.Count == 0)
						updatedCache.Remove(accountName);
					else
						updatedCache[accountName] = updatedCommands;

					Volatile.Write(ref _blocklistCache, updatedCache);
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
				var cache = Volatile.Read(ref _blocklistCache);

				if (cache != null && cache.ContainsKey(accountName))
				{
					var updatedCache = new Dictionary<string, HashSet<string>>(cache);
					updatedCache.Remove(accountName);
					Volatile.Write(ref _blocklistCache, updatedCache);
				}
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

			var cache = GetCacheSnapshot();

			return cache.TryGetValue(accountName, out var blockedCommands)
				? blockedCommands.ToList()
				: new List<string>();
		}

		/// <summary>
		/// Refresh the cache from the database
		/// </summary>
		public static void RefreshCache()
		{
			lock (_cacheLock)
			{
				var allBlocks = GameServer.Database.SelectAllObjects<DbAccountXCommandBlocklist>();
				var cache = BuildCacheSnapshot(allBlocks);
				Volatile.Write(ref _blocklistCache, cache);

				if (log.IsInfoEnabled)
					log.Info($"Command blocklist cache refreshed with {allBlocks.Count} entries for {cache.Count} accounts");
			}
		}
	}
}
