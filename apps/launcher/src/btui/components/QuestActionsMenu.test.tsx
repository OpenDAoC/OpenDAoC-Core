import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import QuestActionsMenu from "./QuestActionsMenu";
import { linkInChat } from "../chat-links/api";
vi.mock("../chat-links/api", () => ({ linkInChat: vi.fn() }));
vi.mock("../../http/http", () => ({ isCompanionWindow: false }));
beforeEach(() => vi.clearAllMocks());
afterEach(cleanup);

const openMenu = () =>
  fireEvent.click(screen.getByRole("button", { name: "Quest actions" }));

it("keeps Link in chat and Abandon inside a closed dropdown", () => {
  render(<QuestActionsMenu questId={7} onAbandon={() => {}} />);
  expect(screen.queryByRole("menu")).toBeNull();
  openMenu();
  const items = screen.getAllByRole("menuitem").map((i) => i.textContent);
  expect(items).toEqual(["Link in chat", "Abandon"]);
});

it("hides Abandon when the quest cannot be abandoned", () => {
  render(<QuestActionsMenu questId={7} />);
  openMenu();
  expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual([
    "Link in chat",
  ]);
});

it("links the quest and closes after inserting into chat", async () => {
  vi.mocked(linkInChat).mockResolvedValue("inserted");
  render(<QuestActionsMenu questId={42} />);
  openMenu();
  fireEvent.click(screen.getByRole("menuitem", { name: "Link in chat" }));
  await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
  expect(linkInChat).toHaveBeenCalledWith({ kind: "quest", questId: 42 });
});

it("stays open to show the paste hint when the link was copied", async () => {
  vi.mocked(linkInChat).mockResolvedValue("copied");
  render(<QuestActionsMenu questId={42} />);
  openMenu();
  fireEvent.click(screen.getByRole("menuitem", { name: "Link in chat" }));
  await waitFor(() =>
    expect(screen.getByRole("status").textContent).toContain("Ctrl+V"),
  );
  expect(screen.getByRole("menu")).toBeTruthy();
});

it("runs Abandon and closes the menu", () => {
  const onAbandon = vi.fn();
  render(<QuestActionsMenu questId={7} onAbandon={onAbandon} />);
  openMenu();
  fireEvent.click(screen.getByRole("menuitem", { name: "Abandon" }));
  expect(onAbandon).toHaveBeenCalledOnce();
  expect(screen.queryByRole("menu")).toBeNull();
});

it("closes on Escape", () => {
  render(<QuestActionsMenu questId={7} />);
  openMenu();
  fireEvent.keyDown(document, { key: "Escape" });
  expect(screen.queryByRole("menu")).toBeNull();
});
