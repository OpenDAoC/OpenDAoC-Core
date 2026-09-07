import { act, renderHook } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useLoginConfig } from "./useLoginConfig";

const mocks = vi.hoisted(() => ({
  invoke: vi.fn(),
  save: vi.fn(),
}));
vi.mock("../runtime", () => ({
  invoke: mocks.invoke,
  getVersion: async () => "test",
  getCurrentWindow: vi.fn(),
  hasElectronHost: () => false,
}));
vi.mock("../runtime/fs", () => ({
  BaseDirectory: { AppConfig: 1 },
  exists: async () => true,
  readTextFile: async () =>
    JSON.stringify({ gamePath: "D:/game", uiOptions: {}, keyBindings: {} }),
}));
vi.mock("../runtime/path", () => ({ join: async (value: string) => value }));
vi.mock("../hooks/useListen", () => ({ useListen: vi.fn() }));
vi.mock("../http/http", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../http/http")>()),
  isTauri: true,
  setLauncherBtuiPresentation: vi.fn(),
}));
vi.mock("../platform", () => ({ isLinuxLauncher: () => false }));
vi.mock("../launcherConfig", () => ({
  commitConfigChange: mocks.save,
  readLauncherConfigFile: vi.fn(),
}));

describe("launcher config startup", () => {
  beforeEach(() => {
    vi.spyOn(console, "log").mockImplementation(() => {});
    vi.spyOn(console, "debug").mockImplementation(() => {});
    mocks.save.mockResolvedValue(undefined);
    mocks.invoke.mockImplementation(async (command: string) => {
      if (command === "get_exe_path")
        return "D:/launcher/BlackthornLauncher.exe";
      if (command === "get_hwid") return "test-hardware";
      if (command === "get_client_version") return new Promise(() => {});
      throw new Error(command);
    });
  });

  it("persists combined migrations once", async () => {
    const { result } = renderHook(() => useLoginConfig());
    await act(async () => {
      await result.current.initialize();
    });
    expect(mocks.save).toHaveBeenCalledTimes(1);
    expect(result.current.configLoaded).toBe(true);
    expect(mocks.invoke).toHaveBeenCalledWith("get_client_version", {
      gamePath: "D:/game",
    });
  });

  it("still rejects startup when mandatory hardware identity fails", async () => {
    mocks.invoke.mockImplementation(async (command: string) => {
      if (command === "get_exe_path")
        return "D:/launcher/BlackthornLauncher.exe";
      throw new Error("Hardware unavailable");
    });
    const { result } = renderHook(() => useLoginConfig());
    await act(async () => {
      await expect(result.current.initialize()).rejects.toThrow(
        "Hardware unavailable",
      );
    });
    expect(result.current.configLoaded).toBe(false);
  });
});
