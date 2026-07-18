import "./../shared.css";

import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  type CSSProperties,
  type ReactNode,
} from "react";
import { readTextFile, writeTextFile } from "@tauri-apps/plugin-fs";
import { invoke } from "@tauri-apps/api/core";
import { confirm } from "@tauri-apps/plugin-dialog";

import { BTText, BTWindowShell } from "../design-system";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { toggleTips } from "../api/tips";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { isTauri } from "../../http/http";
import {
  Config,
  FIXED_NAMEPLATE_PLAYER_RANGE,
  LogFilter,
} from "../../models/config";
import { DEFAULT_KEY_BINDINGS } from "../../hotkeys/hotkeyActions";
import { DEFAULT_FLOATING_UI_APPEARANCE } from "../floating-ui/settings";
import { launcherConfigBaseDir } from "../../storage";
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
    keepBtuiVisibleOnBlur: false,
    btuiWindowMode: "companion",
    linuxGameLaunchMode: "manual",
    linuxGameCustomCommand: "",
    floatingUiEnabled: false,
    showBtuiMenuOnLogin: false,
    floatingUiAppearance: DEFAULT_FLOATING_UI_APPEARANCE,
    nameplateDistancePatch: {
      enabled: true,
      playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
      monsterRange: MIN_MONSTER_NAMEPLATE_RANGE,
    },
  },
  keyBindings: DEFAULT_KEY_BINDINGS,
};

async function readConfig(): Promise<Config> {
  if (!isTauri) return DEFAULT_CONFIG;

  const contents = await readTextFile("config.json", {
    baseDir: launcherConfigBaseDir(),
  });
  const config = JSON.parse(contents) as Config;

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

async function persistConfig(nextConfig: Config) {
  if (!isTauri) return;

  await writeTextFile("config.json", JSON.stringify(nextConfig), {
    baseDir: launcherConfigBaseDir(),
  });
  invoke("set_config", { val: nextConfig }).catch((err) => {
    console.warn("[InGameSettings] Failed to update runtime config", err);
  });
}

type CategoryId =
  | "gameplay"
  | "nameplates"
  | "controls"
  | "interface"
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
    id: "backups",
    label: "UI Backups",
    description: "Back up and restore your character UI layout files.",
    group: "System",
  },
];

const CATEGORIES: CategoryDef[] = ALL_CATEGORIES.filter(
  (category) => category.id !== "backups" || SHOW_UI_BACKUPS,
);

// -- Small presentational building blocks -----------------------------------

function SettingRow({
  title,
  description,
  control,
}: {
  title: string;
  description?: ReactNode;
  control: ReactNode;
}) {
  return (
    <div className="flex items-center justify-between gap-4 border-b border-[#4a4540]/40 px-1 py-[14px] last:border-b-0">
      <div className="min-w-0">
        <div className="ysabeauBold text-[15px] leading-[18px] text-neutral-100">
          {title}
        </div>
        {description && (
          <div className="mt-[3px] text-[12px] leading-[15px] text-neutral-400">
            {description}
          </div>
        )}
      </div>
      <div className="shrink-0">{control}</div>
    </div>
  );
}

function Toggle({
  checked,
  disabled,
  onChange,
}: {
  checked: boolean;
  disabled?: boolean;
  onChange: (next: boolean) => void;
}) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`relative h-[24px] w-[46px] rounded-full border transition-colors disabled:cursor-not-allowed disabled:opacity-45 ${
        checked
          ? "border-[#c7a452]/80 bg-[#3b2d10]"
          : "border-neutral-700 bg-black/60"
      }`}
    >
      <span
        className={`absolute top-[2px] h-[18px] w-[18px] rounded-full transition-all ${
          checked ? "left-[24px] bg-[#f1d88a]" : "left-[2px] bg-neutral-400"
        }`}
      />
    </button>
  );
}

function SectionLabel({ children }: { children: ReactNode }) {
  return (
    <div className="mb-1 mt-5 px-1 text-[10px] uppercase tracking-[0.12em] text-[#8c8172] first:mt-0">
      {children}
    </div>
  );
}

// -- Category panels ---------------------------------------------------------

function GameplayPanel({
  config,
  onConfigChange,
}: {
  config: Config;
  onConfigChange: (next: Config) => void;
}) {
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

  const showBteMenu = Boolean(config.uiOptions.showBtuiMenuOnLogin);
  const onToggleBteMenu = (next: boolean) => {
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, showBtuiMenuOnLogin: next },
    });
  };

  return (
    <>
      <SectionLabel>On login</SectionLabel>
      <SettingRow
        title="Show tips on login"
        description="Display the tips window when you log in and start horse routes."
        control={<Toggle checked={tipsEnabled} onChange={onToggleTips} />}
      />
      <SettingRow
        title="Show BTUI Menu on login"
        description="Open the Blackthorn UI menu automatically when you log in."
        control={<Toggle checked={showBteMenu} onChange={onToggleBteMenu} />}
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
      <div className="px-1 py-[14px]">
        <div className="flex items-center justify-between">
          <div className="ysabeauBold text-[15px] leading-[18px] text-neutral-100">
            Monster distance
          </div>
          <div className="ysabeauBold text-[14px] text-[#f1d88a]">
            {monsterRange}
          </div>
        </div>
        <div className="mt-[3px] text-[12px] leading-[15px] text-neutral-400">
          How far away monster name plates are drawn. Applies to the running
          game immediately.
        </div>
        <input
          type="range"
          className="mt-3 w-full accent-[#c7a452]"
          min={MIN_MONSTER_NAMEPLATE_RANGE}
          max={MAX_MONSTER_NAMEPLATE_RANGE}
          step={100}
          value={monsterRange}
          onChange={(event) =>
            updateRange(clampMonsterNameplateRange(Number(event.target.value)))
          }
          onPointerUp={(event) => commit(Number(event.currentTarget.value))}
          onKeyUp={(event) => commit(Number(event.currentTarget.value))}
        />
        <div className="mt-1 flex justify-between text-[11px] text-[#8c8172]">
          <span>{MIN_MONSTER_NAMEPLATE_RANGE} · DAoC default</span>
          <span>{MAX_MONSTER_NAMEPLATE_RANGE} · Max</span>
        </div>
      </div>
    </>
  );
}

function ControlsPanel() {
  return (
    <>
      <SectionLabel>Keyboard</SectionLabel>
      <SettingRow
        title="Keybindings"
        description="Configure the global hotkeys used to open Blackthorn UI windows in-game."
        control={
          <button
            type="button"
            onClick={() => void openWindow({ WindowName: "KeyBindings" })}
            className="border border-neutral-700/90 bg-black/60 px-4 py-[7px] text-[13px] font-semibold text-neutral-200 transition-colors hover:border-neutral-500 hover:bg-neutral-900 hover:text-white"
          >
            Open
          </button>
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

  return (
    <>
      <SectionLabel>Overlays</SectionLabel>
      <SettingRow
        title="Floating UI"
        description="Show floating combat and status text over the game."
        control={
          <Toggle
            checked={Boolean(config.uiOptions.floatingUiEnabled)}
            onChange={(next) => setUiOption("floatingUiEnabled", next)}
          />
        }
      />

      <SectionLabel>Windows</SectionLabel>
      <SettingRow
        title="Keep visible outside the game"
        description="Blackthorn UI windows stay open when DAoC loses focus."
        control={
          <Toggle
            checked={config.uiOptions.keepBtuiVisibleOnBlur}
            onChange={(next) => setUiOption("keepBtuiVisibleOnBlur", next)}
          />
        }
      />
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
      <div className="px-1 py-[14px] text-[13px] text-neutral-400">
        UI backups are only available in the Blackthorn launcher app.
      </div>
    );
  }

  const iniCount = data?.iniFiles.length ?? 0;
  const backups = data?.backups ?? [];

  return (
    <>
      <SectionLabel>Your UI layout files</SectionLabel>
      <div className="px-1 py-[12px]">
        {data && !data.exists ? (
          <div className="text-[13px] text-neutral-400">
            No Blackthorn UI folder found yet. Log in to the game once so the
            client creates your character layout files, then come back here.
          </div>
        ) : (
          <div className="text-[13px] text-neutral-300">
            {plural(iniCount, "character UI file")} found in your Blackthorn
            folder.
          </div>
        )}
        <button
          type="button"
          disabled={busy || (data ? !data.exists || iniCount === 0 : true)}
          onClick={() => void onBackup()}
          className="mt-3 border border-[#8d6821]/90 bg-[#261706]/90 px-4 py-[8px] text-[13px] font-semibold text-[#f0d58c] transition-colors hover:border-[#d3a13d] hover:bg-[#3b2408] hover:text-[#fff1c1] disabled:cursor-not-allowed disabled:opacity-45"
        >
          {busy ? "Working…" : "Back up now"}
        </button>
        {status && (
          <div
            className={`mt-2 text-[12px] ${
              isError ? "text-red-300" : "text-[#b8d39b]"
            }`}
          >
            {status}
          </div>
        )}
      </div>

      <SectionLabel>Saved backups</SectionLabel>
      {backups.length === 0 ? (
        <div className="px-1 py-[10px] text-[13px] text-neutral-500">
          No backups yet.
        </div>
      ) : (
        <div className="flex flex-col">
          {backups.map((entry) => (
            <div
              key={entry.name}
              className="flex items-center justify-between gap-4 border-b border-[#4a4540]/40 px-1 py-[11px] last:border-b-0"
            >
              <div className="min-w-0">
                <div className="ysabeauBold text-[14px] leading-[17px] text-neutral-100">
                  {formatBackupTime(entry)}
                </div>
                <div className="mt-[2px] text-[12px] text-neutral-400">
                  {plural(entry.fileCount, "file")}
                </div>
              </div>
              <button
                type="button"
                disabled={busy}
                onClick={() => void onRestore(entry)}
                className="shrink-0 border border-neutral-700/90 bg-black/60 px-3 py-[6px] text-[12px] font-semibold text-neutral-200 transition-colors hover:border-neutral-500 hover:bg-neutral-900 hover:text-white disabled:cursor-not-allowed disabled:opacity-45"
              >
                Restore
              </button>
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
  const [selected, setSelected] = useState<CategoryId>("gameplay");
  const [loadError, setLoadError] = useState("");

  // Keep player info current from the server's SignalR push, the same way the
  // other data windows do, so the Gameplay panel reflects the live tips state.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type === MessageType.PlayerInfo) {
      setPlayerInfo(message.Data);
    }
  });

  useEffect(() => {
    readConfig()
      .then(setConfig)
      .catch((err) => {
        console.warn("[InGameSettings] Failed to load config", err);
        setLoadError("Could not load launcher config.");
      });
  }, []);

  // Persist config changes made from the panels.
  const onConfigChange = (next: Config) => {
    setConfig(next);
    void persistConfig(next);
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
        <div className="ysabeau flex h-full w-full flex-col bg-[#0f0d0b]/92 px-[16px] pb-[14px] pt-[30px] text-left">
          <div className="mb-3">
            <BTText as="h1" size="text-2xl" bold tone="gold">
              In-Game Settings
            </BTText>
          </div>

          <div className="flex min-h-0 flex-1 gap-4">
            {/* Sidebar */}
            <div className="w-[220px] shrink-0 overflow-y-auto border border-[#4a4540]/55 bg-black/30 p-2">
              {grouped.map((group) => (
                <div key={group.group} className="mb-3 last:mb-0">
                  <div className="mb-1 px-2 text-[11px] uppercase tracking-[0.12em] text-[#c7a452]">
                    {group.group}
                  </div>
                  {group.items.map((item) => {
                    const isActive = item.id === selected;
                    return (
                      <button
                        key={item.id}
                        type="button"
                        onClick={() => setSelected(item.id)}
                        className={`block w-full px-3 py-[7px] text-left text-[14px] transition-colors ${
                          isActive
                            ? "bg-[#332c22]/85 text-[#f1d88a] shadow-[inset_3px_0_0_rgba(199,164,82,0.85)]"
                            : "text-neutral-300 hover:bg-[#2a2621]/70 hover:text-[#f1d88a]"
                        }`}
                      >
                        {item.label}
                      </button>
                    );
                  })}
                </div>
              ))}
            </div>

            {/* Content */}
            <div className="flex min-h-0 flex-1 flex-col border border-[#4a4540]/55 bg-black/20">
              <div className="border-b border-[#4a4540]/55 px-5 py-3">
                <div className="ysabeauBold text-[18px] text-neutral-100">
                  {activeCategory.label}
                </div>
                <div className="text-[12px] text-neutral-400">
                  {activeCategory.description}
                </div>
              </div>
              <div className="min-h-0 flex-1 overflow-y-auto px-5 py-2">
                {loadError && (
                  <div className="mt-3 text-[12px] text-red-300">
                    {loadError}
                  </div>
                )}
                {selected === "gameplay" && (
                  <GameplayPanel
                    config={config}
                    onConfigChange={onConfigChange}
                  />
                )}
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
                {selected === "backups" && <BackupsPanel />}
              </div>
            </div>
          </div>
        </div>
      </div>
    </BTWindowShell>
  );
}
