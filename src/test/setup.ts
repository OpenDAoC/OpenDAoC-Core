import "@testing-library/jest-dom/vitest";
import { afterAll, afterEach, beforeAll } from "vitest";
import { cleanup } from "@testing-library/react";
import { mockServer } from "./mocks/server";

// jsdom ships no ResizeObserver, and Headless UI measures its trigger with one
// to place an anchored drop-down. Nothing under test depends on the sizes it
// would report, only on the component mounting.
if (!("ResizeObserver" in globalThis)) {
  globalThis.ResizeObserver = class {
    observe() {}
    unobserve() {}
    disconnect() {}
  } as unknown as typeof ResizeObserver;
}

beforeAll(() => mockServer.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  cleanup();
  mockServer.resetHandlers();
  localStorage.clear();
});
afterAll(() => mockServer.close());
