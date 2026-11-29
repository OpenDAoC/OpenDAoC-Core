import path from "node:path";
import type { ChildProcess, SpawnOptions } from "node:child_process";
import { resolveLinuxGameRunner } from "./platform-runtime.ts";
import {
  characterSelectPatchAllowed,
  statsPanelScaleAllowed,
  weatherCommandsAllowed,
  weatherEffectsAllowed,
} from "./stats-panel-scale.ts";
import { LinuxGamePatcher } from "./linux-game-patcher.ts";
import { waitForDaocProcess } from "./processes.ts";
import type {
  Environment,
  Logger,
  Platform,
  ProcessAdapter,
  ProcessRecord,
} from "./types.ts";
import { silentLogger } from "./types.ts";

export interface DaocLaunchRequest {
  gamePath: string;
  ip: string;
  port: number;
  account: string;
  password: string;
  character?: string | null;
  realm?: string | null;
  customCommand?: string | null;
  wineExecutable?: string | null;
  winePrefix?: string | null;
  linuxLauncherHelper?: string | null;
  btuiRegistryPath?: string | null;
  launcherConfigPath?: string | null;
  clipboardPasteEnabled?: boolean;
  statsPanelScaleEnabled?: boolean;
  legacyIconsEnabled?: boolean;
  weatherEnabled?: boolean;
  characterSelectEnabled?: boolean;
  /** Off: the helper skips the native item tooltip patch (stock tooltips). */
  itemTooltipsEnabled?: boolean;
  weatherCommandsAllowed?: boolean;
  disableRuntimePatches?: boolean;
  charPatch?: readonly string[];
  buttonPatch?: readonly string[];
  monsterRange?: number;
}

export interface LaunchResult {
  runner: ChildProcess;
  game: Promise<ProcessRecord>;
  redactedArguments: string[];
}

export function buildDaocArguments(request: DaocLaunchRequest): string[] {
  if (
    !Number.isInteger(request.port) ||
    request.port < 1 ||
    request.port > 65535
  )
    throw new Error("DAoC server port is invalid.");
  if (!request.gamePath.trim()) throw new Error("DAoC game path is required.");
  const args = [
    request.gamePath,
    request.ip,
    String(request.port),
    "42",
    request.account,
    request.password,
  ];
  if (request.character?.trim() && request.realm?.trim()) {
    args.push(request.character, request.realm);
  }
  return args;
}

export function redactDaocArguments(args: readonly string[]): string[] {
  return args.map((arg, index) =>
    index === 5 ? `<redacted:${[...arg].length} chars>` : arg,
  );
}

export function resolveWineServer(wineCommand: string): string | undefined {
  const value = wineCommand.trim();
  const pathApi = value.includes("/") ? path.posix : path;
  const parsed = pathApi.parse(value);
  if (!/^wine(?:64)?(?:-.*)?$/i.test(parsed.base)) return undefined;
  return parsed.dir ? pathApi.join(parsed.dir, "wineserver") : "wineserver";
}

export class GameLauncher {
  private readonly processes: ProcessAdapter;
  private readonly options: {
    platform?: Platform;
    environment?: Environment;
    logger?: Logger;
    detectionTimeoutMs?: number;
    linuxGamePatcher?: Pick<LinuxGamePatcher, "patchGame">;
  };

  constructor(
    processes: ProcessAdapter,
    options: {
      platform?: Platform;
      environment?: Environment;
      logger?: Logger;
      detectionTimeoutMs?: number;
      linuxGamePatcher?: Pick<LinuxGamePatcher, "patchGame">;
    } = {},
  ) {
    this.processes = processes;
    this.options = options;
  }

  async launch(request: DaocLaunchRequest): Promise<LaunchResult> {
    const platform = this.options.platform ?? process.platform;
    const environment = this.options.environment ?? process.env;
    const logger = this.options.logger ?? silentLogger;
    const args = buildDaocArguments(request);
    const redactedArguments = redactDaocArguments(args);
    const cwd = path.dirname(request.gamePath);
    let command: string;
    let commandArgs: string[];
    let spawnOptions: SpawnOptions = { cwd };

    if (platform === "linux" && request.customCommand?.trim()) {
      command = "sh";
      commandArgs = ["-lc", request.customCommand.trim()];
      spawnOptions = {
        cwd,
        env: {
          ...process.env,
          ...environment,
          BT_LAUNCHER_DISABLE_RUNTIME_PATCHES: request.disableRuntimePatches
            ? "1"
            : "0",
          ...(request.winePrefix?.trim()
            ? { WINEPREFIX: request.winePrefix.trim() }
            : {}),
          BT_DAOC_GAME_PATH: request.gamePath,
          BT_DAOC_SERVER_IP: request.ip,
          BT_DAOC_SERVER_PORT: String(request.port),
          BT_DAOC_ACCOUNT: request.account,
          BT_DAOC_PASSWORD: request.password,
          BT_DAOC_CHARACTER: request.character ?? "",
          BT_DAOC_REALM: request.realm ?? "",
          ...(request.btuiRegistryPath?.trim()
            ? { BTUI_MVP_REGISTRY_PATH: request.btuiRegistryPath.trim() }
            : {}),
          ...(request.launcherConfigPath?.trim()
            ? { BTUI_LAUNCHER_CONFIG_PATH: request.launcherConfigPath.trim() }
            : {}),
          ...(request.clipboardPasteEnabled !== undefined
            ? {
                BTUI_CLIPBOARD_PASTE_ENABLED: request.clipboardPasteEnabled
                  ? "1"
                  : "0",
              }
            : {}),
        },
      };
    } else if (platform === "linux") {
      if (!request.linuxLauncherHelper?.trim()) {
        throw new Error(
          "The Linux suspended-process game launcher is unavailable. Reinstall the Blackthorn CEF runtime.",
        );
      }
      command =
        request.wineExecutable?.trim() ||
        (await resolveLinuxGameRunner(this.processes, environment));
      commandArgs = [
        request.linuxLauncherHelper.trim(),
        ...args.map((value, index) =>
          index === 0 && value.startsWith("/")
            ? `Z:${value.replaceAll("/", "\\")}`
            : value,
        ),
      ];
      spawnOptions = {
        cwd,
        env: {
          ...process.env,
          ...environment,
          BT_LAUNCHER_DISABLE_RUNTIME_PATCHES: request.disableRuntimePatches
            ? "1"
            : "0",
          ...(request.winePrefix?.trim()
            ? { WINEPREFIX: request.winePrefix.trim() }
            : {}),
          ...(request.btuiRegistryPath?.trim()
            ? { BTUI_MVP_REGISTRY_PATH: request.btuiRegistryPath.trim() }
            : {}),
          ...(request.launcherConfigPath?.trim()
            ? { BTUI_LAUNCHER_CONFIG_PATH: request.launcherConfigPath.trim() }
            : {}),
          ...(request.clipboardPasteEnabled !== undefined
            ? {
                BTUI_CLIPBOARD_PASTE_ENABLED: request.clipboardPasteEnabled
                  ? "1"
                  : "0",
              }
            : {}),
          // The Wine-side launcher applies runtime patches before resuming
          // DAoC. This avoids Linux /proc/<pid>/mem restrictions such as
          // kernel.yama.ptrace_scope=1 for normal automatic launches.
          BT_LAUNCHER_MONSTER_RANGE:
            request.monsterRange === undefined
              ? ""
              : String(request.monsterRange),
          BT_LAUNCHER_CHAR_PATCHES: (request.charPatch ?? []).join(","),
          // The helper loads btui_stats_panel.dll from its own directory.
          BT_LAUNCHER_STATS_PANEL: statsPanelScaleAllowed(
            request.statsPanelScaleEnabled,
          )
            ? "1"
            : "",
          BT_LAUNCHER_CHARACTER_SELECT: characterSelectPatchAllowed(
            process.env,
            request.characterSelectEnabled,
          )
            ? "1"
            : "",
          BT_LAUNCHER_LEGACY_ICONS: request.legacyIconsEnabled ? "1" : "",
          BT_LAUNCHER_DISABLE_ITEM_TOOLTIPS:
            request.itemTooltipsEnabled === false ? "1" : "",
          BT_LAUNCHER_WEATHER: weatherEffectsAllowed(
            process.env,
            request.weatherEnabled,
          )
            ? "1"
            : "",
          BT_LAUNCHER_WEATHER_COMMANDS: weatherCommandsAllowed(request)
            ? "1"
            : "",
          BT_LAUNCHER_BUTTON_PATCHES: (request.buttonPatch ?? []).join(","),
        },
      };

      // A wineserver can outlive an AppImage/container launcher process. On
      // the next launcher run its X11 MIT-SHM handles belong to the old IPC
      // namespace, causing Wine to abort in X_ShmPutImage before DAoC starts.
      // Reset only the configured prefix and wait for that server to exit.
      const wineServer = resolveWineServer(command);
      if (wineServer && (await this.processes.commandExists(wineServer))) {
        const resetEnvironment = spawnOptions.env;
        const stopped = await this.processes.run(wineServer, ["-k"], {
          env: resetEnvironment,
        });
        if (stopped.exitCode === 0) {
          await this.processes.run(wineServer, ["-w"], {
            env: resetEnvironment,
          });
          logger.info("Reset Wine server before DAoC launch", {
            command: wineServer,
            winePrefix: request.winePrefix?.trim() || undefined,
          });
        } else {
          logger.warn("Could not reset Wine server before DAoC launch", {
            command: wineServer,
            exitCode: stopped.exitCode,
            detail: stopped.stderr.trim().slice(-1_000),
          });
        }
      }
    } else if (platform === "win32") {
      throw new Error(
        "Windows DAoC launch is owned by the suspended-process native adapter.",
      );
    } else {
      throw new Error(
        `DAoC launch is not implemented for platform '${platform}'.`,
      );
    }

    logger.info("Starting DAoC", {
      command,
      arguments: redactedArguments,
      cwd,
    });
    const runner = this.processes.spawn(command, commandArgs, spawnOptions);
    let stderrTail = "";
    let gameDetected = false;
    runner.stdout?.on("data", (chunk) =>
      logger.info("DAoC runner stdout", String(chunk).trimEnd()),
    );
    runner.stderr?.on("data", (chunk) => {
      const text = String(chunk);
      stderrTail = `${stderrTail}${text}`.slice(-8_192);
      logger.warn("DAoC runner stderr", text.trimEnd());
    });
    const detectionController = new AbortController();
    const runnerEnded = new Promise<never>((_resolve, reject) => {
      runner.once("error", (error) => {
        if (gameDetected) return;
        reject(
          new Error(`Wine failed to start DAoC: ${error.message}`, {
            cause: error,
          }),
        );
      });
      runner.once("exit", (code, signal) => {
        if (gameDetected) return;
        const rawDetail = stderrTail.trim();
        const detail = (
          request.password
            ? rawDetail.replaceAll(request.password, "<redacted>")
            : rawDetail
        ).slice(-2_000);
        reject(
          new Error(
            `Wine exited before DAoC started (${signal ? `signal ${signal}` : `exit code ${code ?? "unknown"}`})${detail ? `: ${detail}` : "."}`,
          ),
        );
      });
    });
    const detectedGame = Promise.race([
      waitForDaocProcess(this.processes, {
        timeoutMs: this.options.detectionTimeoutMs ?? 60_000,
        excludePids: runner.pid ? [runner.pid] : [],
        signal: detectionController.signal,
      }),
      runnerEnded,
    ]).then(
      (record) => {
        gameDetected = true;
        detectionController.abort();
        return record;
      },
      (error) => {
        detectionController.abort();
        if (runner.exitCode === null && !runner.killed) runner.kill();
        throw error;
      },
    );
    const game =
      platform === "linux"
        ? detectedGame.then(async (record) => {
            const patcher =
              this.options.linuxGamePatcher ?? new LinuxGamePatcher({ logger });
            const runtimePatchesApplied = Boolean(
              request.linuxLauncherHelper?.trim() &&
                !request.customCommand?.trim(),
            );
            await patcher.patchGame(record.pid, {
              ...(request.disableRuntimePatches
                ? { disableRuntimePatches: true }
                : {}),
              charPatch: request.charPatch,
              buttonPatch: request.buttonPatch,
              ...(request.monsterRange === undefined
                ? {}
                : { monsterRange: request.monsterRange }),
              ...(runtimePatchesApplied
                ? {
                    startupPatchApplied: true,
                    runtimePatchesApplied: true,
                  }
                : {}),
            });
            if (runtimePatchesApplied)
              logger.info("Linux runtime patches applied by Wine launcher", {
                pid: record.pid,
              });
            return record;
          })
        : detectedGame;
    return { runner, game, redactedArguments };
  }
}
