import type { SetActivity } from "@xhayper/discord-rpc";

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

const defaultLogger: DiscordPresenceLogger = {
  info: (message) => console.info(message),
  warn: (message, error) => console.warn(message, error),
};

export class DiscordPresenceService {
  private client: DiscordPresenceClient | undefined;
  private desiredPlaying = false;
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

  setPlaying(): Promise<void> {
    this.desiredPlaying = true;
    return this.enqueue();
  }

  clear(): Promise<void> {
    this.desiredPlaying = false;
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
    if (!this.desiredPlaying) {
      await this.disconnect();
      return;
    }

    if (this.client) return;

    let client: DiscordPresenceClient | undefined;
    try {
      client = await this.createClient();
      await client.login();
      if (!this.desiredPlaying) {
        await client.destroy().catch(() => undefined);
        return;
      }
      if (!client.user)
        throw new Error("Discord connected without a current user");
      await client.user.setActivity({
        details: "https://blackthorn-daoc.com/",
        detailsUrl: "https://blackthorn-daoc.com/",
        startTimestamp: this.now(),
        state: "Dark Age of Camelot Freeshard",
        largeImageKey: "server-logo",
        largeImageText: "Blackthorn DAoC",
        partyId: "blackthorn-daoc",
        partySize: 0,
        partyMax: 0,
      });
      this.client = client;
      this.logger.info("[DiscordRPC] Playing presence set.");
    } catch (error) {
      // Discord being closed or IPC being unavailable must never block launch.
      await client?.destroy().catch(() => undefined);
      this.logger.warn("[DiscordRPC] Could not set Discord presence.", error);
    }
  }

  private async disconnect(): Promise<void> {
    const client = this.client;
    this.client = undefined;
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
    const { Client } = await import("@xhayper/discord-rpc");
    return new Client({ clientId: DISCORD_CLIENT_ID });
  }, logger);
}
