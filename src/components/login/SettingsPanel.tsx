import DAoCButton from "../../btui/components/DAoCButton";
import { open as openShell } from "@tauri-apps/plugin-shell";
import { Config } from "../../models/config";
import { LoginState } from "../../types/login";

interface SettingsPanelProps {
  config: Config;
  pathError: string;
  openSetGamePath: () => void;
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
}

export function SettingsPanel({
  config,
  pathError,
  openSetGamePath,
  setState,
}: SettingsPanelProps) {
  return (
    <div className="text-white flex flex-col items-center">
      <div className="text-lg text-white leading-none mb-4">Settings</div>
      <div
        className="w-[400px] text-right text-xs"
        onClick={() => openShell("https://blackthorn-daoc.com//")}
      >
        Download Blackthorn
      </div>
      <div
        className="text-left bg-neutral-800 border border-neutral-600 p-2 rounded-md w-[400px] cursor-pointer"
        onClick={openSetGamePath}
      >
        <div className="flex justify-between items-center">
          <div>
            <div className="text-neutral-200 text-xs">Game Path</div>
            <div>
              {config.gamePath ? config.gamePath : "Select a Game Path"}
            </div>
          </div>
          <div>
            <button className="bg-neutral-700 px-4 py-2 rounded-md">
              Edit
            </button>
          </div>
        </div>
      </div>
      {pathError && (
        <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
          <div>{pathError}</div>
        </div>
      )}
      <DAoCButton
        className="py-2 my-8 w-64 text-xl"
        onClick={() => setState("ready to login")}
        disabled={config.gamePath === undefined}
      >
        Continue
      </DAoCButton>
    </div>
  );
}
