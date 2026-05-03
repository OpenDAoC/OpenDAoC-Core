import { useNavigate } from "react-router-dom";
import { WEB_SHELL_PAGES } from "../../login/webShellPages";
import { isTauri } from "../../http/http";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { usePlayerInfo } from "./PlayerInfoProvider";

interface Props {
  onNavigate?: () => void;
  asDropdown?: boolean;
}

export default function WebHamburgerMenuOptions({
  onNavigate,
  asDropdown,
}: Props) {
  const navigate = useNavigate();
  const { playerInfo } = usePlayerInfo();
  const isGm = Boolean(playerInfo?.isGm || (playerInfo?.privLevel ?? 0) >= 8);

  const handleNavigate = (path: string) => {
    navigate(path);
    onNavigate?.();
  };

  const handleGmNpcNavigate = async () => {
    if (isTauri) {
      await openWindow({ WindowName: "GmNpc" });
      onNavigate?.();
      return;
    }

    handleNavigate("/btui/gmnpc");
  };

  const visiblePages = WEB_SHELL_PAGES.filter(
    (page) => page.path !== "/btui/gmnpc",
  );

  return (
    <>
      <div
        className={
          asDropdown
            ? "absolute right-0 top-full text-sm bg-black w-[200px] shadow-lg border border-neutral-800 rounded-bl-md z-50"
            : ""
        }
      >
        <div className="p-2">
          <div className="px-4 py-2 text-gray-400 text-xs font-semibold uppercase tracking-wider">
            Navigation
          </div>
          <nav
            className={asDropdown ? "flex flex-col" : "flex gap-2 flex-wrap"}
          >
            {visiblePages.map((page) => (
              <button
                key={page.path}
                onClick={() => handleNavigate(page.path)}
                className="launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
              >
                {page.label}
              </button>
            ))}
            {isGm && (
              <button
                onClick={handleGmNpcNavigate}
                className="launcher-roster-item text-left px-4 py-2 text-amber-200 hover:bg-gray-700 rounded transition-colors"
              >
                GM NPC
              </button>
            )}
          </nav>
        </div>
      </div>
    </>
  );
}
