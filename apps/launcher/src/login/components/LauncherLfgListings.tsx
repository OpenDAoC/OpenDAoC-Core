import React from "react";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { usePlayerInfo } from "../../btui/components/PlayerInfoProvider";
import { httpGet, httpPost } from "../../http/http";
import LauncherLfgCreate, {
  type LauncherLfgEditPosting,
} from "./LauncherLfgCreate";
import LfgGroupChat from "./LfgGroupChat";
import LfgPlayerFields, {
  emptyLfgPlayer,
  lfgPlayerCommand,
  lfgPlayerProblem,
  type LfgPlayer,
} from "./LfgPlayerFields";

interface LfgCharacter {
  id: string;
  name: string;
  level: number | string;
  classId: number;
  isMe?: boolean;
  realm: number;
}

interface LfgJoinRequest {
  id: string;
  isPending: boolean;
  isAccepted: boolean;
  character?: LfgCharacter;
}

interface LfgRole {
  dbRole: {
    id: string;
    role: string;
    countNeeded: number;
  };
  joinRequests?: LfgJoinRequest[];
}

interface LfgPosting {
  postingId: string;
  creatorCharacterId?: string;
  creatorName: string;
  activityType: string;
  groupingMode?: string;
  groupSize: string;
  objective: string;
  neededRoles?: LfgRole[];
  minLevel: number;
  maxLevel: number;
  realm: number;
  currentSize: number;
  isFull: boolean;
  isOnline: boolean;
  isOwnPosting?: boolean;
  autosplitCoins?: boolean;
  autosplitLoot?: boolean;
  pendingRequestCount?: number;
  formattedAge?: string;
  formattedTimeUntil?: string;
  startTime?: string;
  endTime?: string | null;
  notes?: string;
  discordName?: string;
  visibilityFlags?: number;
  /** "Friends", "Guild, Alliance"...; absent for public groups. */
  visibility?: string | null;
  groupMembers?: LfgCharacter[];
}

interface LfgResponse {
  success: boolean;
  postings?: LfgPosting[];
  error?: string;
}

interface LfgPendingApplication {
  request: LfgJoinRequest;
  role: LfgRole;
}

const REALM_NAMES: Record<number, string> = {
  1: "Albion",
  2: "Midgard",
  3: "Hibernia",
};

// Replace these paths when the final launcher-specific realm artwork is ready.
const REALM_ICON_PATHS: Record<number, string> = {
  1: "/client/realm/albion.webp",
  2: "/client/realm/midgard.webp",
  3: "/client/realm/hibernia.webp",
};

const REALM_FILTER_KEY = "bt.lfg.realmFilter";

function readRealmFilter(): number {
  try {
    const value = Number(window.localStorage.getItem(REALM_FILTER_KEY));
    return value >= 1 && value <= 3 ? value : 0;
  } catch {
    return 0;
  }
}

function getRealmName(realm: number): string {
  return REALM_NAMES[realm] || "Unknown realm";
}

function getRealmIconPath(realm: number): string | undefined {
  return REALM_ICON_PATHS[realm];
}

function formatLabel(value: string | undefined, fallback: string): string {
  if (!value) return fallback;
  if (value === "PvELeveling") return "PvE Leveling";

  return value
    .replace(/([a-z])([A-Z])/g, "$1 $2")
    .replace(/[_-]+/g, " ")
    .trim();
}

function formatGroupSize(groupSize: string | undefined): string {
  return groupSize?.replace(/-Man$/i, "") || "—";
}

function formatTimeUntilStart(startTime: string | undefined): string {
  if (!startTime) return "Starting now";

  const trimmedStartTime = startTime.trim();
  const hasTimezone = /(?:z|[+-]\d{2}:?\d{2})$/i.test(trimmedStartTime);
  const startDate = new Date(
    hasTimezone ? trimmedStartTime : `${trimmedStartTime}Z`,
  );

  if (Number.isNaN(startDate.getTime())) return "Starting now";

  const minutesUntil = Math.max(
    0,
    Math.ceil((startDate.getTime() - Date.now()) / 60000),
  );
  if (minutesUntil === 0) return "Starting now";

  const days = Math.floor(minutesUntil / 1440);
  const hours = Math.floor((minutesUntil % 1440) / 60);
  const minutes = minutesUntil % 60;
  const parts = [
    days ? `${days}d` : "",
    hours ? `${hours}h` : "",
    minutes ? `${minutes}m` : "",
  ].filter(Boolean);
  return `in ${parts.join(" ")}`;
}

function formatLocalStart(startTime: string | undefined): string {
  if (!startTime) return "";
  const trimmed = startTime.trim();
  const date = new Date(
    /(?:z|[+-]\d{2}:?\d{2})$/i.test(trimmed) ? trimmed : `${trimmed}Z`,
  );
  if (Number.isNaN(date.getTime())) return "";
  return date.toLocaleString([], {
    weekday: "short",
    day: "numeric",
    month: "short",
    hour: "2-digit",
    minute: "2-digit",
  });
}

function formatLocalEnd(endTime: string | null | undefined): string {
  if (!endTime) return "";
  const trimmed = endTime.trim();
  const date = new Date(
    /(?:z|[+-]\d{2}:?\d{2})$/i.test(trimmed) ? trimmed : `${trimmed}Z`,
  );
  if (Number.isNaN(date.getTime())) return "";
  return date.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
}

function getClassName(classId: number): string {
  return eCharacterClass[classId] || "Unknown class";
}

function getOpenRoles(posting: LfgPosting) {
  return (posting.neededRoles || [])
    .map((role) => {
      const acceptedCount = (role.joinRequests || []).filter(
        (request) => request.isAccepted,
      ).length;

      return {
        ...role,
        openSlots: Math.max(0, role.dbRole.countNeeded - acceptedCount),
      };
    })
    .filter((role) => role.openSlots > 0);
}

function getMyRequest(posting: LfgPosting): LfgJoinRequest | undefined {
  for (const role of posting.neededRoles || []) {
    const request = (role.joinRequests || []).find(
      (candidate) =>
        candidate.character?.isMe &&
        (candidate.isPending || candidate.isAccepted),
    );
    if (request) return request;
  }

  return undefined;
}

function getPendingApplications(posting: LfgPosting): LfgPendingApplication[] {
  const applications: LfgPendingApplication[] = [];

  for (const role of posting.neededRoles || []) {
    for (const request of role.joinRequests || []) {
      if (request.isPending && !request.isAccepted) {
        applications.push({ request, role });
      }
    }
  }

  return applications;
}

function getPendingApplicationCount(posting: LfgPosting): number {
  let requestCount = 0;

  for (const role of posting.neededRoles || []) {
    for (const request of role.joinRequests || []) {
      if (request.isPending && !request.isAccepted) requestCount += 1;
    }
  }

  return Math.max(0, posting.pendingRequestCount || 0, requestCount);
}

function getEligibleCharacters(
  posting: LfgPosting,
  characters: LfgCharacter[],
): LfgCharacter[] {
  if (!posting.realm) return characters;
  return characters.filter((character) => character.realm === posting.realm);
}

const ACTIVITY_VALUES: Record<string, number> = {
  RvR: 1,
  PvELeveling: 2,
  DragonRaid: 3,
  DarknessFalls: 4,
  Thidranki: 5,
  KeepSiege: 6,
  RelicRaid: 7,
  Questing: 8,
  Other: 9,
  ServerEvent: 10,
};

const ROLE_VALUES: Record<string, number> = {
  Any: 0,
  Heals: 1,
  Tank: 2,
  Melee: 3,
  Caster: 4,
  Speed: 5,
  Bomb: 6,
  AoE: 7,
  Stealth: 8,
  DPS: 9,
};

function getVisibilityFlags(posting: LfgPosting): number {
  if (typeof posting.visibilityFlags === "number")
    return posting.visibilityFlags;
  if (!posting.visibility) return 0;
  return posting.visibility.split(",").reduce((flags, value) => {
    const label = value.trim().toLowerCase();
    if (label === "friends") return flags | 1;
    if (label === "guild") return flags | 2;
    if (label === "alliance") return flags | 4;
    return flags;
  }, 0);
}

function getAcceptedRequestForMember(
  posting: LfgPosting,
  characterId: string,
): LfgJoinRequest | undefined {
  for (const role of posting.neededRoles || []) {
    const request = (role.joinRequests || []).find(
      (candidate) =>
        candidate.isAccepted && candidate.character?.id === characterId,
    );
    if (request) return request;
  }
  return undefined;
}

export default function LauncherLfgListings() {
  const { playerInfo } = usePlayerInfo();
  const [postings, setPostings] = React.useState<LfgPosting[]>([]);
  const [isLoading, setIsLoading] = React.useState(true);
  const [error, setError] = React.useState("");
  const [selectedPostingId, setSelectedPostingId] = React.useState("");
  const [joinFormOpen, setJoinFormOpen] = React.useState(false);
  const [selectedRoleId, setSelectedRoleId] = React.useState("");
  const [joinPlayer, setJoinPlayer] = React.useState<LfgPlayer>(emptyLfgPlayer);
  const [isJoining, setIsJoining] = React.useState(false);
  const [joinError, setJoinError] = React.useState("");
  const [joinNotice, setJoinNotice] = React.useState("");
  const [managingRequestId, setManagingRequestId] = React.useState("");
  const [manageError, setManageError] = React.useState("");
  const [manageNotice, setManageNotice] = React.useState("");
  const [createOpen, setCreateOpen] = React.useState(false);
  const [editingPosting, setEditingPosting] =
    React.useState<LauncherLfgEditPosting | null>(null);
  const [confirmDelete, setConfirmDelete] = React.useState(false);
  const [isDeleting, setIsDeleting] = React.useState(false);
  const [copiedDiscord, setCopiedDiscord] = React.useState(false);
  const mountedRef = React.useRef(false);

  const loadPostings = React.useCallback(async () => {
    try {
      const response = (await httpGet("lfg/active-postings")) as LfgResponse;
      if (!mountedRef.current) return;

      setPostings(response.success ? response.postings || [] : []);
      setError(
        response.success ? "" : response.error || "Unable to load listings.",
      );
    } catch {
      if (mountedRef.current) setError("Unable to load listings.");
    } finally {
      if (mountedRef.current) setIsLoading(false);
    }
  }, []);

  React.useEffect(() => {
    mountedRef.current = true;
    void loadPostings();
    const refreshTimer = window.setInterval(() => {
      void loadPostings();
    }, 30_000);

    return () => {
      mountedRef.current = false;
      window.clearInterval(refreshTimer);
    };
  }, [loadPostings]);

  const selectedPosting = postings.find(
    (posting) => posting.postingId === selectedPostingId,
  );
  const accountCharacters = (playerInfo?.allCharactersInfo ||
    []) as LfgCharacter[];
  const openRoles = selectedPosting ? getOpenRoles(selectedPosting) : [];
  const myRequest = selectedPosting ? getMyRequest(selectedPosting) : undefined;
  const pendingApplications = selectedPosting
    ? getPendingApplications(selectedPosting)
    : [];
  const [realmFilter, setRealmFilterState] = React.useState(readRealmFilter);
  const setRealmFilter = (realm: number) => {
    setRealmFilterState(realm);
    try {
      window.localStorage.setItem(REALM_FILTER_KEY, String(realm));
    } catch {
      // Filter still works for this session.
    }
  };
  const realmCounts = React.useMemo(() => {
    const counts: Record<number, number> = { 1: 0, 2: 0, 3: 0 };
    for (const posting of postings)
      counts[posting.realm] = (counts[posting.realm] || 0) + 1;
    return counts;
  }, [postings]);

  const prioritizedPostings = React.useMemo(() => {
    const attentionPostings: LfgPosting[] = [];
    const regularPostings: LfgPosting[] = [];

    for (const posting of postings) {
      if (realmFilter && posting.realm !== realmFilter) continue;
      const hasNewApplication =
        posting.isOwnPosting === true &&
        getPendingApplicationCount(posting) > 0;

      (hasNewApplication ? attentionPostings : regularPostings).push(posting);
    }

    return [...attentionPostings, ...regularPostings];
  }, [postings, realmFilter]);

  React.useEffect(() => {
    if (!selectedPosting) return;

    if (
      !selectedRoleId ||
      !openRoles.some((role) => role.dbRole.id === selectedRoleId)
    ) {
      setSelectedRoleId(openRoles[0]?.dbRole.id || "");
    }
  }, [openRoles, selectedPosting, selectedRoleId]);

  React.useEffect(() => {
    if (!selectedPostingId) return;

    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        setSelectedPostingId("");
        setJoinFormOpen(false);
      }
    };

    window.addEventListener("keydown", closeOnEscape);
    return () => window.removeEventListener("keydown", closeOnEscape);
  }, [selectedPostingId]);

  const openDetails = (posting: LfgPosting) => {
    const postingRoles = getOpenRoles(posting);
    const postingCharacters = getEligibleCharacters(posting, accountCharacters);

    setSelectedPostingId(posting.postingId);
    setJoinFormOpen(false);
    setConfirmDelete(false);
    setSelectedRoleId(postingRoles[0]?.dbRole.id || "");
    const suggestion = postingCharacters[0];
    setJoinPlayer(
      suggestion
        ? {
            name: suggestion.name,
            classId: suggestion.classId,
            level: Number(suggestion.level) || 0,
          }
        : emptyLfgPlayer,
    );
    setJoinError("");
    setJoinNotice("");
    setManageError("");
    setManageNotice("");
  };

  const closeDetails = () => {
    setSelectedPostingId("");
    setConfirmDelete(false);
    setJoinFormOpen(false);
    setJoinError("");
    setJoinNotice("");
    setManageError("");
    setManageNotice("");
  };

  const handleJoin = async () => {
    if (!selectedPosting || !selectedRoleId) return;
    const problem = lfgPlayerProblem(joinPlayer);
    if (problem) {
      setJoinError(problem);
      return;
    }

    setIsJoining(true);
    setJoinError("");
    setJoinNotice("");

    try {
      const response = (await httpPost("/lfg/planner", {
        action: "apply",
        postingId: selectedPosting.postingId,
        roleId: selectedRoleId,
        ...lfgPlayerCommand(joinPlayer),
      })) as { success?: boolean; message?: string; error?: string };

      if (response.success) {
        setJoinFormOpen(false);
        setJoinNotice(response.message || "Your request to join was sent.");
        await loadPostings();
      } else {
        setJoinError(response.error || "Unable to join this group.");
      }
    } catch {
      setJoinError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setIsJoining(false);
    }
  };

  const handleManageRequest = async (
    requestId: string,
    action: "accept" | "reject",
  ) => {
    if (!selectedPosting?.isOwnPosting || managingRequestId) return;

    setManagingRequestId(requestId);
    setManageError("");
    setManageNotice("");

    try {
      const response = (await httpPost("/lfg/planner", {
        action,
        postingId: selectedPosting.postingId,
        requestId,
      })) as { success?: boolean; message?: string; error?: string };

      if (response.success) {
        setManageNotice(
          response.message ||
            (action === "accept"
              ? "Applicant accepted."
              : "Application denied."),
        );
        await loadPostings();
      } else {
        setManageError(response.error || "Unable to update this application.");
      }
    } catch {
      setManageError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setManagingRequestId("");
    }
  };

  const handleWithdrawRequest = async (requestId: string) => {
    if (!selectedPosting || managingRequestId) return;
    setManagingRequestId(requestId);
    setJoinError("");
    setJoinNotice("");
    try {
      const response = (await httpPost("/lfg/planner", {
        action: "withdraw",
        postingId: selectedPosting.postingId,
        requestId,
      })) as { success?: boolean; message?: string; error?: string };
      if (response.success) {
        setJoinFormOpen(false);
        setJoinNotice(response.message || "You left this group.");
        await loadPostings();
      } else {
        setJoinError(response.error || "Unable to leave this group.");
      }
    } catch {
      setJoinError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setManagingRequestId("");
    }
  };

  const openEdit = () => {
    if (!selectedPosting?.isOwnPosting) return;
    const leader = (selectedPosting.groupMembers || []).find(
      (member) => member.id === selectedPosting.creatorCharacterId,
    );
    setEditingPosting({
      postingId: selectedPosting.postingId,
      leader: {
        name: leader?.name || selectedPosting.creatorName,
        classId: leader?.classId || 1,
        level: Number(leader?.level) || selectedPosting.minLevel,
      },
      objective: selectedPosting.objective || "",
      activity: ACTIVITY_VALUES[selectedPosting.activityType] || 2,
      minLevel: selectedPosting.minLevel,
      maxLevel: selectedPosting.maxLevel,
      roles: (selectedPosting.neededRoles || []).map((role) => ({
        id: role.dbRole.id,
        role: ROLE_VALUES[role.dbRole.role] ?? 0,
        countNeeded: role.dbRole.countNeeded,
      })),
      startTime: selectedPosting.startTime,
      endTime: selectedPosting.endTime,
      notes: selectedPosting.notes || "",
      discordName: selectedPosting.discordName || "",
      visibility: getVisibilityFlags(selectedPosting),
    });
    setCreateOpen(true);
    setManageError("");
  };

  const handleDelete = async () => {
    if (!selectedPosting?.isOwnPosting || isDeleting) return;

    setIsDeleting(true);
    setManageError("");
    try {
      const response = (await httpPost("/lfg/planner", {
        action: "cancel",
        postingId: selectedPosting.postingId,
      })) as { success?: boolean; error?: string };

      if (response.success) {
        closeDetails();
        await loadPostings();
      } else {
        setConfirmDelete(false);
        setManageError(response.error || "Unable to delete this group.");
      }
    } catch {
      setConfirmDelete(false);
      setManageError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setIsDeleting(false);
    }
  };

  return (
    <section
      className="li-lfg-listings"
      aria-label="Looking For Group listings"
    >
      <header className="li-lfg-listings-header">
        <div>
          <span className="li-home-eyebrow">Find your next group</span>
          <h2>Looking For Group</h2>
        </div>
        <div className="li-lfg-listings-header-side">
          <span className="li-lfg-listings-count">
            {postings.length} active{" "}
            {postings.length === 1 ? "listing" : "listings"}
          </span>
          <button
            type="button"
            className="li-lfg-create-btn"
            onClick={() => setCreateOpen(true)}
          >
            + Create group
          </button>
        </div>
      </header>

      <div
        className="li-lfg-realm-filter"
        role="tablist"
        aria-label="Filter by realm"
      >
        {[0, 1, 2, 3].map((realm) => {
          const count = realm ? realmCounts[realm] || 0 : postings.length;
          const icon = realm ? getRealmIconPath(realm) : undefined;
          return (
            <button
              type="button"
              role="tab"
              key={realm}
              aria-selected={realmFilter === realm}
              className={`li-lfg-realm-tab li-lfg-realm-tab--${realm}${realmFilter === realm ? " is-active" : ""}`}
              onClick={() => setRealmFilter(realm)}
            >
              {icon && <img src={icon} alt="" draggable={false} />}
              <span>{realm ? getRealmName(realm) : "All realms"}</span>
              <em>{count}</em>
            </button>
          );
        })}
      </div>

      <div className="li-lfg-listings-body">
        {isLoading ? (
          <div className="li-lfg-listings-empty">
            Loading active listings...
          </div>
        ) : error ? (
          <div className="li-lfg-listings-empty li-lfg-listings-empty-error">
            {error}
          </div>
        ) : postings.length === 0 ? (
          <div className="li-lfg-listings-empty">
            <p>No active group listings right now.</p>
            <button
              type="button"
              className="li-lfg-create-btn"
              onClick={() => setCreateOpen(true)}
            >
              Start one
            </button>
          </div>
        ) : prioritizedPostings.length === 0 ? (
          <div className="li-lfg-listings-empty">
            <p>No {getRealmName(realmFilter)} groups right now.</p>
            <button
              type="button"
              className="li-lfg-create-btn"
              onClick={() => setRealmFilter(0)}
            >
              Show all realms
            </button>
          </div>
        ) : (
          prioritizedPostings.map((posting) => {
            const realmIconPath = getRealmIconPath(posting.realm);
            const pendingApplicationCount = getPendingApplicationCount(posting);
            const hasNewApplication =
              posting.isOwnPosting === true && pendingApplicationCount > 0;
            const applicationLabel =
              pendingApplicationCount === 1
                ? "New application"
                : `${pendingApplicationCount} new applications`;

            return (
              <div className="li-lfg-listing-shell" key={posting.postingId}>
                <article
                  className={`li-lfg-listing${hasNewApplication ? " li-lfg-listing--needs-attention" : ""}`}
                  role="button"
                  tabIndex={0}
                  aria-label={`View ${posting.objective || "group"} details${hasNewApplication ? `. ${applicationLabel}` : ""}`}
                  onClick={() => openDetails(posting)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault();
                      openDetails(posting);
                    }
                  }}
                >
                  <div
                    className="li-lfg-listing-realm"
                    aria-label={getRealmName(posting.realm)}
                  >
                    {realmIconPath ? (
                      <img
                        src={realmIconPath}
                        alt=""
                        className="li-lfg-listing-realm-icon"
                        draggable={false}
                      />
                    ) : (
                      <span aria-hidden="true">?</span>
                    )}
                  </div>
                  <div className="li-lfg-listing-main">
                    {hasNewApplication && (
                      <span className="li-lfg-listing-alert">
                        <span
                          className="li-lfg-listing-alert-dot"
                          aria-hidden="true"
                        />
                        {applicationLabel}
                      </span>
                    )}
                    <div className="li-lfg-listing-details">
                      <span className="li-lfg-listing-leader">
                        {posting.creatorName}
                        <span className="li-lfg-listing-leader-label">
                          (Leader)
                        </span>
                      </span>
                      <span>
                        <em>Level Range</em>
                        {posting.minLevel}-{posting.maxLevel}
                      </span>
                      {posting.visibility && (
                        <span>
                          <em>Visible to</em>
                          {posting.visibility}
                        </span>
                      )}
                    </div>
                    <h3>{posting.objective || "Looking for group"}</h3>
                  </div>
                  <div className="li-lfg-listing-meta">
                    <div className="li-lfg-listing-time">
                      <small title={formatLocalStart(posting.startTime)}>
                        {formatTimeUntilStart(posting.startTime)}
                      </small>
                    </div>
                    <div className="li-lfg-listing-stat">
                      <span>Slots</span>
                      <strong>
                        {posting.currentSize || 0}/
                        {formatGroupSize(posting.groupSize)}
                      </strong>
                    </div>
                  </div>
                  <span className="li-lfg-listing-chevron" aria-hidden="true">
                    ›
                  </span>
                </article>
              </div>
            );
          })
        )}
      </div>

      {selectedPosting && (
        <div
          className="launcher-modal-overlay li-lfg-modal-overlay fixed inset-0 flex items-center justify-center p-5"
          onClick={closeDetails}
        >
          <div
            className="li-lfg-modal li-lfg-modal-wide"
            role="dialog"
            aria-modal="true"
            aria-labelledby="lfg-detail-title"
            onClick={(event) => event.stopPropagation()}
          >
            <header className="li-lfg-modal-header">
              <div className="li-lfg-modal-realm-mark">
                {getRealmIconPath(selectedPosting.realm) ? (
                  <img
                    src={getRealmIconPath(selectedPosting.realm)}
                    alt={getRealmName(selectedPosting.realm)}
                    draggable={false}
                  />
                ) : (
                  <span aria-hidden="true">?</span>
                )}
              </div>
              <div className="li-lfg-modal-header-copy">
                <span className="li-lfg-modal-eyebrow">
                  {formatLabel(selectedPosting.activityType, "Group")}
                  {selectedPosting.visibility &&
                    ` · ${selectedPosting.visibility} only`}
                </span>
                <h2 id="lfg-detail-title">
                  {selectedPosting.objective || "Looking for group"}
                </h2>
                <div className="li-lfg-modal-leader">
                  <div className="li-lfg-modal-meta-row">
                    <div className="li-lfg-modal-meta-item">
                      <span className="li-lfg-modal-meta-label">
                        Level range
                      </span>
                      <strong className="li-lfg-modal-meta-value">
                        {selectedPosting.minLevel}-{selectedPosting.maxLevel}
                      </strong>
                    </div>
                    <div className="li-lfg-modal-meta-item">
                      <span className="li-lfg-modal-meta-label">Slots</span>
                      <strong className="li-lfg-modal-meta-value">
                        {selectedPosting.currentSize || 0}/
                        {formatGroupSize(selectedPosting.groupSize)}
                      </strong>
                    </div>
                  </div>
                  <div className="li-lfg-modal-meta-row li-lfg-modal-meta-row-secondary">
                    <div className="li-lfg-modal-meta-item">
                      <span className="li-lfg-modal-meta-label">
                        Start Time
                      </span>
                      <strong className="li-lfg-modal-meta-value">
                        {formatTimeUntilStart(selectedPosting.startTime)}
                        {formatLocalStart(selectedPosting.startTime) && (
                          <span className="li-lfg-modal-meta-sub">
                            {" · "}
                            {formatLocalStart(selectedPosting.startTime)}
                            {formatLocalEnd(selectedPosting.endTime) &&
                              ` – ${formatLocalEnd(selectedPosting.endTime)}`}
                          </span>
                        )}
                      </strong>
                    </div>
                    <div className="li-lfg-modal-meta-item">
                      <span className="li-lfg-modal-meta-label">
                        Availability
                      </span>
                      <strong className="li-lfg-modal-meta-value">
                        {selectedPosting.isFull ? "Full" : "Open"}
                      </strong>
                    </div>
                  </div>
                </div>
              </div>
              <button
                type="button"
                className="li-lfg-modal-close"
                onClick={closeDetails}
                aria-label="Close group details"
              >
                ×
              </button>
            </header>

            <div className="li-lfg-modal-body">
              {(selectedPosting.notes || selectedPosting.discordName) && (
                <section className="li-lfg-about">
                  {selectedPosting.notes && (
                    <p className="li-lfg-notes">{selectedPosting.notes}</p>
                  )}
                  {selectedPosting.discordName && (
                    <div className="li-lfg-contact">
                      <span>Leader on Discord</span>
                      <strong>@{selectedPosting.discordName}</strong>
                      <button
                        type="button"
                        className="li-lfg-secondary-btn"
                        onClick={() => {
                          void navigator.clipboard
                            ?.writeText(selectedPosting.discordName || "")
                            .then(() => {
                              setCopiedDiscord(true);
                              window.setTimeout(
                                () => setCopiedDiscord(false),
                                1500,
                              );
                            })
                            .catch(() => undefined);
                        }}
                      >
                        {copiedDiscord ? "Copied" : "Copy"}
                      </button>
                    </div>
                  )}
                </section>
              )}
              <div className="li-lfg-detail-grid li-lfg-detail-grid-single">
                <section className="li-lfg-detail-section">
                  <div
                    className="li-lfg-member-list li-lfg-member-table"
                    role="table"
                  >
                    {(selectedPosting.groupMembers || []).length > 0 ? (
                      <>
                        <div
                          className="li-lfg-member-row li-lfg-member-row-header"
                          role="row"
                        >
                          <span>Player</span>
                          <span>Level</span>
                          <span>Class</span>
                        </div>
                        {(selectedPosting.groupMembers || []).map((member) => {
                          const acceptedRequest = getAcceptedRequestForMember(
                            selectedPosting,
                            member.id,
                          );
                          const isLeader =
                            member.id === selectedPosting.creatorCharacterId;
                          return (
                            <div
                              className="li-lfg-member li-lfg-member-row"
                              key={member.id}
                              role="row"
                            >
                              <strong>
                                {member.name}
                                {isLeader && (
                                  <span className="li-lfg-leader-label">
                                    (Leader)
                                  </span>
                                )}
                              </strong>
                              <span>{member.level}</span>
                              <span>{getClassName(member.classId)}</span>
                              {selectedPosting.isOwnPosting &&
                              !isLeader &&
                              acceptedRequest ? (
                                <button
                                  type="button"
                                  className="li-lfg-secondary-btn li-lfg-danger-btn"
                                  disabled={
                                    managingRequestId === acceptedRequest.id
                                  }
                                  onClick={() =>
                                    void handleManageRequest(
                                      acceptedRequest.id,
                                      "reject",
                                    )
                                  }
                                >
                                  {managingRequestId === acceptedRequest.id
                                    ? "Kicking..."
                                    : "Kick"}
                                </button>
                              ) : null}
                            </div>
                          );
                        })}
                      </>
                    ) : (
                      <div className="li-lfg-detail-muted">
                        No players have joined yet.
                      </div>
                    )}
                  </div>
                </section>
              </div>

              {selectedPosting.isOwnPosting && (
                <section className="li-lfg-applications">
                  <div className="li-lfg-applications-header">
                    <div>
                      <span className="li-lfg-section-eyebrow">
                        Applications
                      </span>
                      <h3>Pending applicants</h3>
                    </div>
                    <span className="li-lfg-application-count">
                      {pendingApplications.length}
                    </span>
                  </div>

                  {pendingApplications.length > 0 ? (
                    <div className="li-lfg-application-list">
                      {pendingApplications.map(({ request, role }) => {
                        const applicant = request.character;
                        const isManaging = managingRequestId === request.id;

                        return (
                          <div className="li-lfg-application" key={request.id}>
                            <div className="li-lfg-application-copy">
                              <strong>
                                {applicant?.name || "Unknown character"}
                              </strong>
                              <span>
                                {applicant
                                  ? `Level ${applicant.level} · ${getClassName(applicant.classId)}`
                                  : "Character details unavailable"}
                                {` · ${formatLabel(role.dbRole.role, "Any role")}`}
                              </span>
                            </div>
                            <div className="li-lfg-application-actions">
                              <button
                                type="button"
                                className="li-lfg-application-action li-lfg-application-accept"
                                disabled={Boolean(managingRequestId)}
                                aria-label="Accept application"
                                title="Accept application"
                                aria-busy={isManaging}
                                onClick={() =>
                                  void handleManageRequest(request.id, "accept")
                                }
                              >
                                <svg
                                  viewBox="0 0 24 24"
                                  aria-hidden="true"
                                  focusable="false"
                                >
                                  <path d="m5 12 4 4L19 6" />
                                </svg>
                              </button>
                              <button
                                type="button"
                                className="li-lfg-application-action li-lfg-application-deny"
                                disabled={Boolean(managingRequestId)}
                                aria-label="Deny application"
                                title="Deny application"
                                aria-busy={isManaging}
                                onClick={() =>
                                  void handleManageRequest(request.id, "reject")
                                }
                              >
                                <svg
                                  viewBox="0 0 24 24"
                                  aria-hidden="true"
                                  focusable="false"
                                >
                                  <path d="M6 6 18 18M18 6 6 18" />
                                </svg>
                              </button>
                            </div>
                          </div>
                        );
                      })}
                    </div>
                  ) : (
                    <div className="li-lfg-detail-muted">
                      No pending applications.
                    </div>
                  )}
                </section>
              )}

              {(selectedPosting.isOwnPosting || myRequest?.isAccepted) && (
                <LfgGroupChat postingId={selectedPosting.postingId} />
              )}

              {manageError && (
                <div
                  className="li-lfg-feedback li-lfg-feedback-error"
                  role="alert"
                >
                  {manageError}
                </div>
              )}
              {manageNotice && (
                <div className="li-lfg-feedback" role="status">
                  {manageNotice}
                </div>
              )}

              {joinFormOpen && !myRequest && (
                <div className="li-lfg-join-form">
                  <div>
                    <span className="li-lfg-section-eyebrow">
                      Join this group
                    </span>
                    <h3>Your character</h3>
                  </div>
                  <LfgPlayerFields
                    idPrefix="lfg-join"
                    realm={selectedPosting.realm || undefined}
                    value={joinPlayer}
                    onChange={(next) => {
                      setJoinPlayer(next);
                      setJoinError("");
                    }}
                    known={accountCharacters.map((character) => ({
                      name: character.name,
                      classId: character.classId,
                      level: Number(character.level) || 0,
                      realm: character.realm,
                    }))}
                  />
                </div>
              )}

              {joinError && (
                <div
                  className="li-lfg-feedback li-lfg-feedback-error"
                  role="alert"
                >
                  {joinError}
                </div>
              )}
              {joinNotice && (
                <div className="li-lfg-feedback" role="status">
                  {joinNotice}
                </div>
              )}
            </div>

            {selectedPosting.isOwnPosting && (
              <footer className="li-lfg-modal-footer">
                {confirmDelete ? (
                  <div className="li-lfg-delete-confirm" role="alertdialog">
                    <span>
                      Delete this group? Anyone who applied will be told it was
                      cancelled.
                    </span>
                    <div className="li-lfg-modal-actions">
                      <button
                        type="button"
                        className="li-lfg-secondary-btn"
                        disabled={isDeleting}
                        onClick={() => setConfirmDelete(false)}
                      >
                        Keep group
                      </button>
                      <button
                        type="button"
                        className="li-lfg-primary-btn li-lfg-danger-btn"
                        disabled={isDeleting}
                        autoFocus
                        onClick={() => void handleDelete()}
                      >
                        {isDeleting ? "Deleting…" : "Delete group"}
                      </button>
                    </div>
                  </div>
                ) : (
                  <div className="li-lfg-modal-actions">
                    <button
                      type="button"
                      className="li-lfg-secondary-btn"
                      onClick={openEdit}
                    >
                      Edit group
                    </button>
                    <button
                      type="button"
                      className="li-lfg-secondary-btn li-lfg-danger-btn"
                      onClick={() => setConfirmDelete(true)}
                    >
                      Delete group
                    </button>
                  </div>
                )}
              </footer>
            )}

            {!selectedPosting.isOwnPosting && (
              <footer className="li-lfg-modal-footer">
                <div className="li-lfg-modal-actions">
                  {myRequest ? (
                    <button
                      type="button"
                      className="li-lfg-primary-btn li-lfg-danger-btn"
                      disabled={managingRequestId === myRequest.id}
                      onClick={() => void handleWithdrawRequest(myRequest.id)}
                    >
                      {managingRequestId === myRequest.id
                        ? "Leaving..."
                        : myRequest.isAccepted
                          ? "Leave group"
                          : "Cancel request"}
                    </button>
                  ) : (
                    <button
                      type="button"
                      className="li-lfg-primary-btn"
                      disabled={
                        isJoining ||
                        selectedPosting.isFull ||
                        openRoles.length === 0 ||
                        (joinFormOpen &&
                          (!selectedRoleId ||
                            Boolean(lfgPlayerProblem(joinPlayer))))
                      }
                      onClick={() => {
                        if (!joinFormOpen) {
                          setJoinFormOpen(true);
                          return;
                        }
                        void handleJoin();
                      }}
                    >
                      {isJoining
                        ? "Sending..."
                        : selectedPosting.isFull
                          ? "Full"
                          : openRoles.length === 0
                            ? "No open roles"
                            : joinFormOpen
                              ? "Send join request"
                              : "Join"}
                    </button>
                  )}
                </div>
              </footer>
            )}
          </div>
        </div>
      )}
      {createOpen && (
        <LauncherLfgCreate
          editingPosting={editingPosting || undefined}
          onClose={() => {
            setCreateOpen(false);
            setEditingPosting(null);
          }}
          onCreated={() => void loadPostings()}
        />
      )}
    </section>
  );
}
