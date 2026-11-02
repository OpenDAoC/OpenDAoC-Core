using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;

namespace DOL.GS.Services
{
	/// <summary>
	/// Result of an administrative feature flag mutation.
	/// </summary>
	public enum FeatureFlagMutationStatus
	{
		Success,
		FlagNotFound,
		RevisionConflict,
		InvalidArgument,
		FailedPersistence
	}

	/// <summary>
	/// Result of an administrative feature flag mutation. On success <see cref="Config"/>
	/// carries the refreshed configuration (including the incremented revision).
	/// </summary>
	public sealed class FeatureFlagMutationResult
	{
		public FeatureFlagMutationStatus Status { get; }
		public FeatureFlagConfig Config { get; }
		public int CurrentRevision { get; }

		private FeatureFlagMutationResult(FeatureFlagMutationStatus status, FeatureFlagConfig config, int currentRevision)
		{
			Status = status;
			Config = config;
			CurrentRevision = currentRevision;
		}

		internal static FeatureFlagMutationResult Success(FeatureFlagConfig config) => new(FeatureFlagMutationStatus.Success, config, 0);
		internal static FeatureFlagMutationResult FlagNotFound() => new(FeatureFlagMutationStatus.FlagNotFound, null, 0);
		internal static FeatureFlagMutationResult RevisionConflict(int currentRevision) => new(FeatureFlagMutationStatus.RevisionConflict, null, currentRevision);
		internal static FeatureFlagMutationResult InvalidArgument() => new(FeatureFlagMutationStatus.InvalidArgument, null, 0);
		internal static FeatureFlagMutationResult FailedPersistence() => new(FeatureFlagMutationStatus.FailedPersistence, null, 0);
	}

	/// <summary>
	/// Partial configuration update. Properties that are not flagged as present remain unchanged.
	/// </summary>
	public sealed class FeatureFlagConfigurationPatch
	{
		public bool HasDescription { get; set; }
		public string Description { get; set; }
		public bool? IsActive { get; set; }
		public bool HasMinPrivLevel { get; set; }
		public int? MinPrivLevel { get; set; }
	}

	/// <summary>
	/// Immutable read snapshot of a feature flag's configuration.
	/// </summary>
	public sealed class FeatureFlagConfig
	{
		public string Key { get; init; }
		public string EnumName { get; init; }
		public string Description { get; init; }
		public bool IsActive { get; init; }
		public int? MinPrivLevel { get; init; }
		public int CharacterGrantCount { get; init; }
		public int AccountGrantCount { get; init; }
		public int Revision { get; init; }
	}

	/// <summary>
	/// Result of evaluating a feature flag for one account/character context.
	/// <see cref="MatchedRules"/> lists the grants or threshold that matched
	/// ("character", "account", or "privilege"); <see cref="Enabled"/> additionally
	/// applies the flag's master switch.
	/// </summary>
	public sealed class FeatureFlagEvaluation
	{
		public string Key { get; init; }
		public string EnumName { get; init; }
		public bool Enabled { get; init; }
		public bool IsActive { get; init; }
		public int? MinPrivLevel { get; init; }
		public string[] MatchedRules { get; init; }
		public int Revision { get; init; }

		internal static FeatureFlagEvaluation Disabled(string key, FeatureFlagKey? flag)
		{
			return new FeatureFlagEvaluation
			{
				Key = key,
				EnumName = flag?.ToString() ?? string.Empty,
				Enabled = false,
				IsActive = false,
				MinPrivLevel = null,
				MatchedRules = Array.Empty<string>(),
				Revision = 0
			};
		}
	}

	/// <summary>
	/// Maintains the feature flag configuration snapshot used by gameplay and exposes
	/// the administrative read/write surface. Gameplay evaluation performs no database
	/// queries, LINQ operations, or allocations.
	///
	/// The snapshot is rebuilt from the database on startup and after every successful
	/// mutation, and is published under a revision guard so an older snapshot can never
	/// replace a newer one. Before the first configuration load, evaluation returns
	/// disabled.
	/// </summary>
	public static class FeatureFlagService
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		private static readonly Dictionary<FeatureFlagKey, string> s_keyByFlag = new();
		private static readonly Dictionary<string, FeatureFlagKey> s_flagByKey = new(StringComparer.Ordinal);
		private static readonly Dictionary<FeatureFlagKey, string> s_defaultDescriptions = new();
		private static readonly List<FeatureFlagKey> s_supportedOrder = new();
		private static readonly FeatureFlagKey[] s_supportedFlags;

		private static readonly object s_mutationLock = new();
		private static volatile FeatureFlagSnapshot s_snapshot;
		private static IFeatureFlagPersistence s_persistence;

		static FeatureFlagService()
		{
			Register(FeatureFlagKey.NewCraftingUi, "new-crafting-ui", "Enables the updated crafting interface.");
			Register(FeatureFlagKey.ImprovedQuestTracker, "improved-quest-tracker", "Enables the improved quest tracker.");
			Register(FeatureFlagKey.BypassStaffLogin, "bypass-staff-login", "Allows granted accounts to connect while staff_login is enabled. Evaluated before character selection; character grants do not apply.");
			s_supportedFlags = s_supportedOrder.ToArray();
		}

		private static void Register(FeatureFlagKey flag, string key, string defaultDescription)
		{
			s_keyByFlag.Add(flag, key);
			s_flagByKey.Add(key, flag);
			s_defaultDescriptions[flag] = defaultDescription;
			s_supportedOrder.Add(flag);
		}

		/// <summary>
		/// Every supported flag in enum declaration order.
		/// </summary>
		public static IReadOnlyList<FeatureFlagKey> SupportedFlags => s_supportedFlags;

		/// <summary>
		/// Stable database/API key for a flag. Throws for enum values that have no mapping.
		/// </summary>
		public static string GetKey(FeatureFlagKey flag) => s_keyByFlag[flag];

		/// <summary>
		/// Resolves a stable key back to its enum member. Administrative APIs reject
		/// keys that do not resolve.
		/// </summary>
		public static bool TryGetFlagKey(string key, out FeatureFlagKey flag)
		{
			flag = default;
			return key != null && s_flagByKey.TryGetValue(key, out flag);
		}

		/// <summary>
		/// Validates that every enum member has exactly one unique lowercase key.
		/// </summary>
		public static bool ValidateMappings()
		{
			if (s_keyByFlag.Count != s_flagByKey.Count)
			{
				log.Error("FeatureFlagService: Key mappings are not unique.");
				return false;
			}

			foreach (FeatureFlagKey value in Enum.GetValues<FeatureFlagKey>())
			{
				if (!s_keyByFlag.TryGetValue(value, out string key))
				{
					log.Error($"FeatureFlagService: Enum member '{value}' has no key mapping.");
					return false;
				}

				if (string.IsNullOrEmpty(key) || key != key.ToLowerInvariant())
				{
					log.Error($"FeatureFlagService: Key '{key}' for enum member '{value}' must be a lowercase identifier.");
					return false;
				}
			}

			return true;
		}

		/// <summary>
		/// Registers the backing tables, seeds missing flag records as inactive, and
		/// publishes the initial snapshot. Idempotent and re-entrant.
		/// </summary>
		public static bool Init()
		{
			var configuration = GameServer.Instance.Configuration;
			return Init(new FeatureFlagPersistence(configuration.DBType, configuration.DBConnectionString));
		}

		internal static bool Init(IFeatureFlagPersistence persistence)
		{
			ArgumentNullException.ThrowIfNull(persistence);
			s_persistence = persistence;
			s_snapshot = null;

			GameServer.Database.RegisterDataObject(typeof(DbFeatureFlag));
			GameServer.Database.RegisterDataObject(typeof(DbFeatureFlagCharacter));
			GameServer.Database.RegisterDataObject(typeof(DbFeatureFlagAccount));

			if (!ValidateMappings())
				return false;

			SeedMissingFlags();
			Refresh();
			return true;
		}

		/// <summary>
		/// Rebuilds the snapshot from the database. Failed refreshes retain the last
		/// valid snapshot and report the failure.
		/// </summary>
		public static void Refresh()
		{
			lock (s_mutationLock)
			{
				try
				{
					PublishSnapshot(LoadSnapshotFromDatabase());
				}
				catch (Exception ex)
				{
					log.Error("FeatureFlagService: Failed to refresh configuration snapshot.", ex);
				}
			}
		}

		/// <summary>
		/// Gameplay interface. Evaluates using the character's current account and privilege level.
		/// </summary>
		public static bool IsEnabled(FeatureFlagKey key, GamePlayer player)
		{
			if (player == null)
				return false;

			string accountName = player.Client?.Account?.Name;
			uint privLevel = player.Client?.Account?.PrivLevel ?? 0;
			string characterId = player.DBCharacter?.ObjectId;
			return IsEnabled(key, accountName, privLevel, characterId);
		}

		/// <summary>
		/// Evaluates account and privilege rules before a character has been selected.
		/// Character grants do not apply.
		/// </summary>
		public static bool IsEnabledForAccount(FeatureFlagKey key, DbAccount account)
		{
			return account != null && IsEnabled(key, account.Name, account.PrivLevel, null);
		}

		/// <summary>
		/// Evaluation core. Passing a null <paramref name="characterId"/> evaluates
		/// account and privilege rules only.
		/// </summary>
		public static bool IsEnabled(FeatureFlagKey key, string accountName, uint privLevel, string characterId)
		{
			FeatureFlagSnapshot snapshot = s_snapshot;
			return snapshot != null && snapshot.IsEnabled(key, accountName, privLevel, characterId);
		}

		/// <summary>
		/// Lists every supported flag's configuration in enum order.
		/// </summary>
		public static IReadOnlyList<FeatureFlagConfig> ListConfigurations()
		{
			return s_snapshot?.GetConfigurations() ?? Array.Empty<FeatureFlagConfig>();
		}

		public static FeatureFlagConfig GetConfiguration(string key)
		{
			return s_snapshot?.GetConfiguration(key);
		}

		public static IReadOnlyList<string> GetCharacterGrants(string key)
		{
			return s_snapshot?.GetCharacterGrants(key) ?? Array.Empty<string>();
		}

		public static IReadOnlyList<string> GetAccountGrants(string key)
		{
			return s_snapshot?.GetAccountGrants(key) ?? Array.Empty<string>();
		}

		/// <summary>
		/// Evaluates a single flag and explains the matching rules.
		/// </summary>
		public static FeatureFlagEvaluation Evaluate(string key, string accountName, uint privLevel, string characterId)
		{
			if (key == null || !TryGetFlagKey(key, out FeatureFlagKey flag))
				return FeatureFlagEvaluation.Disabled(key ?? string.Empty, null);

			FeatureFlagSnapshot snapshot = s_snapshot;
			return snapshot != null
				? snapshot.Evaluate(flag, accountName, privLevel, characterId)
				: FeatureFlagEvaluation.Disabled(key, flag);
		}

		/// <summary>
		/// Evaluates every supported flag for the given account/character context.
		/// </summary>
		public static IReadOnlyList<FeatureFlagEvaluation> EvaluateAll(string accountName, uint privLevel, string characterId)
		{
			FeatureFlagSnapshot snapshot = s_snapshot;
			if (snapshot == null)
			{
				var disabled = new FeatureFlagEvaluation[s_supportedFlags.Length];
				for (int i = 0; i < s_supportedFlags.Length; i++)
					disabled[i] = FeatureFlagEvaluation.Disabled(GetKey(s_supportedFlags[i]), s_supportedFlags[i]);
				return disabled;
			}

			var evaluations = new FeatureFlagEvaluation[s_supportedFlags.Length];
			for (int i = 0; i < s_supportedFlags.Length; i++)
				evaluations[i] = snapshot.Evaluate(s_supportedFlags[i], accountName, privLevel, characterId);
			return evaluations;
		}

		/// <summary>
		/// Updates a flag's description, master switch, or privilege threshold.
		/// </summary>
		public static FeatureFlagMutationResult UpdateConfiguration(string key, int expectedRevision, FeatureFlagConfigurationPatch patch)
		{
			if (key == null || !TryGetFlagKey(key, out _) || patch == null)
				return FeatureFlagMutationResult.InvalidArgument();

			lock (s_mutationLock)
			{
				DbFeatureFlag row = LoadFlagForMutation(key);
				if (row == null)
					return FeatureFlagMutationResult.FlagNotFound();

				if (row.Revision != expectedRevision)
					return FeatureFlagMutationResult.RevisionConflict(row.Revision);

				if (patch.HasDescription)
					row.Description = patch.Description;
				if (patch.IsActive.HasValue)
					row.IsActive = patch.IsActive.Value;
				if (patch.HasMinPrivLevel)
					row.MinPrivLevel = patch.MinPrivLevel ?? 0;
				row.Revision = row.Revision + 1;

				return PersistMutation(row, expectedRevision);
			}
		}

		/// <summary>
		/// Grants a character access. Idempotent: an existing grant is a no-op.
		/// </summary>
		public static FeatureFlagMutationResult AddCharacterGrant(string key, int expectedRevision, string characterId)
		{
			if (key == null || !TryGetFlagKey(key, out _) || string.IsNullOrWhiteSpace(characterId))
				return FeatureFlagMutationResult.InvalidArgument();

			lock (s_mutationLock)
			{
				DbFeatureFlag row = LoadFlagForMutation(key);
				if (row == null)
					return FeatureFlagMutationResult.FlagNotFound();

				if (row.Revision != expectedRevision)
					return FeatureFlagMutationResult.RevisionConflict(row.Revision);

				DbCoreCharacter target = GameServer.Database.FindObjectByKey<DbCoreCharacter>(characterId);
				if (target == null)
					return FeatureFlagMutationResult.InvalidArgument();
				characterId = target.ObjectId;

				if (FindCharacterGrant(key, characterId) != null)
				{
					PublishSnapshot(LoadSnapshotFromDatabase());
					return FeatureFlagMutationResult.Success(GetConfiguration(key));
				}

				row.Revision = checked(row.Revision + 1);
				return PersistMutation(row, expectedRevision,
					new DbFeatureFlagCharacter { FlagKey = key, CharacterId = characterId });
			}
		}

		/// <summary>
		/// Removes a character grant. Idempotent: removing a grant that does not exist is a no-op.
		/// </summary>
		public static FeatureFlagMutationResult RemoveCharacterGrant(string key, int expectedRevision, string characterId)
		{
			if (key == null || !TryGetFlagKey(key, out _) || string.IsNullOrWhiteSpace(characterId))
				return FeatureFlagMutationResult.InvalidArgument();

			lock (s_mutationLock)
			{
				DbFeatureFlag row = LoadFlagForMutation(key);
				if (row == null)
					return FeatureFlagMutationResult.FlagNotFound();

				if (row.Revision != expectedRevision)
					return FeatureFlagMutationResult.RevisionConflict(row.Revision);

				DbFeatureFlagCharacter grant = FindCharacterGrant(key, characterId);
				if (grant == null)
				{
					PublishSnapshot(LoadSnapshotFromDatabase());
					return FeatureFlagMutationResult.Success(GetConfiguration(key));
				}

				row.Revision = checked(row.Revision + 1);
				return PersistMutation(row, expectedRevision, grant, remove: true);
			}
		}

		/// <summary>
		/// Grants an account access. Idempotent: an existing grant is a no-op.
		/// </summary>
		public static FeatureFlagMutationResult AddAccountGrant(string key, int expectedRevision, string accountName)
		{
			if (key == null || !TryGetFlagKey(key, out _) || string.IsNullOrWhiteSpace(accountName))
				return FeatureFlagMutationResult.InvalidArgument();

			lock (s_mutationLock)
			{
				DbFeatureFlag row = LoadFlagForMutation(key);
				if (row == null)
					return FeatureFlagMutationResult.FlagNotFound();

				if (row.Revision != expectedRevision)
					return FeatureFlagMutationResult.RevisionConflict(row.Revision);

				DbAccount target = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
				if (target == null)
					return FeatureFlagMutationResult.InvalidArgument();
				accountName = target.Name;

				if (FindAccountGrant(key, accountName) != null)
				{
					PublishSnapshot(LoadSnapshotFromDatabase());
					return FeatureFlagMutationResult.Success(GetConfiguration(key));
				}

				row.Revision = checked(row.Revision + 1);
				return PersistMutation(row, expectedRevision,
					new DbFeatureFlagAccount { FlagKey = key, AccountName = accountName });
			}
		}

		/// <summary>
		/// Removes an account grant. Idempotent: removing a grant that does not exist is a no-op.
		/// </summary>
		public static FeatureFlagMutationResult RemoveAccountGrant(string key, int expectedRevision, string accountName)
		{
			if (key == null || !TryGetFlagKey(key, out _) || string.IsNullOrWhiteSpace(accountName))
				return FeatureFlagMutationResult.InvalidArgument();

			lock (s_mutationLock)
			{
				DbFeatureFlag row = LoadFlagForMutation(key);
				if (row == null)
					return FeatureFlagMutationResult.FlagNotFound();

				if (row.Revision != expectedRevision)
					return FeatureFlagMutationResult.RevisionConflict(row.Revision);

				DbFeatureFlagAccount grant = FindAccountGrant(key, accountName);
				if (grant == null)
				{
					PublishSnapshot(LoadSnapshotFromDatabase());
					return FeatureFlagMutationResult.Success(GetConfiguration(key));
				}

				row.Revision = checked(row.Revision + 1);
				return PersistMutation(row, expectedRevision, grant, remove: true);
			}
		}

		private static DbFeatureFlag LoadFlagForMutation(string key)
		{
			DbFeatureFlag row = GameServer.Database.FindObjectByKey<DbFeatureFlag>(key);
			return row == null ? null : new DbFeatureFlag
			{
				Key = row.Key, Description = row.Description, IsActive = row.IsActive,
				MinPrivLevel = row.MinPrivLevel, Revision = row.Revision
			};
		}

		private static FeatureFlagMutationResult PersistMutation(DbFeatureFlag row, int expectedRevision,
			DataObject grant = null, bool remove = false)
		{
			try
			{
				if (s_persistence == null)
					return FeatureFlagMutationResult.FailedPersistence();
				if (!s_persistence.TrySave(row, expectedRevision, grant, remove))
				{
					DbFeatureFlag current = GameServer.Database.FindObjectByKey<DbFeatureFlag>(row.Key);
					return current == null ? FeatureFlagMutationResult.FlagNotFound()
						: FeatureFlagMutationResult.RevisionConflict(current.Revision);
				}
				PublishSnapshot(LoadSnapshotFromDatabase());
				return FeatureFlagMutationResult.Success(GetConfiguration(row.Key));
			}
			catch (Exception ex)
			{
				log.Error("FeatureFlagService: Failed to persist or refresh mutation.", ex);
				return FeatureFlagMutationResult.FailedPersistence();
			}
		}

		private static void SeedMissingFlags()
		{
			List<DbFeatureFlag> existing = DOLDB<DbFeatureFlag>.SelectAllObjects();
			HashSet<string> existingKeys = new(StringComparer.Ordinal);
			foreach (DbFeatureFlag flag in existing)
			{
				if (flag?.Key != null)
					existingKeys.Add(flag.Key);
			}

			foreach (FeatureFlagKey flag in s_supportedOrder)
			{
				string key = GetKey(flag);
				if (existingKeys.Contains(key))
					continue;

				GameServer.Database.AddObject(new DbFeatureFlag
				{
					Key = key,
					IsActive = false,
					Description = s_defaultDescriptions[flag],
					MinPrivLevel = 0,
					Revision = 1
				});
			}
		}

		private static FeatureFlagSnapshot LoadSnapshotFromDatabase()
		{
			List<DbFeatureFlag> flags = DOLDB<DbFeatureFlag>.SelectAllObjects();
			List<DbFeatureFlagCharacter> characterGrants = DOLDB<DbFeatureFlagCharacter>.SelectAllObjects();
			List<DbFeatureFlagAccount> accountGrants = DOLDB<DbFeatureFlagAccount>.SelectAllObjects();
			return new FeatureFlagSnapshot(flags, characterGrants, accountGrants);
		}

		private static void PublishSnapshot(FeatureFlagSnapshot next)
		{
			FeatureFlagSnapshot current = s_snapshot;
			if (current != null && next.Revision < current.Revision)
				return;

			s_snapshot = next;
		}

		private static DbFeatureFlagCharacter FindCharacterGrant(string key, string characterId)
		{
			foreach (DbFeatureFlagCharacter grant in GameServer.Database.SelectObjects<DbFeatureFlagCharacter>(DB.Column("FlagKey").IsEqualTo(key)))
			{
				if (string.Equals(grant.CharacterId, characterId, StringComparison.Ordinal))
					return grant;
			}

			return null;
		}

		private static DbFeatureFlagAccount FindAccountGrant(string key, string accountName)
		{
			foreach (DbFeatureFlagAccount grant in GameServer.Database.SelectObjects<DbFeatureFlagAccount>(DB.Column("FlagKey").IsEqualTo(key)))
			{
				if (string.Equals(grant.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
					return grant;
			}

			return null;
		}

		internal static string GetKeyOrDefault(FeatureFlagKey flag)
		{
			return s_keyByFlag.TryGetValue(flag, out string key) ? key : flag.ToString().ToLowerInvariant();
		}
	}

	/// <summary>
	/// Immutable configuration snapshot used by gameplay evaluation. Built from the
	/// feature flag tables; unknown flag keys are ignored and evaluate as disabled.
	/// </summary>
	public sealed class FeatureFlagSnapshot
	{
		private sealed class FlagDefinition
		{
			public FeatureFlagKey Flag;
			public string Key;
			public bool IsActive;
			public string Description;
			public int? MinPrivLevel;
			public int Revision;
		}

		private readonly Dictionary<FeatureFlagKey, FlagDefinition> _flags;
		private readonly Dictionary<FeatureFlagKey, HashSet<string>> _characterGrants;
		private readonly Dictionary<FeatureFlagKey, HashSet<string>> _accountGrants;

		public FeatureFlagSnapshot(
			IEnumerable<DbFeatureFlag> flags,
			IEnumerable<DbFeatureFlagCharacter> characterGrants,
			IEnumerable<DbFeatureFlagAccount> accountGrants)
		{
			_flags = new Dictionary<FeatureFlagKey, FlagDefinition>();
			_characterGrants = new Dictionary<FeatureFlagKey, HashSet<string>>();
			_accountGrants = new Dictionary<FeatureFlagKey, HashSet<string>>();

			int revision = 0;
			if (flags != null)
			{
				foreach (DbFeatureFlag row in flags)
				{
					if (row?.Key == null || !FeatureFlagService.TryGetFlagKey(row.Key, out FeatureFlagKey flag))
						continue;

					_flags[flag] = new FlagDefinition
					{
						Flag = flag,
						Key = row.Key,
						IsActive = row.IsActive,
						Description = row.Description ?? string.Empty,
						MinPrivLevel = row.MinPrivLevel > 0 ? row.MinPrivLevel : null,
						Revision = row.Revision
					};

					if (row.Revision > revision)
						revision = row.Revision;
				}
			}

			Revision = revision;
			BuildCharacterGrants(characterGrants, _characterGrants);
			BuildAccountGrants(accountGrants, _accountGrants);
		}

		/// <summary>
		/// Highest revision across all flags in the snapshot. Used to prevent an older
		/// snapshot from replacing a newer one during publication.
		/// </summary>
		public int Revision { get; }

		/// <summary>
		/// Evaluation core. No database queries, LINQ, or allocations.
		/// </summary>
		public bool IsEnabled(FeatureFlagKey key, string accountName, uint privLevel, string characterId)
		{
			if (!_flags.TryGetValue(key, out FlagDefinition flag) || !flag.IsActive)
				return false;

			if (characterId != null && HasCharacterGrant(key, characterId))
				return true;

			if (accountName != null && HasAccountGrant(key, accountName))
				return true;

			return flag.MinPrivLevel.HasValue && privLevel >= (uint)flag.MinPrivLevel.Value;
		}

		/// <summary>
		/// Evaluates one flag and explains the matching rules.
		/// </summary>
		public FeatureFlagEvaluation Evaluate(FeatureFlagKey key, string accountName, uint privLevel, string characterId)
		{
			if (!_flags.TryGetValue(key, out FlagDefinition flag))
				return FeatureFlagEvaluation.Disabled(FeatureFlagService.GetKeyOrDefault(key), key);

			bool characterMatch = characterId != null && HasCharacterGrant(key, characterId);
			bool accountMatch = accountName != null && HasAccountGrant(key, accountName);
			bool privilegeMatch = flag.MinPrivLevel.HasValue && privLevel >= (uint)flag.MinPrivLevel.Value;

			List<string> matched = null;
			if (characterMatch || accountMatch || privilegeMatch)
			{
				matched = new List<string>(3);
				if (characterMatch) matched.Add("character");
				if (accountMatch) matched.Add("account");
				if (privilegeMatch) matched.Add("privilege");
			}

			return new FeatureFlagEvaluation
			{
				Key = flag.Key,
				EnumName = key.ToString(),
				Enabled = flag.IsActive && matched != null,
				IsActive = flag.IsActive,
				MinPrivLevel = flag.MinPrivLevel,
				MatchedRules = matched?.ToArray() ?? Array.Empty<string>(),
				Revision = flag.Revision
			};
		}

		/// <summary>
		/// Configurations for every supported flag in enum order.
		/// </summary>
		public IReadOnlyList<FeatureFlagConfig> GetConfigurations()
		{
			var result = new List<FeatureFlagConfig>(FeatureFlagService.SupportedFlags.Count);
			foreach (FeatureFlagKey flag in FeatureFlagService.SupportedFlags)
			{
				FeatureFlagConfig config = GetConfiguration(flag);
				if (config != null)
					result.Add(config);
			}

			return result;
		}

		public FeatureFlagConfig GetConfiguration(string key)
		{
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out FeatureFlagKey flag))
				return null;

			return GetConfiguration(flag);
		}

		private FeatureFlagConfig GetConfiguration(FeatureFlagKey flag)
		{
			if (!_flags.TryGetValue(flag, out FlagDefinition definition))
				return null;

			return new FeatureFlagConfig
			{
				Key = definition.Key,
				EnumName = flag.ToString(),
				Description = definition.Description,
				IsActive = definition.IsActive,
				MinPrivLevel = definition.MinPrivLevel,
				CharacterGrantCount = _characterGrants.TryGetValue(flag, out HashSet<string> characters) ? characters.Count : 0,
				AccountGrantCount = _accountGrants.TryGetValue(flag, out HashSet<string> accounts) ? accounts.Count : 0,
				Revision = definition.Revision
			};
		}

		public IReadOnlyList<string> GetCharacterGrants(string key)
		{
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out FeatureFlagKey flag))
				return Array.Empty<string>();

			if (!_characterGrants.TryGetValue(flag, out HashSet<string> grants))
				return Array.Empty<string>();

			var list = new List<string>(grants);
			list.Sort(StringComparer.Ordinal);
			return list;
		}

		public IReadOnlyList<string> GetAccountGrants(string key)
		{
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out FeatureFlagKey flag))
				return Array.Empty<string>();

			if (!_accountGrants.TryGetValue(flag, out HashSet<string> grants))
				return Array.Empty<string>();

			var list = new List<string>(grants);
			list.Sort(StringComparer.OrdinalIgnoreCase);
			return list;
		}

		private static void BuildCharacterGrants(IEnumerable<DbFeatureFlagCharacter> grants, Dictionary<FeatureFlagKey, HashSet<string>> target)
		{
			if (grants == null)
				return;

			foreach (DbFeatureFlagCharacter grant in grants)
			{
				if (grant?.FlagKey == null || grant.CharacterId == null || !FeatureFlagService.TryGetFlagKey(grant.FlagKey, out FeatureFlagKey flag))
					continue;

				if (!target.TryGetValue(flag, out HashSet<string> set))
				{
					set = new HashSet<string>(StringComparer.Ordinal);
					target[flag] = set;
				}

				set.Add(grant.CharacterId);
			}
		}

		private static void BuildAccountGrants(IEnumerable<DbFeatureFlagAccount> grants, Dictionary<FeatureFlagKey, HashSet<string>> target)
		{
			if (grants == null)
				return;

			foreach (DbFeatureFlagAccount grant in grants)
			{
				if (grant?.FlagKey == null || grant.AccountName == null || !FeatureFlagService.TryGetFlagKey(grant.FlagKey, out FeatureFlagKey flag))
					continue;

				if (!target.TryGetValue(flag, out HashSet<string> set))
				{
					set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					target[flag] = set;
				}

				set.Add(grant.AccountName);
			}
		}

		private bool HasCharacterGrant(FeatureFlagKey key, string characterId)
		{
			return _characterGrants.TryGetValue(key, out HashSet<string> grants) && grants.Contains(characterId);
		}

		private bool HasAccountGrant(FeatureFlagKey key, string accountName)
		{
			return _accountGrants.TryGetValue(key, out HashSet<string> grants) && grants.Contains(accountName);
		}
	}
}
