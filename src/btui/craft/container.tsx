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

type CraftTab = "Craft" | "Enhance";

const Craft = lazy(() => import("."));
const Enhance = lazy(() => import("../enhance"));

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

function CraftContainer() {
  const [selectedTab, setSelectedTab] = useState<CraftTab>(readSelectedTab);
  const [showOrdersPanel, setShowOrdersPanel] = useState(false);
  const [loadedTabs, setLoadedTabs] = useState<Record<CraftTab, boolean>>(
    () => ({
      Craft: true,
      Enhance: readSelectedTab() === "Enhance",
    }),
  );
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
        {/* Content area: full height minus button bar */}
        <div
          className="absolute inset-x-0 top-0 pl-[11px] pr-[8px] overflow-hidden"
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
                  showOrdersPanel={showOrdersPanel}
                  setShowOrdersPanel={setShowOrdersPanel}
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
