import { useCallback, useEffect, useState, type ReactNode } from "react";

import { invoke } from "../runtime";
import { ask as confirm } from "../runtime/dialog";
import {
  httpGet,
  httpPost,
  isCefInGame,
  isLauncherCefMode,
  isTauri,
} from "../http/http";
import {
  BtuiMenuOrientation,
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  StatusEffectsFillX,
  StatusEffectsFillY,
  StatusEffectsOrientation,
  StatusEffectsPolarity,
  type WeatherSoundOptions,
} from "../models/config";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { toggleTips } from "../btui/api/tips";
import { toggleBtuiMenuOnLogin } from "../btui/api/btuiMenu";
import { toggleScoutWindowAutoOpen } from "../btui/api/scoutReport";
import { toggleGameEffectIcons } from "../btui/api/statusEffects";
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
} from "../btui/statuseffects/effectsLayout";
import {
  MAX_MENU_ITEM_GAP,
  MAX_MENU_SCALE,
  MENU_SCALE_STEP,
  MIN_MENU_ITEM_GAP,
  MIN_MENU_SCALE,
  emitMenuLayout,
  menuLayoutFromConfig,
  normalizeMenuItemGap,
  normalizeMenuScale,
} from "../btui/menuLayout";
import { MENU_ITEMS, isMenuItemEnabled } from "../btui/menuItems";
import {
  COMPASS_SCALE_STEP,
  compassMarkerTypeLabels,
  compassMarkerTypes,
  emitCompassSettings,
  MAX_COMPASS_FOV,
  MAX_COMPASS_RANGE,
  MAX_COMPASS_SCALE,
  MAX_COMPASS_WIDTH,
  MIN_COMPASS_FOV,
  MIN_COMPASS_RANGE,
  MIN_COMPASS_SCALE,
  MIN_COMPASS_WIDTH,
  normalizeCompassSettings,
  useCompassSettings,
  type CompassSettings,
} from "../btui/ezcompass/compassSettings";
import type { MapMarkerType } from "../btui/components/MapMarker";
import {
  applyAutoOpenChange,
  AUTO_OPEN_WINDOWS,
  EFFECT_AUTO_OPEN_WINDOWS,
  isAutoOpenEnabled,
  normalizeAutoOpenOverrides,
  type AutoOpenWindow,
} from "../btui/autoOpenWindows";
import { writeFloatingUiEnabled } from "../btui/floating-ui/settings";
import { signalRService } from "../services/signalRService";
import { showWindowIfInGame } from "../websockets/handlers/OpenWindowHandler";
import { requestBTUIWindowAction } from "../btui/runtime/windowControl";
import { useWindowSettings } from "../btui/hooks/useWindowSettings";
import {
  DEFAULT_MOVING_OPACITY,
  isMovingOpacityEnabled,
  MOVING_OPACITY_WINDOWS,
} from "../btui/movingOpacity";
import {
  MAX_WINDOW_OPACITY,
  MIN_WINDOW_OPACITY_MOVING,
} from "../btui/components/windowSettingsControls";
import {
  publishPlayerSettingChange,
  type PlayerSettingPatch,
} from "./playerSettings";
import { FloatingUiEditor } from "./floatingUiEditor";
import { KillSpamSetting } from "./KillSpamSetting";
import { useSettingsRefresh } from "./refresh";
import {
  SettingRow,
  SettingSlider,
  SettingToggle,
  SettingsButton,
  SettingsEmptyState,
  SettingsSectionLabel,
  SettingsSelect,
  SettingsSubSectionLabel,
  SettingsText,
  SettingsToggleGrid,
} from "./skin";

export const MIN_MONSTER_NAMEPLATE_RANGE = 1200;
export const MAX_MONSTER_NAMEPLATE_RANGE = 4000;

export const clampMonsterNameplateRange = (value: number) => {
  if (!Number.isFinite(value)) return MIN_MONSTER_NAMEPLATE_RANGE;
  return Math.min(
    MAX_MONSTER_NAMEPLATE_RANGE,
    Math.max(MIN_MONSTER_NAMEPLATE_RANGE, Math.round(value / 100) * 100),
  );
};

/** A config change that is both shown and persisted by the host window. */
export type SettingsConfigChange = (next: Config) => void;

/**
 * Change a setting the game server owns: shown here now, and announced so the
 * other settings window shows it too.
 */
function usePlayerSettingWriter() {
  const { playerInfo, setPlayerInfo } = usePlayerInfo();

  return (patch: PlayerSettingPatch) => {
    if (playerInfo) {
      setPlayerInfo({ ...playerInfo, ...patch });
    }
    publishPlayerSettingChange(patch);
  };
}

interface ConfigPanelProps {
  config: Config;
  onConfigChange: SettingsConfigChange;
}

// -- Floating UI -------------------------------------------------------------

function FloatingUiPanel({ config, onConfigChange }: ConfigPanelProps) {
  return (
    <>
      <SettingRow
        title="Floating UI"
        description="Show floating combat and status text over the game."
        control={
          <SettingToggle
            checked={Boolean(config.uiOptions.floatingUiEnabled)}
            ariaLabel="Floating UI"
            onChange={(next) => {
              writeFloatingUiEnabled(next);
              if (isTauri && !isCefInGame && !isLauncherCefMode) {
                if (next) {
                  void signalRService
                    .ensureFloatingUiForCurrentGame()
                    .catch((error) =>
                      console.warn(
                        "[Settings] Failed to enable companion Floating UI",
                        error,
                      ),
                    );
                } else {
                  void signalRService
                    .disableFloatingUi()
                    .catch((error) =>
                      console.warn(
                        "[Settings] Failed to disable companion Floating UI feed",
                        error,
                      ),
                    );
                }
              } else if (next) {
                // An in-game CEF settings surface can create the overlay now.
                // Launcher settings may be changed before DAoC exists; the
                // client-state handler creates it on entering the world.
                showWindowIfInGame("FloatingUI");
              }
              onConfigChange({
                ...config,
                uiOptions: { ...config.uiOptions, floatingUiEnabled: next },
              });
            }}
          />
        }
      />
      <FloatingUiEditor config={config} onConfigChange={onConfigChange} />
    </>
  );
}

// -- Gameplay ----------------------------------------------------------------

/**
 * Kept by the game server per account rather than in config.json, so it is
 * read back rather than remembered — including when the window is shown again,
 * which for the in-game window does not mean a fresh mount.
 */
function QuestRumorsSetting() {
  const [enabled, setEnabled] = useState(true);
  const [loaded, setLoaded] = useState(false);
  const [saving, setSaving] = useState(false);
  const [status, setStatus] = useState("");
  const [isError, setIsError] = useState(false);

  const load = useCallback(() => {
    setLoaded(false);
    setStatus("");
    setIsError(false);

    httpGet("account/quest-rumors")
      .then((response) => {
        setLoaded(true);
        if (response?.success) {
          setEnabled(Boolean(response.enabled));
          return;
        }
        setIsError(true);
        setStatus(response?.error || "Failed to load quest rumor setting.");
      })
      .catch((error) => {
        console.warn("[Settings] Failed to load quest rumor setting", error);
        setLoaded(true);
        setIsError(true);
        setStatus("Failed to load quest rumor setting.");
      });
  }, []);

  useSettingsRefresh(load);

  const toggle = async (next: boolean) => {
    const previous = enabled;
    setSaving(true);
    setStatus("");
    setIsError(false);
    setEnabled(next);

    try {
      const response = await httpPost("account/quest-rumors", {
        enabled: next,
      });
      if (!response?.success) {
        setEnabled(previous);
        setIsError(true);
        setStatus(response?.error || "Failed to update quest rumor setting.");
        return;
      }
      setEnabled(Boolean(response.enabled));
    } catch (error) {
      console.error("[Settings] Failed to update quest rumor setting", error);
      setEnabled(previous);
      setIsError(true);
      setStatus("Failed to update quest rumor setting.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <SettingRow
        title="Nearby quest rumors"
        description="NPC gossip about nearby quest objectives."
        control={
          <SettingToggle
            checked={enabled}
            disabled={saving || !loaded}
            ariaLabel="Nearby quest rumors"
            onChange={(next) => void toggle(next)}
          />
        }
      />
      {status && (
        <SettingsText tone={isError ? "danger" : "success"}>
          {status}
        </SettingsText>
      )}
    </>
  );
}

function GameplayPanel({ config, onConfigChange }: ConfigPanelProps) {
  const patch = config.uiOptions.nameplateDistancePatch;
  const monsterRange = clampMonsterNameplateRange(
    patch?.monsterRange ?? MIN_MONSTER_NAMEPLATE_RANGE,
  );

  const updateRange = (nextRange: number) => {
    onConfigChange({
      ...config,
      uiOptions: {
        ...config.uiOptions,
        nameplateDistancePatch: {
          ...patch,
          enabled: true,
          playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
          monsterRange: nextRange,
        },
      },
    });
  };

  const applyRange = (nextRange: number) => {
    // The in-game settings page is a CEF surface, so it does not expose the
    // launcher's Electron/Tauri bridge directly. `invoke` relays the command
    // through the launcher in that case, which lets the running game receive
    // the new range without a restart.
    if (!isTauri && !isCefInGame) return;
    invoke("apply_nameplate_distance_patch", {
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: nextRange,
    }).catch((err) =>
      console.error("[Settings] Failed to apply nameplate distance", err),
    );
  };

  return (
    <>
      <SettingsSectionLabel>Monster nameplates</SettingsSectionLabel>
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
        onCommit={(next) => {
          const clamped = clampMonsterNameplateRange(next);
          updateRange(clamped);
          applyRange(clamped);
        }}
      />

      <SettingsSectionLabel>Rumors</SettingsSectionLabel>
      <QuestRumorsSetting />

      <SettingsSectionLabel>Realm combat</SettingsSectionLabel>
      <KillSpamSetting />

      <SettingsSectionLabel>Inventory window</SettingsSectionLabel>
      <SettingRow
        title="Resizable inventory window"
        description="Drag the grip at the top-right of the inventory window to enlarge it, with sharp text at any size. Double-click the grip to reset. Applies the next time the game starts."
        control={
          <SettingToggle
            checked={config.uiOptions.statsPanelScaleEnabled ?? true}
            ariaLabel="Resizable inventory window"
            onChange={(next) =>
              onConfigChange({
                ...config,
                uiOptions: {
                  ...config.uiOptions,
                  statsPanelScaleEnabled: next,
                },
              })
            }
          />
        }
      />

      <SettingsSectionLabel>Icons</SettingsSectionLabel>
      <SettingRow
        title="Classic spell and style icons"
        description="Use the Shrouded Isles icons, with their borders painted into each picture, instead of the newer icons. Spells and styles that came later keep their newer icons. Applies the next time the game starts."
        control={
          <SettingToggle
            checked={config.uiOptions.legacyIconsEnabled ?? false}
            ariaLabel="Classic spell and style icons"
            onChange={(next) =>
              onConfigChange({
                ...config,
                uiOptions: {
                  ...config.uiOptions,
                  legacyIconsEnabled: next,
                },
              })
            }
          />
        }
      />

      <SettingsSectionLabel>Weather</SettingsSectionLabel>
      <SettingRow
        title="Storm effects"
        description="Heavy rain, snow and blizzards, storm haze that cuts visibility, lightning and thunder when the realm's storms pass over you. Applies the next time the game starts."
        control={
          <SettingToggle
            checked={config.uiOptions.weatherEffectsEnabled ?? true}
            ariaLabel="Storm effects"
            onChange={(next) =>
              onConfigChange({
                ...config,
                uiOptions: {
                  ...config.uiOptions,
                  weatherEffectsEnabled: next,
                },
              })
            }
          />
        }
      />
      {(config.uiOptions.weatherEffectsEnabled ?? true) && (
        <SettingRow
          title="Low-cost storm effects"
          description="For older graphics cards: simpler settled snow, wet ground and fog, and no sun shafts."
          control={
            <SettingToggle
              checked={config.uiOptions.weatherEffectsLowCost ?? false}
              ariaLabel="Low-cost storm effects"
              onChange={(next) =>
                onConfigChange({
                  ...config,
                  uiOptions: {
                    ...config.uiOptions,
                    weatherEffectsLowCost: next,
                  },
                })
              }
            />
          }
        />
      )}

      <SettingsSectionLabel>Keyboard</SettingsSectionLabel>
      <SettingRow
        title="Ctrl+V clipboard paste"
        description="Paste clipboard text into DAoC chat. Large clipboards are limited to 2,048 characters; disable this if you do not use it."
        control={
          <SettingToggle
            checked={config.uiOptions.clipboardPasteEnabled ?? true}
            ariaLabel="Ctrl+V clipboard paste"
            onChange={(next) =>
              onConfigChange({
                ...config,
                uiOptions: {
                  ...config.uiOptions,
                  clipboardPasteEnabled: next,
                },
              })
            }
          />
        }
      />
      <SettingRow
        title="Blackthorn keybindings"
        description="Type /keyboard in game and bind Craft or BTMap. The game bridge handles these keys directly."
        control={<SettingsText bold>/keyboard</SettingsText>}
      />
    </>
  );
}

// -- General interface -------------------------------------------------------

function InterfacePanel({ config, onConfigChange }: ConfigPanelProps) {
  const { playerInfo } = usePlayerInfo();
  const writePlayerSetting = usePlayerSettingWriter();

  const setUiOption = <K extends keyof Config["uiOptions"]>(
    key: K,
    value: Config["uiOptions"][K],
  ) => {
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, [key]: value },
    });
  };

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
    writePlayerSetting({ isTipsEnabled: next });
    void toggleTips(next).catch((err) =>
      console.warn("[Settings] Failed to toggle tips", err),
    );
  };

  const [scoutWindowAutoOpen, setScoutWindowAutoOpen] = useState(
    () => playerInfo?.isScoutWindowAutoOpen ?? true,
  );
  useEffect(() => {
    if (playerInfo?.isScoutWindowAutoOpen !== undefined) {
      setScoutWindowAutoOpen(playerInfo.isScoutWindowAutoOpen);
    }
  }, [playerInfo?.isScoutWindowAutoOpen]);

  const onToggleScoutWindow = (next: boolean) => {
    setScoutWindowAutoOpen(next);
    writePlayerSetting({ isScoutWindowAutoOpen: next });
    void toggleScoutWindowAutoOpen(next).catch((err) =>
      console.warn("[Settings] Failed to toggle scout window auto-open", err),
    );
  };

  const autoOpen = normalizeAutoOpenOverrides(
    config.uiOptions.btuiAutoOpenWindows,
  );
  const presentation = config.uiOptions.btuiDisplayMode ?? {
    mode: "inGame" as const,
  };

  return (
    <>
      <SettingsSectionLabel>Display</SettingsSectionLabel>
      <SettingRow
        title="BTUI location"
        description="Show Blackthorn windows inside DAoC or as desktop windows on another monitor. Changes apply on the next game launch."
        control={
          <SettingsSelect
            value={presentation.mode}
            ariaLabel="BTUI location"
            options={[
              { value: "inGame", label: "Inside DAoC" },
              { value: "companion", label: "Companion display" },
            ]}
            onChange={(value) =>
              setUiOption("btuiDisplayMode", {
                mode: value === "companion" ? "companion" : "inGame",
              })
            }
          />
        }
      />
      <SettingRow
        title="Show tips on login"
        description="Display the tips window when you log in and start horse routes."
        control={
          <SettingToggle
            checked={tipsEnabled}
            ariaLabel="Show tips on login"
            onChange={onToggleTips}
          />
        }
      />
      <SettingRow
        title="Open Scout Window automatically"
        description="Open the scouting report window whenever you receive new intel. When off, reports only go to chat; /scout still opens the window."
        control={
          <SettingToggle
            checked={scoutWindowAutoOpen}
            ariaLabel="Open Scout Window automatically"
            onChange={onToggleScoutWindow}
          />
        }
      />
      <SettingsSubSectionLabel
        title="Open on login"
        description="Blackthorn UI windows that open by themselves once you are in game."
      />
      <SettingsToggleGrid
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
    </>
  );
}

// -- Mini menu ---------------------------------------------------------------

function MiniMenuPanel({ config, onConfigChange }: ConfigPanelProps) {
  const { playerInfo } = usePlayerInfo();
  const writePlayerSetting = usePlayerSettingWriter();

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
    writePlayerSetting({ isBtuiMenuEnabled: next });
    void toggleBtuiMenuOnLogin(next).catch((err) =>
      console.warn("[Settings] Failed to toggle BTUI menu on login", err),
    );

    // Turning it on mid-session means the menu is wanted now, not only at the
    // next login. Turning it off leaves the menu up: it has a close button of
    // its own for that.
    if (next) showWindowIfInGame("BTMenu");
  };

  return (
    <>
      <SettingRow
        title="Show BTUI Menu on login"
        description="Open the Blackthorn UI menu automatically when you log in."
        control={
          <SettingToggle
            checked={btuiMenuEnabled}
            ariaLabel="Show BTUI Menu on login"
            onChange={onToggleBtuiMenu}
          />
        }
      />

      <SettingsSectionLabel>Layout</SettingsSectionLabel>
      <SettingRow
        title="Vertical BTUI menu"
        description="Stack the BTUI menu icons in a column instead of a row."
        divider={false}
        control={
          <SettingToggle
            checked={menuLayout.orientation === "vertical"}
            ariaLabel="Vertical BTUI menu"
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
            ariaLabel="Hide BTUI menu labels"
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

      <SettingsSubSectionLabel
        title="Menu buttons"
        description="Which buttons show up in the BTUI menu."
      />
      <SettingsToggleGrid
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

// -- Compass -----------------------------------------------------------------

function CompassPanel({ config, onConfigChange }: ConfigPanelProps) {
  // The compass is a window of its own, so every change is broadcast as well as
  // written, the same way the BTUI menu's layout is. The store is what the
  // compass is actually reading, so it is also what is shown here.
  const settings = useCompassSettings();

  const applySettings = (next: CompassSettings) => {
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, compassSettings: next },
    });
    emitCompassSettings(next);
  };

  const update = (patch: Partial<CompassSettings>) =>
    applySettings(normalizeCompassSettings({ ...settings, ...patch }));

  const markerItems = compassMarkerTypes.map((type) => ({
    id: type,
    label: compassMarkerTypeLabels[type] ?? type,
  }));

  return (
    <>
      <SettingSlider
        title="Width"
        valueLabel={`${settings.width}px`}
        description="How wide the compass ribbon is drawn, before its scale."
        min={MIN_COMPASS_WIDTH}
        max={MAX_COMPASS_WIDTH}
        step={10}
        value={settings.width}
        minLabel={`${MIN_COMPASS_WIDTH}px · Narrow`}
        maxLabel={`${MAX_COMPASS_WIDTH}px · Wide`}
        onChange={(width) => update({ width })}
      />
      <SettingSlider
        title="Arc"
        valueLabel={`${settings.fieldOfView}°`}
        description="Degrees of arc the ribbon spans, centred on where you are looking."
        min={MIN_COMPASS_FOV}
        max={MAX_COMPASS_FOV}
        step={10}
        value={settings.fieldOfView}
        minLabel={`${MIN_COMPASS_FOV}° · Tight`}
        maxLabel={`${MAX_COMPASS_FOV}° · Wide`}
        onChange={(fieldOfView) => update({ fieldOfView })}
      />
      <SettingSlider
        title="Range"
        valueLabel={settings.range}
        description="Markers further away than this are left off the compass."
        min={MIN_COMPASS_RANGE}
        max={MAX_COMPASS_RANGE}
        step={500}
        value={settings.range}
        minLabel={`${MIN_COMPASS_RANGE} · Near`}
        maxLabel={`${MAX_COMPASS_RANGE} · Far`}
        onChange={(range) => update({ range })}
      />
      <SettingSlider
        title="Scale"
        valueLabel={`${Math.round(settings.scale * 100)}%`}
        description="Size multiplier for the whole compass, icons and labels alike."
        min={MIN_COMPASS_SCALE}
        max={MAX_COMPASS_SCALE}
        step={COMPASS_SCALE_STEP}
        value={settings.scale}
        minLabel={`${Math.round(MIN_COMPASS_SCALE * 100)}% · Smallest`}
        maxLabel={`${Math.round(MAX_COMPASS_SCALE * 100)}% · Largest`}
        onChange={(scale) => update({ scale })}
      />

      <SettingsSectionLabel>Display</SettingsSectionLabel>
      <SettingRow
        title="Compass points"
        description="Draw the cardinal letters and degree ticks along the ribbon."
        divider={false}
        control={
          <SettingToggle
            checked={settings.showCardinals}
            ariaLabel="Compass points"
            onChange={(showCardinals) => update({ showCardinals })}
          />
        }
      />
      <SettingRow
        title="Distances"
        description="Show how far away each marker is under its icon."
        divider={false}
        control={
          <SettingToggle
            checked={settings.showDistances}
            ariaLabel="Distances"
            onChange={(showDistances) => update({ showDistances })}
          />
        }
      />
      <SettingRow
        title="Names"
        description="Show each marker's name above its icon."
        divider={false}
        control={
          <SettingToggle
            checked={settings.showNames}
            ariaLabel="Names"
            onChange={(showNames) => update({ showNames })}
          />
        }
      />
      <SettingRow
        title="Pin what's behind"
        description="Keep markers outside the arc pinned to the nearest edge instead of dropping them."
        divider={false}
        control={
          <SettingToggle
            checked={settings.pinOffScreen}
            ariaLabel="Pin what's behind"
            onChange={(pinOffScreen) => update({ pinOffScreen })}
          />
        }
      />
      <SettingRow
        title="Backing plate"
        description="Draw the ribbon's backing plate. Off leaves only the icons and ticks."
        control={
          <SettingToggle
            checked={settings.showBackground}
            ariaLabel="Backing plate"
            onChange={(showBackground) => update({ showBackground })}
          />
        }
      />

      <SettingsSubSectionLabel
        title="Markers"
        description="What the compass points at."
      />
      <SettingsToggleGrid
        items={markerItems}
        isEnabled={(item) =>
          settings.markerVisibility[item.id as MapMarkerType] === true
        }
        onToggled={(item, next) =>
          update({
            markerVisibility: {
              ...settings.markerVisibility,
              [item.id]: next,
            },
          })
        }
      />

      <SettingsButton
        fullWidth
        onClick={() => applySettings(normalizeCompassSettings(undefined))}
      >
        Reset compass settings
      </SettingsButton>
    </>
  );
}

// -- Effect windows ----------------------------------------------------------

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
      <SettingsSectionLabel>{title}</SettingsSectionLabel>
      <SettingRow
        title="Vertical layout"
        control={
          <SettingToggle
            checked={layout.orientation === "vertical"}
            ariaLabel={`${title} vertical layout`}
            onChange={(next) => {
              const orientation: StatusEffectsOrientation = next
                ? "vertical"
                : "horizontal";
              update("orientation", orientation);
            }}
          />
        }
      />
      <SettingRow
        title="Fill right to left"
        control={
          <SettingToggle
            checked={layout.fillX === "rightToLeft"}
            ariaLabel={`${title} fill right to left`}
            onChange={(next) => {
              const fillX: StatusEffectsFillX = next
                ? "rightToLeft"
                : "leftToRight";
              update("fillX", fillX);
            }}
          />
        }
      />
      <SettingRow
        title="Fill bottom to top"
        control={
          <SettingToggle
            checked={layout.fillY === "bottomToTop"}
            ariaLabel={`${title} fill bottom to top`}
            onChange={(next) => {
              const fillY: StatusEffectsFillY = next
                ? "bottomToTop"
                : "topToBottom";
              update("fillY", fillY);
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
            ariaLabel={`${title} show window size`}
            onChange={(next) => update("showBounds", next)}
          />
        }
      />
      <SettingsButton fullWidth onClick={snapToCenterX}>
        Snap to X center
      </SettingsButton>
    </div>
  );
}

function EffectsPanel({ config, onConfigChange }: ConfigPanelProps) {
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

  // Owned per character by the game server: the client is told to hide its
  // icons on login, so PlayerInfo is the truth whenever it is there. The
  // launcher's settings window is often open with no character loaded, which is
  // what the config.json copy is for — the last answer the server gave, shown
  // until a live one arrives rather than a default that reads as "off".
  const { playerInfo } = usePlayerInfo();
  const writePlayerSetting = usePlayerSettingWriter();
  const storedHideGameIcons = config.uiOptions.hideClientEffectIcons ?? false;
  const [hideGameIcons, setHideGameIcons] = useState(
    () => playerInfo?.isHidingClientEffects ?? storedHideGameIcons,
  );
  useEffect(() => {
    setHideGameIcons(playerInfo?.isHidingClientEffects ?? storedHideGameIcons);
  }, [playerInfo?.isHidingClientEffects, storedHideGameIcons]);

  const applyHideGameIcons = (hidden: boolean) => {
    setHideGameIcons(hidden);
    writePlayerSetting({ isHidingClientEffects: hidden });
    setUiOption("hideClientEffectIcons", hidden);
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
        console.warn("[Settings] Failed to toggle game effect icons", err),
      );
  };

  return (
    <>
      <SettingsSectionLabel>Enable Effect Windows</SettingsSectionLabel>
      <SettingsToggleGrid
        items={EFFECT_AUTO_OPEN_WINDOWS}
        isEnabled={(entry) => isAutoOpenEnabled(entry, autoOpen)}
        onToggled={setAutoOpen}
      />

      <SettingRow
        title="Hide game client icons"
        description="Hide the effect icons the game client draws itself, which these windows replace."
        control={
          <SettingToggle
            checked={hideGameIcons}
            ariaLabel="Hide game client icons"
            onChange={onToggleGameClientIcons}
          />
        }
      />

      <SettingsSectionLabel>Windows</SettingsSectionLabel>
      <SettingsText tone="muted">
        Buffs are the effects running on you, debuffs the ones running against
        you. The two are separate windows, so each is placed and sized on its
        own — the widths and heights below are counted in icons.
      </SettingsText>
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

// -- UI backups --------------------------------------------------------------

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
      <SettingsEmptyState>
        UI backups are only available in the Blackthorn launcher app.
      </SettingsEmptyState>
    );
  }

  const iniCount = data?.iniFiles.length ?? 0;
  const backups = data?.backups ?? [];

  return (
    <>
      <SettingsSectionLabel>Your UI layout files</SettingsSectionLabel>
      {data && !data.exists ? (
        <SettingsText tone="muted">
          No Blackthorn UI folder found yet. Log in to the game once so the
          client creates your character layout files, then come back here.
        </SettingsText>
      ) : (
        <SettingsText>
          {plural(iniCount, "character UI file")} found in your Blackthorn
          folder.
        </SettingsText>
      )}
      <SettingsButton
        disabled={busy || !data?.exists || iniCount === 0}
        onClick={() => void onBackup()}
      >
        {busy ? "Working…" : "Back up now"}
      </SettingsButton>
      {status && (
        <SettingsText tone={isError ? "danger" : "success"}>
          {status}
        </SettingsText>
      )}

      <SettingsSectionLabel>Saved backups</SettingsSectionLabel>
      {backups.length === 0 ? (
        <SettingsEmptyState>No backups yet.</SettingsEmptyState>
      ) : (
        backups.map((entry) => (
          <SettingRow
            key={entry.name}
            title={formatBackupTime(entry)}
            description={plural(entry.fileCount, "file")}
            control={
              <SettingsButton
                disabled={busy}
                onClick={() => void onRestore(entry)}
              >
                Restore
              </SettingsButton>
            }
          />
        ))
      )}
    </>
  );
}

// -- INI panels --------------------------------------------------------------

interface NewCharacterPanelDefaultStatus {
  width: number;
  height: number;
  customized: boolean;
  canRestore: boolean;
}

interface PanelSnapshotEntry {
  name: string;
  displayName: string;
  sourceCharacter: string;
  createdAtMs: number;
  sizeBytes: number;
  sections: string[];
  width?: number;
  height?: number;
}

const RELOG_REQUIRED_SECTIONS = new Set(["Chat", "NameOptions"]);

interface SectionPickerProps {
  sections: string[];
  selected: string[];
  onChange: (next: string[]) => void;
  showRelogHint?: boolean;
}

function SectionPicker({
  sections,
  selected,
  onChange,
  showRelogHint,
}: SectionPickerProps) {
  const toggle = (section: string) => {
    onChange(
      selected.includes(section)
        ? selected.filter((s) => s !== section)
        : [...selected, section],
    );
  };
  const sorted = [
    ...sections.filter((s) => !RELOG_REQUIRED_SECTIONS.has(s)),
    ...sections.filter((s) => RELOG_REQUIRED_SECTIONS.has(s)),
  ];
  return (
    <div className="flex flex-wrap gap-2 py-1">
      {sorted.map((section) => (
        <label
          key={section}
          className="flex items-center gap-1 cursor-pointer text-sm text-neutral-200 select-none"
        >
          <input
            type="checkbox"
            checked={selected.includes(section)}
            onChange={() => toggle(section)}
            className="accent-current"
          />
          {section}
          {showRelogHint && RELOG_REQUIRED_SECTIONS.has(section)
            ? " (on logout)"
            : ""}
        </label>
      ))}
    </div>
  );
}

type PickerMode =
  | { kind: "create" }
  | { kind: "apply"; snapshotName: string; target: "current" | "all" };

function IniSettingsPanel() {
  const { playerInfo } = usePlayerInfo();
  const characterName =
    playerInfo?.isValid && playerInfo.name ? playerInfo.name.trim() : "";

  // Snapshot list
  const [snapshots, setSnapshots] = useState<PanelSnapshotEntry[]>([]);
  const [snapshotsLoaded, setSnapshotsLoaded] = useState(false);

  // Section picker state
  const [pickerMode, setPickerMode] = useState<PickerMode | null>(null);
  const [pickerSections, setPickerSections] = useState<string[]>([]);
  const [pickerSelected, setPickerSelected] = useState<string[]>([]);
  const [pendingDelete, setPendingDelete] = useState<PanelSnapshotEntry | null>(
    null,
  );
  const [pendingRestoreDefault, setPendingRestoreDefault] = useState(false);
  const [pendingApplyAll, setPendingApplyAll] =
    useState<PanelSnapshotEntry | null>(null);

  // Status
  const [status, setStatus] = useState("");
  const [isError, setIsError] = useState(false);
  const [busy, setBusy] = useState(false);

  // Panel defaults
  const [defaultStatus, setDefaultStatus] =
    useState<NewCharacterPanelDefaultStatus | null>(null);

  const refreshSnapshots = useCallback(async () => {
    if (!isTauri && !isCefInGame) return;
    try {
      const list = await invoke<PanelSnapshotEntry[]>("list_panel_snapshots");
      setSnapshots(list);
      setSnapshotsLoaded(true);
    } catch (err) {
      console.error("[INI panels] failed to list snapshots", err);
      setSnapshotsLoaded(true);
    }
  }, []);

  const refreshDefault = useCallback(async () => {
    if (!characterName) {
      setDefaultStatus(null);
      return;
    }
    try {
      setDefaultStatus(
        await invoke<NewCharacterPanelDefaultStatus>(
          "get_new_character_panel_default_status",
        ),
      );
    } catch (error) {
      console.error("[INI panels] failed to read new-character default", error);
      setDefaultStatus(null);
    }
  }, [characterName]);

  useEffect(() => {
    void refreshSnapshots();
    void refreshDefault();
  }, [refreshSnapshots, refreshDefault]);

  // --- Create snapshot flow ---

  const openCreatePicker = async () => {
    setStatus("");
    setIsError(false);
    let sections: string[] = [];
    if (characterName) {
      try {
        sections = await invoke<string[]>("list_character_ini_sections", {
          characterName,
        });
      } catch {
        // list_character_ini_sections may be unavailable in CEF; use known DAoC sections
        // (extractNamedSection skips any that don't exist for this character)
        sections = [
          "Panels",
          "Chat",
          "Quickbar",
          "Quickbar2",
          "Quickbar3",
          "Macros",
          "QuickBinds",
          "NameOptions",
          "Camera",
          "ToolTips",
          "HouseHelp",
        ];
      }
    }
    if (sections.length === 0) sections = ["Panels"];
    setPickerSections(sections);
    setPickerSelected([...sections]);
    setPickerMode({ kind: "create" });
  };

  const confirmCreate = async () => {
    if (!characterName) return;
    setBusy(true);
    setStatus("");
    setIsError(false);
    const sections = pickerSelected.length > 0 ? pickerSelected : ["Panels"];
    setPickerMode(null);
    try {
      await invoke("snapshot_character_panels", { characterName, sections });
      setStatus("Snapshot saved.");
      await refreshSnapshots();
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
    } finally {
      setBusy(false);
    }
  };

  // --- Apply snapshot flow ---

  const openApplyPicker = (
    entry: PanelSnapshotEntry,
    target: "current" | "all",
  ) => {
    setStatus("");
    setIsError(false);
    const sections = entry.sections.length > 0 ? entry.sections : ["Panels"];
    setPickerSections(sections);
    setPickerSelected([...sections]);
    setPickerMode({ kind: "apply", snapshotName: entry.name, target });
  };

  const confirmApply = async () => {
    if (pickerMode?.kind !== "apply") return;
    const { snapshotName, target } = pickerMode;
    setBusy(true);
    setStatus("");
    setIsError(false);
    const sections = pickerSelected.length > 0 ? pickerSelected : undefined;
    setPickerMode(null);
    try {
      if (target === "all") {
        const { deferredFor } = await invoke<{ deferredFor: string[] }>(
          "apply_panel_snapshot_to_all",
          { snapshotName, sections },
        );
        setStatus(
          deferredFor.length > 0
            ? sections?.includes("Panels")
              ? "Snapshot applied to all characters. Log out without editing the UI to also apply chat window settings to the current character."
              : "Snapshot applied to all characters. Some settings will apply only after you log out."
            : "Snapshot applied to all characters. Relog each character to see changes.",
        );
      } else {
        const { deferred } = await invoke<{ deferred: string[] }>(
          "apply_panel_snapshot",
          {
            characterName,
            snapshotName,
            sections,
          },
        );
        setStatus(
          deferred.includes("Panels")
            ? "Snapshot applied. Panel positions are live. Log out now before editing the UI to also apply chat window settings."
            : deferred.length > 0
              ? "Snapshot applied. Some settings will apply only after you log out."
              : "Snapshot applied. Relog your character to see changes. Do not use 'Save as default' until after relogging.",
        );
      }
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
      // File may have been deleted externally — refresh so the stale entry disappears.
      if (String(err).includes("ENOENT")) await refreshSnapshots();
    } finally {
      setBusy(false);
    }
  };

  const cancelPicker = () => setPickerMode(null);

  // --- Delete snapshot ---

  const onDelete = (entry: PanelSnapshotEntry) => setPendingDelete(entry);

  const confirmDelete = async () => {
    if (!pendingDelete) return;
    const entry = pendingDelete;
    setPendingDelete(null);
    setBusy(true);
    setStatus("");
    setIsError(false);
    try {
      await invoke("delete_panel_snapshot", { snapshotName: entry.name });
      setStatus("Snapshot deleted.");
      await refreshSnapshots();
    } catch (err) {
      setIsError(true);
      setStatus(String(err));
    } finally {
      setBusy(false);
    }
  };

  // --- Panel defaults ---

  const saveAsDefault = async () => {
    if (!characterName || !defaultStatus) return;
    if (defaultStatus.customized) {
      const message = `Replace the customized new-character panel default for ${defaultStatus.width}×${defaultStatus.height} with ${characterName}'s current layout?`;
      const ok = isCefInGame
        ? window.confirm(message)
        : await confirm(message, {
            title: "Replace new-character default?",
            kind: "warning",
          });
      if (!ok) return;
    }
    setBusy(true);
    setIsError(false);
    setStatus("");
    try {
      const next = await invoke<NewCharacterPanelDefaultStatus>(
        "save_new_character_panel_default",
        { characterName },
      );
      setDefaultStatus(next);
      setStatus(
        `${characterName}'s panels are now the default for new characters at ${next.width}×${next.height}.`,
      );
    } catch (error) {
      setIsError(true);
      setStatus(String(error));
    } finally {
      setBusy(false);
    }
  };

  const restoreDefault = async () => {
    if (!defaultStatus) return;
    const message = `Restore the original game panel default for ${defaultStatus.width}×${defaultStatus.height}?`;
    const ok = isCefInGame
      ? window.confirm(message)
      : await confirm(message, {
          title: "Restore game default?",
          kind: "warning",
        });
    if (!ok) return;
    setBusy(true);
    setIsError(false);
    setStatus("");
    try {
      const next = await invoke<NewCharacterPanelDefaultStatus>(
        "restore_new_character_panel_default",
      );
      setDefaultStatus(next);
      setStatus(
        `Restored the game panel default for ${next.width}×${next.height}.`,
      );
    } catch (error) {
      setIsError(true);
      setStatus(String(error));
    } finally {
      setBusy(false);
    }
  };

  if (!isTauri && !isCefInGame) {
    return (
      <SettingsEmptyState>
        Panel snapshots are only available in the Blackthorn launcher app.
      </SettingsEmptyState>
    );
  }

  const isPickerOpen = pickerMode !== null;
  const isPendingDeleteOpen = pendingDelete !== null;
  const isPendingApplyAllOpen = pendingApplyAll !== null;

  const doRestoreDefault = async () => {
    setPendingRestoreDefault(false);
    setBusy(true);
    setIsError(false);
    setStatus("");
    try {
      const next = await invoke<NewCharacterPanelDefaultStatus>(
        "restore_new_character_panel_default",
      );
      setDefaultStatus(next);
      setStatus(
        `Restored the game panel default for ${next.width}×${next.height}.`,
      );
    } catch (error) {
      setIsError(true);
      setStatus(String(error));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <SettingsSectionLabel>Panel snapshots</SettingsSectionLabel>
      <SettingsText tone="muted">
        Save a character's panel layout as a named snapshot, then apply it to
        any character — or all characters at once.
      </SettingsText>

      {/* Action bar */}
      <div style={{ display: "flex", gap: 6, marginBottom: 4 }}>
        <SettingsButton
          disabled={
            busy ||
            !characterName ||
            isPickerOpen ||
            isPendingDeleteOpen ||
            isPendingApplyAllOpen
          }
          onClick={() => void openCreatePicker()}
        >
          Create new snapshot
        </SettingsButton>
      </div>

      {/* Inline section picker */}
      {isPickerOpen && (
        <div
          className="border border-current rounded p-3 mb-2"
          style={{ opacity: 0.9 }}
        >
          <SettingsText bold>
            {pickerMode?.kind === "create"
              ? "Choose sections to save:"
              : "Choose sections to apply:"}
          </SettingsText>
          <SectionPicker
            sections={pickerSections}
            selected={pickerSelected}
            onChange={setPickerSelected}
            showRelogHint={pickerMode?.kind !== "create"}
          />
          <div style={{ display: "flex", gap: 6, marginTop: 6 }}>
            <SettingsButton
              disabled={busy || pickerSelected.length === 0}
              onClick={() =>
                void (pickerMode?.kind === "create"
                  ? confirmCreate()
                  : confirmApply())
              }
            >
              {pickerMode?.kind === "create" ? "Save snapshot" : "Apply"}
            </SettingsButton>
            <SettingsButton disabled={busy} onClick={cancelPicker}>
              Cancel
            </SettingsButton>
          </div>
        </div>
      )}

      {/* "Apply to all" confirmation */}
      {isPendingApplyAllOpen && (
        <div
          className="border border-current rounded p-3 mb-2"
          style={{ opacity: 0.9 }}
        >
          <SettingsText bold>
            This will overwrite those sections on all your existing chars.
            Confirm?
          </SettingsText>
          <div style={{ display: "flex", gap: 6, marginTop: 6 }}>
            <SettingsButton
              disabled={busy}
              onClick={() => {
                openApplyPicker(pendingApplyAll!, "all");
                setPendingApplyAll(null);
              }}
            >
              Confirm
            </SettingsButton>
            <SettingsButton
              disabled={busy}
              onClick={() => setPendingApplyAll(null)}
            >
              Cancel
            </SettingsButton>
          </div>
        </div>
      )}

      {/* Inline delete confirmation */}
      {isPendingDeleteOpen && (
        <div
          className="border border-current rounded p-3 mb-2"
          style={{ opacity: 0.9 }}
        >
          <SettingsText bold>
            Delete &quot;{pendingDelete?.displayName}&quot;?
          </SettingsText>
          <div style={{ display: "flex", gap: 6, marginTop: 6 }}>
            <SettingsButton
              disabled={busy}
              onClick={() => void confirmDelete()}
            >
              Delete
            </SettingsButton>
            <SettingsButton
              disabled={busy}
              onClick={() => setPendingDelete(null)}
            >
              Cancel
            </SettingsButton>
          </div>
        </div>
      )}

      {status && (
        <SettingsText tone={isError ? "danger" : "success"}>
          {status}
        </SettingsText>
      )}

      {/* Snapshot list */}
      {snapshotsLoaded && snapshots.length === 0 && (
        <SettingsEmptyState>No snapshots yet.</SettingsEmptyState>
      )}
      {snapshots.map((entry) => {
        const date = new Date(entry.createdAtMs).toLocaleString();
        const res =
          entry.width && entry.height ? `${entry.width}×${entry.height}` : null;
        const sectionList =
          entry.sections.length > 0 ? entry.sections.join(", ") : "Panels";
        const description = [date, res, sectionList]
          .filter(Boolean)
          .join(" · ");
        return (
          <SettingRow
            key={entry.name}
            title={entry.displayName}
            description={description}
            control={
              <div style={{ display: "flex", gap: 4 }}>
                <SettingsButton
                  disabled={
                    busy ||
                    !characterName ||
                    isPickerOpen ||
                    isPendingDeleteOpen ||
                    isPendingApplyAllOpen
                  }
                  onClick={() => openApplyPicker(entry, "current")}
                >
                  Apply
                </SettingsButton>
                <SettingsButton
                  disabled={
                    busy ||
                    isPickerOpen ||
                    isPendingDeleteOpen ||
                    isPendingApplyAllOpen
                  }
                  onClick={() => setPendingApplyAll(entry)}
                >
                  All chars
                </SettingsButton>
                <SettingsButton
                  disabled={
                    busy ||
                    isPickerOpen ||
                    isPendingDeleteOpen ||
                    isPendingApplyAllOpen
                  }
                  onClick={() => onDelete(entry)}
                >
                  Delete
                </SettingsButton>
              </div>
            }
          />
        );
      })}

      {/* Panel defaults */}
      <SettingsSectionLabel>Panel defaults</SettingsSectionLabel>
      <SettingsText tone="muted">
        After applying a snapshot, relog before saving or restoring panel
        defaults.
      </SettingsText>
      {characterName && defaultStatus ? (
        <SettingsText>
          Use <strong>{characterName}</strong>'s current panel layout for new
          characters at{" "}
          <strong>
            {defaultStatus.width}×{defaultStatus.height}
          </strong>
          . Existing characters won't change.
        </SettingsText>
      ) : (
        <SettingsEmptyState>
          Log into a character so the game can report its current resolution.
        </SettingsEmptyState>
      )}
      {defaultStatus?.customized && !defaultStatus.canRestore && (
        <SettingsText tone="danger">
          The original default backup is missing or invalid, so this resolution
          cannot be restored automatically.
        </SettingsText>
      )}
      {pendingRestoreDefault && (
        <div
          className="border border-current rounded p-3 mb-2"
          style={{ opacity: 0.9 }}
        >
          <SettingsText bold>
            Restore the game default for {defaultStatus?.width}×
            {defaultStatus?.height}?
          </SettingsText>
          <div style={{ display: "flex", gap: 6, marginTop: 6 }}>
            <SettingsButton
              disabled={busy}
              onClick={() => void doRestoreDefault()}
            >
              Restore
            </SettingsButton>
            <SettingsButton
              disabled={busy}
              onClick={() => setPendingRestoreDefault(false)}
            >
              Cancel
            </SettingsButton>
          </div>
        </div>
      )}
      <div style={{ display: "flex", gap: 6 }}>
        <SettingsButton
          disabled={busy || !characterName || !defaultStatus}
          onClick={() => void saveAsDefault()}
        >
          {busy
            ? "Working…"
            : `Save ${characterName || "current character"}'s panels as default`}
        </SettingsButton>
        <SettingsButton
          disabled={
            busy || !defaultStatus?.canRestore || !defaultStatus.customized
          }
          onClick={
            isCefInGame
              ? () => setPendingRestoreDefault(true)
              : () => void restoreDefault()
          }
        >
          Restore game default
        </SettingsButton>
      </div>
      {status && (
        <SettingsText tone={isError ? "danger" : "success"}>
          {status}
        </SettingsText>
      )}
    </>
  );
}

// -- Moving opacity ----------------------------------------------------------

/**
 * Which windows fade while the player runs, and how far.
 *
 * These are window settings rather than launcher settings, so they are written
 * through the shared window settings store rather than this window's config
 * snapshot: the windows themselves are other surfaces, and the store is what a
 * change reaches them through while they are open.
 */
function MovingOpacityPanel() {
  const [movingOpacity, updateMovingOpacity] = useWindowSettings(
    "movingOpacity",
    DEFAULT_MOVING_OPACITY,
  );

  return (
    <>
      <SettingsSectionLabel>Windows</SettingsSectionLabel>
      <SettingsText tone="muted">
        A window turned on here fades while your character is moving and returns
        to its own opacity as soon as you stop.
      </SettingsText>
      <SettingsToggleGrid
        items={MOVING_OPACITY_WINDOWS}
        isEnabled={(entry) => isMovingOpacityEnabled(movingOpacity, entry.id)}
        onToggled={(entry, next) =>
          updateMovingOpacity({
            windows: { ...movingOpacity.windows, [entry.id]: next },
          })
        }
      />
      <SettingsSectionLabel>Opacity while moving</SettingsSectionLabel>
      <SettingSlider
        title="Moving opacity"
        valueLabel={`${Math.round(movingOpacity.opacity * 100)}%`}
        description="How visible the windows above are while you move. Each window keeps its own opacity for when you stand still."
        min={MIN_WINDOW_OPACITY_MOVING}
        max={MAX_WINDOW_OPACITY}
        step={0.05}
        value={movingOpacity.opacity}
        minLabel="0% · Invisible"
        maxLabel="100% · No fade"
        onChange={(next) => updateMovingOpacity({ opacity: next })}
      />
    </>
  );
}

// -- Sounds ------------------------------------------------------------------

const WEATHER_SOUND_DEFAULTS: WeatherSoundOptions = {
  version: 2,
  master: 0.35,
  rain: 1,
  roof: 1,
  wind: 1,
  thunder: 1,
};

type WeatherSoundVolume = Exclude<keyof WeatherSoundOptions, "version">;

const WEATHER_SOUND_SLIDERS: {
  key: WeatherSoundVolume;
  title: string;
  description?: string;
}[] = [
  { key: "master", title: "Master volume" },
  { key: "rain", title: "Rain" },
  { key: "roof", title: "Rain on the roof", description: "Under a roof." },
  { key: "wind", title: "Wind", description: "Snow storms and blizzards." },
  { key: "thunder", title: "Thunder" },
];

function SoundsPanel({ config, onConfigChange }: ConfigPanelProps) {
  const sound = { ...WEATHER_SOUND_DEFAULTS, ...config.uiOptions.weatherSound };
  const update = (key: WeatherSoundVolume, next: number) =>
    onConfigChange({
      ...config,
      uiOptions: {
        ...config.uiOptions,
        weatherSound: { ...sound, [key]: Math.round(next * 100) / 100 },
      },
    });

  return (
    <>
      <SettingsSectionLabel>Weather</SettingsSectionLabel>
      {WEATHER_SOUND_SLIDERS.map(({ key, title, description }) => (
        <SettingSlider
          key={key}
          title={title}
          valueLabel={`${Math.round(sound[key] * 100)}%`}
          description={description}
          min={0}
          max={1}
          step={0.05}
          value={sound[key]}
          minLabel="0%"
          maxLabel="100%"
          onChange={(next) => update(key, next)}
        />
      ))}
    </>
  );
}

// -- Category renderer -------------------------------------------------------

/**
 * The panel for a shared category. Anything the host window does not recognise
 * — the launcher's own category, say — is left to the host to draw.
 */
export function SharedSettingsPanel({
  category,
  config,
  onConfigChange,
}: ConfigPanelProps & {
  category: string;
}) {
  switch (category) {
    case "floatingui":
      return (
        <FloatingUiPanel config={config} onConfigChange={onConfigChange} />
      );
    case "gameplay":
      return <GameplayPanel config={config} onConfigChange={onConfigChange} />;
    case "sounds":
      return <SoundsPanel config={config} onConfigChange={onConfigChange} />;
    case "ini":
      return <IniSettingsPanel />;
    case "interface":
      return <InterfacePanel config={config} onConfigChange={onConfigChange} />;
    case "movingopacity":
      return <MovingOpacityPanel />;
    case "minimenu":
      return <MiniMenuPanel config={config} onConfigChange={onConfigChange} />;
    case "effects":
      return <EffectsPanel config={config} onConfigChange={onConfigChange} />;
    case "compass":
      return <CompassPanel config={config} onConfigChange={onConfigChange} />;
    case "backups":
      return <BackupsPanel />;
    default:
      return null;
  }
}
