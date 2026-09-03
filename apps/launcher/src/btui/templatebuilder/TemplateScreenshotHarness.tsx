import "react-toastify/dist/ReactToastify.css";
import "./../shared.css";
import "./../components/tooltip.css";
import { ToastContainer } from "react-toastify";
import TemplateBuilder from ".";

const SIZE = {
  Width: 1000,
  Height: 657,
};

export default function TemplateScreenshotHarness() {
  return (
    <div className="text-white">
      <div
        className="bg_152p relative overflow-hidden select-none text-white"
        style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      >
        <div
          data-tauri-drag-region
          className="h-[35px] leading-[35px] absolute top-0 left-0 w-full text-center text-lg ysabeauBold text-white outlineText"
        >
          Template Builder
        </div>
        <div
          className="w-full pl-[10px] pr-[20px] pt-[35px] pb-[14px] overflow-hidden flex flex-col"
          style={{ height: `${SIZE.Height}px` }}
        >
          <TemplateBuilder />
        </div>
        <ToastContainer position="top-right" autoClose={4000} />
      </div>
    </div>
  );
}
