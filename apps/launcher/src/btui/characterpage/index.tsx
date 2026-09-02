import "./../shared.css";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import CharacterPageHeader from "./CharacterPageHeader";
import CharacterStatsPanel from "./CharacterStatsPanel";
import CharacterSpecialisationsPanel from "./CharacterSpecialisationsPanel";

const SIZE = {
  Width: 760,
  Height: 500,
};

function CharacterPage() {
  const { playerInfo, setPlayerInfo, authStatus } = usePlayerInfo();

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type === MessageType.ClientState && !isCompanionWindow) {
      getCurrentWebviewWindow().destroy();
    } else if (message.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  };

  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.CharacterPage}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: SIZE.Width, height: SIZE.Height }}
    >
      <div className="h-full w-full bg-[radial-gradient(circle_at_top,_rgba(88,64,22,0.26),_transparent_45%),linear-gradient(180deg,_rgba(22,17,9,0.96),_rgba(8,6,3,0.98))] px-4 py-4 text-[#eadfbf]">
        {!playerInfo && (
          <div className="flex h-full items-center justify-center rounded-md border border-[#5b4a27] bg-[rgba(12,10,6,0.88)] text-[14px] text-[#b8a77e]">
            Loading character page...
          </div>
        )}

        {playerInfo && (
          <div className="flex h-full flex-col gap-4">
            <CharacterPageHeader playerInfo={playerInfo} />
            <div className="grid min-h-0 flex-1 grid-cols-[1.2fr_0.8fr] gap-4">
              <CharacterStatsPanel
                classId={playerInfo.classId}
                currentStats={playerInfo.currentStats || playerInfo.baseStats}
                baseStats={playerInfo.baseStats}
                startingStats={playerInfo.startingStats}
              />
              <CharacterSpecialisationsPanel
                activeSpecSwapId={playerInfo.activeSpecSwapId}
                specialisations={playerInfo.specialisations}
                specSwap={playerInfo.specSwap}
              />
            </div>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

export default CharacterPage;
