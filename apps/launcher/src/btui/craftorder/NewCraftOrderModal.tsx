import { useEffect, useMemo, useState } from "react";
import { createPortal } from "react-dom";
import { toast } from "react-toastify";
import { eCraftingSkill, eInventorySlot, getItemImageUrl2 } from "../../util";
import { httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse/types";
import {
  BTEmptyState,
  BTText,
  BTTextButton,
  BTTooltip,
} from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import DAoCGold from "../components/DAoCGold";
import { useIconVersion } from "../hooks/useIconVersion";
import { emitCraftOrdersChanged } from "../api/craftOrders";
import { inventorySlotToName } from "../templatebuilder/inventorySlotToName";
import { ALL_CLASSES, getRealmForClass } from "../templatebuilder/ClassData";
import { buildClassDropdownOptions, ClassDropdown } from "./ClassDropdown";
import { CraftSelect } from "./CraftSelect";
import {
  ARMOR_SLOT_SET,
  CRAFT_OVERCHARGE_MAX,
  CRAFT_QUALITY_TIERS,
  CraftEffect,
  EFFECT_TYPES,
  PROPERTY_LABEL,
  SC_RECIPE_MAP,
  calculateBonusTypeUtility,
  effectiveCraftLevel,
  findScGem,
  formatImbueValue,
  gemCost,
  getArmorTypeOptionsForClass,
  getCraftRecipesForSelection,
  getCraftTypeOptionsForSlot,
  getDefaultArmorTypeForSlot,
  getGemBackedEffects,
  getImbueByEffectId,
  getMinCraftQuality,
  getScGemsForRealm,
  getUsedBonusTypes,
  getClassWeaponSlots,
  getSlotIconModel,
  maxImbue,
  totalImbueCost,
  validateGemSet,
  WEAPON_SLOT_SET,
} from "./craftData";
import {
  fetchIngredientPrices,
  type IngredientCost,
  priceIngredients,
} from "./ingredientPrices";

/**
 * Standalone "New Order" flow, opened from the craft window's order board and
 * from the template builder's My Orders screen. The player picks a slot, tunes
 * the piece (class / level / type / quality), optionally spellcrafts it, then
 * previews the finished order before placing it.
 */

const ORDER_SLOTS: eInventorySlot[] = [
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.HeadArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.FeetArmor,
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
];

const SLOT_LABELS: Partial<Record<eInventorySlot, string>> = {
  [eInventorySlot.TorsoArmor]: "Chest",
};

const slotLabel = (slot: eInventorySlot) =>
  SLOT_LABELS[slot] ?? inventorySlotToName(slot);

const DEFAULT_QUALITY = 94;
const MAX_BONUS_ROWS = 4;

const MATERIAL_COST_HINT =
  "Some materials have no listed price, so this is only part of the cost.";

const blankEffect = (): CraftEffect => ({
  id: Date.now() + Math.random(),
  type: "",
  effect: 0,
  value: 0,
});

const activeEffects = (effects: CraftEffect[]) =>
  effects.filter((e) => e.effect && e.value);

const imbueOf = (effects: CraftEffect[]) =>
  totalImbueCost(activeEffects(effects).map((e) => gemCost(e.effect, e.value)));

type Step = "slot" | "config" | "spellcraft" | "preview";

const BASE_ITEM_KEY = "__base__";

interface Props {
  onClose: () => void;
  /** Fired after an order is placed, so the caller can refresh its list. */
  onPlaced?: () => void;
  playerClassId?: number;
  playerLevel?: number;
  playerRealm?: number;
  /**
   * Ingredient prices the opening window already holds (lowercase id_nb →
   * copper). Used ahead of the modal's own fetch, which only has to cover the
   * skills the caller doesn't.
   */
  ingredientPrices?: Record<string, number>;
  /**
   * Skips the slot picker and starts directly on this slot's config step —
   * used when the caller already knows which slot the item is for (e.g. the
   * template builder's "Setup as Crafted" flow).
   */
  initialSlot?: eInventorySlot;
  /**
   * Assign-to-slot mode: when set, the preview step's final action hands the
   * built item back to the caller instead of placing a server craft order.
   */
  onAssign?: (item: InventoryItem) => void;
  /** Quality (94–100) the config step's Min Quality field starts on. */
  defaultQuality?: number;
}

export function NewCraftOrderModal({
  onClose,
  onPlaced,
  playerClassId = 0,
  playerLevel = 50,
  playerRealm,
  ingredientPrices,
  initialSlot,
  onAssign,
  defaultQuality = DEFAULT_QUALITY,
}: Props) {
  const { iconVersion } = useIconVersion();

  const [step, setStep] = useState<Step>(
    initialSlot != null ? "config" : "slot",
  );
  const [slot, setSlot] = useState<eInventorySlot | null>(initialSlot ?? null);
  const [classId, setClassId] = useState<number>(playerClassId);
  const [objectType, setObjectType] = useState(() =>
    initialSlot != null
      ? getDefaultArmorTypeForSlot(initialSlot, playerClassId)
      : 0,
  );
  const [variantKey, setVariantKey] = useState("");
  const [level, setLevel] = useState(0);
  const [quality, setQuality] = useState(defaultQuality);
  // Committed spellcraft lines. The picker edits a draft so Cancel can drop an
  // unfinished edit without losing what was already previewed.
  const [effects, setEffects] = useState<CraftEffect[]>([]);
  const [draftEffects, setDraftEffects] = useState<CraftEffect[]>([]);
  // null until the ingredient price list lands, so the preview can tell
  // "still loading" apart from "genuinely free".
  const [fetchedPrices, setFetchedPrices] = useState<Record<
    string,
    number
  > | null>(null);
  // Which parts of the order to actually place — the base item and each gem.
  const [excluded, setExcluded] = useState<Set<string>>(() => new Set());
  const [placing, setPlacing] = useState(false);

  const realm = getRealmForClass(classId);
  const isArmorSlot = slot !== null && ARMOR_SLOT_SET.has(slot);

  // Every class wears armor; the hands it fills come from the server's class
  // weapon table, so an archer's class shows Distance and a Cleric's doesn't.
  const offeredSlots = useMemo(() => {
    const classSlots = getClassWeaponSlots(classId);
    return ORDER_SLOTS.filter(
      (s) => !WEAPON_SLOT_SET.has(s) || !classSlots || classSlots.has(s),
    );
  }, [classId]);

  const armorTypeOptions = useMemo(
    () => getArmorTypeOptionsForClass(classId),
    [classId],
  );
  const weaponTypeOptions = useMemo(
    () =>
      slot !== null ? getCraftTypeOptionsForSlot(slot, realm, classId) : [],
    [slot, realm, classId],
  );

  const recipes = useMemo(
    () =>
      slot === null
        ? []
        : getCraftRecipesForSelection(
            objectType,
            variantKey,
            slot,
            realm,
            classId,
          ),
    [objectType, variantKey, slot, realm, classId],
  );

  const levelOptions = useMemo(
    () =>
      [...new Set(recipes.map((r) => r.item?.level ?? 0))].sort(
        (a, b) => a - b,
      ),
    [recipes],
  );

  // A type + level can still hold several distinct pieces — a dagger and a
  // short sword are both "Slashing Weapon" at the same level, differing only
  // in speed — so the level alone doesn't pin down a single recipe.
  const recipesAtLevel = useMemo(
    () => recipes.filter((r) => (r.item?.level ?? 0) === level),
    [recipes, level],
  );

  // Which of recipesAtLevel is picked. Defaults to the first one and resets
  // whenever the level/type/class change the candidate list out from under it.
  const [recipeId, setRecipeId] = useState("");
  useEffect(() => {
    if (recipesAtLevel.length === 0) {
      if (recipeId !== "") setRecipeId("");
      return;
    }
    if (recipesAtLevel.some((r) => r.id_nb === recipeId)) return;
    setRecipeId(recipesAtLevel[0].id_nb);
  }, [recipesAtLevel, recipeId]);

  const recipe = useMemo(
    () =>
      recipesAtLevel.find((r) => r.id_nb === recipeId) ??
      recipesAtLevel[0] ??
      null,
    [recipesAtLevel, recipeId],
  );

  // A hand the class can only fill one way — a Shaman's hammer — has nothing
  // to choose, so choose it.
  useEffect(() => {
    if (isArmorSlot || objectType > 0) return;
    const choices = weaponTypeOptions.filter((o) => o.objectType > 0);
    if (choices.length !== 1) return;
    setObjectType(choices[0].objectType);
    setVariantKey(choices[0].variantKey);
  }, [weaponTypeOptions, isArmorSlot, objectType]);

  // Land on a level near the player's own as soon as the type settles. A
  // level-50 player can still wear level-51 gear, so bias toward that instead
  // of defaulting to the level-50 piece.
  useEffect(() => {
    if (levelOptions.length === 0) {
      if (level !== 0) setLevel(0);
      return;
    }
    if (levelOptions.includes(level)) return;
    const targetLevel = effectiveCraftLevel(playerLevel);
    setLevel(
      levelOptions.find((l) => l >= targetLevel) ??
        levelOptions[levelOptions.length - 1],
    );
  }, [levelOptions, level, playerLevel]);

  const startSlot = (next: eInventorySlot) => {
    setSlot(next);
    setObjectType(getDefaultArmorTypeForSlot(next, classId));
    setVariantKey("");
    setEffects([]);
    setQuality(defaultQuality);
    setStep("config");
  };

  // A different class means different recipes and gems, so the type and any
  // spellcraft picked for the old one no longer apply. A class that can't hold
  // anything in this hand — a Cleric on Distance — goes back to pick a slot it
  // can, now listed for the new class.
  const changeClass = (nextClassId: number) => {
    setClassId(nextClassId);
    setObjectType(getDefaultArmorTypeForSlot(slot, nextClassId));
    setVariantKey("");
    setEffects([]);
    const nextSlots = getClassWeaponSlots(nextClassId);
    if (
      slot !== null &&
      WEAPON_SLOT_SET.has(slot) &&
      nextSlots &&
      !nextSlots.has(slot)
    ) {
      setSlot(null);
      setStep("slot");
    }
  };

  const committedImbue = imbueOf(effects);
  const draftImbue = imbueOf(draftEffects);
  // The dropdown's "level" is the player's pick and can briefly lag behind
  // while the type/level lists resettle; the imbue math should track the
  // actual selected item's level, not that transient selection state.
  const itemLevel = recipe?.item?.level ?? level;
  const imbueCapacity =
    itemLevel > 0 ? maxImbue(itemLevel, quality) + CRAFT_OVERCHARGE_MAX : 0;
  const draftImbueByEffect = useMemo(
    () => getImbueByEffectId(draftEffects),
    [draftEffects],
  );

  const orderGems = useMemo(
    () =>
      activeEffects(effects).flatMap((e) => {
        const gem = findScGem(e.effect, e.value, realm);
        if (!gem) return [];
        return [
          {
            gem,
            bonusType: e.effect,
            bonusValue: e.value,
            imbue: gemCost(e.effect, e.value),
          },
        ];
      }),
    [effects, realm],
  );

  // The order asks for whatever quality the player picked, unless the gems
  // simply will not fit below a higher tier.
  const requiredQuality = getMinCraftQuality(committedImbue, itemLevel || 51);
  const orderQuality = Math.max(quality, requiredQuality ?? quality);
  const imbueFits = committedImbue <= imbueCapacity;

  // Backstop for the two spellcraft mistakes an order can't be filled with —
  // a repeated bonus type, or more imbue than the piece holds. The picker keeps
  // both out of reach; this catches anything that slips past it.
  const gemSetError = useMemo(
    () =>
      validateGemSet(
        orderGems.map((g) => ({
          bonusType: g.bonusType,
          bonusValue: g.bonusValue,
        })),
        itemLevel,
        orderQuality,
      ),
    [orderGems, itemLevel, orderQuality],
  );

  // Prices for the material cost: the piece's own skill plus spellcrafting for
  // the gems. Fetched as soon as the piece is known so the preview opens with
  // a number rather than a zero that fills in a moment later. Whatever the
  // opening window already knows is layered underneath.
  const pieceSkill: eCraftingSkill | null = recipe?.skillType ?? null;
  useEffect(() => {
    let cancelled = false;
    const skills = new Set<eCraftingSkill>([eCraftingSkill.SpellCrafting]);
    if (pieceSkill != null) skills.add(pieceSkill);
    fetchIngredientPrices(skills, playerRealm)
      .then((map) => {
        if (!cancelled) setFetchedPrices(map);
      })
      .catch((e) => {
        console.error("[NewCraftOrder] ingredient price fetch failed", e);
        if (!cancelled) setFetchedPrices({});
      });
    return () => {
      cancelled = true;
    };
  }, [pieceSkill, playerRealm]);

  const prices = useMemo(
    () =>
      fetchedPrices === null && ingredientPrices == null
        ? null
        : { ...(ingredientPrices ?? {}), ...(fetchedPrices ?? {}) },
    [ingredientPrices, fetchedPrices],
  );

  /** Cost of each orderable part, keyed the same way as the selection. */
  const partCosts = useMemo(() => {
    const costs = new Map<string, IngredientCost>();
    costs.set(BASE_ITEM_KEY, priceIngredients(recipe?.ingredients, prices));
    for (const g of orderGems) {
      costs.set(
        g.gem.Id_nb,
        priceIngredients(
          SC_RECIPE_MAP[g.gem.Id_nb.toLowerCase()]?.ingredients,
          prices,
        ),
      );
    }
    return costs;
  }, [recipe, orderGems, prices]);

  const includeBaseItem = !excluded.has(BASE_ITEM_KEY);
  const selectedGems = orderGems.filter((g) => !excluded.has(g.gem.Id_nb));

  const materialCost = useMemo(() => {
    const parts = [
      ...(includeBaseItem ? [partCosts.get(BASE_ITEM_KEY)] : []),
      ...selectedGems.map((g) => partCosts.get(g.gem.Id_nb)),
    ].filter((p): p is IngredientCost => p != null);
    return {
      total: parts.reduce((sum, p) => sum + p.total, 0),
      complete: parts.length > 0 && parts.every((p) => p.complete),
    };
  }, [partCosts, includeBaseItem, selectedGems]);

  const toggleExcluded = (key: string) =>
    setExcluded((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });

  const openSpellcraft = () => {
    setDraftEffects(effects.length > 0 ? effects : [blankEffect()]);
    setStep("spellcraft");
  };

  // A fresh bonus starts at the cheapest gem that grants it.
  const smallestGemBonus = (bonusType: number) =>
    getScGemsForRealm(bonusType, realm)
      .map((g) => g.bonus)
      .sort((a, b) => a - b)[0] ?? 0;

  // Only one gem per bonus ever applies, so a bonus another row already took is
  // off this row's list — its own current pick always stays on it.
  const availableEffects = (
    effects: CraftEffect[],
    row: { id: number; type: string; effect: number },
  ) => {
    const used = getUsedBonusTypes(effects, row.id);
    return getGemBackedEffects(row.type, classId).filter(
      (o) => o.value === row.effect || !used.has(o.value),
    );
  };

  // A category with nothing left to offer — "H.P." once another row holds it —
  // drops off the type list rather than leaving a row that can't be filled in.
  const availableTypes = (effects: CraftEffect[], row: CraftEffect) => {
    const used = getUsedBonusTypes(effects, row.id);
    return EFFECT_TYPES.filter(
      (t) =>
        t.value === row.type ||
        getGemBackedEffects(t.value, classId).some((o) => !used.has(o.value)),
    );
  };

  const setEffectField = (
    id: number,
    field: "effect" | "value",
    value: number,
  ) => {
    setDraftEffects((prev) =>
      prev.map((e) => {
        if (e.id !== id) return e;
        if (field === "value") return { ...e, value };
        return { ...e, effect: value, value: smallestGemBonus(value) };
      }),
    );
  };

  const setEffectType = (id: number, type: string) => {
    setDraftEffects((prev) => {
      if (!type) {
        const remaining = prev.filter((e) => e.id !== id);
        return remaining.length > 0 ? remaining : [blankEffect()];
      }
      const firstEffect = availableEffects(prev, { id, type, effect: 0 })[0];
      const firstValue = firstEffect ? smallestGemBonus(firstEffect.value) : 0;
      const updated = prev.map((e) =>
        e.id === id
          ? { ...e, type, effect: firstEffect?.value ?? 0, value: firstValue }
          : e,
      );
      const isLast = prev[prev.length - 1]?.id === id;
      return isLast && updated.length < MAX_BONUS_ROWS
        ? [...updated, blankEffect()]
        : updated;
    });
  };

  const placeOrder = async () => {
    if (!recipe || slot === null) return;
    if (!includeBaseItem && selectedGems.length === 0) return;
    if (gemSetError) {
      toast.error(gemSetError);
      return;
    }
    setPlacing(true);
    try {
      const slotName = inventorySlotToName(slot);
      // Dropping the base item leaves a gems-only order, which the board names
      // after the slot the way the template builder does.
      const craftedItem = includeBaseItem
        ? {
            itemIdNb: recipe.id_nb,
            itemName: recipe.name,
            level: recipe.item?.level,
            dpsOrAf: recipe.item?.dps_af,
            minQuality: orderQuality,
          }
        : null;
      const res = await httpPost("craft/order/place", {
        itemIdNb: includeBaseItem ? recipe.id_nb : selectedGems[0].gem.Id_nb,
        itemName: includeBaseItem ? recipe.name : slotName,
        itemStats: {
          slotName,
          armor: craftedItem
            ? { ...craftedItem, af: recipe.item?.dps_af }
            : null,
          craftedItem,
          gems: selectedGems.map((g) => ({
            itemIdNb: g.gem.Id_nb,
            itemName: g.gem.NAME,
            bonusType: g.bonusType,
            bonusValue: g.bonusValue,
            imbue: g.imbue,
          })),
        },
      });
      if (res?.success) {
        emitCraftOrdersChanged();
        onPlaced?.();
        onClose();
      } else {
        toast.error(res?.error ?? "Failed to place order");
      }
    } catch (e) {
      console.error("[NewCraftOrder] place error", e);
      toast.error("Failed to place order");
    } finally {
      setPlacing(false);
    }
  };

  // Assign mode: build the item locally and hand it back rather than placing
  // a server order — the template builder drops it straight into the slot.
  const assignItem = () => {
    if (!recipe || slot === null || !onAssign || !includeBaseItem) return;
    if (gemSetError) {
      toast.error(gemSetError);
      return;
    }
    const item = new InventoryItem();
    item.id_nb = `crafted_${slot}`;
    item.objectId = `crafted_${slot}`;
    item.name = recipe.name;
    item.slot = slot;
    item.model = recipe.item?.model ?? 0;
    item.level = recipe.item?.level ?? 51;
    item.quality = orderQuality;
    item.price = 0;
    item.secondsSinceList = 0;
    item.count = 1;
    item.isTradable = false;
    item.object_type = recipe.item?.object_type ?? objectType;
    item.item_type = recipe.item?.item_type ?? 0;
    item.hand = recipe.item?.hand ?? 0;
    item.dps_af = recipe.item?.dps_af ?? 0;
    item.spd_abs = recipe.item?.spd_abs ?? 0;
    item.damage_type = recipe.item?.damage_type ?? 0;
    item.conditionPercent = 100;
    item.craftedBy = "Template Builder";
    selectedGems.forEach((g, index) => {
      const bonusNum = index + 1;
      (item as any)[`bonus${bonusNum}Type`] = g.bonusType;
      (item as any)[`bonus${bonusNum}`] = g.bonusValue;
    });
    item.utility = selectedGems.reduce(
      (sum, g) => sum + calculateBonusTypeUtility(g.bonusType, g.bonusValue),
      0,
    );
    onAssign(item);
    onClose();
  };

  // "Setup as Crafted" reuses this flow to stage a template slot instead of
  // placing a real order, so the header/labels read accordingly.
  const flowLabel = onAssign ? "Setup as Crafted" : "New Order";
  const previewLabel = onAssign ? "Preview" : "Preview Order";

  const header = (
    title: string,
    onBack?: () => void,
    trailing?: React.ReactNode,
  ) => (
    <div className="bt-border-b relative flex h-[36px] shrink-0 items-center justify-between px-3">
      <div className="relative z-10 flex items-center gap-2">
        {onBack && (
          <BTTextButton variant="toolbar" height={24} onClick={onBack}>
            Back
          </BTTextButton>
        )}
      </div>
      <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
        <div className="ysabeauBold text-lg text-white outlineText">
          {title}
        </div>
      </div>
      <div className="relative z-10 flex items-center gap-2">
        {trailing}
        <BTTooltip tooltip="Close">
          <button
            aria-label="Close"
            onClick={onClose}
            className="p-1 text-neutral-400 transition-colors hover:text-white"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={2}
              stroke="currentColor"
              className="w-4 h-4"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M6 18 18 6M6 6l12 12"
              />
            </svg>
          </button>
        </BTTooltip>
      </div>
    </div>
  );

  // Per-row material cost, so an unpriced part is obvious at a glance rather
  // than quietly missing from the total.
  const partCost = (key: string) => {
    const cost = partCosts.get(key);
    if (prices === null || !cost) return null;
    return cost.complete ? (
      // DAoCGold inherits its text colour, and the modal surface is dark.
      <div className="flex-shrink-0 text-[13px] text-neutral-300">
        <DAoCGold price={cost.total} small />
      </div>
    ) : (
      <BTTooltip tooltip={MATERIAL_COST_HINT}>
        <span className="text-[13px] text-neutral-500">no price</span>
      </BTTooltip>
    );
  };

  const field = (label: string, control: React.ReactNode) => (
    <div className="flex flex-col gap-1">
      <BTText as="div" size="text-sm" tone="subtle">
        {label}
      </BTText>
      {control}
    </div>
  );

  const selectedClassName =
    ALL_CLASSES.find((c) => c.id === classId)?.name ?? "— Class —";

  return createPortal(
    <div
      className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/70 p-4"
      onClick={onClose}
    >
      <div
        className="bt-border-strong flex max-h-[92vh] w-[760px] flex-col overflow-hidden bg-neutral-950 shadow-[0_8px_18px_rgba(0,0,0,0.55)]"
        onClick={(e) => e.stopPropagation()}
      >
        {/* ── Slot picker ─────────────────────────────────────────────── */}
        {step === "slot" && (
          <>
            {header(flowLabel)}
            <div className="flex items-start justify-center gap-1 px-3 py-3">
              {offeredSlots.map((s) => (
                <button
                  key={s}
                  onClick={() => startSlot(s)}
                  className="group flex w-[68px] flex-col items-center gap-1 border border-neutral-700/50 bg-neutral-950/80 px-1 py-2 transition-colors hover:border-[rgb(112,88,55)] hover:bg-neutral-800/60"
                >
                  <div
                    style={{
                      background: getItemImageUrl2(
                        getSlotIconModel(s, realm),
                        1.125,
                        iconVersion,
                      ),
                      backgroundRepeat: "no-repeat",
                    }}
                    className="h-9 w-9 opacity-60 transition-opacity group-hover:opacity-100"
                  />
                  <BTText size="text-sm" tone="muted">
                    {slotLabel(s)}
                  </BTText>
                </button>
              ))}
            </div>
          </>
        )}

        {/* ── Piece configuration ─────────────────────────────────────── */}
        {step === "config" && slot !== null && (
          <>
            {header(
              `${flowLabel} — ${slotLabel(slot)}`,
              onAssign ? undefined : () => setStep("slot"),
            )}
            {/* The piece and its spellcraft, above the controls that pick them */}
            <div className="flex items-baseline gap-3 px-3 pt-3">
              <BTText as="div" size="text-base" bold tone="gold" truncate>
                {recipe?.name ?? "Pick a type to see the item."}
              </BTText>
              {recipesAtLevel.length > 1 ? (
                <CraftSelect
                  value={recipeId}
                  className="w-[300px] flex-shrink-0"
                  onChange={(v) => setRecipeId(String(v))}
                  options={recipesAtLevel.map((r) => ({
                    value: r.id_nb,
                    label: r.item?.spd_abs
                      ? `${r.name} (${(r.item.spd_abs / 10).toFixed(1)}s)`
                      : r.name,
                  }))}
                />
              ) : (
                !isArmorSlot &&
                recipe?.item?.spd_abs && (
                  <span className="flex-shrink-0 text-[13px] text-neutral-400">
                    ({(recipe.item.spd_abs / 10).toFixed(1)}s)
                  </span>
                )
              )}
              {orderGems.length > 0 &&
                (gemSetError ? (
                  <BTTooltip tooltip={gemSetError}>
                    <div className="min-w-0 truncate text-[13px] text-red-400">
                      {gemSetError}
                    </div>
                  </BTTooltip>
                ) : (
                  <div
                    className={`flex-shrink-0 text-[13px] ${
                      imbueFits ? "text-neutral-500" : "text-red-400"
                    }`}
                  >
                    {orderGems.length} gem{orderGems.length === 1 ? "" : "s"} —{" "}
                    {formatImbueValue(committedImbue)} /{" "}
                    {formatImbueValue(imbueCapacity)} imbue
                    {imbueFits ? "" : " — over capacity"}
                  </div>
                ))}
            </div>
            <div className="flex items-end gap-3 px-3 pb-3 pt-2">
              {field(
                "Class",
                <ClassDropdown
                  selectedLabel={selectedClassName}
                  options={buildClassDropdownOptions(playerRealm ?? 0)}
                  onSelect={changeClass}
                  minWidth="9rem"
                />,
              )}
              {field(
                "Level",
                <CraftSelect
                  value={level}
                  className="w-[76px]"
                  disabled={levelOptions.length === 0}
                  onChange={(v) => setLevel(Number(v))}
                  options={levelOptions.map((l) => ({
                    value: l,
                    label: String(l),
                  }))}
                />,
              )}
              {field(
                "Type",
                isArmorSlot ? (
                  <CraftSelect
                    value={objectType}
                    className="w-[130px]"
                    onChange={(v) => {
                      setObjectType(Number(v));
                      setVariantKey("");
                    }}
                    options={armorTypeOptions}
                  />
                ) : (
                  <CraftSelect
                    value={objectType > 0 ? `${objectType}:${variantKey}` : ""}
                    className="w-[170px]"
                    onChange={(v) => {
                      const option = weaponTypeOptions.find(
                        (opt) => opt.value === v,
                      );
                      setObjectType(option?.objectType ?? 0);
                      setVariantKey(option?.variantKey ?? "");
                    }}
                    options={weaponTypeOptions}
                  />
                ),
              )}
              {field(
                "Min Quality",
                <CraftSelect
                  value={quality}
                  className="w-[86px]"
                  onChange={(v) => setQuality(Number(v))}
                  options={CRAFT_QUALITY_TIERS.map((q) => ({
                    value: q,
                    label: `${q}%`,
                  }))}
                />,
              )}
              <div className="min-w-0 flex-1" />
              <div className="flex flex-col gap-1.5">
                {onAssign && (
                  <BTTextButton
                    variant="primary"
                    className="w-[130px]"
                    disabled={
                      !recipe || !imbueFits || !includeBaseItem || !!gemSetError
                    }
                    onClick={assignItem}
                  >
                    Assign Item
                  </BTTextButton>
                )}
                <BTTextButton
                  variant={onAssign ? undefined : "primary"}
                  className="w-[130px]"
                  disabled={!recipe || !imbueFits || !!gemSetError}
                  onClick={() => setStep("preview")}
                >
                  {previewLabel}
                </BTTextButton>
                <BTTextButton
                  className="w-[130px]"
                  disabled={!recipe}
                  onClick={openSpellcraft}
                >
                  {orderGems.length > 0 ? "Edit SC" : "Spellcraft"}
                </BTTextButton>
                {orderGems.length > 0 && (
                  <BTTextButton
                    className="w-[130px]"
                    onClick={() => {
                      setEffects([]);
                      setDraftEffects([]);
                      setExcluded(new Set());
                    }}
                  >
                    Drop SC
                  </BTTextButton>
                )}
              </div>
            </div>
          </>
        )}

        {/* ── Spellcraft picker ───────────────────────────────────────── */}
        {step === "spellcraft" && slot !== null && (
          <>
            {header(
              `Spellcraft — ${slotLabel(slot)}`,
              undefined,
              <span
                className={`px-1.5 font-mono text-[13px] ${
                  draftImbue > imbueCapacity
                    ? "bg-red-950/40 text-red-400"
                    : "bg-neutral-800 text-neutral-400"
                }`}
              >
                {formatImbueValue(draftImbue)} /{" "}
                {formatImbueValue(imbueCapacity)}
              </span>,
            )}
            <div className="min-h-0 flex-1 space-y-1 overflow-y-auto px-3 py-2">
              {draftEffects.map((effect) => {
                const gems =
                  effect.effect > 0
                    ? getScGemsForRealm(effect.effect, realm)
                    : [];
                const gem = gems.find((g) => g.bonus === effect.value);
                const rowImbue = draftImbueByEffect.get(effect.id) ?? 0;
                return (
                  <div key={effect.id} className="flex items-center gap-1.5">
                    <CraftSelect
                      value={effect.type}
                      className="w-[92px] flex-shrink-0"
                      options={[
                        { value: "", label: "Undefined" },
                        ...availableTypes(draftEffects, effect),
                      ]}
                      onChange={(v) => setEffectType(effect.id, String(v))}
                    />
                    {effect.type ? (
                      <CraftSelect
                        value={effect.effect}
                        className="w-[190px] flex-shrink-0"
                        options={availableEffects(draftEffects, effect)}
                        onChange={(v) =>
                          setEffectField(effect.id, "effect", Number(v))
                        }
                      />
                    ) : (
                      <div className="w-[190px] flex-shrink-0" />
                    )}
                    {effect.type ? (
                      <CraftSelect
                        value={effect.value}
                        disabled={!effect.effect}
                        className="w-[70px] flex-shrink-0"
                        options={gems
                          .map((g) => g.bonus)
                          .sort((a, b) => a - b)
                          .map((v) => ({ value: v, label: String(v) }))}
                        onChange={(v) =>
                          setEffectField(effect.id, "value", Number(v))
                        }
                      />
                    ) : (
                      <div className="w-[70px] flex-shrink-0" />
                    )}
                    <span className="w-[44px] flex-shrink-0 font-mono text-[13px] text-amber-500/70">
                      {effect.effect && effect.value
                        ? `+${formatImbueValue(rowImbue)}`
                        : ""}
                    </span>
                    <span className="min-w-0 truncate text-[13px] text-purple-300/80">
                      {gem?.name ?? ""}
                    </span>
                  </div>
                );
              })}
              {draftImbue > imbueCapacity && (
                <div className="text-[13px] text-red-400">
                  Over the imbue a level {itemLevel} {quality}% item can hold —
                  drop a bonus or raise the quality.
                </div>
              )}
            </div>
            <div className="bt-border-b flex flex-shrink-0 items-center justify-end gap-2 border-b-0 border-t border-[var(--bt-border-color-subtle)] px-3 py-2">
              <BTTextButton onClick={() => setStep("config")}>
                Cancel
              </BTTextButton>
              <BTTextButton
                variant="primary"
                disabled={draftImbue > imbueCapacity}
                onClick={() => {
                  setEffects(activeEffects(draftEffects));
                  setStep("preview");
                }}
              >
                {previewLabel}
              </BTTextButton>
            </div>
          </>
        )}

        {/* ── Preview ─────────────────────────────────────────────────── */}
        {step === "preview" && slot !== null && recipe && (
          <>
            {header(
              `${onAssign ? "Assign" : "Preview Order"} — ${slotLabel(slot)}`,
            )}
            <div className="min-h-0 flex-1 space-y-3 overflow-y-auto px-4 py-3">
              <div>
                <div className="mb-1.5 ysabeauBold text-[13px] uppercase text-neutral-400">
                  {isArmorSlot ? "Armor Piece" : "Weapon Piece"}
                </div>
                <div className="bt-border bg-black/30 p-3">
                  <DAoCCheckbox
                    checked={includeBaseItem}
                    onToggled={() => toggleExcluded(BASE_ITEM_KEY)}
                    containerClassName="w-full"
                  >
                    <div className="flex w-full items-center gap-3">
                      <div
                        style={{
                          background: getItemImageUrl2(
                            recipe.item?.model ?? 0,
                            1,
                            iconVersion,
                          ),
                          backgroundRepeat: "no-repeat",
                        }}
                        className="bt-border h-8 w-8 flex-shrink-0 overflow-hidden"
                      />
                      <div className="min-w-0 flex-1 text-left">
                        <div className="truncate ysabeauBold text-sm text-neutral-100">
                          {recipe.name}
                        </div>
                        <div className="text-[13px] text-neutral-400">
                          Level {recipe.item?.level} · Min Quality{" "}
                          {orderQuality}%
                          {orderQuality > quality &&
                            " (raised to fit the gems)"}
                        </div>
                      </div>
                      {partCost(BASE_ITEM_KEY)}
                    </div>
                  </DAoCCheckbox>
                </div>
              </div>

              <div>
                <div className="mb-1.5 ysabeauBold text-[13px] uppercase text-neutral-400">
                  SC Gems ({orderGems.length})
                </div>
                {orderGems.length === 0 ? (
                  <BTEmptyState className="h-20">
                    No spellcrafting on this order.
                  </BTEmptyState>
                ) : (
                  <div className="bt-border divide-y divide-[var(--bt-border-color-subtle)] bg-black/30">
                    {orderGems.map((g) => (
                      <DAoCCheckbox
                        key={g.gem.Id_nb}
                        checked={!excluded.has(g.gem.Id_nb)}
                        onToggled={() => toggleExcluded(g.gem.Id_nb)}
                        containerClassName="w-full px-3 py-2 hover:bg-black/10 transition-colors"
                      >
                        <div className="flex w-full items-center gap-3">
                          <div
                            style={{
                              background: getItemImageUrl2(
                                SC_RECIPE_MAP[g.gem.Id_nb.toLowerCase()]
                                  ?.model ?? 0,
                                1,
                                iconVersion,
                              ),
                              backgroundRepeat: "no-repeat",
                            }}
                            className="h-8 w-8 flex-shrink-0 overflow-hidden"
                          />
                          <div className="min-w-0 flex-1 text-left">
                            <div className="truncate text-sm text-purple-200">
                              {g.gem.NAME}
                            </div>
                            <div className="text-[13px] text-neutral-400">
                              +{g.bonusValue}{" "}
                              {PROPERTY_LABEL[g.bonusType] ?? g.bonusType}
                            </div>
                          </div>
                          <span className="font-mono text-[13px] text-amber-500/70">
                            +{formatImbueValue(g.imbue)}
                          </span>
                          {partCost(g.gem.Id_nb)}
                        </div>
                      </DAoCCheckbox>
                    ))}
                  </div>
                )}
              </div>
            </div>
            <div className="flex flex-shrink-0 items-center gap-3 border-t border-[var(--bt-border-color-subtle)] px-4 py-2.5">
              {gemSetError && (
                <BTTooltip tooltip={gemSetError}>
                  <div className="min-w-0 flex-1 truncate text-[13px] text-red-400">
                    {gemSetError}
                  </div>
                </BTTooltip>
              )}
              <div
                className={`flex min-w-0 items-center gap-1.5 ${
                  gemSetError ? "flex-shrink-0" : "flex-1"
                }`}
              >
                <BTText
                  size="text-sm"
                  tone="subtle"
                  title={materialCost.complete ? undefined : MATERIAL_COST_HINT}
                >
                  {prices === null
                    ? "Materials…"
                    : materialCost.complete
                      ? "Materials:"
                      : "Materials (partial):"}
                </BTText>
                {prices !== null && (
                  <div className="text-[13px] text-neutral-300">
                    <DAoCGold price={materialCost.total} small />
                  </div>
                )}
              </div>
              <BTTextButton
                onClick={() =>
                  effects.length > 0 ? openSpellcraft() : setStep("config")
                }
              >
                Cancel
              </BTTextButton>
              {onAssign ? (
                <BTTextButton
                  variant="primary"
                  disabled={!includeBaseItem || !!gemSetError}
                  onClick={assignItem}
                >
                  Assign Item
                </BTTextButton>
              ) : (
                <BTTextButton
                  variant="primary"
                  disabled={
                    placing ||
                    (!includeBaseItem && selectedGems.length === 0) ||
                    !!gemSetError
                  }
                  onClick={placeOrder}
                >
                  {placing ? "Ordering…" : "Make Order"}
                </BTTextButton>
              )}
            </div>
          </>
        )}
      </div>
    </div>,
    document.body,
  );
}

export default NewCraftOrderModal;
