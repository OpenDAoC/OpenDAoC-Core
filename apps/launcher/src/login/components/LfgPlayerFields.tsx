import React from "react";
import {
  ALBION_CLASSES,
  HIBERNIA_CLASSES,
  MIDGARD_CLASSES,
} from "../../btui/templatebuilder/ClassData";

// Typed player details for LFG groups. The server links the entry to one of the
// account's characters when the name matches, so invites still reach them.

export interface LfgPlayer {
  name: string;
  classId: number;
  level: number;
}

export interface LfgKnownCharacter {
  name: string;
  classId: number;
  level: number;
  realm: number;
}

const REALM_GROUPS = [
  { realm: 1, label: "Albion", classes: ALBION_CLASSES },
  { realm: 2, label: "Midgard", classes: MIDGARD_CLASSES },
  { realm: 3, label: "Hibernia", classes: HIBERNIA_CLASSES },
];

export const emptyLfgPlayer: LfgPlayer = { name: "", classId: 0, level: 50 };

export function lfgPlayerProblem(player: LfgPlayer): string {
  const name = player.name.trim();
  if (!/^[A-Za-z]{2,24}$/.test(name))
    return "Enter a character name of 2–24 letters.";
  if (!player.classId) return "Choose a class.";
  if (player.level < 1 || player.level > 50)
    return "Enter a level from 1 to 50.";
  return "";
}

export function lfgPlayerCommand(player: LfgPlayer) {
  return {
    characterName: player.name.trim(),
    classId: player.classId,
    level: player.level,
  };
}

export default function LfgPlayerFields({
  value,
  onChange,
  realm,
  known = [],
  idPrefix,
}: {
  value: LfgPlayer;
  onChange: (value: LfgPlayer) => void;
  /** Limit classes to one realm (joining a group). */
  realm?: number;
  /** The account's characters, offered as name suggestions. */
  known?: LfgKnownCharacter[];
  idPrefix: string;
}) {
  const groups = realm
    ? REALM_GROUPS.filter((group) => group.realm === realm)
    : REALM_GROUPS;
  const suggestions = known.filter((c) => !realm || c.realm === realm);

  const setName = (name: string) => {
    const match = suggestions.find(
      (c) => c.name.toLowerCase() === name.trim().toLowerCase(),
    );
    onChange(
      match
        ? { name, classId: match.classId, level: match.level }
        : { ...value, name },
    );
  };

  return (
    <div className="li-lfg-player">
      <label className="li-lfg-field li-lfg-player-name">
        <span>Character name</span>
        <input
          maxLength={24}
          placeholder="Name"
          list={`${idPrefix}-names`}
          value={value.name}
          onChange={(e) => setName(e.target.value)}
        />
        <datalist id={`${idPrefix}-names`}>
          {suggestions.map((c) => (
            <option key={c.name} value={c.name} />
          ))}
        </datalist>
      </label>
      <label className="li-lfg-field">
        <span>Class</span>
        <select
          value={value.classId}
          onChange={(e) =>
            onChange({ ...value, classId: Number(e.target.value) })
          }
        >
          <option value={0}>Choose…</option>
          {groups.map((group) =>
            realm ? (
              [...group.classes]
                .sort((a, b) => a.name.localeCompare(b.name))
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))
            ) : (
              <optgroup key={group.realm} label={group.label}>
                {[...group.classes]
                  .sort((a, b) => a.name.localeCompare(b.name))
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </optgroup>
            ),
          )}
        </select>
      </label>
      <label className="li-lfg-field li-lfg-player-level">
        <span>Level</span>
        <input
          type="number"
          min={1}
          max={50}
          value={value.level || ""}
          onChange={(e) =>
            onChange({
              ...value,
              level: Math.max(0, Math.min(50, Number(e.target.value) || 0)),
            })
          }
        />
      </label>
    </div>
  );
}
