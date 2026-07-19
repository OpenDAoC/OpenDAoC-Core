import { useEffect, useMemo, useRef, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import Tooltip from "rc-tooltip";
import { toast } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { chooseLootRoll, getActiveLootRolls } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useTooltipCompareItems } from "../hooks/useTooltipCompareItems";
import { WindowType, getItemImageUrl2 } from "../../util";
import { isTauri } from "../../http/http";
import "../shared.css";
import "../components/tooltip.css";

const SIZE = {
  Width: 432,
  Height: 216,
};

const PITY_BONUS_PER_POINT = 10;
const RESULT_CLOSE_DELAY_MS = 8000;

type LootRollChoice = "Pending" | "Roll" | "Closed";

interface LootRollRoundResult {
  name: string;
  rawRoll: number;
  bonus: number;
  total: number;
}

interface LootRollRound {
  round: number;
  results: LootRollRoundResult[];
}

interface LootRollState {
  rollId: string;
  item: InventoryItem;
  itemName: string;
  sourceName?: string;
  endsAtUtc: string;
  serverNowUtc: string;
  cooldownUntilUtc?: string;
  pityBonus: number;
  choice: LootRollChoice;
  resolved: boolean;
  winnerName?: string;
  resultText?: string;
  rounds?: LootRollRound[];
}

interface LootRollWindowState {
  rolls: LootRollState[];
}

const MOCK_NOW = new Date();
const MOCK_DATA: LootRollWindowState = {
  rolls: [
    {
      rollId: "mock-vitriolic",
      itemName: "Loop of Vitriolic Intent",
      sourceName: "Training Battlegroup",
      endsAtUtc: new Date(MOCK_NOW.getTime() + 48000).toISOString(),
      serverNowUtc: MOCK_NOW.toISOString(),
      cooldownUntilUtc: new Date(MOCK_NOW.getTime() + 18000).toISOString(),
      pityBonus: 3,
      choice: "Pending",
      resolved: false,
      item: {
        id_nb: "mock-vitriolic",
        objectId: "mock-vitriolic",
        name: "Loop of Vitriolic Intent",
        model: 532,
        price: 0,
        secondsSinceList: 0,
        count: 1,
        level: 50,
        utility: 72,
        isTradable: true,
        object_type: 41,
        item_type: 0,
        hand: 0,
        dps_af: 0,
        spd_abs: 0,
        conditionPercent: 100,
        quality: 100,
      },
    },
    {
      rollId: "mock-sargerite",
      itemName: "Band of the Sargerite Sentinel",
      sourceName: "Training Battlegroup",
      endsAtUtc: new Date(MOCK_NOW.getTime() + 59000).toISOString(),
      serverNowUtc: MOCK_NOW.toISOString(),
      cooldownUntilUtc: new Date(MOCK_NOW.getTime() + 18000).toISOString(),
      pityBonus: 3,
      choice: "Pending",
      resolved: false,
      item: {
        id_nb: "mock-sargerite",
        objectId: "mock-sargerite",
        name: "Band of the Sargerite Sentinel",
        model: 525,
        price: 0,
        secondsSinceList: 0,
        count: 1,
        level: 50,
        utility: 68,
        isTradable: true,
        object_type: 41,
        item_type: 0,
        hand: 0,
        dps_af: 0,
        spd_abs: 0,
        conditionPercent: 100,
        quality: 99,
      },
    },
  ],
};

function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isTauri && import.meta.env.DEV);
}

function readWindowData(): LootRollWindowState {
  if (canUseMockData()) {
    return MOCK_DATA;
  }

  try {
    const raw = localStorage.getItem("WindowExtraData");
    if (raw) {
      const parsed = JSON.parse(raw);
      if (Array.isArray(parsed?.rolls)) {
        return parsed;
      }
    }
  } catch {}

  return { rolls: [] };
}

function secondsUntil(value?: string) {
  if (!value) {
    return 0;
  }

  return Math.max(
    0,
    Math.ceil((new Date(value).getTime() - Date.now()) / 1000),
  );
}

function getPityRollBonus(pityBonus: number) {
  return Math.max(0, Number(pityBonus) || 0) * PITY_BONUS_PER_POINT;
}

function LootRollRow({
  roll,
  onChoose,
  busy,
  getCompareItems,
}: {
  roll: LootRollState;
  onChoose: (rollId: string, choice: "Roll" | "Close") => void;
  busy: boolean;
  getCompareItems: (item: InventoryItem) => InventoryItem[];
}) {
  const { playerInfo } = usePlayerInfo();
  const remaining = secondsUntil(roll.endsAtUtc);
  const cooldown = secondsUntil(roll.cooldownUntilUtc);
  const progress = Math.max(0, Math.min(100, (remaining / 60) * 100));
  const choiceMade = roll.choice !== "Pending";
  const canRoll =
    !busy && !choiceMade && !roll.resolved && remaining > 0 && cooldown <= 0;
  const itemName = roll.itemName || roll.item?.name || "Unknown Item";
  const pityPoints = Math.max(0, Number(roll.pityBonus) || 0);
  const pityRollBonus = getPityRollBonus(roll.pityBonus);

  return (
    <div className="relative h-[64px] w-[426px] bg-[#0a0908]/95 shadow-[inset_0_0_0_1px_#050105,inset_0_0_0_2px_#561075,inset_0_0_0_3px_rgba(155,70,210,0.48),0_2px_8px_rgba(0,0,0,0.9)]">
      <div className="pointer-events-none absolute left-[58px] right-[74px] top-[8px] h-px bg-[#8f28c5]/70" />
      <div className="grid h-full grid-cols-[56px_1fr_64px] items-center gap-[6px] px-[7px]">
        <OverlayItemTooltip
          item={roll.item}
          playerLevel={playerInfo?.level || 50}
          compareItems={roll.item ? getCompareItems(roll.item) : []}
        >
          <div
            className="slot h-[46px] w-[46px] shadow-[0_0_0_1px_#050505,0_0_7px_rgba(138,44,190,0.45)]"
            style={{ background: getItemImageUrl2(roll.item?.model, 1.36) }}
          />
        </OverlayItemTooltip>

        <div className="min-w-0 self-stretch py-[8px]">
          <div className="flex h-[18px] items-center gap-[6px]">
            <div className="min-w-0 flex-1 truncate text-[13px] font-bold leading-[18px] text-[#c85cff]">
              {itemName}
            </div>
            <Tooltip
              overlayClassName="pop-in"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <div className="max-w-[190px] px-[7px] py-[5px] text-[11px] leading-[14px] text-[#d7c28a]">
                  Server state for this item: {pityPoints} pity{" "}
                  {pityPoints === 1 ? "point" : "points"} grants +
                  {pityRollBonus} to your roll.
                </div>
              }
            >
              <div className="shrink-0 border border-[#4b3414] bg-[#15100a] px-[4px] text-[10px] uppercase leading-[14px] text-[#f0d184] shadow-[inset_1px_1px_0_rgba(255,255,255,0.08)]">
                Pity +{pityRollBonus}
              </div>
            </Tooltip>
          </div>
          <div className="mt-[7px] h-[12px] w-full bg-[#050505] shadow-[inset_0_0_0_1px_#332d1a]">
            <div
              className="h-full bg-[#9cb000] shadow-[inset_0_1px_0_rgba(255,255,180,0.25)]"
              style={{ width: `${progress}%` }}
            />
          </div>
          <div className="mt-[3px] flex justify-between text-[10px] leading-[10px] text-[#b9aa82]">
            <span>{remaining}s</span>
            {cooldown > 0 ? (
              <span>Cooldown {cooldown}s</span>
            ) : (
              <span>Ready</span>
            )}
          </div>
        </div>

        <div className="flex h-[58px] flex-col items-stretch justify-center gap-[5px]">
          <button
            className="h-[22px] w-[58px] border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
            disabled={!canRoll}
            onClick={() => onChoose(roll.rollId, "Roll")}
          >
            {choiceMade ? roll.choice : "Roll"}
          </button>
          <button
            className="h-[22px] w-[58px] border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
            disabled={busy || choiceMade || roll.resolved}
            onClick={() => onChoose(roll.rollId, "Close")}
          >
            Close
          </button>
        </div>
      </div>
      {roll.resultText && (
        <div className="absolute bottom-[3px] left-[64px] right-[74px] truncate text-[10px] leading-[10px] text-[#d9c38a]">
          {roll.resultText}
        </div>
      )}
    </div>
  );
}

export default function LootRollWindow() {
  const [data, setData] = useState<LootRollWindowState>(() => readWindowData());
  const [busyRollId, setBusyRollId] = useState("");
  const [now, setNow] = useState(Date.now());
  const hasSeenRollRef = useRef((data.rolls || []).length > 0);
  const getCompareItems = useTooltipCompareItems(!canUseMockData());

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    const applyState = (state: any) => {
      if (Array.isArray(state?.rolls)) {
        setData(state as LootRollWindowState);
      }
    };

    const onExtraData = (event: Event) =>
      applyState((event as CustomEvent).detail);
    const onLootRollUpdate = (event: Event) =>
      applyState((event as CustomEvent).detail);
    window.addEventListener("btui-window-extra-data", onExtraData);
    window.addEventListener("lootrollupdate", onLootRollUpdate);

    let unlisten: (() => void) | undefined;
    if (isTauri) {
      listen("lootrollupdate", (event) => applyState(event.payload)).then(
        (dispose) => {
          unlisten = dispose;
        },
      );
    }

    if (!canUseMockData()) {
      getActiveLootRolls()
        .then(applyState)
        .catch(() => {});
    }

    return () => {
      window.removeEventListener("btui-window-extra-data", onExtraData);
      window.removeEventListener("lootrollupdate", onLootRollUpdate);
      unlisten?.();
    };
  }, []);

  const rolls = useMemo(
    () =>
      (data.rolls || []).filter((roll) => {
        if (roll.resolved) {
          return true;
        }

        return secondsUntil(roll.endsAtUtc) > 0 || roll.choice !== "Closed";
      }),
    [data, now],
  );

  useEffect(() => {
    if ((data.rolls || []).length > 0) {
      hasSeenRollRef.current = true;
    }
  }, [data.rolls]);

  useEffect(() => {
    if (canUseMockData() || !isTauri || !hasSeenRollRef.current) {
      return;
    }

    if (rolls.length === 0) {
      void getCurrentWebviewWindow().hide();
      return;
    }

    if (rolls.every((roll) => roll.resolved)) {
      const timer = window.setTimeout(() => {
        void getCurrentWebviewWindow().hide();
      }, RESULT_CLOSE_DELAY_MS);
      return () => window.clearTimeout(timer);
    }
  }, [rolls]);

  const choose = async (rollId: string, choice: "Roll" | "Close") => {
    if (canUseMockData()) {
      setData((current) => ({
        rolls: current.rolls.map((roll) =>
          roll.rollId === rollId
            ? { ...roll, choice: choice === "Close" ? "Closed" : choice }
            : roll,
        ),
      }));
      return;
    }

    setBusyRollId(rollId);
    try {
      const result = await chooseLootRoll(rollId, choice);
      if (!result?.success) {
        toast.error(result?.error || "Could not choose loot roll option");
      }
    } catch {
      toast.error("Could not choose loot roll option");
    } finally {
      setBusyRollId("");
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.LootRoll}
      showDefaultCloseButton={false}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px] bg-transparent`}
    >
      <div className="h-full w-full select-none overflow-hidden px-[3px] pt-[3px] text-white">
        <div className="h-[208px] space-y-[8px] overflow-y-auto overflow-x-hidden pr-[2px]">
          {rolls.length === 0 ? (
            <div className="flex h-full items-center justify-center text-[13px] text-[#bba987]">
              No active loot rolls.
            </div>
          ) : (
            rolls.map((roll) => (
              <LootRollRow
                key={roll.rollId}
                roll={roll}
                busy={busyRollId === roll.rollId}
                onChoose={choose}
                getCompareItems={getCompareItems}
              />
            ))
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
