// Game-file endpoints for the BTUI paper doll's figure (src/btui/figure). The figure code in the renderer is the
// browser client's (daoc-blackthorn/play): it parses NIFs and animations itself and asks a server for the game's
// tables and raw files. In game that server is the launcher, which already serves the CEF surfaces their pages
// (cef-ui-server.ts) and knows the game folder. Only the paths a dressed, idle player figure needs are answered,
// with the same shapes as play's src/server/zone-viewer-api.ts.
import type { ServerResponse } from "node:http";
import { readFile } from "node:fs/promises";
import path, { join as joinPath } from "node:path";
import { createFigureStore } from "./figures.ts";
import { createLiteStore } from "./store-lite.ts";

export const FIGURE_API_PREFIX = "/__figure/api/";

// The game's settings folder (game1127 keeps user.dat and the character inis there).
const SETTINGS_DIR =
  process.env.DAOC_SETTINGS_DIR ||
  path.join(process.env.APPDATA ?? "", "Electronic Arts", "Dark Age of Camelot", "Blackthorn");

/**
 * user.dat's [character_version] section: per race and gender whether figures are drawn Classic (0) or Catacombs
 * (1), as the game's Configure Figure Versions window saves it (game1127 0x5af03f; play's gameprefs.js). Only this
 * section is read out: user.dat also keeps the account.
 */
async function figureVersions(): Promise<Record<string, string> | null> {
  let text: string;
  try {
    text = await readFile(path.join(SETTINGS_DIR, "user.dat"), "latin1");
  } catch {
    return null;
  }
  const out: Record<string, string> = {};
  let inside = false;
  for (const line of text.split(/\r?\n/)) {
    const section = line.match(/^\s*\[(.+?)\]/);
    if (section) {
      inside = section[1].toLowerCase() === "character_version";
      continue;
    }
    const kv = inside ? line.match(/^\s*([^=;]+?)\s*=\s*(.*)$/) : null;
    if (kv) out[kv[1]] = kv[2].trim();
  }
  return out;
}

const BINARY_TYPES: Record<string, string> = {
  nif: "application/octet-stream",
  kfa: "application/octet-stream",
  dds: "image/vnd-ms.dds",
  tga: "image/x-tga",
  bmp: "image/bmp",
};

type FigureStore = ReturnType<typeof createFigureStore>;

export class FigureAssetRouter {
  private figures?: FigureStore;
  private gameDir?: string;
  private readonly gameDirOf: () => Promise<string | undefined>;

  constructor(gameDirOf: () => Promise<string | undefined>) {
    this.gameDirOf = gameDirOf;
  }

  private async store(): Promise<FigureStore> {
    const dir = (await this.gameDirOf())?.trim();
    if (!dir) throw Object.assign(new Error("The game folder is not set."), { status: 503 });
    if (!this.figures || this.gameDir !== dir) {
      this.figures = createFigureStore(createLiteStore(dir));
      this.gameDir = dir;
    }
    return this.figures;
  }

  /** Answers `pathname` (under FIGURE_API_PREFIX) and returns true, or returns false for any other path. */
  async handle(pathname: string, search: string, response: ServerResponse): Promise<boolean> {
    if (!pathname.startsWith(FIGURE_API_PREFIX)) return false;
    const path = pathname.slice(FIGURE_API_PREFIX.length);
    const query = new URLSearchParams(search);
    const json = (body: unknown, status = 200) => {
      const text = JSON.stringify(body);
      response.writeHead(status, {
        "content-type": "application/json; charset=utf-8",
        "cache-control": status === 200 ? "private, max-age=3600" : "no-store",
      });
      response.end(text);
    };
    const binary = (body: Buffer, ext: string, headers: Record<string, string> = {}) => {
      response.writeHead(200, {
        "content-type": BINARY_TYPES[ext] ?? "application/octet-stream",
        "content-length": String(body.byteLength),
        "cache-control": "private, max-age=3600",
        ...headers,
      });
      response.end(body);
    };
    const texture = (tex: { data: Buffer; format: string } | null) =>
      tex
        ? binary(tex.data, tex.format, { "x-texture-format": tex.format, "access-control-expose-headers": "x-texture-format" })
        : json({ error: "texture not found" }, 404);
    try {
      if (path === "userdat") {
        const versions = await figureVersions();
        json({ options: versions ? { character_version: versions } : null });
        return true;
      }
      const figures = await this.store();
      if (path === "ui/ppdmask") {
        // The inventory doll's arch (112 x 192; its alpha is the shape), drawn as a mask over the doll's figure.
        binary(await readFile(joinPath(this.gameDir!, "data", "ppdmask.tga")), "tga");
        return true;
      }
      let m: RegExpMatchArray | null;
      if (path === "figure/models") {
        const ids = (query.get("ids") ?? "")
          .split(",")
          .map(Number)
          .filter((n) => Number.isFinite(n) && n > 0)
          .slice(0, 200);
        json({ models: await figures.figures(ids), animNodes: await figures.boneNames() });
      } else if (path === "character/emotes") json({ emotes: await figures.emotes() });
      else if ((m = path.match(/^figure\/animset\/(\d+)$/))) json(await figures.animSet(+m[1]));
      else if ((m = path.match(/^object\/(\d+)\/appearance$/)))
        json(await figures.appearance(+m[1], query.get("female") === "1"));
      else if ((m = path.match(/^object\/(\d+)$/))) json(await figures.objectModel(+m[1]));
      else if ((m = path.match(/^item\/nif\/(.+)$/))) binary(await figures.itemFile(decodeURIComponent(m[1])), "nif");
      else if ((m = path.match(/^item\/texture\/(.+)$/))) texture(await figures.itemTexture(decodeURIComponent(m[1])));
      else if (path === "emblem/colours") json(await figures.emblemColours());
      else if (path === "figure/tints") json(await figures.tints());
      else if (path === "figure/horses") json({ horses: await figures.horses() });
      else if ((m = path.match(/^emblem\/insignia\/(\d+)$/))) texture(await figures.insigniaTexture(+m[1]));
      else if ((m = path.match(/^figure\/nif\/(.+)$/))) binary(await figures.nifBytes(decodeURIComponent(m[1])), "nif");
      else if ((m = path.match(/^figure\/fig3\/(s?fig\d{3}\/.+)$/i)))
        binary(await figures.fig3Bytes(decodeURIComponent(m[1])), "nif");
      else if ((m = path.match(/^figure\/anim\/(.+)$/))) binary(await figures.animBytes(decodeURIComponent(m[1])), "kfa");
      else if ((m = path.match(/^figure\/texture\/(.+)$/))) texture(await figures.texture(decodeURIComponent(m[1])));
      else json({ error: "Not found" }, 404);
    } catch (error) {
      const status = (error as { status?: number }).status ?? 500;
      if (!response.headersSent)
        json({ error: error instanceof Error ? error.message : "Figure request failed" }, status);
      else response.end();
    }
    return true;
  }
}
