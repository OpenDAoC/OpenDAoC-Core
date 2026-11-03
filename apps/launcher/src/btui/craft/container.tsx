import "./../shared.css";
import "./../components/tooltip.css";
import { craftSkills, eCraftingSkill, WindowType } from "../../util";
import IconVersionPicker from "../components/IconVersionPicker";
import { useIconVersion } from "../hooks/useIconVersion";
import { useCraftOrderBadges } from "../hooks/useCraftOrderBadges";
import { useIncomingEnhancementRequests } from "../hooks/useIncomingEnhancementRequests";

import "react-toastify/dist/ReactToastify.css";
import { ToastContainer } from "react-toastify";
import { MessageType } from "../../websockets/MessageType";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { getCurrentWebviewWindow } from "../../runtime";
import { info } from "../../runtime/log";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useClientStore } from "../../store/clientStore";
import {
  Suspense,
  lazy,
  memo,
  useCallback,
  useEffect,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import { useListen } from "../../hooks/useListen";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { websocketService } from "../../services/websocketService";
import { isTauri } from "../../http/http";
import {
  BTMenuButton,
  BTMenuItemButton,
  BTMenuItems,
  BTProgressBar,
  BTTabsN,
  BTText,
  BTWindowShell,
} from "../design-system";
import type { CraftWindowExtraData } from ".";
import type { TemplateBuilderViewRequest } from "../templatebuilder";
import {
  readWindowExtraData as readSharedWindowExtraData,
  WINDOW_EXTRA_DATA_KEY,
} from "../windowExtraData";
import { getCraftSkill } from "../utils/craftUtils";
import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import { getCraftSkillName } from "../../util";

type CraftTab =
  | "CraftRecipes"
  | "CraftOrders"
  | "Enhance"
  | "Template"
  | "KeepReforge"
  | "Extraction";

// Which pane a tab renders. Recipes and Orders are two modes of one component.
type CraftPane =
  | "Craft"
  | "Enhance"
  | "Template"
  | "KeepReforge"
  | "Extraction";

const paneForTab = (tab: CraftTab): CraftPane =>
  tab === "Enhance"
    ? "Enhance"
    : tab === "Template"
      ? "Template"
      : tab === "KeepReforge"
        ? "KeepReforge"
        : tab === "Extraction"
          ? "Extraction"
          : "Craft";

const Craft = lazy(async () => ({
  default: memo((await import(".")).default),
}));
const Enhance = lazy(async () => ({
  default: memo((await import("../enhance")).default),
}));
const TemplateBuilder = lazy(async () => ({
  default: memo((await import("../templatebuilder")).default),
}));
const KeepReforge = lazy(async () => ({
  default: memo((await import("../keepreforge/KeepReforgePanel")).default),
}));
const Extraction = lazy(async () => ({
  default: memo((await import("../extraction/ExtractionPanel")).default),
}));

const CRAFT_TAB_TITLES: Record<CraftTab, string> = {
  CraftRecipes: "Craft Recipes",
  CraftOrders: "Craft Orders",
  Enhance: "Enhance",
  Template: "Templates",
  KeepReforge: "Reforge",
  Extraction: "Extraction",
};

const CRAFT_TABS: CraftTab[] = [
  "CraftRecipes",
  "CraftOrders",
  "Enhance",
  "Template",
  "KeepReforge",
  "Extraction",
];

// Server aliases name the recipe list "Craft"; everything else matches a tab.
const normaliseTab = (tab: unknown): CraftTab | null => {
  if (tab === "Craft") return "CraftRecipes";
  return CRAFT_TABS.includes(tab as CraftTab) ? (tab as CraftTab) : null;
};

const readSelectedTab = (): CraftTab => {
  const rawTab = localStorage.getItem("Tab");
  if (!rawTab) {
    return "CraftRecipes";
  }

  try {
    return normaliseTab(JSON.parse(rawTab)?.tab) ?? "CraftRecipes";
  } catch (error) {
    console.warn("[Craft Cont] Failed to parse Tab localStorage", error);
  }

  return "CraftRecipes";
};

// localStorage is shared by every same-origin BTUI webview, so opening any other
// window fires a storage event here too. Without this guard the craft window
// re-reads — and resets — its tab whenever an unrelated key changes.
const isUnrelatedStorageEvent = (
  event: Event | undefined,
  key: string,
): boolean =>
  event instanceof StorageEvent && event.key !== null && event.key !== key;

const readWindowExtraData = (): CraftWindowExtraData | null => {
  const parsed = readSharedWindowExtraData<CraftWindowExtraData>();
  return parsed && typeof parsed === "object" ? parsed : null;
};

function CraftContainer() {
  const [selectedTab, setSelectedTab] = useState<CraftTab>(readSelectedTab);
  useIncomingEnhancementRequests(() => setSelectedTab("Enhance"));
  const [windowExtraData, setWindowExtraData] =
    useState<CraftWindowExtraData | null>(readWindowExtraData);
  const [loadedTabs, setLoadedTabs] = useState<Record<CraftPane, boolean>>(
    () => ({
      Craft: true,
      Enhance: readSelectedTab() === "Enhance",
      Template: readSelectedTab() === "Template",
      KeepReforge: readSelectedTab() === "KeepReforge",
      Extraction: readSelectedTab() === "Extraction",
    }),
  );
  const [templateViewRequest, setTemplateViewRequest] =
    useState<TemplateBuilderViewRequest | null>(null);
  // The builder needs a taller, wider frame than the crafting panes, so the
  // window resizes with the tab: BTUIWindow re-runs its setSize effect whenever
  // these change.
  const SIZE =
    selectedTab === "Template"
      ? { Width: 1000, Height: 640 }
      : { Width: 840, Height: 572 };

  // The panes that own these lists are lazy and may never have mounted, so the
  // dots on their tabs come from the same poll the BTUI menu badges use.
  const { hasBidsToReview, hasOrdersToCraft } = useCraftOrderBadges(true);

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
  }, []);

  useEffect(() => {
    const syncWindowContext = (event?: Event) => {
      if (isUnrelatedStorageEvent(event, "Tab")) return;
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
      if (isUnrelatedStorageEvent(event, WINDOW_EXTRA_DATA_KEY)) return;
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

  // An in-game window is its own browser, so a request that names a tab (the
  // server's Enhance window is this window on its Enhance tab) carries it in the
  // payload rather than in the shared Tab key.
  useEffect(() => {
    const tab = normaliseTab(windowExtraData?.tab);
    if (!tab) return;
    setSelectedTab(tab);
  }, [windowExtraData]);

  // An in-game open can ask for a specific builder view (e.g. "my_orders").
  useEffect(() => {
    const templateView = windowExtraData?.templateView;
    if (!templateView) return;
    setTemplateViewRequest({ view: templateView, token: Date.now() });
    setSelectedTab("Template");
  }, [windowExtraData]);

  useEffect(() => {
    const mountedPane = paneForTab(selectedTab);
    setLoadedTabs((current) =>
      current[mountedPane]
        ? current
        : {
            ...current,
            [mountedPane]: true,
          },
    );
  }, [selectedTab]);

  // The window is never unmounted, so both the player info and the selected
  // tradeskill survive a character switch. Re-read the player and re-adopt the
  // new character's tradeskill instead of leaving the previous one selected.
  const shouldAdoptCraftSkillRef = useRef(false);
  useCharacterChange(() => {
    shouldAdoptCraftSkillRef.current = true;
    refetch();
  });

  useEffect(() => {
    if (!playerInfo) return;

    const craftSkill = craftSkills.find(
      (a) => a.name === playerInfo.craftSkill,
    );
    if (!craftSkill) return;

    const isUnset =
      !chosenCraftSkill || chosenCraftSkill === eCraftingSkill.BasicCrafting;
    if (!isUnset && !shouldAdoptCraftSkillRef.current) return;

    console.log("[Craft Cont] chosenCraftSkill updating", craftSkill);
    shouldAdoptCraftSkillRef.current = false;
    setChosenCraftSkill(craftSkill.value);
  }, [playerInfo]);

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type == MessageType.ClientState) {
      //close the window when client state changes
      //getCurrentWebviewWindow().destroy();
    } else if (message.Type == MessageType.PlayerInfo) {
      console.info("[Craft Cont] received player info update", {
        hasPlayerInfo: Boolean(playerInfo),
      });
      console.log(
        "[Craft Cont] playerInfo updating via handlebt",
        message.Data,
      );
      setPlayerInfo(message.Data);
    } else if (message.Type == MessageType.PlayerMoneyWeight) {
      // Money/weight arrive on a separate message; merge them into the existing
      // player info so the affordability check for buying ingredients stays live.
      const data = message.Data;
      const [money, weight, maxCarryingCapacity] = Array.isArray(data)
        ? data
        : [data.money, data.inventoryWeight, data.maxCarryingCapacity];
      setPlayerInfo((previous) =>
        previous
          ? {
              ...previous,
              playerMoney: money,
              inventoryWeight: weight,
              inventoryWeightMax: maxCarryingCapacity,
            }
          : previous,
      );
    }
  };
  useListen("btwebsocketmessage", handlebtwebsocketmessage);
  const onWebsocketMessage = (_message: any) => {};

  const { showPicker, setIconVersion } = useIconVersion();
  const activePane = paneForTab(selectedTab);
  const showOrdersPanel = selectedTab === "CraftOrders";
  const setShowOrdersPanel = useCallback((show: boolean) => {
    setSelectedTab(show ? "CraftOrders" : "CraftRecipes");
  }, []);
  // The order board hands off to the builder; it is a tab now rather than a
  // second window, and the tab stays mounted, so the view request is tokenised.
  const openTemplateBuilder = useCallback((view?: string) => {
    setTemplateViewRequest(view ? { view, token: Date.now() } : null);
    setSelectedTab("Template");
  }, []);

  const preloadCraftPane = useCallback((tab: string) => {
    switch (paneForTab(tab as CraftTab)) {
      case "Craft":
        void import(".");
        break;
      case "Enhance":
        void import("../enhance");
        break;
      case "Template":
        void import("../templatebuilder");
        break;
      case "KeepReforge":
        void import("../keepreforge/KeepReforgePanel");
        break;
      case "Extraction":
        void import("../extraction/ExtractionPanel");
        break;
    }
  }, []);
  const selectedCraftSkillValue = playerInfo
    ? getCraftSkill(playerInfo, chosenCraftSkill)
    : 0;

  const renderLoadingState = () => (
    <BTText
      as="div"
      bold
      size="text-lg"
      className="flex h-full items-center justify-center text-[#f4e5b1]"
    >
      Loading {selectedTab.toLowerCase()}...
    </BTText>
  );

  return (
    <BTWindowShell
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.Craft}
      onWebsocketMessage={onWebsocketMessage}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full text-white"
        style={{ "--nine-slice-border": "9px" } as CSSProperties}
      >
        <div className="relative h-full w-full overflow-hidden">
          {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
          <div className="absolute inset-x-0 top-0 z-[2] px-[0px]   pr-[2px] text-left">
            <div className="flex items-center gap-[28px]">
              {/*<div className="flex min-w-0 items-center gap-[14px] pr-[6px]">
                <BTText
                  as="div"
                    tone="gold"
                    bold={true}
                    size="text-2xl"
                  className="   "
                >
                  Craft
                </BTText>
              </div>*/}
            </div>
            <div className="pointer-events-none absolute inset-x-0 top-[8px] flex justify-center">
              <BTText as="div" bold tone="gold" size="text-xl">
                {CRAFT_TAB_TITLES[selectedTab]}
              </BTText>
            </div>
            <div className="flex justify-between items-start ">
              <BTTabsN
                bare
                className="craft-top-tabs mt-[40px] ml-[20px] block w-fit px-0 ysabeauBold "
                value={selectedTab}
                onTabIntent={preloadCraftPane}
                onValueChange={(tab) => setSelectedTab(tab as CraftTab)}
                tabs={[
                  { value: "CraftRecipes", label: "Craft Recipes" },
                  {
                    value: "CraftOrders",
                    label: "Craft Orders",
                    badgeActive: hasOrdersToCraft,
                    title: hasOrdersToCraft
                      ? "Craft Orders — orders waiting to be crafted"
                      : undefined,
                  },
                  {
                    value: "Enhance",
                    label: "Enhance",
                    className: "craft-top-tab-narrow",
                  },
                  {
                    value: "Template",
                    label: "Templates",
                    badgeReview: hasBidsToReview,
                    title: hasBidsToReview
                      ? "Templates — bids waiting for review"
                      : undefined,
                  },
                  {
                    value: "KeepReforge",
                    label: "Reforge",
                    className: "craft-top-tab-narrow",
                  },
                  {
                    value: "Extraction",
                    label: "Extraction",
                    className: "craft-top-tab-narrow",
                  },
                ]}
              />
              <div className="flex min-w-0 justify-center items-center mr-[70px] mt-[3px]  ">
                <Menu as="div" className="relative">
                  <MenuButton
                    as={BTMenuButton}
                    surface="ghost"
                    className="h-[38px] min-w-[152px] shrink-0 justify-between bt-border bg-black/45 px-[9px] text-[15px] text-[#efe2c1] hover:border-neutral-600/85 hover:bg-black/60"
                  >
                    <BTText bold size="text-base" tone="gold">
                      {getCraftSkillName(chosenCraftSkill)}
                    </BTText>
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={1.5}
                      stroke="currentColor"
                      className="size-3"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="m19.5 8.25-7.5 7.5-7.5-7.5"
                      />
                    </svg>
                  </MenuButton>
                  <MenuItems
                    as={BTMenuItems}
                    surface="flat"
                    className="absolute left-0 z-[1000] mt-2 w-[180px] p-1"
                  >
                    {craftSkills.map((skill, key) => (
                      <MenuItem key={`header-${key}-${skill.value}`}>
                        {({}) => (
                          <BTMenuItemButton
                            onClick={() => setChosenCraftSkill(skill.value)}
                          >
                            {skill.name}
                          </BTMenuItemButton>
                        )}
                      </MenuItem>
                    ))}
                  </MenuItems>
                </Menu>
                <BTProgressBar
                  percent={(selectedCraftSkillValue / 1100) * 100}
                  surface="embedded"
                  className="h-[28px] w-[136px] shrink-0 whitespace-nowrap bt-border text-center shadow-[inset_0_0_0_1px_rgba(0,0,0,0.65)]"
                  label={
                    <BTText size="text-base">
                      {selectedCraftSkillValue} / 1100
                    </BTText>
                  }
                />
              </div>
            </div>
            {/*<div className="mt-[12px] h-px w-full bg-[linear-gradient(90deg,transparent,rgba(170,134,81,0.85)_8%,rgba(96,71,38,0.95)_50%,rgba(170,134,81,0.85)_92%,transparent)]" />*/}
          </div>

          <div className="absolute inset-x-0 bottom-0 top-[62px] overflow-hidden">
            <Suspense fallback={renderLoadingState()}>
              {loadedTabs.Craft ? (
                <div
                  className={`h-full w-full ${activePane === "Craft" ? "" : "hidden"}`}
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
                    openTemplateBuilder={openTemplateBuilder}
                    windowExtraData={windowExtraData}
                  />
                </div>
              ) : null}
              {loadedTabs.Enhance ? (
                <div
                  className={`h-full w-full ${activePane === "Enhance" ? "" : "hidden"}`}
                >
                  <Enhance
                    active={activePane === "Enhance"}
                    playerInfo={playerInfo}
                    updatePlayerInfo={refetch}
                    chosenCraftSkill={chosenCraftSkill}
                    setChosenCraftSkill={setChosenCraftSkill}
                    inventoryItems={inventoryItems}
                    refetchInventory={refetchInventory}
                  />
                </div>
              ) : null}
              {loadedTabs.Template ? (
                <div
                  className={`h-full w-full ${activePane === "Template" ? "" : "hidden"}`}
                >
                  <TemplateBuilder viewRequest={templateViewRequest} />
                </div>
              ) : null}
              {loadedTabs.KeepReforge ? (
                <div
                  className={`h-full w-full ${activePane === "KeepReforge" ? "" : "hidden"}`}
                >
                  <KeepReforge />
                </div>
              ) : null}
              {loadedTabs.Extraction ? (
                <div
                  className={`h-full w-full ${activePane === "Extraction" ? "" : "hidden"}`}
                >
                  <Extraction active={activePane === "Extraction"} />
                </div>
              ) : null}
            </Suspense>
          </div>
        </div>
      </div>
      <ToastContainer position="top-right" autoClose={3000} />
    </BTWindowShell>
  );
}
export default CraftContainer;
