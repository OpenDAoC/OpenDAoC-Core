import { useDeferredValue, useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

import icon_data from "../../data/icon_data.json";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import {
  renderItemIcon,
  renderStyleIcon,
  renderSpellIcon,
  iconBgCss,
  BORDER_COLOR,
  getItemImageUrl2,
  WindowType,
  type IconVersion,
} from "../../util";
import DAoCButton from "../components/DAoCButton";
import BTUIWindow from "../components/BTUIWindow";
import ConfirmDialog from "../components/ConfirmDialog";
import {
  getMacroEditorData,
  MacroEditorCharge,
  MacroEditorItem,
  MacroEditorMacro,
  MacroEditorSkill,
} from "../api/macroEditor";
import { createMacro, deleteMacro } from "../api/macros";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

export class Macro {
  objectId?: string;
  name!: string;
  icon!: number;
  command!: string;
  dirty?: boolean;
}

type PageTab = "macros" | "popular";
type ActionBuilderTab =
  | "spells"
  | "styles"
  | "abilities"
  | "weapons"
  | "charges"
  | "command";

interface PopularMacroTemplate {
  id: string;
  name: string;
  description: string;
  icon: number;
  command: string;
  tags: string[];
}

interface BuilderSkillOption extends MacroEditorSkill {
  builderType: ActionBuilderTab;
  iconLocation?: number; // set for styles (Style.ID = iconLocation directly)
  weaponSlot?: string; // set for weapons: "righthand" | "lefthand" | "twohand"
  chargeIndex?: 1 | 2; // set for charges
}

// ── Spell overlay badge (bottom-right corner of spell icons) ─────────────────
function SpellBadgeOverlay({
  spellId,
  size,
}: {
  spellId: number;
  size: number;
}) {
  const overlay =
    (icon_data.find((e) => e.spellId === spellId) as any)?.spellOverlay ?? -1;
  if (overlay < 100) return null;
  const COLS = 7;
  const SCALE = size / 36;
  const CELL_W = 20 * SCALE;
  const CELL_H = 12 * SCALE;
  const localIdx = overlay - 100;
  const oCol = localIdx % COLS;
  const oRow = Math.floor(localIdx / COLS);
  return (
    <div
      style={{
        position: "absolute",
        bottom: 2,
        right: 2,
        width: CELL_W,
        height: CELL_H,
        backgroundImage: "url(/icons/wglg_100.bmp)",
        backgroundPosition: `-${oCol * CELL_W}px -${oRow * CELL_H}px`,
        backgroundSize: `${140 * SCALE}px ${156 * SCALE}px`,
        backgroundRepeat: "no-repeat",
        imageRendering: "pixelated",
        pointerEvents: "none",
      }}
    />
  );
}

// Returns the borderId for a skill from icon_data (used for box-shadow color).
const getSkillBorderId = (skill: BuilderSkillOption): number => {
  if (skill.builderType === "spells" || skill.builderType === "charges") {
    return icon_data.find((e) => e.spellId === skill.id)?.borderId ?? -1;
  }
  if (skill.builderType === "styles") {
    return (
      (icon_data as any[]).find(
        (e) => e.type === "style" && e.styleId === skill.id,
      )?.borderId ?? -1
    );
  }
  // abilities: look up by skill.icon as spellId
  return icon_data.find((e) => e.spellId === skill.icon)?.borderId ?? -1;
};

const ICON_VERSION_KEY = "bt_macro_icon_version";

const DEFAULT_ICON = 14347;
const MACRO_SLOT_COUNT = 13;
const ICON_CHOICES = Array.from(
  new Map(
    (
      icon_data as Array<{
        type?: string;
        spellId?: number;
        iconLocation?: number;
        borderId: number;
      }>
    )
      .filter((e) => {
        if (e.type !== undefined) return false; // exclude style/other entries
        if (typeof e.spellId !== "number") return false;
        if (typeof e.iconLocation !== "number" || e.iconLocation <= 0)
          return false;
        const page = Math.floor(e.iconLocation / 100) * 100;
        return page >= 0 && page <= 400;
      })
      .map((e) => [
        e.iconLocation,
        e as { spellId: number; iconLocation: number; borderId: number },
      ]),
  ).values(),
);
const POPULAR_MACROS: PopularMacroTemplate[] = [
  {
    id: "burst-sequence",
    name: "Burst Sequence",
    description: "A mocked burst macro that chains two named spells.",
    icon: 3764,
    command: "/cast Greater Fireball\n/cast Heat Lance",
    tags: ["caster", "burst"],
  },
  {
    id: "melee-open",
    name: "Melee Opener",
    description: "A mocked style chain starter for melee characters.",
    icon: 3834,
    command: "/style Stunning Blow\n/style Follow Through",
    tags: ["melee", "styles"],
  },
  {
    id: "panic-button",
    name: "Panic Button",
    description: "A mocked panic macro that chains an ability with a spell.",
    icon: 3904,
    command: "/ability Ignore Pain\n/cast Greater Heal",
    tags: ["survival", "ability"],
  },
  {
    id: "triple-threat",
    name: "Triple Threat",
    description: "A mocked three-step macro with a spell, style, and ability.",
    icon: 4024,
    command: "/cast Heat Lance\n/style Follow Through\n/ability Determination",
    tags: ["hybrid", "three-slot"],
  },
];

const BUILDER_LABELS: Record<Exclude<ActionBuilderTab, "command">, string> = {
  spells: "Spell",
  abilities: "Ability",
  styles: "Style",
  weapons: "Weapon",
  charges: "Charge",
};

const WEAPON_SLOTS: Array<{
  slot: string;
  label: string;
  sub: string;
  symbol: string;
}> = [
  {
    slot: "righthand",
    label: "Right Hand Weapon",
    sub: "Main hand weapon",
    symbol: "R",
  },
  {
    slot: "lefthand",
    label: "Left Hand Weapon",
    sub: "Off hand weapon",
    symbol: "L",
  },
  {
    slot: "twohand",
    label: "Two-Hand Weapon",
    sub: "Two-handed weapon",
    symbol: "2H",
  },
  {
    slot: "distance",
    label: "Ranged Weapon",
    sub: "Ranged / distance",
    symbol: "D",
  },
];

const getMacroLines = (command: string) =>
  command
    .split(/\r?\n/g)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);

const buildMacroCommand = (lines: string[]) => lines.join("\n");

const getEditableMacroSlots = (command: string) => {
  const lines = getMacroLines(command);
  return Array.from(
    { length: MACRO_SLOT_COUNT },
    (_, index) => lines[index] ?? "",
  );
};

const getIconBackground = (
  spellId?: number,
  sizeInPx: number = 32,
  version: IconVersion = "old",
) => {
  const location = icon_data.find(
    (icon) => icon.spellId === spellId,
  )?.iconLocation;
  if (location === undefined) return undefined;
  return iconBgCss(location, sizeInPx, version) ?? undefined;
};

// Returns iconLocation from icon_data.json for any skill type.
// Spells: keyed by spellId. Styles: keyed by styleId (icon_data styleId === skill.id).
const getSkillIconLocation = (
  skill: BuilderSkillOption,
): number | undefined => {
  if (skill.builderType === "spells" || skill.builderType === "charges") {
    return icon_data.find((e) => e.spellId === skill.id)?.iconLocation;
  }
  if (skill.builderType === "styles") {
    // icon_data style entries have iconLocation already in 500–899 range
    return (
      (icon_data as any[]).find(
        (e) => e.type === "style" && e.styleId === skill.id,
      )?.iconLocation ??
      (skill.iconLocation !== undefined ? skill.iconLocation + 500 : undefined)
    );
  }
  // abilities: skill.icon from the server is a spellId — look it up in the
  // regular spell entries first. Fall back to iconId lookup in "other" entries
  // for abilities that use a raw ability-icon ID instead.
  return (
    icon_data.find((e) => e.spellId === skill.icon)?.iconLocation ??
    (icon_data as any[]).find(
      (e) => e.iconId === skill.icon && e.type === "other",
    )?.iconLocation
  );
};

const getSkillIconBackground = (
  skill: BuilderSkillOption,
  sizeInPx: number,
  version: IconVersion = "old",
) => {
  const location = getSkillIconLocation(skill);
  if (location !== undefined)
    return iconBgCss(location, sizeInPx, version) ?? undefined;
  return undefined;
};

// Resolves an icon for any macro line (skill, useitem, itemcharge)
const getSlotIconBackground = (
  slot: string,
  skill: BuilderSkillOption | undefined,
  items: MacroEditorItem[],
  charges: MacroEditorCharge[],
  sizeInPx: number,
  version: IconVersion = "old",
): string | undefined => {
  if (skill) return getSkillIconBackground(skill, sizeInPx, version);
  const trimmed = slot.trim();
  const itemScale = sizeInPx / 32;
  // useitem|itemId — item.icon is a model ID, look up via icon_data.json
  if (trimmed.startsWith("useitem|")) {
    const itemId = trimmed.slice("useitem|".length);
    const item = items.find((i) => i.id === itemId);
    if (item) return getItemImageUrl2(item.icon, itemScale);
  }
  // itemcharge|itemId|chargeIndex — show the charge's spell icon
  if (trimmed.startsWith("itemcharge|")) {
    const parts = trimmed.split("|");
    const itemId = parts[1];
    const chargeIndex =
      parts.length >= 3 ? (parseInt(parts[2], 10) as 1 | 2) : 1;
    const charge = charges.find(
      (c) => c.itemId === itemId && c.chargeIndex === chargeIndex,
    );
    if (charge) return getIconBackground(charge.icon, sizeInPx);
    // fallback to item icon if charge not found
    const item = items.find((i) => i.id === itemId);
    if (item) return getItemImageUrl2(item.icon, itemScale);
  }
  return undefined;
};

const getLineTone = (line: string) => {
  if (line.startsWith("spell|")) return "Spell";
  if (line.startsWith("ability|")) return "Ability";
  if (line.startsWith("style|")) return "Style";
  if (line.startsWith("itemcharge|")) return "Charge";
  if (line.startsWith("useitem|")) return "Item";
  if (line.startsWith("cmd|")) return "Command";
  return "Action";
};

const getItemChargeName = (
  line: string,
  charges?: MacroEditorCharge[],
): string | undefined => {
  // Format: itemcharge|ITEM_ID|CHARGE_INDEX
  if (!line.startsWith("itemcharge|")) return undefined;
  const parts = line.split("|");
  if (parts.length < 2) return undefined;
  if (charges && charges.length > 0) {
    const itemId = parts[1];
    const chargeIndex =
      parts.length >= 3 ? (parseInt(parts[2], 10) as 1 | 2) : 1;
    const charge = charges.find(
      (c) => c.itemId === itemId && c.chargeIndex === chargeIndex,
    );
    if (charge) return charge.spellName;
  }
  // Fallback: parse name from ID
  const rawId = parts[1].replace(/^\d+_/, "");
  return rawId.replace(/_/g, " ");
};

const getDisplayTextForMacroLine = (
  line: string,
  actions?: BuilderSkillOption[],
  charges?: MacroEditorCharge[],
  items?: MacroEditorItem[],
) => {
  const trimmedLine = line.trim();
  if (!trimmedLine) return "";

  // spell|lineKey|spellId
  if (trimmedLine.startsWith("spell|")) {
    const parts = trimmedLine.split("|");
    if (actions) {
      const spellId = parseInt(parts[2], 10);
      const lineKey = parts[1];
      const match = actions.find(
        (a) =>
          a.builderType === "spells" &&
          a.id === spellId &&
          a.lineKey === lineKey,
      );
      if (match) return match.name;
    }
    return parts[2] ? `${parts[1]} #${parts[2]}` : (parts[1] ?? trimmedLine);
  }

  // style|styleId
  if (trimmedLine.startsWith("style|")) {
    const parts = trimmedLine.split("|");
    if (actions) {
      const styleId = parseInt(parts[1], 10);
      const match = actions.find(
        (a) => a.builderType === "styles" && a.id === styleId,
      );
      if (match) return match.name;
    }
    return parts[1] ?? trimmedLine;
  }

  // ability|keyName
  if (trimmedLine.startsWith("ability|")) {
    const parts = trimmedLine.split("|");
    if (actions) {
      const keyName = parts[1];
      const match = actions.find(
        (a) => a.builderType === "abilities" && a.lineKey === keyName,
      );
      if (match) return match.name;
    }
    return parts[1] ?? trimmedLine;
  }

  // itemcharge|itemId|chargeIndex
  const chargeName = getItemChargeName(trimmedLine, charges);
  if (chargeName) return chargeName;

  // useitem|itemId
  if (trimmedLine.startsWith("useitem|")) {
    const itemId = trimmedLine.slice("useitem|".length);
    // Named weapon slots
    if (itemId === "righthand") return "Right Hand Weapon";
    if (itemId === "lefthand") return "Left Hand Weapon";
    if (itemId === "twohand") return "Two-Hand Weapon";
    if (itemId === "distance") return "Ranged Weapon";
    const item = items?.find((i) => i.id === itemId);
    return item ? item.name : itemId;
  }

  // cmd|/verbatim command
  if (trimmedLine.startsWith("cmd|")) {
    return trimmedLine.slice("cmd|".length);
  }

  return trimmedLine;
};

const getSkillForMacroLine = (line: string, actions: BuilderSkillOption[]) => {
  const trimmed = line.trim();

  if (trimmed.startsWith("spell|")) {
    const parts = trimmed.split("|");
    const spellId = parseInt(parts[2], 10);
    const lineKey = parts[1];
    return actions.find(
      (a) =>
        a.builderType === "spells" && a.id === spellId && a.lineKey === lineKey,
    );
  }

  if (trimmed.startsWith("style|")) {
    const styleId = parseInt(trimmed.split("|")[1], 10);
    return actions.find((a) => a.builderType === "styles" && a.id === styleId);
  }

  if (trimmed.startsWith("ability|")) {
    const keyName = trimmed.split("|")[1];
    return actions.find(
      (a) => a.builderType === "abilities" && a.lineKey === keyName,
    );
  }

  if (trimmed.startsWith("itemcharge|")) {
    const parts = trimmed.split("|");
    const itemId = parts[1];
    const chargeIndex =
      parts.length >= 3 ? (parseInt(parts[2], 10) as 1 | 2) : 1;
    return actions.find(
      (a) =>
        a.builderType === "charges" &&
        a.lineKey === itemId &&
        a.chargeIndex === chargeIndex,
    );
  }

  if (trimmed.startsWith("useitem|")) {
    const weaponSlot = trimmed.slice("useitem|".length);
    return actions.find(
      (a) => a.builderType === "weapons" && a.weaponSlot === weaponSlot,
    );
  }

  return undefined;
};

function Macros() {
  const { setPlayerInfo, authStatus } = usePlayerInfo();

  const handleWebsocketMsg = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type == MessageType.ClientState) {
      getCurrentWebviewWindow().destroy();
    } else if (message.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  };

  useListen("btwebsocketmessage", handleWebsocketMsg);

  const [existingMacros, setExistingMacros] = useState<Macro[]>([]);
  const [selectedMacroId, setSelectedMacroId] = useState<string | undefined>();
  const [pageTab, setPageTab] = useState<PageTab>("macros");
  const [isChangingIcon, setIsChangingIcon] = useState(false);
  const [iconSearch, setIconSearch] = useState("");
  const [macroSearch, setMacroSearch] = useState("");
  const [builderSearch, setBuilderSearch] = useState("");
  const [popularSearch, setPopularSearch] = useState("");
  const [activeSlotIndex, setActiveSlotIndex] = useState(0);
  const [builderTab, setBuilderTab] = useState<ActionBuilderTab>("spells");
  const [commandInput, setCommandInput] = useState("");
  const [visibleSlotCount, setVisibleSlotCount] = useState(3);
  const [isLoading, setIsLoading] = useState(true);
  const [abilities, setAbilities] = useState<MacroEditorSkill[]>([]);
  const [spells, setSpells] = useState<MacroEditorSkill[]>([]);
  const [styles, setStyles] = useState<MacroEditorSkill[]>([]);
  const [charges, setCharges] = useState<MacroEditorCharge[]>([]);
  const [items, setItems] = useState<MacroEditorItem[]>([]);
  const [pendingDeleteId, setPendingDeleteId] = useState<string | null>(null);
  const [dragSlotIndex, setDragSlotIndex] = useState<number | null>(null);
  const [dragOverSlotIndex, setDragOverSlotIndex] = useState<number | null>(
    null,
  );
  const [iconVersion, setIconVersion] = useState<IconVersion>(() =>
    localStorage.getItem(ICON_VERSION_KEY) === "new" ? "new" : "old",
  );

  const toggleIconVersion = () => {
    setIconVersion((v) => {
      const next: IconVersion = v === "old" ? "new" : "old";
      localStorage.setItem(ICON_VERSION_KEY, next);
      return next;
    });
  };
  const dragTypeRef = useRef<"slot" | "skill" | null>(null);
  const dragSkillRef = useRef<BuilderSkillOption | null>(null);

  const deferredMacroSearch = useDeferredValue(macroSearch);
  const deferredBuilderSearch = useDeferredValue(builderSearch);
  const deferredPopularSearch = useDeferredValue(popularSearch);

  const currentMacro = existingMacros.find(
    (macro) => macro.objectId === selectedMacroId,
  );
  const currentMacroSlots = currentMacro
    ? getEditableMacroSlots(currentMacro.command)
    : Array.from({ length: MACRO_SLOT_COUNT }, () => "");
  const searchableActionItems: BuilderSkillOption[] = [
    ...spells.map((item) => ({ ...item, builderType: "spells" as const })),
    ...abilities.map((item) => ({
      ...item,
      builderType: "abilities" as const,
    })),
    ...styles.map((item) => ({
      ...item,
      builderType: "styles" as const,
      iconLocation: item.icon,
    })),
    ...WEAPON_SLOTS.map((w) => ({
      id: 0,
      name: w.label,
      icon: 0,
      level: 0,
      lineKey: w.slot,
      lineName: w.sub,
      builderType: "weapons" as const,
      weaponSlot: w.slot,
    })),
    ...charges.map((charge) => {
      const item = items.find((i) => i.id === charge.itemId);
      return {
        id: charge.icon,
        name: charge.spellName,
        icon: charge.icon,
        level: 0,
        lineKey: charge.itemId,
        lineName: `${item?.name ?? charge.itemId} · Charge ${charge.chargeIndex}`,
        builderType: "charges" as const,
        chargeIndex: charge.chargeIndex,
      };
    }),
  ];
  const currentMacroSlotSkills = currentMacroSlots.map((slot) =>
    getSkillForMacroLine(slot, searchableActionItems),
  );
  const filledSlotCount = currentMacro
    ? getMacroLines(currentMacro.command).length
    : 0;
  const dirtyMacroCount = existingMacros.filter((macro) => macro.dirty).length;
  const activeSlotValue = currentMacroSlots[activeSlotIndex] ?? "";
  const activeSkill = currentMacroSlotSkills[activeSlotIndex];
  const activeSlotTone = activeSlotValue
    ? getLineTone(activeSlotValue)
    : "Open";
  const activeSlotToneColor =
    activeSlotTone === "Spell"
      ? "text-sky-300 border-sky-500/40 bg-sky-950/40"
      : activeSlotTone === "Ability"
        ? "text-emerald-300 border-emerald-500/40 bg-emerald-950/40"
        : activeSlotTone === "Style"
          ? "text-orange-300 border-orange-500/40 bg-orange-950/40"
          : activeSlotTone === "Charge"
            ? "text-violet-300 border-violet-500/40 bg-violet-950/40"
            : activeSlotTone === "Item"
              ? "text-amber-300 border-amber-500/40 bg-amber-950/40"
              : activeSlotTone === "Command"
                ? "text-rose-300 border-rose-500/40 bg-rose-950/40"
                : "text-neutral-300 border-neutral-500/30 bg-neutral-900/70";
  const activeSlotLabel = activeSlotValue
    ? activeSkill?.name ||
      getDisplayTextForMacroLine(
        activeSlotValue,
        searchableActionItems,
        charges,
        items,
      )
    : "Choose an action or command for this slot";
  const activeSlotIconBackground = getSlotIconBackground(
    activeSlotValue,
    activeSkill,
    items,
    charges,
    52,
  );

  const filteredMacros = existingMacros.filter((macro) => {
    const query = deferredMacroSearch.trim().toLowerCase();
    if (!query) return true;
    return (
      macro.name.toLowerCase().includes(query) ||
      macro.command.toLowerCase().includes(query)
    );
  });

  const filteredActionItems = searchableActionItems.filter((item) => {
    if (builderTab === "command") return false;
    if (item.builderType !== builderTab) return false;
    const query = deferredBuilderSearch.trim().toLowerCase();
    if (!query) return true;

    return (
      item.name.toLowerCase().includes(query) ||
      BUILDER_LABELS[item.builderType as Exclude<ActionBuilderTab, "command">]
        .toLowerCase()
        .includes(query) ||
      item.category?.toLowerCase().includes(query) ||
      item.lineName?.toLowerCase().includes(query)
    );
  });

  const filteredPopularMacros = POPULAR_MACROS.filter((template) => {
    const query = deferredPopularSearch.trim().toLowerCase();
    if (!query) return true;

    return (
      template.name.toLowerCase().includes(query) ||
      template.description.toLowerCase().includes(query) ||
      template.tags.some((tag) => tag.includes(query))
    );
  });

  useEffect(() => {
    void loadData();
  }, []);

  useEffect(() => {
    setActiveSlotIndex(0);
    const filledCount = currentMacro
      ? getMacroLines(currentMacro.command).length
      : 0;
    setVisibleSlotCount(Math.max(3, filledCount));
  }, [selectedMacroId]);

  // Trim trailing empty slots that aren't the currently active slot
  useEffect(() => {
    if (!currentMacro) return;
    const slots = getEditableMacroSlots(currentMacro.command);
    setVisibleSlotCount((count) => {
      let newCount = count;
      while (
        newCount > 3 &&
        newCount - 1 !== activeSlotIndex &&
        !slots[newCount - 1]
      ) {
        newCount--;
      }
      return newCount;
    });
  }, [activeSlotIndex, currentMacro]);

  const loadData = async () => {
    setIsLoading(true);

    try {
      const editorData = await getMacroEditorData();
      if (!editorData.success) {
        alert(editorData.error || "Error loading macro editor data");
        setExistingMacros([]);
        setAbilities([]);
        setSpells([]);
        setStyles([]);
        setCharges([]);
        setItems([]);
        return;
      }

      const macros = (editorData.macros || []).map((m) => ({
        ...m,
        dirty: false,
      })) as MacroEditorMacro[];
      setExistingMacros(macros);
      setSelectedMacroId((selectedId) => selectedId || macros[0]?.objectId);
      setAbilities(editorData.abilities || []);
      setSpells(editorData.spells || []);
      setStyles(editorData.styles || []);
      setCharges(editorData.charges || []);
      setItems(editorData.items || []);
    } catch (error) {
      console.error("[Macros] Failed to load macro editor data", error);
      alert("Failed to load macro editor data.");
      setExistingMacros([]);
      setAbilities([]);
      setSpells([]);
      setStyles([]);
      setCharges([]);
      setItems([]);
    } finally {
      setIsLoading(false);
    }
  };

  const updateMacro = (
    macroId: string | undefined,
    updater: (macro: Macro) => Macro,
  ) => {
    if (!macroId) return;

    setExistingMacros((current) =>
      current.map((macro) =>
        macro.objectId === macroId ? updater(macro) : macro,
      ),
    );
  };

  const updateMacroSlots = (
    macroId: string | undefined,
    updater: (slots: string[]) => string[],
  ) => {
    if (!macroId) return;

    updateMacro(macroId, (macro) => {
      const currentSlots = getEditableMacroSlots(macro.command);
      const nextSlots = updater([...currentSlots])
        .slice(0, MACRO_SLOT_COUNT)
        .map((slot) => slot.trim());

      return {
        ...macro,
        command: buildMacroCommand(nextSlots.filter((slot) => slot.length > 0)),
        dirty: true,
      };
    });
  };

  const assignActionToSlot = (
    skill: BuilderSkillOption,
    targetIndex?: number,
  ) => {
    if (!currentMacro?.objectId) return;
    const slotIndex = targetIndex ?? activeSlotIndex;

    let line: string;
    if (skill.builderType === "spells") {
      line = `spell|${skill.lineKey}|${skill.id}`;
    } else if (skill.builderType === "styles") {
      line = `style|${skill.id}`;
    } else if (skill.builderType === "weapons" && skill.weaponSlot) {
      line = `useitem|${skill.weaponSlot}`;
    } else if (
      skill.builderType === "charges" &&
      skill.chargeIndex !== undefined
    ) {
      line = `itemcharge|${skill.lineKey}|${skill.chargeIndex}`;
    } else {
      // ability: lineKey holds Ability.KeyName
      line = `ability|${skill.lineKey}`;
    }

    const nextSlots = [...currentMacroSlots];
    nextSlots[slotIndex] = line;

    updateMacro(currentMacro.objectId, (macro) => ({
      ...macro,
      command: buildMacroCommand(nextSlots.filter((slot) => slot.length > 0)),
      icon:
        macro.icon === DEFAULT_ICON && skill.builderType === "spells"
          ? skill.icon
          : macro.icon,
      dirty: true,
    }));

    const nextEmptyIndex = nextSlots.findIndex(
      (slot, index) => index > slotIndex && slot.length === 0,
    );

    if (nextEmptyIndex !== -1) {
      setVisibleSlotCount((c) => Math.max(c, nextEmptyIndex + 1));
      setActiveSlotIndex(nextEmptyIndex);
      return;
    }

    const nextIndex = Math.min(slotIndex + 1, MACRO_SLOT_COUNT - 1);
    setVisibleSlotCount((c) => Math.max(c, nextIndex + 1));
    setActiveSlotIndex(nextIndex);
  };

  const reorderSlots = (fromIndex: number, toIndex: number) => {
    if (!currentMacro?.objectId) return;
    updateMacroSlots(currentMacro.objectId, (slots) => {
      const next = [...slots];
      const [moved] = next.splice(fromIndex, 1);
      next.splice(toIndex, 0, moved);
      return next;
    });
    setActiveSlotIndex(toIndex);
  };

  const clearSlot = (slotIndex: number) => {
    if (!currentMacro?.objectId) return;
    updateMacroSlots(currentMacro.objectId, (slots) => {
      slots[slotIndex] = "";
      return slots;
    });
    setActiveSlotIndex(slotIndex);
  };

  const saveCurrentMacro = async () => {
    if (!currentMacro) return;

    const response = await createMacro(currentMacro);
    if (response.error) {
      alert("Failed to save macro: " + response.error);
      return;
    }

    updateMacro(currentMacro.objectId, (macro) => ({ ...macro, dirty: false }));
  };

  const onCreateMacro = async (seed?: Partial<Macro>) => {
    const macro: Macro = {
      objectId: "",
      name: seed?.name ?? "New Macro",
      icon: seed?.icon ?? DEFAULT_ICON,
      command: seed?.command ?? "",
      dirty: false,
    };

    const response = await createMacro(macro);
    if (response.error) {
      alert("Failed to create macro: " + response.error);
      return;
    }

    macro.objectId = response.objectId;
    setExistingMacros((current) => [...current, macro]);
    setSelectedMacroId(macro.objectId);
    setPageTab("macros");
  };

  const onDeleteMacro = async (macroId: string) => {
    setPendingDeleteId(macroId);
  };

  const confirmDeleteMacro = async () => {
    if (!pendingDeleteId) return;
    const macroId = pendingDeleteId;
    setPendingDeleteId(null);
    const response = await deleteMacro(macroId);
    if (response.error) {
      alert("Failed to delete macro: " + response.error);
      return;
    }
    setExistingMacros((current) =>
      current.filter((m) => m.objectId !== macroId),
    );
    if (selectedMacroId === macroId) setSelectedMacroId(undefined);
  };

  const onAddPopularMacro = async (template: PopularMacroTemplate) => {
    await onCreateMacro({
      name: template.name,
      icon: template.icon,
      command: buildMacroCommand(
        getMacroLines(template.command).slice(0, MACRO_SLOT_COUNT),
      ),
    });
  };

  return (
    <BTUIWindow
      containerClassName="bg_152p w-[1092px] h-[756px]"
      type={WindowType.Macros}
      width={1092}
      height={756}
      authStatus={authStatus}
    >
      <div id="mainBTUI">
        {/* Right border overlay — bg_152p cover-scales to 1151×756 on this container,
            clipping the right 59px. This div pins the right edge of the frame image. */}
        <div
          style={{
            position: "absolute",
            top: 0,
            right: 0,
            bottom: 0,
            width: "20px",
            backgroundImage: "url(/client/bg_152pn.jpg)",
            backgroundPosition: "right top",
            backgroundSize: "1151px 756px",
            backgroundRepeat: "no-repeat",
            pointerEvents: "none",
            zIndex: 50,
          }}
        />
        <main className="relative pl-[11px] pr-[20px] select-none text-base text-white">
          {pendingDeleteId && (
            <ConfirmDialog
              title="Delete Macro"
              text="Are you sure you want to delete this macro? This cannot be undone."
              onConfirm={() => void confirmDeleteMacro()}
              onCancel={() => setPendingDeleteId(null)}
            />
          )}
          <div
            data-tauri-drag-region
            className="h-[42px] leading-[40px] absolute top-0 font-bold text-lg left-0 w-full text-center"
          >
            Macros
          </div>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-0 top-0 w-[30px] h-[30px]"
          ></button>

          <div className="w-full pl-4 pr-1 pt-10 pb-6 h-[756px] flex flex-col">
            <div className="flex items-center gap-2 mb-3">
              <DAoCButton
                onClick={() => setPageTab("macros")}
                className={`w-[160px] ${pageTab === "macros" ? "current" : ""}`}
              >
                My Macros
              </DAoCButton>
              <DAoCButton
                onClick={() => setPageTab("popular")}
                className={`w-[160px] ${pageTab === "popular" ? "current" : ""}`}
              >
                Popular Macros
              </DAoCButton>
              {/* Icon style toggle */}
              <button
                onClick={toggleIconVersion}
                title={
                  iconVersion === "new"
                    ? "Switch to classic icons"
                    : "Switch to new icons"
                }
                className="ml-auto flex items-center gap-2 rounded-lg border border-neutral-700/60 bg-neutral-900/60 px-3 py-1.5 hover:border-neutral-500/60 transition-colors cursor-pointer select-none focus:outline-none"
              >
                <span
                  className={`text-[11px] font-medium transition-colors ${iconVersion === "old" ? "text-neutral-100" : "text-neutral-500"}`}
                >
                  Classic
                </span>
                {/* track */}
                <div
                  className={`relative w-[34px] h-[18px] shrink-0 rounded-full overflow-hidden transition-colors duration-200 ${iconVersion === "new" ? "bg-amber-500" : "bg-neutral-600"}`}
                >
                  <span
                    className={`absolute top-[2px] h-[14px] w-[14px] rounded-full bg-white shadow-sm transition-all duration-200 ${iconVersion === "new" ? "left-[18px]" : "left-[2px]"}`}
                  />
                </div>
                <span
                  className={`text-[11px] font-medium transition-colors ${iconVersion === "new" ? "text-amber-300" : "text-neutral-500"}`}
                >
                  New
                </span>
              </button>
            </div>

            {isLoading && (
              <div className="flex-1 flex items-center justify-center text-lg text-neutral-200">
                Loading macro editor...
              </div>
            )}
            {!isLoading && pageTab === "macros" && (
              <div className="flex-1 flex flex-col gap-3 min-h-0">
                <section className="shrink-0 rounded-2xl border border-amber-400/20 bg-[linear-gradient(135deg,rgba(10,10,10,0.92),rgba(28,18,8,0.9))] px-4 py-3 shadow-[0_18px_50px_rgba(0,0,0,0.35)]">
                  <div className="flex items-start justify-between gap-4">
                    <div className="min-w-0">
                      <div className="text-[10px] font-semibold uppercase tracking-[0.3em] text-amber-200/80">
                        Macro Workshop
                      </div>
                      <div className="mt-1 text-2xl font-semibold text-white">
                        {currentMacro?.name || "Build cleaner combat sequences"}
                      </div>
                      <div className="mt-1 text-sm text-neutral-400">
                        Assemble up to {MACRO_SLOT_COUNT} steps, swap icons, and
                        tune each slot without losing the overall flow.
                      </div>
                    </div>
                    <div className="grid grid-cols-3 gap-2 shrink-0">
                      <div className="rounded-xl border border-white/10 bg-white/5 px-3 py-2 text-right min-w-[92px]">
                        <div className="text-[10px] uppercase tracking-[0.2em] text-neutral-500">
                          Library
                        </div>
                        <div className="mt-1 text-xl font-semibold text-white">
                          {existingMacros.length}
                        </div>
                        <div className="text-[11px] text-neutral-400">
                          saved macros
                        </div>
                      </div>
                      <div className="rounded-xl border border-white/10 bg-white/5 px-3 py-2 text-right min-w-[92px]">
                        <div className="text-[10px] uppercase tracking-[0.2em] text-neutral-500">
                          Filled
                        </div>
                        <div className="mt-1 text-xl font-semibold text-white">
                          {filledSlotCount}
                        </div>
                        <div className="text-[11px] text-neutral-400">
                          of {MACRO_SLOT_COUNT} slots
                        </div>
                      </div>
                      <div className="rounded-xl border border-white/10 bg-white/5 px-3 py-2 text-right min-w-[92px]">
                        <div className="text-[10px] uppercase tracking-[0.2em] text-neutral-500">
                          Focus
                        </div>
                        <div className="mt-1 text-xl font-semibold text-white">
                          {activeSlotIndex + 1}
                        </div>
                        <div className="text-[11px] text-neutral-400">
                          active slot
                        </div>
                      </div>
                    </div>
                  </div>
                  <div className="mt-3 flex items-center gap-3">
                    <div className="h-2 flex-1 overflow-hidden rounded-full bg-black/40">
                      <div
                        className="h-full rounded-full bg-[linear-gradient(90deg,rgba(251,191,36,0.95),rgba(249,115,22,0.85))] transition-all"
                        style={{
                          width: `${(filledSlotCount / MACRO_SLOT_COUNT) * 100}%`,
                        }}
                      />
                    </div>
                    <div className="text-xs text-neutral-400">
                      {filledSlotCount === 0
                        ? "No actions assigned yet"
                        : `${filledSlotCount} slot${filledSlotCount === 1 ? "" : "s"} ready`}
                    </div>
                  </div>
                </section>

                <div className="flex-1 flex gap-4 min-h-0">
                  <section className="w-[236px] shrink-0 rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(22,22,24,0.94),rgba(10,10,10,0.82))] p-3 flex flex-col min-h-0 shadow-[0_10px_35px_rgba(0,0,0,0.25)]">
                    <div className="flex items-center justify-between mb-3 shrink-0">
                      <span className="text-[10px] font-semibold uppercase tracking-[0.25em] text-neutral-300">
                        My Macros
                      </span>
                      <DAoCButton
                        className="py-1 px-2.5 text-xs"
                        onClick={() => void onCreateMacro()}
                      >
                        + New
                      </DAoCButton>
                    </div>
                    <div className="mb-3 shrink-0 rounded-xl border border-white/8 bg-black/20 p-2">
                      <input
                        value={macroSearch}
                        onChange={(event) => setMacroSearch(event.target.value)}
                        placeholder="Search macros..."
                        className="w-full bg-neutral-950/70 border border-neutral-700/60 rounded-lg px-3 py-1.5 text-sm focus:outline-none focus:border-amber-400/60 placeholder-neutral-500"
                      />
                      <div className="mt-2 flex items-center justify-between px-1 text-[11px] text-neutral-500">
                        <span>{filteredMacros.length} shown</span>
                        <span>{dirtyMacroCount} unsaved</span>
                      </div>
                    </div>
                    <div className="flex-1 overflow-y-auto flex flex-col gap-1.5 pr-0.5 min-h-0">
                      {filteredMacros.map((macro) => {
                        const lines = getMacroLines(macro.command);
                        const isSelected =
                          currentMacro?.objectId === macro.objectId;
                        return (
                          <button
                            key={macro.objectId}
                            onClick={() => setSelectedMacroId(macro.objectId)}
                            className={`text-left rounded-xl border px-2.5 py-2.5 transition-all ${
                              isSelected
                                ? "border-amber-400/60 bg-amber-950/25 shadow-[0_0_8px_rgba(251,191,36,0.1)]"
                                : "border-neutral-800/60 bg-neutral-900/40 hover:border-neutral-600/60"
                            }`}
                          >
                            <div className="flex items-center gap-2">
                              <div className="relative shrink-0">
                                <div
                                  className="w-[28px] h-[28px] rounded-md border border-neutral-700/50 bg-neutral-800"
                                  style={{
                                    background: getIconBackground(
                                      macro.icon,
                                      28,
                                    ),
                                  }}
                                />
                                {macro.dirty && (
                                  <div className="absolute -right-1 -top-1 h-2.5 w-2.5 rounded-full border border-neutral-950 bg-amber-400" />
                                )}
                              </div>
                              <div className="min-w-0 flex-1">
                                <div
                                  className={`text-xs font-semibold truncate ${
                                    isSelected
                                      ? "text-amber-200"
                                      : "text-neutral-200"
                                  }`}
                                >
                                  {macro.name}
                                </div>
                                <div className="text-[10px] text-neutral-400 truncate">
                                  {lines.length} action
                                  {lines.length !== 1 ? "s" : ""}
                                  {macro.dirty ? " - unsaved" : ""}
                                </div>
                              </div>
                            </div>
                          </button>
                        );
                      })}
                      {filteredMacros.length === 0 && (
                        <div className="rounded-lg border border-dashed border-neutral-700/40 p-4 text-xs text-neutral-400 text-center">
                          No macros found.
                        </div>
                      )}
                    </div>
                  </section>

                  <section className="w-[300px] shrink-0 flex flex-col gap-2.5 min-h-0">
                    {!currentMacro ? (
                      <div className="flex-1 rounded-xl border border-dashed border-neutral-700/40 flex items-center justify-center">
                        <div className="text-center text-neutral-400 text-sm px-8">
                          Select or create a macro to begin building your
                          sequence.
                        </div>
                      </div>
                    ) : (
                      <>
                        <div className="rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(24,24,28,0.96),rgba(14,14,18,0.82))] px-3 py-3 flex items-center gap-3 shrink-0 shadow-[0_10px_35px_rgba(0,0,0,0.22)]">
                          <button
                            onClick={() =>
                              setIsChangingIcon((current) => !current)
                            }
                            className="relative w-[46px] h-[46px] rounded-lg border border-neutral-700/60 bg-neutral-800 shrink-0 hover:border-amber-400/50 transition-colors"
                            style={{
                              background: getIconBackground(
                                currentMacro.icon,
                                46,
                              ),
                            }}
                          >
                            {isChangingIcon && (
                              <div className="absolute left-0 top-[56px] z-20 w-[360px] rounded-xl border border-neutral-700 bg-neutral-950 p-4 shadow-2xl">
                                <div className="flex items-center justify-between mb-3">
                                  <div className="text-sm font-semibold">
                                    Choose Icon
                                  </div>
                                  <button
                                    onClick={() => setIsChangingIcon(false)}
                                    className="text-xs text-neutral-400 hover:text-white"
                                  >
                                    Close
                                  </button>
                                </div>
                                <div className="max-h-[240px] overflow-y-auto grid grid-cols-5 gap-2 pr-1">
                                  {ICON_CHOICES.map((spell) => (
                                    <button
                                      key={spell.spellId}
                                      onClick={() => {
                                        updateMacro(
                                          currentMacro.objectId,
                                          (macro) => ({
                                            ...macro,
                                            icon: spell.spellId,
                                            dirty: true,
                                          }),
                                        );
                                        setIsChangingIcon(false);
                                      }}
                                      className="w-[56px] h-[56px] rounded-md border border-neutral-700 bg-neutral-900"
                                      style={{
                                        background: renderSpellIcon(
                                          spell.iconLocation,
                                          56 / 64,
                                        ),
                                      }}
                                    />
                                  ))}
                                </div>
                              </div>
                            )}
                          </button>
                          <div className="flex-1 min-w-0">
                            <div className="mb-1 flex items-center gap-2">
                              <span className="rounded-full border border-amber-400/30 bg-amber-950/40 px-2 py-0.5 text-[10px] font-semibold uppercase tracking-[0.2em] text-amber-200">
                                Slot {activeSlotIndex + 1}
                              </span>
                              <span className="text-[10px] uppercase tracking-[0.2em] text-neutral-500">
                                {filledSlotCount} of {MACRO_SLOT_COUNT} assigned
                              </span>
                            </div>
                            <input
                              value={currentMacro.name}
                              onChange={(event) =>
                                updateMacro(currentMacro.objectId, (macro) => ({
                                  ...macro,
                                  name: event.target.value,
                                  dirty: true,
                                }))
                              }
                              className="bg-transparent text-sm font-semibold focus:outline-none w-full text-neutral-100"
                            />
                            <div className="text-[10px] text-neutral-400 uppercase tracking-widest mt-0.5">
                              {filledSlotCount} actions
                              {currentMacro.dirty ? " - unsaved" : ""}
                            </div>
                            <div className="mt-2 h-1.5 overflow-hidden rounded-full bg-black/30">
                              <div
                                className="h-full rounded-full bg-[linear-gradient(90deg,rgba(251,191,36,0.95),rgba(250,204,21,0.7))] transition-all"
                                style={{
                                  width: `${(filledSlotCount / MACRO_SLOT_COUNT) * 100}%`,
                                }}
                              />
                            </div>
                          </div>
                          <DAoCButton
                            className="py-1.5 px-3 text-xs shrink-0"
                            onClick={() => void saveCurrentMacro()}
                          >
                            Save
                          </DAoCButton>
                        </div>

                        <div className="flex-1 rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(20,20,22,0.98),rgba(12,12,14,0.82))] p-3 flex flex-col min-h-0 shadow-[0_10px_35px_rgba(0,0,0,0.2)]">
                          <div className="mb-3 shrink-0 rounded-xl border border-white/8 bg-black/20 p-2.5">
                            <div className="flex items-center justify-between gap-3">
                              <div>
                                <div className="text-[10px] uppercase tracking-[0.25em] text-neutral-300">
                                  Execution Sequence
                                </div>
                                <div className="mt-1 text-xs text-neutral-400">
                                  Active slot receives anything you click in the
                                  library.
                                </div>
                              </div>
                              <div
                                className={`rounded-full border px-2.5 py-1 text-[10px] font-semibold uppercase tracking-[0.2em] ${activeSlotToneColor}`}
                              >
                                {activeSlotTone}
                              </div>
                            </div>
                          </div>
                          <div className="flex-1 overflow-y-auto flex flex-col gap-1 pr-0.5 min-h-0">
                            {currentMacroSlots
                              .slice(0, visibleSlotCount)
                              .map((slot, index) => {
                                const skill = currentMacroSlotSkills[index];
                                const isActive = activeSlotIndex === index;
                                const isFilled = !!slot;
                                const tone = isFilled
                                  ? getLineTone(slot)
                                  : null;
                                const toneColor =
                                  tone === "Spell"
                                    ? "text-sky-400"
                                    : tone === "Ability"
                                      ? "text-emerald-400"
                                      : tone === "Style"
                                        ? "text-orange-400"
                                        : tone === "Charge"
                                          ? "text-purple-400"
                                          : tone === "Item"
                                            ? "text-amber-400"
                                            : tone === "Command"
                                              ? "text-neutral-300"
                                              : "text-neutral-400";

                                return (
                                  <button
                                    key={index}
                                    onClick={() => setActiveSlotIndex(index)}
                                    className={`flex items-center gap-3 rounded-xl px-3 py-2.5 border transition-all group text-left ${
                                      isActive
                                        ? "border-amber-400/70 bg-[linear-gradient(90deg,rgba(69,43,8,0.72),rgba(37,24,10,0.38))] shadow-[0_0_14px_rgba(251,191,36,0.12)]"
                                        : isFilled
                                          ? "border-neutral-700/60 bg-neutral-800/40 hover:border-neutral-600"
                                          : "border-dashed border-neutral-700/40 bg-transparent hover:border-neutral-600/50"
                                    }`}
                                  >
                                    <div
                                      className={`w-[24px] h-[24px] rounded-full flex items-center justify-center text-[10px] font-bold shrink-0 ${
                                        isActive
                                          ? "bg-amber-400 text-neutral-900"
                                          : "bg-neutral-800 text-neutral-300"
                                      }`}
                                    >
                                      {index + 1}
                                    </div>
                                    <div
                                      className="w-[40px] h-[40px] rounded-md shrink-0 bg-neutral-800/60"
                                      style={{
                                        background: getSlotIconBackground(
                                          slot,
                                          skill,
                                          items,
                                          charges,
                                          40,
                                        ),
                                        boxShadow: skill
                                          ? `inset 0 0 0 2px ${BORDER_COLOR[getSkillBorderId(skill)] ?? BORDER_COLOR[-1]}`
                                          : "inset 0 0 0 1px rgba(255,255,255,0.1)",
                                        imageRendering: "pixelated",
                                      }}
                                    />
                                    {isFilled ? (
                                      <div className="flex-1 min-w-0">
                                        <div className="text-xs font-medium truncate text-neutral-100">
                                          {skill?.name ||
                                            getDisplayTextForMacroLine(
                                              slot,
                                              searchableActionItems,
                                              charges,
                                              items,
                                            )}
                                        </div>
                                        <div
                                          className={`text-[9px] uppercase tracking-wide ${toneColor}`}
                                        >
                                          {tone}
                                        </div>
                                      </div>
                                    ) : (
                                      <div className="flex-1 text-xs text-neutral-400 italic">
                                        Empty - click an action to assign
                                      </div>
                                    )}
                                    {isFilled && (
                                      <button
                                        onClick={(event) => {
                                          event.stopPropagation();
                                          clearSlot(index);
                                        }}
                                        className="opacity-0 group-hover:opacity-100 w-[18px] h-[18px] rounded flex items-center justify-center text-neutral-500 hover:text-white hover:bg-neutral-700/80 transition-all shrink-0 text-sm leading-none"
                                      >
                                        x
                                      </button>
                                    )}
                                  </button>
                                );
                              })}

                            {visibleSlotCount < MACRO_SLOT_COUNT && (
                              <button
                                onClick={() => {
                                  const next = visibleSlotCount;
                                  setVisibleSlotCount(visibleSlotCount + 1);
                                  setActiveSlotIndex(next);
                                }}
                                className="flex items-center gap-3 rounded-lg px-3 py-2 border border-dashed border-neutral-700/30 text-neutral-400 hover:text-neutral-200 hover:border-neutral-500/60 transition-all text-xs mt-0.5"
                              >
                                <div className="w-[24px] h-[24px] rounded-full flex items-center justify-center text-sm font-light shrink-0 bg-neutral-800/60 text-neutral-400">
                                  +
                                </div>
                                <span>Add slot</span>
                              </button>
                            )}
                          </div>
                        </div>
                      </>
                    )}
                  </section>

                  <section className="flex-1 flex flex-col gap-2.5 min-w-0 min-h-0">
                    <div className="rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(20,20,24,0.97),rgba(10,10,14,0.86))] px-3 py-3 shrink-0 shadow-[0_10px_35px_rgba(0,0,0,0.2)]">
                      <div className="mb-3 rounded-xl border border-white/8 bg-black/20 p-2.5">
                        <div className="flex items-start justify-between gap-3">
                          <div className="min-w-0">
                            <div className="text-[10px] font-semibold uppercase tracking-[0.25em] text-neutral-300">
                              Assigning To Slot {activeSlotIndex + 1}
                            </div>
                            <div className="mt-1 text-sm font-medium text-white truncate">
                              {activeSlotLabel}
                            </div>
                          </div>
                          <div
                            className="h-[52px] w-[52px] shrink-0 rounded-xl border border-neutral-700/60 bg-neutral-900/70"
                            style={{
                              background: activeSlotIconBackground,
                              boxShadow: activeSkill
                                ? `inset 0 0 0 2px ${BORDER_COLOR[getSkillBorderId(activeSkill)] ?? BORDER_COLOR[-1]}`
                                : "inset 0 0 0 1px rgba(255,255,255,0.08)",
                              imageRendering: "pixelated",
                            }}
                          />
                        </div>
                      </div>
                      <div className="flex items-center mb-2">
                        <span className="text-[10px] font-semibold uppercase tracking-widest text-neutral-300">
                          Action Library
                        </span>
                      </div>
                      <div className="flex gap-1.5 mb-2.5">
                        {(
                          [
                            "all",
                            "spells",
                            "abilities",
                            "styles",
                            "command",
                          ] as const
                        ).map((tab) => (
                          <button
                            key={tab}
                            onClick={() => setBuilderTab(tab)}
                            className={`px-2.5 py-1 rounded-md text-[10px] font-semibold uppercase tracking-wide border transition-all ${
                              builderTab === tab
                                ? tab === "spells"
                                  ? "border-sky-500/60 bg-sky-950/40 text-sky-300"
                                  : tab === "abilities"
                                    ? "border-emerald-500/60 bg-emerald-950/40 text-emerald-300"
                                    : tab === "styles"
                                      ? "border-orange-500/60 bg-orange-950/40 text-orange-300"
                                      : tab === "command"
                                        ? "border-rose-500/60 bg-rose-950/40 text-rose-300"
                                        : "border-amber-400/60 bg-amber-950/30 text-amber-300"
                                : "border-neutral-700/50 bg-neutral-900/40 text-neutral-400 hover:text-neutral-200 hover:border-neutral-600"
                            }`}
                          >
                            {tab === "all"
                              ? "All"
                              : tab === "command"
                                ? "Command"
                                : BUILDER_LABELS[
                                    tab as Exclude<ActionBuilderTab, "command">
                                  ] + "s"}
                          </button>
                        ))}
                      </div>
                      {builderTab !== "command" && (
                        <input
                          value={builderSearch}
                          onChange={(event) =>
                            setBuilderSearch(event.target.value)
                          }
                          placeholder="Search actions..."
                          className="w-full bg-neutral-950/70 border border-neutral-700/60 rounded-lg px-3 py-1.5 text-sm focus:outline-none focus:border-amber-400/60 placeholder-neutral-500"
                        />
                      )}
                    </div>

                    {builderTab === "command" ? (
                      <div className="flex-1 rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(20,20,24,0.97),rgba(10,10,14,0.86))] p-4 flex flex-col gap-3 shadow-[0_10px_35px_rgba(0,0,0,0.2)]">
                        <div className="text-[10px] uppercase tracking-widest text-neutral-300">
                          Custom Command
                        </div>
                        <div className="text-xs text-neutral-400">
                          Enter a raw command to assign to slot{" "}
                          {activeSlotIndex + 1}.
                        </div>
                        <textarea
                          value={commandInput}
                          onChange={(e) => setCommandInput(e.target.value)}
                          placeholder="e.g. /face\n/stick"
                          rows={4}
                          className="w-full bg-neutral-950/70 border border-neutral-700/60 rounded-lg px-3 py-2 text-sm focus:outline-none focus:border-rose-400/60 placeholder-neutral-500 resize-none font-mono"
                        />
                        <DAoCButton
                          className="py-1.5 px-4 text-xs self-end"
                          onClick={() => {
                            const text = commandInput.trim();
                            if (!text || !currentMacro?.objectId) return;
                            const nextSlots = [...currentMacroSlots];
                            nextSlots[activeSlotIndex] = `cmd|${text}`;
                            updateMacro(currentMacro.objectId, (macro) => ({
                              ...macro,
                              command: buildMacroCommand(
                                nextSlots.filter((s) => s.length > 0),
                              ),
                              dirty: true,
                            }));
                            setCommandInput("");
                          }}
                        >
                          Assign
                        </DAoCButton>
                      </div>
                    ) : (
                      <div className="flex-1 rounded-2xl border border-neutral-700/50 bg-[linear-gradient(180deg,rgba(20,20,24,0.97),rgba(10,10,14,0.86))] p-3 flex flex-col min-h-0 shadow-[0_10px_35px_rgba(0,0,0,0.2)]">
                        <div className="flex-1 overflow-y-auto flex flex-col gap-1.5 pr-0.5 min-h-0">
                          {filteredActionItems.map((skill, skillIndex) => {
                            const typeBadgeStyle =
                              skill.builderType === "spells"
                                ? "border-sky-700/60 bg-sky-950/40 text-sky-400"
                                : skill.builderType === "abilities"
                                  ? "border-emerald-700/60 bg-emerald-950/40 text-emerald-400"
                                  : "border-orange-700/60 bg-orange-950/40 text-orange-400";

                            return (
                              <button
                                key={`${skill.builderType}-${skillIndex}-${skill.id}-${skill.lineKey || skill.name}`}
                                onClick={() => assignActionToSlot(skill)}
                                className="flex items-center gap-3 rounded-xl border border-neutral-800/60 bg-neutral-900/40 px-3 py-2.5 hover:border-amber-400/30 hover:bg-amber-950/10 transition-all text-left"
                              >
                                <div className="relative w-[38px] h-[38px] shrink-0">
                                  <div
                                    className="w-full h-full rounded-md bg-neutral-800"
                                    style={{
                                      background:
                                        getSkillIconBackground(skill, 38) ??
                                        "#1a1a1a",
                                      boxShadow: `inset 0 0 0 2px ${BORDER_COLOR[getSkillBorderId(skill)] ?? BORDER_COLOR[-1]}`,
                                      imageRendering: "pixelated",
                                    }}
                                  />
                                  {skill.builderType === "spells" && (
                                    <SpellBadgeOverlay
                                      spellId={skill.id}
                                      size={38}
                                    />
                                  )}
                                </div>
                                <div className="flex-1 min-w-0">
                                  <div className="text-sm font-medium truncate text-neutral-100">
                                    {skill.name}
                                  </div>
                                  <div className="text-[11px] text-neutral-400 truncate">
                                    {skill.lineName || skill.category || ""}
                                  </div>
                                </div>
                                <div
                                  className={`shrink-0 rounded-full border px-2 py-0.5 text-[10px] uppercase tracking-wide ${typeBadgeStyle}`}
                                >
                                  {
                                    BUILDER_LABELS[
                                      skill.builderType as Exclude<
                                        ActionBuilderTab,
                                        "command"
                                      >
                                    ]
                                  }
                                </div>
                              </button>
                            );
                          })}
                          {filteredActionItems.length === 0 && (
                            <div className="rounded-lg border border-dashed border-neutral-700/40 px-4 py-12 text-center text-sm text-neutral-400">
                              No actions match your search.
                            </div>
                          )}
                        </div>
                      </div>
                    )}
                  </section>
                </div>
              </div>
            )}

            {!isLoading && pageTab === "popular" && (
              <div className="flex-1 rounded-lg border border-neutral-700 bg-neutral-950/65 p-4 flex flex-col min-h-0">
                <div className="flex items-center justify-between gap-4 mb-4">
                  <div>
                    <div className="text-xl font-semibold">Popular Macros</div>
                    <div className="text-sm text-neutral-400 mt-1">
                      Mocked starter macros for now. Click one to copy it to
                      your character instantly.
                    </div>
                  </div>

                  <input
                    value={popularSearch}
                    onChange={(event) => setPopularSearch(event.target.value)}
                    placeholder="Search templates"
                    className="w-[240px] bg-neutral-950 border border-neutral-700 rounded-md px-3 py-2 text-sm focus:outline-none focus:border-amber-300"
                  />
                </div>

                <div className="overflow-y-auto pr-1 grid grid-cols-2 gap-3">
                  {filteredPopularMacros.map((template) => (
                    <div
                      key={template.id}
                      className="rounded-lg border border-neutral-800 bg-neutral-900/60 p-4 flex flex-col"
                    >
                      <div className="flex items-start gap-3 mb-3">
                        <div
                          className="w-[64px] h-[64px] rounded-md border border-neutral-700 bg-neutral-800 shrink-0"
                          style={{
                            background: getIconBackground(template.icon, 64),
                          }}
                        ></div>
                        <div className="min-w-0 flex-1">
                          <div className="text-lg font-semibold">
                            {template.name}
                          </div>
                          <div className="text-sm text-neutral-400">
                            {template.description}
                          </div>
                        </div>
                      </div>

                      <div className="flex flex-wrap gap-2 mb-3">
                        {template.tags.map((tag) => (
                          <div
                            key={tag}
                            className="px-2 py-1 rounded-full bg-neutral-950 border border-neutral-700 text-[11px] uppercase tracking-wide text-neutral-300"
                          >
                            {tag}
                          </div>
                        ))}
                      </div>

                      <div className="rounded-md border border-neutral-800 bg-neutral-950/70 p-3 text-sm text-neutral-300 whitespace-pre-line mb-4 flex-1">
                        {buildMacroCommand(
                          getMacroLines(template.command)
                            .slice(0, MACRO_SLOT_COUNT)
                            .map((line) => getDisplayTextForMacroLine(line)),
                        )}
                      </div>

                      <DAoCButton
                        className="py-3 text-sm"
                        onClick={() => void onAddPopularMacro(template)}
                      >
                        Add To Character
                      </DAoCButton>
                    </div>
                  ))}

                  {filteredPopularMacros.length === 0 && (
                    <div className="col-span-2 rounded-lg border border-dashed border-neutral-700 px-4 py-16 text-center text-sm text-neutral-400">
                      No popular macros matched your search.
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>
        </main>

        {/* ── Icon Picker Overlay ── */}
        {isChangingIcon && currentMacro && (
          <div
            className="absolute inset-0 z-50 flex items-center justify-center bg-black/70"
            onClick={() => setIsChangingIcon(false)}
          >
            <div
              className="w-[560px] max-h-[520px] rounded-2xl border border-neutral-700 bg-neutral-950 shadow-2xl flex flex-col overflow-hidden"
              onClick={(e) => e.stopPropagation()}
            >
              {/* Header */}
              <div className="flex items-center justify-between px-5 py-3.5 border-b border-neutral-800 shrink-0">
                <div className="flex items-center gap-3">
                  <div
                    className="w-[36px] h-[36px] rounded-md border border-neutral-700 shrink-0"
                    style={{
                      background: getIconBackground(
                        currentMacro.icon,
                        36,
                        iconVersion,
                      ),
                      imageRendering: "pixelated",
                    }}
                  />
                  <div>
                    <div className="text-sm font-semibold text-white">
                      Choose Icon
                    </div>
                    <div className="text-[11px] text-neutral-400">
                      {currentMacro.name}
                    </div>
                  </div>
                </div>
                <button
                  onClick={() => setIsChangingIcon(false)}
                  className="w-[28px] h-[28px] rounded-md flex items-center justify-center text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors text-lg leading-none"
                >
                  ×
                </button>
              </div>

              {/* Search */}
              <div className="px-4 py-3 border-b border-neutral-800 shrink-0">
                <input
                  autoFocus
                  value={iconSearch}
                  onChange={(e) => setIconSearch(e.target.value)}
                  placeholder="Search icons…"
                  className="w-full bg-neutral-900 border border-neutral-700 rounded-lg px-3 py-2 text-sm focus:outline-none focus:border-amber-400/60 placeholder-neutral-500"
                />
              </div>

              {/* Grid */}
              <div className="flex-1 overflow-y-auto p-4">
                <div className="grid grid-cols-8 gap-2">
                  {ICON_CHOICES.filter((spell) => {
                    if (!iconSearch.trim()) return true;
                    return String(spell.spellId).includes(iconSearch.trim());
                  }).map((spell) => {
                    const isSelected = currentMacro.icon === spell.spellId;
                    return (
                      <button
                        key={spell.spellId}
                        onClick={() => {
                          updateMacro(currentMacro.objectId, (macro) => ({
                            ...macro,
                            icon: spell.spellId,
                            dirty: true,
                          }));
                          setIsChangingIcon(false);
                        }}
                        className={`w-[52px] h-[52px] rounded-md border transition-all ${
                          isSelected
                            ? "border-amber-400 shadow-[0_0_8px_rgba(251,191,36,0.4)]"
                            : "border-neutral-700/60 hover:border-amber-400/50 hover:scale-110"
                        }`}
                        style={{
                          background: renderSpellIcon(
                            spell.iconLocation,
                            52,
                            iconVersion,
                          ),
                          imageRendering: "pixelated",
                        }}
                      />
                    );
                  })}
                </div>
              </div>
            </div>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

export default Macros;
