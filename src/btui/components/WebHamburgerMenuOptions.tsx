import { useNavigate } from "react-router-dom";
import { useLocation } from "react-router-dom";
import { WEB_SHELL_PAGES } from "../../login/webShellPages";
import { isTauri } from "../../http/http";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { usePlayerInfo } from "./PlayerInfoProvider";
import Tooltip from "rc-tooltip";

interface Props {
  onNavigate?: () => void;
  asDropdown?: boolean;
}

const PAGE_ICONS: Record<string, string> = {
  "/btui/craft": "/icons/web-quickbar/craft.png",
  "/btui/map": "/icons/web-quickbar/map.png",
  "/btui/bugs": "/icons/web-quickbar/bugs.png",
  "/btui/feedback": "/icons/web-quickbar/feedback.png",
  "/btui/itemdatabase": "/icons/web-quickbar/item-database.png",
  "/btui/auctionhouse": "/icons/web-quickbar/market-explorer.png",
  "/btui/template": "/icons/web-quickbar/template-builder.png",
  "/btui/charactercustomiser": "/icons/web-quickbar/character-customiser.png",
  "/btui/sequences": "/icons/web-quickbar/sequences.png",
  "/btui/inventory": "/icons/web-quickbar/inventory.png",
  "/btui/merchant": "/icons/web-quickbar/merchant.png",
  "/btui/lfg": "/icons/web-quickbar/lfg.png",
  "/btui/guildfinder": "/icons/web-quickbar/guild-finder.png",
  "/btui/guild": "/icons/web-quickbar/guild.png",
  "/btui/realmwar": "/icons/web-quickbar/realm-war.png",
  "/btui/chat": "/icons/web-quickbar/chat.png",
  "/btui/form": "/icons/web-quickbar/form.png",
  "/btui/loyalty": "/icons/web-quickbar/loyalty.png",
  "/btui/gmnpc": "/icons/web-quickbar/gm-npc.png",
};

export default function WebHamburgerMenuOptions({
  onNavigate,
  asDropdown,
}: Props) {
  const navigate = useNavigate();
  const location = useLocation();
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

  const toolbarPages = isGm
    ? [
        ...visiblePages,
        {
          label: "GM NPC",
          path: "/btui/gmnpc",
        },
      ]
    : visiblePages;

  return (
    <div
      className={
        asDropdown
          ? "absolute right-0 top-full z-50 mt-2"
          : "flex justify-center"
      }
    >
      <div className="launcher-wow-quickbar-shell">
        <nav className="launcher-wow-quickbar" aria-label="Navigation quickbar">
          {toolbarPages.map((page) => {
            const iconSrc =
              PAGE_ICONS[page.path] ?? "/icons/web-quickbar/spare.png";
            const isActive = location.pathname === page.path;
            const isGmButton = page.path === "/btui/gmnpc";

            return (
              <Tooltip
                key={page.path}
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="bottom"
                trigger={["hover"]}
                overlay={
                  <div className="launcher-wow-tooltip">{page.label}</div>
                }
              >
                <button
                  onClick={() =>
                    page.path === "/btui/gmnpc"
                      ? void handleGmNpcNavigate()
                      : handleNavigate(page.path)
                  }
                  className={`launcher-wow-quickbar-button ${
                    isActive ? "launcher-wow-quickbar-button-active" : ""
                  } ${isGmButton ? "launcher-wow-quickbar-button-gm" : ""}`}
                  aria-label={page.label}
                  title={page.label}
                >
                  <span className="launcher-wow-quickbar-frame">
                    <img
                      src={iconSrc}
                      alt=""
                      className="launcher-wow-quickbar-icon-image"
                      draggable={false}
                    />
                  </span>
                </button>
              </Tooltip>
            );
          })}
        </nav>
      </div>
    </div>
  );
}
