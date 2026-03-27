import React from "react";
import DAoCButton from "../../btui/components/DAoCButton";
import {
  LauncherFriendActivity,
  LauncherFriendSummary,
} from "../useLoginActions";

interface FriendProfileModalProps {
  friend: LauncherFriendSummary | null;
  activity: LauncherFriendActivity[];
  favoriteBusy: string;
  favoriteStatus: string;
  onClose: () => void;
  onToggleFavorite: () => Promise<void>;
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

export default function FriendProfileModal({
  friend,
  activity,
  favoriteBusy: _favoriteBusy,
  favoriteStatus: _favoriteStatus,
  onClose,
  onToggleFavorite: _onToggleFavorite,
}: FriendProfileModalProps) {
  if (!friend) {
    return null;
  }

  return (
    <div
      className="launcher-modal-overlay fixed inset-0 z-40 flex items-center justify-center p-6"
      onClick={onClose}
    >
      <div
        className="launcher-modal launcher-friend-profile-modal glass-panel w-full max-w-[700px] overflow-hidden rounded-[32px] text-white"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="launcher-friend-profile-hero">
          <div className="launcher-friend-profile-glow" />
          <div className="launcher-friend-profile-hero-content flex items-start justify-between gap-4">
            <div className="flex items-start gap-5 text-left">
              <div className="   shrink-0">
                <div className="h-[120px] w-[120px] overflow-hidden rounded-md">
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
              <div className="pt-1">
                <div className="mt-3 text-4xl ysabeauBold leading-none text-white">
                  {friend.displayName || friend.accountName}
                </div>
                <div>
                  Level {friend.level || 0} {friend.className || "Unknown"}{" "}
                  {friend.zoneName ? " in " + friend.zoneName : "offline"}
                </div>
                <div>{friend.status?.text || "No status set."}</div>
              </div>
            </div>
            <button
              className="launcher-friend-profile-close glass-panel-soft flex h-10 w-10 items-center justify-center rounded-2xl text-lg text-white/80 transition hover:bg-white/10 hover:text-white"
              onClick={onClose}
              aria-label="Close friend details dialog"
            >
              x
            </button>
          </div>
        </div>

        <div className="p-6 pt-5">
          <div className="launcher-friend-profile-section mt-4">
            <div className="text-[10px] font-medium uppercase tracking-[0.18em] text-neutral-500">
              Recent Activity
            </div>
            <div className="mt-4 space-y-2">
              {activity.length === 0 && (
                <div className="px-1 py-3 text-sm text-neutral-400">
                  No recent activity for this friend yet.
                </div>
              )}
              {activity.map((entry, index) => (
                <div
                  key={`${entry.friendAccountName}-${entry.createdAt}-${index}`}
                  className="launcher-friend-profile-activity px-1 py-2"
                >
                  <div className="flex items-center justify-between gap-3">
                    <div className="text-sm leading-6 text-neutral-100">
                      {entry.message}
                    </div>
                    <div className="shrink-0 text-[10px] uppercase tracking-[0.18em] text-neutral-500">
                      {formatRelativeTime(entry.createdAt)}
                    </div>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
