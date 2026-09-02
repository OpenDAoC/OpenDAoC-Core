// Type definitions for the DelveWindow component

export interface TemplateItem {
  id: string;
  name: string;
  model: number;
  level: number;
  object_type: number;
  dps_af?: number;
  spd_abs?: number;
  damage_type?: number;
  count?: number;
  isTrash?: boolean;
  [key: string]: any; // For additional item properties like bonuses
}

export interface DelveWindowProps {
  text: string;
  items: TemplateItem[];
}

export interface ParsedSegment {
  type: "text" | "item" | "spell" | "player";
  content: string;
  itemId?: string;
  item?: TemplateItem;
  templateType?: string;
  templateValue?: string;
}

// Enum for template types for type safety
export enum TemplateType {
  ITEM = "item",
  SPELL = "spell",
  PLAYER = "player",
}

// Color mapping for different template types
export const TEMPLATE_COLORS = {
  [TemplateType.ITEM]: {
    existing:
      "bg-blue-900/50 border-blue-400/50 text-blue-200 hover:bg-blue-800/60",
    missing: "bg-red-900/50 border-red-400/50 text-red-200",
  },
  [TemplateType.SPELL]:
    "bg-purple-900/50 border-purple-400/50 text-purple-200 hover:bg-purple-800/60",
  [TemplateType.PLAYER]:
    "bg-green-900/50 border-green-400/50 text-green-200 hover:bg-green-800/60",
} as const;
