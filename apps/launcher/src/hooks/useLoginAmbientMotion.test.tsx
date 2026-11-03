import { act, renderHook } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { useLoginAmbientMotion } from "./useLoginAmbientMotion";

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

it("stops decorative work when hidden, in game, or reduced motion is requested", () => {
  let hidden = false;
  let reduced = false;
  const changes = new EventTarget();
  vi.spyOn(document, "visibilityState", "get").mockImplementation(() =>
    hidden ? "hidden" : "visible",
  );
  vi.stubGlobal("matchMedia", () => ({
    get matches() {
      return reduced;
    },
    addEventListener: changes.addEventListener.bind(changes),
    removeEventListener: changes.removeEventListener.bind(changes),
  }));
  const { result, rerender, unmount } = renderHook(
    ({ gameRunning }) => useLoginAmbientMotion(gameRunning),
    { initialProps: { gameRunning: false } },
  );
  expect(result.current).toBe(true);
  act(() => {
    hidden = true;
    document.dispatchEvent(new Event("visibilitychange"));
  });
  expect(result.current).toBe(false);
  act(() => {
    hidden = false;
    document.dispatchEvent(new Event("visibilitychange"));
  });
  expect(result.current).toBe(true);
  rerender({ gameRunning: true });
  expect(result.current).toBe(false);
  rerender({ gameRunning: false });
  expect(result.current).toBe(true);
  act(() => {
    reduced = true;
    changes.dispatchEvent(new Event("change"));
  });
  expect(result.current).toBe(false);
  act(() => {
    reduced = false;
    changes.dispatchEvent(new Event("change"));
  });
  expect(result.current).toBe(true);
  unmount();
});
