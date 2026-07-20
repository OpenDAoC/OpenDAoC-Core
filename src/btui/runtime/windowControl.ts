import { invoke } from "@tauri-apps/api/core";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { isCefInGame, isTauri } from "../../http/http";

export async function hideCurrentBTUIWindow(): Promise<boolean> {
  if (isCefInGame) {
    try {
      return window.btuiHost?.setVisible(false) === true;
    } catch (_error) {
      return false;
    }
  }

  if (!isTauri) {
    return false;
  }

  try {
    const label = getCurrentWebviewWindow().label;
    await invoke("hide_btui_window", { label });
    return true;
  } catch (_error) {
    return false;
  }
}
