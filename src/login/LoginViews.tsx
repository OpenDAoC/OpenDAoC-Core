import React from "react";
import { ClientUpdateState } from "./useCheckForClientUpdates";
import DAoCButton from "../btui/components/DAoCButton";
import WebHamburgerMenu from "../btui/components/WebHamburgerMenu";
import WebHamburgerMenuOptions from "../btui/components/WebHamburgerMenuOptions";
import { Config, FIXED_NAMEPLATE_PLAYER_RANGE } from "../models/config";
import { CONFIG } from "../config";
import { httpGet, httpPost, isTauri } from "../http/http";
import { invoke, listen } from "../runtime";
import { openExternal as openShell } from "../runtime";
import {
  LauncherAccountHome,
  LauncherFriendActivity,
  LauncherFriendRequest,
  LauncherFriendStatus,
  LauncherFriendSummary,
  LauncherQueueState,
  RecoveryActionResponse,
} from "./useLoginActions";
import FriendProfileModal, {
  CLASS_IMAGE_OVERRIDES,
} from "./components/FriendProfileModal.tsx";
import {
  checkLinuxWineSetup,
  getLinuxRuntimeStatus,
  isLinuxLauncher,
  LinuxRuntimeStatus,
  LinuxWinePreflightResult,
} from "../platform";
import {
  readStoredIconVersion,
  setStoredIconVersion,
} from "../btui/hooks/useIconVersion";
import {
  clampFloatingUiFontSize,
  DEFAULT_FLOATING_UI_APPEARANCE,
  FLOATING_UI_APPEARANCE_OPTIONS,
  FLOATING_UI_FONT_FAMILIES,
  getFloatingUiFontFamilyCss,
  readFloatingUiEnabled,
  type FloatingUiAppearanceKey,
  normalizeFloatingUiAppearanceMap,
  normalizeFloatingUiFontColor,
  supportsFloatingUiCrit,
  readFloatingUiStaggerMs,
  writeFloatingUiAppearanceSettings,
  writeFloatingUiEnabled,
  writeFloatingUiStaggerMs,
  MIN_FLOATING_UI_STAGGER_MS,
  MAX_FLOATING_UI_STAGGER_MS,
} from "../btui/floating-ui/settings";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";
import { open } from "../runtime/dialog";

const FEATURED_PANELS = [
  {
    eyebrow: "WIP",
    title: "WIP",
    summary: "WIP",
    image: "/test/DarkMid.webp",
  },
  {
    eyebrow: "WIP",
    title: "WIP",
    summary: "WIP",
    image: "/test/Jord3.webp",
  },
];

// --- Server Status Badge ---

interface ServerStatusBadgeProps {
  serverStats: {
    Albion?: number;
    Midgard?: number;
    Hibernia?: number;
    Total?: number;
    Timestamp?: string;
    status?: string;
    accessState?: "online" | "staff_only";
  };
}

interface LauncherWelcomeLayoutProps {
  serverStats: ServerStatusBadgeProps["serverStats"];
  version: string;
  onOpenSettings: () => void;
  children: React.ReactNode;
}

export function ServerStatusBadge({ serverStats }: ServerStatusBadgeProps) {
  const isOffline = serverStats.status === "Offline";
  const isStaffOnly = serverStats.accessState === "staff_only";

  return (
    <div className="glass-panel inline-flex items-center gap-3 rounded-full px-4 py-2 text-sm text-white">
      <div
        className={`h-2.5 w-2.5 rounded-full ${
          isOffline
            ? "bg-red-400"
            : isStaffOnly
              ? "bg-orange-400"
              : "bg-emerald-400"
        }`}
      />
      <span className="launcher-kicker">Server</span>
      <span className="font-semibold text-white">
        {isOffline ? "Offline" : isStaffOnly ? "Staff Only" : "Online"}
      </span>
    </div>
  );
}

// --- Update Progress View ---

interface UpdateProgressViewProps {
  updateProgress: { patching: boolean; percent: number };
  onSkip: () => void;
}

export function UpdateProgressView({
  updateProgress,
  onSkip,
}: UpdateProgressViewProps) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70">
      <div className="glass-panel flex w-full max-w-[480px] flex-col items-center rounded-2xl p-10 text-white shadow-2xl">
        <div className="mb-2 text-xl font-semibold">Updating Launcher</div>
        <div className="mb-6 text-sm text-neutral-300">
          Downloading update, please wait…
        </div>
        <div className="glass-panel-soft relative h-4 w-full overflow-hidden rounded-full">
          <div
            className="absolute inset-y-0 left-0 rounded-full bg-gradient-to-r from-amber-400 to-yellow-200 transition-all duration-300"
            style={{ width: `${Math.min(updateProgress.percent, 100)}%` }}
          />
        </div>
        <div className="mt-3 text-sm text-neutral-400">
          {updateProgress.percent >= 100
            ? "Complete — launching updater…"
            : `${updateProgress.percent}%`}
        </div>
        <button
          type="button"
          onClick={onSkip}
          disabled={updateProgress.percent >= 100}
          aria-label="Skip launcher update"
          className="mt-5 rounded border border-neutral-500/70 bg-neutral-800/60 px-2 py-1 text-[11px] font-medium uppercase tracking-wide text-neutral-300 transition-colors hover:border-neutral-300 hover:text-white disabled:cursor-default disabled:opacity-40 disabled:hover:border-neutral-500/70 disabled:hover:text-neutral-300"
        >
          Skip
        </button>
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
  onLogin: () => Promise<boolean | "network_error">;
  onKeyDown: (e: React.KeyboardEvent) => void;
  setAutoLoginStatus: (status: "checking" | "failed" | "succeeded") => void;
  serverStats: {
    status?: string;
    Total?: number;
    Albion?: number;
    Midgard?: number;
    Hibernia?: number;
    accessState?: "online" | "staff_only";
    loaded?: boolean;
  };
  version: string;
  onMinimize: () => void;
  onClose: () => void;
  error: string;
  onClearError: () => void;
  onRequestPasswordReset: (
    identifier: string,
  ) => Promise<RecoveryActionResponse>;
  onConfirmPasswordReset: (
    identifier: string,
    code: string,
    newPassword: string,
  ) => Promise<{ success: boolean; error?: string }>;
}

export function LoginForm({
  details,
  autoLoginStatus,
  onSetUsername,
  onSetPassword,
  onLogin,
  onKeyDown,
  setAutoLoginStatus,
  serverStats,
  version,
  onMinimize,
  onClose,
  error,
  onClearError,
  onRequestPasswordReset,
  onConfirmPasswordReset,
}: LoginFormProps) {
  const isEmailRecoveryUiEnabled = CONFIG.ENABLE_EMAIL_RECOVERY_UI;
  const isChecking = !serverStats.loaded;
  const isOffline = serverStats.status === "Offline";
  const isStaffOnly = serverStats.accessState === "staff_only";
  const [showReset, setShowReset] = React.useState(false);
  const [resetIdentifier, setResetIdentifier] = React.useState("");
  const [resetCode, setResetCode] = React.useState("");
  const [resetPassword, setResetPassword] = React.useState("");
  const [resetStatus, setResetStatus] = React.useState("");
  const [resetStatusTone, setResetStatusTone] = React.useState<
    "success" | "error" | "info"
  >("info");
  const [resetBusy, setResetBusy] = React.useState(false);
  const [resetCooldown, setResetCooldown] = React.useState(0);

  React.useEffect(() => {
    if (resetCooldown <= 0) {
      return;
    }

    const timer = window.setTimeout(() => {
      setResetCooldown((prev) => Math.max(0, prev - 1));
    }, 1000);

    return () => window.clearTimeout(timer);
  }, [resetCooldown]);

  return (
    <div className="login-layout">
      {/* ── Top bar: drag region + window controls ── */}
      <div data-tauri-drag-region className="login-topbar">
        <div className="login-topbar-right">
          <button
            className="login-wbtn"
            onClick={onMinimize}
            aria-label="Minimize"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-3.5 h-3.5"
            >
              <path strokeLinecap="round" strokeLinejoin="round" d="M5 12h14" />
            </svg>
          </button>
          <button
            className="login-wbtn login-wbtn-close"
            onClick={onClose}
            aria-label="Close"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-3.5 h-3.5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M6 18 18 6M6 6l12 12"
              />
            </svg>
          </button>
        </div>
      </div>

      {/* ── Centered card ── */}
      <div className="login-body">
        {autoLoginStatus === "checking" ? (
          <div className="login-card">
            <div className="login-card-line" />
            <img
              src="/blackthorn_banner_final.webp"
              className="login-logo"
              alt="Blackthorn"
              draggable={false}
            />
            <p className="text-[13px] text-neutral-400 mt-5">
              Checking credentials&hellip;
            </p>
          </div>
        ) : (
          <div
            className={`login-card ${showReset ? "login-card--recovery" : ""}`}
          >
            <div className="login-card-line" />
            <img
              src="/blackthorn_banner_final.webp"
              className="login-logo"
              alt="Blackthorn"
              draggable={false}
            />
            {!showReset ? (
              <>
                <input
                  value={details.username}
                  onChange={(e) => {
                    onClearError();
                    onSetUsername(e.target.value);
                  }}
                  onKeyDown={onKeyDown}
                  className="login-field"
                  placeholder="Account Name"
                  autoComplete="username"
                />
                <input
                  type="password"
                  value={details.password}
                  onChange={(e) => {
                    onClearError();
                    onSetPassword(e.target.value);
                  }}
                  onKeyDown={onKeyDown}
                  className="login-field"
                  placeholder="Password"
                  autoComplete="current-password"
                />
                <div className="login-create-account-hint">
                  <a
                    className="login-create-account-link"
                    href="https://blackthorn-daoc.com/account?createAccount=true"
                    target="_blank"
                    rel="noreferrer"
                  >
                    Create Account..
                  </a>
                </div>
                {error && <div className="login-error">{error}</div>}
                <button
                  className="login-btn"
                  onClick={async () => {
                    const ok = await onLogin();
                    if (ok) setAutoLoginStatus("succeeded");
                  }}
                >
                  Sign In
                </button>
                {isEmailRecoveryUiEnabled && (
                  <button
                    className="mt-3 text-xs uppercase tracking-[0.22em] text-neutral-400 transition hover:text-white"
                    onClick={() => {
                      setShowReset(true);
                      setResetStatus("");
                      setResetStatusTone("info");
                      onClearError();
                    }}
                  >
                    Forgot Password?
                  </button>
                )}
              </>
            ) : (
              <div className="login-recovery-panel">
                <div className="login-recovery-header">
                  <div>
                    <div className="login-recovery-title">Reset password</div>
                  </div>
                  <button
                    className="login-recovery-back"
                    onClick={() => {
                      setShowReset(false);
                      setResetStatus("");
                      setResetStatusTone("info");
                    }}
                  >
                    Sign In
                  </button>
                </div>

                <div className="login-recovery-copy">
                  Enter your account or verified email. We will send a code if
                  recovery is available.
                </div>

                <label className="login-recovery-field">
                  <input
                    value={resetIdentifier}
                    onChange={(e) => setResetIdentifier(e.target.value)}
                    className="login-field"
                    placeholder="Account Name or Email"
                    aria-label="Account or Email"
                  />
                </label>

                <div className="login-recovery-code-row">
                  <label className="login-recovery-field">
                    <input
                      value={resetCode}
                      onChange={(e) => setResetCode(e.target.value)}
                      className="login-field"
                      placeholder="6-digit code"
                      aria-label="Verification Code"
                    />
                  </label>
                  <button
                    className="login-btn login-recovery-send"
                    disabled={resetBusy || resetCooldown > 0}
                    onClick={async () => {
                      setResetBusy(true);
                      const result =
                        await onRequestPasswordReset(resetIdentifier);
                      if (result.success && result.cooldownSeconds) {
                        setResetCooldown(result.cooldownSeconds);
                      }
                      setResetStatusTone(result.success ? "success" : "error");
                      setResetStatus(
                        result.success
                          ? "If that account has a verified email, a reset code has been sent. Check spam or promotions too."
                          : result.error || "Failed to send reset code.",
                      );
                      setResetBusy(false);
                    }}
                  >
                    {resetBusy
                      ? "Working"
                      : resetCooldown > 0
                        ? `${resetCooldown}s`
                        : "Send Code"}
                  </button>
                </div>

                <label className="login-recovery-field">
                  <input
                    type="password"
                    value={resetPassword}
                    onChange={(e) => setResetPassword(e.target.value)}
                    className="login-field"
                    placeholder="New Password"
                    aria-label="New Password"
                    autoComplete="new-password"
                  />
                </label>

                <button
                  className="login-btn login-recovery-confirm"
                  disabled={resetBusy}
                  onClick={async () => {
                    setResetBusy(true);
                    const result = await onConfirmPasswordReset(
                      resetIdentifier,
                      resetCode,
                      resetPassword,
                    );
                    setResetStatusTone(result.success ? "success" : "error");
                    setResetStatus(
                      result.success
                        ? "Password reset. You can sign in now."
                        : result.error || "Failed to reset password.",
                    );
                    setResetBusy(false);
                  }}
                >
                  {resetBusy ? "Working" : "Confirm Reset"}
                </button>

                <div className="login-recovery-help">
                  No email access? Contact support.
                </div>
                {resetStatus && (
                  <div
                    className={`login-recovery-status login-recovery-status--${resetStatusTone}`}
                  >
                    {resetStatus}
                  </div>
                )}
              </div>
            )}
          </div>
        )}
      </div>

      {/* ── Bottom status bar ── */}
      <div className="login-bottom-bar">
        <div className="flex items-center gap-2">
          <span
            className={`login-status-dot ${
              isChecking
                ? "login-status-dot-checking"
                : isOffline
                  ? "login-status-dot-offline"
                  : isStaffOnly
                    ? "login-status-dot-staff"
                    : "login-status-dot-online"
            }`}
          />
          <span>
            {isChecking
              ? "Connecting\u2026"
              : isOffline
                ? "Blackthorn is Offline"
                : isStaffOnly
                  ? "Staff Only"
                  : "Blackthorn is Online"}
          </span>
        </div>
        <span>BT Launcher v{version}</span>
      </div>
    </div>
  );
}

export function LauncherWelcomeLayout({
  serverStats,
  version,
  onOpenSettings,
  children,
}: LauncherWelcomeLayoutProps) {
  const isOffline = serverStats.status === "Offline";
  const isStaffOnly = serverStats.accessState === "staff_only";

  return (
    <div className="launcher-login-shell relative flex h-full w-full flex-col overflow-hidden rounded-[22px] text-white">
      <div className="launcher-login-background" />
      <div className="launcher-login-overlay" />

      <div className="relative z-10 flex h-full min-h-0 flex-col">
        <div className="flex items-center justify-between gap-4 px-6 pb-2 pt-5 text-[11px] uppercase tracking-[0.28em] text-neutral-500">
          <div className="flex items-center gap-3">
            <div className="launcher-login-profile-mark flex h-9 w-9 items-center justify-center rounded-full text-sm font-medium text-amber-200">
              B
            </div>
            <div>Blackthorn Launcher</div>
          </div>

          <button
            className="text-[11px] uppercase tracking-[0.28em] text-neutral-400 transition hover:text-white"
            onClick={onOpenSettings}
          >
            Settings
          </button>
        </div>

        <div className="flex min-h-0 flex-1 items-center justify-center px-6 pb-4 pt-2 lg:px-8 lg:pb-8">
          <div className="launcher-login-stage relative flex min-h-[480px] w-full max-w-[960px] items-center justify-center overflow-hidden rounded-[30px] border border-white/6 px-6 py-10 sm:px-10">
            <div className="launcher-login-stage-image" />
            <div className="launcher-login-stage-shade" />

            <div className="relative z-10 flex w-full max-w-[480px] flex-col items-center text-center">
              <div className="launcher-hero-badge">Beta</div>
              <img
                src="/blackthorn_banner_final.webp"
                alt="Blackthorn"
                className="mt-8 w-full max-w-[360px] object-contain"
              />
              <div className="mt-10 flex w-full justify-center">{children}</div>
            </div>
          </div>
        </div>

        <div className="flex items-center justify-between gap-3 px-6 pb-5 text-xs text-neutral-400">
          <div className="flex items-center gap-2">
            <span
              className={`h-2.5 w-2.5 rounded-full ${
                isOffline
                  ? "bg-red-400"
                  : isStaffOnly
                    ? "bg-orange-400"
                    : "bg-emerald-400"
              }`}
            />
            <span>
              Blackthorn is{" "}
              {isOffline ? "Offline" : isStaffOnly ? "Staff Only" : "Online"}
            </span>
          </div>
          <div>BT Launcher v{version}</div>
        </div>
      </div>
    </div>
  );
}

// --- Logged In View ---

interface LoggedInViewProps {
  accountHome: LauncherAccountHome | null;
  version: string;
  webShellContent?: React.ReactNode;
  showLinuxManualLaunchNotice?: boolean;
  clientUpdateState?: ClientUpdateState;
  cefRuntimeProgress?: {
    phase: "checking" | "downloading" | "extracting" | "ready";
    percent: number;
  } | null;
  queueState: LauncherQueueState;
  launcherError?: string;
  onPlayNow: () => void | Promise<void>;
  onLeaveQueue: () => void;
  onGoToKeybindings: () => void;
  onUpdateDisplayName: (
    displayName: string,
  ) => Promise<{ success: boolean; error?: string }>;
  onStartEmailVerification: (email: string) => Promise<RecoveryActionResponse>;
  onConfirmEmailVerification: (
    code: string,
  ) => Promise<{ success: boolean; error?: string }>;
  onUpdatePrivacyMode: (
    privacyMode: boolean,
  ) => Promise<{ success: boolean; error?: string }>;
  onRespondToFriendRequest: (
    requestId: string,
    action: "accept" | "decline",
  ) => Promise<{ success: boolean; error?: string; message?: string }>;
  onUpdateStatus: (
    statusText: string,
  ) => Promise<{ success: boolean; error?: string }>;
  onSetFriendFavorite: (
    friendId: string,
    isFavorite: boolean,
  ) => Promise<{ success: boolean; error?: string }>;
  onSendFriendRequest: (
    targetIdentifier: string,
  ) => Promise<{ success: boolean; error?: string; message?: string }>;
  onRemoveFriend: (
    friendId: string,
  ) => Promise<{ success: boolean; error?: string }>;
  serverStats: {
    status?: string;
    accessState?: "online" | "staff_only";
    loaded?: boolean;
  };
  gamePath: string;
  dllGood: boolean;
  installStatus?: string | null;
  onOpenSetGamePath: () => void;
  onInstallGame: () => void;
  onPatchClient: () => void;
  onOpenSettings: () => void;
  onLogout: () => void;
  onMinimize: () => void;
  onClose: () => void;
}

function formatRelativeTime(value?: string) {
  if (!value) {
    return "";
  }

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return "";
  }

  const diffMs = Date.now() - date.getTime();
  const diffMinutes = Math.max(1, Math.floor(diffMs / 60000));
  if (diffMinutes < 60) {
    return `${diffMinutes}m ago`;
  }
  const diffHours = Math.floor(diffMinutes / 60);
  if (diffHours < 24) {
    return `${diffHours}h ago`;
  }
  const diffDays = Math.floor(diffHours / 24);
  return `${diffDays}d ago`;
}

function getInitials(value: string) {
  const cleaned = value.trim();
  if (!cleaned) {
    return "BT";
  }

  const parts = cleaned.split(/\s+/).filter(Boolean);
  if (parts.length === 1) {
    return parts[0].slice(0, 2).toUpperCase();
  }

  return `${parts[0][0] || ""}${parts[1][0] || ""}`.toUpperCase();
}

function sortFriendsForRail(friends: LauncherFriendSummary[]) {
  return [...friends].sort((left, right) => {
    if (left.isFavorite !== right.isFavorite) {
      return left.isFavorite ? -1 : 1;
    }

    if (left.isOnline !== right.isOnline) {
      return left.isOnline ? -1 : 1;
    }

    return (left.displayName || left.accountName).localeCompare(
      right.displayName || right.accountName,
    );
  });
}

function getFriendSelectionKey(friend: LauncherFriendSummary) {
  return (
    friend.friendId ||
    friend.accountName ||
    friend.displayName ||
    `${friend.characterName}-${friend.className}-${friend.level}`
  );
}

function getFriendRequestKey(request: LauncherFriendRequest) {
  return (
    request.requestId ||
    request.requesterAccountName ||
    request.requesterDisplayName ||
    request.requesterCharacterName
  );
}

export function LauncherTopBar({
  onOpenSettings,
}: {
  accountHome: LauncherAccountHome | null;
  onOpenSettings: () => void;
}) {
  return (
    <div className="launcher-topbar glass-panel mb-3 flex w-full items-center justify-between rounded-[20px] px-4 py-3 text-white">
      <div className="flex items-center gap-6">
        <img
          src="/blackthorn_banner_final.webp"
          alt="Blackthorn"
          className="w-[170px] max-w-full object-contain"
        />
        <div className="hidden items-center gap-1.5 md:flex">
          <button className="launcher-nav-link launcher-nav-link-active">
            Home
          </button>
          <button
            className="launcher-nav-link"
            onClick={() => {
              if (isTauri) {
                void openShell("https://blackthorn-daoc.com/");
                return;
              }

              window.open(
                "https://blackthorn-daoc.com/",
                "_blank",
                "noopener,noreferrer",
              );
            }}
          >
            Website
          </button>
          {/*<button className="launcher-nav-link">Social</button>
          <button className="launcher-nav-link">Patch Notes</button>*/}
        </div>
      </div>

      <div className="flex items-center gap-3">
        <button
          className="glass-panel-soft rounded-[16px] px-4 py-2 text-sm font-medium text-white transition hover:border-white/20 hover:bg-white/10"
          onClick={onOpenSettings}
        >
          Settings
        </button>
      </div>
    </div>
  );
}

function StatusEditor({
  currentStatus,
  onSave,
}: {
  currentStatus: LauncherFriendStatus;
  onSave: (statusText: string) => Promise<{ success: boolean; error?: string }>;
}) {
  const [isEditing, setIsEditing] = React.useState(false);
  const [statusText, setStatusText] = React.useState(currentStatus?.text || "");
  const [isSaving, setIsSaving] = React.useState(false);

  React.useEffect(() => {
    setStatusText(currentStatus?.text || "");
  }, [currentStatus?.text]);

  const save = async () => {
    setIsSaving(true);
    await onSave(statusText);
    setIsSaving(false);
    setIsEditing(false);
  };

  const cancel = () => {
    setStatusText(currentStatus?.text || "");
    setIsEditing(false);
  };

  const clear = async () => {
    setIsSaving(true);
    setStatusText("");
    await onSave("");
    setIsSaving(false);
    setIsEditing(false);
  };

  return (
    <div className="li-status-editor">
      {isEditing ? (
        <div className="li-status-edit-row">
          <input
            autoFocus
            value={statusText}
            onChange={(e) => setStatusText(e.target.value)}
            onKeyDown={async (e) => {
              if (e.key === "Enter" && !isSaving) await save();
              if (e.key === "Escape") cancel();
            }}
            className="li-status-input"
            placeholder="Set a status..."
            maxLength={120}
          />
          <button
            className="li-status-save-btn"
            disabled={isSaving}
            onClick={save}
            title="Save"
          >
            ✓
          </button>
          <button
            className="li-status-cancel-btn"
            disabled={isSaving}
            onClick={clear}
            title="Clear status"
          >
            ✕
          </button>
        </div>
      ) : (
        <div
          className="li-status-editor-idle"
          onClick={() => setIsEditing(true)}
        >
          <span
            className={`li-status-editor-text${statusText ? " li-status-editor-text-set" : ""}`}
          >
            {statusText || "Set a status..."}
          </span>
          <svg
            className="li-status-pencil"
            width="10"
            height="10"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5Z" />
          </svg>
        </div>
      )}
    </div>
  );
}

function DisplayNameEditor({
  title,
  description,
  initialValue,
  required,
  buttonLabel,
  onSave,
}: {
  title: string;
  description: string;
  initialValue: string;
  required?: boolean;
  buttonLabel: string;
  onSave: (value: string) => Promise<{ success: boolean; error?: string }>;
}) {
  const [value, setValue] = React.useState(initialValue);
  const [status, setStatus] = React.useState<string>("");
  const [isSaving, setIsSaving] = React.useState(false);
  const normalizedValue = value.trim();
  const isUnchanged = normalizedValue === initialValue.trim();
  const isSaveDisabled =
    isSaving || normalizedValue.length === 0 || (!required && isUnchanged);

  React.useEffect(() => {
    setValue(initialValue);
  }, [initialValue]);

  return (
    <div className="settings-card onboarding-card">
      <div className="settings-card-line" />
      <div className="onboarding-card-header">
        <div className="onboarding-card-subtitle">{title}</div>
        <div className="onboarding-card-copy">{description}</div>
      </div>
      <div className="settings-card-body onboarding-card-body">
        <div className="settings-section-label">Display Name</div>
        <input
          value={value}
          onChange={(e) => setValue(e.target.value)}
          className="login-field onboarding-field"
          placeholder="Set your Display Name"
          onKeyDown={async (e) => {
            if (e.key === "Enter" && !isSaving) {
              setIsSaving(true);
              setStatus("");
              const result = await onSave(value);
              setStatus(
                result.success
                  ? "Saved."
                  : result.error || "Failed to save display name.",
              );
              setIsSaving(false);
            }
          }}
        />
        <div className="onboarding-card-note">
          Shown in the launcher and friends list.
        </div>
        {status && (
          <div
            className={`settings-feedback ${status === "Saved." ? "settings-feedback-ok" : "settings-feedback-err"}`}
          >
            {status}
          </div>
        )}
        <button
          className="settings-save-btn onboarding-action-btn"
          disabled={isSaveDisabled}
          onClick={async () => {
            setIsSaving(true);
            setStatus("");
            const result = await onSave(value);
            setStatus(
              result.success
                ? "Saved."
                : result.error || "Failed to save display name.",
            );
            setIsSaving(false);
          }}
        >
          {isSaving ? "Saving..." : buttonLabel}
        </button>
      </div>
    </div>
  );
}

function EmailVerificationEditor({
  maskedEmail,
  onStartVerification,
  onConfirmVerification,
}: {
  maskedEmail?: string;
  onStartVerification: (email: string) => Promise<RecoveryActionResponse>;
  onConfirmVerification: (
    code: string,
  ) => Promise<{ success: boolean; error?: string }>;
}) {
  const [email, setEmail] = React.useState("");
  const [code, setCode] = React.useState("");
  const [status, setStatus] = React.useState("");
  const [isStatusOk, setIsStatusOk] = React.useState(false);
  const [showCodeEntry, setShowCodeEntry] = React.useState(false);
  const [isSending, setIsSending] = React.useState(false);
  const [isConfirming, setIsConfirming] = React.useState(false);
  const [cooldown, setCooldown] = React.useState(0);
  const canSendCode = email.trim().length > 0 && !isSending && cooldown <= 0;

  React.useEffect(() => {
    if (cooldown <= 0) {
      return;
    }

    const timer = window.setTimeout(() => {
      setCooldown((prev) => Math.max(0, prev - 1));
    }, 1000);

    return () => window.clearTimeout(timer);
  }, [cooldown]);

  return (
    <div className="settings-card onboarding-card onboarding-card-email">
      <div className="settings-card-line" />
      <div className="onboarding-card-header">
        <div className="onboarding-card-subtitle">Verify Your Email</div>
        <div className="onboarding-card-copy">Add a recovery email.</div>
      </div>
      <div className="settings-card-body onboarding-card-body">
        <div className="settings-section-label">Recovery Email</div>
        <div className="onboarding-stack">
          <input
            value={email}
            onChange={(e) => {
              setEmail(e.target.value);
              setCode("");
              setShowCodeEntry(false);
              setStatus("");
            }}
            className="login-field onboarding-field"
            placeholder="name@example.com"
          />
          <button
            className="settings-save-btn onboarding-action-btn"
            disabled={!canSendCode}
            onClick={async () => {
              setIsSending(true);
              setStatus("");
              setIsStatusOk(false);
              setShowCodeEntry(false);
              const result = await onStartVerification(email);
              if (result.success && result.cooldownSeconds) {
                setCooldown(result.cooldownSeconds);
              }
              setIsStatusOk(result.success);
              setShowCodeEntry(result.success);
              setStatus(
                result.success
                  ? "Code sent. Check spam or promotions if needed."
                  : result.error || "Failed to send verification email.",
              );
              setIsSending(false);
            }}
          >
            {isSending
              ? "Sending..."
              : cooldown > 0
                ? `Resend in ${cooldown}s`
                : "Send Code"}
          </button>
        </div>
        {maskedEmail && (
          <div className="onboarding-card-note">
            Current email: <span>{maskedEmail}</span>
          </div>
        )}
        {showCodeEntry && (
          <>
            <div className="settings-section-label">Verification Code</div>
            <input
              value={code}
              onChange={(e) => setCode(e.target.value)}
              className="login-field onboarding-field"
              placeholder="Verification Code"
            />
            <button
              className="settings-save-btn onboarding-action-btn"
              disabled={isConfirming || code.trim().length === 0}
              onClick={async () => {
                setIsConfirming(true);
                setStatus("");
                setIsStatusOk(false);
                const result = await onConfirmVerification(code);
                setIsStatusOk(result.success);
                setStatus(
                  result.success
                    ? "Email verified."
                    : result.error || "Failed to verify email.",
                );
                setIsConfirming(false);
              }}
            >
              {isConfirming ? "Checking..." : "Verify"}
            </button>
          </>
        )}
        {status && (
          <div
            className={`settings-feedback ${isStatusOk ? "settings-feedback-ok" : "settings-feedback-err"}`}
          >
            {status}
          </div>
        )}
        {!showCodeEntry && (
          <div className="onboarding-card-note">
            Once verified, this becomes your password recovery address.
          </div>
        )}
      </div>
    </div>
  );
}

export function LoggedInView({
  accountHome,
  version,
  webShellContent,
  showLinuxManualLaunchNotice = false,
  clientUpdateState,
  cefRuntimeProgress,
  queueState,
  launcherError,
  onPlayNow,
  onLeaveQueue,
  //onGoToKeybindings,
  onUpdateDisplayName,
  onStartEmailVerification,
  onConfirmEmailVerification,
  onRespondToFriendRequest,
  onUpdateStatus,
  onSetFriendFavorite,
  onSendFriendRequest,
  onRemoveFriend,
  serverStats,
  gamePath,
  onOpenSetGamePath,
  onOpenSettings,
  dllGood,
  installStatus,
  onInstallGame,
  onPatchClient,
  onLogout,
  onMinimize,
  onClose,
}: LoggedInViewProps) {
  const isEmailRecoveryUiEnabled = CONFIG.ENABLE_EMAIL_RECOVERY_UI;
  const [requestStatus, setRequestStatus] = React.useState<string>("");
  const [isAccountMenuOpen, setIsAccountMenuOpen] = React.useState(false);
  const [activeRequest, setActiveRequest] = React.useState<string>("");
  const [favoriteBusy, setFavoriteBusy] = React.useState<string>("");
  const [favoriteStatus, setFavoriteStatus] = React.useState<string>("");
  const [isAddFriendModalOpen, setIsAddFriendModalOpen] = React.useState(false);
  const [friendRequestTarget, setFriendRequestTarget] = React.useState("");
  const [friendRequestStatus, setFriendRequestStatus] =
    React.useState<string>("");
  const [isSendingFriendRequest, setIsSendingFriendRequest] =
    React.useState(false);
  const [recommendedRequestBusy, setRecommendedRequestBusy] =
    React.useState<string>("");
  const [selectedFriend, setSelectedFriend] =
    React.useState<LauncherFriendSummary | null>(null);
  const activeUpdateState = clientUpdateState;

  React.useEffect(() => {
    if (!isAddFriendModalOpen && !selectedFriend) {
      return;
    }

    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        setIsAddFriendModalOpen(false);
        setSelectedFriend(null);
      }
    };

    window.addEventListener("keydown", closeOnEscape);

    return () => {
      window.removeEventListener("keydown", closeOnEscape);
    };
  }, [isAddFriendModalOpen, selectedFriend]);

  if (!accountHome) {
    return (
      <div className="glass-panel rounded-[28px] px-6 py-5 text-white">
        Loading account data...
      </div>
    );
  }

  const previewHome = accountHome;
  const sortedFriends = sortFriendsForRail(previewHome.friends);
  const recommendedFriends = sortFriendsForRail(
    previewHome.recommendedFriends || [],
  );
  const selectedFriendActivity = selectedFriend
    ? previewHome.activityFeed
        .filter(
          (entry) =>
            entry.friendAccountName === selectedFriend.accountName ||
            entry.friendDisplayName === selectedFriend.displayName,
        )
        .slice(0, 2)
    : [];

  const submitFriendRequest = async () => {
    const target = friendRequestTarget.trim();
    if (!target) {
      setFriendRequestStatus("Enter a character or display name.");
      return;
    }

    setIsSendingFriendRequest(true);
    const result = await onSendFriendRequest(target);
    setFriendRequestStatus(result.message || result.error || "");
    if (result.success) {
      setFriendRequestTarget("");
      setIsAddFriendModalOpen(false);
    }
    setIsSendingFriendRequest(false);
  };

  const isOffline = serverStats.status === "Offline";
  const isStaffOnly = serverStats.accessState === "staff_only";
  const normalizedGamePath = gamePath.trim().replace(/\\/g, "/");
  const hasGamePath =
    normalizedGamePath.length > 0 &&
    normalizedGamePath !== "." &&
    normalizedGamePath !== "./";
  const hasWebShellContent = !isTauri && !!webShellContent;
  const queuePosition = queueState.snapshot?.position ?? 0;
  const isQueueReadyToEnter = queueState.flowState === "ready_to_enter";
  const showQueueReadyButton = isQueueReadyToEnter && queueState.wasQueued;
  const queueStatusMessage =
    queueState.flowState === "queued"
      ? queuePosition > 0
        ? `Waiting in Queue #${queuePosition}`
        : "Waiting in Queue"
      : queueState.flowState === "requesting_queue"
        ? "Contacting the realm..."
        : queueState.flowState === "launching"
          ? "Joining realm..."
          : "";
  const launcherFeedback = queueState.error || launcherError || "";
  const installButtonLabel =
    installStatus === "downloading"
      ? "Downloading..."
      : installStatus === "close_failed"
        ? "Close Patcher Manually"
        : installStatus
          ? "Installing..."
          : "Install Game";

  return (
    <div className="li-layout">
      {/* ── Top bar ── */}
      <div className="li-topbar">
        <div className="li-topbar-left">
          <button
            className="li-account-menu-trigger"
            onClick={() => setIsAccountMenuOpen((v) => !v)}
            aria-label="Account menu"
          >
            <img
              src="/icon.png"
              className="li-avatar"
              alt=""
              draggable={false}
            />
            <span className="li-account-name">
              {previewHome.displayName ? (
                <>
                  <span className="li-account-display-name">
                    {previewHome.displayName}
                  </span>
                  <span className="li-account-account-name">
                    Account hidden
                  </span>
                </>
              ) : (
                <>
                  <span className="li-account-display-name">Signed in</span>
                  <span className="li-account-account-name">
                    Account hidden
                  </span>
                </>
              )}
            </span>
            <svg
              className={`li-account-chevron${isAccountMenuOpen ? " li-account-chevron-open" : ""}`}
              xmlns="http://www.w3.org/2000/svg"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth={2}
              strokeLinecap="round"
              strokeLinejoin="round"
            >
              <path d="m6 9 6 6 6-6" />
            </svg>
          </button>
          {isAccountMenuOpen && (
            <>
              <div
                className="li-account-menu-backdrop"
                onClick={() => setIsAccountMenuOpen(false)}
              />
              <div className="li-account-menu">
                <button
                  className="li-account-menu-item"
                  onClick={() => {
                    setIsAccountMenuOpen(false);
                    onOpenSettings();
                  }}
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth={1.5}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  >
                    <path d="M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z" />
                    <circle cx="12" cy="12" r="3" />
                  </svg>
                  Settings
                </button>
                <div className="li-account-menu-divider" />
                <button
                  className="li-account-menu-item li-account-menu-item-danger"
                  onClick={() => {
                    setIsAccountMenuOpen(false);
                    onLogout();
                  }}
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth={1.5}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  >
                    <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4" />
                    <polyline points="16 17 21 12 16 7" />
                    <line x1="21" y1="12" x2="9" y2="12" />
                  </svg>
                  Log Out
                </button>
              </div>
            </>
          )}
        </div>
        <div data-tauri-drag-region className="li-topbar-drag" />
        <div className="li-topbar-right">
          <button
            className={`li-wbtn${hasGamePath ? "" : " opacity-45"}`}
            onClick={hasGamePath ? onPatchClient : undefined}
            aria-label="Patch Client"
            title="Patch Client"
            disabled={!hasGamePath}
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-3.5 h-3.5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M14.25 6.75a4.5 4.5 0 0 0-6 6L3 18l3 3 5.25-5.25a4.5 4.5 0 0 0 6-6l-2.25 2.25-3-3 2.25-2.25Z"
              />
            </svg>
          </button>
          <button
            className="li-wbtn"
            onClick={onMinimize}
            aria-label="Minimize"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-3.5 h-3.5"
            >
              <path strokeLinecap="round" strokeLinejoin="round" d="M5 12h14" />
            </svg>
          </button>
          <button
            className="li-wbtn li-wbtn-close"
            onClick={onClose}
            aria-label="Close"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-3.5 h-3.5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M6 18 18 6M6 6l12 12"
              />
            </svg>
          </button>
        </div>
      </div>

      {/* ── Body: center + friends rail ── */}
      <div className="li-body">
        {/* Center content */}
        <div className="li-center">
          {hasWebShellContent ? (
            <>
              <WebHamburgerMenu />
              <div className="flex h-full w-full items-center justify-center overflow-auto px-4 py-8">
                {webShellContent}
              </div>
            </>
          ) : (
            <>
              <div className="li-beta-badge">Beta</div>
              <img
                src="/blackthorn_banner_final.webp"
                className="li-logo"
                alt="Blackthorn"
                draggable={false}
              />
              {previewHome.requiresDisplayName ? (
                <div className="li-onboarding-overlay">
                  <DisplayNameEditor
                    title="Set Your Display Name"
                    description="Choose the name that appears across your Blackthorn account."
                    initialValue={previewHome.displayName || ""}
                    required
                    buttonLabel="Save & Continue"
                    onSave={onUpdateDisplayName}
                  />
                </div>
              ) : isEmailRecoveryUiEnabled &&
                previewHome.requiresEmailVerification ? (
                <div className="li-onboarding-overlay">
                  <EmailVerificationEditor
                    maskedEmail={previewHome.maskedEmail}
                    onStartVerification={onStartEmailVerification}
                    onConfirmVerification={onConfirmEmailVerification}
                  />
                </div>
              ) : isTauri && !hasGamePath ? (
                <>
                  <button className="li-action-btn" onClick={onOpenSetGamePath}>
                    Set Game Directory
                  </button>
                </>
              ) : isTauri && !dllGood ? (
                <>
                  <button
                    className={`li-action-btn${installStatus ? " li-action-btn--checking" : ""}`}
                    onClick={installStatus ? undefined : onInstallGame}
                  >
                    {installButtonLabel}
                  </button>
                  {launcherFeedback && (
                    <div
                      className="li-inline-feedback"
                      style={{
                        maxWidth: "440px",
                        margin: "0.85rem auto 0",
                        textAlign: "center",
                        color: "#fca5a5",
                      }}
                    >
                      {launcherFeedback}
                    </div>
                  )}
                </>
              ) : isTauri ? (
                <>
                  {showLinuxManualLaunchNotice && (
                    <div
                      className="li-inline-feedback"
                      style={{
                        maxWidth: "440px",
                        margin: "0 auto 0.85rem",
                        textAlign: "center",
                      }}
                    >
                      Linux manual launch mode is enabled. After clicking Enter
                      the Realm, start DAoC with the configured Wine prefix and
                      leave this native launcher open so it can attach CEF.
                    </div>
                  )}
                  <div
                    className="flex flex-col items-center justify-center"
                    style={{
                      height: "72px",
                      overflow:
                        showQueueReadyButton ||
                        queueState.flowState === "queued"
                          ? "visible"
                          : "hidden",
                    }}
                  >
                    {activeUpdateState?.status === "checking" ? (
                      <button
                        className="li-action-btn li-action-btn--checking"
                        style={
                          {
                            "--checking-progress": `${Math.max(
                              0,
                              Math.min(
                                100,
                                isNaN(activeUpdateState.percent)
                                  ? 0
                                  : activeUpdateState.percent,
                              ),
                            )}%`,
                          } as React.CSSProperties
                        }
                      >
                        Verifying files {activeUpdateState.percent}%...
                      </button>
                    ) : activeUpdateState?.status === "patching" ? (
                      <div className="li-patch-bar-wrap">
                        <div className="li-patch-bar-track">
                          <div
                            className="li-patch-bar-fill"
                            style={{
                              width: `${isNaN(activeUpdateState.percent) ? 0 : activeUpdateState.percent}%`,
                            }}
                          />
                          <div className="li-patch-bar-label">
                            Patching{" "}
                            {isNaN(activeUpdateState.percent)
                              ? 0
                              : activeUpdateState.percent}
                            %
                          </div>
                        </div>
                        <div className="li-patch-file-name">
                          {activeUpdateState.currentFile || "Preparing…"}
                        </div>
                      </div>
                    ) : cefRuntimeProgress &&
                      cefRuntimeProgress.phase !== "ready" ? (
                      <div className="li-patch-bar-wrap">
                        <div className="li-patch-bar-track">
                          <div
                            className="li-patch-bar-fill"
                            style={{
                              width: `${Math.max(0, Math.min(100, cefRuntimeProgress.percent))}%`,
                            }}
                          />
                          <div className="li-patch-bar-label">
                            {cefRuntimeProgress.phase === "extracting"
                              ? "Installing in-game UI"
                              : cefRuntimeProgress.phase === "downloading"
                                ? "Downloading in-game UI"
                                : "Checking in-game UI"}{" "}
                            {cefRuntimeProgress.percent}%
                          </div>
                        </div>
                        <div className="li-patch-file-name">
                          {cefRuntimeProgress.phase === "extracting"
                            ? "Unpacking CEF runtime..."
                            : cefRuntimeProgress.phase === "downloading"
                              ? "Downloading CEF runtime..."
                              : "Checking installed CEF runtime..."}
                        </div>
                      </div>
                    ) : queueState.flowState === "queued" ? (
                      <div className="flex w-full max-w-[420px] flex-col items-center gap-3">
                        <div className="w-full rounded-md border border-white/10 bg-black/40 px-4 py-3 text-center text-sm tracking-[0.12em] text-neutral-200">
                          {queueStatusMessage}
                        </div>
                        <button
                          className="li-action-btn"
                          onClick={onLeaveQueue}
                        >
                          Leave Queue
                        </button>
                      </div>
                    ) : showQueueReadyButton ? (
                      <button
                        className="li-action-btn li-action-btn--queue-ready"
                        onClick={onPlayNow}
                      >
                        Enter the Realm
                      </button>
                    ) : queueState.flowState === "requesting_queue" ||
                      queueState.flowState === "launching" ? (
                      <button className="li-action-btn li-action-btn--checking">
                        {queueStatusMessage}
                      </button>
                    ) : (
                      <button className="li-action-btn" onClick={onPlayNow}>
                        Enter the Realm
                      </button>
                    )}
                  </div>
                  {launcherFeedback && (
                    <div
                      className="li-inline-feedback"
                      style={{
                        maxWidth: "440px",
                        margin: "0.85rem auto 0",
                        textAlign: "center",
                        color: queueState.error ? "#fca5a5" : undefined,
                      }}
                    >
                      {launcherFeedback}
                    </div>
                  )}
                </>
              ) : (
                <WebHamburgerMenuOptions />
              )}
            </>
          )}
        </div>

        {/* Friends rail */}
        <div className="li-friends-rail">
          <div className="li-friends-header">
            <span className="li-friends-title">Friends</span>
            <button
              className="li-friends-add-btn"
              onClick={() => {
                setIsAddFriendModalOpen(true);
                setFriendRequestStatus("");
              }}
              title="Add Friend"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                width="12"
                height="12"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="2.5"
                strokeLinecap="round"
                strokeLinejoin="round"
              >
                <path d="M12 5v14M5 12h14" />
              </svg>
            </button>
          </div>

          <StatusEditor
            currentStatus={previewHome.status}
            onSave={onUpdateStatus}
          />

          <div className="li-friends-scroll">
            {previewHome.friends.length === 0 && (
              <div className="li-friends-empty">
                No friends yet. Use /friend name in game.
              </div>
            )}
            {sortedFriends.map((friend) => (
              <div
                key={getFriendSelectionKey(friend)}
                className={`li-friend-item ${friend.isFavorite ? "li-friend-item-favorite" : ""}`}
                onClick={() => setSelectedFriend(friend)}
              >
                <div className="li-friend-avatar-wrap">
                  <div className="li-friend-avatar">
                    {!friend.privacyMode && friend.className && (
                      <img
                        src={`/classes/${CLASS_IMAGE_OVERRIDES[friend.className] ?? friend.className}_Charplanner.webp`}
                        alt={friend.className}
                        onError={(e) => {
                          e.currentTarget.style.display = "none";
                        }}
                      />
                    )}
                  </div>
                  <span
                    className={`li-friend-dot ${friend.isOnline ? "li-friend-dot-online" : "li-friend-dot-offline"}`}
                  />
                </div>
                <div className="li-friend-info">
                  <div className="li-friend-name">
                    {friend.displayName || friend.accountName}
                  </div>
                  <div className="li-friend-sub">
                    {friend.privacyMode
                      ? friend.isOnline
                        ? "Online"
                        : "Offline"
                      : `Lvl ${friend.level || 0} ${friend.className || "Unknown"} · ${friend.zoneName || "Offline"}`}
                  </div>
                  {friend.status?.text && (
                    <div className="li-friend-status">
                      "{friend.status.text}"
                    </div>
                  )}
                </div>
              </div>
            ))}

            {recommendedFriends.length > 0 && (
              <div className="li-friends-section">
                <div className="li-section-label">Recommended</div>
                {recommendedFriends.map((friend) => {
                  const recommendationKey = getFriendSelectionKey(friend);
                  const recommendationLabel =
                    friend.displayName || friend.accountName;

                  return (
                    <div
                      key={recommendationKey}
                      className="li-recommended-item"
                    >
                      <div className="li-recommended-copy">
                        <div className="li-friend-name">
                          {recommendationLabel}
                        </div>
                        <div className="li-friend-sub">
                          {friend.cardSubtitle}
                        </div>
                      </div>
                      <button
                        className="li-recommended-add-btn"
                        disabled={recommendedRequestBusy === recommendationKey}
                        onClick={async () => {
                          setRecommendedRequestBusy(recommendationKey);
                          const result = await onSendFriendRequest(
                            friend.displayName,
                          );
                          setFriendRequestStatus(
                            result.message || result.error || "",
                          );
                          setRecommendedRequestBusy("");
                        }}
                      >
                        {recommendedRequestBusy === recommendationKey
                          ? "Sending"
                          : "Add"}
                      </button>
                    </div>
                  );
                })}
                {friendRequestStatus && (
                  <div className="li-inline-feedback">
                    {friendRequestStatus}
                  </div>
                )}
              </div>
            )}

            {previewHome.pendingFriendRequests.length > 0 && (
              <div className="li-friends-section">
                <div className="li-section-label">
                  Pending ({previewHome.pendingFriendRequests.length})
                </div>
                {previewHome.pendingFriendRequests.map((request) => (
                  <div
                    key={getFriendRequestKey(request)}
                    className="li-request-item"
                  >
                    <div className="li-friend-name">
                      {request.requesterDisplayName ||
                        request.requesterAccountName}
                    </div>
                    <div className="li-friend-sub">
                      {request.requesterCharacterName}
                    </div>
                    <div className="li-request-actions">
                      <button
                        className="li-request-accept-btn"
                        disabled={
                          activeRequest === getFriendRequestKey(request)
                        }
                        onClick={async () => {
                          setActiveRequest(getFriendRequestKey(request));
                          const result = await onRespondToFriendRequest(
                            getFriendRequestKey(request),
                            "accept",
                          );
                          setRequestStatus(
                            result.message || result.error || "",
                          );
                          setActiveRequest("");
                        }}
                      >
                        Accept
                      </button>
                      <button
                        className="li-request-decline-btn"
                        disabled={
                          activeRequest === getFriendRequestKey(request)
                        }
                        onClick={async () => {
                          setActiveRequest(getFriendRequestKey(request));
                          const result = await onRespondToFriendRequest(
                            getFriendRequestKey(request),
                            "decline",
                          );
                          setRequestStatus(
                            result.message || result.error || "",
                          );
                          setActiveRequest("");
                        }}
                      >
                        Decline
                      </button>
                    </div>
                  </div>
                ))}
                {requestStatus && (
                  <div className="li-inline-feedback">{requestStatus}</div>
                )}
              </div>
            )}
          </div>
        </div>
      </div>

      {/* ── Bottom bar ── */}
      <div className="li-bottom-bar">
        <div className="flex items-center gap-2">
          <span
            className={`li-status-dot ${isOffline ? "li-status-dot-offline" : isStaffOnly ? "li-status-dot-staff" : "li-status-dot-online"}`}
          />
          <span>
            {isOffline
              ? "Blackthorn is offline"
              : isStaffOnly
                ? "Staff Only"
                : "Blackthorn is Online"}
          </span>
        </div>
        <span>BT Launcher v{version}</span>
      </div>

      {/* ── Add Friend Modal ── */}
      {isAddFriendModalOpen && (
        <div
          className="launcher-modal-overlay fixed inset-0 z-40 flex items-center justify-center p-6"
          onClick={() => setIsAddFriendModalOpen(false)}
        >
          <div
            className="li-add-friend-modal"
            onClick={(event) => event.stopPropagation()}
          >
            <div className="li-add-friend-header">
              <span className="li-add-friend-title">Add Friend</span>
              <button
                className="li-add-friend-close"
                onClick={() => setIsAddFriendModalOpen(false)}
                aria-label="Close add friend dialog"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  width="13"
                  height="13"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M6 18 18 6M6 6l12 12"
                  />
                </svg>
              </button>
            </div>
            <div className="li-add-friend-line" />
            <p className="li-add-friend-desc">
              Enter a character or display name
            </p>
            <input
              autoFocus
              value={friendRequestTarget}
              onChange={(event) => setFriendRequestTarget(event.target.value)}
              onKeyDown={async (event) => {
                if (event.key === "Enter" && !isSendingFriendRequest) {
                  await submitFriendRequest();
                }
              }}
              className="login-field w-full"
              placeholder="Character or display name"
            />
            {friendRequestStatus && (
              <div
                className="mt-2 text-xs"
                style={{ color: "rgba(185, 175, 155, 0.6)" }}
              >
                {friendRequestStatus}
              </div>
            )}
            <div className="li-add-friend-actions">
              <button
                className="li-request-decline-btn"
                style={{
                  flex: "0 0 auto",
                  padding: "0.45rem 1rem",
                  fontSize: "10px",
                }}
                onClick={() => setIsAddFriendModalOpen(false)}
              >
                Cancel
              </button>
              <button
                className="li-request-accept-btn"
                style={{
                  flex: "0 0 auto",
                  padding: "0.45rem 1.25rem",
                  fontSize: "10px",
                }}
                disabled={isSendingFriendRequest}
                onClick={submitFriendRequest}
              >
                {isSendingFriendRequest ? "Sending…" : "Send Request"}
              </button>
            </div>
          </div>
        </div>
      )}

      <FriendProfileModal
        friend={selectedFriend}
        activity={selectedFriendActivity}
        favoriteBusy={favoriteBusy}
        favoriteStatus={favoriteStatus}
        onClose={() => setSelectedFriend(null)}
        onRemoveFriend={async () => {
          if (!selectedFriend) return { success: false };
          const result = await onRemoveFriend(selectedFriend.displayName);
          if (result.success) {
            setSelectedFriend(null);
          }
          return result;
        }}
        onToggleFavorite={async () => {
          if (!selectedFriend) {
            return;
          }
          setFavoriteBusy(getFriendSelectionKey(selectedFriend));
          const result = await onSetFriendFavorite(
            getFriendSelectionKey(selectedFriend),
            !selectedFriend.isFavorite,
          );
          setFavoriteStatus(
            result.success
              ? `${selectedFriend.displayName || selectedFriend.accountName} ${selectedFriend.isFavorite ? "removed from" : "added to"} favorites.`
              : result.error || "Failed to update favorite state.",
          );
          setFavoriteBusy("");
        }}
      />
    </div>
  );
}
// --- Play Now Bar ---

interface PlayNowBarProps {
  version: string;
  onPlayNow: () => void;
  onBackToLogin: () => void;
  disabled?: boolean;
  disabledReason?: string;
}

export function PlayNowBar({
  version,
  onPlayNow,
  onBackToLogin,
  disabled,
  disabledReason,
}: PlayNowBarProps) {
  return (
    <div className="absolute bottom-0 left-0 w-full z-20">
      <div className="flex items-center justify-between border-t border-white/10 bg-black/55 px-5 py-4 backdrop-blur-xl">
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
          {disabledReason && (
            <div className="text-[11px] text-amber-300 leading-tight text-left">
              {disabledReason}
            </div>
          )}
        </div>
        <DAoCButton
          onClick={onPlayNow}
          disabled={disabled}
          className="w-44 py-3 text-lg"
        >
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
    <div className="glass-panel flex w-full max-w-[520px] flex-col items-center rounded-[28px] p-8 text-white">
      <div className="text-lg text-white leading-none">
        Downloading game files
      </div>
      <div className="mt-2 text-sm text-neutral-300">
        This may take a few minutes
      </div>
      <div className="glass-panel-soft relative mt-5 h-10 w-full overflow-hidden rounded-2xl">
        <div
          className={`absolute inset-y-0 left-0 w-[${percentage}px] rounded-2xl bg-white/20 z-10`}
          style={{ width: `${percentage}px` }}
        ></div>
        <div className="absolute inset-0 flex items-center justify-center px-4 text-center text-xs text-white z-20">
          {currentFile}
        </div>
      </div>
      <button className="mt-4 text-gray-200 text-xs" onClick={onSkip}>
        Skip Patching
      </button>
    </div>
  );
}

// --- Patching Old View ---

interface PatchingOldViewProps {
  currentFile: string;
  onSkip: () => void;
}

export function PatchingOldView({ currentFile, onSkip }: PatchingOldViewProps) {
  return (
    <div className="glass-panel flex w-full max-w-[520px] flex-col items-center rounded-[28px] p-8 text-white">
      <div className="text-lg text-white leading-none">
        Downloading game files
      </div>
      <div className="mt-2 text-sm text-neutral-300">
        This may take a few minutes
      </div>
      <div className="glass-panel-soft relative mt-5 h-10 w-full overflow-hidden rounded-2xl">
        <div className="absolute inset-0 flex items-center justify-center px-4 text-center text-xs text-blue-300 z-20">
          {currentFile}
        </div>
      </div>
      <button className="mt-4 text-gray-200 text-xs" onClick={onSkip}>
        Skip Patching
      </button>
    </div>
  );
}

// --- Settings Panel ---

const FLOATING_UI_ROW_COLUMNS =
  "minmax(150px, 1fr) 58px 40px 56px 120px 56px 94px 96px 72px";
const FLOATING_UI_ROW_MIN_WIDTH = "810px";

interface SettingsPanelProps {
  config: Config;
  pathError: string;
  accountHome: LauncherAccountHome | null;
  mode?: "launcher" | "game";
  onSwitchMode?: (mode: "launcher" | "game") => void;
  onOpenSetGamePath: () => void;
  onContinue: () => void;
  onConfigChange: (config: Config) => void;
  onSaveConfig: (config: Config) => void | Promise<void>;
  onUpdateDisplayName: (
    displayName: string,
  ) => Promise<{ success: boolean; error?: string }>;
  onUpdatePrivacyMode: (
    privacyMode: boolean,
  ) => Promise<{ success: boolean; error?: string }>;
  onSetCharacterPage: (
    page: 1 | 2,
  ) => Promise<{ success: boolean; error?: string }>;
  onOpenKeybindings: () => void;
}

function SettingsDisplayNameEditor({
  initialValue,
  onSave,
}: {
  initialValue: string;
  onSave: (value: string) => Promise<{ success: boolean; error?: string }>;
}) {
  const [value, setValue] = React.useState(initialValue);
  const [error, setError] = React.useState<string | null>(null);
  const [isSaving, setIsSaving] = React.useState(false);

  React.useEffect(() => {
    setValue(initialValue);
  }, [initialValue]);

  const saveIfChanged = React.useCallback(async () => {
    const nextValue = value.trim();
    const currentValue = initialValue.trim();
    if (isSaving || nextValue === currentValue) return;

    setIsSaving(true);
    setError(null);
    const result = await onSave(value);
    if (!result.success) {
      setError(result.error || "Failed to save display name.");
    }
    setIsSaving(false);
  }, [initialValue, isSaving, onSave, value]);

  return (
    <>
      <div className="settings-section-label">Display Name</div>
      <input
        className="login-field"
        style={{ width: "100%" }}
        value={value}
        onChange={(e) => setValue(e.target.value)}
        onBlur={() => {
          void saveIfChanged();
        }}
        placeholder="Display Name"
        onKeyDown={(e) => {
          if (e.key === "Enter") {
            e.preventDefault();
            void saveIfChanged();
            (e.currentTarget as HTMLInputElement).blur();
          }
        }}
      />
      {isSaving && (
        <div className="settings-feedback settings-feedback-ok">Saving…</div>
      )}
      {error && (
        <div className="settings-feedback settings-feedback-err">{error}</div>
      )}
    </>
  );
}

function FloatingUiSelect({
  value,
  options,
  onChange,
  ariaLabel,
  width,
}: {
  value: string;
  options: readonly (string | { label: string; value: string })[];
  onChange: (value: string) => void;
  ariaLabel: string;
  width: string;
}) {
  const [open, setOpen] = React.useState(false);
  const containerRef = React.useRef<HTMLDivElement>(null);
  const getOptionValue = (option: string | { label: string; value: string }) =>
    typeof option === "string" ? option : option.value;
  const getOptionLabel = (option: string | { label: string; value: string }) =>
    typeof option === "string" ? option : option.label;
  const selectedOption = options.find(
    (option) => getOptionValue(option) === value,
  );

  React.useEffect(() => {
    if (!open) return;
    const close = (event: MouseEvent) => {
      if (!containerRef.current?.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  return (
    <div ref={containerRef} style={{ position: "relative", width }}>
      <button
        type="button"
        className="settings-command-field"
        aria-label={ariaLabel}
        aria-expanded={open}
        onClick={() => setOpen((current) => !current)}
        style={{
          width: "100%",
          minHeight: "28px",
          padding: "0.25rem 0.45rem",
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          gap: "0.35rem",
          cursor: "pointer",
          textAlign: "left",
          background: "rgba(11, 10, 11, 0.72)",
          border: open
            ? "1px solid rgba(210, 214, 220, 0.38)"
            : "1px solid rgba(255, 255, 255, 0.12)",
          color: "rgba(232, 234, 238, 0.9)",
          fontFamily: "inherit",
          fontSize: "0.76rem",
        }}
      >
        <span
          style={{
            overflow: "hidden",
            textOverflow: "ellipsis",
            whiteSpace: "nowrap",
          }}
        >
          {selectedOption ? getOptionLabel(selectedOption) : value}
        </span>
        <span style={{ color: "rgba(220,210,195,0.65)", fontSize: "0.7rem" }}>
          ▾
        </span>
      </button>
      {open && (
        <div
          role="listbox"
          aria-label={ariaLabel}
          style={{
            position: "absolute",
            left: 0,
            top: "calc(100% + 4px)",
            width: "100%",
            maxHeight: "220px",
            overflowY: "auto",
            zIndex: 100,
            padding: "0.2rem",
            background: "rgba(24, 25, 28, 0.99)",
            border: "1px solid rgba(210, 214, 220, 0.24)",
            borderRadius: "4px",
            boxShadow:
              "0 12px 24px rgba(0,0,0,0.6), 0 0 0 1px rgba(0,0,0,0.35)",
          }}
        >
          {options.map((option) => {
            const optionValue = getOptionValue(option);
            const optionLabel = getOptionLabel(option);

            return (
              <button
                key={optionValue}
                type="button"
                role="option"
                aria-selected={optionValue === value}
                onClick={() => {
                  onChange(optionValue);
                  setOpen(false);
                }}
                style={{
                  display: "block",
                  width: "100%",
                  padding: "0.38rem 0.5rem",
                  border: "none",
                  borderRadius: "3px",
                  background:
                    optionValue === value
                      ? "rgba(190, 198, 208, 0.16)"
                      : "transparent",
                  color:
                    optionValue === value
                      ? "rgba(245, 247, 250, 0.98)"
                      : "rgba(214, 218, 224, 0.84)",
                  fontFamily: getFloatingUiFontFamilyCss(optionValue),
                  fontSize: "0.76rem",
                  lineHeight: 1.25,
                  textAlign: "left",
                  cursor: "pointer",
                }}
                onMouseEnter={(event) => {
                  event.currentTarget.style.background =
                    "rgba(190, 198, 208, 0.12)";
                }}
                onMouseLeave={(event) => {
                  event.currentTarget.style.background =
                    optionValue === value
                      ? "rgba(190, 198, 208, 0.16)"
                      : "transparent";
                }}
              >
                {optionLabel}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}

const FLOATING_UI_PREVIEW_WIDTH = 520;
const FLOATING_UI_PREVIEW_HEIGHT = 256;

type FloatingUiPositionDraft = { x: number; y: number };
type FloatingUiMonitorBounds = {
  x: number;
  y: number;
  width: number;
  height: number;
};

function computeDefaultFloatingUiPosition(
  monitor: FloatingUiMonitorBounds,
): FloatingUiPositionDraft {
  return {
    x: monitor.x + Math.max(0, (monitor.width - FLOATING_UI_PREVIEW_WIDTH) / 2),
    y:
      monitor.y +
      Math.max(0, monitor.height * 0.55 - FLOATING_UI_PREVIEW_HEIGHT / 2),
  };
}

function clampFloatingUiPosition(
  position: FloatingUiPositionDraft,
  monitor: FloatingUiMonitorBounds,
): FloatingUiPositionDraft {
  return {
    x: Math.min(
      monitor.x + Math.max(0, monitor.width - FLOATING_UI_PREVIEW_WIDTH),
      Math.max(monitor.x, position.x),
    ),
    y: Math.min(
      monitor.y + Math.max(0, monitor.height - FLOATING_UI_PREVIEW_HEIGHT),
      Math.max(monitor.y, position.y),
    ),
  };
}

function FloatingUiPositionPicker({
  monitor,
  initialPosition,
  onClose,
  onSave,
}: {
  monitor: FloatingUiMonitorBounds;
  initialPosition: FloatingUiPositionDraft;
  onClose: () => void;
  onSave: (position: FloatingUiPositionDraft) => void;
}) {
  const [position, setPosition] = React.useState<FloatingUiPositionDraft>(
    clampFloatingUiPosition(initialPosition, monitor),
  );
  const dragRef = React.useRef<{
    startClientX: number;
    startClientY: number;
    startX: number;
    startY: number;
  } | null>(null);

  React.useEffect(() => {
    setPosition(clampFloatingUiPosition(initialPosition, monitor));
  }, [initialPosition, monitor]);

  React.useEffect(() => {
    const onMouseMove = (event: MouseEvent) => {
      const drag = dragRef.current;
      if (!drag || (event.buttons & 1) !== 1) {
        return;
      }

      const nextPosition = clampFloatingUiPosition(
        {
          x: drag.startX + (event.clientX - drag.startClientX),
          y: drag.startY + (event.clientY - drag.startClientY),
        },
        monitor,
      );
      setPosition(nextPosition);
    };

    const stopDragging = () => {
      dragRef.current = null;
    };

    window.addEventListener("mousemove", onMouseMove);
    window.addEventListener("mouseup", stopDragging);
    window.addEventListener("blur", stopDragging);

    return () => {
      window.removeEventListener("mousemove", onMouseMove);
      window.removeEventListener("mouseup", stopDragging);
      window.removeEventListener("blur", stopDragging);
    };
  }, [monitor]);

  const canvasWidth = 720;
  const canvasHeight = 420;
  const scale = Math.min(
    canvasWidth / monitor.width,
    canvasHeight / monitor.height,
  );
  const scaledMonitorWidth = Math.round(monitor.width * scale);
  const scaledMonitorHeight = Math.round(monitor.height * scale);
  const scaledWindowWidth = Math.round(FLOATING_UI_PREVIEW_WIDTH * scale);
  const scaledWindowHeight = Math.round(FLOATING_UI_PREVIEW_HEIGHT * scale);
  const offsetX = Math.round((canvasWidth - scaledMonitorWidth) / 2);
  const offsetY = Math.round((canvasHeight - scaledMonitorHeight) / 2);
  const previewLeft = offsetX + Math.round((position.x - monitor.x) * scale);
  const previewTop = offsetY + Math.round((position.y - monitor.y) * scale);

  return (
    <div className="fixed inset-0 z-[90] flex items-center justify-center bg-[rgba(3,4,8,0.72)] p-4 backdrop-blur-sm">
      <div
        className="settings-card"
        style={{
          width: "min(860px, calc(100vw - 2rem))",
          maxWidth: "860px",
        }}
      >
        <div className="settings-card-line" />
        <div
          className="settings-card-header"
          style={{ justifyContent: "center" }}
        >
          <div
            className="settings-card-title"
            style={{ fontSize: "0.95rem", letterSpacing: "0.22em" }}
          >
            Floating UI Position
          </div>
          <button
            className="settings-close-btn"
            onClick={onClose}
            aria-label="Close floating UI position picker"
          >
            <span aria-hidden="true">x</span>
          </button>
        </div>
        <div className="settings-card-body" style={{ paddingTop: "1rem" }}>
          <div
            className="settings-path-note"
            style={{
              marginBottom: "1rem",
              textAlign: "center",
              fontSize: "0.8rem",
              lineHeight: 1.45,
            }}
          >
            Drag the preview window to choose where the real floating UI should
            appear.
          </div>
          <div
            style={{
              margin: "0 auto",
              width: "100%",
              maxWidth: `${canvasWidth}px`,
              padding: "1rem",
              border: "1px solid rgba(255,255,255,0.08)",
              background:
                "linear-gradient(180deg, rgba(18,21,27,0.96), rgba(10,12,16,0.98))",
              boxShadow: "inset 0 0 0 1px rgba(255,255,255,0.03)",
            }}
          >
            <div
              style={{
                position: "relative",
                width: `${canvasWidth}px`,
                height: `${canvasHeight}px`,
                margin: "0 auto",
                background:
                  "radial-gradient(circle at 50% 35%, rgba(124,142,169,0.14), rgba(0,0,0,0) 48%), linear-gradient(180deg, rgba(6,9,14,0.98), rgba(16,20,26,0.98))",
                border: "1px solid rgba(214,218,224,0.16)",
                overflow: "hidden",
              }}
            >
              <div
                style={{
                  position: "absolute",
                  left: `${offsetX}px`,
                  top: `${offsetY}px`,
                  width: `${scaledMonitorWidth}px`,
                  height: `${scaledMonitorHeight}px`,
                  border: "1px solid rgba(255,255,255,0.18)",
                  boxShadow: "inset 0 0 0 1px rgba(255,255,255,0.03)",
                }}
              />
              <div
                onMouseDown={(event) => {
                  if (event.button !== 0) return;
                  event.preventDefault();
                  dragRef.current = {
                    startClientX: event.clientX,
                    startClientY: event.clientY,
                    startX: position.x,
                    startY: position.y,
                  };
                }}
                style={{
                  position: "absolute",
                  left: `${previewLeft}px`,
                  top: `${previewTop}px`,
                  width: `${scaledWindowWidth}px`,
                  height: `${scaledWindowHeight}px`,
                  display: "flex",
                  flexDirection: "column",
                  border: "1px solid rgba(210,214,220,0.42)",
                  background:
                    "linear-gradient(180deg, rgba(23,27,34,0.96), rgba(11,13,18,0.98))",
                  boxShadow:
                    "0 18px 32px rgba(0,0,0,0.42), inset 0 0 0 1px rgba(255,255,255,0.05)",
                  cursor: "move",
                  userSelect: "none",
                }}
              >
                <div
                  style={{
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "space-between",
                    padding: "0.45rem 0.65rem",
                    borderBottom: "1px solid rgba(210,214,220,0.16)",
                    background: "rgba(36,42,52,0.92)",
                    fontSize: "0.72rem",
                    letterSpacing: "0.14em",
                    textTransform: "uppercase",
                    color: "rgba(229,232,238,0.88)",
                  }}
                >
                  <span>Floating UI</span>
                  <span style={{ color: "rgba(156,163,175,0.95)" }}>Drag</span>
                </div>
                <div
                  style={{
                    flex: 1,
                    display: "flex",
                    flexDirection: "column",
                    alignItems: "center",
                    justifyContent: "center",
                    gap: "0.22rem",
                    background:
                      "radial-gradient(circle at 50% 30%, rgba(118,135,160,0.09), rgba(0,0,0,0) 50%)",
                  }}
                >
                  <div
                    style={{
                      color: "#f59e0b",
                      fontSize: `${Math.max(20, 30 * scale)}px`,
                      fontWeight: 700,
                    }}
                  >
                    123
                  </div>
                  <div
                    style={{
                      color: "#34d399",
                      fontSize: `${Math.max(18, 24 * scale)}px`,
                      fontWeight: 700,
                    }}
                  >
                    +245
                  </div>
                  <div
                    style={{
                      color: "#d8b4fe",
                      fontSize: `${Math.max(18, 24 * scale)}px`,
                      fontWeight: 700,
                    }}
                  >
                    IMMUNE
                  </div>
                </div>
              </div>
            </div>
          </div>
          <div
            style={{
              marginTop: "1rem",
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              gap: "0.75rem",
            }}
          >
            <div className="settings-feedback" style={{ margin: 0 }}>
              X: {Math.round(position.x)} · Y: {Math.round(position.y)}
            </div>
            <div style={{ display: "flex", gap: "0.6rem" }}>
              <button
                type="button"
                className="settings-mini-action-btn"
                style={{ width: "auto", minWidth: "92px", margin: 0 }}
                onClick={onClose}
              >
                Cancel
              </button>
              <button
                type="button"
                className="settings-mini-action-btn"
                style={{ width: "auto", minWidth: "92px", margin: 0 }}
                onClick={() => onSave(position)}
              >
                Save
              </button>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

const DEFAULT_NAMEPLATE_DISTANCE_PATCH = {
  enabled: true,
  playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
  monsterRange: 1200,
};
const MIN_MONSTER_NAMEPLATE_RANGE = 1200;
const MAX_MONSTER_NAMEPLATE_RANGE = 4000;

function clampMonsterNameplateRange(value: number) {
  if (!Number.isFinite(value))
    return DEFAULT_NAMEPLATE_DISTANCE_PATCH.monsterRange;
  return Math.min(
    MAX_MONSTER_NAMEPLATE_RANGE,
    Math.max(MIN_MONSTER_NAMEPLATE_RANGE, value),
  );
}

export function SettingsPanel({
  config,
  pathError,
  accountHome,
  mode = "launcher",
  onSwitchMode,
  onOpenSetGamePath,
  onContinue,
  onConfigChange,
  onSaveConfig,
  onUpdateDisplayName,
  onUpdatePrivacyMode,
  onSetCharacterPage,
  onOpenKeybindings,
}: SettingsPanelProps) {
  const [charPageStatus, setCharPageStatus] = React.useState<string>("");
  const [charPageIsError, setCharPageIsError] = React.useState(false);
  const [privacyStatus, setPrivacyStatus] = React.useState<string>("");
  const [privacyIsError, setPrivacyIsError] = React.useState(false);
  const [privacySaving, setPrivacySaving] = React.useState(false);
  const [questRumorsEnabled, setQuestRumorsEnabledState] = React.useState(true);
  const [questRumorsLoaded, setQuestRumorsLoaded] = React.useState(false);
  const [questRumorsSaving, setQuestRumorsSaving] = React.useState(false);
  const [questRumorsStatus, setQuestRumorsStatus] = React.useState("");
  const [questRumorsIsError, setQuestRumorsIsError] = React.useState(false);
  const currentPage = (accountHome?.characterPage ?? 1) as 1 | 2;
  const [iconVersion, setIconVersionState] = React.useState<"old" | "new">(
    config.uiOptions?.iconVersion ?? readStoredIconVersion,
  );
  React.useEffect(() => {
    if (config.uiOptions?.iconVersion) {
      setIconVersionState(config.uiOptions.iconVersion);
    }
  }, [config.uiOptions?.iconVersion]);
  const setIconVersion = (v: "old" | "new") => {
    const nextConfig = {
      ...config,
      uiOptions: { ...config.uiOptions, iconVersion: v },
    };
    onConfigChange(nextConfig);
    void setStoredIconVersion(v);
    setIconVersionState(v);
  };
  const keepBtuiVisibleOnBlur =
    config.uiOptions?.keepBtuiVisibleOnBlur ?? false;
  const btuiWindowMode = config.uiOptions?.btuiWindowMode ?? "companion";
  const linuxGameLaunchMode = config.uiOptions?.linuxGameLaunchMode ?? "auto";
  const linuxGameCustomCommand = config.uiOptions?.linuxGameCustomCommand ?? "";
  const linuxWineExecutable = config.uiOptions?.linuxWineExecutable ?? "";
  const linuxWinePrefix = config.uiOptions?.linuxWinePrefix ?? "";
  const floatingUiAppearance = normalizeFloatingUiAppearanceMap(
    config.uiOptions?.floatingUiAppearance,
  );
  const floatingUiEnabled =
    config.uiOptions?.floatingUiEnabled ?? readFloatingUiEnabled();
  const floatingUiStaggerMs =
    config.uiOptions?.floatingUiStaggerMs ?? readFloatingUiStaggerMs();
  const floatingUiCommonFont = (() => {
    const fonts = FLOATING_UI_APPEARANCE_OPTIONS.map(
      (option) => floatingUiAppearance[option.key].fontFamily,
    );
    return fonts.every((font) => font === fonts[0]) ? fonts[0] : "";
  })();
  const nameplateDistancePatch = {
    ...DEFAULT_NAMEPLATE_DISTANCE_PATCH,
    ...(config.uiOptions?.nameplateDistancePatch ?? {}),
    enabled: true,
    playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
    monsterRange: clampMonsterNameplateRange(
      config.uiOptions?.nameplateDistancePatch?.monsterRange ??
        DEFAULT_NAMEPLATE_DISTANCE_PATCH.monsterRange,
    ),
  };
  const [launcherConfigPath, setLauncherConfigPath] = React.useState("");
  const [linuxRuntimeStatus, setLinuxRuntimeStatus] =
    React.useState<LinuxRuntimeStatus | null>(null);
  const [winePreflight, setWinePreflight] =
    React.useState<LinuxWinePreflightResult | null>(null);
  const [winePreflightRunning, setWinePreflightRunning] = React.useState(false);
  const [floatingUiCustomizeOpen, setFloatingUiCustomizeOpen] =
    React.useState(false);
  const [floatingUiPositionPickerOpen, setFloatingUiPositionPickerOpen] =
    React.useState(false);
  const [floatingUiPositionPickerMonitor, setFloatingUiPositionPickerMonitor] =
    React.useState<FloatingUiMonitorBounds | null>(null);
  const [
    floatingUiPositionPickerInitialPosition,
    setFloatingUiPositionPickerInitialPosition,
  ] = React.useState<FloatingUiPositionDraft | null>(null);
  const isGameSettings = mode === "game";

  React.useEffect(() => {
    if (!isTauri) return;
    let unlisten: (() => void) | undefined;
    void listen<{ x?: number; y?: number }>(
      "floating-ui-position-saved",
      (event) => {
        const x = Number(event.payload?.x);
        const y = Number(event.payload?.y);
        if (!Number.isFinite(x) || !Number.isFinite(y)) return;
        const nextConfig = {
          ...config,
          uiOptions: { ...config.uiOptions, floatingUiPosition: { x, y } },
        };
        onConfigChange(nextConfig);
        void onSaveConfig(nextConfig);
        setFloatingUiCustomizeOpen(true);
      },
    ).then((cleanup) => {
      unlisten = cleanup;
    });
    return () => unlisten?.();
  }, [config, onConfigChange, onSaveConfig]);

  React.useEffect(() => {
    if (!isLinuxLauncher()) {
      return;
    }

    getLinuxRuntimeStatus().then(setLinuxRuntimeStatus);
    invoke<string>("get_launcher_config_path")
      .then(setLauncherConfigPath)
      .catch((error) => {
        console.warn(
          "[Settings] Failed to resolve launcher config path",
          error,
        );
      });
  }, []);

  React.useEffect(() => {
    if (!isGameSettings) {
      return;
    }

    let cancelled = false;
    setQuestRumorsLoaded(false);
    setQuestRumorsStatus("");
    setQuestRumorsIsError(false);

    httpGet("account/quest-rumors")
      .then((response) => {
        if (cancelled) return;

        if (response?.success) {
          setQuestRumorsEnabledState(Boolean(response.enabled));
          setQuestRumorsLoaded(true);
          return;
        }

        setQuestRumorsLoaded(true);
        setQuestRumorsIsError(true);
        setQuestRumorsStatus(
          response?.error || "Failed to load quest rumor setting.",
        );
      })
      .catch((error) => {
        if (cancelled) return;
        console.warn("Failed to load quest rumor setting.", error);
        setQuestRumorsLoaded(true);
        setQuestRumorsIsError(true);
        setQuestRumorsStatus("Failed to load quest rumor setting.");
      });

    return () => {
      cancelled = true;
    };
  }, [isGameSettings]);

  const setKeepBtuiVisibleOnBlur = (enabled: boolean) => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur: enabled,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setBtuiWindowMode = (mode: "companion" | "x11Overlay") => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode: mode,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setLinuxGameLaunchMode = (mode: "manual" | "auto") => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode,
        linuxGameLaunchMode: mode,
        linuxGameLaunchModeConfigured: true,
        linuxGameCustomCommand,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setLinuxGameCustomCommand = (command: string) => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode,
        linuxGameLaunchMode,
        linuxGameCustomCommand: command,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setLinuxWineExecutable = (executable: string) => {
    const nextConfig = {
      ...config,
      uiOptions: { ...config.uiOptions, linuxWineExecutable: executable },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
    setWinePreflight(null);
  };
  const setLinuxWinePrefix = (prefix: string) => {
    const nextConfig = {
      ...config,
      uiOptions: { ...config.uiOptions, linuxWinePrefix: prefix },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
    setWinePreflight(null);
  };
  const browseLinuxWinePrefix = async () => {
    const selectedPath = await open({
      directory: true,
      multiple: false,
      ...(linuxWinePrefix.trim()
        ? { defaultPath: linuxWinePrefix.trim() }
        : {}),
    });
    if (selectedPath) setLinuxWinePrefix(selectedPath);
  };
  const runWinePreflight = async () => {
    setWinePreflightRunning(true);
    setWinePreflight(null);
    try {
      setWinePreflight(
        await checkLinuxWineSetup({
          wineExecutable: linuxWineExecutable,
          winePrefix: linuxWinePrefix,
          gamePath: config.gamePath,
        }),
      );
    } catch (error) {
      setWinePreflight({
        ready: false,
        executable: linuxWineExecutable.trim() || "wine",
        prefix: linuxWinePrefix.trim() || null,
        prefixArchitecture: null,
        checks: [
          {
            key: "executable",
            status: "fail",
            message:
              error instanceof Error
                ? error.message
                : "Wine setup check failed.",
          },
        ],
      });
    } finally {
      setWinePreflightRunning(false);
    }
  };
  const setNameplateDistancePatch = (
    nextPatch: typeof DEFAULT_NAMEPLATE_DISTANCE_PATCH,
  ) => {
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode,
        linuxGameLaunchMode,
        linuxGameCustomCommand,
        nameplateDistancePatch: nextPatch,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setFloatingUiAppearance = (
    key: FloatingUiAppearanceKey,
    nextValues: {
      enabled?: boolean;
      fontColor?: string;
      critColor?: string;
      fontSize?: number;
      critFontSize?: number;
      fontFamily?: string;
      direction?: "up" | "down";
      bold?: boolean;
    },
  ) => {
    const currentAppearance = floatingUiAppearance[key];
    const nextAppearance = {
      ...floatingUiAppearance,
      [key]: {
        enabled: nextValues.enabled ?? currentAppearance.enabled,
        fontColor:
          normalizeFloatingUiFontColor(
            nextValues.fontColor ?? currentAppearance.fontColor,
          ) || currentAppearance.fontColor,
        critColor:
          normalizeFloatingUiFontColor(
            nextValues.critColor ?? currentAppearance.critColor,
          ) || currentAppearance.critColor,
        fontSize: clampFloatingUiFontSize(
          nextValues.fontSize ?? currentAppearance.fontSize,
        ),
        critFontSize: clampFloatingUiFontSize(
          nextValues.critFontSize ?? currentAppearance.critFontSize,
        ),
        fontFamily: nextValues.fontFamily ?? currentAppearance.fontFamily,
        direction: nextValues.direction ?? currentAppearance.direction,
        bold: nextValues.bold ?? currentAppearance.bold,
      },
    };
    writeFloatingUiAppearanceSettings(nextAppearance);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode,
        linuxGameLaunchMode,
        linuxGameCustomCommand,
        floatingUiAppearance: nextAppearance,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setFloatingUiEnabled = (enabled: boolean) => {
    writeFloatingUiEnabled(enabled);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        floatingUiEnabled: enabled,
        floatingUiAppearance,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setAllFloatingUiFonts = (fontFamily: string) => {
    const nextAppearance = FLOATING_UI_APPEARANCE_OPTIONS.reduce(
      (result, option) => {
        result[option.key] = {
          ...floatingUiAppearance[option.key],
          fontFamily,
        };
        return result;
      },
      { ...floatingUiAppearance },
    );
    writeFloatingUiAppearanceSettings(nextAppearance);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        floatingUiAppearance: nextAppearance,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const setFloatingUiStaggerMs = (value: number) => {
    const clamped = writeFloatingUiStaggerMs(value);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        floatingUiStaggerMs: clamped,
      },
    };
    onConfigChange(nextConfig);
    onSaveConfig(nextConfig);
  };
  const resetFloatingUiAppearance = async () => {
    const nextAppearance = normalizeFloatingUiAppearanceMap(
      DEFAULT_FLOATING_UI_APPEARANCE,
    );
    writeFloatingUiAppearanceSettings(nextAppearance);
    writeFloatingUiEnabled(floatingUiEnabled);
    const nextConfig = {
      ...config,
      uiOptions: {
        ...config.uiOptions,
        keepBtuiVisibleOnBlur,
        btuiWindowMode,
        linuxGameLaunchMode,
        linuxGameCustomCommand,
        floatingUiAppearance: nextAppearance,
        floatingUiEnabled,
        floatingUiPosition: undefined,
      },
    };
    onConfigChange(nextConfig);
    if (isTauri) {
      try {
        await invoke("reset_floating_ui_position");
      } catch (error) {
        console.warn("Failed to reset floating UI position natively:", error);
      }
    }
    await onSaveConfig(nextConfig);
  };
  const closeFloatingUiCustomize = () => {
    // Controls save immediately, and this final write makes closing the editor
    // safe even if the last change happened just before the click.
    writeFloatingUiAppearanceSettings(floatingUiAppearance);
    writeFloatingUiEnabled(floatingUiEnabled);
    setFloatingUiCustomizeOpen(false);
  };
  const startFloatingUiPositionEditor = async () => {
    if (!isTauri) return;
    await openWindow(
      { WindowName: "FloatingUiPositionEditor" },
      { position: config.uiOptions?.floatingUiPosition ?? null },
      { forceShow: true },
    );
    setFloatingUiCustomizeOpen(false);
  };
  const saveFloatingUiPosition = (position: FloatingUiPositionDraft) => {
    const nextConfig = {
      ...config,
      uiOptions: { ...config.uiOptions, floatingUiPosition: position },
    };
    onConfigChange(nextConfig);
    void onSaveConfig(nextConfig);
    setFloatingUiPositionPickerOpen(false);
  };
  const setQuestRumorsEnabled = async (enabled: boolean) => {
    const previous = questRumorsEnabled;
    setQuestRumorsSaving(true);
    setQuestRumorsStatus("");
    setQuestRumorsIsError(false);
    setQuestRumorsEnabledState(enabled);

    try {
      const response = await httpPost("account/quest-rumors", { enabled });
      if (!response?.success) {
        setQuestRumorsEnabledState(previous);
        setQuestRumorsIsError(true);
        setQuestRumorsStatus(
          response?.error || "Failed to update quest rumor setting.",
        );
        return;
      }

      setQuestRumorsEnabledState(Boolean(response.enabled));
      setQuestRumorsStatus(
        response.enabled
          ? "Quest rumor messages enabled."
          : "Quest rumor messages disabled.",
      );
    } catch (error) {
      console.error("Failed to update quest rumor setting.", error);
      setQuestRumorsEnabledState(previous);
      setQuestRumorsIsError(true);
      setQuestRumorsStatus("Failed to update quest rumor setting.");
    } finally {
      setQuestRumorsSaving(false);
    }
  };
  const buildNameplateDistancePatch = (monsterRange: number) => ({
    ...nameplateDistancePatch,
    enabled: true,
    playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
    monsterRange,
  });
  const applyNameplateDistancePatch = async (
    nextPatch = nameplateDistancePatch,
  ) => {
    try {
      await invoke<{ status: string }>("apply_nameplate_distance_patch", {
        playerRange: FIXED_NAMEPLATE_PLAYER_RANGE,
        monsterRange: nextPatch.monsterRange,
      });
    } catch (error) {
      console.error("Failed to apply nameplate distance.", error);
    }
  };
  return (
    <div className="settings-overlay">
      <div className="settings-backdrop" onClick={onContinue} />
      <div className="settings-card">
        <div className="settings-card-line" />

        {/* Header */}
        <div className="settings-card-header">
          <div
            className="settings-card-tabs"
            role="tablist"
            aria-label="Settings sections"
          >
            <button
              type="button"
              role="tab"
              aria-selected={!isGameSettings}
              className={`settings-card-tab${!isGameSettings ? " settings-card-tab-active" : ""}`}
              onClick={() => onSwitchMode?.("launcher")}
            >
              Settings
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={isGameSettings}
              className={`settings-card-tab${isGameSettings ? " settings-card-tab-active" : ""}`}
              onClick={() => onSwitchMode?.("game")}
            >
              Game Settings
            </button>
          </div>
          <button
            className="settings-close-btn"
            onClick={onContinue}
            aria-label="Close settings"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth={1.5}
              strokeLinecap="round"
              strokeLinejoin="round"
            >
              <path d="M18 6 6 18M6 6l12 12" />
            </svg>
          </button>
        </div>

        <div className="settings-card-body">
          {!isGameSettings && (
            <>
              {/* Game path — entire row is the click target */}
              <div className="settings-section-label">Game Path</div>
              <button
                className="settings-path-field"
                onClick={onOpenSetGamePath}
              >
                <span className="settings-path-value">
                  {config.gamePath || "Click to select game folder…"}
                </span>
                <svg
                  className="settings-path-icon"
                  xmlns="http://www.w3.org/2000/svg"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth={1.5}
                  strokeLinecap="round"
                  strokeLinejoin="round"
                >
                  <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
                </svg>
              </button>
              {pathError && <div className="settings-error">{pathError}</div>}
              {linuxRuntimeStatus?.isLinux && launcherConfigPath && (
                <div className="settings-path-note">
                  <span>Config saved to</span>
                  <span>{launcherConfigPath}</span>
                </div>
              )}

              {accountHome && (
                <>
                  <div className="settings-section-label">Privacy Mode</div>
                  <button
                    className="settings-toggle-row"
                    disabled={privacySaving}
                    onClick={async () => {
                      setPrivacySaving(true);
                      setPrivacyStatus("");
                      setPrivacyIsError(false);
                      const nextPrivacyMode = !accountHome.privacyMode;
                      const result = await onUpdatePrivacyMode(nextPrivacyMode);
                      setPrivacyIsError(!result.success);
                      setPrivacyStatus(
                        result.success
                          ? nextPrivacyMode
                            ? "Privacy mode enabled."
                            : "Privacy mode disabled."
                          : result.error || "Failed to update privacy mode.",
                      );
                      setPrivacySaving(false);
                    }}
                  >
                    <span className="settings-toggle-copy">
                      <span className="settings-toggle-title">
                        Show only Display Name
                      </span>
                      <span className="settings-toggle-desc">
                        Friends will only see whether you are online or offline.
                      </span>
                    </span>
                    <span
                      className={`settings-toggle ${accountHome.privacyMode ? "settings-toggle-on" : ""}`}
                    >
                      <span className="settings-toggle-knob" />
                    </span>
                  </button>
                  {privacyStatus && (
                    <div
                      className={`settings-feedback ${privacyIsError ? "settings-feedback-err" : "settings-feedback-ok"}`}
                      style={{ marginTop: "0.4rem" }}
                    >
                      {privacyStatus}
                    </div>
                  )}
                </>
              )}

              <div className="settings-section-label">BTUI Icon Style</div>
              <div style={{ display: "flex", gap: "0.5rem", width: "100%" }}>
                {(["old", "new"] as const).map((v) => (
                  <button
                    key={v}
                    className="li-request-accept-btn"
                    style={{
                      flex: 1,
                      fontSize: "11px",
                      padding: "0.3rem 0",
                      opacity: iconVersion === v ? 1 : 0.4,
                    }}
                    onClick={() => setIconVersion(v)}
                  >
                    {v === "old" ? "Classic" : "New"}
                  </button>
                ))}
              </div>

              <div className="settings-section-label">BTUI Windows</div>
            </>
          )}

          {isGameSettings && accountHome && (
            <>
              <div className="settings-section-label">Character Page</div>
              <div style={{ display: "flex", gap: "0.5rem", width: "100%" }}>
                {([1, 2] as const).map((page) => (
                  <button
                    key={page}
                    className="li-request-accept-btn"
                    style={{
                      flex: 1,
                      fontSize: "11px",
                      padding: "0.3rem 0",
                      opacity: currentPage === page ? 1 : 0.4,
                    }}
                    onClick={async () => {
                      if (currentPage === page) return;
                      setCharPageStatus("");
                      setCharPageIsError(false);
                      const result = await onSetCharacterPage(page);
                      setCharPageIsError(!result.success);
                      setCharPageStatus(
                        result.success
                          ? ""
                          : result.error || "Failed to set character page.",
                      );
                    }}
                  >
                    Page {page}
                  </button>
                ))}
              </div>
              {charPageStatus && (
                <div
                  className={`settings-feedback ${charPageIsError ? "settings-feedback-err" : "settings-feedback-ok"}`}
                  style={{ marginTop: "0.4rem" }}
                >
                  {charPageStatus}
                </div>
              )}
            </>
          )}

          {isGameSettings && (
            <>
              <div className="settings-section-label">Quest Rumors</div>
              <button
                className="settings-toggle-row"
                disabled={questRumorsSaving || !questRumorsLoaded}
                onClick={() => {
                  void setQuestRumorsEnabled(!questRumorsEnabled);
                }}
              >
                <span className="settings-toggle-copy">
                  <span className="settings-toggle-title">
                    Nearby quest rumors
                  </span>
                  <span className="settings-toggle-desc">
                    NPC gossip about nearby quest objectives.
                  </span>
                </span>
                <span
                  className={`settings-toggle ${questRumorsEnabled ? "settings-toggle-on" : ""}`}
                >
                  <span className="settings-toggle-knob" />
                </span>
              </button>
              {questRumorsStatus && (
                <div
                  className={`settings-feedback ${questRumorsIsError ? "settings-feedback-err" : "settings-feedback-ok"}`}
                  style={{ marginTop: "0.4rem" }}
                >
                  {questRumorsStatus}
                </div>
              )}
            </>
          )}

          {!isGameSettings && (
            <>
              {linuxRuntimeStatus?.isLinux && (
                <>
                  <div
                    style={{ display: "flex", gap: "0.5rem", width: "100%" }}
                  >
                    {(
                      [
                        ["manual", "Manual Launch"],
                        ["auto", "Launcher Starts Game"],
                      ] as const
                    ).map(([mode, label]) => (
                      <button
                        key={mode}
                        className="li-request-accept-btn"
                        style={{
                          flex: 1,
                          fontSize: "11px",
                          padding: "0.3rem 0",
                          opacity: linuxGameLaunchMode === mode ? 1 : 0.4,
                        }}
                        onClick={() => setLinuxGameLaunchMode(mode)}
                      >
                        {label}
                      </button>
                    ))}
                  </div>
                  {linuxGameLaunchMode === "auto" && (
                    <div className="settings-command-wrap">
                      <div className="settings-slider-header">
                        <span>Custom command</span>
                      </div>
                      <textarea
                        className="settings-command-field"
                        value={linuxGameCustomCommand}
                        onChange={(event) =>
                          setLinuxGameCustomCommand(event.target.value)
                        }
                        placeholder='Optional. Example: BASE="$HOME/wineprefixes/daoc-blackthorn" WINEPREFIX="$BASE/prefix" WINEARCH=win32 wine "$BASE/client/linux.bat"'
                        rows={3}
                        spellCheck={false}
                      />
                    </div>
                  )}
                  <div className="settings-command-wrap">
                    <div className="settings-slider-header">
                      <span>Wine executable</span>
                    </div>
                    <input
                      className="settings-command-field"
                      value={linuxWineExecutable}
                      onChange={(event) =>
                        setLinuxWineExecutable(event.target.value)
                      }
                      placeholder="wine"
                      spellCheck={false}
                    />
                  </div>
                  <div className="settings-command-wrap">
                    <div className="settings-slider-header">
                      <span>Wine prefix</span>
                    </div>
                    <div className="linux-wine-prefix-row">
                      <input
                        className="settings-command-field"
                        value={linuxWinePrefix}
                        onChange={(event) =>
                          setLinuxWinePrefix(event.target.value)
                        }
                        placeholder="Optional; blank uses Wine's default prefix"
                        spellCheck={false}
                      />
                      <button
                        type="button"
                        className="li-request-accept-btn"
                        onClick={() => void browseLinuxWinePrefix()}
                      >
                        Browse
                      </button>
                      <button
                        type="button"
                        className="li-request-decline-btn"
                        disabled={!linuxWinePrefix}
                        onClick={() => setLinuxWinePrefix("")}
                      >
                        Use Default
                      </button>
                    </div>
                  </div>
                  <button
                    className="settings-save-btn linux-wine-test-button"
                    disabled={winePreflightRunning}
                    onClick={() => void runWinePreflight()}
                  >
                    {winePreflightRunning
                      ? "Testing Wine..."
                      : "Test Wine Setup"}
                  </button>
                  {winePreflight && (
                    <div
                      className={`linux-wine-preflight ${winePreflight.ready ? "linux-wine-preflight-ready" : "linux-wine-preflight-failed"}`}
                    >
                      <div className="linux-wine-preflight-title">
                        {winePreflight.ready
                          ? "Wine setup is ready"
                          : "Wine setup needs attention"}
                      </div>
                      {winePreflight.checks.map((check) => (
                        <div
                          key={check.key}
                          className={`linux-wine-preflight-check linux-wine-preflight-${check.status}`}
                        >
                          <span aria-hidden="true">
                            {check.status === "pass"
                              ? "OK"
                              : check.status === "warning"
                                ? "!"
                                : "X"}
                          </span>
                          <span>{check.message}</span>
                        </div>
                      ))}
                    </div>
                  )}
                  <div
                    className="settings-section-label"
                    style={{ marginTop: "0.65rem" }}
                  >
                    BTUI Mode
                  </div>
                  <div
                    style={{ display: "flex", gap: "0.5rem", width: "100%" }}
                  >
                    {(
                      [
                        ["companion", "Companion"],
                        ["x11Overlay", "X11 Overlay"],
                      ] as const
                    ).map(([mode, label]) => {
                      const disabled =
                        mode === "x11Overlay" &&
                        !linuxRuntimeStatus.x11Available;
                      return (
                        <button
                          key={mode}
                          className="li-request-accept-btn"
                          disabled={disabled}
                          style={{
                            flex: 1,
                            fontSize: "11px",
                            padding: "0.3rem 0",
                            opacity: btuiWindowMode === mode ? 1 : 0.4,
                          }}
                          onClick={() => setBtuiWindowMode(mode)}
                        >
                          {label}
                        </button>
                      );
                    })}
                  </div>
                  <div
                    className="settings-feedback"
                    style={{ marginTop: "0.4rem" }}
                  >
                    Display: {linuxRuntimeStatus.displayServer || "unknown"} ·
                    wine:{" "}
                    {linuxRuntimeStatus.wineAvailable ? "found" : "missing"}
                    {linuxRuntimeStatus.selectedGameRunner
                      ? ` · detected: ${linuxRuntimeStatus.selectedGameRunner}`
                      : ""}
                  </div>
                </>
              )}
              <button
                className="settings-toggle-row"
                style={{
                  marginTop: linuxRuntimeStatus?.isLinux ? "0.65rem" : 0,
                }}
                onClick={() => setKeepBtuiVisibleOnBlur(!keepBtuiVisibleOnBlur)}
              >
                <span className="settings-toggle-copy">
                  <span className="settings-toggle-title">
                    Keep visible outside the game
                  </span>
                  <span className="settings-toggle-desc">
                    BTUI windows stay open when DAoC loses focus.
                  </span>
                </span>
                <span
                  className={`settings-toggle ${keepBtuiVisibleOnBlur ? "settings-toggle-on" : ""}`}
                >
                  <span className="settings-toggle-knob" />
                </span>
              </button>
            </>
          )}

          {isGameSettings && (
            <>
              <div className="settings-section-label">Nameplates</div>
              <div className="settings-slider-field">
                <div className="settings-slider-header">
                  <span>Monster distance</span>
                  <span>{nameplateDistancePatch.monsterRange}</span>
                </div>
                <input
                  type="range"
                  min={MIN_MONSTER_NAMEPLATE_RANGE}
                  max={MAX_MONSTER_NAMEPLATE_RANGE}
                  step={100}
                  value={nameplateDistancePatch.monsterRange}
                  onChange={(event) => {
                    const monsterRange = clampMonsterNameplateRange(
                      Number(event.target.value),
                    );
                    setNameplateDistancePatch(
                      buildNameplateDistancePatch(monsterRange),
                    );
                  }}
                  onPointerUp={(event) => {
                    const monsterRange = clampMonsterNameplateRange(
                      Number(event.currentTarget.value),
                    );
                    void applyNameplateDistancePatch(
                      buildNameplateDistancePatch(monsterRange),
                    );
                  }}
                  onKeyUp={(event) => {
                    const monsterRange = clampMonsterNameplateRange(
                      Number(event.currentTarget.value),
                    );
                    void applyNameplateDistancePatch(
                      buildNameplateDistancePatch(monsterRange),
                    );
                  }}
                  onBlur={(event) => {
                    const monsterRange = clampMonsterNameplateRange(
                      Number(event.currentTarget.value),
                    );
                    void applyNameplateDistancePatch(
                      buildNameplateDistancePatch(monsterRange),
                    );
                  }}
                />
                <div className="settings-slider-scale">
                  <span className="settings-slider-tick settings-slider-tick-default">
                    <span>{MIN_MONSTER_NAMEPLATE_RANGE}</span>
                    <span>DAoC default</span>
                  </span>
                  <span className="settings-slider-tick">
                    <span>{MAX_MONSTER_NAMEPLATE_RANGE}</span>
                    <span>Max</span>
                  </span>
                </div>
              </div>
              <div className="settings-section-label">Floating UI</div>
              <div className="settings-slider-field">
                <button
                  type="button"
                  className="settings-toggle-row"
                  onClick={() => setFloatingUiEnabled(!floatingUiEnabled)}
                >
                  <span className="settings-toggle-copy">
                    <span className="settings-toggle-title">Floating UI</span>
                    <span className="settings-toggle-desc">
                      {floatingUiEnabled ? "Enabled" : "Disabled"}
                    </span>
                  </span>
                  <span
                    className={`settings-toggle ${floatingUiEnabled ? "settings-toggle-on" : ""}`}
                  >
                    <span className="settings-toggle-knob" />
                  </span>
                </button>
                <button
                  type="button"
                  className="settings-path-field"
                  disabled={!floatingUiEnabled}
                  onClick={() => setFloatingUiCustomizeOpen(true)}
                  style={{
                    marginTop: "0.55rem",
                    opacity: floatingUiEnabled ? 1 : 0.55,
                  }}
                >
                  <span className="settings-path-value">Customize</span>
                  <span className="settings-path-icon" aria-hidden="true">
                    →
                  </span>
                </button>
              </div>
            </>
          )}

          {!isGameSettings && (
            <button
              className="settings-toggle-row"
              style={{ marginTop: "0.65rem" }}
              onClick={onOpenKeybindings}
            >
              <span className="settings-toggle-copy">
                <span className="settings-toggle-title">Keybindings</span>
                <span className="settings-toggle-desc">
                  Configure global BTUI hotkeys for in-game access.
                </span>
              </span>
              <span className="settings-path-icon" aria-hidden="true">
                →
              </span>
            </button>
          )}

          {/* Display name + Save Settings */}
          {!isGameSettings && accountHome && (
            <SettingsDisplayNameEditor
              initialValue={accountHome.displayName || ""}
              onSave={onUpdateDisplayName}
            />
          )}

          {/* Save button when no account (just close) */}
        </div>
      </div>
      {floatingUiCustomizeOpen && isGameSettings && (
        <div className="fixed inset-0 z-[70] flex items-center justify-center bg-[rgba(4,3,8,0.58)] p-4 backdrop-blur-sm">
          <div
            className="settings-card"
            style={{
              width: "min(920px, calc(100vw - 2rem))",
              height: "min(600px, calc(100vh - 2rem))",
              maxHeight: "calc(100vh - 2rem)",
            }}
          >
            <div className="settings-card-line" />
            <div
              className="settings-card-header"
              style={{ justifyContent: "center" }}
            >
              <div
                style={{
                  position: "absolute",
                  left: 0,
                  top: "50%",
                  transform: "translateY(-50%)",
                }}
              >
                <button
                  type="button"
                  className="settings-mini-action-btn"
                  style={{
                    width: "auto",
                    minWidth: "92px",
                    height: "28px",
                    margin: 0,
                    padding: "0 0.7rem",
                    fontSize: "0.68rem",
                    lineHeight: 1,
                    letterSpacing: "0.12em",
                  }}
                  onClick={resetFloatingUiAppearance}
                  aria-label="Reset all floating UI settings to default"
                >
                  Default
                </button>
              </div>
              <div
                className="settings-card-title"
                style={{
                  fontSize: "1rem",
                  letterSpacing: "0.24em",
                  lineHeight: 1.2,
                }}
              >
                Customize Floating UI
              </div>
              <button
                className="settings-close-btn"
                onClick={closeFloatingUiCustomize}
                aria-label="Close floating UI customization"
              >
                <span aria-hidden="true">×</span>
              </button>
            </div>
            <div className="settings-card-body" style={{ overflowY: "auto" }}>
              <div
                className="settings-path-note"
                style={{
                  marginBottom: "1rem",
                  textAlign: "center",
                  fontSize: "0.8rem",
                  lineHeight: 1.4,
                }}
              >
                Adjust each event type independently. Changes are saved
                automatically.
              </div>
              <button
                type="button"
                className="settings-mini-action-btn"
                style={{
                  width: "auto",
                  margin: "0 auto 1rem",
                  display: "block",
                }}
                onClick={() => void startFloatingUiPositionEditor()}
              >
                Change Position
              </button>
              <div
                style={{
                  display: "grid",
                  gridTemplateColumns: "1fr 1fr",
                  gap: "0.75rem",
                  marginBottom: "1rem",
                }}
              >
                <div>
                  <div
                    className="settings-section-label"
                    style={{
                      margin: "0 0 0.35rem",
                      fontSize: "0.66rem",
                      letterSpacing: "0.18em",
                    }}
                  >
                    Font (all events)
                  </div>
                  <FloatingUiSelect
                    value={floatingUiCommonFont || "Mixed"}
                    options={FLOATING_UI_FONT_FAMILIES}
                    onChange={setAllFloatingUiFonts}
                    ariaLabel="Font for all event types"
                    width="100%"
                  />
                </div>
                <div>
                  <div
                    className="settings-section-label"
                    style={{
                      margin: "0 0 0.35rem",
                      fontSize: "0.66rem",
                      letterSpacing: "0.18em",
                    }}
                  >
                    Message stagger (ms)
                  </div>
                  <input
                    className="settings-command-field"
                    type="number"
                    min={MIN_FLOATING_UI_STAGGER_MS}
                    max={MAX_FLOATING_UI_STAGGER_MS}
                    step={50}
                    value={floatingUiStaggerMs}
                    onChange={(e) =>
                      setFloatingUiStaggerMs(Number(e.target.value))
                    }
                    aria-label="Message stagger in milliseconds"
                    style={{
                      width: "100%",
                      minHeight: "28px",
                      padding: "0.25rem 0.45rem",
                      fontSize: "0.76rem",
                    }}
                  />
                </div>
              </div>
              <div style={{ overflowX: "auto", width: "100%" }}>
                <div
                  className="mb-2 grid items-center gap-2 pr-3"
                  style={{
                    gridTemplateColumns: FLOATING_UI_ROW_COLUMNS,
                    minWidth: FLOATING_UI_ROW_MIN_WIDTH,
                  }}
                >
                  {[
                    "Event type",
                    "Status",
                    "Color",
                    "Size",
                    "Font",
                    "Bold",
                    "Movement",
                    "Crit Color",
                    "Crit Size",
                  ].map((label) => (
                    <span
                      key={label}
                      className="settings-section-label"
                      style={{
                        margin: 0,
                        fontSize: "0.66rem",
                        letterSpacing: "0.18em",
                      }}
                    >
                      {label}
                    </span>
                  ))}
                </div>
                {FLOATING_UI_APPEARANCE_OPTIONS.map((option) => {
                  const appearance = floatingUiAppearance[option.key];
                  return (
                    <div
                      key={option.key}
                      style={{
                        display: "grid",
                        gridTemplateColumns: FLOATING_UI_ROW_COLUMNS,
                        alignItems: "center",
                        gap: "0.5rem",
                        minWidth: FLOATING_UI_ROW_MIN_WIDTH,
                        minHeight: "46px",
                        padding: "0.45rem 0.75rem 0.45rem 0",
                        borderTop: "1px solid rgba(255,255,255,0.08)",
                        background: "rgba(14,13,14,0.28)",
                      }}
                    >
                      <span
                        className="text-sm font-semibold text-neutral-200"
                        style={{ width: "100%", textAlign: "left" }}
                      >
                        {option.label}
                      </span>
                      <button
                        type="button"
                        className="settings-toggle-row"
                        onClick={() =>
                          setFloatingUiAppearance(option.key, {
                            enabled: !appearance.enabled,
                          })
                        }
                        aria-label={`${option.label} ${appearance.enabled ? "on" : "off"}`}
                        style={{
                          width: "auto",
                          padding: 0,
                          background: "transparent",
                          border: "none",
                          gap: "0.3rem",
                        }}
                      >
                        <span
                          className="settings-toggle-desc"
                          style={{ fontSize: "0.7rem" }}
                        >
                          {appearance.enabled ? "On" : "Off"}
                        </span>
                        <span
                          className={`settings-toggle ${appearance.enabled ? "settings-toggle-on" : ""}`}
                        >
                          <span className="settings-toggle-knob" />
                        </span>
                      </button>
                      <input
                        type="color"
                        value={appearance.fontColor}
                        onChange={(e) =>
                          setFloatingUiAppearance(option.key, {
                            fontColor: e.target.value,
                          })
                        }
                        aria-label={`${option.label} font color`}
                        style={{
                          width: "36px",
                          height: "28px",
                          padding: "0.1rem",
                          background: "rgba(14,13,14,0.75)",
                          border: "1px solid rgba(255,255,255,0.12)",
                          borderRadius: "4px",
                        }}
                      />
                      <input
                        className="settings-command-field"
                        style={{
                          width: "56px",
                          minHeight: "28px",
                          padding: "0.25rem",
                          fontSize: "0.76rem",
                        }}
                        type="number"
                        min={0}
                        max={48}
                        step={1}
                        value={appearance.fontSize}
                        onChange={(e) =>
                          setFloatingUiAppearance(option.key, {
                            fontSize: Number(e.target.value),
                          })
                        }
                        aria-label={`${option.label} font size`}
                      />
                      <FloatingUiSelect
                        value={appearance.fontFamily}
                        options={FLOATING_UI_FONT_FAMILIES}
                        onChange={(fontFamily) =>
                          setFloatingUiAppearance(option.key, { fontFamily })
                        }
                        ariaLabel={`${option.label} font family`}
                        width="120px"
                      />
                      <button
                        type="button"
                        className="settings-toggle-row"
                        onClick={() =>
                          setFloatingUiAppearance(option.key, {
                            bold: !appearance.bold,
                          })
                        }
                        aria-label={`${option.label} bold ${appearance.bold ? "on" : "off"}`}
                        style={{
                          width: "auto",
                          padding: 0,
                          background: "transparent",
                          border: "none",
                          justifySelf: "start",
                        }}
                      >
                        <span
                          className={`settings-toggle ${appearance.bold ? "settings-toggle-on" : ""}`}
                        >
                          <span className="settings-toggle-knob" />
                        </span>
                      </button>
                      <FloatingUiSelect
                        value={
                          appearance.direction === "up"
                            ? "Move up"
                            : "Move down"
                        }
                        options={["Move up", "Move down"]}
                        onChange={(movement) =>
                          setFloatingUiAppearance(option.key, {
                            direction: movement === "Move down" ? "down" : "up",
                          })
                        }
                        ariaLabel={`${option.label} movement`}
                        width="94px"
                      />
                      {supportsFloatingUiCrit(option.key) ? (
                        <>
                          <input
                            type="color"
                            value={appearance.critColor}
                            onChange={(e) =>
                              setFloatingUiAppearance(option.key, {
                                critColor: e.target.value,
                              })
                            }
                            aria-label={`${option.label} critical hit color`}
                            style={{
                              width: "36px",
                              height: "28px",
                              padding: "0.1rem",
                              background: "rgba(14,13,14,0.75)",
                              border: "1px solid rgba(255,255,255,0.12)",
                              borderRadius: "4px",
                              justifySelf: "start",
                            }}
                          />
                          <input
                            className="settings-command-field"
                            style={{
                              width: "56px",
                              minHeight: "28px",
                              padding: "0.25rem",
                              fontSize: "0.76rem",
                            }}
                            type="number"
                            min={0}
                            max={48}
                            step={1}
                            value={appearance.critFontSize}
                            onChange={(e) =>
                              setFloatingUiAppearance(option.key, {
                                critFontSize: Number(e.target.value),
                              })
                            }
                            aria-label={`${option.label} critical hit font size`}
                          />
                        </>
                      ) : (
                        <>
                          <span />
                          <span />
                        </>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
