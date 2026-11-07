import React from "react";
import {
  CLIENT_UPDATE_STAGES,
  ClientUpdateState,
  LiveClientPreflightState,
} from "./useCheckForClientUpdates";
import DAoCButton from "../btui/components/DAoCButton";
import WebHamburgerMenu from "../btui/components/WebHamburgerMenu";
import { Config } from "../models/config";
import { CONFIG } from "../config";
import { isTauri } from "../http/http";
import { invoke } from "../runtime";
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
import FriendProfileModal from "./components/FriendProfileModal.tsx";
import LauncherLfgListings from "./components/LauncherLfgListings";
import LauncherRecruitProgress from "./components/LauncherRecruitProgress";
import RecruitModal from "./components/RecruitModal";
import { FriendClassSprite } from "./classSprites";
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
import { open } from "../runtime/dialog";
import {
  SHARED_SETTINGS_CATEGORIES,
  type SettingsCategory,
} from "../settings/categories";
import { SharedSettingsPanel } from "../settings/panels";
import { useSettingsRefresh } from "../settings/refresh";
import { SettingsSkinProvider } from "../settings/skin";
import { LAUNCHER_SETTINGS_SKIN } from "./settingsSkin";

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
  updateProgress: {
    patching: boolean;
    percent: number;
    phase: "downloading" | "restarting";
    countdown: number | null;
  };
  onSkip: () => void;
}

export function UpdateProgressView({
  updateProgress,
  onSkip,
}: UpdateProgressViewProps) {
  const restarting = updateProgress.phase === "restarting";
  const percent = Math.min(
    Math.max(Math.floor(updateProgress.percent), 0),
    100,
  );

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/45 px-6 backdrop-blur-[2px]">
      <section
        className="glass-panel flex w-full max-w-[520px] flex-col items-center rounded-[28px] p-8 text-white"
        role="status"
        aria-live="polite"
      >
        <div className="flex w-full items-center gap-4">
          <img
            src="/icon.png"
            alt="Blackthorn Launcher"
            className="h-10 w-10 shrink-0 rounded-xl object-contain"
          />
          <div className="min-w-0 text-left">
            <div className="launcher-kicker">Blackthorn Launcher</div>
            <h2 className="mt-1 text-lg leading-none text-white">
              Updating launcher
            </h2>
          </div>
        </div>

        <div className="li-patch-bar-wrap mt-5">
          <div className="li-patch-bar-track">
            <div
              className="li-patch-bar-fill"
              style={{ width: `${percent}%` }}
            />
            <div className="li-patch-bar-label">
              {restarting
                ? `Restarting in ${updateProgress.countdown ?? 0}`
                : `Downloading ${percent}%`}
            </div>
          </div>
        </div>

        {restarting ? null : (
          <button
            type="button"
            onClick={onSkip}
            className="mt-5 text-xs text-gray-200 transition hover:text-white"
          >
            Continue without updating
          </button>
        )}
      </section>
    </div>
  );
}

interface ProgressActionProps {
  label: string;
  percent: number;
}

function ProgressAction({ label, percent }: ProgressActionProps) {
  const clampedPercent = Math.min(Math.max(Math.floor(percent), 0), 100);

  return (
    <div
      className="li-action-btn li-action-btn--progress"
      role="status"
      aria-live="polite"
      aria-label={`${label} ${clampedPercent}%`}
    >
      <span
        className="li-patch-bar-fill"
        style={{ width: `${clampedPercent}%` }}
        aria-hidden="true"
      />
      <span className="li-patch-bar-label">
        {label} {clampedPercent}%
      </span>
    </div>
  );
}

function getEntryProgressLabel(
  progress: Pick<ClientUpdateState, "stage" | "operation">,
): string {
  const stage = progress.stage;

  if (
    stage === CLIENT_UPDATE_STAGES.preparing ||
    stage === CLIENT_UPDATE_STAGES.verifying
  ) {
    return CLIENT_UPDATE_STAGES.verifying;
  }
  if (stage === CLIENT_UPDATE_STAGES.scanning) {
    return CLIENT_UPDATE_STAGES.scanning;
  }
  if (
    progress.operation === "repairing" ||
    (progress.operation === "entering-realm" &&
      stage === CLIENT_UPDATE_STAGES.installing)
  ) {
    return CLIENT_UPDATE_STAGES.repairing;
  }
  if (stage === CLIENT_UPDATE_STAGES.installing) {
    return CLIENT_UPDATE_STAGES.installing;
  }
  return CLIENT_UPDATE_STAGES.patching;
}

const ENTRY_PREVIEW_OPTIONS = [
  { value: "live", label: "Live" },
  { value: "ready", label: "Enter" },
  { value: "verifying", label: "Verify" },
  { value: "scanning", label: "Scan" },
  { value: "patching", label: "Patch" },
  { value: "repairing", label: "Repair" },
  { value: "installing", label: "Install" },
  { value: "retry", label: "Retry" },
  { value: "queued", label: "Queue" },
  { value: "joining", label: "Join" },
  { value: "playing", label: "Playing" },
  { value: "set-directory", label: "Set Path" },
] as const;

type EntryPreviewMode = (typeof ENTRY_PREVIEW_OPTIONS)[number]["value"];

interface RealmEntryControlsProps {
  hasGamePath: boolean;
  configLoaded: boolean;
  gameRunning: boolean;
  activeUpdateProgress: ClientUpdateState | null;
  verificationInProgress: boolean;
  verificationPercent: number;
  clientPreflightError: string;
  clientRepairNeeded: boolean;
  liveClientPreflight: LiveClientPreflightState;
  serverConnectionError: string;
  queueState: LauncherQueueState;
  queueStatusMessage: string;
  showQueueReadyButton: boolean;
  staffOnlyEntryDisabled: boolean;
  launcherFeedback: string;
  showWindowsLaunchHelp: boolean;
  entryPreview: EntryPreviewMode;
  onPlayNow: () => void | Promise<void>;
  onLeaveQueue: () => void;
  onOpenSetGamePath: () => void;
  onRetryClientCheck: () => void;
  onInstallGame: () => void;
  onPatchClient: () => void;
  onOpenSettings: () => void;
}

function RealmEntryControls({
  hasGamePath,
  configLoaded,
  gameRunning,
  activeUpdateProgress,
  verificationInProgress,
  verificationPercent,
  clientPreflightError,
  clientRepairNeeded,
  liveClientPreflight,
  serverConnectionError,
  queueState,
  queueStatusMessage,
  showQueueReadyButton,
  staffOnlyEntryDisabled,
  launcherFeedback,
  showWindowsLaunchHelp,
  entryPreview,
  onPlayNow,
  onLeaveQueue,
  onOpenSetGamePath,
  onRetryClientCheck,
  onInstallGame,
  onPatchClient,
  onOpenSettings,
}: RealmEntryControlsProps) {
  if (entryPreview !== "live") {
    return (
      <div className="li-realm-entry">
        <div className="li-realm-entry-control" aria-live="polite">
          {entryPreview === "verifying" && (
            <ProgressAction
              label={CLIENT_UPDATE_STAGES.verifying}
              percent={100}
            />
          )}
          {entryPreview === "scanning" && (
            <ProgressAction
              label={CLIENT_UPDATE_STAGES.scanning}
              percent={100}
            />
          )}
          {entryPreview === "patching" && (
            <ProgressAction
              label={CLIENT_UPDATE_STAGES.patching}
              percent={100}
            />
          )}
          {entryPreview === "repairing" && (
            <ProgressAction
              label={CLIENT_UPDATE_STAGES.repairing}
              percent={100}
            />
          )}
          {entryPreview === "installing" && (
            <ProgressAction
              label={CLIENT_UPDATE_STAGES.installing}
              percent={100}
            />
          )}
          {entryPreview === "set-directory" && (
            <button type="button" className="li-action-btn li-rail-action">
              Set Game Directory
            </button>
          )}
          {entryPreview === "retry" && (
            <button type="button" className="li-action-btn li-rail-action">
              Retry
            </button>
          )}
          {entryPreview === "queued" && (
            <div className="flex w-full flex-col items-center gap-3">
              <button type="button" className="li-action-btn li-rail-action">
                Leave Queue
              </button>
            </div>
          )}
          {entryPreview === "ready" && (
            <button
              type="button"
              className="li-action-btn li-action-btn--queue-ready li-rail-action"
            >
              Enter
            </button>
          )}
          {entryPreview === "joining" && (
            <button
              type="button"
              disabled
              className="li-action-btn li-action-btn--checking li-rail-action"
            >
              <span>Joining realm...</span>
            </button>
          )}
          {entryPreview === "playing" && (
            <div className="li-action-btn li-action-btn--checking li-rail-action text-center [text-indent:0] pointer-events-none cursor-default opacity-[0.82]">
              <span>Playing...</span>
            </div>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="li-realm-entry">
      <div className="li-realm-entry-control" aria-live="polite">
        {!configLoaded ? (
          <ProgressAction
            key="rail-startup-verification-progress"
            label={CLIENT_UPDATE_STAGES.verifying}
            percent={verificationPercent}
          />
        ) : !hasGamePath ? (
          <button
            className="li-action-btn li-rail-action"
            onClick={onOpenSetGamePath}
          >
            Set Game Directory
          </button>
        ) : gameRunning ? (
          <div className="li-action-btn li-action-btn--checking li-rail-action text-center [text-indent:0] pointer-events-none cursor-default opacity-[0.82]">
            <span>Playing...</span>
          </div>
        ) : activeUpdateProgress ? (
          <ProgressAction
            key="rail-patching-progress"
            label={getEntryProgressLabel(activeUpdateProgress)}
            percent={
              isNaN(activeUpdateProgress.percent)
                ? 0
                : activeUpdateProgress.percent
            }
          />
        ) : verificationInProgress ? (
          <ProgressAction
            key="rail-verification-progress"
            label={CLIENT_UPDATE_STAGES.verifying}
            percent={verificationPercent}
          />
        ) : clientPreflightError ? (
          <div className="flex w-full flex-col items-center gap-3">
            <textarea
              className="li-verification-error w-full"
              aria-label="Client verification error details"
              value={clientPreflightError}
              readOnly
              spellCheck={false}
            />
            <button
              className="li-action-btn li-rail-action"
              onClick={onRetryClientCheck}
            >
              Retry
            </button>
          </div>
        ) : clientRepairNeeded ? (
          <button
            className="li-action-btn li-rail-action"
            onClick={
              liveClientPreflight.presentFiles > 0
                ? onPatchClient
                : onInstallGame
            }
          >
            {liveClientPreflight.presentFiles > 0
              ? "Repair Game Files"
              : "Install Game"}
          </button>
        ) : serverConnectionError ? (
          <div className="li-inline-feedback li-rail-feedback" role="alert">
            {serverConnectionError}
          </div>
        ) : queueState.flowState === "queued" ? (
          <div className="flex w-full flex-col items-center gap-3">
            <button
              className="li-action-btn li-rail-action"
              onClick={onLeaveQueue}
            >
              Leave Queue
            </button>
          </div>
        ) : showQueueReadyButton ? (
          <button
            type="button"
            disabled={staffOnlyEntryDisabled}
            className={`li-action-btn li-rail-action ${
              staffOnlyEntryDisabled
                ? "cursor-not-allowed opacity-45"
                : "li-action-btn--queue-ready"
            }`}
            title={
              staffOnlyEntryDisabled
                ? "The realm is currently restricted to staff."
                : undefined
            }
            onClick={onPlayNow}
          >
            Enter
          </button>
        ) : queueState.flowState === "requesting_queue" ||
          queueState.flowState === "launching" ? (
          <button
            type="button"
            disabled
            className="li-action-btn li-action-btn--checking li-rail-action"
          >
            <span>{queueStatusMessage}</span>
          </button>
        ) : (
          <button
            type="button"
            className={`li-action-btn li-rail-action ${
              staffOnlyEntryDisabled ? "cursor-not-allowed opacity-45" : ""
            }`}
            disabled={staffOnlyEntryDisabled}
            title={
              staffOnlyEntryDisabled
                ? "The realm is currently restricted to staff."
                : undefined
            }
            onClick={onPlayNow}
          >
            Enter
          </button>
        )}
      </div>

      {launcherFeedback && (
        <div
          className="li-inline-feedback li-rail-feedback"
          role="alert"
          style={{ color: queueState.error ? "#fca5a5" : undefined }}
        >
          {launcherFeedback}
        </div>
      )}

      {showWindowsLaunchHelp && (
        <div className="li-inline-feedback li-rail-feedback" role="status">
          <strong>Still preparing the game?</strong>
          <div>
            Older Windows laptops may take several minutes to prepare the
            in-game UI. Check Settings for the troubleshooting options.
          </div>
          <button
            type="button"
            className="li-action-btn li-rail-action mt-3"
            onClick={onOpenSettings}
          >
            Open Settings
          </button>
        </div>
      )}
    </div>
  );
}

// --- Login Form ---

interface LoginFormProps {
  details: { username: string; password: string };
  autoLoginStatus: "checking" | "failed" | "succeeded";
  loginProgress?: string;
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
  clientVerificationError?: string;
  onRetryClientVerification?: () => void;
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
  loginProgress = "Checking credentials…",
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
  clientVerificationError,
  onRetryClientVerification,
  onClearError,
  onRequestPasswordReset,
  onConfirmPasswordReset,
}: LoginFormProps) {
  const accountNotFound =
    error === "This account does not exist. Please register first." ||
    error === "Wrong username or password.";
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
  const verificationFailure = clientVerificationError ? (
    <div
      role="alert"
      className="flex w-full max-w-[440px] flex-col items-center gap-3"
    >
      <textarea
        className="li-verification-error"
        aria-label="Game file verification error details"
        value={`Game file verification failed.\n${clientVerificationError}`}
        readOnly
        spellCheck={false}
      />
      {onRetryClientVerification && (
        <button className="login-btn" onClick={onRetryClientVerification}>
          Retry File Check
        </button>
      )}
    </div>
  ) : null;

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
        {autoLoginStatus === "checking" && !error ? (
          <div className="login-card">
            <div className="login-card-line" />
            <img
              src="/blackthorn_banner_final.webp"
              className="login-logo"
              alt="Blackthorn"
              draggable={false}
            />
            {verificationFailure}
            {!clientVerificationError && (
              <p className="login-checking-credentials mt-5 text-[13px]">
                {loginProgress}
              </p>
            )}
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
                {verificationFailure}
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
                {error && (
                  <div className="login-error" role="alert">
                    {accountNotFound ? (
                      <>
                        This account does not exist. Please register first.{" "}
                        <a
                          className="underline hover:text-white"
                          href="https://blackthorn-daoc.com/account?createAccount=true"
                          target="_blank"
                          rel="noreferrer"
                          onClick={(event) => {
                            event.preventDefault();
                            void openShell(
                              "https://blackthorn-daoc.com/account?createAccount=true",
                            );
                          }}
                        >
                          Register an account
                        </a>
                      </>
                    ) : (
                      error
                    )}
                  </div>
                )}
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
                    className="login-forgot-password mt-3 text-xs uppercase tracking-[0.22em] transition"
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
    <div className="launcher-login-shell relative flex h-full w-full flex-col overflow-hidden text-white">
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
  clientUpdateState?: ClientUpdateState;
  configLoaded?: boolean;
  gameRunning: boolean;
  liveClientPreflight: LiveClientPreflightState;
  cefRuntimeProgress?: {
    phase: "checking" | "downloading" | "extracting" | "ready";
    percent: number;
  } | null;
  queueState: LauncherQueueState;
  canEnterRealmDuringStaffOnly: boolean;
  launcherError?: string;
  onPlayNow: () => void | Promise<void>;
  onLeaveQueue: () => void;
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
  onOpenSetGamePath: () => void;
  onRetryClientCheck: () => void;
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
  clientUpdateState,
  configLoaded = true,
  gameRunning,
  liveClientPreflight,
  cefRuntimeProgress,
  queueState,
  canEnterRealmDuringStaffOnly,
  launcherError,
  onPlayNow,
  onLeaveQueue,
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
  onRetryClientCheck,
  onOpenSettings,
  onInstallGame,
  onPatchClient,
  onLogout,
  onMinimize,
  onClose,
}: LoggedInViewProps) {
  const isEmailRecoveryUiEnabled = CONFIG.ENABLE_EMAIL_RECOVERY_UI;
  const [requestStatus, setRequestStatus] = React.useState<string>("");
  const [isAccountMenuOpen, setIsAccountMenuOpen] = React.useState(false);
  const [isRecruitOpen, setIsRecruitOpen] = React.useState(false);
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
  const [entryPreview, setEntryPreview] =
    React.useState<EntryPreviewMode>("live");
  const [showWindowsLaunchHelp, setShowWindowsLaunchHelp] =
    React.useState(false);
  const [selectedFriend, setSelectedFriend] =
    React.useState<LauncherFriendSummary | null>(null);
  const friendOverlayOpen = isAddFriendModalOpen || selectedFriend !== null;
  const activeUpdateState = clientUpdateState;
  const activeUpdateProgress =
    activeUpdateState?.status === "checking" ||
    activeUpdateState?.status === "patching"
      ? activeUpdateState
      : null;
  const activeUpdateInProgress = activeUpdateProgress != null;
  const cefRuntimeCheckInProgress =
    cefRuntimeProgress != null && cefRuntimeProgress.phase !== "ready";
  const verificationInProgress =
    !configLoaded ||
    (!activeUpdateInProgress &&
      (liveClientPreflight.status === "idle" ||
        liveClientPreflight.status === "checking" ||
        cefRuntimeCheckInProgress));
  const verificationPreparing =
    !activeUpdateInProgress &&
    (!configLoaded ||
      liveClientPreflight.status === "idle" ||
      (liveClientPreflight.status === "checking" &&
        liveClientPreflight.phase === "preparing") ||
      cefRuntimeCheckInProgress);
  const verificationPercent = verificationPreparing
    ? 0
    : liveClientPreflight.totalFiles > 0
      ? Math.min(
          100,
          Math.floor(
            (liveClientPreflight.checkedFiles /
              liveClientPreflight.totalFiles) *
              100,
          ),
        )
      : 0;
  // Blackthorn files are repaired by the authoritative Enter the Realm
  // update. This button is reserved for invalid/missing live-client files.
  const clientRepairNeeded = liveClientPreflight.needsLiveRepair;
  const clientPreflightError =
    liveClientPreflight.status === "error"
      ? liveClientPreflight.error ||
        "Unable to verify the game files. Check your connection and try again."
      : "";
  const serverConnectionError =
    serverStats.loaded && serverStats.status === "Offline"
      ? "Unable to reach the Blackthorn servers. Check your internet connection, VPN, firewall, proxy, or antivirus settings, then try again."
      : "";
  const clientUpdateInProgress =
    (activeUpdateState != null && activeUpdateState.status !== "idle") ||
    verificationInProgress;

  React.useEffect(() => {
    if (!isTauri || isLinuxLauncher() || queueState.flowState !== "launching") {
      setShowWindowsLaunchHelp(false);
      return;
    }

    const timeout = window.setTimeout(() => {
      setShowWindowsLaunchHelp(true);
    }, 30_000);

    return () => window.clearTimeout(timeout);
  }, [queueState.flowState]);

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
  const staffOnlyEntryDisabled = isStaffOnly && !canEnterRealmDuringStaffOnly;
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
  const launcherFeedback =
    queueState.error ||
    (clientPreflightError || serverConnectionError ? "" : launcherError) ||
    "";

  return (
    <div
      className={`li-layout${friendOverlayOpen ? " li-layout-friend-overlay-open" : ""}`}
    >
      {isRecruitOpen && (
        <RecruitModal onClose={() => setIsRecruitOpen(false)} />
      )}
      {/* ── Top bar ── */}
      <div className="li-topbar">
        <div className="li-topbar-left">
          <button
            className="li-account-menu-trigger"
            onClick={() => setIsAccountMenuOpen((v) => !v)}
            aria-label="Account menu"
          >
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
          <button
            className="li-topbar-settings"
            onClick={onOpenSettings}
            aria-label="Settings"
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
        </div>
        <div data-tauri-drag-region className="li-topbar-drag" />
        <div className="li-topbar-right">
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
        <aside className="li-launcher-rail" aria-label="Launcher navigation">
          <div className="li-launcher-brand">
            <img
              src="/blackthorn_banner_final.webp"
              className="li-logo"
              alt="Blackthorn"
              draggable={false}
            />
          </div>

          <nav className="li-launcher-nav" aria-label="Blackthorn links">
            <button
              type="button"
              className="li-launcher-nav-link"
              onClick={() =>
                void openShell("https://blackthorn-daoc.com/forum")
              }
            >
              <span className="li-launcher-nav-icon" aria-hidden="true">
                ◆
              </span>
              Forum
            </button>
            <button
              type="button"
              className="li-launcher-nav-link"
              onClick={() =>
                void openShell("https://herald.blackthorn-daoc.com/keeps")
              }
            >
              <span className="li-launcher-nav-icon" aria-hidden="true">
                ◇
              </span>
              WarMap
            </button>
            <button
              type="button"
              className="li-launcher-nav-link"
              onClick={() =>
                void openShell("https://blackthorn-daoc.com/forum?forum=102")
              }
            >
              <span className="li-launcher-nav-icon" aria-hidden="true">
                +
              </span>
              Help
            </button>
          </nav>

          {import.meta.env.DEV && (
            <div className="li-entry-preview-tools">
              <div className="li-entry-preview-heading">
                <span>Enter preview</span>
                {entryPreview !== "live" && (
                  <button type="button" onClick={() => setEntryPreview("live")}>
                    Reset
                  </button>
                )}
              </div>
              <div className="li-entry-preview-grid">
                {ENTRY_PREVIEW_OPTIONS.map((option) => (
                  <button
                    type="button"
                    key={option.value}
                    className={
                      entryPreview === option.value
                        ? "li-entry-preview-option is-active"
                        : "li-entry-preview-option"
                    }
                    aria-pressed={entryPreview === option.value}
                    onClick={() => setEntryPreview(option.value)}
                  >
                    {option.label}
                  </button>
                ))}
              </div>
            </div>
          )}

          <div className="li-launcher-rail-spacer" />

          <div className="li-queue-status-slot" aria-live="polite">
            {(queueState.flowState === "queued" ||
              entryPreview === "queued") && (
              <div className="li-queue-status li-queue-status-above-controls">
                {entryPreview === "queued"
                  ? "Waiting in Queue #3"
                  : queueStatusMessage}
              </div>
            )}
          </div>

          <div className="li-realm-controls-group">
            <div className="li-rail-status-row">
              <div className="li-rail-status li-rail-status-before-entry">
                <span
                  className={`li-status-dot ${isOffline ? "li-status-dot-offline" : isStaffOnly ? "li-status-dot-staff" : "li-status-dot-online"}`}
                />
                <span>
                  {isOffline
                    ? "Offline"
                    : isStaffOnly
                      ? "Staff only"
                      : "Online"}
                </span>
              </div>
              <button
                className={`li-rail-patch-btn${hasGamePath && !clientUpdateInProgress ? "" : " opacity-45"}`}
                onClick={
                  hasGamePath && !clientUpdateInProgress
                    ? onPatchClient
                    : undefined
                }
                aria-label="Patch Client"
                title="Patch Client"
                disabled={!hasGamePath || clientUpdateInProgress}
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M14.25 6.75a4.5 4.5 0 0 0-6 6L3 18l3 3 5.25-5.25a4.5 4.5 0 0 0 6-6l-2.25 2.25-3-3 2.25-2.25Z"
                  />
                </svg>
              </button>
            </div>

            {!hasWebShellContent &&
              !previewHome.requiresDisplayName &&
              !(
                isEmailRecoveryUiEnabled &&
                previewHome.requiresEmailVerification
              ) &&
              isTauri && (
                <RealmEntryControls
                  hasGamePath={hasGamePath}
                  configLoaded={configLoaded}
                  gameRunning={gameRunning}
                  activeUpdateProgress={activeUpdateProgress}
                  verificationInProgress={verificationInProgress}
                  verificationPercent={verificationPercent}
                  clientPreflightError={clientPreflightError}
                  clientRepairNeeded={clientRepairNeeded}
                  liveClientPreflight={liveClientPreflight}
                  serverConnectionError={serverConnectionError}
                  queueState={queueState}
                  queueStatusMessage={queueStatusMessage}
                  showQueueReadyButton={showQueueReadyButton}
                  staffOnlyEntryDisabled={staffOnlyEntryDisabled}
                  launcherFeedback={launcherFeedback}
                  showWindowsLaunchHelp={showWindowsLaunchHelp}
                  entryPreview={entryPreview}
                  onPlayNow={onPlayNow}
                  onLeaveQueue={onLeaveQueue}
                  onOpenSetGamePath={onOpenSetGamePath}
                  onRetryClientCheck={onRetryClientCheck}
                  onInstallGame={onInstallGame}
                  onPatchClient={onPatchClient}
                  onOpenSettings={onOpenSettings}
                />
              )}
          </div>

          <div className="li-launcher-rail-footer">
            <span className="li-rail-version">Launcher v{version}</span>
          </div>
        </aside>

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
                <>
                  <div className="li-onboarding-overlay">
                    <EmailVerificationEditor
                      maskedEmail={previewHome.maskedEmail}
                      onStartVerification={onStartEmailVerification}
                      onConfirmVerification={onConfirmEmailVerification}
                    />
                  </div>
                  {/*
                        from Defender, or switch Settings → Display → BTUI
                        location to Companion display and launch again.
                      </div>
                      <button
                        type="button"
                        className="li-action-btn mt-3"
                        onClick={onOpenSettings}
                      >
                        Open Settings
                      </button>
                      <div className="mt-2 text-xs opacity-80">
                        Advanced test: start the launcher with
                        {" BTUI_CEF_DISABLE_GPU=1 "}
                        to use software rendering.
                      </div>
                    </div>
                  )}
                </>
                  */}
                </>
              ) : (
                <>
                  <div className="li-home-stage li-home-stage-lfg">
                    <section className="li-lfg-home-panel">
                      <LauncherLfgListings />
                    </section>
                    <LauncherRecruitProgress />
                  </div>
                </>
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
                    <FriendClassSprite className={friend.className} />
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
                <div
                  className="li-section-label"
                  title="Players you grouped with in the last 24 hours. Grouping together again renews the recommendation."
                >
                  Recently grouped with
                </div>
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

interface SettingsPanelProps {
  config: Config;
  pathError: string;
  accountHome: LauncherAccountHome | null;
  /** Which tab the window opens on: the launcher's own, or the game settings. */
  mode?: "launcher" | "game";
  /** Re-reads config.json, which the in-game settings window also writes. */
  onReloadConfig?: () => void | Promise<void>;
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

/**
 * The launcher's own tab, above the categories it shares with the in-game
 * settings window. Everything a player can change from both places lives in the
 * shared categories, so it only has to be written once.
 */
const LAUNCHER_SETTINGS_CATEGORY: SettingsCategory = {
  id: "launcher",
  label: "Launcher Settings",
  description: "Game folder, account details and launcher-only options.",
};

const LAUNCHER_SETTINGS_CATEGORIES: SettingsCategory[] = [
  LAUNCHER_SETTINGS_CATEGORY,
  ...SHARED_SETTINGS_CATEGORIES,
];

interface BtuiProcessDiagnostic {
  pid: number;
  parentPid: number;
  role: string;
  detail: string;
  memoryBytes: number;
  pages: Array<{ key: string; route: string }>;
}

function formatProcessMemory(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return "Memory unavailable";
  return `${Math.max(1, Math.round(bytes / (1024 * 1024)))} MB`;
}

function formatBtuiPageName(key: string): string {
  return key
    .split(/[-_]/)
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join(" ");
}

export function SettingsPanel({
  config,
  pathError,
  accountHome,
  mode = "launcher",
  onReloadConfig,
  onOpenSetGamePath,
  onContinue,
  onConfigChange,
  onSaveConfig,
  onUpdateDisplayName,
  onUpdatePrivacyMode,
  onSetCharacterPage,
}: SettingsPanelProps) {
  const [charPageStatus, setCharPageStatus] = React.useState<string>("");
  const [charPageIsError, setCharPageIsError] = React.useState(false);
  const [privacyStatus, setPrivacyStatus] = React.useState<string>("");
  const [privacyIsError, setPrivacyIsError] = React.useState(false);
  const [privacySaving, setPrivacySaving] = React.useState(false);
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
  const disableMapPatching = config.uiOptions?.disableMapPatching ?? false;
  const [localCustomCommand, setLocalCustomCommand] = React.useState(
    config.uiOptions?.linuxGameCustomCommand ?? "",
  );
  const [localWineExecutable, setLocalWineExecutable] = React.useState(
    config.uiOptions?.linuxWineExecutable ?? "",
  );
  const [localWinePrefix, setLocalWinePrefix] = React.useState(
    config.uiOptions?.linuxWinePrefix ?? "",
  );
  React.useEffect(() => {
    setLocalCustomCommand(config.uiOptions?.linuxGameCustomCommand ?? "");
  }, [config.uiOptions?.linuxGameCustomCommand]);
  React.useEffect(() => {
    setLocalWineExecutable(config.uiOptions?.linuxWineExecutable ?? "");
  }, [config.uiOptions?.linuxWineExecutable]);
  React.useEffect(() => {
    setLocalWinePrefix(config.uiOptions?.linuxWinePrefix ?? "");
  }, [config.uiOptions?.linuxWinePrefix]);
  const [launcherConfigPath, setLauncherConfigPath] = React.useState("");
  const [linuxRuntimeStatus, setLinuxRuntimeStatus] =
    React.useState<LinuxRuntimeStatus | null>(null);
  const [winePreflight, setWinePreflight] =
    React.useState<LinuxWinePreflightResult | null>(null);
  const [winePreflightRunning, setWinePreflightRunning] = React.useState(false);
  const [btuiProcesses, setBtuiProcesses] = React.useState<
    BtuiProcessDiagnostic[] | null
  >(null);
  const [btuiProcessError, setBtuiProcessError] = React.useState("");
  const [btuiProcessesLoading, setBtuiProcessesLoading] = React.useState(false);
  // Opened from the launcher's own menu or from the in-game settings shortcut;
  // the second lands on the shared Gameplay tab rather than a window of its own.
  const [selected, setSelected] = React.useState<string>(
    mode === "game" ? "gameplay" : LAUNCHER_SETTINGS_CATEGORY.id,
  );
  const activeCategory =
    LAUNCHER_SETTINGS_CATEGORIES.find((category) => category.id === selected) ??
    LAUNCHER_SETTINGS_CATEGORY;

  // The shared panels only describe the change; showing it and writing it to
  // config.json is the host window's job, which here means both at once.
  const commitConfig = (next: Config) => {
    onConfigChange(next);
    void onSaveConfig(next);
  };

  // This window is part of the launcher, which read config.json once at
  // startup; the in-game settings window has been writing the same file since.
  useSettingsRefresh(() => {
    void onReloadConfig?.();
  });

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

  const refreshBtuiProcesses = React.useCallback(async () => {
    setBtuiProcessesLoading(true);
    setBtuiProcessError("");
    try {
      setBtuiProcesses(
        await invoke<BtuiProcessDiagnostic[]>("get_btui_processes"),
      );
    } catch (error) {
      setBtuiProcessError(
        error instanceof Error
          ? error.message
          : "Could not inspect BTUI processes.",
      );
    } finally {
      setBtuiProcessesLoading(false);
    }
  }, []);

  React.useEffect(() => {
    if (selected === LAUNCHER_SETTINGS_CATEGORY.id && btuiProcesses === null) {
      void refreshBtuiProcesses();
    }
  }, [btuiProcesses, refreshBtuiProcesses, selected]);

  const setDisableMapPatching = (disabled: boolean) => {
    commitConfig({
      ...config,
      uiOptions: {
        ...config.uiOptions,
        disableMapPatching: disabled,
      },
    });
  };
  const setLinuxGameCustomCommand = (command: string) => {
    commitConfig({
      ...config,
      uiOptions: { ...config.uiOptions, linuxGameCustomCommand: command },
    });
  };
  const setLinuxWineExecutable = (executable: string) => {
    commitConfig({
      ...config,
      uiOptions: { ...config.uiOptions, linuxWineExecutable: executable },
    });
    setWinePreflight(null);
  };
  const setLinuxWinePrefix = (prefix: string) => {
    commitConfig({
      ...config,
      uiOptions: { ...config.uiOptions, linuxWinePrefix: prefix },
    });
    setWinePreflight(null);
  };
  const browseLinuxWinePrefix = async () => {
    const selectedPath = await open({
      directory: true,
      multiple: false,
      ...(localWinePrefix.trim()
        ? { defaultPath: localWinePrefix.trim() }
        : {}),
    });
    if (selectedPath) {
      setLocalWinePrefix(selectedPath);
      setLinuxWinePrefix(selectedPath);
    }
  };
  const runWinePreflight = async () => {
    setWinePreflightRunning(true);
    setWinePreflight(null);
    try {
      setWinePreflight(
        await checkLinuxWineSetup({
          wineExecutable: localWineExecutable,
          winePrefix: localWinePrefix,
          gamePath: config.gamePath,
        }),
      );
    } catch (error) {
      setWinePreflight({
        ready: false,
        executable: localWineExecutable.trim() || "wine",
        prefix: localWinePrefix.trim() || null,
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
  return (
    <div className="settings-overlay">
      <div className="settings-backdrop" onClick={onContinue} />
      <div className="settings-card settings-card--wide">
        <div className="settings-card-line" />

        {/* Header */}
        <div className="settings-card-header">
          <div className="settings-card-title">Settings</div>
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

        <div className="settings-shell">
          {/* Sidebar */}
          <div
            className="settings-sidebar"
            role="tablist"
            aria-label="Settings categories"
          >
            <div className="settings-sidebar-items">
              {LAUNCHER_SETTINGS_CATEGORIES.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  role="tab"
                  aria-selected={selected === item.id}
                  className={`settings-sidebar-btn${
                    selected === item.id ? " settings-sidebar-btn-active" : ""
                  }`}
                  onClick={() => setSelected(item.id)}
                >
                  {item.label}
                </button>
              ))}
            </div>
          </div>

          {/* Content */}
          <div className="settings-content">
            <div className="settings-content-header">
              <span className="settings-content-title">
                {activeCategory.label}
              </span>
              <span className="settings-content-desc">
                {activeCategory.description}
              </span>
            </div>

            <div className="settings-card-body">
              {selected === LAUNCHER_SETTINGS_CATEGORY.id ? (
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
                  {pathError && (
                    <div className="settings-error">{pathError}</div>
                  )}
                  {linuxRuntimeStatus?.isLinux && launcherConfigPath && (
                    <div className="settings-path-note">
                      <span>Config saved to</span>
                      <span>{launcherConfigPath}</span>
                    </div>
                  )}

                  <div className="settings-section-label">File Patching</div>
                  <button
                    className="settings-toggle-row"
                    aria-pressed={
                      config.uiOptions?.mapSettings?.useClientMapImages ?? false
                    }
                    onClick={() =>
                      commitConfig({
                        ...config,
                        uiOptions: {
                          ...config.uiOptions,
                          mapSettings: {
                            ...config.uiOptions?.mapSettings,
                            useClientMapImages:
                              !config.uiOptions?.mapSettings
                                ?.useClientMapImages,
                          },
                        },
                      })
                    }
                  >
                    <span className="settings-toggle-copy">
                      <span className="settings-toggle-title">
                        Use client map images in BTMap
                      </span>
                      <span className="settings-toggle-desc">
                        Use map images from your selected game folder’s ui/maps.
                        Missing or unsupported maps use Blackthorn images.
                        Enable Disable patching maps below to preserve custom
                        client maps.
                      </span>
                    </span>
                    <span
                      className={`settings-toggle ${config.uiOptions?.mapSettings?.useClientMapImages ? "settings-toggle-on" : ""}`}
                    >
                      <span className="settings-toggle-knob" />
                    </span>
                  </button>
                  <button
                    className="settings-toggle-row"
                    onClick={() => setDisableMapPatching(!disableMapPatching)}
                  >
                    <span className="settings-toggle-copy">
                      <span className="settings-toggle-title">
                        Disable patching maps
                      </span>
                      <span className="settings-toggle-desc">
                        Leave gamepath/ui/maps unchanged during installation,
                        repair, and patching.
                      </span>
                    </span>
                    <span
                      className={`settings-toggle ${disableMapPatching ? "settings-toggle-on" : ""}`}
                    >
                      <span className="settings-toggle-knob" />
                    </span>
                  </button>

                  {accountHome && (
                    <>
                      <div className="settings-section-label">Account</div>
                      <SettingsDisplayNameEditor
                        initialValue={accountHome.displayName || ""}
                        onSave={onUpdateDisplayName}
                      />
                      <button
                        className="settings-toggle-row"
                        style={{ marginTop: "0.5rem" }}
                        disabled={privacySaving}
                        onClick={async () => {
                          setPrivacySaving(true);
                          setPrivacyStatus("");
                          setPrivacyIsError(false);
                          const nextPrivacyMode = !accountHome.privacyMode;
                          const result =
                            await onUpdatePrivacyMode(nextPrivacyMode);
                          setPrivacyIsError(!result.success);
                          setPrivacyStatus(
                            result.success
                              ? nextPrivacyMode
                                ? "Privacy mode enabled."
                                : "Privacy mode disabled."
                              : result.error ||
                                  "Failed to update privacy mode.",
                          );
                          setPrivacySaving(false);
                        }}
                      >
                        <span className="settings-toggle-copy">
                          <span className="settings-toggle-title">
                            Show only Display Name
                          </span>
                          <span className="settings-toggle-desc">
                            Friends will only see whether you are online or
                            offline.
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
                        >
                          {privacyStatus}
                        </div>
                      )}

                      <div className="settings-section-label">
                        Character Page
                      </div>
                      <div
                        style={{
                          display: "flex",
                          gap: "0.5rem",
                          width: "100%",
                        }}
                      >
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
                                  : result.error ||
                                      "Failed to set character page.",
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
                        >
                          {charPageStatus}
                        </div>
                      )}
                    </>
                  )}

                  <div className="settings-section-label">BTUI Icon Style</div>
                  <div
                    style={{ display: "flex", gap: "0.5rem", width: "100%" }}
                  >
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

                  <div className="settings-section-label">BTUI Processes</div>
                  <div className="settings-process-summary">
                    <span>
                      CEF uses separate, sandboxed processes for stability. A
                      larger count is normal while several in-game windows are
                      available.
                    </span>
                    <button
                      type="button"
                      className="settings-process-refresh"
                      disabled={btuiProcessesLoading}
                      onClick={() => void refreshBtuiProcesses()}
                    >
                      {btuiProcessesLoading ? "Checking..." : "Refresh"}
                    </button>
                  </div>
                  {btuiProcessError ? (
                    <div className="settings-feedback settings-feedback-err">
                      {btuiProcessError}
                    </div>
                  ) : btuiProcesses && btuiProcesses.length > 0 ? (
                    <div className="settings-process-list">
                      {btuiProcesses.map((process) => (
                        <div className="settings-process-row" key={process.pid}>
                          <span className="settings-process-copy">
                            <span className="settings-process-title">
                              {process.role}
                              {process.pages.length > 0
                                ? ` — ${process.pages
                                    .map((page) => formatBtuiPageName(page.key))
                                    .join(", ")}`
                                : ""}
                            </span>
                            <span className="settings-process-detail">
                              {process.pages.length > 0
                                ? process.pages
                                    .map((page) => page.route || page.key)
                                    .join(" · ")
                                : process.detail}
                            </span>
                          </span>
                          <span className="settings-process-stats">
                            <span>PID {process.pid}</span>
                            <span>
                              {formatProcessMemory(process.memoryBytes)}
                            </span>
                          </span>
                        </div>
                      ))}
                    </div>
                  ) : (
                    <div className="settings-process-empty">
                      {btuiProcessesLoading
                        ? "Inspecting BTUI processes..."
                        : "No BTUI CEF processes are running."}
                    </div>
                  )}

                  {linuxRuntimeStatus?.isLinux && (
                    <>
                      <div className="settings-section-label">Game Launch</div>
                      <div className="settings-command-wrap">
                        <div className="settings-slider-header">
                          <span>Custom command</span>
                        </div>
                        <textarea
                          className="settings-command-field"
                          value={localCustomCommand}
                          onChange={(event) =>
                            setLocalCustomCommand(event.target.value)
                          }
                          onBlur={() =>
                            setLinuxGameCustomCommand(localCustomCommand)
                          }
                          placeholder='Optional. Example: BASE="$HOME/wineprefixes/daoc-blackthorn" WINEPREFIX="$BASE/prefix" WINEARCH=win32 wine "$BASE/client/linux.bat"'
                          rows={3}
                          spellCheck={false}
                        />
                      </div>
                      <div className="settings-command-wrap">
                        <div className="settings-slider-header">
                          <span>Wine executable</span>
                        </div>
                        <input
                          className="settings-command-field"
                          value={localWineExecutable}
                          onChange={(event) =>
                            setLocalWineExecutable(event.target.value)
                          }
                          onBlur={() =>
                            setLinuxWineExecutable(localWineExecutable)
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
                            value={localWinePrefix}
                            onChange={(event) =>
                              setLocalWinePrefix(event.target.value)
                            }
                            onBlur={() => setLinuxWinePrefix(localWinePrefix)}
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
                            disabled={!localWinePrefix}
                            onClick={() => {
                              setLocalWinePrefix("");
                              setLinuxWinePrefix("");
                            }}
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
                        className="settings-feedback"
                        style={{ marginTop: "0.65rem" }}
                      >
                        Display: {linuxRuntimeStatus.displayServer || "unknown"}{" "}
                        · wine:{" "}
                        {linuxRuntimeStatus.wineAvailable ? "found" : "missing"}
                        {linuxRuntimeStatus.selectedGameRunner
                          ? ` · detected: ${linuxRuntimeStatus.selectedGameRunner}`
                          : ""}
                      </div>
                    </>
                  )}
                </>
              ) : (
                <SettingsSkinProvider skin={LAUNCHER_SETTINGS_SKIN}>
                  <SharedSettingsPanel
                    category={selected}
                    config={config}
                    onConfigChange={commitConfig}
                  />
                </SettingsSkinProvider>
              )}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
