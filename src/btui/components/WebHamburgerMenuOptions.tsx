import { useNavigate } from "react-router-dom";
import { WEB_SHELL_PAGES } from "../../login/webShellPages";

interface Props {
  onNavigate?: () => void;
  asDropdown?: boolean;
}

export default function WebHamburgerMenuOptions({
  onNavigate,
  asDropdown,
}: Props) {
  const navigate = useNavigate();

  const handleNavigate = (path: string) => {
    navigate(path);
    onNavigate?.();
  };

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
            {WEB_SHELL_PAGES.map((page) => (
              <button
                key={page.path}
                onClick={() => handleNavigate(page.path)}
                className="launcher-roster-item text-left px-4 py-2 text-white hover:bg-gray-700 rounded transition-colors"
              >
                {page.label}
              </button>
            ))}
          </nav>
        </div>
      </div>
    </>
  );
}
