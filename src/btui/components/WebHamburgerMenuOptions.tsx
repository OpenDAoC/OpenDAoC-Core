import { useNavigate } from "react-router-dom";
import { WEB_SHELL_PAGES } from "../../login/webShellPages";

interface Props {
  onNavigate?: () => void;
}

export default function WebHamburgerMenuOptions({ onNavigate }: Props) {
  const navigate = useNavigate();

  const handleNavigate = (path: string) => {
    navigate(path);
    onNavigate?.();
  };

  return (
    <>
      <div className=" h-[230px] text-sm  g-black    min-w-[250px] ">
        <div className="p-2">
          <div className="px-4 py-2 text-gray-400 text-xs font-semibold uppercase tracking-wider">
            Navigation
          </div>
          <nav className="flex gap-2 flex-wrap">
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
