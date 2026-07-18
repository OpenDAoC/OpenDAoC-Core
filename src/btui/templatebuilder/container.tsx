import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import "react-toastify/dist/ReactToastify.css";
import { ToastContainer } from "react-toastify";
import type { CSSProperties } from "react";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useListen } from "../../hooks/useListen";
import TemplateBuilder from ".";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

const SIZE = {
  Width: 1000,
  Height: 656,
};

const FRAME_BORDER = 8;
const CONTENT_HEIGHT = SIZE.Height - FRAME_BORDER * 2;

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
      containerClassName=""
      type={WindowType.TemplateBuilder}
      onWebsocketMessage={onWebsocketMessage}
      showCornerIcons
    >
      <div
        className="nine-slice-frame"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        <main className="relative select-none text-white">
          {/* Content — explicit height so h-full resolves correctly inside.
              The top padding is not a title band: it keeps the views clear of
              BTUIWindow's drag/close corner icons on the true window corners. */}
          <div
            className="w-full pt-[35px] pb-[8px] overflow-hidden flex flex-col"
            style={{ height: `${CONTENT_HEIGHT}px` }}
          >
            <TemplateBuilder />
          </div>
          <ToastContainer position="top-right" autoClose={4000} />
        </main>
      </div>
    </BTUIWindow>
  );
}
export default TemplateBuilderContainer;
