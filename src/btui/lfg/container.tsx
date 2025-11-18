import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { usePlayerInfo } from "../../hooks/usePlayerInfo";
import { useEffect, useState } from "react";
import { useListen } from "../../hooks/useListen";
import { useLocalStorage } from "@uidotdev/usehooks";
import LFGWindow from ".";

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
        Width: 461,
        Height: 790,
    };

    const { playerInfo, setPlayerInfo } = usePlayerInfo();

    const handlebtwebsocketmessage = (wspayload: any) => {
        const message = wspayload.payload;
        console.log(`[Craft Cont] Workaround received new message ${MessageType}`, message);
        if (message.Type == MessageType.ClientState) {
            //close the window when client state changes
            getCurrentWebviewWindow().destroy();
        } else if (message.Type == MessageType.PlayerInfo) {
            console.log("[Craft Cont] playerInfo updating via handlebt", message.Data);
            setPlayerInfo(message.Data);
        }
    };
    useListen("btwebsocketmessage", handlebtwebsocketmessage);
    const onWebsocketMessage = (_message: any) => {};

    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
            type={WindowType.Craft}
            onWebsocketMessage={onWebsocketMessage}
        >
            <div className="ysabeau w-full">
                <div
                    className={`text-sm relative pl-[11px] pr-[34px] bg_61p w-[461px] h-[756px] select-none  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}
                >
                    <div className={`w-full ${selectedTab === "LFG" ? "" : "hidden"}`}>
                        <LFGWindow playerInfo={playerInfo} />
                    </div>
                    {/* <Craft playerInfo={playerInfo} updatePlayerInfo={refetchPlayerInfo} chosenCraftSkill={chosenCraftSkill} setChosenCraftSkill={setChosenCraftSkill} inventoryItems={inventoryItems} refetchInventory={refetchInventory} />*/}
                </div>

                <div className="px-4 flex justify-start items-center">
                    <DAoCButton
                        disabled={selectedTab === "LFG"}
                        onClick={() => setSelectedTab("LFG")}
                        className="w-32 rounded-b-lg ysabeauBold"
                    >
                        LFG
                    </DAoCButton>

                    {/*<DAoCButton onClick={() => { openWindow({ WindowName: "Enhance" }) }} className='ml-4 w-32 rounded-b-lg ysabeauBold'>Enhance</DAoCButton>*/}
                </div>
            </div>
        </BTUIWindow>
    );
}
export default LFGContainer;
