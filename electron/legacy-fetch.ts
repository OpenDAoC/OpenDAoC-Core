import type { IncomingMessage } from "electron";

class LegacyHeaders {
  private readonly values = new Map<string, string>();

  constructor(headers: Record<string, string | string[] | undefined>) {
    for (const [name, value] of Object.entries(headers)) {
      if (value === undefined) continue;
      this.values.set(
        name.toLowerCase(),
        Array.isArray(value) ? value.join(", ") : value,
      );
    }
  }

  get(name: string): string | null {
    return this.values.get(name.toLowerCase()) ?? null;
  }

  entries(): IterableIterator<[string, string]> {
    return this.values.entries();
  }
}

function requestHeaders(
  headers: RequestInit["headers"] | undefined,
): Array<[string, string]> {
  if (!headers) return [];
  if (Array.isArray(headers))
    return headers.filter(
      (entry): entry is [string, string] =>
        Array.isArray(entry) &&
        entry.length === 2 &&
        typeof entry[0] === "string" &&
        typeof entry[1] === "string",
    );
  if (typeof headers === "object" && "entries" in headers)
    return [
      ...(headers as { entries(): Iterable<[string, string]> }).entries(),
    ];
  return Object.entries(headers as Record<string, string>).map(
    ([name, value]) => [name, value],
  );
}

function responseHeaders(response: IncomingMessage): LegacyHeaders {
  return new LegacyHeaders(response.headers);
}

function bodyBuffer(response: IncomingMessage): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    response.on("data", (chunk: Buffer | string) =>
      chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk)),
    );
    response.once("end", () => resolve(Buffer.concat(chunks)));
    response.once("error", reject);
  });
}

class LegacyResponse {
  readonly status: number;
  readonly ok: boolean;
  readonly headers: LegacyHeaders;
  readonly statusText: string;
  readonly url: string;
  readonly body: IncomingMessage;

  constructor(status: number, response: IncomingMessage, url: string) {
    this.status = status;
    this.ok = status >= 200 && status < 300;
    this.headers = responseHeaders(response);
    this.statusText = response.statusMessage ?? "";
    this.url = url;
    this.body = response;
  }

  async arrayBuffer(): Promise<ArrayBuffer> {
    const buffer = await bodyBuffer(this.body);
    return buffer.buffer.slice(
      buffer.byteOffset,
      buffer.byteOffset + buffer.byteLength,
    ) as ArrayBuffer;
  }

  async text(): Promise<string> {
    return (await bodyBuffer(this.body)).toString("utf8");
  }

  async json(): Promise<unknown> {
    return JSON.parse(await this.text());
  }
}

function redirectStatus(status: number): boolean {
  return (
    status === 301 ||
    status === 302 ||
    status === 303 ||
    status === 307 ||
    status === 308
  );
}

async function fetchLegacy(
  input: string | URL,
  init: RequestInit = {},
  redirectCount = 0,
): Promise<LegacyResponse> {
  const url = new URL(typeof input === "string" ? input : input.toString());
  if (url.protocol !== "http:" && url.protocol !== "https:")
    return Promise.reject(new Error("Only HTTP(S) requests are supported"));
  if (redirectCount > 10)
    return Promise.reject(new Error("Too many HTTP redirects"));

  // Keep Electron out of the module's top-level evaluation so the shell
  // neutral Node test runner can import AntiMacroSupervisor without trying to
  // load the Electron executable as a CommonJS module.
  const { net } = await import("electron");
  return new Promise((resolve, reject) => {
    let settled = false;
    const request = net.request({
      url: url.toString(),
      method: init.method ?? "GET",
    });
    const finishError = (error: unknown) => {
      if (settled) return;
      settled = true;
      reject(error);
    };
    const signal = init.signal;
    const abort = () => {
      request.abort();
      finishError(signal?.reason ?? new Error("The request was aborted"));
    };
    if (signal?.aborted) {
      abort();
      return;
    }
    signal?.addEventListener("abort", abort, { once: true });
    request.on("error", finishError);
    request.on("response", (response: IncomingMessage) => {
      const status = response.statusCode ?? 0;
      const location = response.headers.location;
      const locationValue = Array.isArray(location) ? location[0] : location;
      if (
        redirectStatus(status) &&
        typeof locationValue === "string" &&
        init.redirect !== "manual"
      ) {
        response.on("data", () => undefined);
        const nextUrl = new URL(locationValue, url);
        const nextMethod = status === 303 ? "GET" : init.method;
        void fetchLegacy(
          nextUrl,
          { ...init, method: nextMethod },
          redirectCount + 1,
        ).then(resolve, reject);
        return;
      }
      if (settled) {
        response.on("data", () => undefined);
        return;
      }
      settled = true;
      signal?.removeEventListener("abort", abort);
      resolve(new LegacyResponse(status, response, url.toString()));
    });
    for (const [name, value] of requestHeaders(init.headers))
      request.setHeader(name, value);
    if (typeof init.body === "string") request.write(init.body);
    request.end();
  });
}

// Electron 22 predates both global fetch in its embedded Node runtime and
// Electron's net.fetch(). Keep the DOM-shaped response surface used by the
// shell-neutral services while using Electron's proxy-aware net.request().
export const legacyFetch: typeof globalThis.fetch = ((
  input: string | URL,
  init?: RequestInit,
) => fetchLegacy(input, init)) as unknown as typeof globalThis.fetch;
