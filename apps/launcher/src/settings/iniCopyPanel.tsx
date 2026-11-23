import { useCallback, useEffect, useMemo, useState } from "react";

import { invoke } from "../runtime";
import {
  SettingRow,
  SettingsButton,
  SettingsEmptyState,
  SettingsSectionLabel,
  SettingsSelect,
  SettingsText,
  SettingsTextInput,
  SettingsToggleGrid,
} from "./skin";

/**
 * Character settings: everything a player does with their characters' INIs.
 *
 * - Copy: the chosen parts of one character (or a preset, a share code, an
 *   earlier version) into other characters, backed up first so it can be
 *   undone.
 * - Keep in sync: a group of characters that share those settings from now
 *   on; the launcher shares a change each time the game saves a member.
 * - Earlier versions: every save is kept, so a UI the game reset comes back.
 * - Share codes: one line of text that gives a friend the same layout.
 */

export interface IniCharacterEntry {
  name: string;
  modifiedMs: number;
  sections: string[];
  fingerprints: Record<string, string>;
}

export interface PanelSnapshotEntry {
  name: string;
  displayName: string;
  sourceCharacter: string;
  createdAtMs: number;
  sizeBytes: number;
  sections: string[];
  width?: number;
  height?: number;
}

export type IniCopySource =
  | { kind: "character"; name: string }
  | { kind: "snapshot"; name: string }
  | { kind: "history"; name: string; version: string };

export interface IniCopyBackup {
  id: string;
  createdAtMs: number;
  source: IniCopySource;
  sections: string[];
  targets: string[];
}

export interface IniShareGroup {
  id: string;
  members: string[];
  sections: string[];
  includeNew: boolean;
  createdAtMs: number;
  lastSync?: { atMs: number; from: string; to: string[]; sections: string[] };
  held?: { atMs: number; from: string; sections: string[] };
}

export interface IniCopyState {
  characters: IniCharacterEntry[];
  snapshots: PanelSnapshotEntry[];
  snapshotFingerprints: Record<string, Record<string, string>>;
  backups: IniCopyBackup[];
  groups: IniShareGroup[];
  liveCharacter: string | null;
  liveReload: boolean;
}

export interface IniCopyResult {
  backupId: string;
  copied: { name: string; sections: string[] }[];
  failed: { name: string; error: string }[];
  missing: string[];
  liveCharacter: string | null;
  liveApplied: boolean;
  waitsForLogout: string[];
  sourceFromLastLogout: boolean;
}

export interface IniHistoryVersion {
  id: string;
  character: string;
  savedAtMs: number;
  sizeBytes: number;
  sections: string[];
  differs: string[];
}

type Tone = "success" | "danger" | "muted";
type Line = { text: string; tone: Tone };

/** What a player picks, and the INI sections each one is made of. */
export const INI_SETTING_GROUPS = [
  {
    id: "layout",
    label: "Window positions",
    sections: ["Panels", "TemporaryHide"],
    on: true,
  },
  { id: "chat", label: "Chat windows", sections: ["Chat"], on: true },
  { id: "names", label: "Name display", sections: ["NameOptions"], on: true },
  { id: "camera", label: "Camera", sections: ["Camera"], on: true },
  {
    id: "tips",
    label: "Tooltips and help",
    sections: ["ToolTips", "HouseHelp"],
    on: true,
  },
  {
    id: "quickbars",
    label: "Quickbars",
    sections: ["Quickbar", "Quickbar2", "Quickbar3", "QuickBinds"],
    on: false,
  },
  { id: "macros", label: "Macros", sections: ["Macros"], on: false },
] as const;

const GROUPED = new Set<string>(
  INI_SETTING_GROUPS.flatMap((g) => g.sections.map((s) => s.toLowerCase())),
);

interface SettingChoice {
  id: string;
  label: string;
  sections: string[];
}

/** The groups the source has, then any other section it has under its own name. */
export function settingChoices(sourceSections: string[]): SettingChoice[] {
  const has = new Set(sourceSections.map((s) => s.toLowerCase()));
  const choices: SettingChoice[] = INI_SETTING_GROUPS.filter((group) =>
    group.sections.some((s) => has.has(s.toLowerCase())),
  ).map((group) => ({
    id: group.id,
    label: group.label,
    sections: group.sections.filter((s) => has.has(s.toLowerCase())),
  }));
  for (const section of sourceSections)
    if (!GROUPED.has(section.toLowerCase()))
      choices.push({
        id: `section:${section}`,
        label: section,
        sections: [section],
      });
  return choices;
}

const DEFAULT_CHOICES = INI_SETTING_GROUPS.filter((g) => g.on).map((g) => g.id);
const CHOICES_KEY = "bt.iniCopy.choices";
const TARGETS_SHOWN = 45;
const VERSIONS_SHOWN = 6;
const RECENT_COPIES_SHOWN = 5;

function readStoredChoices(): string[] {
  try {
    const parsed = JSON.parse(
      localStorage.getItem(CHOICES_KEY) ?? "null",
    ) as unknown;
    if (Array.isArray(parsed) && parsed.every((v) => typeof v === "string"))
      return parsed as string[];
  } catch {
    // Storage blocked or unreadable: the defaults will do.
  }
  return DEFAULT_CHOICES;
}

function storeChoices(choices: string[]): void {
  try {
    localStorage.setItem(CHOICES_KEY, JSON.stringify(choices));
  } catch {
    // Not remembered this time.
  }
}

function sourceValue(source: IniCopySource): string {
  return `${source.kind === "character" ? "c" : "p"}:${source.name}`;
}

function parseSourceValue(value: string): IniCopySource | null {
  if (value.startsWith("c:"))
    return { kind: "character", name: value.slice(2) };
  if (value.startsWith("p:")) return { kind: "snapshot", name: value.slice(2) };
  return null;
}

function sameName(a: string, b: string): boolean {
  return a.toLowerCase() === b.toLowerCase();
}

export function listNames(names: string[]): string {
  if (names.length <= 1) return names.join("");
  if (names.length > 6)
    return `${names.slice(0, 5).join(", ")} and ${names.length - 5} more`;
  return `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;
}

export function sectionLabels(sections: string[]): string[] {
  const labels: string[] = [];
  for (const choice of settingChoices(sections))
    if (!labels.includes(choice.label)) labels.push(choice.label);
  return labels;
}

function relativeTime(ms: number): string {
  const minutes = Math.round((Date.now() - ms) / 60_000);
  if (minutes < 1) return "just now";
  if (minutes < 60) return `${minutes} min ago`;
  const hours = Math.round(minutes / 60);
  if (hours < 24) return `${hours} h ago`;
  const days = Math.round(hours / 24);
  if (days < 7) return `${days} day${days === 1 ? "" : "s"} ago`;
  return new Date(ms).toLocaleDateString();
}

function dateTime(ms: number): string {
  return new Date(ms).toLocaleString(undefined, {
    weekday: "short",
    day: "numeric",
    month: "short",
    hour: "2-digit",
    minute: "2-digit",
  });
}

function errorText(error: unknown): string {
  return String(error)
    .replace(/^Error:\s*/u, "")
    .replace(/^Error invoking remote method '[^']+': (Error: )?/u, "");
}

/** The status lines shown after a copy. */
export function describeCopyResult(
  result: IniCopyResult,
  sourceLabel: string,
): Line[] {
  const lines: Line[] = [];
  if (result.copied.length > 0) {
    const what = sectionLabels(result.copied[0].sections);
    lines.push({
      tone: "success",
      text: `Copied ${listNames(what).toLowerCase()} from ${sourceLabel} to ${listNames(result.copied.map((c) => c.name))}.`,
    });
  }
  for (const failure of result.failed)
    lines.push({ tone: "danger", text: `${failure.name}: ${failure.error}` });
  if (result.missing.length > 0)
    lines.push({
      tone: "muted",
      text: `${sourceLabel} has no ${listNames(result.missing)} settings, so those were left as they were.`,
    });
  if (result.sourceFromLastLogout)
    lines.push({
      tone: "muted",
      text: `${sourceLabel} is logged in without BTUI inside DAoC, so the copy used their settings from their last logout.`,
    });
  const live = result.liveCharacter;
  if (live && result.copied.some((c) => sameName(c.name, live))) {
    if (result.liveApplied) {
      const later = sectionLabels(result.waitsForLogout).filter(
        (label) => label !== "Window positions",
      );
      lines.push({
        tone: "muted",
        text:
          later.length > 0
            ? `${live} is using the new settings now. ${listNames(later)} finish when ${live} logs out; until then, changes you make to them in game are replaced.`
            : `${live} is using the new settings now.`,
      });
    } else {
      lines.push({
        tone: "muted",
        text: `${live} is logged in, so the copy takes effect at their next login. Until ${live} logs out, changes you make to these settings in game are replaced.`,
      });
    }
  }
  return lines;
}

/** Whether a character already has the chosen sections exactly as the source. */
export function alreadySame(
  target: Record<string, string>,
  source: Record<string, string>,
  sections: string[],
): boolean {
  return (
    sections.length > 0 &&
    sections.every((s) => {
      const key = s.toLowerCase();
      return source[key] === undefined || source[key] === target[key];
    })
  );
}

async function copyToClipboard(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}

function Lines({ lines }: { lines: Line[] }) {
  return (
    <>
      {lines.map((line) => (
        <SettingsText key={line.text} tone={line.tone}>
          {line.text}
        </SettingsText>
      ))}
    </>
  );
}

export function IniCopySettings({ liveCharacter }: { liveCharacter: string }) {
  const [state, setState] = useState<IniCopyState | null>(null);
  const [loadError, setLoadError] = useState("");
  const [source, setSource] = useState<IniCopySource | null>(null);
  const [choices, setChoices] = useState<string[]>(readStoredChoices);
  const [targets, setTargets] = useState<string[]>([]);
  const [filter, setFilter] = useState("");
  const [busy, setBusy] = useState(false);
  const [lines, setLines] = useState<Line[]>([]);
  const [shareCode, setShareCode] = useState("");
  const [pendingDelete, setPendingDelete] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    try {
      const next = await invoke<IniCopyState>("get_ini_copy_state", {
        liveCharacter: liveCharacter || undefined,
      });
      setState(next);
      setLoadError("");
      return next;
    } catch (error) {
      setLoadError(errorText(error));
      return null;
    }
  }, [liveCharacter]);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  // Start from the logged-in character, else the one played last.
  useEffect(() => {
    if (!state || source) return;
    const live = state.characters.find(
      (c) => liveCharacter && sameName(c.name, liveCharacter),
    );
    const first = live ?? state.characters[0];
    if (first) setSource({ kind: "character", name: first.name });
  }, [state, source, liveCharacter]);

  const sourceSections = useMemo(() => {
    if (!state || !source) return [];
    if (source.kind === "character")
      return (
        state.characters.find((c) => sameName(c.name, source.name))?.sections ??
        []
      );
    return state.snapshots.find((s) => s.name === source.name)?.sections ?? [];
  }, [state, source]);

  const sourceFingerprints = useMemo<Record<string, string>>(() => {
    if (!state || !source) return {};
    if (source.kind === "character")
      return (
        state.characters.find((c) => sameName(c.name, source.name))
          ?.fingerprints ?? {}
      );
    return state.snapshotFingerprints[source.name] ?? {};
  }, [state, source]);

  const available = useMemo(
    () => settingChoices(sourceSections),
    [sourceSections],
  );
  const chosenSections = available
    .filter((choice) => choices.includes(choice.id))
    .flatMap((choice) => choice.sections);

  const sourceLabel = !source
    ? ""
    : source.kind === "character"
      ? source.name
      : `the preset "${state?.snapshots.find((s) => s.name === source.name)?.displayName ?? "preset"}"`;

  const groupOf = (name: string) =>
    state?.groups.find((g) => g.members.some((m) => sameName(m, name)));

  const targetPool = useMemo(
    () =>
      (state?.characters ?? []).filter(
        (c) => !(source?.kind === "character" && sameName(c.name, source.name)),
      ),
    [state, source],
  );
  const needle = filter.trim().toLowerCase();
  const matching = needle
    ? targetPool.filter((c) => c.name.toLowerCase().includes(needle))
    : targetPool;
  const shown = matching.slice(0, TARGETS_SHOWN);
  const chosenTargets = targets.filter((t) =>
    targetPool.some((c) => sameName(c.name, t)),
  );

  const toggleChoice = (id: string, next: boolean) => {
    const updated = next
      ? [...new Set([...choices, id])]
      : choices.filter((c) => c !== id);
    setChoices(updated);
    storeChoices(updated);
  };

  const toggleTarget = (name: string, next: boolean) =>
    setTargets((current) =>
      next
        ? [...current.filter((t) => !sameName(t, name)), name]
        : current.filter((t) => !sameName(t, name)),
    );

  const run = async (work: () => Promise<void>) => {
    setBusy(true);
    setLines([]);
    try {
      await work();
    } catch (error) {
      setLines([{ tone: "danger", text: errorText(error) }]);
    } finally {
      setBusy(false);
    }
  };

  const copy = () =>
    run(async () => {
      if (!source) return;
      const result = await invoke<IniCopyResult>("copy_ini_settings", {
        source,
        sections: chosenSections,
        targets: chosenTargets,
        liveCharacter: liveCharacter || undefined,
      });
      setLines(describeCopyResult(result, sourceLabel));
      if (result.copied.length > 0) setTargets([]);
      await refresh();
    });

  const keepInSync = () =>
    run(async () => {
      if (source?.kind !== "character") return;
      const { group, copy } = await invoke<{
        group: IniShareGroup;
        copy: IniCopyResult;
      }>("create_ini_group", {
        source: source.name,
        members: chosenTargets,
        sections: chosenSections,
        includeNew: false,
        liveCharacter: liveCharacter || undefined,
      });
      setLines([
        {
          tone: "success",
          text: `${listNames(group.members)} now share ${listNames(sectionLabels(group.sections)).toLowerCase()}. Change them on any of these characters and log out: the others get the same.`,
        },
        ...describeCopyResult(copy, source.name).filter(
          (line) => line.tone !== "success",
        ),
      ]);
      setTargets([]);
      await refresh();
    });

  const makeShareCode = () =>
    run(async () => {
      if (!source) return;
      const { code, sections } = await invoke<{
        code: string;
        sections: string[];
      }>("export_ini_share_code", {
        source,
        sections: chosenSections,
        liveCharacter: liveCharacter || undefined,
      });
      setShareCode(code);
      const copied = await copyToClipboard(code);
      setLines([
        {
          tone: "success",
          text: `${copied ? "Share code copied" : "Share code ready below; select it and copy"}: ${listNames(sectionLabels(sections)).toLowerCase()} from ${sourceLabel}. Anyone can paste it under Share codes to get the same.`,
        },
      ]);
    });

  const lastCopy = state?.backups[0];
  const undo = (backup: IniCopyBackup) =>
    run(async () => {
      const result = await invoke<{
        restored: string[];
        liveCharacter: string | null;
        liveApplied: boolean;
      }>("undo_ini_copy", {
        backupId: backup.id,
        liveCharacter: liveCharacter || undefined,
      });
      const live = result.liveCharacter;
      const next: Line[] = [
        {
          tone: "success",
          text: `Put back the previous settings on ${listNames(result.restored)}.`,
        },
      ];
      if (
        live &&
        result.restored.some((n) => sameName(n, live)) &&
        !result.liveApplied
      )
        next.push({
          tone: "muted",
          text: `${live} is logged in: log out and back in to see them.`,
        });
      setLines(next);
      await refresh();
    });

  const savePreset = () =>
    run(async () => {
      if (source?.kind !== "character") return;
      const entry = await invoke<PanelSnapshotEntry>(
        "snapshot_character_panels",
        {
          characterName: source.name,
          sections: chosenSections,
          liveCharacter: liveCharacter || undefined,
        },
      );
      setLines([
        {
          tone: "success",
          text: `Saved ${source.name}'s ${listNames(sectionLabels(entry.sections)).toLowerCase()} as a preset.`,
        },
      ]);
      await refresh();
    });

  const deletePreset = (entry: PanelSnapshotEntry) =>
    run(async () => {
      setPendingDelete(null);
      await invoke("delete_panel_snapshot", { snapshotName: entry.name });
      if (source?.kind === "snapshot" && source.name === entry.name)
        setSource(null);
      setLines([
        { tone: "success", text: `Deleted the preset "${entry.displayName}".` },
      ]);
      await refresh();
    });

  if (!state) {
    return loadError ? (
      <SettingsText tone="danger">{loadError}</SettingsText>
    ) : (
      <SettingsEmptyState>Reading your characters…</SettingsEmptyState>
    );
  }

  const sourceOptions = [
    ...state.characters.map((c) => ({
      value: `c:${c.name}`,
      label:
        state.liveCharacter && sameName(c.name, state.liveCharacter)
          ? `${c.name} (logged in)`
          : `${c.name} · ${relativeTime(c.modifiedMs)}`,
    })),
    ...state.snapshots.map((s) => ({
      value: `p:${s.name}`,
      label: `Preset: ${s.displayName}`,
    })),
  ];

  const ready = !busy && source !== null && chosenSections.length > 0;
  const canCopy = ready && chosenTargets.length > 0;
  const canSync = canCopy && source?.kind === "character";

  return (
    <>
      <SettingsSectionLabel>Copy settings</SettingsSectionLabel>
      <SettingsText tone="muted">
        Give other characters the same window layout, chat windows and other
        settings as one of your characters.
      </SettingsText>

      {state.characters.length === 0 && state.snapshots.length === 0 ? (
        <SettingsEmptyState>
          No character settings yet. Log a character in and out once, then come
          back here, or paste a share code below.
        </SettingsEmptyState>
      ) : (
        <>
          <SettingRow
            title="Copy from"
            control={
              <SettingsSelect
                ariaLabel="Copy settings from"
                value={source ? sourceValue(source) : ""}
                options={sourceOptions}
                onChange={(value) => {
                  const next = parseSourceValue(value);
                  if (next) setSource(next);
                }}
              />
            }
          />

          {available.length > 0 ? (
            <SettingsToggleGrid
              items={available}
              isEnabled={(item) => choices.includes(item.id)}
              onToggled={(item, next) => toggleChoice(item.id, next)}
            />
          ) : (
            <SettingsEmptyState>
              {sourceLabel} has no settings to copy yet.
            </SettingsEmptyState>
          )}

          <SettingRow
            title="Copy to"
            description={
              chosenTargets.length > 0
                ? `${chosenTargets.length} chosen`
                : "Choose one or more characters. Marked “same” already match."
            }
            control={
              <div style={{ display: "flex", gap: 4 }}>
                <SettingsButton
                  disabled={busy || shown.length === 0}
                  onClick={() =>
                    setTargets((current) => [
                      ...current,
                      ...matching
                        .map((c) => c.name)
                        .filter((n) => !current.some((t) => sameName(t, n))),
                    ])
                  }
                >
                  {needle ? "All matching" : "All"}
                </SettingsButton>
                <SettingsButton
                  disabled={busy || chosenTargets.length === 0}
                  onClick={() => setTargets([])}
                >
                  None
                </SettingsButton>
              </div>
            }
          />
          {targetPool.length > 12 && (
            <SettingsTextInput
              ariaLabel="Find a character"
              placeholder="Find a character"
              value={filter}
              onChange={setFilter}
            />
          )}
          {targetPool.length === 0 ? (
            <SettingsEmptyState>
              No other characters to copy to.
            </SettingsEmptyState>
          ) : shown.length === 0 ? (
            <SettingsEmptyState>
              No character matches "{filter.trim()}".
            </SettingsEmptyState>
          ) : (
            <SettingsToggleGrid
              items={shown.map((c) => {
                const tags = [
                  state.liveCharacter && sameName(c.name, state.liveCharacter)
                    ? "logged in"
                    : null,
                  alreadySame(
                    c.fingerprints,
                    sourceFingerprints,
                    chosenSections,
                  )
                    ? "same"
                    : null,
                ].filter(Boolean);
                return {
                  id: c.name,
                  label:
                    tags.length > 0 ? `${c.name} · ${tags.join(", ")}` : c.name,
                };
              })}
              isEnabled={(item) =>
                chosenTargets.some((t) => sameName(t, item.id))
              }
              onToggled={(item, next) => toggleTarget(item.id, next)}
            />
          )}
          {matching.length > shown.length && (
            <SettingsText tone="muted">
              Showing the {shown.length} most recently played of{" "}
              {matching.length}. Type a name to find others.
            </SettingsText>
          )}

          <div style={{ display: "flex", gap: 6, flexWrap: "wrap" }}>
            <SettingsButton disabled={!canCopy} onClick={() => void copy()}>
              {busy
                ? "Working…"
                : chosenTargets.length > 1
                  ? `Copy to ${chosenTargets.length} characters`
                  : chosenTargets.length === 1
                    ? `Copy to ${chosenTargets[0]}`
                    : "Copy"}
            </SettingsButton>
            <SettingsButton
              disabled={!canSync}
              onClick={() => void keepInSync()}
            >
              Keep in sync
            </SettingsButton>
            <SettingsButton
              disabled={!ready}
              onClick={() => void makeShareCode()}
            >
              Share code
            </SettingsButton>
            {source?.kind === "character" && (
              <SettingsButton
                disabled={!ready}
                onClick={() => void savePreset()}
              >
                Save as preset
              </SettingsButton>
            )}
            {lastCopy && (
              <SettingsButton
                disabled={busy}
                onClick={() => void undo(lastCopy)}
              >
                Undo last copy
              </SettingsButton>
            )}
          </div>
          <SettingsText tone="muted">
            Every character's settings are saved before they change. Log out
            characters on any other game window first, or they write their old
            settings back when they log out.
          </SettingsText>
        </>
      )}
      <Lines lines={lines} />
      {shareCode && (
        <SettingsTextInput
          ariaLabel="Share code"
          value={shareCode}
          onChange={() => undefined}
        />
      )}

      <SharedGroups
        groups={state.groups}
        busy={busy}
        run={run}
        setLines={setLines}
        refresh={refresh}
      />

      <EarlierVersions
        characters={state.characters}
        liveCharacter={liveCharacter}
        busy={busy}
        run={run}
        setLines={setLines}
        refresh={refresh}
        groupOf={groupOf}
      />

      <ShareCodeImport
        busy={busy}
        run={run}
        setLines={setLines}
        refresh={refresh}
        onImported={(name) => setSource({ kind: "snapshot", name })}
      />

      {state.backups.length > 0 && (
        <>
          <SettingsSectionLabel>Recent copies</SettingsSectionLabel>
          {state.backups.slice(0, RECENT_COPIES_SHOWN).map((backup) => (
            <SettingRow
              key={backup.id}
              title={`${describeSource(backup.source, state)} → ${listNames(backup.targets)}`}
              description={`${listNames(sectionLabels(backup.sections))} · ${relativeTime(backup.createdAtMs)}`}
              control={
                <SettingsButton
                  disabled={busy}
                  onClick={() => void undo(backup)}
                >
                  Undo
                </SettingsButton>
              }
            />
          ))}
        </>
      )}

      {state.snapshots.length > 0 && (
        <>
          <SettingsSectionLabel>Presets</SettingsSectionLabel>
          <SettingsText tone="muted">
            Saved settings you can copy from, even after the character has
            changed.
          </SettingsText>
          {state.snapshots.map((entry) => {
            const resolution =
              entry.width && entry.height
                ? `${entry.width}×${entry.height}`
                : null;
            const description = [
              new Date(entry.createdAtMs).toLocaleString(),
              resolution,
              listNames(
                sectionLabels(
                  entry.sections.length > 0 ? entry.sections : ["Panels"],
                ),
              ),
            ]
              .filter(Boolean)
              .join(" · ");
            const confirming = pendingDelete === entry.name;
            return (
              <SettingRow
                key={entry.name}
                title={entry.displayName}
                description={description}
                control={
                  <div style={{ display: "flex", gap: 4 }}>
                    {confirming ? (
                      <>
                        <SettingsButton
                          disabled={busy}
                          onClick={() => void deletePreset(entry)}
                        >
                          Delete
                        </SettingsButton>
                        <SettingsButton
                          disabled={busy}
                          onClick={() => setPendingDelete(null)}
                        >
                          Keep
                        </SettingsButton>
                      </>
                    ) : (
                      <>
                        <SettingsButton
                          disabled={busy}
                          onClick={() =>
                            setSource({ kind: "snapshot", name: entry.name })
                          }
                        >
                          Copy from
                        </SettingsButton>
                        <SettingsButton
                          disabled={busy}
                          onClick={() => setPendingDelete(entry.name)}
                        >
                          Delete
                        </SettingsButton>
                      </>
                    )}
                  </div>
                }
              />
            );
          })}
        </>
      )}
    </>
  );
}

function describeSource(source: IniCopySource, state: IniCopyState): string {
  if (source.kind === "character") return source.name;
  if (source.kind === "history") return `${source.name} (earlier version)`;
  return (
    state.snapshots.find((s) => s.name === source.name)?.displayName ??
    "a preset"
  );
}

interface SectionProps {
  busy: boolean;
  run: (work: () => Promise<void>) => Promise<void>;
  setLines: (lines: Line[]) => void;
  refresh: () => Promise<IniCopyState | null>;
}

function SharedGroups({
  groups,
  busy,
  run,
  setLines,
  refresh,
}: SectionProps & { groups: IniShareGroup[] }) {
  if (groups.length === 0) return null;
  const joining = groups.find((g) => g.includeNew);

  const remove = (group: IniShareGroup) =>
    run(async () => {
      await invoke("remove_ini_group", { id: group.id });
      setLines([
        {
          tone: "success",
          text: `${listNames(group.members)} no longer share settings. Each keeps what it has now.`,
        },
      ]);
      await refresh();
    });

  const setJoining = (id: string) =>
    run(async () => {
      const target = groups.find((g) => g.id === id) ?? joining;
      if (!target) return;
      await invoke("set_ini_group_include_new", {
        id: target.id,
        includeNew: id !== "",
      });
      setLines([
        {
          tone: "success",
          text:
            id === ""
              ? "New characters start with the game's default settings."
              : `New characters will share settings with ${listNames(target.members)} after their first logout.`,
        },
      ]);
      await refresh();
    });

  return (
    <>
      <SettingsSectionLabel>Kept in sync</SettingsSectionLabel>
      <SettingsText tone="muted">
        Change these settings on any character in a group and log out: the
        launcher gives the others the same.
      </SettingsText>
      {groups.map((group) => (
        <div key={group.id}>
          <SettingRow
            title={listNames(group.members)}
            description={[
              listNames(sectionLabels(group.sections)),
              group.lastSync
                ? `last shared from ${group.lastSync.from} ${relativeTime(group.lastSync.atMs)}`
                : null,
            ]
              .filter(Boolean)
              .join(" · ")}
            control={
              <SettingsButton
                disabled={busy}
                onClick={() => void remove(group)}
              >
                Stop
              </SettingsButton>
            }
          />
          {group.held &&
            (!group.lastSync || group.held.atMs >= group.lastSync.atMs) && (
              <SettingsText tone="danger">
                {`${group.held.from}'s ${listNames(sectionLabels(group.held.sections)).toLowerCase()} looked reset by the game ${relativeTime(group.held.atMs)}, so the others kept theirs. Put ${group.held.from}'s back under Earlier versions.`}
              </SettingsText>
            )}
        </div>
      ))}
      <SettingRow
        title="New characters"
        description="Join a group after their first logout."
        control={
          <SettingsSelect
            ariaLabel="Group new characters join"
            value={joining?.id ?? ""}
            options={[
              { value: "", label: "Don't join" },
              ...groups.map((g) => ({
                value: g.id,
                label: `Join ${listNames(g.members.slice(0, 3))}${g.members.length > 3 ? "…" : ""}`,
              })),
            ]}
            onChange={(value) => void setJoining(value)}
          />
        }
      />
    </>
  );
}

function EarlierVersions({
  characters,
  liveCharacter,
  busy,
  run,
  setLines,
  refresh,
  groupOf,
}: SectionProps & {
  characters: IniCharacterEntry[];
  liveCharacter: string;
  groupOf: (name: string) => IniShareGroup | undefined;
}) {
  const [character, setCharacter] = useState("");
  const [versions, setVersions] = useState<IniHistoryVersion[] | null>(null);
  const [showAll, setShowAll] = useState(false);

  useEffect(() => {
    if (character || characters.length === 0) return;
    const live = characters.find(
      (c) => liveCharacter && sameName(c.name, liveCharacter),
    );
    setCharacter((live ?? characters[0]).name);
  }, [characters, character, liveCharacter]);

  const load = useCallback(async () => {
    if (!character) return;
    try {
      setVersions(
        await invoke<IniHistoryVersion[]>("list_ini_history", { character }),
      );
    } catch {
      setVersions([]);
    }
  }, [character]);

  useEffect(() => {
    setVersions(null);
    setShowAll(false);
    void load();
  }, [load]);

  if (characters.length === 0) return null;

  const restore = (version: IniHistoryVersion) =>
    run(async () => {
      const sections =
        version.differs.length > 0 ? version.differs : version.sections;
      const result = await invoke<IniCopyResult>("copy_ini_settings", {
        source: { kind: "history", name: character, version: version.id },
        sections,
        targets: [character],
        liveCharacter: liveCharacter || undefined,
      });
      const group = groupOf(character);
      setLines([
        ...describeCopyResult(
          result,
          `${character}'s settings from ${dateTime(version.savedAtMs)}`,
        ),
        ...(group
          ? [
              {
                tone: "muted" as const,
                text: `${character} shares settings with ${listNames(group.members.filter((m) => !sameName(m, character)))}; they get these too when ${character} next logs out.`,
              },
            ]
          : []),
      ]);
      await refresh();
      await load();
    });

  const list = versions ?? [];
  const shown = showAll ? list : list.slice(0, VERSIONS_SHOWN);

  return (
    <>
      <SettingsSectionLabel>Earlier versions</SettingsSectionLabel>
      <SettingsText tone="muted">
        The launcher keeps each character's settings every time the game saves
        them. If your UI was reset or a change went wrong, put an earlier
        version back.
      </SettingsText>
      <SettingRow
        title="Character"
        control={
          <SettingsSelect
            ariaLabel="Earlier versions of"
            value={character}
            options={characters.map((c) => ({ value: c.name, label: c.name }))}
            onChange={setCharacter}
          />
        }
      />
      {versions === null ? (
        <SettingsEmptyState>Reading saved versions…</SettingsEmptyState>
      ) : list.length === 0 ? (
        <SettingsEmptyState>
          No earlier versions of {character} yet. One is kept each time the game
          saves this character.
        </SettingsEmptyState>
      ) : (
        shown.map((version, index) => {
          const same = version.differs.length === 0;
          return (
            <SettingRow
              key={version.id}
              title={`${dateTime(version.savedAtMs)}${index === 0 && same ? " · current" : ""}`}
              description={`${relativeTime(version.savedAtMs)} · ${
                same
                  ? "same as now"
                  : `different: ${listNames(sectionLabels(version.differs)).toLowerCase()}`
              }`}
              control={
                <SettingsButton
                  disabled={busy || same}
                  onClick={() => void restore(version)}
                >
                  Put back
                </SettingsButton>
              }
            />
          );
        })
      )}
      {list.length > shown.length && (
        <SettingsButton disabled={busy} onClick={() => setShowAll(true)}>
          Show all {list.length}
        </SettingsButton>
      )}
    </>
  );
}

function ShareCodeImport({
  busy,
  run,
  setLines,
  refresh,
  onImported,
}: SectionProps & { onImported: (snapshotName: string) => void }) {
  const [code, setCode] = useState("");
  const [preview, setPreview] = useState<
    { from: string; sections: string[] } | { error: string } | null
  >(null);

  useEffect(() => {
    const value = code.trim();
    if (!value) {
      setPreview(null);
      return;
    }
    let cancelled = false;
    const timer = setTimeout(() => {
      invoke<{ from: string; sections: string[] }>("preview_ini_share_code", {
        code: value,
      }).then(
        (result) => !cancelled && setPreview(result),
        (error: unknown) =>
          !cancelled && setPreview({ error: errorText(error) }),
      );
    }, 250);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [code]);

  const add = () =>
    run(async () => {
      const entry = await invoke<PanelSnapshotEntry>("import_ini_share_code", {
        code: code.trim(),
        displayName: "",
      });
      setCode("");
      setLines([
        {
          tone: "success",
          text: `Added "${entry.displayName}" as a preset and chose it under Copy from. Pick the characters to give it to and press Copy.`,
        },
      ]);
      await refresh();
      onImported(entry.name);
    });

  return (
    <>
      <SettingsSectionLabel>Share codes</SettingsSectionLabel>
      <SettingsText tone="muted">
        Got a code from a friend? Paste it here to add their settings as a
        preset. To make one, choose what to share above and press Share code.
      </SettingsText>
      <SettingsTextInput
        ariaLabel="Paste a share code"
        placeholder="BTUI1…"
        value={code}
        onChange={setCode}
      />
      {preview && "error" in preview && (
        <SettingsText tone="danger">{preview.error}</SettingsText>
      )}
      {preview && "sections" in preview && (
        <SettingRow
          title={preview.from ? `From ${preview.from}` : "Shared settings"}
          description={listNames(sectionLabels(preview.sections))}
          control={
            <SettingsButton disabled={busy} onClick={() => void add()}>
              Add as preset
            </SettingsButton>
          }
        />
      )}
    </>
  );
}
