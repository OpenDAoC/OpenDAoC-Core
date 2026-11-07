import { randomBytes, timingSafeEqual } from "node:crypto";
import {
  createServer,
  type IncomingMessage,
  type Server,
  type ServerResponse,
} from "node:http";
import { WebSocketServer, type WebSocket } from "ws";
import type { Logger } from "./types.ts";
import type { CefWindowManifest } from "./cef-coordinator.ts";

export interface CefRealtimeRelayCommand {
  command: string;
  payload?: unknown;
}

/** AllMapObjects, UpdateMapObjects, EntityInfluences, RefetchExplorationPolygons.
 *  These arrive several times a second, so they go only to the surfaces that
 *  plot markers rather than to every open window. */
const MAP_ONLY_MESSAGE_TYPES = new Set([11, 12, 14, 24]);
const FLOATING_UI_MESSAGE_TYPE = 26;
const FLOATING_UI_SURFACE = "floatingui";

/** Used when the manifest names no map-object surfaces at all, so an older
 *  manifest still feeds the map rather than silently starving it. */
const DEFAULT_MAP_OBJECT_SURFACES = ["map"];

/** MessageType.PlayerInfo. One character is described to every surface by the
 *  same payload, so the last one is kept and handed to each surface as it
 *  connects — otherwise every window has to ask the server for itself. */
const PLAYER_INFO_MESSAGE_TYPE = 13;

/** A surface whose renderer hangs keeps its loopback socket open, and every
 *  publish would queue behind it in this process for as long as it stays hung.
 *  It is pinged on this interval and dropped if it missed the previous ping. */
const HEARTBEAT_INTERVAL_MS = 15_000;

/** Unsent bytes a surface may fall behind by before it is dropped. A surface
 *  this far behind is not reading; it reconnects and repaints from a fresh
 *  snapshot once it is. */
const MAX_BUFFERED_BYTES = 8 * 1024 * 1024;

function stringifyJson(value: unknown): string {
  return JSON.stringify(value, (_key, nested) =>
    typeof nested === "bigint" ? nested.toString() : nested,
  );
}

export class CefRealtimeRelay {
  private readonly token = randomBytes(32).toString("hex");
  private readonly clients = new Map<ServerResponse, string | undefined>();
  /**
   * Surfaces take the stream over a WebSocket rather than server-sent events.
   *
   * Every in-game surface is a browser in one shared Chromium request context,
   * and an SSE stream is an ordinary HTTP response held open — so the six
   * surfaces that connect first take the whole per-host connection pool and
   * every surface after them waits for a socket that is never released. The
   * effect windows and the tooltip surfaces are the ones that open last, which
   * is why they were left with a correct first paint and no updates at all.
   * WebSockets are counted against a per-host limit of 255 instead of six.
   *
   * `/events` still serves SSE, so a surface from an older build keeps working.
   */
  private readonly socketClients = new Map<WebSocket, string | undefined>();
  private sockets?: WebSocketServer;
  private readonly unansweredPings = new Set<WebSocket>();
  private heartbeat?: ReturnType<typeof setInterval>;
  private readonly logger?: Logger;
  private readonly onCommand: (
    command: CefRealtimeRelayCommand,
  ) => unknown | Promise<unknown>;
  private server?: Server;
  private commandServer?: Server;
  private url?: string;
  private commandUrl?: string;
  private lastNoClientLogAt = 0;
  private lastHighFrequencyLogAt = 0;
  private readonly surfaceKeysByWindowName = new Map<string, string>();
  private readonly latestOpenWindowMessages = new Map<string, unknown>();
  private latestPlayerInfoMessage?: unknown;
  private readonly mapObjectSurfaces = new Set<string>();

  constructor(
    onCommand: (command: CefRealtimeRelayCommand) => unknown | Promise<unknown>,
    logger?: Logger,
    windows?: CefWindowManifest,
  ) {
    this.onCommand = onCommand;
    this.logger = logger;
    for (const window of windows?.windows ?? []) {
      this.surfaceKeysByWindowName.set(window.key.toLowerCase(), window.key);
      for (const alias of window.aliases ?? []) {
        this.surfaceKeysByWindowName.set(
          alias.windowName.toLowerCase(),
          window.key,
        );
      }
      if (window.mapObjects) this.mapObjectSurfaces.add(window.key);
    }
    if (this.mapObjectSurfaces.size === 0) {
      for (const key of DEFAULT_MAP_OBJECT_SURFACES)
        this.mapObjectSurfaces.add(key);
    }
  }

  async start(): Promise<{ url: string; commandUrl: string; token: string }> {
    if (this.server && this.commandServer && this.url && this.commandUrl) {
      return {
        url: this.url,
        commandUrl: this.commandUrl,
        token: this.token,
      };
    }

    this.server = createServer((request, response) => {
      void this.handleRequest(request, response);
    });
    this.sockets = new WebSocketServer({ noServer: true });
    this.server.on("upgrade", (request, socket, head) => {
      const requestUrl = new URL(request.url ?? "/", this.url);
      if (!this.authorized(requestUrl) || requestUrl.pathname !== "/events") {
        socket.destroy();
        return;
      }

      this.sockets?.handleUpgrade(request, socket, head, (client) => {
        const surface = requestUrl.searchParams.get("surface") ?? undefined;
        this.socketClients.set(client, surface);
        client.on("pong", () => this.unansweredPings.delete(client));
        // ws throws an unhandled 'error' event without a listener; the close
        // that follows does the cleanup.
        client.on("error", (error) =>
          this.logger?.warn("[CEF relay] surface socket error", {
            surface,
            error,
          }),
        );
        const snapshot = this.playerInfoFrame();
        if (snapshot !== undefined) client.send(snapshot);
        const pending = this.pendingOpenWindowFrame(surface);
        if (pending !== undefined) client.send(pending);
        this.logger?.info("[CEF relay] surface connected", {
          clients: this.clientCount,
          surface,
          transport: "websocket",
        });
        client.on("close", () => {
          this.socketClients.delete(client);
          this.unansweredPings.delete(client);
          this.logger?.info("[CEF relay] surface disconnected", {
            clients: this.clientCount,
            surface,
          });
        });
      });
    });
    this.heartbeat = setInterval(
      () => this.checkHeartbeats(),
      HEARTBEAT_INTERVAL_MS,
    );
    this.heartbeat.unref?.();
    this.commandServer = createServer((request, response) => {
      void this.handleRequest(request, response);
    });
    this.url = await this.listen(this.server, "event");
    this.commandUrl = await this.listen(this.commandServer, "command");
    this.logger?.info("[CEF relay] started", {
      url: this.url,
      commandUrl: this.commandUrl,
    });
    return {
      url: this.url,
      commandUrl: this.commandUrl,
      token: this.token,
    };
  }

  /** Surfaces on either transport; what the logs have always counted. */
  private get clientCount(): number {
    return this.clients.size + this.socketClients.size;
  }

  private checkHeartbeats(): void {
    for (const [client, surface] of this.socketClients) {
      if (this.unansweredPings.has(client)) {
        this.logger?.warn("[CEF relay] dropping unresponsive surface", {
          surface,
        });
        client.terminate();
        continue;
      }
      this.unansweredPings.add(client);
      client.ping();
    }
  }

  publish(message: unknown): void {
    const body = JSON.stringify(message);
    const frame = `data: ${body}\n\n`;
    const rawType =
      message && typeof message === "object" && "Type" in message
        ? (message as { Type?: unknown }).Type
        : undefined;
    const type = rawType === undefined ? undefined : Number(rawType);
    const mapOnly = type !== undefined && MAP_ONLY_MESSAGE_TYPES.has(type);
    const floatingUiOnly = type === FLOATING_UI_MESSAGE_TYPE;
    const highFrequency =
      mapOnly || floatingUiOnly || rawType === "PlayerPosition";
    if (type === PLAYER_INFO_MESSAGE_TYPE)
      this.latestPlayerInfoMessage = message;
    if (type === 4) {
      const windowName = this.openWindowName(message);
      const surfaceKey = windowName
        ? this.surfaceKeysByWindowName.get(windowName.toLowerCase())
        : undefined;
      if (surfaceKey && this.openWindowExtraData(message) != null) {
        this.latestOpenWindowMessages.set(surfaceKey, message);
      }
    }
    let recipients = 0;
    const wants = (surface: string | undefined) => {
      if (mapOnly)
        return surface !== undefined && this.mapObjectSurfaces.has(surface);
      if (floatingUiOnly) return surface === FLOATING_UI_SURFACE;
      return true;
    };
    for (const [client, surface] of this.clients) {
      if (!wants(surface)) continue;
      if (client.writableLength > MAX_BUFFERED_BYTES) {
        this.logger?.warn("[CEF relay] dropping surface that stopped reading", {
          surface,
          transport: "sse",
        });
        client.destroy();
        continue;
      }
      client.write(frame);
      recipients += 1;
    }
    for (const [client, surface] of this.socketClients) {
      if (!wants(surface)) continue;
      if (client.bufferedAmount > MAX_BUFFERED_BYTES) {
        this.logger?.warn("[CEF relay] dropping surface that stopped reading", {
          surface,
          transport: "websocket",
        });
        client.terminate();
        continue;
      }
      client.send(body);
      recipients += 1;
    }
    if (this.clientCount === 0) {
      const now = Date.now();
      if (now - this.lastNoClientLogAt < 30_000) return;
      this.lastNoClientLogAt = now;
    }
    if (highFrequency) {
      const now = Date.now();
      if (now - this.lastHighFrequencyLogAt < 30_000) return;
      this.lastHighFrequencyLogAt = now;
    }
    this.logger?.info("[CEF relay] message published", {
      clients: this.clientCount,
      recipients,
      type: rawType,
      at: new Date().toISOString().slice(11, 23),
    });
  }

  async stop(): Promise<void> {
    clearInterval(this.heartbeat);
    this.heartbeat = undefined;
    this.unansweredPings.clear();
    for (const client of this.clients.keys()) client.end();
    this.clients.clear();
    for (const client of this.socketClients.keys()) client.close();
    this.socketClients.clear();
    this.sockets?.close();
    this.sockets = undefined;
    const server = this.server;
    const commandServer = this.commandServer;
    this.server = undefined;
    this.commandServer = undefined;
    this.url = undefined;
    this.commandUrl = undefined;
    await Promise.all(
      [server, commandServer]
        .filter((value): value is Server => Boolean(value))
        .map(
          (value) =>
            new Promise<void>((resolve, reject) =>
              value.close((error) => (error ? reject(error) : resolve())),
            ),
        ),
    );
  }

  private async listen(server: Server, purpose: string): Promise<string> {
    await new Promise<void>((resolve, reject) => {
      server.once("error", reject);
      server.listen(0, "127.0.0.1", () => resolve());
    });
    const address = server.address();
    if (!address || typeof address === "string") {
      throw new Error(`CEF realtime ${purpose} relay did not bind a TCP port.`);
    }
    return `http://127.0.0.1:${address.port}`;
  }

  private authorized(requestUrl: URL): boolean {
    const supplied = Buffer.from(requestUrl.searchParams.get("token") ?? "");
    const expected = Buffer.from(this.token);
    return (
      supplied.length === expected.length && timingSafeEqual(supplied, expected)
    );
  }

  private async handleRequest(
    request: IncomingMessage,
    response: ServerResponse,
  ): Promise<void> {
    const requestUrl = new URL(request.url ?? "/", this.url);
    if (!this.authorized(requestUrl)) {
      response.writeHead(401).end();
      return;
    }

    if (request.method === "GET" && requestUrl.pathname === "/events") {
      response.writeHead(200, {
        "content-type": "text/event-stream",
        "cache-control": "no-cache",
        connection: "keep-alive",
        "access-control-allow-origin": "*",
      });
      response.write(": connected\n\n");
      const surface = requestUrl.searchParams.get("surface") ?? undefined;
      this.clients.set(response, surface);
      const snapshot = this.playerInfoFrame();
      if (snapshot !== undefined) response.write(`data: ${snapshot}\n\n`);
      const pending = this.pendingOpenWindowFrame(surface);
      if (pending !== undefined) response.write(`data: ${pending}\n\n`);
      this.logger?.info("[CEF relay] surface connected", {
        clients: this.clientCount,
        surface,
        transport: "sse",
      });
      request.once("close", () => {
        this.clients.delete(response);
        this.logger?.info("[CEF relay] surface disconnected", {
          clients: this.clientCount,
          surface,
        });
      });
      return;
    }

    if (request.method === "POST" && requestUrl.pathname === "/commands") {
      const startedAt = Date.now();
      let commandName = "unknown";
      try {
        const chunks: Buffer[] = [];
        let size = 0;
        for await (const chunk of request) {
          const buffer = Buffer.from(chunk);
          size += buffer.length;
          if (size > 1_000_000) throw new Error("Command body is too large.");
          chunks.push(buffer);
        }
        const value = JSON.parse(Buffer.concat(chunks).toString("utf8")) as
          | CefRealtimeRelayCommand
          | undefined;
        if (!value || typeof value.command !== "string") {
          throw new Error("Invalid command payload.");
        }
        commandName = value.command;
        this.logger?.info("[CEF relay] command started", {
          command: commandName,
        });
        const result = await this.onCommand(value);
        this.logger?.info("[CEF relay] command completed", {
          command: commandName,
          durationMs: Date.now() - startedAt,
        });
        if (result === undefined) {
          response.writeHead(204, { "access-control-allow-origin": "*" }).end();
        } else {
          response
            .writeHead(200, {
              "access-control-allow-origin": "*",
              "content-type": "application/json",
            })
            .end(stringifyJson(result));
        }
      } catch (error) {
        this.logger?.warn("[CEF relay] command failed", {
          command: commandName,
          durationMs: Date.now() - startedAt,
          error,
        });
        // The surface is served from the UI server and the relay listens on a
        // port of its own, so this is a cross-origin request. Without the
        // header the browser blocks the response and the caller is told only
        // "Failed to fetch" — the actual reason never reaches the console.
        response
          .writeHead(400, {
            "access-control-allow-origin": "*",
            "content-type": "text/plain",
          })
          .end(error instanceof Error ? error.message : String(error));
      }
      return;
    }

    response.writeHead(404).end();
  }

  /** The OpenWindow payload a surface missed by not being open when it was
   *  published, serialised ready to send on whichever transport it arrives on. */
  private pendingOpenWindowFrame(surface: string | undefined) {
    const message = surface
      ? this.latestOpenWindowMessages.get(surface)
      : undefined;
    return message === undefined ? undefined : JSON.stringify(message);
  }

  /** The character the launcher last described, so a surface that opens later
   *  paints from what is already known instead of asking the server itself. */
  private playerInfoFrame() {
    return this.latestPlayerInfoMessage === undefined
      ? undefined
      : JSON.stringify(this.latestPlayerInfoMessage);
  }

  private openWindowName(message: unknown): string | undefined {
    if (!message || typeof message !== "object" || !("Data" in message)) {
      return undefined;
    }
    const data = (message as { Data?: unknown }).Data;
    if (!data || typeof data !== "object" || !("WindowName" in data)) {
      return undefined;
    }
    const windowName = (data as { WindowName?: unknown }).WindowName;
    return typeof windowName === "string" ? windowName : undefined;
  }

  private openWindowExtraData(message: unknown): unknown {
    if (!message || typeof message !== "object" || !("ExtraData" in message)) {
      return undefined;
    }
    return (message as { ExtraData?: unknown }).ExtraData;
  }
}
