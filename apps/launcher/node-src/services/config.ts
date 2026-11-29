import {
  copyFile,
  mkdir,
  readFile,
  rename,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import type { BtuiRendererOptions } from "../../src/models/config.ts";
import type { Environment, Platform } from "./types.ts";
import { cloneSerializable } from "./clone.ts";
import { FIXED_PLAYER_NAMEPLATE_RANGE } from "./nameplate.ts";

/**
 * Only `btuiDisplayMode` selects companion mode. The deprecated
 * `btuiPresentation` / `btuiWindowMode` keys are ignored and stripped on save,
 * so a config that ended up in companion mode by way of the old first-run
 * default returns to in-game.
 */
function resolveBtuiPresentationMode(options: {
  btuiDisplayMode?: { mode?: unknown };
}): "inGame" | "companion" {
  return options.btuiDisplayMode?.mode === "companion" ? "companion" : "inGame";
}

/**
 * config.json as the launcher process sees it. The fields below are the ones it
 * reads and validates; `BtuiRendererOptions` covers the BTUI settings only the
 * renderer reads — effect window layouts, menu layout, auto-open windows. Those
 * are stored and handed back exactly as they arrived, since the renderer
 * normalizes them itself where it uses them and a second set of checks here
 * would only be one more thing to drift.
 *
 * Carrying them through is the point: a save used to rebuild this object from
 * its own field list, which silently dropped every BTUI setting on disk.
 */
export interface LauncherConfig {
  gamePath: string;
  lastPatchVersion?: string;
  autoLogin?: boolean;
  devOptions: { logLevel: string; localServer: boolean };
  keyBindings: Record<string, string>;
  loginOptions: {
    token?: string | null;
    autoLogin: boolean;
    character?: string | null;
    realm?: number | null;
  };
  uiOptions: Partial<BtuiRendererOptions> & {
    iconVersion?: "old" | "new";
    disableMapPatching: boolean;
    btuiDisplayMode: {
      mode: "inGame" | "companion";
      display?: {
        id: number;
        label?: string;
        bounds: { x: number; y: number; width: number; height: number };
      };
    };
    linuxGameCustomCommand: string;
    linuxWineExecutable: string;
    linuxWinePrefix: string;
    linuxWinePrefixPrompted: boolean;
    scriptingPolicyAcceptedVersion: number;
    floatingUiPosition?: { x: number; y: number } | null;
    nameplateDistancePatch: {
      enabled: boolean;
      playerRange: number;
      monsterRange: number;
    };
    clipboardPasteEnabled: boolean;
    statsPanelScaleEnabled: boolean;
    legacyIconsEnabled: boolean;
    /** Storm effects at low cost (btmod `quality low`), for old graphics cards. */
    weatherEffectsLowCost: boolean;
    /** Snow at all (btmod `snow-enabled`): off = no falling or settled snow. */
    snowEnabled: boolean;
    /** Off: launch the stock client without runtime patches. */
    runtimePatchesEnabled: boolean;
    weatherEnabled: boolean;
    characterSelectEnabled: boolean;
    monsterCorpsesEnabled: boolean;
    /** Blackthorn item tooltips (native tooltip runtime patch); off = stock DAoC tooltips. */
    itemTooltipsEnabled: boolean;
  };
}

export const defaultLauncherConfig: LauncherConfig = {
  gamePath: "",
  devOptions: { logLevel: "info", localServer: false },
  keyBindings: {},
  loginOptions: { token: null, autoLogin: false, character: null, realm: null },
  uiOptions: {
    disableMapPatching: false,
    btuiDisplayMode: { mode: "inGame" },
    linuxGameCustomCommand: "",
    linuxWineExecutable: "",
    linuxWinePrefix: "",
    linuxWinePrefixPrompted: false,
    scriptingPolicyAcceptedVersion: 0,
    floatingUiPosition: null,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_PLAYER_NAMEPLATE_RANGE,
      monsterRange: 1200,
    },
    clipboardPasteEnabled: true,
    statsPanelScaleEnabled: true,
    legacyIconsEnabled: false,
    weatherEffectsLowCost: false,
    snowEnabled: true,
    runtimePatchesEnabled: true,
    weatherEnabled: true,
    characterSelectEnabled: true,
    monsterCorpsesEnabled: true,
    itemTooltipsEnabled: true,
  },
};

async function exists(file: string): Promise<boolean> {
  return stat(file).then(
    () => true,
    () => false,
  );
}

export async function resolveLauncherConfigPath(options: {
  executableDirectory: string;
  platform?: Platform;
  environment?: Environment;
}): Promise<string> {
  const platform = options.platform ?? process.platform;
  const environment = options.environment ?? process.env;
  const portable = path.join(options.executableDirectory, "config.json");
  if (platform !== "linux") return portable;
  const home =
    environment.XDG_CONFIG_HOME ||
    (environment.HOME ? path.join(environment.HOME, ".config") : undefined);
  if (!home) return portable;
  const userConfig = path.join(home, "bt-launcher", "config.json");
  const legacyConfig = path.join(home, "com.blackthorn", "config.json");
  if (await exists(userConfig)) return userConfig;
  if (await exists(legacyConfig)) {
    await mkdir(path.dirname(userConfig), { recursive: true });
    await copyFile(legacyConfig, userConfig);
    return userConfig;
  }
  if (await exists(portable)) return portable;
  return userConfig;
}

function object(value: unknown): Record<string, unknown> {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : {};
}

export function normalizeLauncherConfig(value: unknown): LauncherConfig {
  const root = object(value);
  const dev = object(root.devOptions);
  const login = object(root.loginOptions);
  const ui = object(root.uiOptions);
  const nameplate = object(ui.nameplateDistancePatch);
  const presentation = object(ui.btuiDisplayMode);
  const presentationDisplay = object(presentation.display);
  const presentationBounds = object(presentationDisplay.bounds);
  // The one place the launcher takes the file at its word. Every key it does
  // validate is written over this, so a field the launcher owns is still
  // exactly what the checks below make of it. The deprecated presentation keys
  // are dropped here so they stop travelling with the config.
  const {
    btuiPresentation: _deprecatedBtuiPresentation,
    btuiWindowMode: _deprecatedBtuiWindowMode,
    weatherSound: _deprecatedWeatherSound,
    ...btuiOptions
  } = ui as Partial<BtuiRendererOptions> & {
    btuiPresentation?: unknown;
    btuiWindowMode?: unknown;
    weatherSound?: unknown;
  };
  void _deprecatedBtuiPresentation;
  void _deprecatedBtuiWindowMode;
  void _deprecatedWeatherSound;
  return {
    gamePath: typeof root.gamePath === "string" ? root.gamePath : "",
    lastPatchVersion:
      typeof root.lastPatchVersion === "string"
        ? root.lastPatchVersion
        : undefined,
    autoLogin: typeof root.autoLogin === "boolean" ? root.autoLogin : undefined,
    devOptions: {
      logLevel: typeof dev.logLevel === "string" ? dev.logLevel : "info",
      localServer:
        typeof dev.localServer === "boolean" ? dev.localServer : false,
    },
    keyBindings: Object.fromEntries(
      Object.entries(object(root.keyBindings)).filter(
        (entry): entry is [string, string] => typeof entry[1] === "string",
      ),
    ),
    loginOptions: {
      token: typeof login.token === "string" ? login.token : null,
      autoLogin: typeof login.autoLogin === "boolean" ? login.autoLogin : false,
      character: typeof login.character === "string" ? login.character : null,
      realm: typeof login.realm === "number" ? login.realm : null,
    },
    uiOptions: {
      ...btuiOptions,
      iconVersion:
        ui.iconVersion === "old" || ui.iconVersion === "new"
          ? ui.iconVersion
          : undefined,
      disableMapPatching:
        typeof ui.disableMapPatching === "boolean"
          ? ui.disableMapPatching
          : false,
      btuiDisplayMode: {
        mode: resolveBtuiPresentationMode({ btuiDisplayMode: presentation }),
        ...(Number.isFinite(presentationDisplay.id) &&
        Number.isFinite(presentationBounds.x) &&
        Number.isFinite(presentationBounds.y) &&
        Number.isFinite(presentationBounds.width) &&
        Number.isFinite(presentationBounds.height)
          ? {
              display: {
                id: Number(presentationDisplay.id),
                ...(typeof presentationDisplay.label === "string" &&
                presentationDisplay.label.trim()
                  ? { label: presentationDisplay.label.trim() }
                  : {}),
                bounds: {
                  x: Number(presentationBounds.x),
                  y: Number(presentationBounds.y),
                  width: Number(presentationBounds.width),
                  height: Number(presentationBounds.height),
                },
              },
            }
          : {}),
      },
      linuxGameCustomCommand:
        typeof ui.linuxGameCustomCommand === "string"
          ? ui.linuxGameCustomCommand
          : "",
      linuxWineExecutable:
        typeof ui.linuxWineExecutable === "string"
          ? ui.linuxWineExecutable.trim()
          : "",
      linuxWinePrefix:
        typeof ui.linuxWinePrefix === "string" ? ui.linuxWinePrefix.trim() : "",
      linuxWinePrefixPrompted:
        typeof ui.linuxWinePrefixPrompted === "boolean"
          ? ui.linuxWinePrefixPrompted
          : typeof ui.linuxWinePrefix === "string" &&
            Boolean(ui.linuxWinePrefix.trim()),
      scriptingPolicyAcceptedVersion:
        typeof ui.scriptingPolicyAcceptedVersion === "number" &&
        Number.isInteger(ui.scriptingPolicyAcceptedVersion) &&
        ui.scriptingPolicyAcceptedVersion > 0
          ? ui.scriptingPolicyAcceptedVersion
          : 0,
      floatingUiPosition:
        typeof object(ui.floatingUiPosition).x === "number" &&
        typeof object(ui.floatingUiPosition).y === "number"
          ? {
              x: object(ui.floatingUiPosition).x as number,
              y: object(ui.floatingUiPosition).y as number,
            }
          : null,
      nameplateDistancePatch: {
        enabled:
          typeof nameplate.enabled === "boolean" ? nameplate.enabled : true,
        playerRange: FIXED_PLAYER_NAMEPLATE_RANGE,
        monsterRange:
          typeof nameplate.monsterRange === "number"
            ? nameplate.monsterRange
            : 1200,
      },
      clipboardPasteEnabled:
        typeof ui.clipboardPasteEnabled === "boolean"
          ? ui.clipboardPasteEnabled
          : true,
      statsPanelScaleEnabled:
        typeof ui.statsPanelScaleEnabled === "boolean"
          ? ui.statsPanelScaleEnabled
          : true,
      legacyIconsEnabled:
        typeof ui.legacyIconsEnabled === "boolean"
          ? ui.legacyIconsEnabled
          : false,
      weatherEffectsLowCost: ui.weatherEffectsLowCost === true,
      snowEnabled: ui.snowEnabled !== false,
      runtimePatchesEnabled: ui.runtimePatchesEnabled !== false,
      weatherEnabled: ui.weatherEnabled !== false,
      characterSelectEnabled: ui.characterSelectEnabled !== false,
      monsterCorpsesEnabled: ui.monsterCorpsesEnabled !== false,
      itemTooltipsEnabled: ui.itemTooltipsEnabled !== false,
    },
  };
}

export class ConfigStore {
  readonly file: string;

  constructor(file: string) {
    this.file = file;
  }

  /** Materialize a clean profile's config directory before renderers start. */
  async ensureDirectory(): Promise<void> {
    await mkdir(path.dirname(this.file), { recursive: true });
  }

  async load(): Promise<LauncherConfig> {
    try {
      return normalizeLauncherConfig(
        JSON.parse(await readFile(this.file, "utf8")),
      );
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code === "ENOENT")
        return cloneSerializable(defaultLauncherConfig);
      throw new Error(
        `Failed to load launcher config '${this.file}': ${(error as Error).message}`,
        { cause: error },
      );
    }
  }

  async save(config: LauncherConfig): Promise<void> {
    await this.ensureDirectory();
    const temporary = `${this.file}.${process.pid}.tmp`;
    await writeFile(
      temporary,
      `${JSON.stringify(normalizeLauncherConfig(config), null, 2)}\n`,
      { encoding: "utf8", mode: 0o600 },
    );
    await rename(temporary, this.file);
  }
}

export class RuntimeState {
  token = "";
  daocPid = 0;
  daocActive = false;
  btuiActive = false;
  activeWindows: string[] = [];
}
