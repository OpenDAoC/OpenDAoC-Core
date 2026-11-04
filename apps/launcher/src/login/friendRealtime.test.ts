import { describe, expect, it } from "vitest";
import {
  applyFriendGraphUpdate,
  applyFriendPresenceUpdate,
  normalizeFriendGraphUpdate,
  normalizeFriendPresenceUpdate,
  type LauncherAccountHome,
} from "./friendRealtime";

const home = (): LauncherAccountHome => ({
  accountName: "viewer",
  displayName: "Viewer",
  requiresDisplayName: false,
  requiresEmailVerification: false,
  privacyMode: false,
  status: { text: "", updatedAt: "" },
  friends: [
    {
      friendId: "friend-1",
      accountName: "FriendAccount",
      displayName: "Old Name",
      isFavorite: true,
      isOnline: false,
      privacyMode: false,
      characterName: "OldCharacter",
      zoneName: "",
      className: "Skald",
      classId: 37,
      level: 20,
      cardSubtitle: "Offline",
      status: { text: "old", updatedAt: "old-date" },
    },
  ],
  recommendedFriends: [],
  pendingFriendRequests: [],
  activityFeed: [],
});

describe("friend realtime updates", () => {
  it("normalizes the server presence contract and preserves friend-only fields", () => {
    const update = normalizeFriendPresenceUpdate({
      AccountName: "FriendAccount",
      DisplayName: "New Name",
      IsOnline: true,
      PrivacyMode: false,
      CharacterName: "NewCharacter",
      ZoneName: "Camelot",
      ClassName: "Skald",
      ClassId: 37,
      Level: 21,
      CardSubtitle: "NewCharacter · Skald · Camelot",
      Status: { Text: "Ready", UpdatedAt: new Date("2026-11-04T10:00:00Z") },
    });

    expect(update).toEqual({
      accountName: "FriendAccount",
      displayName: "New Name",
      isOnline: true,
      privacyMode: false,
      characterName: "NewCharacter",
      zoneName: "Camelot",
      className: "Skald",
      classId: 37,
      level: 21,
      cardSubtitle: "NewCharacter · Skald · Camelot",
      status: { text: "Ready", updatedAt: "2026-11-04T10:00:00.000Z" },
    });

    const updated = applyFriendPresenceUpdate(home(), update!);
    expect(updated.friends[0]).toMatchObject({
      friendId: "friend-1",
      isFavorite: true,
      displayName: "New Name",
      isOnline: true,
      characterName: "NewCharacter",
      level: 21,
      status: { text: "Ready" },
    });
  });

  it("does not create a friend from a stale presence event", () => {
    const update = normalizeFriendPresenceUpdate({
      AccountName: "UnknownAccount",
      IsOnline: true,
    });
    const initial = home();

    expect(applyFriendPresenceUpdate(initial, update!)).toBe(initial);
    expect(initial.friends).toHaveLength(1);
  });

  it("applies graph additions and removes the matching pending request", () => {
    const update = normalizeFriendGraphUpdate({
      Operation: "friend_added",
      FriendAccountName: "NewFriend",
      Friend: {
        FriendId: "friend-2",
        AccountName: "NewFriend",
        DisplayName: "New Friend",
        IsFavorite: false,
        IsOnline: true,
        PrivacyMode: false,
        CharacterName: "NewCharacter",
        ZoneName: "Camelot",
        ClassName: "Bard",
        ClassId: 9,
        Level: 12,
        CardSubtitle: "NewCharacter · Bard · Camelot",
        Status: { Text: "", UpdatedAt: "" },
      },
      Request: {
        RequestId: "request-1",
        RequesterAccountName: "NewFriend",
        RequesterDisplayName: "New Friend",
        RequesterCharacterName: "NewCharacter",
        CreatedAt: "2026-11-04T09:00:00Z",
      },
      Activity: {
        FriendAccountName: "NewFriend",
        FriendDisplayName: "New Friend",
        EventType: "friendship",
        Message: "You are now friends.",
        PrivacyMode: false,
        CharacterName: "",
        ZoneName: "",
        ClassName: "",
        CreatedAt: "2026-11-04T09:00:00Z",
      },
    });

    const initial = home();
    initial.pendingFriendRequests.push({
      requestId: "request-1",
      requesterAccountName: "NewFriend",
      requesterDisplayName: "New Friend",
      requesterCharacterName: "NewCharacter",
      createdAt: "2026-11-04T09:00:00Z",
    });

    const updated = applyFriendGraphUpdate(initial, update!);
    expect(updated.friends).toHaveLength(2);
    expect(updated.pendingFriendRequests).toHaveLength(0);
    expect(updated.activityFeed[0].message).toBe("You are now friends.");
  });

  it("applies request and removal operations without duplicating state", () => {
    const request = normalizeFriendGraphUpdate({
      Operation: "friend_request_added",
      FriendAccountName: "Requester",
      Request: {
        RequestId: "request-2",
        RequesterAccountName: "Requester",
        RequesterDisplayName: "Requester",
        RequesterCharacterName: "Character",
        CreatedAt: "2026-11-04T09:00:00Z",
      },
    });

    const withRequest = applyFriendGraphUpdate(home(), request!);
    const withDuplicate = applyFriendGraphUpdate(withRequest, request!);
    expect(withDuplicate.pendingFriendRequests).toHaveLength(1);

    const removed = normalizeFriendGraphUpdate({
      Operation: "friend_request_removed",
      FriendAccountName: "Requester",
      Request: { RequestId: "request-2", RequesterAccountName: "Requester" },
    });
    expect(
      applyFriendGraphUpdate(withDuplicate, removed!).pendingFriendRequests,
    ).toHaveLength(0);
  });
});
