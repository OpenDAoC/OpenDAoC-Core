import { useEffect, useMemo, useState } from "react";
import Tooltip from "rc-tooltip";
import { ToastContainer, toast } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import DAoCButton from "../components/DAoCButton";
import DAoCGold from "../components/DAoCGold";
import ItemTooltip from "../components/ItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { WindowType, getItemImageUrl2 } from "../../util";
import { sellItems } from "../api/inventory";
import {
  MerchantCurrency,
  MerchantItem,
  MerchantWindowData,
  buyMerchantItem,
  getCurrentMerchantWindow,
  getMerchantBuybackItems,
} from "../api/merchant";
import "react-toastify/dist/ReactToastify.css";
import "../shared.css";
import "../components/tooltip.css";

type Tab = "buy" | "sell" | "buyback";

const SIZE = {
  Width: 548,
  Height: 704,
};

const demoItems: MerchantItem[] = [
  {
    id_nb: "merchant_sample_broadsword",
    objectId: "merchant_sample_broadsword",
    name: "Tempered Broadsword",
    model: 3,
    price: 12800,
    count: 1,
    level: 15,
    object_type: 3,
    item_type: 10,
    hand: 0,
    dps_af: 45,
    spd_abs: 35,
    conditionPercent: 100,
    quality: 89,
    isTradable: true,
    secondsSinceList: 0,
    merchantSlot: 0,
    page: 0,
    slot: 0,
  },
  {
    id_nb: "merchant_sample_tonic",
    objectId: "merchant_sample_tonic",
    name: "Town Tonic",
    model: 2519,
    price: 4500,
    count: 5,
    level: 1,
    object_type: 40,
    item_type: 0,
    hand: 0,
    dps_af: 0,
    spd_abs: 0,
    conditionPercent: 100,
    quality: 100,
    isTradable: true,
    secondsSinceList: 0,
    merchantSlot: 1,
    page: 0,
    slot: 1,
  },
];

function readExtraData(): MerchantWindowData | null {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

function itemPrice(item: InventoryItem | MerchantItem) {
  return item.sellPrice ?? item.price ?? 0;
}

function getItemKey(item: MerchantItem | InventoryItem) {
  return item.objectId || item.id_nb;
}

function matchesSearch(item: InventoryItem, searchTerm: string) {
  const term = searchTerm.trim().toLowerCase();
  if (!term) return true;
  return (
    item.name.toLowerCase().includes(term) ||
    item.id_nb?.toLowerCase().includes(term)
  );
}

function tabLabel(tab: Tab) {
  if (tab === "sell") return "Sell";
  if (tab === "buyback") return "Buyback";
  return "Buy";
}

function CurrencyPrice({
  item,
  fallbackCurrency,
}: {
  item: MerchantItem;
  fallbackCurrency?: MerchantCurrency;
}) {
  const currency = item.currency || fallbackCurrency;

  if (!currency || currency.type === "money") {
    return <DAoCGold price={itemPrice(item)} />;
  }

  return (
    <div className="flex items-center justify-end gap-1 text-xs text-daoc-yellow">
      {currency.itemModel && (
        <div
          className="h-[18px] w-[18px]"
          style={{ background: getItemImageUrl2(currency.itemModel, 0.56) }}
        ></div>
      )}
      <span>{itemPrice(item)}</span>
      <span className="max-w-[74px] truncate">{currency.name}</span>
    </div>
  );
}

function VendorItemCard({
  item,
  selected,
  onClick,
  currency,
  context,
}: {
  item: MerchantItem;
  selected: boolean;
  onClick: () => void;
  currency?: MerchantCurrency;
  context: "buy" | "buyback";
}) {
  const { playerInfo } = usePlayerInfo();

  return (
    <button
      className={`grid h-[64px] w-full grid-cols-[52px_minmax(0,1fr)] items-center gap-2 rounded-[6px] px-2 text-left outline-none transition-all duration-150 ${
        selected
          ? "bg-[linear-gradient(135deg,rgba(92,57,24,0.92),rgba(44,29,16,0.94))] text-[#ffe6a3] shadow-[inset_0_0_0_1px_rgba(226,177,70,0.58),0_8px_18px_rgba(0,0,0,0.24),0_0_18px_rgba(190,125,32,0.16)]"
          : "bg-[linear-gradient(135deg,rgba(25,23,18,0.82),rgba(10,9,7,0.76))] shadow-[inset_0_1px_0_rgba(255,232,178,0.04),0_7px_16px_rgba(0,0,0,0.16)] hover:bg-[#1b1710]"
      } ${item.canUse === false ? "opacity-45" : ""}`}
      onClick={onClick}
    >
      <Tooltip
        overlayClassName="pop-in"
        destroyTooltipOnHide={true}
        placement="right"
        trigger={["hover"]}
        overlay={
          <ItemTooltip
            item={item}
            showIcon={true}
            playerLevel={playerInfo?.level || 1}
          />
        }
      >
        <div
          className="slot h-[46px] w-[46px] rounded-[5px] shadow-[0_0_0_1px_rgba(218,174,74,0.28),0_5px_12px_rgba(0,0,0,0.48)]"
          style={{ background: getItemImageUrl2(item.model, 1.43) }}
        ></div>
      </Tooltip>
      <div className="min-w-0">
        <div className="truncate text-[13px] leading-4 text-[#f3ead8]">
          {item.count > 1 ? `${item.name} x${item.count}` : item.name}
        </div>
        <div className="mt-2 flex items-center justify-between gap-2 text-[12px] text-neutral-300">
          <span>
            {context === "buyback" ? "Buyback" : `Lvl ${item.level || "-"}`}
          </span>
          <CurrencyPrice item={item} fallbackCurrency={currency} />
        </div>
      </div>
    </button>
  );
}

function SellItemCard({
  item,
  selected,
  onClick,
}: {
  item: InventoryItem;
  selected: boolean;
  onClick: () => void;
}) {
  const { playerInfo } = usePlayerInfo();

  return (
    <button
      className={`grid h-[64px] w-full grid-cols-[52px_minmax(0,1fr)] items-center gap-2 rounded-[6px] px-2 text-left outline-none transition-all duration-150 ${
        selected
          ? "bg-[linear-gradient(135deg,rgba(92,57,24,0.92),rgba(44,29,16,0.94))] text-[#ffe6a3] shadow-[inset_0_0_0_1px_rgba(226,177,70,0.58),0_8px_18px_rgba(0,0,0,0.24),0_0_18px_rgba(190,125,32,0.16)]"
          : "bg-[linear-gradient(135deg,rgba(25,23,18,0.82),rgba(10,9,7,0.76))] shadow-[inset_0_1px_0_rgba(255,232,178,0.04),0_7px_16px_rgba(0,0,0,0.16)] hover:bg-[#1b1710]"
      }`}
      onClick={onClick}
    >
      <Tooltip
        overlayClassName="pop-in"
        destroyTooltipOnHide={true}
        placement="right"
        trigger={["hover"]}
        overlay={
          <ItemTooltip
            item={item}
            showIcon={true}
            playerLevel={playerInfo?.level || 1}
          />
        }
      >
        <div
          className="slot h-[46px] w-[46px] rounded-[5px] shadow-[0_0_0_1px_rgba(218,174,74,0.28),0_5px_12px_rgba(0,0,0,0.48)]"
          style={{ background: getItemImageUrl2(item.model, 1.43) }}
        ></div>
      </Tooltip>
      <div className="min-w-0">
        <div className="truncate text-[13px] leading-4 text-[#f3ead8]">
          {item.count > 1 ? `${item.name} x${item.count}` : item.name}
        </div>
        <div className="mt-2 flex items-center justify-between gap-2 text-[12px] text-neutral-300">
          <span>{selected ? "Selected" : item.isTrash ? "Trash" : "Item"}</span>
          <DAoCGold price={itemPrice(item)} />
        </div>
      </div>
    </button>
  );
}

function EmptyVendorSlot() {
  return (
    <div className="grid h-[64px] grid-cols-[52px_minmax(0,1fr)] items-center gap-2 rounded-[6px] bg-[#090806]/34 px-2 opacity-55 shadow-[inset_0_1px_0_rgba(255,232,178,0.025)]">
      <div className="h-[46px] w-[46px] rounded-[5px] bg-black/28 shadow-[inset_0_0_12px_rgba(0,0,0,0.78),0_0_0_1px_rgba(124,96,44,0.18)]"></div>
      <div className="h-[42px] rounded-[5px] bg-black/12"></div>
    </div>
  );
}

export default function MerchantWindow() {
  const { inventoryItems, refetchInventory } = usePlayerInventory();
  const [tab, setTab] = useState<Tab>("buy");
  const [merchantData, setMerchantData] = useState<MerchantWindowData | null>(
    readExtraData(),
  );
  const [searchTerm, setSearchTerm] = useState("");
  const [selectedBuyKey, setSelectedBuyKey] = useState<string | null>(null);
  const [selectedSellIds, setSelectedSellIds] = useState<string[]>([]);
  const [quantity, setQuantity] = useState(1);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const applyExtraData = (event?: Event) => {
      const detail = (event as CustomEvent<MerchantWindowData | undefined>)
        ?.detail;
      setMerchantData(detail || readExtraData());
    };

    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  useEffect(() => {
    let cancelled = false;
    async function loadMerchant() {
      if (merchantData?.items?.length) return;
      try {
        const response = await getCurrentMerchantWindow();
        if (!cancelled && response?.items) {
          setMerchantData(response);
        }
      } catch {
        if (!cancelled) {
          setMerchantData((previous) => previous || { items: demoItems });
        }
      }
    }
    loadMerchant();
    return () => {
      cancelled = true;
    };
  }, [merchantData?.items?.length]);

  const merchantItems = useMemo(
    () => (merchantData?.items?.length ? merchantData.items : demoItems),
    [merchantData?.items],
  );
  const buybackItems = useMemo(
    () => merchantData?.buybackItems || [],
    [merchantData?.buybackItems],
  );
  const visibleMerchantItems = useMemo(
    () => merchantItems.filter((item) => matchesSearch(item, searchTerm)),
    [merchantItems, searchTerm],
  );
  const visibleInventoryItems = useMemo(
    () =>
      inventoryItems
        .filter((item) => !item.isVaultItem && matchesSearch(item, searchTerm))
        .sort((a, b) => {
          if (Number(b.isTrash || 0) !== Number(a.isTrash || 0)) {
            return Number(b.isTrash || 0) - Number(a.isTrash || 0);
          }
          return a.name.localeCompare(b.name);
        }),
    [inventoryItems, searchTerm],
  );
  const visibleBuybackItems = useMemo(
    () => buybackItems.filter((item) => matchesSearch(item, searchTerm)),
    [buybackItems, searchTerm],
  );
  const displayedItems = useMemo(() => {
    if (tab === "sell") return visibleInventoryItems;
    if (tab === "buyback") return visibleBuybackItems;
    return visibleMerchantItems;
  }, [tab, visibleBuybackItems, visibleInventoryItems, visibleMerchantItems]);
  const emptySlots = Math.max(0, 8 - displayedItems.length);
  const selectedBuyItem = useMemo(() => {
    const pool = tab === "buyback" ? visibleBuybackItems : visibleMerchantItems;
    return pool.find((item) => getItemKey(item) === selectedBuyKey) || null;
  }, [selectedBuyKey, tab, visibleBuybackItems, visibleMerchantItems]);
  const selectedSellItems = useMemo(
    () =>
      inventoryItems.filter((item) => selectedSellIds.includes(item.objectId)),
    [inventoryItems, selectedSellIds],
  );
  const totalSellPrice = useMemo(
    () => selectedSellItems.reduce((sum, item) => sum + itemPrice(item), 0),
    [selectedSellItems],
  );
  const trashItems = useMemo(
    () => visibleInventoryItems.filter((item) => item.isTrash),
    [visibleInventoryItems],
  );
  const activeCount =
    tab === "sell"
      ? visibleInventoryItems.length
      : tab === "buyback"
        ? visibleBuybackItems.length
        : visibleMerchantItems.length;

  const onBuy = async () => {
    if (!selectedBuyItem || busy) return;
    setBusy(true);
    try {
      const response = await buyMerchantItem(
        merchantData?.merchantId,
        selectedBuyItem,
        quantity,
        tab === "buyback",
      );
      if (response?.error) {
        toast.error(response.error);
        return;
      }
      toast.success(tab === "buyback" ? "Item bought back." : "Item bought.");
      await refetchInventory();
      if (tab === "buyback") {
        const buybackResponse = await getMerchantBuybackItems(
          merchantData?.merchantId,
        );
        if (buybackResponse?.items) {
          setMerchantData((previous) => ({
            ...previous,
            buybackItems: buybackResponse.items,
          }));
        }
      }
    } finally {
      setBusy(false);
    }
  };

  const onSellSelected = async () => {
    if (selectedSellIds.length === 0 || busy) return;
    setBusy(true);
    try {
      const response = await sellItems(selectedSellIds);
      if (!response?.success) {
        toast.error(response?.error || "Failed to sell items.");
        return;
      }
      toast.success(
        `Sold ${response.soldCount || selectedSellIds.length} item(s).`,
      );
      setSelectedSellIds([]);
      await refetchInventory();
      const buybackResponse = await getMerchantBuybackItems(
        merchantData?.merchantId,
      );
      if (buybackResponse?.items) {
        setMerchantData((previous) => ({
          ...previous,
          buybackItems: buybackResponse.items,
        }));
      }
    } finally {
      setBusy(false);
    }
  };

  const toggleSellItem = (item: InventoryItem) => {
    setSelectedSellIds((previous) =>
      previous.includes(item.objectId)
        ? previous.filter((id) => id !== item.objectId)
        : [...previous, item.objectId],
    );
  };

  const selectAllVisibleSellItems = () => {
    setSelectedSellIds(visibleInventoryItems.map((item) => item.objectId));
  };

  const selectTrashItems = () => {
    setSelectedSellIds(trashItems.map((item) => item.objectId));
  };

  const tabClass = (candidate: Tab) =>
    `h-[34px] flex-1 text-sm ysabeauBold transition-all duration-150 ${
      tab === candidate
        ? "bg-[linear-gradient(180deg,rgba(102,70,30,0.95),rgba(54,36,19,0.98))] text-[#ffe6a3] shadow-[inset_0_1px_0_rgba(255,225,137,0.28),0_8px_18px_rgba(0,0,0,0.32),0_0_14px_rgba(199,142,37,0.18)]"
        : "bg-[linear-gradient(180deg,rgba(31,27,22,0.96),rgba(13,11,9,0.98))] text-neutral-300 shadow-[inset_0_1px_0_rgba(255,232,178,0.07)] hover:bg-[#211911]"
    }`;

  return (
    <>
      <BTUIWindow
        width={SIZE.Width}
        height={SIZE.Height}
        type={WindowType.Merchant}
        containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      >
        <div className="h-full w-full select-none pl-[18px] pr-[34px] pt-[31px] text-white ysabeau">
          <div className="relative h-[640px] rounded-[6px] bg-[linear-gradient(180deg,rgba(19,18,15,0.96),rgba(6,6,5,0.96))] shadow-[0_18px_42px_rgba(0,0,0,0.5),inset_0_1px_0_rgba(255,238,196,0.16),inset_0_0_48px_rgba(0,0,0,0.74)]">
            <div className="absolute -left-[9px] -top-[18px] z-10 flex h-[74px] w-[74px] items-center justify-center rounded-full bg-[#15100b] shadow-[0_0_0_2px_rgba(216,172,71,0.86),0_0_0_6px_rgba(44,32,16,0.84),0_8px_18px_rgba(0,0,0,0.62)]">
              <div
                className="h-[58px] w-[58px] rounded-full bg-[#27170f] shadow-[inset_0_0_0_1px_rgba(0,0,0,0.62)]"
                style={{ background: getItemImageUrl2(593, 1.8) }}
              ></div>
            </div>

            <div className="h-[25px] rounded-t-[6px] bg-[linear-gradient(180deg,rgba(69,65,58,0.72),rgba(26,24,20,0.9))] text-center shadow-[inset_0_1px_0_rgba(255,255,255,0.08),inset_0_-1px_0_rgba(255,220,145,0.12)]">
              <div className="truncate px-[78px] pt-[2px] text-[16px] leading-5 text-[#f6d94e] outlineText">
                {merchantData?.merchantName || "Merchant"}
              </div>
            </div>

            <div className="px-[13px] pt-[30px]">
              <div className="ml-[198px] flex h-[34px] items-center rounded-[6px] bg-[linear-gradient(180deg,rgba(18,17,15,0.94),rgba(5,5,5,0.94))] shadow-[inset_0_1px_0_rgba(255,232,178,0.08),0_8px_16px_rgba(0,0,0,0.18)]">
                <div className="min-w-0 flex-1 truncate px-3 text-right text-[13px] text-white">
                  {tab === "sell"
                    ? "Backpack"
                    : tab === "buyback"
                      ? "Buyback"
                      : "All Goods"}
                </div>
                {merchantData?.currency?.type === "item" && (
                  <div className="flex h-full w-[88px] items-center justify-end gap-1 px-2 text-xs text-daoc-yellow shadow-[inset_1px_0_0_rgba(255,232,178,0.08)]">
                    {merchantData.currency.itemModel && (
                      <div
                        className="h-[16px] w-[16px]"
                        style={{
                          background: getItemImageUrl2(
                            merchantData.currency.itemModel,
                            0.5,
                          ),
                        }}
                      ></div>
                    )}
                    <span>{merchantData.currency.balance ?? 0}</span>
                  </div>
                )}
              </div>

              <div className="mt-2 flex h-[30px] items-center gap-2">
                <BTInput
                  value={searchTerm}
                  onChange={(event) => setSearchTerm(event.target.value)}
                  placeholder="Search"
                  className="h-[28px] min-w-0 flex-1 rounded-[6px] bg-black/42 px-2 text-sm outline-none shadow-[inset_0_1px_0_rgba(255,232,178,0.055),0_5px_12px_rgba(0,0,0,0.16)] focus:shadow-[inset_0_0_0_1px_rgba(209,164,59,0.48),0_0_14px_rgba(209,164,59,0.12)]"
                />
                <DAoCButton
                  className="h-[28px] w-[58px] px-2 text-xs"
                  disabled={!searchTerm}
                  onClick={() => setSearchTerm("")}
                >
                  Clear
                </DAoCButton>
              </div>

              <div className="mt-2 h-[332px] overflow-y-auto rounded-[8px] bg-[radial-gradient(circle_at_50%_0%,rgba(86,67,38,0.12),transparent_44%),rgba(4,4,4,0.58)] p-1.5 shadow-[inset_0_1px_0_rgba(255,232,178,0.055),inset_0_12px_28px_rgba(0,0,0,0.38)]">
                <div className="grid grid-cols-2 gap-1.5">
                  {tab === "buy" &&
                    visibleMerchantItems.map((item) => (
                      <VendorItemCard
                        key={getItemKey(item)}
                        item={item}
                        selected={getItemKey(item) === selectedBuyKey}
                        currency={merchantData?.currency}
                        context="buy"
                        onClick={() => setSelectedBuyKey(getItemKey(item))}
                      />
                    ))}

                  {tab === "buyback" &&
                    visibleBuybackItems.map((item) => (
                      <VendorItemCard
                        key={getItemKey(item)}
                        item={item}
                        selected={getItemKey(item) === selectedBuyKey}
                        context="buyback"
                        onClick={() => setSelectedBuyKey(getItemKey(item))}
                      />
                    ))}

                  {tab === "sell" &&
                    visibleInventoryItems.map((item) => (
                      <SellItemCard
                        key={item.objectId}
                        item={item}
                        selected={selectedSellIds.includes(item.objectId)}
                        onClick={() => toggleSellItem(item)}
                      />
                    ))}

                  {Array.from({ length: emptySlots }).map((_, index) => (
                    <EmptyVendorSlot key={`empty-${index}`} />
                  ))}
                </div>
              </div>

              <div className="mt-2 grid h-[78px] grid-cols-[1fr_136px] gap-2 rounded-[8px] bg-[linear-gradient(180deg,rgba(30,27,22,0.7),rgba(8,8,7,0.82))] p-1.5 shadow-[inset_0_1px_0_rgba(255,232,178,0.08),0_10px_20px_rgba(0,0,0,0.2)]">
                <div className="flex items-center rounded-[6px] bg-black/42 px-3 shadow-[inset_0_1px_0_rgba(255,232,178,0.045)]">
                  {tab === "sell" ? (
                    <div className="min-w-0">
                      <div className="text-sm text-[#f3ead8]">
                        Offer for {selectedSellIds.length} item
                        {selectedSellIds.length === 1 ? "" : "s"}
                      </div>
                      <div className="mt-1 truncate text-[11px] text-neutral-500">
                        {selectedSellItems.length > 0
                          ? selectedSellItems
                              .slice(0, 3)
                              .map((item) => item.name)
                              .join(", ")
                          : "Select items from your backpack"}
                      </div>
                    </div>
                  ) : selectedBuyItem ? (
                    <div className="flex min-w-0 items-center gap-2">
                      <div
                        className="slot h-[42px] w-[42px] shrink-0 rounded-[5px] shadow-[0_0_0_1px_rgba(218,174,74,0.26),0_5px_12px_rgba(0,0,0,0.45)]"
                        style={{
                          background: getItemImageUrl2(
                            selectedBuyItem.model,
                            1.3,
                          ),
                        }}
                      ></div>
                      <div className="min-w-0">
                        <div className="truncate text-sm text-[#f3ead8]">
                          {selectedBuyItem.name}
                        </div>
                        <div className="mt-1 text-[11px] text-neutral-500">
                          Level {selectedBuyItem.level || "-"}
                        </div>
                      </div>
                    </div>
                  ) : (
                    <div className="text-sm text-neutral-500">
                      Select an item to buy
                    </div>
                  )}
                </div>
                <div className="flex flex-col justify-between rounded-[6px] bg-[#13110e]/68 p-1 shadow-[inset_0_1px_0_rgba(255,232,178,0.055)]">
                  {tab !== "sell" && (
                    <label className="flex items-center justify-between gap-1 text-xs text-neutral-300">
                      Qty
                      <BTInput
                        type="number"
                        min={1}
                        value={quantity}
                        onChange={(event) =>
                          setQuantity(
                            Math.max(1, event.target.valueAsNumber || 1),
                          )
                        }
                        className="h-[22px] w-[52px] rounded-[5px] bg-black/54 px-2 text-sm outline-none shadow-[inset_0_1px_0_rgba(255,232,178,0.055)]"
                      />
                    </label>
                  )}
                  {tab === "sell" && (
                    <div className="grid grid-cols-3 gap-1">
                      <DAoCButton
                        className="h-[22px] px-1 text-[10px]"
                        onClick={selectAllVisibleSellItems}
                      >
                        All
                      </DAoCButton>
                      <DAoCButton
                        className="h-[22px] px-1 text-[10px]"
                        onClick={() => setSelectedSellIds([])}
                      >
                        Clear
                      </DAoCButton>
                      <DAoCButton
                        className="h-[22px] px-1 text-[10px]"
                        disabled={trashItems.length === 0}
                        onClick={selectTrashItems}
                      >
                        Trash
                      </DAoCButton>
                    </div>
                  )}
                  <DAoCButton
                    className="h-[34px] w-full px-2 text-xs"
                    disabled={
                      tab === "sell"
                        ? busy || selectedSellIds.length === 0
                        : busy || !selectedBuyItem
                    }
                    onClick={tab === "sell" ? onSellSelected : onBuy}
                  >
                    {tab === "sell"
                      ? "Sell"
                      : tab === "buyback"
                        ? "Buy Back"
                        : "Buy"}
                  </DAoCButton>
                </div>
              </div>

              <div className="mt-1 flex h-[27px] items-center justify-between rounded-[7px] bg-[linear-gradient(180deg,rgba(28,25,21,0.76),rgba(7,7,6,0.86))] px-2 shadow-[inset_0_1px_0_rgba(255,232,178,0.06)]">
                <div className="text-[11px] text-neutral-400">
                  {activeCount} shown
                  {tab === "sell"
                    ? ` | ${selectedSellIds.length} selected`
                    : ""}
                </div>
                <div className="min-w-[154px] rounded-[6px] bg-black/64 px-2 text-xs shadow-[inset_0_1px_0_rgba(255,220,145,0.1),0_4px_12px_rgba(0,0,0,0.2)]">
                  <DAoCGold
                    price={
                      tab === "sell"
                        ? totalSellPrice
                        : selectedBuyItem
                          ? itemPrice(selectedBuyItem) * quantity
                          : 0
                    }
                  />
                </div>
              </div>
            </div>

            <div className="absolute -bottom-[40px] left-[18px] flex h-[41px] items-start gap-1.5">
              <button
                className={`${tabClass("buy")} w-[90px] flex-none rounded-b-[7px]`}
                onClick={() => setTab("buy")}
              >
                Merchant
              </button>
              <button
                className={`${tabClass("buyback")} w-[90px] flex-none rounded-b-[7px]`}
                onClick={() => setTab("buyback")}
              >
                Buyback
              </button>
              <button
                className={`${tabClass("sell")} w-[90px] flex-none rounded-b-[7px]`}
                onClick={() => setTab("sell")}
              >
                Sell
              </button>
            </div>
          </div>
        </div>
      </BTUIWindow>
      <ToastContainer position="top-right" autoClose={2500} />
    </>
  );
}
