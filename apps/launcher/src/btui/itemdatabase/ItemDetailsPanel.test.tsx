import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { InventoryItem } from "../auctionhouse/types";
import ItemDetailsPanel from "./ItemDetailsPanel";

vi.mock("../hooks/useIconVersion", () => ({
  useIconVersion: () => ({ iconVersion: 1 }),
}));
vi.mock("../../http/http", () => ({ httpPost: vi.fn(), isCefInGame: false }));
vi.mock("../design-system", () => ({
  BTTextButton: ({ children, ...props }: any) => (
    <button {...props}>{children}</button>
  ),
}));

function item(): InventoryItem {
  return Object.assign(new InventoryItem(), {
    id_nb: "epic",
    name: "Epic Reward",
    level: 50,
    quality: 100,
    object_type: 41,
    item_type: 29,
    mobsThatDrop: [],
  });
}

describe("item database acquisition sources", () => {
  it("shows a quest reward source without suggesting missing drop information", () => {
    render(
      <ItemDetailsPanel
        item={Object.assign(item(), {
          questRewards: [
            { questId: "epic-quest", questName: "Epic Reward Quest" },
          ],
        })}
        playerLevel={50}
        onClose={() => {}}
      />,
    );
    expect(screen.getByText("Quest Rewards (1)")).toBeInTheDocument();
    expect(screen.getByText("Epic Reward Quest")).toBeInTheDocument();
    expect(
      screen.queryByText("No drop information available"),
    ).not.toBeInTheDocument();
  });

  it("keeps monster drops alongside quest sources", () => {
    render(
      <ItemDetailsPanel
        item={Object.assign(item(), {
          questRewards: [
            { questId: "epic-quest", questName: "Epic Reward Quest" },
          ],
          mobsThatDrop: [
            { name: "Test Monster", zoneName: "Test Zone", zoneID: 1 },
          ],
        })}
        playerLevel={50}
        onClose={() => {}}
      />,
    );
    expect(screen.getByText("Epic Reward Quest")).toBeInTheDocument();
    expect(screen.getByText("Dropped By (1)")).toBeInTheDocument();
    expect(screen.getByText("Test Monster")).toBeInTheDocument();
  });
});
