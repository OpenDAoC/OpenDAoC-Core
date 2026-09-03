import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import Tooltip from "rc-tooltip";
import { FaSyncAlt } from "react-icons/fa";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  PropertyOption,
  eProperty,
  getItemImageUrl2,
  getPropertiesForRealm,
} from "../../util";
import propertyData from "../../data/property_data.json";
import { usePlayerRealm } from "../components/PlayerInfoProvider";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  BTChip,
  BTContentWell,
  BTEmptyState,
  BTItemSlot,
  BTIconTextButton,
  BTListRow,
  BTListRowButton,
  BTPanel,
  BTSelect,
  BTTabsN,
  BTTextButton,
  BTTextField,
  BTTooltip,
} from "../design-system";
import {
  KeepReforgeOrder,
  KeepReforgeOrderStatus,
  KeepReforgeStatLine,
  KeepReforgeState,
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
import { MOCK_STATE } from "./mockState";

const PANEL_CLASSES =
  "flex h-full flex-col overflow-hidden border border-neutral-700/65 bg-neutral-950/30 px-[8px] py-[8px]";
const BODY_TEXT = "text-neutral-300";
const TEXT_CLASS = "ysabeauBold text-base text-btgold";
const TOOLTIP_CLASS =
  "border border-neutral-700/70 bg-black/95 shadow-[0_8px_18px_rgba(0,0,0,0.55)]";
const DEFAULT_ITEM_LEVEL = 50;
// Header and stat rows share one template so the column labels line up with the
// fields underneath them.
const STAT_GRID = "grid-cols-[32px_minmax(0,1fr)_56px_56px_36px_36px]";

type ReforgeTab = "inventory" | "forge" | "help";

// The numbered walkthrough for the whole reforge flow. It lives on its own tab
// so the working panes stay compact.
const HELP_STEPS = [
  "Pick an eligible weapon, armor piece or instrument from the Inventory tab.",
  "Draft its stat assignments. You may spend up to the item's original utility.",
  "Press Place to put the item into your keep's forge.",
  "Gather Highland Lumber from Albion frontier lumber nodes.",
  "Gather Runic Ore from Midgard frontier rockpiles.",
  "Gather Verdant Fiber from Hibernia frontier plant nodes.",
  "Return to the keep and press Add Resources on the forge order.",
  "Any crafter with the required tradeskill can then Start the reforge.",
  "Extra frontier resources delivered after the initiation each cut 15m from the remaining cook time.",
  "When the timer runs out, Claim the finished item from the Items in Forge tab.",
];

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
    return (value * 2) / 3;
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
        className="flex h-[30px] shrink-0 items-center gap-[5px] whitespace-nowrap border border-neutral-700/70 bg-black/30 px-[9px]"
      >
        <span className="text-[12px] text-neutral-400">
          {remainingLabel ? "Left" : "Cook"}
        </span>
        <span className="ysabeauBold text-[15px] leading-none text-btgold">
          {remainingLabel || currentCookLabel}
        </span>
      </BTContentWell>
    </Tooltip>
  );
}

function ResourceCountChip({
  resource,
  count,
  carriedTotal,
  carriedCap,
}: {
  resource: (typeof FRONTIER_RESOURCES)[number];
  count: number;
  carriedTotal: number;
  carriedCap: number;
}) {
  return (
    <BTTooltip
      placement="bottom"
      tooltip={
        <>
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#b8d39b]">In pack: {count}</div>
          <div>
            Carried in total: {carriedTotal} / {carriedCap}
          </div>
        </>
      }
    >
      <BTChip
        surface="flat"
        className="h-[24px] min-w-0 gap-[4px] border border-neutral-700/70 px-[4px]"
        aria-label={`In pack ${resource.name}: ${count}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[16px] text-right text-[13px] leading-[18px] text-neutral-200">
          {count}
        </span>
      </BTChip>
    </BTTooltip>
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
    <BTTooltip
      tooltip={
        <>
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#b8d39b]">
            Start resources: {count} / {required}
          </div>
        </>
      }
    >
      <BTChip
        surface="flat"
        className="h-[24px] min-w-0 gap-[4px] border border-neutral-700/70 px-[4px]"
        aria-label={`${resource.name} start resources: ${count} of ${required}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[34px] text-right text-[13px] leading-[18px] text-neutral-200">
          {count}/{required}
        </span>
      </BTChip>
    </BTTooltip>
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
      className={`mb-[6px] flex h-[30px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[4px] ${className}`}
    >
      <span className="flex min-w-0 items-center gap-[12px]">
        <span className={`${TEXT_CLASS} truncate`}>{children}</span>
      </span>
      {right ? <span className="shrink-0">{right}</span> : null}
    </div>
  );
}

export default function KeepReforgePanel() {
  const playerRealm = usePlayerRealm();
  const propertyOptions = useMemo(
    () => getPropertyOptions(playerRealm),
    [playerRealm],
  );
  const useMock =
    new URLSearchParams(window.location.search).get("mock") === "1";
  const [tab, setTab] = useState<ReforgeTab>("inventory");
  const [state, setState] = useState<KeepReforgeState | null>(
    useMock ? MOCK_STATE : null,
  );
  const [selectedItemId, setSelectedItemId] = useState<string>("");
  const [selectedOrderId, setSelectedOrderId] = useState<string>(
    useMock ? MOCK_STATE.orders[0]?.orderId || "" : "",
  );
  const [stats, setStats] = useState<KeepReforgeStatLine[]>([]);
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);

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
  const isSelectedOrderInProgress =
    selectedOrder?.status === KeepReforgeOrderStatus.InProgress;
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
            : state.keep.isExposed === false && isSelectedOrderInProgress
              ? "Only an Exposed keep accepts resources after reforging has started."
              : !isAwaitingResources
                ? "This order already has its frontier resources."
                : "This order is not accepting resources.";
  const startDisabledReason = !selectedOrder
    ? "Select a forge order."
    : busy
      ? "The forge is already working."
      : !selectedOrderAtCurrentKeep
        ? `Travel to ${selectedOrder.keepName} to start this reforge.`
        : state?.keep?.isExposed === false
          ? "This reforge can only be started while the keep is Exposed."
          : "Start crafting the reforge once all resources are in.";
  const utilityBudget = canEditStats
    ? (selectedOrder?.originalUtility ?? Number(selectedItem?.utility || 0))
    : 0;
  const visibleStats = canEditStats ? stats : [];
  const rawUsedUtility = visibleStats.reduce(
    (sum, line) => sum + statUtility(line),
    0,
  );
  // The server stores each item's utility budget floored to one decimal (e.g.
  // an item worth 51.3333 becomes a 51.30 budget). Floor the spent utility the
  // same way so re-selecting the item's original stats reads as exactly on
  // budget instead of a fraction over.
  const usedUtility = Math.floor(rawUsedUtility * 10) / 10;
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

  // The status line reports on one draft against one selection. Editing either
  // makes that report stale, so it is dropped along with the change.
  const selectItem = (objectId: string) => {
    setMessage("");
    setSelectedItemId(objectId);
    setSelectedOrderId("");
  };

  const selectOrder = (orderId: string) => {
    setMessage("");
    setSelectedOrderId(orderId);
    setSelectedItemId("");
  };

  const changeTab = (next: ReforgeTab) => {
    setMessage("");
    setTab(next);
  };

  const addLine = () => {
    if (!canEditStats) return;
    if (stats.length >= (state?.maxLines || 10)) return;
    setMessage("");
    setStats([
      ...stats,
      { property: eProperty.Strength, value: 1, locked: false },
    ]);
  };

  const updateLine = (index: number, patch: Partial<KeepReforgeStatLine>) => {
    setMessage("");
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
    setMessage("");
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

      return startKeepReforge(order.orderId);
    }, "The crafter has started the reforge.");

  // Keep status, cook time, the carried frontier resources and Refresh ride
  // alongside the sub-tabs so every tab can see them without spending panel
  // height on them. One reload feeds both lists, so it belongs to the whole
  // panel rather than to the inventory column.
  const headerCluster = (
    <div className="ml-auto flex min-w-0 shrink items-center gap-[8px]">
      <div className="min-w-0 max-w-[150px] text-right">
        <div className="ysabeauBold truncate text-[14px] leading-[16px] text-btgold">
          {state?.keep?.name || "No Friendly Keep"}
        </div>
        {intel && (
          <div className="truncate text-[12px] leading-[13px] text-neutral-400">
            {intelLabel}
            {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
          </div>
        )}
      </div>
      <CookTimeBadge state={state} selectedOrder={selectedOrder} />
      <BTContentWell
        surface="embedded"
        className="flex h-[30px] shrink-0 items-center gap-[5px] border border-neutral-700/70 bg-black/30 px-[6px]"
      >
        {FRONTIER_RESOURCES.map((resource) => (
          <ResourceCountChip
            key={`pack-${resource.key}`}
            resource={resource}
            count={carriedResources?.[resource.key] ?? 0}
            carriedTotal={carriedResources?.total ?? 0}
            carriedCap={carriedResourceTotalCap}
          />
        ))}
      </BTContentWell>
      <BTIconTextButton
        disabled={busy}
        height={30}
        tooltip="Reload your inventory and the keep's forge orders."
        tooltipPlacement="bottom"
        className="w-[110px] shrink-0"
        icon={<FaSyncAlt className={busy ? "animate-spin" : ""} />}
        onClick={() => load()}
      >
        Refresh
      </BTIconTextButton>
    </div>
  );

  const inventoryTab = (
    <div className="grid h-full grid-cols-[286px_minmax(0,1fr)] gap-[8px]">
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
          className="custom-scrollbar min-h-0 flex-1 overflow-y-auto border border-neutral-700/60 bg-black/20 p-[8px]"
        >
          {(state?.items || []).map((item) => {
            const selected = selectedItemId === item.objectId;
            return (
              <BTListRowButton
                key={item.objectId}
                surface="embedded"
                selected={selected}
                className="mb-[4px] h-[52px] gap-[10px] border border-neutral-700/50 p-[6px]"
                onClick={() => selectItem(item.objectId)}
              >
                <div className="relative flex h-[38px] w-[38px] shrink-0 items-center justify-center bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]">
                  <div
                    className="h-[36px] w-[36px]"
                    style={itemIconStyle(item.model, 36)}
                  />
                </div>
                <span className="min-w-0 flex-1">
                  <span className="ysabeauBold block truncate text-[14px] leading-[18px] text-neutral-100">
                    {item.count > 1 ? `${item.name} x${item.count}` : item.name}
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
            <BTEmptyState className="flex h-full flex-col justify-center gap-[10px]">
              <span>No eligible weapons, armor, or instruments.</span>
            </BTEmptyState>
          )}
        </BTContentWell>
      </BTPanel>

      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        {!isAwaitingResources && (
          <div className="mb-[6px] shrink-0 border-b border-neutral-700/50 pb-[6px]">
            <SectionHeader
              right={
                <span className={`${TEXT_CLASS} leading-none`}>
                  {canEditStats
                    ? `${usedUtility.toFixed(2)} / ${utilityBudget.toFixed(2)}`
                    : "Locked"}
                </span>
              }
            >
              Stat Assignments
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
              className={`${TEXT_CLASS} mt-[5px] flex h-[18px] items-center justify-between`}
            >
              <span>
                {canEditStats
                  ? `${visibleStats.length} / ${state?.maxLines || 10} lines`
                  : "Stats locked"}
              </span>
              <span className={overBudget ? "text-red-400" : "text-[#b8d39b]"}>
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
            className="min-h-0 flex-1 px-[14px] py-[12px]"
          >
            <div className="mb-[10px] border-b border-neutral-700/50 pb-[7px]">
              <div className="ysabeauBold truncate text-[14px] text-neutral-100">
                Gathering resources for {selectedOrder.itemName}
              </div>
              <div className="truncate text-sm leading-[15px] text-neutral-400">
                Add all three frontier resources to move the order to a crafter.
              </div>
            </div>
            <div className="mb-[10px] grid grid-cols-3 gap-[7px]">
              {FRONTIER_RESOURCES.map((resource) => (
                <ResourceRequirementChip
                  key={`selected-${resource.key}`}
                  resource={resource}
                  count={selectedOrder[`${resource.key}ResourcesStored`]}
                  required={selectedOrder[`${resource.key}ResourcesRequired`]}
                />
              ))}
            </div>
            <div className="text-sm leading-[17px] text-neutral-400">
              Stats stay hidden until the reforge is complete. The Help tab
              lists every step of the gathering run.
            </div>
          </BTContentWell>
        ) : (
          <>
            <div
              className={`mb-[2px] grid shrink-0 ${STAT_GRID} gap-[6px] text-center text-[13px] text-neutral-400`}
            >
              <div>#</div>
              <div className="pl-[10px] text-left">Stat</div>
              <div>Value</div>
              <div>Util</div>
              <div />
              <div>Lock</div>
            </div>

            <div className="custom-scrollbar min-h-0 flex-1 overflow-y-scroll">
              {visibleStats.map((line, index) => (
                <BTListRow
                  key={`${line.property}-${index}`}
                  surface="embedded"
                  className={`mb-[5px] grid h-[36px] ${STAT_GRID} gap-[6px] border-0 bg-transparent p-0`}
                >
                  <div className="bt-field flex items-center justify-center px-0 text-neutral-300">
                    {index + 1}
                  </div>
                  <BTSelect
                    ariaLabel="Stat"
                    className="bt-field px-[8px]"
                    menuClassName="min-w-[190px]"
                    value={line.property}
                    options={withCurrentProperty(
                      propertyOptions,
                      line.property,
                    ).map((property) => ({
                      value: property.name,
                      label: property.value,
                    }))}
                    disabled={!canEditStats || !!line.locked}
                    onChange={(property) => updateLine(index, { property })}
                  />
                  <BTTextField
                    className="bt-field w-full px-[6px] text-center"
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
                  <div className="bt-field flex items-center justify-center px-0">
                    <span className="ysabeauBold text-[15px] text-neutral-200">
                      {statUtility(line).toFixed(2)}
                    </span>
                  </div>
                  <BTTooltip tooltip="Remove stat">
                    <span className="grid">
                      <button
                        aria-label="Remove stat"
                        type="button"
                        className="flex h-[34px] w-full items-center justify-center border border-neutral-700/70 bg-black/40 transition-colors hover:border-red-500/60 disabled:cursor-not-allowed disabled:opacity-40"
                        disabled={!canEditStats || !!line.locked}
                        onClick={() => removeLine(index)}
                      >
                        <img
                          src="/client/ui/destroy.webp"
                          alt="Remove stat"
                          draggable={false}
                          className="h-[20px] w-[20px] shrink-0 object-contain"
                        />
                      </button>
                    </span>
                  </BTTooltip>
                  <div className="flex h-[34px] items-center justify-center border border-neutral-700/70 bg-black/40">
                    <DAoCCheckbox
                      checked={!!line.locked}
                      disabled={!canEditStats}
                      onToggled={(toggled) =>
                        updateLine(index, { locked: toggled })
                      }
                    >
                      <span className="sr-only">Lock stat</span>
                    </DAoCCheckbox>
                  </div>
                </BTListRow>
              ))}
              {visibleStats.length === 0 && (
                <BTEmptyState className="h-full">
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
            className="mt-[8px] h-[46px] shrink-0 border border-neutral-700/60 bg-black/25 px-[10px] py-[4px]"
          >
            {/* TEXT_CLASS carries text-base's 24px line-height; pin the row so
                the description line below it isn't pushed into the well edge. */}
            <div className="flex h-[19px] items-center justify-between gap-[10px] leading-[19px]">
              <span
                className={`${TEXT_CLASS} min-w-0 truncate text-[14px] leading-[19px]`}
              >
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
            </div>
            <div className="truncate text-sm leading-[16px] text-neutral-400">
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
          </BTContentWell>
        )}

        {!isAwaitingResources && (
          <div className="mt-[8px] grid h-[32px] shrink-0 grid-cols-4 gap-[6px]">
            <BTTextButton
              fullWidth
              tooltip="Validate the stat assignments before placing or saving."
              disabled={busy || !canCheckStats}
              onClick={() => preview()}
            >
              Check
            </BTTextButton>
            <BTTextButton
              fullWidth
              tooltip="Add another stat line to the pattern."
              disabled={busy || !canEditStats}
              onClick={() => addLine()}
            >
              Add
            </BTTextButton>
            <BTTextButton
              fullWidth
              tooltip="Place the selected item into the forge with this stat assignments."
              disabled={busy || !selectedItem}
              onClick={() => createOrder()}
            >
              Place
            </BTTextButton>
            <BTTextButton
              fullWidth
              tooltip="Save the final stat assignments to this forge order."
              disabled={busy || !selectedOrder?.canEditStats}
              onClick={() => updateOrder()}
            >
              Save
            </BTTextButton>
          </div>
        )}
      </BTPanel>
    </div>
  );

  const forgeTab = (
    <div className="grid h-full grid-cols-[minmax(0,1fr)_212px] gap-[8px]">
      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        <SectionHeader
          right={
            <BTChip
              surface="flat"
              tone="highlight"
              className="ysabeauBold h-[24px] border border-neutral-700/70 px-[8px] text-[13px] text-btgold"
            >
              {crafterBountyReward} BP craft
            </BTChip>
          }
        >
          Items in Forge
        </SectionHeader>
        <BTContentWell
          surface="embedded"
          className="custom-scrollbar min-h-0 flex-1 overflow-y-auto border border-neutral-700/60 bg-black/20 p-[8px]"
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
                className="mb-[6px] grid h-[74px] grid-cols-[36px_1fr] gap-[8px] border border-neutral-700/50 p-[7px]"
                onClick={() => selectOrder(order.orderId)}
              >
                <div className="relative flex h-[36px] w-[36px] shrink-0 items-center justify-center bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]">
                  <div
                    className="h-[34px] w-[34px]"
                    style={
                      useMock
                        ? undefined
                        : {
                            background: getItemImageUrl2(
                              order.itemModel,
                              34 / 32,
                            ),
                          }
                    }
                  />
                </div>
                <span className="min-w-0">
                  <BTTooltip tooltip={order.itemName}>
                    <span className="ysabeauBold line-clamp-1 block h-[19px] overflow-hidden text-[14px] leading-[19px] text-neutral-100">
                      {order.itemName}
                    </span>
                  </BTTooltip>
                  <span className="flex h-[16px] min-w-0 items-center justify-between gap-[8px]">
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
                  <span className="mt-[4px] flex h-[24px] items-center gap-[5px]">
                    {FRONTIER_RESOURCES.map((resource) => (
                      <ResourceRequirementChip
                        key={`${order.orderId}-${resource.key}`}
                        resource={resource}
                        count={order[`${resource.key}ResourcesStored`]}
                        required={order[`${resource.key}ResourcesRequired`]}
                      />
                    ))}
                    <div className="ml-auto h-[10px] w-[60px] overflow-hidden border border-neutral-700/70 bg-black/50">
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
            <BTEmptyState className="h-full">
              No public orders at this keep.
            </BTEmptyState>
          )}
        </BTContentWell>
      </BTPanel>

      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        <SectionHeader>Selected Order</SectionHeader>
        <BTContentWell
          surface="embedded"
          className="h-[70px] shrink-0 border border-neutral-700/70 bg-black/25 px-[10px] py-[6px]"
        >
          <div className={`${TEXT_CLASS} truncate`}>
            {formatStatusName(selectedOrder?.statusName) || "No order selected"}
          </div>
          {selectedOrder && (
            <div className="mt-[3px] line-clamp-2 text-sm leading-[16px] text-neutral-400">
              {selectedOrder.crafterSignature ||
                `${selectedOrder.requiredCraftSkillName} keep reforge`}
            </div>
          )}
        </BTContentWell>

        <div className="mt-auto grid shrink-0 gap-[6px] pt-[8px]">
          <BTTextButton
            fullWidth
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
          </BTTextButton>
          <BTTextButton
            fullWidth
            disabled={busy || !selectedOrder?.canStart}
            tooltip={startDisabledReason}
            onClick={() => selectedOrder && startSelectedOrder(selectedOrder)}
          >
            Start
          </BTTextButton>
          <BTTextButton
            fullWidth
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
          </BTTextButton>
          <BTTextButton
            fullWidth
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
          </BTTextButton>
        </div>
      </BTPanel>
    </div>
  );

  const helpTab = (
    <BTPanel variant="embedded" className={PANEL_CLASSES}>
      <SectionHeader>How Keep Reforging Works</SectionHeader>
      <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto pr-[4px]">
        <div className="mx-auto flex max-w-[620px] flex-col gap-[3px]">
          {HELP_STEPS.map((step, index) => (
            <BTListRow
              key={step}
              surface="embedded"
              className="grid h-auto grid-cols-[24px_1fr] items-center gap-[8px] px-[8px] py-[3px]"
            >
              <span className="flex h-[20px] w-[20px] items-center justify-center border border-neutral-700/70 bg-black/50 text-[13px] text-btgold">
                {index + 1}
              </span>
              <span className="text-left text-[14px] leading-[17px] text-neutral-300">
                {step}
              </span>
            </BTListRow>
          ))}
          <div className="mt-[5px] text-center text-sm leading-[16px] text-neutral-400">
            An order's final stats stay hidden until its reforge completes.
          </div>
        </div>
      </div>
    </BTPanel>
  );

  return (
    <div className="ysabeau flex h-full w-full flex-col overflow-hidden px-[12px] pb-[6px] pt-[10px] text-neutral-300">
      <div className="mb-[8px] flex h-[34px] shrink-0 items-center gap-[10px]">
        <BTTabsN
          bare
          className="keep-reforge-tabs ysabeauBold shrink-0"
          value={tab}
          onValueChange={(next) => changeTab(next as ReforgeTab)}
          tabs={[
            { value: "inventory", label: "Your Items" },
            { value: "forge", label: "Items in Forge" },
            { value: "help", label: "Help" },
          ]}
        />
        {headerCluster}
      </div>
      <div className="min-h-0 flex-1">
        {tab === "inventory" && inventoryTab}
        {tab === "forge" && forgeTab}
        {tab === "help" && helpTab}
      </div>
      <div className="mt-[4px] h-[15px] shrink-0 truncate text-[13px] leading-[15px] text-neutral-200">
        {message}
      </div>
    </div>
  );
}
