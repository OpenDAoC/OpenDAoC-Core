import { act, renderHook, cleanup } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  createChatLink,
  insertChatLink,
  openChatLink,
  resolveChatLink,
} from "../chat-links/api";
import {
  getNativeChatItem,
  useNativeChatItemTooltip,
} from "./useNativeChatItemTooltip";
vi.mock("../chat-links/api", () => ({
  createChatLink: vi.fn(),
  insertChatLink: vi.fn(),
  openChatLink: vi.fn(),
  resolveChatLink: vi.fn(),
}));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerInfo: () => ({
    playerInfo: { name: "Tester", realm: 1, level: 20 },
  }),
}));
const idA = "0123456789abcdef01234567",
  idB = "abcdef0123456789abcdef01";
const link = (id = idA) => ({
  id,
  kind: "item" as const,
  label: "Same sword",
  text: `[Same sword|${id}]`,
  createdAt: "now",
  item: { name: "Same sword", quality: id === idA ? 99 : 100 } as any,
});
const dispatch = (detail: object) =>
  window.dispatchEvent(new CustomEvent("btui-window-extra-data", { detail }));
const hover = (id: string) =>
  dispatch({ nativeChatItem: id, x: 12, y: 30, width: 60, height: 16 });
beforeEach(() => {
  vi.clearAllMocks();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  delete window.btuiHost;
});
describe("server-issued native chat links", () => {
  it("forwards the original snapshot without recreating the source item", async () => {
    const original = link("a".repeat(24));
    vi.mocked(resolveChatLink).mockResolvedValue({
      success: true,
      link: original,
    });
    renderHook(() => useNativeChatItemTooltip(vi.fn()));
    await act(async () => {
      dispatch({ nativeChatItem: original.id, action: "open", x: 1 });
    });
    expect(insertChatLink).toHaveBeenCalledWith(original);
    expect(createChatLink).not.toHaveBeenCalled();
  });
  it("does not replay a retained creation event", async () => {
    vi.mocked(createChatLink).mockResolvedValue(link());
    const payload = {
      nativeChatItem: "Same sword",
      action: "create-item",
      x: 40,
      y: 234,
    };
    renderHook(() => useNativeChatItemTooltip(vi.fn()));
    await act(async () => {
      dispatch(payload);
    });
    await act(async () => {
      dispatch(payload);
    });
    expect(createChatLink).toHaveBeenCalledTimes(1);
  });
  it("resolves separate identities for same-name items and deduplicates by character", async () => {
    vi.mocked(resolveChatLink).mockImplementation(async (id) => ({
      success: true,
      link: link(id),
    }));
    const [a, b, repeat] = await Promise.all([
      getNativeChatItem(idA, "identity"),
      getNativeChatItem(idB, "identity"),
      getNativeChatItem(idA, "identity"),
    ]);
    expect(a.link?.item?.quality).toBe(99);
    expect(b.link?.item?.quality).toBe(100);
    expect(repeat).toBe(a);
    expect(resolveChatLink).toHaveBeenCalledTimes(2);
  });
  it("creates an exact slot snapshot instead of inserting the name", async () => {
    vi.mocked(createChatLink).mockResolvedValue(link());
    renderHook(() => useNativeChatItemTooltip(vi.fn()));
    await act(async () => {
      dispatch({
        nativeChatItem: "Same sword",
        action: "create-item",
        x: 40,
        y: 123,
      });
    });
    expect(createChatLink).toHaveBeenCalledWith({
      kind: "item",
      slot: 40,
      expectedName: "Same sword",
    });
    expect(insertChatLink).toHaveBeenCalledWith(link(), false, 123);
  });
  it("does not insert a late response after unmount", async () => {
    let done!: (value: any) => void;
    vi.mocked(createChatLink).mockReturnValue(
      new Promise((resolve) => {
        done = resolve;
      }),
    );
    const view = renderHook(() => useNativeChatItemTooltip(vi.fn()));
    act(() => {
      dispatch({
        nativeChatItem: "Same sword",
        action: "create-item",
        x: 40,
        y: 123,
      });
    });
    view.unmount();
    await act(async () => {
      done(link());
    });
    expect(insertChatLink).not.toHaveBeenCalled();
  });
  it("shows a snapshot after hover delay and hides on pointer exit", async () => {
    vi.useFakeTimers();
    vi.mocked(resolveChatLink).mockResolvedValue({
      success: true,
      link: link(),
      playerLevel: 20,
    });
    const show = vi.fn();
    renderHook(() => useNativeChatItemTooltip(show));
    act(() => {
      hover(idA);
    });
    await act(() => vi.advanceTimersByTimeAsync(150));
    expect(show).toHaveBeenLastCalledWith(
      expect.objectContaining({
        content: expect.objectContaining({ kind: "item", item: link().item }),
      }),
    );
    act(() => {
      hover("");
    });
    expect(show).toHaveBeenLastCalledWith(null);
  });
  it("opens non-item links through their typed destination", async () => {
    const destination = {
      ...link(idB),
      kind: "wiki" as const,
      pageId: "a".repeat(32),
    };
    vi.mocked(resolveChatLink).mockResolvedValue({
      success: true,
      link: destination,
    });
    renderHook(() => useNativeChatItemTooltip(vi.fn()));
    await act(async () => {
      dispatch({ nativeChatItem: idB, action: "open" });
    });
    expect(openChatLink).toHaveBeenCalledWith(destination);
  });
  it("only tints server-resolved references", async () => {
    vi.mocked(resolveChatLink).mockResolvedValue({ success: false });
    const resolve = vi.fn();
    window.btuiHost = { resolveChatLink: resolve } as any;
    renderHook(() => useNativeChatItemTooltip(vi.fn()));
    await act(async () => {
      dispatch({
        nativeChatItem: "f".repeat(24),
        validateOnly: true,
        validationId: 17,
      });
    });
    expect(resolve).toHaveBeenCalledWith("f".repeat(24), 17, false);
  });
});
