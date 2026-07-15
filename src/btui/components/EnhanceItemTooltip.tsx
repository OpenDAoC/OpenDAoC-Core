import { eCraftingSkill } from "../../util";
import {
  getEnhancementMaterialError,
  getPreferredEnhancementOption,
  ItemToEnhance,
  ItemToEnhanceError,
} from "../enhance";

interface Props {
  item: ItemToEnhance;
  playerCrafterName: string;
  preferredSkill?: eCraftingSkill;
  mode?: "seals" | "materials";
}
export default function EnhanceItemTooltip({
  item,
  preferredSkill,
  mode,
}: Props) {
  if (!item) {
    return <></>;
  }

  const option = getPreferredEnhancementOption(item, preferredSkill, mode);
  const errorMessage =
    getEnhancementMaterialError(option) || ItemToEnhanceError(item);

  if (errorMessage) {
    return (
      <div className="flex justify-start items-start easyFont pointer-events-none text-[13px] text-red-500 bg-neutral-900 border border-neutral-700 p-2">
        {errorMessage}
      </div>
    );
  }

  return null;
}
