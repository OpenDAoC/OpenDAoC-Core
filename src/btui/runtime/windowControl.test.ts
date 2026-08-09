import { beforeEach, describe, expect, it, vi } from "vitest";

import { replaceBTStoreState } from "../hooks/useBTStore";
import {
  requestBTUIWindowCenterX,
  subscribeBTUIWindowCenterX,
} from "./windowControl";

// The store only carries the request between surfaces; `isBTUIRuntime` is what
// decides whether there is a window on the other end to hear it at all.
vi.mock("../../http/http", () => ({
  isBTUIRuntime: true,
  isCefInGame: false,
  isTauri: false,
}));

describe("centring another BTUI window", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("reaches the window it names", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowCenterX("positiveeffects", onRequest);

    requestBTUIWindowCenterX("positiveeffects");

    expect(onRequest).toHaveBeenCalledTimes(1);
  });

  it("leaves the other window alone", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowCenterX("positiveeffects", onRequest);

    requestBTUIWindowCenterX("negativeeffects");

    expect(onRequest).not.toHaveBeenCalled();
  });

  // The player can drag the window away and press the button again, so this is
  // a repeatable command rather than a state that settles.
  it("asks again every time the button is pressed", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowCenterX("positiveeffects", onRequest);

    requestBTUIWindowCenterX("positiveeffects");
    requestBTUIWindowCenterX("positiveeffects");
    requestBTUIWindowCenterX("positiveeffects");

    expect(onRequest).toHaveBeenCalledTimes(3);
  });

  // localStorage outlives the game, and a request served last session must not
  // yank the window back the moment it reopens.
  it("ignores a count left over from an earlier session", () => {
    requestBTUIWindowCenterX("positiveeffects");

    const onRequest = vi.fn();
    subscribeBTUIWindowCenterX("positiveeffects", onRequest);

    expect(onRequest).not.toHaveBeenCalled();
  });

  it("stops asking once the window is gone", () => {
    const onRequest = vi.fn();
    subscribeBTUIWindowCenterX("positiveeffects", onRequest)();

    requestBTUIWindowCenterX("positiveeffects");

    expect(onRequest).not.toHaveBeenCalled();
  });
});
