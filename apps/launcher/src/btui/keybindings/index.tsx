import "./../shared.css";
import "./../components/tooltip.css";
import "./keybindings.css";
import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent as ReactKeyboardEvent,
  type MouseEvent as ReactMouseEvent,
} from "react";
import { WindowType } from "../../util";
import { invoke } from "../../runtime";
import {
  BTSearchField,
  BTSectionLabel,
  BTTabsN,
  BTText,
  BTTextButton,
  BTTooltip,
  BTWindowShell,
} from "../design-system";
import { SettingsSkinProvider, SettingToggle } from "../../settings/skin";
import { BTUI_SETTINGS_SKIN } from "../ingamesettings/skin";
import {
  ACTION_COUNT,
  BLACKTHORN_GROUPS,
  GAME_GROUPS,
  actionName,
  bindingLabel,
  conflictsFor,
  defaultBinding,
  isModifierCode,
  isUnbound,
  modsFor,
  mouseKeyForButton,
  sameBinding,
  scanCodeForEvent,
  type KeyAction,
  type KeyBinding,
  type KeyGroup,
  type KeyboardOptions,
  type KeyboardState,
} from "./keyboardData";

const SIZE = { Width: 720, Height: 620 };

type Tab = "game" | "blackthorn";

const NO_KEY: KeyBinding = { key: 109, mods: 0 };

const readMockMode = () => {
  try {
    return new URLSearchParams(window.location.search).get("mock") === "1";
  } catch {
    return false;
  }
};

const mockState = (): KeyboardState => ({
  bindings: Array.from({ length: ACTION_COUNT }, (_, id) => defaultBinding(id)),
  options: {
    ctrlModifier: true,
    altModifier: true,
    forwardBreaksRunlock: false,
    modifiersBreakMoveKeys: false,
  },
});

const cloneState = (state: KeyboardState): KeyboardState => ({
  bindings: state.bindings.map((b) => ({ ...b })),
  options: { ...state.options },
});

const stateEquals = (a: KeyboardState, b: KeyboardState) =>
  a.bindings.every(
    (x, i) =>
      (isUnbound(x) && isUnbound(b.bindings[i])) ||
      (x.key === b.bindings[i].key && x.mods === b.bindings[i].mods),
  ) &&
  (Object.keys(a.options) as (keyof KeyboardOptions)[]).every(
    (k) => a.options[k] === b.options[k],
  );

/** The binding cell: click, then press a key or mouse button. */
function BindingCapture({
  binding,
  listening,
  conflict,
  onListen,
  onCancel,
  onCapture,
}: {
  binding: KeyBinding;
  listening: boolean;
  conflict: boolean;
  onListen: () => void;
  onCancel: () => void;
  onCapture: (
    key: number,
    mods: { shiftKey: boolean; altKey: boolean; ctrlKey: boolean },
  ) => void;
}) {
  const inputRef = useRef<HTMLInputElement>(null);
  // A modifier pressed on its own is bound on release, if nothing else came.
  const pendingModifier = useRef<string | null>(null);

  useEffect(() => {
    if (listening) inputRef.current?.focus();
    else pendingModifier.current = null;
  }, [listening]);

  const onKeyDown = (event: ReactKeyboardEvent<HTMLInputElement>) => {
    event.preventDefault();
    event.stopPropagation();
    if (!listening) {
      if (event.key === "Enter" || event.key === " ") onListen();
      return;
    }
    if (event.code === "Escape") {
      onCancel();
      return;
    }
    if (isModifierCode(event.code)) {
      pendingModifier.current = event.code;
      return;
    }
    pendingModifier.current = null;
    const key = scanCodeForEvent(event.code);
    if (key !== undefined) onCapture(key, event);
  };

  const onKeyUp = (event: ReactKeyboardEvent<HTMLInputElement>) => {
    event.preventDefault();
    if (!listening || pendingModifier.current !== event.code) return;
    pendingModifier.current = null;
    // The client drops bare Shift bindings at load (0x40f1e5), so only Ctrl
    // and Alt can be bound on their own.
    if (event.code.startsWith("Shift")) return;
    const key = scanCodeForEvent(event.code);
    if (key !== undefined)
      onCapture(key, { shiftKey: false, altKey: false, ctrlKey: false });
  };

  const onMouseDown = (event: ReactMouseEvent<HTMLInputElement>) => {
    event.stopPropagation();
    if (!listening) return;
    event.preventDefault();
    const key = mouseKeyForButton(event.button);
    if (key !== undefined) onCapture(key, event);
  };

  const label = listening
    ? "Press a key or mouse button…"
    : bindingLabel(binding) || "Not bound";

  return (
    <input
      ref={inputRef}
      type="text"
      readOnly
      value={label}
      aria-label="Key binding"
      className={[
        "keybind-capture ysabeau",
        listening && "keybind-capture-listening",
        isUnbound(binding) && !listening && "keybind-capture-empty",
        conflict && !listening && "keybind-capture-conflict",
      ]
        .filter(Boolean)
        .join(" ")}
      onClick={() => !listening && onListen()}
      onKeyDown={onKeyDown}
      onKeyUp={onKeyUp}
      onMouseDown={onMouseDown}
      onContextMenu={(event) => {
        event.preventDefault();
        event.stopPropagation();
      }}
      onBlur={() => listening && onCancel()}
    />
  );
}

function BindingRow({
  action,
  state,
  listening,
  onListen,
  onCancel,
  onAssign,
}: {
  action: KeyAction;
  state: KeyboardState;
  listening: boolean;
  onListen: () => void;
  onCancel: () => void;
  onAssign: (binding: KeyBinding) => void;
}) {
  const binding = state.bindings[action.id];
  const conflicts = isUnbound(binding)
    ? []
    : conflictsFor(state.bindings, action.id, binding);
  const fallback = defaultBinding(action.id);
  const isDefault =
    (isUnbound(binding) && isUnbound(fallback)) ||
    sameBinding(binding, fallback);

  return (
    <div className="keybind-row">
      <BTText as="div" size="text-sm" className="keybind-row-name">
        {action.name}
        {conflicts.length > 0 && (
          <span className="keybind-row-warning">
            {" "}
            · also {conflicts.map(actionName).join(", ")}
          </span>
        )}
      </BTText>
      <BindingCapture
        binding={binding}
        listening={listening}
        conflict={conflicts.length > 0}
        onListen={onListen}
        onCancel={onCancel}
        onCapture={(key, event) =>
          onAssign({ key, mods: modsFor(event, state.options) })
        }
      />
      <div className="keybind-row-actions">
        <BTTooltip tooltip="Clear">
          <button
            type="button"
            className="keybind-icon-button"
            disabled={isUnbound(binding)}
            onClick={() => onAssign(NO_KEY)}
            aria-label={`Clear ${action.name}`}
          >
            ✕
          </button>
        </BTTooltip>
        <BTTooltip
          tooltip={`Default: ${bindingLabel(fallback) || "not bound"}`}
        >
          <button
            type="button"
            className="keybind-icon-button"
            disabled={isDefault}
            onClick={() => onAssign(fallback)}
            aria-label={`Reset ${action.name}`}
          >
            ↺
          </button>
        </BTTooltip>
      </div>
    </div>
  );
}

function OptionToggle({
  label,
  checked,
  onChange,
}: {
  label: string;
  checked: boolean;
  onChange: (next: boolean) => void;
}) {
  return (
    <label className="keybind-option">
      <SettingToggle checked={checked} ariaLabel={label} onChange={onChange} />
      <BTText as="span" size="text-sm">
        {label}
      </BTText>
    </label>
  );
}

export function KeybindingsWindow() {
  const mock = useMemo(readMockMode, []);
  const [tab, setTab] = useState<Tab>("game");
  const [saved, setSaved] = useState<KeyboardState | null>(null);
  const [draft, setDraft] = useState<KeyboardState | null>(null);
  const [live, setLive] = useState(false);
  const [listeningId, setListeningId] = useState<number | null>(null);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState<{
    text: string;
    error?: boolean;
  } | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setStatus(null);
    try {
      const result = mock
        ? { ...mockState(), live: false }
        : await invoke<KeyboardState & { live: boolean }>("get_game_keyboard");
      const state = { bindings: result.bindings, options: result.options };
      setSaved(cloneState(state));
      setDraft(cloneState(state));
      setLive(result.live);
    } catch (error) {
      setStatus({
        text: `Could not read your keybindings: ${String(error)}`,
        error: true,
      });
    }
  }, [mock]);

  useEffect(() => {
    void load();
  }, [load]);

  const dirty = !!saved && !!draft && !stateEquals(saved, draft);

  const assign = (id: number, binding: KeyBinding) => {
    setListeningId(null);
    setDraft((current) => {
      if (!current) return current;
      const next = cloneState(current);
      // One key, one action: take the combination away from anything else.
      const taken = isUnbound(binding)
        ? []
        : conflictsFor(next.bindings, id, binding);
      for (const other of taken) next.bindings[other] = { ...NO_KEY };
      next.bindings[id] = { ...binding };
      setStatus(
        taken.length
          ? {
              text: `${bindingLabel(binding)} moved from ${taken.map(actionName).join(", ")}.`,
            }
          : null,
      );
      return next;
    });
  };

  const setOption = (key: keyof KeyboardOptions, value: boolean) =>
    setDraft((current) =>
      current
        ? { ...current, options: { ...current.options, [key]: value } }
        : current,
    );

  const save = async () => {
    if (!draft) return;
    setBusy(true);
    setListeningId(null);
    try {
      const result = mock
        ? { live: false }
        : await invoke<{ live: boolean }>("set_game_keyboard", {
            keyboard: draft,
          });
      setSaved(cloneState(draft));
      setLive(result.live);
      setStatus({
        text: result.live
          ? "Saved. Your new keys work now."
          : "Saved. The new keys apply the next time you log in.",
      });
    } catch (error) {
      setStatus({ text: `Could not save: ${String(error)}`, error: true });
    } finally {
      setBusy(false);
    }
  };

  const resetVisible = () => {
    const groups = tab === "game" ? GAME_GROUPS : BLACKTHORN_GROUPS;
    setDraft((current) => {
      if (!current) return current;
      const next = cloneState(current);
      for (const action of groups.flatMap((g) => g.actions))
        next.bindings[action.id] = defaultBinding(action.id);
      return next;
    });
    setStatus({ text: "Defaults restored. Save to keep them." });
  };

  const groups: KeyGroup[] = useMemo(() => {
    const source = tab === "game" ? GAME_GROUPS : BLACKTHORN_GROUPS;
    const term = search.trim().toLowerCase();
    if (!term || !draft) return source;
    return source
      .map((g) => ({
        ...g,
        actions: g.actions.filter(
          (a) =>
            a.name.toLowerCase().includes(term) ||
            bindingLabel(draft.bindings[a.id]).toLowerCase().includes(term),
        ),
      }))
      .filter((g) => g.actions.length > 0);
  }, [tab, search, draft]);

  return (
    <BTWindowShell
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.KeyBindings}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      stickyInputFocus
      showCornerIcons
    >
      <SettingsSkinProvider skin={BTUI_SETTINGS_SKIN}>
        <div
          className="ysabeau nine-slice-frame keybind-window h-full w-full text-white"
          style={{ "--nine-slice-border": "9px" } as CSSProperties}
        >
          <div className="pointer-events-none absolute inset-x-0 top-[8px] flex justify-center">
            <BTText as="div" bold tone="gold" size="text-xl">
              Keybindings
            </BTText>
          </div>
          <BTTabsN
            bare
            className="craft-top-tabs mt-[40px] ml-[20px] block w-fit px-0 ysabeauBold"
            value={tab}
            onValueChange={(value) => {
              setListeningId(null);
              setTab(value as Tab);
            }}
            tabs={[
              { value: "game", label: "Game" },
              { value: "blackthorn", label: "Blackthorn" },
            ]}
          />
          <div className="keybind-toolbar">
            <BTSearchField
              containerClassName="w-[240px]"
              placeholder="Search actions or keys"
              value={search}
              onChange={(event) => setSearch(event.currentTarget.value)}
            />
            <div className="flex-1" />
            <BTTextButton onClick={resetVisible} disabled={!draft || busy}>
              Defaults
            </BTTextButton>
            <BTTextButton
              onClick={() => saved && setDraft(cloneState(saved))}
              disabled={!dirty || busy}
            >
              Undo
            </BTTextButton>
            <BTTextButton onClick={() => void save()} disabled={!dirty || busy}>
              {busy ? "Saving" : "Save"}
            </BTTextButton>
          </div>

          <div className="keybind-list">
            {!draft && !status && (
              <BTText as="div" size="text-sm" className="p-4 text-neutral-400">
                Loading your keybindings…
              </BTText>
            )}
            {draft && tab === "blackthorn" && (
              <BTText as="div" size="text-xs" className="keybind-note">
                Blackthorn keys open BTUI windows from anywhere in game.
              </BTText>
            )}
            {draft &&
              groups.map((g) => (
                <div key={g.name} className="keybind-group">
                  <BTSectionLabel>{g.name}</BTSectionLabel>
                  {g.actions.map((action) => (
                    <BindingRow
                      key={action.id}
                      action={action}
                      state={draft}
                      listening={listeningId === action.id}
                      onListen={() => setListeningId(action.id)}
                      onCancel={() => setListeningId(null)}
                      onAssign={(binding) => assign(action.id, binding)}
                    />
                  ))}
                </div>
              ))}
            {draft && groups.length === 0 && (
              <BTText as="div" size="text-sm" className="p-4 text-neutral-400">
                Nothing matches “{search}”.
              </BTText>
            )}
            {draft && tab === "game" && !search && (
              <div className="keybind-group">
                <BTSectionLabel>Options</BTSectionLabel>
                <div className="keybind-options">
                  <OptionToggle
                    label="Ctrl works as a modifier"
                    checked={draft.options.ctrlModifier}
                    onChange={(v) => setOption("ctrlModifier", v)}
                  />
                  <OptionToggle
                    label="Alt works as a modifier"
                    checked={draft.options.altModifier}
                    onChange={(v) => setOption("altModifier", v)}
                  />
                  <OptionToggle
                    label="Forward breaks run lock"
                    checked={draft.options.forwardBreaksRunlock}
                    onChange={(v) => setOption("forwardBreaksRunlock", v)}
                  />
                  <OptionToggle
                    label="Modifiers break move keys"
                    checked={draft.options.modifiersBreakMoveKeys}
                    onChange={(v) => setOption("modifiersBreakMoveKeys", v)}
                  />
                </div>
              </div>
            )}
          </div>

          <div className="keybind-footer">
            <BTText
              as="div"
              size="text-xs"
              className={status?.error ? "text-red-400" : "text-neutral-400"}
            >
              {status?.text ??
                (dirty
                  ? "Unsaved changes."
                  : live
                    ? "Showing the keys the game is using now."
                    : "Showing your saved keys. Changes apply the next time you log in.")}
            </BTText>
          </div>
        </div>
      </SettingsSkinProvider>
    </BTWindowShell>
  );
}

export default KeybindingsWindow;
