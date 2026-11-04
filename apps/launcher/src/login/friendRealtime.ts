export interface LauncherFriendStatus {
  text: string;
  updatedAt: string;
}

export interface LauncherFriendSummary {
  friendId?: string;
  accountName: string;
  displayName: string;
  isFavorite: boolean;
  isOnline: boolean;
  privacyMode: boolean;
  characterName: string;
  zoneName: string;
  className: string;
  classId: number;
  level: number;
  cardSubtitle: string;
  status: LauncherFriendStatus;
}

export interface LauncherFriendRequest {
  requestId?: string;
  requesterAccountName: string;
  requesterDisplayName: string;
  requesterCharacterName: string;
  createdAt: string;
}

export interface LauncherFriendActivity {
  friendAccountName: string;
  friendDisplayName: string;
  eventType: string;
  message: string;
  privacyMode: boolean;
  characterName: string;
  zoneName: string;
  className: string;
  createdAt: string;
}

export interface LauncherAccountHome {
  accountName: string;
  displayName: string;
  requiresDisplayName: boolean;
  requiresEmailVerification: boolean;
  maskedEmail?: string;
  privacyMode: boolean;
  status: LauncherFriendStatus;
  friends: LauncherFriendSummary[];
  recommendedFriends: LauncherFriendSummary[];
  pendingFriendRequests: LauncherFriendRequest[];
  activityFeed: LauncherFriendActivity[];
  characterPage?: number;
}

export interface LauncherPrivilegeInfo {
  privLevel?: number;
  isGm?: boolean;
  bypassStaffLogin?: boolean;
}

export interface LauncherFriendPresenceUpdate {
  accountName: string;
  displayName: string;
  isOnline: boolean;
  privacyMode: boolean;
  characterName: string;
  zoneName: string;
  className: string;
  classId: number;
  level: number;
  cardSubtitle: string;
  status: LauncherFriendStatus;
}

export interface LauncherFriendGraphUpdate {
  accountName: string;
  operation: string;
  friendAccountName: string;
  friend?: LauncherFriendSummary;
  request?: LauncherFriendRequest;
  activity?: LauncherFriendActivity;
}

type RecordLike = Record<string, unknown>;

const asRecord = (value: unknown): RecordLike | undefined =>
  value && typeof value === "object" ? (value as RecordLike) : undefined;

const read = (
  value: RecordLike | undefined,
  camelName: string,
  pascalName: string,
): unknown => value?.[camelName] ?? value?.[pascalName];

const readString = (
  value: RecordLike | undefined,
  camelName: string,
  pascalName: string,
  fallback = "",
): string => {
  const candidate = read(value, camelName, pascalName);
  return typeof candidate === "string" ? candidate : fallback;
};

const readBoolean = (
  value: RecordLike | undefined,
  camelName: string,
  pascalName: string,
  fallback = false,
): boolean => {
  const candidate = read(value, camelName, pascalName);
  if (typeof candidate === "boolean") return candidate;
  if (typeof candidate === "string") return candidate.toLowerCase() === "true";
  if (typeof candidate === "number") return candidate !== 0;
  return fallback;
};

const readNumber = (
  value: RecordLike | undefined,
  camelName: string,
  pascalName: string,
  fallback = 0,
): number => {
  const candidate = Number(read(value, camelName, pascalName));
  return Number.isFinite(candidate) ? candidate : fallback;
};

const readDate = (
  value: RecordLike | undefined,
  camelName: string,
  pascalName: string,
): string => {
  const candidate = read(value, camelName, pascalName);
  if (typeof candidate === "string") return candidate;
  if (candidate instanceof Date && Number.isFinite(candidate.getTime())) {
    return candidate.toISOString();
  }
  return "";
};

const normalizeStatus = (value: unknown): LauncherFriendStatus => {
  const status = asRecord(value);
  return {
    text: readString(status, "text", "Text"),
    updatedAt: readDate(status, "updatedAt", "UpdatedAt"),
  };
};

const normalizeFriend = (value: unknown): LauncherFriendSummary | undefined => {
  const friend = asRecord(value);
  const accountName = readString(friend, "accountName", "AccountName");
  if (!accountName) return undefined;

  const friendId = readString(friend, "friendId", "FriendId");
  return {
    ...(friendId ? { friendId } : {}),
    accountName,
    displayName: readString(friend, "displayName", "DisplayName"),
    isFavorite: readBoolean(friend, "isFavorite", "IsFavorite"),
    isOnline: readBoolean(friend, "isOnline", "IsOnline"),
    privacyMode: readBoolean(friend, "privacyMode", "PrivacyMode"),
    characterName: readString(friend, "characterName", "CharacterName"),
    zoneName: readString(friend, "zoneName", "ZoneName"),
    className: readString(friend, "className", "ClassName"),
    classId: readNumber(friend, "classId", "ClassId"),
    level: readNumber(friend, "level", "Level"),
    cardSubtitle: readString(friend, "cardSubtitle", "CardSubtitle"),
    status: normalizeStatus(read(friend, "status", "Status")),
  };
};

const normalizeRequest = (
  value: unknown,
): LauncherFriendRequest | undefined => {
  const request = asRecord(value);
  if (!request) return undefined;

  const requestId = readString(request, "requestId", "RequestId");
  const requesterAccountName = readString(
    request,
    "requesterAccountName",
    "RequesterAccountName",
  );
  if (!requestId && !requesterAccountName) return undefined;

  return {
    ...(requestId ? { requestId } : {}),
    requesterAccountName,
    requesterDisplayName: readString(
      request,
      "requesterDisplayName",
      "RequesterDisplayName",
    ),
    requesterCharacterName: readString(
      request,
      "requesterCharacterName",
      "RequesterCharacterName",
    ),
    createdAt: readDate(request, "createdAt", "CreatedAt"),
  };
};

const normalizeActivity = (
  value: unknown,
): LauncherFriendActivity | undefined => {
  const activity = asRecord(value);
  if (!activity) return undefined;

  const friendAccountName = readString(
    activity,
    "friendAccountName",
    "FriendAccountName",
  );
  const message = readString(activity, "message", "Message");
  if (!friendAccountName && !message) return undefined;

  return {
    friendAccountName,
    friendDisplayName: readString(
      activity,
      "friendDisplayName",
      "FriendDisplayName",
    ),
    eventType: readString(activity, "eventType", "EventType"),
    message,
    privacyMode: readBoolean(activity, "privacyMode", "PrivacyMode"),
    characterName: readString(activity, "characterName", "CharacterName"),
    zoneName: readString(activity, "zoneName", "ZoneName"),
    className: readString(activity, "className", "ClassName"),
    createdAt: readDate(activity, "createdAt", "CreatedAt"),
  };
};

export const normalizeFriendPresenceUpdate = (
  value: unknown,
): LauncherFriendPresenceUpdate | undefined => {
  const message = asRecord(value);
  const accountName = readString(message, "accountName", "AccountName");
  if (!accountName) return undefined;

  return {
    accountName,
    displayName: readString(message, "displayName", "DisplayName"),
    isOnline: readBoolean(message, "isOnline", "IsOnline"),
    privacyMode: readBoolean(message, "privacyMode", "PrivacyMode"),
    characterName: readString(message, "characterName", "CharacterName"),
    zoneName: readString(message, "zoneName", "ZoneName"),
    className: readString(message, "className", "ClassName"),
    classId: readNumber(message, "classId", "ClassId"),
    level: readNumber(message, "level", "Level"),
    cardSubtitle: readString(message, "cardSubtitle", "CardSubtitle"),
    status: normalizeStatus(read(message, "status", "Status")),
  };
};

export const normalizeFriendGraphUpdate = (
  value: unknown,
): LauncherFriendGraphUpdate | undefined => {
  const message = asRecord(value);
  const operation = readString(message, "operation", "Operation").toLowerCase();
  if (!operation) return undefined;

  return {
    accountName: readString(message, "accountName", "AccountName"),
    operation,
    friendAccountName: readString(
      message,
      "friendAccountName",
      "FriendAccountName",
    ),
    friend: normalizeFriend(read(message, "friend", "Friend")),
    request: normalizeRequest(read(message, "request", "Request")),
    activity: normalizeActivity(read(message, "activity", "Activity")),
  };
};

const sameAccount = (left: string | undefined, right: string | undefined) =>
  Boolean(left && right && left.toLowerCase() === right.toLowerCase());

const sameRequest = (
  left: LauncherFriendRequest,
  right: LauncherFriendRequest | undefined,
): boolean => {
  if (!right) return false;
  if (left.requestId && right.requestId) {
    if (left.requestId === right.requestId) return true;
  }
  return sameAccount(left.requesterAccountName, right.requesterAccountName);
};

const appendActivity = (
  activities: LauncherFriendActivity[],
  activity: LauncherFriendActivity | undefined,
): LauncherFriendActivity[] => {
  if (!activity) return activities;

  const duplicate = activities.some(
    (existing) =>
      existing.friendAccountName === activity.friendAccountName &&
      existing.eventType === activity.eventType &&
      existing.message === activity.message &&
      existing.createdAt === activity.createdAt,
  );
  return duplicate ? activities : [activity, ...activities].slice(0, 20);
};

export const applyFriendPresenceUpdate = (
  home: LauncherAccountHome,
  update: LauncherFriendPresenceUpdate,
): LauncherAccountHome => {
  const friendIndex = home.friends.findIndex((friend) =>
    sameAccount(friend.accountName, update.accountName),
  );
  if (friendIndex < 0) return home;

  const friends = [...home.friends];
  friends[friendIndex] = {
    ...friends[friendIndex],
    displayName: update.displayName,
    isOnline: update.isOnline,
    privacyMode: update.privacyMode,
    characterName: update.characterName,
    zoneName: update.zoneName,
    className: update.className,
    classId: update.classId,
    level: update.level,
    cardSubtitle: update.cardSubtitle,
    status: update.status,
  };

  return { ...home, friends };
};

export const applyFriendGraphUpdate = (
  home: LauncherAccountHome,
  update: LauncherFriendGraphUpdate,
): LauncherAccountHome => {
  const friendAccountName =
    update.friendAccountName || update.friend?.accountName;
  let friends = home.friends;
  let recommendedFriends = home.recommendedFriends;
  let pendingFriendRequests = home.pendingFriendRequests;
  let activityFeed = home.activityFeed;

  switch (update.operation) {
    case "friend_added": {
      if (update.friend) {
        const existingIndex = friends.findIndex((friend) =>
          sameAccount(friend.accountName, update.friend?.accountName),
        );
        friends = [...friends];
        if (existingIndex >= 0) friends[existingIndex] = update.friend;
        else friends.push(update.friend);
        recommendedFriends = recommendedFriends.filter(
          (friend) => !sameAccount(friend.accountName, friendAccountName),
        );
      }

      pendingFriendRequests = pendingFriendRequests.filter(
        (request) =>
          !sameRequest(request, update.request) &&
          !sameAccount(request.requesterAccountName, friendAccountName),
      );
      activityFeed = appendActivity(activityFeed, update.activity);
      break;
    }
    case "friend_removed":
      friends = friends.filter(
        (friend) => !sameAccount(friend.accountName, friendAccountName),
      );
      break;
    case "friend_request_added":
      if (update.request) {
        const hasRequest = pendingFriendRequests.some((request) =>
          sameRequest(request, update.request),
        );
        if (!hasRequest) {
          pendingFriendRequests = [update.request, ...pendingFriendRequests];
        }
      }
      break;
    case "friend_request_removed":
      pendingFriendRequests = pendingFriendRequests.filter(
        (request) =>
          !sameRequest(request, update.request) &&
          !sameAccount(request.requesterAccountName, friendAccountName),
      );
      break;
    default:
      return home;
  }

  return {
    ...home,
    friends,
    recommendedFriends,
    pendingFriendRequests,
    activityFeed,
  };
};
