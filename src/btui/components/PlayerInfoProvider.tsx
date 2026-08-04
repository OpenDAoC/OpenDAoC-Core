import { createContext, useContext, useState, useEffect, useRef } from "react";
import { getPlayerInfo } from "../api/player";
import { PlayerInfo } from "../api/player";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { clearExplorationPolygonsCache } from "../map/exploration";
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
  useEffect(() => {
    refetch();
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

  const refetch = async () => {
    console.log("[PlayerInfoProvider] fetchPlayerInfo");
    const info = await getPlayerInfo();
    console.log("[PlayerInfoProvider] fetchPlayerInfo info", info);
    setPlayerInfo(info);
    setAuthStatus(info.isValid ? AuthStatus.Valid : AuthStatus.InValid);
  };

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
