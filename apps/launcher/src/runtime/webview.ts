import { invoke } from "./index";

export function getCurrentWebview() {
  return {
    setZoom: (scaleFactor: number) =>
      invoke<void>("runtime_webview_set_zoom", { scaleFactor }),
    setFocus: () => invoke<void>("runtime_webview_set_focus"),
  };
}
