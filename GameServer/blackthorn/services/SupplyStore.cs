using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Warfare supplies: what camps, keeps, siege construction and guard upkeep run on. Frontier
    /// resources stay with gathering and reforging. Supplies are physical items (2.5 weight each,
    /// no carry cap) and are stored in the Supplies column of the keep and camp storage rows.
    ///
    /// Supplies can only be picked up from the ground: the piles that spawn around a siege
    /// ("Battlefield Supplies", delivery credit once) and salvaged or destroyed siege engines (plain
    /// "Supplies", no credit). Nothing can be withdrawn from a keep or camp store; siege build sites
    /// draw on the stores of the keep or camp their realm holds nearby by themselves. The credit
    /// travels with the item, so passing supplies around can never credit the same unit twice.
    /// </summary>
    public static class SupplyStore
    {
        public const string SupplyTemplateId = "bt_warfare_supplies";
        public const string FreshSupplyTemplateId = "bt_battlefield_supplies";

        /// <summary>Weight in tenths of a pound: 2.5 per supply.</summary>
        public const int SupplyWeight = 25;
        public const int SupplyStackSize = 100;
        public const ushort SupplyModel = 3473;

        private static readonly object _lock = new();
        private static readonly Dictionary<string, DbItemTemplate> _templates = new();

        public static bool IsSupply(DbInventoryItem item)
        {
            return item != null && (item.Id_nb == SupplyTemplateId || item.Id_nb == FreshSupplyTemplateId);
        }

        public static bool IsFresh(DbInventoryItem item)
        {
            return item?.Id_nb == FreshSupplyTemplateId;
        }

        public static DbItemTemplate GetTemplate(bool fresh)
        {
            string id = fresh ? FreshSupplyTemplateId : SupplyTemplateId;

            lock (_templates)
            {
                if (_templates.TryGetValue(id, out DbItemTemplate cached))
                    return cached;

                DbItemTemplate template = EnsureTemplate(id, fresh);
                if (template != null)
                    _templates[id] = template;

                return template;
            }
        }

        private static DbItemTemplate EnsureTemplate(string id, bool fresh)
        {
            string name = fresh ? "Battlefield Supplies" : "Supplies";
            string description = fresh
                ? "Supplies recovered from the battlefield. Deliver them to a keep or supply camp of your realm for contribution, or spend them on siege, repairs and guards."
                : "Warfare supplies for siege engines, repairs and keep guards. They earn no delivery contribution.";

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(id);
            bool isNew = template == null;
            template ??= new DbItemTemplate { Id_nb = id };

            if (!isNew && template.Name == name && template.Weight == SupplyWeight && template.MaxCount == SupplyStackSize
                && template.Model == SupplyModel && template.Description == description)
                return template;

            template.AllowUpdate = true;
            template.Name = name;
            template.Level = 1;
            template.Model = SupplyModel;
            template.MaxCount = SupplyStackSize;
            template.PackSize = 1;
            template.Object_Type = (int)eObjectType.GenericItem;
            template.Item_Type = (int)eInventorySlot.FirstBackpack;
            template.Weight = SupplyWeight;
            template.Quality = 100;
            template.Condition = 50000;
            template.MaxCondition = 50000;
            template.Durability = 50000;
            template.MaxDurability = 50000;
            template.Price = 0;
            template.IsDropable = true;
            template.IsPickable = true;
            template.IsTradable = true;
            template.Realm = 0;
            template.Description = description;

            bool saved = isNew ? GameServer.Database.AddObject(template) : GameServer.Database.SaveObject(template);
            template.AllowUpdate = false;

            if (!saved)
                return null;

            GameServer.Database.UpdateInCache<DbItemTemplate>(id);
            return template;
        }

        #region carried

        public static int CountCarried(GamePlayer player)
        {
            return CountCarried(player, null);
        }

        /// <param name="fresh">null counts both kinds.</param>
        public static int CountCarried(GamePlayer player, bool? fresh)
        {
            if (player?.Inventory == null)
                return 0;

            int total = 0;

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsSupply(item) && (fresh == null || IsFresh(item) == fresh))
                    total += Math.Max(1, item.Count);
            }

            return total;
        }

        /// <summary>
        /// Takes up to <paramref name="max"/> carried supplies, plain ones first so battlefield
        /// supplies keep their delivery value as long as possible.
        /// </summary>
        public static int TakeCarried(GamePlayer player, int max)
        {
            return TakeCarried(player, max, out _);
        }

        public static int TakeCarried(GamePlayer player, int max, out int freshTaken)
        {
            freshTaken = 0;

            if (player?.Inventory == null || max <= 0)
                return 0;

            List<DbInventoryItem> supplies = new();

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsSupply(item))
                    supplies.Add(item);
            }

            supplies.Sort((a, b) => IsFresh(a).CompareTo(IsFresh(b)));
            int taken = 0;

            foreach (DbInventoryItem item in supplies)
            {
                if (taken >= max)
                    break;

                int count = Math.Max(1, item.Count);
                int take = Math.Min(count, max - taken);
                bool fresh = IsFresh(item);
                bool removed = take >= count ? player.Inventory.RemoveItem(item) : player.Inventory.RemoveCountFromStack(item, take);

                if (!removed)
                    continue;

                taken += take;

                if (fresh)
                    freshTaken += take;
            }

            SupplyDeliveryCredit.OnSpent(player, taken - freshTaken);
            return taken;
        }

        /// <summary>Puts supplies in the player's backpack; normal space and encumbrance rules apply.</summary>
        public static int Give(GamePlayer player, int amount, bool fresh)
        {
            if (player?.Inventory == null || amount <= 0)
                return 0;

            DbItemTemplate template = GetTemplate(fresh);

            if (template == null)
                return 0;

            int given = 0;

            // Fill in stack-sized batches so a large pile that does not fully fit still hands
            // over what the backpack can hold.
            while (given < amount)
            {
                int batch = Math.Min(SupplyStackSize, amount - given);
                GameInventoryItem item = GameInventoryItem.Create(template);
                item.Count = batch;

                if (!player.Inventory.AddTemplate(item, batch, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (batch == 1)
                        break;

                    // Try one at a time to top off the last partial stacks.
                    int single = 0;

                    while (given + single < amount)
                    {
                        GameInventoryItem one = GameInventoryItem.Create(template);
                        one.Count = 1;

                        if (!player.Inventory.AddTemplate(one, 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                            break;

                        single++;
                    }

                    given += single;
                    break;
                }

                given += batch;
            }

            return given;
        }

        #endregion

        #region storage

        public static bool IsStorageKeep(AbstractGameKeep keep)
        {
            return FrontierResourceStore.IsStorageKeep(keep);
        }

        public static int GetKeepCapacity()
        {
            return Math.Max(0, Properties.KEEP_RESOURCE_CAP);
        }

        public static int GetCampCapacity()
        {
            return Math.Max(0, Properties.CAMP_RESOURCE_CAP);
        }

        public static int GetKeepTotal(AbstractGameKeep keep)
        {
            if (!IsStorageKeep(keep))
                return 0;

            lock (_lock)
                return KeepReforgeService.GetKeepResourceStorage(keep)?.Supplies ?? 0;
        }

        public static int GetCampTotal(GameSupplyCamp camp)
        {
            if (camp == null)
                return 0;

            lock (_lock)
                return KeepReforgeService.GetCampResourceStorage(camp)?.Supplies ?? 0;
        }

        public static GameSupplyCamp GetOwnedLinkedCamp(AbstractGameKeep keep, eRealm realm)
        {
            return FrontierResourceStore.GetOwnedLinkedCamp(keep, realm);
        }

        /// <summary>What a realm can draw on at a keep: the keep's own store if it holds it, plus its linked camp's.</summary>
        public static int GetAvailable(AbstractGameKeep keep, eRealm realm)
        {
            if (keep == null)
                return 0;

            lock (_lock)
            {
                int total = 0;

                if (keep.Realm == realm && IsStorageKeep(keep))
                    total += KeepReforgeService.GetKeepResourceStorage(keep)?.Supplies ?? 0;

                GameSupplyCamp camp = GetOwnedLinkedCamp(keep, realm);

                if (camp != null)
                    total += KeepReforgeService.GetCampResourceStorage(camp)?.Supplies ?? 0;

                return total;
            }
        }

        /// <summary>Camp production: fills the camp, then overflows into its linked keep.</summary>
        public static int GenerateCampSupplies(GameSupplyCamp camp, int amount)
        {
            if (camp == null || camp.Realm == eRealm.None || amount <= 0)
                return 0;

            lock (_lock)
            {
                int accepted = Add(KeepReforgeService.GetCampResourceStorage(camp), amount, GetCampCapacity());

                if (accepted == amount || camp.LinkedKeepID == 0)
                    return accepted;

                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(camp.LinkedKeepID);

                if (IsStorageKeep(keep) && keep.Realm == camp.Realm)
                    accepted += Add(KeepReforgeService.GetKeepResourceStorage(keep), amount - accepted, GetKeepCapacity());

                return accepted;
            }
        }

        public static int ConsumeUpTo(AbstractGameKeep keep, eRealm realm, int max, out int fromKeep, out GameSupplyCamp camp, SupplyReceipt receipt = null)
        {
            fromKeep = 0;
            camp = null;

            if (keep == null || max <= 0)
                return 0;

            lock (_lock)
            {
                int consumed = 0;

                if (keep.Realm == realm && IsStorageKeep(keep))
                {
                    fromKeep = Take(KeepReforgeService.GetKeepResourceStorage(keep), max, receipt);
                    consumed += fromKeep;
                }

                if (consumed < max)
                {
                    camp = GetOwnedLinkedCamp(keep, realm);

                    if (camp != null)
                        consumed += Take(KeepReforgeService.GetCampResourceStorage(camp), max - consumed, receipt);
                }

                return consumed;
            }
        }

        public static bool TryConsume(AbstractGameKeep keep, eRealm realm, int amount, out SupplyReceipt receipt)
        {
            receipt = new SupplyReceipt();

            if (amount <= 0)
                return true;

            lock (_lock)
            {
                if (GetAvailable(keep, realm) < amount)
                    return false;

                return ConsumeUpTo(keep, realm, amount, out _, out _, receipt) == amount;
            }
        }

        public static void Refund(SupplyReceipt receipt)
        {
            if (receipt == null)
                return;

            lock (_lock)
            {
                foreach ((DbFrontierResourceStorage storage, int taken) in receipt.Debits)
                {
                    storage.Supplies += taken;
                    Save(storage);
                }

                receipt.Debits.Clear();
            }
        }

        public static void ClearKeep(AbstractGameKeep keep)
        {
            if (!IsStorageKeep(keep))
                return;

            lock (_lock)
            {
                DbFrontierResourceStorage storage = KeepReforgeService.GetKeepResourceStorage(keep);

                if (storage == null || storage.Supplies <= 0)
                    return;

                storage.Supplies = 0;
                Save(storage);
            }
        }

        /// <summary>A supply master or keep guard taking a stack of supplies into the keep's store.</summary>
        public static bool HandleKeepDeposit(GamePlayer player, DbInventoryItem item, AbstractGameKeep keep)
        {
            if (player == null || player.Realm == eRealm.None || !IsStorageKeep(keep) || keep.Realm != player.Realm || !IsSupply(item))
                return false;

            int accepted = Deposit(player, item, KeepReforgeService.GetKeepResourceStorage(keep), GetKeepCapacity(), out bool fresh);

            if (accepted <= 0)
            {
                SendMessage(player, $"{keep.Name} cannot hold any more supplies.");
                return false;
            }

            SendMessage(player, $"You hand over {accepted} supplies. The keep now holds {GetKeepTotal(keep)}/{GetKeepCapacity()} supplies.");
            SupplyDeliveryCredit.OnDelivered(player, accepted, fresh, keep, null);
            return true;
        }

        public static bool HandleCampDeposit(GamePlayer player, DbInventoryItem item, GameSupplyCamp camp)
        {
            if (player == null || camp == null || player.Realm != camp.Realm || !IsSupply(item))
                return false;

            int accepted = Deposit(player, item, KeepReforgeService.GetCampResourceStorage(camp), GetCampCapacity(), out bool fresh);

            if (accepted <= 0)
            {
                SendMessage(player, $"{camp.CampName} cannot hold any more supplies.");
                return false;
            }

            SendMessage(player, $"You hand over {accepted} supplies. The camp now holds {GetCampTotal(camp)}/{GetCampCapacity()} supplies.");
            SupplyDeliveryCredit.OnDelivered(player, accepted, fresh, null, camp);
            return true;
        }

        private static int Add(DbFrontierResourceStorage storage, int amount, int capacity)
        {
            if (storage == null || amount <= 0)
                return 0;

            int accepted = Math.Min(amount, capacity - storage.Supplies);

            if (accepted <= 0)
                return 0;

            storage.Supplies += accepted;
            Save(storage);
            return accepted;
        }

        private static int Deposit(GamePlayer player, DbInventoryItem item, DbFrontierResourceStorage storage, int capacity, out bool fresh)
        {
            fresh = IsFresh(item);

            if (storage == null || player?.Inventory == null)
                return 0;

            lock (_lock)
            {
                int count = Math.Max(1, item.Count);
                int accepted = Math.Min(count, capacity - storage.Supplies);

                if (accepted <= 0)
                    return 0;

                bool removed = accepted >= count ? player.Inventory.RemoveItem(item) : player.Inventory.RemoveCountFromStack(item, accepted);

                if (!removed)
                    return 0;

                storage.Supplies += accepted;
                Save(storage);
                return accepted;
            }
        }

        private static int Take(DbFrontierResourceStorage storage, int max, SupplyReceipt receipt)
        {
            if (storage == null || max <= 0)
                return 0;

            int taken = Math.Min(storage.Supplies, max);

            if (taken <= 0)
                return 0;

            storage.Supplies -= taken;
            Save(storage);
            receipt?.Debits.Add((storage, taken));
            return taken;
        }

        private static void Save(DbFrontierResourceStorage storage)
        {
            storage.LastUpdated = DateTime.UtcNow;
            GameServer.Database.SaveObject(storage);
        }

        #endregion

        private static void SendMessage(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    public sealed class SupplyReceipt
    {
        internal readonly List<(DbFrontierResourceStorage Storage, int Taken)> Debits = new();
    }
}
