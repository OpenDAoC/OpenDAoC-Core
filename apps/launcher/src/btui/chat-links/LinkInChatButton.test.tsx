import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import LinkInChatButton from "./LinkInChatButton";
import { linkInChat } from "./api";
vi.mock("./api", () => ({ linkInChat: vi.fn() }));
vi.mock("../../http/http", () => ({ isCompanionWindow: true }));
beforeEach(() => vi.clearAllMocks());
afterEach(cleanup);
it("acknowledges a copied Wiki reference and explains the game paste step", async () => {
  vi.mocked(linkInChat).mockResolvedValue("copied");
  const request = { kind: "wiki" as const, pageId: "a".repeat(32) };
  render(<LinkInChatButton request={request} />);
  fireEvent.click(screen.getByRole("button", { name: "Copy chat link" }));
  await waitFor(() =>
    expect(screen.getByRole("status").textContent).toContain("Ctrl+V"),
  );
  expect(linkInChat).toHaveBeenCalledWith(request);
});
it("shows clipboard failure and leaves the action available to retry", async () => {
  vi.mocked(linkInChat).mockRejectedValue(new Error("Clipboard unavailable"));
  render(
    <LinkInChatButton request={{ kind: "wiki", pageId: "a".repeat(32) }} />,
  );
  fireEvent.click(screen.getByRole("button", { name: "Copy chat link" }));
  await waitFor(() =>
    expect(screen.getByRole("alert").textContent).toBe("Clipboard unavailable"),
  );
  expect(screen.queryByRole("status")).toBeNull();
  expect(screen.getByRole("button").hasAttribute("disabled")).toBe(false);
});
