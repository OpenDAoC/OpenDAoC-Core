import { httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export type ExtractionKind = "glow" | "skin";

export interface ExtractionItem {
  item: InventoryItem;
  primed: boolean;
  primedBy?: string;
  primingProgress: number;
  primingPointsNeeded: number;
  primingBasePoints: number;
  primingComplete: boolean;
  extractionCount: number;
  capturedModel: number;
  capturedGlow: number;
  canPrime: boolean;
  primeFailureReason?: string;
  canExtractGlow: boolean;
  glowFailureReason?: string;
  canExtractSkin: boolean;
  skinFailureReason?: string;
}

export interface FrontierResourceCarryCaps {
  albion: number;
  midgard: number;
  hibernia: number;
  veilDust: number;
}

export interface ExtractionState {
  success: boolean;
  error?: string;
  hasSkinExtraction: boolean;
  hasGlowExtraction: boolean;
  atKeep: boolean;
  keepFailureReason?: string;
  primingResourceCost: number;
  extractionResourceCost: number;
  requiredCraftingSkill: number;
  frontierResourceCarryCap: number;
  frontierResourceCarryCaps?: FrontierResourceCarryCaps;
  resources: {
    albion: number;
    midgard: number;
    hibernia: number;
    veilDust: number;
  };
  items: ExtractionItem[];
}

export interface ExtractionActionResponse {
  success: boolean;
  error?: string;
  pattern?: InventoryItem | null;
  item?: ExtractionItem;
}

export const getExtractionState = async (): Promise<ExtractionState> => {
  return await httpPost("extraction/state", {});
};

export const primeItemForExtraction = async (
  itemObjectId: string,
): Promise<ExtractionActionResponse> => {
  return await httpPost("extraction/prime", { itemObjectId });
};

export const extractPatternFromItem = async (
  itemObjectId: string,
  kind: ExtractionKind,
): Promise<ExtractionActionResponse> => {
  return await httpPost("extraction/extract", { itemObjectId, kind });
};
