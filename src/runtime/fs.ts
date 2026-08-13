import { invoke } from "./index";

export enum BaseDirectory {
  Audio = 1,
  Cache,
  Config,
  Data,
  LocalData,
  Document,
  Download,
  Picture,
  Public,
  Video,
  Resource,
  Temp,
  AppConfig,
  AppData,
  AppLocalData,
  AppCache,
  Log,
  Desktop,
  Executable,
  Font,
  Home,
  Runtime,
  Template,
}

export interface FsOptions {
  baseDir?: BaseDirectory;
  recursive?: boolean;
}

export async function readTextFile(
  path: string,
  options?: FsOptions,
): Promise<string> {
  return invoke<string>("runtime_fs_read_text", { path, options });
}

export async function writeTextFile(
  path: string,
  contents: string,
  options?: FsOptions,
): Promise<void> {
  await invoke("runtime_fs_write_text", { path, contents, options });
}

export async function exists(
  path: string,
  options?: FsOptions,
): Promise<boolean> {
  return invoke<boolean>("runtime_fs_exists", { path, options });
}

export async function mkdir(path: string, options?: FsOptions): Promise<void> {
  await invoke("runtime_fs_mkdir", { path, options });
}
