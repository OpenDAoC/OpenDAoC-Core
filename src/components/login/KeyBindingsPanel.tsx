import DAoCButton from "../../btui/components/DAoCButton";
import { KeyBindings } from "../../models/config";
import { LoginState } from "../../types/login";

interface KeyBindingsPanelProps {
  keyBindings: KeyBindings;
  captureKeyFor: string | null;
  startKeyCapture: (bindingName: string) => void;
  resetKeyBindings: () => void;
  getKeyBindingDescription: (bindingName: string) => string;
  setState: React.Dispatch<React.SetStateAction<LoginState>>;
}

function KeyBindingRow({
  label,
  description,
  currentKey,
  isCapturing,
  onCapture,
}: {
  label: string;
  description: string;
  currentKey: string;
  isCapturing: boolean;
  onCapture: () => void;
}) {
  return (
    <div className="flex items-center justify-between p-2 bg-neutral-700 rounded-lg border border-neutral-600">
      <div className="flex items-center space-x-4">
        <div className="text-left">
          <div className="text-white text-base font-semibold">{label}</div>
          <div className="text-neutral-300 text-xs">{description}</div>
        </div>
      </div>
      <button
        onClick={onCapture}
        className={
          "px-6 py-3 rounded-md text-white min-w-[100px] font-semibold transition-all duration-200 " +
          (isCapturing
            ? "bg-yellow-600 animate-pulse shadow-lg scale-105"
            : "bg-neutral-600 hover:bg-neutral-500 shadow-md hover:shadow-lg")
        }
      >
        {isCapturing ? "Press key..." : currentKey}
      </button>
    </div>
  );
}

export function KeyBindingsPanel({
  keyBindings,
  captureKeyFor,
  startKeyCapture,
  resetKeyBindings,
  getKeyBindingDescription,
  setState,
}: KeyBindingsPanelProps) {
  return (
    <div className="text-white flex flex-col items-center">
      <div className="bg-neutral-800 border border-neutral-600 rounded-lg p-6 w-[550px] shadow-lg">
        <div className="space-y-2 text-xs">
          <KeyBindingRow
            label="Craft"
            description={getKeyBindingDescription("craft")}
            currentKey={keyBindings.craft ?? ""}
            isCapturing={captureKeyFor === "craft"}
            onCapture={() => startKeyCapture("craft")}
          />
          <KeyBindingRow
            label="Map"
            description={getKeyBindingDescription("map")}
            currentKey={keyBindings.map ?? ""}
            isCapturing={captureKeyFor === "map"}
            onCapture={() => startKeyCapture("map")}
          />
          <KeyBindingRow
            label="Journal"
            description={getKeyBindingDescription("journal")}
            currentKey={keyBindings.journal ?? ""}
            isCapturing={captureKeyFor === "journal"}
            onCapture={() => startKeyCapture("journal")}
          />
        </div>

        <div className="mt-6 p-4 bg-neutral-900 rounded-lg border border-neutral-500">
          <div className="text-neutral-300 text-sm">
            <div className="font-semibold text-yellow-400 mb-2">Tips:</div>
            <ul className="space-y-1 text-xs">
              <li>
                Press <span className="bg-neutral-700 px-1 rounded">ESC</span>{" "}
                to cancel key capture
              </li>
              <li>Most letters and numbers work as hotkeys</li>
              <li>Modifier keys (Shift, Ctrl, Alt) are not supported</li>
              <li>Keys will warn if already in use by another binding</li>
            </ul>
          </div>
        </div>
      </div>

      <div className="mt-6 flex space-x-4">
        <DAoCButton onClick={() => setState("logged in")} className="w-32 py-2">
          Back
        </DAoCButton>
        <button
          onClick={resetKeyBindings}
          className="px-4 py-2 bg-red-600 hover:bg-red-700 text-white rounded-md transition-colors duration-200"
        >
          Reset to Defaults
        </button>
      </div>
    </div>
  );
}
