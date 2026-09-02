import { BaseDirectory } from "./runtime/fs";

export function launcherConfigBaseDir(): BaseDirectory {
  return BaseDirectory.AppConfig;
}
