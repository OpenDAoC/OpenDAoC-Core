using System.Collections.Generic;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Sells zone tomes for Veil Dust, the mainland keep forge resource, to players holding the
    /// <see cref="EStandingBonus.StandingMerchant"/> realm standing bonus. Prices live here rather
    /// than on the templates because those carry a coin price that is meaningless as a dust count,
    /// and they step up with how hard the zone is to explore. Nothing is bought back: this merchant
    /// never gives dust or coin for a player's items.
    /// </summary>
    public class GameVeilDustMerchant : GameItemCurrencyMerchant
    {
        /// <summary>Mainland and frontier zones.</summary>
        public const int BasePrice = 5;
        /// <summary>Frontier dungeons and the dragon zones.</summary>
        public const int HardZonePrice = 10;
        /// <summary>Summoner's Hall and Darkness Falls.</summary>
        public const int EpicZonePrice = 15;
        /// <summary>A respec stone.</summary>
        public const int RespecStonePrice = 75;
        /// <summary>A tinderbox.</summary>
        public const int TinderboxPrice = 3;
        /// <summary>A realm guard cloak.</summary>
        public const int GuardCloakPrice = 20;

        /// <summary>
        /// Future royal skins use this template namespace so their purchase gate cannot be
        /// bypassed by sending a merchant slot directly. No royal skins are stocked yet.
        /// </summary>
        public static bool IsRoyalRealmCosmetic(string templateId) =>
            templateId?.StartsWith("royal_realm_cosmetic_", System.StringComparison.Ordinal) == true;

        // Keyed by template id. The tomes name their zone only in free text, and the two Marfach
        // and Hall of the Corrupt ids are the classic and the newer zone copies. Anything sold
        // here but missing from this table costs BasePrice.
        private static readonly Dictionary<string, int> PriceOverrides = new(System.StringComparer.Ordinal)
        {
            ["zonetome_247"] = HardZonePrice, // Marfach Caverns
            ["zonetome_276"] = HardZonePrice, // Marfach Cavern
            ["zonetome_245"] = HardZonePrice, // Hall of the Corrupt
            ["zonetome_277"] = HardZonePrice, // Hall of the Corrupt
            ["zonetome_246"] = HardZonePrice, // Dodens Gruva
            ["zonetome_4"] = HardZonePrice,   // Dartmoor
            ["zonetome_116"] = HardZonePrice, // Malmohus
            ["zonetome_216"] = HardZonePrice, // Sheeroe Hills
            ["zonetome_248"] = EpicZonePrice, // Summoner's Hall
            ["zonetome_249"] = EpicZonePrice, // Darkness Falls
            ["respec_full"] = RespecStonePrice,
            ["respec_realm"] = RespecStonePrice,
            ["dbe_173953"] = TinderboxPrice,
            ["dbe_598475"] = GuardCloakPrice, // Albion Guard Cloak
            ["dbe_911534"] = GuardCloakPrice, // Midgard Guard Cloak
            ["dbe_996055"] = GuardCloakPrice, // Hibernia Guard Cloak
        };

        private static readonly string[] MoneyKeys = [KeepReforgeService.VeilDustTemplateId];
        private readonly Lock _windowLock = new();
        private MerchantTradeItems _pricedItems;
        private MerchantTradeItems _pricedSource;

        public static int GetPrice(string templateId)
        {
            return templateId != null && PriceOverrides.TryGetValue(templateId, out int price) ? price : BasePrice;
        }

        private static bool HasAccess(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.StandingMerchant, value: out _);
        }

        internal static bool CanPurchaseItem(GamePlayer player, string templateId)
        {
            return HasAccess(player) && (!IsRoyalRealmCosmetic(templateId) ||
                RealmStandingBonusMgr.IsEligibleFor(player, EStandingBonus.RoyalRealmCosmetics, out _));
        }

        public override bool Interact(GamePlayer player)
        {
            if (player != null && !HasAccess(player) && IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
            {
                TurnTo(player, 10000);
                player.Out.SendMessage($"{Name} only trades with those who hold the Standing Merchant realm standing bonus.", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
                return true;
            }

            return base.Interact(player);
        }

        public override string[] GetMoneyKeys() => MoneyKeys;

        public override string MoneyItemName => KeepReforgeService.VeilDustName;

        public override void SendMerchantWindow(GamePlayer player)
        {
            if (TradeItems == null)
            {
                base.SendMerchantWindow(player);
                return;
            }

            player.Out.SendMerchantWindow(GetPricedTradeItems(), eMerchantWindowType.Count);
        }

        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            if (player == null || TradeItems == null)
                return;

            int pageNumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            int slotNumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            DbItemTemplate template = TradeItems.GetItem(pageNumber, (eMerchantWindowSlot) slotNumber);
            if (template == null || number <= 0)
                return;

            if (!IsWithinRadius(player, ServerProperties.Properties.WORLD_PICKUP_DISTANCE))
            {
                player.Out.SendMessage($"You are too far away to buy from {GetName(0, false)}.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!HasAccess(player))
            {
                player.Out.SendMessage($"{GetName(0, true)} only trades with those who hold the Standing Merchant realm standing bonus.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!CanPurchaseItem(player, template.Id_nb))
            {
                player.Out.SendMessage("Royal Realm Cosmetics requires realm standing rank VIII.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                return;
            }

            int amountToBuy = template.PackSize > 0 ? number * template.PackSize : number;
            int totalCost = number * GetPrice(template.Id_nb);

            lock (player.Inventory.Lock)
            {
                int carried = KeepReforgeService.GetCarriedFrontierResourceCount(player, EFrontierResource.VeilDust);
                if (carried < totalCost)
                {
                    player.Out.SendMessage($"You need {totalCost} {KeepReforgeService.VeilDustName} to buy that.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                GameInventoryItem boughtItem = GameInventoryItem.Create(template);
                if (!TryAddPurchase(player, template, boughtItem, amountToBuy))
                {
                    player.Out.SendMessage("You do not have enough inventory space to buy that.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                int remaining = totalCost;
                foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (remaining <= 0)
                        break;

                    if (KeepReforgeService.GetFrontierResourceKind(item) != EFrontierResource.VeilDust)
                        continue;

                    int take = System.Math.Min(System.Math.Max(1, item.Count), remaining);
                    player.Inventory.RemoveCountFromStack(item, take);
                    InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, take);
                    remaining -= take;
                }

                player.Out.SendInventoryItemsUpdate(player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack));
                player.Out.SendMessage(
                    amountToBuy > 1
                        ? $"You just bought {amountToBuy} {template.GetName(0, false)} for {totalCost} {KeepReforgeService.VeilDustName}."
                        : $"You just bought {template.GetName(1, false)} for {totalCost} {KeepReforgeService.VeilDustName}.",
                    eChatType.CT_Merchant,
                    eChatLoc.CL_SystemWindow);

                if (player is BTPlayer btPlayer)
                    btPlayer.OnDoAction(EPlayerAction.BuyItemFromMerchant, new BuyItemFromMerchantEventArgs(boughtItem, amountToBuy));
            }
        }

        /// <summary>
        /// Stackable goods go through <c>AddTemplate</c>. Anything that does not stack cannot: armor
        /// and cloaks are usually authored with a <c>MaxCount</c> of 0, which <c>AddTemplate</c>
        /// reads as room for nothing in every slot. Those get one empty slot per unit instead, and
        /// the room for all of them is checked first so a purchase is never half delivered.
        /// </summary>
        private static bool TryAddPurchase(GamePlayer player, DbItemTemplate template, GameInventoryItem firstItem, int count)
        {
            if (template.IsStackable)
                return player.Inventory.AddTemplate(firstItem, count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            if (player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < count)
                return false;

            for (int i = 0; i < count; i++)
            {
                GameInventoryItem item = i == 0 ? firstItem : GameInventoryItem.Create(template);
                if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                    return false;
            }

            return true;
        }

        public override void OnPlayerSell(GamePlayer player, DbInventoryItem item)
        {
            if (player == null || item == null)
                return;

            player.Out.SendMessage($"{GetName(0, true)} does not buy items.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
        }

        public override long OnPlayerAppraise(GamePlayer player, DbInventoryItem item, bool silent)
        {
            if (!silent && player != null && item != null)
                player.Out.SendMessage($"{GetName(0, true)} does not buy items.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);

            return 0;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            return false;
        }

        protected override void SendInteractMessage(GamePlayer player)
        {
            player.Out.SendMessage($"{Name} sells tomes for {KeepReforgeService.VeilDustName}.", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
        }

        /// <summary>
        /// The window carries one price per item, so a copy quoting the dust price is sent in place
        /// of the real list. The sale still resolves against <see cref="GameMerchant.TradeItems"/>,
        /// so the copy is rebuilt whenever that list is swapped, as a GM command can do at runtime.
        /// </summary>
        private MerchantTradeItems GetPricedTradeItems()
        {
            lock (_windowLock)
            {
                MerchantTradeItems source = TradeItems;
                if (_pricedItems == null || !ReferenceEquals(_pricedSource, source))
                {
                    _pricedItems = new RepricedMerchantTradeItems(source, static (id, _) => GetPrice(id));
                    _pricedSource = source;
                }

                return _pricedItems;
            }
        }
    }
}
