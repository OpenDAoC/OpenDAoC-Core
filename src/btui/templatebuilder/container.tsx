import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import "react-toastify/dist/ReactToastify.css";
import { ToastContainer } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useListen } from "../../hooks/useListen";
import TemplateBuilder from ".";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";

const SIZE = {
  Width: 1000,
  Height: 657,
};

function TemplateBuilderContainer() {
  const { setPlayerInfo, authStatus } = usePlayerInfo();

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
      containerClassName="bg_152p"
      style={{
        width: `${SIZE.Width}px`,
        height: `${SIZE.Height}px`,
      }}
      type={WindowType.TemplateBuilder}
      onWebsocketMessage={onWebsocketMessage}
    >
      <main className="relative select-none text-white">
        {/* Drag region / title */}
        <div
          data-tauri-drag-region
          onMouseDown={(e) => e.preventDefault()}
          className="h-[35px] leading-[35px] absolute top-0 left-0 w-full text-center text-sm font-bold ysabeau"
        >
          Template Builder
        </div>
        {/* Close button */}
        <button
          onClick={() => void hideCurrentBTUIWindow()}
          className="absolute right-[0px] top-0 w-[30px] h-[30px]"
        />
        {/* Content — explicit height so h-full resolves correctly inside */}
        <div
          className="w-full pl-[10px] pr-[20px] pt-[35px] pb-[14px] overflow-hidden flex flex-col"
          style={{ height: `${SIZE.Height}px` }}
        >
          <TemplateBuilder />
        </div>
        <ToastContainer position="top-right" autoClose={4000} />
      </main>
    </BTUIWindow>
  );
}
export default TemplateBuilderContainer;
