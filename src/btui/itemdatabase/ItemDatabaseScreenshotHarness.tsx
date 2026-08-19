import type { CSSProperties } from "react";
import "react-toastify/dist/ReactToastify.css";
import "./../shared.css";
import "./../components/tooltip.css";
import { ToastContainer } from "react-toastify";
import ItemDatabase from "./itemdatabase";

const FRAME_BORDER = 9;

const CONTENT = {
  Width: 950,
  Height: 620,
};

const SIZE = {
  Width: CONTENT.Width + FRAME_BORDER * 2,
  Height: CONTENT.Height + FRAME_BORDER * 2,
};

export default function ItemDatabaseScreenshotHarness() {
  return (
    <div className="text-white">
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
        <div
          className="relative select-none text-base text-white"
          style={{ width: CONTENT.Width, height: CONTENT.Height }}
        >
          <ToastContainer />
          <ItemDatabase />
        </div>
      </div>
    </div>
  );
}
