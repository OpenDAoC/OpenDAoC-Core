import { httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";

const CRAFT_RECIPE_CACHE_MS = 1200000;

/**
 * Unit prices (copper) for every ingredient of the given craft skills, keyed by
 * lowercase id_nb. The recipe payloads are large, so this shares the craft
 * window's 20-minute localStorage cache — same key, same shape — and only a
 * miss hits the server.
 */
export async function fetchIngredientPrices(
  skills: Iterable<eCraftingSkill>,
  realm: number | undefined,
): Promise<Record<string, number>> {
  const priceMap: Record<string, number> = {};
  await Promise.all(
    [...skills].map(async (skill) => {
      const cacheKey = `craftRecipes_${skill}_realm${realm}`;
      let recipes: any = null;
      const cached = localStorage.getItem(cacheKey);
      if (cached) {
        try {
          const parsed = JSON.parse(cached);
          if (parsed.expireTime > Date.now()) recipes = parsed;
        } catch {}
      }
      if (!recipes) {
        const response = await httpPost("craft/recipes", {
          type: skill,
          realm,
        });
        recipes = response?.recipes;
        if (recipes?.success) {
          try {
            localStorage.setItem(
              cacheKey,
              JSON.stringify({
                recipes: recipes.recipes,
                ingredients: recipes.ingredients,
                expireTime: Date.now() + CRAFT_RECIPE_CACHE_MS,
              }),
            );
          } catch {}
        }
      }
      for (const ing of recipes?.ingredients ?? []) {
        if (ing.id_nb) priceMap[ing.id_nb.toLowerCase()] = ing.price ?? 0;
      }
    }),
  );
  return priceMap;
}

export interface IngredientCost {
  total: number;
  /** False when a recipe was missing or an ingredient had no listed price. */
  complete: boolean;
}

/**
 * Cost of a recipe's ingredient list. An ingredient the price list doesn't
 * cover is reported rather than silently counted as free.
 */
export const priceIngredients = (
  ingredients: any[] | undefined,
  prices: Record<string, number> | null,
): IngredientCost => {
  if (!ingredients?.length) return { total: 0, complete: false };
  let total = 0;
  let complete = true;
  for (const ing of ingredients) {
    const price = prices?.[ing.id_nb?.toLowerCase()];
    if (price == null) complete = false;
    else total += price * ing.count;
  }
  return { total, complete };
};
