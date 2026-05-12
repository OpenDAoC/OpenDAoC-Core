import { httpGet } from "../../http/http";

export interface SequenceEditorSequence {
  objectId?: string;
  name: string;
  icon: number;
  command: string;
  dirty?: boolean;
}

export interface SequenceEditorSkill {
  id: number;
  name: string;
  icon: number;
  level: number;
  lineKey?: string;
  lineName?: string;
  category?: string;
}

export interface SequenceEditorCharge {
  itemId: string;
  chargeIndex: 1 | 2;
  spellName: string;
  icon: number;
}

export interface SequenceEditorItem {
  id: string;
  name: string;
  icon: number;
}

export interface SequenceEditorDataResponse {
  success: boolean;
  activeSpecId: number;
  macros: SequenceEditorSequence[];
  abilities: SequenceEditorSkill[];
  spells: SequenceEditorSkill[];
  styles: SequenceEditorSkill[];
  charges: SequenceEditorCharge[];
  items: SequenceEditorItem[];
  error?: string;
}

export const getSequenceEditorData =
  async (): Promise<SequenceEditorDataResponse> => {
    return await httpGet("macros/editor-data");
  };
