import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useListen } from "../../hooks/useListen";
import TemplateBuilder from ".";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

function TemplateBuilderContainer() {
  const SIZE = {
    Width: 1000,
    Height: 534,
  };

  const { playerInfo, setPlayerInfo, authStatus } = usePlayerInfo();

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type === MessageType.ClientState) {
      getCurrentWebviewWindow().destroy();
    } else if (message.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  };
  useListen("btwebsocketmessage", handlebtwebsocketmessage);
  const onWebsocketMessage = (_message: any) => {};

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.TemplateBuilder}
      onWebsocketMessage={onWebsocketMessage}
    >
      <div className="w-full h-full bg-neutral-900 overflow-hidden flex flex-col">
        <TemplateBuilder />
      </div>
    </BTUIWindow>
  );
}
export default TemplateBuilderContainer;
