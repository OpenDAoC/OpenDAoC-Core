using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class KeepSupplyStorage
    {
        // Returns current supplies stored in keep
        public static int GetSupplies(AbstractGameKeep keep)
        {
            var storage = LoadOrCreateKeepSupplyStorage(keep.DBKeep.KeepID);
            return storage.CurrentSupplies;
        }

        // Returns max capacity: base + (per_level * level)
        public static int GetCapacity(AbstractGameKeep keep)
        {
            return Properties.SUPPLY_KEEP_CAPACITY_BASE +
                   (Properties.SUPPLY_KEEP_CAPACITY_PER_LEVEL * keep.Level);
        }

        // Adds supplies up to capacity, returns true if all added
        public static bool AddSupplies(AbstractGameKeep keep, int amount)
        {
            if (amount <= 0) return true;

            var storage = LoadOrCreateKeepSupplyStorage(keep.DBKeep.KeepID);
            int capacity = GetCapacity(keep);
            int newAmount = System.Math.Min(storage.CurrentSupplies + amount, capacity);

            storage.CurrentSupplies = newAmount;
            SaveKeepSupplyStorage(storage);

            return newAmount == storage.CurrentSupplies - amount + amount;
        }

        // Removes supplies if available, returns true if successful
        public static bool RemoveSupplies(AbstractGameKeep keep, int amount)
        {
            if (amount <= 0) return true;

            var storage = LoadOrCreateKeepSupplyStorage(keep.DBKeep.KeepID);

            if (storage.CurrentSupplies < amount)
                return false;

            storage.CurrentSupplies -= amount;
            SaveKeepSupplyStorage(storage);
            return true;
        }

        // Resets supplies to 0 when keep is captured
        public static void OnKeepCaptured(AbstractGameKeep keep)
        {
            var storage = LoadOrCreateKeepSupplyStorage(keep.DBKeep.KeepID);
            storage.CurrentSupplies = 0;
            SaveKeepSupplyStorage(storage);
        }

        // Loads keep supply storage from database
        private static DbKeepSupplyStorage LoadKeepSupplyStorage(int keepId)
        {
            return GameServer.Database.SelectObject<DbKeepSupplyStorage>(DB.Column("KeepID").IsEqualTo(keepId));
        }

        // Loads existing or creates new keep supply storage
        private static DbKeepSupplyStorage LoadOrCreateKeepSupplyStorage(int keepId)
        {
            var storage = LoadKeepSupplyStorage(keepId);

            if (storage == null)
            {
                storage = new DbKeepSupplyStorage
                {
                    KeepID = keepId,
                    CurrentSupplies = 0
                };
                GameServer.Database.AddObject(storage);
            }

            return storage;
        }

        // Saves keep supply storage to database
        private static void SaveKeepSupplyStorage(DbKeepSupplyStorage storage)
        {
            GameServer.Database.SaveObject(storage);
        }
    }
}