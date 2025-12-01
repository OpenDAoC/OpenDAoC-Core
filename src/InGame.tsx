import "./App.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

getCurrentWebviewWindow().onFocusChanged((focused) => {
  console.log("[InGame] onFocusChanged", focused);
});

function InGame() {
  return (
    <div
      className="container"
      style={{
        width: "500px",
        height: "500px",
        background: "argba(255,0,0,0.4)",
      }}
    >
      <div data-tauri-drag-region className="titlebar">
        <div className="titlebar-button" id="titlebar-minimize">
          <img
            src="https://api.iconify.design/mdi:window-minimize.svg"
            alt="minimize"
          />
        </div>
        <div className="titlebar-button" id="titlebar-maximize">
          <img
            src="https://api.iconify.design/mdi:window-maximize.svg"
            alt="maximize"
          />
        </div>
        <div className="titlebar-button" id="titlebar-close">
          <img src="https://api.iconify.design/mdi:close.svg" alt="close" />
        </div>
      </div>

      <h1>Welcome to settings!ee</h1>

      <div data-tauri-drag-region className="titlebar2">
        <div className="titlebar-button" id="titlebar-minimize">
          <img
            src="https://api.iconify.design/mdi:window-minimize.svg"
            alt="minimize"
          />
        </div>
        <div className="titlebar-button" id="titlebar-maximize">
          <img
            src="https://api.iconify.design/mdi:window-maximize.svg"
            alt="maximize"
          />
        </div>
        <div className="titlebar-button" id="titlebar-close">
          <img src="https://api.iconify.design/mdi:close.svg" alt="close" />
        </div>
      </div>
    </div>
  );
}

export default InGame;
