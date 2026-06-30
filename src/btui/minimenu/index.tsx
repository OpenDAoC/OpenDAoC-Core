import "./../shared.css";
import "./../components/tooltip.css";
import "./minimenu.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import Tooltip from "rc-tooltip";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";

const SIZE = {
  Width: 360,
  Height: 370,
};

const MENU_ITEMS = [
  { label: "Craft", windowName: "Craft" },
  { label: "Map", windowName: "Map" },
  { label: "Inventory", windowName: "Inventory" },
  { label: "Chat", windowName: "Chat" },
  { label: "Commands", windowName: "CommandCenter", tooltip: "Command Center" },
  { label: "Grp", windowName: "Group", tooltip: "/grp" },
  { label: "Guild", windowName: "Guild" },
  { label: "Items", windowName: "Items", tooltip: "Item Database" },
  { label: "Sequences", windowName: "Sequences" },
];

function closeMiniMenu() {
  void getCurrentWebviewWindow().hide();
}

function openMenuItem(windowName: string) {
  void openWindow({ WindowName: windowName });
  closeMiniMenu();
}

function MiniMenu() {
  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.MiniMenu}
    >
      <div className="btm-panel-shell">
        <section className="btm-panel" aria-label="Blackthorn menu">
          <button
            type="button"
            className="btm-panel-close"
            onClick={closeMiniMenu}
            aria-label="Close menu"
          >
            <span aria-hidden="true">x</span>
          </button>

          <div className="btm-panel-body">
            <div className="btm-panel-grid">
              {MENU_ITEMS.map((item, index) => (
                <Tooltip
                  key={item.windowName}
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
                    className="btm-panel-button daocbutton-normalah"
                    style={{ animationDelay: `${180 + index * 55}ms` }}
                    onClick={() => openMenuItem(item.windowName)}
                  >
                    <span>{item.label}</span>
                  </button>
                </Tooltip>
              ))}
            </div>
          </div>
        </section>
      </div>
    </BTUIWindow>
  );
}

export default MiniMenu;
