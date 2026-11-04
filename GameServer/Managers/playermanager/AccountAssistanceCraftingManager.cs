using Core.Database;
using DOL.Database;
using DOL.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DOL.GS
{
    public class AccountAssistanceCraftingManager
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly object _lockObject = new object();
        private static AccountAssistanceCraftingManager _instance;

        private readonly ConcurrentDictionary<(string AccountId, byte Realm), HashSet<string>> _assistanceRegistry;
        private readonly ConcurrentDictionary<(string AccountId, byte Realm), bool> _dirtyAccounts;

        private AccountAssistanceCraftingManager()
        {
            _assistanceRegistry = new ConcurrentDictionary<(string AccountId, byte Realm), HashSet<string>>();
            _dirtyAccounts = new ConcurrentDictionary<(string AccountId, byte Realm), bool>();
        }

        public static AccountAssistanceCraftingManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    lock (_lockObject)
                    {
                        _instance ??= new AccountAssistanceCraftingManager();
                    }
                }
                return _instance;
            }
        }

        public int SaveDirtyAccounts()
        {
            int count = 0;
            var dirtyEntries = new List<(string AccountId, byte Realm)>(_dirtyAccounts.Keys);

            foreach (var entry in dirtyEntries)
            {
                if (_assistanceRegistry.TryGetValue(entry, out var assistedAccounts))
                {
                    try
                    {
                        var existing = GameServer.Database.SelectObjects<DbAccountAssistanceCrafting>(
                            DB.Column("HelperAccountId").IsEqualTo(entry.AccountId)
                            .And(DB.Column("Realm").IsEqualTo(entry.Realm)));

                        // The database can contain duplicate legacy rows.  A set is all we
                        // need here and avoids turning that data inconsistency into a
                        // repeated exception/retry cycle.
                        var existingHelped = existing?
                            .Select(x => x.HelpedAccountId)
                            .Where(x => !string.IsNullOrEmpty(x))
                            .ToHashSet(StringComparer.Ordinal)
                            ?? new HashSet<string>(StringComparer.Ordinal);
                        var currentHelped = assistedAccounts.ToHashSet(StringComparer.Ordinal);

                        if (existing != null)
                        {
                            foreach (var helpedId in currentHelped)
                            {
                                if (existingHelped.Contains(helpedId))
                                    continue; // Skip if already exists

                                // Add new records
                                var assistance = new DbAccountAssistanceCrafting
                                {
                                    HelperAccountId = entry.AccountId,
                                    HelpedAccountId = helpedId,
                                    Realm = entry.Realm
                                };

                                count++;
                                GameServer.Database.AddObject(assistance);
                            }
                        }
                        else
                        {
                            // No existing records, just add all current ones
                            foreach (var helpedId in currentHelped)
                            {
                                var assistance = new DbAccountAssistanceCrafting
                                {
                                    HelperAccountId = entry.AccountId,
                                    HelpedAccountId = helpedId,
                                    Realm = entry.Realm
                                };

                                count++;
                                GameServer.Database.AddObject(assistance);
                            }
                        }

                        _dirtyAccounts.TryRemove(entry, out var removed);
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error saving assistance data for account {entry.AccountId} realm {entry.Realm}", ex);
                    }
                }
            }
            return count;
        }

        public bool HasHelped(string helperAccountId, string helpedAccountId, byte realm)
        {
            return _assistanceRegistry.TryGetValue((helperAccountId, realm), out var assistedAccounts)
                && assistedAccounts.Contains(helpedAccountId);
        }

        public void LoadPlayerAssistanceData(string accountId, IList<DbAccountAssistanceCrafting> accounts)
        {
            var accountsByRealm = accounts.GroupBy(a => a.Realm);

            foreach (var realmGroup in accountsByRealm)
            {
                var key = (accountId, realmGroup.Key);
                if (!_assistanceRegistry.ContainsKey(key))
                {
                    var assistedAccounts = new HashSet<string>();
                    foreach (var assistance in realmGroup)
                    {
                        assistedAccounts.Add(assistance.HelpedAccountId);
                    }

                    _assistanceRegistry.TryAdd(key, assistedAccounts);
                }
            }
        }

        public bool ContainsAccount(string accountId, byte realm)
        {
            return _assistanceRegistry.ContainsKey((accountId, realm));
        }

        public int GetAccountsHelped(string accountId, byte realm)
        {
            if (_assistanceRegistry.TryGetValue((accountId, realm), out var helpedAccounts))
            {
                return helpedAccounts.Count;
            }

            return 0;
        }

        public void RecordAssistance(string helperAccountId, string helpedAccountId, byte realm)
        {
            if (string.IsNullOrEmpty(helperAccountId) || string.IsNullOrEmpty(helpedAccountId) || helperAccountId == helpedAccountId)
                return;

            var key = (helperAccountId, realm);
            if (!_assistanceRegistry.TryGetValue(key, out var assistedAccounts))
            {
                var existing = GameServer.Database.SelectObjects<DbAccountAssistanceCrafting>(
                    DB.Column("HelperAccountId").IsEqualTo(helperAccountId)
                    .And(DB.Column("Realm").IsEqualTo(realm)));

                assistedAccounts = new HashSet<string>();
                if (existing != null)
                {
                    foreach (var assistance in existing)
                    {
                        assistedAccounts.Add(assistance.HelpedAccountId);
                    }
                }

                _assistanceRegistry[key] = assistedAccounts;
            }

            if (assistedAccounts.Add(helpedAccountId))
            {
                _dirtyAccounts[key] = true;
            }
        }
    }
}
