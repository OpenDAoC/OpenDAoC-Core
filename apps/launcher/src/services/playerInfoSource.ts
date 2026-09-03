import { getPlayerInfo, PlayerInfo } from "../btui/api/player";
import { isTauri } from "../http/http";
import { emit as runtimeEmit } from "../runtime";
import { MessageType } from "../websockets/MessageType";

/**
 * One player-info fetch for the whole launcher.
 *
 * Every in-game surface is its own browser with its own React tree, so a
 * provider that fetches on mount turns one character into a server call per
 * open window, repeated every time one of them is shown again. The launcher
 * holds the single realtime connection, so it is the one place that can fetch
 * once and hand the answer to everybody: surfaces ask it to refresh, and the
 * result goes out over the relay as an ordinary PlayerInfo message, which is
 * the same shape the server pushes on its own.
 */
const SHARED_MAX_AGE_MS = 3000;

/**
 * How stale the snapshot may be before a surface's request reaches the server.
 *
 * A surface asks when it is created, which is the first time the player opens
 * that window — seconds or hours after the launcher last read the character,
 * with no relation to whether anything changed. The snapshot follows every
 * PlayerInfo the server pushes, so it is current far longer than a request-
 * coalescing window; treating it as usable is what makes opening a window for
 * the first time cost nothing.
 */
const SURFACE_REQUEST_MAX_AGE_MS = 60_000;

let cached: { info: PlayerInfo; at: number } | undefined;
let inFlight: Promise<PlayerInfo> | undefined;

export const getCachedPlayerInfo = (): PlayerInfo | undefined => cached?.info;

/** Test seam; the module-level cache otherwise outlives individual tests. */
export const resetSharedPlayerInfo = (): void => {
  cached = undefined;
  inFlight = undefined;
};

const publishToCefSurfaces = (info: PlayerInfo): void => {
  if (!isTauri) return;
  void runtimeEmit("cef-realtime-server-message", {
    Type: MessageType.PlayerInfo,
    Data: info,
  });
};

/**
 * Take a payload the server pushed as the current snapshot.
 *
 * The push says the same thing a fetch would have, and it costs nothing, so
 * following it is what keeps a surface that is shown again later from having
 * to ask.
 */
export const setSharedPlayerInfo = (info: PlayerInfo | undefined): void => {
  if (!info) return;
  cached = { info, at: Date.now() };
};

/** What an in-game surface's refresh request resolves to: the snapshot when it
 *  is still good, and only otherwise a read. */
export const refreshPlayerInfoForSurfaces = async (): Promise<PlayerInfo> =>
  fetchSharedPlayerInfo({ maxAgeMs: SURFACE_REQUEST_MAX_AGE_MS });

export const fetchSharedPlayerInfo = async (options?: {
  maxAgeMs?: number;
}): Promise<PlayerInfo> => {
  const maxAgeMs = options?.maxAgeMs ?? SHARED_MAX_AGE_MS;

  // Strictly less than, so a caller that passes 0 always reads through even
  // within the millisecond the snapshot was taken.
  if (cached && Date.now() - cached.at < maxAgeMs) {
    // Still fresh, but a surface only asked because it has nothing — send the
    // snapshot back out rather than making it wait for the next server push.
    publishToCefSurfaces(cached.info);
    return cached.info;
  }

  if (inFlight) return inFlight;

  inFlight = getPlayerInfo()
    .then((info) => {
      cached = { info, at: Date.now() };
      publishToCefSurfaces(info);
      return info;
    })
    .finally(() => {
      inFlight = undefined;
    });

  return inFlight;
};
