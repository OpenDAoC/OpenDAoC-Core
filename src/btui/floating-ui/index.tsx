import { useEffect, useRef, useState } from "react";
import { BTWindowShell } from "../design-system";
import { WindowType } from "../../util";
import { isInExecutable } from "../../http/http";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useListen } from "../../hooks/useListen";

const SIZE = {
  Width: 256,
  Height: 256,
} as const;

const FLOATING_UI_EVENT_TYPE = {
  DamageDone: 1,
  DamageTaken: 2,
  SpellResisted: 3,
  RealmPoints: 4,
  Experience: 5,
} as const;

type FloatingUiPayload = {
  type?: number;
  amount?: number;
  crit?: boolean;
};

type FloatingUiBatchPayload = {
  events?: FloatingUiPayload[];
};

type FloatingMessageStyle = {
  color: string;
  startFontSize: number;
  startOffsetY: number;
  endOffsetY: number;
  text: string;
  popScale: number;
  endScale: number;
};

type FloatingMessage = FloatingMessageStyle & {
  id: number;
  delayMs: number;
};

const MESSAGE_LIFETIME_MS = 1800;
const MESSAGE_STAGGER_MS = 70;
const MESSAGE_START_OFFSET_Y = 100;
const MESSAGE_END_OFFSET_Y = 0;
const MAX_ACTIVE_MESSAGES = 1000;
const DAMAGE_DONE_COLOR = "#FFA500";
const DAMAGE_TAKEN_COLOR = "#FF0000";
const SPELL_RESISTED_COLOR = "#800080";
const REALM_POINTS_COLOR = "#DAA520";
const EXPERIENCE_COLOR = "#00FFFF";
const DEFAULT_FONT_SIZE = 24;
const CRIT_FONT_SIZE = 32;

function buildFloatingMessage(
  payload: FloatingUiPayload,
): FloatingMessageStyle | null {
  const eventType = Number(payload.type ?? 0);
  const amount = Math.max(0, Number(payload.amount ?? 0));
  const crit = Boolean(payload.crit);

  switch (eventType) {
    case FLOATING_UI_EVENT_TYPE.DamageDone:
      return {
        text: `${amount}`,
        color: DAMAGE_DONE_COLOR,
        startFontSize: crit ? CRIT_FONT_SIZE : DEFAULT_FONT_SIZE,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        popScale: crit ? 1.16 : 1.1,
        endScale: 0.76,
      };
    case FLOATING_UI_EVENT_TYPE.DamageTaken:
      return {
        text: `${amount}`,
        color: DAMAGE_TAKEN_COLOR,
        startFontSize: DEFAULT_FONT_SIZE,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        popScale: 1.1,
        endScale: 0.76,
      };
    case FLOATING_UI_EVENT_TYPE.SpellResisted:
      return {
        text: "resisted",
        color: SPELL_RESISTED_COLOR,
        startFontSize: DEFAULT_FONT_SIZE,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        popScale: 1.08,
        endScale: 0.78,
      };
    case FLOATING_UI_EVENT_TYPE.RealmPoints:
      return {
        text: `+${amount} RP`,
        color: REALM_POINTS_COLOR,
        startFontSize: DEFAULT_FONT_SIZE,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        popScale: 1.08,
        endScale: 0.78,
      };
    case FLOATING_UI_EVENT_TYPE.Experience:
      return {
        text: `+${amount} XP`,
        color: EXPERIENCE_COLOR,
        startFontSize: DEFAULT_FONT_SIZE,
        startOffsetY: MESSAGE_START_OFFSET_Y,
        endOffsetY: MESSAGE_END_OFFSET_Y,
        popScale: 1.08,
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
  const hasConsumedInitialPayloadRef = useRef(false);
  const [messages, setMessages] = useState<FloatingMessage[]>([]);

  const clearTimers = () => {
    for (const timerId of removalTimersRef.current) {
      window.clearTimeout(timerId);
    }
    removalTimersRef.current = [];
  };

  const appendMessages = (payloads: FloatingUiPayload[]) => {
    const nextMessages = payloads
      .map((payload) => buildFloatingMessage(payload))
      .filter((message): message is FloatingMessageStyle => Boolean(message));
    if (nextMessages.length === 0) {
      return;
    }

    const createdMessages = nextMessages.map((message, index) => {
      return {
        ...message,
        id: nextIdRef.current++,
        delayMs: index * MESSAGE_STAGGER_MS,
      };
    });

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
      void overlayWindow.setIgnoreCursorEvents(false);
    };
  }, []);

  useEffect(() => {
    const handleFloatingUiPayload = (payload: unknown) => {
      const entries = normalizeFloatingUiPayloads(payload);
      if (entries.length === 0) {
        return;
      }

      appendMessages(entries);
    };

    const handleExtraDataEvent = (event: Event) => {
      handleFloatingUiPayload(
        (event as CustomEvent<FloatingUiPayload | undefined>).detail,
      );
    };

    try {
      const storedPayload = localStorage.getItem("WindowExtraData");
      if (storedPayload && !hasConsumedInitialPayloadRef.current) {
        hasConsumedInitialPayloadRef.current = true;
        handleFloatingUiPayload(JSON.parse(storedPayload));
      }
    } catch (_error) {}

    const handleFloatingUiBatchEvent = (event: Event) => {
      handleFloatingUiPayload(
        (event as CustomEvent<FloatingUiPayload | FloatingUiBatchPayload>)
          .detail,
      );
    };

    window.addEventListener("btui-window-extra-data", handleExtraDataEvent);
    window.addEventListener("floating-ui-batch", handleFloatingUiBatchEvent);

    return () => {
      window.removeEventListener(
        "btui-window-extra-data",
        handleExtraDataEvent,
      );
      window.removeEventListener(
        "floating-ui-batch",
        handleFloatingUiBatchEvent,
      );
      hasConsumedInitialPayloadRef.current = false;
      clearTimers();
    };
  }, []);

  useListen("floatinguievent", (event: any) => {
    const entries = normalizeFloatingUiPayloads(event?.payload);
    if (entries.length === 0) {
      return;
    }

    appendMessages(entries);
  });

  return (
    <>
      <style>{`
        @keyframes floating-ui-pop {
          0% {
            opacity: 0;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) + 2px),
              0
            ) scale(1.02);
          }
          10% {
            opacity: 1;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) - 14px),
              0
            ) scale(var(--floating-pop-scale));
          }
          55% {
            opacity: 0.9;
            transform: translate3d(
              -50%,
              calc(var(--floating-start-y) - 52px),
              0
            ) scale(0.92);
          }
          100% {
            opacity: 0;
            transform: translate3d(
              -50%,
              calc(var(--floating-end-y) - 16px),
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
                  className="pointer-events-none absolute left-0 top-0 origin-center whitespace-nowrap select-none font-normal"
                  style={{
                    animation: `floating-ui-pop ${MESSAGE_LIFETIME_MS}ms linear both`,
                    animationDelay: `${message.delayMs}ms`,
                    zIndex: message.id,
                    fontFamily: '"Nunito Sans", sans-serif',
                    color: message.color,
                    fontSize: `${message.startFontSize}px`,
                    lineHeight: 1,
                    willChange: "transform, opacity",
                    textShadow:
                      "0 1px 0 rgba(0,0,0,0.85), 0 0 4px rgba(0,0,0,0.45)",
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
