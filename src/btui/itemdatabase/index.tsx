import type { CSSProperties } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";

import { ToastContainer } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import BTUIWindow from "../components/BTUIWindow";
import ItemDatabase from "./itemdatabase";

const FRAME_BORDER = 8;

// ItemDatabase renders at a fixed size, so the window grows by the frame border
// on each side rather than shrinking the content into it.
const CONTENT = {
  Width: 950,
  Height: 610,
};

const SIZE = {
  Width: CONTENT.Width + FRAME_BORDER * 2,
  Height: CONTENT.Height + FRAME_BORDER * 2,
};

function ItemDatabaseWindow() {
  const { showPicker, setIconVersion } = useIconVersion();

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.ItemDatabase}
      containerClassName=""
      showCornerIcons
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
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
    </BTUIWindow>
  );
}

export default ItemDatabaseWindow;
