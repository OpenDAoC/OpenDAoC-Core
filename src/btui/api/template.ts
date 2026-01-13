import { httpGet, httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export interface Template {
  id: string;
  name: string;
  classId: number;
  items: Record<string, InventoryItem | null>;
}

export const saveTemplate = async (
  name: string,
  items: Record<string, InventoryItem | null>,
  classId: number
) => {
  return await httpPost(`templates/save`, {
    name,
    items,
    classId,
  });
};

export const getTemplates = async (): Promise<{ success: boolean; templates: Template[] }> => {
  return await httpGet(`templates/get`);
};
