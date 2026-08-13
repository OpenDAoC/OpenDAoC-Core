import { beforeEach, describe, expect, it, vi } from "vitest";

import {
  AUTO_OPEN_STORE_KEY,
  subscribeAutoOpenVisibility,
} from "./autoOpenWindows";
import { replaceBTStoreState, setBTStoreState } from "./hooks/useBTStore";

const publish = (id: string, enabled: boolean) =>
  setBTStoreState((state) => ({
    [AUTO_OPEN_STORE_KEY]: {
      ...((state[AUTO_OPEN_STORE_KEY] as Record<string, boolean>) ?? {}),
      [id]: enabled,
    },
  }));

describe("auto-open window visibility", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  // The settings window and the effect windows are separate surfaces, and in
  // CEF only the window itself can put itself away.
  it("reports a toggle to the window it names", () => {
    const onChange = vi.fn();
    subscribeAutoOpenVisibility("positiveeffects", onChange);

    publish("positiveeffects", false);

    expect(onChange).toHaveBeenCalledWith(false);
  });

  it("leaves the other effect window alone", () => {
    const onChange = vi.fn();
    subscribeAutoOpenVisibility("positiveeffects", onChange);

    publish("negativeeffects", false);

    expect(onChange).not.toHaveBeenCalled();
  });

  // A window comes up either from the toggle that just turned it on or from the
  // login path, and neither wants it closing itself as it opens.
  it("ignores a value already standing when the window opens", () => {
    publish("positiveeffects", false);

    const onChange = vi.fn();
    subscribeAutoOpenVisibility("positiveeffects", onChange);

    expect(onChange).not.toHaveBeenCalled();
  });

  it("stops reporting once the window is gone", () => {
    const onChange = vi.fn();
    subscribeAutoOpenVisibility("positiveeffects", onChange)();

    publish("positiveeffects", false);

    expect(onChange).not.toHaveBeenCalled();
  });
});
