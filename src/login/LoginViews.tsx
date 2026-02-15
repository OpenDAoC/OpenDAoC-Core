import React from "react";
import DAoCButton from "../btui/components/DAoCButton";
import WebHamburgerMenuOptions from "../btui/components/WebHamburgerMenuOptions";
import { Config } from "../models/config";
import { isTauri } from "../http/http";
import { open as openShell } from "@tauri-apps/plugin-shell";

// --- Server Status Badge ---

interface ServerStatusBadgeProps {
  serverStats: {
    Albion?: number;
    Midgard?: number;
    Hibernia?: number;
    Total?: number;
    Timestamp?: string;
    status?: string;
  };
}

export function ServerStatusBadge({ serverStats }: ServerStatusBadgeProps) {
  return (
    <div
      style={{
        position: "absolute",
        top: "70px",
        left: "50%",
        transform: "translateX(-50%)",
        zIndex: 20,
        fontWeight: "bold",
        fontSize: "1.05em",
      }}
    >
      <span
        className={
          serverStats.status === "Offline" ? "text-red-500" : "text-green-500"
        }
      >
        Server Status: {serverStats.status || "Online"}
      </span>
    </div>
  );
}

// --- Update Progress View ---

interface UpdateProgressViewProps {
  updateProgress: { patching: boolean; percent: number };
}

export function UpdateProgressView({
  updateProgress,
}: UpdateProgressViewProps) {
  return (
    <div className="text-white">
      <div className="mb-4">Patching</div>
      <div className="ml-2 bg-neutral-900 relative w-[200px] h-6 rounded-md overflow-hidden">
        <div className="absolute inset-0 text-2xl text-white z-50">
          {updateProgress.percent === 1000
            ? "Complete"
            : updateProgress.percent + "%"}
        </div>
        <div
          className="absolute inset-0 bg-yellow-500 h-6"
          style={{ width: (updateProgress.percent / 100) * 100 + "%" }}
        ></div>
      </div>
    </div>
  );
}

// --- Login Form ---

interface LoginFormProps {
  details: { username: string; password: string };
  autoLoginStatus: "checking" | "failed" | "succeeded";
  onSetUsername: (username: string) => void;
  onSetPassword: (password: string) => void;
  onLogin: () => Promise<boolean>;
  onKeyDown: (e: React.KeyboardEvent) => void;
  setAutoLoginStatus: (status: "checking" | "failed" | "succeeded") => void;
}

export function LoginForm({
  details,
  autoLoginStatus,
  onSetUsername,
  onSetPassword,
  onLogin,
  onKeyDown,
  setAutoLoginStatus,
}: LoginFormProps) {
  if (autoLoginStatus === "checking") {
    return (
      <div className="text-white flex flex-col items-center">
        <div className="text-lg mb-2">Checking saved login...</div>
        <div className="text-xs text-neutral-300">
          If you don&apos;t have a saved login, you&apos;ll be prompted next.
        </div>
      </div>
    );
  }

  return (
    <>
      <input
        value={details.username}
        onChange={(e) => onSetUsername(e.target.value)}
        onKeyDown={onKeyDown}
        className="border border-black rounded-sm px-2 py-2 mb-2 bg-neutral-900 text-white w-96"
        placeholder="Account Name"
      />
      <input
        type="password"
        value={details.password}
        onChange={(e) => onSetPassword(e.target.value)}
        onKeyDown={onKeyDown}
        className="border border-black rounded-sm px-2 py-2 bg-neutral-900 text-white w-96"
        placeholder="Account Password"
      />
      <div className="my-8 flex flex-col justify-center items-center">
        <DAoCButton
          onClick={async () => {
            const ok = await onLogin();
            if (ok) setAutoLoginStatus("succeeded");
          }}
          className="w-64 py-2 text-xl"
        >
          Login
        </DAoCButton>
      </div>
    </>
  );
}

// --- Logged In View ---

interface LoggedInViewProps {
  onGoToKeybindings: () => void;
}

export function LoggedInView({ onGoToKeybindings }: LoggedInViewProps) {
  return (
    <div className="text-white flex flex-col items-center">
      <div className="text-lg mb-4"></div>
      {false && (
        <DAoCButton onClick={onGoToKeybindings} className="w-64 py-2 text-xl">
          BTUI Key Bindings
        </DAoCButton>
      )}
      {!isTauri && <WebHamburgerMenuOptions />}
    </div>
  );
}

// --- Play Now Bar ---

interface PlayNowBarProps {
  version: string;
  onPlayNow: () => void;
  onBackToLogin: () => void;
}

export function PlayNowBar({
  version,
  onPlayNow,
  onBackToLogin,
}: PlayNowBarProps) {
  return (
    <div className="absolute bottom-0 left-0 w-full z-20">
      <div className="w-full bg-neutral-900/90 backdrop-blur border-t border-neutral-700 px-4 py-3 flex items-center justify-between">
        <div className="flex flex-col">
          <div
            className="text-white font-semibold leading-tight"
            onClick={onBackToLogin}
          >
            Logged In
          </div>
          <div className="text-[11px] text-neutral-300 leading-tight text-left">
            v{version}
          </div>
        </div>
        <DAoCButton onClick={onPlayNow} className="w-40 py-2 text-lg">
          Play Now
        </DAoCButton>
      </div>
    </div>
  );
}

// --- Patching View ---

interface PatchingViewProps {
  patchData: { currentFile: string; total: number; current: number };
  currentFile: string;
  onSkip: () => void;
}

export function PatchingView({
  patchData,
  currentFile,
  onSkip,
}: PatchingViewProps) {
  const percentage = Math.floor((patchData.current / patchData.total) * 300);
  return (
    <>
      <div className="text-lg text-white leading-none">
        Downloading game files
      </div>
      <div className="text-sm text-neutral-300">
        This may take a few minutes
      </div>
      <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
        <div
          className={`h-8 absolute top-0 left-0 w-[${percentage}px] bg-white rounded-md z-10`}
          style={{ width: `${percentage}px` }}
        ></div>
        <div className="h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-white mt-2 text-xs">
          {currentFile}
        </div>
      </div>
      <button className="mt-4 text-gray-200 text-xs" onClick={onSkip}>
        Skip Patching
      </button>
    </>
  );
}

// --- Patching Old View ---

interface PatchingOldViewProps {
  currentFile: string;
  onSkip: () => void;
}

export function PatchingOldView({ currentFile, onSkip }: PatchingOldViewProps) {
  return (
    <>
      <div className="text-lg text-white leading-none">
        Downloading game files
      </div>
      <div className="text-sm text-neutral-300">
        This may take a few minutes
      </div>
      <div className="bg-black relative rounded-md w-[300px] h-8 mt-4">
        <div className="h-8 absolute top-0 left-0 w-full text-center rounded-md z-20 text-blue-500 mt-2 text-xs">
          {currentFile}
        </div>
      </div>
      <button className="mt-4 text-gray-200 text-xs" onClick={onSkip}>
        Skip Patching
      </button>
    </>
  );
}

// --- Settings Panel ---

interface SettingsPanelProps {
  config: Config;
  pathError: string;
  onOpenSetGamePath: () => void;
  onContinue: () => void;
}

export function SettingsPanel({
  config,
  pathError,
  onOpenSetGamePath,
  onContinue,
}: SettingsPanelProps) {
  return (
    <div className="text-white flex flex-col items-center">
      <div className="text-lg text-white leading-none mb-4">Settings</div>
      <div
        className="w-[400px] text-right text-xs"
        onClick={() => openShell("https://blackthorn-daoc.com//")}
      >
        Download Blackthorn
      </div>
      <div
        className="text-left bg-neutral-800 border border-neutral-600 p-2 rounded-md w-[400px] cursor-pointer"
        onClick={onOpenSetGamePath}
      >
        <div className="flex justify-between items-center">
          <div>
            <div className="text-neutral-200 text-xs">Game Path</div>
            <div>
              {config.gamePath ? config.gamePath : "Select a Game Path"}
            </div>
          </div>
          <div>
            <button className="bg-neutral-700 px-4 py-2 rounded-md">
              Edit
            </button>
          </div>
        </div>
      </div>
      {pathError && (
        <div className="h-8 text-red-500 bg-neutral-800 px-2 py-1 rounded-md">
          <div>{pathError}</div>
        </div>
      )}
      <DAoCButton
        className="py-2 my-8 w-64 text-xl"
        onClick={onContinue}
        disabled={config.gamePath === undefined}
      >
        Continue
      </DAoCButton>
    </div>
  );
}
