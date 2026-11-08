import { createServer, type Server, type ServerResponse } from "node:http";
import { readFile, stat } from "node:fs/promises";
import path from "node:path";
import type { Logger } from "./types.ts";
import type { FigureAssetRouter } from "./figure-assets/router.ts";

const CONTENT_TYPES: Record<string, string> = {
  ".css": "text/css; charset=utf-8",
  ".html": "text/html; charset=utf-8",
  ".ico": "image/x-icon",
  ".jpg": "image/jpeg",
  ".js": "text/javascript; charset=utf-8",
  ".json": "application/json; charset=utf-8",
  ".png": "image/png",
  ".svg": "image/svg+xml",
  ".webp": "image/webp",
  ".woff2": "font/woff2",
};

function send(response: ServerResponse, status: number, body = ""): void {
  response.writeHead(status, { "content-type": "text/plain; charset=utf-8" });
  response.end(body);
}

export class CefUiServer {
  private readonly root: string;
  private readonly logger?: Logger;
  private readonly figures?: FigureAssetRouter;
  private server?: Server;
  private origin?: string;

  constructor(root: string, logger?: Logger, figures?: FigureAssetRouter) {
    this.root = root;
    this.logger = logger;
    this.figures = figures;
  }

  async start(): Promise<string> {
    if (this.server && this.origin) return this.origin;
    this.server = createServer((request, response) => {
      void this.handle(request.method ?? "GET", request.url ?? "/", response);
    });
    await new Promise<void>((resolve, reject) => {
      this.server!.once("error", reject);
      this.server!.listen(0, "127.0.0.1", resolve);
    });
    const address = this.server.address();
    if (!address || typeof address === "string")
      throw new Error("CEF UI server did not bind a TCP port.");
    this.origin = `http://127.0.0.1:${address.port}`;
    this.logger?.info("[CEF UI] serving packaged renderer", {
      origin: this.origin,
      root: this.root,
    });
    return this.origin;
  }

  async stop(): Promise<void> {
    const server = this.server;
    this.server = undefined;
    this.origin = undefined;
    if (!server) return;
    await new Promise<void>((resolve, reject) =>
      server.close((error) => (error ? reject(error) : resolve())),
    );
  }

  private async handle(
    method: string,
    requestUrl: string,
    response: ServerResponse,
  ): Promise<void> {
    if (method !== "GET" && method !== "HEAD") {
      send(response, 405, "Method not allowed");
      return;
    }
    try {
      const url = new URL(requestUrl, "http://127.0.0.1");
      // The paper doll's figure reads the game's tables and models through here (figure-assets/router.ts).
      if (this.figures && (await this.figures.handle(url.pathname, url.search, response))) return;
      const pathname = decodeURIComponent(url.pathname);
      const relative = pathname.replace(/^\/+/, "");
      const requested = path.resolve(this.root, relative || "index.html");
      if (
        requested !== this.root &&
        !requested.startsWith(`${this.root}${path.sep}`)
      ) {
        send(response, 403, "Forbidden");
        return;
      }
      const file =
        path.extname(requested) || (await this.isFile(requested))
          ? requested
          : path.join(this.root, "index.html");
      const body = await readFile(file);
      response.writeHead(200, {
        "content-type":
          CONTENT_TYPES[path.extname(file).toLowerCase()] ??
          "application/octet-stream",
        "content-length": String(body.byteLength),
        "cache-control": file.endsWith("index.html")
          ? "no-cache"
          : "public, max-age=31536000, immutable",
        // ws://127.0.0.1:* is the realtime relay: the surfaces take the server
        // stream over a loopback WebSocket, which `wss:` alone does not cover.
        "content-security-policy":
          "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https:; font-src 'self' data:; connect-src 'self' http://127.0.0.1:* ws://127.0.0.1:* https: wss:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'",
      });
      response.end(method === "HEAD" ? undefined : body);
    } catch (error) {
      const code = (error as NodeJS.ErrnoException).code;
      if (code !== "ENOENT")
        this.logger?.warn("[CEF UI] request failed", { requestUrl, error });
      send(response, code === "ENOENT" ? 404 : 500, "Not found");
    }
  }

  private isFile(file: string): Promise<boolean> {
    return stat(file).then(
      (value) => value.isFile(),
      () => false,
    );
  }
}
