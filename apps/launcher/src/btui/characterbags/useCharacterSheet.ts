import { useCallback, useEffect, useRef, useState } from "react";
import { httpGet } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { useCharacterChange } from "../hooks/useCharacterChange";
import type { PaperDollLook } from "../figure/paperDoll";

export interface CharacterSheetAttribute {
  key: string;
  name: string;
  total: number;
  baseValue: number;
  /** Raw item bonus, and the cap it counts up to. */
  item: number;
  itemCap: number;
  buff: number;
  ability: number;
  manaStat: boolean;
}

export interface CharacterSheetResist {
  key: string;
  name: string;
  total: number;
  item: number;
  itemCap: number;
  buff: number;
  racial: number;
}

export interface CharacterSheetCombat {
  maxHealth: number;
  maxMana: number;
  maxEndurance: number;
  armorFactor: number;
  weaponSkill: number;
  weaponDamage: number;
  meleeSpeed: number;
  activeWeapon?: string | null;
  inventoryWeight: number;
  maxCarryingCapacity: number;
  constitutionLost: number;
  /** Percentages. Evade / parry / block are the base chances (as /targetstats). */
  evade?: number;
  parry?: number;
  block?: number;
  critMelee?: number;
  critSpell?: number;
  critHeal?: number;
  meleeHaste?: number;
  castSpeed?: number;
  spellDamage?: number;
  styleDamage?: number;
  meleeDamage?: number;
  spellRange?: number;
}

/** A magic bonus summed over the worn items, with the cap the server holds it to (0: none). */
export interface CharacterSheetBonus {
  key: number;
  name: string;
  group: string;
  value: number;
  cap: number;
}

/** How a combat number is worked out (server CharacterSheetFormulas): the formula, then its parts. */
export interface CharacterSheetFormula {
  formula: string;
  lines: { label: string; value: string }[];
  note?: string;
}

export interface CharacterSheet {
  name: string;
  level: number;
  className: string;
  raceName: string;
  realm: number;
  realmTitle?: string | null;
  realmLevel: number;
  guildName?: string | null;
  attributes: CharacterSheetAttribute[];
  resists: CharacterSheetResist[];
  combat: CharacterSheetCombat;
  /** Keyed like `combat`'s fields. */
  combatFormulas?: Record<string, CharacterSheetFormula>;
  /** What the doll's 3D figure wears: the race model, face bytes and the worn items' looks. */
  figure?: PaperDollLook;
  bonuses?: CharacterSheetBonus[];
  /** When the server built it (Unix ms). */
  builtAt?: number;
}

// A read answered after a later push must not put the older numbers back.
const newer = (prev: CharacterSheet | null, next: CharacterSheet) =>
  prev && (prev.builtAt ?? 0) > (next.builtAt ?? 0) ? prev : next;

// The server pushes the sheet only while a window has read it within the last
// 40 s (PlayerWebSocket.BuildCharacterSheetForWindow), so a shown window reads
// it again this often to keep the pushes coming. A hidden one stops reading,
// and the server stops building sheets for it soon after.
const WATCH_RENEW_MS = 15_000;

/** Whether this window is on screen: the page's visibility, which the CEF host
 * sets when it shows or hides the surface (WasHidden), and its own event. */
function useWindowShown() {
  const [shown, setShown] = useState(
    () => typeof document === "undefined" || document.visibilityState !== "hidden",
  );
  useEffect(() => {
    const onVisibility = () => setShown(document.visibilityState !== "hidden");
    const onBtuiVisibility = (event: Event) =>
      setShown(Boolean((event as CustomEvent<{ visible?: boolean }>).detail?.visible));
    document.addEventListener("visibilitychange", onVisibility);
    window.addEventListener("btui-window-visibility-changed", onBtuiVisibility);
    return () => {
      document.removeEventListener("visibilitychange", onVisibility);
      window.removeEventListener("btui-window-visibility-changed", onBtuiVisibility);
    };
  }, []);
  return shown;
}

/**
 * Attributes, resists and the combat summary. Read when the window shows and
 * every WATCH_RENEW_MS while it stays shown; in between the server pushes a
 * fresh sheet whenever it sends the classic stats, resists or armour packets.
 */
export function useCharacterSheet() {
  const [sheet, setSheet] = useState<CharacterSheet | null>(null);

  const refetch = useCallback(async () => {
    try {
      const response = await httpGet(`character-sheet`);
      if (response?.success && response.sheet) {
        setSheet((prev) => newer(prev, response.sheet as CharacterSheet));
      }
    } catch (error) {
      console.warn("[CharacterBags] character sheet read failed", error);
    }
  }, []);

  const shown = useWindowShown();
  const shownRef = useRef(shown);
  shownRef.current = shown;

  useEffect(() => {
    if (!shown) return;
    void refetch();
    const renew = setInterval(() => void refetch(), WATCH_RENEW_MS);
    return () => clearInterval(renew);
  }, [refetch, shown]);

  useCharacterChange(() => {
    setSheet(null);
    // A hidden window reads it when it shows (reading holds the server's pushes on).
    if (shownRef.current) void refetch();
  });

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload?.payload;
    if (message?.Type === MessageType.CharacterSheet && message.Data) {
      setSheet((prev) => newer(prev, message.Data as CharacterSheet));
    }
  });

  return sheet;
}
