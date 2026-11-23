import { InventoryItem } from "../auctionhouse";
import { httpGet, httpPost } from "../../http/http";

export interface BuybackEntry {
  buybackId: string;
  price: number;
  priceText?: string;
  soldSecondsAgo: number;
  item: InventoryItem;
}

export interface BuybackWindowData {
  merchantId: number;
  merchantName: string;
  money: number;
  moneyText?: string;
  items: BuybackEntry[];
}

export interface BuybackResult {
  success: boolean;
  error?: string;
  data?: BuybackWindowData;
}

export const getCurrentBuyback = async (): Promise<BuybackResult> => {
  return await httpGet("merchant/buyback/current");
};

export const buyBackItem = async (
  buybackId: string,
): Promise<BuybackResult> => {
  return await httpPost("merchant/buyback/buy", { buybackId });
};

export const closeBuyback = async () => {
  return await httpPost("merchant/buyback/close", {});
};
