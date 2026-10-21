import type { SetActivity } from "@xhayper/discord-rpc";
import { Blob as NodeBlob } from "node:buffer";
import { createRequire } from "node:module";
import {
  ReadableStream as NodeReadableStream,
  TransformStream as NodeTransformStream,
} from "node:stream/web";
import {
  TextDecoder as NodeTextDecoder,
  TextEncoder as NodeTextEncoder,
} from "node:util";

export const DISCORD_CLIENT_ID = "1516218666679533678";

export interface DiscordPresenceUser {
  setActivity(activity: SetActivity): Promise<unknown>;
  clearActivity(): Promise<void>;
}

export interface DiscordPresenceClient {
  readonly user?: DiscordPresenceUser;
  login(): Promise<void>;
  destroy(): Promise<void>;
}

export interface DiscordPresenceLogger {
  info(message: string): void;
  warn(message: string, error?: unknown): void;
}

export type DiscordPresenceClientFactory = () =>
  | DiscordPresenceClient
  | Promise<DiscordPresenceClient>;

export type DiscordPresenceMode = "launcher" | "playing";

type DiscordRpcModule = typeof import("@xhayper/discord-rpc");

const DISCORD_DETAILS_URL = "https://blackthorn-daoc.com/";

function activityFor(mode: DiscordPresenceMode, now: () => Date): SetActivity {
  if (mode === "launcher") {
    return {
      details: DISCORD_DETAILS_URL,
      detailsUrl: DISCORD_DETAILS_URL,
      startTimestamp: now(),
      state: "Preparing to enter the realm",
      largeImageKey: "server-logo",
      largeImageText: "Blackthorn DAoC",
      partyId: "blackthorn-daoc",
      partySize: 0,
      partyMax: 0,
    };
  }

  return {
    details: DISCORD_DETAILS_URL,
    detailsUrl: DISCORD_DETAILS_URL,
    startTimestamp: now(),
    state: "Dark Age of Camelot Freeshard",
    largeImageKey: "server-logo",
    largeImageText: "Blackthorn DAoC",
    partyId: "blackthorn-daoc",
    partySize: 0,
    partyMax: 0,
  };
}

function loadDiscordRpc(): DiscordRpcModule {
  // Electron's CJS resolver understands packages stored inside app.asar.
  // Node's dynamic ESM resolver does not reliably resolve a bare package from
  // that virtual filesystem, even when electron-builder included it.
  const runtimeRequire = createRequire(__filename);
  return runtimeRequire("@xhayper/discord-rpc") as DiscordRpcModule;
}

export function ensureDiscordRpcWebGlobals(): void {
  const runtime = globalThis as Record<string, unknown>;

  // Electron 22 embeds Node 16, which predates these globals. The current
  // @xhayper/discord-rpc dependency loads Undici, which expects them during
  // module initialization. Keep the compatibility layer local to Discord RPC
  // so the rest of the launcher can continue using the Electron 22 runtime.
  runtime.ReadableStream ??= NodeReadableStream;
  runtime.TransformStream ??= NodeTransformStream;
  runtime.Blob ??= NodeBlob;
  runtime.TextEncoder ??= NodeTextEncoder;
  runtime.TextDecoder ??= NodeTextDecoder;
}

const defaultLogger: DiscordPresenceLogger = {
  info: (message) => console.info(message),
  warn: (message, error) => console.warn(message, error),
};

export class DiscordPresenceService {
  private client: DiscordPresenceClient | undefined;
  private desiredMode: DiscordPresenceMode | undefined;
  private appliedMode: DiscordPresenceMode | undefined;
  private transition: Promise<void> = Promise.resolve();
  private readonly createClient: DiscordPresenceClientFactory;
  private readonly logger: DiscordPresenceLogger;
  private readonly now: () => Date;

  constructor(
    createClient: DiscordPresenceClientFactory,
    logger: DiscordPresenceLogger = defaultLogger,
    now: () => Date = () => new Date(),
  ) {
    this.createClient = createClient;
    this.logger = logger;
    this.now = now;
  }

  setLauncher(): Promise<void> {
    this.desiredMode = "launcher";
    return this.enqueue();
  }

  setPlaying(): Promise<void> {
    this.desiredMode = "playing";
    return this.enqueue();
  }

  clear(): Promise<void> {
    this.desiredMode = undefined;
    return this.enqueue();
  }

  shutdown(): Promise<void> {
    return this.clear();
  }

  private enqueue(): Promise<void> {
    this.transition = this.transition.then(() => this.synchronize());
    return this.transition;
  }

  private async synchronize(): Promise<void> {
    if (!this.desiredMode) {
      await this.disconnect();
      return;
    }

    let client: DiscordPresenceClient | undefined;
    try {
      client = this.client;
      if (!client) {
        client = await this.createClient();
        await client.login();
        if (!this.desiredMode) {
          await client.destroy().catch(() => undefined);
          return;
        }
        this.client = client;
      }
      if (!client.user)
        throw new Error("Discord connected without a current user");

      const mode = this.desiredMode;
      if (!mode || this.appliedMode === mode) return;
      await client.user.setActivity(activityFor(mode, this.now));
      this.appliedMode = mode;
      this.logger.info(`[DiscordRPC] ${mode} presence set.`);
    } catch (error) {
      // Discord being closed or IPC being unavailable must never block launch.
      const failedClient = this.client ?? client;
      this.client = undefined;
      this.appliedMode = undefined;
      await failedClient?.destroy().catch(() => undefined);
      this.logger.warn("[DiscordRPC] Could not set Discord presence.", error);
    }
  }

  private async disconnect(): Promise<void> {
    const client = this.client;
    this.client = undefined;
    this.appliedMode = undefined;
    if (!client) return;

    try {
      await client.user?.clearActivity();
    } catch (error) {
      this.logger.warn("[DiscordRPC] Failed to clear Discord presence.", error);
    }
    try {
      await client.destroy();
    } catch (error) {
      this.logger.warn("[DiscordRPC] Failed to close Discord IPC.", error);
    }
    this.logger.info(
      "[DiscordRPC] Presence cleared and IPC connection closed.",
    );
  }
}

export function createDiscordPresenceService(
  logger: DiscordPresenceLogger = defaultLogger,
): DiscordPresenceService {
  return new DiscordPresenceService(async () => {
    // @xhayper/discord-rpc currently pulls an undici release that requires
    // Node 18 web globals. Load it only when presence is actually needed so
    // the Windows 8.1-compatible Electron 22 launcher can still start.
    ensureDiscordRpcWebGlobals();
    const { Client } = loadDiscordRpc();
    return new Client({ clientId: DISCORD_CLIENT_ID });
  }, logger);
}
