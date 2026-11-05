import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { PlayerInfo } from "../api/player";
import {
  fetchSharedPlayerInfo,
  getCachedPlayerInfo,
  setSharedPlayerInfo,
} from "../../services/playerInfoSource";
import { subscribePlayerSettingChanges } from "../../settings/playerSettings";
import {
  relayCefRealtimeCommand,
  shouldProxyCefRealtime,
} from "../../services/cefRealtimeBridge";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { clearExplorationPolygonsCache } from "../map/exploration";
import { isCefInGame } from "../../http/http";
import { getRealmForClass } from "../templatebuilder/ClassData";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";

type PlayerInfoContextType = {
  playerInfo: PlayerInfo | undefined;
  setPlayerInfo: React.Dispatch<React.SetStateAction<PlayerInfo | undefined>>;
  authStatus: AuthStatus;
  refetch: () => void;
};

const PlayerInfoContext = createContext<PlayerInfoContextType | undefined>(
  undefined,
);

/**
 * How old a surface's own copy may be before showing it again is worth a
 * refresh.
 *
 * A hidden surface is still connected and still receives every PlayerInfo the
 * server pushes, so the usual re-show has nothing to learn — and most surfaces,
 * patch notes among them, never read the player at all. Refreshing on every
 * show turned one player into a request per window per open. The bound only
 * covers the case where nothing has been pushed for a long while.
 */
const SHOW_REFRESH_AFTER_MS = 60_000;

/**
 * How many times a surface waits a second for a player who is not there yet.
 *
 * The wait covers a window opened at character select, which is over as soon as
 * the player enters the world. It has to end, though: the CEF host outlives the
 * game, so its surfaces are still up and still believe they are visible after
 * the client has gone, and an unbounded wait had every one of them asking the
 * launcher for a player once a second for as long as the launcher ran — the
 * answer to each ask being another PlayerInfo that started the wait again.
 *
 * Giving up costs nothing: entering the world pushes PlayerInfo to every
 * surface unasked, and showing a window again starts the wait over.
 */
const MISSING_PLAYER_RETRIES = 3;

export const PlayerInfoProvider = ({
  children,
}: {
  children: React.ReactNode;
}) => {
  const [playerInfo, setPlayerInfo] = useState<PlayerInfo | undefined>(
    undefined,
  );
  const [authStatus, setAuthStatus] = useState(AuthStatus.NotChecked);
  const lastCharacterNameRef = useRef<string | undefined>(undefined);
  const retryTimeoutRef = useRef<ReturnType<typeof setTimeout> | undefined>(
    undefined,
  );
  const requestInFlightRef = useRef(false);
  const missingPlayerRetriesRef = useRef(0);
  const lastAppliedAtRef = useRef<number | undefined>(undefined);
  const launcherControlledCef =
    isCefInGame &&
    new URLSearchParams(window.location.search).get("btuiController") ===
      "launcher";
  const cefWindowVisibleRef = useRef(!launcherControlledCef);

  useEffect(() => {
    const handleVisibilityChanged = (event: Event) => {
      const visible = Boolean(
        (event as CustomEvent<{ visible?: boolean }>).detail?.visible,
      );
      cefWindowVisibleRef.current = visible;
      if (!visible && retryTimeoutRef.current) {
        clearTimeout(retryTimeoutRef.current);
        retryTimeoutRef.current = undefined;
      }
      // Being shown is a fresh reason to expect a player, so a wait that was
      // given up on last time starts over rather than staying given up.
      if (visible) missingPlayerRetriesRef.current = 0;
      if (visible && needsRefreshOnShow()) void refetch();
    };
    const handleTokenUpdated = () => {
      missingPlayerRetriesRef.current = 0;
      if (cefWindowVisibleRef.current) void refetch();
    };

    if (launcherControlledCef) {
      window.addEventListener(
        "btui-window-visibility-changed",
        handleVisibilityChanged,
      );
      window.addEventListener("btui-auth-token-updated", handleTokenUpdated);
    } else {
      void refetch();
    }

    return () => {
      window.removeEventListener(
        "btui-window-visibility-changed",
        handleVisibilityChanged,
      );
      window.removeEventListener("btui-auth-token-updated", handleTokenUpdated);
      if (retryTimeoutRef.current) clearTimeout(retryTimeoutRef.current);
    };
  }, []);

  // Player info belongs to one character, and the mount fetch only ever sees
  // the one that was logged in when the window opened. The server pushes a
  // fresh payload on every login, character switch included, so follow it here
  // rather than leaving each window to remember to — one that forgets serves
  // the previous character's class and level for the rest of its life.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type === MessageType.PlayerInfo && message.Data) {
      applyPlayerInfo(message.Data);
    }
  });

  // A setting the server owns can be changed from either settings window, and
  // the server does not push the change back. Following the announcement here
  // rather than in the settings panels means every surface hears it, whether or
  // not it has a settings window open.
  useEffect(
    () =>
      subscribePlayerSettingChanges((patch) => {
        setPlayerInfo((current) =>
          current ? { ...current, ...patch } : current,
        );

        // What an in-game surface opened later is answered from, so it has to
        // hear the change too or it hands back the value the player just
        // turned off. Empty away from the launcher, where nothing fetches.
        const cached = getCachedPlayerInfo();
        if (cached) setSharedPlayerInfo({ ...cached, ...patch });
      }),
    [],
  );

  useEffect(() => {
    const currentCharacterName = playerInfo?.isValid
      ? playerInfo.name?.trim().toLowerCase()
      : undefined;
    const previousCharacterName = lastCharacterNameRef.current;

    if (previousCharacterName == null) {
      lastCharacterNameRef.current = currentCharacterName;
      return;
    }

    if (currentCharacterName == null) {
      clearExplorationPolygonsCache();
      lastCharacterNameRef.current = undefined;
      return;
    }

    if (previousCharacterName !== currentCharacterName) {
      clearExplorationPolygonsCache();
    }

    lastCharacterNameRef.current = currentCharacterName;
  }, [playerInfo?.isValid, playerInfo?.name]);

  function needsRefreshOnShow() {
    const appliedAt = lastAppliedAtRef.current;
    return (
      appliedAt === undefined || Date.now() - appliedAt > SHOW_REFRESH_AFTER_MS
    );
  }

  function applyPlayerInfo(info: PlayerInfo | undefined) {
    lastAppliedAtRef.current = Date.now();
    const hasActivePlayer = Boolean(info?.isValid && info?.name);
    setPlayerInfo(launcherControlledCef && !hasActivePlayer ? undefined : info);
    setAuthStatus(info?.isValid ? AuthStatus.Valid : AuthStatus.InValid);

    if (retryTimeoutRef.current) {
      clearTimeout(retryTimeoutRef.current);
      retryTimeoutRef.current = undefined;
    }
    if (hasActivePlayer) missingPlayerRetriesRef.current = 0;

    const waitingForPlayer =
      launcherControlledCef && info?.error === "no player found";
    if (
      waitingForPlayer &&
      cefWindowVisibleRef.current &&
      missingPlayerRetriesRef.current < MISSING_PLAYER_RETRIES
    ) {
      missingPlayerRetriesRef.current += 1;
      retryTimeoutRef.current = setTimeout(() => {
        retryTimeoutRef.current = undefined;
        void refetch();
      }, 1000);
    }
  }

  /**
   * In-game surfaces do not call the server themselves.
   *
   * There is one character but a browser per window, so a fetch here is the
   * same answer requested once per open window and again on every re-show. The
   * launcher already holds the realtime connection, so it does the fetch and
   * the result arrives back here — and at every other surface — as an ordinary
   * PlayerInfo message.
   */
  async function refetch() {
    if (requestInFlightRef.current) return;
    requestInFlightRef.current = true;
    try {
      if (shouldProxyCefRealtime) {
        try {
          await relayCefRealtimeCommand("RefreshPlayerInfo");
          return;
        } catch (error) {
          console.warn(
            "[PlayerInfoProvider] relayed refresh failed; fetching directly",
            error,
          );
        }
      }
      // The launcher window is the one that logs in, so its own refreshes read
      // through: a token that just changed must not be answered from a
      // snapshot taken before it.
      applyPlayerInfo(await fetchSharedPlayerInfo({ maxAgeMs: 0 }));
    } catch (error) {
      console.warn("[PlayerInfoProvider] player info refresh failed", error);
    } finally {
      requestInFlightRef.current = false;
    }
  }

  // A stable refetch and memoised value keep every usePlayerInfo consumer from
  // re-rendering whenever this provider renders for unrelated reasons.
  const refetchRef = useRef(refetch);
  refetchRef.current = refetch;
  const stableRefetch = useCallback(() => refetchRef.current(), []);
  const value = useMemo(
    () => ({ playerInfo, setPlayerInfo, refetch: stableRefetch, authStatus }),
    [playerInfo, stableRefetch, authStatus],
  );

  return (
    <PlayerInfoContext.Provider value={value}>
      {children}
    </PlayerInfoContext.Provider>
  );
};

export const usePlayerInfo = () => {
  const context = useContext(PlayerInfoContext);
  if (!context) {
    throw new Error("usePlayerInfo must be used within a PlayerInfoProvider");
  }
  return context;
};

/** The realm to scope realm-tagged data to, falling back to the realm of the
 *  player's class. Returns 0 while the player info is still unknown. */
export const usePlayerRealm = () => {
  const { playerInfo } = usePlayerInfo();
  return playerInfo?.realm || getRealmForClass(playerInfo?.classId ?? 0);
};
