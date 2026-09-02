import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCompanionWindow } from "../../http/http";
import { useEffect, useState } from "react";
import { useListen } from "../../hooks/useListen";
import { useLocalStorage } from "@uidotdev/usehooks";
import LFGWindow from ".";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

function LFGContainer() {
  const [tabJson] = useLocalStorage("lfg_Tab", { tab: "LFG" });
  const { tab } = tabJson;
  console.log("Tab", tab);

  const [selectedTab, setSelectedTab] = useState<"LFG">("LFG");
  useEffect(() => {
    if (tab) {
      setSelectedTab(tab as "LFG");
    }
  }, [tab]);

  const SIZE = {
    Width: 850,
    Height: 580,
  };

  const { playerInfo, setPlayerInfo, authStatus } = usePlayerInfo();

  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    console.log(
      `[Craft Cont] Workaround received new message ${MessageType}`,
      message,
    );
    if (message.Type == MessageType.ClientState && !isCompanionWindow) {
      //close the window when client state changes
      getCurrentWebviewWindow().destroy();
    } else if (message.Type == MessageType.PlayerInfo) {
      console.log(
        "[Craft Cont] playerInfo updating via handlebt",
        message.Data,
      );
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
      type={WindowType.LFG}
      onWebsocketMessage={onWebsocketMessage}
    >
      <div className="ysabeau w-full h-full">
        <div
          className={`text-sm relative bg_craft_enhance w-[850px] h-[580px] select-none overflow-hidden text-white flex flex-col`}
        >
          <div
            className={`w-full h-full min-h-0 ${selectedTab === "LFG" ? "" : "hidden"}`}
          >
            <LFGWindow playerInfo={playerInfo} authStatus={authStatus} />
          </div>
          {/* <Craft playerInfo={playerInfo} updatePlayerInfo={refetchPlayerInfo} chosenCraftSkill={chosenCraftSkill} setChosenCraftSkill={setChosenCraftSkill} inventoryItems={inventoryItems} refetchInventory={refetchInventory} />*/}
        </div>
      </div>
    </BTUIWindow>
  );
}
export default LFGContainer;
