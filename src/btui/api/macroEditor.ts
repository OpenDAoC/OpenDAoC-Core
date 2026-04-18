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

export interface MacroEditorDataResponse {
  success: boolean;
  activeSpecId: number;
  macros: MacroEditorMacro[];
  abilities: MacroEditorSkill[];
  spells: MacroEditorSkill[];
  styles: MacroEditorSkill[];
  error?: string;
}

export const getMacroEditorData =
  async (): Promise<MacroEditorDataResponse> => {
    return await httpGet("macros/editor-data");
  };
