import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import GuildFinderWindow from ".";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

const SIZE = {
  Width: 850,
  Height: 580,
};

function GuildFinderContainer() {
  const { playerInfo, setPlayerInfo, authStatus } = usePlayerInfo();

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type == MessageType.ClientState && !isCompanionWindow) {
      getCurrentWebviewWindow().destroy();
    } else if (message.Type == MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  };

  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.GuildFinder}
      onWebsocketMessage={() => {}}
    >
      <div className="ysabeau w-full h-full">
        <div className="text-sm relative bg_craft_enhance w-[850px] h-[580px] select-none overflow-hidden text-white flex flex-col">
          <GuildFinderWindow playerInfo={playerInfo} authStatus={authStatus} />
        </div>
      </div>
    </BTUIWindow>
  );
}

export default GuildFinderContainer;
