import { useCallback, useEffect, useState } from "react";

import { useInterval } from "../../hooks/useInterval";
import { useListen } from "../../hooks/useListen";
import {
  CRAFT_ORDERS_CHANGED_EVENT,
  getMyCraftOrders,
  hasReviewableBids,
} from "../api/craftOrders";
import { useCharacterChange } from "./useCharacterChange";

const POLL_INTERVAL_MS = 5 * 60 * 1000;

export interface CraftOrderBadges {
  /** A bid on an order the player placed is waiting for a decision. */
  hasBidsToReview: boolean;
  /** The player won a bid and now owes someone an item. */
  hasOrdersToCraft: boolean;
}

const NO_BADGES: CraftOrderBadges = {
  hasBidsToReview: false,
  hasOrdersToCraft: false,
};

/**
 * The craft order dots: one for bids the player has to answer, one for orders
 * they have to craft. Both come out of a single `myOrders` call.
 *
 * Neither state can change on its own unless the player has something
 * outstanding — a bid only lands on an order they placed, and an order is only
 * assigned to them if they bid on it — so the timer runs only while they do.
 * With nothing outstanding the only thing that can change anything is an action
 * taken in this client, and those broadcast `CRAFT_ORDERS_CHANGED_EVENT`.
 */
export function useCraftOrderBadges(enabled: boolean): CraftOrderBadges {
  const [badges, setBadges] = useState<CraftOrderBadges>(NO_BADGES);
  const [hasOutstanding, setHasOutstanding] = useState(false);

  const poll = useCallback(async () => {
    if (!enabled) return;

    try {
      const res = await getMyCraftOrders();
      const placed = res?.myOpenOrders ?? [];
      const assigned = res?.assignedToMe ?? [];
      const bids = res?.myBids ?? [];

      setBadges({
        hasBidsToReview: placed.some(hasReviewableBids),
        hasOrdersToCraft: assigned.length > 0,
      });
      setHasOutstanding(
        placed.length > 0 || assigned.length > 0 || bids.length > 0,
      );
    } catch (e) {
      console.error("[useCraftOrderBadges] myOrders error", e);
    }
  }, [enabled]);

  useEffect(() => {
    if (!enabled) {
      setBadges(NO_BADGES);
      setHasOutstanding(false);
      return;
    }

    void poll();
  }, [enabled, poll]);

  useCharacterChange(() => void poll());

  // The player acts on their orders in another window, so that window tells us
  // rather than leaving the dots to catch up on their own schedule.
  useListen(CRAFT_ORDERS_CHANGED_EVENT, () => void poll());

  useInterval(poll, enabled && hasOutstanding ? POLL_INTERVAL_MS : null);

  return badges;
}
