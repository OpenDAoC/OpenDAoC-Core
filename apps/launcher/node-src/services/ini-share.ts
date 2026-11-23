import { deflateRawSync, inflateRawSync } from "node:zlib";

/**
 * Share codes: chosen INI sections packed into one line of text a player can
 * paste in chat, Discord or a forum post, so a friend gets the same layout.
 *
 * BTUI1.<base64url of deflate-raw JSON {v:1, from, sections:{name:text}}>
 */

const PREFIX = "BTUI1.";
const MAX_CODE_LENGTH = 200_000;
const MAX_INI_BYTES = 256 * 1024;
const SECTION_NAME = /^[A-Za-z][A-Za-z0-9 _-]{0,40}$/u;

export interface SharedSettings {
  /** Who made the code, as they typed it; shown only. */
  from: string;
  sections: Map<string, string>;
}

function cleanSection(name: string, text: string): string {
  // One header, then only key=value lines: nothing else is a setting.
  const lines = text
    .replace(/\r\n/gu, "\n")
    .split("\n")
    .slice(1)
    .filter((line) => /^[^\s=[\]][^=\n]*=[^\n]*$/u.test(line));
  return [`[${name}]`, ...lines].join("\n");
}

export function encodeShareCode(settings: SharedSettings): string {
  const sections: Record<string, string> = {};
  for (const [name, text] of settings.sections) {
    if (!SECTION_NAME.test(name)) continue;
    sections[name] = cleanSection(name, text);
  }
  if (Object.keys(sections).length === 0)
    throw new Error("There is nothing to share.");
  const json = JSON.stringify({
    v: 1,
    from: settings.from.slice(0, 40),
    sections,
  });
  return `${PREFIX}${deflateRawSync(Buffer.from(json, "utf8"), { level: 9 }).toString("base64url")}`;
}

export function decodeShareCode(code: string): SharedSettings {
  const value = code.replace(/\s+/gu, "");
  if (!value.startsWith(PREFIX))
    throw new Error(
      "That is not a Blackthorn settings code. It starts with BTUI1.",
    );
  if (value.length > MAX_CODE_LENGTH) throw new Error("That code is too long.");
  let parsed: unknown;
  try {
    const raw = inflateRawSync(
      Buffer.from(value.slice(PREFIX.length), "base64url"),
      {
        maxOutputLength: MAX_INI_BYTES,
      },
    );
    parsed = JSON.parse(raw.toString("utf8"));
  } catch {
    throw new Error("That code is damaged. Copy all of it and try again.");
  }
  const data = parsed as { v?: unknown; from?: unknown; sections?: unknown };
  if (data?.v !== 1 || !data.sections || typeof data.sections !== "object")
    throw new Error(
      "That code is from a newer launcher. Update and try again.",
    );
  const sections = new Map<string, string>();
  for (const [name, text] of Object.entries(
    data.sections as Record<string, unknown>,
  )) {
    if (!SECTION_NAME.test(name) || typeof text !== "string") continue;
    sections.set(name, cleanSection(name, text));
  }
  if (sections.size === 0) throw new Error("That code holds no settings.");
  const from =
    typeof data.from === "string"
      ? data.from
          .replace(/[\u0000-\u001f]/gu, "")
          .trim()
          .slice(0, 40)
      : "";
  return { from, sections };
}
