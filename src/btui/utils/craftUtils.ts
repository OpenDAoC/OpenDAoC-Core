import { CraftRecipe } from "../craft/index";
import { eCraftingSkill } from "../../util";
import { PlayerInfo } from "../api/player";

export interface CraftQueueEntry {
  item: CraftRecipe;
  count: number;
}

export function getCraftItemClassName(
  playerInfo: PlayerInfo,
  chosenCraftSkill: eCraftingSkill,
  item: any,
): string {
  const delta = item.skill - getCraftSkill(playerInfo, chosenCraftSkill);
  if (delta <= -50) {
    return "daoc-gray";
  }
  if (delta <= -31) {
    return "daoc-green";
  }
  if (delta <= -11) {
    return "daoc-blue";
  }
  if (delta <= 0) {
    return "daoc-yellow";
  }
  if (delta <= 19) {
    return "daoc-orange";
  }
  if (delta <= 49) {
    return "daoc-red";
  }
  return "daoc-purple";
}

export function getCraftSkill(
  playerInfo: PlayerInfo,
  chosenCraftSkill: eCraftingSkill,
): number {
  if (!chosenCraftSkill) return 0;
  console.log(`[Craft] getCraftSKill:  ${JSON.stringify(playerInfo)}`);
  //
  switch (chosenCraftSkill) {
    case eCraftingSkill.ArmorCrafting:
      return playerInfo?.craftSkills["ArmorCrafting"];
    case eCraftingSkill.WeaponCrafting:
      return playerInfo?.craftSkills["WeaponCrafting"];
    case eCraftingSkill.MetalWorking:
      return playerInfo?.craftSkills["MetalWorking"];
    case eCraftingSkill.LeatherCrafting:
      return playerInfo?.craftSkills["LeatherCrafting"];
    case eCraftingSkill.SpellCrafting:
      return playerInfo?.craftSkills["SpellCrafting"];
    case eCraftingSkill.WoodWorking:
      return playerInfo?.craftSkills["WoodWorking"];
  }
  return playerInfo?.craftSkills[eCraftingSkill[chosenCraftSkill]] || 1;
}

export async function buyQueueIngredients(
  calculateQueueIngredients: any[],
  buyIngredients: any,
  refetchInventory: any,
  setBuyError: any,
) {
  const missingIngredients = calculateQueueIngredients
    .filter((ing) => ing.needed > ing.currentCount)
    .map((ing) => ({
      id_nb: ing.id_nb,
      count: ing.needed - ing.currentCount,
    }));

  if (missingIngredients.length === 0) return;

  const { error } = await buyIngredients(missingIngredients);
  if (error) {
    setBuyError(error);
    return;
  }

  setBuyError("");
  refetchInventory();
}

export async function onBuyIngredients(
  craftQueue: Array<{ item: any; count: number }>,
  calculateQueueIngredients: any[],
  buyIngredients: any,
  refetchInventory: any,
  setBuyError: any,
  selectedRecipe: any,
) {
  console.log("[Craft] onBuyIngredients");

  // If queue has items, buy queue ingredients
  if (craftQueue.length > 0) {
    await buyQueueIngredients(
      calculateQueueIngredients,
      buyIngredients,
      refetchInventory,
      setBuyError,
    );
    return;
  }

  // Otherwise, buy ingredients for selected item
  if (!selectedRecipe) return;
  const { error } = await buyIngredients(
    selectedRecipe?.ingredients.map((a: any) => ({
      id_nb: a.id_nb,
      count: a.needed - a.currentCount,
    })),
  );
  if (error) {
    console.log("[Craft] error", error);
    console.log("[Craft] getInventoryItems onBuyIngredients Error");
    refetchInventory();
    setBuyError(error);
    return;
  }
}
