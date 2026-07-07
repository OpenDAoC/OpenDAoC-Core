import "./../shared.css";
import "./../components/tooltip.css";
import { craftSkills, eCraftingSkill, WindowType } from "../../util";
import IconVersionPicker from "../components/IconVersionPicker";
import { useIconVersion } from "../hooks/useIconVersion";

import "react-toastify/dist/ReactToastify.css";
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
import { BTTabsN, BTWindowShell, Text } from "../design-system";
import type { CraftWindowExtraData } from ".";

type CraftTab = "CraftRecipes" | "CraftOrders" | "Enhance";

const Craft = lazy(() => import("."));
const Enhance = lazy(() => import("../enhance"));

const readSelectedTab = (): CraftTab => {
  const rawTab = localStorage.getItem("Tab");
  if (!rawTab) {
    return "CraftRecipes";
  }

  try {
    const parsed = JSON.parse(rawTab);
    if (
      parsed?.tab === "CraftRecipes" ||
      parsed?.tab === "CraftOrders" ||
      parsed?.tab === "Enhance"
    ) {
      return parsed.tab;
    }
    if (parsed?.tab === "Craft") {
      return "CraftRecipes";
    }
  } catch (error) {
    console.warn("[Craft Cont] Failed to parse Tab localStorage", error);
  }

  return "CraftRecipes";
};

const readWindowExtraData = (): CraftWindowExtraData | null => {
  const raw = localStorage.getItem("WindowExtraData");
  if (!raw) {
    return null;
  }

  try {
    const parsed = JSON.parse(raw);
    return parsed && typeof parsed === "object" ? parsed : null;
  } catch (error) {
    console.warn("[Craft Cont] Failed to parse WindowExtraData", error);
    return null;
  }
};

function CraftContainer() {
  const [selectedTab, setSelectedTab] = useState<CraftTab>(readSelectedTab);
  const [windowExtraData, setWindowExtraData] =
    useState<CraftWindowExtraData | null>(readWindowExtraData);
  const [loadedTabs, setLoadedTabs] = useState<
    Record<"Craft" | "Enhance", boolean>
  >(() => ({
    Craft: true,
    Enhance: readSelectedTab() === "Enhance",
  }));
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
    const syncWindowExtraData = (event?: Event) => {
      const detail = (event as CustomEvent<CraftWindowExtraData | undefined>)
        ?.detail;
      setWindowExtraData(detail ?? readWindowExtraData());
    };

    syncWindowExtraData();
    window.addEventListener("storage", syncWindowExtraData);
    window.addEventListener("btui-window-extra-data", syncWindowExtraData);

    return () => {
      window.removeEventListener("storage", syncWindowExtraData);
      window.removeEventListener("btui-window-extra-data", syncWindowExtraData);
    };
  }, []);

  useEffect(() => {
    const mountedTab = selectedTab === "Enhance" ? "Enhance" : "Craft";
    setLoadedTabs((current) =>
      current[mountedTab]
        ? current
        : {
            ...current,
            [mountedTab]: true,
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

  const BUTTON_BAR_H = 31;
  const showOrdersPanel = selectedTab === "CraftOrders";
  const setShowOrdersPanel = (show: boolean) => {
    setSelectedTab(show ? "CraftOrders" : "CraftRecipes");
  };

  const renderLoadingState = () => (
    <Text
      as="div"
      variant="titleLarge"
      className="flex h-full items-center justify-center text-[#f4e5b1]"
    >
      Loading {selectedTab.toLowerCase()}...
    </Text>
  );

  return (
    <BTWindowShell
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.Craft}
      onWebsocketMessage={onWebsocketMessage}
      contentClassName="relative h-full w-full overflow-hidden p-0"
    >
      <div className="ysabeau nine-slice-frame h-full w-full text-white">
        <div className="relative h-full w-full overflow-hidden">
          {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
          {/* Content area: full height minus button bar */}
          <div
            className="absolute inset-x-0 top-0 overflow-hidden pl-[11px] pr-[8px]"
            style={{ bottom: `${BUTTON_BAR_H}px` }}
          >
            <Suspense fallback={renderLoadingState()}>
              {loadedTabs.Craft ? (
                <div
                  className={`w-full h-full ${selectedTab !== "Enhance" ? "" : "hidden"}`}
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
                    windowExtraData={windowExtraData}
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
            className="absolute inset-x-0 bottom-0 flex items-end justify-start pb-1 pl-2 pr-2.5"
            style={{ height: `${BUTTON_BAR_H}px` }}
          >
            <BTTabsN
              bare
              className="craft-bottom-tabs px-4"
              value={selectedTab}
              onValueChange={(tab) => setSelectedTab(tab as CraftTab)}
              tabs={[
                { value: "CraftRecipes", label: "Craft Recipes" },
                { value: "CraftOrders", label: "Craft Orders" },
                { value: "Enhance", label: "Enhance" },
              ]}
            />
          </div>
        </div>
      </div>
    </BTWindowShell>
  );
}
export default CraftContainer;
