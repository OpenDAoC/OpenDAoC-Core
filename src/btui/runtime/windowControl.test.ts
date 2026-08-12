import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  requestBTUIWindowAction,
  setCurrentBTUIWindowAnchor,
  subscribeBTUIWindowAction,
  WINDOW_CORNER_ANCHORS,
} from "./windowControl";

// The store only carries the request between surfaces; `isBTUIRuntime` is what
// decides whether there is a window on the other end to hear it at all.
const hostFlags = vi.hoisted(() => ({
  isBTUIRuntime: true,
  isCefInGame: false,
  isTauri: false,
}));
vi.mock("../../http/http", () => ({
  get isBTUIRuntime() {
    return hostFlags.isBTUIRuntime;
  },
  get isCefInGame() {
    return hostFlags.isCefInGame;
  },
  get isTauri() {
    return hostFlags.isTauri;
  },
}));

describe("asking another BTUI window to act on itself", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("reaches the window it names", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowAction("positiveeffects", "centerX", onRequest);

    requestBTUIWindowAction("positiveeffects", "centerX");

    expect(onRequest).toHaveBeenCalledTimes(1);
  });

  it("leaves the other window alone", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowAction("positiveeffects", "centerX", onRequest);

    requestBTUIWindowAction("negativeeffects", "centerX");

    expect(onRequest).not.toHaveBeenCalled();
  });

  // The player can drag the window away and press the button again, so this is
  // a repeatable command rather than a state that settles.
  it("asks again every time the button is pressed", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowAction("positiveeffects", "centerX", onRequest);

    requestBTUIWindowAction("positiveeffects", "centerX");
    requestBTUIWindowAction("positiveeffects", "centerX");
    requestBTUIWindowAction("positiveeffects", "centerX");

    expect(onRequest).toHaveBeenCalledTimes(3);
  });

  // localStorage outlives the game, and a request served last session must not
  // yank the window back the moment it reopens.
  it("ignores a count left over from an earlier session", () => {
    requestBTUIWindowAction("positiveeffects", "centerX");

    const onRequest = vi.fn();
    subscribeBTUIWindowAction("positiveeffects", "centerX", onRequest);

    expect(onRequest).not.toHaveBeenCalled();
  });

  it("stops asking once the window is gone", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowAction("positiveeffects", "centerX", onRequest)();

    requestBTUIWindowAction("positiveeffects", "centerX");

    expect(onRequest).not.toHaveBeenCalled();
  });

  // One window listens for several of these at once, so they have to be counted
  // apart: a reload must not also reset the window's size.
  it("keeps one window's actions apart from each other", () => {
    const onReload = vi.fn();
    const onResetSize = vi.fn();
    subscribeBTUIWindowAction("inventory", "reload", onReload);
    subscribeBTUIWindowAction("inventory", "resetSize", onResetSize);

    requestBTUIWindowAction("inventory", "reload");

    expect(onReload).toHaveBeenCalledTimes(1);
    expect(onResetSize).not.toHaveBeenCalled();
  });

  it("leaves an earlier action's count standing when another is asked for", () => {
    const onReload = vi.fn();
    requestBTUIWindowAction("inventory", "reload");
    subscribeBTUIWindowAction("inventory", "reload", onReload);

    requestBTUIWindowAction("inventory", "resetSize");

    expect(onReload).not.toHaveBeenCalled();

    requestBTUIWindowAction("inventory", "reload");

    expect(onReload).toHaveBeenCalledTimes(1);
  });
});

describe("anchoring this BTUI window", () => {
  const setWindowAnchor = vi.fn(() => true);

  beforeEach(() => {
    setWindowAnchor.mockClear();
    hostFlags.isCefInGame = true;
    (window as { btuiHost?: unknown }).btuiHost = { setWindowAnchor };
  });

  afterEach(() => {
    hostFlags.isCefInGame = false;
    delete (window as { btuiHost?: unknown }).btuiHost;
  });

  // The numbers are the contract with a native bridge that ships separately, so
  // they are pinned rather than derived from the order of the corner list.
  it.each([
    ["none", 0],
    ["topLeft", 1],
    ["topRight", 2],
    ["bottomLeft", 3],
    ["bottomRight", 4],
    ["centerX", 5],
  ] as const)("sends %s to the host as %i", (anchor, wireValue) => {
    expect(setCurrentBTUIWindowAnchor(anchor)).toBe(true);
    expect(setWindowAnchor).toHaveBeenCalledWith(wireValue);
  });

  // The grid is corners only; the horizontal centre and the off state are their
  // own rows, since neither is a corner to put in a 2×2.
  it("lists the four corners for the grid alone", () => {
    expect(WINDOW_CORNER_ANCHORS).toHaveLength(4);
    expect(WINDOW_CORNER_ANCHORS).not.toContain("none");
    expect(WINDOW_CORNER_ANCHORS).not.toContain("centerX");
  });

  // Only the bridge can move an in-game surface. Everywhere else the window is
  // a real OS window and there is nothing to tell.
  it("does nothing outside the game", () => {
    hostFlags.isCefInGame = false;

    expect(setCurrentBTUIWindowAnchor("bottomRight")).toBe(false);
    expect(setWindowAnchor).not.toHaveBeenCalled();
  });

  // The renderer and the CEF runtime are different builds on different release
  // cadences, so the binding may simply not be there yet.
  it("survives a runtime that has no anchor binding", () => {
    (window as { btuiHost?: unknown }).btuiHost = {};

    expect(setCurrentBTUIWindowAnchor("bottomRight")).toBe(false);
  });

  it("survives a host that rejects the anchor", () => {
    setWindowAnchor.mockImplementation(() => {
      throw new Error("no frame");
    });

    expect(setCurrentBTUIWindowAnchor("bottomRight")).toBe(false);
  });
});
