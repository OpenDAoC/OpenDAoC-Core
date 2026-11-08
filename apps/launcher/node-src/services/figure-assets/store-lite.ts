// The part of the browser client's zone store (daoc-blackthorn/play src/server/zone-viewer/store.ts) that the
// figure store uses: the client folder, its file resolver and a cached MPK reader. The launcher reads the game
// install it launches, read-only.
import { createClientFiles, type ClientFiles } from "./client-files.ts";
import { openMpk, type MpkArchive } from "./mpk.ts";

export function httpError(status: number, message: string) {
  return Object.assign(new Error(message), { status });
}

export type ZoneStore = {
  root: string;
  files: ClientFiles;
  mpkAt: (path: string) => Promise<MpkArchive>;
};

export function createLiteStore(gameDir: string): ZoneStore {
  const files = createClientFiles(gameDir);
  const cache = new Map<string, Promise<MpkArchive>>();
  return {
    root: files.root,
    files,
    mpkAt(path: string) {
      let archive = cache.get(path);
      if (!archive) {
        archive = openMpk(path).catch((error) => {
          cache.delete(path);
          throw error;
        });
        cache.set(path, archive);
      }
      return archive;
    },
  };
}
