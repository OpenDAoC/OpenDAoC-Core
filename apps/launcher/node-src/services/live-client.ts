import { createHash } from "node:crypto";
import { createReadStream, createWriteStream, type Stats } from "node:fs";
import { lstat, mkdir, rename, rm, stat, utimes } from "node:fs/promises";
import path from "node:path";
import { Transform } from "node:stream";
import { pipeline } from "node:stream/promises";
import { createInflate, inflateSync } from "node:zlib";
import {
  applyDeleteManifest,
  filterClientManifest,
  filterDeleteManifest,
  loadHashCaches,
  parseClientManifest,
  saveHashCacheSnapshot,
  saveHashCaches,
  safeManifestPath,
  isMapPath,
  type ClientFileManifestEntry,
  type ClientPatchProgress,
  type DeleteManifest,
  type HashCache,
  type HashCacheEntry,
  type SecondaryHashCache,
  type SecondaryHashCacheEntry,
} from "./client-patcher.ts";
import { sha256File, toNodeReadable } from "./files.ts";

export const LIVE_PRODUCT_MANIFEST_URL =
  "http://patch.daoc.broadsword.com:1380/daocpatch/live/daoc/manifest/daoc-live.prod";
export const LIVE_SIGNATURE_ID = 30;
export const LIVE_CACHE_VERSION = 2;

const LIVE_DOWNLOAD_CONCURRENCY = 4;
const LIVE_PACKAGE_FETCH_CONCURRENCY = 2;
const LIVE_MANIFEST_FETCH_CONCURRENCY = 8;
const LIVE_VERIFY_CONCURRENCY = 32;
const LIVE_HASH_CONCURRENCY = 4;
const LIVE_BLACKTHORN_HASH_CONCURRENCY = 4;
const CACHE_CHECKPOINT_BATCH_SIZE = 4096;
const CACHE_CHECKPOINT_INTERVAL_MS = 5_000;
const LIVE_MANIFEST_CACHE_TTL_MS = 30_000;
const LIVE_RSA_EXPONENT = 65_537n;
const LIVE_RSA_MODULUS = BigInt(
  "0x018b527507af2b289ce90106c993e352460c828d4321a68a91c91808b64ff9dfd864f2b8d3fe242edaf2251ce39aa5b76bd35e07cc35c358f7e6fc4bca7e4004307c5a131c6491b361afbbb0116b4c9b0f714a74b636d6c87bb6a673a47f8199cc93e1dcf35f20f368df69f2fd161f8a873e83db6687c00173df08909663ff208d",
);

export interface LiveClientStatus {
  needsInstall: boolean;
  /** True only when an official live-client file needs to be downloaded. */
  needsLiveRepair: boolean;
  /** True when Blackthorn files or delete.json still require the patcher. */
  needsPatching: boolean;
  missingFiles: number;
  blackthornMissingFiles: number;
  deletePendingFiles: number;
  presentFiles: number;
  totalFiles: number;
  cachedFiles: number;
}

export interface LiveClientVerificationProgress {
  phase: "manifests" | "verifying";
  checkedFiles: number;
  totalFiles: number;
  currentFile: string;
}

export interface LivePackage {
  rpath: string;
  manifestName: string;
  verifyUnpacked: boolean;
  deleted: boolean;
}

export interface LiveFile {
  path: string;
  uncompressedSize: number;
  compressedSize: number;
  compressed: boolean;
  timestamp?: number;
  signatureId: number;
  signature: Uint8Array;
  expectedSha256?: string;
  package: LivePackage;
}

interface LiveProduct {
  manifestRepo: URL;
  fileRepo: URL;
  packages: LivePackage[];
}

interface LiveManifestSnapshot {
  createdAt: number;
  fileRepo: string;
  files: Map<string, LiveFile>;
}

interface NormalizedDeleteManifest {
  files: Set<string>;
  folders: string[];
}

const liveManifestSnapshots = new Map<
  typeof globalThis.fetch,
  LiveManifestSnapshot
>();

export interface LiveClientUpdatePlan {
  totalFiles: number;
  presentFiles: number;
  blackthornMissingFiles: number;
  /** Blackthorn entries already verified missing by the preflight scan. */
  blackthornMissingEntries?: ClientFileManifestEntry[];
  deletePendingFiles: number;
  newHashCache?: HashCache;
  newCache: SecondaryHashCache;
  cacheChanged: boolean;
  downloads: LiveFile[];
  fileRepo: URL;
}

export type SerializedLiveClientUpdatePlan = Omit<
  LiveClientUpdatePlan,
  "downloads" | "fileRepo"
> & {
  downloads: Array<Omit<LiveFile, "signature"> & { signature: string }>;
  fileRepo: string;
};

export function serializeLiveClientUpdatePlan(
  plan: LiveClientUpdatePlan,
): SerializedLiveClientUpdatePlan {
  return {
    totalFiles: plan.totalFiles,
    presentFiles: plan.presentFiles,
    blackthornMissingFiles: plan.blackthornMissingFiles,
    blackthornMissingEntries: plan.blackthornMissingEntries,
    deletePendingFiles: plan.deletePendingFiles,
    newHashCache: plan.newHashCache,
    newCache: plan.newCache,
    cacheChanged: plan.cacheChanged,
    fileRepo: plan.fileRepo.toString(),
    downloads: plan.downloads.map((file) => ({
      ...file,
      signature: Buffer.from(file.signature).toString("base64"),
    })),
  };
}

function serializedLiveFile(value: unknown): LiveFile {
  const candidate = record(value);
  const packageValue = record(candidate.package);
  const filePath = candidate.path;
  const signature = candidate.signature;
  if (
    typeof filePath !== "string" ||
    typeof signature !== "string" ||
    typeof candidate.uncompressedSize !== "number" ||
    typeof candidate.compressedSize !== "number" ||
    typeof candidate.compressed !== "boolean" ||
    typeof candidate.signatureId !== "number" ||
    typeof packageValue.rpath !== "string" ||
    typeof packageValue.manifestName !== "string" ||
    typeof packageValue.verifyUnpacked !== "boolean" ||
    typeof packageValue.deleted !== "boolean"
  )
    throw new Error("Prepared live update contains an invalid file entry.");
  const timestamp = candidate.timestamp;
  const expectedSha256 = candidate.expectedSha256;
  if (
    (timestamp !== undefined && typeof timestamp !== "number") ||
    (expectedSha256 !== undefined && typeof expectedSha256 !== "string")
  )
    throw new Error("Prepared live update contains invalid file metadata.");
  const safePath = safeManifestPath(filePath);
  const decodedSignature = Buffer.from(signature, "base64");
  if (decodedSignature.length === 0)
    throw new Error("Prepared live update contains an empty signature.");
  return {
    path: safePath,
    uncompressedSize: candidate.uncompressedSize,
    compressedSize: candidate.compressedSize,
    compressed: candidate.compressed,
    ...(timestamp === undefined ? {} : { timestamp }),
    signatureId: candidate.signatureId,
    signature: new Uint8Array(decodedSignature),
    ...(expectedSha256 === undefined ? {} : { expectedSha256 }),
    package: {
      rpath: packageValue.rpath,
      manifestName: packageValue.manifestName,
      verifyUnpacked: packageValue.verifyUnpacked,
      deleted: packageValue.deleted,
    },
  };
}

export function deserializeLiveClientUpdatePlan(
  value: unknown,
): LiveClientUpdatePlan {
  const candidate = record(value);
  const fileRepoValue = candidate.fileRepo;
  const downloadsValue = candidate.downloads;
  const blackthornMissingEntriesValue = candidate.blackthornMissingEntries;
  if (
    typeof fileRepoValue !== "string" ||
    !Array.isArray(downloadsValue) ||
    typeof candidate.totalFiles !== "number" ||
    typeof candidate.presentFiles !== "number" ||
    typeof candidate.blackthornMissingFiles !== "number" ||
    (blackthornMissingEntriesValue !== undefined &&
      !Array.isArray(blackthornMissingEntriesValue)) ||
    typeof candidate.deletePendingFiles !== "number" ||
    typeof candidate.cacheChanged !== "boolean" ||
    !candidate.newCache ||
    typeof candidate.newCache !== "object"
  )
    throw new Error("Prepared live update contains an invalid plan.");
  const fileRepo = new URL(fileRepoValue);
  if (fileRepo.protocol !== "http:" && fileRepo.protocol !== "https:")
    throw new Error(
      "Prepared live update contains an invalid file repository.",
    );
  return {
    totalFiles: candidate.totalFiles,
    presentFiles: candidate.presentFiles,
    blackthornMissingFiles: candidate.blackthornMissingFiles,
    ...(blackthornMissingEntriesValue === undefined
      ? {}
      : {
          blackthornMissingEntries: parseClientManifest(
            blackthornMissingEntriesValue,
          ),
        }),
    deletePendingFiles: candidate.deletePendingFiles,
    newHashCache: candidate.newHashCache as HashCache | undefined,
    newCache: candidate.newCache as SecondaryHashCache,
    cacheChanged: candidate.cacheChanged,
    downloads: downloadsValue.map(serializedLiveFile),
    fileRepo,
  };
}

interface XmlToken {
  name: string;
  attributes: Record<string, string>;
  closing: boolean;
  selfClosing: boolean;
}

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("Expected an object.");
  return value as Record<string, unknown>;
}

function decodeXml(value: string): string {
  return value.replace(
    /&(?:amp|lt|gt|quot|apos|#(\d+)|#x([\da-f]+));/gi,
    (match, decimal: string, hexadecimal: string) => {
      if (decimal) return String.fromCodePoint(Number(decimal));
      if (hexadecimal)
        return String.fromCodePoint(Number.parseInt(hexadecimal, 16));
      return (
        {
          "&amp;": "&",
          "&lt;": "<",
          "&gt;": ">",
          "&quot;": '"',
          "&apos;": "'",
        }[match] ?? match
      );
    },
  );
}

function localName(value: string): string {
  const separator = value.indexOf(":");
  return (separator >= 0 ? value.slice(separator + 1) : value).toLowerCase();
}

function* xmlTokens(value: string): Generator<XmlToken> {
  const tags =
    /<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<\?[\s\S]*?\?>|<\s*(\/?)\s*([A-Za-z_][\w:.-]*)([\s\S]*?)>/g;
  const attributes = /([A-Za-z_][\w:.-]*)\s*=\s*("([\s\S]*?)"|'([\s\S]*?)')/g;
  for (const match of value.matchAll(tags)) {
    if (!match[2]) continue;
    const rawAttributes = match[3] ?? "";
    const selfClosing = /\/\s*$/.test(rawAttributes);
    const parsed: Record<string, string> = {};
    const attributeText = rawAttributes.replace(/\/\s*$/, "");
    for (const attribute of attributeText.matchAll(attributes)) {
      parsed[attribute[1].toLowerCase()] = decodeXml(
        attribute[3] ?? attribute[4] ?? "",
      );
    }
    yield {
      name: localName(match[2]),
      attributes: parsed,
      closing: Boolean(match[1]),
      selfClosing,
    };
  }
}

function attribute(token: XmlToken, name: string): string | undefined {
  return token.attributes[name.toLowerCase()];
}

function requiredAttribute(token: XmlToken, name: string): string {
  const value = attribute(token, name);
  if (!value)
    throw new Error(`Live manifest tag '${token.name}' is missing '${name}'.`);
  return value;
}

function parseHex(
  value: string | undefined,
  label: string,
  required: boolean,
): number | undefined {
  if (value === undefined) {
    if (required)
      throw new Error(`Live manifest entry '${label}' is missing a value.`);
    return undefined;
  }
  if (!/^[\da-f]+$/i.test(value))
    throw new Error(
      `Live manifest value '${value}' for '${label}' is not hexadecimal.`,
    );
  const parsed = Number.parseInt(value, 16);
  if (!Number.isSafeInteger(parsed) || parsed < 0)
    throw new Error(
      `Live manifest value '${value}' for '${label}' is out of range.`,
    );
  return parsed;
}

function parseDecimal(value: string | undefined, label: string): number {
  if (!value || !/^\d+$/.test(value))
    throw new Error(`Live manifest value for '${label}' is not decimal.`);
  const parsed = Number(value);
  if (!Number.isSafeInteger(parsed) || parsed < 0)
    throw new Error(`Live manifest value for '${label}' is out of range.`);
  return parsed;
}

function parseSignature(
  token: XmlToken,
  filePath: string,
): {
  id: number;
  value: Uint8Array;
} {
  const id = parseDecimal(attribute(token, "id"), `${filePath} signature id`);
  const encoded = requiredAttribute(token, "v");
  const value = Buffer.from(encoded, "base64");
  if (value.length < 2)
    throw new Error(`Live signature for '${filePath}' is too short.`);
  const payloadLength = value.readUInt16BE(0);
  if (
    payloadLength === 0 ||
    payloadLength !== value.length - 2 ||
    payloadLength > 129
  )
    throw new Error(
      `Live signature for '${filePath}' has an invalid payload length.`,
    );
  return { id, value };
}

export function parseLiveProductManifest(
  value: string | Uint8Array,
): LiveProduct {
  const input =
    typeof value === "string" ? value : new TextDecoder().decode(value);
  let repositoryKind: "manifest" | "files" | undefined;
  let stageName: string | undefined;
  let verifyUnpacked = true;
  let currentPackage: LivePackage | undefined;
  let manifestRepo: URL | undefined;
  let fileRepo: URL | undefined;
  const packages: LivePackage[] = [];

  for (const token of xmlTokens(input)) {
    if (token.closing) {
      if (token.name === "manifestrepos" || token.name === "filerepos")
        repositoryKind = undefined;
      else if (token.name === "stage") {
        stageName = undefined;
        verifyUnpacked = true;
      } else if (token.name === "package" && currentPackage) {
        if (!currentPackage.deleted) packages.push(currentPackage);
        currentPackage = undefined;
      }
      continue;
    }

    if (token.name === "manifestrepos") repositoryKind = "manifest";
    else if (token.name === "filerepos") repositoryKind = "files";
    else if (token.name === "stage") {
      stageName = attribute(token, "name");
      verifyUnpacked = attribute(token, "verifyunpacked") !== "0";
    } else if (token.name === "package") {
      currentPackage = {
        rpath: requiredAttribute(token, "rpath"),
        manifestName: "pkg.mft",
        verifyUnpacked,
        deleted: stageName === "deleted",
      };
      if (token.selfClosing) {
        if (!currentPackage.deleted) packages.push(currentPackage);
        currentPackage = undefined;
      }
    } else if (token.name === "manifest" && currentPackage) {
      currentPackage.manifestName =
        attribute(token, "n") ?? currentPackage.manifestName;
    } else if (token.name === "repo") {
      const url = new URL(requiredAttribute(token, "url"));
      if (repositoryKind === "manifest") manifestRepo = url;
      if (repositoryKind === "files") fileRepo = url;
    }
  }

  if (!manifestRepo || !fileRepo)
    throw new Error(
      "Live product manifest must define manifest and file repositories.",
    );
  return { manifestRepo, fileRepo, packages };
}

export function parseLivePackageManifest(value: string | Uint8Array): string[] {
  const input =
    typeof value === "string" ? value : new TextDecoder().decode(value);
  const manifests: string[] = [];
  for (const token of xmlTokens(input)) {
    if (!token.closing && token.name === "manifest") {
      const name = attribute(token, "n");
      if (name) manifests.push(name);
    }
  }
  if (manifests.length === 0)
    throw new Error(
      "Live package manifest does not list subordinate manifests.",
    );
  return manifests;
}

export function parseLiveFileManifest(
  value: string | Uint8Array,
  livePackage: LivePackage,
): LiveFile[] {
  const input =
    typeof value === "string" ? value : new TextDecoder().decode(value);
  const files: LiveFile[] = [];
  let current: LiveFile | undefined;
  for (const token of xmlTokens(input)) {
    if (token.closing) {
      if (token.name === "f" && current) {
        if (current.signature.length === 0)
          throw new Error(
            `Live manifest entry '${current.path}' has no signature.`,
          );
        files.push(current);
        current = undefined;
      }
      continue;
    }

    if (token.name === "f") {
      const filePath = requiredAttribute(token, "n");
      safeManifestPath(filePath);
      current = {
        path: filePath,
        uncompressedSize: parseHex(attribute(token, "ul"), filePath, true)!,
        compressedSize:
          parseHex(attribute(token, "cl"), filePath, false) ??
          parseHex(attribute(token, "ul"), filePath, true)!,
        compressed: attribute(token, "ct") === "1",
        timestamp: parseHex(attribute(token, "t"), filePath, false),
        signatureId: 0,
        signature: new Uint8Array(),
        package: livePackage,
      };
      if (token.selfClosing)
        throw new Error(`Live manifest entry '${filePath}' has no signature.`);
    } else if (token.name === "sig") {
      if (!current)
        throw new Error("Live manifest signature is outside a file entry.");
      const signature = parseSignature(token, current.path);
      current.signatureId = signature.id;
      current.signature = signature.value;
    }
  }
  return files;
}

function bytesToBigInt(value: Uint8Array): bigint {
  return BigInt(`0x${Buffer.from(value).toString("hex") || "0"}`);
}

function bigIntToBytes(value: bigint, length: number): Uint8Array {
  const bytes = Buffer.from(value.toString(16).padStart(2, "0"), "hex");
  if (bytes.length > length)
    throw new Error("RSA result is larger than its modulus.");
  const output = new Uint8Array(length);
  output.set(bytes, length - bytes.length);
  return output;
}

function modularPower(base: bigint, exponent: bigint, modulus: bigint): bigint {
  let result = 1n;
  let value = base % modulus;
  let remaining = exponent;
  while (remaining > 0n) {
    if (remaining & 1n) result = (result * value) % modulus;
    value = (value * value) % modulus;
    remaining >>= 1n;
  }
  return result;
}

export function recoverLiveDigest(
  file: Pick<LiveFile, "path" | "signatureId" | "signature" | "expectedSha256">,
): string {
  if (file.expectedSha256) return file.expectedSha256;
  if (file.signatureId !== LIVE_SIGNATURE_ID)
    throw new Error(
      `Live file '${file.path}' uses unsupported signature id ${file.signatureId}.`,
    );
  if (file.signature.length < 2)
    throw new Error(`Live file '${file.path}' has a truncated signature.`);
  const payloadLength = Buffer.from(file.signature).readUInt16BE(0);
  const payload = file.signature.slice(2);
  if (
    payload.length !== payloadLength ||
    payload.length === 0 ||
    payload.length > 129
  )
    throw new Error(
      `Live file '${file.path}' has an invalid signature payload.`,
    );
  const signature = bytesToBigInt(payload);
  if (signature >= LIVE_RSA_MODULUS)
    throw new Error(
      `Live file '${file.path}' has a signature outside the RSA modulus.`,
    );
  const recovered = bigIntToBytes(
    modularPower(signature, LIVE_RSA_EXPONENT, LIVE_RSA_MODULUS),
    129,
  );
  if (
    recovered.slice(0, 33).some((value) => value !== 0) ||
    recovered.slice(33, 65).some((value) => value !== 0xff) ||
    recovered.slice(97).some((value) => value !== 0xff)
  )
    throw new Error(
      `Live file '${file.path}' has an invalid RSA signature block.`,
    );
  return Buffer.from(recovered.slice(65, 97)).toString("hex");
}

function u32(value: number): number {
  return value >>> 0;
}

function add(a: number, b: number): number {
  return u32(a + b);
}

function sub(a: number, b: number): number {
  return u32(a - b);
}

function mythicFileHash(value: string): [number, number] {
  const bytes = Buffer.from(value, "utf8");
  let ebx = add(0xdeadbeef, bytes.length);
  let ecx = ebx;
  let esi = ebx;
  let index = 0;
  const read = (offset: number) => bytes.readUInt32LE(index + offset);

  while (index + 12 < bytes.length) {
    ebx = add(ebx, read(8));
    ecx = add(ecx, read(4));
    esi = sub(add(esi, read(0)), ebx);
    esi = u32(esi ^ (ebx >>> 28) ^ (ebx << 4));
    ebx = add(ebx, ecx);
    ecx = sub(ecx, esi);
    ecx = u32(ecx ^ (esi >>> 26) ^ (esi << 6));
    esi = add(esi, ebx);
    ebx = sub(ebx, ecx);
    ebx = u32(ebx ^ (ecx >>> 24) ^ (ecx << 8));
    ecx = add(ecx, esi);
    esi = sub(esi, ebx);
    esi = u32(esi ^ (ebx >>> 16) ^ (ebx << 16));
    ebx = add(ebx, ecx);
    ecx = sub(ecx, esi);
    ecx = u32(ecx ^ (esi << 19) ^ (esi >>> 13));
    esi = add(esi, ebx);
    ebx = sub(ebx, ecx);
    ebx = u32(ebx ^ (ecx >>> 28) ^ (ecx << 4));
    ecx = add(ecx, esi);
    index += 12;
  }

  const remaining = bytes.subarray(index);
  const tail = Buffer.alloc(12);
  remaining.copy(tail);
  if (remaining.length >= 9) ebx = add(ebx, tail.readUInt32LE(8));
  if (remaining.length >= 5) ecx = add(ecx, tail.readUInt32LE(4));
  if (remaining.length > 0) esi = add(esi, tail.readUInt32LE(0));

  let edx = u32((ecx >>> 18) ^ (ecx << 14));
  ebx = sub(ebx ^ ecx, edx);
  let eax = u32((ebx >>> 21) ^ (ebx << 11));
  edx = sub(ebx ^ esi, eax);
  eax = u32((edx << 25) ^ (edx >>> 7));
  ecx = sub(ecx ^ edx, eax);
  eax = u32((ecx >>> 16) ^ (ecx << 16));
  ebx = sub(ebx ^ ecx, eax);

  const firstHash = ebx;
  const edi = u32((firstHash >>> 28) ^ (firstHash << 4));
  esi = sub(firstHash ^ edx, edi);
  edx = u32((esi >>> 18) ^ (esi << 14));
  ecx = sub(ecx ^ esi, edx);
  edx = u32((ecx << 24) ^ (ecx >>> 8));
  eax = sub(firstHash ^ ecx, edx);
  return [eax, ecx];
}

export function liveFileUrl(
  fileRepo: URL,
  rpath: string,
  filePath: string,
): URL {
  const [first, second] = mythicFileHash(filePath.toLowerCase());
  const remoteName = `${first.toString(16).padStart(8, "0")}${second
    .toString(16)
    .padStart(8, "0")}`;
  return new URL(
    `${rpath.replace(/^\/+|\/+$/g, "")}/unpacked/${remoteName}`,
    fileRepo.toString().endsWith("/") ? fileRepo : new URL(`${fileRepo}/`),
  );
}

function joinUrl(base: URL, relative: string): URL {
  return new URL(
    relative.replace(/^\/+/, ""),
    base.toString().endsWith("/") ? base : new URL(`${base}/`),
  );
}

function normalizedPath(value: string): string {
  return safeManifestPath(value).toLowerCase();
}

function normalizeDeleteManifest(
  manifest: DeleteManifest,
): NormalizedDeleteManifest {
  return {
    files: new Set(manifest.files.map(normalizedPath)),
    folders: manifest.folders.map(normalizedPath),
  };
}

function isDeletedPath(
  value: string,
  manifest: NormalizedDeleteManifest,
): boolean {
  const normalized = normalizedPath(value);
  return (
    manifest.files.has(normalized) ||
    manifest.folders.some(
      (folder) => normalized === folder || normalized.startsWith(`${folder}/`),
    )
  );
}

async function fetchBytes(
  fetcher: typeof globalThis.fetch,
  url: URL,
  signal?: AbortSignal,
): Promise<Uint8Array> {
  const response = await fetcher(url, { signal, redirect: "follow" });
  if (!response.ok)
    throw new Error(`Live manifest '${url}' returned HTTP ${response.status}.`);
  return new Uint8Array(await response.arrayBuffer());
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
      if ((index + 1) % 32 === 0) await yieldToEventLoop();
    }
  };

  await Promise.all(Array.from({ length: workerCount }, () => worker()));
  return results;
}

function yieldToEventLoop(): Promise<void> {
  return new Promise((resolve) => setImmediate(resolve));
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

async function fetchLiveManifest(
  fetcher: typeof globalThis.fetch,
  url: URL,
  signal?: AbortSignal,
): Promise<Uint8Array> {
  const bytes = await fetchBytes(fetcher, url, signal);
  const first = bytes.find((value) => !String.fromCharCode(value).match(/\s/));
  if (first === 60) return bytes;
  try {
    return new Uint8Array(inflateSync(bytes));
  } catch (error) {
    throw new Error(`Failed to decompress live manifest '${url}'.`, {
      cause: error,
    });
  }
}

async function collectLiveFiles(
  fetcher: typeof globalThis.fetch,
  product: LiveProduct,
  signal?: AbortSignal,
): Promise<Map<string, LiveFile>> {
  const files = new Map<string, LiveFile>();
  const packageFiles = await mapWithConcurrency(
    product.packages,
    LIVE_PACKAGE_FETCH_CONCURRENCY,
    async (livePackage) => {
      const packageUrl = joinUrl(
        product.manifestRepo,
        `${livePackage.rpath}/${livePackage.manifestName}`,
      );
      const packageManifest = await fetchLiveManifest(
        fetcher,
        packageUrl,
        signal,
      );
      const manifestNames = parseLivePackageManifest(packageManifest);
      return mapWithConcurrency(
        manifestNames,
        LIVE_MANIFEST_FETCH_CONCURRENCY,
        async (manifestName) => {
          const manifestUrl = joinUrl(
            product.manifestRepo,
            `${livePackage.rpath}/${manifestName}`,
          );
          const fileManifest = await fetchLiveManifest(
            fetcher,
            manifestUrl,
            signal,
          );
          const files = parseLiveFileManifest(fileManifest, livePackage);
          await yieldToEventLoop();
          return files;
        },
        signal,
      );
    },
    signal,
  );

  for (const manifests of packageFiles) {
    for (const filesInManifest of manifests) {
      for (const file of filesInManifest) {
        files.set(normalizedPath(file.path), file);
      }
    }
  }
  return files;
}

async function loadLiveFiles(
  fetcher: typeof globalThis.fetch,
  product: LiveProduct,
  signal?: AbortSignal,
): Promise<Map<string, LiveFile>> {
  const cached = liveManifestSnapshots.get(fetcher);
  if (
    cached &&
    cached.fileRepo === product.fileRepo.toString() &&
    Date.now() - cached.createdAt <= LIVE_MANIFEST_CACHE_TTL_MS
  ) {
    return new Map(cached.files);
  }

  const files = await collectLiveFiles(fetcher, product, signal);
  liveManifestSnapshots.set(fetcher, {
    createdAt: Date.now(),
    fileRepo: product.fileRepo.toString(),
    files: new Map(files),
  });
  return files;
}

async function localFileStat(
  value: string,
): Promise<{ size: number; mtimeMs: number } | undefined> {
  try {
    const metadata = await stat(value);
    return metadata.isFile()
      ? { size: metadata.size, mtimeMs: metadata.mtimeMs }
      : undefined;
  } catch {
    return undefined;
  }
}

function cacheEntryDigest(
  entry: SecondaryHashCacheEntry | undefined,
  file: LiveFile,
  local: { size: number; mtimeMs: number } | undefined,
): string | undefined {
  if (!entry || !local) return undefined;
  if (
    entry.version !== LIVE_CACHE_VERSION ||
    entry.size !== local.size ||
    entry.mtimeMs !== local.mtimeMs ||
    entry.uncompressedSize !== file.uncompressedSize ||
    entry.compressedSize !== file.compressedSize ||
    entry.timestamp !== file.timestamp ||
    entry.signatureId !== file.signatureId ||
    entry.signature !== Buffer.from(file.signature).toString("base64")
  )
    return undefined;
  const cachedDigest = entry.sha256.toLowerCase();
  if (!/^[a-f\d]{64}$/.test(cachedDigest)) return undefined;
  return file.expectedSha256 === undefined ||
    cachedDigest === file.expectedSha256.toLowerCase()
    ? cachedDigest
    : undefined;
}

function liveCacheEntry(
  file: LiveFile,
  local: { size: number; mtimeMs: number },
  sha256: string,
): SecondaryHashCacheEntry {
  return {
    version: LIVE_CACHE_VERSION,
    size: local.size,
    mtimeMs: local.mtimeMs,
    uncompressedSize: file.uncompressedSize,
    compressedSize: file.compressedSize,
    timestamp: file.timestamp,
    sha256,
    signatureId: file.signatureId,
    signature: Buffer.from(file.signature).toString("base64"),
  };
}

function sameSecondaryCacheEntry(
  left: SecondaryHashCacheEntry | undefined,
  right: SecondaryHashCacheEntry,
): boolean {
  return (
    left?.version === right.version &&
    left.size === right.size &&
    left.mtimeMs === right.mtimeMs &&
    left.uncompressedSize === right.uncompressedSize &&
    left.compressedSize === right.compressedSize &&
    left.timestamp === right.timestamp &&
    left.sha256 === right.sha256 &&
    left.signatureId === right.signatureId &&
    left.signature === right.signature
  );
}

function sameHashCacheEntry(
  left: HashCacheEntry | undefined,
  right: HashCacheEntry,
): boolean {
  return (
    left?.size === right.size &&
    left.mtimeMs === right.mtimeMs &&
    left.hash === right.hash
  );
}

async function assertNoSymlinkPath(
  root: string,
  relative: string,
): Promise<Stats | undefined> {
  const safe = safeManifestPath(relative);
  let current = root;
  const parts = safe.split("/");
  for (let index = 0; index < parts.length; index++) {
    current = path.join(current, parts[index]);
    const isLeaf = index === parts.length - 1;
    try {
      const metadata = await lstat(current);
      if (metadata.isSymbolicLink())
        throw new Error(
          `Manifest path '${relative}' traverses a symbolic link.`,
        );
      if (isLeaf) return metadata;
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
      return undefined;
    }
  }
}

function targetPath(root: string, relative: string): string {
  return path.join(root, ...safeManifestPath(relative).split("/"));
}

async function countPendingDeleteEntries(
  gamePath: string,
  manifest: DeleteManifest,
  signal?: AbortSignal,
): Promise<number> {
  let pending = 0;
  for (const relative of [...manifest.files, ...manifest.folders]) {
    signal?.throwIfAborted();
    try {
      await lstat(targetPath(gamePath, relative));
      pending += 1;
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
    }
  }
  return pending;
}

function hashingTransform(
  expectedSize: number,
  onProgress: (downloaded: number) => void,
): Transform & { digest: () => string; downloaded: () => number } {
  const hash = createHash("sha256");
  let downloaded = 0;
  let digest: string | undefined;
  const transform = new Transform({
    transform(chunk: Buffer, _encoding, callback) {
      downloaded += chunk.length;
      if (downloaded > expectedSize) {
        callback(
          new Error(`Live file exceeded expected size ${expectedSize}.`),
        );
        return;
      }
      hash.update(chunk);
      onProgress(downloaded);
      callback(null, chunk);
    },
    flush(callback) {
      if (downloaded !== expectedSize) {
        callback(
          new Error(
            `Live file size mismatch: expected ${expectedSize}, received ${downloaded}.`,
          ),
        );
        return;
      }
      digest = hash.digest("hex");
      callback();
    },
  });
  return Object.assign(transform, {
    digest: () => digest ?? hash.copy().digest("hex"),
    downloaded: () => downloaded,
  });
}

async function downloadLiveFile(
  fetcher: typeof globalThis.fetch,
  fileRepo: URL,
  file: LiveFile,
  gamePath: string,
  fileNumber: number,
  total: number,
  signal: AbortSignal | undefined,
  onProgress: (progress: ClientPatchProgress) => void,
): Promise<string> {
  await assertNoSymlinkPath(gamePath, file.path);
  const destination = targetPath(gamePath, file.path);
  await mkdir(path.dirname(destination), { recursive: true });
  const temporary = `${destination}.live-part-${process.pid}`;
  const compressedTemporary = `${temporary}.compressed`;
  await rm(temporary, { force: true });
  await rm(compressedTemporary, { force: true });
  const url = liveFileUrl(fileRepo, file.package.rpath, file.path);
  const response = await fetcher(url, { signal, redirect: "follow" });
  if (!response.ok || !response.body)
    throw new Error(
      `Live file '${file.path}' returned HTTP ${response.status}.`,
    );

  onProgress({
    event: "started",
    file: file.path,
    fileNumber,
    total,
    contentLength: file.compressed
      ? file.compressedSize
      : file.uncompressedSize,
    stage: "Installing",
  });
  try {
    let transformer: Transform & {
      digest: () => string;
      downloaded: () => number;
    };
    if (file.compressed) {
      let compressedReceived = 0;
      const counter = new Transform({
        transform(chunk: Buffer, _encoding, callback) {
          compressedReceived += chunk.length;
          onProgress({
            event: "progress",
            file: file.path,
            downloaded: compressedReceived,
            contentLength: file.compressedSize,
          });
          callback(null, chunk);
        },
      });
      await pipeline(
        toNodeReadable(response.body),
        counter,
        createWriteStream(compressedTemporary),
      );
      if (compressedReceived !== file.compressedSize)
        throw new Error(
          `Live file '${file.path}' compressed size mismatch: expected ${file.compressedSize}, received ${compressedReceived}.`,
        );
      transformer = hashingTransform(file.uncompressedSize, () => {});
      await pipeline(
        createReadStream(compressedTemporary),
        createInflate(),
        transformer,
        createWriteStream(temporary),
      );
    } else {
      transformer = hashingTransform(file.uncompressedSize, (downloaded) =>
        onProgress({
          event: "progress",
          file: file.path,
          downloaded,
          contentLength: file.uncompressedSize,
        }),
      );
      await pipeline(
        toNodeReadable(response.body),
        transformer,
        createWriteStream(temporary),
      );
      if (transformer.downloaded() !== file.compressedSize)
        throw new Error(
          `Live file '${file.path}' compressed size mismatch: expected ${file.compressedSize}, received ${transformer.downloaded()}.`,
        );
    }

    const digest = transformer.digest();
    // expectedSha256 is also populated for an unchanged Blackthorn path
    // routed to the live CDN. Verify that path even when the live package
    // itself is marked verifyunpacked=0.
    if (file.expectedSha256 || file.package.verifyUnpacked) {
      await yieldToEventLoop();
      const expectedSha256 =
        file.expectedSha256 ?? (file.expectedSha256 = recoverLiveDigest(file));
      if (digest.toLowerCase() !== expectedSha256.toLowerCase())
        throw new Error(
          `Live file '${file.path}' failed SHA-256 signature verification.`,
        );
    }
    await rm(destination, { force: true });
    await rename(temporary, destination);
    if (file.timestamp !== undefined) {
      const timestamp = new Date(file.timestamp * 1000);
      await utimes(destination, new Date(), timestamp);
    }
    onProgress({
      event: "finished",
      file: file.path,
      fileNumber,
      total,
      contentLength: file.compressed
        ? file.compressedSize
        : file.uncompressedSize,
      success: true,
    });
    return digest;
  } catch (error) {
    onProgress({
      event: "finished",
      file: file.path,
      fileNumber,
      total,
      contentLength: file.compressed
        ? file.compressedSize
        : file.uncompressedSize,
      success: false,
    });
    throw error;
  } finally {
    await rm(temporary, { force: true });
    await rm(compressedTemporary, { force: true });
  }
}

interface LiveFileVerificationResult {
  present: boolean;
  download?: LiveFile;
  cache?: {
    key: string;
    entry: SecondaryHashCacheEntry;
  };
}

type LiveDigestResolver = (file: LiveFile) => string;

async function verifyLiveFile(
  gamePath: string,
  oldCache: SecondaryHashCache,
  file: LiveFile,
  signal?: AbortSignal,
  expectedDigest: LiveDigestResolver = recoverLiveDigest,
  hashFile: (file: string) => Promise<string> = sha256File,
): Promise<LiveFileVerificationResult> {
  signal?.throwIfAborted();
  const destination = targetPath(gamePath, file.path);
  const local = await localFileStat(destination);
  const present = local !== undefined;

  if (!local) return { present: false, download: file };
  if (
    local.size !== file.uncompressedSize ||
    !timestampMatches(local.mtimeMs, file.timestamp)
  )
    return { present, download: file };

  // The metadata check above is only a fast cache lookup gate. If there is no
  // matching cache entry, the file bytes must still be hashed and compared
  // with the digest recovered from the signed Mythic manifest. For overlapping
  // Blackthorn paths, expectedSha256 is populated from client.json even when
  // the production package has verifyunpacked=0, so those paths still get an
  // integrity check before being treated as live-owned.
  const expectedSha256 =
    file.expectedSha256 ??
    (file.package.verifyUnpacked
      ? (file.expectedSha256 = expectedDigest(file))
      : undefined);
  const cacheKey = normalizedPath(file.path);
  const cached = cacheEntryDigest(
    oldCache[cacheKey] ?? oldCache[file.path],
    file,
    local,
  );
  if (cached && local) {
    return {
      present,
      cache: {
        key: cacheKey,
        entry: liveCacheEntry(file, local, cached),
      },
    };
  }
  let digest: string;
  try {
    digest = await hashFile(destination);
  } catch {
    return { present, download: file };
  }
  signal?.throwIfAborted();
  await yieldToEventLoop();
  if (
    expectedSha256 !== undefined &&
    digest.toLowerCase() !== expectedSha256.toLowerCase()
  )
    return { present, download: file };

  return {
    present,
    cache: {
      key: cacheKey,
      entry: liveCacheEntry(file, local, digest),
    },
  };
}

interface BlackthornVerificationResult {
  missing: boolean;
  cache?: {
    key: string;
    entry: HashCacheEntry;
  };
}

async function verifyBlackthornFile(options: {
  gamePath: string;
  oldCache: HashCache;
  entry: ClientFileManifestEntry;
  hashFile: (file: string) => Promise<string>;
  signal?: AbortSignal;
}): Promise<BlackthornVerificationResult> {
  options.signal?.throwIfAborted();
  const local = await assertNoSymlinkPath(options.gamePath, options.entry.path);
  const destination = targetPath(options.gamePath, options.entry.path);
  if (!local?.isFile() || local.size !== options.entry.size)
    return { missing: true };

  const cached =
    options.oldCache[options.entry.path] ??
    options.oldCache[options.entry.path.toLowerCase()];
  if (
    cached &&
    cached.size === local.size &&
    cached.mtimeMs === local.mtimeMs &&
    cached.hash.toLowerCase() === options.entry.hash.toLowerCase()
  ) {
    return {
      missing: false,
      cache: { key: options.entry.path, entry: cached },
    };
  }

  const hash = (await options.hashFile(destination)).toLowerCase();
  options.signal?.throwIfAborted();
  if (hash !== options.entry.hash.toLowerCase()) return { missing: true };

  return {
    missing: false,
    cache: {
      key: options.entry.path,
      entry: { size: local.size, mtimeMs: local.mtimeMs, hash },
    },
  };
}

export class LiveClientUpdater {
  private readonly fetcher: typeof globalThis.fetch;
  private readonly expectedDigest: LiveDigestResolver;

  constructor(
    fetcher: typeof globalThis.fetch = globalThis.fetch,
    expectedDigest: LiveDigestResolver = recoverLiveDigest,
  ) {
    this.fetcher = fetcher;
    this.expectedDigest = expectedDigest;
  }

  async prepare(options: {
    gamePath: string;
    cachePath?: string;
    blackthornManifest: ClientFileManifestEntry[];
    deleteManifest: DeleteManifest;
    disableMapPatching?: boolean;
    signal?: AbortSignal;
    onProgress?: (progress: LiveClientVerificationProgress) => void;
    blackthornHashFile?: (file: string) => Promise<string>;
  }): Promise<LiveClientUpdatePlan> {
    options.signal?.throwIfAborted();
    options.onProgress?.({
      phase: "manifests",
      checkedFiles: 0,
      totalFiles: 0,
      currentFile: "",
    });
    const productBytes = await fetchBytes(
      this.fetcher,
      new URL(LIVE_PRODUCT_MANIFEST_URL),
      options.signal,
    );
    const product = parseLiveProductManifest(productBytes);
    const allFiles = await loadLiveFiles(this.fetcher, product, options.signal);
    const blackthornManifest = filterClientManifest(
      options.blackthornManifest,
      options.disableMapPatching,
    );
    const deleteManifest = filterDeleteManifest(
      options.deleteManifest,
      options.disableMapPatching,
    );
    const blackthornEntriesByPath = new Map(
      blackthornManifest.map((entry) => [normalizedPath(entry.path), entry]),
    );
    const deleteFilter = normalizeDeleteManifest(deleteManifest);
    const deletePendingFiles = await countPendingDeleteEntries(
      options.gamePath,
      deleteManifest,
      options.signal,
    );
    const liveFiles = [...allFiles.values()].filter((file) => {
      if (
        (options.disableMapPatching && isMapPath(file.path)) ||
        isDeletedPath(file.path, deleteFilter)
      )
        return false;

      const blackthornEntry = blackthornEntriesByPath.get(
        normalizedPath(file.path),
      );
      if (!blackthornEntry) return true;

      // Blackthorn hashes are BLAKE3, while the signed Mythic manifest
      // recovers SHA-256. Only route an overlapping path through the live CDN
      // when the pipeline supplied the matching SHA-256 for the same bytes.
      // The production live manifest sets verifyunpacked=0 for its main
      // package even though the recovered digest matches the unpacked CDN
      // payload. The explicit client.json SHA-256 is the authority for this
      // overlap, so do not reject it solely because of that package flag.
      if (!blackthornEntry.sha256) return false;
      try {
        file.expectedSha256 ??= this.expectedDigest(file);
      } catch {
        return false;
      }
      return (
        file.expectedSha256.toLowerCase() ===
        blackthornEntry.sha256.toLowerCase()
      );
    });
    const liveOwnedPaths = new Set(
      liveFiles
        .filter((file) =>
          blackthornEntriesByPath.has(normalizedPath(file.path)),
        )
        .map((file) => normalizedPath(file.path)),
    );
    const blackthornEntries = options.blackthornHashFile
      ? blackthornManifest.filter(
          (entry) => !liveOwnedPaths.has(normalizedPath(entry.path)),
        )
      : [];
    const totalVerificationFiles = liveFiles.length + blackthornEntries.length;
    let checkedFiles = 0;
    const reportVerification = (currentFile: string) =>
      options.onProgress?.({
        phase: "verifying",
        checkedFiles,
        totalFiles: totalVerificationFiles,
        currentFile,
      });
    const cachePath = options.cachePath ?? options.gamePath;
    const loadedHashCaches = await loadHashCaches(cachePath);
    const oldHashCache = options.blackthornHashFile
      ? loadedHashCaches.primary
      : undefined;
    const newHashCache: HashCache | undefined = options.blackthornHashFile
      ? {}
      : undefined;
    const oldCache = loadedHashCaches.secondary;
    const newCache: SecondaryHashCache = {};
    const downloads: LiveFile[] = [];
    const hashFile = createConcurrencyLimiter(LIVE_HASH_CONCURRENCY);
    const blackthornHashFile = options.blackthornHashFile
      ? createConcurrencyLimiter(LIVE_BLACKTHORN_HASH_CONCURRENCY)
      : undefined;
    let changedEntries = 0;
    let persistedChangedEntries = 0;
    let lastCheckpointAt = Date.now();
    let checkpointChain: Promise<void> = Promise.resolve();
    const checkpointCache = async (force = false): Promise<void> => {
      if (changedEntries === persistedChangedEntries) return;
      const dueByBatch =
        changedEntries - persistedChangedEntries >= CACHE_CHECKPOINT_BATCH_SIZE;
      const dueByTime =
        Date.now() - lastCheckpointAt >= CACHE_CHECKPOINT_INTERVAL_MS;
      if (!force && !dueByBatch && !dueByTime) return;

      persistedChangedEntries = changedEntries;
      lastCheckpointAt = Date.now();
      const snapshot = {
        primary: {
          ...(loadedHashCaches.primary ?? {}),
          ...(newHashCache ?? {}),
        },
        secondary: { ...oldCache, ...newCache },
      };
      checkpointChain = checkpointChain.then(() =>
        saveHashCacheSnapshot(cachePath, snapshot),
      );
      await checkpointChain;
    };
    const [verification, blackthornPresence] = await Promise.all([
      mapWithConcurrency(
        liveFiles,
        LIVE_VERIFY_CONCURRENCY,
        async (file) => {
          reportVerification(file.path);
          const result = await verifyLiveFile(
            options.gamePath,
            oldCache,
            file,
            options.signal,
            this.expectedDigest,
            (filePath) => hashFile(() => sha256File(filePath)),
          );
          if (result.cache) {
            newCache[result.cache.key] = result.cache.entry;
            const previous = oldCache[result.cache.key] ?? oldCache[file.path];
            if (!sameSecondaryCacheEntry(previous, result.cache.entry))
              changedEntries++;
          }
          await checkpointCache();
          checkedFiles += 1;
          reportVerification(file.path);
          return result;
        },
        options.signal,
      ),
      mapWithConcurrency(
        blackthornEntries,
        LIVE_VERIFY_CONCURRENCY,
        async (entry) => {
          reportVerification(entry.path);
          const entryPath = normalizedPath(entry.path);
          if (
            entryPath === "client.json" ||
            entryPath === "delete.json" ||
            isDeletedPath(entry.path, deleteFilter)
          ) {
            checkedFiles += 1;
            reportVerification(entry.path);
            return false;
          }
          const verification = options.blackthornHashFile
            ? await verifyBlackthornFile({
                gamePath: options.gamePath,
                oldCache: oldHashCache ?? {},
                entry,
                hashFile: (filePath) =>
                  blackthornHashFile!(() =>
                    options.blackthornHashFile!(filePath),
                  ),
                signal: options.signal,
              })
            : {
                missing:
                  (await localFileStat(
                    targetPath(options.gamePath, entry.path),
                  )) === undefined,
              };
          if (verification.cache && newHashCache) {
            newHashCache[verification.cache.key] = verification.cache.entry;
            const previous =
              oldHashCache?.[verification.cache.key] ??
              oldHashCache?.[entry.path];
            if (!sameHashCacheEntry(previous, verification.cache.entry))
              changedEntries++;
          }
          await checkpointCache();
          checkedFiles += 1;
          reportVerification(entry.path);
          return verification.missing;
        },
        options.signal,
      ),
    ]);

    await checkpointCache(true);

    let presentFiles = 0;
    for (const result of verification) {
      if (result.present) presentFiles++;
      if (result.download) downloads.push(result.download);
    }
    const blackthornMissingEntries: ClientFileManifestEntry[] = [];
    for (let index = 0; index < blackthornPresence.length; index++) {
      if (blackthornPresence[index])
        blackthornMissingEntries.push(blackthornEntries[index]!);
    }

    return {
      totalFiles: liveFiles.length,
      presentFiles,
      blackthornMissingFiles: blackthornMissingEntries.length,
      blackthornMissingEntries,
      deletePendingFiles,
      newHashCache,
      newCache,
      cacheChanged: changedEntries > 0,
      downloads,
      fileRepo: product.fileRepo,
    };
  }

  async update(
    plan: LiveClientUpdatePlan,
    options: {
      gamePath: string;
      cachePath?: string;
      signal?: AbortSignal;
      onProgress?: (progress: ClientPatchProgress) => void;
    },
  ): Promise<void> {
    const onProgress = options.onProgress ?? (() => {});
    const cachePath = options.cachePath ?? options.gamePath;
    options.signal?.throwIfAborted();
    onProgress({
      event: "download-plan",
      files: plan.downloads.length,
      totalBytes: plan.downloads.reduce(
        (total, file) =>
          total +
          (file.compressed ? file.compressedSize : file.uncompressedSize),
        0,
      ),
    });
    if (plan.downloads.length === 0) return;

    let cursor = 0;
    const workers = Array.from(
      { length: Math.min(LIVE_DOWNLOAD_CONCURRENCY, plan.downloads.length) },
      async () => {
        while (true) {
          const index = cursor++;
          const file = plan.downloads[index];
          if (!file) return;
          options.signal?.throwIfAborted();
          // verifyunpacked=0 files are intentionally not checked against the
          // live signature unless prepare() marked an overlapping
          // Blackthorn path with an explicit matching SHA-256.
          if (file.package.verifyUnpacked)
            file.expectedSha256 ??= this.expectedDigest(file);
          const digest = await downloadLiveFile(
            this.fetcher,
            plan.fileRepo,
            file,
            options.gamePath,
            index + 1,
            plan.downloads.length,
            options.signal,
            onProgress,
          );
          const local = await localFileStat(
            targetPath(options.gamePath, file.path),
          );
          if (local)
            plan.newCache[normalizedPath(file.path)] = liveCacheEntry(
              file,
              local,
              digest,
            );
        }
      },
    );
    await Promise.all(workers);
    await saveHashCaches(cachePath, {
      primary: plan.newHashCache,
      secondary: plan.newCache,
    });
  }

  async status(options: {
    gamePath: string;
    blackthornManifest: ClientFileManifestEntry[];
    deleteManifest: DeleteManifest;
    disableMapPatching?: boolean;
    signal?: AbortSignal;
    onProgress?: (progress: LiveClientVerificationProgress) => void;
    blackthornHashFile?: (file: string) => Promise<string>;
  }): Promise<LiveClientStatus> {
    await mkdir(options.gamePath, { recursive: true });
    const plan = await this.prepare(options);
    const needsLiveRepair = plan.downloads.length > 0;
    const needsInstall = needsLiveRepair;
    const needsPatching =
      plan.blackthornMissingFiles > 0 || plan.deletePendingFiles > 0;
    return {
      needsInstall,
      needsLiveRepair,
      needsPatching,
      missingFiles: plan.downloads.length,
      blackthornMissingFiles: plan.blackthornMissingFiles,
      deletePendingFiles: plan.deletePendingFiles,
      presentFiles: plan.presentFiles,
      totalFiles: plan.totalFiles,
      cachedFiles: Object.keys(plan.newCache).length,
    };
  }
}

function timestampMatches(
  mtimeMs: number,
  timestamp: number | undefined,
): boolean {
  if (timestamp === undefined) return true;
  const difference = Math.abs(Math.floor(mtimeMs / 1000) - timestamp);
  return difference === 0 || difference === 3600;
}

export async function removeClientDeleteManifest(
  gamePath: string,
  manifest: DeleteManifest,
): Promise<void> {
  await applyDeleteManifest(gamePath, manifest);
}
