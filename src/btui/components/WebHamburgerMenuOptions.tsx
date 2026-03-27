import { useState } from "react";
import { useNavigate } from "react-router-dom";

interface Props {}
export default function WebHamburgerMenuOptions({}: Props) {
  const [, setShowMenu] = useState<boolean>(false);
  const navigate = useNavigate();
  return (
    <>
      <div
        className="none inset-0 z-5e"
        onClick={() => setShowMenu(false)}
      ></div>
      <div className=" h-[230px] text-sm  g-black    min-w-[250px] ">
        <div className="p-2">
          <div className="px-4 py-2 text-gray-400 text-xs font-semibold uppercase tracking-wider">
            Navigation
          </div>
          <nav className="flex gap-2 flex-wrap">
            <button
              onClick={() => {
                navigate("/btui/craft");
                setShowMenu(false);
              }}
              className="launcher-roster-item  text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Craft
            </button>
            <button
              onClick={() => {
                navigate("/btui/map");
                setShowMenu(false);
              }}
              className="  launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Map
            </button>
            <button
              onClick={() => {
                navigate("/btui/bugs");
                setShowMenu(false);
              }}
              className=" launcher-roster-item  text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Bugs
            </button>
            <button
              onClick={() => {
                navigate("/btui/feedback");
                setShowMenu(false);
              }}
              className=" launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Feedback
            </button>
            <button
              onClick={() => {
                navigate("/btui/itemdatabase");
                setShowMenu(false);
              }}
              className="launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Item Database
            </button>
            <button
              onClick={() => {
                navigate("/btui/auctionhouse");
                setShowMenu(false);
              }}
              className="launcher-roster-item  text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Market Explorer
            </button>
            <button
              onClick={() => {
                navigate("/btui/template");
                setShowMenu(false);
              }}
              className="launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Template Builder
            </button>
            <button
              onClick={() => {
                navigate("/btui/charactercustomiser");
                setShowMenu(false);
              }}
              className="launcher-roster-item  text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Character Customiser
            </button>
            <button
              onClick={() => {
                navigate("/btui/inventory");
                setShowMenu(false);
              }}
              className="launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Inventory
            </button>
          </nav>
        </div>
      </div>
    </>
  );
}
