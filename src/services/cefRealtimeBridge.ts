import { isCefInGame } from "../http/http";

export type CefRealtimeCommandName =
  | "SubmitDialogResponse"
  | "SendChatMessage"
  | "SendCommandCenterCommand"
  | "SendMapPing"
  | "SetWindowOpen"
  | "NotifyMiniMenuToggleHidden";

type ServerMessageListener = (message: unknown) => void;

const relayUrl = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiRelayUrl")
  : null;
const relayToken = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiRelayToken")
  : null;
const surfaceKey = isCefInGame
  ? new URLSearchParams(window.location.search).get("btuiSurfaceKey")
  : null;
const serverMessageListeners = new Set<ServerMessageListener>();

export const shouldProxyCefRealtime = isCefInGame;

export const getBTRealtimeEventName = (type: number | string): string =>
  `bt-realtime-message:${String(type)}`;

let eventSource: EventSource | null = null;

function ensureEventSource(): void {
  if (!isCefInGame || eventSource || !relayUrl || !relayToken) return;

  const eventsUrl = new URL("events", `${relayUrl}/`);
  eventsUrl.searchParams.set("token", relayToken);
  if (surfaceKey) eventsUrl.searchParams.set("surface", surfaceKey);
  eventSource = new EventSource(eventsUrl);
  eventSource.addEventListener("message", (event) => {
    try {
      const message: unknown = JSON.parse((event as MessageEvent<string>).data);
      for (const listener of serverMessageListeners) listener(message);
    } catch (error) {
      console.error("[CEF Realtime] Invalid relay message", error);
    }
  });
  eventSource.addEventListener("error", () => {
    console.warn("[CEF Realtime] Relay stream disconnected; retrying");
  });
}

export function subscribeCefServerMessages(
  listener: ServerMessageListener,
): () => void {
  serverMessageListeners.add(listener);
  ensureEventSource();
  return () => serverMessageListeners.delete(listener);
}

export async function relayCefRealtimeCommand(
  command: CefRealtimeCommandName,
  payload?: unknown,
): Promise<void> {
  if (!isCefInGame || !relayUrl || !relayToken) {
    throw new Error("CEF realtime relay is unavailable in this browser.");
  }

  const commandUrl = new URL("commands", `${relayUrl}/`);
  commandUrl.searchParams.set("token", relayToken);
  const response = await fetch(commandUrl, {
    method: "POST",
    // text/plain keeps this loopback request CORS-simple (no preflight).
    headers: { "content-type": "text/plain" },
    body: JSON.stringify({ command, payload }),
  });
  if (!response.ok) {
    throw new Error(
      `CEF realtime command '${command}' failed with HTTP ${response.status}.`,
    );
  }
}
