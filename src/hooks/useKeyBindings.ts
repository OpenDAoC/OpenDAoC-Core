import { useEffect, useState } from "react";
import { Config, KeyBindings } from "../models/config";

interface UseKeyBindingsParams {
  config: Config;
  setConfig: React.Dispatch<React.SetStateAction<Config>>;
  saveConfig: (conf: Config) => void;
}

export function useKeyBindings({
  config,
  setConfig,
  saveConfig,
}: UseKeyBindingsParams) {
  const [keyBindings, setKeyBindings] = useState<KeyBindings>({
    craft: "C",
    map: "M",
    journal: "J",
  });
  const [captureKeyFor, setCaptureKeyFor] = useState<string | null>(null);
  const [keyError, setKeyError] = useState<string>("");

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (!captureKeyFor) return;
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
      if (invalidKeys.includes(e.key)) return;

      const key = e.key.toUpperCase();
      const existingBinding = Object.entries(keyBindings).find(
        ([bindingKey, bindingValue]) =>
          bindingKey !== captureKeyFor && bindingValue === key,
      );

      if (existingBinding) {
        setKeyError(
          "Key '" +
            key +
            "' is already bound to " +
            existingBinding[0] +
            ". Press again to override.",
        );
        setTimeout(() => setKeyError(""), 3000);
        return;
      }

      const newBindings = { ...keyBindings, [captureKeyFor]: key };
      setKeyBindings(newBindings);
      setCaptureKeyFor(null);
      setKeyError("");

      const newConfig = { ...config, keyBindings: newBindings };
      setConfig(newConfig);
      saveConfig(newConfig);
    };

    if (captureKeyFor) {
      window.addEventListener("keydown", handleKeyDown);
      return () => window.removeEventListener("keydown", handleKeyDown);
    }
  }, [captureKeyFor, keyBindings, config, setConfig, saveConfig]);

  const startKeyCapture = (bindingName: string) => {
    setCaptureKeyFor(bindingName);
    setKeyError("");
  };

  const resetKeyBindings = () => {
    const defaultBindings: KeyBindings = { craft: "C", map: "M", journal: "J" };
    setKeyBindings(defaultBindings);
    const newConfig = { ...config, keyBindings: defaultBindings };
    setConfig(newConfig);
    saveConfig(newConfig);
  };

  const getKeyBindingDescription = (bindingName: string) => {
    const descriptions: Record<string, string> = {
      craft: "Open crafting interface",
      map: "Toggle map view",
      journal: "Open quest journal",
    };
    return descriptions[bindingName] || "";
  };

  const initKeyBindings = (bindings: KeyBindings) => {
    setKeyBindings(bindings);
  };

  return {
    keyBindings,
    captureKeyFor,
    keyError,
    startKeyCapture,
    resetKeyBindings,
    getKeyBindingDescription,
    initKeyBindings,
  };
}
