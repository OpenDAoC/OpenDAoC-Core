import assert from "node:assert/strict";
import {
  mkdir,
  mkdtemp,
  readFile,
  rm,
  utimes,
  writeFile,
} from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import fs from "node:fs/promises";
import { syncBuiltinESMExports } from "node:module";
import {
  handleSpecSwapIni,
  resetSpecSwapStateForTests,
  waitForRecentStableFile,
} from "./spec-swap.ts";
import {
  createLauncherServiceContext,
  createLauncherServiceHandlers,
} from "../integration.ts";

const ONE = "[Quickbar]\nHotkey_0=spell-one\n[Macros]\nMacro0=one\n";
const TWO = "[Quickbar]\nHotkey_0=spell-two\n[Macros]\nMacro0=two\n";
async function fixture(t: test.TestContext) {
  resetSpecSwapStateForTests();
  const directory = await mkdtemp(
    path.join(os.tmpdir(), "bt-spec-regression-"),
  );
  t.after(() => rm(directory, { recursive: true, force: true }));
  const file = (slot?: number) =>
    path.join(directory, `Hero-5${slot ? `-${slot}` : ""}.ini`);
  await writeFile(file(), ONE);
  await writeFile(file(1), ONE);
  await writeFile(file(2), TWO);
  return {
    file,
    options: {
      directory,
      characterName: "Hero",
      previousSpecSwapId: 1,
      newSpecSwapId: 2,
      processId: 42,
      swapId: "swap-a",
      waitForStable: async () => {},
    },
  };
}

test("logout swap waits for the final client write and never calls live save/reload", async (t) => {
  const { file, options } = await fixture(t);
  const latest = ONE.replace("spell-one", "latest-spell-one");
  const calls: string[] = [];
  const request = {
    ...options,
    saveActiveIni: async () => {
      calls.push("save");
    },
    reloadActiveIni: async () => {
      calls.push("reload");
      await writeFile(file(), latest);
    },
    waitForStable: async () => {
      calls.push("logout-write");
      await writeFile(file(), latest);
    },
  };
  await handleSpecSwapIni(request);
  assert.deepEqual(calls, ["logout-write"]);
  assert.equal(await readFile(file(1), "utf8"), latest);
  assert.equal(await readFile(file(), "utf8"), TWO);
});

test("failed swap does not suppress the genuine swap back", async (t) => {
  const { file, options } = await fixture(t);
  await assert.rejects(
    handleSpecSwapIni({
      ...options,
      waitForStable: async () => {
        throw Error("logout save unavailable");
      },
    }),
  );
  await writeFile(file(), TWO);
  const result = await handleSpecSwapIni({
    ...options,
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
    swapId: "swap-b",
  });
  assert.notEqual(result.ignoredDuplicate, true);
  assert.equal(await readFile(file(), "utf8"), ONE);
  assert.equal(await readFile(file(2), "utf8"), TWO);
});

test("unavailable chat reload cannot fail a committed swap or corrupt its backup on retry", async (t) => {
  const { file, options } = await fixture(t);
  const request = {
    ...options,
    saveActiveIni: async () => {},
    reloadActiveIni: async () => {
      throw Error("no chat UI on character screen");
    },
  };
  await handleSpecSwapIni(request);
  const duplicate = await handleSpecSwapIni(request);
  assert.equal(duplicate.ignoredDuplicate, true);
  assert.equal(await readFile(file(1), "utf8"), ONE);
  assert.equal(await readFile(file(), "utf8"), TWO);
});

test("a missed intervening notification does not suppress a new swap to the same destination", async (t) => {
  const { file, options } = await fixture(t);
  await handleSpecSwapIni(options);
  await writeFile(file(), ONE); // Server switched 2 -> 1 while disconnected.
  const result = await handleSpecSwapIni({ ...options, swapId: "swap-c" });
  assert.notEqual(result.ignoredDuplicate, true);
  assert.equal(await readFile(file(), "utf8"), TWO);
  assert.equal(await readFile(file(1), "utf8"), ONE);
});

test("the server's outgoing slot is authoritative after a missed notification", async (t) => {
  const { file, options } = await fixture(t);
  await handleSpecSwapIni(options);
  await writeFile(file(), "spec-three"); // Missed 2 -> 3.
  await handleSpecSwapIni({
    ...options,
    previousSpecSwapId: 3,
    newSpecSwapId: 1,
    swapId: "swap-c",
  });
  assert.equal(await readFile(file(3), "utf8"), "spec-three");
  assert.equal(await readFile(file(2), "utf8"), TWO);
});

test("concurrent duplicate callers observe the same failure, never premature success", async (t) => {
  const { options } = await fixture(t);
  let entered!: () => void;
  const started = new Promise<void>((resolve) => {
    entered = resolve;
  });
  let fail!: (error: Error) => void;
  const gate = new Promise<void>((_, reject) => {
    fail = reject;
  });
  const request = {
    ...options,
    waitForStable: async () => {
      entered();
      await gate;
    },
  };
  const first = handleSpecSwapIni(request);
  await started;
  const second = handleSpecSwapIni(request);
  // Attach rejection observers before releasing the failing operation.
  const results = Promise.allSettled([first, second]);
  // Allow the second caller's filesystem validation to finish in the old
  // implementation, exposing its premature duplicate-success response.
  await new Promise((resolve) => setTimeout(resolve, 30));
  fail(Error("logout timed out"));
  assert.deepEqual(
    (await results).map((result) => result.status),
    ["rejected", "rejected"],
  );
});

test("an unreadable destination slot is an error, not a first-time reset", async (t) => {
  const { file, options } = await fixture(t);
  await rm(file(2));
  await mkdir(file(2));
  await assert.rejects(handleSpecSwapIni(options));
  assert.equal(await readFile(file(), "utf8"), ONE);
  assert.equal(await readFile(file(1), "utf8"), ONE);
});

test("first visit to a spec starts fresh without trying to reload a missing INI", async (t) => {
  const { file, options } = await fixture(t);
  await rm(file(2));
  const request = {
    ...options,
    saveActiveIni: async () => {},
    reloadActiveIni: async () => {
      throw Error("missing INI");
    },
  };
  const result = await handleSpecSwapIni(request);
  assert.equal(result.firstTime, true);
  await assert.rejects(readFile(file()), { code: "ENOENT" });
  assert.equal(await readFile(file(1), "utf8"), ONE);
  assert.equal((await handleSpecSwapIni(request)).ignoredDuplicate, true);
});

test("a delayed duplicate cannot replace a more recent spec's quickbars", async (t) => {
  const { file, options } = await fixture(t);
  await handleSpecSwapIni(options);
  await handleSpecSwapIni({
    ...options,
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
    swapId: "swap-b",
  });
  const result = await handleSpecSwapIni(options);
  assert.equal(result.ignoredDuplicate, true);
  assert.equal(await readFile(file(), "utf8"), ONE);
});

test("stable-file wait restarts when the logout writer changes the INI", async (t) => {
  const { file } = await fixture(t);
  let polls = 0;
  const now = Date.now();
  await utimes(file(), now / 1000, now / 1000);
  await waitForRecentStableFile(file(), {
    earliestModifiedMs: now - 1000,
    maxChecks: 10,
    waitMs: 0,
    delay: async () => {
      if (++polls === 2) {
        await writeFile(file(), TWO);
        await utimes(file(), now / 1000, (now + 1000) / 1000);
      }
    },
  });
  assert.ok(polls >= 4);
  assert.equal(await readFile(file(), "utf8"), TWO);
});

test("production handler rotates at character select without a CEF lifecycle", async (t) => {
  const { file, options } = await fixture(t);
  const context = await createLauncherServiceContext({
    executableDirectory: options.directory,
    platform: "win32",
    environment: {},
  });
  context.state.daocPid = 42;
  const handlers = createLauncherServiceHandlers(context);
  const result = await handlers.handleSpecSwapIni(
    "Hero",
    1,
    2,
    options.directory,
    "integration-swap",
  );
  assert.equal(result.ok, true);
  assert.equal(await readFile(file(), "utf8"), TWO);
  assert.equal(await readFile(file(1), "utf8"), ONE);
});

test("legacy server notifications process a new logout write after a missed swap", async (t) => {
  const { file, options } = await fixture(t);
  const request = { ...options, swapId: undefined };
  // Make the timestamp collision deterministic on Windows and Linux: the
  // same-size rewrite must be detected even when metadata looks unchanged.
  const frozen = await fs.stat(file(), { bigint: true });
  const original = fs.stat;
  const statMock = t.mock.method(
    fs,
    "stat",
    async (...args: Parameters<typeof fs.stat>) => {
      const [target, flags] = args;
      if (target === file() && flags?.bigint) return frozen;
      return original(target, flags);
    },
  );
  syncBuiltinESMExports();
  try {
    await handleSpecSwapIni(request);
    await writeFile(file(), ONE);
    const result = await handleSpecSwapIni(request);
    assert.notEqual(result.ignoredDuplicate, true);
    assert.equal(await readFile(file(), "utf8"), TWO);
  } finally {
    statMock.mock.restore();
    syncBuiltinESMExports();
  }
});

test("a failed backup replacement preserves both the active layout and existing backup", async (t) => {
  const { file, options } = await fixture(t);
  // A directory prevents rename-overwrite on every supported platform.
  await rm(file(1));
  await mkdir(file(1));
  const sentinel = path.join(file(1), "preserve.txt");
  await writeFile(sentinel, "backup must survive");
  await assert.rejects(handleSpecSwapIni(options));
  assert.equal(await readFile(file(), "utf8"), ONE);
  assert.equal(await readFile(file(2), "utf8"), TWO);
  assert.equal(await readFile(sentinel, "utf8"), "backup must survive");
  // A later retry is not treated as a duplicate of the failed operation.
  await rm(sentinel);
  await rm(file(1), { recursive: true });
  await handleSpecSwapIni(options);
  assert.equal(await readFile(file(1), "utf8"), ONE);
  assert.equal(await readFile(file(), "utf8"), TWO);
});

test("failed destination commit can be retried without overwriting the outgoing backup", async (t) => {
  const { file, options } = await fixture(t);
  const original = fs.rename;
  const renameMock = t.mock.method(
    fs,
    "rename",
    async (...args: Parameters<typeof fs.rename>) => {
      const [from, to] = args;
      if (to === file())
        throw Object.assign(Error("INI locked during replacement"), {
          code: "EPERM",
        });
      return original(from, to);
    },
  );
  syncBuiltinESMExports();
  try {
    await assert.rejects(handleSpecSwapIni(options), /INI locked/);
    assert.equal(await readFile(file(), "utf8"), ONE);
    assert.equal(await readFile(file(1), "utf8"), ONE);
    assert.equal(await readFile(file(2), "utf8"), TWO);
  } finally {
    renameMock.mock.restore();
    syncBuiltinESMExports();
  }
  await handleSpecSwapIni(options);
  assert.equal(await readFile(file(), "utf8"), TWO);
  assert.equal(await readFile(file(1), "utf8"), ONE);
});

test("removing an unavailable spell in spec 2 does not remove it from spec 1", async (t) => {
  const { file, options } = await fixture(t);
  await handleSpecSwapIni(options);
  assert.equal(await readFile(file(), "utf8"), TWO);
  const editedTwo = TWO.replace("spell-two", "empty");
  await writeFile(file(), editedTwo);
  await handleSpecSwapIni({
    ...options,
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
    swapId: "swap-b",
  });
  assert.equal(await readFile(file(), "utf8"), ONE);
  await handleSpecSwapIni({ ...options, swapId: "swap-c" });
  assert.equal(await readFile(file(), "utf8"), editedTwo);
  assert.equal(await readFile(file(1), "utf8"), ONE);
});
