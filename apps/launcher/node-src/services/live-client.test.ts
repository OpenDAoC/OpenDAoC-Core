import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import {
  mkdir,
  mkdtemp,
  readFile,
  rename,
  rm,
  symlink,
  writeFile,
} from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { deflateSync } from "node:zlib";
import {
  LIVE_SIGNATURE_ID,
  LiveClientUpdater,
  deserializeLiveClientUpdatePlan,
  liveFileUrl,
  parseLiveFileManifest,
  parseLiveProductManifest,
  recoverLiveDigest,
  serializeLiveClientUpdatePlan,
} from "./live-client.ts";
import {
  HASH_CACHE_PATH,
  loadHashCache,
  loadSecondaryHashCache,
  type ClientPatchProgress,
} from "./client-patcher.ts";

function sha256(value: string): string {
  return createHash("sha256").update(value).digest("hex");
}

test("live CDN URLs reproduce the Mythic path hash", () => {
  const repo = new URL(
    "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/",
  );
  assert.equal(
    liveFileUrl(repo, "base", "game.dll").toString(),
    "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/0a3974a404406bd3",
  );
  assert.equal(
    liveFileUrl(repo, "base", "items/B_Shield_LBlock.NIF").toString(),
    "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/5961131281c9463b",
  );
  assert.equal(
    liveFileUrl(
      repo,
      "base",
      "effects/sfx_epic_friar_staff&crush.nif",
    ).toString(),
    "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/c36ae6fd51347317",
  );
});

test("live XML parsers preserve repositories, package stages, and entities", () => {
  const product = parseLiveProductManifest(`
    <MythicMFT><product>
      <manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos>
      <filerepos><repo url="http://example.test/files/" /></filerepos>
      <stages><stage name="notes" verifyunpacked="0"><packages>
        <package rpath="notes"><manifest n="pkg.mft" /></package>
      </packages></stage></stages>
    </product></MythicMFT>
  `);
  assert.equal(product.packages[0]?.rpath, "notes");
  assert.equal(product.packages[0]?.verifyUnpacked, false);

  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const file = parseLiveFileManifest(
    `<MythicMFT><files><f n="effects/sfx&amp;crush.nif" ul="10"><sig id="30" v="${signature}" /></f></files></MythicMFT>`,
    product.packages[0]!,
  );
  assert.equal(file[0]?.path, "effects/sfx&crush.nif");
  assert.equal(file[0]?.signatureId, LIVE_SIGNATURE_ID);
});

test("official RSA signatures recover the expected SHA-256 digest", () => {
  const signature = Buffer.from(
    "AIDldoR6QjSFefGSP2X1Ep5mYJHoTCq+jLi6sGDmnichELZQavlxXLBz+Jmzv9xXZRl7ABfJyEDanHcaJH6prldHVdK6yOP+/onRCU3WDsw8FA6DrCWWRTeg7ng8FynEyTbUGaUSJYXNnlSr7HyyhaGTLGScVWXKJ9ReT9fcw6caNw==",
    "base64",
  );
  assert.equal(
    recoverLiveDigest({
      path: "notes/english/patcher.css",
      signatureId: LIVE_SIGNATURE_ID,
      signature,
    }),
    "1d9ee3128cf101c2385ddad736875b354bd8b5de35ee2e89e6a227d39b27d862",
  );
});

test("live preflight detects an invalid already-present official file", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-preflight-"));
  await writeFile(path.join(root, "game.dll"), "local file");
  const signature = Buffer.from(
    "AIDldoR6QjSFefGSP2X1Ep5mYJHoTCq+jLi6sGDmnichELZQavlxXLBz+Jmzv9xXZRl7ABfJyEDanHcaJH6prldHVdK6yOP+/onRCU3WDsw8FA6DrCWWRTeg7ng8FynEyTbUGaUSJYXNnlSr7HyyhaGTLGScVWXKJ9ReT9fcw6caNw==",
    "base64",
  ).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="1"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="game.dll" ul="a"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    throw new Error(`Unexpected request ${url}`);
  };
  const plan = await new LiveClientUpdater(fetcher).prepare({
    gamePath: root,
    blackthornManifest: [],
    deleteManifest: { files: [], folders: [] },
  });
  assert.equal(plan.totalFiles, 1);
  assert.equal(plan.presentFiles, 1);
  assert.deepEqual(
    plan.downloads.map((file) => file.path),
    ["game.dll"],
  );
});

test("live preflight excludes Blackthorn-owned overlapping paths", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-overlap-"));
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="blackthorn.dll" ul="a"><sig id="30" v="${signature}" /></f><f n="live.dll" ul="a"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    throw new Error(`Unexpected request ${url}`);
  };

  const plan = await new LiveClientUpdater(fetcher).prepare({
    gamePath: root,
    blackthornManifest: [
      {
        path: "BLACKTHORN.DLL",
        hash: "0".repeat(64),
        sha256: "f".repeat(64),
        size: 10,
      },
    ],
    deleteManifest: { files: [], folders: [] },
    blackthornHashFile: async () => "0".repeat(64),
  });

  assert.equal(plan.totalFiles, 1);
  assert.equal(plan.blackthornMissingFiles, 1);
  assert.equal(plan.presentFiles, 0);
  assert.deepEqual(
    plan.blackthornMissingEntries?.map((entry) => entry.path),
    ["BLACKTHORN.DLL"],
  );
  assert.deepEqual(
    plan.downloads.map((file) => file.path),
    ["live.dll"],
  );
});

test("live preflight uses the live CDN for an unchanged Blackthorn path", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-shared-"));
  const liveContent = "live";
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="official" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="blackthorn.dll" ul="${liveContent.length.toString(16)}"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    if (url.includes("/base/unpacked/")) return new Response(liveContent);
    throw new Error(`Unexpected request ${url}`);
  };

  const plan = await new LiveClientUpdater(fetcher, () =>
    sha256(liveContent),
  ).prepare({
    gamePath: root,
    blackthornManifest: [
      {
        path: "BLACKTHORN.DLL",
        hash: "0".repeat(64),
        sha256: sha256(liveContent),
        size: liveContent.length,
      },
    ],
    deleteManifest: { files: [], folders: [] },
  });

  assert.equal(plan.totalFiles, 1);
  assert.equal(plan.blackthornMissingFiles, 0);
  assert.deepEqual(
    plan.downloads.map((file) => file.path),
    ["blackthorn.dll"],
  );

  await new LiveClientUpdater(fetcher, () => sha256(liveContent)).update(plan, {
    gamePath: root,
  });
  assert.equal(
    await readFile(path.join(root, "blackthorn.dll"), "utf8"),
    liveContent,
  );
});

test("live repair skips ui/maps while still repairing other files", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-maps-"));
  await mkdir(path.join(root, "ui", "maps"), { recursive: true });
  await writeFile(path.join(root, "ui", "maps", "keep.map"), "keep");
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="ui/maps/new.map" ul="3"><sig id="30" v="${signature}" /></f><f n="live.dll" ul="4"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    if (url.includes("/base/unpacked/")) return new Response("live");
    throw new Error(`Unexpected request ${url}`);
  };

  const updater = new LiveClientUpdater(fetcher, () => sha256("live"));
  const plan = await updater.prepare({
    gamePath: root,
    blackthornManifest: [],
    deleteManifest: { files: [], folders: [] },
    disableMapPatching: true,
  });
  assert.equal(plan.totalFiles, 1);
  assert.deepEqual(
    plan.downloads.map((file) => file.path),
    ["live.dll"],
  );
  await updater.update(plan, { gamePath: root });

  assert.equal(
    await readFile(path.join(root, "ui", "maps", "keep.map"), "utf8"),
    "keep",
  );
  await assert.rejects(() =>
    readFile(path.join(root, "ui", "maps", "new.map")),
  );
  assert.equal(await readFile(path.join(root, "live.dll"), "utf8"), "live");
});

test("live status ignores Blackthorn-only missing files", async () => {
  const root = await mkdtemp(
    path.join(os.tmpdir(), "bt-live-blackthorn-only-"),
  );
  await writeFile(path.join(root, "live.dll"), "x".repeat(10));
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="live.dll" ul="a"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    throw new Error(`Unexpected request ${url}`);
  };

  const status = await new LiveClientUpdater(fetcher, () =>
    sha256("x".repeat(10)),
  ).status({
    gamePath: root,
    blackthornManifest: [
      { path: "blackthorn.dll", hash: "0".repeat(64), size: 10 },
    ],
    deleteManifest: { files: [], folders: [] },
    blackthornHashFile: async () => sha256("x".repeat(10)),
  });

  assert.equal(status.missingFiles, 0);
  assert.equal(status.blackthornMissingFiles, 1);
  assert.equal(status.needsPatching, true);
  assert.equal(status.needsInstall, false);
  assert.equal(status.needsLiveRepair, false);
  assert.equal(status.cachedFiles, 1);
  assert.equal(
    (await loadSecondaryHashCache(root))["live.dll"]?.sha256,
    sha256("x".repeat(10)),
  );
});

test("live preflight does not trust the cache after an official file is deleted", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-deleted-cache-"));
  const cachePath = path.join(root, "launcher-cache");
  const filePath = path.join(root, "live.dll");
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  await writeFile(filePath, "live");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="live.dll" ul="4"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    throw new Error(`Unexpected request ${url}`);
  };
  const updater = new LiveClientUpdater(fetcher);
  const options = {
    gamePath: root,
    cachePath,
    blackthornManifest: [],
    deleteManifest: { files: [], folders: [] },
  };

  const first = await updater.prepare(options);
  assert.deepEqual(first.downloads, []);
  await rm(filePath);

  const second = await updater.prepare(options);
  assert.deepEqual(
    second.downloads.map((file) => file.path),
    ["live.dll"],
  );
});

test("Blackthorn preflight checks leaves and rechecks parent links on each scan", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-preflight-links-"));
  const assets = path.join(root, "assets");
  await mkdir(assets);
  await writeFile(path.join(assets, "a.bin"), "a");
  await writeFile(path.join(assets, "b.bin"), "b");
  await mkdir(path.join(assets, "directory.bin"));
  const fetcher = (async () =>
    new Response(
      '<MythicMFT><product><manifestrepos><repo url="http://example.test/" /></manifestrepos><filerepos><repo url="http://example.test/" /></filerepos></product></MythicMFT>',
    )) as typeof fetch;
  const updater = new LiveClientUpdater(fetcher);
  const options = {
    gamePath: root,
    blackthornManifest: ["a.bin", "b.bin", "missing.bin", "directory.bin"].map(
      (name) => ({
        path: `assets/${name}`,
        size: 1,
        hash: sha256(name[0]),
      }),
    ),
    deleteManifest: { files: [], folders: [] },
    blackthornHashFile: async (file: string) =>
      sha256(await readFile(file, "utf8")),
  };
  try {
    assert.equal((await updater.prepare(options)).blackthornMissingFiles, 2);
    await rename(assets, path.join(root, "original"));
    await symlink(path.join(root, "original"), assets, "junction");
    await assert.rejects(updater.prepare(options), /symbolic link/);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("Blackthorn preflight rejects a parent replaced by a junction during the scan", async () => {
  const root = await mkdtemp(
    path.join(os.tmpdir(), "bt-preflight-in-scan-link-"),
  );
  const assets = path.join(root, "assets");
  await mkdir(assets);
  const names = Array.from({ length: 96 }, (_, i) => `file-${i}.bin`);
  await Promise.all(
    names.map((name) => writeFile(path.join(assets, name), "x")),
  );
  let replacement: Promise<void> | undefined;
  const fetcher = (async () =>
    new Response(
      '<MythicMFT><product><manifestrepos><repo url="http://example.test/" /></manifestrepos><filerepos><repo url="http://example.test/" /></filerepos></product></MythicMFT>',
    )) as typeof fetch;
  try {
    await assert.rejects(
      new LiveClientUpdater(fetcher).prepare({
        gamePath: root,
        blackthornManifest: names.map((name) => ({
          path: `assets/${name}`,
          size: 1,
          hash: sha256("x"),
        })),
        deleteManifest: { files: [], folders: [] },
        blackthornHashFile: async () => {
          replacement ??= (async () => {
            await rename(assets, path.join(root, "original"));
            await symlink(path.join(root, "original"), assets, "junction");
          })();
          await replacement;
          return sha256("x");
        },
      }),
      /symbolic link/,
    );
  } finally {
    await replacement;
    await rm(root, { recursive: true, force: true });
  }
});

test("live preflight populates and reuses the primary client hash cache", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-primary-cache-"));
  const content = "cached";
  await writeFile(path.join(root, "blackthorn.dll"), content);
  const expectedHash = "a".repeat(64);
  let hashCalls = 0;
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response("<MythicMFT></MythicMFT>");
    throw new Error(`Unexpected request ${url}`);
  };
  const updater = new LiveClientUpdater(fetcher, () => sha256(content));
  const options = {
    gamePath: root,
    blackthornManifest: [
      { path: "blackthorn.dll", hash: expectedHash, size: content.length },
    ],
    deleteManifest: { files: [], folders: [] },
    blackthornHashFile: async () => {
      hashCalls++;
      return expectedHash;
    },
  };

  const first = await updater.status(options);
  assert.equal(first.blackthornMissingFiles, 0);
  assert.equal(hashCalls, 1);
  assert.equal(
    (await loadHashCache(root))["blackthorn.dll"]?.hash,
    expectedHash,
  );

  const second = await updater.status(options);
  assert.equal(second.blackthornMissingFiles, 0);
  assert.equal(hashCalls, 1);
});

test("live preflight excludes files and folders listed by delete.json", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-delete-filter-"));
  await writeFile(path.join(root, "deleted.dll"), "obsolete");
  await mkdir(path.join(root, "old"));
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="deleted.dll" ul="a"><sig id="30" v="${signature}" /></f><f n="old/live.dll" ul="a"><sig id="30" v="${signature}" /></f><f n="current.dll" ul="a"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    throw new Error(`Unexpected request ${url}`);
  };

  const plan = await new LiveClientUpdater(fetcher).prepare({
    gamePath: root,
    blackthornManifest: [],
    deleteManifest: {
      files: ["deleted.dll"],
      folders: ["old"],
    },
  });

  assert.equal(plan.totalFiles, 1);
  assert.equal(plan.presentFiles, 0);
  assert.equal(plan.deletePendingFiles, 2);
  assert.deepEqual(
    plan.downloads.map((file) => file.path),
    ["current.dll"],
  );
});

test("live manifest trees are cached for repeated preflight checks", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-cache-"));
  let productRequests = 0;
  let packageRequests = 0;
  let fileManifestRequests = 0;
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod")) {
      productRequests++;
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    }
    if (url.endsWith("/base/pkg.mft")) {
      packageRequests++;
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    }
    if (url.endsWith("/base/files.mft")) {
      fileManifestRequests++;
      return new Response("<MythicMFT></MythicMFT>");
    }
    throw new Error(`Unexpected request ${url}`);
  };

  const updater = new LiveClientUpdater(fetcher);
  const options = {
    gamePath: root,
    blackthornManifest: [],
    deleteManifest: { files: [], folders: [] },
  };
  await updater.prepare(options);
  await updater.prepare(options);

  assert.equal(productRequests, 2);
  assert.equal(packageRequests, 1);
  assert.equal(fileManifestRequests, 1);
});

test("live update decompresses compressed Mythic payloads before installing", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-compressed-"));
  const content = Buffer.from("compressed");
  const compressed = deflateSync(content);
  const signature = Buffer.concat([
    Buffer.from([0, 127]),
    Buffer.alloc(127),
  ]).toString("base64");
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="notes" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="compressed.dll" ul="${content.length.toString(16)}" cl="${compressed.length.toString(16)}" ct="1"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    if (url.includes("/base/unpacked/")) return new Response(compressed);
    throw new Error(`Unexpected request ${url}`);
  };

  const updater = new LiveClientUpdater(fetcher, () =>
    sha256(content.toString()),
  );
  const cachePath = path.join(root, "launcher-cache");
  const progress: ClientPatchProgress[] = [];
  const plan = await updater.prepare({
    gamePath: root,
    cachePath,
    blackthornManifest: [],
    deleteManifest: { files: [], folders: [] },
  });
  const resumedPlan = deserializeLiveClientUpdatePlan(
    serializeLiveClientUpdatePlan(plan),
  );
  assert.equal(resumedPlan.downloads[0]?.path, "compressed.dll");
  assert.deepEqual(
    [...(resumedPlan.downloads[0]?.signature ?? [])],
    [...(plan.downloads[0]?.signature ?? [])],
  );
  await updater.update(resumedPlan, {
    gamePath: root,
    cachePath,
    onProgress: (event) => progress.push(event),
  });

  assert.deepEqual(
    [...(await readFile(path.join(root, "compressed.dll")))],
    [...content],
  );
  assert.deepEqual(
    progress.find((event) => event.event === "download-plan"),
    { event: "download-plan", files: 1, totalBytes: compressed.length },
  );
  assert.deepEqual(
    progress.find((event) => event.event === "started"),
    {
      event: "started",
      file: "compressed.dll",
      fileNumber: 1,
      total: 1,
      contentLength: compressed.length,
      stage: "Installing",
    },
  );
  assert.deepEqual(
    progress.find((event) => event.event === "finished"),
    {
      event: "finished",
      file: "compressed.dll",
      fileNumber: 1,
      total: 1,
      contentLength: compressed.length,
      success: true,
    },
  );
  assert.ok(
    progress.some(
      (event) =>
        event.event === "progress" &&
        event.downloaded === compressed.length &&
        event.contentLength === compressed.length,
    ),
  );
  await assert.rejects(() => readFile(path.join(root, HASH_CACHE_PATH)), {
    code: "ENOENT",
  });
  assert.deepEqual(Object.keys(await loadSecondaryHashCache(cachePath)), [
    "compressed.dll",
  ]);
});
