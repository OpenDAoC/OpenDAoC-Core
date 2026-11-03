using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// NPC that returns vault and consignment items lost when a house was repossessed.
    /// Items from vaults still active on the player's current house are excluded.
    /// </summary>
    [NPCGuildScript("House Vault Recovery")]
    public class HouseVaultRecovery : GameNPC, IGameInventoryObject
    {
        private const int VAULT_SLOT_COUNT  = HousingConstants.VaultSize; // 100
        private const int MAX_VAULTS        = 8;
        private const int CM_PAGE           = MAX_VAULTS;      // sentinel: personal consignment page
        private const int GUILD_PAGE_OFFSET = 100;             // guild vault pages start at 100
        private const int GUILD_CM_PAGE     = GUILD_PAGE_OFFSET + MAX_VAULTS;  // guild consignment
        private const string PAGE_PROP  = "HouseVaultRecovery_Page";

        protected readonly Dictionary<string, GamePlayer> _observers = [];
        private readonly Lock _lock = new();
        public Lock Lock => _lock;
        private readonly PlayerItemCache _itemCache;

        public HouseVaultRecovery()
        {
            _itemCache = new PlayerItemCache(this);
        }

        public virtual eInventorySlot FirstClientSlot => eInventorySlot.HousingInventory_First;
        public virtual eInventorySlot LastClientSlot  => eInventorySlot.HousingInventory_Last;
        public virtual int FirstDbSlot => (int) eInventorySlot.HouseVault_First;
        public virtual int LastDbSlot  => (int) eInventorySlot.HouseVault_Last;

        // ─── Interact ────────────────────────────────────────────────────────────

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            player.ActiveInventoryObject?.RemoveObserver(player);
            TurnTo(player, 500);

            List<DbInventoryItem> allItems = _itemCache.GetItems(player);
            HashSet<string> guildIDs = GetGuildIDs(player);
            Dictionary<int, List<DbInventoryItem>> byPage = GroupByPage(allItems, guildIDs);

            if (byPage.Count == 0)
            {
                SayTo(player, "I have no items belonging to you.");
                return true;
            }

            string intro = IsGuildLeader(player)
                ? $"Greetings {player.Name}.\nI found items from your personal house and your guild house."
                : $"Greetings {player.Name}.\nI found items that once belonged to your lost house.";

            int firstPage = byPage.Keys.Min();
            player.TempProperties.SetProperty(PAGE_PROP, firstPage);

            player.ActiveInventoryObject = new RecoveryPageVault(this, VaultIndexForPage(firstPage));
            AddObserver(player);
            player.Out.SendMessage(BuildPageMenu(byPage, intro), eChatType.CT_Say, eChatLoc.CL_PopupWindow);
            player.Out.SendInventoryItemsUpdate(BuildDisplayForPage(allItems, firstPage, guildIDs), eInventoryWindowType.HouseVault);
            return true;
        }

        // ─── WhisperReceive ───────────────────────────────────────────────────────

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player || player.ActiveInventoryObject is not RecoveryPageVault rvp || rvp._npc != this)
                return false;

            int requestedPage = ParsePageFromWhisper(text);

            if (requestedPage < 0)
                return false;

            List<DbInventoryItem> allItems = _itemCache.GetItems(player);
            HashSet<string> guildIDs = GetGuildIDs(player);
            Dictionary<int, List<DbInventoryItem>> byPage = GroupByPage(allItems, guildIDs);

            if (!byPage.ContainsKey(requestedPage))
            {
                player.Out.SendMessage("That section is empty.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            player.TempProperties.SetProperty(PAGE_PROP, requestedPage);
            player.ActiveInventoryObject = new RecoveryPageVault(this, VaultIndexForPage(requestedPage));
            player.Out.SendInventoryItemsUpdate(BuildDisplayForPage(allItems, requestedPage, guildIDs), eInventoryWindowType.HouseVault);
            return true;
        }

        // ─── IGameInventoryObject ────────────────────────────────────────────────

        public virtual string GetOwner(GamePlayer player) => player?.InternalID ?? string.Empty;

        /// <summary>
        /// Orphaned vault and consignment items for this player (and their guild if they are the leader).
        /// Personal items are filtered against the personal house's active vaults; guild items against
        /// the guild house's active vaults — independently, so one house having all 8 vaults does not
        /// hide items from the other.
        /// </summary>
        public virtual IEnumerable<DbInventoryItem> GetDbItems(GamePlayer player)
        {
            if (player == null)
                return [];

            WhereClause vaultRange = DB.Column("SlotPosition").IsGreaterOrEqualTo((int) eInventorySlot.HouseVault_First)
                .And(DB.Column("SlotPosition").IsLessOrEqualTo((int) eInventorySlot.HouseVault_Last));

            WhereClause consignmentRange = DB.Column("SlotPosition").IsGreaterOrEqualTo((int) eInventorySlot.Consignment_First)
                .And(DB.Column("SlotPosition").IsLessOrEqualTo((int) eInventorySlot.Consignment_Last))
                .And(DB.Column("OwnerLot").IsEqualTo(0));

            WhereClause personalFilter = DB.Column("OwnerID").IsEqualTo(player.InternalID)
                .And(vaultRange.Or(consignmentRange));

            // Personal items filtered against personal house active slots only.
            HashSet<int> personalActiveSlots = GetActiveVaultSlotsForHouse(HouseMgr.GetHouseByCharacterIds([player.InternalID]));
            IList<DbInventoryItem> personalCandidates = DOLDB<DbInventoryItem>.SelectObjects(personalFilter);
            IEnumerable<DbInventoryItem> personalItems = personalActiveSlots.Count > 0
                ? personalCandidates.Where(item => !personalActiveSlots.Contains(item.SlotPosition))
                : personalCandidates;

            if (!IsGuildLeader(player))
                return personalItems;

            // Guild items filtered against guild house active slots only.
            WhereClause guildFilter = DB.Column("OwnerID").IsEqualTo(player.Guild.GuildID)
                .And(vaultRange.Or(consignmentRange));

            House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
            HashSet<int> guildActiveSlots = guildHouse != null && guildHouse.OwnerID == player.Guild.GuildID
                ? GetActiveVaultSlotsForHouse(guildHouse)
                : [];
            IList<DbInventoryItem> guildCandidates = DOLDB<DbInventoryItem>.SelectObjects(guildFilter);
            IEnumerable<DbInventoryItem> guildItems = guildActiveSlots.Count > 0
                ? guildCandidates.Where(item => !guildActiveSlots.Contains(item.SlotPosition))
                : guildCandidates;

            return personalItems.Concat(guildItems);
        }

        /// <summary>Returns the display inventory for the player's current page.</summary>
        public virtual Dictionary<int, DbInventoryItem> GetClientInventory(GamePlayer player)
        {
            int page = player.TempProperties.GetProperty(PAGE_PROP, 0);
            List<DbInventoryItem> allItems = _itemCache.GetItems(player);
            return BuildDisplayForPage(allItems, page, GetGuildIDs(player));
        }

        /// <summary>
        /// Only allows moving items out of the recovery window; depositing is blocked.
        /// </summary>
        public virtual bool CanHandleMove(GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot)
        {
            return player != null
                && player.ActiveInventoryObject is RecoveryPageVault rvp && rvp._npc == this
                && GameInventoryObjectExtensions.IsHousingInventorySlot(fromClientSlot);
        }

        /// <summary>
        /// Moves an item from the recovery window into the player's backpack.
        /// </summary>
        public virtual bool MoveItem(GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, ushort itemCount)
        {
            if (!CanHandleMove(player, fromClientSlot, toClientSlot))
                return false;

            lock (Lock)
            {
                try
                {
                    player.Inventory.Lock.Enter();

                    if (player.ActiveInventoryObject is not RecoveryPageVault ept || ept._npc != this)
                    {
                        player.Out.SendInventoryItemsUpdate(null);
                        return false;
                    }

                    // Re-fetch under both locks to prevent item duplication from rapid clicks.
                    int page = player.TempProperties.GetProperty(PAGE_PROP, 0);
                    List<DbInventoryItem> freshItems = _itemCache.Refresh(player);
                    Dictionary<int, DbInventoryItem> realInventory = BuildRealInventoryForPage(freshItems, page, GetGuildIDs(player));

                    if (!realInventory.TryGetValue((int) fromClientSlot, out DbInventoryItem sourceItem))
                        return false;

                    if (toClientSlot is eInventorySlot.GeneralHousing)
                    {
                        toClientSlot = sourceItem.IsStackable
                            ? player.Inventory.FindFirstPartiallyFullSlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack, sourceItem)
                            : player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    }

                    if (!player.Inventory.CheckItemsBeforeMovingFromOrToExternalInventory(sourceItem, null, fromClientSlot, toClientSlot, itemCount))
                        return false;

                    int previousDbSlot = sourceItem.SlotPosition;
                    string previousOwnerId = sourceItem.OwnerID;

                    if (!player.Inventory.AddItemWithoutDbAddition(toClientSlot, sourceItem))
                        return false;

                    OnRemoveItem(player, sourceItem, previousDbSlot);
                    player.Inventory.OnItemMove(sourceItem, null, fromClientSlot, toClientSlot);
                    player.Inventory.SaveIntoDatabase(player.InternalID);
                    VaultItemCacheManager.InvalidateOwner(previousOwnerId);

                    IDictionary<int, DbInventoryItem> updatedItems = new Dictionary<int, DbInventoryItem>
                    {
                        [(int) fromClientSlot] = null,
                        [(int) toClientSlot]   = sourceItem,
                    };

                    GameInventoryObjectExtensions.NotifyObservers(player, _observers, updatedItems);
                }
                finally
                {
                    if (player.Inventory.Lock.IsHeldByCurrentThread)
                        player.Inventory.Lock.Exit();
                }
            }

            return true;
        }

        public virtual bool OnAddItem(GamePlayer player, DbInventoryItem item, int previousSlot) => true;

        /// <summary>
        /// For consignment items: clears SellPrice/OwnerLot and removes from MarketCache.
        /// </summary>
        public virtual bool OnRemoveItem(GamePlayer player, DbInventoryItem item, int previousSlot)
        {
            if (previousSlot >= (int) eInventorySlot.Consignment_First &&
                previousSlot <= (int) eInventorySlot.Consignment_Last)
            {
                MarketCache.RemoveItem(item);
                item.SellPrice = 0;
                item.OwnerLot  = 0;
            }

            return true;
        }

        public virtual bool OnMoveItem(GamePlayer player, DbInventoryItem firstItem, int previousFirstSlot, DbInventoryItem secondItem, int previousSecondSlot) => true;
        public virtual void OnItemManipulationError(GamePlayer player) { }
        public virtual bool SetSellPrice(GamePlayer player, eInventorySlot clientSlot, uint sellPrice) => false;
        public virtual bool SearchInventory(GamePlayer player, MarketSearch.SearchData searchData) => false;

        public virtual void AddObserver(GamePlayer player)
        {
            if (player != null)
                _observers.TryAdd(player.Name, player);
        }

        public virtual void RemoveObserver(GamePlayer player)
        {
            if (player != null)
                _observers.Remove(player.Name);
        }

        // ─── NPC setup ───────────────────────────────────────────────────────────

        public override bool AddToWorld()
        {
            SetOwnBrain(new BlankBrain());
            return base.AddToWorld();
        }

        // ─── Private helpers ─────────────────────────────────────────────────────

        /// <summary>
        /// Builds the popup menu listing only non-empty pages, split into Personal and Guild sections.
        /// </summary>
        private static string BuildPageMenu(Dictionary<int, List<DbInventoryItem>> byPage, string intro)
        {
            var sb = new StringBuilder();
            sb.Append(intro);

            var personalPages = byPage.Keys.Where(p => p < GUILD_PAGE_OFFSET).OrderBy(p => p).ToList();
            var guildPages    = byPage.Keys.Where(p => p >= GUILD_PAGE_OFFSET).OrderBy(p => p).ToList();

            if (personalPages.Count > 0)
            {
                sb.Append("\n\nPersonal:");
                foreach (int page in personalPages)
                {
                    sb.Append(page == CM_PAGE
                        ? "\n[Consignment]"
                        : $"\n[Vault {page + 1}]");
                }
            }

            if (guildPages.Count > 0)
            {
                sb.Append("\n\nGuild:");
                foreach (int page in guildPages)
                {
                    int localPage = page - GUILD_PAGE_OFFSET;
                    sb.Append(page == GUILD_CM_PAGE
                        ? "\n[Guild Consignment]"
                        : $"\n[Guild Vault {localPage + 1}]");
                }
            }

            return sb.ToString();
        }

        /// <summary>Parses a whisper text to a page index, or -1 if unrecognised.</summary>
        private static int ParsePageFromWhisper(string text)
        {
            if (text.Equals("Consignment", StringComparison.OrdinalIgnoreCase))
                return CM_PAGE;

            if (text.Equals("Guild Consignment", StringComparison.OrdinalIgnoreCase))
                return GUILD_CM_PAGE;

            for (int i = 1; i <= MAX_VAULTS; i++)
            {
                if (text.Equals($"Vault {i}", StringComparison.OrdinalIgnoreCase))
                    return i - 1;

                if (text.Equals($"Guild Vault {i}", StringComparison.OrdinalIgnoreCase))
                    return GUILD_PAGE_OFFSET + i - 1;
            }

            return -1;
        }

        /// <summary>
        /// Groups items by page key. Personal items use keys 0–7 (vaults) and CM_PAGE (consignment).
        /// Guild items use keys GUILD_PAGE_OFFSET+0 … GUILD_PAGE_OFFSET+7 and GUILD_CM_PAGE.
        /// The <paramref name="guildIDs"/> set identifies which OwnerID values are guild-owned.
        /// </summary>
        private static Dictionary<int, List<DbInventoryItem>> GroupByPage(
            IEnumerable<DbInventoryItem> items, HashSet<string> guildIDs)
        {
            var result = new Dictionary<int, List<DbInventoryItem>>();

            foreach (DbInventoryItem item in items)
            {
                bool isGuild = guildIDs.Contains(item.OwnerID);
                int page = GetPageForSlot(item.SlotPosition, isGuild);

                if (page < 0)
                    continue;

                if (!result.TryGetValue(page, out List<DbInventoryItem> list))
                {
                    list = [];
                    result[page] = list;
                }

                list.Add(item);
            }

            return result;
        }

        /// <summary>Maps a DB slot to a page key, applying guild offset when isGuild is true.</summary>
        private static int GetPageForSlot(int slotPosition, bool isGuild = false)
        {
            int offset = isGuild ? GUILD_PAGE_OFFSET : 0;

            if (slotPosition >= (int) eInventorySlot.HouseVault_First &&
                slotPosition <= (int) eInventorySlot.HouseVault_Last)
                return offset + (slotPosition - (int) eInventorySlot.HouseVault_First) / VAULT_SLOT_COUNT;

            if (slotPosition >= (int) eInventorySlot.Consignment_First &&
                slotPosition <= (int) eInventorySlot.Consignment_Last)
                return isGuild ? GUILD_CM_PAGE : CM_PAGE;

            return -1;
        }

        /// <summary>Returns the first DB slot for a page key (strips guild offset).</summary>
        private static int PageFirstDbSlot(int page)
        {
            int localPage = page >= GUILD_PAGE_OFFSET ? page - GUILD_PAGE_OFFSET : page;
            return localPage == CM_PAGE
                ? (int) eInventorySlot.Consignment_First
                : (int) eInventorySlot.HouseVault_First + VAULT_SLOT_COUNT * localPage;
        }

        /// <summary>Returns the vault Index (0-based) used for the window title for a given page key.</summary>
        private static int VaultIndexForPage(int page)
        {
            int localPage = page >= GUILD_PAGE_OFFSET ? page - GUILD_PAGE_OFFSET : page;
            return localPage == CM_PAGE ? 0 : localPage;
        }

        /// <summary>
        /// Maps items for the given page key to client slots, preserving their original layout.
        /// </summary>
        private static Dictionary<int, DbInventoryItem> BuildRealInventoryForPage(
            IEnumerable<DbInventoryItem> allItems, int page, HashSet<string> guildIDs)
        {
            int firstDbSlot = PageFirstDbSlot(page);
            var result = new Dictionary<int, DbInventoryItem>();

            foreach (DbInventoryItem item in allItems)
            {
                bool isGuild = guildIDs.Contains(item.OwnerID);
                if (GetPageForSlot(item.SlotPosition, isGuild) != page)
                    continue;

                int clientSlot = (int) eInventorySlot.HousingInventory_First
                               + (item.SlotPosition - firstDbSlot);
                result[clientSlot] = item;
            }

            return result;
        }

        /// <summary>
        /// Like BuildRealInventoryForPage, but returns SellPrice=0 copies for consignment items
        /// so the client does not append "[Price]" to item names.
        /// </summary>
        private static Dictionary<int, DbInventoryItem> BuildDisplayForPage(
            IEnumerable<DbInventoryItem> allItems, int page, HashSet<string> guildIDs)
        {
            Dictionary<int, DbInventoryItem> real = BuildRealInventoryForPage(allItems, page, guildIDs);

            if (page != CM_PAGE && page != GUILD_CM_PAGE)
                return real;

            var display = new Dictionary<int, DbInventoryItem>(real.Count);

            foreach (var (slot, item) in real)
            {
                if (item.SellPrice > 0)
                {
                    DbInventoryItem copy = (DbInventoryItem) item.Clone();
                    copy.SellPrice = 0;
                    display[slot] = copy;
                }
                else
                {
                    display[slot] = item;
                }
            }

            return display;
        }

        /// <summary>
        /// Returns the DB slot positions occupied by vaults currently installed in a single house.
        /// </summary>
        private static HashSet<int> GetActiveVaultSlotsForHouse(House house)
        {
            var activeSlots = new HashSet<int>();

            if (house == null)
                return activeSlots;

            var vaultHookpoints = DOLDB<DbHouseHookPointItem>.SelectObjects(
                DB.Column("HouseNumber").IsEqualTo(house.HouseNumber)
            );

            foreach (DbHouseHookPointItem hp in vaultHookpoints)
            {
                if (!House.IsHouseVaultTemplate(hp.ItemTemplateID))
                    continue;

                int firstSlot = (int) eInventorySlot.HouseVault_First + VAULT_SLOT_COUNT * hp.Index;

                for (int slot = firstSlot; slot < firstSlot + VAULT_SLOT_COUNT; slot++)
                    activeSlots.Add(slot);
            }

            return activeSlots;
        }

        private static bool IsGuildLeader(GamePlayer player)
            => player.Guild != null && player.Guild.HasRank(player, Guild.eRank.Leader);

        /// <summary>Returns the set of OwnerIDs that represent the player's guild (empty if not a guild leader).</summary>
        private static HashSet<string> GetGuildIDs(GamePlayer player)
            => IsGuildLeader(player) ? [player.Guild.GuildID] : [];

        public bool TryGetItem(GamePlayer player, int slot, out DbInventoryItem item)
        {
            // Not implemented.
            item = null;
            return false;
        }

        /// <summary>
        /// Per-player item cache with a 30-second expiry timer, mirroring GameVault.ItemCache.
        /// Each player gets their own cached list; it is refreshed on first access after expiry
        /// and force-refreshed (Refresh) after a MoveItem to keep the display consistent.
        /// </summary>
        private sealed class PlayerItemCache
        {
            private const int EXPIRES_AFTER = 30_000; // 30 s — same as GameVault.ItemCache

            private readonly HouseVaultRecovery _npc;
            private readonly Dictionary<string, List<DbInventoryItem>> _items = [];
            private readonly Dictionary<string, ECSGameTimer> _timers = [];

            public PlayerItemCache(HouseVaultRecovery npc) { _npc = npc; }

            /// <summary>Returns cached items, fetching from DB only when the cache is cold.</summary>
            public List<DbInventoryItem> GetItems(GamePlayer player)
            {
                lock (_npc.Lock)
                {
                    if (_items.TryGetValue(player.InternalID, out var cached))
                    {
                        _timers[player.InternalID].Start(EXPIRES_AFTER); // extend expiry
                        return cached;
                    }

                    return FetchAndStore(player);
                }
            }

            /// <summary>Forces a DB re-fetch and updates the cache — used after MoveItem.</summary>
            public List<DbInventoryItem> Refresh(GamePlayer player)
            {
                lock (_npc.Lock)
                    return FetchAndStore(player);
            }

            private List<DbInventoryItem> FetchAndStore(GamePlayer player)
            {
                // Must be called under _npc.Lock.
                string id = player.InternalID;
                var fetched = _npc.GetDbItems(player).ToList();
                _items[id] = fetched;

                if (!_timers.TryGetValue(id, out var timer))
                {
                    timer = new ECSGameTimer(_npc);
                    timer.Callback = _ =>
                    {
                        lock (_npc.Lock) { Evict(id); }
                        return 0;
                    };
                    _timers[id] = timer;
                }

                timer.Start(EXPIRES_AFTER);
                return fetched;
            }

            private void Evict(string id)
            {
                // Must be called under _npc.Lock.
                _items.Remove(id);
                if (_timers.Remove(id, out var t))
                    t.Stop();
            }
        }

        /// <summary>
        /// Proxy that exposes the correct vault index to the packet layer so the client
        /// shows "House Vault N" instead of "House Vault 0" in the window title.
        /// All calls are forwarded to the owning NPC.
        /// </summary>
        private sealed class RecoveryPageVault : GameVault
        {
            internal readonly HouseVaultRecovery _npc;

            public RecoveryPageVault(HouseVaultRecovery npc, int pageIndex)
            {
                _npc = npc;
                Index = pageIndex;
            }

            public override string GetOwner(GamePlayer player = null)                                                     => _npc.GetOwner(player);
            public override IEnumerable<DbInventoryItem> GetDbItems(GamePlayer player)                                    => _npc.GetDbItems(player);
            public override Dictionary<int, DbInventoryItem> GetClientInventory(GamePlayer player)                        => _npc.GetClientInventory(player);
            public override bool CanHandleMove(GamePlayer player, eInventorySlot from, eInventorySlot to)                 => _npc.CanHandleMove(player, from, to);
            public override bool MoveItem(GamePlayer player, eInventorySlot from, eInventorySlot to, ushort count)        => _npc.MoveItem(player, from, to, count);
            public override bool OnAddItem(GamePlayer player, DbInventoryItem item, int prev)                             => _npc.OnAddItem(player, item, prev);
            public override bool OnRemoveItem(GamePlayer player, DbInventoryItem item, int prev)                          => _npc.OnRemoveItem(player, item, prev);
            public override bool OnMoveItem(GamePlayer player, DbInventoryItem a, int ap, DbInventoryItem b, int bp)      => _npc.OnMoveItem(player, a, ap, b, bp);
            public override void OnItemManipulationError(GamePlayer player)                                               => _npc.OnItemManipulationError(player);
            public override bool SetSellPrice(GamePlayer player, eInventorySlot slot, uint price)                        => _npc.SetSellPrice(player, slot, price);
            public override void AddObserver(GamePlayer player)                                                           => _npc.AddObserver(player);
            public override void RemoveObserver(GamePlayer player)                                                        => _npc.RemoveObserver(player);
        }
    }
}
