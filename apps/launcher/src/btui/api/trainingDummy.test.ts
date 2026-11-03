import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const { httpGet, httpPost } = vi.hoisted(() => ({
  httpGet: vi.fn(),
  httpPost: vi.fn(),
}));
vi.mock("../../http/http", () => ({ httpGet, httpPost }));

describe("training dummy read cadence", () => {
  beforeEach(() => {
    vi.resetModules();
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "performance"] });
    httpGet.mockReset().mockResolvedValue({ success: true });
    httpPost.mockReset().mockResolvedValue({ success: true });
  });
  afterEach(() => vi.useRealTimers());

  it("spaces reads by at least five seconds across refreshes and different targets", async () => {
    const { getTrainingDummy } = await import("./trainingDummy");
    const first = getTrainingDummy("one");
    await vi.advanceTimersByTimeAsync(0);
    await first;
    const second = getTrainingDummy("one");
    const third = getTrainingDummy("two");
    await vi.advanceTimersByTimeAsync(4999);
    expect(httpGet).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    await second;
    expect(httpGet).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(4999);
    expect(httpGet).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(1);
    await third;
    expect(httpGet).toHaveBeenLastCalledWith("training-dummy?dummyId=two", {
      signal: undefined,
    });
  });

  it("keeps the five-second gap after a failed request such as a 429", async () => {
    const { getTrainingDummy } = await import("./trainingDummy");
    httpGet.mockRejectedValueOnce(new Error("429 Too Many Requests"));
    const failed = getTrainingDummy("one").catch((error) => error);
    await vi.advanceTimersByTimeAsync(0);
    expect(await failed).toBeInstanceOf(Error);
    const retry = getTrainingDummy("one");
    await vi.advanceTimersByTimeAsync(4999);
    expect(httpGet).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    await retry;
    expect(httpGet).toHaveBeenCalledTimes(2);
  });

  it("cancels queued reads without sending a request or blocking the next target", async () => {
    const { getTrainingDummy } = await import("./trainingDummy");
    const first = getTrainingDummy("one");
    await vi.advanceTimersByTimeAsync(0);
    await first;
    const controller = new AbortController();
    const cancelled = getTrainingDummy("old", controller.signal).catch(
      (error) => error,
    );
    await vi.advanceTimersByTimeAsync(1000);
    controller.abort();
    expect((await cancelled).name).toBe("AbortError");
    const next = getTrainingDummy("new");
    await vi.advanceTimersByTimeAsync(3999);
    expect(httpGet).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    await next;
    expect(httpGet).toHaveBeenLastCalledWith("training-dummy?dummyId=new", {
      signal: undefined,
    });
  });

  it("does not delay explicit settings changes or trigger an extra read", async () => {
    const { getTrainingDummy, configureTrainingDummy } = await import(
      "./trainingDummy"
    );
    const first = getTrainingDummy("one");
    await vi.advanceTimersByTimeAsync(0);
    await first;
    await configureTrainingDummy("one", "armor", "Plate");
    expect(httpPost).toHaveBeenCalledWith("training-dummy/configure", {
      dummyId: "one",
      action: "armor",
      value: "Plate",
    });
    expect(httpGet).toHaveBeenCalledTimes(1);
  });
});
