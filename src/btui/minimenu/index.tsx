import "./../shared.css";
import "./../components/tooltip.css";
import "./minimenu.css";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import Tooltip from "rc-tooltip";
import { Link } from "react-router-dom";

interface MiniMenuProps {
  onItemClick?: (item: string) => void;
}

function MiniMenu({ onItemClick }: MiniMenuProps) {
  const handleClick = (item: string) => {
    if (onItemClick) {
      onItemClick(item);
    }
  };

  return (
    <BTUIWindow containerClassName="" type={WindowType.MiniMenu}>
      <div className="bg-[#1a1a1a] rounded-md border-2 border-[#3a3a3a] relative select-none p-3">
        <div className="flex justify-center items-center gap-4">
          {/* Book Icon */}
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={<div className="text-white bg-black">Journal</div>}
          >
            <button
              className="w-[64px] h-[64px] flex items-center justify-center bg-[#0c1019] border-2 border-[#3a3a3a] rounded-md hover:border-[#5a5a5a] transition-all"
              onClick={() => handleClick("journal")}
            >
              <svg
                className="w-[48px] h-[48px]"
                viewBox="0 0 24 24"
                fill="#8B4513"
              >
                <path d="M21,4H3C2.4,4,2,4.4,2,5v14c0,0.6,0.4,1,1,1h18c0.6,0,1-0.4,1-1V5C22,4.4,21.6,4,21,4z M20,18H4V6h16V18z M9,8h6v2H9V8z M9,12h6v2H9V12z" />
              </svg>
            </button>
          </Tooltip>

          {/* Map/Scroll with X Icon */}
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={<div className="text-white bg-black">Map</div>}
          >
            <Link
              to="/btui/map"
              className="w-[64px] h-[64px] flex items-center justify-center bg-[#0c1019] border-2 border-[#3a3a3a] rounded-md hover:border-[#5a5a5a] transition-all"
            >
              <svg
                className="w-[48px] h-[48px]"
                viewBox="0 0 24 24"
                fill="#C9A66B"
              >
                <path d="M20,4H4C2.9,4,2,4.9,2,6v12c0,1.1,0.9,2,2,2h16c1.1,0,2-0.9,2-2V6C22,4.9,21.1,4,20,4z M20,18H4V6h16V18z" />
                <path
                  d="M9,10l6,4l-6-4L9,14L15,10"
                  stroke="#8B4513"
                  strokeWidth="2"
                  fill="none"
                />
              </svg>
            </Link>
          </Tooltip>

          {/* Hammer Icon */}
          <Tooltip
            overlayClassName="pop-in pointer-events-none bg-black"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={<div className="text-white bg-black">Craft</div>}
          >
            <Link
              to="/btui/craft"
              className="w-[64px] h-[64px] flex items-center justify-center bg-[#0c1019] border-2 border-[#3a3a3a] rounded-md hover:border-[#5a5a5a] transition-all"
            >
              <svg className="w-[48px] h-[48px]" viewBox="0 0 24 24">
                <path d="M7,5L3,9v6l4,4h6l4-4V9l-4-4H7z" fill="#A0A0A0" />
                <path d="M7,8v10h6V8H7z" fill="#8B4513" />
              </svg>
            </Link>
          </Tooltip>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default MiniMenu;
