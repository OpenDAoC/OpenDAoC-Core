import { useEffect } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import "./radial.css";
import BTUIWindow from "../components/BTUIWindow";
import { useClientStore } from "../../store/clientStore";
import { isInExecutable } from "../../http/http";
import Tooltip from "rc-tooltip";
import { WindowType } from "../../util";

function BTMenu() {
  const isWindowActive = useClientStore((state) => state.isWindowActive);
  useEffect(() => {
    try {
      if (isInExecutable()) {
        if (!isWindowActive) {
          //getCurrentWebviewWindow().minimize()
          //getCurrentWebviewWindow().setIgnoreCursorEvents(true);
        } else {
          //getCurrentWebviewWindow().setIgnoreCursorEvents(false);
        }
      }
    } catch (e) {}
  }, [isWindowActive]);
  return (
    <BTUIWindow containerClassName="" type={WindowType.Menu}>
      <div
        id="mainBTUI"
        className="text-white bg-red-500 rounded-md border border-neutral-500 bg-neutral-900 mt-[30px]   relative w-[500px] p-2 select-none "
      >
        <button
          data-tauri-drag-region
          className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move border border-neutral-500 rounded-lg"
        ></button>
        <div className=" flex justify-start items-center gap-2 pt-16 flex-wrap">
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black  w-16 text-center px-4 rounded-md"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["click"]}
            overlay={<div className="text-white bg-black">Craft</div>}
          >
            <button className="hoverChangeColor border border-neutral-500 rounded-md">
              <img
                src="/client/alchemy.webp"
                className="w-[32px] h-[32px] rounded-md "
              />
            </button>
          </Tooltip>
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black h-4 w-16 text-center px-4 rounded-md"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={
              <div className="text-white bg-black w-full text-center">
                Enhance
              </div>
            }
          >
            <button className="hoverChangeColor text-[0.4em] border border-neutral-500 rounded-md w-[32px] h-[32px] ">
              Enhance
            </button>
          </Tooltip>
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-opacity-0"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={<div className="text-white bg-black">Tome</div>}
          >
            <button className="hoverChangeColor text-[0.4em] border border-neutral-500 rounded-md w-[32px] h-[32px] ">
              Tome
            </button>
          </Tooltip>
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={<div className="text-white bg-black">Regular Map</div>}
          >
            <a
              href="/btui/map"
              target="_blank"
              rel="noopener noreferrer"
              className="hoverChangeColor border border-neutral-500 rounded-md flex items-center justify-center"
            >
              <img
                src="/client/maps/zone001_2048.jpg"
                className="w-[32px] h-[32px] rounded-md object-cover"
              />
            </a>
          </Tooltip>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default BTMenu;
