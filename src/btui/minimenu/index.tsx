import "./../shared.css";
import "./../components/tooltip.css";
import { useEffect, useMemo, useState } from "react";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { WindowType } from "../../util";
import Tooltip from "rc-tooltip";
import { FaCog, FaTimes } from "react-icons/fa";
import {
  BTEmptyState,
  BTHeaderBar,
  BTHeaderTitle,
  BTIconButton,
  BTPanel,
  BTWindowShell,
} from "../design-system";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  getVisibleMiniMenuItems,
  MINI_MENU_ITEMS,
  MINI_MENU_SETTINGS_EVENT,
  normalizeMiniMenuSettings,
  readMiniMenuSettings,
  writeMiniMenuSettings,
  type MiniMenuItemDefinition,
  type MiniMenuItemId,
  type MiniMenuSettings,
} from "./settings";
import { signalRService } from "../../services/signalRService";

const SIZE = {
  Width: 320,
  Height: 320,
};

const scrollAreaClassName =
  "[scrollbar-color:#4b4b4b_rgba(0,0,0,0.45)] [scrollbar-width:thin] [&::-webkit-scrollbar]:w-2 [&::-webkit-scrollbar-thumb]:border [&::-webkit-scrollbar-thumb]:border-[#191b1b] [&::-webkit-scrollbar-thumb]:bg-neutral-600 [&::-webkit-scrollbar-track]:bg-black/45";

function closeMiniMenu() {
  void getCurrentWebviewWindow().hide();
}

function openMenuItem(item: MiniMenuItemDefinition) {
  if (item.windowName) {
    void openWindow({ WindowName: item.windowName });
  } else if (item.command) {
    void signalRService.sendChatMessage({
      channel: "Say",
      message: item.command,
    });
  }

  closeMiniMenu();
}

function MiniMenu() {
  const [settings, setSettings] =
    useState<MiniMenuSettings>(readMiniMenuSettings);
  const [showSettings, setShowSettings] = useState(false);
  const visibleItems = useMemo(
    () => getVisibleMiniMenuItems(settings),
    [settings],
  );
  const hasOddVisibleItemCount = visibleItems.length % 2 === 1;

  useEffect(() => {
    const syncSettings = (event: Event) => {
      if (event instanceof CustomEvent && event.detail) {
        setSettings(normalizeMiniMenuSettings(event.detail));
        return;
      }

      setSettings(readMiniMenuSettings());
    };

    window.addEventListener(MINI_MENU_SETTINGS_EVENT, syncSettings);
    window.addEventListener("storage", syncSettings);

    return () => {
      window.removeEventListener(MINI_MENU_SETTINGS_EVENT, syncSettings);
      window.removeEventListener("storage", syncSettings);
    };
  }, []);

  const updateSettings = (
    updater: (current: MiniMenuSettings) => MiniMenuSettings,
  ) => {
    setSettings((current) => writeMiniMenuSettings(updater(current)));
  };

  const toggleVisibleItem = (id: MiniMenuItemId, checked: boolean) => {
    updateSettings((current) => {
      const visibleItemIds = checked
        ? [...current.visibleItemIds, id]
        : current.visibleItemIds.filter((itemId) => itemId !== id);

      return {
        ...current,
        visibleItemIds,
      };
    });
  };

  return (
    <BTWindowShell
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName="w-[320px] h-[320px]"
      contentClassName="p-[14px]"
      showDefaultCloseButton={false}
      type={WindowType.MiniMenu}
    >
      <div className="relative flex h-full min-h-0 w-full select-none flex-col gap-[10px] text-white">
        <BTHeaderBar
          surface="solid"
          className="h-[30px] border border-neutral-700/90 px-0 pl-2"
        >
          <BTHeaderTitle className="text-[15px]">Mini Menu</BTHeaderTitle>
          <div className="flex h-full items-center">
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="bottom"
              trigger={["hover"]}
              overlay={<div className="launcher-wow-tooltip">Settings</div>}
            >
              <BTIconButton
                type="button"
                selected={showSettings}
                onClick={() => setShowSettings((current) => !current)}
                aria-label="Settings"
                aria-expanded={showSettings}
              >
                <FaCog className="h-[14px] w-[14px]" aria-hidden="true" />
              </BTIconButton>
            </Tooltip>
            <BTIconButton
              type="button"
              onClick={closeMiniMenu}
              aria-label="Close menu"
              title="Close"
            >
              <FaTimes className="h-[14px] w-[14px]" aria-hidden="true" />
            </BTIconButton>
          </div>
        </BTHeaderBar>

        <BTPanel
          variant="framed"
          className="flex min-h-0 flex-1 overflow-hidden p-2"
          aria-label="Blackthorn menu"
        >
          <div
            className={`h-full min-h-0 w-full overflow-y-auto pr-0.5 ${scrollAreaClassName}`}
          >
            {visibleItems.length > 0 ? (
              <div className="grid grid-cols-2 gap-2">
                {visibleItems.map((item, index) => {
                  const isCenteredLastItem =
                    hasOddVisibleItemCount && index === visibleItems.length - 1;

                  return (
                    <Tooltip
                      key={item.id}
                      overlayClassName="pop-in pointer-events-none"
                      destroyTooltipOnHide={true}
                      placement="top"
                      trigger={["hover"]}
                      overlay={
                        <div className="launcher-wow-tooltip">
                          {item.tooltip ?? item.label}
                        </div>
                      }
                    >
                      <button
                        type="button"
                        className={`group relative grid h-[44px] w-full min-w-0 place-items-center overflow-hidden border border-neutral-700/90 bg-black/80 px-2 text-neutral-100 transition-colors before:pointer-events-none before:absolute before:bottom-0 before:left-0 before:top-0 before:w-0 before:bg-[#e2bf81]/70 before:transition-[width] before:content-[''] hover:border-neutral-500 hover:bg-neutral-900 hover:text-white hover:before:w-[3px] active:translate-y-px ${
                          isCenteredLastItem
                            ? "col-span-2 mx-auto w-[calc(50%_-_4px)]"
                            : ""
                        }`}
                        onClick={() => openMenuItem(item)}
                      >
                        <span className="relative z-[1] max-w-full truncate text-center text-[16px] leading-none">
                          {item.label}
                        </span>
                      </button>
                    </Tooltip>
                  );
                })}
              </div>
            ) : (
              <BTEmptyState className="h-full min-h-[74px] text-sm text-neutral-400">
                No buttons selected
              </BTEmptyState>
            )}
          </div>
        </BTPanel>

        {showSettings && (
          <BTPanel
            variant="framed"
            className={`absolute inset-x-0 top-[40px] z-20 max-h-[calc(100%_-_42px)] overflow-y-auto border-neutral-600 bg-neutral-900 p-3 shadow-[0_12px_24px_rgba(0,0,0,0.72),0_0_0_1px_rgba(0,0,0,0.78)] ${scrollAreaClassName}`}
            role="dialog"
            aria-label="Mini menu settings"
          >
            <div className="ysabeauBold mb-2 border-b border-neutral-700 pb-[5px] text-left text-sm leading-none text-btgold">
              Settings
            </div>
            <div className="border-b border-neutral-800 pb-[10px]">
              <DAoCCheckbox
                checked={settings.autoOpenOnLogin}
                onToggled={(checked) => {
                  updateSettings((current) => ({
                    ...current,
                    autoOpenOnLogin: checked,
                  }));
                }}
                className="!h-[18px] !w-[18px] flex-none"
                containerClassName="min-w-0 text-left text-sm leading-4 text-neutral-200 hover:text-white"
              >
                <span className="ysabeauBold">Show B on login</span>
              </DAoCCheckbox>
            </div>

            <div className="pt-[10px]">
              <div className="mb-2 text-left text-[11px] uppercase leading-none text-neutral-400">
                Show
              </div>
              <div className="grid grid-cols-3 gap-x-[10px] gap-y-2">
                {MINI_MENU_ITEMS.map((item) => (
                  <DAoCCheckbox
                    key={item.id}
                    checked={settings.visibleItemIds.includes(item.id)}
                    onToggled={(checked) => toggleVisibleItem(item.id, checked)}
                    className="!h-[18px] !w-[18px] flex-none"
                    containerClassName="min-w-0 text-left text-xs leading-4 text-neutral-200 hover:text-white"
                  >
                    <span className="truncate">{item.label}</span>
                  </DAoCCheckbox>
                ))}
              </div>
            </div>
          </BTPanel>
        )}
      </div>
    </BTWindowShell>
  );
}

export default MiniMenu;
