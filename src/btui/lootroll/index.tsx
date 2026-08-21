import { CSSProperties, useEffect, useMemo, useRef, useState } from "react";
import { listen } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import Tooltip from "rc-tooltip";
import { toast } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import { BTText, BTTextButton, BTTooltip } from "../design-system";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { readWindowExtraData } from "../windowExtraData";
import {
  chooseLootRoll,
  getActiveLootRolls,
  setLootRollPaused,
  updateLootRollSettings,
  type LootRollSettings,
} from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useTooltipCompareItems } from "../hooks/useTooltipCompareItems";
import { WindowType, getItemImageUrl2, getItemConLevel } from "../../util";
import { isBTUIRuntime, isTauri } from "../../http/http";
import "../shared.css";
import "../components/tooltip.css";

const WINDOW_WIDTH = 432;
const FRAME_BORDER = 9;

// The window grows to fit up to MAX_VISIBLE_ROLLS rolls, then scrolls. These
// must stay in sync with the row height, the list gap, and the header/footer
// bars below so the list area ends up exactly tall enough for the visible rows.
const ROW_HEIGHT = 64;
const ROW_GAP = 8;
// The header bar always shows now — it holds the settings gear on the right and
// the centered window title / quota readout.
const HEADER_HEIGHT = 38; // h-[34px] + mb-[4px]
const COOLDOWN_FOOTER_HEIGHT = 22; // h-[16px] + mt-[6px]
const MAX_VISIBLE_ROLLS = 3;

const PITY_BONUS_PER_POINT = 10;
const RESULT_CLOSE_DELAY_MS = 8000;

// Bounds for the editable loot-roll settings (mirrors the server-side limits).
const TIMER_MIN = 60;
const TIMER_MAX = 180;
const MAXROLLS_MIN = 1;
const MAXROLLS_MAX = 20;
const LEVEL_MIN = 0;
const LEVEL_MAX = 100;
const LEVEL_DEFAULT = 70;
const UTILITY_MIN = 0;
const UTILITY_MAX = 999;
const UTILITY_DEFAULT = 60;

// Height the window grows to when the settings panel is open so every field
// fits regardless of how few rolls are currently listed.
const SETTINGS_MIN_WINDOW_HEIGHT = 344;

type SettingsMode = "raid" | "needgreed" | "treasurer";

const MODE_OPTIONS: { value: SettingsMode; label: string }[] = [
  { value: "raid", label: "Raid" },
  { value: "needgreed", label: "Need/Greed" },
  { value: "treasurer", label: "Treasurer" },
];

interface SettingsDraft {
  mode: SettingsMode;
  timer: number;
  maxRolls: number;
  level: number;
  minUtility: number;
}

const clamp = (value: number, min: number, max: number) =>
  Math.max(min, Math.min(max, Math.round(value)));

function normalizeMode(mode?: string): SettingsMode | undefined {
  const value = String(mode ?? "").toLowerCase();
  return MODE_OPTIONS.some((option) => option.value === value)
    ? (value as SettingsMode)
    : undefined;
}

// The mob level default for a given mode, falling back to the raid default (70)
// or the need/greed default (0) if the server hasn't supplied one.
function modeDefaultLevel(mode: SettingsMode, settings?: LootRollSettings) {
  const raw =
    mode === "needgreed"
      ? (settings?.needGreedDefaultLevel ?? 0)
      : (settings?.raidDefaultLevel ?? LEVEL_DEFAULT);
  return clamp(raw, LEVEL_MIN, LEVEL_MAX);
}

// The mob level to display for a mode. levelOverride only pertains to the mode
// the server currently reports; any other mode falls back to its default.
function levelForMode(mode: SettingsMode, settings?: LootRollSettings) {
  const override =
    normalizeMode(settings?.mode) === mode ? settings?.levelOverride : null;
  return override != null
    ? clamp(override, LEVEL_MIN, LEVEL_MAX)
    : modeDefaultLevel(mode, settings);
}

function settingsToDraft(settings?: LootRollSettings): SettingsDraft {
  const mode = normalizeMode(settings?.mode) ?? "raid";
  return {
    mode,
    timer: clamp(settings?.timer ?? TIMER_MIN, TIMER_MIN, TIMER_MAX),
    maxRolls: clamp(
      settings?.maxRolls ?? MAXROLLS_MIN,
      MAXROLLS_MIN,
      MAXROLLS_MAX,
    ),
    level: levelForMode(mode, settings),
    minUtility: clamp(
      settings?.minUtility ?? settings?.minUtilityDefault ?? UTILITY_DEFAULT,
      UTILITY_MIN,
      UTILITY_MAX,
    ),
  };
}

type LootRollChoice = "Pending" | "Roll" | "Closed" | "Need" | "Greed";
type LootRollMode = "Raid" | "NeedGreed";
type LootRollChoiceAction = "Roll" | "Pass" | "Need" | "Greed";

function isNeedGreedMode(mode?: string) {
  return String(mode ?? "").toLowerCase() === "needgreed";
}

function choiceLabel(choice: LootRollChoice) {
  return choice === "Closed" ? "Pass" : choice;
}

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
  mode?: LootRollMode;
  choice: LootRollChoice;
  resolved: boolean;
  winnerName?: string;
  resultText?: string;
  rounds?: LootRollRound[];
}

interface LootRollWindowState {
  rolls: LootRollState[];
  rollsRemaining?: number;
  rollQuota?: number;
  // Current group-wide loot-roll settings and whether this client considers
  // itself the leader. Both are pushed alongside the roll state so the settings
  // panel can draw the live values without a separate request.
  settings?: LootRollSettings;
  isLeader?: boolean;
  // Whether the player is in a battlegroup. Controls the Treasurer/Autosplit
  // labeling and the informational text shown in that mode.
  isInBG?: boolean;
}

const MOCK_NOW = new Date();
const MOCK_DATA: LootRollWindowState = {
  rollsRemaining: 1,
  rollQuota: 2,
  isLeader: true,
  settings: {
    mode: "raid",
    timer: 90,
    maxRolls: 5,
    levelOverride: 50,
    raidDefaultLevel: 70,
    needGreedDefaultLevel: 0,
    minUtility: 60,
    minUtilityDefault: 60,
  },
  rolls: [
    {
      rollId: "mock-vitriolic",
      itemName: "Loop of Vitriolic Intent",
      sourceName: "Training Battlegroup",
      endsAtUtc: new Date(MOCK_NOW.getTime() + 48000).toISOString(),
      serverNowUtc: MOCK_NOW.toISOString(),
      cooldownUntilUtc: new Date(MOCK_NOW.getTime() + 18000).toISOString(),
      pityBonus: 3,
      mode: "Raid",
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
      mode: "NeedGreed",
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

// A launcher host — Electron or an in-game CEF surface — is opened with real
// window data behind it, so it never falls back to the mock. An in-game surface
// has no `window.blackthorn`, so `isTauri` alone would mock it out.
function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

function readWindowData(): LootRollWindowState {
  if (canUseMockData()) {
    return MOCK_DATA;
  }

  const parsed = readWindowExtraData<LootRollWindowState>();
  if (Array.isArray(parsed?.rolls)) {
    return parsed as LootRollWindowState;
  }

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

// rollsRemaining is a snapshot at send time and doesn't tick on its own. A raid
// roll cooldown that was still pending when the server sent the snapshot but has
// since elapsed means a roll has regenerated that hasn't been pushed yet, so add
// it back locally until the next update corrects us. Identical timestamps are a
// single shared cooldown, so dedupe them to avoid over-counting.
function deriveRollsRemaining(
  rolls: LootRollState[],
  rollsRemaining: number,
  rollQuota: number,
  nowMs: number,
) {
  const elapsedCooldowns = new Set<string>();
  for (const roll of rolls) {
    if (isNeedGreedMode(roll.mode) || !roll.cooldownUntilUtc) {
      continue;
    }

    const snapshotMs = roll.serverNowUtc
      ? new Date(roll.serverNowUtc).getTime()
      : 0;
    const cooldownMs = new Date(roll.cooldownUntilUtc).getTime();
    if (cooldownMs > snapshotMs && cooldownMs <= nowMs) {
      elapsedCooldowns.add(roll.cooldownUntilUtc);
    }
  }

  return Math.max(
    0,
    Math.min(rollQuota, rollsRemaining + elapsedCooldowns.size),
  );
}

function LootRollRow({
  roll,
  onChoose,
  busy,
  cooldownSeconds,
  getCompareItems,
}: {
  roll: LootRollState;
  onChoose: (rollId: string, choice: LootRollChoiceAction) => void;
  busy: boolean;
  cooldownSeconds: number;
  getCompareItems: (item: InventoryItem) => InventoryItem[];
}) {
  const { playerInfo } = usePlayerInfo();
  const remaining = secondsUntil(roll.endsAtUtc);
  const progress = Math.max(0, Math.min(100, (remaining / 60) * 100));
  const choiceMade = roll.choice !== "Pending";
  const needGreed = isNeedGreedMode(roll.mode);
  const canRoll =
    !busy &&
    !choiceMade &&
    !roll.resolved &&
    remaining > 0 &&
    (needGreed || cooldownSeconds <= 0);
  const itemName = roll.itemName || roll.item?.name || "Unknown Item";
  const itemNameColor = getItemConLevel(
    roll.item?.level ?? 0,
    playerInfo?.level || 50,
  );
  const pityPoints = Math.max(0, Number(roll.pityBonus) || 0);
  const pityRollBonus = getPityRollBonus(roll.pityBonus);

  return (
    <div className="relative h-[64px] w-full bg-[#0a0908]/95 shadow-[inset_0_0_0_1px_#050105,inset_0_0_0_2px_#561075,inset_0_0_0_3px_rgba(155,70,210,0.48),0_2px_8px_rgba(0,0,0,0.9)]">
      <div
        className={`pointer-events-none absolute left-[58px] top-[8px] h-px bg-[#8f28c5]/70 ${needGreed ? "right-[160px]" : "right-[74px]"}`}
      />
      <div
        className={`grid h-full items-center gap-[6px] px-[7px] ${needGreed ? "grid-cols-[56px_1fr_150px]" : "grid-cols-[56px_1fr_64px]"}`}
      >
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
            <div
              className={`min-w-0 flex-1 truncate text-[13px] font-bold leading-[18px] ${itemNameColor}`}
            >
              {itemName}
            </div>
            {!needGreed && (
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
            )}
          </div>
          <div className="mt-[7px] h-[12px] w-full bg-[#050505] shadow-[inset_0_0_0_1px_#332d1a]">
            <div
              className="h-full bg-[#9cb000] shadow-[inset_0_1px_0_rgba(255,255,180,0.25)]"
              style={{ width: `${progress}%` }}
            />
          </div>
          <div className="mt-[3px] text-[10px] leading-[10px] text-[#b9aa82]">
            {remaining}s
          </div>
        </div>

        {needGreed ? (
          <div className="flex h-[58px] flex-row items-center justify-center gap-[4px]">
            {choiceMade ? (
              <button
                className="h-[46px] flex-1 border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
                disabled
              >
                {choiceLabel(roll.choice)}
              </button>
            ) : (
              <>
                <button
                  className="h-[46px] flex-1 border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
                  disabled={!canRoll}
                  onClick={() => onChoose(roll.rollId, "Need")}
                >
                  Need
                </button>
                <button
                  className="h-[46px] flex-1 border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
                  disabled={!canRoll}
                  onClick={() => onChoose(roll.rollId, "Greed")}
                >
                  Greed
                </button>
                <button
                  className="h-[46px] flex-1 border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
                  disabled={busy || roll.resolved}
                  onClick={() => onChoose(roll.rollId, "Pass")}
                >
                  Pass
                </button>
              </>
            )}
          </div>
        ) : (
          <div className="flex h-[58px] flex-col items-stretch justify-center gap-[5px]">
            <button
              className="h-[22px] w-[58px] border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
              disabled={!canRoll}
              onClick={() => onChoose(roll.rollId, "Roll")}
            >
              {choiceMade ? choiceLabel(roll.choice) : "Roll"}
            </button>
            <button
              className="h-[22px] w-[58px] border border-[#35220d] bg-[#14110d] text-[11px] font-bold leading-[20px] text-[#d7c28a] shadow-[inset_1px_1px_0_rgba(255,255,255,0.12),inset_-1px_-1px_0_rgba(0,0,0,0.85)] hover:border-[#60411a] hover:text-[#f2dd9b] disabled:border-[#1e1a16] disabled:text-[#5e5644]"
              disabled={busy || choiceMade || roll.resolved}
              onClick={() => onChoose(roll.rollId, "Pass")}
            >
              Pass
            </button>
          </div>
        )}
      </div>
      {roll.resultText && (
        <div
          className={`absolute bottom-[3px] left-[64px] truncate text-[10px] leading-[10px] text-[#d9c38a] ${needGreed ? "right-[160px]" : "right-[74px]"}`}
        >
          {roll.resultText}
        </div>
      )}
    </div>
  );
}

function SettingsNumberField({
  value,
  min,
  max,
  disabled,
  onChange,
}: {
  value: number;
  min: number;
  max: number;
  disabled: boolean;
  onChange: (value: number) => void;
}) {
  // Hold the raw text locally so the field can be cleared and retyped freely;
  // the min/max clamp is only applied when the field loses focus.
  const [text, setText] = useState(String(value));

  // Re-seed from the parent whenever the committed value changes from the
  // outside (mode switch, reset-to-default, apply). While typing, `value`
  // stays put because we only push a number up on blur.
  useEffect(() => {
    setText(String(value));
  }, [value]);

  const commit = () => {
    const parsed = Number(text);
    const next =
      text.trim() === "" || !Number.isFinite(parsed)
        ? min
        : clamp(parsed, min, max);
    setText(String(next));
    onChange(next);
  };

  return (
    <BTInput
      type="number"
      min={min}
      max={max}
      value={text}
      disabled={disabled}
      onChange={(event) => setText(event.currentTarget.value)}
      onBlur={commit}
      className="bt-field h-[30px] w-[64px] text-center disabled:opacity-50"
    />
  );
}

function modeLabel(mode: SettingsMode, isInBG: boolean) {
  if (mode === "treasurer") {
    return isInBG ? "Treasurer" : "Autosplit";
  }
  return MODE_OPTIONS.find((option) => option.value === mode)?.label ?? mode;
}

function LootRollSettingsPanel({
  draft,
  currentMode,
  isLeader,
  isInBG,
  defaultLevel,
  saving,
  isPaused,
  pausedCount,
  pausing,
  onChange,
  onApply,
  onTogglePause,
}: {
  draft: SettingsDraft;
  currentMode: SettingsMode;
  isLeader: boolean;
  isInBG: boolean;
  defaultLevel: number;
  saving: boolean;
  isPaused: boolean;
  pausedCount: number;
  pausing: boolean;
  onChange: <K extends keyof SettingsDraft>(
    key: K,
    value: SettingsDraft[K],
  ) => void;
  onApply: () => void;
  onTogglePause: (paused: boolean) => void;
}) {
  const isRaid = draft.mode === "raid";
  const isTreasurer = draft.mode === "treasurer";
  const treasurerLabel = modeLabel("treasurer", isInBG);
  const treasurerInfo = isInBG
    ? "Your BG will use a Treasurer or Autosplit."
    : "Your group will use Autosplit.";

  // Switching away from Raid while items are still queued to roll is rejected
  // server-side; disable Apply so the reason is clear before the round drains.
  const applyBlockedByPending =
    currentMode === "raid" && pausedCount > 0 && draft.mode !== "raid";

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-[6px] overflow-y-auto overflow-x-hidden px-[6px] py-[2px]">
      {!isLeader && (
        <BTText as="div" size="text-sm" tone="muted">
          Only the group leader can change these settings.
        </BTText>
      )}

      <div>
        <BTText as="div" size="text-sm" tone="muted" className="mb-[3px]">
          Current Mode: {modeLabel(currentMode, isInBG)}
        </BTText>
        <div className="flex gap-[6px]">
          {MODE_OPTIONS.map((option) => (
            <BTTextButton
              key={option.value}
              fullWidth
              height={28}
              active={draft.mode === option.value}
              disabled={!isLeader}
              onClick={() => onChange("mode", option.value)}
            >
              {option.value === "treasurer" ? treasurerLabel : option.label}
            </BTTextButton>
          ))}
        </div>
      </div>

      {isTreasurer ? (
        <BTText as="div" size="text-sm" tone="muted">
          {treasurerInfo}
        </BTText>
      ) : (
        <>
          <div className="flex items-center justify-between gap-[8px]">
            <BTText
              size="text-sm"
              tone="muted"
              title="The time allowed for each loot roll."
            >
              Timer ({TIMER_MIN}–{TIMER_MAX}s)
            </BTText>
            <SettingsNumberField
              value={draft.timer}
              min={TIMER_MIN}
              max={TIMER_MAX}
              disabled={!isLeader}
              onChange={(value) => onChange("timer", value)}
            />
          </div>

          {isRaid && (
            <div className="flex items-start gap-[16px]">
              <div className="flex flex-1 items-center justify-between gap-[8px]">
                <BTText
                  size="text-sm"
                  tone="muted"
                  title="How many rolls a player gets within the timer period."
                >
                  Max Rolls ({MAXROLLS_MIN}–{MAXROLLS_MAX})
                </BTText>
                <SettingsNumberField
                  value={draft.maxRolls}
                  min={MAXROLLS_MIN}
                  max={MAXROLLS_MAX}
                  disabled={!isLeader}
                  onChange={(value) => onChange("maxRolls", value)}
                />
              </div>

              <div className="flex flex-1 items-center justify-between gap-[8px]">
                <BTText
                  size="text-sm"
                  tone="muted"
                  title="The minimum item utility for loot to be rolled on, vs autosplit."
                >
                  Min Utility ({UTILITY_MIN}–{UTILITY_MAX})
                </BTText>
                <SettingsNumberField
                  value={draft.minUtility}
                  min={UTILITY_MIN}
                  max={UTILITY_MAX}
                  disabled={!isLeader}
                  onChange={(value) => onChange("minUtility", value)}
                />
              </div>
            </div>
          )}

          <div className="flex items-center justify-between gap-[8px]">
            <BTText
              size="text-sm"
              tone="muted"
              title="The minimum mob level for loot to be rolled on, vs autosplit."
            >
              Mob Level ({LEVEL_MIN}–{LEVEL_MAX})
            </BTText>
            <div className="flex items-center gap-[8px]">
              <BTTextButton
                height={28}
                disabled={!isLeader}
                tooltip="Reset level to the default"
                onClick={() => onChange("level", defaultLevel)}
              >
                Reset to Default
              </BTTextButton>
              <SettingsNumberField
                value={draft.level}
                min={LEVEL_MIN}
                max={LEVEL_MAX}
                disabled={!isLeader}
                onChange={(value) => onChange("level", value)}
              />
            </div>
          </div>

          <BTText as="div" size="text-sm" tone="muted">
            Loot dropped from mobs under the mob level or min utility will be
            Autosplit.
          </BTText>

          {isRaid && (
            <div className="flex items-center justify-center gap-[10px]">
              {isPaused ? (
                <>
                  <BTTextButton
                    className="w-[110px]"
                    height={28}
                    disabled={!isLeader || pausing}
                    tooltip="Resume new loot rolls."
                    onClick={() => onTogglePause(false)}
                  >
                    {pausing ? "…" : "Start Rolls"}
                  </BTTextButton>
                  <BTText size="text-sm" tone="muted">
                    Items to Roll: {pausedCount}
                  </BTText>
                </>
              ) : (
                <BTTextButton
                  className="w-[110px]"
                  height={28}
                  disabled={!isLeader || pausing}
                  tooltip="Pause new loot rolls."
                  onClick={() => onTogglePause(true)}
                >
                  {pausing ? "…" : "Pause Rolls"}
                </BTTextButton>
              )}
            </div>
          )}
        </>
      )}

      {isLeader && (
        <div className="mt-auto flex justify-center pt-[2px]">
          <BTTextButton
            tooltip={
              applyBlockedByPending
                ? "Finish the current Raid rolls before switching modes."
                : "You must click Apply to save your changes."
            }
            className="w-[110px]"
            height={28}
            disabled={saving || applyBlockedByPending}
            onClick={onApply}
          >
            {saving ? "Saving…" : "Apply"}
          </BTTextButton>
        </div>
      )}
    </div>
  );
}

export default function LootRollWindow() {
  const [data, setData] = useState<LootRollWindowState>(() => readWindowData());
  const [busyRollId, setBusyRollId] = useState("");
  const [now, setNow] = useState(Date.now());
  // Tracks the previous count of active rolls so the window only auto-closes
  // when the last roll drains, not when it's opened empty (e.g. via command to
  // change settings).
  const prevRollCountRef = useRef(0);
  // Roll ids already pushed to this window. The webview is only hidden (never
  // destroyed), so this survives across opens and lets an incoming roll be told
  // apart from a re-push of ones already listed.
  const seenRollIdsRef = useRef(new Set<string>());
  const getCompareItems = useTooltipCompareItems(!canUseMockData());

  const settings = data.settings;
  const isLeader = !!data.isLeader;
  const isInBG = !!data.isInBG;
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [savingSettings, setSavingSettings] = useState(false);
  const [pausing, setPausing] = useState(false);
  const isPaused = !!settings?.isPaused;
  const pausedCount = settings?.pausedCount ?? 0;
  const [draft, setDraft] = useState<SettingsDraft>(() =>
    settingsToDraft(settings),
  );

  // Keep the draft in sync with the server while the panel is closed, and for
  // non-leaders (who only ever view the values). A leader editing with the panel
  // open keeps their in-progress edits; the panel is re-seeded from the server
  // each time they open it (see openSettings).
  useEffect(() => {
    if (settingsOpen && isLeader) {
      return;
    }
    setDraft(settingsToDraft(settings));
  }, [settings, settingsOpen, isLeader]);

  const openSettings = () => {
    setDraft(settingsToDraft(settings));
    setSettingsOpen(true);
  };

  const setDraftField = <K extends keyof SettingsDraft>(
    key: K,
    value: SettingsDraft[K],
  ) =>
    setDraft((current) => {
      const next = { ...current, [key]: value };
      // Each mode carries its own mob level, so switching modes reseeds the
      // level field with that mode's chosen (or default) value.
      if (key === "mode") {
        next.level = levelForMode(value as SettingsMode, settings);
      }
      return next;
    });

  const applySettings = async () => {
    if (!isLeader || savingSettings) {
      return;
    }

    if (canUseMockData()) {
      setSettingsOpen(false);
      return;
    }

    setSavingSettings(true);
    try {
      const result = await updateLootRollSettings({
        mode: draft.mode,
        timer: draft.timer,
        maxRolls: draft.maxRolls,
        // Mob level applies in raid and need/greed modes, but not treasurer.
        level: draft.mode === "treasurer" ? null : draft.level,
        // Min utility is a raid-only gate; leave it unchanged in other modes.
        minUtility: draft.mode === "raid" ? draft.minUtility : null,
      });

      if (!result?.success) {
        toast.error(
          result?.errors?.join(", ") || "Could not update loot roll settings",
        );
        return;
      }

      if (result.errors?.length) {
        toast.error(result.errors.join(", "));
      }

      // Reflect the applied settings locally right away. Prefer the server's
      // echoed settings, but if none come back, fold the draft we just saved
      // into the current settings so reopening the panel shows the new values
      // instead of the stale ones from the last loot-roll push.
      const nextSettings: LootRollSettings = result.settings ?? {
        ...settings,
        mode: draft.mode,
        timer: draft.timer,
        maxRolls: draft.maxRolls,
        levelOverride: draft.mode === "treasurer" ? null : draft.level,
        minUtility:
          draft.mode === "raid" ? draft.minUtility : settings?.minUtility,
      };
      setData((current) => ({ ...current, settings: nextSettings }));
      setDraft(settingsToDraft(nextSettings));
      setSettingsOpen(false);
    } catch {
      toast.error("Could not update loot roll settings");
    } finally {
      setSavingSettings(false);
    }
  };

  const togglePause = async (paused: boolean) => {
    if (!isLeader || pausing) {
      return;
    }

    if (canUseMockData()) {
      setData((current) => ({
        ...current,
        settings: { ...current.settings, isPaused: paused },
      }));
      // Starting rolls closes the settings panel and returns to the roll list.
      if (!paused) {
        setSettingsOpen(false);
      }
      return;
    }

    setPausing(true);
    try {
      const result = await setLootRollPaused(paused);
      if (!result?.success) {
        toast.error(
          result?.errors?.join(", ") ||
            "Could not update loot roll pause state",
        );
        return;
      }

      setData((current) => ({
        ...current,
        settings: result.settings ?? { ...current.settings, isPaused: paused },
      }));
      // Starting rolls closes the settings panel and returns to the roll list.
      if (!paused) {
        setSettingsOpen(false);
      }
    } catch {
      toast.error("Could not update loot roll pause state");
    } finally {
      setPausing(false);
    }
  };

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    const applyState = (state: any) => {
      if (!Array.isArray(state?.rolls)) {
        return;
      }

      const next = state as LootRollWindowState;

      // A roll id we haven't seen before means the window is being opened (or
      // updated) by a new roll, so leave the settings panel and show the item.
      const seen = seenRollIdsRef.current;
      let hasNewRoll = false;
      for (const roll of next.rolls) {
        if (!seen.has(roll.rollId)) {
          seen.add(roll.rollId);
          if (roll.choice === "Pending" && !roll.resolved) {
            hasNewRoll = true;
          }
        }
      }

      if (hasNewRoll) {
        setSettingsOpen(false);
      }

      setData(next);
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
        // Once the player picks an option (Roll/Need/Greed/Pass), drop the item
        // from the window.
        if (roll.choice !== "Pending") {
          return false;
        }

        if (roll.resolved) {
          return true;
        }

        return secondsUntil(roll.endsAtUtc) > 0;
      }),
    [data, now],
  );

  // The quota and cooldown only apply to raid rolls, so both are hidden and
  // inert in a pure NeedGreed window.
  const hasRaidRoll = useMemo(
    () => rolls.some((roll) => !isNeedGreedMode(roll.mode)),
    [rolls],
  );

  const quota = useMemo(() => {
    const { rollsRemaining, rollQuota } = data;
    if (
      !hasRaidRoll ||
      typeof rollsRemaining !== "number" ||
      typeof rollQuota !== "number"
    ) {
      return null;
    }

    return {
      remaining: deriveRollsRemaining(rolls, rollsRemaining, rollQuota, now),
      quota: rollQuota,
    };
  }, [data, rolls, hasRaidRoll, now]);

  // The roll cooldown is a single player-wide timer, not per-item; take the
  // latest expiry across raid rolls (they carry the same value) and show it once
  // at the bottom of the window. NeedGreed rolls are ignored.
  const cooldownSeconds = useMemo(() => {
    let latest: string | undefined;
    let latestMs = 0;
    for (const roll of rolls) {
      if (isNeedGreedMode(roll.mode) || !roll.cooldownUntilUtc) {
        continue;
      }
      const ms = new Date(roll.cooldownUntilUtc).getTime();
      if (ms > latestMs) {
        latestMs = ms;
        latest = roll.cooldownUntilUtc;
      }
    }
    return secondsUntil(latest);
  }, [rolls, now]);

  // Grow the window to fit up to MAX_VISIBLE_ROLLS rolls (plus the always-shown
  // header and the optional cooldown footer); beyond that it stays fixed and the
  // list scrolls. With the settings panel open the window expands to a fixed
  // size big enough for every field.
  const visibleRows = Math.min(Math.max(rolls.length, 1), MAX_VISIBLE_ROLLS);
  const listHeight = visibleRows * ROW_HEIGHT + (visibleRows - 1) * ROW_GAP;
  const rollsWindowHeight =
    FRAME_BORDER * 2 +
    HEADER_HEIGHT +
    (hasRaidRoll ? COOLDOWN_FOOTER_HEIGHT : 0) +
    listHeight +
    5;
  const windowHeight = settingsOpen
    ? Math.max(rollsWindowHeight, SETTINGS_MIN_WINDOW_HEIGHT)
    : rollsWindowHeight;

  useEffect(() => {
    const prevRollCount = prevRollCountRef.current;
    prevRollCountRef.current = rolls.length;

    // Don't auto-hide while the settings panel is open — the leader may be
    // adjusting settings before or between rolls.
    if (canUseMockData() || !isTauri || settingsOpen) {
      return;
    }

    if (rolls.length === 0) {
      // Only close when the last active roll just drained. A window opened
      // empty (e.g. via command to view/change settings) stays open until the
      // player closes it with the corner close button.
      if (prevRollCount > 0) {
        void getCurrentWebviewWindow().hide();
      }
      return;
    }

    if (rolls.every((roll) => roll.resolved)) {
      const timer = window.setTimeout(() => {
        void getCurrentWebviewWindow().hide();
      }, RESULT_CLOSE_DELAY_MS);
      return () => window.clearTimeout(timer);
    }
  }, [rolls, settingsOpen]);

  const applyChoice = (rollId: string, choice: LootRollChoice) =>
    setData((current) => ({
      ...current,
      rolls: current.rolls.map((roll) =>
        roll.rollId === rollId ? { ...roll, choice } : roll,
      ),
    }));

  const choose = async (rollId: string, choice: LootRollChoiceAction) => {
    const nextChoice: LootRollChoice = choice === "Pass" ? "Closed" : choice;

    // Optimistically record the choice so the item leaves the window right away
    // instead of waiting for the server to echo it back.
    applyChoice(rollId, nextChoice);

    if (canUseMockData()) {
      return;
    }

    setBusyRollId(rollId);
    try {
      const result = await chooseLootRoll(rollId, choice);
      if (!result?.success) {
        toast.error(result?.error || "Could not choose loot roll option");
        applyChoice(rollId, "Pending");
      }
    } catch {
      toast.error("Could not choose loot roll option");
      applyChoice(rollId, "Pending");
    } finally {
      setBusyRollId("");
    }
  };

  // The window opens on demand via command and can sit empty, so surface the
  // standard corner close button only while there are no rolls to act on.
  const showCloseButton = rolls.length === 0;

  return (
    <BTUIWindow
      width={WINDOW_WIDTH}
      height={windowHeight}
      type={WindowType.LootRoll}
      showDefaultCloseButton={showCloseButton}
      showCornerIcons
      containerClassName="bg-transparent"
    >
      <div
        className="nine-slice-frame relative flex flex-col select-none text-white"
        style={
          {
            width: WINDOW_WIDTH,
            height: windowHeight,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        <div className="relative mb-[4px] flex h-[34px] shrink-0 items-center justify-end px-[2px]">
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
            {settingsOpen ? (
              <div className="ysabeauBold text-lg text-white outlineText">
                Loot Roll Settings
              </div>
            ) : (
              quota && (
                <div className="ysabeauBold text-sm text-[#d7c28a] outlineText">
                  {quota.remaining}/{quota.quota} rolls remaining
                </div>
              )
            )}
          </div>
          <BTTooltip tooltip="Loot roll settings">
            <button
              aria-label="Loot roll settings"
              className={`settings-icon-button relative z-10 ${
                showCloseButton ? "mr-[24px]" : ""
              }`}
              onClick={() =>
                settingsOpen ? setSettingsOpen(false) : openSettings()
              }
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="size-3.5 text-[#9c9590]"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M9.594 3.94c.09-.542.56-.94 1.11-.94h2.593c.55 0 1.02.398 1.11.94l.213 1.281c.063.374.313.686.652.855.08.04.159.083.237.127.325.183.72.2 1.04.006l1.102-.661a1.125 1.125 0 0 1 1.45.262l1.296 2.244c.25.433.162.982-.21 1.316l-.966.87c-.28.252-.395.638-.335 1.01a6.806 6.806 0 0 1 0 1.5c-.06.372.055.758.335 1.01l.966.87c.372.334.46.883.21 1.316l-1.296 2.244a1.125 1.125 0 0 1-1.45.262l-1.102-.661c-.32-.194-.715-.177-1.04.006a6.5 6.5 0 0 1-.237.127c-.339.169-.589.481-.652.855l-.213 1.281c-.09.542-.56.94-1.11.94h-2.594c-.55 0-1.019-.398-1.11-.94l-.213-1.281c-.063-.374-.313-.686-.652-.855a6.5 6.5 0 0 1-.237-.127c-.325-.183-.72-.2-1.04-.006l-1.102.661a1.125 1.125 0 0 1-1.45-.262l-1.296-2.244a1.125 1.125 0 0 1 .21-1.316l.966-.87c.28-.252.395-.638.335-1.01a6.806 6.806 0 0 1 0-1.5c.06-.372-.055-.758-.335-1.01l-.966-.87a1.125 1.125 0 0 1-.21-1.316L4.9 5.81a1.125 1.125 0 0 1 1.45-.262l1.102.661c.32.194.715.177 1.04-.006.078-.044.157-.087.237-.127.339-.169.589-.481.652-.855l.213-1.281Z"
                />
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z"
                />
              </svg>
            </button>
          </BTTooltip>
        </div>
        {settingsOpen ? (
          <LootRollSettingsPanel
            draft={draft}
            currentMode={normalizeMode(settings?.mode) ?? "raid"}
            isLeader={isLeader}
            isInBG={isInBG}
            defaultLevel={modeDefaultLevel(draft.mode, settings)}
            saving={savingSettings}
            isPaused={isPaused}
            pausedCount={pausedCount}
            pausing={pausing}
            onChange={setDraftField}
            onApply={applySettings}
            onTogglePause={togglePause}
          />
        ) : (
          <>
            <div className="min-h-0 flex-1 space-y-[8px] overflow-y-auto overflow-x-hidden pr-[2px]">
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
                    cooldownSeconds={cooldownSeconds}
                    onChoose={choose}
                    getCompareItems={getCompareItems}
                  />
                ))
              )}
            </div>
            {hasRaidRoll && (
              <div className="mt-[6px] flex h-[16px] shrink-0 items-center justify-center border-t border-[#8f28c5]/40 text-[11px] leading-[14px] text-[#b9aa82]">
                {cooldownSeconds > 0 ? (
                  <span className="text-[#d7c28a]">
                    Cooldown {cooldownSeconds}s
                  </span>
                ) : (
                  <span>Ready</span>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </BTUIWindow>
  );
}
