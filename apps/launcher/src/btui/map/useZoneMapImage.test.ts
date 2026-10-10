import { act, renderHook, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { replaceBTStoreState, setBTStoreState } from "../hooks/useBTStore";
import { invoke } from "../../runtime";
import { getZoneMapUrl } from "./mapImageLoading";
import { useZoneMapImage } from "./useZoneMapImage";

vi.mock("../../runtime", () => ({
  invoke: vi.fn(),
  hasElectronHost: () => false,
  listen: vi.fn(),
}));

describe("client map selection", () => {
  beforeEach(() => {
    vi.mocked(invoke).mockReset();
    replaceBTStoreState({ mapSettings: { useClientMapImages: false } });
  });

  it("uses provided images by default without reading the client", () => {
    const { result } = renderHook(() => useZoneMapImage(7));
    expect(result.current).toBe(getZoneMapUrl(7));
    expect(invoke).not.toHaveBeenCalled();
  });

  it("switches a mounted map to client images and back", async () => {
    vi.mocked(invoke).mockResolvedValue("data:image/bmp;base64,map");
    const { result } = renderHook(() => useZoneMapImage(7));
    act(() => setBTStoreState({ mapSettings: { useClientMapImages: true } }));
    await waitFor(() =>
      expect(result.current).toBe("data:image/bmp;base64,map"),
    );
    expect(invoke).toHaveBeenCalledWith("get_client_map_image", { zoneId: 7 });
    act(() => setBTStoreState({ mapSettings: { useClientMapImages: false } }));
    expect(result.current).toBe(getZoneMapUrl(7));
  });

  it.each([null, new Error("unavailable")])(
    "falls back when the client map is unavailable (%s)",
    async (response) => {
      if (response instanceof Error)
        vi.mocked(invoke).mockRejectedValue(response);
      else vi.mocked(invoke).mockResolvedValue(response);
      replaceBTStoreState({ mapSettings: { useClientMapImages: true } });
      const { result } = renderHook(() => useZoneMapImage(8));
      await waitFor(() => expect(result.current).toBe(getZoneMapUrl(8)));
    },
  );

  it("ignores an earlier zone response after navigation", async () => {
    let resolveFirst!: (url: string) => void;
    vi.mocked(invoke).mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveFirst = resolve;
        }),
    );
    vi.mocked(invoke).mockResolvedValueOnce("data:image/bmp;base64,second");
    replaceBTStoreState({ mapSettings: { useClientMapImages: true } });
    const { result, rerender } = renderHook(({ id }) => useZoneMapImage(id), {
      initialProps: { id: 7 },
    });
    rerender({ id: 8 });
    await waitFor(() =>
      expect(result.current).toBe("data:image/bmp;base64,second"),
    );
    await act(async () => resolveFirst("data:image/bmp;base64,first"));
    expect(result.current).toBe("data:image/bmp;base64,second");
  });
});
