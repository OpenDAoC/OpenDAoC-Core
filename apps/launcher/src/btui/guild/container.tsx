import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import GuildWindow from ".";

const SIZE = {
  Width: 943,
  Height: 620,
};

function GuildContainer() {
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
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.Guild}
      onWebsocketMessage={() => {}}
    >
      <div className="ysabeau w-full h-full">
        <div className="text-sm relative w-full h-full select-none overflow-hidden text-white flex flex-col">
          <GuildWindow playerInfo={playerInfo} authStatus={authStatus} />
        </div>
      </div>
    </BTUIWindow>
  );
}

export default GuildContainer;
