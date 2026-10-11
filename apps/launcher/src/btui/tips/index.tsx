import "./../shared.css";

import { useEffect, useRef, useState, type CSSProperties } from "react";
import {
  getCurrentWebviewWindow,
  invoke,
  openExternal as openShell,
} from "../../runtime";

import BTUIWindow from "../components/BTUIWindow";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { BTTextButton, BTTooltip } from "../design-system";
import { WindowType } from "../../util";
import { isTauri } from "../../http/http";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { PlayerInfo } from "../api/player";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { toggleTips } from "../api/tips";
import { readWindowExtraData } from "../windowExtraData";
import tipData from "../../data/tip_data.json";

const SIZE = {
  Width: 563,
  Height: 203,
};

interface Tip {
  Title: string;
  Description: string;
  // Classes this tip applies to. Empty or containing 0 means "all classes".
  ClassID: number[];
  PlayerMinLevel: number;
  PlayerMaxLevel: number;
  PlayerMinRealmRank: number;
  PlayerMaxRealmRank: number;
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

// The only inputs that affect which tips are shown and in what order. PlayerInfo
// is pushed frequently with these fields unchanged, so we compare this signature
// to avoid reshuffling when nothing tip-relevant actually changed.
const getTipSignature = (
  info: PlayerInfo | undefined,
  requestedTipId: number | undefined,
) =>
  [
    info?.level ?? 0,
    info?.classId ?? 0,
    getRealmRank(info),
    info?.isVeteran ?? false,
    requestedTipId ?? "",
  ].join("|");

const shuffle = <T,>(items: T[]): T[] => {
  const copy = [...items];
  for (let i = copy.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [copy[i], copy[j]] = [copy[j], copy[i]];
  }
  return copy;
};

// Some features are configured in the launcher itself rather than in a BTUI
// window, so those tips bring the launcher forward instead.
const focusLauncher = () => {
  if (!isTauri) return;
  invoke("focus_launcher_window").catch((err) =>
    console.warn("[Tips] Failed to focus the launcher window", err),
  );
};

// Raises a feature window without ever toggling it away: a bare open request is
// a toggle for some windows, so a tip's button would put away a window the
// player already had open. forceShow means "put this on screen" either way.
const showWindow = (windowName: string, extraData?: any) => {
  void openWindow({ WindowName: windowName }, extraData, { forceShow: true });
};

// Opens the feature window relevant to a tip. Keyed by TipID so new tips can be
// wired up here without touching the rest of the component.
const openTipFeature = (tip: Tip) => {
  switch (tip.TipID) {
    case 1: // Salvaging — salvage from your bag/inventory
      showWindow("Inventory");
      break;
    case 2: // Crafting
      showWindow("Craft");
      break;
    case 3: // Enhancing
      showWindow("Enhance");
      break;
    case 4: // Looking for Group
      showWindow("Group");
      break;
    case 6: // Bags
      showWindow("Inventory");
      break;
    case 7: // Item Database
      showWindow("Items");
      break;
    case 8: // Map
    case 31: // Exploration Points — found on the map
    case 32: // Named Mobs — tracked on the map
      showWindow("Map");
      break;
    case 9: // Reforging
      showWindow("Reforge");
      break;
    case 12: // Template Builder — a tab in the craft window
      showWindow("Template");
      break;
    case 13: // Bug Reports
      showWindow("Bug");
      break;
    case 22: // Effect Windows — in-game settings, Effect Windows tab
      showWindow("InGameSettings", { category: "effects" });
      break;
    case 28: // BT Keybinds — in-game settings, Gameplay tab
      showWindow("InGameSettings", { category: "gameplay" });
      break;
    case 29: // BT UI Basics — BT Menu (/bto)
      showWindow("MiniMenu");
      break;
    case 44: // Nameplates — in-game settings, Gameplay tab
      showWindow("InGameSettings", { category: "gameplay" });
      break;
    case 68: // Loot Rolling
      showWindow("LootRoll");
      break;
    case 69: // Floating Combat Text — in-game settings, Floating UI tab
      showWindow("InGameSettings", { category: "floatingui" });
      break;
    case 116: // INI settings
      showWindow("InGameSettings", { category: "ini" });
      break;
    case 11: // general standing
    case 25: // spec swap
      showWindow("Standing");
      break;
    default:
      console.warn(`[Tips] No feature UI wired for TipID ${tip.TipID}`);
  }
};

// Builds the ordered, randomized tip list for the given player.
//  - Only eligible tips are included, based on the player's level, realm rank,
//    and class.
//  - Veterans never see newbie tips — they only get veteran tips.
//  - Everyone else gets all eligible tips shuffled.
//  - When the server requests a specific TipID it is pulled to the front so the
//    window opens on it (even if it wouldn't otherwise qualify).
function buildTips(
  playerInfo: PlayerInfo | undefined,
  requestedTipId: number | undefined,
): Tip[] {
  const level = playerInfo?.level ?? 0;
  const classId = playerInfo?.classId ?? 0;
  const realmRank = getRealmRank(playerInfo);
  const isVeteran = playerInfo?.isVeteran ?? false;

  const classRelevant = (tip: Tip) =>
    tip.ClassID.length === 0 ||
    tip.ClassID.includes(0) ||
    tip.ClassID.includes(classId);

  const meetsRequirements = (tip: Tip) =>
    level >= tip.PlayerMinLevel &&
    realmRank >= tip.PlayerMinRealmRank &&
    (tip.PlayerMaxLevel === 0 || level <= tip.PlayerMaxLevel) &&
    (tip.PlayerMaxRealmRank === 0 || realmRank <= tip.PlayerMaxRealmRank);

  const hasDescription = (tip: Tip) =>
    (tip.Description ?? "").trim().length > 0;

  const eligible = TIPS.filter(
    (tip) =>
      hasDescription(tip) && classRelevant(tip) && meetsRequirements(tip),
  );

  const veteranTips = eligible.filter((tip) => !tip.IsNewbieTip);
  const combined = isVeteran ? shuffle(veteranTips) : shuffle(eligible);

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
}

// Normalizes a requested TipID from an extra-data payload. The server uses -1
// to mean "no specific tip", which we treat as undefined.
function parseRequestedTipId(source: any): number | undefined {
  const id = source?.tipId ?? source?.TipID ?? source?.tipID;
  return typeof id === "number" && id !== -1 ? id : undefined;
}

function readRequestedTipId(): number | undefined {
  return parseRequestedTipId(readWindowExtraData());
}

// Rust targets btui-window-hidden at the hidden window's label, but a listener
// registered through the default `Any` target still receives events aimed at
// every other window. Closing an unrelated window — Patch Notes, which opens
// alongside this one on login — would otherwise reshuffle the tips out from
// under the player mid-read.
function isThisWindow(label: unknown): boolean {
  if (!isTauri) return true;
  try {
    return label === getCurrentWebviewWindow().label;
  } catch {
    return false;
  }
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

  const [tips, setTips] = useState<Tip[]>([]);
  const [currentIndex, setCurrentIndex] = useState(0);
  // Signature of the player data the current list was built from. The list is a
  // pure function of this signature, so we only rebuild when it actually changes
  // — this is what keeps the frequent PlayerInfo pushes (which carry the same
  // tip-relevant data) from reshuffling the list.
  const builtSignatureRef = useRef<string | null>(null);

  // Rebuilds the list only when the tip-relevant data changed since the current
  // list was built. Idempotent: calling it repeatedly (duplicate force_show
  // events, a push landing mid-open) reshuffles at most once per real change,
  // because the signature is updated as soon as the first rebuild happens.
  const rebuildTipsIfChanged = () => {
    if (!playerInfo) return; // wait until we have player info to filter on
    const signature = getTipSignature(playerInfo, requestedTipId);
    if (signature === builtSignatureRef.current) return;
    builtSignatureRef.current = signature;
    setTips(buildTips(playerInfo, requestedTipId));
    setCurrentIndex(0);
  };

  // Keep the latest rebuild closure available to the event listeners below
  // without having to re-subscribe on every PlayerInfo push.
  const rebuildRef = useRef(rebuildTipsIfChanged);
  rebuildRef.current = rebuildTipsIfChanged;

  // Whether the window is currently hidden. While hidden we can reshuffle
  // invisibly; while visible we defer so we never yank the list out from under
  // someone mid-read.
  const isHiddenRef = useRef(false);

  // Build the initial list as soon as player info is available, and apply later
  // changes immediately IF the window is currently hidden (invisible, so no
  // flash). This also covers data that changes while the window sits closed.
  useEffect(() => {
    if (builtSignatureRef.current === null || isHiddenRef.current) {
      rebuildTipsIfChanged();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [playerInfo, requestedTipId]);

  // Reshuffle when the window is hidden rather than when it reopens. Rust shows
  // the OS window slightly before it emits force_show, so rebuilding on open
  // flashes the old tip first; rebuilding on hide is invisible and the new list
  // is already in place by the time the window is shown again. hide_btui_window
  // emits this to the window once it has been hidden.
  useListen("btui-window-hidden", (event: any) => {
    if (!isThisWindow(event?.payload?.label)) return;
    isHiddenRef.current = true;
    rebuildRef.current();
  });

  // Mark the window visible again on open so later changes are deferred (not
  // reshuffled under the reader) until the next time it is hidden.
  useListen("force_show", (event: any) => {
    if (event?.payload?.url !== window.location.pathname) return;
    isHiddenRef.current = false;
  });

  const [tipsEnabled, setTipsEnabled] = useState(
    () => playerInfo?.isTipsEnabled ?? true,
  );

  // Keep the toggle in sync with the server's value as player info arrives or
  // updates via the SignalR push.
  useEffect(() => {
    if (playerInfo?.isTipsEnabled !== undefined) {
      setTipsEnabled(playerInfo.isTipsEnabled);
    }
  }, [playerInfo?.isTipsEnabled]);

  const onToggleTips = (checked: boolean) => {
    setTipsEnabled(checked);
    toggleTips(checked);
  };

  const currentTip = tips[currentIndex];

  const canGoPrev = currentIndex > 0;
  const canGoNext = currentIndex < tips.length - 1;

  const goPrev = () => canGoPrev && setCurrentIndex((i) => i - 1);
  const goNext = () => canGoNext && setCurrentIndex((i) => i + 1);

  const onViewWiki = () => {
    if (!currentTip?.WikiURL) return;
    void openShell(currentTip.WikiURL).catch((err) =>
      console.warn("[Tips] Failed to open the wiki link", err),
    );
  };

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Tips}
      containerClassName=""
      showCornerIcons
    >
      <div
        className="relative nine-slice-frame select-none text-white ysabeau"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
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
            <div className="absolute inset-0 flex flex-col items-center px-[46px] pt-[0px] pb-[30px]">
              <div className="mt-[8px] ysabeauBold text-center text-[21px] leading-[23px] text-[#d9d9d9]">
                Tip: {currentTip.Title}
              </div>
              <img
                src="/client/TipDivider.webp"
                alt=""
                draggable={false}
                className="mt-[2px] h-[15px] w-[210px] object-contain opacity-90"
              />
              <div className="flex flex-1 items-center justify-center overflow-hidden text-center text-[18px] leading-[22px] text-[#c9c4bb]">
                {currentTip.Description}
              </div>
            </div>

            {/* Bottom buttons — centered, each hidden when its data is missing */}
            <div className="absolute bottom-[2px] left-0 right-0 flex items-center justify-center gap-[18px]">
              {currentTip.CanOpenUI && (
                <BTTextButton
                  tabIndex={-1}
                  className="w-[140px]"
                  onClick={() => openTipFeature(currentTip)}
                >
                  Go To Feature
                </BTTextButton>
              )}
              {currentTip.WikiURL && (
                <BTTextButton
                  tabIndex={-1}
                  className="w-[140px]"
                  onClick={onViewWiki}
                >
                  View Wiki
                </BTTextButton>
              )}
            </div>
          </>
        ) : (
          <div className="absolute inset-0 flex items-center justify-center text-[16px] text-[#a99f8e]">
            No tips available right now.
          </div>
        )}

        {/* Auto-show toggle, pinned to the bottom-left corner */}
        <BTTooltip tooltip="Tips are shown when logging in and when starting a horse route. You can change this with the /tip command as well.">
          <div className="absolute bottom-[2px] left-[6px]">
            <DAoCCheckbox
              checked={tipsEnabled}
              onToggled={onToggleTips}
              containerClassName="text-[15px] text-[#c9c4bb] hover:text-white"
            >
              <div>Show tips</div>
            </DAoCCheckbox>
          </div>
        </BTTooltip>
      </div>
    </BTUIWindow>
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
    <BTTooltip tooltip={label}>
      <button
        tabIndex={-1}
        onClick={onClick}
        disabled={!enabled}
        aria-label={label}
        className={`absolute top-1/2 z-10 h-[34px] w-[34px] -translate-y-1/2 ${
          side === "left" ? "left-[6px]" : "right-[6px]"
        } ${
          enabled
            ? "opacity-90 hover:opacity-100"
            : "pointer-events-none opacity-30"
        }`}
        style={{ background: `url(${src}) center / contain no-repeat` }}
      />
    </BTTooltip>
  );
}

export default TipsWindow;
