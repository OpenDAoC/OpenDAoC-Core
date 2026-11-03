import type { CraftRecipe } from "../craft/index";
import { eCraftingSkill } from "../../util";
import { PlayerInfo } from "../api/player";

// The normal Craft window shows recipes up to 200 points above the player's
// skill. Template Builder craft actions must use the same unlock boundary.
export const RECIPE_VISIBILITY_SKILL_BUFFER = 200;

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

export function getCraftItemColor(
  playerInfo: PlayerInfo,
  chosenCraftSkill: eCraftingSkill,
  item: any,
): string {
  switch (getCraftItemClassName(playerInfo, chosenCraftSkill, item)) {
    case "daoc-gray":
      return "#a5a5a5";
    case "daoc-green":
      return "#94ef7b";
    case "daoc-blue":
      return "#6363fb";
    case "daoc-yellow":
      return "#f6ef00";
    case "daoc-orange":
      return "#fe8331";
    case "daoc-red":
      return "#f50000";
    default:
      return "#ad29f2";
  }
}

export function getCraftSkill(
  playerInfo: PlayerInfo | undefined,
  chosenCraftSkill: eCraftingSkill,
): number {
  if (!chosenCraftSkill) return 0;
  if (!playerInfo?.craftSkills) return 0;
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

export function isCraftRecipeUnlocked(
  playerInfo: PlayerInfo | undefined,
  chosenCraftSkill: eCraftingSkill,
  recipe: { skill?: number } | null | undefined,
): boolean {
  if (
    !playerInfo ||
    !chosenCraftSkill ||
    !recipe ||
    typeof recipe.skill !== "number"
  ) {
    return false;
  }

  return (
    recipe.skill <=
    getCraftSkill(playerInfo, chosenCraftSkill) + RECIPE_VISIBILITY_SKILL_BUFFER
  );
}

export interface OrderCancelState {
  canCancel: boolean;
  minutesRemaining: number | null;
  statusLabel: string;
}

function toMinutes(raw: any): number {
  if (typeof raw === "number") return Number.isFinite(raw) ? raw : NaN;
  if (typeof raw === "string" && raw.trim() !== "") return Number(raw);
  return NaN;
}

function formatCancelDelay(minutes: number): string {
  const remaining = Math.max(1, Math.ceil(minutes));
  const hours = Math.floor(remaining / 60);
  const rest = remaining % 60;
  return hours > 0 ? `${hours}h ${rest}m` : `${rest}m`;
}

export function getAssignedOrderCancelState(order: any): OrderCancelState {
  const minutes = toMinutes(
    order?.cancelMinutesRemaining ?? order?.cancel_minutes_remaining,
  );

  if (Number.isNaN(minutes)) {
    return {
      canCancel: false,
      minutesRemaining: null,
      statusLabel: "Cancel availability unavailable",
    };
  }
  if (minutes <= 0) {
    return {
      canCancel: true,
      minutesRemaining: 0,
      statusLabel: "You can cancel this order now.",
    };
  }
  return {
    canCancel: false,
    minutesRemaining: minutes,
    statusLabel: `Cancelable in ${formatCancelDelay(minutes)}`,
  };
}

export function getCancelOrderErrorMessage(res: any): string {
  const minutes = toMinutes(res?.minutesRemaining ?? res?.minutes_remaining);
  if (!Number.isNaN(minutes) && minutes > 0) {
    return `You can cancel this order in ${formatCancelDelay(minutes)}.`;
  }
  return res?.error ?? "Failed to cancel order";
}

// The bought ingredients arrive as inventory pushes, so nothing here reads the
// inventory back.
export async function buyQueueIngredients(
  calculateQueueIngredients: any[],
  buyIngredients: any,
  setBuyError: any,
  buyFull = false,
) {
  const ingredients = buyFull
    ? calculateQueueIngredients
        .filter((ing) => ing.needed > 0)
        .map((ing) => ({ id_nb: ing.id_nb, count: ing.needed }))
    : calculateQueueIngredients
        .filter((ing) => ing.needed > ing.currentCount)
        .map((ing) => ({
          id_nb: ing.id_nb,
          count: ing.needed - ing.currentCount,
        }));

  if (ingredients.length === 0) return;

  const { error } = await buyIngredients(ingredients);
  if (error) {
    setBuyError(error);
    return;
  }

  setBuyError("");
}

export async function onBuyIngredients(
  craftQueue: Array<{ item: any; count: number }>,
  calculateQueueIngredients: any[],
  buyIngredients: any,
  setBuyError: any,
  selectedRecipe: any,
  buyFull = false,
) {
  console.log("[Craft] onBuyIngredients", { buyFull });

  // If queue has items, buy queue ingredients
  if (craftQueue.length > 0) {
    await buyQueueIngredients(
      calculateQueueIngredients,
      buyIngredients,
      setBuyError,
      buyFull,
    );
    return;
  }

  // Otherwise, buy ingredients for selected item
  if (!selectedRecipe) return;
  const { error } = await buyIngredients(
    selectedRecipe?.ingredients.map((a: any) => ({
      id_nb: a.id_nb,
      count: buyFull ? a.needed : a.needed - a.currentCount,
    })),
  );
  if (error) {
    console.log("[Craft] error", error);
    setBuyError(error);
    return;
  }
}
