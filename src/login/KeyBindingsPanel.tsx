import "../btui/shared.css";

import { CSSProperties, useEffect, useMemo, useState } from "react";
import { invoke } from "../runtime";
import {
  BTHeaderButton,
  BTSearchField,
  BTTextButton,
} from "../btui/design-system";
import { isCefInGame, isTauri } from "../http/http";
import { Config, KeyBindings } from "../models/config";
import {
  DEFAULT_KEY_BINDINGS,
  HOTKEY_ACTIONS,
  HOTKEY_ACTION_BY_ID,
  HotkeyActionId,
  isSingleKeyBinding,
  normalizeHotkeyBinding,
  normalizeKeyBindings,
} from "../hotkeys/hotkeyActions";

interface KeyBindingsPanelProps {
  keyBindings: KeyBindings;
  config: Config;
  error: string;
  setError: (error: string) => void;
  onConfigChange: (config: Config) => void;
  onKeyBindingsChange: (bindings: KeyBindings) => void;
  onSaveConfig: (config: Config) => void | Promise<void>;
  onBack: () => void;
  // Set when the panel is the whole content of a BTUIWindow: the window frame
  // supplies the close control, so the Back button and the modal dimmer that
  // the launcher needs both come off.
  inWindow?: boolean;
}

const SIZE = {
  Width: 900,
  Height: 650,
};

const CATEGORIES = ["Windows", "Tools", "Interface"] as const;

const MODIFIER_KEYS = new Set(["Shift", "Control", "Alt", "Meta"]);

function eventToBinding(event: KeyboardEvent): string {
  const parts: string[] = [];
  if (event.ctrlKey) parts.push("Ctrl");
  if (event.altKey) parts.push("Alt");
  if (event.shiftKey) parts.push("Shift");
  if (event.metaKey) parts.push("Meta");

  if (!MODIFIER_KEYS.has(event.key)) {
    parts.push(event.key.length === 1 ? event.key.toUpperCase() : event.key);
  }

  return normalizeHotkeyBinding(parts.join("+"));
}

function Keycap({ value, muted }: { value: string; muted?: boolean }) {
  if (!value) {
    return (
      <span className="bt-border inline-flex h-[32px] min-w-[42px] items-center justify-center justify-self-start bg-black/40 px-3 text-[13px] text-neutral-500">
        Unbound
      </span>
    );
  }

  return (
    <span
      className={`bt-border-strong ysabeauBold inline-flex min-h-[32px] min-w-[42px] items-center justify-center justify-self-start bg-black/60 px-3 text-[13px] ${
        muted ? "text-neutral-300" : "text-btgold"
      }`}
    >
      {value.split("+").join(" + ")}
    </span>
  );
}

export default function KeyBindingsPanel({
  keyBindings: initialKeyBindings,
  config,
  error,
  setError,
  onConfigChange,
  onKeyBindingsChange,
  onSaveConfig,
  onBack,
  inWindow = false,
}: KeyBindingsPanelProps) {
  const [keyBindings, setKeyBindings] = useState<KeyBindings>(
    normalizeKeyBindings(initialKeyBindings),
  );
  const [captureKeyFor, setCaptureKeyFor] = useState<HotkeyActionId | null>(
    null,
  );
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("Saved");
  const [debugEntries, setDebugEntries] = useState<
    { at: string; message: string; details?: unknown }[]
  >([]);

  useEffect(() => {
    setKeyBindings(normalizeKeyBindings(initialKeyBindings));
  }, [initialKeyBindings]);

  useEffect(() => {
    const readDebugEntries = () => {
      try {
        setDebugEntries(
          JSON.parse(localStorage.getItem("bt_hotkey_debug") || "[]").slice(-5),
        );
      } catch {
        setDebugEntries([]);
      }
    };

    readDebugEntries();
    window.addEventListener("bt-hotkey-debug", readDebugEntries);
    return () =>
      window.removeEventListener("bt-hotkey-debug", readDebugEntries);
  }, []);

  const saveBindings = (bindings: KeyBindings) => {
    const normalized = normalizeKeyBindings(bindings);
    setKeyBindings(normalized);
    onKeyBindingsChange(normalized);
    const newConfig = { ...config, keyBindings: normalized };
    onConfigChange(newConfig);
    setStatus("Saving...");
    void Promise.resolve(onSaveConfig(newConfig)).then(
      () => setStatus("Saved"),
      (err) => {
        console.warn("[KeyBindingsPanel] Failed to save bindings", err);
        setError("Could not save keybindings to config.json.");
        setStatus("Save failed");
      },
    );
  };

  const conflictByBinding = useMemo(() => {
    const conflicts = new Map<string, HotkeyActionId[]>();
    for (const action of HOTKEY_ACTIONS) {
      const binding = keyBindings[action.id];
      if (!binding) continue;
      const normalized = normalizeHotkeyBinding(binding);
      conflicts.set(normalized, [
        ...(conflicts.get(normalized) ?? []),
        action.id,
      ]);
    }
    return conflicts;
  }, [keyBindings]);

  useEffect(() => {
    if (!captureKeyFor) return;

    if (isCefInGame) {
      window.btuiHost?.setKeyboardCapture(true);
    } else if (isTauri) {
      invoke("set_btui_input_focus", { focused: true }).catch((err) => {
        console.warn("[KeyBindingsPanel] Failed to enable key capture", err);
      });
    }

    const handleKeyDown = (event: KeyboardEvent) => {
      event.preventDefault();
      event.stopPropagation();

      if (event.key === "Escape") {
        setCaptureKeyFor(null);
        setError("");
        setStatus("Cancelled");
        return;
      }

      if (event.key === "Backspace" || event.key === "Delete") {
        saveBindings({ ...keyBindings, [captureKeyFor]: "" });
        setCaptureKeyFor(null);
        setError("");
        return;
      }

      const binding = eventToBinding(event);
      if (!binding || MODIFIER_KEYS.has(event.key)) {
        setError("Press a letter, number, function key, or key combination.");
        return;
      }

      const existingAction = HOTKEY_ACTIONS.find(
        (action) =>
          action.id !== captureKeyFor &&
          normalizeHotkeyBinding(keyBindings[action.id] ?? "") === binding,
      );

      const nextBindings = { ...keyBindings };
      if (existingAction) {
        nextBindings[existingAction.id] = "";
        setError(
          `${binding} moved from ${existingAction.label} to ${
            HOTKEY_ACTION_BY_ID[captureKeyFor].label
          }.`,
        );
      } else {
        setError("");
      }

      nextBindings[captureKeyFor] = binding;
      saveBindings(nextBindings);
      setCaptureKeyFor(null);
    };

    window.addEventListener("keydown", handleKeyDown, true);
    return () => {
      window.removeEventListener("keydown", handleKeyDown, true);

      if (isCefInGame) {
        window.btuiHost?.setKeyboardCapture(false);
      } else if (isTauri) {
        invoke("set_btui_input_focus", { focused: false }).catch((err) => {
          console.warn("[KeyBindingsPanel] Failed to disable key capture", err);
        });
      }
    };
  }, [captureKeyFor, keyBindings, config]);

  const resetBinding = (actionId: HotkeyActionId) => {
    saveBindings({
      ...keyBindings,
      [actionId]: DEFAULT_KEY_BINDINGS[actionId],
    });
    setError("");
  };

  const clearBinding = (actionId: HotkeyActionId) => {
    saveBindings({ ...keyBindings, [actionId]: "" });
    setError("");
  };

  const resetCategory = (category: (typeof CATEGORIES)[number]) => {
    const nextBindings = { ...keyBindings };
    for (const action of HOTKEY_ACTIONS.filter(
      (a) => a.category === category,
    )) {
      nextBindings[action.id] = DEFAULT_KEY_BINDINGS[action.id];
    }
    saveBindings(nextBindings);
    setError("");
  };

  const resetAll = () => {
    saveBindings(DEFAULT_KEY_BINDINGS);
    setError("");
  };

  const filteredActions = HOTKEY_ACTIONS.filter((action) => {
    const needle = search.trim().toLowerCase();
    if (!needle) return true;
    return (
      action.label.toLowerCase().includes(needle) ||
      action.description.toLowerCase().includes(needle) ||
      action.category.toLowerCase().includes(needle)
    );
  });

  const frame = (
    <div
      className="ysabeau nine-slice-frame relative flex select-none flex-col text-neutral-100"
      style={
        {
          width: SIZE.Width,
          height: SIZE.Height,
          "--nine-slice-border": "8px",
        } as CSSProperties
      }
    >
      <div
        className="relative flex h-[34px] shrink-0 cursor-move items-center justify-between px-3"
        data-tauri-drag-region
      >
        <div className="relative z-10 flex items-center gap-2">
          {!inWindow && (
            <BTHeaderButton
              onMouseDown={(event) => event.stopPropagation()}
              onClick={onBack}
            >
              ← Back
            </BTHeaderButton>
          )}
        </div>
        <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
          <div className="ysabeauBold text-lg text-white outlineText">
            Keybindings
          </div>
        </div>
        <span className="relative z-10 mr-[30px] text-[13px] text-neutral-400">
          {status}
        </span>
      </div>

      <div className="bt-border-b flex shrink-0 items-center gap-3 px-3 pb-3 pt-1">
        <BTSearchField
          containerClassName="flex-1"
          placeholder="Search actions"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
        <BTTextButton className="w-[120px]" onClick={resetAll}>
          Reset All
        </BTTextButton>
      </div>

      <div className="bt-border-b shrink-0 bg-black/40 px-3 py-2 text-[13px] text-neutral-300">
        Single-key global bindings like Q can fire while the game has focus. Use
        them deliberately; Ctrl, Alt, or Shift combinations are safer for
        actions you do not want to trigger during normal play.
      </div>

      {(error || captureKeyFor) && (
        <div className="bt-border-b shrink-0 px-3 py-2 text-[13px]">
          {captureKeyFor && (
            <span className="text-btgold">
              Press a key for {HOTKEY_ACTION_BY_ID[captureKeyFor].label}. Esc
              cancels, Backspace clears.
            </span>
          )}
          {error && (
            <span
              className={captureKeyFor ? "ml-3 text-red-300" : "text-red-300"}
            >
              {error}
            </span>
          )}
        </div>
      )}

      <div className="min-h-0 flex-1 overflow-y-auto px-3 py-3">
        {CATEGORIES.map((category) => {
          const actions = filteredActions.filter(
            (action) => action.category === category,
          );
          if (actions.length === 0) return null;

          return (
            <section key={category} className="mb-4">
              <div className="mb-2 flex items-center justify-between">
                <div className="ysabeauBold text-base text-btgold">
                  {category}
                </div>
                <BTHeaderButton onClick={() => resetCategory(category)}>
                  Reset category
                </BTHeaderButton>
              </div>

              <div className="bt-border">
                {actions.map((action) => {
                  const binding = normalizeHotkeyBinding(
                    keyBindings[action.id] ?? "",
                  );
                  const defaultBinding = DEFAULT_KEY_BINDINGS[action.id];
                  const changed = binding !== defaultBinding;
                  const conflicts =
                    binding &&
                    (conflictByBinding.get(binding)?.length ?? 0) > 1;
                  const singleGlobal = binding && isSingleKeyBinding(binding);

                  return (
                    <div
                      key={action.id}
                      className={`bt-border-b grid grid-cols-[minmax(0,1fr)_120px_316px] items-center gap-4 px-3 py-2 last:border-b-0 ${
                        captureKeyFor === action.id
                          ? "bg-black/70"
                          : "bg-black/40"
                      }`}
                    >
                      <div className="min-w-0">
                        <div className="flex items-center gap-2">
                          <span className="ysabeauBold text-sm text-neutral-100">
                            {action.label}
                          </span>
                          {singleGlobal && (
                            <span className="bt-border bg-black/50 px-2 py-[1px] text-[13px] text-btgold">
                              Global single key
                            </span>
                          )}
                          {conflicts && (
                            <span className="bt-border bg-black/50 px-2 py-[1px] text-[13px] text-red-300">
                              Conflict
                            </span>
                          )}
                        </div>
                        <div className="mt-1 truncate text-left text-sm text-neutral-400">
                          {action.description}
                        </div>
                      </div>

                      <Keycap
                        value={
                          captureKeyFor === action.id ? "Listening..." : binding
                        }
                        muted={captureKeyFor !== action.id && !binding}
                      />

                      <div className="flex justify-end gap-2">
                        <BTTextButton
                          className="w-[100px]"
                          onClick={() => {
                            setCaptureKeyFor(action.id);
                            setStatus("Listening");
                            setError("");
                          }}
                        >
                          Edit
                        </BTTextButton>
                        <BTTextButton
                          className="w-[100px]"
                          onClick={() => clearBinding(action.id)}
                        >
                          Clear
                        </BTTextButton>
                        <BTTextButton
                          className="w-[100px]"
                          disabled={!changed}
                          onClick={() => resetBinding(action.id)}
                        >
                          Default
                        </BTTextButton>
                      </div>
                    </div>
                  );
                })}
              </div>
            </section>
          );
        })}
      </div>

      <div className="shrink-0 border-t border-neutral-800 px-3 py-2 text-[13px] text-neutral-400">
        <div>
          Changes save immediately. Empty bindings are ignored at runtime.
        </div>
        {debugEntries.length > 0 && (
          <div className="mt-1 truncate text-[13px] text-neutral-500">
            Debug: {debugEntries.map((entry) => entry.message).join(" | ")}
          </div>
        )}
      </div>
    </div>
  );

  if (inWindow) return frame;

  return (
    <div className="relative z-20 flex h-screen w-screen items-center justify-center">
      {frame}
    </div>
  );
}
