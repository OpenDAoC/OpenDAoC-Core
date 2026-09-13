import { useEffect, useMemo, useRef, useState } from "react";
import { BTWindowShell } from "../design-system";
import { WindowType } from "../../util";
import {
  isCefInGame,
  isCompanionWindow,
  isInExecutable,
} from "../../http/http";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import { useListen } from "../../hooks/useListen";
import { useBTStore } from "../hooks/useBTStore";
import { readWindowExtraData } from "../windowExtraData";
import {
  DEFAULT_FLOATING_UI_STAGGER_MS,
  FLOATING_UI_STORE_KEYS,
  getFloatingUiFontFamilyCss,
  getFloatingUiAppearanceKeyForEventType,
  getFloatingUiMessageColor,
  getFloatingUiMessageFontSize,
  hasEnabledFloatingUiAppearance,
  clampFloatingUiStaggerMs,
  normalizeFloatingUiAppearanceMap,
  normalizeFloatingUiPosition,
  FLOATING_UI_SIZE,
  type FloatingUiAppearanceKey,
  type FloatingUiAppearanceMap,
  type FloatingUiPosition,
} from "./settings";
import { setCurrentBTUIWindowPosition } from "../runtime/windowControl";

const SIZE = {
  Width: FLOATING_UI_SIZE.width,
  Height: FLOATING_UI_SIZE.height,
} as const;
const MESSAGE_HORIZONTAL_PADDING = 24;

const FLOATING_UI_EVENT_TYPE = {
  DamageDone: 1,
  DamageTaken: 2,
  SpellResisted: 3,
  SpellImmune: 18,
  RealmPointsGained: 4,
  HealingDone: 6,
  Parried: 7,
  Evaded: 8,
  QuestStepProgress: 9,
  Blocked: 10,
  Missed: 11,
  Fumbled: 12,
  YouParried: 13,
  YouEvaded: 14,
  YouBlocked: 15,
  YouMissed: 16,
  YouFumbled: 17,
} as const;

// Mirrors FloatingUiDamageSource on the server.
const FLOATING_UI_DAMAGE_SOURCE = {
  Unknown: 0,
  Weapon: 1,
  Spell: 2,
  DamageOverTime: 3,
  DamageAdd: 4,
  DamageShield: 5,
  Proc: 6,
  Siege: 7,
} as const;

type FloatingUiPayload = {
  type?: number | string;
  amount?: number;
  crit?: boolean;
  source?: number | string;
  goalType?: number | string;
  current?: number;
  target?: number;
  stepText?: string;
  stepDisplayText?: string;
};

type FloatingUiBatchPayload = {
  events?: FloatingUiPayload[];
};

type FloatingMessageStyle = {
  appearanceKey: FloatingUiAppearanceKey;
  queueKey: string;
  color: string;
  fontFamily?: string;
  startFontSize: number;
  startOffsetY: number;
  endOffsetY: number;
  direction: "up" | "down";
  text: string;
  popScale: number;
  endScale: number;
  bold: boolean;
  allowWrap?: boolean;
  maxWidth?: number;
  // Weapon swings and their outcomes (block, parry, miss...) get first claim on
  // the center lane; everything else yields it while swings are landing.
  weaponFamily: boolean;
};

type FloatingMessage = FloatingMessageStyle & {
  id: number;
  delayMs: number;
  createdAt: number;
  lane: FloatingLane;
};

// Three lanes per direction: -1 left, 0 center, 1 right.
type FloatingLane = -1 | 0 | 1;
const CENTER_LANE: FloatingLane = 0;
const SIDE_LANES: readonly FloatingLane[] = [-1, 1];
const LANE_OFFSET_PX = 90;

type LaneState = {
  nextFree: number;
  lastStart: number;
  lastWeaponStart: number;
};

const MESSAGE_LIFETIME_MS = 1600;
const MESSAGE_START_OFFSET_Y = 100;
const MESSAGE_END_OFFSET_Y = 0;
const MAX_ACTIVE_MESSAGES = 1000;
const MAX_FLOATING_UI_QUEUE_DELAY_MS = 180;
// How many staggers deep a lane may queue before it is treated as overloaded.
const MAX_FLOATING_UI_QUEUE_STAGGERS = 3;
const OVERLOADED_FLOATING_UI_STAGGER_MS = 50;
// How long after a weapon hit the center lane stays reserved for weapon damage.
const WEAPON_LANE_RESERVE_MS = 1600;
const DAMAGE_DONE_COLOR = "#FFA500";
const DAMAGE_TAKEN_COLOR = "#FF0000";
const HEALING_DONE_COLOR = "#32CD32";
const SPELL_RESISTED_COLOR = "#800080";
const REALM_POINTS_COLOR = "#DAA520";
const QUEST_PROGRESS_COLOR = "#00FFFF";
const AVOIDANCE_COLOR = "#FF0000";
const FAILURE_COLOR = "#FF0000";

const FLOATING_UI_TEXT_SHADOW =
  "2px -1px 2px rgba(0, 0, 0, 0.72), 0 0 5px rgba(0, 0, 0, 0.46)";

function toFiniteNumber(value: unknown): number | null {
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : null;
  }

  if (typeof value === "string") {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : null;
  }

  return null;
}

function normalizeEnumKey(value: unknown): string | null {
  if (typeof value !== "string") {
    return null;
  }

  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function resolveEventType(type: FloatingUiPayload["type"]): string | null {
  if (typeof type === "number" && Number.isFinite(type)) {
    switch (type) {
      case FLOATING_UI_EVENT_TYPE.DamageDone:
        return "DamageDone";
      case FLOATING_UI_EVENT_TYPE.DamageTaken:
        return "DamageTaken";
      case FLOATING_UI_EVENT_TYPE.SpellResisted:
        return "SpellResisted";
      case FLOATING_UI_EVENT_TYPE.SpellImmune:
        return "SpellImmune";
      case FLOATING_UI_EVENT_TYPE.RealmPointsGained:
        return "RealmPointsGained";
      case FLOATING_UI_EVENT_TYPE.HealingDone:
        return "HealingDone";
      case FLOATING_UI_EVENT_TYPE.Parried:
        return "Parried";
      case FLOATING_UI_EVENT_TYPE.Evaded:
        return "Evaded";
      case FLOATING_UI_EVENT_TYPE.QuestStepProgress:
        return "QuestStepProgress";
      case FLOATING_UI_EVENT_TYPE.Blocked:
        return "Blocked";
      case FLOATING_UI_EVENT_TYPE.Missed:
        return "Missed";
      case FLOATING_UI_EVENT_TYPE.Fumbled:
        return "Fumbled";
      case FLOATING_UI_EVENT_TYPE.YouParried:
        return "YouParried";
      case FLOATING_UI_EVENT_TYPE.YouEvaded:
        return "YouEvaded";
      case FLOATING_UI_EVENT_TYPE.YouBlocked:
        return "YouBlocked";
      case FLOATING_UI_EVENT_TYPE.YouMissed:
        return "YouMissed";
      case FLOATING_UI_EVENT_TYPE.YouFumbled:
        return "YouFumbled";
      default:
        return `${type}`;
    }
  }

  const normalized = normalizeEnumKey(type);
  if (!normalized) {
    return null;
  }

  const numericType = Number(normalized);
  if (Number.isFinite(numericType)) {
    return resolveEventType(numericType);
  }

  return normalized;
}

function formatEnumLabel(value: unknown): string {
  const normalized = normalizeEnumKey(value);
  if (!normalized) {
    return "Progress";
  }

  return normalized
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/[_-]+/g, " ")
    .trim();
}

function buildQuestProgressText(payload: FloatingUiPayload): string {
  const stepDisplayText = normalizeEnumKey(payload.stepDisplayText);
  if (stepDisplayText) {
    return stepDisplayText;
  }

  const current = toFiniteNumber(payload.current);
  const target = toFiniteNumber(payload.target);
  const goalLabel = formatEnumLabel(payload.goalType);

  if (current !== null && target !== null) {
    return `${goalLabel} ${current}/${target}`;
  }

  if (current !== null) {
    return `${goalLabel} ${current}`;
  }

  return goalLabel;
}

function buildAmountText(
  amount: number | null,
  fallbackText: string,
  prefix = "",
  suffix = "",
): string {
  if (amount === null) {
    return fallbackText;
  }

  return `${prefix}${amount}${suffix}`;
}

function getDirection(eventType: string): "up" | "down" {
  switch (eventType) {
    case "DamageTaken":
    case "YouBlocked":
    case "YouParried":
    case "YouEvaded":
    case "Fumbled":
    case "Missed":
    case "QuestStepProgress":
    case "RealmPointsGained":
      return "down";
    case "YouFumbled":
    case "YouMissed":
    case "Blocked":
    case "Parried":
    case "Evaded":
      return "up";
    default:
      return "up";
  }
}

function isWeaponFamily(eventType: string, source: number | null): boolean {
  switch (eventType) {
    case "DamageDone":
    case "DamageTaken":
      return source === FLOATING_UI_DAMAGE_SOURCE.Weapon;
    case "Blocked":
    case "Parried":
    case "Evaded":
    case "Missed":
    case "Fumbled":
    case "YouBlocked":
    case "YouParried":
    case "YouEvaded":
    case "YouMissed":
    case "YouFumbled":
      return true;
    default:
      return false;
  }
}

function buildFloatingMessage(
  payload: FloatingUiPayload,
  appearance: FloatingUiAppearanceMap,
): FloatingMessageStyle | null {
  const style = buildFloatingMessageStyle(payload, appearance);
  if (style === null) {
    return null;
  }

  return {
    ...style,
    weaponFamily: isWeaponFamily(
      style.queueKey,
      toFiniteNumber(payload.source),
    ),
  };
}

function buildFloatingMessageStyle(
  payload: FloatingUiPayload,
  appearance: FloatingUiAppearanceMap,
): Omit<FloatingMessageStyle, "weaponFamily"> | null {
  const eventType = resolveEventType(payload.type);
  if (eventType === null) {
    return null;
  }

  const appearanceKey = getFloatingUiAppearanceKeyForEventType(eventType);
  if (appearanceKey === null) {
    return null;
  }

  const amount = toFiniteNumber(payload.amount);
  const crit = Boolean(payload.crit);
  const appearanceSettings = appearance[appearanceKey];
  if (!appearanceSettings.enabled) {
    return null;
  }
  const direction = appearanceSettings.direction;
  const fontFamily = appearanceSettings.fontFamily;
  const bold = appearanceSettings.bold;
  const startFontSize = getFloatingUiMessageFontSize(
    appearanceSettings,
    appearanceKey,
    crit,
  );
  const popScale = crit ? 1.16 : 1.08;
  const colorFor = (fallback: string) =>
    getFloatingUiMessageColor(
      appearanceSettings,
      appearanceKey,
      crit,
      fallback,
    );

  switch (eventType) {
    case "DamageDone":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: buildAmountText(amount, "0"),
        color: colorFor(DAMAGE_DONE_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale: crit ? 1.16 : 1.1,
        endScale: 0.76,
      };
    case "DamageTaken":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: buildAmountText(amount, "0"),
        color: colorFor(DAMAGE_TAKEN_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale: crit ? 1.14 : 1.1,
        endScale: 0.76,
      };
    case "HealingDone":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: buildAmountText(amount, "0", "+"),
        color: colorFor(HEALING_DONE_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale: crit ? 1.16 : 1.1,
        endScale: 0.76,
      };
    case "SpellResisted":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: "resisted",
        color: colorFor(SPELL_RESISTED_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
      };
    case "SpellImmune":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: "Immune",
        color: colorFor(SPELL_RESISTED_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
      };
    case "RealmPointsGained":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: buildAmountText(amount, "RP", "+", " RP"),
        color: colorFor(REALM_POINTS_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
      };
    case "QuestStepProgress":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: buildQuestProgressText(payload),
        color: colorFor(QUEST_PROGRESS_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
        allowWrap: true,
        maxWidth: SIZE.Width - MESSAGE_HORIZONTAL_PADDING * 2,
      };
    case "YouParried":
    case "YouBlocked":
    case "YouEvaded":
    case "YouMissed":
    case "YouFumbled":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: formatEnumLabel(eventType),
        color: colorFor(AVOIDANCE_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
      };

    case "Blocked":
    case "Parried":
    case "Evaded":
    case "Fumbled":
    case "Missed":
      return {
        appearanceKey,
        queueKey: eventType,
        bold,
        text: formatEnumLabel(eventType),
        color: colorFor(FAILURE_COLOR),
        fontFamily,
        startFontSize,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        direction,
        popScale,
        endScale: 0.78,
      };
    default:
      return null;
  }
}

function normalizeFloatingUiPayloads(payload: unknown): FloatingUiPayload[] {
  if (!payload || typeof payload !== "object") {
    return [];
  }

  if (Array.isArray(payload)) {
    return payload.filter(
      (entry): entry is FloatingUiPayload =>
        Boolean(entry) && typeof entry === "object",
    );
  }

  const maybeBatch = payload as FloatingUiBatchPayload;
  if (Array.isArray(maybeBatch.events)) {
    return maybeBatch.events.filter(
      (entry): entry is FloatingUiPayload =>
        Boolean(entry) && typeof entry === "object",
    );
  }

  return [payload as FloatingUiPayload];
}

function FloatingUi() {
  const nextIdRef = useRef(1);
  const removalTimersRef = useRef<number[]>([]);
  const [messages, setMessages] = useState<FloatingMessage[]>([]);
  const messagesRef = useRef<FloatingMessage[]>(messages);
  // Last weapon-family start per "direction:lane", kept beyond message removal
  // so the center-lane reservation honors WEAPON_LANE_RESERVE_MS in full.
  const laneWeaponStartRef = useRef<Map<string, number>>(new Map());
  const isClickThroughCompanionWindow =
    new URLSearchParams(window.location.search).get("btuiClickThrough") ===
      "1" || window.location.pathname === "/btui/floating-ui";
  const storedAppearance = useBTStore(
    (state) => state[FLOATING_UI_STORE_KEYS.appearance],
  );
  const appearance = useMemo(
    () =>
      normalizeFloatingUiAppearanceMap(
        storedAppearance as Partial<FloatingUiAppearanceMap> | undefined,
      ),
    [storedAppearance],
  );
  const floatingUiEnabled = useBTStore(
    (state) => state[FLOATING_UI_STORE_KEYS.enabled] === true,
  );
  const storedPosition = useBTStore(
    (state) => state[FLOATING_UI_STORE_KEYS.position],
  );
  const position = useMemo(
    () =>
      normalizeFloatingUiPosition(
        storedPosition as Partial<FloatingUiPosition> | undefined,
      ),
    [storedPosition],
  );
  const [isGameRunning, setIsGameRunning] = useState(true);
  const [isInWorld, setIsInWorld] = useState(true);
  const appearanceRef = useRef<FloatingUiAppearanceMap>(appearance);
  const enabledRef = useRef(floatingUiEnabled);
  const storedStaggerMs = useBTStore(
    (state) => state[FLOATING_UI_STORE_KEYS.staggerMs],
  );
  const staggerMs =
    typeof storedStaggerMs === "number"
      ? clampFloatingUiStaggerMs(storedStaggerMs)
      : DEFAULT_FLOATING_UI_STAGGER_MS;
  const staggerMsRef = useRef(staggerMs);

  useEffect(() => {
    messagesRef.current = messages;
  }, [messages]);

  useEffect(() => {
    staggerMsRef.current = staggerMs;
  }, [staggerMs]);

  useEffect(() => {
    appearanceRef.current = appearance;
  }, [appearance]);

  useEffect(() => {
    enabledRef.current = floatingUiEnabled;
  }, [floatingUiEnabled]);

  useEffect(() => {
    if (!isCefInGame) return;

    // Unlike the legacy desktop overlay, the injected CEF surface stays alive
    // and transparent between messages. Visibility follows the feature toggle,
    // not the animation queue, which removes window creation and show/hide work
    // from the combat-event path.
    const visible =
      floatingUiEnabled && hasEnabledFloatingUiAppearance(appearance);
    try {
      window.btuiHost?.setVisible(visible);
    } catch (error) {
      console.warn(
        "[FloatingUI] failed to update CEF surface visibility",
        error,
      );
    }
  }, [appearance, floatingUiEnabled]);

  useEffect(() => {
    if (isCompanionWindow) {
      // In companion mode this page is the native click-through Electron
      // window itself. The shared position store already receives the value
      // saved by the settings editor; apply it to this window as well.
      void getCurrentWebviewWindow()
        .setPosition(position.x, position.y)
        .catch((error) =>
          console.warn(
            "[FloatingUI] failed to apply companion window position",
            error,
          ),
        );
      return;
    }

    if (!isCefInGame) return;

    // Nothing can drag this window — it is click-through so combat text never
    // swallows a click meant for the game — so the position chosen in settings
    // is the only one it has, and it puts itself there whenever that changes.
    setCurrentBTUIWindowPosition(position.x, position.y);
  }, [position.x, position.y]);

  const clearTimers = () => {
    for (const timerId of removalTimersRef.current) {
      window.clearTimeout(timerId);
    }
    removalTimersRef.current = [];
  };

  const appendMessages = (payloads: FloatingUiPayload[]) => {
    if (!enabledRef.current) {
      return;
    }
    const nextMessages = payloads
      .map((payload) => buildFloatingMessage(payload, appearanceRef.current))
      .filter((message): message is FloatingMessageStyle => Boolean(message));
    if (nextMessages.length === 0) {
      return;
    }

    const now = Date.now();
    const staggerMs = staggerMsRef.current;
    // Do not let a burst of combat events build a multi-second queue. Once a
    // lane is backed up, spill to another lane (or, failing that, show the
    // event promptly with a short spacing) instead of displaying stale damage
    // long after it happened. The cap scales with the configured stagger so a
    // normal two- or three-hit sequence is never mistaken for a burst.
    const maxQueueDelayMs = Math.max(
      MAX_FLOATING_UI_QUEUE_DELAY_MS,
      staggerMs * MAX_FLOATING_UI_QUEUE_STAGGERS,
    );
    const lanes = new Map<string, LaneState>();
    const getLane = (direction: "up" | "down", lane: FloatingLane) => {
      const key = `${direction}:${lane}`;
      let state = lanes.get(key);
      if (!state) {
        state = {
          nextFree: now,
          lastStart: -Infinity,
          // Read from the ref rather than the visible messages: the reservation
          // must be able to outlive the message that created it, otherwise it
          // is silently capped at MESSAGE_LIFETIME_MS.
          lastWeaponStart: laneWeaponStartRef.current.get(key) ?? -Infinity,
        };
        lanes.set(key, state);
      }
      return state;
    };

    // A message keeps occupying its lane until its animation ends, so every
    // still-visible message (not just ones that haven't started yet) pushes the
    // lane's next free slot to at least one stagger after its start. Without
    // this, a crit that lands a beat after the base hit has already begun
    // animating gets delay 0 and stacks on top of it.
    for (const message of messagesRef.current) {
      const startAt = message.createdAt + message.delayMs;
      if (startAt + MESSAGE_LIFETIME_MS <= now) {
        continue;
      }

      const lane = getLane(message.direction, message.lane);
      lane.nextFree = Math.max(lane.nextFree, startAt + staggerMs);
      lane.lastStart = Math.max(lane.lastStart, startAt);
    }

    const pickLane = (
      message: FloatingMessageStyle,
    ): { lane: FloatingLane; delayMs: number; overloaded: boolean } => {
      const direction = message.direction;
      const center = getLane(direction, CENTER_LANE);
      // Prefer the side lane that has gone longest without a message.
      const sides = [...SIDE_LANES].sort(
        (a, b) =>
          getLane(direction, a).lastStart - getLane(direction, b).lastStart,
      );
      const centerReserved =
        !message.weaponFamily &&
        now - center.lastWeaponStart < WEAPON_LANE_RESERVE_MS;
      const candidates = centerReserved ? sides : [CENTER_LANE, ...sides];

      for (const lane of candidates) {
        const delayMs = Math.max(getLane(direction, lane).nextFree - now, 0);
        if (delayMs <= maxQueueDelayMs) {
          return { lane, delayMs, overloaded: false };
        }
      }

      // Every candidate is backed up: drop into whichever holds the oldest
      // message and show immediately.
      let fallback = candidates[0];
      for (const lane of candidates) {
        if (
          getLane(direction, lane).lastStart <
          getLane(direction, fallback).lastStart
        ) {
          fallback = lane;
        }
      }
      return { lane: fallback, delayMs: 0, overloaded: true };
    };

    const createdMessages = nextMessages.map((message) => {
      const { lane, delayMs, overloaded } = pickLane(message);
      const startAt = now + delayMs;
      const state = getLane(message.direction, lane);
      state.nextFree =
        startAt + (overloaded ? OVERLOADED_FLOATING_UI_STAGGER_MS : staggerMs);
      state.lastStart = Math.max(state.lastStart, startAt);
      if (message.weaponFamily) {
        state.lastWeaponStart = Math.max(state.lastWeaponStart, startAt);
        laneWeaponStartRef.current.set(
          `${message.direction}:${lane}`,
          state.lastWeaponStart,
        );
      }

      return {
        ...message,
        id: nextIdRef.current++,
        delayMs,
        createdAt: now,
        lane,
      };
    });

    // Keep the ref in sync synchronously so a second appendMessages call in the
    // same tick (e.g. dual-wield hits arriving as separate events) sees these as
    // pending and staggers around them instead of stacking on top.
    messagesRef.current = [...messagesRef.current, ...createdMessages].slice(
      -MAX_ACTIVE_MESSAGES,
    );
    setMessages((current) =>
      [...current, ...createdMessages].slice(-MAX_ACTIVE_MESSAGES),
    );

    for (const message of createdMessages) {
      const removalTimer = window.setTimeout(() => {
        setMessages((current) =>
          current.filter((entry) => entry.id !== message.id),
        );
        removalTimersRef.current = removalTimersRef.current.filter(
          (timerId) => timerId !== removalTimer,
        );
      }, MESSAGE_LIFETIME_MS + message.delayMs);

      removalTimersRef.current.push(removalTimer);
    }
  };

  useEffect(() => {
    if (!isInExecutable()) {
      return;
    }

    const overlayWindow = getCurrentWebviewWindow();
    void overlayWindow.setIgnoreCursorEvents(true);

    return () => {
      if (!isClickThroughCompanionWindow) {
        void overlayWindow.setIgnoreCursorEvents(false);
      }
    };
  }, [isClickThroughCompanionWindow]);

  useEffect(() => {
    if (!isInExecutable()) {
      return;
    }

    let cancelled = false;
    const syncGameRunning = async () => {
      try {
        const running = await invoke<boolean>("is_game_running");
        if (!cancelled) {
          setIsGameRunning(running);
        }
      } catch {
        // The overlay can disappear while a game-state check is pending.
      }
    };

    void syncGameRunning();
    const intervalId = window.setInterval(() => {
      void syncGameRunning();
    }, 1_000);

    return () => {
      cancelled = true;
      window.clearInterval(intervalId);
    };
  }, []);

  useListen("clientstateupdate", (event: any) => {
    const state = Number(event?.payload?.payload);
    setIsInWorld(state === 4);
  });

  useEffect(() => {
    if (!isInExecutable()) {
      return;
    }

    const overlayWindow = getCurrentWebviewWindow();
    const shouldHide =
      !floatingUiEnabled ||
      !isGameRunning ||
      !isInWorld ||
      !hasEnabledFloatingUiAppearance(appearance);

    if (shouldHide) {
      void overlayWindow.hide();
      return;
    }

    void overlayWindow.show();
    // Showing a transparent BrowserWindow can reinsert it at the top of the
    // topmost peer group. Reapply the companion ordering so interactive panels
    // remain above this passive combat-text surface.
    void invoke("raise_window_topmost");
    void overlayWindow.setIgnoreCursorEvents(true);
  }, [appearance, floatingUiEnabled, isGameRunning, isInWorld]);

  useEffect(() => {
    const handleFloatingUiPayload = (payload: unknown) => {
      const entries = normalizeFloatingUiPayloads(payload);
      if (entries.length === 0) {
        return;
      }

      appendMessages(entries);
    };

    const handleFloatingUiBatchEvent = (event: Event) => {
      handleFloatingUiPayload(
        (event as CustomEvent<FloatingUiPayload | FloatingUiBatchPayload>)
          .detail,
      );
    };

    const handleWindowExtraData = (event: Event) => {
      handleFloatingUiPayload(
        (event as CustomEvent<FloatingUiPayload | FloatingUiBatchPayload>)
          .detail ?? readWindowExtraData(),
      );
    };

    window.addEventListener("floating-ui-batch", handleFloatingUiBatchEvent);
    window.addEventListener("btui-window-extra-data", handleWindowExtraData);
    handleFloatingUiPayload(readWindowExtraData());

    return () => {
      window.removeEventListener(
        "floating-ui-batch",
        handleFloatingUiBatchEvent,
      );
      window.removeEventListener(
        "btui-window-extra-data",
        handleWindowExtraData,
      );
      clearTimers();
    };
  }, []);

  useListen("floatinguievent", (event: any) => {
    // In the executable, combat events are delivered through the Rust-injected
    // `floating-ui-batch` event. The server can also surface the same event via
    // the generic ServerMessage channel, which re-emits `floatinguievent`
    // globally — consuming both here would render every hit twice. This Tauri
    // event is the browser-mode delivery path only.
    if (isInExecutable()) {
      return;
    }

    const entries = normalizeFloatingUiPayloads(event?.payload);
    if (entries.length === 0) {
      return;
    }

    appendMessages(entries);
  });

  useListen("floating-ui-batch", (event: any) => {
    // Companion batches are emitted globally by the launcher after the native
    // surface has been created. Keeping this separate from the browser event
    // above avoids routing every combat hit through OpenWindow.
    if (!isInExecutable()) {
      return;
    }

    const entries = normalizeFloatingUiPayloads(event?.payload);
    if (entries.length === 0) {
      return;
    }

    appendMessages(entries);
  });

  useEffect(() => {
    if (!isInExecutable() || isCefInGame) return;

    // The Electron main process queues combat batches until this renderer has
    // installed its listeners. Without an explicit ready point, a batch that
    // arrives while another companion BTUI is being created can be sent before
    // this page has subscribed and disappear silently.
    void invoke("floating_ui_ready").catch((error) =>
      console.warn("[FloatingUI] failed to announce renderer readiness", error),
    );
  }, []);

  return (
    <>
      <style>{`
        @keyframes floating-ui-pop {
          0% {
            /* The number must be visible on the first painted frame. A 0 -> 1
               fade over the first 10% of this 1600 ms animation made every
               combat event look delayed by roughly 160 ms. */
            opacity: 1;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) + (var(--floating-direction) * 2px)),
              0
            ) scale(1.02);
          }
          10% {
            opacity: 1;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) + (var(--floating-direction) * -14px)),
              0
            ) scale(var(--floating-pop-scale));
          }
          55% {
            opacity: 0.9;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) + (var(--floating-direction) * -52px)),
              0
            ) scale(0.92);
          }
          100% {
            opacity: 0;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) + (var(--floating-direction) * -86px)),
              0
            ) scale(var(--floating-end-scale));
          }
        }
      `}</style>
      <BTWindowShell
        background="none"
        width={SIZE.Width}
        height={SIZE.Height}
        containerClassName="pointer-events-none h-full w-full"
        contentClassName="pointer-events-none relative h-full w-full overflow-visible p-0"
        shellClassName="pointer-events-none h-full w-full overflow-visible"
        alwaysShowContent
        showDefaultCloseButton={false}
        showDragHandle={false}
        showResizeHandle={false}
        type={WindowType.FloatingUi}
      >
        <div className="pointer-events-none absolute inset-0 overflow-visible">
          <div className="pointer-events-none absolute left-1/2 top-0 h-0 w-0">
            {messages.map((message) => {
              return (
                <div
                  key={message.id}
                  className={`pointer-events-none absolute left-0 top-0 origin-center select-none font-normal ${
                    message.allowWrap
                      ? "whitespace-normal text-center"
                      : "whitespace-nowrap"
                  }`}
                  style={{
                    left: `${message.lane * LANE_OFFSET_PX}px`,
                    animation: `floating-ui-pop ${MESSAGE_LIFETIME_MS}ms linear both`,
                    animationDelay: `${message.delayMs}ms`,
                    zIndex: message.id,
                    fontFamily: getFloatingUiFontFamilyCss(
                      message.fontFamily ?? "sans-serif",
                    ),
                    color: message.color,
                    fontSize: `${message.startFontSize}px`,
                    fontWeight: message.bold ? 700 : undefined,
                    lineHeight: 1,
                    width: message.allowWrap ? "max-content" : undefined,
                    maxWidth: message.maxWidth
                      ? `${message.maxWidth}px`
                      : undefined,
                    overflowWrap: message.allowWrap ? "normal" : undefined,
                    wordBreak: message.allowWrap ? "normal" : undefined,
                    willChange: "transform, opacity",
                    textShadow: FLOATING_UI_TEXT_SHADOW,
                    ["--floating-direction" as any]:
                      message.direction === "down" ? "-1" : "1",
                    ["--floating-start-y" as any]: `${message.startOffsetY}px`,
                    ["--floating-end-y" as any]: `${message.endOffsetY}px`,
                    ["--floating-pop-scale" as any]: `${message.popScale}`,
                    ["--floating-end-scale" as any]: `${message.endScale}`,
                  }}
                >
                  {message.text}
                </div>
              );
            })}
          </div>
        </div>
      </BTWindowShell>
    </>
  );
}

export default FloatingUi;
