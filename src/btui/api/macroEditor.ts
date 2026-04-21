import { httpGet } from "../../http/http";

export interface MacroEditorMacro {
  objectId?: string;
  name: string;
  icon: number;
  command: string;
  dirty?: boolean;
}

export interface MacroEditorSkill {
  id: number;
  name: string;
  icon: number;
  level: number;
  lineKey?: string;
  lineName?: string;
  category?: string;
}

export interface MacroEditorCharge {
  itemId: string;
  chargeIndex: 1 | 2;
  spellName: string;
  icon: number;
}

export interface MacroEditorItem {
  id: string;
  name: string;
  icon: number;
}

export interface MacroEditorDataResponse {
  success: boolean;
  activeSpecId: number;
  macros: MacroEditorMacro[];
  abilities: MacroEditorSkill[];
  spells: MacroEditorSkill[];
  styles: MacroEditorSkill[];
  charges: MacroEditorCharge[];
  items: MacroEditorItem[];
  error?: string;
}

export const getMacroEditorData =
  async (): Promise<MacroEditorDataResponse> => {
    return await httpGet("macros/editor-data");
  };
