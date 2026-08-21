import { createHash, createHmac } from "node:crypto";
import { createReadStream, createWriteStream } from "node:fs";
import { mkdir, rename, rm } from "node:fs/promises";
import path from "node:path";
import { Readable, Transform } from "node:stream";
import { pipeline } from "node:stream/promises";
import { Open } from "unzipper";

type FileSystemFailure = Error & {
  code?: unknown;
  syscall?: unknown;
  path?: unknown;
  dest?: unknown;
};

function fileSystemErrorDetails(error: unknown): string {
  if (!(error instanceof Error)) return String(error);

  const failure = error as FileSystemFailure;
  const details = [error.message || error.name];
  const fields: Array<[string, unknown]> = [
    ["code", failure.code],
    ["syscall", failure.syscall],
    ["path", failure.path],
    ["destination", failure.dest],
  ];
  for (const [label, value] of fields) {
    if (value !== undefined && value !== null) {
      const detail = `${label}=${String(value)}`;
      if (!details.some((item) => item.includes(detail))) details.push(detail);
    }
  }
  return details.join("; ");
}

/** SHA-256 utility for updater/runtime integrity. The legacy Rust hash_text command used BLAKE3. */
export function sha256Text(text: string): string {
  return createHash("sha256").update(text, "utf8").digest("hex");
}

export function hmacSha256Text(key: Uint8Array, text: string): string {
  if (key.byteLength !== 32)
    throw new Error("Hash key must contain exactly 32 bytes.");
  return createHmac("sha256", key).update(text, "utf8").digest("hex");
}

/** Accept both browser ReadableStreams and the Node streams returned by the
 * Windows 8.1-compatible Electron network adapter. */
export function toNodeReadable(body: unknown): Readable {
  if (body && typeof (body as Readable).pipe === "function")
    return body as Readable;
  const readable = Readable as typeof Readable & {
    fromWeb?: (value: unknown) => Readable;
  };
  if (typeof readable.fromWeb !== "function")
    throw new Error("Readable web streams are unavailable in this runtime.");
  return readable.fromWeb(body);
}

export async function sha256File(file: string): Promise<string> {
  const hash = createHash("sha256");
  await pipeline(createReadStream(file), hash);
  return hash.digest("hex");
}

export async function downloadFile(options: {
  url: string;
  destination: string;
  expectedSha256?: string;
  headers?: HeadersInit;
  fetch?: typeof globalThis.fetch;
  signal?: AbortSignal;
  onProgress?: (receivedBytes: number, totalBytes?: number) => void;
}): Promise<void> {
  const url = new URL(options.url);
  if (url.protocol !== "https:")
    throw new Error("Download URL must use HTTPS.");
  const fetcher = options.fetch ?? globalThis.fetch;
  const response = await fetcher(url, {
    cache: "no-store",
    headers: options.headers,
    signal: options.signal,
    redirect: "follow",
  });
  if (!response.ok || !response.body)
    throw new Error(`Download failed with HTTP ${response.status}.`);
  if (response.url && new URL(response.url).protocol !== "https:")
    throw new Error("Download redirected to a non-HTTPS URL.");
  await mkdir(path.dirname(options.destination), { recursive: true });
  const temporary = `${options.destination}.part`;
  const total = Number(response.headers.get("content-length")) || undefined;
  let received = 0;
  const progress = new Transform({
    transform(chunk: Buffer, _encoding, callback) {
      received += chunk.byteLength;
      options.onProgress?.(received, total);
      callback(null, chunk);
    },
  });
  try {
    await pipeline(
      toNodeReadable(response.body),
      progress,
      createWriteStream(temporary),
    );
    if (options.expectedSha256) {
      if (!/^[a-f\d]{64}$/i.test(options.expectedSha256))
        throw new Error("Expected SHA-256 is invalid.");
      const actual = await sha256File(temporary);
      if (actual.toLowerCase() !== options.expectedSha256.toLowerCase())
        throw new Error(
          `Download integrity check failed (expected ${options.expectedSha256}, got ${actual}).`,
        );
    }
    await rename(temporary, options.destination);
  } catch (error) {
    await rm(temporary, { force: true });
    throw error;
  }
}

export function validateArchiveEntries(entries: readonly string[]): void {
  for (const entry of entries) {
    const normalized = entry.replaceAll("\\", "/");
    if (
      !normalized ||
      normalized.startsWith("/") ||
      /^[A-Za-z]:\//.test(normalized) ||
      normalized.split("/").includes("..")
    ) {
      throw new Error(`Archive contains unsafe path '${entry}'.`);
    }
  }
}

export async function extractZipSecurely(
  archive: string,
  destination: string,
  // Retained for callers that previously supplied command adapters. ZIP
  // extraction is now in-process so Linux installs do not require `unzip`.
  _processes?: unknown,
  _platform?: NodeJS.Platform,
  onProgress?: (completedEntries: number, totalEntries: number) => void,
  filterEntry?: (entryPath: string) => boolean,
): Promise<void> {
  let directory;
  try {
    directory = await Open.file(archive);
  } catch (error) {
    throw new Error(
      `Failed to inspect ZIP archive '${archive}': ${fileSystemErrorDetails(error)}`,
      { cause: error },
    );
  }
  const normalizedEntries = directory.files.map((entry) => ({
    entry,
    path: entry.path.replaceAll("\\", "/"),
  }));
  validateArchiveEntries(normalizedEntries.map(({ path: entry }) => entry));
  const uniquePaths = new Set<string>();
  for (const { path: entry } of normalizedEntries) {
    if (uniquePaths.has(entry))
      throw new Error(`Archive contains duplicate normalized path '${entry}'.`);
    uniquePaths.add(entry);
  }
  const selectedEntries = filterEntry
    ? normalizedEntries.filter(({ path: entry }) => filterEntry(entry))
    : normalizedEntries;
  try {
    await mkdir(destination, { recursive: true });
    let completedEntries = 0;
    onProgress?.(completedEntries, selectedEntries.length);
    for (const { entry, path: normalized } of selectedEntries) {
      const target = path.join(destination, ...normalized.split("/"));
      try {
        if (entry.type === "Directory" || normalized.endsWith("/")) {
          await mkdir(target, { recursive: true });
          onProgress?.(++completedEntries, selectedEntries.length);
          continue;
        }
        await mkdir(path.dirname(target), { recursive: true });
        await pipeline(entry.stream(), createWriteStream(target));
        onProgress?.(++completedEntries, selectedEntries.length);
      } catch (error) {
        throw new Error(
          `Failed to extract ZIP archive entry '${normalized}' to '${target}': ${fileSystemErrorDetails(error)}`,
          { cause: error },
        );
      }
    }
  } catch (error) {
    throw new Error(
      `Failed to extract ZIP archive into '${destination}': ${fileSystemErrorDetails(error)}`,
      { cause: error },
    );
  }
}
