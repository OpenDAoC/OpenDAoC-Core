import { emit as tauriEmit } from "@tauri-apps/api/event";

import { httpPost, isTauri } from "../../http/http";

/**
 * Broadcast client-side after the player places, cancels, or answers a bid on
 * one of their own craft orders, so other windows — the BTUI menu badge — can
 * resync instead of waiting out their poll. Purely local; the server never
 * sends this, so a bid arriving from another player is still only seen by
 * polling.
 */
export const CRAFT_ORDERS_CHANGED_EVENT = "craftorderschanged";

export function emitCraftOrdersChanged(): void {
  if (isTauri) {
    void tauriEmit(CRAFT_ORDERS_CHANGED_EVENT, {});
  } else {
    window.dispatchEvent(new CustomEvent(CRAFT_ORDERS_CHANGED_EVENT));
  }
}

export interface CraftOrderBid {
  crafterId: any;
  crafterName: string;
  priceCopper: number;
  createdAt?: string;
}

// Bids come back cheapest first; normalise the snake_case duality once here.
export function getOrderBids(order: any): CraftOrderBid[] {
  const raw = order?.bids ?? order?.bid_list ?? [];
  if (!Array.isArray(raw)) return [];
  return raw.map((b: any) => ({
    crafterId: b.crafterId ?? b.crafter_id,
    crafterName: b.crafterName ?? b.crafter_name ?? "A crafter",
    priceCopper: b.priceCopper ?? b.price_copper ?? 0,
    createdAt: b.createdAt ?? b.created_at,
  }));
}

/** An accepted order is locked to its crafter, so its bids are no longer
 *  something the player can act on. */
export const hasReviewableBids = (order: any): boolean =>
  order?.status !== "assigned" && getOrderBids(order).length > 0;

/** A bid the player placed on someone else's order. */
export interface MyCraftOrderBid {
  orderId: string;
  ordererName: string;
  itemIdNb: string;
  itemName: string;
  templateName?: string;
  itemStats?: any;
  quantity: number;
  orderStatus: string;
  crafterId: any;
  crafterName: string;
  priceCopper: number;
  createdAt?: string;
}

export interface MyCraftOrdersResponse {
  /** Orders the player placed and still owns. */
  myOpenOrders?: any[];
  /** Orders the player won a bid on, when they are a crafter. */
  assignedToMe?: any[];
  /** Bids the player placed on other players' orders. */
  myBids?: MyCraftOrderBid[];
}

/**
 * The player's live bids as order id → price, so the board reads its "Bid
 * placed" state off the server instead of a locally remembered one that a
 * rejected or expired bid would leave behind.
 */
export function getMyBidPrices(
  bids: MyCraftOrderBid[] | undefined,
): Map<string, number> {
  const prices = new Map<string, number>();
  if (!Array.isArray(bids)) return prices;
  for (const bid of bids) {
    const orderId = bid?.orderId ?? (bid as any)?.order_id;
    if (orderId == null) continue;
    prices.set(
      String(orderId),
      bid.priceCopper ?? (bid as any).price_copper ?? 0,
    );
  }
  return prices;
}

export const getMyCraftOrders = async (): Promise<MyCraftOrdersResponse> =>
  await httpPost("craft/order/myOrders", {});
