import "./../shared.css";

import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type ReactNode,
} from "react";
import { invoke } from "../../runtime";
import { ask as confirm } from "../../runtime/dialog";

import {
  BTEmptyState,
  BTPanel,
  BTSectionLabel,
  BTText,
  BTTextButton,
  BTWindowShell,
} from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { toggleTips } from "../api/tips";
import { toggleBtuiMenuOnLogin } from "../api/btuiMenu";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { isTauri } from "../../http/http";
import {
  BtuiMenuOrientation,
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
  StatusEffectsOrientation,
  StatusEffectsPolarity,
} from "../../models/config";
import {
  EFFECTS_SCALE_STEP,
  EFFECTS_WINDOW_LABEL,
  MAX_EFFECTS_EXTENT,
  MAX_EFFECTS_SCALE,
  MIN_EFFECTS_EXTENT,
  MIN_EFFECTS_SCALE,
  effectsLayoutFromConfig,
  emitEffectsLayout,
  normalizeEffectsScale,
  type StatusEffectsLayout,
} from "../statuseffects/effectsLayout";
import {
  DEFAULT_MENU_ITEM_GAP,
  DEFAULT_MENU_SCALE,
  MAX_MENU_ITEM_GAP,
  MAX_MENU_SCALE,
  MENU_SCALE_STEP,
  MIN_MENU_ITEM_GAP,
  MIN_MENU_SCALE,
  emitMenuLayout,
  menuLayoutFromConfig,
  normalizeMenuItemGap,
  normalizeMenuScale,
} from "../menuLayout";
import { MENU_ITEMS, isMenuItemEnabled } from "../menuItems";
import {
  applyAutoOpenChange,
  AUTO_OPEN_WINDOWS,
  EFFECT_AUTO_OPEN_WINDOWS,
  isAutoOpenEnabled,
  normalizeAutoOpenOverrides,
  type AutoOpenWindow,
} from "../autoOpenWindows";
import { toggleGameEffectIcons } from "../api/statusEffects";
import {
  DEFAULT_FLOATING_UI_APPEARANCE,
  writeFloatingUiEnabled,
} from "../floating-ui/settings";
import {
  canPersistLauncherConfig,
  commitConfigChange,
  readLauncherConfigFile,
} from "../../launcherConfig";
import { readWindowExtraData } from "../windowExtraData";
import { requestBTUIWindowAction } from "../runtime/windowControl";
import { WindowType } from "../../util";

const SIZE = {
  Width: 900,
  Height: 620,
};

const MIN_MONSTER_NAMEPLATE_RANGE = 1200;
const MAX_MONSTER_NAMEPLATE_RANGE = 4000;

const clampMonsterNameplateRange = (value: number) =>
  Math.min(
    MAX_MONSTER_NAMEPLATE_RANGE,
    Math.max(MIN_MONSTER_NAMEPLATE_RANGE, Math.round(value / 100) * 100),
  );

const DEFAULT_CONFIG: Config = {
  gamePath: "",
  devOptions: { logLevel: LogFilter.Info, localServer: false },
  loginOptions: { autoLogin: false },
  uiOptions: {
    disableMapPatching: false,
    keepBtuiVisibleOnBlur: false,
    btuiMenuOrientation: "horizontal",
    btuiMenuItemGap: DEFAULT_MENU_ITEM_GAP,
    btuiMenuScale: DEFAULT_MENU_SCALE,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "manual",
    linuxGameCustomCommand: "",
    floatingUiEnabled: false,
    floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: MIN_MONSTER_NAMEPLATE_RANGE,
    },
  },
  keyBindings: {},
};

async function readConfig(): Promise<Config> {
  // In game this window is a CEF surface rather than a launcher window, and it
  // reaches config.json over the relay like any other. Gating on `isTauri` left
  // every panel showing the defaults there and, worse, showing a window as
  // enabled that the player had turned off.
  if (!canPersistLauncherConfig) return DEFAULT_CONFIG;

  const config = (await readLauncherConfigFile()) as Config;

  return {
    ...DEFAULT_CONFIG,
    ...config,
    devOptions: config.devOptions ?? DEFAULT_CONFIG.devOptions,
    loginOptions: config.loginOptions ?? DEFAULT_CONFIG.loginOptions,
    uiOptions: {
      ...DEFAULT_CONFIG.uiOptions,
      ...(config.uiOptions ?? {}),
    },
  };
}

type CategoryId =
  | "gameplay"
  | "nameplates"
  | "controls"
  | "interface"
  | "effects"
  | "backups";

interface CategoryDef {
  id: CategoryId;
  label: string;
  description: string;
  group: string;
}

// Temporarily hidden: the UI backup/restore flow is not ready to ship yet.
// Flip to true to bring the tab back — the panel itself is still wired up.
const SHOW_UI_BACKUPS: boolean = false;

const ALL_CATEGORIES: CategoryDef[] = [
  {
    id: "gameplay",
    label: "Gameplay",
    description: "Hints and windows shown as you log in and play.",
    group: "Game",
  },
  {
    id: "nameplates",
    label: "Nameplates",
    description: "How far name plates are drawn.",
    group: "Game",
  },
  {
    id: "controls",
    label: "Controls",
    description: "Keyboard shortcuts for the Blackthorn UI.",
    group: "Game",
  },
  {
    id: "interface",
    label: "Interface",
    description: "Blackthorn UI windows and overlays.",
    group: "System",
  },
  {
    id: "effects",
    label: "Effect Windows",
    description: "How the buff and debuff icons are laid out.",
    group: "System",
  },
  {
    id: "backups",
    label: "UI Backups",
    description: "Back up and restore your character UI layout files.",
    group: "System",
  },
];

const CATEGORIES: CategoryDef[] = ALL_CATEGORIES.filter(
  (category) => category.id !== "backups" || SHOW_UI_BACKUPS,
);

// The window can be opened on a specific tab (e.g. from a tip) by passing
// { category: "nameplates" } as the window's extra data.
function parseRequestedCategory(source: any): CategoryId | undefined {
  const raw = String(source?.category ?? source?.tab ?? "").toLowerCase();
  return CATEGORIES.find((category) => category.id === raw)?.id;
}

function readRequestedCategory(): CategoryId | undefined {
  return parseRequestedCategory(readWindowExtraData());
}

// -- Small presentational building blocks -----------------------------------

function SettingRow({
  title,
  description,
  control,
  divider = true,
}: {
  title: string;
  description?: ReactNode;
  control: ReactNode;
  divider?: boolean;
}) {
  return (
    <div
      className={`flex items-center justify-between gap-4 px-1 py-[14px] ${
        divider ? "bt-border-b last:border-b-0" : ""
      }`}
    >
      <div className="min-w-0">
        <BTText as="div" size="text-sm" bold>
          {title}
        </BTText>
        {description && (
          <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
            {description}
          </BTText>
        )}
      </div>
      <div className="shrink-0">{control}</div>
    </div>
  );
}

function SettingToggle({
  checked,
  disabled,
  onChange,
}: {
  checked: boolean;
  disabled?: boolean;
  onChange: (next: boolean) => void;
}) {
  return (
    <DAoCCheckbox checked={checked} disabled={disabled} onToggled={onChange}>
      <span />
    </DAoCCheckbox>
  );
}

function SettingSlider({
  title,
  valueLabel,
  description,
  min,
  max,
  step,
  value,
  minLabel,
  maxLabel,
  onChange,
  onCommit,
}: {
  title: string;
  valueLabel: ReactNode;
  description?: ReactNode;
  min: number;
  max: number;
  step: number;
  value: number;
  minLabel: ReactNode;
  maxLabel: ReactNode;
  onChange: (next: number) => void;
  onCommit?: (next: number) => void;
}) {
  return (
    <div className="px-1 py-[14px]">
      <div className="flex items-center justify-between">
        <BTText as="div" size="text-sm" bold>
          {title}
        </BTText>
        <div className="ysabeauBold text-[15px] text-btgold">{valueLabel}</div>
      </div>
      {description && (
        <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
          {description}
        </BTText>
      )}
      <input
        type="range"
        className="mt-3 w-full accent-[#c7a452]"
        min={min}
        max={max}
        step={step}
        value={value}
        onChange={(event) => onChange(Number(event.target.value))}
        onPointerUp={(event) => onCommit?.(Number(event.currentTarget.value))}
        onKeyUp={(event) => onCommit?.(Number(event.currentTarget.value))}
      />
      <div className="mt-1 flex justify-between text-[13px] text-neutral-400">
        <span>{minLabel}</span>
        <span>{maxLabel}</span>
      </div>
    </div>
  );
}

function SectionLabel({ children }: { children: ReactNode }) {
  return (
    <BTSectionLabel className="mb-1 mt-5 px-1 text-base text-btgold first:mt-0">
      {children}
    </BTSectionLabel>
  );
}

function SubSectionLabel({
  title,
  description,
}: {
  title: string;
  description?: ReactNode;
}) {
  return (
    <div className="px-1 pb-[2px] pt-[14px]">
      <BTText as="div" size="text-sm" bold>
        {title}
      </BTText>
      {description && (
        <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
          {description}
        </BTText>
      )}
    </div>
  );
}

function ToggleGrid<T extends { id: string; label: string }>({
  items,
  isEnabled,
  onToggled,
}: {
  items: T[];
  isEnabled: (item: T) => boolean;
  onToggled: (item: T, next: boolean) => void;
}) {
  return (
    <div className="grid grid-cols-3 gap-x-4 gap-y-[6px] px-1 py-[10px]">
      {items.map((item) => (
        <DAoCCheckbox
          key={item.id}
          checked={isEnabled(item)}
          onToggled={(next) => onToggled(item, next)}
        >
          <BTText as="span" size="text-sm">
            {item.label}
          </BTText>
        </DAoCCheckbox>
      ))}
    </div>
  );
}

// One of the two effect windows. Buffs and debuffs are separate windows in
// separate places on screen, so they are laid out independently of each other.
//
// Drawn as a column beside its opposite number, which is what the settings are
// missing their usual descriptions for: the two have to line up row for row to
// be worth comparing, and a description that wraps to two lines in one column
// and one in the other takes that away.
function EffectsWindowSettings({
  title,
  polarity,
  layout,
  onChange,
}: {
  title: string;
  polarity: StatusEffectsPolarity;
  layout: StatusEffectsLayout;
  onChange: (next: StatusEffectsLayout) => void;
}) {
  const update = <K extends keyof StatusEffectsLayout>(
    key: K,
    value: StatusEffectsLayout[K],
  ) => onChange({ ...layout, [key]: value });

  // The window is a surface of its own and is as wide as the player has made
  // it, so the centring is worked out where the window's size and the game's
  // width are both known rather than here.
  const snapToCenterX = () =>
    requestBTUIWindowAction(EFFECTS_WINDOW_LABEL[polarity], "centerX");

  return (
    <div className="min-w-0">
      <BTSectionLabel className="mb-1 px-1 text-base text-btgold">
        {title}
      </BTSectionLabel>
      <SettingRow
        title="Vertical layout"
        control={
          <SettingToggle
            checked={layout.orientation === "vertical"}
            onChange={(next) => {
              const orientation: StatusEffectsOrientation = next
                ? "vertical"
                : "horizontal";
              update("orientation", orientation);
            }}
          />
        }
      />
      <SettingSlider
        title="Max width"
        valueLabel={`${layout.maxColumns} icons`}
        min={MIN_EFFECTS_EXTENT}
        max={MAX_EFFECTS_EXTENT}
        step={1}
        value={layout.maxColumns}
        minLabel={`${MIN_EFFECTS_EXTENT} · Narrow`}
        maxLabel={`${MAX_EFFECTS_EXTENT} · Wide`}
        onChange={(next) => update("maxColumns", next)}
      />
      <SettingSlider
        title="Max height"
        valueLabel={`${layout.maxRows} icons`}
        min={MIN_EFFECTS_EXTENT}
        max={MAX_EFFECTS_EXTENT}
        step={1}
        value={layout.maxRows}
        minLabel={`${MIN_EFFECTS_EXTENT} · Shallow`}
        maxLabel={`${MAX_EFFECTS_EXTENT} · Deep`}
        onChange={(next) => update("maxRows", next)}
      />
      <SettingSlider
        title="Scale"
        valueLabel={`${Math.round(layout.scale * 100)}%`}
        min={MIN_EFFECTS_SCALE}
        max={MAX_EFFECTS_SCALE}
        step={EFFECTS_SCALE_STEP}
        value={layout.scale}
        minLabel={`${Math.round(MIN_EFFECTS_SCALE * 100)}% · Smallest`}
        maxLabel={`${Math.round(MAX_EFFECTS_SCALE * 100)}% · Largest`}
        onChange={(next) => update("scale", normalizeEffectsScale(next))}
      />
      <SettingRow
        title="Show window size"
        control={
          <SettingToggle
            checked={layout.showBounds}
            onChange={(next) => update("showBounds", next)}
          />
        }
      />
      <div className="px-1 py-[14px]">
        <BTTextButton fullWidth onClick={snapToCenterX}>
          Snap to X center
        </BTTextButton>
      </div>
    </div>
  );
}

// -- Category panels ---------------------------------------------------------

function GameplayPanel() {
  const { playerInfo, setPlayerInfo } = usePlayerInfo();

  const [tipsEnabled, setTipsEnabled] = useState(
    () => playerInfo?.isTipsEnabled ?? true,
  );
  useEffect(() => {
    if (playerInfo?.isTipsEnabled !== undefined) {
      setTipsEnabled(playerInfo.isTipsEnabled);
    }
  }, [playerInfo?.isTipsEnabled]);

  const onToggleTips = (next: boolean) => {
    setTipsEnabled(next);
    if (playerInfo) {
      setPlayerInfo({ ...playerInfo, isTipsEnabled: next });
    }
    void toggleTips(next).catch((err) =>
      console.warn("[InGameSettings] Failed to toggle tips", err),
    );
  };

  // Persisted per character on the game server: the menu is pushed by the
  // server on login, so a launcher-local flag could not gate it.
  const [btuiMenuEnabled, setBtuiMenuEnabled] = useState(
    () => playerInfo?.isBtuiMenuEnabled ?? true,
  );
  useEffect(() => {
    if (playerInfo?.isBtuiMenuEnabled !== undefined) {
      setBtuiMenuEnabled(playerInfo.isBtuiMenuEnabled);
    }
  }, [playerInfo?.isBtuiMenuEnabled]);

  const onToggleBtuiMenu = (next: boolean) => {
    setBtuiMenuEnabled(next);
    if (playerInfo) {
      setPlayerInfo({ ...playerInfo, isBtuiMenuEnabled: next });
    }
    void toggleBtuiMenuOnLogin(next).catch((err) =>
      console.warn("[InGameSettings] Failed to toggle BTUI menu on login", err),
    );
  };

  return (
    <>
      <SectionLabel>On login</SectionLabel>
      <SettingRow
        title="Show tips on login"
        description="Display the tips window when you log in and start horse routes."
        control={
          <SettingToggle checked={tipsEnabled} onChange={onToggleTips} />
        }
      />
      <SettingRow
        title="Show BTUI Menu on login"
        description="Open the Blackthorn UI menu automatically when you log in."
        control={
          <SettingToggle
            checked={btuiMenuEnabled}
            onChange={onToggleBtuiMenu}
          />
        }
      />
    </>
  );
}

function NameplatesPanel({
  config,
  onConfigChange,
}: {
  config: Config;
  onConfigChange: (next: Config) => void;
}) {
  const patch = config.uiOptions.nameplateDistancePatch;
  const monsterRange = patch.monsterRange;

  const buildPatch = (nextRange: number) => ({
    ...patch,
    enabled: true,
    playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
    monsterRange: nextRange,
  });

  const updateRange = (nextRange: number) => {
    onConfigChange({
      ...config,
      uiOptions: {
        ...config.uiOptions,
        nameplateDistancePatch: buildPatch(nextRange),
      },
    });
  };

  const applyRange = (nextRange: number) => {
    if (!isTauri) return;
    invoke("apply_nameplate_distance_patch", {
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: nextRange,
    }).catch((err) =>
      console.error("[InGameSettings] Failed to apply nameplate distance", err),
    );
  };

  const commit = (value: number) => {
    const next = clampMonsterNameplateRange(value);
    updateRange(next);
    applyRange(next);
  };

  return (
    <>
      <SectionLabel>Monster nameplates</SectionLabel>
      <SettingSlider
        title="Monster distance"
        valueLabel={monsterRange}
        description="How far away monster name plates are drawn. Applies to the running game immediately."
        min={MIN_MONSTER_NAMEPLATE_RANGE}
        max={MAX_MONSTER_NAMEPLATE_RANGE}
        step={100}
        value={monsterRange}
        minLabel={`${MIN_MONSTER_NAMEPLATE_RANGE} · DAoC default`}
        maxLabel={`${MAX_MONSTER_NAMEPLATE_RANGE} · Max`}
        onChange={(next) => updateRange(clampMonsterNameplateRange(next))}
        onCommit={commit}
      />
    </>
  );
}

function ControlsPanel() {
  return (
    <>
      <SectionLabel>Keyboard</SectionLabel>
      <SettingRow
        title="Blackthorn keybindings"
        description="Type /keyboard in game and bind Craft or BTMap. The game bridge handles these keys directly."
        control={
          <BTText className="w-[110px] text-center" color="yellow">
            /keyboard
          </BTText>
        }
      />
    </>
  );
}

function InterfacePanel({
  config,
  onConfigChange,
}: {
  config: Config;
  onConfigChange: (next: Config) => void;
}) {
  const setUiOption = <K extends keyof Config["uiOptions"]>(
    key: K,
    value: Config["uiOptions"][K],
  ) => {
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, [key]: value },
    });
  };

  // The menu lives in its own window, so every change to it is broadcast and
  // relaid out now rather than only after the menu re-reads config.json.
  const setMenuLayoutOption = <K extends keyof Config["uiOptions"]>(
    key: K,
    value: Config["uiOptions"][K],
  ) => {
    const uiOptions = { ...config.uiOptions, [key]: value };
    onConfigChange({ ...config, uiOptions });
    emitMenuLayout(menuLayoutFromConfig(uiOptions));
  };

  const menuLayout = menuLayoutFromConfig(config.uiOptions);
  const autoOpen = normalizeAutoOpenOverrides(
    config.uiOptions.btuiAutoOpenWindows,
  );

  return (
    <>
      <SectionLabel>Overlays</SectionLabel>
      <SettingRow
        title="Floating UI"
        description="Show floating combat and status text over the game."
        control={
          <SettingToggle
            checked={Boolean(config.uiOptions.floatingUiEnabled)}
            onChange={(next) => {
              writeFloatingUiEnabled(next);
              setUiOption("floatingUiEnabled", next);
            }}
          />
        }
      />

      <SectionLabel>Windows</SectionLabel>
      <SettingRow
        title="Keep visible outside the game"
        description="Blackthorn UI windows stay open when DAoC loses focus."
        control={
          <SettingToggle
            checked={config.uiOptions.keepBtuiVisibleOnBlur}
            onChange={(next) => setUiOption("keepBtuiVisibleOnBlur", next)}
          />
        }
      />
      <SubSectionLabel
        title="Open on login"
        description="Blackthorn UI windows that open by themselves once you are in game."
      />
      <ToggleGrid
        items={AUTO_OPEN_WINDOWS}
        isEnabled={(entry) => isAutoOpenEnabled(entry, autoOpen)}
        onToggled={(entry, next) => {
          setUiOption("btuiAutoOpenWindows", {
            ...autoOpen,
            [entry.id]: next,
          });
          applyAutoOpenChange(entry, next);
        }}
      />

      <div className="bt-border-b mt-1" />

      <SectionLabel>BTUI Menu</SectionLabel>
      <SettingRow
        title="Vertical BTUI menu"
        description="Stack the BTUI menu icons in a column instead of a row."
        divider={false}
        control={
          <SettingToggle
            checked={menuLayout.orientation === "vertical"}
            onChange={(next) => {
              const orientation: BtuiMenuOrientation = next
                ? "vertical"
                : "horizontal";
              setMenuLayoutOption("btuiMenuOrientation", orientation);
            }}
          />
        }
      />
      <SettingRow
        title="Hide BTUI menu labels"
        description="Show the icons on their own, without the name under each one."
        divider={false}
        control={
          <SettingToggle
            checked={menuLayout.hideLabels}
            onChange={(next) => setMenuLayoutOption("btuiMenuHideLabels", next)}
          />
        }
      />
      <SettingSlider
        title="BTUI menu size"
        valueLabel={`${Math.round(menuLayout.scale * 100)}%`}
        description="Scale the whole BTUI menu — icons, keybind chips and all."
        min={MIN_MENU_SCALE}
        max={MAX_MENU_SCALE}
        step={MENU_SCALE_STEP}
        value={menuLayout.scale}
        minLabel={`${Math.round(MIN_MENU_SCALE * 100)}% · Smallest`}
        maxLabel={`${Math.round(MAX_MENU_SCALE * 100)}% · Largest`}
        onChange={(next) =>
          setMenuLayoutOption("btuiMenuScale", normalizeMenuScale(next))
        }
      />
      <SettingSlider
        title="BTUI menu spacing"
        valueLabel={menuLayout.itemGap}
        description="Pixels of space between the BTUI menu icons. The menu resizes itself as you drag."
        min={MIN_MENU_ITEM_GAP}
        max={MAX_MENU_ITEM_GAP}
        step={1}
        value={menuLayout.itemGap}
        minLabel={`${MIN_MENU_ITEM_GAP} · Tight`}
        maxLabel={`${MAX_MENU_ITEM_GAP} · Wide`}
        onChange={(next) =>
          setMenuLayoutOption("btuiMenuItemGap", normalizeMenuItemGap(next))
        }
      />

      <SubSectionLabel
        title="Menu buttons"
        description="Which buttons show up in the BTUI menu."
      />
      <ToggleGrid
        items={MENU_ITEMS}
        isEnabled={(item) => isMenuItemEnabled(item, menuLayout.items)}
        onToggled={(item, next) =>
          setMenuLayoutOption("btuiMenuItems", {
            ...menuLayout.items,
            [item.id]: next,
          })
        }
      />
    </>
  );
}

function EffectsPanel({
  config,
  onConfigChange,
}: {
  config: Config;
  onConfigChange: (next: Config) => void;
}) {
  const setUiOption = <K extends keyof Config["uiOptions"]>(
    key: K,
    value: Config["uiOptions"][K],
  ) => {
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, [key]: value },
    });
  };

  // Each effect window is its own webview, so a change is broadcast as well as
  // written, the same way the BTUI menu's layout is.
  const setEffectsLayout = (
    polarity: StatusEffectsPolarity,
    layout: StatusEffectsLayout,
  ) => {
    setUiOption("statusEffectWindows", {
      ...config.uiOptions.statusEffectWindows,
      [polarity]: layout,
    });
    emitEffectsLayout(polarity, layout);
  };

  const autoOpen = normalizeAutoOpenOverrides(
    config.uiOptions.btuiAutoOpenWindows,
  );

  // The same overrides the Interface tab's full list writes, so a window turned
  // on in one place is on in the other.
  const setAutoOpen = (entry: AutoOpenWindow, enabled: boolean) => {
    setUiOption("btuiAutoOpenWindows", { ...autoOpen, [entry.id]: enabled });
    applyAutoOpenChange(entry, enabled);
  };

  // Persisted per character on the game server rather than in config.json: the
  // client is told to hide its icons on login, so the server's value is the one
  // the checkbox has to show.
  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const [hideGameIcons, setHideGameIcons] = useState(
    () => playerInfo?.isHidingClientEffects ?? false,
  );
  useEffect(() => {
    if (playerInfo?.isHidingClientEffects !== undefined) {
      setHideGameIcons(playerInfo.isHidingClientEffects);
    }
  }, [playerInfo?.isHidingClientEffects]);

  const applyHideGameIcons = (hidden: boolean) => {
    setHideGameIcons(hidden);
    if (playerInfo) {
      setPlayerInfo({ ...playerInfo, isHidingClientEffects: hidden });
    }
  };

  // The game draws its own effect icons; hiding them is the server's call, so
  // the toggle asks and keeps whatever answer comes back.
  const onToggleGameClientIcons = (next: boolean) => {
    applyHideGameIcons(next);
    void toggleGameEffectIcons(next)
      .then((response) => {
        // The server has the last word on what the client is actually doing,
        // so a refused toggle puts the checkbox back rather than lying.
        if (response && response.hidden !== next) {
          applyHideGameIcons(response.hidden);
        }
      })
      .catch((err) =>
        console.warn(
          "[InGameSettings] Failed to toggle game effect icons",
          err,
        ),
      );
  };

  return (
    <>
      <SectionLabel>Enable Effect Windows</SectionLabel>
      <ToggleGrid
        items={EFFECT_AUTO_OPEN_WINDOWS}
        isEnabled={(entry) => isAutoOpenEnabled(entry, autoOpen)}
        onToggled={setAutoOpen}
      />

      <SectionLabel>Game client</SectionLabel>
      <SettingRow
        title="Hide game client icons"
        description="Hide the effect icons the game client draws itself, which these windows replace."
        control={
          <SettingToggle
            checked={hideGameIcons}
            onChange={onToggleGameClientIcons}
          />
        }
      />

      <SectionLabel>Windows</SectionLabel>
      <BTText as="div" size="text-sm" tone="muted" className="px-1 pb-1">
        Buffs are the effects running on you, debuffs the ones running against
        you. The two are separate windows, so each is placed and sized on its
        own — the widths and heights below are counted in icons.
      </BTText>
      {/* Side by side rather than stacked: the point of two of everything is
          being able to see where the windows differ. */}
      <div className="grid grid-cols-2 gap-x-5">
        <EffectsWindowSettings
          title="Buffs"
          polarity="positive"
          layout={effectsLayoutFromConfig(config.uiOptions, "positive")}
          onChange={(next) => setEffectsLayout("positive", next)}
        />
        <EffectsWindowSettings
          title="Debuffs"
          polarity="negative"
          layout={effectsLayoutFromConfig(config.uiOptions, "negative")}
          onChange={(next) => setEffectsLayout("negative", next)}
        />
      </div>
    </>
  );
}

interface IniFileEntry {
  name: string;
  sizeBytes: number;
}

interface BackupEntry {
  name: string;
  fileCount: number;
  createdAtMs: number;
}

interface UiBackupList {
  dir: string;
  exists: boolean;
  iniFiles: IniFileEntry[];
  backups: BackupEntry[];
}

const plural = (count: number, word: string) =>
  `${count} ${word}${count === 1 ? "" : "s"}`;

const formatBackupTime = (entry: BackupEntry) => {
  if (entry.createdAtMs > 0) {
    return new Date(entry.createdAtMs).toLocaleString();
  }
  // Fall back to the folder-name timestamp (YYYY-MM-DD_HH-MM-SS).
  return entry.name.replace("_", " ");
};

function BackupsPanel() {
  const [data, setData] = useState<UiBackupList | null>(null);
  const [status, setStatus] = useState("");
  const [isError, setIsError] = useState(false);
  const [busy, setBusy] = useState(false);

  const refresh = useCallback(async () => {
    if (!isTauri) return;
    try {
      const res = await invoke<UiBackupList>("list_ui_ini_backups");
      setData(res);
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
    }
  }, []);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  const onBackup = async () => {
    setBusy(true);
    setIsError(false);
    setStatus("");
    try {
      const res = await invoke<{ fileCount: number }>("create_ui_ini_backup");
      setStatus(`Backed up ${plural(res.fileCount, "file")}.`);
      await refresh();
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
    } finally {
      setBusy(false);
    }
  };

  const onRestore = async (entry: BackupEntry) => {
    const ok = await confirm(
      "This overwrites your current character UI layouts. Restart the game client to see the change.",
      {
        title: `Restore backup from ${formatBackupTime(entry)}?`,
        kind: "warning",
      },
    );
    if (!ok) return;

    setBusy(true);
    setIsError(false);
    setStatus("");
    try {
      const res = await invoke<{ fileCount: number }>("restore_ui_ini_backup", {
        backupName: entry.name,
      });
      setStatus(`Restored ${plural(res.fileCount, "file")}.`);
      await refresh();
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
    } finally {
      setBusy(false);
    }
  };

  if (!isTauri) {
    return (
      <BTEmptyState className="px-1 py-[14px]">
        UI backups are only available in the Blackthorn launcher app.
      </BTEmptyState>
    );
  }

  const iniCount = data?.iniFiles.length ?? 0;
  const backups = data?.backups ?? [];

  return (
    <>
      <SectionLabel>Your UI layout files</SectionLabel>
      <div className="px-1 py-[12px]">
        {data && !data.exists ? (
          <BTText as="div" size="text-sm" tone="muted">
            No Blackthorn UI folder found yet. Log in to the game once so the
            client creates your character layout files, then come back here.
          </BTText>
        ) : (
          <BTText as="div" size="text-sm">
            {plural(iniCount, "character UI file")} found in your Blackthorn
            folder.
          </BTText>
        )}
        <BTTextButton
          className="mt-3 w-[150px]"
          colorScheme="yellow"
          disabled={busy || (data ? !data.exists || iniCount === 0 : true)}
          onClick={() => void onBackup()}
        >
          {busy ? "Working…" : "Back up now"}
        </BTTextButton>
        {status && (
          <BTText
            as="div"
            size="text-sm"
            tone={isError ? "danger" : "success"}
            className="mt-2"
          >
            {status}
          </BTText>
        )}
      </div>

      <SectionLabel>Saved backups</SectionLabel>
      {backups.length === 0 ? (
        <BTEmptyState className="justify-start px-1 py-[10px]">
          No backups yet.
        </BTEmptyState>
      ) : (
        <div className="flex flex-col">
          {backups.map((entry) => (
            <div
              key={entry.name}
              className="bt-border-b flex items-center justify-between gap-4 px-1 py-[11px] last:border-b-0"
            >
              <div className="min-w-0">
                <BTText as="div" size="text-sm" bold>
                  {formatBackupTime(entry)}
                </BTText>
                <BTText
                  as="div"
                  size="text-sm"
                  tone="muted"
                  className="mt-[2px]"
                >
                  {plural(entry.fileCount, "file")}
                </BTText>
              </div>
              <BTTextButton
                className="w-[110px] shrink-0"
                disabled={busy}
                onClick={() => void onRestore(entry)}
              >
                Restore
              </BTTextButton>
            </div>
          ))}
        </div>
      )}
    </>
  );
}

// -- Window ------------------------------------------------------------------

export default function InGameSettings() {
  const { authStatus, setPlayerInfo } = usePlayerInfo();
  const [config, setConfig] = useState<Config>(DEFAULT_CONFIG);
  const [selected, setSelected] = useState<CategoryId>(
    () => readRequestedCategory() ?? "gameplay",
  );
  const [loadError, setLoadError] = useState("");

  // A later open can request a different tab. The window is only hidden, never
  // destroyed, so the payload arrives as an event rather than an initial read.
  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const category = parseRequestedCategory((event as CustomEvent).detail);
      if (category) setSelected(category);
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  // Keep player info current from the server's SignalR push, the same way the
  // other data windows do, so the Gameplay panel reflects the live tips state.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  });

  // What this window believes it has already written. Saves are diffed against
  // it rather than against the file, so the other windows' settings survive.
  const savedConfig = useRef<Config>(DEFAULT_CONFIG);
  // Saves still on their way to disk. A refresh landing between the change and
  // the write would read the file back without it and undo it on screen.
  const pendingSaves = useRef(0);

  const refreshConfig = useCallback(() => {
    if (pendingSaves.current > 0) return;

    readConfig()
      .then((next) => {
        if (pendingSaves.current > 0) return;
        savedConfig.current = next;
        setConfig(next);
        setLoadError("");
      })
      .catch((err) => {
        console.warn("[InGameSettings] Failed to load config", err);
        setLoadError("Could not load launcher config.");
      });
  }, []);

  useEffect(() => {
    refreshConfig();
  }, [refreshConfig]);

  // The window is hidden rather than destroyed, so an open after the first one
  // does not remount it. Other windows write config.json in the meantime — the
  // the launcher's own settings — and what is on disk is
  // what those settings actually are, so it is read again on the way back up.
  useListen("force_show", (event: any) => {
    if (event?.payload?.url !== window.location.pathname) return;
    refreshConfig();
  });

  // Persist config changes made from the panels.
  const onConfigChange = (next: Config) => {
    setConfig(next);
    const previous = savedConfig.current;
    savedConfig.current = next;
    pendingSaves.current += 1;
    void commitConfigChange(previous, next)
      .catch((err) => {
        console.warn("[InGameSettings] Failed to save config", err);
      })
      .finally(() => {
        pendingSaves.current -= 1;
      });
  };

  const grouped = useMemo(() => {
    const groups: { group: string; items: CategoryDef[] }[] = [];
    for (const category of CATEGORIES) {
      const existing = groups.find((g) => g.group === category.group);
      if (existing) existing.items.push(category);
      else groups.push({ group: category.group, items: [category] });
    }
    return groups;
  }, []);

  const activeCategory =
    CATEGORIES.find((c) => c.id === selected) ?? CATEGORIES[0];

  return (
    <BTWindowShell
      authStatus={authStatus}
      type={WindowType.InGameSettings}
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full text-white"
        style={{ "--nine-slice-border": "12px" } as CSSProperties}
      >
        <div className="ysabeau flex h-full w-full flex-col px-[16px] pb-[14px] pt-[16px] text-left">
          <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
            <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
              <div className="ysabeauBold text-lg text-white outlineText">
                In-Game Settings
              </div>
            </div>
          </div>

          <div className="mt-2 flex min-h-0 flex-1 gap-4">
            {/* Sidebar */}
            <BTPanel
              variant="framed"
              className="w-[200px] shrink-0 overflow-y-auto p-2"
            >
              {grouped.map((group) => (
                <div key={group.group} className="mb-3 last:mb-0">
                  <BTSectionLabel className="mb-1 px-2 text-base text-btgold">
                    {group.group}
                  </BTSectionLabel>
                  <div className="flex flex-col gap-1">
                    {group.items.map((item) => (
                      <BTTextButton
                        key={item.id}
                        fullWidth
                        active={selected === item.id}
                        onClick={() => setSelected(item.id)}
                      >
                        {item.label}
                      </BTTextButton>
                    ))}
                  </div>
                </div>
              ))}
            </BTPanel>

            {/* Content */}
            <BTPanel variant="framed" className="flex min-h-0 flex-1 flex-col">
              <div className="bt-border-b px-5 py-3">
                <BTText as="div" size="text-lg" bold>
                  {activeCategory.label}
                </BTText>
                <BTText as="div" size="text-sm" tone="muted">
                  {activeCategory.description}
                </BTText>
              </div>
              <div className="min-h-0 flex-1 overflow-y-auto px-5 py-2">
                {loadError && (
                  <BTText
                    as="div"
                    size="text-sm"
                    tone="danger"
                    className="mt-3"
                  >
                    {loadError}
                  </BTText>
                )}
                {selected === "gameplay" && <GameplayPanel />}
                {selected === "nameplates" && (
                  <NameplatesPanel
                    config={config}
                    onConfigChange={onConfigChange}
                  />
                )}
                {selected === "controls" && <ControlsPanel />}
                {selected === "interface" && (
                  <InterfacePanel
                    config={config}
                    onConfigChange={onConfigChange}
                  />
                )}
                {selected === "effects" && (
                  <EffectsPanel
                    config={config}
                    onConfigChange={onConfigChange}
                  />
                )}
                {selected === "backups" && <BackupsPanel />}
              </div>
            </BTPanel>
          </div>
        </div>
      </div>
    </BTWindowShell>
  );
}
