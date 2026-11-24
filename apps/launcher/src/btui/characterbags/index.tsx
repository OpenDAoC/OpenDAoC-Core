import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type MouseEvent as ReactMouseEvent,
} from "react";
import { FaLock } from "react-icons/fa";
import "../shared.css";
import "../components/tooltip.css";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import {
  BTMenuButton,
  BTMenuItemButton,
  BTMenuItems,
  BTSearchField,
  BTSegmented,
  BTTabsN,
  BTTextButton,
  BTTextField,
  BTTooltip,
  BTWindowShell,
} from "../design-system";
import { InventoryItem } from "../auctionhouse";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { useEquippedGear } from "../hooks/useEquippedGear";
import { getEquipCompareSlots } from "../hooks/useTooltipCompareItems";
import { useIconVersion } from "../hooks/useIconVersion";
import {
  destroyItem,
  equipItem,
  moveItemFromInventory,
  toggleItemLock,
  useItem,
} from "../api/inventory";
import { useVaultInventory } from "../../hooks/useVaultInventory";
import { DEFAULT_INVENTORY_SETTINGS } from "../inventory/inventorySettings";
import { useSelectionActions } from "./useSelectionActions";
import SelectionActionList from "./SelectionActionList";
import FormulaTooltip from "./FormulaTooltip";
import { useWindowSettings } from "../hooks/useWindowSettings";
import type { CharacterWindowSettings } from "../../models/config";
import { httpPost } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { WindowType, getItemImageUrl2, type IconVersion } from "../../util";
import { DRAG_THRESHOLD, ItemDragGhost, getSlotAtPoint } from "../inventory/itemDrag";
import {
  BACKPACK_COLUMNS,
  BACKPACK_SLOT_COUNT,
  DOLL_FIGURE,
  DOLL_HEIGHT,
  DOLL_LABEL_HEIGHT,
  DOLL_LARGE,
  DOLL_SLOTS,
  DOLL_SMALL,
  DOLL_WIDTH,
  FIRST_BACKPACK_SLOT,
  isBackpackSlot,
  isEquipSlot,
  placeholderModel,
  type DollSlot,
} from "./slots";
import PaperDollFigure from "./PaperDollFigure";
import TitlesTab from "./TitlesTab";
import BonusesTab from "./BonusesTab";

type CharacterTab = "equipment" | "bonuses" | "bags" | "vault" | "titles";
const TABS: CharacterTab[] = ["equipment", "bonuses", "bags", "vault", "titles"];

/** The containers the Vault tab shows beside the backpack: the vault pages. */
type BagsView = "personal" | "account1" | "account2";
const BAGS_VIEWS: { value: BagsView; label: string; first: number; count: number; columns: number }[] = [
  { value: "personal", label: "Vault", first: 110, count: 40, columns: 10 },
  { value: "account1", label: "Account 1", first: 2500, count: 100, columns: 10 },
  { value: "account2", label: "Account 2", first: 2600, count: 100, columns: 10 },
];

const SETTINGS_DEFAULTS: Required<CharacterWindowSettings> = {
  tab: "equipment",
  bagsView: "personal",
  bagsLayout: "grid",
  bagsSort: "bagSlot",
  bagsSortDirection: "asc",
  bagsVaultOpen: false,
  bagsSearchOpen: false,
};

/** The old Inventory window's Sort By choices, for the Bags window's rows. */
const BAGS_SORTS: { label: string; key: NonNullable<CharacterWindowSettings["bagsSort"]>; direction: "asc" | "desc" }[] = [
  { label: "Bag Slot", key: "bagSlot", direction: "asc" },
  { label: "Order Received", key: "orderReceived", direction: "asc" },
  { label: "Object Type", key: "objectType", direction: "asc" },
  { label: "A - Z", key: "name", direction: "asc" },
  { label: "Z - A", key: "name", direction: "desc" },
  { label: "Price ASC", key: "price", direction: "asc" },
  { label: "Price DESC", key: "price", direction: "desc" },
];

/** A drop target that destroys the item dropped on it (after the game's own confirmation). */
const DESTROY_SLOT = -2;

/**
 * The game's own item cursor. In game the bridge picks an item up on it, puts it
 * down, or drops what it holds into a slot, exactly as the native inventory's
 * clicks do (bridge_win.cpp HandleNativeCursorRequest); so an item clicked here
 * can be placed by clicking a slot of the native inventory, and the other way
 * round. The request travels the host's chat-link channel as reserved text.
 */
function nativeCursor(request: string): boolean {
  const host = (window as unknown as {
    btuiHost?: { insertChatLink?: (text: string, openDraft: boolean, requestId: number) => boolean };
  }).btuiHost;
  return !!host?.insertChatLink?.(`[btui:${request}]`, false, 0);
}

/** In game the game's own cursor carries items; elsewhere (no bridge) BTUI holds them itself. */
const hasGameCursor = () =>
  typeof (window as unknown as { btuiHost?: { insertChatLink?: unknown } }).btuiHost?.insertChatLink === "function";

import {
  useCharacterSheet,
  type CharacterSheet,
} from "./useCharacterSheet";

const SIZE = { Width: 980, Height: 612 };
// The Bags window fits its toolbar, the 5 backpack rows and the footer; it grows when the vault opens beside it.
const BAGS_HEIGHT = 296;
const BAGS_WITH_VAULT = { width: 844, height: 456 };
// Where the settings menu starts: frame, top padding, toolbar row and the menu gap.
const BAGS_MENU_TOP = 9 + 6 + 28 + 4;

/**
 * Each part of the window also opens on its own (its own BTUI window, route and
 * settings), at a size that fits just that part.
 */
export const CHARACTER_PARTS: Record<CharacterTab, { title: string; width: number; height: number; type: WindowType }> = {
  equipment: { title: "Equipment", width: 360, height: 580, type: WindowType.CharacterEquipment },
  bonuses: { title: "Bonuses", width: 920, height: 560, type: WindowType.CharacterBonuses },
  bags: { title: "Bags", width: 380, height: BAGS_HEIGHT, type: WindowType.CharacterStorage },
  vault: { title: "Vault", width: 840, height: 556, type: WindowType.CharacterVault },
  titles: { title: "Titles", width: 600, height: 520, type: WindowType.CharacterTitles },
};
const FRAME_BORDER = 9;
const CELL = 38;
const CELL_GAP = 4;
const DOUBLE_CLICK_MS = 450;

const SECTION_CLASS = "ysabeauBold text-base text-btgold";
const LABEL_CLASS = "text-[13px] leading-none uppercase text-neutral-400";

/** An item held on the cursor: picked up with a click, or being dragged. */
interface HeldItem {
  item: InventoryItem;
  from: number;
  dragging: boolean;
}

interface Press {
  item: InventoryItem;
  slot: number;
  x: number;
  y: number;
  /** The press started while this item was already held (a click-to-place). */
  wasHeld: boolean;
}

function SectionHeader({
  children,
  right,
}: {
  children: React.ReactNode;
  right?: React.ReactNode;
}) {
  return (
    <div className="mb-[6px] flex h-[28px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[2px]">
      <span className={`${SECTION_CLASS} truncate`}>{children}</span>
      {right ? <span className="shrink-0">{right}</span> : null}
    </div>
  );
}

function itemMatches(item: InventoryItem, query: string) {
  if (!query) return true;
  return item.name?.toLowerCase().includes(query);
}

interface CellProps {
  slot: number;
  size: number;
  item: InventoryItem | null | undefined;
  placeholder?: number;
  iconVersion: IconVersion;
  dimmed?: boolean;
  highlighted?: boolean;
  isDropTarget?: boolean;
  isSource?: boolean;
  canDrop?: boolean;
  playerLevel: number;
  compareItems?: InventoryItem[];
  showTooltip: boolean;
  onMouseDown: (event: ReactMouseEvent, slot: number, item: InventoryItem | null) => void;
  onContextMenu: (event: ReactMouseEvent, slot: number, item: InventoryItem | null) => void;
}

function ItemCell({
  slot,
  size,
  item,
  placeholder,
  iconVersion,
  dimmed,
  highlighted,
  isDropTarget,
  isSource,
  canDrop,
  playerLevel,
  compareItems,
  showTooltip,
  onMouseDown,
  onContextMenu,
}: CellProps) {
  const scale = (size - 4) / 32;
  const border = isDropTarget
    ? "border-yellow-300"
    : canDrop
      ? "border-yellow-600/70"
      : highlighted
        ? "border-yellow-500/70"
        : "border-neutral-700/90";
  const cell = (
    <div
      data-slot={slot}
      // Shift+click on a stack splits it here; elsewhere BTUIWindow takes Shift+press as a window drag.
      data-btui-shift-drag-surface={item && item.count > 1 ? "" : undefined}
      className={`relative shrink-0 border bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)] ${border} ${
        item ? "cursor-pointer hover:border-neutral-400" : ""
      }`}
      style={{ width: size, height: size }}
      onMouseDown={(event) => onMouseDown(event, slot, item ?? null)}
      onContextMenu={(event) => onContextMenu(event, slot, item ?? null)}
    >
      {item ? (
        <div
          className={`absolute left-[1px] top-[1px] ${isSource ? "opacity-30" : dimmed ? "opacity-25" : ""}`}
          style={{
            width: size - 4,
            height: size - 4,
            margin: 1,
            background: getItemImageUrl2(item.model, scale, iconVersion),
            backgroundRepeat: "no-repeat",
          }}
        />
      ) : placeholder != null ? (
        <div
          className="absolute left-[1px] top-[1px] opacity-20 grayscale"
          style={{
            width: size - 4,
            height: size - 4,
            margin: 1,
            background: getItemImageUrl2(placeholder, scale, iconVersion),
            backgroundRepeat: "no-repeat",
          }}
        />
      ) : null}
      {item && item.count > 1 && (
        <div className="pointer-events-none absolute bottom-[1px] right-[2px] text-[13px] leading-none text-white outlineText">
          {item.count}
        </div>
      )}
      {item?.isLocked && (
        <FaLock className="pointer-events-none absolute right-[2px] top-[2px] h-[10px] w-[10px] text-yellow-300 drop-shadow-[0_0_2px_rgba(0,0,0,1)]" />
      )}
    </div>
  );

  if (!item || !showTooltip) return cell;
  return (
    <OverlayItemTooltip
      item={item}
      playerLevel={playerLevel}
      compareItems={compareItems}
      showUnique
    >
      {cell}
    </OverlayItemTooltip>
  );
}

function StatRow({
  name,
  value,
  detail,
  tooltip,
  emphasis,
}: {
  name: string;
  value: React.ReactNode;
  detail?: React.ReactNode;
  tooltip?: React.ReactNode;
  emphasis?: boolean;
}) {
  const row = (
    <div className="grid h-[22px] grid-cols-[minmax(0,1fr)_44px_70px] items-center gap-x-2 px-[2px] text-left text-sm hover:bg-neutral-800/50">
      <span className={`truncate ${emphasis ? "text-white" : "text-neutral-300"}`}>
        {name}
      </span>
      <span className="text-right text-[15px] text-white">{value}</span>
      <span className="truncate text-right text-[13px] text-neutral-500">
        {detail}
      </span>
    </div>
  );
  return tooltip ? <BTTooltip tooltip={tooltip} placement="left">{row}</BTTooltip> : row;
}

function signed(value: number) {
  return value > 0 ? `+${value}` : `${value}`;
}

function AttributePanel({ sheet }: { sheet: CharacterSheet | null }) {
  return (
    <div className="flex min-h-0 flex-col">
      <SectionHeader>Attributes</SectionHeader>
      {(sheet?.attributes ?? []).map((a) => {
        const itemShown = Math.min(a.item, a.itemCap);
        const parts = [
          itemShown ? `${signed(itemShown)} item` : null,
          a.buff ? `${signed(a.buff)} buff` : null,
        ].filter(Boolean);
        return (
          <StatRow
            key={a.key}
            name={a.name}
            value={a.total}
            emphasis={a.manaStat}
            detail={parts.join(" ")}
            tooltip={
              <div className="text-[13px] leading-5">
                <div className="ysabeauBold text-white">{a.name}</div>
                <div>Base {a.baseValue}</div>
                <div>
                  Items {signed(itemShown)} (cap {a.itemCap})
                </div>
                {a.item > a.itemCap ? (
                  <div className="text-yellow-300">{a.item - a.itemCap} more on items is over the cap and does nothing</div>
                ) : null}
                <div>Buffs {signed(a.buff)}</div>
                {a.ability ? <div>Realm abilities {signed(a.ability)}</div> : null}
              </div>
            }
          />
        );
      })}
    </div>
  );
}

function ResistPanel({ sheet }: { sheet: CharacterSheet | null }) {
  return (
    <div className="flex min-h-0 flex-col">
      <SectionHeader>Resistances</SectionHeader>
      {(sheet?.resists ?? []).map((r) => {
        const itemShown = Math.min(r.item, r.itemCap);
        const parts = [
          itemShown ? `${signed(itemShown)} item` : null,
          r.buff ? `${signed(r.buff)} buff` : null,
        ].filter(Boolean);
        return (
          <StatRow
            key={r.key}
            name={r.name}
            value={`${r.total}%`}
            detail={parts.join(" ")}
            tooltip={
              <div className="text-[13px] leading-5">
                <div className="ysabeauBold text-white">{r.name}</div>
                <div>Items {signed(itemShown)}% (cap {r.itemCap}%)</div>
                {r.item > r.itemCap ? (
                  <div className="text-yellow-300">{r.item - r.itemCap}% more on items is over the cap and does nothing</div>
                ) : null}
                <div>Buffs {signed(r.buff)}%</div>
                {r.racial ? <div>Racial {signed(r.racial)}%</div> : null}
              </div>
            }
          />
        );
      })}
    </div>
  );
}

function CombatPanel({ sheet }: { sheet: CharacterSheet | null }) {
  const c = sheet?.combat;
  // [combat field, label, shown value]; the field also keys the row's formula tooltip.
  const rows: [string, string, React.ReactNode][] = c
    ? [
        ["maxHealth", "Hit points", c.maxHealth],
        ["maxMana", "Power", c.maxMana],
        ["armorFactor", "Armour factor", c.armorFactor],
        ["weaponSkill", "Weapon skill", c.weaponSkill || "-"],
        ["weaponDamage", "Weapon damage", c.weaponDamage ? c.weaponDamage.toFixed(1) : "-"],
        ["meleeSpeed", "Swing speed", c.meleeSpeed ? `${c.meleeSpeed.toFixed(1)}s` : "-"],
      ]
    : [];
  return (
    <div className="flex min-h-0 flex-col">
      <SectionHeader>Combat</SectionHeader>
      {rows.map(([key, name, value]) => {
        const formula = sheet?.combatFormulas?.[key];
        return (
          <StatRow
            key={key}
            name={name}
            value={value}
            tooltip={formula ? <FormulaTooltip name={name} value={value} formula={formula} /> : undefined}
          />
        );
      })}
    </div>
  );
}

function realmRank(level: number) {
  return `${Math.floor(level / 10) + 1}L${level % 10}`;
}

function CharacterBagsWindow({ only }: { only?: CharacterTab } = {}) {
  const { playerInfo, authStatus } = usePlayerInfo();
  const playerLevel = playerInfo?.level || 1;
  const { iconVersion } = useIconVersion();
  const { inventoryItems } = usePlayerInventory();
  const { gear } = useEquippedGear(true);
  const sheet = useCharacterSheet();
  const [weight, setWeight] = useState<{ inventoryWeight: number; maxCarryingCapacity: number } | null>(null);
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload?.payload;
    if (message?.Type === MessageType.PlayerMoneyWeight && message.Data) {
      setWeight({
        inventoryWeight: message.Data.inventoryWeight,
        maxCarryingCapacity: message.Data.maxCarryingCapacity,
      });
    }
  });

  const [query, setQuery] = useState("");
  const [settings, updateSettings] = useWindowSettings("characterSettings", SETTINGS_DEFAULTS);
  // A window showing one part never changes the combined window's remembered tab.
  const tab: CharacterTab =
    only ?? (TABS.includes(settings.tab as CharacterTab) ? (settings.tab as CharacterTab) : "equipment");
  const setTab = (next: CharacterTab) => {
    if (!only) updateSettings({ tab: next });
  };
  const part = only ? CHARACTER_PARTS[only] : null;
  // The Bags and Vault windows wear the old Inventory window's controls instead of the character masthead.
  const bagsChrome = only === "bags" || only === "vault";
  const bagsLayout = settings.bagsLayout === "rows" ? "rows" : "grid";
  // Compare Equipped is the old Inventory window's setting, shared with it.
  const [inventorySettings, updateInventorySettings] = useWindowSettings("inventorySettings", DEFAULT_INVENTORY_SETTINGS);
  const compareTooltips = inventorySettings.compareTooltips !== false;
  // Bags: the backpack alone (its V opens the vault beside it). Vault: the backpack and the chosen container.
  const bagsView: BagsView = BAGS_VIEWS.some((v) => v.value === settings.bagsView)
    ? (settings.bagsView as BagsView)
    : "personal";
  const containerShown = tab === "vault" || (only === "bags" && settings.bagsVaultOpen === true);
  const bagsConfig = BAGS_VIEWS.find((v) => v.value === bagsView)!;
  // The container is only read while the Bags tab shows it.
  const { vaultItems, isVaultLoading } = useVaultInventory(containerShown ? bagsView : null);
  const container = useMemo(() => {
    const bySlot: Record<number, InventoryItem> = {};
    if (!containerShown) return bySlot;
    for (const item of vaultItems) {
      if (typeof item.slot === "number" && item.slot >= bagsConfig.first && item.slot < bagsConfig.first + bagsConfig.count)
        bySlot[item.slot] = item;
    }
    return bySlot;
  }, [vaultItems, containerShown, bagsConfig]);
  const isContainerSlot = useCallback(
    (slot: number) => containerShown && slot >= bagsConfig.first && slot < bagsConfig.first + bagsConfig.count,
    [containerShown, bagsConfig],
  );
  // "Destroy an item..." from the backpack menu: the next item clicked is destroyed (after the game asks).
  const [destroyMode, setDestroyMode] = useState(false);
  const [split, setSplit] = useState<{ item: InventoryItem; slot: number; count: number } | null>(null);
  const [yaw, setYaw] = useState(0);
  const [status, setStatus] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [held, setHeld] = useState<HeldItem | null>(null);
  const [pointer, setPointer] = useState<{ x: number; y: number } | null>(null);
  const [hoverSlot, setHoverSlot] = useState<number | null>(null);
  const pressRef = useRef<Press | null>(null);
  // In game: the item this window last put on the game's cursor, so a click on a vault slot (which the game
  // has no slot for) can move it through the server, which checks for the vault keeper.
  const nativePickRef = useRef<{ item: InventoryItem; slot: number } | null>(null);

  const backpack = useMemo(() => {
    const bySlot: Record<number, InventoryItem> = {};
    for (const item of inventoryItems) {
      if (typeof item.slot === "number" && isBackpackSlot(item.slot)) {
        bySlot[item.slot] = item;
      }
    }
    return bySlot;
  }, [inventoryItems]);

  const itemAt = useCallback(
    (slot: number): InventoryItem | null =>
      (isEquipSlot(slot) ? gear[slot] : isBackpackSlot(slot) ? backpack[slot] : container[slot]) ?? null,
    [gear, backpack, container],
  );

  const usedSlots = Object.keys(backpack).length;
  const normalizedQuery = query.trim().toLowerCase();

  const say = useCallback((message: string | null) => {
    setStatus(message);
  }, []);

  // The old Inventory window's selection, in the Bags and Vault views: Ctrl+click an item to select it (the
  // plain click is the game's cursor), then act on the selection from the bar, the settings menu or a right-click.
  const backpackItems = useMemo(
    () => Object.values(backpack).sort((a, b) => (a.slot ?? 0) - (b.slot ?? 0)),
    [backpack],
  );
  const selection = useSelectionActions(backpackItems, say);
  const selecting = tab === "bags" || tab === "vault";
  const showActions = inventorySettings.showActions ?? "buttonBar";
  const actionsInBar = showActions !== "contextMenu";
  const actionsInMenu = showActions !== "buttonBar";
  const [actionMenu, setActionMenu] = useState<{ x: number; y: number; item: InventoryItem } | null>(null);
  useEffect(() => {
    if (!actionMenu) return;
    const close = () => setActionMenu(null);
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") close();
    };
    window.addEventListener("mousedown", close);
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener("mousedown", close);
      window.removeEventListener("keydown", onKey);
    };
  }, [actionMenu]);

  useEffect(() => {
    if (!status) return;
    const timer = window.setTimeout(() => setStatus(null), 5000);
    return () => window.clearTimeout(timer);
  }, [status]);

  const compareFor = useCallback(
    (item: InventoryItem, slot: number) =>
      compareTooltips && !isEquipSlot(slot)
        ? getEquipCompareSlots(item).flatMap((equipSlot) => {
            const worn = gear[equipSlot];
            return worn && worn.objectId !== item.objectId ? [worn] : [];
          })
        : [],
    [gear, compareTooltips],
  );

  const moveTo = useCallback(
    async (item: InventoryItem, from: number, to: number) => {
      if (to === from) return;
      const response = await moveItemFromInventory([
        { objectId: item.objectId, slot: to },
      ]);
      const failed = Array.isArray(response?.results)
        ? response.results.find((r: any) => r && r.success === false)
        : response?.success === false
          ? response
          : null;
      if (failed?.error) say(failed.error);
    },
    [say],
  );

  const firstFreeBackpackSlot = useCallback(() => {
    for (let i = 0; i < BACKPACK_SLOT_COUNT; i++) {
      const slot = FIRST_BACKPACK_SLOT + i;
      if (!backpack[slot]) return slot;
    }
    return null;
  }, [backpack]);

  const dropHeld = useCallback(
    (target: number | null, current: HeldItem) => {
      setHeld(null);
      setPointer(null);
      setHoverSlot(null);
      if (target == null || target === current.from) return;
      if (target === DESTROY_SLOT) {
        // The server asks in game ("Are you sure you want to destroy ...?") before anything is lost.
        void destroyItem([current.item.objectId]).then((response: any) => {
          if (response?.success === false && response.error) say(response.error);
          else say(`Confirm in game to destroy ${current.item.name}.`);
        });
        return;
      }
      if (!isBackpackSlot(target) && !isEquipSlot(target) && !isContainerSlot(target)) return;
      void moveTo(current.item, current.from, target);
    },
    [moveTo, isContainerSlot, say],
  );

  // Pointer tracking while an item is pressed or held. Releasing after a drag
  // drops it on the slot under the cursor; a click without movement picks the
  // item up so the next click places it, as the game's own inventory does.
  useEffect(() => {
    const onMove = (event: MouseEvent) => {
      const press = pressRef.current;
      if (press && !held?.dragging) {
        if (Math.hypot(event.clientX - press.x, event.clientY - press.y) >= DRAG_THRESHOLD) {
          setHeld({ item: press.item, from: press.slot, dragging: true });
        }
      }
      if (pressRef.current || held) {
        setPointer({ x: event.clientX, y: event.clientY });
        setHoverSlot(getSlotAtPoint(event.clientX, event.clientY));
      }
    };
    const onUp = (event: MouseEvent) => {
      if (event.button !== 0) return;
      const press = pressRef.current;
      pressRef.current = null;
      if (held?.dragging) {
        dropHeld(getSlotAtPoint(event.clientX, event.clientY), held);
        return;
      }
      if (press && !press.wasHeld && !held) {
        setHeld({ item: press.item, from: press.slot, dragging: false });
        setPointer({ x: event.clientX, y: event.clientY });
      }
    };
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") setDestroyMode(false);
      if (event.key === "Escape" && held) {
        setHeld(null);
        setPointer(null);
      }
      if (event.key === "Escape" && hasGameCursor()) {
        nativePickRef.current = null;
        nativeCursor("cursor -1");
      }
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", onUp);
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
      window.removeEventListener("keydown", onKey);
    };
  }, [held, dropHeld]);

  const onCellDoubleClick = useCallback(
    (slot: number, item: InventoryItem | null) => {
      setHeld(null);
      setPointer(null);
      pressRef.current = null;
      // The first press put the item on the game's cursor; put it back before acting on it.
      nativePickRef.current = null;
      if (hasGameCursor()) nativeCursor("cursor -1");
      if (!item) return;
      if (isContainerSlot(slot)) {
        // Out of the vault, into the backpack.
        const free = firstFreeBackpackSlot();
        if (free == null) say("Your backpack is full.");
        else void moveTo(item, slot, free);
        return;
      }
      if (isBackpackSlot(slot) && containerShown) {
        // Into the open container's first free slot.
        let free: number | null = null;
        for (let i = 0; i < bagsConfig.count && free == null; i++)
          if (!container[bagsConfig.first + i]) free = bagsConfig.first + i;
        if (free == null) say("That container is full.");
        else void moveTo(item, slot, free);
        return;
      }
      if (isBackpackSlot(slot)) {
        if (getEquipCompareSlots(item).length === 0) return;
        void equipItem(item.objectId).then((response: any) => {
          if (response?.success === false && response.error) say(response.error);
        });
      } else {
        const free = firstFreeBackpackSlot();
        if (free == null) say("Your backpack is full.");
        else void moveTo(item, slot, free);
      }
    },
    [firstFreeBackpackSlot, moveTo, say, isContainerSlot, containerShown, bagsConfig, container],
  );

  // The in-game bridge does not deliver browser double-clicks, so a second
  // press on the same slot within the system double-click time counts as one.
  const lastPressRef = useRef<{ slot: number; at: number } | null>(null);

  const onCellMouseDown = useCallback(
    (event: ReactMouseEvent, slot: number, item: InventoryItem | null) => {
      if (event.button !== 0) return;
      event.preventDefault();
      if (destroyMode) {
        setDestroyMode(false);
        if (item) {
          void destroyItem([item.objectId]).then((response: any) => {
            if (response?.success === false && response.error) say(response.error);
            else say(`Confirm in game to destroy ${item.name}.`);
          });
        } else say(null);
        return;
      }
      if (event.ctrlKey && item) {
        if (selecting && isBackpackSlot(slot)) selection.toggle(item);
        else if (isBackpackSlot(slot)) void toggleItemLock([item.objectId]);
        return;
      }
      if (event.shiftKey && item && item.count > 1 && !held) {
        // Shift+click a stack: choose how many to split off.
        setSplit({ item, slot, count: Math.floor(item.count / 2) });
        return;
      }
      const now = performance.now();
      const last = lastPressRef.current;
      lastPressRef.current = { slot, at: now };
      if (last && last.slot === slot && now - last.at < DOUBLE_CLICK_MS) {
        lastPressRef.current = null;
        onCellDoubleClick(slot, item ?? held?.item ?? null);
        return;
      }
      if (hasGameCursor() && !held && isContainerSlot(slot)) {
        // The game's inventory has no vault slots, so the game's cursor never moves items in or out of them
        // (the move packet would read a vault slot as an object to give the item to). Vault moves go through
        // the server API, which checks for the vault keeper.
        const picked = nativePickRef.current;
        nativePickRef.current = null;
        nativeCursor("cursor -1");
        if (picked) {
          // Into the vault: the item this window put on the game's cursor, if it is still where it was.
          if (itemAt(picked.slot)?.objectId === picked.item.objectId) void moveTo(picked.item, picked.slot, slot);
        } else if (item) {
          // Out of the vault: this window holds it and the next slot clicked takes it.
          setHeld({ item, from: slot, dragging: false });
          setPointer({ x: event.clientX, y: event.clientY });
        }
        return;
      }
      if (hasGameCursor() && !held) {
        // In game a click is the game inventory's: it places what the game's cursor holds here, or
        // picks this slot's item up on the game's cursor (bridge_win.cpp HandleNativeCursorRequest).
        nativePickRef.current = !nativePickRef.current && item ? { item, slot } : null;
        nativeCursor(`click ${slot} ${(item?.model ?? 0) & 0x1fff}`);
        return;
      }
      if (held && !held.dragging) {
        // Second click of click-to-move: place the held item here.
        pressRef.current = item
          ? { item, slot, x: event.clientX, y: event.clientY, wasHeld: true }
          : null;
        dropHeld(slot, held);
        return;
      }
      if (!item) return;
      pressRef.current = {
        item,
        slot,
        x: event.clientX,
        y: event.clientY,
        wasHeld: false,
      };
    },
    [held, dropHeld, onCellDoubleClick, destroyMode, say, selecting, selection, isContainerSlot, itemAt, moveTo],
  );

  const onCellContextMenu = useCallback(
    (event: ReactMouseEvent, _slot: number, item: InventoryItem | null) => {
      event.preventDefault();
      // An item well's right-click is the item's, not the window settings menu
      // BTUIWindow opens for a right-click anywhere else on the window.
      event.stopPropagation();
      if (held) {
        setHeld(null);
        setPointer(null);
        return;
      }
      if (!item) return;
      if (event.shiftKey && isBackpackSlot(_slot)) {
        // Shift+right-click equips, as in the game's own inventory.
        if (getEquipCompareSlots(item).length === 0) {
          say(`You can't equip ${item.name}.`);
          return;
        }
        void equipItem(item.objectId).then((response: any) => {
          if (response?.success === false && response.error) say(response.error);
        });
        return;
      }
      if (selecting && actionsInMenu && isBackpackSlot(_slot)) {
        setActionMenu({ x: event.clientX, y: event.clientY, item });
        return;
      }
      void useItem(item.objectId).then((response: any) => {
        if (response?.success === false && response.error) say(response.error);
      });
    },
    [held, say, selecting, actionsInMenu],
  );

  const arrange = async (mode: "type" | "stack") => {
    if (busy) return;
    setBusy(true);
    try {
      const response = await httpPost(`arrange-backpack`, { mode });
      if (response?.success === false) say(response.error || "Could not arrange the backpack.");
    } finally {
      setBusy(false);
    }
  };

  // Split: the chosen count goes to the first free slot of the same area (backpack, or the open container).
  const doSplit = async () => {
    if (!split) return;
    const { item, slot, count } = split;
    setSplit(null);
    if (count < 1 || count >= item.count) return;
    let free: number | null = null;
    if (isContainerSlot(slot)) {
      for (let i = 0; i < bagsConfig.count && free == null; i++)
        if (!container[bagsConfig.first + i]) free = bagsConfig.first + i;
    } else free = firstFreeBackpackSlot();
    if (free == null) {
      say("There is no free slot to split into.");
      return;
    }
    const response = await moveItemFromInventory([{ objectId: item.objectId, slot: free, count }]);
    const failed = Array.isArray(response?.results) ? response.results.find((r: any) => r && r.success === false) : null;
    if (failed?.error) say(failed.error);
  };

  // The doll's hood / helm / cloak switches (/hood, /helm, /cloak).
  const figureFlags = sheet?.figure;
  const setAppearance = async (patch: { helmHidden?: boolean; cloakHidden?: boolean; hoodUp?: boolean }) => {
    const response = await httpPost(`character-appearance`, patch);
    if (response?.success === false) say(response.error || "Could not change your appearance.");
  };

  // Dragging across the figure turns it; a quick second press puts it back.
  const turnRef = useRef<{ x: number; yaw: number } | null>(null);
  const lastTurnPressRef = useRef(0);
  useEffect(() => {
    const onMove = (event: MouseEvent) => {
      const turn = turnRef.current;
      if (turn) setYaw(turn.yaw + (event.clientX - turn.x) * 0.02);
    };
    const onUp = () => {
      turnRef.current = null;
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", onUp);
    return () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
    };
  }, []);
  const onFigureMouseDown = (event: ReactMouseEvent) => {
    if (event.button !== 0 || held) return;
    event.preventDefault();
    const now = performance.now();
    if (now - lastTurnPressRef.current < DOUBLE_CLICK_MS) {
      setYaw(0);
      lastTurnPressRef.current = 0;
      return;
    }
    lastTurnPressRef.current = now;
    turnRef.current = { x: event.clientX, yaw };
  };

  // A held item placed through the game's own inventory has left its slot: let go of it here too.
  useEffect(() => {
    if (!held || held.dragging) return;
    if (itemAt(held.from)?.objectId !== held.item.objectId) {
      setHeld(null);
      setPointer(null);
    }
  }, [held, itemAt]);

  // Equip slots the held item can go into light up while it is held.
  const heldTargets = useMemo(
    () => new Set<number>(held ? getEquipCompareSlots(held.item) : []),
    [held],
  );

  const cellProps = (slot: number, item: InventoryItem | null, size: number) => ({
    slot,
    size,
    item,
    iconVersion,
    playerLevel,
    showTooltip: !held,
    isDropTarget: held != null && hoverSlot === slot && slot !== held.from,
    isSource: held?.from === slot,
    canDrop: heldTargets.has(slot),
    onMouseDown: onCellMouseDown,
    onContextMenu: onCellContextMenu,
  });

  const renderDollSlot = (d: DollSlot) => {
    const size = d.size === "large" ? DOLL_LARGE : DOLL_SMALL;
    const item = gear[d.slot] ?? null;
    const label = (
      <div
        className={`${LABEL_CLASS} whitespace-nowrap`}
        style={
          d.labelSide === "right"
            ? { position: "absolute", left: size + 6, top: (size - 13) / 2 }
            : d.size === "small" && d.x === 0
              ? { position: "absolute", top: size + 3, left: 0 }
              : d.size === "small" && d.x + size === DOLL_WIDTH
                ? { position: "absolute", top: size + 3, right: 0 }
                : {
                    position: "absolute",
                    top: size + 3,
                    left: "50%",
                    transform: "translateX(-50%)",
                  }
        }
      >
        {d.label}
      </div>
    );
    return (
      <div
        key={d.slot}
        className="absolute"
        style={{ left: d.x, top: d.y, width: size, height: size + DOLL_LABEL_HEIGHT }}
      >
        <ItemCell
          {...cellProps(d.slot, item, size)}
          placeholder={placeholderModel(d.slot)}
          dimmed={!!normalizedQuery && !!item && !itemMatches(item, normalizedQuery)}
          highlighted={!!normalizedQuery && !!item && itemMatches(item, normalizedQuery)}
        />
        {label}
      </div>
    );
  };

  // The doll's figure dresses from the equipped items as soon as the inventory push changes them; the character
  // sheet (pushed later, after the stat change) only adds the model, face and hood / cloak / helm flags.
  const figureLook = useMemo(() => {
    const base = sheet?.figure;
    if (!base) return null;
    const worn = Object.values(gear).filter(
      (item): item is InventoryItem =>
        !!item && typeof item.slot === "number" && ((item.slot >= 10 && item.slot <= 13) || (item.slot >= 21 && item.slot <= 37)),
    );
    if (worn.length === 0) return base;
    const items = worn.map((item) => {
      const sent = base.items?.find((i) => i.slot === item.slot && i.model === (item.model & 0x1fff));
      const emblem = item.emblem ?? sent?.emblem ?? 0;
      return {
        slot: item.slot!,
        model: item.model & 0x1fff,
        color: emblem || (item.color ?? sent?.color ?? 0),
        extension: item.extension ?? sent?.extension ?? 0,
        emblem,
      };
    });
    return { ...base, items };
  }, [sheet?.figure, gear]);

  const combat = sheet?.combat;
  const subtitle = sheet
    ? [
        `Level ${sheet.level} ${sheet.className}`,
        sheet.raceName,
        sheet.realmTitle ? `${sheet.realmTitle} (${realmRank(sheet.realmLevel)})` : null,
        sheet.guildName ? `<${sheet.guildName}>` : null,
      ]
        .filter(Boolean)
        .join("  ·  ")
    : "";

  const backpackWidth = BACKPACK_COLUMNS * CELL + (BACKPACK_COLUMNS - 1) * CELL_GAP;

  const encumbrance = weight
    ? `${weight.inventoryWeight}/${weight.maxCarryingCapacity}`
    : combat
      ? `${combat.inventoryWeight}/${combat.maxCarryingCapacity}`
      : "-";

  // Backpack: search, Sort / Stack, the destroy drop target and the 40 slots. The Equipment and Bags tabs both
  // show it (the hidden copy is never under the pointer, so drops find the visible one).
  // The Bags window's rows: every slot in bag order, or (any other sort) the items alone in that order.
  const backpackRows = useMemo(() => {
    const items = Object.values(backpack);
    const sort = settings.bagsSort ?? "bagSlot";
    if (sort === "bagSlot") {
      return Array.from({ length: BACKPACK_SLOT_COUNT }, (_, i) => {
        const slot = FIRST_BACKPACK_SLOT + i;
        return { slot, item: backpack[slot] ?? null };
      });
    }
    const direction = settings.bagsSortDirection === "desc" ? -1 : 1;
    const sorted = [...items].sort((a, b) => {
      if (sort === "objectType") return ((a.object_type || 0) - (b.object_type || 0)) * direction || (a.slot ?? 0) - (b.slot ?? 0);
      if (sort === "price") return ((a.price || 0) - (b.price || 0)) * direction;
      if (sort === "name") return (a.name || "").localeCompare(b.name || "") * direction;
      return (a.slot ?? 0) - (b.slot ?? 0);
    });
    return sorted.map((item) => ({ slot: item.slot as number, item: item as InventoryItem | null }));
  }, [backpack, settings.bagsSort, settings.bagsSortDirection]);

  const renderBackpackRows = () => (
    <div className="mt-[6px] min-h-0 flex-1 overflow-y-auto pr-1" style={{ scrollbarGutter: "stable" }}>
      {backpackRows.map(({ slot, item }) => {
        const matches = !!item && itemMatches(item, normalizedQuery);
        const row = (
          <div
            key={slot}
            data-slot={slot}
            data-btui-shift-drag-surface={item && item.count > 1 ? "" : undefined}
            onMouseDown={(event) => onCellMouseDown(event, slot, item)}
            onContextMenu={(event) => onCellContextMenu(event, slot, item)}
            className={`flex h-[28px] items-center gap-[6px] rounded border px-[4px] ${
              held != null && hoverSlot === slot
                ? "border-yellow-300"
                : item && selection.isSelected(item.objectId)
                  ? "border-yellow-500/70 bg-yellow-900/20"
                  : "border-transparent"
            } ${item ? "cursor-pointer hover:bg-neutral-800/60" : ""} ${
              normalizedQuery && item && !matches ? "opacity-30" : ""
            }`}
          >
            {item ? (
              <div
                className="h-[24px] w-[24px] shrink-0 rounded"
                style={{ background: getItemImageUrl2(item.model, 0.75, iconVersion) }}
              />
            ) : (
              <div className="h-[24px] w-[24px] shrink-0 rounded border border-dashed border-neutral-700/50 bg-neutral-800/20" />
            )}
            {item && (
              <span className="ysabeauBold min-w-0 flex-1 truncate text-left text-sm text-neutral-100">
                {item.count > 1 ? `${item.count} ${item.name}` : item.name}
              </span>
            )}
            {item?.isLocked && <FaLock className="h-[10px] w-[10px] shrink-0 text-yellow-300" />}
          </div>
        );
        if (!item || held) return row;
        return (
          <OverlayItemTooltip key={slot} item={item} playerLevel={playerLevel} compareItems={compareFor(item, slot)} showUnique>
            {row}
          </OverlayItemTooltip>
        );
      })}
    </div>
  );

  const renderBackpack = () => (
    <>
      {bagsChrome ? null : (
      <>
      <SectionHeader right={<span className="text-[13px] text-neutral-400">{usedSlots}/{BACKPACK_SLOT_COUNT}</span>}>
        <BTTooltip
          placement="bottom"
          tooltip={
            <div className="text-[13px] leading-5">
              Click an item to put it on your cursor, then click a slot here or in the game's own inventory to
              place it (and the other way round). Drag to move. Double-click to equip, take off, or move between
              the backpack and the open vault. Right-click to use. Shift+click a stack to split it. Ctrl+click
              locks an item.
            </div>
          }
        >
          <span>Backpack</span>
        </BTTooltip>
      </SectionHeader>
      <div className="flex items-center gap-[6px]">
        <BTSearchField
          containerClassName="min-w-0 flex-1"
          className="h-[30px] text-sm"
          placeholder="Search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Escape") setQuery("");
          }}
        />
        <Menu as="div" className="relative shrink-0">
          <MenuButton
            as={BTMenuButton}
            surface="flat"
            disabled={busy}
            aria-label="Backpack actions"
            className="h-[30px] w-[30px] px-0"
          >
            <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={2} stroke="currentColor" className="size-3">
              <path strokeLinecap="round" strokeLinejoin="round" d="m19.5 8.25-7.5 7.5-7.5-7.5" />
            </svg>
          </MenuButton>
          <MenuItems as={BTMenuItems} surface="flat" anchor={{ to: "bottom end", gap: 2 }} className="z-[99999] w-[170px] p-[2px]">
            <MenuItem>
              <BTMenuItemButton className="justify-start text-left" onClick={() => void arrange("type")}>
                Sort by type
              </BTMenuItemButton>
            </MenuItem>
            <MenuItem>
              <BTMenuItemButton className="justify-start text-left" onClick={() => void arrange("stack")}>
                Merge stacks
              </BTMenuItemButton>
            </MenuItem>
            <MenuItem>
              <BTMenuItemButton
                className="justify-start text-left text-red-300"
                onClick={() => {
                  // An item already held goes straight to the game's confirmation; otherwise the next one clicked.
                  if (held) dropHeld(DESTROY_SLOT, held);
                  else {
                    setDestroyMode(true);
                    say("Click an item to destroy it. Esc cancels.");
                  }
                }}
              >
                Destroy an item...
              </BTMenuItemButton>
            </MenuItem>
          </MenuItems>
        </Menu>
      </div>
      </>
      )}
      {bagsChrome && bagsLayout === "rows" ? renderBackpackRows() : (
      <div
        className={`${bagsChrome ? "mt-[6px]" : "mt-[8px]"} grid`}
        style={{
          gridTemplateColumns: `repeat(${BACKPACK_COLUMNS}, ${CELL}px)`,
          gap: CELL_GAP,
        }}
      >
        {Array.from({ length: BACKPACK_SLOT_COUNT }, (_, i) => {
          const slot = FIRST_BACKPACK_SLOT + i;
          const item = backpack[slot] ?? null;
          const matches = !!item && itemMatches(item, normalizedQuery);
          return (
            <ItemCell
              key={slot}
              {...cellProps(slot, item, CELL)}
              compareItems={item ? compareFor(item, slot) : undefined}
              dimmed={!!normalizedQuery && !!item && !matches}
              highlighted={(!!normalizedQuery && matches) || (!!item && selection.isSelected(item.objectId))}
            />
          );
        })}
      </div>
      )}
    </>
  );

  // The Bags and Vault windows' controls, as the old Inventory window has them: search, V (the vault beside
  // the backpack), the Grid / Rows toggle and the settings menu, over the item count and encumbrance.
  const bagsMenuItem = (label: string, active: boolean, onClick: () => void, className = "") => (
    <MenuItem>
      <BTMenuItemButton className={`!justify-between px-3 text-left ${active ? "text-yellow-400" : ""} ${className}`} onClick={onClick}>
        <span>{label}</span>
        {active && <span>✓</span>}
      </BTMenuItemButton>
    </MenuItem>
  );
  // One row between the window's corner buttons: the search field (when open) and the icons.
  const renderBagsChrome = () => (
    <div className={`flex h-[28px] shrink-0 items-center gap-[6px] px-[8px] ${settings.bagsSearchOpen ? "" : "justify-center"}`}>
      {settings.bagsSearchOpen && (
        <BTSearchField
          autoFocus
          containerClassName="min-w-0 flex-1"
          className="h-[28px] text-sm"
          placeholder="Search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Escape") {
              setQuery("");
              updateSettings({ bagsSearchOpen: false });
            }
          }}
        />
      )}
      <div className="flex shrink-0 items-center gap-[6px]">
        <BTTooltip tooltip="Search">
          <button
            aria-label="Search"
            className={`settings-icon-button ${settings.bagsSearchOpen ? "brightness-150" : ""}`}
            onClick={() => {
              if (settings.bagsSearchOpen) setQuery("");
              updateSettings({ bagsSearchOpen: !settings.bagsSearchOpen });
            }}
          >
            <img src="/client/magnifying_glass.webp" alt="Search" className="h-[16px] w-auto" />
          </button>
        </BTTooltip>
        {only === "bags" && (
          <BTTooltip tooltip={settings.bagsVaultOpen ? "Hide the vault" : "Show your vault beside the backpack"}>
            <button
              className={`settings-icon-button !w-auto px-[8px] text-[13px] ${settings.bagsVaultOpen ? "text-yellow-400" : "text-neutral-300"}`}
              onClick={() => updateSettings({ bagsVaultOpen: !settings.bagsVaultOpen })}
            >
              Vault
            </button>
          </BTTooltip>
        )}
        <BTTooltip tooltip={bagsLayout === "grid" ? "Show as rows" : "Show as a grid"}>
          <button
            aria-label="Toggle Layout"
            className="settings-icon-button"
            onClick={() => updateSettings({ bagsLayout: bagsLayout === "grid" ? "rows" : "grid" })}
          >
            <img src="/client/ui/toggle_layout.webp" alt="Toggle Layout" className="h-[16px] w-auto" />
          </button>
        </BTTooltip>
        <Menu as="div" className="relative">
          <MenuButton as="button" aria-label="Actions and Settings" className="settings-icon-button" disabled={busy}>
            <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-3.5 text-[#9c9590]">
              <path strokeLinecap="round" strokeLinejoin="round" d="M9.594 3.94c.09-.542.56-.94 1.11-.94h2.593c.55 0 1.02.398 1.11.94l.213 1.281c.063.374.313.686.652.855.08.04.159.083.237.127.325.183.72.2 1.04.006l1.102-.661a1.125 1.125 0 0 1 1.45.262l1.296 2.244c.25.433.162.982-.21 1.316l-.966.87c-.28.252-.395.638-.335 1.01a6.806 6.806 0 0 1 0 1.5c-.06.372.055.758.335 1.01l.966.87c.372.334.46.883.21 1.316l-1.296 2.244a1.125 1.125 0 0 1-1.45.262l-1.102-.661c-.32-.194-.715-.177-1.04.006a6.5 6.5 0 0 1-.237.127c-.339.169-.589.481-.652.855l-.213 1.281c-.09.542-.56.94-1.11.94h-2.594c-.55 0-1.019-.398-1.11-.94l-.213-1.281c-.063-.374-.313-.686-.652-.855a6.5 6.5 0 0 1-.237-.127c-.325-.183-.72-.2-1.04-.006l-1.102.661a1.125 1.125 0 0 1-1.45-.262l-1.296-2.244a1.125 1.125 0 0 1 .21-1.316l.966-.87c.28-.252.395-.638.335-1.01a6.806 6.806 0 0 1 0-1.5c.06-.372-.055-.758-.335-1.01l-.966-.87a1.125 1.125 0 0 1-.21-1.316L4.9 5.81a1.125 1.125 0 0 1 1.45-.262l1.102.661c.32.194.715.177 1.04-.006.078-.044.157-.087.237-.127.339-.169.589-.481.652-.855l.213-1.281Z" />
              <path strokeLinecap="round" strokeLinejoin="round" d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z" />
            </svg>
          </MenuButton>
          <MenuItems
            as={BTMenuItems}
            surface="flat"
            anchor={{ to: "bottom end", gap: 4 }}
            className="z-[99999] w-[240px] !overflow-visible p-[2px]"
          >
            {/* The anchor sets the menu's own max-height from the page, which the window's scale throws off, so
                the list scrolls inside what is left below the toolbar. */}
            <div
              className="custom-scrollbar overflow-y-auto"
              style={{ maxHeight: Math.min(360, windowHeight - BAGS_MENU_TOP - FRAME_BORDER - 8) }}
            >
            <div className="px-3 py-1 text-left text-xs text-neutral-400">Layout</div>
            {bagsMenuItem("Grid", bagsLayout === "grid", () => updateSettings({ bagsLayout: "grid" }))}
            {bagsMenuItem("Rows", bagsLayout === "rows", () => updateSettings({ bagsLayout: "rows" }))}
            <div className="my-1 border-t border-neutral-700" />
            <div className="px-3 py-1 text-left text-xs text-neutral-400">Sort rows by</div>
            {BAGS_SORTS.map((option) =>
              bagsMenuItem(
                option.label,
                (settings.bagsSort ?? "bagSlot") === option.key &&
                  (option.key === "bagSlot" || option.key === "orderReceived" || option.key === "objectType" ||
                    (settings.bagsSortDirection ?? "asc") === option.direction),
                () => updateSettings({ bagsSort: option.key, bagsSortDirection: option.direction }),
              ),
            )}
            <div className="my-1 border-t border-neutral-700" />
            {bagsMenuItem("Compare Equipped", compareTooltips, () => updateInventorySettings({ compareTooltips: !compareTooltips }))}
            <div className="my-1 border-t border-neutral-700" />
            <div className="px-3 py-1 text-left text-xs text-neutral-400">Show Actions</div>
            {(
              [
                ["Button Bar", "buttonBar"],
                ["Context Menu", "contextMenu"],
                ["Both", "both"],
              ] as const
            ).map(([label, value]) =>
              bagsMenuItem(label, showActions === value, () => updateInventorySettings({ showActions: value })),
            )}
            <div className="my-1 border-t border-neutral-700" />
            <SelectionActionList selection={selection} />
            <div className="my-1 border-t border-neutral-700" />
            {bagsMenuItem("Arrange by type", false, () => void arrange("type"))}
            {bagsMenuItem("Merge stacks", false, () => void arrange("stack"))}
            {bagsMenuItem(
              "Destroy an item...",
              false,
              () => {
                if (held) dropHeld(DESTROY_SLOT, held);
                else {
                  setDestroyMode(true);
                  say("Click an item to destroy it. Esc cancels.");
                }
              },
              "text-red-300",
            )}
            </div>
          </MenuItems>
        </Menu>
      </div>
    </div>
  );
  // Under the backpack: the item count and encumbrance, or a status message while there is one.
  const renderBagsFooter = () => (
    <div className="mt-[6px] flex h-[18px] shrink-0 items-center justify-center gap-4 px-[20px] text-[13px] leading-none">
      {status ? (
        <span className="min-w-0 truncate text-yellow-300">{status}</span>
      ) : (
        <>
          <span className={usedSlots >= BACKPACK_SLOT_COUNT ? "text-orange-400" : "text-neutral-400"}>
            Items {usedSlots} / {BACKPACK_SLOT_COUNT}
          </span>
          <span className="text-neutral-400">Enc {encumbrance.replace("/", " / ")}</span>
        </>
      )}
    </div>
  );

  // The line under the backpack while a stack is being split.
  const renderActionRow = () => {
    if (split) {
      return (
        <div className="flex h-[30px] items-center gap-[6px] text-sm">
          <span className="min-w-0 flex-1 truncate text-neutral-300">Split {split.item.name}</span>
          <BTTextField
            surface="flat"
            type="number"
            min={1}
            max={split.item.count - 1}
            autoFocus
            className="h-[30px] w-[64px] border px-[6px] text-sm"
            value={split.count}
            onChange={(event) =>
              setSplit({ ...split, count: Math.max(1, Math.min(split.item.count - 1, Number(event.target.value) || 1)) })
            }
            onKeyDown={(event) => {
              if (event.key === "Enter") void doSplit();
              if (event.key === "Escape") setSplit(null);
            }}
          />
          <span className="text-[13px] text-neutral-500">of {split.item.count}</span>
          <BTTextButton height={30} onClick={() => void doSplit()}>
            Split
          </BTTextButton>
          <BTTextButton height={30} onClick={() => setSplit(null)}>
            Cancel
          </BTTextButton>
        </div>
      );
    }
    return null;
  };

  const appearanceToggle = (label: string, on: boolean | undefined, patch: () => object, tip: string) => (
    <BTTooltip tooltip={tip} placement="bottom">
      <button
        type="button"
        disabled={!figureFlags}
        onClick={() => void setAppearance(patch())}
        className={`px-[5px] text-[13px] leading-none outline-none ${on ? "text-btgold" : "text-neutral-500 hover:text-neutral-300"}`}
      >
        {label}
      </button>
    </BTTooltip>
  );

  // The container beside the backpack: the chosen vault page.
  const renderContainer = () => {
    const width = bagsConfig.columns * CELL + (bagsConfig.columns - 1) * CELL_GAP;
    const used = Object.keys(container).length;
    const cell = (slot: number) => {
      const item = container[slot] ?? null;
      const matches = !!item && itemMatches(item, normalizedQuery);
      return (
        <ItemCell
          key={slot}
          {...cellProps(slot, item, CELL)}
          compareItems={item ? compareFor(item, slot) : undefined}
          dimmed={!!normalizedQuery && !!item && !matches}
          highlighted={!!normalizedQuery && matches}
        />
      );
    };
    const body = (
      <div className="grid" style={{ gridTemplateColumns: `repeat(${bagsConfig.columns}, ${CELL}px)`, gap: CELL_GAP }}>
        {Array.from({ length: bagsConfig.count }, (_, i) => cell(bagsConfig.first + i))}
      </div>
    );
    const note =
      bagsView === "personal"
        ? "Moving items in or out needs a vault keeper nearby."
        : "Moving items in or out needs an account vault keeper nearby.";
    return (
      <div className="flex min-w-0 flex-1 flex-col">
        <SectionHeader
          right={
            <span className="text-[13px] text-neutral-400">
              {isVaultLoading ? "Loading..." : `${used}/${bagsConfig.count}`}
            </span>
          }
        >
          {bagsConfig.label}
        </SectionHeader>
        <BTSegmented
          size="compact"
          value={bagsView}
          options={BAGS_VIEWS.map((v) => ({ value: v.value, label: v.label }))}
          onValueChange={(value) => updateSettings({ bagsView: value })}
        />
        <div className="mt-[8px] min-h-0 flex-1 overflow-y-auto overflow-x-hidden pr-1" style={{ width: width + 16, scrollbarGutter: "stable" }}>
          {body}
        </div>
        <div className="mt-[6px] shrink-0 text-left text-[13px] text-neutral-500">{note}</div>
      </div>
    );
  };

  // The Bags window's V puts the vault beside the backpack, so the window grows to hold it.
  const bagsWithVault = only === "bags" && containerShown;
  const windowWidth = bagsWithVault ? BAGS_WITH_VAULT.width : part?.width ?? SIZE.Width;
  const windowHeight = bagsWithVault ? BAGS_WITH_VAULT.height : part?.height ?? SIZE.Height;

  return (
    <BTWindowShell
      authStatus={authStatus}
      width={windowWidth}
      height={windowHeight}
      parentSizes={windowWidth * 10000 + windowHeight}
      background="none"
      type={part?.type ?? WindowType.CharacterBags}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full select-none text-white"
        style={{ "--nine-slice-border": `${FRAME_BORDER}px` } as CSSProperties}
        onContextMenu={(event) => event.preventDefault()}
      >
        <div className="flex h-full w-full flex-col px-[12px] pb-[8px] pt-[6px]">
          {bagsChrome && renderBagsChrome()}
          {/* Masthead: who this is. */}
          {!bagsChrome && (
          <div className="flex h-[40px] shrink-0 items-center gap-3 border-b border-neutral-700/55">
            <span className="ysabeauBold text-xl text-white outlineText">
              {sheet?.name ?? playerInfo?.name ?? "Character"}
            </span>
            <span className="min-w-0 flex-1 truncate text-sm text-neutral-400">
              {only === "equipment" ? "" : subtitle}
            </span>
            {only === "equipment" ? null : part ? (
              <span className={`${SECTION_CLASS} shrink-0 pr-[28px]`}>{part.title}</span>
            ) : (
            <BTTabsN
              bare
              className="craft-top-tabs shrink-0"
              value={tab}
              onValueChange={(value) => setTab(value as CharacterTab)}
              tabs={[
                { value: "equipment", label: "Equipment", className: "craft-top-tab-narrow" },
                { value: "bonuses", label: "Bonuses", className: "craft-top-tab-narrow" },
                { value: "bags", label: "Bags", className: "craft-top-tab-narrow" },
                { value: "vault", label: "Vault", className: "craft-top-tab-narrow" },
                { value: "titles", label: "Titles", className: "craft-top-tab-narrow" },
              ]}
            />
            )}
          </div>
          )}

          {tab === "bonuses" && (
            <div className="mt-[10px] min-h-0 flex-1">
              <BonusesTab sheet={sheet} />
            </div>
          )}
          {(tab === "bags" || tab === "vault") && (
            <div className={`${bagsChrome ? "" : "mt-[10px]"} flex min-h-0 flex-1 gap-[16px]`}>
              <div className="flex shrink-0 flex-col" style={{ width: backpackWidth }}>
                {renderBackpack()}
                {split && <div className="mt-[10px]">{renderActionRow()}</div>}
                {actionsInBar && selection.selectedIds.length > 0 && (
                  <div className="mt-[8px] flex flex-wrap items-center gap-[4px] text-[12px]">
                    <span className="mr-[2px] text-neutral-400">{selection.selectedIds.length} selected</span>
                    {(
                      [
                        ["Sell", selection.actions.sell, selection.unlockedIds.length === 0],
                        ["Salvage", selection.actions.salvage, selection.salvageableIds.length === 0],
                        ["Lock", selection.actions.lock, false],
                        ["Drop", selection.actions.drop, selection.unlockedIds.length === 0],
                        ["Destroy", selection.actions.destroy, selection.unlockedIds.length === 0],
                        ["Clear", selection.clear, false],
                      ] as const
                    ).map(([label, action, disabled]) => (
                      <BTTextButton
                        key={label}
                        height={24}
                        className={`px-[8px] text-[12px] ${label === "Destroy" ? "text-red-300" : ""}`}
                        disabled={disabled || !!selection.busy}
                        onClick={() => void action()}
                      >
                        {label}
                      </BTTextButton>
                    ))}
                  </div>
                )}
                {bagsChrome ? (
                  renderBagsFooter()
                ) : (
                  <div className="mt-auto h-[20px] truncate text-[13px] text-yellow-300">{status}</div>
                )}
              </div>
              {containerShown && renderContainer()}
            </div>
          )}
          {tab === "titles" && (
            <div className="mt-[10px] min-h-0 flex-1">
              <TitlesTab />
            </div>
          )}

          {/* Kept mounted while another tab shows, so the doll's figure is not built again on return. */}
          {(!only || only === "equipment") && (
          <div className={`mt-[10px] min-h-0 flex-1 gap-[16px] ${tab === "equipment" ? "flex" : "hidden"}`}>
            {/* Paperdoll, laid out like the game's own inventory doll. */}
            <div className="flex shrink-0 flex-col" style={{ width: DOLL_WIDTH }}>
              <SectionHeader
                right={
                  <span className="flex items-center">
                    {appearanceToggle("Helm", figureFlags ? !figureFlags.helmHidden : undefined, () => ({ helmHidden: !figureFlags?.helmHidden }), "Show or hide your helm (/helm).")}
                    {appearanceToggle("Cloak", figureFlags ? !figureFlags.cloakHidden : undefined, () => ({ cloakHidden: !figureFlags?.cloakHidden }), "Show or hide your cloak (/cloak).")}
                    {appearanceToggle("Hood", figureFlags?.hoodUp, () => ({ hoodUp: !figureFlags?.hoodUp }), "Raise or lower your hood (/hood).")}
                  </span>
                }
              >
                Equipment
              </SectionHeader>
              <div className="relative mt-[4px]" style={{ width: DOLL_WIDTH, height: DOLL_HEIGHT }}>
                <div
                  className="absolute flex cursor-ew-resize flex-col justify-end border border-neutral-700/60 bg-black/40"
                  style={{
                    left: DOLL_FIGURE.x,
                    top: DOLL_FIGURE.y,
                    width: DOLL_FIGURE.width,
                    height: DOLL_FIGURE.height,
                  }}
                  onMouseDown={onFigureMouseDown}
                >
                  <PaperDollFigure
                    visible={tab === "equipment"}
                    look={figureLook}
                    yaw={yaw}
                    width={DOLL_FIGURE.width - 2}
                    height={DOLL_FIGURE.height - 2}
                  />
                  <div className="relative z-[1] border-t border-neutral-700/60 bg-black/50 px-[6px] py-[3px] text-sm text-neutral-200">
                    Enc: {encumbrance}
                  </div>
                </div>
                {DOLL_SLOTS.map(renderDollSlot)}
              </div>
              {only === "equipment" && (
                <div className="mt-[4px] h-[18px] truncate text-[13px] text-yellow-300">{status}</div>
              )}
            </div>

            {/* The Equipment window on its own is just the doll, as the game's own Inventory page. */}
            {!only && (
            <>
            {/* Attributes, resists. */}
            <div className="flex min-w-0 flex-1 flex-col gap-[10px] overflow-hidden">
              <AttributePanel sheet={sheet} />
              <ResistPanel sheet={sheet} />
            </div>

            <div className="flex shrink-0 flex-col" style={{ width: backpackWidth }}>
              {renderBackpack()}
              {split && <div className="mt-[10px]">{renderActionRow()}</div>}
              <div className="mt-[10px]">
                <CombatPanel sheet={sheet} />
              </div>
              <div className="mt-auto h-[20px] truncate text-[13px] text-yellow-300">
                {status}
              </div>
            </div>
            </>
            )}
          </div>
          )}
        </div>
      </div>
      {actionMenu && (
        <div
          className="fixed z-[99999] w-[230px] rounded-md border border-neutral-700 bg-neutral-950/95 p-1 shadow-[0_8px_20px_rgba(0,0,0,0.45)]"
          style={{
            left: Math.min(actionMenu.x, windowWidth - 236),
            top: Math.max(4, Math.min(actionMenu.y, windowHeight - 330)),
          }}
          onMouseDown={(event) => event.stopPropagation()}
        >
          <SelectionActionList selection={selection} primary={actionMenu.item} onDone={() => setActionMenu(null)} />
        </div>
      )}
      {held && pointer && (
        <ItemDragGhost item={held.item} x={pointer.x} y={pointer.y} iconVersion={iconVersion} />
      )}
    </BTWindowShell>
  );
}

export default CharacterBagsWindow;
