import "./../shared.css";
import { useEffect, useMemo, useState } from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import { FaCog } from "react-icons/fa";
import {
  BTEmptyState,
  BTHeaderBar,
  BTHeaderTitle,
  BTIconButton,
  BTPanel,
  BTTooltip,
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
import { hideCurrentBTUIWindow } from "../runtime/windowControl";

const SIZE = {
  Width: 320,
  Height: 300,
};

const scrollAreaClassName =
  "[scrollbar-color:#4b4b4b_rgba(0,0,0,0.45)] [scrollbar-width:thin] [&::-webkit-scrollbar]:w-2 [&::-webkit-scrollbar-thumb]:border [&::-webkit-scrollbar-thumb]:border-[#191b1b] [&::-webkit-scrollbar-thumb]:bg-neutral-600 [&::-webkit-scrollbar-track]:bg-black/45";

function closeMiniMenu() {
  void hideCurrentBTUIWindow();
}

function openMenuItem(item: MiniMenuItemDefinition, hideAfterOpen: boolean) {
  if (item.windowName) {
    void openWindow({ WindowName: item.windowName });
  } else if (item.command) {
    void signalRService.sendChatMessage({
      channel: "Say",
      message: item.command,
    });
  }

  if (hideAfterOpen) {
    closeMiniMenu();
  }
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

  const toggleHideWhenOpeningAnother = (checked: boolean) => {
    updateSettings((current) => ({
      ...current,
      hideWhenOpeningAnother: checked,
    }));
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName=""
      type={WindowType.MiniMenu}
      showCornerIcons
    >
      <div
        className="nine-slice-frame relative flex select-none flex-col gap-[8px] text-white ysabeau"
        style={{ width: SIZE.Width, height: SIZE.Height }}
      >
        <BTHeaderBar
          surface="transparent"
          className="h-[27px] border-b border-[#4a4540]/70 px-0 pl-1"
        >
          <BTHeaderTitle className="text-[14px]">Mini Menu</BTHeaderTitle>
          {/* Settings sits on the right, opposite the title, flush with the
              window edge. It overlaps the window's invisible top-right close
              button (rendered by BTUIWindow at z-10), so it is raised to z-20 to
              stay clickable. */}
          <div className="relative z-20 -mr-[10px] flex h-full items-center">
            <BTIconButton
              type="button"
              selected={showSettings}
              onClick={() => setShowSettings((current) => !current)}
              aria-label="Settings"
              title="Mini menu settings"
              aria-expanded={showSettings}
              className="h-[27px] w-[28px] bg-transparent"
            >
              <FaCog className="h-[14px] w-[14px]" aria-hidden="true" />
            </BTIconButton>
          </div>
        </BTHeaderBar>

        <BTPanel
          variant="embedded"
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
                    <BTTooltip key={item.id} tooltip={item.label}>
                      <button
                        type="button"
                        className={`group relative grid h-[35px] w-full min-w-0 place-items-center overflow-hidden border border-neutral-700/90 bg-black/80 px-2 text-neutral-100 transition-colors before:pointer-events-none before:absolute before:bottom-0 before:left-0 before:top-0 before:w-0 before:bg-[#e2bf81]/70 before:transition-[width] before:content-[''] hover:border-neutral-500 hover:bg-neutral-900 hover:text-white hover:before:w-[3px] active:translate-y-px ${
                          isCenteredLastItem
                            ? "col-span-2 mx-auto w-[calc(50%_-_4px)]"
                            : ""
                        }`}
                        onClick={() =>
                          openMenuItem(item, settings.hideWhenOpeningAnother)
                        }
                      >
                        <span className="relative z-[1] max-w-full truncate text-center text-[16px] leading-none">
                          {item.label}
                        </span>
                      </button>
                    </BTTooltip>
                  );
                })}
              </div>
            ) : (
              <BTEmptyState className="h-full min-h-[74px] text-neutral-400">
                No buttons selected
              </BTEmptyState>
            )}
          </div>
        </BTPanel>

        {showSettings && (
          <div
            className={`absolute inset-x-0 top-[35px] z-20 max-h-[calc(100%_-_35px)] overflow-y-auto border border-[#4a4540]/80 bg-[#050505] p-3 shadow-[0_12px_24px_rgba(0,0,0,0.72)] ${scrollAreaClassName}`}
            role="dialog"
            aria-label="Mini menu settings"
          >
            <div className="ysabeauBold mb-2 border-b border-neutral-700 pb-[5px] text-left text-sm leading-none text-btgold">
              Settings
            </div>
            <div className="grid grid-cols-2 gap-x-4">
              <div>
                <div className="mb-2 text-left text-[11px] uppercase leading-none text-neutral-400">
                  Show
                </div>
                <div className="grid grid-cols-1 gap-y-2">
                  {MINI_MENU_ITEMS.map((item) => (
                    <DAoCCheckbox
                      key={item.id}
                      checked={settings.visibleItemIds.includes(item.id)}
                      onToggled={(checked) =>
                        toggleVisibleItem(item.id, checked)
                      }
                      className="!h-[18px] !w-[18px] flex-none"
                      containerClassName="min-w-0 text-left text-xs leading-4 text-neutral-200 hover:text-white"
                    >
                      <span className="truncate">{item.label}</span>
                    </DAoCCheckbox>
                  ))}
                </div>
              </div>
              <div>
                <div className="mb-2 text-left text-[11px] uppercase leading-none text-neutral-400">
                  Behavior
                </div>
                <div className="grid grid-cols-1 gap-y-2">
                  <DAoCCheckbox
                    checked={settings.hideWhenOpeningAnother}
                    onToggled={toggleHideWhenOpeningAnother}
                    className="!h-[18px] !w-[18px] flex-none"
                    containerClassName="min-w-0 text-left text-xs leading-4 text-neutral-200 hover:text-white"
                  >
                    <span>Hide window when opening another</span>
                  </DAoCCheckbox>
                </div>
              </div>
            </div>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

export default MiniMenu;
