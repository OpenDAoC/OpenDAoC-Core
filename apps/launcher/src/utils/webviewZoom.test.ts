import { beforeEach, describe, expect, it, vi } from "vitest";

const invoke = vi.fn((command: string, _args?: Record<string, unknown>) =>
  Promise.resolve(
    command === "get_windows_text_scale_factor" ? 1.42 : undefined,
  ),
);

vi.mock("../runtime", () => ({
  invoke: (command: string, args?: Record<string, unknown>) =>
    args === undefined ? invoke(command) : invoke(command, args),
}));

vi.mock("../http/http", () => ({
  isTauri: true,
}));

const { lockLauncherTextScaling } = await import("./webviewZoom");

describe("launcher webview scaling", () => {
  beforeEach(() => {
    invoke.mockClear();
  });

  it("compensates the Windows accessibility text scale", async () => {
    lockLauncherTextScaling();

    await vi.waitFor(() =>
      expect(invoke).toHaveBeenCalledWith("get_windows_text_scale_factor"),
    );
    await vi.waitFor(() => {
      const zoomCall = invoke.mock.calls.find(
        ([command]) => command === "runtime_webview_set_zoom",
      );
      expect(zoomCall?.[1]).toEqual({ scaleFactor: 1 / 1.42 });
    });
  });
});
