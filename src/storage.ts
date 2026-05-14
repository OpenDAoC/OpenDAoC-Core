import { BaseDirectory } from "@tauri-apps/plugin-fs";
import { isLinuxLauncher } from "./platform";

export function launcherConfigBaseDir(): BaseDirectory {
  return isLinuxLauncher() ? BaseDirectory.AppConfig : BaseDirectory.Resource;
}

export function launcherDataBaseDir(): BaseDirectory {
  return isLinuxLauncher()
    ? BaseDirectory.AppLocalData
    : BaseDirectory.Resource;
}
