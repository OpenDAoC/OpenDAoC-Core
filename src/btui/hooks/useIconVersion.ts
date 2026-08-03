import { useEffect, useState } from "react";
import type { IconVersion } from "../../util";
import type { Config } from "../../models/config";
import { invoke } from "../../runtime";

export const ICON_VERSION_KEY = "bt_icon_version";
export const ICON_VERSION_CHANGED_EVENT = "btui-icon-version-changed";

export const readStoredIconVersion = (): IconVersion =>
  localStorage.getItem(ICON_VERSION_KEY) === "new" ? "new" : "old";

const hasStoredIconVersion = () =>
  localStorage.getItem(ICON_VERSION_KEY) !== null;

async function readConfiguredIconVersion(): Promise<IconVersion | null> {
  try {
    const config = await invoke<Config>("get_config");
    const version = config.uiOptions?.iconVersion;
    return version === "old" || version === "new" ? version : null;
  } catch (error) {
    console.warn("[BTUI] Failed to read icon style from config.json", error);
    return null;
  }
}

async function persistConfiguredIconVersion(version: IconVersion) {
  await invoke("set_icon_version", { version });
}

export function setStoredIconVersion(version: IconVersion) {
  localStorage.setItem(ICON_VERSION_KEY, version);
  window.dispatchEvent(
    new CustomEvent(ICON_VERSION_CHANGED_EVENT, {
      detail: { iconVersion: version },
    }),
  );
  return persistConfiguredIconVersion(version).catch((error) => {
    console.warn("[BTUI] Failed to save icon style to config.json", error);
  });
}

export function useIconVersion() {
  const [iconVersion, setIconVersionState] = useState<IconVersion>(
    readStoredIconVersion,
  );
  const [showPicker, setShowPicker] = useState(false);

  const setIconVersion = (v: IconVersion) => {
    void setStoredIconVersion(v);
    setIconVersionState(v);
    setShowPicker(false);
  };

  useEffect(() => {
    let cancelled = false;

    void readConfiguredIconVersion().then((configuredVersion) => {
      if (cancelled) return;
      if (configuredVersion) {
        localStorage.setItem(ICON_VERSION_KEY, configuredVersion);
        setIconVersionState(configuredVersion);
        setShowPicker(false);
        return;
      }

      // Migrate the legacy origin-scoped preference when one is available.
      if (hasStoredIconVersion()) {
        const legacyVersion = readStoredIconVersion();
        setIconVersionState(legacyVersion);
        void persistConfiguredIconVersion(legacyVersion).catch((error) => {
          console.warn(
            "[BTUI] Failed to migrate icon style to config.json",
            error,
          );
        });
        setShowPicker(false);
      } else {
        setShowPicker(true);
      }
    });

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
      cancelled = true;
      window.removeEventListener("storage", syncIconVersion);
      window.removeEventListener(ICON_VERSION_CHANGED_EVENT, syncIconVersion);
    };
  }, []);

  return { iconVersion, setIconVersion, showPicker };
}
