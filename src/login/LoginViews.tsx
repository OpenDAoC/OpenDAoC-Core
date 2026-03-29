import React from "react";
import DAoCButton from "../btui/components/DAoCButton";
import WebHamburgerMenuOptions from "../btui/components/WebHamburgerMenuOptions";
import { Config } from "../models/config";
import { isTauri } from "../http/http";
import { open as openShell } from "@tauri-apps/plugin-shell";
import {
  LauncherAccountHome,
  LauncherFriendActivity,
  LauncherFriendRequest,
  LauncherFriendStatus,
  LauncherFriendSummary,
} from "./useLoginActions";
import FriendProfileModal from "./components/FriendProfileModal.tsx";

const FEATURED_PANELS = [
  {
    eyebrow: "WIP",
    title: "WIP",
    summary: "WIP",
    image: "/test/DarkMid.jpg",
  },
  {
    eyebrow: "WIP",
    title: "WIP",
    summary: "WIP",
    image: "/test/Jord3.webp",
  },
];

const PREVIEW_FRIENDS: LauncherFriendSummary[] = [
  {
    friendId: "preview-friend-aelwyn",
    accountName: "aelwyn",
    displayName: "Aelwyn",
    isFavorite: true,
    isOnline: true,
    characterName: "Aelwyn",
    zoneName: "Caer Sidi",
    className: "Cleric",
    classId: 1,
    level: 50,
    cardSubtitle: "Healing group content in Caer Sidi",
    status: {
      text: "Looking for relic defense.",
      updatedAt: new Date(Date.now() - 12 * 60000).toISOString(),
    },
  },
  {
    friendId: "preview-friend-thorgar",
    accountName: "thorgar",
    displayName: "Thorgar",
    isFavorite: false,
    isOnline: true,
    characterName: "Thorgar",
    zoneName: "Jamtland",
    className: "Warrior",
    classId: 2,
    level: 48,
    cardSubtitle: "Roaming with a Midgard 8-man",
    status: {
      text: "Holding the west milegate.",
      updatedAt: new Date(Date.now() - 28 * 60000).toISOString(),
    },
  },
  {
    friendId: "preview-friend-lunara",
    accountName: "lunara",
    displayName: "Lunara",
    isFavorite: true,
    isOnline: true,
    characterName: "Lunara",
    zoneName: "Tir na Nog",
    className: "Enchanter",
    classId: 3,
    level: 50,
    cardSubtitle: "Crafting and checking housing market",
    status: {
      text: "Spellcraft queue almost clear.",
      updatedAt: new Date(Date.now() - 55 * 60000).toISOString(),
    },
  },
  {
    friendId: "preview-friend-valken",
    accountName: "valken",
    displayName: "Valken",
    isFavorite: false,
    isOnline: true,
    characterName: "Valken",
    zoneName: "Odin's Gate",
    className: "Berserker",
    classId: 4,
    level: 47,
    cardSubtitle: "Queued for frontier roaming",
    status: {
      text: "Ready for smallman.",
      updatedAt: new Date(Date.now() - 85 * 60000).toISOString(),
    },
  },
  {
    friendId: "preview-friend-zyra",
    accountName: "zyra",
    displayName: "Zyra",
    isFavorite: false,
    isOnline: false,
    characterName: "Zyra",
    zoneName: "",
    className: "Scout",
    classId: 5,
    level: 29,
    cardSubtitle: "Last seen at character select",
    status: {
      text: "Back later tonight.",
      updatedAt: new Date(Date.now() - 4 * 3600000).toISOString(),
    },
  },
  {
    friendId: "preview-friend-kael",
    accountName: "kael",
    displayName: "Kael",
    isFavorite: false,
    isOnline: false,
    characterName: "Kael",
    zoneName: "",
    className: "Blademaster",
    classId: 6,
    level: 33,
    cardSubtitle: "Offline after battleground runs",
    status: {
      text: "Will push Thid tonight.",
      updatedAt: new Date(Date.now() - 7 * 3600000).toISOString(),
    },
  },
];

const PREVIEW_REQUESTS: LauncherFriendRequest[] = [
  {
    requestId: "preview-request-brommir",
    requesterAccountName: "brommir",
    requesterDisplayName: "Brommir",
    requesterCharacterName: "Brommir",
    createdAt: new Date(Date.now() - 35 * 60000).toISOString(),
  },
  {
    requestId: "preview-request-seraphine",
    requesterAccountName: "seraphine",
    requesterDisplayName: "Seraphine",
    requesterCharacterName: "Sera",
    createdAt: new Date(Date.now() - 110 * 60000).toISOString(),
  },
];

const PREVIEW_ACTIVITY: LauncherFriendActivity[] = [
  {
    friendAccountName: "aelwyn",
    friendDisplayName: "Aelwyn",
    eventType: "zone_entered",
    message: "Entered Caer Sidi with a full Albion group.",
    characterName: "Aelwyn",
    zoneName: "Caer Sidi",
    className: "Cleric",
    createdAt: new Date(Date.now() - 18 * 60000).toISOString(),
  },
  {
    friendAccountName: "thorgar",
    friendDisplayName: "Thorgar",
    eventType: "status_update",
    message: "Updated status to Holding the west milegate.",
    characterName: "Thorgar",
    zoneName: "Jamtland",
    className: "Warrior",
    createdAt: new Date(Date.now() - 52 * 60000).toISOString(),
  },
  {
    friendAccountName: "lunara",
    friendDisplayName: "Lunara",
    eventType: "login",
    message: "Logged in and started crafting.",
    characterName: "Lunara",
    zoneName: "Tir na Nog",
    className: "Enchanter",
    createdAt: new Date(Date.now() - 95 * 60000).toISOString(),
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
  };
}

interface LauncherWelcomeLayoutProps {
  serverStats: ServerStatusBadgeProps["serverStats"];
  version: string;
  onOpenSettings: () => void;
  children: React.ReactNode;
}

export function ServerStatusBadge({ serverStats }: ServerStatusBadgeProps) {
  return (
    <div className="glass-panel inline-flex items-center gap-3 rounded-full px-4 py-2 text-sm text-white">
      <div
        className={`h-2.5 w-2.5 rounded-full ${
          serverStats.status === "Offline" ? "bg-red-400" : "bg-emerald-400"
        }`}
      />
      <span className="launcher-kicker">Server</span>
      <span className="font-semibold text-white">
        {serverStats.status || "Online"}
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
    <div className="glass-panel flex w-full max-w-[560px] flex-col items-center rounded-[28px] p-8 text-white">
      <div className="mb-2 text-xl font-semibold">Patching</div>
      <div className="mb-6 text-sm text-neutral-300">
        Updating launcher files and preparing your client.
      </div>
      <div className="glass-panel-soft relative h-6 w-full overflow-hidden rounded-full">
        <div
          className="absolute inset-y-0 left-0 rounded-full bg-gradient-to-r from-amber-400 to-yellow-200"
          style={{ width: `${Math.min(updateProgress.percent, 100)}%` }}
        />
      </div>
      <div className="mt-3 text-sm text-neutral-300">
        {updateProgress.percent === 1000
          ? "Complete"
          : `${updateProgress.percent}%`}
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
    <div className="flex w-full max-w-[420px] flex-col items-center text-white">
      <div className="mt-6 flex w-full flex-col gap-3">
        <input
          value={details.username}
          onChange={(e) => onSetUsername(e.target.value)}
          onKeyDown={onKeyDown}
          className="launcher-input w-full px-4 py-3 text-white"
          placeholder="Account Name"
        />
        <input
          type="password"
          value={details.password}
          onChange={(e) => onSetPassword(e.target.value)}
          onKeyDown={onKeyDown}
          className="launcher-input w-full px-4 py-3 text-white"
          placeholder="Account Password"
        />
      </div>
      <div className="mt-6 flex justify-center">
        <DAoCButton
          onClick={async () => {
            const ok = await onLogin();
            if (ok) setAutoLoginStatus("succeeded");
          }}
          className="w-full max-w-[340px] py-3 text-lg"
        >
          Login
        </DAoCButton>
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
              className={`h-2.5 w-2.5 rounded-full ${isOffline ? "bg-red-400" : "bg-emerald-400"}`}
            />
            <span>Blackthorn is {isOffline ? "offline" : "online"}</span>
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
  onPlayNow: () => void;
  onGoToKeybindings: () => void;
  onUpdateDisplayName: (
    displayName: string,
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

function buildPreviewAccountHome(
  accountHome: LauncherAccountHome,
): LauncherAccountHome {
  const existingFriends = [...accountHome.friends];
  const friendNames = new Set(
    existingFriends.map((friend) => friend.accountName),
  );
  const previewFriends = PREVIEW_FRIENDS.filter(
    (friend) => !friendNames.has(friend.accountName),
  );
  // const combinedFriends = [...existingFriends, ...previewFriends].slice(0, 6);
  const combinedFriends = [...existingFriends]; //.slice(0, 6);

  const requests =
    accountHome.pendingFriendRequests.length > 0
      ? accountHome.pendingFriendRequests
      : PREVIEW_REQUESTS;

  const activityFeed =
    accountHome.activityFeed.length > 0
      ? accountHome.activityFeed.slice(0, 10)
      : PREVIEW_ACTIVITY;

  return {
    ...accountHome,
    friends: combinedFriends,
    pendingFriendRequests: requests,
    activityFeed,
  };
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
  const [statusText, setStatusText] = React.useState(currentStatus?.text || "");
  const [message, setMessage] = React.useState("");
  const [isSaving, setIsSaving] = React.useState(false);

  React.useEffect(() => {
    setStatusText(currentStatus?.text || "");
  }, [currentStatus?.text]);

  return (
    <div>
      <div className="flex flex-col gap-2">
        <input
          value={statusText}
          onChange={(e) => setStatusText(e.target.value)}
          className="launcher-input w-full px-3 py-2.5 text-sm"
          placeholder="Add a short note for friends"
          maxLength={120}
        />
        <div className="flex gap-2">
          <DAoCButton
            className="flex-1 py-2 text-sm"
            disabled={isSaving}
            onClick={async () => {
              setIsSaving(true);
              setMessage("");
              const result = await onSave(statusText);
              setMessage(
                result.success
                  ? "Saved."
                  : result.error || "Failed to update note.",
              );
              setIsSaving(false);
            }}
          >
            {isSaving ? "Saving..." : "Save"}
          </DAoCButton>
          <button
            className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2 text-sm text-neutral-200 transition hover:bg-white/[0.06] disabled:opacity-50"
            disabled={isSaving}
            onClick={async () => {
              setIsSaving(true);
              setMessage("");
              const result = await onSave("");
              setMessage(
                result.success
                  ? "Cleared."
                  : result.error || "Failed to clear note.",
              );
              setIsSaving(false);
            }}
          >
            Clear
          </button>
        </div>
      </div>
      {message && (
        <div className="mt-2 text-xs text-neutral-300">{message}</div>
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

  React.useEffect(() => {
    setValue(initialValue);
  }, [initialValue]);

  return (
    <div className="glass-panel rounded-[28px] p-5 w-full">
      <div className="text-lg text-white">{title}</div>
      <div className="mt-1 text-sm text-neutral-300">{description}</div>
      <div className="mt-4 flex flex-col gap-3 sm:flex-row">
        <input
          value={value}
          onChange={(e) => setValue(e.target.value)}
          className="launcher-input flex-1 px-4 py-3"
          placeholder="Display Name"
        />
        <DAoCButton
          className="min-w-[150px] px-4 py-3"
          disabled={
            isSaving || (!required && value.trim() === initialValue.trim())
          }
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
        </DAoCButton>
      </div>
      {status && (
        <div
          className={`mt-2 text-sm ${status === "Saved." ? "text-green-400" : "text-red-400"}`}
        >
          {status}
        </div>
      )}
    </div>
  );
}

export function LoggedInView({
  accountHome,
  version,
  onPlayNow,
  onGoToKeybindings,
  onUpdateDisplayName,
  onRespondToFriendRequest,
  onUpdateStatus,
  onSetFriendFavorite,
  onSendFriendRequest,
}: LoggedInViewProps) {
  const [requestStatus, setRequestStatus] = React.useState<string>("");
  const [activeRequest, setActiveRequest] = React.useState<string>("");
  const [favoriteBusy, setFavoriteBusy] = React.useState<string>("");
  const [favoriteStatus, setFavoriteStatus] = React.useState<string>("");
  const [isAddFriendModalOpen, setIsAddFriendModalOpen] = React.useState(false);
  const [friendRequestTarget, setFriendRequestTarget] = React.useState("");
  const [friendRequestStatus, setFriendRequestStatus] =
    React.useState<string>("");
  const [isSendingFriendRequest, setIsSendingFriendRequest] =
    React.useState(false);
  const [selectedFriend, setSelectedFriend] =
    React.useState<LauncherFriendSummary | null>(null);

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

  const previewHome = buildPreviewAccountHome(accountHome);
  const sortedFriends = sortFriendsForRail(previewHome.friends);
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
      setFriendRequestStatus("Enter a character or account name.");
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

  return (
    <div className="flex h-full w-full  flex-col gap-3 text-white">
      <div className="grid min-h-0 flex-1 grid-cols-[minmax(0,1fr)_280px] gap-3">
        <div className="flex min-h-0 min-w-0 flex-col gap-3">
          <div className="launcher-hero overflow-hidden rounded-[32px]">
            <div className="launcher-hero-image" />
            <div className="launcher-hero-shade" />
            <div className="relative z-10 flex min-h-[248px] flex-col items-start justify-between p-6 lg:p-7">
              <div className="text-left">
                <div className="launcher-hero-badge">Beta</div>
                <div className="mt-1 max-w-[460px] text-3xl ysabeauBold leading-none text-white lg:text-5xl">
                  Blackthorn
                </div>
                <div className="max-w-[420px] text-sm text-neutral-200 lg:text-base">
                  Slated for a late 2026 full release
                </div>
              </div>

              <div className="max-w-[520px]">
                <div className="mt-2.5 grid gap-2 sm:grid-cols-[minmax(0,1fr),auto,auto] sm:items-end">
                  <DAoCButton
                    onClick={onPlayNow}
                    disabled={previewHome.requiresDisplayName}
                    className=" min-w-[180px] px-6 py-3 text-xl"
                  >
                    Play
                  </DAoCButton>
                </div>
                <div className=" flex flex-wrap items-center gap-3 text-xs text-neutral-300">
                  <div className="flex items-center gap-2">
                    <span className="h-2.5 w-2.5 rounded-full bg-emerald-400" />
                    Blackthorn is online
                  </div>
                  <div>Launcher v{version}</div>
                  {previewHome.requiresDisplayName && (
                    <div className="text-amber-300">
                      Set a display name before launching.
                    </div>
                  )}
                </div>
              </div>
            </div>
          </div>

          {previewHome.requiresDisplayName && (
            <DisplayNameEditor
              title="Choose a display name"
              description="Your account needs a display name before you can launch or show up cleanly on friend lists."
              initialValue={previewHome.displayName || ""}
              required
              buttonLabel="Save Display Name"
              onSave={onUpdateDisplayName}
            />
          )}

          {true && isTauri ? <div></div> : <WebHamburgerMenuOptions />}
        </div>

        <div className="glass-panel launcher-friends-rail flex min-h-0 min-w-0 flex-col rounded-[24px] p-4">
          <div className="border-b border-white/8 pb-3">
            <div className="flex items-center justify-between gap-3">
              <div>
                <div className="mt-0.5 text-lg font-semibold text-white">
                  Social
                </div>
              </div>
              <button
                className="glass-panel-soft flex h-8 w-8 items-center justify-center rounded-xl text-white/80 transition hover:bg-white/10 hover:text-white"
                title="Search friends"
              >
                ?
              </button>
            </div>

            <div className="mt-3">
              <StatusEditor
                currentStatus={previewHome.status}
                onSave={onUpdateStatus}
              />
            </div>
          </div>

          <div className="mt-3 min-h-0 flex-1 overflow-y-auto">
            <div className="flex items-center justify-between gap-1">
              <div className="mb-1 text-lg font-semibold text-white">
                Friends
              </div>
              <button
                className="glass-panel-soft rounded-xl px-3 py-1.5 text-xs font-medium text-white transition hover:bg-white/10"
                onClick={() => {
                  setIsAddFriendModalOpen(true);
                  setFriendRequestStatus("");
                }}
              >
                Add Friend
              </button>
            </div>

            <div className="space-y-2">
              {previewHome.friends.length === 0 && (
                <div className="glass-panel-soft rounded-2xl border border-dashed p-4 text-sm text-neutral-400">
                  No friends yet. Use /friend charactername in game to send a
                  request.
                </div>
              )}
              {sortedFriends.length > 0 && (
                <div>
                  <div className="space-y-1">
                    {sortedFriends.map((friend) => (
                      <div
                        key={getFriendSelectionKey(friend)}
                        className={`launcher-roster-item  ${friend.isFavorite ? "launcher-roster-item-favorite" : ""}  glass-panel-soft rounded-[18px] px-3 py-3`}
                        title={friend.status?.text || undefined}
                        onClick={() => setSelectedFriend(friend)}
                      >
                        <div className="flex items-start justify-start text-left gap-3">
                          <div className="launcher-avatar-shell shrink-0">
                            <div className="h-[40px] w-[40px] overflow-hidden rounded-full">
                              <img
                                src={`/classes/${friend.className}_Charplanner.jpg`}
                                alt={friend.className}
                                className="h-full w-full scale-[2] object-cover object-center"
                              />
                            </div>

                            <span
                              className={`launcher-avatar-presence ${friend.isOnline ? "bg-emerald-400" : "bg-neutral-500"}`}
                            />
                          </div>
                          <div className="min-w-0 flex-1">
                            <div className="truncate text-sm font-semibold text-white">
                              {friend.displayName || friend.accountName}
                            </div>
                            <div className=" truncate text-xs text-neutral-300">
                              Lvl {friend.level || 0}{" "}
                              {friend.className || "Unknown"} -{" "}
                              {friend.zoneName || "Offline"}
                            </div>
                          </div>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}
            </div>

            <div className="border-t border-white/8 pt-3">
              <div className="text-[10px] font-medium uppercase tracking-[0.18em] text-neutral-400">
                Pending Requests {previewHome.pendingFriendRequests.length}
              </div>
              <div className="mt-2 space-y-2">
                {previewHome.pendingFriendRequests.length === 0 && (
                  <div className="glass-panel-soft rounded-2xl border border-dashed p-3 text-xs text-neutral-400">
                    No pending requests.
                  </div>
                )}
                {previewHome.pendingFriendRequests.map((request) => (
                  <div
                    key={getFriendRequestKey(request)}
                    className="glass-panel-soft rounded-2xl p-3"
                  >
                    <div className="text-sm font-medium text-white">
                      {request.requesterDisplayName ||
                        request.requesterAccountName}
                    </div>
                    <div className="mt-1 text-xs text-neutral-300">
                      Request sent from {request.requesterCharacterName}
                    </div>
                    <div className="mt-2 flex gap-2">
                      <DAoCButton
                        className="flex-1 py-2 text-sm"
                        disabled={
                          activeRequest === getFriendRequestKey(request)
                        }
                        onClick={async () => {
                          setActiveRequest(getFriendRequestKey(request));
                          const result = await onRespondToFriendRequest(
                            getFriendRequestKey(request),
                            "accept",
                          );
                          console.log("respond to request result", result);
                          setRequestStatus(
                            result.message || result.error || "",
                          );
                          setActiveRequest("");
                        }}
                      >
                        Accept
                      </DAoCButton>
                      <DAoCButton
                        className="flex-1 py-2 text-sm"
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
                      </DAoCButton>
                    </div>
                  </div>
                ))}
              </div>
              {requestStatus && (
                <div className="mt-2 text-xs text-neutral-300">
                  {requestStatus}
                </div>
              )}
            </div>

            <div className="border-t border-white/8 pt-3">
              <div className="text-[10px] font-medium uppercase tracking-[0.18em] text-neutral-400">
                Friend Activity
              </div>
              <div className="mt-2 space-y-2">
                {previewHome.activityFeed.length === 0 && (
                  <div className="glass-panel-soft rounded-2xl border border-dashed p-3 text-xs text-neutral-400">
                    No recent friend activity yet.
                  </div>
                )}
                {previewHome.activityFeed.slice(0, 2).map((entry, index) => (
                  <div
                    key={`${entry.friendAccountName}-${entry.createdAt}-${index}`}
                    className="glass-panel-soft rounded-2xl p-3"
                  >
                    <div className="flex items-center justify-between gap-3">
                      <div className="text-sm font-medium text-white">
                        {entry.friendDisplayName || entry.friendAccountName}
                      </div>
                      <div className="text-[10px] uppercase tracking-[0.18em] text-neutral-400">
                        {formatRelativeTime(entry.createdAt)}
                      </div>
                    </div>
                    <div className="mt-1 text-xs leading-5 text-neutral-200">
                      {entry.message}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>
      </div>

      {isAddFriendModalOpen && (
        <div
          className="launcher-modal-overlay fixed inset-0 z-40 flex items-center justify-center p-6"
          onClick={() => setIsAddFriendModalOpen(false)}
        >
          <div
            className="launcher-modal glass-panel w-full max-w-[520px] rounded-[28px] p-6 text-white"
            onClick={(event) => event.stopPropagation()}
          >
            <div className="flex items-start justify-between gap-4">
              <div>
                <div className="launcher-kicker">Social</div>
                <div className="mt-2 text-2xl font-semibold">Add Friend</div>
                <div className="mt-2 text-sm text-neutral-300">
                  Enter a character or account name to send a friend request.
                </div>
              </div>
              <button
                className="glass-panel-soft flex h-9 w-9 items-center justify-center rounded-xl text-lg text-white/80 transition hover:bg-white/10 hover:text-white"
                onClick={() => setIsAddFriendModalOpen(false)}
                aria-label="Close add friend dialog"
              >
                x
              </button>
            </div>

            <div className="mt-5 space-y-3">
              <input
                autoFocus
                value={friendRequestTarget}
                onChange={(event) => setFriendRequestTarget(event.target.value)}
                onKeyDown={async (event) => {
                  if (event.key === "Enter" && !isSendingFriendRequest) {
                    await submitFriendRequest();
                  }
                }}
                className="launcher-input w-full px-4 py-3 text-white"
                placeholder="Character or account name"
              />
              {friendRequestStatus && (
                <div className="text-sm text-neutral-300">
                  {friendRequestStatus}
                </div>
              )}
            </div>

            <div className="mt-6 flex justify-end gap-3">
              <button
                className="glass-panel-soft rounded-xl px-4 py-2 text-sm text-white/80 transition hover:bg-white/10 hover:text-white"
                onClick={() => setIsAddFriendModalOpen(false)}
              >
                Cancel
              </button>
              <DAoCButton
                className="px-5 py-2.5 text-sm"
                disabled={isSendingFriendRequest}
                onClick={submitFriendRequest}
              >
                Send Request
              </DAoCButton>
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

      {false && (
        <DAoCButton onClick={onGoToKeybindings} className="w-64 py-2 text-xl">
          BTUI Key Bindings
        </DAoCButton>
      )}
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
  onOpenSetGamePath: () => void;
  onContinue: () => void;
  onUpdateDisplayName: (
    displayName: string,
  ) => Promise<{ success: boolean; error?: string }>;
}

export function SettingsPanel({
  config,
  pathError,
  accountHome,
  onOpenSetGamePath,
  onContinue,
  onUpdateDisplayName,
}: SettingsPanelProps) {
  return (
    <div className="flex w-full max-w-[460px] flex-col items-center text-white">
      <div
        className="text-xs uppercase tracking-[0.22em] text-neutral-500 transition hover:text-white"
        onClick={() => openShell("https://blackthorn-daoc.com//")}
      >
        Download Blackthorn
      </div>

      <button
        className="launcher-login-cta mt-6 w-full max-w-[340px] rounded-[14px] px-6 py-4 text-lg uppercase tracking-[0.34em] text-[#f4e7c7] transition hover:brightness-110"
        onClick={onOpenSetGamePath}
      >
        {config.gamePath ? "Edit Game Path" : "Set Game Path"}
      </button>

      <div className="mt-5 text-center text-xs text-neutral-400 sm:text-sm">
        Select your Blackthorn client directory to play.
      </div>

      <div className="glass-panel-soft mt-6 w-full rounded-[22px] p-4 text-left">
        <div className="text-[11px] uppercase tracking-[0.22em] text-neutral-500">
          Game Path
        </div>
        <div className="mt-2 break-all text-sm text-neutral-200">
          {config.gamePath || "No game path selected yet."}
        </div>
      </div>

      {pathError && (
        <div className="mt-4 w-full rounded-xl bg-red-500/10 px-3 py-2 text-red-300">
          <div>{pathError}</div>
        </div>
      )}

      <button
        className="mt-6 rounded-xl border border-white/10 bg-white/[0.04] px-5 py-2.5 text-sm text-white transition hover:bg-white/[0.08] disabled:opacity-50"
        onClick={onContinue}
        disabled={config.gamePath === undefined}
      >
        Continue
      </button>

      {accountHome && (
        <div className="mt-4 w-full">
          <DisplayNameEditor
            title="Display name"
            description="Change the name shown for your account in launcher friend lists."
            initialValue={accountHome.displayName || ""}
            buttonLabel="Update"
            onSave={onUpdateDisplayName}
          />
        </div>
      )}
    </div>
  );
}
