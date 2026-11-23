import { CSSProperties, useEffect, useMemo, useState } from "react";
import BTUIWindow from "../components/BTUIWindow";
import { BTTextButton } from "../design-system";
import DAoCGold from "../components/DAoCGold";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { InventoryItem } from "../auctionhouse";
import {
  BuybackEntry,
  BuybackWindowData,
  buyBackItem,
  closeBuyback,
  getCurrentBuyback,
} from "../api/buyback";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useTooltipCompareItems } from "../hooks/useTooltipCompareItems";
import { WindowType, getItemImageUrl2 } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { readWindowExtraData } from "../windowExtraData";
import "../shared.css";
import "../components/tooltip.css";

const SIZE = {
  Width: 366,
  Height: 560,
};

function mockItem(
  id: string,
  name: string,
  model: number,
  level: number,
): InventoryItem {
  return {
    id_nb: id,
    objectId: id,
    name,
    model,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level,
    utility: 10,
    isTradable: true,
    object_type: 3,
    item_type: 0,
    hand: 0,
    dps_af: 30,
    spd_abs: 35,
    conditionPercent: 100,
    quality: 95,
  };
}

const MOCK_DATA: BuybackWindowData = {
  merchantId: 1,
  merchantName: "Gwulla",
  money: 1_284_310,
  items: [
    {
      buybackId: "a",
      price: 4_520,
      soldSecondsAgo: 40,
      item: mockItem("mock_a", "Hillclaw's Shatterer", 323, 10),
    },
    {
      buybackId: "b",
      price: 1_210,
      soldSecondsAgo: 310,
      item: mockItem("mock_b", "Quirk's Shadowguard", 81, 8),
    },
    {
      buybackId: "c",
      price: 96,
      soldSecondsAgo: 3_900,
      item: mockItem("mock_c", "Crawler Clogs", 148, 5),
    },
  ],
};

function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

function readWindowData(): BuybackWindowData | null {
  if (canUseMockData()) {
    return MOCK_DATA;
  }
  return readWindowExtraData<BuybackWindowData>();
}

function soldAgo(seconds: number) {
  if (seconds < 60) return "sold just now";
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `sold ${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  return `sold ${hours}h ${minutes % 60}m ago`;
}

function BuybackRow({
  entry,
  selected,
  affordable,
  onSelect,
  onBuy,
  getCompareItems,
}: {
  entry: BuybackEntry;
  selected: boolean;
  affordable: boolean;
  onSelect: () => void;
  onBuy: () => void;
  getCompareItems: (item: InventoryItem) => InventoryItem[];
}) {
  const { playerInfo } = usePlayerInfo();
  const item = entry.item;
  const name =
    (item.count || 1) > 1 ? `${item.count}x ${item.name}` : item.name;

  return (
    <button
      className={`grid h-[52px] w-full grid-cols-[42px_minmax(0,1fr)_auto] items-center gap-2 bt-border px-2 text-left outline-none transition-colors ${
        selected
          ? "border-cyan-200/60 bg-cyan-950/[0.24] shadow-[inset_0_0_0_1px_rgba(125,211,252,0.12)]"
          : "bg-black/40 hover:border-cyan-200/35 hover:bg-cyan-950/10"
      }`}
      onClick={onSelect}
      onDoubleClick={onBuy}
    >
      <OverlayItemTooltip
        item={item}
        playerLevel={playerInfo?.level || 1}
        compareItems={getCompareItems(item)}
      >
        <div className="flex h-[38px] w-[38px] items-center justify-center bt-border-strong bg-black/65">
          <div
            className="h-[32px] w-[32px] bg-cover bg-center"
            style={{ background: getItemImageUrl2(item.model, 1) }}
          />
        </div>
      </OverlayItemTooltip>
      <div className="min-w-0">
        <div className="truncate text-sm leading-4 text-neutral-100">
          {name}
        </div>
        <div className="mt-1 text-[13px] leading-4 text-neutral-500">
          {soldAgo(entry.soldSecondsAgo)}
        </div>
      </div>
      <div
        className={`text-right text-[13px] ${affordable ? "" : "opacity-50"}`}
      >
        <DAoCGold price={entry.price} small />
      </div>
    </button>
  );
}

export default function BuybackWindow() {
  const [data, setData] = useState<BuybackWindowData | null>(() =>
    readWindowData(),
  );
  const [selectedId, setSelectedId] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const getCompareItems = useTooltipCompareItems(!canUseMockData());

  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const detail = (event as CustomEvent).detail;
      if (detail && Array.isArray(detail.items)) {
        setData(detail as BuybackWindowData);
        setError("");
      }
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  // The window can be shown again from its cached webview without fresh
  // extra data, so ask the server once for the current list.
  useEffect(() => {
    if (canUseMockData()) return;
    void getCurrentBuyback()
      .then((result) => {
        if (result?.success && result.data) setData(result.data);
      })
      .catch(() => {});
  }, []);

  const items = useMemo(() => data?.items || [], [data]);
  const selected =
    items.find((entry) => entry.buybackId === selectedId) || items[0] || null;
  const money = data?.money ?? 0;

  const buy = async (entry: BuybackEntry | null) => {
    if (!data || !entry || busy) return;
    setError("");

    if (canUseMockData()) {
      setData({
        ...data,
        money: money - entry.price,
        items: items.filter((other) => other.buybackId !== entry.buybackId),
      });
      return;
    }

    setBusy(true);
    try {
      const result = await buyBackItem(entry.buybackId);
      if (result?.data) setData(result.data);
      if (!result?.success)
        setError(result?.error || "Could not buy that back.");
    } catch {
      setError("Could not buy that back.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Buyback}
      containerClassName=""
      showCornerIcons
      onBeforeClose={async () => {
        if (!canUseMockData()) await closeBuyback().catch(() => {});
      }}
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-100"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
        <div className="relative flex h-full w-full flex-col overflow-hidden">
          <div className="relative flex h-[34px] shrink-0 items-center justify-center px-8">
            <div className="ysabeauBold truncate text-center text-lg text-white outlineText">
              Buy Back
            </div>
          </div>
          <div className="shrink-0 px-4 pb-2 text-center text-[13px] leading-[18px] text-neutral-400">
            {data?.merchantName
              ? `${data.merchantName} will sell back what you sold, for what you were paid.`
              : "Buy back what you sold, for what you were paid."}
          </div>
          <div className="custom-scrollbar min-h-0 flex-1 space-y-2 overflow-y-auto px-2">
            {items.length === 0 ? (
              <div className="flex h-full items-center justify-center text-sm text-neutral-500">
                Nothing left to buy back.
              </div>
            ) : (
              items.map((entry) => (
                <BuybackRow
                  key={entry.buybackId}
                  entry={entry}
                  selected={entry.buybackId === selected?.buybackId}
                  affordable={entry.price <= money}
                  onSelect={() => setSelectedId(entry.buybackId)}
                  onBuy={() => void buy(entry)}
                  getCompareItems={getCompareItems}
                />
              ))
            )}
          </div>
          <div className="h-[20px] shrink-0 truncate px-3 pt-1 text-center text-[13px] text-red-300">
            {error}
          </div>
          <div className="flex h-[42px] shrink-0 items-center justify-between px-3 pb-1">
            <div className="min-w-0 flex-1 text-[13px] text-neutral-400">
              <DAoCGold price={money} small />
            </div>
            <BTTextButton
              className="ml-2 mr-[20px] w-[128px] shrink-0"
              disabled={!selected || busy || selected.price > money}
              onClick={() => void buy(selected)}
            >
              Buy Back
            </BTTextButton>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
