import { useState } from "react";
import { useNavigate } from "react-router-dom";

interface Props {}
export default function WebHamburgerMenuOptions({}: Props) {
  const [, setShowMenu] = useState<boolean>(false);
  const navigate = useNavigate();
  return (
    <>
      <div
        className="fixed inset-0 z-40"
        onClick={() => setShowMenu(false)}
      ></div>
      <div className="absolute top-14 left-0 bg-black rounded-lg shadow-xl min-w-[250px] z-50 border border-gray-700">
        <div className="p-2">
          <div className="px-4 py-2 text-gray-400 text-xs font-semibold uppercase tracking-wider">
            Navigation
          </div>
          <nav className="space-y-1">
            <button
              onClick={() => {
                navigate("/btui/craft");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Craft
            </button>
            <button
              onClick={() => {
                navigate("/btui/map");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Map
            </button>
            <button
              onClick={() => {
                navigate("/btui/bugs");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Bugs
            </button>
            <button
              onClick={() => {
                navigate("/btui/feedback");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Feedback
            </button>
            <button
              onClick={() => {
                navigate("/btui/itemdatabase");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Item Database
            </button>
            <button
              onClick={() => {
                navigate("/btui/auctionhouse");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Market Explorer
            </button>
            <button
              onClick={() => {
                navigate("/btui/template");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Template Builder
            </button>
            <button
              onClick={() => {
                navigate("/btui/charactercustomiser");
                setShowMenu(false);
              }}
              className="w-full text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
            >
              Character Customiser
            </button>
          </nav>
        </div>
      </div>
    </>
  );
}
