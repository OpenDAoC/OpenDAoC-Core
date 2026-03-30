import React from "react";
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
        className="li-friend-modal"
        onClick={(event) => event.stopPropagation()}
      >
        {/* Hero */}
        <div className="li-friend-modal-hero">
          <div
            className="li-friend-modal-hero-bg"
            style={{
              backgroundImage: `url(/classes/${friend.className}_Charplanner.jpg)`,
            }}
          />
          <div className="li-friend-modal-hero-shade" />
          <div className="li-friend-modal-hero-content">
            <div className="li-friend-modal-avatar">
              <img
                src={`/classes/${friend.className}_Charplanner.jpg`}
                alt={friend.className}
              />
              <span
                className={`li-friend-modal-presence ${friend.isOnline ? "li-friend-dot-online" : "li-friend-dot-offline"}`}
              />
            </div>
            <div className="li-friend-modal-info">
              <div className="li-friend-modal-name">
                {friend.displayName || friend.accountName}
              </div>
              <div className="li-friend-modal-sub">
                Level {friend.level || 0} {friend.className || "Unknown"}
                {friend.zoneName ? ` · ${friend.zoneName}` : " · Offline"}
              </div>
              {friend.status?.text && (
                <div className="li-friend-modal-status">
                  "{friend.status.text}"
                </div>
              )}
            </div>
          </div>
          <button
            className="li-friend-modal-close"
            onClick={onClose}
            aria-label="Close friend details dialog"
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

        {/* Activity */}
        <div className="li-friend-modal-body">
          <div className="li-section-label" style={{ marginBottom: "0.75rem" }}>
            Recent Activity
          </div>
          {activity.length === 0 ? (
            <div
              className="li-friends-empty"
              style={{ padding: "1rem 0.5rem" }}
            >
              No recent activity yet.
            </div>
          ) : (
            <div className="li-friend-modal-activity">
              {activity.map((entry, index) => (
                <div
                  key={`${entry.friendAccountName}-${entry.createdAt}-${index}`}
                  className="li-friend-modal-activity-item"
                >
                  <div className="li-friend-modal-activity-msg">
                    {entry.message}
                  </div>
                  <div className="li-friend-modal-activity-time">
                    {formatRelativeTime(entry.createdAt)}
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
