import { describe, expect, it, vi } from "vitest";
import { loginStep } from "./loginStep";

describe("loginStep", () => {
  it("releases login when a service ignores cancellation, without continuing on late completion", async () => {
    const controller = new AbortController();
    let complete!: () => void;
    const service = new Promise<void>((resolve) => {
      complete = resolve;
    });
    const loggedIn = vi.fn();
    const result = loginStep(controller.signal, () => service).then(loggedIn);
    const assertion = expect(result).rejects.toThrow("Login timed out");
    await Promise.resolve();
    controller.abort(new Error("Login timed out"));
    await assertion;
    complete();
    await Promise.resolve();
    expect(loggedIn).not.toHaveBeenCalled();
  });

  it("does not start another stage after the login deadline", async () => {
    const controller = new AbortController();
    controller.abort(new Error("Login timed out"));
    const nextStage = vi.fn();
    await expect(loginStep(controller.signal, nextStage)).rejects.toThrow(
      "Login timed out",
    );
    expect(nextStage).not.toHaveBeenCalled();
  });

  it("returns successful results and removes its abort listener", async () => {
    const controller = new AbortController();
    const remove = vi.spyOn(controller.signal, "removeEventListener");
    await expect(
      loginStep(controller.signal, async () => "ready"),
    ).resolves.toBe("ready");
    expect(remove).toHaveBeenCalledWith("abort", expect.any(Function));
  });

  it("preserves service failures", async () => {
    const controller = new AbortController();
    await expect(
      loginStep(controller.signal, async () => {
        throw new Error("Connection failed");
      }),
    ).rejects.toThrow("Connection failed");
  });
});
