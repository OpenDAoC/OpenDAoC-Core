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

const DAOC_SPRITE = "/icons/web-quickbar/daoc-itm-1200.webp";
const SPRITE_COLS = 10;
const SPRITE_ROWS = 10;

type SpriteCoord = {
  col: number;
  row: number;
};

const PAGE_ICONS: Record<string, SpriteCoord> = {
  "/btui/craft": { col: 4, row: 8 },
  "/btui/map": { col: 2, row: 7 },
  "/btui/bugs": { col: 5, row: 4 },
  "/btui/feedback": { col: 7, row: 7 },
  "/btui/itemdatabase": { col: 4, row: 7 },
  "/btui/auctionhouse": { col: 3, row: 3 },
  "/btui/template": { col: 5, row: 7 },
  "/btui/charactercustomiser": { col: 8, row: 7 },
  "/btui/sequences": { col: 3, row: 7 },
  "/btui/inventory": { col: 8, row: 3 },
  "/btui/patterns": { col: 1, row: 0 },
  "/btui/merchant": { col: 9, row: 7 },
  "/btui/lfg": { col: 6, row: 3 },
  "/btui/guildfinder": { col: 0, row: 7 },
  "/btui/guild": { col: 1, row: 4 },
  "/btui/realmwar": { col: 6, row: 8 },
  "/btui/chat": { col: 6, row: 7 },
  "/btui/commandcenter": { col: 9, row: 4 },
  "/btui/form": { col: 2, row: 7 },
  "/btui/loyalty": { col: 2, row: 4 },
  "/btui/gmnpc": { col: 8, row: 7 },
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

  const handleCommandCenterNavigate = async () => {
    if (isTauri) {
      await openWindow({ WindowName: "CommandCenter" });
      onNavigate?.();
      return;
    }

    handleNavigate("/btui/commandcenter");
  };

  const visiblePages = WEB_SHELL_PAGES.filter(
    (page) => page.path !== "/btui/gmnpc" && !page.hidden,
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

  const wrapperClassName = asDropdown
    ? "absolute right-0 top-full z-50 mt-2"
    : "flex justify-center";

  const shellClassName =
    "inline-flex max-w-full border border-neutral-700 bg-[linear-gradient(180deg,rgba(24,24,24,0.96),rgba(8,8,8,0.98))] px-[7px] py-[5px] shadow-[inset_0_1px_0_rgba(255,255,255,0.05),inset_0_-1px_0_rgba(0,0,0,0.65),0_12px_24px_rgba(0,0,0,0.38)]";

  const navClassName = "flex flex-nowrap justify-start gap-[5px]";

  const getButtonClassName = (isActive: boolean, isGmButton: boolean) =>
    [
      "group relative inline-flex h-[37px] w-[37px] items-center justify-center border p-0 transition-all duration-150",
      "border-neutral-700 bg-[linear-gradient(180deg,rgba(58,58,58,0.95),rgba(22,22,22,0.98))]",
      "shadow-[inset_0_1px_0_rgba(255,255,255,0.07),inset_0_-2px_0_rgba(0,0,0,0.45),0_4px_8px_rgba(0,0,0,0.32)]",
      "hover:-translate-y-px hover:bg-[linear-gradient(180deg,rgba(70,70,70,0.98),rgba(28,28,28,0.98))] hover:shadow-[inset_0_1px_0_rgba(255,255,255,0.09),inset_0_-2px_0_rgba(0,0,0,0.52),0_7px_14px_rgba(0,0,0,0.42)]",
      isActive
        ? "border-slate-400 bg-[linear-gradient(180deg,rgba(76,85,99,0.98),rgba(30,41,59,0.98))] shadow-[inset_0_1px_0_rgba(255,255,255,0.12),inset_0_0_0_1px_rgba(226,232,240,0.12),0_0_0_1px_rgba(148,163,184,0.15),0_8px_18px_rgba(15,23,42,0.45)]"
        : "",
      isGmButton && !isActive
        ? "border-neutral-500 bg-[linear-gradient(180deg,rgba(82,82,82,0.96),rgba(30,30,30,0.98))]"
        : "",
    ]
      .filter(Boolean)
      .join(" ");

  const getFrameClassName = (isActive: boolean, isGmButton: boolean) =>
    [
      "inline-flex h-[28px] w-[28px] items-center justify-center border border-black/80 bg-[linear-gradient(180deg,rgba(31,41,55,0.96),rgba(8,11,18,0.98))] shadow-[inset_0_1px_0_rgba(203,213,225,0.1),inset_0_-1px_0_rgba(0,0,0,0.5)]",
      isActive
        ? "bg-[linear-gradient(180deg,rgba(71,85,105,0.98),rgba(15,23,42,0.98))] shadow-[inset_0_1px_0_rgba(241,245,249,0.16),inset_0_-1px_0_rgba(0,0,0,0.55)]"
        : "",
      isGmButton && !isActive
        ? "bg-[linear-gradient(180deg,rgba(55,65,81,0.98),rgba(17,24,39,0.98))]"
        : "",
    ]
      .filter(Boolean)
      .join(" ");

  const getSpriteStyle = (coord: SpriteCoord) => ({
    backgroundImage: `url(${DAOC_SPRITE})`,
    backgroundPosition: `${(coord.col / (SPRITE_COLS - 1)) * 100}% ${(coord.row / (SPRITE_ROWS - 1)) * 100}%`,
    backgroundSize: `${SPRITE_COLS * 100}% ${SPRITE_ROWS * 100}%`,
    backgroundRepeat: "no-repeat" as const,
  });

  return (
    <div className={wrapperClassName}>
      <div className={shellClassName}>
        <nav className={navClassName} aria-label="Navigation quickbar">
          {toolbarPages.map((page) => {
            const iconCoord = PAGE_ICONS[page.path] ?? { col: 8, row: 3 };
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
                  <div className="border border-neutral-600 bg-black/95 px-2 py-1 text-[11px] uppercase tracking-[0.12em] text-slate-200 shadow-[0_8px_18px_rgba(0,0,0,0.45)]">
                    {page.label}
                  </div>
                }
              >
                <button
                  onClick={() =>
                    page.path === "/btui/gmnpc"
                      ? void handleGmNpcNavigate()
                      : page.path === "/btui/commandcenter"
                        ? void handleCommandCenterNavigate()
                        : handleNavigate(page.path)
                  }
                  className={getButtonClassName(isActive, isGmButton)}
                  aria-label={page.label}
                  title={page.label}
                >
                  <span className={getFrameClassName(isActive, isGmButton)}>
                    <span
                      aria-hidden="true"
                      className="block h-full w-full border border-white/5"
                      style={getSpriteStyle(iconCoord)}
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
