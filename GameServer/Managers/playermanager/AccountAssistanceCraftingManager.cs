using Core.Database;
using DOL.Database;
using DOL.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace DOL.GS
{
    public class AccountAssistanceCraftingManager
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly object _lockObject = new object();
        private static AccountAssistanceCraftingManager _instance;

        private readonly ConcurrentDictionary<string, HashSet<string>> _assistanceRegistry;
        private readonly ConcurrentDictionary<string, bool> _dirtyAccounts;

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

        private AccountAssistanceCraftingManager()
        {
            _assistanceRegistry = new ConcurrentDictionary<string, HashSet<string>>();
            _dirtyAccounts = new ConcurrentDictionary<string, bool>();
        }

        public int SaveDirtyAccounts()
        {
            int count = 0;
            log.Debug($"saving assistance data...");
            var dirtyAccountIds = new List<string>(_dirtyAccounts.Keys);
            foreach (var accountId in dirtyAccountIds)
            {
                log.Debug($"saving assistance data for {accountId}...");
                if (_assistanceRegistry.TryGetValue(accountId, out var assistedAccounts))
                {
                    try
                    {
                        var existing = GameServer.Database.SelectObjects<DbAccountAssistanceCrafting>(DB.Column("HelperAccountId").IsEqualTo(accountId));
                        if (existing != null && existing.Count > 0)
                            GameServer.Database.DeleteObject(existing);

                        foreach (var helpedId in assistedAccounts)
                        {
                            var assistance = new DbAccountAssistanceCrafting
                            {
                                HelperAccountId = accountId,
                                HelpedAccountId = helpedId
                            };

                            count++;
                            GameServer.Database.AddObject(assistance);
                        }

                        _dirtyAccounts.TryRemove(accountId, out var removed);
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error saving assistance data for account {accountId}", ex);
                    }
                }
            }
            log.Debug($"saving assistance data complete");
            return count;
        }

        public bool HasHelped(string helperAccountId, string helpedAccountId)
        {
            return _assistanceRegistry.TryGetValue(helperAccountId, out var assistedAccounts) && assistedAccounts.Contains(helpedAccountId);
        }

        public void LoadPlayerAssistanceData(string accountId, IList<DbAccountAssistanceCrafting> accounts)
        {
            if (ContainsAccount(accountId) == false)
            {
                var assistedAccounts = new HashSet<string>();
                foreach (var assistance in accounts)
                {
                    assistedAccounts.Add(assistance.HelpedAccountId);
                }

                _assistanceRegistry.TryAdd(accountId, assistedAccounts);
            }
        }

        public bool ContainsAccount(string accountId)
        {
            return _assistanceRegistry.ContainsKey(accountId);
        }

        public int GetAccountsHelped(string accountId)
        {
            if (_assistanceRegistry.TryGetValue(accountId, out var helpedAccounts))
            {
                return helpedAccounts.Count;
            }

            return 0;
        }

        public void RecordAssistance(string helperAccountId, string helpedAccountId)
        {
            if (string.IsNullOrEmpty(helperAccountId) || string.IsNullOrEmpty(helpedAccountId) || helperAccountId == helpedAccountId)
                return;

            if (_assistanceRegistry.TryGetValue(helperAccountId, out var assistedAccounts) == false)
            {
                assistedAccounts = new HashSet<string>();
                _assistanceRegistry[helperAccountId] = assistedAccounts;
            }

            if (assistedAccounts.Add(helpedAccountId))
            {
                _dirtyAccounts[helperAccountId] = true;
            }
        }
    }
}