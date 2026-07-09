import { useEffect, useState } from "react";
import type { IconVersion } from "../../util";

export const ICON_VERSION_KEY = "bt_icon_version";
export const ICON_VERSION_CHANGED_EVENT = "btui-icon-version-changed";

export const readStoredIconVersion = (): IconVersion =>
  localStorage.getItem(ICON_VERSION_KEY) === "new" ? "new" : "old";

const hasStoredIconVersion = () =>
  localStorage.getItem(ICON_VERSION_KEY) !== null;

export function setStoredIconVersion(version: IconVersion) {
  localStorage.setItem(ICON_VERSION_KEY, version);
  window.dispatchEvent(
    new CustomEvent(ICON_VERSION_CHANGED_EVENT, {
      detail: { iconVersion: version },
    }),
  );
}

export function useIconVersion() {
  const [iconVersion, setIconVersionState] = useState<IconVersion>(
    readStoredIconVersion,
  );
  const [showPicker, setShowPicker] = useState(!hasStoredIconVersion());

  const setIconVersion = (v: IconVersion) => {
    setStoredIconVersion(v);
    setIconVersionState(v);
    setShowPicker(false);
  };

  useEffect(() => {
    const syncIconVersion = (event?: Event) => {
      if (
        event instanceof StorageEvent &&
        event.key != null &&
        event.key !== ICON_VERSION_KEY
      ) {
        return;
      }

      setIconVersionState(readStoredIconVersion());
      setShowPicker(!hasStoredIconVersion());
    };

    window.addEventListener("storage", syncIconVersion);
    window.addEventListener(ICON_VERSION_CHANGED_EVENT, syncIconVersion);

    return () => {
      window.removeEventListener("storage", syncIconVersion);
      window.removeEventListener(ICON_VERSION_CHANGED_EVENT, syncIconVersion);
    };
  }, []);

  return { iconVersion, setIconVersion, showPicker };
}
