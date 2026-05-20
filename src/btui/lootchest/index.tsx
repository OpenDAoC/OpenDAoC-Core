import { useEffect, useMemo, useState } from "react";
import Tooltip from "rc-tooltip";
import { toast } from "react-toastify";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import ItemTooltip from "../components/ItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { takeLootChestItem } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { WindowType, getItemImageUrl2 } from "../../util";
import { isTauri } from "../../http/http";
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

function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isTauri && import.meta.env.DEV);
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

  try {
    const raw = localStorage.getItem("WindowExtraData");
    if (raw) {
      return JSON.parse(raw);
    }
  } catch {}

  return null;
}

function LootChoice({
  item,
  selected,
  onSelect,
}: {
  item: InventoryItem;
  selected: boolean;
  onSelect: () => void;
}) {
  const { playerInfo } = usePlayerInfo();

  return (
    <button
      className={`grid h-[58px] w-full grid-cols-[42px_minmax(0,1fr)_40px] items-center gap-2 px-2 text-left outline-none ${
        selected
          ? "bg-[#2b2114] shadow-[inset_0_0_0_1px_rgba(230,184,88,0.74)]"
          : "bg-[#15130f] shadow-[inset_0_0_0_1px_rgba(255,220,150,0.12)] hover:bg-[#201a12]"
      }`}
      onClick={onSelect}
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
          className="slot h-[38px] w-[38px]"
          style={{ background: getItemImageUrl2(item.model, 1.18) }}
        ></div>
      </Tooltip>
      <div className="min-w-0">
        <div className="truncate text-[13px] leading-4 text-[#f2dfb4]">
          {item.name}
        </div>
        <div className="mt-1 text-[11px] leading-3 text-[#a79a7d]">
          Level {item.level || 0} - Quality {item.quality || 0}%
        </div>
      </div>
      <div className="text-right leading-3">
        <div className="text-[9px] uppercase text-[#8f8267]">Util</div>
        <div className="text-[12px] text-daoc-yellow">
          {Math.round(item.utility || 0)}
        </div>
      </div>
    </button>
  );
}

function LockedChestPanel({ keyName }: { keyName?: string }) {
  return (
    <div className="flex h-full w-full flex-col items-center justify-center bg-[#100d09]/90 px-6 text-center shadow-[inset_0_0_0_1px_rgba(223,174,78,0.18),inset_0_0_34px_rgba(0,0,0,0.52)]">
      <div className="slot mb-5 flex h-[56px] w-[56px] items-center justify-center shadow-[0_0_18px_rgba(0,0,0,0.45)]">
        <div className="text-[30px] leading-none text-[#d9b15f]">?</div>
      </div>
      <div className="text-[16px] font-bold text-daoc-yellow">Chest Locked</div>
      <div className="mt-3 w-[250px] text-[12px] leading-5 text-[#cbbf9e]">
        The contents are sealed. Find {keyName || "the key"} on nearby creatures
        to reveal the loot inside.
      </div>
      <div className="mt-5 h-px w-[220px] bg-[#6e572f]" />
      <div className="mt-4 text-[11px] uppercase text-[#8c7f65]">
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

  const startWindowDrag = async (
    event: React.MouseEvent<HTMLButtonElement, MouseEvent>,
  ) => {
    if (!isTauri || event.button !== 0) {
      return;
    }

    event.preventDefault();
    await getCurrentWebviewWindow().startDragging();
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.LootChest}
      containerClassName={`bg_61pN w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div className="h-full w-full select-none overflow-hidden pl-[12px] pr-[31px] pt-[35px] text-white">
        <button
          data-tauri-drag-region
          tabIndex={-1}
          aria-label="Move loot chest window"
          onMouseDown={startWindowDrag}
          className="absolute left-[0px] top-0 z-20 h-[30px] w-[336px] cursor-move"
        ></button>
        <div className="mx-auto flex h-[38px] w-[300px] items-center justify-center text-center text-[15px] font-bold leading-5 text-daoc-yellow">
          {data?.chestName || "Treasure Chest"}
        </div>
        <div className="mx-auto mt-1 h-[54px] w-[300px] text-center text-[12px] leading-[18px] text-[#cbbf9e]">
          {data?.locked
            ? `Locked. Find ${data.keyName || "the key"} on nearby creatures.`
            : data?.alreadyLooted
              ? "This chest has already been claimed."
              : "Choose one piece of loot from this chest."}
        </div>
        <div className="mx-auto mt-2 h-[330px] w-[306px] space-y-2 overflow-hidden">
          {data?.locked ? (
            <LockedChestPanel keyName={data.keyName} />
          ) : items.length === 0 ? (
            <div className="flex h-full items-center justify-center text-[13px] text-[#b6aa8f]">
              No loot is visible inside.
            </div>
          ) : (
            items.map((item) => (
              <LootChoice
                key={item.id_nb}
                item={item}
                selected={item.id_nb === selectedId}
                onSelect={() => setSelectedId(item.id_nb)}
              />
            ))
          )}
        </div>
        <div className="mx-auto mt-4 flex h-[42px] w-[306px] items-center justify-between">
          <div className="w-[168px] truncate text-left text-[12px] text-[#9f9274]">
            {data?.sourceAreaName || ""}
          </div>
          <DAoCButton
            type="ingame"
            className="h-[32px] w-[128px] text-[13px]"
            disabled={data?.locked || data?.alreadyLooted || !selected || busy}
            onClick={takeSelected}
          >
            Take Item
          </DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  );
}
