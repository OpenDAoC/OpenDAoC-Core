import { isCefInGame } from "../http/http";

export type CefRealtimeCommandName =
  | "SubmitDialogResponse"
  | "SendChatMessage"
  | "SendCommandCenterCommand"
  | "SendMapPing"
  | "SetWindowOpen"
  | "NotifyMiniMenuToggleHidden";

const CEF_NATIVE_COMMAND = "InvokeNative";

type ServerMessageListener = (message: unknown) => void;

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
      throw new Error(
        `CEF realtime command '${command}' failed with HTTP ${response.status}.`,
      );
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
