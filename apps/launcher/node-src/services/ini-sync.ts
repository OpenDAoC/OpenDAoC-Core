import { randomUUID } from "node:crypto";
import { watch, type FSWatcher } from "node:fs";
import { readFile, readdir, stat } from "node:fs/promises";
import path from "node:path";
import { characterIniPath, mergeSections } from "./ini-copy.ts";
import { recordIniHistory } from "./ini-history.ts";
import {
  atomicWrite,
  extractNamedSection,
  safeCharacterName,
} from "./ini-panels.ts";

/**
 * Shared settings: characters in a group keep the chosen INI sections the
 * same. When the game saves one member (logout, quit), the sections that
 * member changed are written into every other member. The same watcher keeps
 * the settings history.
 *
 * A member that was logged in while another member changed still has the old
 * settings in memory and writes them back when it logs out. That write is
 * recognised (it is exactly what was replaced) and undone instead of shared.
 */

export interface IniShareGroup {
  id: string;
  members: string[];
  sections: string[];
  /** Characters made later join the group and get its settings. */
  includeNew: boolean;
  createdAtMs: number;
  lastSync?: { atMs: number; from: string; to: string[]; sections: string[] };
  /** Sections a member saved that looked like a reset, so were not shared. */
  held?: { atMs: number; from: string; sections: string[] };
}

interface GroupsFile {
  version: 1;
  groups: IniShareGroup[];
}

export function resolveIniGroupsFile(configFile: string): string {
  return path.join(path.dirname(configFile), "ini-share-groups.json");
}

const INI_FILE = /^([A-Za-z][A-Za-z'-]{0,62})-5\.ini$/iu;
const sameName = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();
const normalize = (section: string | null) =>
  section === null
    ? null
    : section.replace(/\r\n/gu, "\n").replace(/\s+$/u, "");

const settingLines = (section: string) =>
  section.split(/\r?\n/u).filter((line) => line.includes("=")).length;

/**
 * A section that lost most of its lines at once: what the game writes after
 * it reset a missing or broken INI, never what a player's own change does.
 */
export function looksReset(current: string, shared: string): boolean {
  const before = settingLines(shared);
  return before >= 8 && settingLines(current) * 2 < before;
}

export async function loadIniGroups(file: string): Promise<IniShareGroup[]> {
  try {
    const parsed = JSON.parse(await readFile(file, "utf8")) as GroupsFile;
    if (parsed?.version !== 1 || !Array.isArray(parsed.groups)) return [];
    return parsed.groups.filter(
      (g) =>
        typeof g?.id === "string" &&
        Array.isArray(g.members) &&
        Array.isArray(g.sections) &&
        g.members.length >= 2 &&
        g.sections.length > 0,
    );
  } catch {
    return [];
  }
}

export async function saveIniGroups(
  file: string,
  groups: IniShareGroup[],
): Promise<void> {
  const body: GroupsFile = { version: 1, groups };
  await atomicWrite(file, `${JSON.stringify(body, null, 2)}\n`);
}

/**
 * Adds a group, or grows the group these characters are already in: a
 * character is in one group at most, so its settings have one source.
 */
export function addIniGroup(
  groups: IniShareGroup[],
  request: { members: string[]; sections: string[]; includeNew: boolean },
  now = Date.now(),
): { groups: IniShareGroup[]; group: IniShareGroup } {
  const members: string[] = [];
  for (const member of request.members) {
    const name = safeCharacterName(member);
    if (!members.some((m) => sameName(m, name))) members.push(name);
  }
  if (members.length < 2)
    throw new Error("Choose at least two characters to keep in sync.");
  const sections = [...new Set(request.sections)].filter(Boolean);
  if (sections.length === 0) throw new Error("Choose at least one setting.");
  const overlapping = groups.filter((g) =>
    g.members.some((m) => members.some((n) => sameName(m, n))),
  );
  const merged: IniShareGroup = {
    id: overlapping[0]?.id ?? randomUUID(),
    members: [...members],
    sections: [...sections],
    includeNew: request.includeNew || overlapping.some((g) => g.includeNew),
    createdAtMs: overlapping[0]?.createdAtMs ?? now,
  };
  for (const group of overlapping) {
    for (const m of group.members)
      if (!merged.members.some((n) => sameName(n, m))) merged.members.push(m);
    for (const s of group.sections)
      if (!merged.sections.includes(s)) merged.sections.push(s);
  }
  // Only one group may take new characters: they need one place to start.
  const rest = groups
    .filter((g) => !overlapping.includes(g))
    .map((g) => (merged.includeNew ? { ...g, includeNew: false } : g));
  return { groups: [...rest, merged], group: merged };
}

export interface IniSyncEvent {
  kind: "shared" | "kept" | "joined" | "held" | "history";
  character: string;
  to?: string[];
  sections?: string[];
}

export interface IniSettingsWatcherOptions {
  iniDirectory: string;
  historyDirectory: string;
  groupsFile: string;
  /** Runs file work one operation at a time with the launcher's other INI writers. */
  serialize?: <T>(work: () => Promise<T>) => Promise<T>;
  debounceMs?: number;
  onEvent?: (event: IniSyncEvent) => void;
  logger?: {
    info: (message: string, details?: unknown) => void;
    error: (message: string, details?: unknown) => void;
  };
}

export class IniSettingsWatcher {
  private watcher: FSWatcher | undefined;
  private retry: ReturnType<typeof setTimeout> | undefined;
  private readonly timers = new Map<string, ReturnType<typeof setTimeout>>();
  /** Files this watcher wrote, by lower-case name: not a player's change. */
  private readonly ownWrites = new Map<string, string>();
  /** Per group: the shared text of each section, as last shared. */
  private readonly shared = new Map<string, Map<string, string>>();
  /** Per member: sections this watcher replaced, and what they were. */
  private readonly replaced = new Map<string, Map<string, string>>();
  private known = new Set<string>();
  private stopped = false;
  private readonly serialize: <T>(work: () => Promise<T>) => Promise<T>;

  private readonly options: IniSettingsWatcherOptions;

  constructor(options: IniSettingsWatcherOptions) {
    this.options = options;
    this.serialize = options.serialize ?? ((work) => work());
  }

  async start(): Promise<void> {
    this.stopped = false;
    const names = await readdir(this.options.iniDirectory).catch(() => null);
    if (names === null) {
      // No settings folder until the game has run once.
      this.retry = setTimeout(() => void this.start(), 60_000);
      this.retry.unref?.();
      return;
    }
    this.known = new Set(
      names
        .map((n) => INI_FILE.exec(n)?.[1]?.toLowerCase())
        .filter(Boolean) as string[],
    );
    this.watcher = watch(
      this.options.iniDirectory,
      { persistent: false },
      (_e, file) => {
        const name = file ? INI_FILE.exec(file.toString())?.[1] : undefined;
        if (!name || this.stopped) return;
        const key = name.toLowerCase();
        clearTimeout(this.timers.get(key));
        this.timers.set(
          key,
          setTimeout(() => {
            this.timers.delete(key);
            void this.handleChange(name).catch((error: unknown) =>
              this.options.logger?.error("[INI sync] change failed", {
                name,
                error: String(error),
              }),
            );
          }, this.options.debounceMs ?? 1500),
        );
      },
    );
    this.watcher.on("error", () => {
      this.watcher?.close();
      this.watcher = undefined;
      if (!this.stopped) {
        this.retry = setTimeout(() => void this.start(), 60_000);
        this.retry.unref?.();
      }
    });
    await this.catchUp();
  }

  stop(): void {
    this.stopped = true;
    clearTimeout(this.retry);
    for (const timer of this.timers.values()) clearTimeout(timer);
    this.timers.clear();
    this.watcher?.close();
    this.watcher = undefined;
  }

  /** Forget what a group last shared, after it is changed or removed. */
  resetGroup(id: string): void {
    this.shared.delete(id);
  }

  /** Files written by the launcher itself, so their change is not shared again. */
  noteOwnWrite(character: string, text: string): void {
    this.ownWrites.set(character.toLowerCase(), text);
  }

  /**
   * At start: keep a first version of recent characters, and bring each group
   * in line with its most recently saved member (changes made while the
   * launcher was closed).
   */
  async catchUp(): Promise<void> {
    const names = await readdir(this.options.iniDirectory).catch(
      () => [] as string[],
    );
    const recent = Date.now() - 60 * 24 * 60 * 60 * 1000;
    for (const file of names) {
      const name = INI_FILE.exec(file)?.[1];
      if (!name || this.stopped) continue;
      const full = path.join(this.options.iniDirectory, file);
      const info = await stat(full).catch(() => undefined);
      if (!info || info.mtimeMs < recent) continue;
      const text = await readFile(full, "utf8").catch(() => undefined);
      if (text !== undefined)
        await recordIniHistory({
          historyDirectory: this.options.historyDirectory,
          character: name,
          text,
        }).catch(() => null);
    }
    for (const group of await loadIniGroups(this.options.groupsFile)) {
      if (this.stopped) return;
      await this.serialize(() => this.bringInLine(group));
    }
  }

  private async bringInLine(group: IniShareGroup): Promise<void> {
    let newest: { name: string; mtime: number; text: string } | undefined;
    for (const member of group.members) {
      const file = characterIniPath(this.options.iniDirectory, member);
      const info = await stat(file).catch(() => undefined);
      if (!info) continue;
      if (!newest || info.mtimeMs > newest.mtime) {
        const text = await readFile(file, "utf8").catch(() => undefined);
        if (text !== undefined)
          newest = { name: member, mtime: info.mtimeMs, text };
      }
    }
    if (!newest) return;
    const values = new Map<string, string>();
    for (const section of group.sections) {
      const value = extractNamedSection(newest.text, section);
      if (value !== null) values.set(section, value);
    }
    this.shared.set(group.id, values);
    await this.writeToMembers(group, newest.name, values);
  }

  /** One character's file changed on disk. Exposed for tests. */
  async handleChange(character: string): Promise<IniSyncEvent[]> {
    return this.serialize(async () => {
      const events: IniSyncEvent[] = [];
      const name = safeCharacterName(character);
      const key = name.toLowerCase();
      const text = await readFile(
        characterIniPath(this.options.iniDirectory, name),
        "utf8",
      ).catch(() => undefined);
      if (text === undefined || !/\[[^\]\r\n]+\]/u.test(text)) return events;
      const kept = await recordIniHistory({
        historyDirectory: this.options.historyDirectory,
        character: name,
        text,
      }).catch(() => null);
      if (kept) events.push({ kind: "history", character: name });
      if (this.ownWrites.get(key) === text) {
        this.ownWrites.delete(key);
        return this.emit(events);
      }
      this.ownWrites.delete(key);

      let groups = await loadIniGroups(this.options.groupsFile);
      const isNew = !this.known.has(key);
      this.known.add(key);
      let group = groups.find((g) => g.members.some((m) => sameName(m, name)));
      if (!group && isNew) {
        const joining = groups.find((g) => g.includeNew);
        if (joining) {
          group = { ...joining, members: [...joining.members, name] };
          groups = groups.map((g) => (g.id === joining.id ? group! : g));
          await saveIniGroups(this.options.groupsFile, groups);
          // A new character starts from the group's settings, not the other way.
          const values = await this.groupValues(group, name);
          await this.writeMember(name, values);
          events.push({
            kind: "joined",
            character: name,
            sections: [...values.keys()],
          });
          return this.emit(events);
        }
      }
      if (!group) return this.emit(events);

      const values = await this.groupValues(group, name);
      const stale = this.replaced.get(key);
      const restore = new Map<string, string>();
      const changed = new Map<string, string>();
      const held: string[] = [];
      for (const section of group.sections) {
        const current = extractNamedSection(text, section);
        if (current === null) continue;
        const wasReplaced = stale?.get(section);
        const groupValue = values.get(section);
        if (
          wasReplaced !== undefined &&
          normalize(current) === normalize(wasReplaced)
        ) {
          // Old settings from memory, written at logout: put the shared ones back.
          if (groupValue !== undefined) restore.set(section, groupValue);
          continue;
        }
        stale?.delete(section);
        if (
          groupValue !== undefined &&
          normalize(current) !== normalize(groupValue) &&
          looksReset(current, groupValue)
        ) {
          // The game rewrites a missing or broken INI with its defaults; one
          // character's reset must not reset the whole group.
          held.push(section);
          continue;
        }
        if (
          groupValue === undefined ||
          normalize(current) !== normalize(groupValue)
        )
          changed.set(section, current);
      }
      if (held.length > 0) {
        groups = groups.map((g) =>
          g.id === group!.id
            ? { ...g, held: { atMs: Date.now(), from: name, sections: held } }
            : g,
        );
        await saveIniGroups(this.options.groupsFile, groups);
        events.push({ kind: "held", character: name, sections: held });
      }
      if (restore.size > 0) {
        await this.writeMember(name, restore);
        events.push({
          kind: "kept",
          character: name,
          sections: [...restore.keys()],
        });
      }
      if (changed.size > 0) {
        const shared = this.shared.get(group.id) ?? new Map<string, string>();
        for (const [section, value] of changed) shared.set(section, value);
        this.shared.set(group.id, shared);
        const to = await this.writeToMembers(group, name, changed);
        if (to.length > 0) {
          const sections = [...changed.keys()];
          groups = groups.map((g) =>
            g.id === group!.id
              ? {
                  ...g,
                  lastSync: { atMs: Date.now(), from: name, to, sections },
                }
              : g,
          );
          await saveIniGroups(this.options.groupsFile, groups);
          events.push({ kind: "shared", character: name, to, sections });
        }
      }
      return this.emit(events);
    });
  }

  private emit(events: IniSyncEvent[]): IniSyncEvent[] {
    for (const event of events) {
      if (event.kind !== "history")
        this.options.logger?.info(`[INI sync] ${event.kind}`, event);
      this.options.onEvent?.(event);
    }
    return events;
  }

  /** What the group shares now; read from a member when not yet known. */
  private async groupValues(
    group: IniShareGroup,
    except: string,
  ): Promise<Map<string, string>> {
    const known = this.shared.get(group.id);
    if (known && group.sections.every((s) => known.has(s))) return known;
    const values = new Map(known ?? []);
    for (const member of group.members) {
      if (sameName(member, except)) continue;
      const text = await readFile(
        characterIniPath(this.options.iniDirectory, member),
        "utf8",
      ).catch(() => undefined);
      if (text === undefined) continue;
      for (const section of group.sections) {
        if (values.has(section)) continue;
        const value = extractNamedSection(text, section);
        if (value !== null) values.set(section, value);
      }
      if (group.sections.every((s) => values.has(s))) break;
    }
    this.shared.set(group.id, values);
    return values;
  }

  private async writeToMembers(
    group: IniShareGroup,
    from: string,
    values: Map<string, string>,
  ): Promise<string[]> {
    const written: string[] = [];
    for (const member of group.members) {
      if (sameName(member, from)) continue;
      if (await this.writeMember(member, values)) written.push(member);
    }
    return written;
  }

  /** Writes the sections into one member, remembering what they replaced. */
  private async writeMember(
    member: string,
    values: Map<string, string>,
  ): Promise<boolean> {
    const file = characterIniPath(this.options.iniDirectory, member);
    const text = await readFile(file, "utf8").catch(() => undefined);
    if (text === undefined) return false;
    const updated = mergeSections(text, values);
    if (updated === text) return false;
    const key = member.toLowerCase();
    const replaced = this.replaced.get(key) ?? new Map<string, string>();
    for (const section of values.keys()) {
      const before = extractNamedSection(text, section);
      if (
        before !== null &&
        normalize(before) !== normalize(values.get(section)!)
      )
        replaced.set(section, before);
    }
    this.replaced.set(key, replaced);
    this.ownWrites.set(key, updated);
    await atomicWrite(file, updated);
    return true;
  }
}
