import { InventoryItem } from "../auctionhouse";
import { httpGet, httpPost } from "../../http/http";

export interface MerchantCurrency {
  type: "money" | "item";
  name: string;
  itemId?: string;
  itemModel?: number;
  balance?: number;
}

export interface MerchantItem extends InventoryItem {
  merchantSlot?: number;
  page?: number;
  slot?: number;
  currency?: MerchantCurrency;
  canUse?: boolean;
  buybackSoldAt?: string;
}

export interface MerchantWindowData {
  merchantId?: string;
  merchantName?: string;
  currency?: MerchantCurrency;
  items?: MerchantItem[];
  buybackItems?: MerchantItem[];
}

export const getCurrentMerchantWindow = async () => {
  return await httpGet("merchant/current");
};

export const buyMerchantItem = async (
  merchantId: string | undefined,
  item: MerchantItem,
  count: number,
  buyback: boolean,
) => {
  return await httpPost(buyback ? "merchant/buyback" : "merchant/buy", {
    merchantId,
    itemId: item.id_nb,
    objectId: item.objectId,
    page: item.page,
    slot: item.slot,
    merchantSlot: item.merchantSlot,
    count,
  });
};

export const getMerchantBuybackItems = async (merchantId?: string) => {
  const query = merchantId
    ? `?merchantId=${encodeURIComponent(merchantId)}`
    : "";
  return await httpGet(`merchant/buyback-items${query}`);
};
