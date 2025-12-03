import { createContext, useContext, useState, useEffect } from "react";
import { getPlayerInfo } from "../api/player";
import { PlayerInfo } from "../api/player";
import { AuthStatus } from "../../hooks/usePlayerInfo";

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
  useEffect(() => {
    refetch();
  }, []);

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
