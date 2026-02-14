import { useEffect, useState } from "react";
import DAoCButton from "../btui/components/DAoCButton";
import { Config, KeyBindings } from "../models/config";

interface KeyBindingsPanelProps {
  keyBindings: KeyBindings;
  config: Config;
  error: string;
  setError: (error: string) => void;
  onConfigChange: (config: Config) => void;
  onSaveConfig: (config: Config) => void;
  onBack: () => void;
}

export default function KeyBindingsPanel({
  keyBindings: initialKeyBindings,
  config,
  error,
  setError,
  onConfigChange,
  onSaveConfig,
  onBack,
}: KeyBindingsPanelProps) {
  const [keyBindings, setKeyBindings] =
    useState<KeyBindings>(initialKeyBindings);
  const [captureKeyFor, setCaptureKeyFor] = useState<string | null>(null);

  useEffect(() => {
    setKeyBindings(initialKeyBindings);
  }, [initialKeyBindings]);

  // Key capture functionality
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (captureKeyFor) {
        e.preventDefault();

        if (e.key === "Escape") {
          setCaptureKeyFor(null);
          return;
        }

        const invalidKeys = [
          "Shift",
          "Control",
          "Alt",
          "Meta",
          "Tab",
          "Enter",
          "Backspace",
          "Delete",
        ];
        if (invalidKeys.includes(e.key)) {
          return;
        }

        const key = e.key.toUpperCase();

        const existingBinding = Object.entries(keyBindings).find(
          ([bindingKey, bindingValue]) =>
            bindingKey !== captureKeyFor && bindingValue === key,
        );

        if (existingBinding) {
          setError(
            `Key '${key}' is already bound to ${existingBinding[0]}. Press again to override.`,
          );
          setTimeout(() => setError(""), 3000);
          return;
        }

        const newBindings = { ...keyBindings, [captureKeyFor]: key };
        setKeyBindings(newBindings);
        setCaptureKeyFor(null);
        setError("");

        const newConfig = { ...config, keyBindings: newBindings };
        onConfigChange(newConfig);
        onSaveConfig(newConfig);
      }
    };

    if (captureKeyFor) {
      window.addEventListener("keydown", handleKeyDown);
      return () => window.removeEventListener("keydown", handleKeyDown);
    }
  }, [
    captureKeyFor,
    keyBindings,
    config,
    onConfigChange,
    onSaveConfig,
    setError,
  ]);

  const startKeyCapture = (bindingName: string) => {
    setCaptureKeyFor(bindingName);
    setError("");
  };

  const resetKeyBindings = () => {
    const defaultBindings: KeyBindings = { craft: "C", map: "M", journal: "J" };
    setKeyBindings(defaultBindings);
    const newConfig = { ...config, keyBindings: defaultBindings };
    onConfigChange(newConfig);
    onSaveConfig(newConfig);
  };

  const getKeyBindingDescription = (bindingName: string) => {
    const descriptions: Record<string, string> = {
      craft: "Open crafting interface",
      map: "Toggle map view",
      journal: "Open quest journal",
    };
    return descriptions[bindingName] || "";
  };

  const renderKeyBinding = (name: string, label: string) => (
    <div className="flex items-center justify-between p-2 bg-neutral-700 rounded-lg border border-neutral-600">
      <div className="flex items-center space-x-4">
        <div className="text-left">
          <div className="text-white text-base font-semibold">{label}</div>
          <div className="text-neutral-300 text-xs">
            {getKeyBindingDescription(name)}
          </div>
        </div>
      </div>
      <button
        onClick={() => startKeyCapture(name)}
        className={`px-6 py-3 rounded-md text-white min-w-[100px] font-semibold transition-all duration-200 ${
          captureKeyFor === name
            ? "bg-yellow-600 animate-pulse shadow-lg scale-105"
            : "bg-neutral-600 hover:bg-neutral-500 shadow-md hover:shadow-lg"
        }`}
      >
        {captureKeyFor === name
          ? "Press key..."
          : keyBindings[name as keyof KeyBindings]}
      </button>
    </div>
  );

  return (
    <div className="text-white flex flex-col items-center">
      <div className="bg-neutral-800 border border-neutral-600 rounded-lg p-6 w-[550px] shadow-lg">
        <div className="space-y-2 text-xs">
          {renderKeyBinding("craft", "Craft")}
          {renderKeyBinding("map", "Map")}
          {renderKeyBinding("journal", "Journal")}
        </div>

        <div className="mt-6 p-4 bg-neutral-900 rounded-lg border border-neutral-500">
          <div className="text-neutral-300 text-sm">
            <div className="font-semibold text-yellow-400 mb-2">Tips:</div>
            <ul className="space-y-1 text-xs">
              <li>
                • Press <span className="bg-neutral-700 px-1 rounded">ESC</span>{" "}
                to cancel key capture
              </li>
              <li>• Most letters and numbers work as hotkeys</li>
              <li>• Modifier keys (Shift, Ctrl, Alt) are not supported</li>
              <li>• Keys will warn if already in use by another binding</li>
            </ul>
          </div>
        </div>
      </div>

      <div className="mt-6 flex space-x-4">
        <DAoCButton onClick={onBack} className="w-32 py-2">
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
