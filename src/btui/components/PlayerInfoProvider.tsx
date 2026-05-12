import { createContext, useContext, useState, useEffect, useRef } from "react";
import { getPlayerInfo } from "../api/player";
import { PlayerInfo } from "../api/player";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { clearExplorationPolygonsCache } from "../map/exploration";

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
