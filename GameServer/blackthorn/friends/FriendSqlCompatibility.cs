using System;
using System.Data;
using System.Threading;

namespace DOL.GS
{
	/// <summary>
	/// Resolves the character sets and collations used by the account/friend
	/// tables once per server process. The tables were introduced at different
	/// times and may not share the same database default.
	/// </summary>
	internal sealed class FriendSqlCharsetInfo
	{
		public string AccountName { get; set; }
		public string AccountNameCollation { get; set; }
		public string CoreCharacterAccountName { get; set; }
		public string CoreCharacterAccountNameCollation { get; set; }
		public string FriendOwnerAccountName { get; set; }
		public string FriendOwnerAccountNameCollation { get; set; }
		public string FriendAccountName { get; set; }
		public string FriendAccountNameCollation { get; set; }
		public string FriendRequestFromAccountName { get; set; }
		public string FriendRequestFromAccountNameCollation { get; set; }
		public string FriendRequestToAccountName { get; set; }
		public string FriendRequestToAccountNameCollation { get; set; }
		public string SocialProfileAccountName { get; set; }
		public string SocialProfileAccountNameCollation { get; set; }
		public string SocialDismissalAccountName { get; set; }
		public string SocialDismissalAccountNameCollation { get; set; }
		public string SocialDismissedAccountName { get; set; }
		public string SocialDismissedAccountNameCollation { get; set; }

		public string ConvertExpression(string expression, string characterSet, string collation = null)
		{
			if (string.IsNullOrWhiteSpace(characterSet))
			{
				return expression;
			}

			string converted = $"CONVERT({expression} USING {characterSet})";
			return string.IsNullOrWhiteSpace(collation) ? converted : $"{converted} COLLATE {collation}";
		}
	}

	internal static class FriendSqlCompatibility
	{
		private static readonly object SyncRoot = new object();
		private static FriendSqlCharsetInfo _cached;

		public static FriendSqlCharsetInfo Get()
		{
			FriendSqlCharsetInfo cached = Volatile.Read(ref _cached);
			if (cached != null)
			{
				return cached;
			}

			lock (SyncRoot)
			{
				cached = _cached;
				if (cached != null)
				{
					return cached;
				}

				FriendSqlCharsetInfo detected = new FriendSqlCharsetInfo();
				try
				{
					GameServer.Database.ExecuteReader(@"
SELECT TABLE_NAME, COLUMN_NAME, CHARACTER_SET_NAME, COLLATION_NAME
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE()
	AND (
		(TABLE_NAME = 'Account' AND COLUMN_NAME = 'Name')
		OR (TABLE_NAME = 'DOLCharacters' AND COLUMN_NAME = 'AccountName')
		OR (TABLE_NAME = 'friend' AND COLUMN_NAME = 'AccountName')
		OR (TABLE_NAME = 'friend' AND COLUMN_NAME = 'FriendAccountName')
		OR (TABLE_NAME = 'friend_request' AND COLUMN_NAME = 'FromAccountName')
		OR (TABLE_NAME = 'friend_request' AND COLUMN_NAME = 'ToAccountName')
		OR (TABLE_NAME = 'account_social_profile' AND COLUMN_NAME = 'AccountName')
		OR (TABLE_NAME = 'account_social_recommendation_dismissal' AND COLUMN_NAME = 'AccountName')
		OR (TABLE_NAME = 'account_social_recommendation_dismissal' AND COLUMN_NAME = 'DismissedAccountName')
	);", null, reader => ReadCharsetRows(reader, detected));
				}
				catch
				{
					// Charset conversion is an index optimization, not a correctness
					// requirement. If metadata is unavailable, leave conversions off.
				}

				Volatile.Write(ref _cached, detected);
				return detected;
			}
		}

		private static void ReadCharsetRows(IDataReader reader, FriendSqlCharsetInfo detected)
		{
			while (reader.Read())
			{
				string tableName = ReadString(reader, "TABLE_NAME");
				string columnName = ReadString(reader, "COLUMN_NAME");
				string characterSet = NormalizeCharacterSet(ReadString(reader, "CHARACTER_SET_NAME"));
				string collation = NormalizeCharacterSet(ReadString(reader, "COLLATION_NAME"));
				if (string.IsNullOrWhiteSpace(characterSet))
				{
					continue;
				}

				if (string.Equals(tableName, "Account", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "Name", StringComparison.OrdinalIgnoreCase))
				{
					detected.AccountName = characterSet;
					detected.AccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "DOLCharacters", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "AccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.CoreCharacterAccountName = characterSet;
					detected.CoreCharacterAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "friend", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "AccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.FriendOwnerAccountName = characterSet;
					detected.FriendOwnerAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "friend", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "FriendAccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.FriendAccountName = characterSet;
					detected.FriendAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "friend_request", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "FromAccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.FriendRequestFromAccountName = characterSet;
					detected.FriendRequestFromAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "friend_request", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "ToAccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.FriendRequestToAccountName = characterSet;
					detected.FriendRequestToAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "account_social_profile", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "AccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.SocialProfileAccountName = characterSet;
					detected.SocialProfileAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "account_social_recommendation_dismissal", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "AccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.SocialDismissalAccountName = characterSet;
					detected.SocialDismissalAccountNameCollation = collation;
				}
				else if (string.Equals(tableName, "account_social_recommendation_dismissal", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(columnName, "DismissedAccountName", StringComparison.OrdinalIgnoreCase))
				{
					detected.SocialDismissedAccountName = characterSet;
					detected.SocialDismissedAccountNameCollation = collation;
				}
			}
		}

		private static string ReadString(IDataRecord reader, string columnName)
		{
			int ordinal = reader.GetOrdinal(columnName);
			return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty;
		}

		private static string NormalizeCharacterSet(string characterSet)
		{
			if (string.IsNullOrWhiteSpace(characterSet))
			{
				return string.Empty;
			}

			characterSet = characterSet.Trim();
			for (int i = 0; i < characterSet.Length; i++)
			{
				char character = characterSet[i];
				if ((character < 'a' || character > 'z')
					&& (character < 'A' || character > 'Z')
					&& (character < '0' || character > '9')
					&& character != '_')
				{
					return string.Empty;
				}
			}

			return characterSet;
		}
	}
}
