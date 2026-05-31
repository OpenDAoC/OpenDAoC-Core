import "./../shared.css";
import "./../components/tooltip.css";
import "react-toastify/dist/ReactToastify.css";
import LFGWindow from ".";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { PlayerInfo } from "../api/player";

const playerInfo: PlayerInfo = {
  isValid: true,
  name: "Aldric",
  level: 50,
  realm: 1,
  classId: 2,
  className: "Paladin",
  zoneName: "Camelot Hills",
  zoneId: 1,
  thidParticipationEffort: 0,
  thidParticipationNextTick: 0,
  inRvr: false,
  currentGameLoopTime: 0,
  allCharactersInfo: [
    {
      id: "shot-aldric",
      name: "Aldric",
      level: 50,
      realm: 1,
      classId: 2,
    },
    {
      id: "shot-mirelle",
      name: "Mirelle",
      level: 48,
      realm: 1,
      classId: 6,
    },
  ],
};

export default function LFGScreenshotHarness() {
  return (
    <div className="text-white">
      <div className="ysabeau w-[850px] h-[580px]">
        <div className="text-sm relative bg_craft_enhance w-[850px] h-[580px] select-none overflow-hidden text-white flex flex-col">
          <LFGWindow playerInfo={playerInfo} authStatus={AuthStatus.Valid} />
        </div>
      </div>
    </div>
  );
}
