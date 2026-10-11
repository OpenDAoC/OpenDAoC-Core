import { httpGet, httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export interface Template {
  id: string;
  name: string;
  description?: string | null;
  classId: number;
  level?: number;
  accountName: string;
  displayName?: string | null;
  creatorDisplayName?: string | null;
  isOwner: boolean;
  isFavourite: boolean;
  isPublic: boolean;
  items: Record<string, InventoryItem | null>;
  lastTimeRowUpdated?: string;
}

export const getTemplateCreatorDisplayName = (template: Template): string => {
  const displayName =
    template.displayName?.trim() || template.creatorDisplayName?.trim();

  return displayName || "Unknown";
};

export const saveTemplate = async (
  name: string,
  items: Record<string, InventoryItem | null>,
  classId: number,
  id?: string,
  level?: number,
  description?: string,
  isPublic?: boolean,
  // The template a copy is made from, so the copy keeps its stored items.
  sourceId?: string,
): Promise<{
  success: boolean;
  templateId?: string;
  lastTimeRowUpdated?: string;
  error?: string;
  // The template the save named has been deleted; nothing was saved.
  templateMissing?: boolean;
  // Slots holding unique items that no longer exist, left out of the save.
  missingSlots?: number[];
  // Reforges the keep forge rules refused. Each item kept its last saved
  // reforge (keptPrevious) or was saved unreforged.
  rejectedReforges?: { slot: number; reason: string; keptPrevious: boolean }[];
  // Slots whose item the server stored differently from what was sent.
  correctedSlots?: number[];
  // The template as saved, sent only when some item was stored differently.
  savedItems?: Record<string, InventoryItem | null> | null;
  // Whether the template was saved public; the server keeps a template with
  // too few items private.
  isPublic?: boolean;
}> => {
  // Clean items to match the API contract:
  // - Crafted items (id_nb starts with "crafted_"): send whitelisted fields + isCrafted: true
  // - Regular DB items: send only id_nb
  const cleanedItems: Record<string, unknown> = {};
  for (const [slot, item] of Object.entries(items)) {
    if (!item) continue;
    if (item.id_nb?.startsWith("crafted_")) {
      cleanedItems[slot] = {
        isCrafted: true,
        id_nb: item.id_nb,
        name: item.name ?? "",
        model: item.model ?? 0,
        level: item.level ?? 51,
        quality: item.quality ?? 100,
        object_type: item.object_type ?? 0,
        item_type: item.item_type ?? 0,
        dps_af: item.dps_af ?? 0,
        spd_abs: item.spd_abs ?? 0,
        hand: item.hand ?? 0,
        conditionPercent: item.conditionPercent ?? 100,
        isTradable: item.isTradable ?? true,
        craftedBy: item.craftedBy ?? "",
        reforged: item.reforged ?? false,
        bonus1: item.bonus1 ?? 0,
        bonus1Type: item.bonus1Type ?? 0,
        bonus2: item.bonus2 ?? 0,
        bonus2Type: item.bonus2Type ?? 0,
        bonus3: item.bonus3 ?? 0,
        bonus3Type: item.bonus3Type ?? 0,
        bonus4: item.bonus4 ?? 0,
        bonus4Type: item.bonus4Type ?? 0,
        bonus5: item.bonus5 ?? 0,
        bonus5Type: item.bonus5Type ?? 0,
        bonus6: item.bonus6 ?? 0,
        bonus6Type: item.bonus6Type ?? 0,
        bonus7: item.bonus7 ?? 0,
        bonus7Type: item.bonus7Type ?? 0,
        bonus8: item.bonus8 ?? 0,
        bonus8Type: item.bonus8Type ?? 0,
        bonus9: item.bonus9 ?? 0,
        bonus9Type: item.bonus9Type ?? 0,
        bonus10: item.bonus10 ?? 0,
        bonus10Type: item.bonus10Type ?? 0,
        procType: item.procType ?? "",
        procValue: item.procValue ?? 0,
        chargeType: item.chargeType ?? "",
        chargeValue: item.chargeValue ?? 0,
      };
    } else {
      // For DB items, send id_nb plus proc/charge fields.
      // The server currently returns the full AppInventoryItem on GET, but
      // proc/charge are enriched at search time and may not be on the raw
      // item row. Sending them here allows the server to persist and return
      // them once it supports storing extra fields for DB items.
      const dbItem: Record<string, unknown> = { id_nb: item.id_nb };
      // Reforged here: the server checks the stats against the original item.
      // A copy a keep forge made is stored by the server from its own record.
      if (item.reforgeBase && !item.reforged) {
        dbItem.id_nb = item.reforgeBase.id_nb ?? item.id_nb;
        dbItem.reforged = true;
        for (let i = 1; i <= 10; i++) {
          const key = `bonus${i}` as keyof InventoryItem;
          const typeKey = `bonus${i}Type` as keyof InventoryItem;
          dbItem[key] = item[key] ?? 0;
          dbItem[typeKey] = item[typeKey] ?? 0;
        }
      }
      if (item.procType) {
        dbItem.procType = item.procType;
        dbItem.procValue = item.procValue ?? 0;
      }
      if (item.chargeType) {
        dbItem.chargeType = item.chargeType;
        dbItem.chargeValue = item.chargeValue ?? 0;
      }
      cleanedItems[slot] = dbItem;
    }
  }

  return await httpPost(`templates/save`, {
    name,
    items: cleanedItems,
    classId,
    id,
    level,
    description,
    isPublic,
    sourceId,
  });
};

export const getTemplates = async (): Promise<{
  success: boolean;
  templates: Template[];
}> => {
  return await httpGet(`templates/get`);
};

export const getTemplatesByClass = async (
  classId: number,
): Promise<{ success: boolean; templates: Template[] }> => {
  return await httpPost(`templates/get-by-class`, { classId });
};

export const toggleTemplateFavourite = async (
  templateId: string,
): Promise<{ success: boolean; isFavourite: boolean }> => {
  return await httpPost(`templates/favourite/toggle`, { templateId });
};

export const getFavouriteTemplates = async (): Promise<{
  success: boolean;
  templates: Template[];
}> => {
  return await httpGet(`templates/get?type=favourites`);
};

export const getTemplateById = async (
  id: string,
): Promise<{ success: boolean; template?: Template }> => {
  const result: any = await httpGet(`templates/get?id=${id}`);
  if (result.success && result.templates && result.templates.length > 0) {
    return { success: true, template: result.templates[0] };
  }
  return { success: false };
};

export const deleteTemplate = async (
  templateId: string,
): Promise<{ success: boolean; error?: string }> => {
  return await httpPost(`templates/delete`, { templateId });
};
