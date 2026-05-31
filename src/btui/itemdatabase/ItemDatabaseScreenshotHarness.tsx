import "react-toastify/dist/ReactToastify.css";
import "./../shared.css";
import "./../components/tooltip.css";
import { ToastContainer } from "react-toastify";
import ItemDatabase from "./itemdatabase";

const SIZE = {
  Width: 950,
  Height: 620,
};

export default function ItemDatabaseScreenshotHarness() {
  return (
    <div className="text-white">
      <div
        className="bg_152p relative overflow-hidden select-none text-base text-white"
        style={{ width: `${SIZE.Width}px`, height: `${SIZE.Height}px` }}
      >
        <div className="pl-[10px] pr-[10px] select-none text-base text-white relative">
          <ToastContainer />
          <ItemDatabase />
        </div>
      </div>
    </div>
  );
}
