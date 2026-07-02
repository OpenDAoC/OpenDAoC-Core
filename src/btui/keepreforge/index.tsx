import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import Tooltip from "rc-tooltip";
import { FaBoxOpen, FaCoins, FaHammer, FaTimes } from "react-icons/fa";
import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType, eProperty, getItemImageUrl2 } from "../../util";
import propertyData from "../../data/property_data.json";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  BTButton,
  BTChip,
  BTContentWell,
  BTEmptyState,
  BTHeaderBar,
  BTHeaderTitle,
  BTItemSlot,
  BTListRow,
  BTListRowButton,
  BTPanel,
  BTProgressBar,
  BTTextField,
  BTWindowShell,
} from "../design-system";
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
  Width: 1080,
  Height: 657,
};

const PANEL_CLASSES = "h-full overflow-hidden p-[10px]";
const FIELD_CLASSES =
  "lfg-field min-w-0 rounded-none border-[#4a4540]/70 bg-black/35 px-[8px] text-[14px] text-[#f3ead9] shadow-none";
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
      <BTContentWell
        surface="embedded"
        className="h-[42px] w-[126px] px-[9px] py-[5px] text-right"
      >
        <div className="truncate text-[13px] uppercase leading-[14px] tracking-[0.05em] text-[#9d9485]">
          {remainingLabel ? "Remaining" : "Cook Time"}
        </div>
        <div className="truncate text-[20px] leading-[21px] text-[#e6c47c]">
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
          <div className={`text-[14px] ${GOLD_TEXT}`}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            {label}: {count}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[20px] min-w-0 gap-[4px] px-[4px]"
        aria-label={`${label} ${resource.name}: ${count}`}
        title={`${resource.name} - ${resource.source}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[16px] text-right text-[14px] leading-[16px] text-[#efe4cf]">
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
          <div className={`text-[14px] ${GOLD_TEXT}`}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#9fca75]">
            Start resources: {count} / {required}
          </div>
        </div>
      }
    >
      <BTChip
        surface="flat"
        className="h-[22px] min-w-0 gap-[4px] px-[4px]"
        aria-label={`${resource.name} start resources: ${count} of ${required}`}
        title={`${resource.name} - ${count}/${required}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[30px] text-right text-[14px] leading-[16px] text-[#efe4cf]">
          {count}/{required}
        </span>
      </BTChip>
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
    <BTButton
      variant="action"
      surface="flat"
      className={`h-[34px] gap-[7px] text-[14px] ${className}`}
      disabled={disabled}
      onClick={onClick}
    >
      {icon && <span className="text-[15px] opacity-75">{icon}</span>}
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
    <div className="relative h-full w-full p-[16px] text-[#d8d1c3]">
      <div className="relative mb-[12px] flex h-[54px] items-center justify-between border-b border-neutral-800 px-[12px]">
        <div className="imperator whitespace-nowrap text-center text-[24px] leading-none tracking-[0.12em] text-[#e8c78a] drop-shadow-[0_2px_1px_rgba(0,0,0,0.9)]">
          KEEP REFORGE
        </div>
        <div className="flex min-w-0 items-center justify-end gap-[12px]">
          <div className="min-w-0 text-right">
            <div className="oldStyle3 truncate text-[18px] leading-[21px] tracking-[0.06em] text-[#d8c39b]">
              {state?.keep ? state.keep.name : "No Friendly Keep"}
            </div>
            {intel && (
              <div className="truncate text-[12px] leading-[15px] text-[#9d9485]">
                {intelLabel}
                {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
              </div>
            )}
          </div>
          <CookTimeBadge state={state} selectedOrder={selectedOrder} />
        </div>
      </div>

      <div className="relative grid h-[502px] grid-cols-[224px_400px_400px] gap-[12px]">
        <BTPanel variant="framed" className={PANEL_CLASSES}>
          <div
            className={`oldStyle3 mb-[8px] h-[21px] text-center text-[17px] uppercase tracking-[0.03em] ${GOLD_TEXT}`}
          >
            INVENTORY
          </div>
          <BTContentWell
            surface="embedded"
            className="mb-[10px] h-[50px] px-[9px] py-[5px] text-[13px] leading-[16px] text-[#cfc6b7]"
          >
            <div className="flex h-[18px] justify-between border-b border-[#241a11]/80">
              <span>Carried</span>
              <span>
                {carriedResources?.total ?? 0} / {carriedResourceTotalCap}
              </span>
            </div>
            <div className="mt-[3px] grid h-[20px] grid-cols-[58px_repeat(3,1fr)] items-center gap-[5px]">
              <span className="text-[12px] text-[#b9ad9d]">In pack</span>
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
            className="h-[334px] overflow-y-auto p-[4px]"
          >
            {(state?.items || []).map((item) => {
              const selected = selectedItemId === item.objectId;
              return (
                <BTListRowButton
                  key={item.objectId}
                  surface="embedded"
                  selected={selected}
                  className="mb-[7px] h-[70px] gap-[9px] p-[6px]"
                  onClick={() => {
                    setSelectedItemId(item.objectId);
                    setSelectedOrderId("");
                  }}
                >
                  <BTItemSlot
                    background={itemIconStyle(item.model)?.background}
                    size={58}
                    surface="flat"
                    className="shrink-0"
                  />
                  <span className="min-w-0 flex-1">
                    <span
                      className={`block truncate text-[13px] leading-[16px] ${GOLD_TEXT}`}
                    >
                      {item.count > 1
                        ? `${item.name} x${item.count}`
                        : item.name}
                    </span>
                    <span className="block truncate text-[12px] leading-[15px] text-[#a9a090]">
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
              <BTEmptyState className="h-full text-[13px]">
                No eligible backpack items.
              </BTEmptyState>
            )}
          </BTContentWell>
          <ActionButton
            disabled={busy}
            className="mt-[10px] w-full uppercase tracking-[0.06em]"
            onClick={load}
          >
            Refresh
          </ActionButton>
        </BTPanel>

        <BTPanel variant="framed" className={PANEL_CLASSES}>
          {!isAwaitingResources && (
            <div className="mb-[8px] border-b border-[#3f2d1d]/70 pb-[8px]">
              <div className="mb-[9px] flex h-[22px] items-center justify-between">
                <span
                  className={`oldStyle3 text-[17px] uppercase tracking-[0.03em] ${GOLD_TEXT}`}
                >
                  STAT PATTERN
                </span>
                <span className="text-[15px] text-[#f0e7d8]">
                  {canEditStats
                    ? `${usedUtility.toFixed(2)} / ${utilityBudget.toFixed(2)}`
                    : "LOCKED"}
                </span>
              </div>
              <BTProgressBar
                percent={utilityPercent}
                surface="embedded"
                className="h-[18px]"
                fillClassName={overBudget ? "bg-[#8e3434]" : "bg-[#648746]"}
              />
              <div className="mt-[8px] flex h-[18px] items-center justify-between text-[13px]">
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
            <BTContentWell
              surface="embedded"
              className="h-[348px] px-[14px] py-[12px]"
            >
              <div className="mb-[10px] h-[44px] border-b border-[#2d2116]/80 pb-[7px]">
                <div className={`truncate text-[14px] ${GOLD_TEXT}`}>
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
              <div className="mb-[8px] grid grid-cols-[28px_1fr_58px_54px_30px_42px] gap-[5px] px-[5px] text-center text-[12px] text-[#b9ad9d]">
                <div>#</div>
                <div>Stat</div>
                <div>Value</div>
                <div>Util</div>
                <div />
                <div>Lock</div>
              </div>

              <div className="h-[210px] overflow-y-auto pr-[4px]">
                {visibleStats.map((line, index) => (
                  <BTListRow
                    key={`${line.property}-${index}`}
                    surface="embedded"
                    className="mb-[8px] grid h-[48px] grid-cols-[28px_1fr_58px_54px_30px_42px] gap-[5px] p-[5px]"
                  >
                    <div className="flex h-[36px] items-center justify-center border border-[#503722]/70 bg-black/60 text-[13px] text-[#efe4cf]">
                      {index + 1}
                    </div>
                    <select
                      className={`${FIELD_CLASSES} h-[36px] min-w-0 px-[7px] text-[13px]`}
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
                      className={`${FIELD_CLASSES} h-[36px] w-full px-[6px] text-center text-[13px]`}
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
                    <div className="flex h-[36px] items-center justify-center border border-[#503722]/70 bg-black/60 text-[13px] text-[#efe4cf]">
                      {statUtility(line).toFixed(2)}
                    </div>
                    <BTButton
                      variant="danger"
                      surface="flat"
                      className="h-[36px] w-[30px] min-w-0 px-0 text-[13px]"
                      disabled={!canEditStats || !!line.locked}
                      onClick={() => removeLine(index)}
                      title="Remove stat"
                    >
                      <FaTimes />
                    </BTButton>
                    <label className="flex h-[36px] items-center justify-center border border-[#503722]/70 bg-black/60">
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
            <BTContentWell
              surface="embedded"
              className="mt-[11px] h-[88px] px-[13px] py-[9px]"
            >
              <div className="mb-[6px] flex items-center justify-between border-b border-[#2d2116]/80 pb-[5px]">
                <span className={`min-w-0 truncate text-[14px] ${GOLD_TEXT}`}>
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
              <div className="truncate text-[13px] leading-[17px] text-[#d8d1c3]">
                {selectedItem
                  ? "Preview stats before placing the item"
                  : selectedOrder?.canEditStats
                    ? "Choose final stats before claiming"
                    : "Final stats unlock after the reforge completes"}
              </div>
              <div className="line-clamp-2 text-[12px] leading-[15px] text-[#b9ad9d]">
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
            </BTContentWell>
          )}

          {isAwaitingResources ? null : (
            <div className="mt-[10px] grid h-[34px] grid-cols-4 gap-[8px]">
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
        </BTPanel>

        <BTPanel variant="framed" className="h-full overflow-hidden p-0">
          <BTHeaderBar className="h-[38px] px-[10px]">
            <BTHeaderTitle className="oldStyle3 text-[16px] uppercase tracking-[0.03em] text-[#e6c47c]">
              Items in Forge
            </BTHeaderTitle>
            <BTChip
              surface="flat"
              tone="highlight"
              className="h-[22px] px-[7px] text-[11px]"
            >
              {crafterBountyReward} BP craft
            </BTChip>
          </BTHeaderBar>
          <BTContentWell
            surface="embedded"
            className="h-[284px] overflow-y-auto border-x-0 border-t-0 p-[6px]"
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
                  className="mb-[7px] grid h-[86px] grid-cols-[44px_1fr] gap-[9px] p-[7px]"
                  onClick={() => {
                    setSelectedOrderId(order.orderId);
                    setSelectedItemId("");
                  }}
                >
                  <BTItemSlot
                    background={getItemImageUrl2(order.itemModel, 42 / 32)}
                    size={44}
                    surface="flat"
                    className="shrink-0"
                  />
                  <span className="min-w-0">
                    <span
                      className={`line-clamp-2 block h-[33px] overflow-hidden text-[14px] leading-[16px] ${GOLD_TEXT}`}
                      title={order.itemName}
                    >
                      {order.itemName}
                    </span>
                    <span className="mt-[2px] flex h-[16px] min-w-0 items-center justify-between gap-[8px]">
                      <span
                        className={`min-w-0 truncate text-[12px] leading-[14px] ${BODY_TEXT}`}
                      >
                        {order.ownerName} - {order.statusName}
                        {order.secondsRemaining > 0
                          ? ` - ${secondsToLabel(order.secondsRemaining)}`
                          : ""}
                      </span>
                      {order.crafterName && (
                        <span className="shrink-0 text-[11px] leading-[14px] text-[#9e9487]">
                          {order.crafterName}
                        </span>
                      )}
                    </span>
                    <span className="mt-[5px] flex h-[20px] items-center gap-[5px]">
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
                        className="ml-auto h-[8px] w-[54px]"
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
            className="mx-[10px] mt-[10px] h-[54px] px-[10px] py-[7px] text-center"
          >
            <div
              className={`oldStyle3 truncate text-[15px] tracking-[0.06em] ${BODY_TEXT}`}
            >
              {selectedOrder?.statusName || "NO ORDER SELECTED"}
            </div>
            {selectedOrder && (
              <div className="truncate text-[12px] text-[#9e9487]">
                {selectedOrder.crafterSignature ||
                  `local ${selectedOrder.requiredMaterialName}`}
              </div>
            )}
          </BTContentWell>

          {selectedOrder?.canStart &&
            (state?.pveDropItems?.length || 0) > 0 && (
              <select
                className={`${FIELD_CLASSES} mt-[10px] h-[30px] w-full px-[8px] text-[13px]`}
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
              className="mt-[10px] h-[36px] px-[8px] py-[4px] text-[13px] text-[#b9ad9d]"
            >
              {selectedOrder.pveBonuses.slice(0, 2).map((bonus) => (
                <div key={bonus.targetKey} className="truncate">
                  {bonus.targetTokens?.[0] || bonus.targetKey}: +
                  {bonus.damagePercent}% PvE, power {bonus.power}
                </div>
              ))}
            </BTContentWell>
          )}

          <div className="mx-[10px] mt-[10px] grid h-[58px] grid-cols-3 gap-[8px]">
            <ActionButton
              className="h-[58px] flex-col px-[5px] text-[11px] uppercase tracking-[0.03em]"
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
              className="h-[58px] flex-col px-[5px] text-[11px] uppercase tracking-[0.03em]"
              icon={<FaHammer />}
              disabled={busy || !selectedOrder?.canStart}
              onClick={() => selectedOrder && startSelectedOrder(selectedOrder)}
            >
              Start
            </ActionButton>
            <ActionButton
              className="h-[58px] flex-col px-[5px] text-[11px] uppercase tracking-[0.03em]"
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
          <div className="mx-[10px] mt-[9px] grid h-[32px] grid-cols-2 gap-[8px]">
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
        </BTPanel>
      </div>

      <div className="relative mt-[10px] flex h-[24px] items-center justify-center gap-[14px] text-[13px] text-[#e6c47c]">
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
    <BTWindowShell
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.KeepReforge}
      background="primary"
      contentClassName="bg-neutral-950/85"
    >
      {content}
    </BTWindowShell>
  );
}
