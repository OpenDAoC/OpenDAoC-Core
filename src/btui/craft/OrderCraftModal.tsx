import React, { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { toast } from "react-toastify";
import { eCraftingSkill, eInventorySlot, getItemImageUrl2 } from "../../util";
import { buyIngredients, craftItem } from "../api/inventory";
import { httpPost } from "../../http/http";
import DAoCGold from "../components/DAoCGold";
import {
  BTButton,
  BTChip,
  BTContentWell,
  BTEmptyState,
  BTHeaderBar,
  BTItemSlot,
  BTPanel,
  BTSectionLabel,
  Text,
} from "../design-system";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";
import armorCraftData from "../../data/crafting/craft_armorcraft.json";
import weaponCraftData from "../../data/crafting/craft_weaponcraft.json";
import clothworkingData from "../../data/crafting/craft_clothworking.json";
import leathercraftingData from "../../data/crafting/craft_leathercrafting.json";
import metalworkingData from "../../data/crafting/craft_metalworking.json";
import tailoringData from "../../data/crafting/craft_tailoring.json";
import woodworkingData from "../../data/crafting/craft_woodworking.json";
import fletchingData from "../../data/crafting/craft_fletching.json";
import alchemyData from "../../data/crafting/craft_alchemy.json";

// ── Lookups ──────────────────────────────────────────────────────────────────

const normalizeRecipeKey = (value?: string | null) =>
  (value ?? "").trim().toLowerCase();

const ALL_CRAFT_RECIPES: any[] = [
  ...(spellcraftData as any[]),
  ...(armorCraftData as any[]),
  ...(weaponCraftData as any[]),
  ...(clothworkingData as any[]),
  ...(leathercraftingData as any[]),
  ...(metalworkingData as any[]),
  ...(tailoringData as any[]),
  ...(woodworkingData as any[]),
  ...(fletchingData as any[]),
  ...(alchemyData as any[]),
];

const RECIPE_BY_KEY: Record<string, any> = {};
for (const r of ALL_CRAFT_RECIPES) {
  const keys = [r.id_nb, r.name, r.item?.id_nb, r.item?.name]
    .map((value) => normalizeRecipeKey(value))
    .filter(Boolean);
  for (const key of keys) {
    if (!RECIPE_BY_KEY[key]) {
      RECIPE_BY_KEY[key] = r;
    }
  }
}

const SPELLCRAFT_RECIPE_BY_KEY: Record<string, any> = {};
for (const r of spellcraftData as any[]) {
  const keys = [r.id_nb, r.name, r.item?.id_nb, r.item?.name]
    .map((value) => normalizeRecipeKey(value))
    .filter(Boolean);
  for (const key of keys) {
    if (!SPELLCRAFT_RECIPE_BY_KEY[key]) {
      SPELLCRAFT_RECIPE_BY_KEY[key] = r;
    }
  }
}

const resolveRecipe = (...candidates: Array<string | undefined | null>) => {
  for (const candidate of candidates) {
    const key = normalizeRecipeKey(candidate);
    if (key && RECIPE_BY_KEY[key]) {
      return RECIPE_BY_KEY[key];
    }
  }
  return null;
};

const resolveSpellcraftRecipe = (
  ...candidates: Array<string | undefined | null>
) => {
  for (const candidate of candidates) {
    const key = normalizeRecipeKey(candidate);
    if (key && SPELLCRAFT_RECIPE_BY_KEY[key]) {
      return SPELLCRAFT_RECIPE_BY_KEY[key];
    }
  }
  return null;
};

const SLOT_NAME_TO_ITEM_TYPE: Record<string, number> = {
  helm: eInventorySlot.HeadArmor,
  torso: eInventorySlot.TorsoArmor,
  arms: eInventorySlot.ArmsArmor,
  hands: eInventorySlot.HandsArmor,
  legs: eInventorySlot.LegsArmor,
  boots: eInventorySlot.FeetArmor,
  "right hand": eInventorySlot.RightHandWeapon,
  "left hand": eInventorySlot.LeftHandWeapon,
  "two hand": eInventorySlot.TwoHandWeapon,
  distance: eInventorySlot.DistanceWeapon,
};

const scoreRecipeMatch = (
  recipe: any,
  candidateKeys: string[],
  targetLevel?: number,
  targetDpsOrAf?: number,
) => {
  let score = 0;
  const recipeKeys = [
    recipe.id_nb,
    recipe.name,
    recipe.item?.id_nb,
    recipe.item?.name,
  ]
    .map((value) => normalizeRecipeKey(value))
    .filter(Boolean);

  if (candidateKeys.some((candidate) => recipeKeys.includes(candidate))) {
    score += 1000;
  }
  if (
    targetDpsOrAf != null &&
    targetDpsOrAf > 0 &&
    recipe.item?.dps_af === targetDpsOrAf
  ) {
    score += 200;
  }
  if (
    targetLevel != null &&
    targetLevel > 0 &&
    recipe.item?.level === targetLevel
  ) {
    score += 100;
  }
  if (targetLevel != null && targetLevel > 0 && recipe.item?.level != null) {
    score -= Math.abs(recipe.item.level - targetLevel);
  }

  return score;
};

const resolveCraftedOrderRecipe = (
  stats: OrderStats,
  order: any,
  realm: number,
) => {
  const targetLevel = stats.craftedItem?.level ?? stats.armor?.level;
  const targetDpsOrAf = stats.craftedItem?.dpsOrAf ?? stats.armor?.af;
  const itemType = SLOT_NAME_TO_ITEM_TYPE[normalizeRecipeKey(stats.slotName)];
  const candidateKeys = [
    stats.craftedItem?.itemIdNb,
    stats.craftedItem?.itemName,
    stats.armor?.itemIdNb,
    stats.armor?.itemName,
    order.itemIdNb,
    order.item_id_nb,
    order.itemName,
    order.item_name,
  ]
    .map((value) => normalizeRecipeKey(value))
    .filter(Boolean);

  const candidates = ALL_CRAFT_RECIPES.filter((recipe) => {
    if (realm > 0 && recipe.realm !== realm) return false;
    if (itemType && recipe.item?.item_type !== itemType) return false;
    if (
      targetDpsOrAf != null &&
      targetDpsOrAf > 0 &&
      recipe.item?.dps_af != null &&
      recipe.item.dps_af !== targetDpsOrAf
    ) {
      return false;
    }
    return true;
  });

  if (candidates.length === 0) return null;

  return [...candidates].sort(
    (a, b) =>
      scoreRecipeMatch(b, candidateKeys, targetLevel, targetDpsOrAf) -
      scoreRecipeMatch(a, candidateKeys, targetLevel, targetDpsOrAf),
  )[0];
};

// ── Types ─────────────────────────────────────────────────────────────────────

interface OrderStats {
  slotName?: string;
  armor?: {
    itemIdNb?: string;
    itemName?: string;
    level?: number;
    af?: number;
    minQuality?: number;
  } | null;
  craftedItem?: {
    itemIdNb?: string;
    itemName?: string;
    level?: number;
    dpsOrAf?: number;
    minQuality?: number;
  } | null;
  gems?: Array<{
    itemIdNb?: string;
    item_id_nb?: string;
    itemName?: string;
    item_name?: string;
    bonusType?: number;
    bonusValue?: number;
    imbue?: number;
  }>;
}

interface Props {
  order: any;
  stats: OrderStats;
  realm: number;
  iconVersion: "old" | "new" | undefined;
  onClose: () => void;
}

type ActionState = "idle" | "buying" | "crafting";

// ── Component ─────────────────────────────────────────────────────────────────

const OrderCraftModal: React.FC<Props> = ({
  order,
  stats,
  realm,
  iconVersion,
  onClose,
}) => {
  const [actionState, setActionState] = useState<Record<string, ActionState>>(
    {},
  );
  const [ingredientPrices, setIngredientPrices] = useState<
    Record<string, number>
  >({});

  const fallbackOrderRecipe =
    resolveCraftedOrderRecipe(stats, order, realm) ??
    resolveRecipe(
      stats.craftedItem?.itemIdNb,
      stats.craftedItem?.itemName,
      stats.armor?.itemIdNb,
      stats.armor?.itemName,
      order.itemIdNb,
      order.item_id_nb,
      order.itemName,
      order.item_name,
    );
  const armorRecipe = fallbackOrderRecipe;
  const gems: NonNullable<OrderStats["gems"]> = stats.gems ?? [];

  // Fetch ingredient prices on open for the resolved craft skills.
  useEffect(() => {
    let cancelled = false;
    const fetch = async () => {
      const skills = new Set<eCraftingSkill>([eCraftingSkill.SpellCrafting]);
      if (fallbackOrderRecipe?.skillType != null) {
        skills.add(fallbackOrderRecipe.skillType as eCraftingSkill);
      }
      const priceMap: Record<string, number> = {};
      await Promise.all(
        [...skills].map(async (skill) => {
          const cacheKey = `craftRecipes_${skill}_realm${realm}`;
          let res: any = null;
          const cached = localStorage.getItem(cacheKey);
          if (cached) {
            try {
              const parsed = JSON.parse(cached);
              if (parsed.expireTime > Date.now()) res = parsed;
            } catch {}
          }
          if (!res) {
            const response = await httpPost("craft/recipes", {
              type: skill,
              realm,
            });
            res = response?.recipes;
          }
          if (res?.ingredients) {
            for (const ing of res.ingredients) {
              if (ing.id_nb) priceMap[ing.id_nb.toLowerCase()] = ing.price ?? 0;
            }
          }
        }),
      );
      if (!cancelled) {
        setIngredientPrices(priceMap);
      }
    };
    fetch().catch(console.error);
    return () => {
      cancelled = true;
    };
  }, [fallbackOrderRecipe, realm]);

  const setKey = (key: string, state: ActionState) =>
    setActionState((prev) => ({ ...prev, [key]: state }));

  const handleBuyArmor = async () => {
    if (!armorRecipe) return;
    setKey("__armor__", "buying");
    try {
      const ingredients = armorRecipe.ingredients.map((i: any) => ({
        id_nb: i.id_nb,
        count: i.count,
      }));
      await buyIngredients(ingredients);
    } catch (e) {
      console.error("[OrderCraftModal] buyArmor error", e);
    } finally {
      setKey("__armor__", "idle");
    }
  };

  const handleCraftArmor = async () => {
    if (!armorRecipe) return;
    setKey("__armor__", "crafting");
    try {
      await craftItem(
        armorRecipe.id_nb,
        armorRecipe.skillType as eCraftingSkill,
        1,
      );
    } catch (e) {
      console.error("[OrderCraftModal] craftArmor error", e);
    } finally {
      setKey("__armor__", "idle");
    }
  };

  const handleBuyGem = async (idNb: string, displayName: string) => {
    const key = normalizeRecipeKey(idNb || displayName);
    const rec = resolveSpellcraftRecipe(idNb, displayName);
    if (!rec?.ingredients?.length) {
      toast.error(`No recipe found for ${displayName}`);
      return;
    }
    setKey(key, "buying");
    try {
      const ingredients = rec.ingredients.map((i: any) => ({
        id_nb: i.id_nb,
        count: i.count,
      }));
      const res = await buyIngredients(ingredients);
      if (res?.error) {
        toast.error(res.error);
      } else {
        toast.success(`Bought ingredients for ${displayName}`);
      }
    } catch (e) {
      toast.error(`Error buying ingredients for ${displayName}`);
    } finally {
      setKey(key, "idle");
    }
  };

  const handleCraftGem = async (idNb: string, displayName: string) => {
    const key = normalizeRecipeKey(idNb || displayName);
    const rec = resolveSpellcraftRecipe(idNb, displayName);
    if (!rec?.id_nb) {
      toast.error(`No recipe found for ${displayName}`);
      return;
    }
    setKey(key, "crafting");
    try {
      const res = await craftItem(rec.id_nb, eCraftingSkill.SpellCrafting, 1);
      if (res?.success) {
        toast.success(`Crafted ${displayName}`);
      } else {
        toast.error(res?.error || `Failed to craft ${displayName}`);
      }
    } catch (e) {
      toast.error(`Error crafting ${displayName}`);
    } finally {
      setKey(key, "idle");
    }
  };

  // ── Cost totals ──────────────────────────────────────────────────────────────

  const armorCost = armorRecipe
    ? (armorRecipe.ingredients ?? []).reduce(
        (s: number, i: any) =>
          s + (ingredientPrices[i.id_nb?.toLowerCase()] ?? 0) * i.count,
        0,
      )
    : 0;

  const gemsCost = gems.reduce((total, g) => {
    const rec = resolveSpellcraftRecipe(
      g.itemIdNb,
      g.item_id_nb,
      g.itemName,
      g.item_name,
    );
    if (!rec?.ingredients) return total;
    return (
      total +
      rec.ingredients.reduce(
        (s: number, i: any) =>
          s + (ingredientPrices[i.id_nb?.toLowerCase()] ?? 0) * i.count,
        0,
      )
    );
  }, 0);

  const displayName =
    order.itemName ?? order.item_name ?? stats.armor?.itemName ?? "Order";

  return createPortal(
    <div
      className="fixed inset-0 z-[99990] flex items-center justify-center p-4"
      style={{ background: "rgba(0,0,0,0.72)" }}
      onClick={onClose}
    >
      <BTPanel
        variant="framed"
        className="flex max-h-[550px] w-[560px] flex-col overflow-hidden p-0 shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <BTHeaderBar surface="solid" className="px-4">
          <Text variant="title" tone="gold" truncate>
            Craft — {displayName}
          </Text>
          <BTButton
            variant="toolbar"
            surface="flat"
            onClick={onClose}
            className="h-[24px] min-w-0 px-[8px] text-[11px]"
          >
            x
          </BTButton>
        </BTHeaderBar>

        {/* Body */}
        <div className="flex-1 overflow-y-auto px-4 py-3 space-y-3">
          {/* ── Armor Piece ─────────────────────────────────────────────── */}
          {armorRecipe && (
            <div>
              <BTSectionLabel className="mb-1.5">Order Item</BTSectionLabel>
              <BTContentWell surface="solid" className="space-y-2.5 p-3">
                <div className="flex items-center gap-3">
                  <BTItemSlot
                    background={getItemImageUrl2(
                      armorRecipe.model,
                      1,
                      iconVersion,
                    )}
                    size={32}
                    surface="flat"
                  />
                  <div className="flex-1 min-w-0">
                    <Text
                      as="div"
                      variant="bodyBold"
                      truncate
                      className="text-slate-100"
                    >
                      {armorRecipe.name}
                    </Text>
                    {stats.armor?.minQuality != null && (
                      <Text as="div" variant="caption" tone="muted">
                        Min Quality: {stats.armor.minQuality}%
                      </Text>
                    )}
                    <Text as="div" variant="caption" tone="muted">
                      {armorRecipe.item?.dps_af
                        ? `AF ${armorRecipe.item.dps_af} · `
                        : ""}
                      Skill {armorRecipe.skill}
                    </Text>
                  </div>
                  <div className="flex items-center gap-1.5 flex-shrink-0">
                    <BTButton
                      variant="toolbar"
                      surface="flat"
                      disabled={
                        actionState["__armor__"] != null &&
                        actionState["__armor__"] !== "idle"
                      }
                      onClick={handleBuyArmor}
                      className="h-[26px] min-w-0 px-[10px] text-[10px]"
                    >
                      {actionState["__armor__"] === "buying" ? "…" : "Buy"}
                    </BTButton>
                    <BTButton
                      variant="toolbar"
                      surface="flat"
                      disabled={
                        actionState["__armor__"] != null &&
                        actionState["__armor__"] !== "idle"
                      }
                      onClick={handleCraftArmor}
                      className="h-[26px] min-w-0 px-[10px] text-[10px]"
                    >
                      {actionState["__armor__"] === "crafting" ? "…" : "Craft"}
                    </BTButton>
                  </div>
                </div>
                {armorRecipe.ingredients?.length > 0 && (
                  <div>
                    <BTSectionLabel className="mb-1.5 text-[9px]">
                      Ingredients
                    </BTSectionLabel>
                    <div className="flex flex-wrap gap-1.5">
                      {armorRecipe.ingredients.map((ing: any, ii: number) => (
                        <BTChip
                          key={ii}
                          surface="flat"
                          tone="soft"
                          className="inline-flex items-center gap-1.5 overflow-hidden pl-0 pr-2"
                          title={ing.name}
                        >
                          <BTItemSlot
                            background={getItemImageUrl2(
                              ing.model,
                              0.75,
                              iconVersion,
                            )}
                            size={24}
                            surface="flat"
                          />
                          <Text variant="caption" className="text-slate-200/80">
                            ×{ing.count}
                          </Text>
                          <Text
                            variant="caption"
                            tone="muted"
                            truncate
                            className="max-w-[80px]"
                          >
                            {ing.name}
                          </Text>
                        </BTChip>
                      ))}
                    </div>
                  </div>
                )}
              </BTContentWell>
            </div>
          )}

          {/* ── SC Gems ──────────────────────────────────────────────────── */}
          {gems.length > 0 && (
            <div>
              <BTSectionLabel className="mb-1.5">
                SC Gems ({gems.length})
              </BTSectionLabel>
              <BTContentWell
                surface="solid"
                className="divide-y divide-neutral-900 p-0"
              >
                {gems.map((g, idx) => {
                  const gemName = g.itemName ?? g.item_name ?? `Gem ${idx + 1}`;
                  const key = normalizeRecipeKey(
                    g.itemIdNb ?? g.item_id_nb ?? gemName,
                  );
                  const rec = resolveSpellcraftRecipe(
                    g.itemIdNb,
                    g.item_id_nb,
                    g.itemName,
                    g.item_name,
                  );
                  const state = actionState[key] ?? "idle";
                  return (
                    <div
                      key={idx}
                      className="flex items-center gap-3 px-3 py-2"
                    >
                      {rec?.model ? (
                        <BTItemSlot
                          background={getItemImageUrl2(
                            rec.model,
                            1,
                            iconVersion,
                          )}
                          size={32}
                          surface="flat"
                        />
                      ) : (
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="w-5 h-5 flex-shrink-0 text-purple-400 opacity-40"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                          />
                        </svg>
                      )}
                      <div className="flex-1 min-w-0">
                        <Text as="div" variant="body" tone="purple" truncate>
                          {gemName}
                        </Text>
                        {rec?.ingredients?.length > 0 && (
                          <div className="flex flex-wrap gap-1 mt-1.5">
                            {rec.ingredients.map((ing: any, ii: number) => (
                              <BTChip
                                key={ii}
                                surface="flat"
                                tone="soft"
                                className="inline-flex items-center gap-1 overflow-hidden pl-0 pr-1.5"
                                title={ing.name}
                              >
                                <BTItemSlot
                                  background={getItemImageUrl2(
                                    ing.model,
                                    0.75,
                                    iconVersion,
                                  )}
                                  size={24}
                                  surface="flat"
                                />
                                <Text
                                  variant="caption"
                                  className="text-slate-200/80"
                                >
                                  ×{ing.count}
                                </Text>
                                <Text
                                  variant="caption"
                                  tone="muted"
                                  truncate
                                  className="max-w-[70px]"
                                >
                                  {ing.name}
                                </Text>
                              </BTChip>
                            ))}
                          </div>
                        )}
                      </div>
                      <div className="flex items-center gap-1.5 flex-shrink-0">
                        <BTButton
                          variant="toolbar"
                          surface="flat"
                          disabled={state !== "idle"}
                          onClick={() =>
                            handleBuyGem(
                              g.itemIdNb ?? g.item_id_nb ?? "",
                              gemName,
                            )
                          }
                          className="h-[26px] min-w-0 px-[10px] text-[10px]"
                        >
                          {state === "buying" ? "…" : "Buy"}
                        </BTButton>
                        <BTButton
                          variant="toolbar"
                          surface="flat"
                          disabled={state !== "idle"}
                          onClick={() =>
                            handleCraftGem(
                              g.itemIdNb ?? g.item_id_nb ?? "",
                              gemName,
                            )
                          }
                          className="h-[26px] min-w-0 px-[10px] text-[10px]"
                        >
                          {state === "crafting" ? "…" : "Craft"}
                        </BTButton>
                      </div>
                    </div>
                  );
                })}
              </BTContentWell>
            </div>
          )}

          {!armorRecipe && gems.length === 0 && (
            <BTEmptyState className="py-8 text-sm text-[#7a6040]">
              No craftable items found for this order.
            </BTEmptyState>
          )}
        </div>

        {/* Footer */}
        <div className="flex h-[38px] flex-shrink-0 items-center justify-between border-t border-neutral-800 bg-black px-4">
          <div className="flex items-center gap-4">
            {armorRecipe && armorCost > 0 && (
              <Text
                className="flex items-center gap-1"
                tone="muted"
                variant="value"
              >
                Armor:
                <DAoCGold price={armorCost} small />
              </Text>
            )}
            {gemsCost > 0 && (
              <Text
                className="flex items-center gap-1"
                tone="muted"
                variant="value"
              >
                Gems:
                <DAoCGold price={gemsCost} small />
              </Text>
            )}
          </div>
          <BTButton
            variant="toolbar"
            surface="flat"
            onClick={onClose}
            className="h-[26px] min-w-0 px-[12px] text-[10px]"
          >
            Close
          </BTButton>
        </div>
      </BTPanel>
    </div>,
    document.body,
  );
};

export default OrderCraftModal;
