import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import TomesTab from "./TomesTab";

const { post, context } = vi.hoisted(() => ({
  post: vi.fn(),
  context: {
    playerInfo: { name: "TomeTester", realm: 1, exploreZones: {} } as any,
  },
}));
vi.mock("../../http/http", () => ({ httpPost: post }));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerInfo: () => context,
}));
vi.mock("../design-system", () => ({
  BTButton: ({ children, size: _size, ...props }: any) => (
    <button {...props}>{children}</button>
  ),
  BTSearchField: ({ containerClassName: _class, ...props }: any) => (
    <input {...props} />
  ),
}));

const tomes = [
  { id: 0, name: "Camelot Hills", unlocked: true, kind: "Overland" },
  { id: 1, name: "Salisbury Plains", unlocked: false, kind: "Overland" },
  { id: 249, name: "Darkness Falls", unlocked: false, kind: "Dungeon" },
];

describe("Tomes tab", () => {
  beforeEach(() => {
    context.playerInfo = { name: "TomeTester", realm: 1, exploreZones: {} };
    post.mockReset().mockResolvedValue({ success: true, tomes });
  });

  it("shows account totals and combines status with zone search without changing totals", async () => {
    render(<TomesTab />);
    await screen.findByText("Tome of Camelot Hills");
    expect(screen.getByRole("progressbar")).toHaveAttribute(
      "aria-valuenow",
      "1",
    );
    expect(screen.getByRole("progressbar")).toHaveAttribute(
      "aria-valuemax",
      "3",
    );
    fireEvent.click(screen.getByRole("button", { name: "Missing (2)" }));
    expect(screen.queryByText("Tome of Camelot Hills")).not.toBeInTheDocument();
    fireEvent.change(screen.getByRole("textbox", { name: "Search tomes" }), {
      target: { value: "  DARKNESS  " },
    });
    expect(screen.getByText("Tome of Darkness Falls")).toBeInTheDocument();
    expect(
      screen.queryByText("Tome of Salisbury Plains"),
    ).not.toBeInTheDocument();
    expect(screen.getByRole("progressbar")).toHaveAttribute(
      "aria-valuemax",
      "3",
    );
    fireEvent.click(screen.getByRole("button", { name: "Unlocked (1)" }));
    expect(screen.getByText("No tomes match your search.")).toBeInTheDocument();
  });

  it("reports a failed request and lets the player retry", async () => {
    post.mockRejectedValueOnce(new Error("Connection lost"));
    render(<TomesTab />);
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Connection lost",
    );
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByText("Tome of Camelot Hills");
  });

  it("cancels stale character requests and refreshes account progress", async () => {
    let resolveOld: (value: unknown) => void = () => {};
    post.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveOld = resolve;
        }),
    );
    const view = render(<TomesTab />);
    const oldSignal = post.mock.calls[0][2].signal;
    context.playerInfo = { name: "MidTester", realm: 2, exploreZones: {} };
    view.rerender(<TomesTab />);
    expect(oldSignal.aborted).toBe(true);
    await screen.findByText("Tome of Camelot Hills");
    resolveOld({ success: true, tomes: [] });
    await waitFor(() =>
      expect(post).toHaveBeenLastCalledWith(
        "db/tomes",
        { realm: 2 },
        expect.anything(),
      ),
    );
    expect(screen.getByText("Tome of Camelot Hills")).toBeInTheDocument();
    post.mockResolvedValue({
      success: true,
      tomes: tomes.map((tome) => ({ ...tome, unlocked: true })),
    });
    fireEvent.click(screen.getByRole("button", { name: "Refresh" }));
    await screen.findByRole("button", { name: "Missing (0)" });
    fireEvent.click(screen.getByRole("button", { name: "Missing (0)" }));
    expect(
      screen.getByText("You have unlocked every available tome!"),
    ).toBeInTheDocument();
  });
});
