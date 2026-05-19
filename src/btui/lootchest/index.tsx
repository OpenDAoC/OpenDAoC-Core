import { useEffect, useMemo, useState } from "react";
import Tooltip from "rc-tooltip";
import { toast, ToastContainer } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import ItemTooltip from "../components/ItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { takeLootChestItem } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { WindowType, getItemImageUrl2 } from "../../util";
import "react-toastify/dist/ReactToastify.css";
import "../shared.css";
import "../components/tooltip.css";

const SIZE = {
  Width: 486,
  Height: 560,
};

interface LootChestWindowData {
  chestId: string;
  chestName: string;
  sourceAreaName?: string;
  keyName?: string;
  locked: boolean;
  alreadyLooted: boolean;
  items: InventoryItem[];
}

function readWindowData(): LootChestWindowData | null {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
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
      className={`grid h-[58px] w-full grid-cols-[48px_minmax(0,1fr)_62px] items-center gap-2 px-2 text-left outline-none ${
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
          className="slot h-[42px] w-[42px]"
          style={{ background: getItemImageUrl2(item.model, 1.31) }}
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
    <div className="flex h-full w-full flex-col items-center justify-center bg-[#120f0b]/80 px-8 text-center shadow-[inset_0_0_0_1px_rgba(223,174,78,0.18),inset_0_0_34px_rgba(0,0,0,0.52)]">
      <div className="mb-5 flex h-[74px] w-[74px] items-center justify-center rounded-full bg-[#21190f] shadow-[inset_0_0_0_1px_rgba(229,184,91,0.45),0_0_22px_rgba(0,0,0,0.45)]">
        <div className="text-[38px] leading-none text-[#d9b15f]">?</div>
      </div>
      <div className="text-[16px] font-bold text-daoc-yellow">Chest Locked</div>
      <div className="mt-3 max-w-[300px] text-[12px] leading-5 text-[#cbbf9e]">
        The contents are sealed. Find {keyName || "the key"} on nearby creatures
        to reveal the loot inside.
      </div>
      <div className="mt-5 h-px w-[250px] bg-gradient-to-r from-transparent via-[#9b7938] to-transparent" />
      <div className="mt-4 text-[11px] uppercase tracking-[0.12em] text-[#8c7f65]">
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

    setBusy(true);
    try {
      const result = await takeLootChestItem(data.chestId, selected.id_nb);
      if (result?.success) {
        toast.success("Loot taken");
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
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div className="h-full w-full select-none overflow-hidden pl-[10px] pr-[33px] pt-[35px] text-white">
        <div className="flex h-[34px] items-center justify-center text-[16px] font-bold text-daoc-yellow">
          {data?.chestName || "Treasure Chest"}
        </div>
        <div className="mx-auto mt-1 h-[44px] w-[392px] text-center text-[12px] leading-5 text-[#cbbf9e]">
          {data?.locked
            ? `Locked. Find ${data.keyName || "the key"} on nearby creatures.`
            : data?.alreadyLooted
              ? "This chest has already been claimed."
              : "Choose one piece of loot from this chest."}
        </div>
        <div className="mx-auto mt-2 h-[346px] w-[414px] space-y-2 overflow-hidden">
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
        <div className="mx-auto mt-4 flex h-[42px] w-[414px] items-center justify-between">
          <div className="w-[240px] truncate text-left text-[12px] text-[#9f9274]">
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
        <ToastContainer position="bottom-right" autoClose={1800} theme="dark" />
      </div>
    </BTUIWindow>
  );
}
