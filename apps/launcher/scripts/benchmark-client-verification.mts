// Bundle with esbuild (platform=node, target=node16, format=esm), then run
// with ELECTRON_RUN_AS_NODE=1 to measure the shipped Electron runtime.
// Arguments: game directory, manifest JSON, seed hash-cache JSON, output JSON.
// Uses temporary caches and never changes the game installation. Network and
// official-client manifests are excluded to isolate Blackthorn verification.
import assert from "node:assert/strict";
import { copyFile, mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { performance } from "node:perf_hooks";
import { blake3File } from "../node-src/services/blake3.ts";
import { LiveClientUpdater } from "../node-src/services/live-client.ts";
import { HASH_CACHE_PATH, parseClientManifest } from "../node-src/services/client-patcher.ts";

const [gamePath, manifestFile, seedFile, outputFile] = process.argv.slice(2);
if (!outputFile) throw new Error("Expected gamePath manifestFile seedFile outputFile");
const manifest = parseClientManifest(JSON.parse(await readFile(manifestFile, "utf8")));
const seed = JSON.parse(await readFile(seedFile, "utf8"));
const matching = manifest.filter(e => seed.primary[e.path]?.hash === e.hash);
// Deterministic, distributed sample, including assets from across the manifest.
const sample = matching.filter((_, index) => index % 16 === 0);
const xml = new TextEncoder().encode('<MythicMFT><product><manifestrepos><repo url="http://benchmark.invalid/" /></manifestrepos><filerepos><repo url="http://benchmark.invalid/" /></filerepos></product></MythicMFT>');
const fetcher = (async () => ({ ok: true, arrayBuffer: async () => xml.buffer })) as typeof fetch;
const results: object[] = [];
for (let round = 0; round < 3; round++) {
  for (const scenario of ["hash-sample", "uncached-preflight-sample", "cached-preflight-full"]) {
    const entries = scenario === "cached-preflight-full" ? manifest : sample;
    const cachePath = await mkdtemp(path.join(os.tmpdir(), "bt-verify-bench-"));
    if (scenario === "cached-preflight-full") await copyFile(seedFile, path.join(cachePath, HASH_CACHE_PATH));
    let hashed = 0;
    let bytes = 0;
    const hashFile = async (file: string) => {
      const digest = await blake3File(file);
      hashed++;
      return digest;
    };
    const cpu = process.cpuUsage();
    const start = performance.now();
    let missing = 0;
    if (scenario === "hash-sample") {
      let index = 0;
      await Promise.all(Array.from({ length: 4 }, async () => {
        while (index < entries.length) {
          const entry = entries[index++];
          assert.equal(await hashFile(path.join(gamePath, entry.path)), entry.hash, entry.path);
          bytes += entry.size;
        }
      }));
    } else {
      const plan = await new LiveClientUpdater(fetcher).prepare({
        gamePath, cachePath, blackthornManifest: entries,
        deleteManifest: { files: [], folders: [] }, blackthornHashFile: hashFile,
      });
      missing = plan.blackthornMissingFiles;
      if (scenario === "uncached-preflight-sample") assert.equal(missing, 0);
    }
    const elapsed = performance.now() - start;
    const used = process.cpuUsage(cpu);
    const result = { scenario, round, files: entries.length, hashed, bytes, missing,
      wallMs: elapsed, cpuMs: (used.user + used.system) / 1000 };
    results.push(result);
    console.log(JSON.stringify(result));
    await writeFile(outputFile, JSON.stringify({ versions: process.versions, gamePath, results }, null, 2));
  }
}
