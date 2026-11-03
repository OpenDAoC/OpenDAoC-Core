// Bundle for Node 16 with esbuild (external:unzipper), run in Electron with
// ELECTRON_RUN_AS_NODE=1. Args: gamePath manifest seed-cache output [stride=1] [rounds=3]
// Both variants use current secure preflight; the original hasher is preserved below.
import assert from "node:assert/strict";
import { createReadStream } from "node:fs";
import { copyFile, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { performance } from "node:perf_hooks";
import { blake3 } from "@noble/hashes/blake3.js";
import { blake3File } from "../node-src/services/blake3.ts";
import { LiveClientUpdater } from "../node-src/services/live-client.ts";
import {
  HASH_CACHE_PATH,
  parseClientManifest,
} from "../node-src/services/client-patcher.ts";

const [
  gamePath,
  manifestFile,
  seedFile,
  outputFile,
  strideArg = "1",
  roundsArg = "3",
] = process.argv.slice(2);
if (!outputFile)
  throw new Error(
    "Expected gamePath manifest seed-cache output [stride] [rounds]",
  );
const stride = Number(strideArg),
  rounds = Number(roundsArg);
assert(
  Number.isInteger(stride) &&
    stride > 0 &&
    Number.isInteger(rounds) &&
    rounds > 0,
);
const manifest = parseClientManifest(
  JSON.parse(await readFile(manifestFile, "utf8")),
);
const seed = JSON.parse(await readFile(seedFile, "utf8"));
const matching = manifest.filter((e) => seed.primary[e.path]?.hash === e.hash);
const corpus = matching.filter((_, index) => index % stride === 0);
assert(corpus.length > 0);
const sizes = new Map(
  manifest.map((e) => [path.resolve(gamePath, e.path), e.size]),
);
const xml = new TextEncoder().encode(
  '<MythicMFT><product><manifestrepos><repo url="http://benchmark.invalid/" /></manifestrepos><filerepos><repo url="http://benchmark.invalid/" /></filerepos></product></MythicMFT>',
);
const fetcher = (async () => ({
  ok: true,
  arrayBuffer: async () => xml.buffer,
})) as typeof fetch;
async function originalHash(file: string): Promise<string> {
  const hash = blake3.create();
  for await (const chunk of createReadStream(file, {
    highWaterMark: 64 * 1024,
  }))
    hash.update(chunk as Buffer);
  return Buffer.from(hash.digest()).toString("hex");
}
const hashers = { original: originalHash, optimized: blake3File };
type Result = {
  scenario: string;
  implementation: string;
  round: number;
  files: number;
  hashed: number;
  bytes: number;
  missing: number;
  wallMs: number;
  cpuMs: number;
};
const results: Result[] = [];
function median(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b),
    mid = Math.floor(sorted.length / 2);
  return sorted.length % 2 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
}
function report() {
  const summaries = [...new Set(results.map((r) => r.scenario))].flatMap(
    (scenario) =>
      Object.keys(hashers).flatMap((implementation) => {
        const rows = results.filter(
          (r) => r.scenario === scenario && r.implementation === implementation,
        );
        return rows.length
          ? [
              {
                scenario,
                implementation,
                runs: rows.length,
                medianWallMs: median(rows.map((r) => r.wallMs)),
                medianCpuMs: median(rows.map((r) => r.cpuMs)),
                minWallMs: Math.min(...rows.map((r) => r.wallMs)),
                maxWallMs: Math.max(...rows.map((r) => r.wallMs)),
              },
            ]
          : [];
      }),
  );
  return {
    scope:
      "Hashing and Blackthorn preflight only; excludes startup, network, manifest loading and UI. OS filesystem cache is not flushed. Both variants use current secure parent checks.",
    versions: process.versions,
    manifestFiles: manifest.length,
    matchingFiles: matching.length,
    corpusFiles: corpus.length,
    corpusBytes: corpus.reduce((n, e) => n + e.size, 0),
    stride,
    rounds,
    results,
    summaries,
  };
}
for (let round = 0; round < rounds; round++) {
  for (const scenario of [
    "hash-corpus",
    "uncached-preflight-corpus",
    "cached-preflight-full",
  ]) {
    const entries = scenario === "cached-preflight-full" ? manifest : corpus;
    const order = (
      round % 2 ? ["optimized", "original"] : ["original", "optimized"]
    ) as (keyof typeof hashers)[];
    const pair: Result[] = [];
    for (const implementation of order) {
      const cachePath = await mkdtemp(
        path.join(os.tmpdir(), "bt-verify-bench-"),
      );
      try {
        if (scenario === "cached-preflight-full")
          await copyFile(seedFile, path.join(cachePath, HASH_CACHE_PATH));
        let hashed = 0,
          bytes = 0,
          missing = 0;
        const hashFile = async (file: string) => {
          const digest = await hashers[implementation](file);
          hashed++;
          bytes += sizes.get(path.resolve(file)) ?? 0;
          return digest;
        };
        const cpu = process.cpuUsage(),
          start = performance.now();
        if (scenario === "hash-corpus") {
          let index = 0;
          await Promise.all(
            Array.from({ length: 4 }, async () => {
              while (index < entries.length) {
                const entry = entries[index++];
                assert.equal(
                  await hashFile(path.join(gamePath, entry.path)),
                  entry.hash,
                  entry.path,
                );
              }
            }),
          );
        } else {
          const plan = await new LiveClientUpdater(fetcher).prepare({
            gamePath,
            cachePath,
            blackthornManifest: entries,
            deleteManifest: { files: [], folders: [] },
            blackthornHashFile: hashFile,
          });
          missing = plan.blackthornMissingFiles;
          if (scenario === "uncached-preflight-corpus")
            assert.equal(missing, 0);
        }
        const elapsed = performance.now() - start,
          used = process.cpuUsage(cpu);
        const result = {
          scenario,
          implementation,
          round,
          files: entries.length,
          hashed,
          bytes,
          missing,
          wallMs: elapsed,
          cpuMs: (used.user + used.system) / 1000,
        };
        results.push(result);
        pair.push(result);
        console.log(JSON.stringify(result));
        await writeFile(outputFile, JSON.stringify(report(), null, 2));
      } finally {
        await rm(cachePath, { recursive: true, force: true });
      }
    }
    for (const key of ["files", "hashed", "bytes", "missing"] as const)
      assert.equal(pair[0][key], pair[1][key], `${scenario}: ${key}`);
  }
}
console.log(JSON.stringify({ summaries: report().summaries }));
