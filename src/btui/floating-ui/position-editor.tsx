import { useState, type PointerEvent as ReactPointerEvent } from "react";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";

export default function FloatingUiPositionEditor() {
  const [saving, setSaving] = useState(false);

  const beginDrag = (event: ReactPointerEvent<HTMLElement>) => {
    if (event.button !== 0 || (event.target as HTMLElement).closest("button")) {
      return;
    }

    event.preventDefault();
    void getCurrentWebviewWindow()
      .startDragging()
      .catch((error) => {
        console.error(
          "[FloatingUiPositionEditor] Failed to start native drag",
          error,
        );
      });
  };

  const save = async () => {
    if (saving) return;
    setSaving(true);
    try {
      const window = getCurrentWebviewWindow();
      const [position, scaleFactor] = await Promise.all([
        window.outerPosition(),
        window.scaleFactor(),
      ]);
      const x = position.x / scaleFactor;
      const y = position.y / scaleFactor;
      await invoke("save_floating_ui_position", { x, y });
      // Saving is the whole point of this window, so it sees itself out. The
      // settings window it was opened from re-reads config.json when it is
      // next shown, which is how the new position gets back there.
      await window.close();
    } catch (error) {
      console.error(
        "[FloatingUiPositionEditor] Failed to save position",
        error,
      );
      setSaving(false);
    }
  };

  return (
    <main className="relative h-screen w-screen select-none overflow-hidden bg-slate-950 text-slate-100">
      <div
        className="absolute inset-0 flex h-[256px] w-[520px] cursor-move items-center justify-center border border-blue-300/70 bg-blue-950/90 shadow-[inset_0_0_0_1px_rgba(96,165,250,0.18),0_0_24px_rgba(30,64,175,0.28)]"
        onPointerDown={(event) => {
          beginDrag(event);
        }}
      >
        <div className="pointer-events-none absolute inset-3 border border-dashed border-blue-200/20" />
        <div className="relative space-y-0.5 text-center font-semibold leading-none">
          <div className="text-[34px] text-orange-300">123</div>
          <div className="text-[28px] text-emerald-300">+245</div>
          <div className="pt-1 text-[24px] text-slate-100">IMMUNE</div>
        </div>
        <button
          type="button"
          disabled={saving}
          onPointerDown={(event) => event.stopPropagation()}
          onClick={(event) => {
            event.stopPropagation();
            void save();
          }}
          className="absolute right-3 top-3 border border-blue-200/40 bg-blue-950/80 px-3 py-1.5 text-[10px] font-bold uppercase text-blue-50 transition-colors hover:border-blue-100/70 hover:bg-blue-900 hover:text-white disabled:cursor-wait disabled:opacity-50"
        >
          {saving ? "Saving" : "Save"}
        </button>
      </div>
    </main>
  );
}
