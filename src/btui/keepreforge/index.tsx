import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import Tooltip from "rc-tooltip";
import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType, eProperty, getItemImageUrl2 } from "../../util";
import propertyData from "../../data/property_data.json";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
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
  BTProgressBar,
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

const SIZE = {
  Width: 1536,
  Height: 960,
};

const FRAME_SIZE = {
  Width: SIZE.Width + 64,
  Height: SIZE.Height + 64,
};

const PANEL_CLASSES = "keep-reforge-panel h-full p-[16px]";
const FORGE_PANEL_CLASSES = "keep-reforge-panel h-full p-[16px]";
const FIELD_CLASSES =
  "keep-reforge-field lfg-field min-w-0 rounded-none border-[#4f5356]/80 bg-black/35 px-[8px] text-[17px] text-[#e0ded8] shadow-none";
const BODY_TEXT = "text-[#d8d6cf]";
const TEXT_CLASS = "ysabeauBold text-base text-btgold transition-[filter]";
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

const PROPERTY_OPTIONS = (
  propertyData as Array<{ name: number; value: string }>
)
  .filter(({ name }) => {
    if (isUnsupportedKeepReforgeProperty(name)) return false;

    return (
      isStatProperty(name) ||
      name === eProperty.MaxMana ||
      name === eProperty.MaxHealth ||
      (name >= eProperty.Resist_First && name <= eProperty.Resist_Last) ||
      (name >= eProperty.Skill_First && name <= eProperty.Skill_Last) ||
      isCategoryAllSkillsProperty(name)
    );
  })
  .sort((a, b) => a.value.localeCompare(b.value));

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
      requiredMaterialId: "arcanium_thread",
      requiredMaterialName: "arcanium thread",
      materialsRequired: 12,
      materialsDeposited: 0,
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
      requiredMaterialId: "arcanium_thread",
      requiredMaterialName: "arcanium thread",
      materialsRequired: 12,
      materialsDeposited: 0,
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
      requiredMaterialId: "arcanium_metal_bars",
      requiredMaterialName: "arcanium metal bars",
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

function mockOrderIconClass(order: KeepReforgeOrder) {
  const itemName = order.itemName.toLowerCase();
  if (itemName.includes("sleeve")) return "keep-reforge-mock-icon-sleeves";
  if (itemName.includes("pant")) return "keep-reforge-mock-icon-pants";
  if (itemName.includes("staff")) return "keep-reforge-mock-icon-staff";
  return "";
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
        <div className="w-[292px] border border-[#604225]/80 bg-black/95 px-[10px] py-[8px] text-[13px] leading-[17px] text-[#d8d1c3] shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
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
            <div className="mt-[4px] text-[#9fca75]">
              Selected order remaining: {remainingLabel}.
            </div>
          )}
        </div>
      }
    >
      <BTContentWell
        surface="embedded"
        className="h-[64px] w-[134px] border-[#60462b]/80 bg-black/25 px-[10px] py-[8px] text-center"
      >
        <div
          className={`${TEXT_CLASS} truncate uppercase leading-[17px] tracking-[0.09em]`}
        >
          {remainingLabel ? "Remaining" : "Cook Time"}
        </div>
        <div className="truncate text-[30px] leading-[32px] text-[#e6c47c]">
          {remainingLabel || currentCookLabel}
        </div>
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
        <div className="border border-[#604225]/80 bg-black/95 px-[9px] py-[6px] text-[13px] leading-[16px] text-[#d8d1c3] shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            {label}: {count}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[30px] min-w-0 gap-[7px] border-[#60462b]/80 px-[7px]"
        aria-label={`${label} ${resource.name}: ${count}`}
        title={`${resource.name} - ${resource.source}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 24 / 32)}
          size={24}
          surface="flat"
          className="shrink-0"
        />
        <span className={`${TEXT_CLASS} w-[24px] text-right leading-[20px]`}>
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
        <div className="border border-[#604225]/80 bg-black/95 px-[9px] py-[6px] text-[13px] leading-[16px] text-[#d8d1c3] shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            Start resources: {count} / {required}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[30px] min-w-0 gap-[7px] border-[#60462b]/80 px-[7px]"
        aria-label={`${resource.name} start resources: ${count} of ${required}`}
        title={`${resource.name} - ${count}/${required}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 24 / 32)}
          size={24}
          surface="flat"
          className="shrink-0"
        />
        <span className={`${TEXT_CLASS} w-[44px] text-right leading-[20px]`}>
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
      className={`keep-reforge-panel-title mb-[14px] flex h-[56px] items-center justify-between px-[14px] ${className}`}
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
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick: () => void;
  className?: string;
  tooltip?: string;
}) {
  const button = (
    <BTButton
      variant="action"
      className={`keep-reforge-action h-[34px] gap-[7px] ${TEXT_CLASS} ${className}`}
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
        <div className="border border-[#604225]/80 bg-black/95 px-[9px] py-[6px] text-[13px] leading-[16px] text-[#d8d1c3] shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
          {tooltip}
        </div>
      }
    >
      <span className="block">{button}</span>
    </Tooltip>
  );
}

export default function KeepReforgeWindow() {
  const { authStatus } = usePlayerInfo();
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
    <div className="keep-reforge-shell relative h-full w-full overflow-hidden p-[18px] text-[#d8d1c3]">
      <span className="keep-reforge-close-gem" aria-hidden="true" />
      <div className="keep-reforge-masthead relative mb-[10px] flex h-[92px] items-center justify-between overflow-hidden px-[22px] pr-[34px]">
        <div className="pointer-events-none absolute inset-x-[22px] bottom-[10px] h-px bg-[#46301b]/70" />
        <div className="flex min-w-0 items-center">
          <div
            className={`${TEXT_CLASS} whitespace-nowrap text-[50px] leading-none tracking-[0.14em] drop-shadow-[0_4px_2px_rgba(0,0,0,0.92)]`}
          >
            KEEP REFORGE
          </div>
        </div>
        <div className="flex min-w-0 items-center justify-end gap-[30px]">
          <div className="min-w-0 text-right">
            <div
              className={`${TEXT_CLASS} truncate uppercase tracking-[0.08em]`}
            >
              {state?.keep?.name || "No Friendly Keep"}
            </div>
            {intel && (
              <div className="truncate text-[14px] leading-[18px] text-[#9d9485]">
                {intelLabel}
                {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
              </div>
            )}
          </div>
          <CookTimeBadge state={state} selectedOrder={selectedOrder} />
        </div>
      </div>

      <div className="relative grid h-[740px] grid-cols-[390px_545px_545px] gap-[12px]">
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
            className={`${TEXT_CLASS} mb-[14px] h-[72px] border-[#382a1c]/80 bg-black/20 px-[12px] py-[8px] leading-[24px]`}
          >
            <div className="flex h-[28px] justify-between border-b border-[#3c2a18]/80">
              <span>Carried</span>
              <span>
                {carriedResources?.total ?? 0} / {carriedResourceTotalCap}
              </span>
            </div>
            <div className="mt-[7px] grid h-[25px] grid-cols-[72px_repeat(3,1fr)] items-center gap-[10px]">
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
            className="keep-reforge-inventory-well h-[484px] overflow-y-auto border-[#382a1c]/80 bg-black/20 p-[10px]"
          >
            {(state?.items || []).map((item) => {
              const selected = selectedItemId === item.objectId;
              return (
                <BTListRowButton
                  key={item.objectId}
                  surface="embedded"
                  selected={selected}
                  className={`keep-reforge-card mb-[10px] h-[102px] gap-[14px] p-[10px] ${selected ? "is-selected" : ""}`}
                  onClick={() => {
                    setSelectedItemId(item.objectId);
                    setSelectedOrderId("");
                  }}
                >
                  <BTItemSlot
                    background={itemIconStyle(item.model, 82)?.background}
                    size={82}
                    surface="flat"
                    className="shrink-0"
                  />
                  <span className="min-w-0 flex-1">
                    <span
                      className={`${TEXT_CLASS} block truncate leading-[23px]`}
                    >
                      {item.count > 1
                        ? `${item.name} x${item.count}`
                        : item.name}
                    </span>
                    <span className="block truncate text-[16px] leading-[20px] text-[#a9a090]">
                      L{item.level || 0} - Utility{" "}
                      <span className="text-[#9fca75]">
                        {Number(item.utility || 0).toFixed(2)}
                      </span>
                    </span>
                  </span>
                </BTListRowButton>
              );
            })}
            {(state?.items || []).length === 0 && (
              <BTEmptyState className="keep-reforge-empty flex h-full flex-col justify-center gap-[14px] pb-[54px] text-[18px]">
                <span className="keep-reforge-empty-mark" aria-hidden="true" />
                <span>No eligible backpack items.</span>
              </BTEmptyState>
            )}
          </BTContentWell>
          <ActionButton
            disabled={busy}
            className="keep-reforge-command-refresh mt-[14px] h-[48px] w-full uppercase tracking-[0.12em]"
            onClick={load}
          >
            Refresh
          </ActionButton>
        </BTPanel>

        <BTPanel variant="embedded" className={PANEL_CLASSES}>
          {!isAwaitingResources && (
            <div className="mb-[16px] border-b border-[#3f2d1d]/70 pb-[12px]">
              <SectionHeader
                className="mb-[14px]"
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
              <BTProgressBar
                percent={utilityPercent}
                surface="embedded"
                className="keep-reforge-utility-meter h-[8px]"
                fillClassName={
                  overBudget
                    ? "keep-reforge-utility-fill-over"
                    : "keep-reforge-utility-fill"
                }
              />
              <div
                className={`${TEXT_CLASS} mt-[10px] flex h-[24px] items-center justify-between`}
              >
                <span>
                  {canEditStats
                    ? `${visibleStats.length} / ${state?.maxLines || 10} lines`
                    : "Stats locked"}
                </span>
                <span
                  className={overBudget ? "text-[#e27865]" : "text-[#9fca75]"}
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
              className="h-[348px] px-[14px] py-[12px]"
            >
              <div className="mb-[10px] h-[44px] border-b border-[#2d2116]/80 pb-[7px]">
                <div className={`${TEXT_CLASS} truncate`}>
                  Gathering resources for {selectedOrder.itemName}
                </div>
                <div className="truncate text-[12px] leading-[15px] text-[#b9ad9d]">
                  Add all three frontier resources to move the order to a
                  crafter.
                </div>
              </div>
              <div className="mb-[10px] grid h-[64px] grid-cols-3 gap-[7px]">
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
                  "Gather any missing Highland Lumber from Albion frontier lumber nodes.",
                  "Gather any missing Runic Ore from Midgard frontier rockpiles.",
                  "Gather any missing Verdant Fiber from Hibernia frontier plant nodes.",
                  "Return to this keep once the resource counts are ready.",
                  "Use Add Resources on the selected forge order to turn them in.",
                  "Once all resources are added, a crafter can start the work.",
                ].map((step, index) => (
                  <BTListRow
                    key={step}
                    surface="embedded"
                    className="grid h-auto grid-cols-[30px_1fr] items-center gap-[9px] px-[8px] py-[4px]"
                  >
                    <span className="flex h-[24px] w-[24px] items-center justify-center border border-[#6b4a2a]/70 bg-[#120c06] text-[13px] text-[#e6c47c]">
                      {index + 1}
                    </span>
                    <span className="text-left text-[13px] leading-[16px] text-[#d8d1c3]">
                      {step}
                    </span>
                  </BTListRow>
                ))}
              </div>
              <div className="mt-[8px] text-center text-[13px] leading-[16px] text-[#b9ad9d]">
                Stats stay hidden until the reforge is complete.
              </div>
            </BTContentWell>
          ) : (
            <>
              <div
                className={`${TEXT_CLASS} mb-[10px] grid grid-cols-[48px_1fr_82px_72px_50px_56px] gap-[8px] px-[8px] text-center`}
              >
                <div>#</div>
                <div>Stat</div>
                <div>Value</div>
                <div>Util</div>
                <div />
                <div>Lock</div>
              </div>

              <div className="keep-reforge-scroll h-[304px] overflow-y-auto pr-[6px]">
                {visibleStats.map((line, index) => (
                  <BTListRow
                    key={`${line.property}-${index}`}
                    surface="embedded"
                    className="mb-[8px] grid h-[48px] grid-cols-[48px_1fr_82px_72px_50px_56px] gap-[8px] border-0 bg-transparent p-0"
                  >
                    <div className="keep-reforge-index flex h-[46px] items-center justify-center text-[19px] text-[#efe4cf]">
                      {index + 1}
                    </div>
                    <select
                      className={`${FIELD_CLASSES} h-[46px] min-w-0 px-[13px]`}
                      value={line.property}
                      disabled={!canEditStats || !!line.locked}
                      onChange={(event) =>
                        updateLine(index, {
                          property: Number(event.target.value),
                        })
                      }
                    >
                      {PROPERTY_OPTIONS.map((property) => (
                        <option key={property.name} value={property.name}>
                          {property.value}
                        </option>
                      ))}
                    </select>
                    <BTTextField
                      surface="embedded"
                      className={`${FIELD_CLASSES} h-[46px] w-full px-[8px] text-center`}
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
                    <div className="keep-reforge-util-cell flex h-[46px] items-center justify-center border border-[#60462b]/80 bg-black/45">
                      <span className="ysabeauBold text-base">
                        {statUtility(line).toFixed(2)}
                      </span>
                    </div>
                    <BTButton
                      variant="danger"
                      className={`${TEXT_CLASS} keep-reforge-action keep-reforge-remove-cell h-[46px] w-[50px] min-w-0 px-0`}
                      disabled={!canEditStats || !!line.locked}
                      onClick={() => removeLine(index)}
                      title="Remove stat"
                    >
                      x
                    </BTButton>
                    <label className="flex h-[46px] items-center justify-center border border-[#60462b]/80 bg-black/45">
                      <input
                        className="keep-reforge-lock h-[22px] w-[22px]"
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
            <BTDataCard className="keep-reforge-card mt-[12px] h-[112px]">
              <BTDataCardHeader className="h-[39px] items-center border-[#3f2d1c]/80 bg-black/30 px-[16px] py-0">
                <span className={`${TEXT_CLASS} min-w-0 truncate`}>
                  {selectedOrder?.itemName ||
                    selectedItem?.name ||
                    "No selection"}
                </span>
                <span
                  className={`shrink-0 text-[18px] ${
                    overBudget ? "text-[#e27865]" : "text-[#9fca75]"
                  }`}
                >
                  {canEditStats
                    ? `${Math.abs(displayRemainingUtility).toFixed(2)} ${
                        overBudget ? "over" : "remain"
                      }`
                    : "Locked"}
                </span>
              </BTDataCardHeader>
              <div className="px-[16px] py-[7px]">
                <div className={`${TEXT_CLASS} truncate leading-[20px]`}>
                  {selectedItem
                    ? "Preview stats before placing the item"
                    : selectedOrder?.canEditStats
                      ? "Choose final stats before claiming"
                      : "Final stats unlock after the reforge completes"}
                </div>
                <div className="line-clamp-2 text-[16px] leading-[19px] text-[#b9ad9d]">
                  {selectedOrder
                    ? selectedOrder.canEditStats
                      ? selectedOrder.canClaim
                        ? "Choose final stats now, then claim the finished item."
                        : "Adjust the draft stats before a crafter starts the cook time."
                      : `${selectedOrder.requiredCraftSkillName}, keep reforge ${selectedOrder.requiredMaterialName}.`
                    : selectedItem
                      ? "Check the preview, then place the item in the forge with this draft."
                      : "Select an item or order."}
                </div>
              </div>
            </BTDataCard>
          )}

          {isAwaitingResources ? null : (
            <div className="mt-[14px] grid h-[46px] grid-cols-4 gap-[12px]">
              <ActionButton
                className="keep-reforge-command-check h-[46px] uppercase tracking-[0.08em]"
                disabled={busy || !canCheckStats}
                onClick={preview}
              >
                Check
              </ActionButton>
              <ActionButton
                className="keep-reforge-command-add h-[46px] uppercase tracking-[0.08em]"
                disabled={busy || !canEditStats}
                onClick={addLine}
              >
                Add
              </ActionButton>
              <ActionButton
                className="h-[46px] uppercase tracking-[0.08em]"
                disabled={busy || !selectedItem}
                onClick={createOrder}
              >
                Place
              </ActionButton>
              <ActionButton
                className="keep-reforge-command-save h-[46px] uppercase tracking-[0.08em]"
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
                className={`${TEXT_CLASS} h-[36px] border-[#674827]/80 px-[14px]`}
              >
                {crafterBountyReward} BP craft
              </BTChip>
            }
          >
            Items in Forge
          </SectionHeader>
          <BTContentWell
            surface="embedded"
            className="keep-reforge-scroll h-[382px] overflow-y-auto border-[#382a1c]/80 bg-black/20 p-[10px]"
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
                  className={`keep-reforge-card mb-[10px] grid h-[112px] grid-cols-[68px_1fr] gap-[12px] p-[9px] ${
                    selectedOrderId === order.orderId ? "is-selected" : ""
                  }`}
                  onClick={() => {
                    setSelectedOrderId(order.orderId);
                    setSelectedItemId("");
                  }}
                >
                  <BTItemSlot
                    background={
                      useMock ? "" : getItemImageUrl2(order.itemModel, 68 / 32)
                    }
                    size={68}
                    surface="flat"
                    className={`shrink-0 ${
                      useMock
                        ? `keep-reforge-mock-icon ${mockOrderIconClass(order)}`
                        : ""
                    }`}
                  />
                  <span className="min-w-0">
                    <span
                      className={`${TEXT_CLASS} line-clamp-1 block h-[25px] overflow-hidden leading-[24px]`}
                      title={order.itemName}
                    >
                      {order.itemName}
                    </span>
                    <span className="mt-[1px] flex h-[16px] min-w-0 items-center justify-between gap-[8px]">
                      <span
                        className={`min-w-0 truncate text-[16px] leading-[20px] ${BODY_TEXT}`}
                      >
                        {order.ownerName} - {formatStatusName(order.statusName)}
                        {order.secondsRemaining > 0
                          ? ` - ${secondsToLabel(order.secondsRemaining)}`
                          : ""}
                      </span>
                      {order.crafterName && (
                        <span className="shrink-0 text-[15px] leading-[18px] text-[#9e9487]">
                          {order.crafterName}
                        </span>
                      )}
                    </span>
                    <span className="mt-[12px] flex h-[28px] items-center gap-[9px]">
                      {FRONTIER_RESOURCES.map((resource) => (
                        <ResourceRequirementChip
                          key={`${order.orderId}-${resource.key}`}
                          resource={resource}
                          count={order[`${resource.key}ResourcesStored`]}
                          required={order[`${resource.key}ResourcesRequired`]}
                        />
                      ))}
                      <BTProgressBar
                        percent={orderResourcePercent}
                        surface="embedded"
                        className="ml-auto h-[12px] w-[86px] border-[#362818]/90 bg-black/50"
                        fillClassName="bg-[#718b52]"
                      />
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
            className="mt-[12px] h-[84px] border-[#60462b]/80 bg-black/25 px-[18px] py-[11px]"
          >
            <div
              className={`${TEXT_CLASS} truncate uppercase tracking-[0.08em]`}
            >
              {formatStatusName(selectedOrder?.statusName) ||
                "NO ORDER SELECTED"}
            </div>
            {selectedOrder && (
              <div className="mt-[6px] truncate text-[17px] text-[#9e9487]">
                {selectedOrder.crafterSignature ||
                  `local ${selectedOrder.requiredMaterialName}`}
              </div>
            )}
          </BTContentWell>

          {selectedOrder?.canStart &&
            (state?.pveDropItems?.length || 0) > 0 && (
              <select
                className={`${FIELD_CLASSES} mt-[12px] h-[42px] w-full px-[10px] text-[16px]`}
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
              className="mt-[12px] h-[48px] px-[10px] py-[5px] text-[16px] text-[#b9ad9d]"
            >
              {selectedOrder.pveBonuses.slice(0, 2).map((bonus) => (
                <div key={bonus.targetKey} className="truncate">
                  {bonus.targetTokens?.[0] || bonus.targetKey}: +
                  {bonus.damagePercent}% PvE, power {bonus.power}
                </div>
              ))}
            </BTContentWell>
          )}

          <div className="mt-[14px] grid h-[96px] grid-cols-3 gap-[10px]">
            <ActionButton
              className="keep-reforge-action-add h-[96px] flex-col px-[8px] uppercase tracking-[0.07em]"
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
              className="keep-reforge-action-start h-[96px] flex-col px-[8px] uppercase tracking-[0.07em]"
              disabled={busy || !selectedOrder?.canStart}
              onClick={() => selectedOrder && startSelectedOrder(selectedOrder)}
            >
              Start
            </ActionButton>
            <ActionButton
              className="keep-reforge-action-claim h-[96px] flex-col px-[8px] uppercase tracking-[0.07em]"
              disabled={busy || !selectedOrder?.canClaim}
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
          </div>
          <div className="mt-[12px] grid h-[46px] grid-cols-2 gap-[12px]">
            <ActionButton
              className="keep-reforge-command-cancel h-[46px] uppercase tracking-[0.08em]"
              disabled={busy || !selectedOrder?.canCancel}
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
            {selectedOrder?.canBuyPriorityContract ? (
              <ActionButton
                className="keep-reforge-command-priority h-[46px] uppercase tracking-[0.08em]"
                disabled={busy}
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
            ) : (
              <div />
            )}
          </div>
        </BTPanel>
      </div>

      <div className="keep-reforge-footer relative mt-[18px] flex h-[46px] items-center justify-center gap-[18px] text-[22px] text-[#e6c47c]">
        <span className="keep-reforge-footer-line" />
        <span className="keep-reforge-footer-crest" aria-hidden="true" />
        <span className={`${TEXT_CLASS} min-w-0 truncate tracking-[0.08em]`}>
          {message ||
            (!canEditStats
              ? "Place an item, add resources, wait for completion, then choose stats."
              : overBudget
                ? "The selected pattern exceeds the item utility."
                : `- ${displayRemainingUtility.toFixed(2)} utility remains -`)}
        </span>
        <span className="keep-reforge-footer-line" />
      </div>
    </div>
  );

  if (useMock) {
    return (
      <div
        className="nine-slice-frame"
        style={{ width: FRAME_SIZE.Width, height: FRAME_SIZE.Height }}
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
    >
      <div className="ysabeau w-full">
        <div
          className="nine-slice-frame"
          style={{ width: FRAME_SIZE.Width, height: FRAME_SIZE.Height }}
        >
          {content}
        </div>
      </div>
    </BTUIWindow>
  );
}
