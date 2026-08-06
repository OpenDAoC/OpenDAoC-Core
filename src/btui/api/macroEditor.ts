import { httpGet } from "../../http/http";
import type { IconKind } from "../../icons";

/** Which table an `icon` on these payloads is a row in. The server decides it
 *  (see IconKind.cs) because the id spaces overlap and the number alone cannot
 *  be read: an ability icon is usually an icons.csv row but is a spell id when
 *  it is too large to be one. */

export interface SequenceEditorSequence {
  objectId?: string;
  name: string;
  icon: number;
  iconKind?: IconKind;
  command: string;
  dirty?: boolean;
}

export interface SequenceEditorSkill {
  id: number;
  name: string;
  icon: number;
  iconKind?: IconKind;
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
  iconKind?: IconKind;
}

export interface SequenceEditorItem {
  id: string;
  name: string;
  icon: number;
  iconKind?: IconKind;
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
