import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";

function Introduction() {
  return (
    <BTUIWindow containerClassName="" type={WindowType.Intro}>
      <div
        id="mainBTUI"
        className="relative bg_91p w-[687px] h-[756px] pl-[20px] pr-[44px] pt-14 rounded-lg select-none"
      >
        <div
          data-tauri-drag-region
          className=" h-[42px] cursor-move leading-[40px] absolute top-[0px] font-bold text-white text-lg left-0 w-full text-center"
        >
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <div data-tauri-drag-region>Enhance Item</div>
          <button
            onClick={() => {
              getCurrentWebviewWindow().hide();
            }}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Introduction;
