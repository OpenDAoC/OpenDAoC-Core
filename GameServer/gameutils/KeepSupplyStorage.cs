using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class KeepSupplyStorage
    {
        private static readonly object CacheLock = new();
        private static readonly Dictionary<int, StorageEntry> StorageByKeepID = new();
        private static bool _initialized;

        internal static void Reset()
        {
            lock (CacheLock)
            {
                StorageByKeepID.Clear();
                _initialized = false;
            }
        }

        public static void Initialize()
        {
            lock (CacheLock)
            {
                if (_initialized)
                    return;

                List<DbKeepSupplyStorage> storages = GameServer.Database.SelectAllObjects<DbKeepSupplyStorage>();
                foreach (DbKeepSupplyStorage storage in storages)
                {
                    StorageByKeepID[storage.KeepID] = new StorageEntry(storage.CurrentSupplies, storage.CurrentSupplies, true);
                }

                _initialized = true;
            }
        }

        // Returns current supplies stored in keep.
        public static int GetSupplies(AbstractGameKeep keep)
        {
            StorageEntry storage = GetOrCreateStorage(keep.DBKeep.KeepID, out bool created);
            if (created)
                QueuePersistence(keep.DBKeep.KeepID, storage);

            lock (CacheLock)
                return storage.CurrentSupplies;
        }

        // Returns max capacity: base + (per_level * level).
        public static int GetCapacity(AbstractGameKeep keep)
        {
            return Properties.SUPPLY_KEEP_CAPACITY_BASE +
                   (Properties.SUPPLY_KEEP_CAPACITY_PER_LEVEL * keep.Level);
        }

        // Adds supplies up to capacity, returns true if all added.
        public static bool AddSupplies(AbstractGameKeep keep, int amount)
        {
            if (amount <= 0)
                return true;

            int keepID = keep.DBKeep.KeepID;
            StorageEntry storage = GetOrCreateStorage(keepID, out bool created);
            int capacity = GetCapacity(keep);
            bool changed;

            lock (CacheLock)
            {
                int newAmount = System.Math.Min(storage.CurrentSupplies + amount, capacity);
                changed = created || newAmount != storage.CurrentSupplies;
                if (newAmount != storage.CurrentSupplies)
                    storage.CurrentSupplies = newAmount;
            }

            if (changed)
                QueuePersistence(keepID, storage);

            // Preserve the existing return behavior. The previous expression always returned true.
            return true;
        }

        // Removes supplies if available, returns true if successful.
        public static bool RemoveSupplies(AbstractGameKeep keep, int amount)
        {
            if (amount <= 0)
                return true;

            int keepID = keep.DBKeep.KeepID;
            StorageEntry storage = GetOrCreateStorage(keepID, out bool created);
            bool removed = false;

            lock (CacheLock)
            {
                if (storage.CurrentSupplies >= amount)
                {
                    storage.CurrentSupplies -= amount;
                    removed = true;
                }
            }

            if (created || removed)
                QueuePersistence(keepID, storage);

            return removed;
        }

        internal static void MarkPersisted(int keepID, int persistedSupplies)
        {
            lock (CacheLock)
            {
                if (StorageByKeepID.TryGetValue(keepID, out StorageEntry storage))
                {
                    storage.IsPersisted = true;
                    storage.PersistedSupplies = persistedSupplies;
                }
            }
        }

        private static StorageEntry GetOrCreateStorage(int keepID, out bool created)
        {
            EnsureInitialized();

            lock (CacheLock)
            {
                if (StorageByKeepID.TryGetValue(keepID, out StorageEntry storage))
                {
                    created = false;
                    return storage;
                }

                storage = new StorageEntry(0, 0, false);
                StorageByKeepID[keepID] = storage;
                created = true;
                return storage;
            }
        }

        private static void EnsureInitialized()
        {
            if (_initialized)
                return;

            Initialize();
        }

        private static void QueuePersistence(int keepID, StorageEntry storage)
        {
            int currentSupplies;
            int persistedSupplies;
            bool isPersisted;

            lock (CacheLock)
            {
                currentSupplies = storage.CurrentSupplies;
                persistedSupplies = storage.PersistedSupplies;
                isPersisted = storage.IsPersisted;
            }

            SupplyCampService.Instance.QueueKeepStoragePersistence(keepID, currentSupplies, persistedSupplies, !isPersisted);
        }

        private sealed class StorageEntry
        {
            public int CurrentSupplies;
            public int PersistedSupplies;
            public bool IsPersisted;

            public StorageEntry(int currentSupplies, int persistedSupplies, bool isPersisted)
            {
                CurrentSupplies = currentSupplies;
                PersistedSupplies = persistedSupplies;
                IsPersisted = isPersisted;
            }
        }
    }
}
