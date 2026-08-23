import { getCurrentWebview } from "../runtime/webview";
import { invoke } from "../runtime";
import { isTauri } from "../http/http";

const TEXT_SCALE_LOCK_STYLE_ID = "bt-text-scale-lock";

let textScalingLocked = false;

function ensureTextScaleLockStyle() {
  if (document.getElementById(TEXT_SCALE_LOCK_STYLE_ID)) {
    return;
  }

  const style = document.createElement("style");
  style.id = TEXT_SCALE_LOCK_STYLE_ID;
  style.textContent = `
    html, body {
      text-size-adjust: none !important;
      -webkit-text-size-adjust: none !important;
    }
  `;
  document.head?.appendChild(style);
}

async function getWindowsTextScaleFactor() {
  if (!isTauri) {
    return 1;
  }

  try {
    const factor = await invoke<number>("get_windows_text_scale_factor");
    return Number.isFinite(factor) && factor >= 1 ? factor : 1;
  } catch (error) {
    console.warn("[TextScaleLock] Failed to read Windows text scale", error);
    return 1;
  }
}

async function ensureWebviewZoomLock() {
  if (!isTauri) {
    return;
  }

  try {
    const textScaleFactor = await getWindowsTextScaleFactor();
    await getCurrentWebview().setZoom(1 / textScaleFactor);
  } catch (error) {
    console.warn("[TextScaleLock] Failed to lock webview zoom", error);
  }
}

function applyTextScalingLock() {
  ensureTextScaleLockStyle();
  document.documentElement.style.setProperty("text-size-adjust", "none");
  document.documentElement.style.setProperty(
    "-webkit-text-size-adjust",
    "none",
  );
  document.body?.style.setProperty("text-size-adjust", "none");
  document.body?.style.setProperty("-webkit-text-size-adjust", "none");
}

export function lockLauncherTextScaling() {
  if (textScalingLocked) {
    return;
  }

  textScalingLocked = true;

  const reapply = () => {
    applyTextScalingLock();
    void ensureWebviewZoomLock();
  };

  // Apply the CSS lock immediately. React mounts directly after this call in
  // main.tsx, and waiting for DOMContentLoaded lets the first layout observe
  // the host's Windows text scale. Keep the DOMContentLoaded pass as a
  // fallback for documents whose <head> is not available yet.
  reapply();
  if (document.readyState === "loading")
    document.addEventListener("DOMContentLoaded", reapply, { once: true });

  window.addEventListener("focus", reapply);
  window.addEventListener("pageshow", reapply);
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) {
      reapply();
    }
  });
}
