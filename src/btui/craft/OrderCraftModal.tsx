import React, { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { toast } from "react-toastify";
import { eCraftingSkill, getItemImageUrl2 } from "../../util";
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
} from "../design-system";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";
import armorCraftData from "../../data/crafting/craft_armorcraft.json";
import clothworkingData from "../../data/crafting/craft_clothworking.json";
import leathercraftingData from "../../data/crafting/craft_leathercrafting.json";
import tailoringData from "../../data/crafting/craft_tailoring.json";

// ── Lookups ──────────────────────────────────────────────────────────────────

const SC_RECIPE_MAP: Record<string, any> = {};
for (const r of spellcraftData as any[]) {
  if (r.id_nb) SC_RECIPE_MAP[r.id_nb.toLowerCase()] = r;
}

const ALL_ARMOR_RECIPES: any[] = [
  ...(armorCraftData as any[]),
  ...(clothworkingData as any[]),
  ...(leathercraftingData as any[]),
  ...(tailoringData as any[]),
];

const ARMOR_RECIPE_BY_ID: Record<string, any> = {};
for (const r of ALL_ARMOR_RECIPES) {
  if (r.id_nb) ARMOR_RECIPE_BY_ID[r.id_nb.toLowerCase()] = r;
}

// ── Types ─────────────────────────────────────────────────────────────────────

interface OrderStats {
  armor?: {
    itemIdNb?: string;
    itemName?: string;
    level?: number;
    af?: number;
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

  const armorIdNb = (stats.armor?.itemIdNb ?? "").toLowerCase();
  const armorRecipe = armorIdNb ? ARMOR_RECIPE_BY_ID[armorIdNb] : null;
  const gems: NonNullable<OrderStats["gems"]> = stats.gems ?? [];

  // Fetch ingredient prices on open
  useEffect(() => {
    let cancelled = false;
    const fetch = async () => {
      const skills = new Set<eCraftingSkill>([eCraftingSkill.SpellCrafting]);
      if (armorRecipe?.skillType != null)
        skills.add(armorRecipe.skillType as eCraftingSkill);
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
      if (!cancelled) setIngredientPrices(priceMap);
    };
    fetch().catch(console.error);
    return () => {
      cancelled = true;
    };
  }, [armorRecipe?.id_nb, realm]);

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
    const key = idNb.toLowerCase();
    const rec = SC_RECIPE_MAP[key];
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
    const key = idNb.toLowerCase();
    setKey(key, "crafting");
    try {
      const res = await craftItem(idNb, eCraftingSkill.SpellCrafting, 1);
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
    const idNb = (g.itemIdNb ?? g.item_id_nb ?? "").toLowerCase();
    const rec = SC_RECIPE_MAP[idNb];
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
          <span className="ysabeauBold min-w-0 truncate text-sm text-btgold">
            Craft — {displayName}
          </span>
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
              <BTSectionLabel className="mb-1.5">Armor Piece</BTSectionLabel>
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
                    <div className="truncate text-xs font-semibold text-slate-100">
                      {armorRecipe.name}
                    </div>
                    {stats.armor?.minQuality != null && (
                      <div className="text-[10px] text-neutral-400">
                        Min Quality: {stats.armor.minQuality}%
                      </div>
                    )}
                    <div className="text-[10px] text-neutral-400">
                      {armorRecipe.item?.dps_af
                        ? `AF ${armorRecipe.item.dps_af} · `
                        : ""}
                      Skill {armorRecipe.skill}
                    </div>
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
                          <span className="font-mono text-[10px] text-slate-200/80">
                            ×{ing.count}
                          </span>
                          <span className="max-w-[80px] truncate text-[10px] text-neutral-400">
                            {ing.name}
                          </span>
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
                  const idNb = (g.itemIdNb ?? g.item_id_nb ?? "").toLowerCase();
                  const gemName = g.itemName ?? g.item_name ?? `Gem ${idx + 1}`;
                  const rec = SC_RECIPE_MAP[idNb];
                  const state = actionState[idNb] ?? "idle";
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
                        <div className="text-xs text-purple-200 truncate">
                          {gemName}
                        </div>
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
                                <span className="font-mono text-[10px] text-slate-200/80">
                                  ×{ing.count}
                                </span>
                                <span className="max-w-[70px] truncate text-[10px] text-neutral-400">
                                  {ing.name}
                                </span>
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
              <span className="flex items-center gap-1 text-[11px] text-neutral-400">
                Armor:
                <DAoCGold price={armorCost} small />
              </span>
            )}
            {gemsCost > 0 && (
              <span className="flex items-center gap-1 text-[11px] text-neutral-400">
                Gems:
                <DAoCGold price={gemsCost} small />
              </span>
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
