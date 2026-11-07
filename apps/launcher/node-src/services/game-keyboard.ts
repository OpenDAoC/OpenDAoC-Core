import { readFile, writeFile } from "node:fs/promises";

// DAoC keeps its 90 keyboard bindings in user.dat [keyboard] as key%02d (a
// DirectInput scan code; 100-104 mouse; 0 or 109 none) and shift%02d (1 Shift,
// 2 Alt, 4 Ctrl), plus four option flags. The client reads the section at
// login (0x40f1e5) and writes it back from memory (0x40f4b6).

export const GAME_KEYBOARD_ACTIONS = 90;
const SECTION = "keyboard";

export interface GameKeyBinding {
  key: number;
  mods: number;
}

export interface GameKeyboardOptions {
  ctrlModifier: boolean;
  altModifier: boolean;
  forwardBreaksRunlock: boolean;
  modifiersBreakMoveKeys: boolean;
}

export interface GameKeyboard {
  bindings: GameKeyBinding[];
  options: GameKeyboardOptions;
}

const OPTION_KEYS: Record<keyof GameKeyboardOptions, string> = {
  ctrlModifier: "CtrlModifier",
  altModifier: "AltModifier",
  forwardBreaksRunlock: "ForwardBreaksRunlock",
  modifiersBreakMoveKeys: "ModifiersBreakMoveKeys",
};

const pad = (index: number) => String(index).padStart(2, "0");

/** Finds the [keyboard] section's line range (body only, header excluded). */
function sectionRange(lines: string[]): { start: number; end: number } | null {
  const header = lines.findIndex(
    (line) => line.trim().toLowerCase() === `[${SECTION}]`,
  );
  if (header < 0) return null;
  let end = header + 1;
  while (end < lines.length && !/^\s*\[/.test(lines[end])) end++;
  return { start: header + 1, end };
}

export function parseGameKeyboard(text: string): GameKeyboard {
  const lines = text.split(/\r?\n/);
  const range = sectionRange(lines);
  const values = new Map<string, number>();
  if (range) {
    for (const line of lines.slice(range.start, range.end)) {
      const match = /^\s*([^=;]+?)\s*=\s*(-?\d+)/.exec(line);
      if (match) values.set(match[1].toLowerCase(), Number(match[2]));
    }
  }
  const bindings: GameKeyBinding[] = [];
  for (let i = 0; i < GAME_KEYBOARD_ACTIONS; i++) {
    bindings.push({
      key: values.get(`key${pad(i)}`) ?? 0,
      mods: values.get(`shift${pad(i)}`) ?? 0,
    });
  }
  const flag = (name: string, fallback: boolean) => {
    const value = values.get(name.toLowerCase());
    return value === undefined ? fallback : value !== 0;
  };
  return {
    bindings,
    options: {
      ctrlModifier: flag(OPTION_KEYS.ctrlModifier, true),
      altModifier: flag(OPTION_KEYS.altModifier, true),
      forwardBreaksRunlock: flag(OPTION_KEYS.forwardBreaksRunlock, false),
      modifiersBreakMoveKeys: flag(OPTION_KEYS.modifiersBreakMoveKeys, false),
    },
  };
}

const clampInt = (value: unknown, min: number, max: number): number => {
  const n = Math.trunc(Number(value));
  return Number.isFinite(n) ? Math.min(max, Math.max(min, n)) : min;
};

/** Validates a renderer payload into a full keyboard state. */
export function normalizeGameKeyboard(value: unknown): GameKeyboard {
  const input = (value ?? {}) as Partial<GameKeyboard>;
  if (
    !Array.isArray(input.bindings) ||
    input.bindings.length !== GAME_KEYBOARD_ACTIONS
  )
    throw new Error(`Expected ${GAME_KEYBOARD_ACTIONS} key bindings.`);
  const options = (input.options ?? {}) as Partial<GameKeyboardOptions>;
  return {
    bindings: input.bindings.map((b) => {
      // 0 means "use the keyboard.dat default" to the client's loader, so it
      // is kept as is; the window clears a key with 109 (<No Key>) instead.
      return { key: clampInt(b?.key, 0, 255), mods: clampInt(b?.mods, 0, 7) };
    }),
    options: {
      ctrlModifier: options.ctrlModifier !== false,
      altModifier: options.altModifier !== false,
      forwardBreaksRunlock: options.forwardBreaksRunlock === true,
      modifiersBreakMoveKeys: options.modifiersBreakMoveKeys === true,
    },
  };
}

/** Rewrites the [keyboard] section in place; everything else is kept. */
export function applyGameKeyboard(
  text: string,
  keyboard: GameKeyboard,
): string {
  const eol = text.includes("\r\n") ? "\r\n" : "\n";
  const lines = text.length ? text.split(/\r?\n/) : [];
  const owned = new Set<string>(
    Object.values(OPTION_KEYS).map((k) => k.toLowerCase()),
  );
  for (let i = 0; i < GAME_KEYBOARD_ACTIONS; i++) {
    owned.add(`key${pad(i)}`);
    owned.add(`shift${pad(i)}`);
  }
  const body: string[] = [];
  for (const [option, name] of Object.entries(OPTION_KEYS))
    body.push(
      `${name}=${keyboard.options[option as keyof GameKeyboardOptions] ? 1 : 0}`,
    );
  // Same order the client writes: highest slot first.
  for (let i = GAME_KEYBOARD_ACTIONS - 1; i >= 0; i--) {
    body.push(`shift${pad(i)}=${keyboard.bindings[i].mods}`);
    body.push(`key${pad(i)}=${keyboard.bindings[i].key}`);
  }
  const range = sectionRange(lines);
  if (!range) {
    while (lines.length && lines[lines.length - 1] === "") lines.pop();
    return [`[${SECTION}]`, ...body, ...lines, ""].join(eol);
  }
  const kept = lines.slice(range.start, range.end).filter((line) => {
    const match = /^\s*([^=;]+?)\s*=/.exec(line);
    return !match || !owned.has(match[1].toLowerCase());
  });
  // Keep unrelated [keyboard] keys (usemmo etc.) after the bindings.
  const separator =
    range.end < lines.length && lines[range.end - 1]?.trim() === "" ? [""] : [];
  lines.splice(
    range.start,
    range.end - range.start,
    ...body,
    ...kept.filter((l) => l.trim() !== ""),
    ...separator,
  );
  return lines.join(eol);
}

export async function readGameKeyboardFile(
  file: string,
): Promise<GameKeyboard> {
  let text = "";
  try {
    text = await readFile(file, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
  }
  return parseGameKeyboard(text);
}

export async function writeGameKeyboardFile(
  file: string,
  keyboard: GameKeyboard,
): Promise<void> {
  let text = "";
  try {
    text = await readFile(file, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
  }
  await writeFile(file, applyGameKeyboard(text, keyboard), "utf8");
}
