using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;

namespace DOL.GS
{
    public enum ReforgeAccessLevel
    {
        Nobody = 0,
        Guild = 1,
        Public = 2,
    }

    public sealed class FrontierResourceReceipt
    {
        internal readonly List<(DbFrontierResourceStorage Storage, int[] Taken)> Debits = new();
    }

    public static class FrontierResourceStore
    {
        private static readonly object _lock = new();
        private static readonly eRealm[] ResourceRealms = [eRealm.Albion, eRealm.Midgard, eRealm.Hibernia];

        public static bool IsResource(DbInventoryItem item)
        {
            return KeepReforgeService.GetFrontierResourceRealm(item) != eRealm.None;
        }

        public static bool IsStorageKeep(AbstractGameKeep keep)
        {
            return keep != null && !KeepSiegeService.IsBattlegroundKeep(keep);
        }

        public static int GetKeepTotal(AbstractGameKeep keep)
        {
            if (!IsStorageKeep(keep))
                return 0;

            lock (_lock)
            {
                return GetTotal(KeepReforgeService.GetKeepResourceStorage(keep));
            }
        }

        public static int GetCampTotal(GameSupplyCamp camp)
        {
            if (camp == null)
                return 0;

            lock (_lock)
            {
                return GetTotal(KeepReforgeService.GetCampResourceStorage(camp));
            }
        }

        public static int GetKeepCapacity()
        {
            return Math.Max(0, Properties.KEEP_RESOURCE_CAP);
        }

        public static int GetCampCapacity()
        {
            return Math.Max(0, Properties.CAMP_RESOURCE_CAP);
        }

        public static int AddToKeep(AbstractGameKeep keep, eRealm resourceRealm, int amount)
        {
            if (!IsStorageKeep(keep))
                return 0;

            lock (_lock)
            {
                return Add(KeepReforgeService.GetKeepResourceStorage(keep), resourceRealm, amount, GetKeepCapacity());
            }
        }

        public static int AddToCamp(GameSupplyCamp camp, eRealm resourceRealm, int amount)
        {
            if (camp == null)
                return 0;

            lock (_lock)
            {
                return Add(KeepReforgeService.GetCampResourceStorage(camp), resourceRealm, amount, GetCampCapacity());
            }
        }

        public static int GenerateCampResources(GameSupplyCamp camp, eRealm resourceRealm, int amount)
        {
            if (camp == null || camp.Realm == eRealm.None || amount <= 0)
                return 0;

            lock (_lock)
            {
                int accepted = Add(KeepReforgeService.GetCampResourceStorage(camp), resourceRealm, amount, GetCampCapacity());
                if (accepted == amount || camp.LinkedKeepID == 0)
                    return accepted;

                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(camp.LinkedKeepID);
                if (IsStorageKeep(keep) && keep.Realm == camp.Realm)
                    accepted += Add(KeepReforgeService.GetKeepResourceStorage(keep), resourceRealm, amount - accepted, GetKeepCapacity());

                return accepted;
            }
        }

        public static int DepositToKeep(GamePlayer player, DbInventoryItem item, AbstractGameKeep keep)
        {
            if (!IsStorageKeep(keep))
                return 0;

            lock (_lock)
            {
                return Deposit(player, item, KeepReforgeService.GetKeepResourceStorage(keep), GetKeepCapacity());
            }
        }

        public static int DepositToCamp(GamePlayer player, DbInventoryItem item, GameSupplyCamp camp)
        {
            if (camp == null)
                return 0;

            lock (_lock)
            {
                return Deposit(player, item, KeepReforgeService.GetCampResourceStorage(camp), GetCampCapacity());
            }
        }

        public static AbstractGameKeep GetSupplyMasterDepositKeep(GameNPC npc, GamePlayer player)
        {
            if (npc == null || player == null || player.Realm == eRealm.None || npc.Realm != player.Realm
                || !string.Equals(npc.GuildName, "Supply Master", StringComparison.OrdinalIgnoreCase)
                || npc.CurrentRegion == null)
                return null;

            foreach (IArea area in npc.CurrentRegion.GetAreasOfSpot(npc))
            {
                if (area is KeepArea keepArea && IsStorageKeep(keepArea.Keep) && keepArea.Keep.Realm == player.Realm)
                    return keepArea.Keep;
            }

            return null;
        }

        public static bool HandleKeepResourceDeposit(GamePlayer player, DbInventoryItem item, AbstractGameKeep keep)
        {
            if (player == null || player.Realm == eRealm.None || !IsStorageKeep(keep) || keep.Realm != player.Realm || !IsResource(item))
                return false;

            eRealm resourceRealm = KeepReforgeService.GetFrontierResourceRealm(item);
            int carriedBefore = KeepReforgeService.GetCarriedFrontierResourceCount(player, KeepReforgeService.GetFrontierResourceKind(resourceRealm));
            int accepted = DepositToKeep(player, item, keep);
            if (accepted <= 0)
            {
                SendMessage(player, $"{keep.Name} cannot hold any more resources.");
                return false;
            }

            SendMessage(player, $"You hand over {accepted} resources. The keep now holds {GetKeepTotal(keep)}/{GetKeepCapacity()} resources.");
            int unrewarded = KeepReforgeService.TakeUnrewardedCampTurnIn(player, resourceRealm, carriedBefore, accepted, keep, null);
            KeepReforgeService.RecordStorageTurnIn(player, resourceRealm, accepted, unrewarded, keep, null);
            return true;
        }

        public static GameSupplyCamp GetOwnedLinkedCamp(AbstractGameKeep keep, eRealm realm)
        {
            if (keep == null || realm == eRealm.None)
                return null;

            GameSupplyCamp camp = SupplyCampService.Instance.GetCampLinkedToKeep(keep.KeepID);
            return camp != null && camp.Realm == realm ? camp : null;
        }

        public static int GetAvailable(AbstractGameKeep keep, eRealm realm)
        {
            if (keep == null)
                return 0;

            lock (_lock)
            {
                int total = 0;

                if (keep.Realm == realm && IsStorageKeep(keep))
                    total += GetTotal(KeepReforgeService.GetKeepResourceStorage(keep));

                GameSupplyCamp camp = GetOwnedLinkedCamp(keep, realm);

                if (camp != null)
                    total += GetTotal(KeepReforgeService.GetCampResourceStorage(camp));

                return total;
            }
        }

        public static int ConsumeUpTo(AbstractGameKeep keep, eRealm realm, int max, FrontierResourceReceipt receipt = null)
        {
            return ConsumeUpTo(keep, realm, max, out _, out _, receipt);
        }

        public static int ConsumeUpTo(AbstractGameKeep keep, eRealm realm, int max, out int fromKeep, out GameSupplyCamp camp, FrontierResourceReceipt receipt = null)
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
                    fromKeep = ConsumeLargestFirst(KeepReforgeService.GetKeepResourceStorage(keep), max, receipt);
                    consumed += fromKeep;
                }

                if (consumed < max)
                {
                    camp = GetOwnedLinkedCamp(keep, realm);

                    if (camp != null)
                        consumed += ConsumeLargestFirst(KeepReforgeService.GetCampResourceStorage(camp), max - consumed, receipt);
                }

                return consumed;
            }
        }

        public static bool TryConsume(AbstractGameKeep keep, eRealm realm, int amount)
        {
            return TryConsume(keep, realm, amount, out _);
        }

        public static bool TryConsume(AbstractGameKeep keep, eRealm realm, int amount, out FrontierResourceReceipt receipt)
        {
            receipt = new FrontierResourceReceipt();

            if (amount <= 0)
                return true;

            lock (_lock)
            {
                if (GetAvailable(keep, realm) < amount)
                    return false;

                return ConsumeUpTo(keep, realm, amount, receipt) == amount;
            }
        }

        public static void Refund(FrontierResourceReceipt receipt)
        {
            if (receipt == null)
                return;

            lock (_lock)
            {
                foreach ((DbFrontierResourceStorage storage, int[] taken) in receipt.Debits)
                {
                    for (int i = 0; i < ResourceRealms.Length; i++)
                        SetCount(storage, ResourceRealms[i], GetCount(storage, ResourceRealms[i]) + taken[i]);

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

                if (GetTotal(storage) <= 0)
                    return;

                foreach (eRealm realm in ResourceRealms)
                    SetCount(storage, realm, 0);

                Save(storage);
            }
        }

        public static int CountCarried(GamePlayer player)
        {
            return KeepReforgeService.CountCarriedFrontierResources(player);
        }

        public static int TakeCarried(GamePlayer player, int max)
        {
            if (player?.Inventory == null || max <= 0)
                return 0;

            List<DbInventoryItem> resources = new();

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsResource(item))
                    resources.Add(item);
            }

            resources.Sort((a, b) => Math.Max(1, b.Count).CompareTo(Math.Max(1, a.Count)));

            int taken = 0;

            foreach (DbInventoryItem item in resources)
            {
                if (taken >= max)
                    break;

                int count = Math.Max(1, item.Count);
                int take = Math.Min(count, max - taken);

                if (take >= count)
                    player.Inventory.RemoveItem(item);
                else
                    player.Inventory.RemoveCountFromStack(item, take);

                taken += take;
            }

            return taken;
        }

        public static void CollectFromCamp(GamePlayer player, GameSupplyCamp camp)
        {
            if (player == null || camp == null)
                return;

            if (player.Realm == eRealm.None || camp.Realm != player.Realm)
            {
                SendMessage(player, $"{camp.CampName} is not held by your realm.");
                return;
            }

            lock (_lock)
            {
                DbFrontierResourceStorage storage = KeepReforgeService.GetCampResourceStorage(camp);

                if (GetTotal(storage) <= 0)
                {
                    SendMessage(player, $"{camp.CampName} has no resources to collect.");
                    return;
                }

                int carryCap = KeepReforgeService.GetFrontierResourceCarryCap(player);
                int[] collected = new int[ResourceRealms.Length];
                int total = 0;

                for (int i = 0; i < ResourceRealms.Length; i++)
                {
                    eRealm realm = ResourceRealms[i];
                    EFrontierResource kind = KeepReforgeService.GetFrontierResourceKind(realm);
                    int amount = Math.Min(GetCount(storage, realm), carryCap - KeepReforgeService.GetCarriedFrontierResourceCount(player, kind));

                    if (amount <= 0 || !KeepReforgeService.TryGiveFrontierResource(player, kind, amount, out int given) || given <= 0)
                        continue;

                    SetCount(storage, realm, GetCount(storage, realm) - given);
                    collected[i] = given;
                    total += given;
                }

                if (total <= 0)
                {
                    SendMessage(player, $"You cannot carry any of the resources stored at {camp.CampName}.");
                    return;
                }

                Save(storage);
                KeepReforgeService.RecordCampCollection(player, camp, collected[0], collected[1], collected[2]);
                SendMessage(player, $"You collect {total} resources from {camp.CampName}: {KeepReforgeService.FormatResourceCounts(collected[0], collected[1], collected[2])}. The camp still holds {GetTotal(storage)}/{GetCampCapacity()} resources.");
            }
        }

        public static ReforgeAccessLevel GetReforgeAccess(AbstractGameKeep keep)
        {
            if (!IsStorageKeep(keep))
                return ReforgeAccessLevel.Nobody;

            lock (_lock)
            {
                return (ReforgeAccessLevel) KeepReforgeService.GetKeepResourceStorage(keep).ReforgeAccess;
            }
        }

        public static void SetReforgeAccess(AbstractGameKeep keep, ReforgeAccessLevel level)
        {
            if (!IsStorageKeep(keep))
                return;

            lock (_lock)
            {
                DbFrontierResourceStorage storage = KeepReforgeService.GetKeepResourceStorage(keep);

                if (storage.ReforgeAccess == (int) level)
                    return;

                storage.ReforgeAccess = (int) level;
                Save(storage);
            }
        }

        public static bool CanUseForReforge(GamePlayer player, AbstractGameKeep keep)
        {
            if (player == null || !IsStorageKeep(keep) || keep.Realm != player.Realm || keep.Guild == null)
                return false;

            return GetReforgeAccess(keep) switch
            {
                ReforgeAccessLevel.Public => true,
                ReforgeAccessLevel.Guild => player.Guild == keep.Guild,
                _ => false,
            };
        }

        public static int GetKeepRealmCount(AbstractGameKeep keep, eRealm resourceRealm)
        {
            if (!IsStorageKeep(keep))
                return 0;

            lock (_lock)
            {
                return GetCount(KeepReforgeService.GetKeepResourceStorage(keep), resourceRealm);
            }
        }

        public static int ConsumeKeepRealm(AbstractGameKeep keep, eRealm resourceRealm, int max)
        {
            if (!IsStorageKeep(keep) || max <= 0)
                return 0;

            lock (_lock)
            {
                DbFrontierResourceStorage storage = KeepReforgeService.GetKeepResourceStorage(keep);
                int consumed = Math.Min(GetCount(storage, resourceRealm), max);

                if (consumed <= 0)
                    return 0;

                SetCount(storage, resourceRealm, GetCount(storage, resourceRealm) - consumed);
                Save(storage);
                return consumed;
            }
        }

        private static int Add(DbFrontierResourceStorage storage, eRealm resourceRealm, int amount, int capacity)
        {
            if (storage == null || amount <= 0 || Array.IndexOf(ResourceRealms, resourceRealm) < 0)
                return 0;

            int accepted = Math.Min(amount, capacity - GetTotal(storage));

            if (accepted <= 0)
                return 0;

            SetCount(storage, resourceRealm, GetCount(storage, resourceRealm) + accepted);
            Save(storage);
            return accepted;
        }

        private static int Deposit(GamePlayer player, DbInventoryItem item, DbFrontierResourceStorage storage, int capacity)
        {
            eRealm resourceRealm = KeepReforgeService.GetFrontierResourceRealm(item);

            if (storage == null || player?.Inventory == null || Array.IndexOf(ResourceRealms, resourceRealm) < 0)
                return 0;

            int count = Math.Max(1, item.Count);
            int accepted = Math.Min(count, capacity - GetTotal(storage));

            if (accepted <= 0)
                return 0;

            bool removed = accepted >= count ? player.Inventory.RemoveItem(item) : player.Inventory.RemoveCountFromStack(item, accepted);

            if (!removed)
                return 0;

            SetCount(storage, resourceRealm, GetCount(storage, resourceRealm) + accepted);
            Save(storage);
            return accepted;
        }

        private static int ConsumeLargestFirst(DbFrontierResourceStorage storage, int max, FrontierResourceReceipt receipt)
        {
            if (storage == null || max <= 0)
                return 0;

            int consumed = 0;
            int[] taken = new int[ResourceRealms.Length];

            while (consumed < max)
            {
                eRealm largest = ResourceRealms[0];

                foreach (eRealm realm in ResourceRealms)
                {
                    if (GetCount(storage, realm) > GetCount(storage, largest))
                        largest = realm;
                }

                int count = GetCount(storage, largest);

                if (count <= 0)
                    break;

                SetCount(storage, largest, count - 1);
                taken[Array.IndexOf(ResourceRealms, largest)]++;
                consumed++;
            }

            if (consumed > 0)
            {
                Save(storage);
                receipt?.Debits.Add((storage, taken));
            }

            return consumed;
        }

        private static int GetTotal(DbFrontierResourceStorage storage)
        {
            return storage == null ? 0 : storage.AlbionResources + storage.MidgardResources + storage.HiberniaResources;
        }

        private static int GetCount(DbFrontierResourceStorage storage, eRealm realm)
        {
            if (storage == null)
                return 0;

            return realm switch
            {
                eRealm.Albion => storage.AlbionResources,
                eRealm.Midgard => storage.MidgardResources,
                eRealm.Hibernia => storage.HiberniaResources,
                _ => 0,
            };
        }

        private static void SetCount(DbFrontierResourceStorage storage, eRealm realm, int value)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    storage.AlbionResources = value;
                    break;
                case eRealm.Midgard:
                    storage.MidgardResources = value;
                    break;
                case eRealm.Hibernia:
                    storage.HiberniaResources = value;
                    break;
            }
        }

        private static void Save(DbFrontierResourceStorage storage)
        {
            storage.LastUpdated = DateTime.UtcNow;
            GameServer.Database.SaveObject(storage);
        }

        private static void SendMessage(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
