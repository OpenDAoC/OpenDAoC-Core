import { randomBytes, timingSafeEqual } from "node:crypto";
import {
  createServer,
  type IncomingMessage,
  type Server,
  type ServerResponse,
} from "node:http";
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

/** Used when the manifest names no map-object surfaces at all, so an older
 *  manifest still feeds the map rather than silently starving it. */
const DEFAULT_MAP_OBJECT_SURFACES = ["map"];

export class CefRealtimeRelay {
  private readonly token = randomBytes(32).toString("hex");
  private readonly clients = new Map<ServerResponse, string | undefined>();
  private readonly logger?: Logger;
  private readonly onCommand: (
    command: CefRealtimeRelayCommand,
  ) => void | Promise<void>;
  private server?: Server;
  private url?: string;
  private lastNoClientLogAt = 0;
  private lastHighFrequencyLogAt = 0;
  private readonly surfaceKeysByWindowName = new Map<string, string>();
  private readonly latestOpenWindowMessages = new Map<string, unknown>();
  private readonly mapObjectSurfaces = new Set<string>();

  constructor(
    onCommand: (command: CefRealtimeRelayCommand) => void | Promise<void>,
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

  async start(): Promise<{ url: string; token: string }> {
    if (this.server && this.url) return { url: this.url, token: this.token };

    this.server = createServer((request, response) => {
      void this.handleRequest(request, response);
    });
    await new Promise<void>((resolve, reject) => {
      this.server?.once("error", reject);
      this.server?.listen(0, "127.0.0.1", () => resolve());
    });
    const address = this.server.address();
    if (!address || typeof address === "string") {
      throw new Error("CEF realtime relay did not bind a TCP port.");
    }
    this.url = `http://127.0.0.1:${address.port}`;
    this.logger?.info("[CEF relay] started", { url: this.url });
    return { url: this.url, token: this.token };
  }

  publish(message: unknown): void {
    const frame = `data: ${JSON.stringify(message)}\n\n`;
    const type =
      message && typeof message === "object" && "Type" in message
        ? Number((message as { Type?: unknown }).Type)
        : undefined;
    const mapOnly = type !== undefined && MAP_ONLY_MESSAGE_TYPES.has(type);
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
    for (const [client, surface] of this.clients) {
      if (mapOnly && (!surface || !this.mapObjectSurfaces.has(surface)))
        continue;
      client.write(frame);
      recipients += 1;
    }
    if (this.clients.size === 0) {
      const now = Date.now();
      if (now - this.lastNoClientLogAt < 30_000) return;
      this.lastNoClientLogAt = now;
    }
    if (mapOnly) {
      const now = Date.now();
      if (now - this.lastHighFrequencyLogAt < 30_000) return;
      this.lastHighFrequencyLogAt = now;
    }
    this.logger?.info("[CEF relay] message published", {
      clients: this.clients.size,
      recipients,
      type,
    });
  }

  async stop(): Promise<void> {
    for (const client of this.clients.keys()) client.end();
    this.clients.clear();
    const server = this.server;
    this.server = undefined;
    this.url = undefined;
    if (!server) return;
    await new Promise<void>((resolve, reject) =>
      server.close((error) => (error ? reject(error) : resolve())),
    );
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
      const pendingOpenWindow = surface
        ? this.latestOpenWindowMessages.get(surface)
        : undefined;
      if (pendingOpenWindow !== undefined) {
        response.write(`data: ${JSON.stringify(pendingOpenWindow)}\n\n`);
      }
      this.logger?.info("[CEF relay] surface connected", {
        clients: this.clients.size,
        surface,
      });
      request.once("close", () => {
        this.clients.delete(response);
        this.logger?.info("[CEF relay] surface disconnected", {
          clients: this.clients.size,
        });
      });
      return;
    }

    if (request.method === "POST" && requestUrl.pathname === "/commands") {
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
        await this.onCommand(value);
        this.logger?.info("[CEF relay] command received", {
          command: value.command,
        });
        response.writeHead(204, { "access-control-allow-origin": "*" }).end();
      } catch (error) {
        response
          .writeHead(400, { "content-type": "text/plain" })
          .end(error instanceof Error ? error.message : String(error));
      }
      return;
    }

    response.writeHead(404).end();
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
