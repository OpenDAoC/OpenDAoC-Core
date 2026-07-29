import React, { useState, useEffect } from "react";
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
  onRemoveFriend: () => Promise<{ success: boolean; error?: string }>;
}

/** Maps class names that share an image with another class to the correct filename. */
export const CLASS_IMAGE_OVERRIDES: Record<string, string> = {
  Huntress: "Hunter",
  Heroine: "Hero",
  Sorceress: "Sorcerer",
  Armswoman: "Armsman",
};

function classImageName(className: string): string {
  return CLASS_IMAGE_OVERRIDES[className] ?? className;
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
  onRemoveFriend,
}: FriendProfileModalProps) {
  const [confirmRemove, setConfirmRemove] = useState(false);
  const [removeError, setRemoveError] = useState<string>("");
  const [isRemoving, setIsRemoving] = useState(false);

  useEffect(() => {
    setConfirmRemove(false);
    setRemoveError("");
    setIsRemoving(false);
  }, [friend]);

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
              backgroundImage:
                friend.privacyMode || !friend.className
                  ? "none"
                  : `url(/classes/${classImageName(friend.className)}_Charplanner.webp)`,
            }}
          />
          <div className="li-friend-modal-hero-shade" />
          <div className="li-friend-modal-hero-content">
            <div className="li-friend-modal-avatar">
              {!friend.privacyMode && friend.className && (
                <img
                  src={`/classes/${classImageName(friend.className)}_Charplanner.webp`}
                  alt={friend.className}
                  onError={(e) => {
                    e.currentTarget.style.display = "none";
                  }}
                />
              )}
              <span
                className={`li-friend-modal-presence ${friend.isOnline ? "li-friend-dot-online" : "li-friend-dot-offline"}`}
              />
            </div>
            <div className="li-friend-modal-info">
              <div className="li-friend-modal-name">
                {friend.displayName || friend.accountName}
              </div>
              <div className="li-friend-modal-sub">
                {friend.privacyMode
                  ? friend.isOnline
                    ? "Online"
                    : "Offline"
                  : `Level ${friend.level || 0} ${friend.className || "Unknown"}${friend.zoneName ? ` · ${friend.zoneName}` : " · Offline"}`}
              </div>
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

          {/* Remove friend */}
          <div
            style={{
              marginTop: "1.25rem",
              borderTop: "1px solid rgba(255,255,255,0.05)",
              paddingTop: "1rem",
            }}
          >
            <div
              style={{
                display: "flex",
                justifyContent: "flex-end",
                alignItems: "center",
                gap: "0.5rem",
              }}
            >
              {confirmRemove ? (
                <>
                  <button
                    className="li-request-accept-btn"
                    style={{ fontSize: "10px", padding: "0.4rem 0.9rem" }}
                    disabled={isRemoving}
                    onClick={() => {
                      setConfirmRemove(false);
                      setRemoveError("");
                    }}
                  >
                    Cancel
                  </button>
                  <button
                    className="li-request-decline-btn"
                    style={{ fontSize: "11px", padding: "0.4rem 0.9rem" }}
                    disabled={isRemoving}
                    onClick={async () => {
                      setIsRemoving(true);
                      setRemoveError("");
                      const result = await onRemoveFriend();
                      if (!result.success) {
                        setRemoveError(
                          result.error || "Failed to remove friend.",
                        );
                        setIsRemoving(false);
                        setConfirmRemove(false);
                      }
                    }}
                  >
                    {isRemoving ? "Removing..." : "Confirm Remove"}
                  </button>
                </>
              ) : (
                <button
                  className="li-request-decline-btn"
                  style={{ fontSize: "10px", padding: "0.4rem 0.9rem" }}
                  onClick={() => setConfirmRemove(true)}
                >
                  Remove Friend
                </button>
              )}
            </div>
            {removeError && (
              <div
                style={{
                  fontSize: "10px",
                  color: "rgba(220,80,80,0.8)",
                  marginTop: "0.4rem",
                  textAlign: "center",
                }}
              >
                {removeError}
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
