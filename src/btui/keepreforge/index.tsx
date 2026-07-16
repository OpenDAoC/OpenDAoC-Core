import { useEffect, useMemo, useState } from "react";
import type { CSSProperties, ReactNode } from "react";
import Tooltip from "rc-tooltip";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  PropertyOption,
  WindowType,
  eProperty,
  getItemImageUrl2,
  getPropertiesForRealm,
} from "../../util";
import propertyData from "../../data/property_data.json";
import {
  usePlayerInfo,
  usePlayerRealm,
} from "../components/PlayerInfoProvider";
import {
  BTButton,
  BTChip,
  BTContentWell,
  BTDataCard,
  BTDataCardHeader,
  BTEmptyState,
  BTItemSlot,
  BTListRow,
  BTListRowButton,
  BTPanel,
  BTTextField,
} from "../design-system";
import BTUIWindow from "../components/BTUIWindow";
import {
  KeepReforgeOrder,
  KeepReforgeStatLine,
  KeepReforgeState,
  buyKeepReforgePriorityContract,
  cancelKeepReforge,
  claimKeepReforge,
  createKeepReforge,
  depositKeepReforgeMaterials,
  getKeepReforgeState,
  previewKeepReforge,
  previewKeepReforgeOrder,
  startKeepReforge,
  updateKeepReforge,
} from "../api/keepReforge";
import { InventoryItem } from "../auctionhouse";

// Window size. Width is freely adjustable: the inventory column is a fixed
// 345px and the two right panels flex to fill whatever space remains, so the
// content always fits the frame without clipping. Height: 2px padding ×2 +
// masthead (60) + 10px gap + grid (600).
const SIZE = {
  Width: 1312,
  Height: 636,
};

// The shared nine-slice frame reserves a transparent border on every side for
// its art. Keep it slim (matching the other windows) so the content sits close
// to the window edge instead of behind a wide buffer.
const FRAME_BORDER = 8;
const FRAME_SIZE = {
  Width: SIZE.Width + FRAME_BORDER * 2,
  Height: SIZE.Height + FRAME_BORDER * 2,
};

const PANEL_CLASSES =
  "h-full border border-neutral-700/65 bg-neutral-950/30 px-[8px] py-[14px]";
const FORGE_PANEL_CLASSES =
  "h-full border border-neutral-700/65 bg-neutral-950/30 px-[8px] py-[14px]";
const FIELD_BASE =
  "lfg-field min-w-0 rounded-none border border-neutral-700/70 bg-black/40 text-neutral-200 shadow-none";
const FIELD_CLASSES = `${FIELD_BASE} px-[8px] text-[13px]`;
const BODY_TEXT = "text-neutral-300";
const TEXT_CLASS = "ysabeauBold text-base text-btgold";
const TOOLTIP_CLASS =
  "border border-neutral-700/70 bg-black/95 shadow-[0_8px_18px_rgba(0,0,0,0.55)]";
const DEFAULT_ITEM_LEVEL = 50;

type FrontierResourceKey = "albion" | "midgard" | "hibernia";

const FRONTIER_RESOURCES: Array<{
  key: FrontierResourceKey;
  shortName: string;
  name: string;
  source: string;
  model: number;
}> = [
  {
    key: "albion",
    shortName: "Lumber",
    name: "Highland Lumber",
    source: "Albion frontier lumber nodes",
    model: 520,
  },
  {
    key: "midgard",
    shortName: "Ore",
    name: "Runic Ore",
    source: "Midgard frontier rockpiles",
    model: 514,
  },
  {
    key: "hibernia",
    shortName: "Fiber",
    name: "Verdant Fiber",
    source: "Hibernia frontier plant nodes",
    model: 535,
  },
];

function isKeepReforgeProperty(name: number) {
  if (isUnsupportedKeepReforgeProperty(name)) return false;

  return (
    isStatProperty(name) ||
    name === eProperty.MaxMana ||
    name === eProperty.MaxHealth ||
    (name >= eProperty.Resist_First && name <= eProperty.Resist_Last) ||
    (name >= eProperty.Skill_First && name <= eProperty.Skill_Last) ||
    isCategoryAllSkillsProperty(name)
  );
}

function getPropertyOptions(realm: number) {
  return getPropertiesForRealm(realm)
    .filter(({ name }) => isKeepReforgeProperty(name))
    .sort((a, b) => a.value.localeCompare(b.value));
}

/** A line can already hold another realm's property (an order placed before a
 *  realm transfer, say). Keep it selectable so the select never renders blank. */
function withCurrentProperty(options: PropertyOption[], property: number) {
  if (options.some((option) => option.name === property)) return options;

  const current = (propertyData as PropertyOption[]).find(
    (option) => option.name === property,
  );
  if (!current) return options;

  return [...options, current].sort((a, b) => a.value.localeCompare(b.value));
}

const MOCK_STATE: KeepReforgeState = {
  success: true,
  keep: {
    keepId: 100,
    name: "",
    realm: 3,
    reforgeIntel: {
      activeOrderCount: 3,
      awaitingMaterialCount: 1,
      awaitingCrafterCount: 1,
      inProgressCount: 1,
      completeCount: 0,
      capturedCount: 0,
      completionSoonCount: 1,
      nextCompletionSeconds: 1260,
    },
  },
  maxLines: 10,
  reforgeHours: 4,
  inactiveReforgeHours: 8,
  currentReforgeHours: 8,
  crafterBountyReward: 500,
  items: [],
  orders: [
    {
      orderId: "mock-order-sleeves",
      keepId: 100,
      keepName: "Glenlock Faste",
      ownerName: "Empty",
      itemName: "Stonepin Woven Sleeves",
      itemLevel: 50,
      itemModel: 619,
      originalUtility: 60,
      finalUtility: 60,
      requiredCraftSkill: 2,
      requiredCraftSkillName: "Tailoring",
      requiredMaterialId: "",
      requiredMaterialName: "",
      materialsRequired: 12,
      materialsDeposited: 12,
      albionResourcesRequired: 5,
      midgardResourcesRequired: 5,
      hiberniaResourcesRequired: 5,
      albionResourcesStored: 0,
      midgardResourcesStored: 0,
      hiberniaResourcesStored: 0,
      feedBlocksRequired: 0,
      feedBlocksCompleted: 0,
      feedBlockSeconds: 0,
      nextFeedSeconds: 0,
      status: 1,
      statusName: "AwaitingResources",
      crafterName: "",
      crafterSignature: "Reforged at Glenlock Faste",
      priorityContractSeconds: 0,
      canBuyPriorityContract: true,
      secondsRemaining: 0,
      isMine: true,
      canDeposit: true,
      canStart: false,
      canClaim: false,
      canCancel: true,
      canEditStats: true,
      stats: [
        { property: eProperty.Strength, value: 18, locked: false },
        { property: eProperty.Constitution, value: 18, locked: false },
        { property: eProperty.Intelligence, value: 18, locked: false },
        { property: eProperty.Resist_Energy, value: 6, locked: false },
        { property: eProperty.Dexterity, value: 18, locked: false },
      ],
    },
    {
      orderId: "mock-order-pants",
      keepId: 100,
      keepName: "Glenlock Faste",
      ownerName: "Empty",
      itemName: "Luminous Pants of Impassioned Atrocity",
      itemLevel: 50,
      itemModel: 636,
      originalUtility: 60,
      finalUtility: 0,
      requiredCraftSkill: 2,
      requiredCraftSkillName: "Tailoring",
      requiredMaterialId: "",
      requiredMaterialName: "",
      materialsRequired: 12,
      materialsDeposited: 12,
      albionResourcesRequired: 5,
      midgardResourcesRequired: 5,
      hiberniaResourcesRequired: 5,
      albionResourcesStored: 0,
      midgardResourcesStored: 0,
      hiberniaResourcesStored: 0,
      feedBlocksRequired: 0,
      feedBlocksCompleted: 0,
      feedBlockSeconds: 0,
      nextFeedSeconds: 0,
      status: 1,
      statusName: "AwaitingResources",
      crafterName: "",
      crafterSignature: "",
      priorityContractSeconds: 0,
      canBuyPriorityContract: true,
      secondsRemaining: 0,
      isMine: true,
      canDeposit: true,
      canStart: false,
      canClaim: false,
      canCancel: true,
      canEditStats: false,
      stats: [],
    },
    {
      orderId: "mock-order-staff",
      keepId: 100,
      keepName: "Glenlock Faste",
      ownerName: "Empty",
      itemName: "Truesilver Staff of the Mind",
      itemLevel: 50,
      itemModel: 19,
      originalUtility: 60,
      finalUtility: 58.34,
      requiredCraftSkill: 1,
      requiredCraftSkillName: "Weaponcrafting",
      requiredMaterialId: "",
      requiredMaterialName: "",
      materialsRequired: 12,
      materialsDeposited: 12,
      albionResourcesRequired: 5,
      midgardResourcesRequired: 5,
      hiberniaResourcesRequired: 5,
      albionResourcesStored: 5,
      midgardResourcesStored: 5,
      hiberniaResourcesStored: 5,
      feedBlocksRequired: 0,
      feedBlocksCompleted: 0,
      feedBlockSeconds: 0,
      nextFeedSeconds: 0,
      status: 3,
      statusName: "AwaitingCrafter",
      crafterName: "",
      crafterSignature: "",
      priorityContractSeconds: 0,
      canBuyPriorityContract: true,
      secondsRemaining: 1260,
      isMine: true,
      canDeposit: false,
      canStart: false,
      canClaim: false,
      canCancel: false,
      canEditStats: false,
      stats: [
        { property: eProperty.Strength, value: 21, locked: false },
        { property: eProperty.Constitution, value: 21, locked: false },
        { property: eProperty.Resist_Body, value: 7 },
        { property: eProperty.Resist_Slash, value: 7 },
        { property: eProperty.Skill_Parry, value: 3 },
        { property: eProperty.MaxHealth, value: 40 },
      ],
    },
  ],
};

function secondsToLabel(seconds: number) {
  if (!seconds || seconds <= 0) return "";
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  return `${hours}h ${minutes.toString().padStart(2, "0")}m`;
}

function hoursToLabel(hours?: number) {
  if (!hours || hours <= 0) return "";
  return `${hours}h`;
}

function formatStatusName(statusName?: string) {
  return (statusName || "")
    .replace(/([a-z])([A-Z])/g, "$1 $2")
    .replace(/_/g, " ")
    .trim();
}

function statUtility(line: KeepReforgeStatLine) {
  const property = line.property;
  const value = Number(line.value) || 0;
  if (isStatProperty(property)) {
    return value * 0.6667;
  }
  if (property === eProperty.MaxHealth) return value * 0.25;
  if (property === eProperty.MaxMana) return value * 2;
  if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) {
    return value * 2;
  }
  if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last) {
    return value * 5;
  }
  if (isCategoryAllSkillsProperty(property)) return value * 5;
  return 0;
}

function getLineCap(property: number, itemLevel?: number) {
  const level = Math.min(
    DEFAULT_ITEM_LEVEL,
    Math.max(1, Math.round(Number(itemLevel) || DEFAULT_ITEM_LEVEL)),
  );
  if (isStatProperty(property)) {
    return Math.min(75, Math.max(3, Math.round(level * 1.5)));
  }
  if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) {
    return Math.min(26, Math.max(1, Math.ceil(level / 2)));
  }
  if (
    (property >= eProperty.Skill_First && property <= eProperty.Skill_Last) ||
    isCategoryAllSkillsProperty(property)
  ) {
    return Math.min(11, Math.max(1, Math.ceil(level / 5)));
  }
  if (property === eProperty.MaxHealth)
    return Math.min(200, Math.max(4, level * 4));
  if (property === eProperty.MaxMana) return Math.min(50, Math.max(1, level));
  return 1;
}

function sanitizeStatValue(
  value: string | number,
  property: number,
  itemLevel?: number,
) {
  const numberValue = Math.trunc(Number(value));
  if (!Number.isFinite(numberValue)) return 0;
  return Math.min(getLineCap(property, itemLevel), Math.max(0, numberValue));
}

function isUnsupportedKeepReforgeProperty(property: number) {
  return (
    property === eProperty.Skill_EtherealShriek ||
    property === eProperty.Skill_PhantasmalWail ||
    property === eProperty.Skill_SpectralForce ||
    property === eProperty.Skill_SpectralGuard ||
    property === eProperty.Skill_Cursing ||
    property === eProperty.Skill_Hexing ||
    property === eProperty.Skill_Witchcraft ||
    property === eProperty.Focus_EtherealShriek ||
    property === eProperty.Focus_PhantasmalWail ||
    property === eProperty.Focus_SpectralForce ||
    property === eProperty.Focus_Cursing ||
    property === eProperty.Focus_Hexing ||
    property === eProperty.Focus_Witchcraft
  );
}

function isStatProperty(property: number) {
  return (
    (property >= eProperty.Stat_First && property <= eProperty.Stat_Last) ||
    property === eProperty.Acuity
  );
}

function isCategoryAllSkillsProperty(property: number) {
  return (
    property === eProperty.AllMagicSkills ||
    property === eProperty.AllMeleeWeaponSkills ||
    property === eProperty.AllDualWieldingSkills ||
    property === eProperty.AllArcherySkills
  );
}

function withDefaultStatLocks(lines?: KeepReforgeStatLine[]) {
  return (lines || []).map((line) => ({
    ...line,
    locked: isCategoryAllSkillsProperty(line.property)
      ? false
      : (line.locked ?? false),
  }));
}

function getItemStatLines(item?: InventoryItem | null) {
  if (!item) return [];

  const lines: KeepReforgeStatLine[] = [];
  for (let index = 1; index <= 10; index += 1) {
    const property = Number(item[`bonus${index}Type` as keyof InventoryItem]);
    const value = Number(item[`bonus${index}` as keyof InventoryItem]);
    if (property > 0 && value > 0) {
      lines.push({
        property,
        value,
        locked: false,
      });
    }
  }

  return lines;
}

function itemIconStyle(model?: number, size = 58) {
  const background = model ? getItemImageUrl2(model, size / 32) : "";
  return background ? { background } : undefined;
}

function CookTimeBadge({
  state,
  selectedOrder,
}: {
  state: KeepReforgeState | null;
  selectedOrder: KeepReforgeOrder | null;
}) {
  const activeHours = state?.reforgeHours ?? 8;
  const inactiveHours = state?.inactiveReforgeHours ?? activeHours * 2;
  const currentHours = state?.currentReforgeHours ?? activeHours;
  const initiationSeconds = state?.initiationSeconds ?? 10;
  const relicEmpowered =
    !!state?.keep?.reforgeIntel?.enemyRelicEmpowered ||
    (state?.keep?.reforgeIntel?.speedMultiplier ?? 1) > 1;
  const remainingLabel =
    selectedOrder?.secondsRemaining && selectedOrder.secondsRemaining > 0
      ? secondsToLabel(selectedOrder.secondsRemaining)
      : "";
  const currentCookLabel = hoursToLabel(currentHours) || "unknown";

  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="bottomRight"
      trigger={["hover"]}
      overlay={
        <div
          className={`${TOOLTIP_CLASS} w-[292px] px-[10px] py-[8px] text-[13px] leading-[17px] text-neutral-300`}
        >
          <div className={`${TEXT_CLASS} mb-[4px]`}>Cook time</div>
          <div>
            Active frontier keep base cook time: {hoursToLabel(activeHours)}.
          </div>
          <div>
            Inactive keep base cook time: {hoursToLabel(inactiveHours)}.
          </div>
          <div>
            Holding an enemy mounted relic cuts the starting cook time in half.
          </div>
          <div>
            This keep is currently {currentCookLabel}
            {relicEmpowered ? " with the relic bonus applied" : ""}.
          </div>
          <div>
            After a {initiationSeconds}s initiation, each extra frontier
            resource delivered to the order cuts 15m from the remaining timer.
          </div>
          {remainingLabel && (
            <div className="mt-[4px] text-[#b8d39b]">
              Selected order remaining: {remainingLabel}.
            </div>
          )}
        </div>
      }
    >
      <BTContentWell
        surface="embedded"
        className="flex h-[34px] items-center gap-[6px] whitespace-nowrap border border-neutral-700/70 bg-black/30 px-[12px]"
      >
        <span className="text-[12px] uppercase tracking-[0.08em] text-neutral-400">
          {remainingLabel ? "Remaining:" : "Cook Time:"}
        </span>
        <span className="ysabeauBold text-[16px] leading-none text-btgold">
          {remainingLabel || currentCookLabel}
        </span>
      </BTContentWell>
    </Tooltip>
  );
}

function ResourceCountChip({
  resource,
  count,
  label,
}: {
  resource: (typeof FRONTIER_RESOURCES)[number];
  count: number;
  label: string;
}) {
  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      overlay={
        <div
          className={`${TOOLTIP_CLASS} px-[9px] py-[6px] text-[13px] leading-[16px] text-neutral-300`}
        >
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#b8d39b]">
            {label}: {count}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[26px] min-w-0 gap-[6px] border border-neutral-700/70 px-[6px]"
        aria-label={`${label} ${resource.name}: ${count}`}
        title={`${resource.name} - ${resource.source}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 20 / 32)}
          size={20}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[22px] text-right text-[13px] leading-[18px] text-neutral-200">
          {count}
        </span>
      </BTChip>
    </Tooltip>
  );
}

function ResourceRequirementChip({
  resource,
  count,
  required,
}: {
  resource: (typeof FRONTIER_RESOURCES)[number];
  count: number;
  required: number;
}) {
  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      overlay={
        <div
          className={`${TOOLTIP_CLASS} px-[9px] py-[6px] text-[13px] leading-[16px] text-neutral-300`}
        >
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#b8d39b]">
            Start resources: {count} / {required}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[26px] min-w-0 gap-[6px] border border-neutral-700/70 px-[6px]"
        aria-label={`${resource.name} start resources: ${count} of ${required}`}
        title={`${resource.name} - ${count}/${required}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 20 / 32)}
          size={20}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[40px] text-right text-[13px] leading-[18px] text-neutral-200">
          {count}/{required}
        </span>
      </BTChip>
    </Tooltip>
  );
}

function SectionHeader({
  children,
  right,
  className = "",
}: {
  children: ReactNode;
  right?: ReactNode;
  className?: string;
}) {
  return (
    <div
      className={`mb-[10px] flex h-[40px] items-center justify-between border-b border-neutral-700/55 px-[4px] ${className}`}
    >
      <span className="flex min-w-0 items-center gap-[12px]">
        <span className={`${TEXT_CLASS} truncate uppercase tracking-[0.08em]`}>
          {children}
        </span>
      </span>
      {right ? <span className="shrink-0">{right}</span> : null}
    </div>
  );
}

function ActionButton({
  children,
  disabled,
  onClick,
  className = "",
  tooltip,
  fill = false,
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick: () => void;
  className?: string;
  tooltip?: string;
  fill?: boolean;
}) {
  const button = (
    <BTButton
      variant="action"
      className={`h-[34px] gap-[7px] ysabeauBold ${fill ? "w-full" : ""} ${className}`}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </BTButton>
  );

  if (!tooltip) return button;

  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      overlay={
        <div
          className={`${TOOLTIP_CLASS} px-[9px] py-[6px] text-[13px] leading-[16px] text-neutral-300`}
        >
          {tooltip}
        </div>
      }
    >
      <span className={fill ? "block w-full" : "inline-block"}>{button}</span>
    </Tooltip>
  );
}

export default function KeepReforgeWindow() {
  const { authStatus } = usePlayerInfo();
  const playerRealm = usePlayerRealm();
  const propertyOptions = useMemo(
    () => getPropertyOptions(playerRealm),
    [playerRealm],
  );
  const useMock =
    new URLSearchParams(window.location.search).get("mock") === "1";
  const [state, setState] = useState<KeepReforgeState | null>(
    useMock ? MOCK_STATE : null,
  );
  const [selectedItemId, setSelectedItemId] = useState<string>(
    useMock ? "" : "",
  );
  const [selectedOrderId, setSelectedOrderId] = useState<string>(
    useMock ? MOCK_STATE.orders[0]?.orderId || "" : "",
  );
  const [stats, setStats] = useState<KeepReforgeStatLine[]>([]);
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [selectedPveDropId, setSelectedPveDropId] = useState("");

  const selectedItem = useMemo(
    () =>
      state?.items?.find((item) => item.objectId === selectedItemId) ?? null,
    [state, selectedItemId],
  );
  const selectedOrder = useMemo(
    () =>
      state?.orders?.find((order) => order.orderId === selectedOrderId) ?? null,
    [state, selectedOrderId],
  );
  const selectedItemLevel =
    selectedOrder?.itemLevel ?? selectedItem?.level ?? DEFAULT_ITEM_LEVEL;

  const canEditOrderStats = !!selectedOrder?.canEditStats;
  const canEditItemPreview = !!selectedItem && !selectedOrder;
  const canEditStats = canEditOrderStats || canEditItemPreview;
  const canCheckStats = canEditStats;
  const selectedOrderResourcesStored = selectedOrder
    ? selectedOrder.albionResourcesStored +
      selectedOrder.midgardResourcesStored +
      selectedOrder.hiberniaResourcesStored
    : 0;
  const selectedOrderResourcesRequired = selectedOrder
    ? selectedOrder.albionResourcesRequired +
      selectedOrder.midgardResourcesRequired +
      selectedOrder.hiberniaResourcesRequired
    : 0;
  const isAwaitingResources =
    !!selectedOrder &&
    !canEditStats &&
    selectedOrderResourcesStored < selectedOrderResourcesRequired;
  const selectedOrderAtCurrentKeep =
    !!state?.keep &&
    !!selectedOrder &&
    state.keep.keepId === selectedOrder.keepId;
  const addResourcesDisabledReason = !selectedOrder
    ? "Select a forge order."
    : busy
      ? "The forge is already working."
      : selectedOrder.canDeposit
        ? ""
        : !state?.keep
          ? `Stand near the lord at ${selectedOrder.keepName} to add resources.`
          : !selectedOrderAtCurrentKeep
            ? `Travel to ${selectedOrder.keepName} to add resources.`
            : !isAwaitingResources
              ? "This order already has its frontier resources."
              : "This order is not accepting resources.";
  const utilityBudget = canEditStats
    ? (selectedOrder?.originalUtility ?? Number(selectedItem?.utility || 0))
    : 0;
  const visibleStats = canEditStats ? stats : [];
  const usedUtility = visibleStats.reduce(
    (sum, line) => sum + statUtility(line),
    0,
  );
  const remainingUtility = utilityBudget - usedUtility;
  const displayRemainingUtility =
    Math.abs(remainingUtility) < 0.005 ? 0 : remainingUtility;
  const overBudget = displayRemainingUtility < -0.01;
  const utilityPercent =
    utilityBudget > 0
      ? Math.min(100, Math.max(0, (usedUtility / utilityBudget) * 100))
      : 0;
  const intel = state?.keep?.reforgeIntel;
  const crafterBountyReward = state?.crafterBountyReward ?? 250;
  const intelLabel = intel
    ? `${intel.activeOrderCount} forge ${intel.activeOrderCount === 1 ? "order" : "orders"}`
    : "";
  const nextCompletionLabel =
    intel?.nextCompletionSeconds && intel.nextCompletionSeconds > 0
      ? `next ${secondsToLabel(intel.nextCompletionSeconds)}`
      : "";
  const carriedResources = state?.carriedResources;
  const carriedResourceTotalCap =
    (state?.frontierResourceCarryCap ?? 5) * FRONTIER_RESOURCES.length;
  const resourceTask = state?.resourceTask;
  const resourceTaskComplete =
    !!resourceTask?.completedAt &&
    !resourceTask.completedAt.startsWith("0001-");

  const load = async (options: { initializeSelection?: boolean } = {}) => {
    if (useMock) return;
    try {
      const response = await getKeepReforgeState();
      setState(response);
      if (options.initializeSelection) {
        const firstItemId = response.items?.[0]?.objectId || "";
        setSelectedItemId(firstItemId);
        setSelectedOrderId(
          firstItemId ? "" : response.orders?.[0]?.orderId || "",
        );
      }
    } catch (error) {
      setMessage(`Could not load keep reforge data: ${String(error)}`);
    }
  };

  useEffect(() => {
    load({ initializeSelection: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    if (selectedItem) setStats(getItemStatLines(selectedItem));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selectedItemId]);

  useEffect(() => {
    if (selectedOrder?.canEditStats) {
      setStats(withDefaultStatLocks(selectedOrder.stats));
    } else if (selectedOrder) {
      setStats([]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selectedOrderId, selectedOrder?.canEditStats]);

  const runAction = async (
    action: () => Promise<any>,
    success: string,
    options: { reload?: boolean } = {},
  ) => {
    setBusy(true);
    setMessage("");
    try {
      const response = useMock ? { success: true } : await action();
      if (!response?.success) {
        setMessage(response?.error || "The keep forge refused the request.");
      } else {
        setMessage(success);
        if (options.reload !== false) {
          await load();
        }
      }
    } catch (error) {
      setMessage(String(error));
    } finally {
      setBusy(false);
    }
  };

  const addLine = () => {
    if (!canEditStats) return;
    if (stats.length >= (state?.maxLines || 10)) return;
    setStats([
      ...stats,
      { property: eProperty.Strength, value: 1, locked: false },
    ]);
  };

  const updateLine = (index: number, patch: Partial<KeepReforgeStatLine>) => {
    setStats(
      stats.map((line, i) => {
        if (i !== index) return line;

        const nextLine = { ...line, ...patch };
        nextLine.value = sanitizeStatValue(
          nextLine.value,
          nextLine.property,
          selectedItemLevel,
        );
        return nextLine;
      }),
    );
  };

  const removeLine = (index: number) => {
    setStats(stats.filter((_, i) => i !== index));
  };

  const preview = () => {
    if (selectedOrder?.canEditStats) {
      runAction(
        () => previewKeepReforgeOrder(selectedOrder.orderId, stats),
        "The final stat plan is valid.",
        { reload: false },
      );
      return;
    }
    if (selectedItem) {
      runAction(
        () => previewKeepReforge(selectedItem.objectId, stats),
        "The preview stat plan is valid.",
        { reload: false },
      );
      return;
    }
  };

  const createOrder = () => {
    if (!selectedItem) return;
    runAction(
      () => createKeepReforge(selectedItem.objectId, stats),
      "The item has been placed into the keep forge with this preview.",
    );
  };

  const updateOrder = () => {
    if (!selectedOrder?.canEditStats) return;
    runAction(
      () => updateKeepReforge(selectedOrder.orderId, stats),
      "The final stat plan has been updated.",
    );
  };

  const orderAction = (
    order: KeepReforgeOrder,
    action: (orderId: string) => Promise<any>,
    success: string,
  ) => runAction(() => action(order.orderId), success);

  const startSelectedOrder = (order: KeepReforgeOrder) =>
    runAction(async () => {
      if (order.canEditStats && stats.length > 0) {
        const updateResponse = await updateKeepReforge(order.orderId, stats);
        if (!updateResponse?.success) return updateResponse;
      }

      return startKeepReforge(order.orderId, selectedPveDropId || undefined);
    }, "The crafter has started the reforge.");

  const content = (
    <div className="relative h-full w-full overflow-hidden text-neutral-300">
      <div className="relative mb-[10px] flex h-[60px] items-end justify-between border-b border-neutral-700/55 px-[6px] pb-[10px]">
        <div className="flex min-w-0 items-center">
          <div className="ysabeauBold ml-[20px] whitespace-nowrap text-xl uppercase leading-none tracking-[0.08em] text-btgold">
            Keep Reforge
          </div>
        </div>
        <div className="mr-[30px] flex min-w-0 items-center justify-end gap-[24px]">
          <div className="min-w-0 text-right">
            <div className="ysabeauBold truncate text-[15px] uppercase tracking-[0.08em] text-btgold">
              {state?.keep?.name || "No Friendly Keep"}
            </div>
            {intel && (
              <div className="truncate text-[13px] leading-[18px] text-neutral-400">
                {intelLabel}
                {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
              </div>
            )}
          </div>
          <CookTimeBadge state={state} selectedOrder={selectedOrder} />
        </div>
      </div>

      <div className="relative grid h-[600px] grid-cols-[345px_minmax(0,1fr)_minmax(0,1fr)] gap-[6px]">
        <BTPanel variant="embedded" className={PANEL_CLASSES}>
          <SectionHeader
            right={
              (state?.items || []).length > 0 ? (
                <span className={`${TEXT_CLASS} leading-none`}>
                  {(state?.items || []).length}
                </span>
              ) : null
            }
          >
            Inventory
          </SectionHeader>
          <BTContentWell
            surface="embedded"
            className="mb-[10px] h-[66px] border border-neutral-700/60 bg-black/20 px-[12px] py-[6px] text-[13px] leading-[20px] text-neutral-300"
          >
            <div className="flex h-[22px] justify-between border-b border-neutral-700/50">
              <span>Carried</span>
              <span>
                {carriedResources?.total ?? 0} / {carriedResourceTotalCap}
              </span>
            </div>
            <div className="mt-[5px] grid h-[26px] grid-cols-[72px_repeat(3,1fr)] items-center gap-[10px]">
              <span>In pack</span>
              {FRONTIER_RESOURCES.map((resource) => (
                <ResourceCountChip
                  key={`pack-${resource.key}`}
                  resource={resource}
                  count={carriedResources?.[resource.key] ?? 0}
                  label="In pack"
                />
              ))}
            </div>
          </BTContentWell>

          <BTContentWell
            surface="embedded"
            className="custom-scrollbar h-[382px] overflow-y-auto border border-neutral-700/60 bg-black/20 p-[8px]"
          >
            {(state?.items || []).map((item) => {
              const selected = selectedItemId === item.objectId;
              return (
                <BTListRowButton
                  key={item.objectId}
                  surface="embedded"
                  selected={selected}
                  className="mb-[4px] h-[58px] gap-[10px] border border-neutral-700/50 p-[8px]"
                  onClick={() => {
                    setSelectedItemId(item.objectId);
                    setSelectedOrderId("");
                  }}
                >
                  <div className="relative flex h-[40px] w-[40px] shrink-0 items-center justify-center bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]">
                    <div
                      className="h-[38px] w-[38px]"
                      style={itemIconStyle(item.model, 38)}
                    />
                  </div>
                  <span className="min-w-0 flex-1">
                    <span className="ysabeauBold block truncate text-[14px] leading-[18px] text-neutral-100">
                      {item.count > 1
                        ? `${item.name} x${item.count}`
                        : item.name}
                    </span>
                    <span className="block truncate text-[13px] leading-[16px] text-neutral-400">
                      L{item.level || 0} - Utility{" "}
                      <span className="text-[#b8d39b]">
                        {Number(item.utility || 0).toFixed(2)}
                      </span>
                    </span>
                  </span>
                </BTListRowButton>
              );
            })}
            {(state?.items || []).length === 0 && (
              <BTEmptyState className="flex h-full flex-col justify-center gap-[10px] text-[14px]">
                <span>No eligible weapons, armor, or instruments.</span>
              </BTEmptyState>
            )}
          </BTContentWell>
          <ActionButton
            disabled={busy}
            tooltip="Reload your inventory and the keep's forge orders."
            className="mt-[10px] h-[42px] w-[160px] uppercase tracking-[0.12em]"
            onClick={load}
          >
            Refresh
          </ActionButton>
        </BTPanel>

        <BTPanel variant="embedded" className={PANEL_CLASSES}>
          {!isAwaitingResources && (
            <div className="mb-[12px] border-b border-neutral-700/50 pb-[10px]">
              <SectionHeader
                className="mb-[10px]"
                right={
                  <span className={`${TEXT_CLASS} leading-none`}>
                    {canEditStats
                      ? `${usedUtility.toFixed(2)} / ${utilityBudget.toFixed(2)}`
                      : "LOCKED"}
                  </span>
                }
              >
                Stat Pattern
              </SectionHeader>
              <div className="h-[6px] w-full overflow-hidden border border-neutral-700/70 bg-black/40">
                <div
                  className={`h-full ${overBudget ? "bg-red-500" : "bg-[#7d8a5f]"}`}
                  style={{
                    width: `${Math.min(100, Math.max(0, utilityPercent))}%`,
                  }}
                />
              </div>
              <div
                className={`${TEXT_CLASS} mt-[8px] flex h-[20px] items-center justify-between`}
              >
                <span>
                  {canEditStats
                    ? `${visibleStats.length} / ${state?.maxLines || 10} lines`
                    : "Stats locked"}
                </span>
                <span
                  className={overBudget ? "text-red-400" : "text-[#b8d39b]"}
                >
                  {canEditStats
                    ? `${Math.abs(displayRemainingUtility).toFixed(2)} ${
                        overBudget ? "over" : "remain"
                      }`
                    : "Awaiting completion"}
                </span>
              </div>
            </div>
          )}

          {isAwaitingResources && selectedOrder ? (
            <BTContentWell
              surface="embedded"
              className="h-[404px] px-[14px] py-[12px]"
            >
              <div className="mb-[10px] h-[40px] border-b border-neutral-700/50 pb-[7px]">
                <div className="ysabeauBold truncate text-[14px] text-neutral-100">
                  Gathering resources for {selectedOrder.itemName}
                </div>
                <div className="truncate text-sm leading-[15px] text-neutral-400">
                  Add all three frontier resources to move the order to a
                  crafter.
                </div>
              </div>
              <div className="mb-[10px] grid h-[56px] grid-cols-3 gap-[7px]">
                {FRONTIER_RESOURCES.map((resource) => (
                  <ResourceRequirementChip
                    key={`selected-${resource.key}`}
                    resource={resource}
                    count={selectedOrder[`${resource.key}ResourcesStored`]}
                    required={selectedOrder[`${resource.key}ResourcesRequired`]}
                  />
                ))}
              </div>
              <div className="grid h-[190px] grid-rows-6 gap-[5px]">
                {[
                  "Gather Highland Lumber from Albion frontier lumber nodes.",
                  "Gather Runic Ore from Midgard frontier rockpiles.",
                  "Gather Verdant Fiber from Hibernia frontier plant nodes.",
                  "Return to this keep once the resource counts are ready.",
                  "Use Add Resources on the forge order to turn them in.",
                  "Once all resources are added, a crafter can start the work.",
                ].map((step, index) => (
                  <BTListRow
                    key={step}
                    surface="embedded"
                    className="grid h-auto grid-cols-[30px_1fr] items-center gap-[9px] px-[8px] py-[4px]"
                  >
                    <span className="flex h-[24px] w-[24px] items-center justify-center border border-neutral-700/70 bg-black/50 text-[13px] text-btgold">
                      {index + 1}
                    </span>
                    <span className="text-left text-[14px] leading-[16px] text-neutral-300">
                      {step}
                    </span>
                  </BTListRow>
                ))}
              </div>
              <div className="mt-[8px] text-center text-sm leading-[16px] text-neutral-400">
                Stats stay hidden until the reforge is complete.
              </div>
            </BTContentWell>
          ) : (
            <>
              <div className="mb-[1px] grid grid-cols-[36px_1fr_72px_38px_38px_60px] gap-[6px] pr-[8px] text-center text-[13px] uppercase tracking-[0.06em] text-neutral-400">
                <div className="pl-[26px] text-left">#</div>
                <div className="pl-[18px] text-left">Stat</div>
                <div>Value</div>
                <div>Util</div>
                <div />
                <div>Lock</div>
              </div>

              <div className="custom-scrollbar h-[274px] overflow-y-scroll">
                {visibleStats.map((line, index) => (
                  <BTListRow
                    key={`${line.property}-${index}`}
                    surface="embedded"
                    className="mb-[6px] grid h-[40px] grid-cols-[36px_1fr_52px_58px_38px_38px] gap-[6px] border-0 bg-transparent p-0"
                  >
                    <div className="flex h-[38px] items-center justify-center border border-neutral-700/70 bg-black/40 text-[15px] text-neutral-300">
                      {index + 1}
                    </div>
                    <select
                      className={`${FIELD_BASE} h-[38px] min-w-0 px-[10px] text-[15px]!`}
                      value={line.property}
                      disabled={!canEditStats || !!line.locked}
                      onChange={(event) =>
                        updateLine(index, {
                          property: Number(event.target.value),
                        })
                      }
                    >
                      {withCurrentProperty(propertyOptions, line.property).map(
                        (property) => (
                          <option key={property.name} value={property.name}>
                            {property.value}
                          </option>
                        ),
                      )}
                    </select>
                    <BTTextField
                      surface="embedded"
                      className={`${FIELD_BASE} h-[38px] w-full px-[6px] text-center text-[15px]!`}
                      inputMode="numeric"
                      max={getLineCap(line.property, selectedItemLevel)}
                      min={0}
                      step={1}
                      type="number"
                      value={line.value}
                      disabled={!canEditStats || !!line.locked}
                      onChange={(event) =>
                        updateLine(index, { value: Number(event.target.value) })
                      }
                    />
                    <div className="flex h-[38px] items-center justify-center border border-neutral-700/70 bg-black/40">
                      <span className="ysabeauBold text-[15px] text-neutral-200">
                        {statUtility(line).toFixed(2)}
                      </span>
                    </div>
                    <button
                      type="button"
                      className="flex h-[38px] w-full items-center justify-center border border-neutral-700/70 bg-black/40 transition-colors hover:border-red-500/60 disabled:cursor-not-allowed disabled:opacity-40"
                      disabled={!canEditStats || !!line.locked}
                      onClick={() => removeLine(index)}
                      title="Remove stat"
                    >
                      <img
                        src="/client/ui/destroy.webp"
                        alt="Remove stat"
                        draggable={false}
                        className="h-[22px] w-[22px] shrink-0 object-contain"
                      />
                    </button>
                    <label className="flex h-[38px] items-center justify-center border border-neutral-700/70 bg-black/40">
                      <input
                        className="h-[18px] w-[18px] accent-neutral-500"
                        type="checkbox"
                        checked={!!line.locked}
                        disabled={!canEditStats}
                        title="Lock stat"
                        aria-label="Lock stat"
                        onChange={(event) =>
                          updateLine(index, { locked: event.target.checked })
                        }
                      />
                    </label>
                  </BTListRow>
                ))}
                {visibleStats.length === 0 && (
                  <BTEmptyState className="h-full text-[13px]">
                    {selectedOrder
                      ? selectedOrder.canEditStats
                        ? "Add stat lines for this reforge."
                        : "Stats are locked while the reforge is cooking."
                      : selectedItem
                        ? "Add stat lines to preview this item before placing it."
                        : "Select an item or order."}
                  </BTEmptyState>
                )}
              </div>
            </>
          )}

          {!isAwaitingResources && (
            <BTDataCard className="mt-[10px] h-[92px] border border-neutral-700/60">
              <BTDataCardHeader className="h-[34px] items-center border-neutral-700/55 bg-black/30 px-[14px] py-0">
                <span className={`${TEXT_CLASS} min-w-0 truncate text-[14px]`}>
                  {selectedOrder?.itemName ||
                    selectedItem?.name ||
                    "No selection"}
                </span>
                <span
                  className={`shrink-0 text-[14px] ${
                    overBudget ? "text-red-400" : "text-[#b8d39b]"
                  }`}
                >
                  {canEditStats
                    ? `${Math.abs(displayRemainingUtility).toFixed(2)} ${
                        overBudget ? "over" : "remain"
                      }`
                    : "Locked"}
                </span>
              </BTDataCardHeader>
              <div className="px-[14px] py-[6px]">
                <div className="ysabeauBold truncate text-[14px] leading-[18px] text-neutral-100">
                  {selectedItem
                    ? "Preview stats before placing the item"
                    : selectedOrder?.canEditStats
                      ? "Choose final stats before claiming"
                      : "Final stats unlock after the reforge completes"}
                </div>
                <div className="line-clamp-2 text-sm leading-[17px] text-neutral-400">
                  {selectedOrder
                    ? selectedOrder.canEditStats
                      ? selectedOrder.canClaim
                        ? "Choose final stats now, then claim the finished item."
                        : "Adjust the draft stats before a crafter starts the cook time."
                      : `${selectedOrder.requiredCraftSkillName} order at ${selectedOrder.keepName}.`
                    : selectedItem
                      ? "Check the preview, then place the item in the forge with this draft."
                      : "Select an item or order."}
                </div>
              </div>
            </BTDataCard>
          )}

          {isAwaitingResources ? null : (
            <div className="mt-[10px] grid h-[42px] grid-cols-4 gap-[10px]">
              <ActionButton
                fill
                tooltip="Validate the stat pattern before placing or saving."
                className="h-[42px] uppercase tracking-[0.08em]"
                disabled={busy || !canCheckStats}
                onClick={preview}
              >
                Check
              </ActionButton>
              <ActionButton
                fill
                tooltip="Add another stat line to the pattern."
                className="h-[42px] uppercase tracking-[0.08em]"
                disabled={busy || !canEditStats}
                onClick={addLine}
              >
                Add
              </ActionButton>
              <ActionButton
                fill
                tooltip="Place the selected item into the forge with this stat pattern."
                className="h-[42px] uppercase tracking-[0.08em]"
                disabled={busy || !selectedItem}
                onClick={createOrder}
              >
                Place
              </ActionButton>
              <ActionButton
                fill
                tooltip="Save the final stat pattern to this forge order."
                className="h-[42px] uppercase tracking-[0.08em]"
                disabled={busy || !selectedOrder?.canEditStats}
                onClick={updateOrder}
              >
                Save
              </ActionButton>
            </div>
          )}
        </BTPanel>

        <BTPanel variant="embedded" className={FORGE_PANEL_CLASSES}>
          <SectionHeader
            right={
              <BTChip
                surface="flat"
                tone="highlight"
                className="ysabeauBold h-[30px] border border-neutral-700/70 px-[12px] text-[13px] text-btgold"
              >
                {crafterBountyReward} BP craft
              </BTChip>
            }
          >
            Items in Forge
          </SectionHeader>
          <BTContentWell
            surface="embedded"
            className="custom-scrollbar h-[302px] overflow-y-auto border border-neutral-700/60 bg-black/20 p-[8px]"
          >
            {(state?.orders || []).map((order) => {
              const orderResourcePercent = Math.min(
                100,
                ((order.albionResourcesStored +
                  order.midgardResourcesStored +
                  order.hiberniaResourcesStored) /
                  Math.max(
                    1,
                    order.albionResourcesRequired +
                      order.midgardResourcesRequired +
                      order.hiberniaResourcesRequired,
                  )) *
                  100,
              );

              return (
                <BTListRowButton
                  key={order.orderId}
                  surface="embedded"
                  selected={selectedOrderId === order.orderId}
                  className="mb-[8px] grid h-[86px] grid-cols-[38px_1fr] gap-[10px] border border-neutral-700/50 p-[8px]"
                  onClick={() => {
                    setSelectedOrderId(order.orderId);
                    setSelectedItemId("");
                  }}
                >
                  <div className="relative flex h-[38px] w-[38px] shrink-0 items-center justify-center bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]">
                    <div
                      className="h-[36px] w-[36px]"
                      style={
                        useMock
                          ? undefined
                          : {
                              background: getItemImageUrl2(
                                order.itemModel,
                                36 / 32,
                              ),
                            }
                      }
                    />
                  </div>
                  <span className="min-w-0">
                    <span
                      className="ysabeauBold line-clamp-1 block h-[20px] overflow-hidden text-[14px] leading-[19px] text-neutral-100"
                      title={order.itemName}
                    >
                      {order.itemName}
                    </span>
                    <span className="mt-[1px] flex h-[16px] min-w-0 items-center justify-between gap-[8px]">
                      <span
                        className={`min-w-0 truncate text-sm leading-[16px] ${BODY_TEXT}`}
                      >
                        {order.ownerName} - {formatStatusName(order.statusName)}
                        {order.secondsRemaining > 0
                          ? ` - ${secondsToLabel(order.secondsRemaining)}`
                          : ""}
                      </span>
                      {order.crafterName && (
                        <span className="shrink-0 text-sm leading-[16px] text-neutral-400">
                          {order.crafterName}
                        </span>
                      )}
                    </span>
                    <span className="mt-[6px] flex h-[26px] items-center gap-[6px]">
                      {FRONTIER_RESOURCES.map((resource) => (
                        <ResourceRequirementChip
                          key={`${order.orderId}-${resource.key}`}
                          resource={resource}
                          count={order[`${resource.key}ResourcesStored`]}
                          required={order[`${resource.key}ResourcesRequired`]}
                        />
                      ))}
                      <div className="ml-auto h-[10px] w-[70px] overflow-hidden border border-neutral-700/70 bg-black/50">
                        <div
                          className="h-full bg-[#7d8a5f]"
                          style={{ width: `${orderResourcePercent}%` }}
                        />
                      </div>
                    </span>
                  </span>
                </BTListRowButton>
              );
            })}
            {(state?.orders || []).length === 0 && (
              <BTEmptyState className="h-full text-[13px]">
                No public orders at this keep.
              </BTEmptyState>
            )}
          </BTContentWell>

          <BTContentWell
            surface="embedded"
            className="mt-[10px] h-[68px] border border-neutral-700/70 bg-black/25 px-[16px] py-[9px]"
          >
            <div
              className={`${TEXT_CLASS} truncate uppercase tracking-[0.08em]`}
            >
              {formatStatusName(selectedOrder?.statusName) ||
                "NO ORDER SELECTED"}
            </div>
            {(message || selectedOrder) && (
              <div
                className={`mt-[5px] truncate text-sm ${
                  message ? "text-neutral-200" : "text-neutral-400"
                }`}
              >
                {message ||
                  (selectedOrder
                    ? selectedOrder.crafterSignature ||
                      `${selectedOrder.requiredCraftSkillName} keep reforge`
                    : "")}
              </div>
            )}
          </BTContentWell>

          {selectedOrder?.canStart &&
            (state?.pveDropItems?.length || 0) > 0 && (
              <select
                className={`${FIELD_CLASSES} mt-[10px] h-[38px] w-full px-[10px] text-[14px]`}
                value={selectedPveDropId}
                onChange={(event) => setSelectedPveDropId(event.target.value)}
              >
                <option value="">No PvE drop</option>
                {(state?.pveDropItems || []).map((item) => (
                  <option key={item.objectId} value={item.objectId}>
                    {item.name}
                  </option>
                ))}
              </select>
            )}

          {selectedOrder?.pveBonuses && selectedOrder.pveBonuses.length > 0 && (
            <BTContentWell
              surface="embedded"
              className="mt-[10px] h-[42px] border border-neutral-700/60 px-[10px] py-[5px] text-[13px] text-neutral-400"
            >
              {selectedOrder.pveBonuses.slice(0, 2).map((bonus) => (
                <div key={bonus.targetKey} className="truncate">
                  {bonus.targetTokens?.[0] || bonus.targetKey}: +
                  {bonus.damagePercent}% PvE, power {bonus.power}
                </div>
              ))}
            </BTContentWell>
          )}

          <div className="mx-auto mt-[10px] flex max-w-[360px] flex-wrap justify-center gap-[8px]">
            <ActionButton
              className="h-[44px] w-[170px] uppercase tracking-[0.06em]"
              disabled={busy || !selectedOrder?.canDeposit}
              tooltip={addResourcesDisabledReason}
              onClick={() =>
                selectedOrder &&
                orderAction(
                  selectedOrder,
                  depositKeepReforgeMaterials,
                  "Keep reforge resources added.",
                )
              }
            >
              Add Resources
            </ActionButton>
            <ActionButton
              className="h-[44px] w-[170px] uppercase tracking-[0.06em]"
              disabled={busy || !selectedOrder?.canStart}
              tooltip="Start crafting the reforge once all resources are in."
              onClick={() => selectedOrder && startSelectedOrder(selectedOrder)}
            >
              Start
            </ActionButton>
            <ActionButton
              className="h-[44px] w-[170px] uppercase tracking-[0.06em]"
              disabled={busy || !selectedOrder?.canClaim}
              tooltip="Claim the finished reforged item from the forge."
              onClick={() =>
                selectedOrder &&
                runAction(
                  () => claimKeepReforge(selectedOrder.orderId, stats),
                  "The reforged item has been claimed.",
                )
              }
            >
              Claim
            </ActionButton>
            <ActionButton
              className="h-[44px] w-[170px] uppercase tracking-[0.06em]"
              disabled={busy || !selectedOrder?.canCancel}
              tooltip="Cancel this forge order and return the item to its owner."
              onClick={() =>
                selectedOrder &&
                orderAction(
                  selectedOrder,
                  cancelKeepReforge,
                  "The order has been cancelled.",
                )
              }
            >
              Cancel
            </ActionButton>
            {selectedOrder?.canBuyPriorityContract && (
              <ActionButton
                className="h-[44px] w-[165px] uppercase tracking-[0.06em]"
                disabled={busy}
                tooltip="Buy a priority contract to move this order ahead in the crafting queue."
                onClick={() =>
                  selectedOrder &&
                  orderAction(
                    selectedOrder,
                    buyKeepReforgePriorityContract,
                    "Priority contract purchased.",
                  )
                }
              >
                Priority
              </ActionButton>
            )}
          </div>
        </BTPanel>
      </div>
    </div>
  );

  if (useMock) {
    return (
      <div
        className="nine-slice-frame"
        style={
          {
            width: FRAME_SIZE.Width,
            height: FRAME_SIZE.Height,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        {content}
      </div>
    );
  }

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={FRAME_SIZE.Width}
      height={FRAME_SIZE.Height}
      type={WindowType.KeepReforge}
      containerClassName=""
      showCornerIcons
    >
      <div className="ysabeau w-full">
        <div
          className="nine-slice-frame"
          style={
            {
              width: FRAME_SIZE.Width,
              height: FRAME_SIZE.Height,
              "--nine-slice-border": `${FRAME_BORDER}px`,
            } as CSSProperties
          }
        >
          {content}
        </div>
      </div>
    </BTUIWindow>
  );
}
