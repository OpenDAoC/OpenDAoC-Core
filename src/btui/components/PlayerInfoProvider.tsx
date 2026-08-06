import { createContext, useContext, useState, useEffect, useRef } from "react";
import { getPlayerInfo } from "../api/player";
import { PlayerInfo } from "../api/player";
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
      if (visible) void refetch();
    };
    const handleTokenUpdated = () => {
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
      setPlayerInfo(message.Data);
    }
  });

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

  async function refetch() {
    if (requestInFlightRef.current) return;
    requestInFlightRef.current = true;
    console.log("[PlayerInfoProvider] fetchPlayerInfo");
    try {
      const info = await getPlayerInfo();
      console.log("[PlayerInfoProvider] fetchPlayerInfo info", info);
      const waitingForPlayer =
        launcherControlledCef && info?.error === "no player found";
      const hasActivePlayer = Boolean(info?.isValid && info?.name);
      setPlayerInfo(
        launcherControlledCef && !hasActivePlayer ? undefined : info,
      );
      setAuthStatus(info?.isValid ? AuthStatus.Valid : AuthStatus.InValid);

      if (waitingForPlayer && cefWindowVisibleRef.current) {
        if (retryTimeoutRef.current) clearTimeout(retryTimeoutRef.current);
        retryTimeoutRef.current = setTimeout(() => {
          retryTimeoutRef.current = undefined;
          void refetch();
        }, 1000);
      }
    } finally {
      requestInFlightRef.current = false;
    }
  }

  return (
    <PlayerInfoContext.Provider
      value={{ playerInfo, setPlayerInfo, refetch, authStatus }}
    >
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
