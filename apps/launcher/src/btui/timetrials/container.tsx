import "./../shared.css";
import "./../components/tooltip.css";
import { CSSProperties } from "react";
import { WindowType } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { BTWindowShell } from "../design-system";
import TimeTrialsWindow from ".";

const SIZE = {
  Width: 1000,
  Height: 660,
};

function TimeTrialsContainer() {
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
      type={WindowType.TimeTrials}
      onWebsocketMessage={() => {}}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full select-none text-sm text-white"
        style={{ "--nine-slice-border": "8px" } as CSSProperties}
      >
        <div className="relative h-full w-full overflow-hidden">
          <TimeTrialsWindow authStatus={authStatus} />
        </div>
      </div>
    </BTWindowShell>
  );
}

export default TimeTrialsContainer;
