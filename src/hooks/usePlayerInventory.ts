import { useEffect, useMemo } from "react";
import { InventoryItem } from "../btui/auctionhouse";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import {
  INVENTORY_FRESHNESS,
  refreshSharedInventory,
  sharedInventoryItems,
  useSharedInventory,
} from "../services/inventorySource";
import { useInventoryResync } from "./useInventoryResync";
import { CHARACTER_INVENTORY_CONTAINER } from "../services/inventoryRevisions";

/**
 * The character's carried items, read from the copy every surface shares.
 *
 * The hook does not fetch or merge on its own: the launcher owns both, so the
 * eight screens that mount this cost one server call between them rather than
 * one each, and a screen opened later paints from the shared copy immediately.
 * Asking for a refresh is still allowed — it is answered from that copy while
 * it is fresh.
 */
export function usePlayerInventory() {
  const { playerInfo } = usePlayerInfo();
  const shared = useSharedInventory();

  const character = playerInfo?.name?.trim();
  // The shared copy names whose it is, so a switch shows nothing rather than
  // the previous character's backpack. An unknown character on either side is
  // not a mismatch: the copy is the best answer available.
  const belongsToAnotherCharacter = Boolean(
    character && shared?.character && shared.character !== character,
  );

  // What GET /inventory answered with, kept current by the pushes — the same
  // set the screens read before, ordered by slot.
  const items = useMemo(
    () =>
      belongsToAnotherCharacter
        ? ([] as InventoryItem[])
        : sharedInventoryItems(shared),
    [shared, belongsToAnotherCharacter],
  );

  // Nothing shared yet: a surface opened before the launcher had read the
  // character. A copy belonging to someone else is not asked about here — the
  // switch that caused it refreshes on its own, and asking again on every
  // store update would poll for as long as the mismatch lasted.
  useEffect(() => {
    if (!shared) {
      void refreshSharedInventory("surface-mount");
    }
  }, [shared]);

  // The revision on a push said one was missed, so the merged copy can no
  // longer be trusted for the slots the pushes did not carry. This is the only
  // thing that reads without the server asking for it.
  useInventoryResync((container) => {
    if (container === CHARACTER_INVENTORY_CONTAINER) {
      void refreshSharedInventory("revision-gap", {
        maxAgeMs: INVENTORY_FRESHNESS.Shared,
      });
    }
  });

  return {
    inventoryItems: items,
    // For a refresh the player asked for. Actions do not call this: their
    // changes arrive as pushes, and a push that goes missing is caught by its
    // revision rather than by reading after every action.
    refetchInventory: () =>
      refreshSharedInventory("player-request", {
        maxAgeMs: INVENTORY_FRESHNESS.ReadThrough,
      }),
  };
}
