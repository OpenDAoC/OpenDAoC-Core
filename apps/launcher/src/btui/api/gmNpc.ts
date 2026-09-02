import { httpGet, httpPost } from "../../http/http";

export type GmNpcAbilityKind = "spell" | "style";

export interface GmNpcAbility {
  id: string | number;
  id_nb?: string;
  name: string;
  level?: number;
  icon?: number;
  iconLocation?: number;
  spec?: string;
  line?: string;
  lineKey?: string;
  classIdHint?: number;
  classId?: number;
  type?: string;
  target?: string;
  damageType?: string;
  opening?: string;
  growthRate?: number;
  description?: string;
}

export interface GmNpcDetails {
  id: string | number;
  name: string;
  level?: number;
  realm?: string | number;
  region?: string;
  zone?: string;
  model?: number;
  guildName?: string;
  packageId?: string;
  flags?: string[];
  stats?: Record<string, string | number | undefined>;
  spells?: GmNpcAbility[];
  styles?: GmNpcAbility[];
}

const toQuery = (params: Record<string, string | number | undefined>) => {
  const query = new URLSearchParams();
  Object.entries(params).forEach(([key, value]) => {
    if (value !== undefined && value !== "") {
      query.set(key, String(value));
    }
  });
  return query.toString();
};

export const getSelectedGmNpc = async (): Promise<{
  success: boolean;
  npc?: GmNpcDetails;
  error?: string;
}> => {
  return await httpGet("gm/npc/selected");
};

export const getGmNpc = async (
  npcId: string | number,
): Promise<{ success: boolean; npc?: GmNpcDetails; error?: string }> => {
  return await httpGet(`gm/npc/get?${toQuery({ npcId })}`);
};

export const searchGmNpcAbilities = async (
  kind: GmNpcAbilityKind,
  query: string,
): Promise<{
  success: boolean;
  results?: GmNpcAbility[];
  error?: string;
}> => {
  return await httpGet(`gm/npc/${kind}s/search?${toQuery({ query })}`);
};

export const addGmNpcAbility = async (
  npcId: string | number,
  kind: GmNpcAbilityKind,
  abilityId: string | number,
): Promise<{ success: boolean; npc?: GmNpcDetails; error?: string }> => {
  return await httpPost(`gm/npc/${kind}s/add`, {
    npcId,
    abilityId,
  });
};

export const removeGmNpcAbility = async (
  npcId: string | number,
  kind: GmNpcAbilityKind,
  abilityId: string | number,
): Promise<{ success: boolean; npc?: GmNpcDetails; error?: string }> => {
  return await httpPost(`gm/npc/${kind}s/remove`, {
    npcId,
    abilityId,
  });
};
