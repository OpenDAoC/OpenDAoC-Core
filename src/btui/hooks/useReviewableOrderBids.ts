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

/**
 * Whether the player has a craft order with a bid waiting on them.
 *
 * Only an order that already exists can pick up a bid, so the poll stays idle
 * until one does: it checks on login, whenever `enabled` turns on, and whenever
 * the player changes their own orders, then repeats only while they still have
 * open ones. Players who never use craft orders therefore never poll on a timer.
 */
export function useReviewableOrderBids(enabled: boolean): boolean {
  const [hasOpenOrders, setHasOpenOrders] = useState(false);
  const [hasBidsToReview, setHasBidsToReview] = useState(false);

  const poll = useCallback(async () => {
    if (!enabled) return;

    try {
      const res = await getMyCraftOrders();
      const orders = res?.myOpenOrders ?? [];
      setHasOpenOrders(orders.length > 0);
      setHasBidsToReview(orders.some(hasReviewableBids));
    } catch (e) {
      console.error("[useReviewableOrderBids] myOrders error", e);
    }
  }, [enabled]);

  useEffect(() => {
    if (!enabled) {
      setHasOpenOrders(false);
      setHasBidsToReview(false);
      return;
    }

    void poll();
  }, [enabled, poll]);

  useCharacterChange(() => void poll());

  // The player acts on their orders in another window, so that window tells us
  // rather than leaving the badge to catch up on its own schedule — a placed
  // order starts the interval, and a declined bid clears the badge at once.
  useListen(CRAFT_ORDERS_CHANGED_EVENT, () => void poll());

  useInterval(poll, enabled && hasOpenOrders ? POLL_INTERVAL_MS : null);

  return hasBidsToReview;
}
