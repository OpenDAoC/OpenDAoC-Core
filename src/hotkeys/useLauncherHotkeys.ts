import { useEffect, useMemo, useRef } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { isTauri } from "../http/http";
import type { KeyBindings } from "../models/config";
import {
  bindingToTauriShortcut,
  HOTKEY_ACTIONS,
  normalizeHotkeyBinding,
  normalizeKeyBindings,
  recordHotkeyDebug,
  runHotkeyAction,
  type HotkeyActionId,
} from "./hotkeyActions";

function isEditableTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;

  return Boolean(
    target.closest(
      "input, textarea, select, [contenteditable='true'], [contenteditable='']",
    ),
  );
}

function eventToBinding(event: KeyboardEvent): string {
  const parts: string[] = [];
  if (event.ctrlKey) parts.push("Ctrl");
  if (event.altKey) parts.push("Alt");
  if (event.shiftKey) parts.push("Shift");
  if (event.metaKey) parts.push("Meta");

  const modifierKeys = new Set(["Control", "Alt", "Shift", "Meta"]);
  if (!modifierKeys.has(event.key)) {
    parts.push(event.key.length === 1 ? event.key.toUpperCase() : event.key);
  }

  return normalizeHotkeyBinding(parts.join("+"));
}

function buildBindingLookup(
  bindings: KeyBindings,
): Map<string, HotkeyActionId> {
  const lookup = new Map<string, HotkeyActionId>();
  for (const action of HOTKEY_ACTIONS) {
    const binding = bindings[action.id];
    if (!binding) continue;
    lookup.set(normalizeHotkeyBinding(binding), action.id);
  }
  return lookup;
}

function isSinglePhysicalKey(binding: string): boolean {
  return /^[A-Z0-9]$/.test(normalizeHotkeyBinding(binding));
}

export function useLauncherHotkeys(bindings: KeyBindings, enabled = true) {
  const normalizedBindings = useMemo(
    () => normalizeKeyBindings(bindings),
    [bindings],
  );
  const lookup = useMemo(
    () => buildBindingLookup(normalizedBindings),
    [normalizedBindings],
  );
  const lookupRef = useRef(lookup);

  useEffect(() => {
    lookupRef.current = lookup;
    recordHotkeyDebug("lookup updated", {
      bindings: Array.from(lookup.entries()),
    });
  }, [lookup]);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!enabled) return;
      if (isTauri) return;
      if (event.repeat || isEditableTarget(event.target)) return;

      const actionId = lookupRef.current.get(eventToBinding(event));
      if (!actionId) return;

      event.preventDefault();
      recordHotkeyDebug("browser fallback triggered", {
        binding: eventToBinding(event),
        actionId,
      });
      void runHotkeyAction(actionId);
    };

    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [enabled]);

  useEffect(() => {
    recordHotkeyDebug("runtime state changed", { enabled, isTauri });
    if (!enabled) return;
    if (!isTauri) return;

    let cancelled = false;
    let registeredShortcuts: string[] = [];

    const registerShortcuts = async () => {
      const { register, unregister } = await import(
        "@tauri-apps/plugin-global-shortcut"
      );

      const shortcutEntries = HOTKEY_ACTIONS.flatMap((action) => {
        const binding = normalizedBindings[action.id];
        if (!binding) return [];
        return [
          {
            actionId: action.id,
            binding: normalizeHotkeyBinding(binding),
            shortcut: bindingToTauriShortcut(binding),
          },
        ];
      });

      recordHotkeyDebug("registering shortcuts", shortcutEntries);
      if (shortcutEntries.length === 0) return;

      const runtimeBindings = Object.fromEntries(
        shortcutEntries
          .filter((entry) => isSinglePhysicalKey(entry.binding))
          .map((entry) => [entry.binding, entry.actionId]),
      );
      await invoke("set_runtime_hotkeys", { bindings: runtimeBindings });
      recordHotkeyDebug("registered runtime hotkeys", runtimeBindings);

      const shortcutToAction = new Map<string, HotkeyActionId>();

      for (const entry of shortcutEntries) {
        if (isSinglePhysicalKey(entry.binding)) {
          recordHotkeyDebug("single key routed to runtime hook", entry);
          continue;
        }

        if (registeredShortcuts.includes(entry.shortcut)) {
          recordHotkeyDebug("skipping duplicate shortcut", entry);
          continue;
        }

        try {
          await register(entry.shortcut, (event) => {
            recordHotkeyDebug("global shortcut event", event);
            if (event.state !== "Pressed") return;

            const shortcut = normalizeHotkeyBinding(
              event.shortcut.split("CommandOrControl").join("Ctrl"),
            );
            const actionId =
              shortcutToAction.get(event.shortcut) ??
              shortcutToAction.get(shortcut) ??
              lookupRef.current.get(shortcut);

            if (actionId) {
              recordHotkeyDebug("global shortcut triggered", {
                eventShortcut: event.shortcut,
                normalizedShortcut: shortcut,
                actionId,
              });
              void runHotkeyAction(actionId);
            } else {
              recordHotkeyDebug("global shortcut had no action", {
                eventShortcut: event.shortcut,
                normalizedShortcut: shortcut,
              });
            }
          });

          shortcutToAction.set(entry.shortcut, entry.actionId);
          shortcutToAction.set(entry.binding, entry.actionId);
          registeredShortcuts.push(entry.shortcut);
          recordHotkeyDebug("registered shortcut", entry);
        } catch (error) {
          recordHotkeyDebug("failed to register shortcut", {
            ...entry,
            error: String(error),
          });
        }
      }

      if (cancelled) {
        await unregister(registeredShortcuts).catch(() => {});
        return;
      }
    };

    registerShortcuts().catch((error) => {
      recordHotkeyDebug("failed to register global shortcuts", String(error));
    });

    return () => {
      cancelled = true;
      void invoke("set_runtime_hotkeys", { bindings: {} }).catch((error) => {
        recordHotkeyDebug("failed to clear runtime hotkeys", String(error));
      });
      if (registeredShortcuts.length === 0) return;

      recordHotkeyDebug("unregistering shortcuts", registeredShortcuts);
      import("@tauri-apps/plugin-global-shortcut")
        .then(({ unregister }) => unregister(registeredShortcuts))
        .catch((error) => {
          recordHotkeyDebug(
            "failed to unregister global shortcuts",
            String(error),
          );
        });
    };
  }, [enabled, normalizedBindings]);

  useEffect(() => {
    if (!enabled || !isTauri) return;

    let unlisten: (() => void) | undefined;

    const setup = async () => {
      unlisten = await listen<string>("bt-runtime-hotkey", (event) => {
        const actionId = event.payload as HotkeyActionId;
        recordHotkeyDebug("runtime hotkey event", { actionId });
        void runHotkeyAction(actionId);
      });
    };

    setup().catch((error) => {
      recordHotkeyDebug("failed to subscribe runtime hotkeys", String(error));
    });

    return () => {
      unlisten?.();
    };
  }, [enabled]);
}
