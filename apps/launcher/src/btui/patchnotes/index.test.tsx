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
    const video = screen.getByLabelText("Patch note video") as HTMLVideoElement;
    expect(video).toHaveAttribute("src", url);
    expect(video).toHaveAttribute("playsinline");
    expect(video).toHaveAttribute("preload", "metadata");
    expect(video).not.toHaveAttribute("controls");
    expect(video).not.toHaveAttribute("autoplay");
    expect(screen.getByText("Improved tooltips")).toBeInTheDocument();
  });

  it("exposes a keyboard-accessible seek bar", () => {
    showNotes(["https://example.com/demo.mp4"]);
    const video = screen.getByLabelText("Patch note video") as HTMLVideoElement;
    Object.defineProperty(video, "duration", {
      configurable: true,
      value: 120,
    });
    Object.defineProperty(video, "currentTime", {
      configurable: true,
      writable: true,
      value: 0,
    });
    fireEvent.loadedMetadata(video);

    const seekBar = screen.getByRole("slider", { name: "Video progress" });
    fireEvent.keyDown(seekBar, { key: "ArrowRight" });
    expect(video.currentTime).toBe(5);
  });

  it("supports uppercase extensions and preserves surrounding text", () => {
    showNotes(["Watch https://example.com/demo.MP4#t=1. Done."]);
    expect(screen.getByLabelText("Patch note video")).toHaveAttribute(
      "src",
      "https://example.com/demo.MP4#t=1",
    );
    expect(screen.getByText(/Done\./)).toBeInTheDocument();
  });

  it("embeds direct image URLs but keeps unrelated URLs as links", () => {
    const urls = [
      "https://example.com/image.png",
      "https://example.com/page?file=demo.mp4",
      "https://",
    ];
    showNotes(urls);
    expect(screen.queryByLabelText("Patch note video")).not.toBeInTheDocument();
    expect(screen.getByRole("img", { name: "image.png" })).toHaveAttribute(
      "src",
      urls[0],
    );
    for (const url of urls.slice(1))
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

describe("patch note image attachments", () => {
  it("renders signed Discord image URLs from a filename label", () => {
    const url =
      "https://cdn.discordapp.com/attachments/123/456/1563121713179390000?ex=abc&is=def&hm=123";
    showNotes(["image.png:", url]);
    expect(screen.getByRole("img", { name: "image.png" })).toHaveAttribute(
      "src",
      url,
    );
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  it("falls back to the original image link when an attachment cannot load", () => {
    const url = "https://cdn.discordapp.com/attachments/123/456/image.png";
    showNotes(["image.png:", url]);
    fireEvent.error(screen.getByRole("img", { name: "image.png" }));
    expect(
      screen.queryByRole("img", { name: "image.png" }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: url })).toHaveAttribute(
      "href",
      url,
    );
  });
});
