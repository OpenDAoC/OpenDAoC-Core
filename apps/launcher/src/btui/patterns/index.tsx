import {
  CSSProperties,
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import BTUIWindow from "../components/BTUIWindow";
import { BTTextButton, BTTooltip } from "../design-system";
import { InventoryItem } from "../auctionhouse";
import { readWindowExtraData } from "../windowExtraData";
import {
  applyPattern,
  clearPatternVisualPreview,
  getPatternPreview,
  previewPatternVisual,
} from "../api/inventory";
import { WindowType, getItemImageUrl2 } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import InventoryItemList from "../inventory/InventoryItemList";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { getPatternObjectId } from "./patternWindowData";
import ConfirmOverlay from "../components/ConfirmOverlay";

const SIZE = {
  Width: 440,
  Height: 614,
};

const readMockMode = () => {
  try {
    return (
      new URLSearchParams(window.location.search).get("mock")?.toLowerCase() ===
      "true"
    );
  } catch {
    return false;
  }
};

const USE_PATTERN_MOCK_DATA = readMockMode();

/** "Wizard", "Wizard and Sorcerer", "Wizard, Sorcerer and Cabalist". */
const formatClassList = (classes: string[]) => {
  if (classes.length <= 1) return classes[0] ?? "no class";
  return `${classes.slice(0, -1).join(", ")} and ${classes[classes.length - 1]}`;
};

interface PatternPreviewItem {
  item: InventoryItem;
  canApply: boolean;
  failureReason?: string;
}

interface PatternPreview {
  success: boolean;
  error?: string;
  pattern?: InventoryItem;
  effectDescription?: string;
  upgradePreviewDescription?: string;
  compatibilityDescription?: string;
  compatible?: boolean;
  applicationReady?: boolean;
  applicationFailureCode?: string;
  applicationFailureReason?: string;
  requiresEmptyBackpackSlot?: boolean;
  /** Class names the item would be limited to after this apply; absent when it would not narrow. */
  addedClassRestriction?: string[] | null;
  skinOptions?: PatternSkinOption[];
  glowOptions?: PatternGlowOption[];
  items?: PatternPreviewItem[];
}

interface PatternSkinOption {
  id: number;
  name: string;
  model: number;
  rarity: number;
  objectType: number;
  itemType: number;
  damageType: number;
  /** Set on an extracted skin, which carries the armor extension it was cut with. */
  extension?: number | null;
}

interface PatternGlowOption {
  id: number;
  name: string;
  effect: number;
  canApply?: boolean;
  failureReason?: string;
}

interface PatternApplyResult {
  title: string;
  message: string;
  targetName: string;
  tone: "success" | "failure";
}

const createMockInventoryItem = (
  objectId: string,
  name: string,
  model: number,
  itemType: number,
  objectType: number,
): InventoryItem =>
  ({
    id_nb: objectId,
    objectId,
    name,
    model,
    price: 0,
    secondsSinceList: 0,
    count: 1,
    level: 50,
    isTradable: true,
    object_type: objectType,
    item_type: itemType,
    hand: itemType === 12 ? 1 : 0,
    dps_af: objectType >= 1 && objectType <= 26 ? 165 : 102,
    spd_abs: objectType >= 1 && objectType <= 26 ? 42 : 0,
    conditionPercent: 100,
    quality: 99,
    slot: itemType,
  }) as InventoryItem;

const MOCK_PATTERN_PREVIEW: PatternPreview = {
  success: true,
  pattern: createMockInventoryItem(
    "mock-pattern-fiery-glow",
    "Fiery Glow Pattern",
    724,
    10,
    3,
  ),
  effectDescription:
    "Adds a selectable glow effect to a compatible weapon or shield while preserving the target item's stats.",
  upgradePreviewDescription: undefined,
  compatibilityDescription: "Can be applied to weapons and shields.",
  compatible: true,
  applicationReady: true,
  glowOptions: [
    { id: 2, name: "longsword - regular flame", effect: 2, canApply: true },
    { id: 7, name: "longsword - hot glow", effect: 7, canApply: true },
    {
      id: 35,
      name: "hammer - fiery glow",
      effect: 35,
      canApply: false,
      failureReason: "This glow shape is for a different weapon type.",
    },
    {
      id: 59,
      name: "axe - fiery/trailing flame",
      effect: 59,
      canApply: false,
      failureReason: "This glow shape is for a different weapon type.",
    },
  ],
  skinOptions: undefined,
  items: [
    {
      item: createMockInventoryItem(
        "mock-item-sword",
        "Tempered Arcanium Longsword",
        3,
        10,
        3,
      ),
      canApply: true,
    },
    {
      item: createMockInventoryItem(
        "mock-item-shield",
        "Runed Protector Shield",
        59,
        11,
        42,
      ),
      canApply: true,
    },
    {
      item: createMockInventoryItem(
        "mock-item-cloak",
        "Woven Crescent Cloak",
        1722,
        26,
        41,
      ),
      canApply: false,
      failureReason: "Glow effects can only be applied to weapons and shields.",
    },
    {
      item: createMockInventoryItem(
        "mock-item-helm",
        "Grimshadow Helm",
        1290,
        21,
        32,
      ),
      canApply: false,
      failureReason: "Glow effects can only be applied to weapons and shields.",
    },
  ],
};

const getMockPatternPreview = (targetObjectId?: string): PatternPreview => {
  const firstEligible = MOCK_PATTERN_PREVIEW.items?.find(
    (entry) => entry.canApply,
  );
  const selectedEntry =
    MOCK_PATTERN_PREVIEW.items?.find(
      (entry) => entry.item.objectId === targetObjectId,
    ) || firstEligible;

  return {
    ...MOCK_PATTERN_PREVIEW,
    items: MOCK_PATTERN_PREVIEW.items,
    glowOptions: selectedEntry?.canApply
      ? MOCK_PATTERN_PREVIEW.glowOptions
      : undefined,
  };
};

const readPatternObjectId = (data: unknown = readWindowExtraData()) =>
  getPatternObjectId(data);

const PANEL_CLASS =
  "bt-border bg-neutral-950/30 shadow-[inset_0_1px_0_rgba(255,255,255,0.05),inset_0_-1px_0_rgba(0,0,0,0.45)]";
const SLOT_CLASS =
  "flex items-center justify-center bt-border-strong bg-black/65 shadow-[inset_0_1px_3px_rgba(0,0,0,0.9)]";
const OPTION_BUTTON_CLASS =
  "rounded border border-neutral-700/85 bg-black/[0.18] text-neutral-300 outline-none ring-0 transition hover:border-cyan-200/45 hover:bg-cyan-950/[0.15] focus:outline-none focus-visible:outline-none focus:ring-0 focus-visible:ring-0 focus:border-cyan-200/60 focus-visible:border-cyan-200/60";
const OPTION_SELECTED_CLASS =
  "border-cyan-200/80 bg-cyan-950/[0.32] text-cyan-50 shadow-[inset_0_0_0_1px_rgba(125,211,252,0.18),0_0_10px_rgba(34,211,238,0.1)]";
const PATTERN_NOT_FOUND_MESSAGE = "Delve another pattern to preview it.";

const getPatternErrorMessage = (error?: string) => {
  if (!error) return "";

  return /pattern.*not found|not found.*pattern/i.test(error)
    ? PATTERN_NOT_FOUND_MESSAGE
    : error;
};

const ItemIcon = ({
  item,
  size = 44,
  muted = false,
}: {
  item?: InventoryItem;
  size?: number;
  muted?: boolean;
}) => {
  const { iconVersion } = useIconVersion();

  return (
    <div
      className={`${SLOT_CLASS} ${muted ? "opacity-35 grayscale" : ""}`}
      style={{ width: size, height: size }}
    >
      {item ? (
        <div
          className="h-[32px] w-[32px] bg-cover bg-center"
          style={{
            background: getItemImageUrl2(item.model, 1, iconVersion),
          }}
        />
      ) : null}
    </div>
  );
};

function PatternsWindow() {
  const [patternObjectId, setPatternObjectId] = useState(readPatternObjectId);
  const [preview, setPreview] = useState<PatternPreview | null>(null);
  const [selectedObjectId, setSelectedObjectId] = useState("");
  const [selectedSkinModelId, setSelectedSkinModelId] = useState<number | null>(
    null,
  );
  const [selectedGlowEffectId, setSelectedGlowEffectId] = useState<
    number | null
  >(null);
  const [isApplying, setIsApplying] = useState(false);
  const [usingMockData, setUsingMockData] = useState(false);
  const [message, setMessage] = useState("");
  const [confirmingClassRestriction, setConfirmingClassRestriction] =
    useState(false);
  const [applyResult, setApplyResult] = useState<PatternApplyResult | null>(
    null,
  );
  const consumedPatternObjectIdRef = useRef("");
  const hasActiveVisualPreviewRef = useRef(false);
  const autoSelectedOptionKeyRef = useRef("");
  const { playerInfo } = usePlayerInfo();
  const { iconVersion } = useIconVersion();

  const selected = useMemo(
    () =>
      preview?.items?.find((entry) => entry.item.objectId === selectedObjectId),
    [preview?.items, selectedObjectId],
  );

  const getPreviewEntry = (objectId: string) =>
    preview?.items?.find((entry) => entry.item.objectId === objectId);
  const requiresSkinOption = !!preview?.skinOptions?.length;
  const requiresGlowOption = !!preview?.glowOptions?.length;
  const hasOptionPicker = requiresSkinOption || requiresGlowOption;
  const previewingLabel =
    preview?.skinOptions?.find((option) => option.model === selectedSkinModelId)
      ?.name ||
    preview?.glowOptions?.find(
      (option) => option.effect === selectedGlowEffectId,
    )?.name ||
    "";
  const needsOptionSelection =
    (requiresSkinOption && !selectedSkinModelId) ||
    (requiresGlowOption && !selectedGlowEffectId);
  const selectedGlowOption = preview?.glowOptions?.find(
    (option) => option.effect === selectedGlowEffectId,
  );
  const previewErrorMessage = getPatternErrorMessage(preview?.error);
  const footerMessage =
    message ||
    selected?.failureReason ||
    selectedGlowOption?.failureReason ||
    (needsOptionSelection
      ? requiresSkinOption
        ? "Choose a skin option to preview."
        : "Choose a glow option to preview."
      : selected?.canApply
        ? "Ready to apply pattern."
        : "Select a compatible item.");
  const footerTarget = selected?.item?.name || "No item selected";
  const sortedPreviewItems = useMemo(
    () =>
      [...(preview?.items || [])].sort((a, b) => {
        if (a.canApply !== b.canApply) {
          return a.canApply ? -1 : 1;
        }

        return (a.item.slot || 0) - (b.item.slot || 0);
      }),
    [preview?.items],
  );

  const clearVisualPreview = useCallback(async () => {
    if (!usingMockData) {
      await clearPatternVisualPreview();
    }
    hasActiveVisualPreviewRef.current = false;
    setSelectedSkinModelId(null);
    setSelectedGlowEffectId(null);
  }, [usingMockData]);

  const closePatternWindow = useCallback(async () => {
    await clearVisualPreview();
    try {
      await getCurrentWebviewWindow().hide();
    } catch {
      window.close();
    }
  }, [clearVisualPreview]);

  const refreshPreview = async (
    objectId = patternObjectId,
    targetObjectId = selectedObjectId,
  ) => {
    const patternWasConsumed =
      !!objectId && objectId === consumedPatternObjectIdRef.current;

    if (!objectId) {
      if (USE_PATTERN_MOCK_DATA) {
        const mockPreview = getMockPatternPreview(targetObjectId);
        setUsingMockData(true);
        setPreview(mockPreview);
        setSelectedObjectId(
          targetObjectId ||
            mockPreview.items?.find((entry) => entry.canApply)?.item.objectId ||
            "",
        );
      } else {
        setPreview({ success: false, error: "No pattern selected." });
      }
      return;
    }

    let data: PatternPreview;
    let nextUsingMockData = false;
    try {
      data = await getPatternPreview(objectId, targetObjectId);
    } catch (error) {
      if (patternWasConsumed) {
        return;
      }

      if (!USE_PATTERN_MOCK_DATA) {
        throw error;
      }

      data = getMockPatternPreview(targetObjectId);
      nextUsingMockData = true;
      setMessage("Showing mock pattern data.");
    }

    if (!data?.success && patternWasConsumed) {
      return;
    }

    if (!data?.success && USE_PATTERN_MOCK_DATA) {
      data = getMockPatternPreview(targetObjectId);
      nextUsingMockData = true;
      setMessage("Showing mock pattern data.");
    }

    setUsingMockData(nextUsingMockData);
    setPreview(data);
    if (data?.items?.length) {
      const previewItems = data.items;
      const firstEligible = data.items.find(
        (entry: PatternPreviewItem) => entry.canApply,
      );
      const nextSelectedObjectId =
        targetObjectId ||
        (selectedObjectId &&
        previewItems.some(
          (entry: PatternPreviewItem) =>
            entry.item.objectId === selectedObjectId,
        )
          ? selectedObjectId
          : firstEligible?.item.objectId || "");
      setSelectedObjectId((current) =>
        current &&
        previewItems.some(
          (entry: PatternPreviewItem) => entry.item.objectId === current,
        )
          ? current
          : firstEligible?.item.objectId || "",
      );
      if (!targetObjectId && nextSelectedObjectId) {
        const dataWithOptions = await getPatternPreview(
          objectId,
          nextSelectedObjectId,
        );
        setPreview(dataWithOptions);
      }
    }
  };

  useEffect(() => {
    refreshPreview();
  }, [patternObjectId]);

  useEffect(() => {
    const syncWindowData = (event: Event) => {
      // Warm CEF surfaces receive their state on this event. Use its targeted
      // payload directly: same-origin localStorage is shared by all preloaded
      // BTUI surfaces and may already have been changed by another window.
      const detail = (event as CustomEvent<unknown>).detail;
      const next = readPatternObjectId(detail ?? readWindowExtraData());
      if (next && next !== patternObjectId) {
        consumedPatternObjectIdRef.current = "";
        clearVisualPreview();
        setPatternObjectId(next);
        setSelectedObjectId("");
        setSelectedSkinModelId(null);
        setSelectedGlowEffectId(null);
        setMessage("");
      }
    };

    window.addEventListener("storage", syncWindowData);
    window.addEventListener("btui-window-extra-data", syncWindowData);

    return () => {
      window.removeEventListener("storage", syncWindowData);
      window.removeEventListener("btui-window-extra-data", syncWindowData);
    };
  }, [clearVisualPreview, patternObjectId]);

  useEffect(() => {
    return () => {
      clearPatternVisualPreview().catch(() => {});
    };
  }, []);

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload?.payload;
    if (
      message?.Type !== MessageType.UpdateInventory &&
      message?.Type !== MessageType.PartialInventoryUpdate
    ) {
      return;
    }

    if (!hasActiveVisualPreviewRef.current) {
      refreshPreview(patternObjectId, selectedObjectId);
    }
  });

  const onSelectTarget = async (item: InventoryItem) => {
    const entry = getPreviewEntry(item.objectId);
    if (!entry?.canApply) {
      return;
    }

    setSelectedObjectId(item.objectId);
    setSelectedSkinModelId(null);
    setSelectedGlowEffectId(null);
    hasActiveVisualPreviewRef.current = false;
    if (!usingMockData) {
      await clearPatternVisualPreview();
    }
    await refreshPreview(patternObjectId, item.objectId);
  };

  const onSelectSkinOption = async (option: PatternSkinOption) => {
    if (!selectedObjectId) {
      return;
    }

    setSelectedSkinModelId(option.model);
    setSelectedGlowEffectId(null);
    setMessage(option.name);
    hasActiveVisualPreviewRef.current = true;
    if (!usingMockData) {
      const result = await previewPatternVisual(selectedObjectId, {
        modelId: option.model,
        extension: option.extension ?? undefined,
      });
      if (result && result.success === false && result.error) {
        setMessage(result.error);
      }
    }
  };

  // An extracted skin carries exactly one appearance, so there is nothing to
  // choose: pick it as soon as the target is known, so Apply and the preview
  // do not wait on a click at a lone tile. Once per target, so Reset sticks.
  useEffect(() => {
    const options = preview?.skinOptions;
    if (!selectedObjectId || options?.length !== 1) return;

    const key = `${patternObjectId}:${selectedObjectId}`;
    if (autoSelectedOptionKeyRef.current === key) return;

    autoSelectedOptionKeyRef.current = key;
    void onSelectSkinOption(options[0]);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [preview?.skinOptions, selectedObjectId, patternObjectId]);

  const onSelectGlowOption = async (option: PatternGlowOption) => {
    if (!selectedObjectId || option.canApply === false) {
      setMessage(
        option.failureReason || "This glow is not compatible with that item.",
      );
      return;
    }

    setSelectedGlowEffectId(option.effect);
    setSelectedSkinModelId(null);
    setMessage(option.name);
    hasActiveVisualPreviewRef.current = true;
    if (!usingMockData) {
      await previewPatternVisual(selectedObjectId, { effectId: option.effect });
    }
  };

  const onApply = () => {
    if (!selected?.canApply || !preview?.pattern) return;

    if (preview.addedClassRestriction?.length) {
      setConfirmingClassRestriction(true);
      return;
    }

    void applyConfirmed();
  };

  const applyConfirmed = async () => {
    if (!selected?.canApply || !preview?.pattern) return;

    const appliedPatternObjectId = preview.pattern.objectId;
    const appliedTargetName = selected.item.name;

    setIsApplying(true);
    setMessage("");
    if (usingMockData) {
      window.setTimeout(() => {
        setIsApplying(false);
        setMessage("Mock pattern applied.");
        setApplyResult({
          title: "Pattern Applied",
          message: "Mock pattern applied.",
          targetName: appliedTargetName,
          tone: "success",
        });
        void closePatternWindow();
      }, 250);
      return;
    }

    let response: Awaited<ReturnType<typeof applyPattern>>;
    try {
      response = await applyPattern(
        appliedPatternObjectId,
        selected.item.objectId,
        selectedSkinModelId || undefined,
        selectedGlowEffectId || undefined,
      );
    } catch {
      const errorMessage =
        "Unable to complete the pattern request. Check the item's charges before trying again.";
      setMessage(errorMessage);
      setApplyResult({
        title: "Pattern Request Failed",
        message: errorMessage,
        targetName: appliedTargetName,
        tone: "failure",
      });
      return;
    } finally {
      setIsApplying(false);
    }

    const responseMessage =
      response?.message || response?.error || "Pattern could not be applied.";

    if (response?.success) {
      setMessage(responseMessage);
      setApplyResult({
        title: "Pattern Applied",
        message: responseMessage,
        targetName: appliedTargetName,
        tone: "success",
      });
      consumedPatternObjectIdRef.current = appliedPatternObjectId;
      await closePatternWindow();
    } else {
      setMessage(responseMessage);
      setApplyResult({
        title: response?.patternConsumed ? "Pattern Faded" : "Pattern Failed",
        message: responseMessage,
        targetName: appliedTargetName,
        tone: "failure",
      });

      if (response?.patternConsumed) {
        consumedPatternObjectIdRef.current = appliedPatternObjectId;
        await closePatternWindow();
      }
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Patterns}
      containerClassName=""
      onBeforeClose={clearVisualPreview}
      showCornerIcons
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-[#d8d0bb]"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
        <div className="relative h-full w-full overflow-hidden">
          <div className="absolute inset-0 px-[2px] pt-[4px] text-sm">
            <div className="flex h-full flex-col pb-[46px]">
              <div className={`${PANEL_CLASS} mb-2`}>
                <div className="flex items-center justify-between bt-border-b bg-black/[0.18] px-2.5 py-1">
                  <div className="ml-[30px] text-[13px] uppercase text-neutral-400">
                    Preview
                  </div>
                  <div className="mr-[60px] max-w-[235px] truncate text-[13px] text-neutral-400">
                    {selected?.item?.name || "Choose a compatible item"}
                  </div>
                </div>
                <div className="flex gap-3 p-2.5">
                  <div className="grid w-[140px] shrink-0 grid-cols-2 gap-2 border-r border-neutral-700/45 pr-3">
                    <div className="flex flex-col items-center text-center">
                      <ItemIcon item={selected?.item} size={46} />
                      <div className="mt-1 text-[13px] uppercase text-neutral-500">
                        Item
                      </div>
                    </div>
                    <div className="flex flex-col items-center text-center">
                      <ItemIcon item={preview?.pattern} size={46} />
                      <div className="mt-1 text-[13px] uppercase text-neutral-500">
                        Pattern
                      </div>
                    </div>
                  </div>
                  <div className="min-w-0 flex-1 text-left">
                    <div className="truncate text-[15px] ysabeauBold text-neutral-100">
                      {preview?.pattern?.name || "Pattern"}
                    </div>
                    <div className="mt-1 text-[13px] leading-4 text-neutral-200">
                      {preview?.effectDescription ||
                        previewErrorMessage ||
                        "Loading pattern details..."}
                    </div>
                    {preview?.upgradePreviewDescription && (
                      <div className="mt-1 text-[13px] leading-3.5 text-cyan-100">
                        {preview.upgradePreviewDescription}
                      </div>
                    )}
                    {/* A pattern whose effect line already says everything sends an empty
                        compatibility line, and the room goes to the reason below instead. */}
                    {(!preview || preview.compatibilityDescription) && (
                      <div className="mt-1 text-[13px] leading-3.5 text-neutral-400">
                        {preview?.compatibilityDescription ||
                          previewErrorMessage ||
                          "Checking compatible items..."}
                      </div>
                    )}
                    <div className="mt-1.5 flex items-center gap-2 text-[13px]">
                      <span className="rounded-sm border border-neutral-700/75 bg-black/25 px-1.5 py-0.5 text-neutral-300">
                        <span className="text-cyan-100">
                          {preview?.compatible ? "Compatible" : "Checking"}
                        </span>
                      </span>
                      {preview?.requiresEmptyBackpackSlot && (
                        <span
                          className={
                            preview.applicationReady
                              ? "text-neutral-400"
                              : "text-amber-200"
                          }
                        >
                          Requires: 1 free backpack slot
                        </span>
                      )}
                    </div>
                    {/* The reason an item is refused is the line a player has to be able
                        to read in full, so it gets its own row and wraps rather than
                        sharing the chip row and being cut off. */}
                    {!preview?.applicationReady &&
                      preview?.applicationFailureReason && (
                        <div className="mt-1 text-[13px] leading-4 text-amber-200">
                          {preview.applicationFailureReason}
                        </div>
                      )}
                    {hasOptionPicker &&
                      needsOptionSelection &&
                      !(
                        !preview?.applicationReady &&
                        preview?.applicationFailureReason
                      ) && (
                        <div className="mt-1 text-[13px] leading-4 text-cyan-100/70">
                          Choose an option to preview it.
                        </div>
                      )}
                  </div>
                </div>
              </div>

              {hasOptionPicker && (
                <div className={`${PANEL_CLASS} mb-2`}>
                  <div className="flex items-center justify-between bt-border-b bg-black/[0.18] px-2.5 py-1">
                    <div className="text-[13px] uppercase text-neutral-300">
                      {requiresSkinOption ? "Skin Options" : "Glow Options"}
                    </div>
                    <div className="flex items-center gap-2">
                      {previewingLabel && (
                        <div className="max-w-[190px] truncate text-[13px] text-neutral-400">
                          Previewing {previewingLabel}
                        </div>
                      )}
                      <button
                        className="text-[13px] uppercase text-neutral-400 hover:text-neutral-100 disabled:opacity-35"
                        disabled={!selectedSkinModelId && !selectedGlowEffectId}
                        onClick={clearVisualPreview}
                      >
                        Reset
                      </button>
                    </div>
                  </div>
                  <div
                    className={`grid max-h-[126px] gap-1.5 overflow-y-auto p-1.5 ${
                      requiresSkinOption ? "grid-cols-4" : "grid-cols-2"
                    }`}
                  >
                    {requiresSkinOption &&
                      preview.skinOptions?.map((option) => {
                        const selectedOption =
                          selectedSkinModelId === option.model;
                        return (
                          <button
                            key={`${option.id}-${option.model}`}
                            className={`${OPTION_BUTTON_CLASS} p-1 text-left ${
                              selectedOption ? OPTION_SELECTED_CLASS : ""
                            }`}
                            onClick={() => onSelectSkinOption(option)}
                          >
                            <div
                              className="mx-auto h-[28px] w-[28px] bg-cover bg-center"
                              style={{
                                background: getItemImageUrl2(
                                  option.model,
                                  0.85,
                                  iconVersion,
                                ),
                              }}
                            />
                            <div className="mt-0.5 truncate text-center text-[13px]">
                              {option.name}
                            </div>
                          </button>
                        );
                      })}
                    {requiresGlowOption &&
                      preview.glowOptions?.map((option) => {
                        const selectedOption =
                          selectedGlowEffectId === option.effect;
                        return (
                          <BTTooltip
                            key={`${option.id}-${option.effect}`}
                            tooltip={option.failureReason}
                          >
                            <span className="grid">
                              <button
                                disabled={option.canApply === false}
                                className={`${OPTION_BUTTON_CLASS} flex min-h-[28px] items-center gap-1.5 px-2 py-1 text-left ${
                                  selectedOption ? OPTION_SELECTED_CLASS : ""
                                } ${
                                  option.canApply === false
                                    ? "cursor-not-allowed opacity-35 grayscale hover:border-neutral-700/85 hover:bg-black/[0.18]"
                                    : ""
                                }`}
                                onClick={() => onSelectGlowOption(option)}
                              >
                                <span
                                  className={`shrink-0 rounded border px-1 text-[13px] ${
                                    selectedOption
                                      ? "border-cyan-200/55 bg-cyan-900/35 text-cyan-100"
                                      : "border-neutral-600 bg-neutral-950 text-neutral-400"
                                  }`}
                                >
                                  {option.effect}
                                </span>
                                <span className="min-w-0 truncate text-[13px]">
                                  {option.name}
                                </span>
                              </button>
                            </span>
                          </BTTooltip>
                        );
                      })}
                  </div>
                </div>
              )}

              <div className="mb-1 flex items-center justify-between px-1 text-[13px] uppercase text-neutral-400">
                <span>Compatible Items</span>
                <span>
                  {preview?.items?.filter((entry) => entry.canApply).length ||
                    0}
                  /{preview?.items?.length || 0}
                </span>
              </div>

              <div className="min-h-0 flex-1 overflow-y-auto bt-border bg-black/[0.12] p-1 shadow-[inset_0_1px_8px_rgba(0,0,0,0.25)]">
                <InventoryItemList
                  items={sortedPreviewItems.map((entry) => entry.item)}
                  selectedIds={selectedObjectId ? [selectedObjectId] : []}
                  iconVersion={iconVersion}
                  playerLevel={playerInfo?.level || 1}
                  dimmedIds={sortedPreviewItems
                    .filter((entry) => !entry.canApply)
                    .map((entry) => entry.item.objectId)}
                  onToggleItem={onSelectTarget}
                  selectedClassName="border-cyan-200/60 bg-cyan-950/[0.24] text-cyan-50 shadow-[inset_0_0_0_1px_rgba(125,211,252,0.12)]"
                  hoverClassName="hover:border-cyan-200/35 hover:bg-cyan-950/10"
                  dimmedClassName="opacity-[0.38] grayscale"
                  statusClassName="text-neutral-500"
                  getItemStatus={(item) => {
                    const entry = getPreviewEntry(item.objectId);
                    return entry?.canApply ? undefined : "Locked";
                  }}
                  getTooltipExtra={(item) => {
                    const entry = getPreviewEntry(item.objectId);
                    if (!entry || entry.canApply || !entry.failureReason) {
                      return null;
                    }

                    return (
                      <div className="mt-1 max-w-[260px] text-sm text-red-300">
                        {entry.failureReason}
                      </div>
                    );
                  }}
                />
              </div>
            </div>
          </div>

          <div className="absolute inset-x-0 bottom-0 h-[46px] border-t border-neutral-700/70 bg-black/45 px-3 shadow-[inset_0_1px_0_rgba(255,255,255,0.06)]">
            <div className="flex h-full items-center gap-2">
              <ItemIcon item={selected?.item} size={30} muted={!selected} />
              <div className="min-w-0 flex-1 text-left">
                <div className="truncate text-[13px] ysabeauBold leading-4 text-neutral-100">
                  {footerTarget}
                </div>
                <div className="truncate text-[13px] leading-3 text-cyan-100/75">
                  {footerMessage}
                </div>
              </div>
              <BTTextButton
                disabled={
                  !selected?.canApply || isApplying || needsOptionSelection
                }
                onClick={onApply}
                className="mr-[10px] w-[92px] shrink-0"
              >
                {isApplying ? "Applying" : "Apply"}
              </BTTextButton>
            </div>
          </div>

          {confirmingClassRestriction && (
            <ConfirmOverlay
              title="Class Restriction"
              body={`Applying ${preview?.pattern?.name ?? "this pattern"} will restrict ${selected?.item?.name ?? "this item"} to ${formatClassList(preview?.addedClassRestriction ?? [])}. No other class will be able to equip it afterwards. Do you wish to continue?`}
              busy={isApplying}
              onCancel={() => setConfirmingClassRestriction(false)}
              onConfirm={() => {
                setConfirmingClassRestriction(false);
                void applyConfirmed();
              }}
            />
          )}

          {applyResult && (
            <div className="absolute inset-0 z-[80] flex items-center justify-center bg-black/80 px-8 text-center">
              <div className="w-full border border-neutral-600/80 bg-neutral-950/90 px-5 py-4 shadow-[inset_0_1px_0_rgba(255,255,255,0.08),0_10px_28px_rgba(0,0,0,0.75)]">
                <div
                  className={`text-[13px] uppercase ${
                    applyResult.tone === "success"
                      ? "text-cyan-100/80"
                      : "text-red-200/85"
                  }`}
                >
                  {applyResult.title}
                </div>
                <div className="mt-2 text-[16px] ysabeauBold leading-5 text-neutral-100">
                  {applyResult.targetName}
                </div>
                <div className="mx-auto mt-2 max-w-[330px] text-[13px] leading-4 text-neutral-200">
                  {applyResult.message}
                </div>
                <div className="mt-4 flex justify-center">
                  <BTTextButton
                    className="w-[110px]"
                    onClick={() => setApplyResult(null)}
                  >
                    Continue
                  </BTTextButton>
                </div>
              </div>
            </div>
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}

export default PatternsWindow;
