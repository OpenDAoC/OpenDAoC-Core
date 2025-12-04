import { createContext, useContext, useState, useEffect } from "react";
import { getPlayerInfo } from "../api/player";
import { PlayerInfo } from "../api/player";

type PlayerInfoContextType = {
  playerInfo: PlayerInfo | null;
  setPlayerInfo: React.Dispatch<React.SetStateAction<PlayerInfo | null>>;
};

const PlayerInfoContext = createContext<PlayerInfoContextType | undefined>(
  undefined,
);

export const PlayerInfoProvider = ({
  children,
}: {
  children: React.ReactNode;
}) => {
  const [playerInfo, setPlayerInfo] = useState<PlayerInfo | null>(null);

  useEffect(() => {
    async function fetchPlayerInfo() {
      console.log("[PlayerInfoProvider]");
      const info = await getPlayerInfo();
      setPlayerInfo(info);
    }
    fetchPlayerInfo();
  }, []);

  return (
    <PlayerInfoContext.Provider value={{ playerInfo, setPlayerInfo }}>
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
