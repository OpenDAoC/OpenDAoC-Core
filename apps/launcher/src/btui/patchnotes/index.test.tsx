import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import PatchNotesWindow from "./index";
import { openExternal } from "../../runtime";

vi.mock("../components/BTUIWindow", () => ({
  default: ({ children }: { children: React.ReactNode }) => (
    <div>{children}</div>
  ),
}));
vi.mock("../../runtime", () => ({
  openExternal: vi.fn().mockResolvedValue(undefined),
}));

function showNotes(notes: string[]) {
  const result = render(<PatchNotesWindow />);
  fireEvent(
    window,
    new CustomEvent("btui-window-extra-data", {
      detail: { PatchNotes: notes },
    }),
  );
  return result;
}

describe("patch note videos", () => {
  it("embeds signed Discord MP4 URLs with manual playback controls", () => {
    const url =
      "https://cdn.discordapp.com/attachments/123/456/Screen_Recording.mp4?ex=abc&is=def&hm=123";
    showNotes(["- Improved tooltips", `Screen_Recording.mp4: ${url}`]);
    const video = screen.getByLabelText("Patch note video");
    expect(video).toHaveAttribute("src", url);
    expect(video).toHaveAttribute("controls");
    expect(video).toHaveAttribute("playsinline");
    expect(video).toHaveAttribute("preload", "none");
    expect(video).not.toHaveAttribute("autoplay");
    expect(screen.getByText("- Improved tooltips")).toBeInTheDocument();
  });

  it("supports uppercase extensions and preserves surrounding text", () => {
    showNotes(["Watch https://example.com/demo.MP4#t=1. Done."]);
    expect(screen.getByLabelText("Patch note video")).toHaveAttribute(
      "src",
      "https://example.com/demo.MP4#t=1",
    );
    expect(screen.getByText(/Done\./)).toBeInTheDocument();
  });

  it("keeps other URLs as links, including MP4 names inside query parameters", () => {
    const urls = [
      "https://example.com/image.png",
      "https://example.com/page?file=demo.mp4",
      "https://",
    ];
    showNotes(urls);
    expect(screen.queryByLabelText("Patch note video")).not.toBeInTheDocument();
    for (const url of urls)
      expect(screen.getByRole("link", { name: url })).toHaveAttribute(
        "href",
        url,
      );
  });

  it("falls back to an external link if the video cannot play", () => {
    const url =
      "https://cdn.discordapp.com/attachments/123/456/demo.mp4?ex=abc&hm=123";
    showNotes([url]);
    fireEvent.error(screen.getByLabelText("Patch note video"));
    expect(screen.queryByLabelText("Patch note video")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("link", { name: url }));
    expect(openExternal).toHaveBeenCalledWith(url);
  });
});
