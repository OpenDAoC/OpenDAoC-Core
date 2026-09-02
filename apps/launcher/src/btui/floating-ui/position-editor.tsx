import {
  useEffect,
  useState,
  type PointerEvent as ReactPointerEvent,
} from "react";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCefInGame, isTauri } from "../../http/http";
import { getCefSurfaceGeometry } from "../runtime/cefSurfaceGeometry";
import {
  hideCurrentBTUIWindow,
  setCurrentBTUIWindowPosition,
} from "../runtime/windowControl";
import { useBTStore } from "../hooks/useBTStore";
import {
  FLOATING_UI_STORE_KEYS,
  getFloatingUiFontFamilyCss,
  normalizeFloatingUiAppearanceMap,
  readFloatingUiPosition,
  writeFloatingUiPosition,
  type FloatingUiAppearanceKey,
  type FloatingUiAppearanceMap,
} from "./settings";

const BUTTON_CLASS =
  "border border-white/25 bg-neutral-900/90 px-3 py-1.5 text-[10px] font-bold uppercase tracking-[0.08em] text-neutral-100 transition-colors hover:border-white/50 hover:bg-neutral-800 hover:text-white disabled:cursor-wait disabled:opacity-50";

/** One row per line of the sample, drawn in the player's own colours and fonts
 *  so what is being placed looks like what will appear there. */
const SAMPLE_MESSAGES: { key: FloatingUiAppearanceKey; text: string }[] = [
  { key: "damageDone", text: "123" },
  { key: "healingDone", text: "+245" },
  { key: "damageTaken", text: "87" },
  { key: "spellImmune", text: "IMMUNE" },
];

function SampleMessage({
  appearance,
  messageKey,
  text,
}: {
  appearance: FloatingUiAppearanceMap;
  messageKey: FloatingUiAppearanceKey;
  text: string;
}) {
  const settings = appearance[messageKey];
  return (
    <div
      className="whitespace-nowrap leading-none"
      style={{
        color: settings.fontColor,
        fontSize: `${settings.fontSize}px`,
        fontFamily: getFloatingUiFontFamilyCss(settings.fontFamily),
        fontWeight: settings.bold ? 700 : undefined,
        textShadow:
          "2px -1px 2px rgba(0, 0, 0, 0.72), 0 0 5px rgba(0, 0, 0, 0.46)",
      }}
    >
      {text}
    </div>
  );
}

/**
 * A stand-in for the floating combat text, the size of the real thing, that the
 * player drags to where they want it.
 *
 * The text itself is click-through — a glyph over the game may never swallow a
 * click meant for it — so it cannot be dragged, and this is what is dragged
 * instead. In game it is a surface of its own, dragged across the game screen
 * and read back from the geometry the host publishes into it; on the desktop it
 * is a launcher window dragged across the desktop, whose screen position is the
 * game's position for a client running full screen. Either way the position is
 * saved to config.json and published to the shared store, which is what moves
 * the floating text while the player is looking at it.
 */
export default function FloatingUiPositionEditor() {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const storedAppearance = useBTStore(
    (state) => state[FLOATING_UI_STORE_KEYS.appearance],
  );
  const appearance = normalizeFloatingUiAppearanceMap(
    storedAppearance as Partial<FloatingUiAppearanceMap> | undefined,
  );

  // The box has to start where the text currently is, or the player is placing
  // it from somewhere it never was. It is put there again every time the window
  // is shown rather than only when the page loads: in game the surface is
  // created once and hidden between visits, and a drag that was abandoned
  // instead of saved must not be what the next visit starts from.
  useEffect(() => {
    if (!isCefInGame && !isTauri) return;

    const applySavedPosition = () => {
      const saved = readFloatingUiPosition();
      if (isCefInGame) {
        setCurrentBTUIWindowPosition(saved.x, saved.y);
        return;
      }
      void invoke("set_current_window_position", saved).catch((error) =>
        console.warn(
          "[FloatingUiPositionEditor] Failed to place the window",
          error,
        ),
      );
    };

    applySavedPosition();
    const onVisibilityChanged = (event: Event) => {
      if ((event as CustomEvent<{ visible?: boolean }>).detail?.visible) {
        // Hiding an in-game surface leaves the page running, so a visit starts
        // on whatever the last one finished with unless it is cleared here.
        setSaving(false);
        setError("");
        applySavedPosition();
      }
    };
    window.addEventListener(
      "btui-window-visibility-changed",
      onVisibilityChanged,
    );
    return () =>
      window.removeEventListener(
        "btui-window-visibility-changed",
        onVisibilityChanged,
      );
  }, []);

  // The two hosts are dragged in opposite directions. A CEF surface is dragged
  // by telling the bridge a drag has started, since there is no window for a
  // window manager to move; a launcher window is dragged by Electron itself
  // through the CSS app-region contract `data-tauri-drag-region` carries, and
  // its startDragging is deliberately a no-op — asking that way moved nothing.
  const dragProps = isCefInGame
    ? {
        onPointerDown: (event: ReactPointerEvent<HTMLElement>) => {
          if (
            event.button !== 0 ||
            (event.target as HTMLElement).closest("button")
          ) {
            return;
          }

          event.preventDefault();
          void getCurrentWebviewWindow()
            .startDragging()
            .catch((dragError) => {
              console.error(
                "[FloatingUiPositionEditor] Failed to start native drag",
                dragError,
              );
            });
        },
      }
    : { "data-tauri-drag-region": true };

  // In game the page only ever sees its own client coordinates; where the
  // surface it is painted into sits on the game screen is something the host
  // publishes in, and it is those coordinates the floating text is placed by.
  const readPosition = async (): Promise<{ x: number; y: number }> => {
    if (isCefInGame) {
      const geometry = getCefSurfaceGeometry();
      if (!geometry) {
        throw new Error(
          "The CEF host has not published this surface's position yet.",
        );
      }
      return { x: geometry.x, y: geometry.y };
    }

    const editorWindow = getCurrentWebviewWindow();
    // Electron BrowserWindow coordinates are already logical desktop
    // coordinates, matching setPosition(). Dividing them by the display
    // scale factor saves a different position on high-DPI monitors.
    return editorWindow.outerPosition();
  };

  const save = async () => {
    if (saving) return;
    setSaving(true);
    setError("");
    try {
      const { x, y } = await readPosition();
      // The store moves the floating text now; config.json is what it comes
      // back to on the next login.
      const saved = writeFloatingUiPosition({ x, y });
      await invoke("save_floating_ui_position", { x: saved.x, y: saved.y });
      // Saving is the whole point of this window, so it sees itself out.
      if (isCefInGame) {
        await hideCurrentBTUIWindow();
      } else {
        await getCurrentWebviewWindow().close();
      }
    } catch (saveError) {
      console.error(
        "[FloatingUiPositionEditor] Failed to save position",
        saveError,
      );
      setError("The position could not be saved.");
    } finally {
      // In game this window is only hidden, never closed, and the same page is
      // what the next visit shows: left set, the button comes back disabled and
      // reading "Saving", with no way to save or dismiss the box again.
      setSaving(false);
    }
  };

  /**
   * Put the box on the screen's horizontal centre, leaving its height alone.
   *
   * Centring by eye is the one placement a drag cannot do well, and combat text
   * over the character is where most of it belongs. The arithmetic is the same
   * on both sides — half of what is left of the screen once the box is taken
   * out of it — but the screen differs: in game it is the viewport the host
   * publishes alongside this surface's own geometry, and on the desktop it is
   * the display the launcher window is on.
   */
  const snapToCenterX = async () => {
    setError("");
    if (isCefInGame) {
      const geometry = getCefSurfaceGeometry();
      if (!geometry || geometry.viewportWidth <= 0) {
        setError("The game screen's width is not known yet.");
        return;
      }
      setCurrentBTUIWindowPosition(
        Math.round((geometry.viewportWidth - geometry.width) / 2),
        geometry.y,
      );
      return;
    }

    try {
      const { y } = await readPosition();
      await invoke("set_current_window_position", {
        x: Math.round((window.screen.width - window.outerWidth) / 2),
        y: Math.round(y),
      });
    } catch (centerError) {
      console.error(
        "[FloatingUiPositionEditor] Failed to centre the window",
        centerError,
      );
      setError("The box could not be centred.");
    }
  };

  // A way out that is not saving, for a drag the player has thought better of.
  // Without one the only button here commits, and a box that cannot be
  // dismissed sits over the game.
  const cancel = async () => {
    const saved = readFloatingUiPosition();
    if (isCefInGame) {
      setCurrentBTUIWindowPosition(saved.x, saved.y);
      await hideCurrentBTUIWindow();
      return;
    }
    await getCurrentWebviewWindow().close();
  };

  return (
    <main className="relative h-screen w-screen select-none overflow-hidden bg-transparent text-neutral-100">
      <div
        className="absolute inset-0 flex cursor-move flex-col items-center justify-center border border-neutral-400/60 bg-neutral-950/85 shadow-[inset_0_0_0_1px_rgba(255,255,255,0.08),0_0_24px_rgba(0,0,0,0.55)]"
        {...dragProps}
      >
        <div className="pointer-events-none absolute inset-3 border border-dashed border-white/15" />
        {/* The label shares the top edge with the buttons rather than being
            centred under them, which three of them are wide enough to reach. */}
        <div className="pointer-events-none absolute left-3 top-3 text-[10px] uppercase leading-6 tracking-[0.18em] text-neutral-400">
          Floating text
        </div>
        <div className="relative flex flex-col items-center gap-1 text-center font-semibold">
          {SAMPLE_MESSAGES.map((message) => (
            <SampleMessage
              key={message.key}
              appearance={appearance}
              messageKey={message.key}
              text={message.text}
            />
          ))}
        </div>
        <div className="pointer-events-none absolute bottom-3 left-0 right-0 text-center text-[11px] text-neutral-400">
          {error || "Drag this box where you want combat text to appear."}
        </div>
        <div className="absolute right-3 top-3 flex items-center gap-2">
          <button
            type="button"
            onPointerDown={(event) => event.stopPropagation()}
            onClick={(event) => {
              event.stopPropagation();
              void snapToCenterX();
            }}
            className={BUTTON_CLASS}
          >
            Snap to X Center
          </button>
          <button
            type="button"
            onPointerDown={(event) => event.stopPropagation()}
            onClick={(event) => {
              event.stopPropagation();
              void cancel();
            }}
            className={BUTTON_CLASS}
          >
            Cancel
          </button>
          <button
            type="button"
            disabled={saving}
            onPointerDown={(event) => event.stopPropagation()}
            onClick={(event) => {
              event.stopPropagation();
              void save();
            }}
            className={BUTTON_CLASS}
          >
            {saving ? "Saving" : "Save"}
          </button>
        </div>
      </div>
    </main>
  );
}
