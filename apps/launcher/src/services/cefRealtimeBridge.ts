import { isCefInGame } from "../http/http";

export type CefRealtimeCommandName =
  | "SubmitDialogResponse"
  | "SendChatMessage"
  | "SendCommandCenterCommand"
  | "SendMapPing"
  | "SetWindowOpen"
  | "NotifyMiniMenuToggleHidden"
  | "RefreshPlayerInfo"
  | "RefreshInventory";

const CEF_NATIVE_COMMAND = "InvokeNative";

export async function cefRelayFailure(
  response: Response,
  command: string,
): Promise<Error> {
  const detail = (await response.text()).trim();
  return new Error(
    detail ||
      `CEF realtime command '${command}' failed with HTTP ${response.status}.`,
  );
}

type ServerMessageListener = (message: unknown) => void;
type BTStoreMessageListener = (message: unknown) => void;

const relayUrl = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiRelayUrl")
  : null;
const relayCommandUrl = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiRelayCommandUrl")
  : null;
const relayToken = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiRelayToken")
  : null;
const surfaceKey = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiSurfaceKey")
  : null;
const serverMessageListeners = new Set<ServerMessageListener>();
const btStoreMessageListeners = new Set<BTStoreMessageListener>();

const isBTStoreMessage = (message: unknown): boolean =>
  Boolean(
    message &&
      typeof message === "object" &&
      (message as { kind?: unknown }).kind === "bt-store-update",
  );

export const shouldProxyCefRealtime = isCefInGame;

export const getBTRealtimeEventName = (type: number | string): string =>
  `bt-realtime-message:${String(type)}`;

/** How long a dropped stream waits before dialling back, and how far that wait
 *  is allowed to grow while the launcher is not answering. */
const RECONNECT_DELAY_MS = 1000;
const MAX_RECONNECT_DELAY_MS = 10000;

let socket: WebSocket | null = null;
let reconnectDelay = RECONNECT_DELAY_MS;
let reconnectTimer = 0;

/**
 * A WebSocket rather than an `EventSource`.
 *
 * Every in-game surface is its own browser but they share one Chromium request
 * context, and an SSE stream is an HTTP response held open — so the six
 * surfaces that connect first hold the entire per-host connection pool and the
 * rest never get a socket at all. The effect and tooltip windows open last,
 * which is exactly why they painted their first fetch correctly and then never
 * saw another server message. A WebSocket is counted against a per-host limit
 * of 255 instead.
 */
function connectRelayStream(): void {
  if (!isCefInGame || socket || !relayUrl || !relayToken) return;

  const streamUrl = new URL("events", `${relayUrl}/`);
  streamUrl.protocol = streamUrl.protocol === "https:" ? "wss:" : "ws:";
  streamUrl.searchParams.set("token", relayToken);
  if (surfaceKey) streamUrl.searchParams.set("surface", surfaceKey);

  const stream = new WebSocket(streamUrl);
  socket = stream;

  stream.addEventListener("open", () => {
    reconnectDelay = RECONNECT_DELAY_MS;
    console.info("[CEF Realtime] Relay stream connected", {
      surface: surfaceKey,
    });
  });
  stream.addEventListener("message", (event: MessageEvent<string>) => {
    try {
      const message: unknown = JSON.parse(event.data);
      if (isBTStoreMessage(message)) {
        for (const listener of btStoreMessageListeners) listener(message);
        return;
      }
      for (const listener of serverMessageListeners) listener(message);
    } catch (error) {
      console.error("[CEF Realtime] Invalid relay message", error);
    }
  });
  // Unlike an EventSource, a WebSocket does not redial itself, and a surface
  // that stops listening is one that silently stops updating — the failure this
  // transport exists to fix — so the retry is unconditional.
  const scheduleReconnect = () => {
    if (socket !== stream) return;
    socket = null;
    window.clearTimeout(reconnectTimer);
    reconnectTimer = window.setTimeout(() => {
      reconnectDelay = Math.min(reconnectDelay * 2, MAX_RECONNECT_DELAY_MS);
      connectRelayStream();
    }, reconnectDelay);
  };
  stream.addEventListener("close", () => {
    console.warn("[CEF Realtime] Relay stream disconnected; retrying");
    scheduleReconnect();
  });
  stream.addEventListener("error", () => scheduleReconnect());
}

export function subscribeCefServerMessages(
  listener: ServerMessageListener,
): () => void {
  serverMessageListeners.add(listener);
  connectRelayStream();
  return () => serverMessageListeners.delete(listener);
}

export function subscribeCefBTStoreMessages(
  listener: BTStoreMessageListener,
): () => void {
  btStoreMessageListeners.add(listener);
  connectRelayStream();
  return () => btStoreMessageListeners.delete(listener);
}

async function postCefRelayCommand<T>(
  command: string,
  payload?: unknown,
): Promise<T | undefined> {
  if (!isCefInGame || !relayUrl || !relayToken) {
    throw new Error("CEF realtime relay is unavailable in this browser.");
  }

  const commandUrl = new URL("commands", `${relayCommandUrl ?? relayUrl}/`);
  commandUrl.searchParams.set("token", relayToken);
  console.info(`[CEF Realtime] command '${command}' started`);
  const startedAt = performance.now();
  try {
    const response = await fetch(commandUrl, {
      method: "POST",
      // text/plain keeps this loopback request CORS-simple (no preflight).
      headers: { "content-type": "text/plain" },
      body: JSON.stringify({ command, payload }),
      signal: AbortSignal.timeout(10_000),
    });
    if (!response.ok) {
      throw await cefRelayFailure(response, command);
    }
    const result =
      response.status === 204 ? undefined : ((await response.json()) as T);
    console.info(
      `[CEF Realtime] command '${command}' completed in ${Math.round(performance.now() - startedAt)}ms`,
    );
    return result;
  } catch (error) {
    console.error(
      `[CEF Realtime] command '${command}' failed after ${Math.round(performance.now() - startedAt)}ms`,
      error,
    );
    throw error;
  }
}

export async function relayCefRealtimeCommand(
  command: CefRealtimeCommandName,
  payload?: unknown,
): Promise<void> {
  await postCefRelayCommand(command, payload);
}

export async function relayCefNativeCommand<T>(
  command: string,
  args?: Record<string, unknown>,
): Promise<T> {
  const acknowledgement = await postCefRelayCommand<{
    nativeCommand: string;
    value: T | null;
  }>(CEF_NATIVE_COMMAND, {
    command,
    args,
  });
  if (!acknowledgement || acknowledgement.nativeCommand !== command) {
    throw new Error(
      "The running launcher does not support CEF config commands. Restart the launcher and try again.",
    );
  }
  return acknowledgement.value as T;
}
