import { useEffect, useMemo, useState } from "react";
import DAoCButton from "../btui/components/DAoCButton";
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
  onSaveConfig: (config: Config) => void;
  onBack: () => void;
}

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
      <span className="inline-flex h-[28px] min-w-[82px] items-center justify-center border border-neutral-700 bg-black/40 px-3 text-[11px] uppercase text-neutral-500">
        Unbound
      </span>
    );
  }

  return (
    <span
      className={`inline-flex min-h-[28px] min-w-[82px] items-center justify-center border px-3 text-[11px] font-semibold uppercase shadow-[inset_0_1px_0_rgba(255,255,255,0.18)] ${
        muted
          ? "border-neutral-600 bg-neutral-800 text-neutral-300"
          : "border-amber-500/50 bg-[#1f1a11] text-amber-200"
      }`}
    >
      {value.split("+").join(" + ")}
    </span>
  );
}

async function startWindowDrag(event: React.MouseEvent<HTMLElement>) {
  if (event.button !== 0) return;
  if (
    event.target instanceof HTMLElement &&
    event.target.closest("button, input, textarea, select, [contenteditable]")
  ) {
    return;
  }

  event.preventDefault();

  try {
    const { getCurrentWebviewWindow } = await import(
      "@tauri-apps/api/webviewWindow"
    );
    await getCurrentWebviewWindow().startDragging();
  } catch {
    // Browser/login usage does not have a Tauri window to drag.
  }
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
    onSaveConfig(newConfig);
    setStatus("Saved");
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
    return () => window.removeEventListener("keydown", handleKeyDown, true);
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

  return (
    <div className="relative z-20 flex h-screen w-screen items-center justify-center text-white">
      <div className="absolute inset-0 bg-black/55" />
      <div className="relative flex h-[650px] w-[900px] flex-col border border-[#7a6841] bg-[#12100c]/95 shadow-2xl">
        <div className="h-[3px] bg-gradient-to-r from-transparent via-amber-400/70 to-transparent" />
        <div
          className="flex cursor-move items-center justify-between border-b border-[#3d3524] px-5 py-4"
          data-tauri-drag-region
          onMouseDown={startWindowDrag}
        >
          <div>
            <div className="text-[22px] font-semibold text-amber-100">
              Keybindings
            </div>
            <div className="text-xs text-neutral-400">
              Bind launcher actions to global hotkeys for in-game access.
            </div>
          </div>
          <div className="flex items-center gap-3">
            <span className="text-xs text-emerald-300">{status}</span>
            <button
              className="h-8 w-8 border border-neutral-600 bg-black/30 text-neutral-200 hover:border-amber-400 hover:text-amber-100"
              onMouseDown={(event) => event.stopPropagation()}
              onClick={onBack}
              aria-label="Close keybindings"
            >
              X
            </button>
          </div>
        </div>

        <div className="flex items-center gap-3 border-b border-[#2c271b] px-5 py-3">
          <input
            className="h-9 flex-1 border border-neutral-700 bg-black/40 px-3 text-sm text-white outline-none focus:border-amber-400"
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Search actions"
          />
          <button
            className="h-9 border border-neutral-700 bg-black/30 px-3 text-xs text-neutral-200 hover:border-amber-400 hover:text-amber-100"
            onClick={resetAll}
          >
            Reset All
          </button>
        </div>

        <div className="border-b border-[#2c271b] bg-amber-950/20 px-5 py-3 text-xs text-amber-100">
          Single-key global bindings like Q can fire while the game has focus.
          Use them deliberately; Ctrl, Alt, or Shift combinations are safer for
          actions you do not want to trigger during normal play.
        </div>

        {(error || captureKeyFor) && (
          <div className="border-b border-[#2c271b] px-5 py-2 text-xs">
            {captureKeyFor && (
              <span className="text-amber-200">
                Press a key for {HOTKEY_ACTION_BY_ID[captureKeyFor].label}. Esc
                cancels, Backspace clears.
              </span>
            )}
            {error && (
              <span
                className={
                  captureKeyFor ? "ml-3 text-yellow-300" : "text-yellow-300"
                }
              >
                {error}
              </span>
            )}
          </div>
        )}

        <div className="min-h-0 flex-1 overflow-y-auto px-5 py-4">
          {CATEGORIES.map((category) => {
            const actions = filteredActions.filter(
              (action) => action.category === category,
            );
            if (actions.length === 0) return null;

            return (
              <section key={category} className="mb-5">
                <div className="mb-2 flex items-center justify-between">
                  <div className="text-xs font-semibold uppercase tracking-wider text-amber-300">
                    {category}
                  </div>
                  <button
                    className="text-xs text-neutral-400 hover:text-amber-200"
                    onClick={() => resetCategory(category)}
                  >
                    Reset category
                  </button>
                </div>

                <div className="border border-[#332d20]">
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
                        className={`grid grid-cols-[minmax(0,1fr)_120px_190px] items-center gap-4 border-b border-[#2c271b] px-4 py-3 last:border-b-0 ${
                          captureKeyFor === action.id
                            ? "bg-amber-950/35"
                            : "bg-black/20"
                        }`}
                      >
                        <div className="min-w-0">
                          <div className="flex items-center gap-2">
                            <span className="font-semibold text-neutral-100">
                              {action.label}
                            </span>
                            {singleGlobal && (
                              <span className="border border-amber-700/50 bg-amber-950/50 px-2 py-[1px] text-[10px] uppercase text-amber-200">
                                Global single key
                              </span>
                            )}
                            {conflicts && (
                              <span className="border border-red-700/60 bg-red-950/50 px-2 py-[1px] text-[10px] uppercase text-red-200">
                                Conflict
                              </span>
                            )}
                          </div>
                          <div className="mt-1 truncate text-xs text-neutral-400">
                            {action.description}
                          </div>
                        </div>

                        <Keycap
                          value={
                            captureKeyFor === action.id
                              ? "Listening..."
                              : binding
                          }
                          muted={captureKeyFor !== action.id && !binding}
                        />

                        <div className="flex justify-end gap-2">
                          <button
                            className="h-8 border border-neutral-700 bg-neutral-900 px-3 text-xs text-neutral-100 hover:border-amber-400 hover:text-amber-100"
                            onClick={() => {
                              setCaptureKeyFor(action.id);
                              setStatus("Listening");
                              setError("");
                            }}
                          >
                            Edit
                          </button>
                          <button
                            className="h-8 border border-neutral-700 bg-neutral-900 px-3 text-xs text-neutral-300 hover:border-amber-400 hover:text-amber-100"
                            onClick={() => clearBinding(action.id)}
                          >
                            Clear
                          </button>
                          <button
                            className="h-8 border border-neutral-700 bg-neutral-900 px-3 text-xs text-neutral-300 hover:border-amber-400 hover:text-amber-100 disabled:cursor-not-allowed disabled:opacity-35"
                            disabled={!changed}
                            onClick={() => resetBinding(action.id)}
                          >
                            Default
                          </button>
                        </div>
                      </div>
                    );
                  })}
                </div>
              </section>
            );
          })}
        </div>

        <div className="flex items-center justify-between border-t border-[#3d3524] px-5 py-4">
          <div className="min-w-0 text-xs text-neutral-400">
            <div>
              Changes save immediately. Empty bindings are ignored at runtime.
            </div>
            {debugEntries.length > 0 && (
              <div className="mt-1 max-w-[620px] truncate text-[11px] text-neutral-500">
                Debug: {debugEntries.map((entry) => entry.message).join(" | ")}
              </div>
            )}
          </div>
          <DAoCButton onClick={onBack} className="w-32 py-2">
            Back
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}
