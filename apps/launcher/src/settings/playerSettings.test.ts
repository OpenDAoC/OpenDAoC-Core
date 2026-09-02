import { beforeEach, describe, expect, it, vi } from "vitest";

import { replaceBTStoreState } from "../btui/hooks/useBTStore";
import {
  publishPlayerSettingChange,
  subscribePlayerSettingChanges,
} from "./playerSettings";

describe("player settings announcements", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("tells the other settings window what changed", () => {
    const heard = vi.fn();
    const unsubscribe = subscribePlayerSettingChanges(heard);

    publishPlayerSettingChange({ isTipsEnabled: false });

    expect(heard).toHaveBeenCalledWith({ isTipsEnabled: false });
    unsubscribe();
  });

  it("announces every change, including one that undoes the last", () => {
    const heard = vi.fn();
    const unsubscribe = subscribePlayerSettingChanges(heard);

    publishPlayerSettingChange({ isBtuiMenuEnabled: false });
    publishPlayerSettingChange({ isBtuiMenuEnabled: true });
    publishPlayerSettingChange({ isBtuiMenuEnabled: false });

    expect(heard).toHaveBeenCalledTimes(3);
    expect(heard).toHaveBeenLastCalledWith({ isBtuiMenuEnabled: false });
    unsubscribe();
  });

  it("does not replay a change made before the window opened", () => {
    publishPlayerSettingChange({ isHidingClientEffects: true });

    const heard = vi.fn();
    const unsubscribe = subscribePlayerSettingChanges(heard);

    expect(heard).not.toHaveBeenCalled();

    publishPlayerSettingChange({ isHidingClientEffects: false });
    expect(heard).toHaveBeenCalledWith({ isHidingClientEffects: false });
    unsubscribe();
  });

  it("stops when the window goes away", () => {
    const heard = vi.fn();
    subscribePlayerSettingChanges(heard)();

    publishPlayerSettingChange({ isTipsEnabled: true });

    expect(heard).not.toHaveBeenCalled();
  });
});
