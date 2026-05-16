import "./../shared.css";
import "./../components/tooltip.css";
import { craftSkills, eCraftingSkill, WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";
import IconVersionPicker from "../components/IconVersionPicker";
import { useIconVersion } from "../hooks/useIconVersion";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { info } from "@tauri-apps/plugin-log";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useClientStore } from "../../store/clientStore";
import { Suspense, lazy, useEffect, useState } from "react";
import { useListen } from "../../hooks/useListen";
import { websocketService } from "../../services/websocketService";
import { isTauri } from "../../http/http";
import {
  ChatInputTextAddress,
  getChatInputTextAddress,
  getChatInputTopY,
  readChatInputText,
} from "../../platform";

type CraftTab = "Craft" | "Enhance";

const Craft = lazy(() => import("."));
const Enhance = lazy(() => import("../enhance"));
const CHAT_INPUT_DEBUG_POLL_MS = 1000;
const CHAT_INPUT_DEBUG_TIMEOUT_MS = 450;
const CHAT_INPUT_DEBUG_MAX_FAILURES = 5;

const readSelectedTab = (): CraftTab => {
  const rawTab = localStorage.getItem("Tab");
  if (!rawTab) {
    return "Craft";
  }

  try {
    const parsed = JSON.parse(rawTab);
    if (parsed?.tab === "Craft" || parsed?.tab === "Enhance") {
      return parsed.tab;
    }
  } catch (error) {
    console.warn("[Craft Cont] Failed to parse Tab localStorage", error);
  }

  return "Craft";
};

const withTimeout = async <T,>(
  promise: Promise<T>,
  timeoutMs: number,
  label: string,
): Promise<T> => {
  let timeoutId: number | undefined;
  try {
    return await Promise.race([
      promise,
      new Promise<T>((_resolve, reject) => {
        timeoutId = window.setTimeout(
          () => reject(new Error(`${label} timed out after ${timeoutMs}ms`)),
          timeoutMs,
        );
      }),
    ]);
  } finally {
    if (timeoutId !== undefined) {
      window.clearTimeout(timeoutId);
    }
  }
};

function CraftContainer() {
  const [selectedTab, setSelectedTab] = useState<CraftTab>(readSelectedTab);
  const [loadedTabs, setLoadedTabs] = useState<Record<CraftTab, boolean>>(
    () => ({
      Craft: true,
      Enhance: readSelectedTab() === "Enhance",
    }),
  );
  const [chatInputDebug, setChatInputDebug] = useState(". Y:?");

  const SIZE = {
    Width: 850,
    Height: 580,
  };

  const { inventoryItems, refetchInventory } = usePlayerInventory();

  const { playerInfo, setPlayerInfo, refetch } = usePlayerInfo();

  const chosenCraftSkill = useClientStore((state) => state.chosenCraftSkill);
  const setChosenCraftSkill = useClientStore(
    (state) => state.setChosenCraftSkill,
  );

  useEffect(() => {
    const mountDetails = {
      isTauri,
      path: window.location.pathname,
      search: window.location.search,
      selectedTab,
    };
    console.info("[Craft Cont] mounted", mountDetails);
    if (isTauri) {
      void info(`[Craft Cont] mounted ${JSON.stringify(mountDetails)}`);
    }

    if (!isTauri) {
      websocketService.checkConnected();
    }
    // Clear stale window scale stored from the old smaller craft window
    // so the new 1000×657 window always opens at scale 1.
    const scaleKey = `btuiWindowScale:${WindowType[WindowType.Craft]}`;
    const stored = localStorage.getItem(scaleKey);
    if (stored && Number(stored) < 0.9) {
      localStorage.removeItem(scaleKey);
    }
  }, []);

  useEffect(() => {
    const syncWindowContext = () => {
      setSelectedTab(readSelectedTab());
    };

    syncWindowContext();
    window.addEventListener("storage", syncWindowContext);
    window.addEventListener("btui-tab-updated", syncWindowContext);

    return () => {
      window.removeEventListener("storage", syncWindowContext);
      window.removeEventListener("btui-tab-updated", syncWindowContext);
    };
  }, []);

  useEffect(() => {
    setLoadedTabs((current) =>
      current[selectedTab]
        ? current
        : {
            ...current,
            [selectedTab]: true,
          },
    );
  }, [selectedTab]);

  useEffect(() => {
    const debugChatInput =
      localStorage.getItem("btuiDebugChatInput") !== "false";
    if (!debugChatInput) {
      console.info("[Craft Cont] chat input debug polling disabled");
      if (isTauri) {
        void info("[Craft Cont] chat input debug polling disabled");
      }
      return;
    }

    let cancelled = false;
    let inFlight = false;
    let failureCount = 0;
    let textAddress: ChatInputTextAddress | null = null;
    let topY: number | null = null;

    const updateChatInputDebug = async () => {
      if (inFlight || failureCount >= CHAT_INPUT_DEBUG_MAX_FAILURES) {
        return;
      }

      inFlight = true;
      try {
        if (!textAddress) {
          textAddress = await withTimeout(
            getChatInputTextAddress(),
            CHAT_INPUT_DEBUG_TIMEOUT_MS,
            "getChatInputTextAddress",
          );
        }

        if (topY === null) {
          topY = await withTimeout(
            getChatInputTopY(),
            CHAT_INPUT_DEBUG_TIMEOUT_MS,
            "getChatInputTopY",
          );
        }

        const currentText = textAddress
          ? await withTimeout(
              readChatInputText(textAddress.address, textAddress.encoding, 256),
              CHAT_INPUT_DEBUG_TIMEOUT_MS,
              "readChatInputText",
            )
          : "";

        failureCount = 0;

        if (cancelled) {
          return;
        }

        setChatInputDebug(`${currentText}. Y:${topY ?? "?"}`);
      } catch (error) {
        failureCount += 1;
        console.warn("[Craft Cont] chat input debug poll failed", {
          failureCount,
          error,
        });
        if (isTauri) {
          void info(
            `[Craft Cont] chat input debug poll failed ${JSON.stringify({
              failureCount,
              error: String(error),
            })}`,
          );
        }

        if (!cancelled && failureCount >= CHAT_INPUT_DEBUG_MAX_FAILURES) {
          setChatInputDebug("chat debug paused");
          console.warn("[Craft Cont] chat input debug polling paused");
          if (isTauri) {
            void info("[Craft Cont] chat input debug polling paused");
          }
        }
      } finally {
        inFlight = false;
      }
    };

    updateChatInputDebug();
    const intervalId = window.setInterval(
      updateChatInputDebug,
      CHAT_INPUT_DEBUG_POLL_MS,
    );

    return () => {
      cancelled = true;
      window.clearInterval(intervalId);
    };
  }, []);

  useEffect(() => {
    if (!playerInfo) return;

    if (
      !chosenCraftSkill ||
      chosenCraftSkill === eCraftingSkill.BasicCrafting
    ) {
      console.log("[Craft Cont] chosenCraftSkill try update");
      const craftSkill = craftSkills.find(
        (a) => a.name === playerInfo.craftSkill,
      );
      console.log("[Craft Cont] chosenCraftSkill updating", craftSkill);
      if (craftSkill) {
        setChosenCraftSkill(craftSkill.value);
      }
    }
  }, [playerInfo]);

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    console.info("[Craft Cont] received bt websocket message", {
      type: message?.Type,
      dataKeys:
        message?.Data && typeof message.Data === "object"
          ? Object.keys(message.Data)
          : [],
      hasPlayerInfo: Boolean(playerInfo),
    });
    if (message.Type == MessageType.ClientState) {
      //close the window when client state changes
      //getCurrentWebviewWindow().destroy();
    } else if (message.Type == MessageType.PlayerInfo) {
      console.log(
        "[Craft Cont] playerInfo updating via handlebt",
        message.Data,
      );
      setPlayerInfo(message.Data);
    }
  };
  useListen("btwebsocketmessage", handlebtwebsocketmessage);
  const onWebsocketMessage = (_message: any) => {};

  const { showPicker, setIconVersion } = useIconVersion();

  const BUTTON_BAR_H = 40;

  const renderLoadingState = () => (
    <div className="flex h-full items-center justify-center text-xl text-[#f4e5b1]">
      Loading {selectedTab.toLowerCase()}...
    </div>
  );

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`bg_craft_enhance w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      type={WindowType.Craft}
      onWebsocketMessage={onWebsocketMessage}
    >
      <div
        className="ysabeau relative select-none text-white"
        style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      >
        {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
        <div className="pointer-events-none absolute left-[18px] right-[42px] top-[7px] z-50 h-[32px] truncate text-[28px] leading-[32px] text-[#f4e5b1] drop-shadow-[0_2px_2px_rgba(0,0,0,0.95)]">
          {chatInputDebug}
        </div>
        {/* Content area: full height minus button bar */}
        <div
          className="absolute inset-x-0 top-[38px] pl-[11px] pr-[34px] overflow-hidden"
          style={{ bottom: `${BUTTON_BAR_H}px` }}
        >
          <Suspense fallback={renderLoadingState()}>
            {loadedTabs.Craft ? (
              <div
                className={`w-full h-full ${selectedTab === "Craft" ? "" : "hidden"}`}
              >
                <Craft
                  playerInfo={playerInfo}
                  updatePlayerInfo={refetch}
                  chosenCraftSkill={chosenCraftSkill}
                  setChosenCraftSkill={setChosenCraftSkill}
                  inventoryItems={inventoryItems}
                  refetchInventory={refetchInventory}
                />
              </div>
            ) : null}
            {loadedTabs.Enhance ? (
              <div
                className={`w-full h-full ${selectedTab === "Enhance" ? "" : "hidden"}`}
              >
                <Enhance
                  playerInfo={playerInfo}
                  updatePlayerInfo={refetch}
                  chosenCraftSkill={chosenCraftSkill}
                  setChosenCraftSkill={setChosenCraftSkill}
                  inventoryItems={inventoryItems}
                  refetchInventory={refetchInventory}
                />
              </div>
            ) : null}
          </Suspense>
        </div>

        {/* Tab button bar pinned to the bottom */}
        <div
          className="absolute inset-x-0 bottom-0 flex justify-start items-end pb-1 pl-2 pr-2.5"
          style={{ height: `${BUTTON_BAR_H}px` }}
        >
          <DAoCButton
            disabled={selectedTab === "Craft"}
            onClick={() => setSelectedTab("Craft")}
            className="w-32 ysabeauBold"
          >
            Craft
          </DAoCButton>
          <DAoCButton
            disabled={selectedTab === "Enhance"}
            onClick={() => setSelectedTab("Enhance")}
            className="ml-2 w-32 ysabeauBold"
          >
            Enhance
          </DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default CraftContainer;
