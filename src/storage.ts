import { BaseDirectory } from "./runtime/fs";
import { isLinuxLauncher } from "./platform";

export function launcherConfigBaseDir(): BaseDirectory {
  return BaseDirectory.AppConfig;
}

export function launcherDataBaseDir(): BaseDirectory {
  return isLinuxLauncher()
    ? BaseDirectory.AppLocalData
    : BaseDirectory.Resource;
}
