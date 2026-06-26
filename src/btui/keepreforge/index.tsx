import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import Tooltip from "rc-tooltip";
import { FaBoxOpen, FaCoins, FaHammer, FaTimes } from "react-icons/fa";
import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType, eProperty, getItemImageUrl2 } from "../../util";
import propertyData from "../../data/property_data.json";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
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
  Width: 1240,
  Height: 760,
};

const PANEL_CLASSES =
  "h-full overflow-hidden border border-[#6b4a2a]/55 bg-[#070706]/78 shadow-[inset_0_0_30px_rgba(0,0,0,0.88),0_0_0_1px_rgba(0,0,0,0.72)]";
const ROW_CLASSES =
  "border border-[#4a3320]/55 bg-[#050505]/70 hover:border-[#9a6c3a]/55 hover:bg-[#14100a]/80";
const SELECTED_ROW_CLASSES =
  "border-[#8b6638]/70 bg-[#17110a]/86 shadow-[inset_4px_0_0_rgba(120,150,82,0.58),inset_0_0_18px_rgba(0,0,0,0.72)]";
const ACTION_CLASSES =
  "h-[34px] border border-[#5e3f22]/62 bg-[#0b0906]/90 px-[10px] text-[14px] text-[#d8c39b] shadow-[inset_0_1px_0_rgba(255,220,160,0.07),inset_0_0_14px_rgba(0,0,0,0.72)] hover:border-[#a87842]/70 hover:bg-[#1d1308] hover:text-[#ffe0a1] disabled:cursor-not-allowed disabled:border-[#332719]/65 disabled:text-[#6b6256] disabled:hover:bg-[#0b0906]/90";
const FIELD_CLASSES =
  "h-[38px] border border-[#5e3f22]/62 bg-[#060504]/95 text-[18px] text-[#f3ead9] outline-none shadow-[inset_0_0_12px_rgba(0,0,0,0.75)] focus:border-[#b9864a]/78";
const GOLD_TEXT = "text-[#e6c47c]";
const BODY_TEXT = "text-[#d8d1c3]";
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
    name: "Dun Crauchon",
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
  currentReforgeHours: 4,
  crafterBountyReward: 250,
  items: [
    {
      id_nb: "mock_sword",
      objectId: "mock-item-1",
      name: "Moonlit Longsword",
      model: 3,
      price: 0,
      secondsSinceList: 0,
      count: 1,
      level: 50,
      utility: 60,
      isTradable: true,
      object_type: 3,
      item_type: 10,
      hand: 0,
      dps_af: 165,
      spd_abs: 42,
      conditionPercent: 100,
      quality: 99,
      bonus1Type: eProperty.Strength,
      bonus1: 21,
      bonus2Type: eProperty.Constitution,
      bonus2: 21,
      bonus3Type: eProperty.Resist_Slash,
      bonus3: 7,
      bonus4Type: eProperty.MaxHealth,
      bonus4: 40,
    } as InventoryItem,
  ],
  orders: [
    {
      orderId: "mock-order",
      keepId: 100,
      keepName: "Dun Crauchon",
      ownerName: "Arvand",
      itemName: "Tempered Border Blade",
      itemLevel: 50,
      itemModel: 3,
      originalUtility: 60,
      finalUtility: 58.34,
      requiredCraftSkill: 1,
      requiredCraftSkillName: "Weaponcrafting",
      requiredMaterialId: "arcanium_metal_bars",
      requiredMaterialName: "arcanium metal bars",
      materialsRequired: 12,
      materialsDeposited: 7,
      albionResourcesRequired: 5,
      midgardResourcesRequired: 5,
      hiberniaResourcesRequired: 5,
      albionResourcesStored: 5,
      midgardResourcesStored: 4,
      hiberniaResourcesStored: 2,
      feedBlocksRequired: 0,
      feedBlocksCompleted: 0,
      feedBlockSeconds: 0,
      nextFeedSeconds: 0,
      status: 3,
      statusName: "InProgress",
      crafterName: "Edrin",
      crafterSignature: "Reforged at Dun Crauchon by Edrin",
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

function itemIconStyle(model?: number) {
  const background = model ? getItemImageUrl2(model, 58 / 32) : "";
  return background ? { background } : undefined;
}

function resourceIconStyle(model: number) {
  const background = getItemImageUrl2(model, 18 / 32);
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
        <div className="w-[292px] border border-[#604225]/80 bg-black/95 px-[10px] py-[8px] text-[13px] leading-[17px] text-[#d8d1c3] shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
          <div className={`mb-[4px] text-[15px] ${GOLD_TEXT}`}>Cook time</div>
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
      <div className="h-[42px] w-[126px] border border-[#5e3f22]/70 bg-black/45 px-[9px] py-[5px] text-right shadow-[inset_0_0_12px_rgba(0,0,0,0.75)]">
        <div className="truncate text-[13px] uppercase leading-[14px] tracking-[0.05em] text-[#9d9485]">
          {remainingLabel ? "Remaining" : "Cook Time"}
        </div>
        <div className="truncate text-[20px] leading-[21px] text-[#e6c47c]">
          {remainingLabel || currentCookLabel}
        </div>
      </div>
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
          <div className={`text-[14px] ${GOLD_TEXT}`}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            {label}: {count}
          </div>
        </div>
      }
    >
      <span
        className="flex h-[20px] min-w-0 items-center justify-center gap-[4px] border border-[#2f2116]/80 bg-black/35 px-[4px]"
        aria-label={`${label} ${resource.name}: ${count}`}
        title={`${resource.name} - ${resource.source}`}
      >
        <span
          className="slot block h-[18px] w-[18px] shrink-0 border border-[#604225]/65"
          style={resourceIconStyle(resource.model)}
        />
        <span className="w-[16px] text-right text-[14px] leading-[16px] text-[#efe4cf]">
          {count}
        </span>
      </span>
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
          <div className={`text-[14px] ${GOLD_TEXT}`}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            Start resources: {count} / {required}
          </div>
        </div>
      }
    >
      <span
        className="flex h-[22px] min-w-0 items-center justify-center gap-[4px] border border-[#2f2116]/80 bg-black/35 px-[4px]"
        aria-label={`${resource.name} start resources: ${count} of ${required}`}
        title={`${resource.name} - ${count}/${required}`}
      >
        <span
          className="slot block h-[18px] w-[18px] shrink-0 border border-[#604225]/65"
          style={resourceIconStyle(resource.model)}
        />
        <span className="w-[30px] text-right text-[14px] leading-[16px] text-[#efe4cf]">
          {count}/{required}
        </span>
      </span>
    </Tooltip>
  );
}

function ActionButton({
  children,
  disabled,
  onClick,
  className = "",
  icon,
  tooltip,
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick: () => void;
  className?: string;
  icon?: ReactNode;
  tooltip?: string;
}) {
  const button = (
    <button
      className={`${ACTION_CLASSES} flex items-center justify-center gap-[7px] ${className}`}
      disabled={disabled}
      onClick={onClick}
    >
      {icon && <span className="text-[15px] opacity-75">{icon}</span>}
      {children}
    </button>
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
    useMock ? MOCK_STATE.items[0]?.objectId || "" : "",
  );
  const [selectedOrderId, setSelectedOrderId] = useState<string>("");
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
  const overBudget = remainingUtility < -0.01;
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
    <div className="relative h-full w-full select-none overflow-hidden border border-[#6b4a2a]/60 bg-[#070706]/88 p-[20px] text-[#d8d1c3] shadow-[inset_0_0_60px_rgba(0,0,0,0.92)]">
      <div className="pointer-events-none absolute inset-[5px] border border-[#2f2418]/80" />
      <div className="pointer-events-none absolute left-[10px] top-[10px] h-[10px] w-[10px] border-l border-t border-[#9e7240]/70" />
      <div className="pointer-events-none absolute right-[10px] top-[10px] h-[10px] w-[10px] border-r border-t border-[#9e7240]/70" />
      <div className="pointer-events-none absolute bottom-[10px] left-[10px] h-[10px] w-[10px] border-b border-l border-[#9e7240]/70" />
      <div className="pointer-events-none absolute bottom-[10px] right-[10px] h-[10px] w-[10px] border-b border-r border-[#9e7240]/70" />

      <div className="relative mb-[18px] flex items-center justify-between border-b border-[#563b22]/60 py-4">
        <div className="imperator whitespace-nowrap px-[26px] text-center text-[30px] leading-none tracking-[0.16em] text-[#e8c78a] drop-shadow-[0_2px_1px_rgba(0,0,0,0.9)]">
          KEEP REFORGE
        </div>
        <div className="flex min-w-0 items-center justify-end gap-[12px]">
          <div className="min-w-0 text-right">
            <div className="oldStyle3 truncate text-[22px] leading-[24px] tracking-[0.08em] text-[#d8c39b]">
              {state?.keep ? state.keep.name : "No Friendly Keep"}
            </div>
            {intel && (
              <div className="truncate text-[15px] leading-[18px] text-[#9d9485]">
                {intelLabel}
                {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
              </div>
            )}
          </div>
          <CookTimeBadge state={state} selectedOrder={selectedOrder} />
        </div>
      </div>

      <div className="relative grid h-[572px] grid-cols-[320px_470px_1fr] gap-[24px]">
        <div className={`${PANEL_CLASSES} p-[14px]`}>
          <div
            className={`oldStyle3 mb-[12px] h-[25px] text-center text-[20px] uppercase tracking-[0.03em] ${GOLD_TEXT}`}
          >
            INVENTORY
          </div>
          <div className="mb-[12px] h-[54px] border border-[#3f2d1d]/70 bg-black/45 px-[10px] py-[6px] text-[15px] leading-[18px] text-[#cfc6b7] shadow-[inset_0_0_14px_rgba(0,0,0,0.82)]">
            <div className="flex h-[18px] justify-between border-b border-[#241a11]/80">
              <span>Carried</span>
              <span>
                {carriedResources?.total ?? 0} / {carriedResourceTotalCap}
              </span>
            </div>
            <div className="mt-[3px] grid h-[20px] grid-cols-[58px_repeat(3,1fr)] items-center gap-[5px]">
              <span className="text-[14px] text-[#b9ad9d]">In pack</span>
              {FRONTIER_RESOURCES.map((resource) => (
                <ResourceCountChip
                  key={`pack-${resource.key}`}
                  resource={resource}
                  count={carriedResources?.[resource.key] ?? 0}
                  label="In pack"
                />
              ))}
            </div>
          </div>

          <div className="h-[388px] overflow-y-auto border border-[#302218]/70 bg-black/30 p-[4px]">
            {(state?.items || []).map((item) => {
              const selected = selectedItemId === item.objectId;
              return (
                <button
                  key={item.objectId}
                  className={`mb-[8px] flex h-[74px] w-full items-center gap-[11px] p-[7px] text-left ${ROW_CLASSES} ${
                    selected ? SELECTED_ROW_CLASSES : ""
                  }`}
                  onClick={() => {
                    setSelectedItemId(item.objectId);
                    setSelectedOrderId("");
                  }}
                >
                  <span
                    className="slot block h-[58px] w-[58px] shrink-0 border border-[#604225]/65"
                    style={itemIconStyle(item.model)}
                  />
                  <span className="min-w-0 flex-1">
                    <span
                      className={`block truncate text-[17px] leading-[20px] ${GOLD_TEXT}`}
                    >
                      {item.count > 1
                        ? `${item.name} x${item.count}`
                        : item.name}
                    </span>
                    <span className="block truncate text-[15px] leading-[19px] text-[#a9a090]">
                      L{item.level || 0} - Utility{" "}
                      <span className="text-[#9fca75]">
                        {Number(item.utility || 0).toFixed(2)}
                      </span>
                    </span>
                  </span>
                </button>
              );
            })}
            {(state?.items || []).length === 0 && (
              <div className="flex h-full items-center justify-center text-center text-[15px] text-[#948a7d]">
                No eligible backpack items.
              </div>
            )}
          </div>
          <ActionButton
            disabled={busy}
            className="mt-[14px] w-full uppercase tracking-[0.06em]"
            onClick={load}
          >
            Refresh
          </ActionButton>
        </div>

        <div className={`${PANEL_CLASSES} p-[14px]`}>
          {!isAwaitingResources && (
            <div className="mb-[10px] border-b border-[#3f2d1d]/70 pb-[9px]">
              <div className="mb-[9px] flex h-[22px] items-center justify-between">
                <span
                  className={`oldStyle3 text-[20px] uppercase tracking-[0.03em] ${GOLD_TEXT}`}
                >
                  STAT PATTERN
                </span>
                <span className="text-[19px] text-[#f0e7d8]">
                  {canEditStats
                    ? `${usedUtility.toFixed(2)} / ${utilityBudget.toFixed(2)}`
                    : "LOCKED"}
                </span>
              </div>
              <div className="h-[18px] border border-[#604225]/65 bg-black/80 p-[2px]">
                <div
                  className={`h-full ${
                    overBudget ? "bg-[#8e3434]" : "bg-[#648746]"
                  } shadow-[inset_0_1px_0_rgba(255,255,255,0.18)]`}
                  style={{ width: `${utilityPercent}%` }}
                />
              </div>
              <div className="mt-[8px] flex h-[18px] items-center justify-between text-[16px]">
                <span>
                  {canEditStats
                    ? `${visibleStats.length} / ${state?.maxLines || 10} lines`
                    : "Stats locked"}
                </span>
                <span
                  className={overBudget ? "text-[#e27865]" : "text-[#9fca75]"}
                >
                  {canEditStats
                    ? `${Math.abs(remainingUtility).toFixed(2)} ${
                        overBudget ? "over" : "remain"
                      }`
                    : "Awaiting completion"}
                </span>
              </div>
            </div>
          )}

          {isAwaitingResources && selectedOrder ? (
            <div className="h-[430px] border border-[#3f2d1d]/70 bg-black/35 px-[18px] py-[14px] shadow-[inset_0_0_18px_rgba(0,0,0,0.82)]">
              <div className="mb-[10px] h-[44px] border-b border-[#2d2116]/80 pb-[7px]">
                <div className={`truncate text-[18px] ${GOLD_TEXT}`}>
                  Gathering resources for {selectedOrder.itemName}
                </div>
                <div className="truncate text-[14px] leading-[17px] text-[#b9ad9d]">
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
              <div className="grid h-[258px] grid-rows-6 gap-[6px]">
                {[
                  "Gather any missing Highland Lumber from Albion frontier lumber nodes.",
                  "Gather any missing Runic Ore from Midgard frontier rockpiles.",
                  "Gather any missing Verdant Fiber from Hibernia frontier plant nodes.",
                  "Return to this keep once the resource counts are ready.",
                  "Use Add Resources on the selected forge order to turn them in.",
                  "Once all resources are added, a crafter can start the work.",
                ].map((step, index) => (
                  <div
                    key={step}
                    className="grid grid-cols-[30px_1fr] items-center gap-[9px] border border-[#332416]/80 bg-black/45 px-[8px] py-[4px]"
                  >
                    <span className="flex h-[24px] w-[24px] items-center justify-center border border-[#6b4a2a]/70 bg-[#120c06] text-[15px] text-[#e6c47c]">
                      {index + 1}
                    </span>
                    <span className="text-left text-[14px] leading-[16px] text-[#d8d1c3]">
                      {step}
                    </span>
                  </div>
                ))}
              </div>
              <div className="mt-[8px] text-center text-[15px] leading-[18px] text-[#b9ad9d]">
                Stats stay hidden until the reforge is complete.
              </div>
            </div>
          ) : (
            <>
              <div className="mb-[8px] grid grid-cols-[32px_1fr_68px_62px_34px_64px] gap-[6px] px-[6px] text-center text-[16px] text-[#b9ad9d]">
                <div>#</div>
                <div>Stat</div>
                <div>Value</div>
                <div>Util</div>
                <div />
                <div>Lock stat</div>
              </div>

              <div className="h-[250px] overflow-y-auto pr-[4px]">
                {visibleStats.map((line, index) => (
                  <div
                    key={`${line.property}-${index}`}
                    className="mb-[8px] grid h-[48px] grid-cols-[32px_1fr_68px_62px_34px_64px] gap-[6px] border border-[#3f2d1d]/70 bg-black/40 p-[6px]"
                  >
                    <div className="flex h-[34px] items-center justify-center border border-[#503722]/70 bg-black/60 text-[18px] text-[#efe4cf]">
                      {index + 1}
                    </div>
                    <select
                      className={`${FIELD_CLASSES} min-w-0 px-[8px]`}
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
                    <BTInput
                      className={`${FIELD_CLASSES} w-full min-w-0 px-[6px] text-center`}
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
                    <div className="flex h-[38px] items-center justify-center border border-[#503722]/70 bg-black/60 text-[17px] text-[#efe4cf]">
                      {statUtility(line).toFixed(2)}
                    </div>
                    <button
                      className="flex h-[38px] w-[34px] items-center justify-center border border-[#503722]/70 bg-black/60 text-[18px] text-[#b1834f] hover:border-[#a87842]/70 hover:text-[#ffd18a] disabled:text-[#5f564b]"
                      disabled={!canEditStats || !!line.locked}
                      onClick={() => removeLine(index)}
                    >
                      <FaTimes />
                    </button>
                    <label className="flex h-[38px] items-center justify-center border border-[#503722]/70 bg-black/60">
                      <input
                        className="h-[18px] w-[18px] accent-[#c9974e]"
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
                  </div>
                ))}
                {visibleStats.length === 0 && (
                  <div className="flex h-full items-center justify-center text-center text-[15px] text-[#948a7d]">
                    {selectedOrder
                      ? selectedOrder.canEditStats
                        ? "Add stat lines for this reforge."
                        : "Stats are locked while the reforge is cooking."
                      : selectedItem
                        ? "Add stat lines to preview this item before placing it."
                        : "Select an item or order."}
                  </div>
                )}
              </div>
            </>
          )}

          {!isAwaitingResources && (
            <div className="mt-[16px] h-[104px] border border-[#4a321e]/70 bg-black/45 px-[16px] py-[11px] shadow-[inset_0_0_18px_rgba(0,0,0,0.82)]">
              <div className="mb-[6px] flex items-center justify-between border-b border-[#2d2116]/80 pb-[5px]">
                <span className={`min-w-0 truncate text-[18px] ${GOLD_TEXT}`}>
                  {selectedOrder?.itemName ||
                    selectedItem?.name ||
                    "No selection"}
                </span>
                <span
                  className={overBudget ? "text-[#e27865]" : "text-[#9fca75]"}
                >
                  {canEditStats
                    ? `${Math.abs(remainingUtility).toFixed(2)} ${
                        overBudget ? "over" : "remain"
                      }`
                    : "Locked"}
                </span>
              </div>
              <div className="truncate text-[16px] leading-[20px] text-[#d8d1c3]">
                {selectedItem
                  ? "Preview stats before placing the item"
                  : selectedOrder?.canEditStats
                    ? "Choose final stats before claiming"
                    : "Final stats unlock after the reforge completes"}
              </div>
              <div className="line-clamp-2 text-[15px] leading-[19px] text-[#b9ad9d]">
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
          )}

          {isAwaitingResources ? null : (
            <div className="mt-[14px] grid h-[38px] grid-cols-4 gap-[10px]">
              <ActionButton disabled={busy || !canCheckStats} onClick={preview}>
                Check
              </ActionButton>
              <ActionButton disabled={busy || !canEditStats} onClick={addLine}>
                Add
              </ActionButton>
              <ActionButton
                className="border-[#8d622f]/80 bg-[#2a1807] text-[#ffe0a1]"
                disabled={busy || !selectedItem}
                onClick={createOrder}
              >
                Place
              </ActionButton>
              <ActionButton
                disabled={busy || !selectedOrder?.canEditStats}
                onClick={updateOrder}
              >
                Save
              </ActionButton>
            </div>
          )}
        </div>

        <div className={`${PANEL_CLASSES} p-[14px]`}>
          <div className="mb-[12px] flex h-[25px] items-center justify-between">
            <span
              className={`oldStyle3 whitespace-nowrap text-[20px] uppercase tracking-[0.03em] ${GOLD_TEXT}`}
            >
              Items in Forge
            </span>
            <span className="text-[15px] text-[#efe4cf]">
              {crafterBountyReward} BP craft
            </span>
          </div>
          <div className="h-[286px] overflow-y-auto border border-[#3f2d1d]/70 bg-black/35 p-[6px]">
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
                <button
                  key={order.orderId}
                  className={`mb-[8px] w-full p-[12px] text-left ${ROW_CLASSES} ${
                    selectedOrderId === order.orderId
                      ? SELECTED_ROW_CLASSES
                      : ""
                  }`}
                  onClick={() => {
                    setSelectedOrderId(order.orderId);
                    setSelectedItemId("");
                  }}
                >
                  <span
                    className={`block truncate text-[18px] leading-[22px] ${GOLD_TEXT}`}
                  >
                    {order.itemName}
                  </span>
                  <span
                    className={`block truncate text-[15px] leading-[22px] ${BODY_TEXT}`}
                  >
                    {order.ownerName} - {order.statusName}
                    {order.secondsRemaining > 0
                      ? `, ${secondsToLabel(order.secondsRemaining)}`
                      : ""}
                  </span>
                  {order.crafterName && (
                    <span className="block truncate text-[14px] leading-[18px] text-[#9e9487]">
                      by {order.crafterName}
                    </span>
                  )}
                  <span
                    className={`mt-[6px] grid h-[22px] grid-cols-[86px_repeat(3,1fr)] items-center gap-[5px] text-[15px] ${BODY_TEXT}`}
                  >
                    <span className="truncate">Resources</span>
                    {FRONTIER_RESOURCES.map((resource) => (
                      <ResourceRequirementChip
                        key={`${order.orderId}-${resource.key}`}
                        resource={resource}
                        count={order[`${resource.key}ResourcesStored`]}
                        required={order[`${resource.key}ResourcesRequired`]}
                      />
                    ))}
                  </span>
                  {order.statusName === "InProgress" &&
                    order.secondsRemaining > 0 && (
                      <span className={`block text-[15px] ${BODY_TEXT}`}>
                        Timer {secondsToLabel(order.secondsRemaining)} - each
                        resource cuts 15m
                      </span>
                    )}
                  <span className="mt-[8px] block h-[7px] border border-[#3f2d1d]/70 bg-black/70 p-[1px]">
                    <span
                      className="block h-full bg-[#718b52]"
                      style={{ width: `${orderResourcePercent}%` }}
                    />
                  </span>
                </button>
              );
            })}
            {(state?.orders || []).length === 0 && (
              <div className="flex h-full items-center justify-center text-center text-[15px] text-[#948a7d]">
                No public orders at this keep.
              </div>
            )}
          </div>

          <div className="mt-[16px] h-[54px] border border-[#3f2d1d]/70 bg-black/45 px-[12px] py-[8px] text-center shadow-[inset_0_0_16px_rgba(0,0,0,0.82)]">
            <div
              className={`oldStyle3 truncate text-[18px] tracking-[0.06em] ${BODY_TEXT}`}
            >
              {selectedOrder?.statusName || "NO ORDER SELECTED"}
            </div>
            {selectedOrder && (
              <div className="truncate text-[13px] text-[#9e9487]">
                {selectedOrder.crafterSignature ||
                  `local ${selectedOrder.requiredMaterialName}`}
              </div>
            )}
          </div>

          {selectedOrder?.canStart &&
            (state?.pveDropItems?.length || 0) > 0 && (
              <select
                className={`${FIELD_CLASSES} mt-[10px] h-[30px] w-full px-[8px] text-[14px]`}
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
            <div className="mt-[10px] h-[36px] overflow-hidden border border-[#3f2d1d]/70 bg-black/40 px-[8px] py-[4px] text-[13px] text-[#b9ad9d]">
              {selectedOrder.pveBonuses.slice(0, 2).map((bonus) => (
                <div key={bonus.targetKey} className="truncate">
                  {bonus.targetTokens?.[0] || bonus.targetKey}: +
                  {bonus.damagePercent}% PvE, power {bonus.power}
                </div>
              ))}
            </div>
          )}

          <div className="mt-[16px] grid h-[74px] grid-cols-3 gap-[12px]">
            <ActionButton
              className="h-[74px] flex-col uppercase tracking-[0.04em]"
              icon={<FaCoins />}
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
              className="h-[74px] flex-col uppercase tracking-[0.04em]"
              icon={<FaHammer />}
              disabled={busy || !selectedOrder?.canStart}
              onClick={() => selectedOrder && startSelectedOrder(selectedOrder)}
            >
              Start
            </ActionButton>
            <ActionButton
              className="h-[74px] flex-col uppercase tracking-[0.04em]"
              icon={<FaBoxOpen />}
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
          <div className="mt-[14px] grid h-[38px] grid-cols-2 gap-[12px]">
            <ActionButton
              icon={<FaTimes />}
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
        </div>
      </div>

      <div className="relative mt-[14px] flex h-[28px] items-center justify-center gap-[16px] text-[18px] text-[#e6c47c]">
        <span className="h-px w-[110px] bg-[#654523]/70" />
        <span className="truncate">
          {message ||
            (!canEditStats
              ? "Place an item, add resources, wait for completion, then choose stats."
              : overBudget
                ? "The selected pattern exceeds the item utility."
                : `${remainingUtility.toFixed(2)} utility remains.`)}
        </span>
        <span className="h-px w-[110px] bg-[#654523]/70" />
      </div>
    </div>
  );

  if (useMock) {
    return (
      <div
        className="bg_152p overflow-hidden"
        style={{ width: SIZE.Width, height: SIZE.Height }}
      >
        {content}
      </div>
    );
  }

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.KeepReforge}
      style={{ width: SIZE.Width, height: SIZE.Height }}
      containerClassName="bg_152p"
    >
      {content}
    </BTUIWindow>
  );
}
