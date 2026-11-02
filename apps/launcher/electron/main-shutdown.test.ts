import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import vm from "node:vm";
import ts from "typescript";

// Exercise the real before-quit handler without starting Electron or its native
// services. In particular, model a surviving BTUI window that cancels app.quit.
const source = readFileSync(new URL("./main.ts", import.meta.url), "utf8");
const start = source.indexOf('app.on("before-quit",');
const end = source.indexOf('app.on("second-instance",', start);
assert(start >= 0 && end > start);
const handlerSource = ts.transpileModule(source.slice(start, end), {
  compilerOptions: { target: ts.ScriptTarget.ES2022 },
}).outputText;

function createShutdownHarness(cleanup: Promise<void>) {
  let handler: (event: { preventDefault(): void }) => void;
  let timeout: () => void;
  const exits: number[] = [];
  let quitAttempts = 0;
  let cleanupCalls = 0;
  const context = vm.createContext({
    app: {
      on(_name: string, callback: typeof handler) {
        handler = callback;
      },
      quit() {
        // Electron emits before-quit again, but a window vetoes its close.
        quitAttempts++;
        handler({ preventDefault() {} });
      },
      exit(code: number) {
        exits.push(code);
      },
    },
    isElevatedClientWorker: false,
    appQuitRequested: false,
    shutdownComplete: false,
    shutdownPromise: undefined,
    livePreflightControllers: new Map(),
    clientOperationControllers: new Set(),
    stopPlayerPositionReader() {},
    isUpdateQuitRequested: () => false,
    flushCompanionWindowStates: async () => {
      cleanupCalls++;
      await cleanup;
    },
    discordPresence: { shutdown: async () => {} },
    gracefulShutdownTimeoutMs: 5_000,
    setTimeout(callback: () => void) {
      timeout = callback;
    },
    console: { warn() {} },
  });
  for (const name of source.slice(start, end).matchAll(/\b(stop\w+)\?\./g))
    context[name[1]] = undefined;
  for (const name of ["cefLifecycle", "cefRealtimeRelay", "cefUiServer"])
    context[name] = undefined;
  vm.runInContext(handlerSource, context);
  return {
    exits,
    requestQuit() {
      let prevented = false;
      handler({
        preventDefault: () => {
          prevented = true;
        },
      });
      assert.equal(prevented, true);
    },
    finish: async () => {
      await context.shutdownPromise;
    },
    fireTimeout: () => timeout(),
    get quitAttempts() {
      return quitAttempts;
    },
    get cleanupCalls() {
      return cleanupCalls;
    },
  };
}

test("Quit exits after cleanup even when a surviving game window would veto close", async () => {
  let resolveCleanup!: () => void;
  const harness = createShutdownHarness(
    new Promise<void>((resolve) => {
      resolveCleanup = resolve;
    }),
  );
  harness.requestQuit();
  harness.requestQuit();
  assert.deepEqual(harness.exits, []);
  assert.equal(harness.cleanupCalls, 1);
  resolveCleanup();
  await harness.finish();
  assert.deepEqual(harness.exits, [0]);
  assert.equal(harness.quitAttempts, 0);
});

test("Quit still exits when graceful cleanup times out", async () => {
  const harness = createShutdownHarness(new Promise<void>(() => {}));
  harness.requestQuit();
  harness.fireTimeout();
  await harness.finish();
  assert.deepEqual(harness.exits, [0]);
  assert.equal(harness.quitAttempts, 0);
});
