import { expect, test, type Page } from "@playwright/test";
import { applyPatches, enablePatches, type Patch } from "immer";

enablePatches();

test("main-authoritative BTStore synchronizes separate BTUI windows", async ({
  browser,
}, testInfo) => {
  test.setTimeout(120_000);
  let state: Record<string, unknown> = {};
  let revision = 0;
  const sessionId = "playwright-authority";
  const pages = new Set<Page>();
  const context = await browser.newContext();

  await context.exposeBinding("__btInvoke", async ({ page }, request) => {
    pages.add(page);
    const call = request as {
      command?: string;
      args?: { patches?: Patch[] };
    };
    if (call.command === "bt_store_get") {
      return { kind: "bt-store-snapshot", sessionId, revision, state };
    }
    if (call.command === "bt_store_apply") {
      const patches = call.args?.patches ?? [];
      state = applyPatches(state, patches);
      revision += 1;
      const update = {
        kind: "bt-store-update",
        sessionId,
        revision,
        patches,
      };
      const snapshot = {
        kind: "bt-store-snapshot",
        sessionId,
        revision,
        state,
      };
      setTimeout(() => {
        for (const target of pages) {
          void target
            .evaluate(
              (value) =>
                (
                  window as unknown as { __btDeliver(value: unknown): void }
                ).__btDeliver(value),
              update,
            )
            .catch(() => {});
        }
      }, 0);
      return snapshot;
    }
    if (call.command === "get_config") return { uiOptions: {} };
    return null;
  });

  await context.addInitScript(() => {
    localStorage.setItem("bt_icon_version", "old");
    const handlers = new Map<string, Set<(event: unknown) => void>>();
    const testWindow = window as unknown as {
      __btInvoke(request: unknown): Promise<unknown>;
      __btDeliver(update: unknown): void;
      blackthorn: Record<string, unknown>;
    };
    const noop = async () => {};
    testWindow.__btDeliver = (update) => {
      for (const handler of handlers.get("bt-store-update") ?? []) {
        handler({ event: "bt-store-update", payload: update });
      }
    };
    testWindow.blackthorn = {
      invoke: (command: string, args?: Record<string, unknown>) =>
        testWindow.__btInvoke({ command, args }),
      events: {
        listen: async (name: string, handler: (event: unknown) => void) => {
          let listeners = handlers.get(name);
          if (!listeners) handlers.set(name, (listeners = new Set()));
          listeners.add(handler);
          return () => listeners?.delete(handler);
        },
        emit: noop,
      },
      window: {
        label: "test",
        close: noop,
        minimize: noop,
        maximize: noop,
        unmaximize: noop,
        toggleMaximize: noop,
        startDragging: noop,
        show: noop,
        hide: noop,
        setFocus: noop,
        isFocused: async () => true,
        destroy: noop,
        setSize: noop,
        setPosition: noop,
        setIgnoreCursorEvents: noop,
        scaleFactor: async () => 1,
        outerPosition: async () => ({ x: 0, y: 0 }),
        outerSize: async () => ({ width: 900, height: 700 }),
        onCloseRequested: async () => noop,
        onMoved: async () => noop,
        onResized: async () => noop,
        onFocusChanged: async () => noop,
      },
      app: {
        getVersion: async () => "test",
        cefEnabled: () => true,
        platform: () => "windows",
      },
      updater: {
        check: async () => ({ status: "idle" }),
        download: async () => ({ status: "idle" }),
        getState: async () => ({ status: "idle" }),
        onEvent: () => noop,
      },
    };
  });

  const map = await context.newPage();
  const craft = await context.newPage();
  pages.add(map);
  pages.add(craft);
  await map.setViewportSize({ width: 976, height: 641 });
  await craft.setViewportSize({ width: 840, height: 572 });

  await map.goto("/btui/map?mock=1&btuiHost=cef", { waitUntil: "commit" });
  await craft.goto("/btui/craft?mock=1&btuiHost=cef", {
    waitUntil: "commit",
  });

  await expect(map.getByTestId("shared-btstore-counter")).toBeVisible({
    timeout: 60_000,
  });
  await expect(craft.getByTestId("shared-btstore-counter")).toBeVisible({
    timeout: 60_000,
  });

  await map
    .getByRole("button", { name: "Increment shared BTStore counter" })
    .click();
  await expect(craft.getByText("Shared counter: 1")).toBeVisible();

  await craft
    .getByRole("button", { name: "Increment shared BTStore counter" })
    .click();
  await expect(map.getByText("Shared counter: 2")).toBeVisible();

  await map.screenshot({ path: testInfo.outputPath("map-counter.png") });
  await craft.screenshot({ path: testInfo.outputPath("craft-counter.png") });
  await context.close();
});
