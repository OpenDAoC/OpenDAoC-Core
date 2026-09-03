import { CSSProperties, useEffect, useMemo, useState } from "react";
import { toast } from "react-toastify";
import { getCurrentWebviewWindow } from "../../runtime";
import BTUIWindow from "../components/BTUIWindow";
import { BTTextButton } from "../design-system";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { takeLootChestItem } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useTooltipCompareItems } from "../hooks/useTooltipCompareItems";
import { WindowType, getItemImageUrl2 } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { readWindowExtraData } from "../windowExtraData";
import "react-toastify/dist/ReactToastify.css";
import "../shared.css";
import "../components/tooltip.css";

const SIZE = {
  Width: 366,
  Height: 600,
};

interface LootChestWindowData {
  chestId: string;
  chestName: string;
  sourceAreaName?: string;
  keyName?: string;
  locked: boolean;
  alreadyLooted: boolean;
  oneItemOnly?: boolean;
  items: InventoryItem[];
}

const MOCK_ITEMS: InventoryItem[] = [
  {
    id_nb: "mock_hillclaws_shatterer",
    objectId: "mock_hillclaws_shatterer",
    name: "Hillclaw's Shatterer",
    model: 323,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 10,
    utility: 11,
    isTradable: true,
    object_type: 3,
    item_type: 0,
    hand: 0,
    dps_af: 32,
    spd_abs: 35,
    conditionPercent: 100,
    quality: 95,
  },
  {
    id_nb: "mock_quirks_shadowguard",
    objectId: "mock_quirks_shadowguard",
    name: "Quirk's Shadowguard",
    model: 81,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 8,
    utility: 11,
    isTradable: true,
    object_type: 32,
    item_type: 0,
    hand: 0,
    dps_af: 18,
    spd_abs: 19,
    conditionPercent: 100,
    quality: 95,
  },
  {
    id_nb: "mock_groveclaw_wraps",
    objectId: "mock_groveclaw_wraps",
    name: "Groveclaw Wraps",
    model: 106,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 11,
    utility: 10,
    isTradable: true,
    object_type: 33,
    item_type: 0,
    hand: 0,
    dps_af: 20,
    spd_abs: 19,
    conditionPercent: 100,
    quality: 99,
  },
  {
    id_nb: "mock_whiskerweave_shoes",
    objectId: "mock_whiskerweave_shoes",
    name: "Whiskerweave Shoes",
    model: 143,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 7,
    utility: 10,
    isTradable: true,
    object_type: 23,
    item_type: 0,
    hand: 0,
    dps_af: 14,
    spd_abs: 19,
    conditionPercent: 100,
    quality: 95,
  },
  {
    id_nb: "mock_crawler_clogs",
    objectId: "mock_crawler_clogs",
    name: "Crawler Clogs",
    model: 148,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 5,
    utility: 10,
    isTradable: true,
    object_type: 23,
    item_type: 0,
    hand: 0,
    dps_af: 12,
    spd_abs: 19,
    conditionPercent: 100,
    quality: 95,
  },
];

// A launcher host — Electron or an in-game CEF surface — is opened with real
// window data behind it, so it never falls back to the mock. An in-game surface
// has no `window.blackthorn`, so `isTauri` alone would mock it out.
function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

function buildMockWindowData(): LootChestWindowData {
  const search = new URLSearchParams(window.location.search);
  const locked = search.get("locked") === "1";
  const alreadyLooted = search.get("claimed") === "1";

  return {
    chestId: "mock_quirks_huldu_camp",
    chestName: "Quirk's Huldu Camp Treasure Chest",
    sourceAreaName: "Quirk's Huldu Camp",
    keyName: "Quirk's Huldu Camp Treasure Chest Key",
    locked,
    alreadyLooted,
    oneItemOnly: true,
    items: locked ? [] : MOCK_ITEMS,
  };
}

function readWindowData(): LootChestWindowData | null {
  if (canUseMockData()) {
    return buildMockWindowData();
  }

  return readWindowExtraData<LootChestWindowData>();
}

function LootChoice({
  item,
  selected,
  onSelect,
  getCompareItems,
}: {
  item: InventoryItem;
  selected: boolean;
  onSelect: () => void;
  getCompareItems: (item: InventoryItem) => InventoryItem[];
}) {
  const { playerInfo } = usePlayerInfo();

  return (
    <button
      className={`grid h-[58px] w-full grid-cols-[42px_minmax(0,1fr)_40px] items-center gap-2 bt-border px-2 text-left outline-none transition-colors ${
        selected
          ? "border-cyan-200/60 bg-cyan-950/[0.24] shadow-[inset_0_0_0_1px_rgba(125,211,252,0.12)]"
          : "bg-black/40 hover:border-cyan-200/35 hover:bg-cyan-950/10"
      }`}
      onClick={onSelect}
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
          {item.name}
        </div>
        <div className="mt-1 text-[13px] leading-4 text-neutral-400">
          Level {item.level || 0} - Quality {item.quality || 0}%
        </div>
      </div>
      <div className="text-right">
        <div className="text-[13px] uppercase text-neutral-500">Util</div>
        <div className="text-sm text-btgold">
          {Math.round(item.utility || 0)}
        </div>
      </div>
    </button>
  );
}

function LockedChestPanel({ keyName }: { keyName?: string }) {
  return (
    <div className="flex h-full w-full flex-col items-center justify-center bt-border bg-black/40 px-6 text-center">
      <div className="mb-5 flex h-[56px] w-[56px] items-center justify-center bt-border-strong bg-black/65">
        <div className="text-[30px] leading-none text-btgold">?</div>
      </div>
      <div className="ysabeauBold text-base text-btgold">Chest Locked</div>
      <div className="mt-3 w-[250px] text-sm leading-5 text-neutral-300">
        The contents are sealed. Find {keyName || "the key"} on nearby creatures
        to reveal the loot inside.
      </div>
      <div className="mt-5 h-px w-[220px] bg-neutral-700" />
      <div className="mt-4 text-[13px] uppercase text-neutral-400">
        Loot hidden until unlocked
      </div>
    </div>
  );
}

export default function LootChestWindow() {
  const [data, setData] = useState<LootChestWindowData | null>(() =>
    readWindowData(),
  );
  const [selectedId, setSelectedId] = useState("");
  const [busy, setBusy] = useState(false);
  const getCompareItems = useTooltipCompareItems(!canUseMockData());

  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const detail = (event as CustomEvent).detail;
      if (detail) {
        setData(detail as LootChestWindowData);
      }
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  const items = useMemo(() => data?.items || [], [data]);
  const selected = items.find((item) => item.id_nb === selectedId) || null;

  useEffect(() => {
    if (!selectedId && items.length > 0) {
      setSelectedId(items[0].id_nb);
    }
  }, [items, selectedId]);

  const takeSelected = async () => {
    if (!data || !selected || data.locked || busy) {
      return;
    }

    if (canUseMockData()) {
      setData({ ...data, alreadyLooted: true });
      return;
    }

    setBusy(true);
    try {
      const result = await takeLootChestItem(data.chestId, selected.id_nb);
      if (result?.success) {
        setData({ ...data, alreadyLooted: true });
      } else {
        toast.error(result?.error || "Could not take loot");
      }
    } catch {
      toast.error("Could not take loot");
    } finally {
      setBusy(false);
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.LootChest}
      containerClassName=""
      showCornerIcons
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
              {data?.chestName || "Treasure Chest"}
            </div>
          </div>
          <div className="shrink-0 px-4 pb-2 text-center text-[13px] leading-[18px] text-neutral-400">
            {data?.locked
              ? `Locked. Find ${data.keyName || "the key"} on nearby creatures.`
              : data?.alreadyLooted
                ? "This chest has already been claimed."
                : "Choose one piece of loot from this chest."}
          </div>
          <div className="custom-scrollbar min-h-0 flex-1 space-y-2 overflow-y-auto px-2">
            {data?.locked ? (
              <LockedChestPanel keyName={data.keyName} />
            ) : items.length === 0 ? (
              <div className="flex h-full items-center justify-center text-sm text-neutral-500">
                No loot is visible inside.
              </div>
            ) : (
              items.map((item) => (
                <LootChoice
                  key={item.id_nb}
                  item={item}
                  selected={item.id_nb === selectedId}
                  onSelect={() => setSelectedId(item.id_nb)}
                  getCompareItems={getCompareItems}
                />
              ))
            )}
          </div>
          <div className="flex h-[42px] shrink-0 items-center justify-between px-2 pb-1">
            <div className="min-w-0 flex-1 truncate text-left text-[13px] text-neutral-400">
              {data?.sourceAreaName || ""}
            </div>
            <BTTextButton
              className="ml-2 mr-[20px] w-[128px] shrink-0"
              disabled={
                data?.locked || data?.alreadyLooted || !selected || busy
              }
              onClick={takeSelected}
            >
              Take Item
            </BTTextButton>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
