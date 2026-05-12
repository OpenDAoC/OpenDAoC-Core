import { httpGet, httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export interface Template {
  id: string;
  name: string;
  classId: number;
  level?: number;
  accountName: string;
  isOwner: boolean;
  isFavourite: boolean;
  items: Record<string, InventoryItem | null>;
  lastTimeRowUpdated?: string;
}

export const saveTemplate = async (
  name: string,
  items: Record<string, InventoryItem | null>,
  classId: number,
  id?: string,
  level?: number,
): Promise<{
  success: boolean;
  templateId?: string;
  lastTimeRowUpdated?: string;
  error?: string;
}> => {
  return await httpPost(`templates/save`, {
    name,
    items,
    classId,
    id,
    level,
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
