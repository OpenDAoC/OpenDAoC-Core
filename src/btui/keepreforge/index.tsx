import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  WindowType,
  eProperty,
  getCraftSkillName,
  getItemImageUrl,
  getPropertyName,
} from "../../util";
import propertyData from "../../data/property_data.json";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useIconVersion } from "../hooks/useIconVersion";
import InventoryItemList from "../inventory/InventoryItemList";
import {
  KeepReforgeOrder,
  KeepReforgeStatLine,
  KeepReforgeState,
  cancelKeepReforge,
  claimKeepReforge,
  createKeepReforge,
  depositKeepReforgeMaterials,
  getKeepReforgeState,
  previewKeepReforge,
  startKeepReforge,
  updateKeepReforge,
} from "../api/keepReforge";
import { InventoryItem } from "../auctionhouse";

const SIZE = {
  Width: 890,
  Height: 620,
};

const PANEL_CLASSES =
  "h-full overflow-hidden border border-[#4a4540]/65 bg-black/35 shadow-[inset_0_0_18px_rgba(0,0,0,0.72)]";
const ROW_CLASSES =
  "border border-[#393633]/70 bg-black/30 hover:border-[#5d5850]/70 hover:bg-black/40";
const SELECTED_ROW_CLASSES =
  "border-[#5f6f55]/70 bg-[#1d221b]/45 shadow-[inset_3px_0_0_rgba(126,151,108,0.72),inset_0_0_14px_rgba(0,0,0,0.55)]";
const ACTION_CLASSES =
  "h-[28px] border border-[#53504b]/80 bg-black/45 px-[8px] text-[12px] text-neutral-200 shadow-[inset_0_1px_0_rgba(255,255,255,0.05)] hover:border-neutral-300 hover:bg-[#1d1c1a] disabled:cursor-not-allowed disabled:border-[#34322f]/80 disabled:text-neutral-500 disabled:hover:bg-black/45";
const FIELD_CLASSES =
  "h-[28px] border border-[#4a4540]/80 bg-black/70 text-[12px] text-white outline-none focus:border-[#7e976c]/80";

const PROPERTY_OPTIONS = (
  propertyData as Array<{ name: number; value: string }>
)
  .filter(({ name }) => {
    return (
      (name >= eProperty.Stat_First && name <= eProperty.Stat_Last) ||
      name === eProperty.MaxMana ||
      name === eProperty.MaxHealth ||
      (name >= eProperty.Resist_First && name <= eProperty.Resist_Last) ||
      (name >= eProperty.Skill_First && name <= eProperty.Skill_Last)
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
      status: 3,
      statusName: "InProgress",
      crafterName: "Edrin",
      crafterSignature: "Reforged at Dun Crauchon by Edrin",
      secondsRemaining: 1260,
      isMine: true,
      canDeposit: false,
      canStart: false,
      canClaim: false,
      canCancel: false,
      stats: [
        { property: eProperty.Strength, value: 21 },
        { property: eProperty.Constitution, value: 21 },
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

function statUtility(line: KeepReforgeStatLine) {
  const property = line.property;
  const value = Number(line.value) || 0;
  if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last) {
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
  return 0;
}

function getItemStats(item?: InventoryItem | null): KeepReforgeStatLine[] {
  if (!item) return [];
  const stats: KeepReforgeStatLine[] = [];
  for (let i = 1; i <= 10; i += 1) {
    const property = Number((item as any)[`bonus${i}Type`] || 0);
    const value = Number((item as any)[`bonus${i}`] || 0);
    if (property > 0 && value > 0) stats.push({ property, value });
  }
  return stats;
}

function itemIconStyle(model?: number) {
  const background = getItemImageUrl(model, true);
  return background ? { background } : undefined;
}

function ActionButton({
  children,
  disabled,
  onClick,
  className = "",
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick: () => void;
  className?: string;
}) {
  return (
    <button
      className={`${ACTION_CLASSES} ${className}`}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </button>
  );
}

export default function KeepReforgeWindow() {
  const { authStatus, playerInfo } = usePlayerInfo();
  const { iconVersion } = useIconVersion();
  const useMock =
    new URLSearchParams(window.location.search).get("mock") === "1";
  const [state, setState] = useState<KeepReforgeState | null>(
    useMock ? MOCK_STATE : null,
  );
  const [selectedItemId, setSelectedItemId] = useState<string>(
    useMock ? MOCK_STATE.items[0]?.objectId || "" : "",
  );
  const [selectedOrderId, setSelectedOrderId] = useState<string>("");
  const [stats, setStats] = useState<KeepReforgeStatLine[]>([
    { property: eProperty.Strength, value: 21 },
    { property: eProperty.Constitution, value: 21 },
    { property: eProperty.Resist_Body, value: 7 },
    { property: eProperty.MaxHealth, value: 40 },
  ]);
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

  const utilityBudget =
    selectedItem?.utility ?? selectedOrder?.originalUtility ?? 0;
  const hasSelection = !!selectedItem || !!selectedOrder;
  const visibleStats = hasSelection ? stats : [];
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
  const materialPercent = selectedOrder
    ? Math.min(
        100,
        Math.max(
          0,
          (selectedOrder.materialsDeposited /
            Math.max(1, selectedOrder.materialsRequired)) *
            100,
        ),
      )
    : 0;
  const intel = state?.keep?.reforgeIntel;
  const intelLabel = intel
    ? `${intel.activeOrderCount} forge ${intel.activeOrderCount === 1 ? "order" : "orders"}`
    : "";
  const nextCompletionLabel =
    intel?.nextCompletionSeconds && intel.nextCompletionSeconds > 0
      ? `next ${secondsToLabel(intel.nextCompletionSeconds)}`
      : "";
  const crafterBountyReward = state?.crafterBountyReward ?? 250;

  const load = async () => {
    if (useMock) return;
    try {
      const response = await getKeepReforgeState();
      setState(response);
      if (!selectedItemId && response.items?.[0]) {
        setSelectedItemId(response.items[0].objectId);
        setStats(
          getItemStats(response.items[0]).slice(0, response.maxLines || 10),
        );
      }
      if (!selectedOrderId && response.orders?.[0]) {
        setSelectedOrderId(response.orders[0].orderId);
      }
    } catch (error) {
      setMessage(`Could not load keep reforge data: ${String(error)}`);
    }
  };

  useEffect(() => {
    load();
    const timer = window.setInterval(load, 30000);
    return () => window.clearInterval(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    if (selectedItem) {
      const currentStats = getItemStats(selectedItem);
      if (currentStats.length > 0) {
        setStats(currentStats.slice(0, state?.maxLines || 10));
      }
    }
  }, [selectedItemId]);

  useEffect(() => {
    if (selectedOrder) {
      setStats(selectedOrder.stats || []);
    }
  }, [selectedOrderId]);

  const runAction = async (action: () => Promise<any>, success: string) => {
    setBusy(true);
    setMessage("");
    try {
      const response = useMock ? { success: true } : await action();
      if (!response?.success) {
        setMessage(response?.error || "The keep forge refused the request.");
      } else {
        setMessage(success);
        await load();
      }
    } catch (error) {
      setMessage(String(error));
    } finally {
      setBusy(false);
    }
  };

  const addLine = () => {
    if (!hasSelection) return;
    if (stats.length >= (state?.maxLines || 10)) return;
    setStats([...stats, { property: eProperty.Strength, value: 1 }]);
  };

  const updateLine = (index: number, patch: Partial<KeepReforgeStatLine>) => {
    setStats(
      stats.map((line, i) => (i === index ? { ...line, ...patch } : line)),
    );
  };

  const removeLine = (index: number) => {
    setStats(stats.filter((_, i) => i !== index));
  };

  const preview = () => {
    if (!selectedItem) return;
    runAction(
      () => previewKeepReforge(selectedItem.objectId, stats),
      "The stat plan is valid.",
    );
  };

  const createOrder = () => {
    if (!selectedItem) return;
    runAction(
      () => createKeepReforge(selectedItem.objectId, stats),
      "The item has been placed into the keep forge.",
    );
  };

  const updateOrder = () => {
    if (!selectedOrder) return;
    runAction(
      () => updateKeepReforge(selectedOrder.orderId, stats),
      "The reforge pattern has been updated.",
    );
  };

  const orderAction = (
    order: KeepReforgeOrder,
    action: (orderId: string) => Promise<any>,
    success: string,
  ) => runAction(() => action(order.orderId), success);

  const content = (
    <div className="h-full w-full select-none overflow-hidden pl-[16px] pr-[24px] pt-[36px] pb-[20px] text-[13px] text-white">
      <div className="mb-[8px] flex h-[28px] items-center justify-between">
        <div className="shrink-0 text-[18px] font-bold text-daoc-yellow">
          Keep Reforge
        </div>
        <div className="min-w-0 max-w-[310px] text-right text-[12px] text-daoc-gray">
          <div className="truncate">
            {state?.keep ? state.keep.name : "Stand near a friendly keep"}
          </div>
          {intel && (
            <div className="truncate text-[11px] text-neutral-400">
              {intelLabel}
              {nextCompletionLabel ? `, ${nextCompletionLabel}` : ""}
            </div>
          )}
        </div>
      </div>

      <div className="grid h-[500px] grid-cols-[230px_360px_1fr] gap-[8px]">
        <div className={`${PANEL_CLASSES} p-[8px]`}>
          <div className="mb-[6px] h-[18px] text-neutral-200">Inventory</div>
          <div className="h-[428px] overflow-y-auto pr-[4px]">
            <InventoryItemList
              items={state?.items || []}
              selectedIds={selectedItemId ? [selectedItemId] : []}
              iconVersion={iconVersion}
              playerLevel={playerInfo?.level || 1}
              sortBy="level"
              onToggleItem={(item) => {
                setSelectedItemId(item.objectId);
                setSelectedOrderId("");
              }}
              selectedClassName={`${SELECTED_ROW_CLASSES} text-white`}
              hoverClassName="hover:border-[#5d5850]/70 hover:bg-black/40"
              renderSubtitle={(item) => (
                <>
                  L{item.level || 0} - Utility{" "}
                  {Number(item.utility || 0).toFixed(2)}
                </>
              )}
            />
            {(state?.items || []).length === 0 && (
              <div className="pt-[12px] text-daoc-gray">
                No eligible backpack items.
              </div>
            )}
          </div>
          <ActionButton disabled={busy} className="w-full" onClick={load}>
            Refresh
          </ActionButton>
        </div>

        <div className={`${PANEL_CLASSES} p-[8px]`}>
          <div className="mb-[7px] border border-[#34322f]/80 bg-black/25 px-[8px] py-[6px]">
            <div className="mb-[5px] flex h-[18px] items-center justify-between">
              <span className="text-[13px] text-neutral-200">Stat Pattern</span>
              <span
                className={`text-[12px] ${
                  overBudget ? "text-daoc-red" : "text-daoc-green"
                }`}
              >
                {usedUtility.toFixed(2)} / {utilityBudget.toFixed(2)}
              </span>
            </div>
            <div className="h-[12px] border border-[#34322f] bg-black/65 p-[1px]">
              <div
                className={`h-full ${
                  overBudget ? "bg-[#7f2d2d]" : "bg-[#4f6845]"
                }`}
                style={{ width: `${utilityPercent}%` }}
              />
            </div>
            <div className="mt-[5px] flex h-[14px] items-center justify-between text-[10px] text-daoc-gray">
              <span>
                {visibleStats.length}/{state?.maxLines || 10} lines
              </span>
              <span className={overBudget ? "text-daoc-red" : ""}>
                {Math.abs(remainingUtility).toFixed(2)}{" "}
                {overBudget ? "over" : "remain"}
              </span>
            </div>
          </div>

          <div className="mb-[5px] grid grid-cols-[24px_1fr_56px_45px_24px] gap-[4px] px-[3px] text-[10px] text-daoc-gray">
            <div />
            <div>Stat</div>
            <div className="text-right">Value</div>
            <div className="text-right">Util</div>
            <div />
          </div>

          <div className="h-[267px] overflow-y-auto pr-[3px]">
            {visibleStats.map((line, index) => (
              <div
                key={`${line.property}-${index}`}
                className="mb-[5px] grid h-[36px] grid-cols-[24px_1fr_56px_45px_24px] gap-[4px] border border-[#34322f]/80 bg-black/25 px-[3px] py-[3px]"
              >
                <div className="flex h-[28px] items-center justify-center border border-[#34322f]/80 bg-black/45 text-[11px] text-daoc-gray">
                  {index + 1}
                </div>
                <select
                  className={`${FIELD_CLASSES} min-w-0 px-[5px]`}
                  value={line.property}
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
                  className={`${FIELD_CLASSES} px-[5px] text-right`}
                  type="number"
                  value={line.value}
                  onChange={(event) =>
                    updateLine(index, { value: Number(event.target.value) })
                  }
                />
                <div className="flex h-[28px] items-center justify-end border border-[#34322f]/80 bg-black/35 pr-[4px] text-[11px] text-daoc-gray">
                  {statUtility(line).toFixed(2)}
                </div>
                <button
                  className="h-[28px] w-[24px] border border-[#4a4540]/80 bg-black/45 text-[12px] text-neutral-400 hover:border-neutral-300 hover:text-white"
                  onClick={() => removeLine(index)}
                >
                  X
                </button>
              </div>
            ))}
            {visibleStats.length === 0 && (
              <div className="flex h-full items-center justify-center text-center text-[12px] text-daoc-gray">
                Select an item or order to begin a pattern.
              </div>
            )}
          </div>

          <div className="mb-[7px] grid h-[42px] grid-cols-[1fr_74px] gap-[8px] border border-[#34322f]/80 bg-black/30 px-[8px] py-[5px] text-[12px] text-daoc-gray">
            <div className="min-w-0">
              <div className="truncate text-neutral-200">
                {selectedItem?.name ||
                  selectedOrder?.itemName ||
                  "No selection"}
              </div>
              <div className="truncate">
                {visibleStats[0]
                  ? `${getPropertyName(visibleStats[0].property)} leads the pattern`
                  : "Choose stats up to the item utility"}
              </div>
            </div>
            <div className="text-right">
              <div
                className={overBudget ? "text-daoc-red" : "text-neutral-200"}
              >
                {remainingUtility.toFixed(2)}
              </div>
              <div>remain</div>
            </div>
          </div>

          <div className="mb-[7px] h-[18px] truncate text-[12px] text-daoc-gray">
            {selectedItem
              ? `${getCraftSkillName(selectedOrder?.requiredCraftSkill || 1)} work starts after same-keep materials.`
              : selectedOrder
                ? `${selectedOrder.requiredCraftSkillName}, local ${selectedOrder.requiredMaterialName}.`
                : "Select an item or order."}
          </div>

          <div className="grid h-[32px] grid-cols-4 gap-[6px]">
            <ActionButton disabled={busy || !selectedItem} onClick={preview}>
              Check
            </ActionButton>
            <ActionButton disabled={busy || !hasSelection} onClick={addLine}>
              Add
            </ActionButton>
            <ActionButton
              disabled={busy || !selectedItem}
              onClick={createOrder}
            >
              Place
            </ActionButton>
            <ActionButton
              disabled={busy || !selectedOrder?.isMine}
              onClick={updateOrder}
            >
              Update
            </ActionButton>
          </div>
        </div>

        <div className={`${PANEL_CLASSES} p-[8px]`}>
          <div className="mb-[6px] flex h-[18px] items-center justify-between text-neutral-200">
            <span>Public Reforge Board</span>
            <span className="text-[11px] text-daoc-gray">
              {crafterBountyReward} BP craft
            </span>
          </div>
          <div className="h-[363px] overflow-y-auto pr-[4px]">
            {(state?.orders || []).map((order) => (
              <button
                key={order.orderId}
                className={`mb-[6px] w-full p-[6px] text-left ${ROW_CLASSES} ${
                  selectedOrderId === order.orderId ? SELECTED_ROW_CLASSES : ""
                }`}
                onClick={() => {
                  setSelectedOrderId(order.orderId);
                  setSelectedItemId("");
                }}
              >
                <div className="flex items-start gap-[7px]">
                  <span
                    className="slot mt-[2px] block h-[32px] w-[32px] shrink-0"
                    style={itemIconStyle(order.itemModel)}
                  />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-[12px] text-white">
                      {order.itemName}
                    </span>
                    <span className="block text-[11px] text-daoc-gray">
                      {order.ownerName} - {order.statusName}
                      {order.secondsRemaining > 0
                        ? `, ${secondsToLabel(order.secondsRemaining)}`
                        : ""}
                    </span>
                    {order.crafterName && (
                      <span className="block truncate text-[11px] text-neutral-400">
                        by {order.crafterName}
                      </span>
                    )}
                    <span className="block text-[11px] text-daoc-gray">
                      {order.materialsDeposited}/{order.materialsRequired}{" "}
                      {order.requiredMaterialName}
                    </span>
                    <span className="mt-[5px] block h-[5px] border border-[#34322f] bg-black/55">
                      <span
                        className="block h-full bg-[#5f6f55]"
                        style={{
                          width: `${Math.min(
                            100,
                            Math.max(
                              0,
                              (order.materialsDeposited /
                                Math.max(1, order.materialsRequired)) *
                                100,
                            ),
                          )}%`,
                        }}
                      />
                    </span>
                  </span>
                </div>
              </button>
            ))}
            {(state?.orders || []).length === 0 && (
              <div className="pt-[12px] text-daoc-gray">
                No public orders at this keep.
              </div>
            )}
          </div>

          <div className="mb-[7px] grid h-[32px] grid-cols-[1fr_66px] gap-[8px] border border-[#34322f]/80 bg-black/25 px-[8px] py-[4px] text-[12px] text-daoc-gray">
            <div className="min-w-0">
              <div
                className={`truncate text-neutral-200 ${
                  selectedOrder ? "" : "pt-[4px] text-center"
                }`}
              >
                {selectedOrder?.statusName || "No order selected"}
              </div>
              {selectedOrder && (
                <div className="truncate text-[11px]">
                  {selectedOrder.crafterSignature ||
                    selectedOrder.requiredMaterialName}
                </div>
              )}
            </div>
            <div className="text-right text-neutral-200">
              {selectedOrder ? `${Math.round(materialPercent)}%` : ""}
            </div>
          </div>

          <div className="grid h-[58px] grid-cols-2 gap-[5px]">
            <ActionButton
              className="h-[26px]"
              disabled={busy || !selectedOrder?.canDeposit}
              onClick={() =>
                selectedOrder &&
                orderAction(
                  selectedOrder,
                  depositKeepReforgeMaterials,
                  "Keep reforge materials deposited.",
                )
              }
            >
              Deposit
            </ActionButton>
            <ActionButton
              className="h-[26px]"
              disabled={busy || !selectedOrder?.canStart}
              onClick={() =>
                selectedOrder &&
                orderAction(
                  selectedOrder,
                  startKeepReforge,
                  "The crafter has started the reforge.",
                )
              }
            >
              Start
            </ActionButton>
            <ActionButton
              className="h-[26px]"
              disabled={busy || !selectedOrder?.canClaim}
              onClick={() =>
                selectedOrder &&
                orderAction(
                  selectedOrder,
                  claimKeepReforge,
                  "The reforged item has been claimed.",
                )
              }
            >
              Claim
            </ActionButton>
            <ActionButton
              className="h-[26px]"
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
          </div>
        </div>
      </div>

      <div className="mt-[8px] h-[22px] truncate text-[12px] text-daoc-yellow">
        {message ||
          (overBudget
            ? "The selected pattern exceeds the item utility."
            : `${remainingUtility.toFixed(2)} utility remains.`)}
      </div>
    </div>
  );

  if (useMock) {
    return (
      <div
        className={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px] overflow-hidden`}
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
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      {content}
    </BTUIWindow>
  );
}
