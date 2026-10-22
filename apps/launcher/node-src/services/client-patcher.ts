import {
  copyFile,
  lstat,
  mkdir,
  readFile,
  readdir,
  rename,
  rm,
  rmdir,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import { downloadFile, extractZipSecurely } from "./files.ts";
import type { ProcessAdapter } from "./types.ts";

export const CLIENT_MANIFEST_PATH = "client.json";
export const DELETE_MANIFEST_PATH = "delete.json";
export const HASH_CACHE_PATH = ".bt_hash_cache.json";
export const LEGACY_SECONDARY_HASH_CACHE_PATH = ".bt_live_hash_cache.json";
export const MAPS_DIRECTORY = "ui/maps";

// Keep metadata checks responsive without allowing a full client hash pass to
// overwhelm slower disks or antivirus scanners.
const CLIENT_SCAN_CONCURRENCY = 16;
const CLIENT_HASH_CONCURRENCY = 4;

export interface ClientFileManifestEntry {
  path: string;
  hash: string;
  size: number;
  /** SHA-256 of the effective source bytes, used to match official live files. */
  sha256?: string;
  /** Local destination stays stable while runtime-owned files may download
   * from an immutable, versioned source path. */
  sourcePath?: string;
}
export interface DeleteManifest {
  files: string[];
  folders: string[];
}
export interface HashCacheEntry {
  size: number;
  mtimeMs: number;
  hash: string;
}
export type HashCache = Record<string, HashCacheEntry>;

export interface SecondaryHashCacheEntry {
  /**
   * A previously verified live-file digest. Size/mtime are only cache
   * invalidation hints; they are never the integrity check for a new file.
   */
  version: number;
  size: number;
  mtimeMs: number;
  uncompressedSize: number;
  compressedSize: number;
  timestamp?: number;
  sha256: string;
  signatureId: number;
  signature: string;
}
export type SecondaryHashCache = Record<string, SecondaryHashCacheEntry>;

export interface CombinedHashCache {
  primary: HashCache;
  secondary: SecondaryHashCache;
}

export type ClientPatchProgress =
  | { event: "stage"; stage: string }
  | { event: "scanning"; file: string; fileNumber: number; total: number }
  | { event: "download-plan"; files: number; totalBytes: number }
  | {
      event: "started";
      file: string;
      fileNumber: number;
      total: number;
      contentLength: number;
      stage?: string;
    }
  | {
      event: "progress";
      file: string;
      downloaded: number;
      contentLength: number;
    }
  | {
      event: "finished";
      file: string;
      fileNumber: number;
      total: number;
      contentLength: number;
      success: boolean;
    }
  | { event: "complete"; downloaded: number; cached: number; hashed: number };

export interface ClientFileSource {
  download(options: {
    entry: ClientFileManifestEntry;
    destination: string;
    signal?: AbortSignal;
    onProgress: (received: number) => void;
  }): Promise<void>;
}

function httpsUrl(baseUrl: string, relative: string): string {
  const base = new URL(baseUrl.endsWith("/") ? baseUrl : `${baseUrl}/`);
  if (base.protocol !== "https:")
    throw new Error("Client patch base URL must use HTTPS.");
  return new URL(
    safeManifestPath(relative).split("/").map(encodeURIComponent).join("/"),
    base,
  ).toString();
}

export class HttpsClientFileSource implements ClientFileSource {
  private readonly baseUrl: string;
  private readonly fetcher: typeof globalThis.fetch;

  constructor(
    baseUrl: string,
    fetcher: typeof globalThis.fetch = globalThis.fetch,
  ) {
    this.baseUrl = baseUrl;
    this.fetcher = fetcher;
  }

  download(options: {
    entry: ClientFileManifestEntry;
    destination: string;
    signal?: AbortSignal;
    onProgress: (received: number) => void;
  }): Promise<void> {
    return downloadFile({
      url: httpsUrl(
        this.baseUrl,
        options.entry.sourcePath ?? options.entry.path,
      ),
      destination: options.destination,
      fetch: this.fetcher,
      headers: { "Cache-Control": "no-cache" },
      signal: options.signal,
      onProgress: options.onProgress,
    });
  }
}

export async function fetchClientPatchManifests(options: {
  baseUrl: string;
  fetch?: typeof globalThis.fetch;
  signal?: AbortSignal;
}): Promise<{ client: ClientFileManifestEntry[]; delete: DeleteManifest }> {
  const fetcher = options.fetch ?? globalThis.fetch;
  const cacheBust = `${Date.now()}-${Math.random().toString(36).slice(2)}`;
  const fetchJson = async (
    relative: string,
    optional = false,
  ): Promise<unknown> => {
    const url = new URL(httpsUrl(options.baseUrl, relative));
    url.searchParams.set("btuiManifest", cacheBust);
    const response = await fetcher(url.toString(), {
      cache: "no-store",
      headers: { "Cache-Control": "no-cache" },
      signal: options.signal,
    });
    if (optional && response.status === 404) return {};
    if (!response.ok)
      throw new Error(`Failed to fetch ${relative}: HTTP ${response.status}.`);
    return response.json();
  };
  const [client, deletion] = await Promise.all([
    fetchJson(CLIENT_MANIFEST_PATH),
    fetchJson(DELETE_MANIFEST_PATH, true),
  ]);
  return {
    client: parseClientManifest(client),
    delete: parseDeleteManifest(deletion),
  };
}

export interface ClientPatchResult {
  downloaded: string[];
  unchanged: string[];
  deleted: string[];
  cacheHits: number;
  filesHashed: number;
}

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("Manifest must be a JSON object.");
  return value as Record<string, unknown>;
}

export function safeManifestPath(value: string): string {
  if (!value || value.includes("\0") || value.includes("\\"))
    throw new Error(`Manifest path '${value}' is invalid.`);
  if (path.posix.isAbsolute(value) || /^[A-Za-z]:/.test(value))
    throw new Error(`Manifest path '${value}' must be relative.`);
  const parts = value.split("/");
  if (parts.some((part) => !part || part === "." || part === ".."))
    throw new Error(
      `Manifest path '${value}' contains unsupported path components.`,
    );
  return parts.join("/");
}

/** True for ui/maps itself and every path below it. */
export function isMapPath(value: string): boolean {
  const normalized = safeManifestPath(value).toLowerCase();
  return (
    normalized === MAPS_DIRECTORY || normalized.startsWith(`${MAPS_DIRECTORY}/`)
  );
}

export function filterClientManifest(
  entries: ClientFileManifestEntry[],
  disableMapPatching = false,
): ClientFileManifestEntry[] {
  return disableMapPatching
    ? entries.filter((entry) => !isMapPath(entry.path))
    : entries;
}

export function filterDeleteManifest(
  manifest: DeleteManifest,
  disableMapPatching = false,
): DeleteManifest {
  if (!disableMapPatching) return manifest;
  return {
    files: manifest.files.filter((relative) => !isMapPath(relative)),
    folders: manifest.folders.filter((relative) => {
      const normalized = safeManifestPath(relative).toLowerCase();
      return !(
        normalized === MAPS_DIRECTORY ||
        normalized.startsWith(`${MAPS_DIRECTORY}/`) ||
        MAPS_DIRECTORY.startsWith(`${normalized}/`)
      );
    }),
  };
}

export function parseClientManifest(value: unknown): ClientFileManifestEntry[] {
  if (!Array.isArray(value))
    throw new Error("Client manifest must be a JSON array.");
  const seen = new Set<string>();
  return value.map((item, index) => {
    const entry = record(item);
    const downloadPath = entry.downloadPath;
    const downloadHash = entry.downloadHash;
    const downloadSize = entry.downloadSize;
    const manifestSha256 = entry.sha256;
    const downloadSha256 = entry.downloadSha256;
    const normalizedSourcePath = entry.sourcePath;
    if (
      typeof entry.path !== "string" ||
      typeof entry.hash !== "string" ||
      typeof entry.size !== "number" ||
      !Number.isSafeInteger(entry.size) ||
      entry.size < 0 ||
      !/^[a-f\d]{64}$/i.test(entry.hash)
    ) {
      throw new Error(`Client manifest entry ${index} is invalid.`);
    }
    if (
      (manifestSha256 !== undefined &&
        (typeof manifestSha256 !== "string" ||
          !/^[a-f\d]{64}$/i.test(manifestSha256))) ||
      (downloadSha256 !== undefined &&
        (typeof downloadSha256 !== "string" ||
          !/^[a-f\d]{64}$/i.test(downloadSha256)))
    ) {
      throw new Error(
        `Client manifest entry ${index} has invalid SHA-256 metadata.`,
      );
    }
    const safePath = safeManifestPath(entry.path);
    const hasVersionedSource =
      downloadPath !== undefined ||
      downloadHash !== undefined ||
      downloadSize !== undefined;
    if (
      hasVersionedSource &&
      (typeof downloadPath !== "string" ||
        typeof downloadHash !== "string" ||
        typeof downloadSize !== "number" ||
        !Number.isSafeInteger(downloadSize) ||
        downloadSize < 0 ||
        !/^[a-f\d]{64}$/i.test(downloadHash))
    ) {
      throw new Error(
        `Client manifest entry ${index} has invalid download metadata.`,
      );
    }
    const sourcePathValue = hasVersionedSource
      ? downloadPath
      : normalizedSourcePath;
    if (sourcePathValue !== undefined && typeof sourcePathValue !== "string") {
      throw new Error(
        `Client manifest entry ${index} has an invalid source path.`,
      );
    }
    const sourcePath =
      sourcePathValue === undefined
        ? undefined
        : safeManifestPath(sourcePathValue);
    const effectiveSha256 = hasVersionedSource
      ? downloadSha256
      : manifestSha256;
    const key = safePath.toLowerCase();
    if (seen.has(key))
      throw new Error(`Client manifest contains duplicate path '${safePath}'.`);
    seen.add(key);
    return {
      path: safePath,
      hash: (downloadHash ?? (entry.hash as string)).toLowerCase(),
      size: (downloadSize ?? entry.size) as number,
      ...(effectiveSha256 === undefined
        ? {}
        : { sha256: effectiveSha256.toLowerCase() }),
      ...(sourcePath ? { sourcePath } : {}),
    };
  });
}

export function parseDeleteManifest(value: unknown): DeleteManifest {
  const manifest = record(value);
  const parsePaths = (field: "files" | "folders") => {
    const input = manifest[field] ?? [];
    if (!Array.isArray(input) || input.some((item) => typeof item !== "string"))
      throw new Error(`Delete manifest '${field}' must be an array of paths.`);
    return [...new Set((input as string[]).map(safeManifestPath))];
  };
  return { files: parsePaths("files"), folders: parsePaths("folders") };
}

function targetPath(root: string, relative: string): string {
  return path.join(root, ...safeManifestPath(relative).split("/"));
}

function manifestPathKey(value: string): string {
  return safeManifestPath(value).toLowerCase();
}

function validatePrevalidatedMissingEntries(
  entries: readonly ClientFileManifestEntry[],
  missingEntries: readonly ClientFileManifestEntry[],
): Set<string> | undefined {
  const currentEntries = new Map(
    entries.map((entry) => [manifestPathKey(entry.path), entry]),
  );
  const missingPaths = new Set<string>();
  for (const missing of missingEntries) {
    const key = manifestPathKey(missing.path);
    if (missingPaths.has(key)) return undefined;
    const current = currentEntries.get(key);
    if (
      !current ||
      current.hash.toLowerCase() !== missing.hash.toLowerCase() ||
      current.size !== missing.size ||
      (current.sourcePath ?? "") !== (missing.sourcePath ?? "")
    )
      return undefined;
    missingPaths.add(key);
  }
  return missingPaths;
}

async function mapWithConcurrency<T, R>(
  values: readonly T[],
  concurrency: number,
  mapper: (value: T, index: number) => Promise<R>,
  signal?: AbortSignal,
): Promise<R[]> {
  const results = new Array<R>(values.length);
  let nextIndex = 0;
  const workerCount = Math.min(Math.max(1, concurrency), values.length);

  const worker = async () => {
    while (true) {
      signal?.throwIfAborted();
      const index = nextIndex++;
      if (index >= values.length) return;
      results[index] = await mapper(values[index]!, index);
    }
  };

  await Promise.all(Array.from({ length: workerCount }, () => worker()));
  return results;
}

function createConcurrencyLimiter(limit: number) {
  const queue: Array<{
    task: () => Promise<unknown>;
    resolve: (value: unknown) => void;
    reject: (reason?: unknown) => void;
  }> = [];
  let active = 0;

  const drain = () => {
    while (active < limit && queue.length > 0) {
      const next = queue.shift()!;
      active++;
      void next
        .task()
        .then(next.resolve, next.reject)
        .finally(() => {
          active--;
          drain();
        });
    }
  };

  return <T>(task: () => Promise<T>): Promise<T> =>
    new Promise<T>((resolve, reject) => {
      queue.push({
        task: task as () => Promise<unknown>,
        resolve: resolve as (value: unknown) => void,
        reject,
      });
      drain();
    });
}

async function assertNoSymlinkPath(
  root: string,
  relative: string,
  allowMissingLeaf = true,
  verifiedDirectories?: Set<string>,
): Promise<void> {
  let current = root;
  const parts = safeManifestPath(relative).split("/");
  for (let index = 0; index < parts.length; index++) {
    current = path.join(current, parts[index]);
    const isLeaf = index === parts.length - 1;
    if (!isLeaf && verifiedDirectories?.has(current)) continue;
    try {
      if ((await lstat(current)).isSymbolicLink())
        throw new Error(
          `Manifest path '${relative}' traverses a symbolic link.`,
        );
      if (!isLeaf) verifiedDirectories?.add(current);
    } catch (error) {
      if (
        (error as NodeJS.ErrnoException).code === "ENOENT" &&
        (allowMissingLeaf || index < parts.length - 1)
      )
        continue;
      throw error;
    }
  }
}

export async function loadHashCache(gamePath: string): Promise<HashCache> {
  return (await loadCombinedHashCache(gamePath)).primary;
}

export async function loadHashCaches(
  gamePath: string,
): Promise<CombinedHashCache> {
  return loadCombinedHashCache(gamePath);
}

export async function loadSecondaryHashCache(
  gamePath: string,
): Promise<SecondaryHashCache> {
  return (await loadCombinedHashCache(gamePath)).secondary;
}

async function loadCombinedHashCache(
  gamePath: string,
): Promise<CombinedHashCache> {
  let primary: HashCache = {};
  let secondary: SecondaryHashCache = {};

  try {
    const value = record(
      JSON.parse(await readFile(path.join(gamePath, HASH_CACHE_PATH), "utf8")),
    );
    const primaryCandidate = value.primary;
    const secondaryCandidate = value.secondary;
    if (primaryCandidate && typeof primaryCandidate === "object") {
      primary = parsePrimaryHashCache(primaryCandidate);
      secondary = parseSecondaryHashCache(secondaryCandidate);
    } else {
      primary = parsePrimaryHashCache(value);
    }
  } catch {
    // A missing or malformed cache is safe to rebuild from the manifests.
  }

  if (Object.keys(secondary).length === 0) {
    try {
      secondary = parseSecondaryHashCache(
        JSON.parse(
          await readFile(
            path.join(gamePath, LEGACY_SECONDARY_HASH_CACHE_PATH),
            "utf8",
          ),
        ),
      );
    } catch {
      // The legacy cache is optional.
    }
  }

  return { primary, secondary };
}

function parsePrimaryHashCache(value: unknown): HashCache {
  const cache: HashCache = {};
  for (const [key, candidate] of Object.entries(record(value))) {
    const entry = record(candidate);
    if (
      typeof entry.size === "number" &&
      typeof entry.mtimeMs === "number" &&
      typeof entry.hash === "string"
    )
      cache[key] = entry as unknown as HashCacheEntry;
  }
  return cache;
}

function parseSecondaryHashCache(value: unknown): SecondaryHashCache {
  if (!value || typeof value !== "object" || Array.isArray(value)) return {};
  const cache: SecondaryHashCache = {};
  for (const [key, candidate] of Object.entries(value)) {
    const entry = record(candidate);
    if (
      typeof entry.version === "number" &&
      typeof entry.size === "number" &&
      typeof entry.mtimeMs === "number" &&
      typeof entry.uncompressedSize === "number" &&
      typeof entry.compressedSize === "number" &&
      typeof entry.sha256 === "string" &&
      typeof entry.signatureId === "number" &&
      typeof entry.signature === "string"
    )
      cache[key] = entry as unknown as SecondaryHashCacheEntry;
  }
  return cache;
}

async function saveCombinedHashCache(
  gamePath: string,
  cache: CombinedHashCache,
): Promise<void> {
  await mkdir(gamePath, { recursive: true });
  const destination = path.join(gamePath, HASH_CACHE_PATH);
  const temporary = `${destination}.${process.pid}.tmp`;
  await writeFile(temporary, JSON.stringify(cache), "utf8");
  await rename(temporary, destination);
  await rm(path.join(gamePath, LEGACY_SECONDARY_HASH_CACHE_PATH), {
    force: true,
  });
}

export async function saveHashCache(
  gamePath: string,
  cache: HashCache,
): Promise<void> {
  await saveHashCaches(gamePath, { primary: cache });
}

export async function saveSecondaryHashCache(
  gamePath: string,
  cache: SecondaryHashCache,
): Promise<void> {
  await saveHashCaches(gamePath, { secondary: cache });
}

/** Persist both cache generations together so a verifier cannot overwrite the
 * other cache while it is being updated. */
export async function saveHashCaches(
  gamePath: string,
  caches: { primary?: HashCache; secondary?: SecondaryHashCache },
): Promise<void> {
  const current = await loadCombinedHashCache(gamePath);
  await saveCombinedHashCache(gamePath, {
    primary: caches.primary ?? current.primary,
    secondary: caches.secondary ?? current.secondary,
  });
}

export async function saveHashCacheSnapshot(
  gamePath: string,
  cache: CombinedHashCache,
): Promise<void> {
  await saveCombinedHashCache(gamePath, cache);
}

async function removeEmptyParents(root: string, start: string): Promise<void> {
  let current = path.dirname(start);
  while (current !== root && current.startsWith(`${root}${path.sep}`)) {
    try {
      await rmdir(current);
    } catch {
      return;
    }
    current = path.dirname(current);
  }
}

export async function applyDeleteManifest(
  gamePath: string,
  manifest: DeleteManifest,
  options: { disableMapPatching?: boolean } = {},
): Promise<string[]> {
  const deleted: string[] = [];
  const filteredManifest = filterDeleteManifest(
    manifest,
    options.disableMapPatching,
  );
  const files = filteredManifest.files;
  const folders = filteredManifest.folders;
  for (const relative of files) {
    await assertNoSymlinkPath(gamePath, relative);
    const target = targetPath(gamePath, relative);
    try {
      const metadata = await lstat(target);
      if (!metadata.isFile())
        throw new Error(`Delete manifest entry '${relative}' is not a file.`);
      await rm(target);
      deleted.push(relative);
      await removeEmptyParents(gamePath, target);
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
    }
  }
  for (const relative of folders) {
    await assertNoSymlinkPath(gamePath, relative);
    const target = targetPath(gamePath, relative);
    try {
      const metadata = await lstat(target);
      if (!metadata.isDirectory())
        throw new Error(
          `Delete manifest folder entry '${relative}' is not a directory.`,
        );
      await rm(target, { recursive: true });
      deleted.push(relative);
      await removeEmptyParents(gamePath, target);
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
    }
  }
  return deleted;
}

export class ClientPatcher {
  private readonly dependencies: {
    hashFile: (file: string) => Promise<string>;
    source: ClientFileSource;
    retries?: number;
  };

  constructor(dependencies: {
    hashFile: (file: string) => Promise<string>;
    source: ClientFileSource;
    retries?: number;
  }) {
    this.dependencies = dependencies;
  }

  async update(options: {
    gamePath: string;
    cachePath?: string;
    manifest: ClientFileManifestEntry[];
    deleteManifest?: DeleteManifest;
    /** Entries already verified missing by the current launcher preflight. */
    prevalidatedMissingEntries?: readonly ClientFileManifestEntry[];
    disableMapPatching?: boolean;
    signal?: AbortSignal;
    onProgress?: (progress: ClientPatchProgress) => void;
  }): Promise<ClientPatchResult> {
    const signal = options.signal;
    const onProgress = options.onProgress ?? (() => {});
    signal?.throwIfAborted();
    await mkdir(options.gamePath, { recursive: true });
    const entries = filterClientManifest(
      parseClientManifest(options.manifest),
      options.disableMapPatching,
    );
    const deleted = options.deleteManifest
      ? await applyDeleteManifest(
          options.gamePath,
          parseDeleteManifest(options.deleteManifest),
          { disableMapPatching: options.disableMapPatching },
        )
      : [];
    const cachePath = options.cachePath ?? options.gamePath;
    const oldCache = await loadHashCache(cachePath);
    const newCache: HashCache = {};
    const needed: ClientFileManifestEntry[] = [];
    const unchanged: string[] = [];
    let cacheHits = 0;
    let filesHashed = 0;
    const verifiedDirectories = new Set<string>();

    const prevalidatedMissingPaths =
      options.prevalidatedMissingEntries === undefined
        ? undefined
        : validatePrevalidatedMissingEntries(
            entries,
            options.prevalidatedMissingEntries,
          );

    if (prevalidatedMissingPaths !== undefined) {
      // The preflight already verified every Blackthorn entry. Reuse that
      // result and only validate the paths that will actually be written.
      for (const entry of entries) {
        signal?.throwIfAborted();
        if (
          entry.path === CLIENT_MANIFEST_PATH ||
          entry.path === DELETE_MANIFEST_PATH
        )
          continue;
        if (prevalidatedMissingPaths.has(manifestPathKey(entry.path))) {
          await assertNoSymlinkPath(options.gamePath, entry.path);
          needed.push(entry);
          continue;
        }
        unchanged.push(entry.path);
        const cached = oldCache[entry.path];
        if (
          cached &&
          cached.size === entry.size &&
          cached.hash.toLowerCase() === entry.hash.toLowerCase()
        ) {
          cacheHits++;
          newCache[entry.path] = cached;
        }
      }
    } else {
      type ScanResult = {
        entry: ClientFileManifestEntry;
        skipped: boolean;
        needed: boolean;
        cacheHit: boolean;
        hashed: boolean;
        cache?: HashCacheEntry;
      };
      const hashFile = createConcurrencyLimiter(CLIENT_HASH_CONCURRENCY);
      const scanResults = await mapWithConcurrency(
        entries,
        CLIENT_SCAN_CONCURRENCY,
        async (entry, index): Promise<ScanResult> => {
          signal?.throwIfAborted();
          if (
            entry.path === CLIENT_MANIFEST_PATH ||
            entry.path === DELETE_MANIFEST_PATH
          )
            return {
              entry,
              skipped: true,
              needed: false,
              cacheHit: false,
              hashed: false,
            };

          onProgress({
            event: "scanning",
            file: entry.path,
            fileNumber: index + 1,
            total: entries.length,
          });
          await assertNoSymlinkPath(
            options.gamePath,
            entry.path,
            true,
            verifiedDirectories,
          );
          const local = targetPath(options.gamePath, entry.path);
          let metadata;
          try {
            metadata = await stat(local);
          } catch {
            return {
              entry,
              skipped: false,
              needed: true,
              cacheHit: false,
              hashed: false,
            };
          }
          if (!metadata.isFile() || metadata.size !== entry.size) {
            return {
              entry,
              skipped: false,
              needed: true,
              cacheHit: false,
              hashed: false,
            };
          }

          const cached = oldCache[entry.path];
          let hash: string;
          let cacheHit = false;
          let hashed = false;
          if (
            cached &&
            cached.size === metadata.size &&
            cached.mtimeMs === metadata.mtimeMs
          ) {
            cacheHit = true;
            hash = cached.hash;
          } else {
            hashed = true;
            hash = await hashFile(() => this.dependencies.hashFile(local));
          }

          const matches = hash.toLowerCase() === entry.hash;
          return {
            entry,
            skipped: false,
            needed: !matches,
            cacheHit,
            hashed,
            ...(matches
              ? {
                  cache: {
                    size: metadata.size,
                    mtimeMs: metadata.mtimeMs,
                    hash: entry.hash,
                  },
                }
              : {}),
          };
        },
        signal,
      );

      // Aggregate in manifest order so download order, unchanged-file order,
      // and cache contents remain identical to the original sequential scan.
      for (const result of scanResults) {
        if (result.skipped) continue;
        if (result.cacheHit) cacheHits++;
        if (result.hashed) filesHashed++;
        if (result.needed) {
          needed.push(result.entry);
          continue;
        }
        unchanged.push(result.entry.path);
        newCache[result.entry.path] = result.cache!;
      }
    }
    await saveHashCache(cachePath, newCache);

    const downloaded: string[] = [];
    onProgress({
      event: "download-plan",
      files: needed.length,
      totalBytes: needed.reduce((total, entry) => total + entry.size, 0),
    });
    for (const [index, entry] of needed.entries()) {
      signal?.throwIfAborted();
      const destination = targetPath(options.gamePath, entry.path);
      const temporary = `${destination}.bt-part`;
      await mkdir(path.dirname(destination), { recursive: true });
      let lastError: unknown;
      for (
        let attempt = 0;
        attempt <= (this.dependencies.retries ?? 3);
        attempt++
      ) {
        signal?.throwIfAborted();
        await rm(temporary, { force: true });
        onProgress({
          event: "started",
          file: entry.path,
          fileNumber: index + 1,
          total: needed.length,
          contentLength: entry.size,
        });
        try {
          await this.dependencies.source.download({
            entry,
            destination: temporary,
            signal,
            onProgress: (downloadedBytes) =>
              onProgress({
                event: "progress",
                file: entry.path,
                downloaded: downloadedBytes,
                contentLength: entry.size,
              }),
          });
          const metadata = await stat(temporary);
          if (!metadata.isFile() || metadata.size !== entry.size)
            throw new Error(`Downloaded size mismatch for '${entry.path}'.`);
          const hash = (
            await this.dependencies.hashFile(temporary)
          ).toLowerCase();
          if (hash !== entry.hash)
            throw new Error(`Downloaded hash mismatch for '${entry.path}'.`);
          await rename(temporary, destination);
          const installed = await stat(destination);
          newCache[entry.path] = {
            size: installed.size,
            mtimeMs: installed.mtimeMs,
            hash: entry.hash,
          };
          downloaded.push(entry.path);
          onProgress({
            event: "finished",
            file: entry.path,
            fileNumber: index + 1,
            total: needed.length,
            contentLength: entry.size,
            success: true,
          });
          lastError = undefined;
          break;
        } catch (error) {
          lastError = error;
          await rm(temporary, { force: true });
          onProgress({
            event: "finished",
            file: entry.path,
            fileNumber: index + 1,
            total: needed.length,
            contentLength: entry.size,
            success: false,
          });
        }
      }
      if (lastError)
        throw new Error(
          `Failed to download '${entry.path}' after retries: ${(lastError as Error).message}`,
          { cause: lastError },
        );
    }
    await saveHashCache(cachePath, newCache);
    onProgress({
      event: "complete",
      downloaded: downloaded.length,
      cached: cacheHits,
      hashed: filesHashed,
    });
    return { downloaded, unchanged, deleted, cacheHits, filesHashed };
  }
}

export async function installClientArchive(options: {
  archive: string;
  targetPath: string;
  processes: Pick<ProcessAdapter, "run">;
  platform?: NodeJS.Platform;
  signal?: AbortSignal;
  disableMapPatching?: boolean;
}): Promise<void> {
  options.signal?.throwIfAborted();
  await extractZipSecurely(
    options.archive,
    options.targetPath,
    options.processes,
    options.platform,
    undefined,
    options.disableMapPatching
      ? (entryPath) => {
          const normalized = entryPath.replace(/\/+$/, "").toLowerCase();
          const parts = normalized.split("/");
          return !parts.some(
            (part, index) => part === "ui" && parts[index + 1] === "maps",
          );
        }
      : undefined,
  );
  options.signal?.throwIfAborted();
  const nested = path.join(
    options.targetPath,
    "Electronic Arts",
    "Dark Age of Camelot",
  );
  try {
    if (!(await stat(path.join(nested, "camelot.exe"))).isFile()) return;
  } catch {
    return;
  }
  await moveDirectoryContents(nested, options.targetPath, options.signal);
  await rm(path.join(options.targetPath, "Electronic Arts"), {
    recursive: true,
    force: true,
  });
}

async function moveDirectoryContents(
  source: string,
  destination: string,
  signal?: AbortSignal,
): Promise<void> {
  await mkdir(destination, { recursive: true });
  for (const entry of await readdir(source, { withFileTypes: true })) {
    signal?.throwIfAborted();
    const from = path.join(source, entry.name);
    const to = path.join(destination, entry.name);
    if (entry.isSymbolicLink())
      throw new Error(
        `Installer archive contains symbolic link '${entry.name}'.`,
      );
    if (entry.isDirectory()) await moveDirectoryContents(from, to, signal);
    else {
      try {
        await rename(from, to);
      } catch {
        await copyFile(from, to);
        await rm(from);
      }
    }
  }
}
