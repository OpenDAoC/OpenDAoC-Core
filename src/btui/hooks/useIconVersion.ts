import { useState } from "react";
import type { IconVersion } from "../../util";

export const ICON_VERSION_KEY = "bt_icon_version";

export function useIconVersion() {
  const rawStored = localStorage.getItem(ICON_VERSION_KEY);

  const [iconVersion, setIconVersionState] = useState<IconVersion>(
    rawStored === "new" ? "new" : "old",
  );
  const [showPicker, setShowPicker] = useState(rawStored === null);

  const setIconVersion = (v: IconVersion) => {
    localStorage.setItem(ICON_VERSION_KEY, v);
    setIconVersionState(v);
    setShowPicker(false);
  };

  return { iconVersion, setIconVersion, showPicker };
}
