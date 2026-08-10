import { renderHook, act } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";

import { DEFAULT_MAP_SETTINGS } from "../map/mapSettings";

const EMPTY_WINDOW_OPACITY: Record<string, number> = {};

import { replaceBTStoreState } from "./useBTStore";
import { updateWindowSettings, useWindowSettings } from "./useWindowSettings";

describe("window settings", () => {
  beforeEach(() => {
    replaceBTStoreState({});
  });

  it("starts from the defaults when nothing has been saved", () => {
    const { result } = renderHook(() =>
      useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS),
    );

    expect(result.current[0]).toEqual(DEFAULT_MAP_SETTINGS);
  });

  it("keeps the settings it was not asked to change", () => {
    const { result } = renderHook(() =>
      useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS),
    );

    act(() => {
      result.current[1]({ showTownNames: false });
    });
    act(() => {
      result.current[1]({ showKeepNames: false });
    });

    expect(result.current[0].showTownNames).toBe(false);
    expect(result.current[0].showKeepNames).toBe(false);
    expect(result.current[0].showMonsterThreat).toBe(
      DEFAULT_MAP_SETTINGS.showMonsterThreat,
    );
  });

  it("carries a change to every window reading the same settings", () => {
    const mapWindow = renderHook(() =>
      useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS),
    );
    const compass = renderHook(() =>
      useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS),
    );

    act(() => {
      mapWindow.result.current[1]({ showDungeonNames: false });
    });

    expect(compass.result.current[0].showDungeonNames).toBe(false);
  });

  it("keeps each window's opacity apart from the others", () => {
    const { result } = renderHook(() =>
      useWindowSettings("windowOpacity", EMPTY_WINDOW_OPACITY),
    );

    act(() => {
      result.current[1]({ Map: 0.5 });
    });
    act(() => {
      result.current[1]({ Inventory: 0.8 });
    });

    expect(result.current[0]).toEqual({ Map: 0.5, Inventory: 0.8 });
    expect(result.current[0].Craft).toBeUndefined();
  });

  it("keeps one window's settings out of another's", () => {
    const { result } = renderHook(() =>
      useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS),
    );

    act(() => {
      updateWindowSettings("inventorySettings", { showWeaponsTab: true });
    });

    expect(result.current[0]).toEqual(DEFAULT_MAP_SETTINGS);
  });
});
