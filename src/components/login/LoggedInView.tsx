import DAoCButton from "../../btui/components/DAoCButton";
import WebHamburgerMenuOptions from "../../btui/components/WebHamburgerMenuOptions";
import { isTauri } from "../../http/http";
import { LoginState } from "../../types/login";

interface LoggedInViewProps {
  version: string;
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
  playNow: () => void;
}

export function LoggedInView({
  version,
  setState,
  playNow,
}: LoggedInViewProps) {
  return (
    <>
      <div className="text-white flex flex-col items-center">
        <div className="text-lg mb-4"></div>
        {!isTauri && <WebHamburgerMenuOptions />}
      </div>
      <div className="absolute bottom-0 left-0 w-full z-20">
        <div className="w-full bg-neutral-900/90 backdrop-blur border-t border-neutral-700 px-4 py-3 flex items-center justify-between">
          <div className="flex flex-col">
            <div
              className="text-white font-semibold leading-tight"
              onClick={() => setState("ready to login")}
            >
              Logged In
            </div>
            <div className="text-[11px] text-neutral-300 leading-tight text-left">
              v{version}
            </div>
          </div>
          <DAoCButton onClick={playNow} className="w-40 py-2 text-lg">
            Play Now
          </DAoCButton>
        </div>
      </div>
    </>
  );
}
