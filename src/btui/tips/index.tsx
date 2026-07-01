import "./../shared.css";

import { useEffect, useMemo, useState } from "react";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { open as openShell } from "@tauri-apps/plugin-shell";
import { invoke } from "@tauri-apps/api/core";
import { saveWindowState, StateFlags } from "@tauri-apps/plugin-window-state";

import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import { isTauri } from "../../http/http";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { PlayerInfo } from "../api/player";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import tipData from "../../data/tip_data.json";

const SIZE = {
  Width: 780,
  Height: 300,
};

// Max character level. At the level cap, players still see newbie tips — just
// no longer prioritized ahead of veteran tips.
const MAX_LEVEL = 50;

interface Tip {
  Title: string;
  Description: string;
  ClassID: number;
  PlayerMinLevel: number;
  PlayerMinRealmRank: number;
  TipID: number;
  IsNewbieTip: boolean;
  // Optional — when set the "Go To Feature" button opens the related window.
  CanOpenUI?: boolean;
  // Optional — when set the "View Wiki" button opens this URL.
  WikiURL?: string;
}

const TIPS = tipData as Tip[];

// DAoC realm rank is derived from the realm level (10 realm levels per rank).
const getRealmRank = (info?: PlayerInfo) =>
  Math.floor((info?.realmLevel ?? 0) / 10) + 1;

const shuffle = <T,>(items: T[]): T[] => {
  const copy = [...items];
  for (let i = copy.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [copy[i], copy[j]] = [copy[j], copy[i]];
  }
  return copy;
};

// Opens the feature window relevant to a tip. Keyed by TipID so new tips can be
// wired up here without touching the rest of the component.
const openTipFeature = (tip: Tip) => {
  switch (tip.TipID) {
    case 0: // The LFG Tool
      openWindow({ WindowName: "LFG" });
      break;
    case 1008: // Salvaging
      openWindow({ WindowName: "Inventory" });
      break;
    default:
      console.warn(`[Tips] No feature UI wired for TipID ${tip.TipID}`);
  }
};

// Normalizes a requested TipID from an extra-data payload. The server uses -1
// to mean "no specific tip", which we treat as undefined.
function parseRequestedTipId(source: any): number | undefined {
  const id = source?.tipId ?? source?.TipID ?? source?.tipID;
  return typeof id === "number" && id !== -1 ? id : undefined;
}

function readRequestedTipId(): number | undefined {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    if (raw) {
      return parseRequestedTipId(JSON.parse(raw));
    }
  } catch {}
  return undefined;
}

function TipsWindow() {
  const { playerInfo, setPlayerInfo, authStatus } = usePlayerInfo();

  // Keep player info current from the server's SignalR push, the same way the
  // other data windows do. Without this the window only has the provider's
  // one-shot REST fetch, so it can render before player info is available.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  });

  const [requestedTipId, setRequestedTipId] = useState<number | undefined>(() =>
    readRequestedTipId(),
  );

  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const detail = (event as CustomEvent).detail;
      setRequestedTipId(parseRequestedTipId(detail));
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  // Randomized bucketing, keyed on veteran status and level:
  //  - Veterans never see newbie tips — they only get veteran tips.
  //  - Max-level players not yet flagged veteran get every tip, fully mixed, so
  //    newbie tips aren't forced to the front.
  //  - Everyone else gets newbie tips in the first bucket, veteran tips in the
  //    second.
  // Re-computed — and therefore re-randomized — whenever the player info the
  // server sends changes. When the server requests a specific TipID it is
  // pulled to the front so the window opens on it (even if it wouldn't
  // otherwise qualify).
  const tips = useMemo(() => {
    const level = playerInfo?.level ?? 0;
    const classId = playerInfo?.classId ?? 0;
    const realmRank = getRealmRank(playerInfo);
    const isVeteran = playerInfo?.isVeteran ?? false;

    const classRelevant = (tip: Tip) =>
      tip.ClassID === 0 || tip.ClassID === classId;

    const meetsRequirements = (tip: Tip) =>
      level >= tip.PlayerMinLevel && realmRank >= tip.PlayerMinRealmRank;

    const eligible = TIPS.filter(
      (tip) => classRelevant(tip) && meetsRequirements(tip),
    );

    const veteranTips = eligible.filter((tip) => !tip.IsNewbieTip);
    const newbieTips = eligible.filter((tip) => tip.IsNewbieTip);

    let combined: Tip[];
    if (isVeteran) {
      combined = shuffle(veteranTips);
    } else if (level >= MAX_LEVEL) {
      combined = shuffle(eligible);
    } else {
      combined = [...shuffle(newbieTips), ...shuffle(veteranTips)];
    }

    if (requestedTipId !== undefined) {
      const requested = TIPS.find((tip) => tip.TipID === requestedTipId);
      if (requested) {
        return [
          requested,
          ...combined.filter((tip) => tip.TipID !== requestedTipId),
        ];
      }
    }

    return combined;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [
    playerInfo?.level,
    playerInfo?.classId,
    playerInfo?.realmLevel,
    playerInfo?.isVeteran,
    requestedTipId,
  ]);

  const [currentIndex, setCurrentIndex] = useState(0);

  // A server-requested tip sits at index 0, so opening on it just means
  // resetting to the front. Otherwise keep the current index in range.
  useEffect(() => {
    if (requestedTipId !== undefined) {
      setCurrentIndex(0);
      return;
    }
    setCurrentIndex((prev) => Math.max(0, Math.min(prev, tips.length - 1)));
  }, [tips, requestedTipId]);

  const currentTip = tips[currentIndex];

  const canGoPrev = currentIndex > 0;
  const canGoNext = currentIndex < tips.length - 1;

  const goPrev = () => canGoPrev && setCurrentIndex((i) => i - 1);
  const goNext = () => canGoNext && setCurrentIndex((i) => i + 1);

  const onViewWiki = () => {
    if (!currentTip?.WikiURL) return;
    if (isTauri) {
      openShell(currentTip.WikiURL);
    } else {
      window.open(currentTip.WikiURL, "_blank");
    }
  };

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      showDefaultCloseButton={false}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.Tips}
      style={{
        background: "url(/client/bg_tip.webp) 0 0 / 100% 100% no-repeat",
      }}
    >
      <div className="relative h-full w-full select-none text-white ysabeau">
        {/* Move (drag) handle — overlays the frame's top-left icon */}
        <MoveButton />
        {/* Close button — overlays the frame's top-right icon */}
        <CloseButton />

        {currentTip ? (
          <>
            {/* Previous tip */}
            <ArrowButton
              side="left"
              enabled={canGoPrev}
              onClick={goPrev}
              label="Previous tip"
            />
            {/* Next tip */}
            <ArrowButton
              side="right"
              enabled={canGoNext}
              onClick={goNext}
              label="Next tip"
            />

            {/* Title / divider / description stack. Keeping these in flow means
                the divider and description reflow automatically if the title
                font size changes. */}
            <div className="absolute inset-0 flex flex-col items-center px-[120px] pt-[16px] pb-[74px]">
              <div className="ysabeauBold text-center text-[34px] leading-[38px] tracking-wide text-[#d9d9d9]">
                {currentTip.Title}
              </div>
              <img
                src="/client/TipDivider.webp"
                alt=""
                draggable={false}
                className="mt-[6px] h-[22px] w-[300px] object-contain opacity-90"
              />
              <div className="flex flex-1 items-center justify-center overflow-hidden text-center text-[20px] leading-[24px] text-[#c9c4bb]">
                {currentTip.Description}
              </div>
            </div>

            {/* Bottom buttons — centered, each hidden when its data is missing */}
            <div className="absolute bottom-[30px] left-0 right-0 flex items-center justify-center gap-[18px]">
              {currentTip.CanOpenUI && (
                <BottomButton
                  label="Go To Feature"
                  onClick={() => openTipFeature(currentTip)}
                />
              )}
              {currentTip.WikiURL && (
                <BottomButton label="View Wiki" onClick={onViewWiki} />
              )}
            </div>
          </>
        ) : (
          <div className="absolute inset-0 flex items-center justify-center text-[16px] text-[#a99f8e]">
            No tips available right now.
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

function MoveButton() {
  const onMouseDown = async (
    e: React.MouseEvent<HTMLButtonElement, MouseEvent>,
  ) => {
    if (!isTauri) return;
    if (e.buttons === 1 && e.detail === 1) {
      e.preventDefault();
      await getCurrentWebviewWindow().startDragging();
      saveWindowState(StateFlags.POSITION | StateFlags.SIZE);
    }
  };
  return (
    <button
      tabIndex={-1}
      onMouseDown={onMouseDown}
      onKeyDown={(e) => e.preventDefault()}
      title="Drag to move"
      className="absolute left-[8px] top-[6px] z-20 h-[34px] w-[38px] cursor-move"
    />
  );
}

function CloseButton() {
  const onClick = async () => {
    if (!isTauri) return;
    try {
      const currentWindow = getCurrentWebviewWindow();
      invoke("hide_btui_window", { label: currentWindow.label });
    } catch {}
  };
  return (
    <button
      tabIndex={-1}
      onClick={onClick}
      title="Close"
      className="absolute right-[8px] top-[6px] z-20 h-[34px] w-[38px] cursor-pointer"
    />
  );
}

function ArrowButton({
  side,
  enabled,
  onClick,
  label,
}: {
  side: "left" | "right";
  enabled: boolean;
  onClick: () => void;
  label: string;
}) {
  const src =
    side === "left"
      ? "/client/LeftArrowButton.webp"
      : "/client/RightArrowButton.webp";
  return (
    <button
      tabIndex={-1}
      onClick={onClick}
      disabled={!enabled}
      title={label}
      aria-label={label}
      className={`absolute top-1/2 z-10 h-[64px] w-[64px] -translate-y-1/2 ${
        side === "left" ? "left-[26px]" : "right-[26px]"
      } ${
        enabled
          ? "opacity-90 hover:opacity-100"
          : "pointer-events-none opacity-30"
      }`}
      style={{ background: `url(${src}) center / contain no-repeat` }}
    />
  );
}

function BottomButton({
  label,
  onClick,
}: {
  label: string;
  onClick: () => void;
}) {
  return (
    <button
      tabIndex={-1}
      onClick={onClick}
      className="relative flex h-[46px] w-[220px] items-center justify-center ysabeau text-[17px] uppercase tracking-wide text-[#d0cbc2] transition-colors hover:text-white"
      style={{
        background:
          "url(/client/TipBottomButton.webp) 0 0 / 100% 100% no-repeat",
      }}
    >
      {label}
    </button>
  );
}

export default TipsWindow;
