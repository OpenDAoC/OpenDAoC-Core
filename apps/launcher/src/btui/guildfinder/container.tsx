import "./../shared.css";
import "./../components/tooltip.css";
import "react-toastify/dist/ReactToastify.css";
import { CSSProperties } from "react";
import { ToastContainer } from "react-toastify";
import { WindowType } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { BTWindowShell } from "../design-system";
import GuildFinderWindow from ".";

const SIZE = {
  Width: 1040,
  Height: 680,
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
    <BTWindowShell
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.GuildFinder}
      onWebsocketMessage={() => {}}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full select-none text-sm text-white"
        style={{ "--nine-slice-border": "8px" } as CSSProperties}
      >
        <div className="relative h-full w-full overflow-hidden">
          <GuildFinderWindow playerInfo={playerInfo} authStatus={authStatus} />
        </div>
      </div>
      <ToastContainer position="top-right" autoClose={3000} />
    </BTWindowShell>
  );
}

export default GuildFinderContainer;
