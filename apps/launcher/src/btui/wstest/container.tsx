import "./../shared.css";
import "./../components/tooltip.css";
import { craftSkills, eCraftingSkill, WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";

import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import Craft from ".";
import { MessageType } from "../../websockets/MessageType";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { getCurrentWebviewWindow } from "../../runtime";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useClientStore } from "../../store/clientStore";
import { useEffect, useState } from "react";
import Salvage from "../salvage";
import { useListen } from "../../hooks/useListen";
import Enhance from "../enhance";
import { useLocalStorage } from "@uidotdev/usehooks";
import { websocketService } from "../../services/websocketService";
import { isCompanionWindow, isTauri } from "../../http/http";
import WSTest from ".";

function WSTestContainer() {
  const [tabJson] = useLocalStorage("wsTab", { tab: "WSTest" });
  const { tab } = tabJson;
  console.log("Tab", tab);

  const [selectedTab, setSelectedTab] = useState<"WSTest">("WSTest");
  useEffect(() => {
    if (tab) {
      setSelectedTab(tab as "WSTest");
    }
  }, [tab]);

  const SIZE = {
    Width: 461,
    Height: 790,
  };

  const { inventoryItems, refetchInventory } = usePlayerInventory();

  const { playerInfo, setPlayerInfo, refetch } = usePlayerInfo();

  const chosenCraftSkill = useClientStore((state) => state.chosenCraftSkill);
  const setChosenCraftSkill = useClientStore(
    (state) => state.setChosenCraftSkill,
  );

  useEffect(() => {
    if (!isTauri) {
      websocketService.checkConnected();
    }
  }, []);

  useEffect(() => {
    if (!playerInfo) return;

    if (
      !chosenCraftSkill ||
      chosenCraftSkill === eCraftingSkill.BasicCrafting
    ) {
      console.log("[Craft Cont] chosenCraftSkill try update");
      const craftSkill = craftSkills.find(
        (a) => a.name === playerInfo.craftSkill,
      );
      console.log("[Craft Cont] chosenCraftSkill updating", craftSkill);
      if (craftSkill) {
        setChosenCraftSkill(craftSkill.value);
      }
    }
  }, [playerInfo]);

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
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.WSTest}
      onWebsocketMessage={onWebsocketMessage}
    >
      <div className="ysabeau w-full">
        <div
          className={`text-sm relative pl-[11px] pr-[34px] bg_61p w-[461px] h-[756px] select-none  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}
        >
          <div className={`w-full ${selectedTab === "WSTest" ? "" : "hidden"}`}>
            <WSTest
              playerInfo={playerInfo}
              updatePlayerInfo={refetch}
              chosenCraftSkill={chosenCraftSkill}
              setChosenCraftSkill={setChosenCraftSkill}
              inventoryItems={inventoryItems}
              refetchInventory={refetchInventory}
            />
          </div>
          {/* <Craft playerInfo={playerInfo} updatePlayerInfo={refetchPlayerInfo} chosenCraftSkill={chosenCraftSkill} setChosenCraftSkill={setChosenCraftSkill} inventoryItems={inventoryItems} refetchInventory={refetchInventory} />*/}
        </div>

        <div className="px-4 flex justify-start items-center">
          <DAoCButton
            disabled={selectedTab === "WSTest"}
            onClick={() => setSelectedTab("WSTest")}
            className="w-32 rounded-b-lg ysabeauBold"
          >
            WSTEST
          </DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default WSTestContainer;
