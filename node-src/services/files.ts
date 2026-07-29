import { createHash, createHmac } from "node:crypto";
import { createReadStream, createWriteStream } from "node:fs";
import { mkdir, rename, rm } from "node:fs/promises";
import path from "node:path";
import { Readable } from "node:stream";
import { pipeline } from "node:stream/promises";
import type { ProcessAdapter } from "./types.ts";

/** SHA-256 utility for updater/runtime integrity. The legacy Rust hash_text command used BLAKE3. */
export function sha256Text(text: string): string {
  return createHash("sha256").update(text, "utf8").digest("hex");
}

export function hmacSha256Text(key: Uint8Array, text: string): string {
  if (key.byteLength !== 32)
    throw new Error("Hash key must contain exactly 32 bytes.");
  return createHmac("sha256", key).update(text, "utf8").digest("hex");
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
  fetch?: typeof globalThis.fetch;
  signal?: AbortSignal;
  onProgress?: (receivedBytes: number, totalBytes?: number) => void;
}): Promise<void> {
  const url = new URL(options.url);
  if (url.protocol !== "https:")
    throw new Error("Download URL must use HTTPS.");
  const fetcher = options.fetch ?? globalThis.fetch;
  const response = await fetcher(url, {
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
  const progress = new TransformStream<Uint8Array, Uint8Array>({
    transform(chunk, controller) {
      received += chunk.byteLength;
      options.onProgress?.(received, total);
      controller.enqueue(chunk);
    },
  });
  try {
    await pipeline(
      Readable.fromWeb(response.body.pipeThrough(progress) as never),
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
  processes: Pick<ProcessAdapter, "run">,
  platform: NodeJS.Platform = process.platform,
): Promise<void> {
  const listing =
    platform === "win32"
      ? await processes.run("tar.exe", ["-tf", archive])
      : await processes.run("unzip", ["-Z1", archive]);
  if (listing.exitCode !== 0)
    throw new Error(`Failed to inspect ZIP archive: ${listing.stderr}`);
  validateArchiveEntries(listing.stdout.split(/\r?\n/).filter(Boolean));
  await mkdir(destination, { recursive: true });
  const extraction =
    platform === "win32"
      ? await processes.run("tar.exe", ["-xf", archive, "-C", destination])
      : await processes.run("unzip", ["-q", archive, "-d", destination]);
  if (extraction.exitCode !== 0)
    throw new Error(`Failed to extract ZIP archive: ${extraction.stderr}`);
}
