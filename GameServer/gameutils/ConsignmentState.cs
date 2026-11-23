using System.Collections.Generic;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Logging;
using DOL.GS.Services;

namespace DOL.GS
{
    public class ConsignmentState : ECSGameTimerWrapperBase
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int EXPIRES_AFTER = 30000;

        private readonly string _ownerId;
        private readonly Dictionary<string, GamePlayer> _observers = new();
        private readonly Dictionary<string, GamePlayer> _webObservers = new(); // BT UI viewers, notified via SignalR.
        private readonly Lock _lock = new();
        private long _money;
        private bool _moneyLoaded;
        private bool _isDisposed;

        public ConsignmentState(string ownerId) : base(null)
        {
            _ownerId = ownerId;
        }

        public void AddObserver(GamePlayer player)
        {
            lock (_lock)
            {
                _observers.TryAdd(player.Name, player);
            }
        }

        public void RemoveObserver(GamePlayer player)
        {
            lock (_lock)
            {
                _observers.Remove(player.Name);
            }
        }

        public void AddWebObserver(GamePlayer player)
        {
            lock (_lock)
            {
                _webObservers.TryAdd(player.Name, player);
            }
        }

        public void RemoveWebObserver(GamePlayer player)
        {
            lock (_lock)
            {
                _webObservers.Remove(player.Name);
            }
        }

        public void NotifyItemUpdate(GamePlayer player, GameConsignmentMerchant merchant, int clientSlot, DbInventoryItem item)
        {
            ConsignmentState newState = null;

            lock (_lock)
            {
                if (!_isDisposed)
                {
                    Dictionary<int, DbInventoryItem> updatedItems = new() { { clientSlot, item } };
                    GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                    NotifyWebObservers(merchant, updatedItems);
                    return;
                }

                newState = ConsignmentStateManager.GetState(_ownerId);
            }

            newState?.NotifyItemUpdate(player, merchant, clientSlot, item);
        }

        public void WithdrawMoney(GamePlayer player, GameConsignmentMerchant consignmentMerchant)
        {
            WithdrawMoney(player, consignmentMerchant, 0);
        }

        // Withdraws up to requestedAmount from the merchant, or all of it when requestedAmount is <= 0.
        // Returns the amount actually withdrawn.
        public long WithdrawMoney(GamePlayer player, GameConsignmentMerchant consignmentMerchant, long requestedAmount)
        {
            lock (_lock)
            {
                if (!EnsureMoneyLoaded())
                {
                    ChatUtil.SendErrorMessage(player, "Merchant data could not be loaded. Please try removing and re-adding the merchant.");
                    return 0;
                }

                DbHouseConsignmentMerchant merchantRow = LoadMerchantBalance();
                long totalMoney = merchantRow?.Money ?? 0;
                if (totalMoney <= 0)
                    return 0;

                long amount = requestedAmount <= 0 || requestedAmount >= totalMoney ? totalMoney : requestedAmount;
                long remaining = totalMoney - amount;
                merchantRow.Money = remaining;
                GameClient client = player.Client;
                bool useBountyPoints = ServerProperties.Properties.CONSIGNMENT_USE_BP;
                bool settled = useBountyPoints
                    ? player.TrySettleBountyPoints(amount, [merchantRow])
                    : player.TrySettleMoney(amount, EMoneySource.ConsignmentMerchant, default, consignmentMerchant, [merchantRow], []);
                if (!settled)
                {
                    ChatUtil.SendErrorMessage(player, "The merchant withdrawal could not be completed.");
                    return 0;
                }

                _money = remaining;
                if (useBountyPoints)
                    player.Out.SendMessage($"You withdraw {amount} BountyPoints from your Merchant.", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                else
                {
                    ChatUtil.SendMerchantMessage(client, "GameMerchant.OnPlayerWithdraw", Money.GetString(amount));
                    InventoryLogging.LogInventoryAction(consignmentMerchant, player, eInventoryActionType.Merchant, amount);
                }

				AuditLogService.Record(player, AuditLogService.ConsignmentMerchantMoneyWithdrawn, new
				{
					player = AuditLogService.SnapshotPlayer(player),
					houseNumber = consignmentMerchant.HouseNumber,
					house = AuditLogService.SnapshotHouse(consignmentMerchant.CurrentHouse),
					amount,
					remaining,
					currency = ServerProperties.Properties.CONSIGNMENT_USE_BP ? "BountyPoints" : "Money"
				});

                if (ServerProperties.Properties.MARKET_ENABLE_LOG && log.IsDebugEnabled)
                    log.DebugFormat($"CM: [{client.Player.Name}:{client.Account.Name}] withdraws {amount} from CM on lot {consignmentMerchant.HouseNumber}.");

                client.Out.SendConsignmentMerchantMoney(remaining);
                return amount;
            }
        }

        private DbHouseConsignmentMerchant LoadMerchantBalance()
        {
            var rows = DOLDB<DbHouseConsignmentMerchant>.SelectObjects(DB.Column("OwnerID").IsEqualTo(_ownerId));
            return rows.Count == 1 ? rows[0] : null;
        }

        private bool EnsureMoneyLoaded()
        {
            if (_moneyLoaded)
                return true;

            DbHouseConsignmentMerchant houseCm = LoadMerchantBalance();

            if (houseCm == null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Failed to load money for CM owner {_ownerId}. DB object not found.");

                return false;
            }

            _money = houseCm.Money;
            _moneyLoaded = true;
            return true;
        }

        public long GetTotalMoney()
        {
            ConsignmentState newState = null;

            lock (_lock)
            {
                if (!_isDisposed)
                    return !EnsureMoneyLoaded() ? 0 : _money;

                newState = ConsignmentStateManager.GetState(_ownerId);
            }

            return newState?.GetTotalMoney() ?? 0;
        }

        public void AddMoney(long amount)
        {
            ConsignmentState newState = null;

            lock (_lock)
            {
                if (!_isDisposed)
                {
                    if (!EnsureMoneyLoaded())
                        return;

                    _money += amount;

                    DbHouseConsignmentMerchant houseCm = DOLDB<DbHouseConsignmentMerchant>.SelectObject(DB.Column("OwnerID").IsEqualTo(_ownerId));

                    if (houseCm != null)
                    {
                        houseCm.Money = _money;
                        GameServer.Database.SaveObject(houseCm);
                    }

                    return;
                }

                newState = ConsignmentStateManager.GetState(_ownerId);
            }

            newState?.AddMoney(amount);
        }

        public void SetTotalMoney(long amount)
        {
            ConsignmentState newState = null;

            lock (_lock)
            {
                if (!_isDisposed)
                {
                    if (!EnsureMoneyLoaded())
                        return;

                    _money = amount;

                    DbHouseConsignmentMerchant houseCm = DOLDB<DbHouseConsignmentMerchant>.SelectObject(DB.Column("OwnerID").IsEqualTo(_ownerId));

                    if (houseCm != null)
                    {
                        houseCm.Money = _money;
                        GameServer.Database.SaveObject(houseCm);
                    }

                    return;
                }

                newState = ConsignmentStateManager.GetState(_ownerId);
            }

            newState?.SetTotalMoney(amount);
        }

        public bool ProcessMoveItem(GamePlayer player, GameConsignmentMerchant merchant, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, ushort count)
        {
            ConsignmentState newState = null;

            lock (_lock)
            {
                if (!_isDisposed)
                {
                    Start(EXPIRES_AFTER);

                    if (fromClientSlot == toClientSlot)
                        return false;

                    if (GameInventoryObjectExtensions.IsHousingInventorySlot(fromClientSlot))
                    {
                        if (GameInventoryObjectExtensions.IsHousingInventorySlot(toClientSlot))
                        {
                            // Merchant -> Merchant.
                            if (merchant.HasPermissionToMove(player))
                            {
                                var updatedItems = GameInventoryObjectExtensions.MoveItemInternal(merchant, player, fromClientSlot, toClientSlot, count);

                                if (updatedItems.Count > 0)
                                {
                                    GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                                    NotifyWebObservers(merchant, updatedItems);
                                }
                            }
                            else
                                return false;
                        }
                        else
                        {
                            // Merchant -> Player.
                            player.Inventory.Lock.Enter();

                            try
                            {
                                DbInventoryItem toItem = player.Inventory.GetItem(toClientSlot);

                                if (toItem != null)
                                {
                                    player.Client.Out.SendMessage("You can only move an item to an empty slot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return false;
                                }

                                if (!merchant.HasPermissionToMove(player))
                                {
                                    // The move must be an attempt to buy.
                                    merchant.OnPlayerBuy(player, fromClientSlot, toClientSlot);
                                }
                                else if (player.TargetObject is not null and not MarketExplorer)
                                {
                                    var updatedItems = GameInventoryObjectExtensions.MoveItemInternal(merchant, player, fromClientSlot, toClientSlot, count);

                                    if (updatedItems.Count > 0)
                                    {
                                        GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                                        NotifyWebObservers(merchant, updatedItems);
                                    }
                                }
                                else
                                {
                                    player.Client.Out.SendMessage("You can't buy items from yourself!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    return false;
                                }
                            }
                            finally
                            {
                                player.Inventory.Lock.Exit();
                            }
                        }
                    }
                    else if (GameInventoryObjectExtensions.IsHousingInventorySlot(toClientSlot))
                    {
                        // Player -> Merchant.
                        if (merchant.HasPermissionToMove(player))
                        {
                            if (merchant.TryGetItem(player, (int) toClientSlot, out DbInventoryItem _))
                            {
                                player.Client.Out.SendMessage("You can only move an item to an empty slot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return false;
                            }

                            var updatedItems = GameInventoryObjectExtensions.MoveItemInternal(merchant, player, fromClientSlot, toClientSlot, count);

                            if (updatedItems.Count > 0)
                            {
                                GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                                NotifyWebObservers(merchant, updatedItems);
                            }
                        }
                        else
                            return false;
                    }

                    return true;
                }

                newState = ConsignmentStateManager.GetState(_ownerId);
            }

            return newState != null && newState.ProcessMoveItem(player, merchant, fromClientSlot, toClientSlot, count);
        }

        public void ProcessBuyItem(GamePlayer player, GameConsignmentMerchant merchant, bool usingMarketExplorer)
        {
            eInventorySlot fromClientSlot = player.TempProperties.GetProperty(GameConsignmentMerchant.CONSIGNMENT_BUY_ITEM, eInventorySlot.Invalid);
            player.TempProperties.RemoveProperty(GameConsignmentMerchant.CONSIGNMENT_BUY_ITEM);

            if (!TryPurchase(player, merchant, fromClientSlot, usingMarketExplorer, null, null, out string error))
                ChatUtil.SendErrorMessage(player, error);
        }

        internal bool TryPurchase(GamePlayer player, GameConsignmentMerchant merchant, eInventorySlot fromClientSlot,
            bool usingMarketExplorer, string expectedId, int? expectedPrice, out string error)
        {
            lock (_lock)
            {
                if (_isDisposed)
                {
                    ConsignmentState replacement = ConsignmentStateManager.GetState(_ownerId);
                    if (replacement != null && !ReferenceEquals(replacement, this))
                        return replacement.TryPurchase(player, merchant, fromClientSlot, usingMarketExplorer, expectedId, expectedPrice, out error);
                    error = "Merchant is unavailable.";
                    return false;
                }

                Start(EXPIRES_AFTER);
                error = "The listing is no longer available.";
                if (fromClientSlot == eInventorySlot.Invalid || !CharacterModeRules.CanUseSharedEconomy(player)
                    || !merchant.TryGetItem(player, (int)fromClientSlot, out DbInventoryItem listed)
                    || (expectedId != null && expectedId != listed.ObjectId))
                    return false;

                DbInventoryItem row = GameServer.Database.FindObjectByKey<DbInventoryItem>(listed.ObjectId);
                if (row == null || row.OwnerID != _ownerId || row.SlotPosition != listed.SlotPosition
                    || !row.IsTradable || row.SellPrice <= 0 || row.SellPrice != (expectedPrice ?? listed.SellPrice))
                    return false;

                int sellerCredit = row.SellPrice;
                long buyerCharge = Money.GetMarketPurchasePrice(sellerCredit,
                    usingMarketExplorer ? ServerProperties.Properties.MARKET_FEE_PERCENT : 0);
                DbHouseConsignmentMerchant merchantRow = LoadMerchantBalance();
                if (merchantRow == null || merchantRow.Money < 0 || merchantRow.Money > long.MaxValue - sellerCredit)
                    return false;

                lock (player.Inventory.Lock)
                {
                    eInventorySlot slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (slot == eInventorySlot.Invalid)
                    {
                        error = "Not enough inventory space.";
                        return false;
                    }
                    if (!player.Inventory.CheckItemsBeforeMovingFromOrToExternalInventory(row, null, fromClientSlot, slot, 0))
                        return false;

                    GameInventoryItem delivered = GameInventoryItem.Create(row);
                    delivered.TakeSnapshot();
                    if (!player.Inventory.AddItemWithoutDbAddition(slot, delivered))
                        return false;

                    delivered.OwnerLot = 0;
                    delivered.SellPrice = 0;
                    merchantRow.Money += sellerCredit;
                    bool useBountyPoints = ServerProperties.Properties.CONSIGNMENT_USE_BP;
                    bool settled = useBountyPoints
                        ? player.TrySettleBountyPoints(-buyerCharge, [delivered, merchantRow])
                        : player.TrySettleMoney(-buyerCharge, default, EMoneySink.ConsignmentPurchase, row, [delivered, merchantRow], []);
                    if (!settled)
                    {
                        player.Inventory.RemoveItemWithoutDbDeletion(delivered);
                        error = "The purchase could not be completed. Check your balance.";
                        return false;
                    }

                    _money = merchantRow.Money;
                    _moneyLoaded = true;
                    object itemSnapshot = AuditLogService.SnapshotItem(row);
                    merchant.OnRemoveItem(player, listed, row.SlotPosition);
                    player.Inventory.OnItemMove(delivered, null, fromClientSlot, slot);
                    ChatUtil.SendMerchantMessage(player, useBountyPoints ? "GameMerchant.OnPlayerBuy.BoughtBP" : "GameMerchant.OnPlayerBuy.Bought",
                        row.GetName(1, false), useBountyPoints ? buyerCharge.ToString() : Money.GetString(buyerCharge));
                    if (!useBountyPoints)
                        InventoryLogging.LogInventoryAction(player, merchant, eInventoryActionType.Merchant, buyerCharge);

                    Dictionary<int, DbInventoryItem> updatedItems = new() { [(int)fromClientSlot] = null, [(int)slot] = delivered };
                    GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                    NotifyWebObservers(merchant, updatedItems);
                    AuditLogService.Record(player, AuditLogService.HouseConsignmentItemBought, new
                    {
                        buyer = AuditLogService.SnapshotPlayer(player), houseNumber = merchant.HouseNumber,
                        sellerOwnerId = _ownerId, item = itemSnapshot, salePrice = sellerCredit, purchasePrice = buyerCharge,
                        currency = useBountyPoints ? "BountyPoints" : "Money", usingMarketExplorer
                    });
                }
                error = null;
                return true;
            }
        }

        protected override int OnTick(ECSGameTimer timer)
        {
            lock (_lock)
            {
                if (_isDisposed)
                    return 0;

                // Clean up observers that didn't remove themselves (quit without changing target).
                PruneInactiveObservers(_observers);
                PruneInactiveObservers(_webObservers);

                if (_observers.Count > 0 || _webObservers.Count > 0)
                    return EXPIRES_AFTER;

                _isDisposed = true;
                ConsignmentStateManager.RemoveState(_ownerId, this);
            }

            return 0;
        }

        // Removes observers whose player is no longer active, without mutating the dictionary mid-enumeration.
        private static void PruneInactiveObservers(Dictionary<string, GamePlayer> observers)
        {
            List<string> toRemove = null;

            foreach (var pair in observers)
            {
                if (pair.Value.ObjectState is not GameObject.eObjectState.Active)
                    (toRemove ??= new List<string>()).Add(pair.Key);
            }

            if (toRemove == null)
                return;

            foreach (string key in toRemove)
                observers.Remove(key);
        }

        // Pushes a BT UI partial update to every web viewer of this consignment merchant whenever an item changes.
        private void NotifyWebObservers(GameConsignmentMerchant merchant, IDictionary<int, DbInventoryItem> updatedItems)
        {
            if (merchant == null)
                return;

            List<GamePlayer> observers;

            lock (_lock)
            {
                if (_webObservers.Count == 0)
                    return;

                observers = new List<GamePlayer>(_webObservers.Values);
            }

            List<int> changedDbSlots = new(updatedItems.Count);

            foreach (int clientSlot in updatedItems.Keys)
            {
                if (GameInventoryObjectExtensions.IsHousingInventorySlot((eInventorySlot) clientSlot))
                    changedDbSlots.Add(clientSlot - (int) merchant.FirstClientSlot + merchant.FirstDbSlot);
            }

            if (changedDbSlots.Count == 0)
                return;

            foreach (GamePlayer observer in observers)
            {
                if (observer is BTPlayer btp)
                    btp.WebSocket.SendConsignmentMerchantUpdate(merchant, changedDbSlots);
            }
        }
    }
}
