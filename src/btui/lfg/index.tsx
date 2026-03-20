import { useState, useEffect } from "react";
import { useSearchParams } from "react-router-dom";
import Tooltip from "rc-tooltip";
import "./../shared.css";
import "./../components/tooltip.css";
import DAoCButton from "../components/DAoCButton";
import "react-toastify/dist/ReactToastify.css";
import { PlayerInfo } from "../api/player";
import { httpGet, httpPost } from "../../http/http";
import { useQuery } from "@tanstack/react-query";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { getRealmName } from "../../util";
import LFGForm, {
  eLFGActivityType,
  eLFGClassRole,
  CreateLFGPostingDto,
} from "./LFGForm";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import GroupPage from "./GroupPage";

export interface PendingRequest {
  id: string;
  character: ActivePostingCharacter;
  role: string;
}

export interface ActivePosting {
  postingId: string;
  creatorCharacterId: string;
  creatorName: string;
  activityType: string;
  groupSize: string;
  objective: string;
  neededRoles: ActivePostingNeededRole[];
  minLevel: number;
  maxLevel: number;
  autosplitCoins: boolean;
  autosplitLoot: boolean;
  createdAt: string;
  expiresAt: string;
  startTime?: string;
  realm: number;
  currentSize: number;
  isFull: boolean;
  isOnline: boolean;
  ageInMinutes: number;
  minutesUntilExpiration: number;
  formattedAge: string;
  formattedTimeUntil: string;
  ageColor: string;
  pendingRequestCount: number;
  groupMembers: ActivePostingCharacter[];
  isOwnPosting?: boolean;
}
export interface ActivePostingNeededRole {
  dbRole: DBRole;
  joinRequests: ActivePostingNeededRoleJoinRequest[];
}
export interface ActivePostingNeededRoleJoinRequest {
  id: string;
  isPending: boolean;
  isAccepted: boolean;
  character: ActivePostingCharacter;
}
export interface ActivePostingCharacter {
  id: string;
  name: string;
  level: string;
  classId: number;
  isMe: boolean;
  realm: number;
}
export interface DBRole {
  id: string;
  postingId: string;
  role: keyof typeof eLFGClassRole;
  countNeeded: number;
}
export interface ActivePostingsResponse {
  success: boolean;
  count: number;
  realm: number;
  postings: ActivePosting[];
  error?: string;
}

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

function LFGWindow({ playerInfo, authStatus }: Props) {
  const [searchParams, setSearchParams] = useSearchParams();
  const [showForm, setShowForm] = useState<boolean>(false);
  const [viewMode, setViewMode] = useState<"search" | "group">("search");
  const [selectedPostingId, setSelectedPostingId] = useState<string>(
    searchParams.get("posting") || "",
  );

  const [formData, setFormData] = useState<CreateLFGPostingDto>({
    activityType: eLFGActivityType.RvR,
    objective: "",
    neededRoles: [],
    minLevel: 1,
    maxLevel: 50,
    autosplitCoins: true,
    autosplitLoot: true,
    enrollInAutogroup: false,
  });
  const [error, setError] = useState<string>("");
  const [isSubmitting, setIsSubmitting] = useState<boolean>(false);
  const [managingRequest, setManagingRequest] = useState<string | null>(null);
  const [requestingRole, setRequestingRole] =
    useState<ActivePostingNeededRole | null>(null);
  const [showCharacterModal, setShowCharacterModal] = useState<boolean>(false);
  const [selectedRoleForRequest, setSelectedRoleForRequest] =
    useState<ActivePostingNeededRole | null>(null);

  const [showTransferModal, setShowTransferModal] = useState<boolean>(false);
  const [transferSearchQuery, setTransferSearchQuery] = useState<string>("");
  const [transferSearchResults, setTransferSearchResults] = useState<any[]>([]);
  const [isSearchingTransfer, setIsSearchingTransfer] =
    useState<boolean>(false);
  const [isTransferring, setIsTransferring] = useState<boolean>(false);

  const [activeMemberMenuId, setActiveMemberMenuId] = useState<string | null>(
    null,
  );
  const [isRemovingMember, setIsRemovingMember] = useState<boolean>(false);

  const [showEditModal, setShowEditModal] = useState<boolean>(false);
  const [isUpdating, setIsUpdating] = useState<boolean>(false);

  useEffect(() => {
    const handleClickOutside = () => setActiveMemberMenuId(null);
    if (activeMemberMenuId) {
      document.addEventListener("click", handleClickOutside);
    }
    return () => {
      document.removeEventListener("click", handleClickOutside);
    };
  }, [activeMemberMenuId]);

  // Sync URL with selected posting
  useEffect(() => {
    if (selectedPostingId) {
      setSearchParams({ posting: selectedPostingId }, { replace: true });
    } else {
      setSearchParams({}, { replace: true });
    }
  }, [selectedPostingId, setSearchParams]);

  // Fetch active postings
  const fetchActivePostings = async (): Promise<ActivePostingsResponse> => {
    if (!playerInfo) {
      return {
        success: false,
        count: 0,
        realm: 0,
        postings: [],
      };
    }

    try {
      const response: any = await httpGet(`lfg/active-postings`);

      console.log("[LFG] Active postings response", response);
      return response;
    } catch (err) {
      console.error("[LFG] Error fetching active postings", err);
      return {
        success: false,
        count: 0,
        realm: 0,
        postings: [],
      };
    }
  };

  const {
    data: activePostings,
    refetch: refetchPostings,
    isLoading,
  } = useQuery({
    queryKey: ["lfg-active-postings"],
    queryFn: fetchActivePostings,
    enabled: authStatus === AuthStatus.Valid,
    refetchInterval: 30000, // Refetch every 30 seconds
    staleTime: 15000,
  });
  console.log("activePostings", activePostings);

  const selectedPosting = activePostings?.postings.find(
    (p) => p.postingId === selectedPostingId,
  );

  const handleSubmit = async () => {
    if (!formData.characterId) {
      setError("Please select a character");
      return;
    }
    const validRoles = formData.neededRoles.filter(
      (role) => role.countNeeded > 0,
    );
    if (!validRoles.length) {
      setError("Please select at least one role");
      return;
    }

    console.log("formData", formData);
    // Validate startTime if provided
    if (formData.startTime) {
      const startDate = new Date(formData.startTime);
      const now = new Date();
      const oneYearFromNow = new Date();
      oneYearFromNow.setFullYear(oneYearFromNow.getFullYear() + 1);

      if (startDate < now) {
        setError("Start time cannot be in the past");
        return;
      }

      if (startDate > oneYearFromNow) {
        setError("Start time cannot be more than a year in the future");
        return;
      }
    }

    setError("");
    setIsSubmitting(true);

    try {
      const response: any = await httpPost(`lfg/create-posting`, formData);

      if (response.success) {
        console.log("[LFG] Posting created successfully", response.posting);
        setShowForm(false);
        // Reset form
        setFormData({
          activityType: eLFGActivityType.RvR,
          objective: "",
          neededRoles: [],
          minLevel: 1,
          maxLevel: 50,
          autosplitCoins: true,
          autosplitLoot: true,
          enrollInAutogroup: false,
        });
        // Refetch postings to show the new one
        refetchPostings();
      } else {
        setError(response.error || "Failed to create posting");
      }
    } catch (err) {
      console.error("[LFG] Error creating posting", err);
      setError("Failed to create posting. Please try again.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleManageRequest = async (
    postingId: string,
    requestId: string,
    action: "accept" | "reject",
  ) => {
    setManagingRequest(requestId);
    try {
      const response: any = await httpPost(`lfg/manage-request`, {
        postingId,
        requestId,
        action,
      });

      if (response.success) {
        // Refetch postings to get updated data
        await refetchPostings();
      } else {
        console.error("[LFG] Failed to manage request", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error managing request", err);
    } finally {
      setManagingRequest(null);
    }
  };

  const handleWithdrawRequest = async (
    postingId: string,
    requestId: string,
  ) => {
    setManagingRequest(requestId);
    try {
      const response: any = await httpPost(`lfg/withdraw-request`, {
        postingId,
        requestId,
      });

      if (response.success) {
        // Refetch postings to get updated data
        await refetchPostings();
      } else {
        console.error("[LFG] Failed to withdraw request", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error withdrawing request", err);
    } finally {
      setManagingRequest(null);
    }
  };

  const handleRequestToJoin = async (
    postingId: string,
    role: ActivePostingNeededRole,
    characterId: string,
  ) => {
    setRequestingRole(role);
    setShowCharacterModal(false);
    try {
      const response: any = await httpPost(`lfg/request-to-join-role`, {
        postingId,
        roleId: role.dbRole.id,
        characterId,
      });

      if (response.success) {
        console.log("[LFG] Request sent successfully");
        // Refetch postings to get updated data
        await refetchPostings();
      } else {
        console.error("[LFG] Failed to send request", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error sending request", err);
    } finally {
      setRequestingRole(null);
    }
  };

  const handleSearchTransfer = async () => {
    if (transferSearchQuery.length < 3) return;
    setIsSearchingTransfer(true);
    try {
      const response: any = await httpGet(
        `lfg/search-character?name=${transferSearchQuery}`,
      );
      if (response.success) {
        setTransferSearchResults(response.results);
      } else {
        setTransferSearchResults([]);
      }
    } catch (err) {
      console.error("[LFG] Error searching character", err);
      setTransferSearchResults([]);
    } finally {
      setIsSearchingTransfer(false);
    }
  };

  const handleTransferOwnership = async (newOwnerId: string) => {
    if (!selectedPosting) return;
    setIsTransferring(true);
    try {
      const response: any = await httpPost(`lfg/transfer-ownership`, {
        postingId: selectedPosting.postingId,
        newOwnerCharacterId: newOwnerId,
      });

      if (response.success) {
        setShowTransferModal(false);
        setSelectedPostingId(""); // Deselect as we are no longer owner (or just refresh)
        refetchPostings();
      } else {
        console.error("[LFG] Failed to transfer ownership", response.error);
        // Maybe show error toast/alert
      }
    } catch (err) {
      console.error("[LFG] Error transferring ownership", err);
    } finally {
      setIsTransferring(false);
    }
  };

  const handleRemoveMember = async (characterId: string) => {
    if (!selectedPosting) return;
    setIsRemovingMember(true);
    try {
      const response: any = await httpPost(`lfg/remove-member`, {
        postingId: selectedPosting.postingId,
        characterId: characterId,
      });

      if (response.success) {
        setActiveMemberMenuId(null);
        refetchPostings();
      } else {
        console.error("[LFG] Failed to remove member", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error removing member", err);
    } finally {
      setIsRemovingMember(false);
    }
  };

  const handleUpdatePosting = async () => {
    setError("");
    setIsUpdating(true);

    try {
      const response: any = await httpPost(`lfg/update-posting`, {
        ...formData,
        postingId: selectedPosting?.postingId,
      });

      if (response.success) {
        console.log("[LFG] Posting updated successfully");
        setShowEditModal(false);
        // Refetch postings to show the new one
        refetchPostings();
      } else {
        setError(response.error || "Failed to update posting");
      }
    } catch (err) {
      console.error("[LFG] Error updating posting", err);
      setError("Failed to update posting. Please try again.");
    } finally {
      setIsUpdating(false);
    }
  };

  const openEditModal = () => {
    if (!selectedPosting) return;

    // Pre-fill form data from selected posting
    setFormData({
      activityType:
        eLFGActivityType[
          selectedPosting.activityType as keyof typeof eLFGActivityType
        ] || eLFGActivityType.RvR,
      objective: selectedPosting.objective,
      neededRoles: selectedPosting.neededRoles.map((r) => ({
        id: r.dbRole.id,
        role: r.dbRole.role,
        countNeeded: r.dbRole.countNeeded,
      })),
      minLevel: selectedPosting.minLevel,
      maxLevel: selectedPosting.maxLevel,
      autosplitCoins: selectedPosting.autosplitCoins,
      autosplitLoot: selectedPosting.autosplitLoot,
      enrollInAutogroup: false, // Not stored in posting currently, default to false
    });

    setShowEditModal(true);
  };

  const openCharacterSelectionModal = (role: ActivePostingNeededRole) => {
    setSelectedRoleForRequest(role);
    setShowCharacterModal(true);
  };

  //if (!playerInfo) return <div></div>;

  const getAgeColorClass = (color: string) => {
    switch (color.toLowerCase()) {
      case "green":
        return "text-green-500";
      case "yellow":
        return "text-yellow-500";
      case "red":
        return "text-red-500";
      default:
        return "text-white";
    }
  };

  const getRoleLabel = (role: keyof typeof eLFGClassRole) => {
    switch (role) {
      case eLFGClassRole.Any:
        return "Any";
      case eLFGClassRole.Heals:
        return "Heals";
      case eLFGClassRole.Tank:
        return "Tank";
      case eLFGClassRole.Melee:
        return "Melee";
      case eLFGClassRole.Caster:
        return "Caster";
      case eLFGClassRole.Speed:
        return "Speed";
      case eLFGClassRole.Bomb:
        return "Bomb";
      case eLFGClassRole.AoE:
        return "AoE";
      case eLFGClassRole.Stealth:
        return "Stealth";
      case eLFGClassRole.DPS:
        return "DPS";
    }
    return "Unknown";
  };

  const formatStartTimeInUserLocale = (dateTime: string) => {
    const parsedDate = new Date(dateTime);
    if (Number.isNaN(parsedDate.getTime())) {
      return dateTime;
    }

    return parsedDate
      .toLocaleString(undefined, {
        hour: "2-digit",
        minute: "2-digit",
        hour12: false,
        weekday: "long",
        month: "long",
        day: "numeric",
      })
      .replace(",", " on");
  };

  const pendingRequests = selectedPosting?.neededRoles?.flatMap((role) =>
    role.joinRequests.filter((b) => b.isPending),
  );
  const myPendingRequests = selectedPosting?.neededRoles?.flatMap((role) =>
    role.joinRequests.filter((b) => b.isPending && b.character?.isMe),
  );

  const rolesWithPendingRequests = selectedPosting?.neededRoles?.filter(
    (role) => role.joinRequests.filter((b) => b.isPending).length > 0,
  );

  const calculatePostingAcceptedGroupSize = (posting: ActivePosting) => {
    let acceptedCount = 0;
    posting.neededRoles?.forEach((role) => {
      acceptedCount += role.joinRequests.filter((b) => b.isAccepted).length;
    });
    return acceptedCount;
  };
  const calculatePostingMaxSize = (posting: ActivePosting) => {
    let count = 0;
    posting.neededRoles?.forEach((role) => {
      count += role.dbRole.countNeeded;
    });
    return count;
  };
  return (
    <div className="w-full h-[710px] overflow-y-auto flex flex-col">
      <div
        data-tauri-drag-region
        className="flex justify-between items-center rounded-t-md p-2 sticky top-0"
      >
        <div className="flex items-center gap-2">
          {selectedPosting && (
            <button
              onClick={() => setSelectedPostingId("")}
              className="text-neutral-400 hover:text-white"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-5 h-5"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M15.75 19.5 8.25 12l7.5-7.5"
                />
              </svg>
            </button>
          )}
          <div className="text-lg font-bold ysabeauBold">Looking For Group</div>
        </div>
        <button
          onClick={() => refetchPostings()}
          className="text-xs text-neutral-400 hover:text-white"
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="w-4 h-4"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99"
            />
          </svg>
        </button>
      </div>

      {/* Navigation Tabs */}
      <div className="flex gap-4 px-4 border-b border-neutral-700 bg-neutral-800/50">
        <button
          onClick={() => setViewMode("search")}
          className={`py-2 px-1 text-sm font-medium border-b-2 transition-colors ${
            viewMode === "search"
              ? "border-blue-500 text-white"
              : "border-transparent text-neutral-400 hover:text-neutral-300"
          }`}
        >
          Find Group
        </button>
        <button
          onClick={() => setViewMode("group")}
          className={`py-2 px-1 text-sm font-medium border-b-2 transition-colors ${
            viewMode === "group"
              ? "border-blue-500 text-white"
              : "border-transparent text-neutral-400 hover:text-neutral-300"
          }`}
        >
          My Group
        </button>
      </div>

      {viewMode === "group" && (
        <GroupPage
          activePostings={activePostings}
          playerInfo={playerInfo}
          onJoin={(postingId) => {
            setSelectedPostingId(postingId);
            setViewMode("search");
          }}
        />
      )}

      {viewMode === "search" && showEditModal && (
        <div className="absolute inset-0 bg-neutral-900 z-20 flex flex-col">
          <div className="p-4 border-b border-neutral-700 flex justify-between items-center">
            <h2 className="text-lg font-bold">Edit Posting</h2>
            <button
              onClick={() => setShowEditModal(false)}
              className="text-neutral-400 hover:text-white"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-6 h-6"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M6 18 18 6M6 6l12 12"
                />
              </svg>
            </button>
          </div>
          <LFGForm
            formData={formData}
            setFormData={setFormData}
            error={error}
            setError={setError}
            isSubmitting={isUpdating}
            onSubmit={handleUpdatePosting}
            onCancel={() => setShowEditModal(false)}
            playerInfo={playerInfo}
          />
        </div>
      )}

      {viewMode === "search" && (
        <>
          {selectedPosting ? (
            <div className="flex-1 overflow-y-auto p-4">
              {/* Posting Detail View */}
              <div className="space-y-4">
                {/* Header */}
                <div className="bg-neutral-800 border border-neutral-600 rounded p-4">
                  <div className="flex justify-between items-start mb-2">
                    <div>
                      <div className="font-bold text-xl text-white">
                        {selectedPosting.creatorName}
                      </div>
                      <div className="text-sm text-neutral-400">
                        {selectedPosting.activityType} •{" "}
                        {selectedPosting.groupSize}
                      </div>
                    </div>
                    <div className="text-right">
                      <div className="text-lg font-bold">
                        {calculatePostingAcceptedGroupSize(selectedPosting)}/
                        {calculatePostingMaxSize(selectedPosting)}
                      </div>
                      <div
                        className={`text-xs ${getAgeColorClass(
                          selectedPosting.ageColor,
                        )}`}
                      >
                        {selectedPosting.formattedTimeUntil}
                      </div>
                    </div>
                  </div>

                  {selectedPosting.objective && (
                    <div className="text-sm text-neutral-300 mb-3 p-2 bg-neutral-900 rounded">
                      {selectedPosting.objective}
                    </div>
                  )}

                  <div className="grid grid-cols-2 gap-2 text-sm">
                    <div>
                      <span className="text-neutral-400">Level Range:</span>{" "}
                      {selectedPosting.minLevel}-{selectedPosting.maxLevel}
                    </div>
                    <div>
                      <span className="text-neutral-400">Realm:</span>{" "}
                      {getRealmName(selectedPosting.realm)}
                    </div>
                    {selectedPosting.startTime && (
                      <div className="col-span-2">
                        <span className="text-neutral-400">Start Time:</span>{" "}
                        <Tooltip
                          placement="top"
                          overlay={
                            <div className="bg-black p-1">
                              This is the time in your local timezone
                            </div>
                          }
                        >
                          <span>
                            {formatStartTimeInUserLocale(
                              selectedPosting.startTime,
                            )}
                          </span>
                        </Tooltip>
                      </div>
                    )}
                  </div>

                  <div className="mt-3">
                    <div className="text-xs text-neutral-400 mb-1">
                      Needed Roles:
                    </div>
                    <div className="flex flex-wrap gap-1">
                      {selectedPosting.neededRoles.map((role, idx) => (
                        <div
                          key={idx}
                          className="text-xs bg-neutral-700 px-2 py-1 rounded flex items-center gap-1"
                          title={getRoleLabel(role.dbRole.role)}
                        >
                          {role.dbRole.countNeeded > 1 && (
                            <span>{role.dbRole.countNeeded}x</span>
                          )}
                          <span>{role.dbRole.role}</span>
                        </div>
                      ))}
                    </div>
                  </div>

                  {selectedPosting.isOwnPosting && (
                    <div className="mt-4 pt-4 border-t border-neutral-700 flex gap-2">
                      <button
                        onClick={() => setShowTransferModal(true)}
                        className="flex-1 text-xs text-neutral-400 hover:text-white flex items-center justify-center gap-1 bg-neutral-900 py-2 rounded border border-neutral-700 hover:bg-neutral-800"
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="w-4 h-4"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M7.5 21 3 16.5m0 0L7.5 12M3 16.5h13.5m0-13.5L21 7.5m0 0L16.5 12M21 7.5H7.5"
                          />
                        </svg>
                        Transfer Ownership
                      </button>
                      <button
                        onClick={openEditModal}
                        className="flex-1 text-xs text-neutral-400 hover:text-white flex items-center justify-center gap-1 bg-neutral-900 py-2 rounded border border-neutral-700 hover:bg-neutral-800"
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="w-4 h-4"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="m16.862 4.487 1.687-1.688a1.875 1.875 0 1 1 2.652 2.652L10.582 16.07a4.5 4.5 0 0 1-1.897 1.13L6 18l.8-2.685a4.5 4.5 0 0 1 1.13-1.897l8.932-8.931Zm0 0L19.5 7.125M18 14v4.75A2.25 2.25 0 0 1 15.75 21H5.25A2.25 2.25 0 0 1 3 18.75V8.25A2.25 2.25 0 0 1 5.25 6H10"
                          />
                        </svg>
                        Edit Posting
                      </button>
                    </div>
                  )}
                </div>

                {/* Request to Join - Only show if not the creator */}
                {!selectedPosting.isOwnPosting && (
                  <div className="bg-neutral-800 border border-blue-600 rounded p-4">
                    <div className="text-sm font-bold mb-3">
                      Request to Join
                    </div>
                    <div className="text-xs text-neutral-400 mb-2">
                      Select a role to apply to, then select a character:
                    </div>
                    <div className="flex flex-wrap gap-2">
                      {selectedPosting.neededRoles.map((role, idx) => {
                        const isApplied = role.joinRequests.some(
                          (r) => r.character?.isMe && r.isPending,
                        );
                        const button = (
                          <button
                            key={idx}
                            onClick={() => openCharacterSelectionModal(role)}
                            disabled={requestingRole !== null || isApplied}
                            className="px-4 py-2 bg-blue-600 hover:bg-blue-700 rounded text-sm disabled:opacity-50 disabled:cursor-not-allowed"
                          >
                            {requestingRole?.dbRole.id === role.dbRole.id ? (
                              "Requesting..."
                            ) : (
                              <div className="flex items-center gap-2">
                                <span>Join as</span>
                                <span>{role.dbRole.role}</span>
                              </div>
                            )}
                          </button>
                        );

                        if (isApplied) {
                          return (
                            <Tooltip
                              key={idx}
                              placement="top"
                              overlay={
                                <div className="bg-black p-1">
                                  You have already applied for this role
                                </div>
                              }
                            >
                              {button}
                            </Tooltip>
                          );
                        }
                        return button;
                      })}
                    </div>
                  </div>
                )}

                {/* My Pending Requests */}
                {!selectedPosting.isOwnPosting &&
                  myPendingRequests &&
                  myPendingRequests.length > 0 && (
                    <div className="bg-neutral-800 border border-yellow-600 rounded p-4">
                      <div className="text-sm font-bold mb-3 text-yellow-500">
                        My Pending Requests
                      </div>
                      <div className="space-y-2">
                        {myPendingRequests.map((request, idx) => (
                          <div
                            key={idx}
                            className="bg-neutral-900 p-3 rounded flex justify-between items-center"
                          >
                            <div>
                              <div className="font-medium text-left">
                                {request.character?.name}
                              </div>
                              <div className="text-xs text-neutral-400">
                                Lvl {request.character?.level}{" "}
                                {eCharacterClass[request.character?.classId]} •
                              </div>
                            </div>
                            <div className="flex gap-2">
                              <button
                                onClick={() =>
                                  handleWithdrawRequest(
                                    selectedPosting.postingId,
                                    request.id,
                                  )
                                }
                                disabled={managingRequest === request.id}
                                className="px-3 py-1 bg-red-600 hover:bg-red-700 rounded text-sm disabled:opacity-50"
                              >
                                {managingRequest === request.id
                                  ? "..."
                                  : "Cancel"}
                              </button>
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>
                  )}

                {/* Group Members */}
                {selectedPosting.groupMembers.length > 0 && (
                  <div className="bg-neutral-800 border border-neutral-600 rounded p-4">
                    <div className="text-sm font-bold mb-3">
                      Group Members ({selectedPosting.groupMembers.length})
                    </div>
                    <div className="space-y-2">
                      {selectedPosting.groupMembers.map((member, idx) => (
                        <div
                          key={idx}
                          className="bg-neutral-900 p-2 rounded flex justify-between items-center relative"
                        >
                          <div className="text-left">
                            <div className="font-medium">{member.name}</div>
                            <div className="text-xs text-neutral-400">
                              {eCharacterClass[member.classId]}
                            </div>
                          </div>
                          <div className="flex items-center gap-2">
                            <div className="text-sm text-neutral-300">
                              Lvl {member.level}
                            </div>
                            {selectedPosting.isOwnPosting && !member.isMe && (
                              <div className="relative">
                                <button
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    setActiveMemberMenuId(
                                      activeMemberMenuId === member.id
                                        ? null
                                        : member.id,
                                    );
                                  }}
                                  className="text-neutral-400 hover:text-white p-1 rounded hover:bg-neutral-800"
                                >
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={1.5}
                                    stroke="currentColor"
                                    className="w-5 h-5"
                                  >
                                    <path
                                      strokeLinecap="round"
                                      strokeLinejoin="round"
                                      d="M12 6.75a.75.75 0 1 1 0-1.5.75.75 0 0 1 0 1.5ZM12 12.75a.75.75 0 1 1 0-1.5.75.75 0 0 1 0 1.5ZM12 18.75a.75.75 0 1 1 0-1.5.75.75 0 0 1 0 1.5Z"
                                    />
                                  </svg>
                                </button>

                                {activeMemberMenuId === member.id && (
                                  <div className="absolute right-0 top-full mt-1 w-40 bg-neutral-800 border border-neutral-600 rounded shadow-lg z-10">
                                    <button
                                      onClick={(e) => {
                                        e.stopPropagation();
                                        handleRemoveMember(member.id);
                                      }}
                                      disabled={isRemovingMember}
                                      className="w-full text-left px-4 py-2 text-sm text-red-400 hover:bg-neutral-700 hover:text-red-300 first:rounded-t last:rounded-b disabled:opacity-50"
                                    >
                                      {isRemovingMember
                                        ? "Removing..."
                                        : "Remove Member"}
                                    </button>
                                  </div>
                                )}
                              </div>
                            )}
                          </div>
                        </div>
                      ))}
                    </div>
                  </div>
                )}

                {/* Pending Requests */}
                {selectedPosting.isOwnPosting &&
                  rolesWithPendingRequests &&
                  rolesWithPendingRequests.length > 0 && (
                    <div className="bg-neutral-800 border border-yellow-600 rounded p-4">
                      <div className="text-sm font-bold mb-3 text-yellow-500">
                        Pending Applicants (
                        {rolesWithPendingRequests.reduce(
                          (acc, r) =>
                            acc +
                            r.joinRequests.filter((req) => req.isPending)
                              .length,
                          0,
                        )}
                        )
                      </div>
                      <div className="space-y-4">
                        {Object.entries(
                          rolesWithPendingRequests.reduce(
                            (acc, role) => {
                              const roleName = role.dbRole.role || "Unknown";
                              if (!acc[roleName]) acc[roleName] = [];
                              acc[roleName].push(role);
                              return acc;
                            },
                            {} as Record<
                              string,
                              typeof rolesWithPendingRequests
                            >,
                          ),
                        ).map(([roleKey, roles]) => (
                          <div key={roleKey} className="space-y-2">
                            <div className="flex items-center gap-2 text-xs font-bold text-neutral-400">
                              <span>
                                {getRoleLabel(
                                  roleKey as keyof typeof eLFGClassRole,
                                )}
                              </span>
                            </div>
                            {roles
                              .flatMap((role) =>
                                role.joinRequests.filter((r) => r.isPending),
                              )
                              .map((request, idx) => (
                                <div
                                  key={`${roleKey}-${idx}`}
                                  className="bg-neutral-900 p-3 rounded flex justify-between items-center"
                                >
                                  <div>
                                    <div className="font-medium text-left">
                                      {request.character?.name}
                                    </div>
                                    <div className="text-xs text-neutral-400">
                                      Lvl {request.character?.level}{" "}
                                      {
                                        eCharacterClass[
                                          request.character?.classId
                                        ]
                                      }
                                    </div>
                                  </div>
                                  <div className="flex gap-2">
                                    <button
                                      onClick={() =>
                                        handleManageRequest(
                                          selectedPosting.postingId,
                                          request.id,
                                          "accept",
                                        )
                                      }
                                      disabled={managingRequest === request.id}
                                      className="px-3 py-1 bg-green-600 hover:bg-green-700 rounded text-sm disabled:opacity-50"
                                    >
                                      {managingRequest === request.id
                                        ? "..."
                                        : "Accept"}
                                    </button>
                                    <button
                                      onClick={() =>
                                        handleManageRequest(
                                          selectedPosting.postingId,
                                          request.id,
                                          "reject",
                                        )
                                      }
                                      disabled={managingRequest === request.id}
                                      className="px-3 py-1 bg-red-600 hover:bg-red-700 rounded text-sm disabled:opacity-50"
                                    >
                                      {managingRequest === request.id
                                        ? "..."
                                        : "Decline"}
                                    </button>
                                  </div>
                                </div>
                              ))}
                          </div>
                        ))}
                      </div>
                    </div>
                  )}

                {rolesWithPendingRequests &&
                  rolesWithPendingRequests.length === 0 && (
                    <div className="text-center text-neutral-400 py-8">
                      No pending applicants
                    </div>
                  )}
              </div>
            </div>
          ) : !showForm ? (
            <>
              <div className="flex-1 overflow-y-auto p-2">
                {isLoading ? (
                  <div className="text-center text-neutral-400 py-8">
                    Loading postings...
                  </div>
                ) : activePostings?.postings &&
                  activePostings?.postings.length > 0 ? (
                  <div className="space-y-2">
                    {activePostings?.postings.map((posting) => (
                      <div
                        key={posting.postingId}
                        onClick={() => setSelectedPostingId(posting.postingId)}
                        className="bg-neutral-800 border border-neutral-600 rounded p-3 hover:bg-neutral-700 cursor-pointer"
                      >
                        <div className="flex justify-between items-start mb-2">
                          <div>
                            <div className="font-bold text-white">
                              {posting.creatorName}
                            </div>
                            <div className="text-xs text-neutral-400">
                              {posting.activityType} • {posting.groupSize}
                            </div>
                          </div>
                          <div className="text-right">
                            <div className="text-sm">
                              {calculatePostingAcceptedGroupSize(posting)}/
                              {calculatePostingMaxSize(posting)}
                            </div>
                            <div
                              className={`text-xs ${getAgeColorClass(
                                posting.ageColor,
                              )}`}
                            >
                              starts in {posting.formattedTimeUntil}
                            </div>
                          </div>
                        </div>

                        {posting.objective && (
                          <div className="text-sm text-neutral-300 mb-2">
                            {posting.objective}
                          </div>
                        )}

                        <div className="flex flex-wrap gap-1 mb-2">
                          {posting.neededRoles.map((role, idx) => {
                            // Parse the role string if it's in JSON format
                            try {
                              return (
                                <span
                                  key={idx}
                                  className="text-xs bg-neutral-700 px-2 py-1 rounded"
                                >
                                  {role.dbRole.countNeeded > 1
                                    ? `${role.dbRole.countNeeded}x `
                                    : ""}
                                  {role.dbRole.role}
                                </span>
                              );
                            } catch {
                              return (
                                <span
                                  key={idx}
                                  className="text-xs bg-neutral-700 px-2 py-1 rounded"
                                >
                                  {getRoleLabel(role.dbRole.role)}
                                </span>
                              );
                            }
                          })}
                        </div>

                        <div className="flex justify-between items-center text-xs text-neutral-400">
                          <div>
                            Lvl {posting.minLevel}-{posting.maxLevel}
                          </div>
                          {posting.pendingRequestCount > 0 && (
                            <div className="text-yellow-500">
                              {posting.pendingRequestCount} pending
                            </div>
                          )}
                        </div>

                        {posting.groupMembers.length > 0 && (
                          <div className="mt-2 pt-2 border-t border-neutral-700">
                            <div className="text-xs font-bold mb-1">
                              Group Members:
                            </div>
                            <div className="space-y-1">
                              {posting.groupMembers.map((member, idx) => (
                                <div
                                  key={idx}
                                  className="text-xs text-neutral-300 flex justify-between"
                                >
                                  <span>
                                    {member.name} (
                                    {eCharacterClass[member.classId]})
                                  </span>
                                  <span>Lvl {member.level}</span>
                                </div>
                              ))}
                            </div>
                          </div>
                        )}
                      </div>
                    ))}
                  </div>
                ) : (
                  <div className="text-center text-neutral-400 py-8">
                    No active postings found. Create one to get started!
                  </div>
                )}
              </div>

              <div className="p-2 border-t border-neutral-800">
                <DAoCButton
                  onClick={() => setShowForm(true)}
                  className="w-full"
                >
                  Create Group
                </DAoCButton>
              </div>
            </>
          ) : (
            <LFGForm
              formData={formData}
              setFormData={setFormData}
              error={error}
              setError={setError}
              isSubmitting={isSubmitting}
              onSubmit={handleSubmit}
              onCancel={() => setShowForm(false)}
              playerInfo={playerInfo}
            />
          )}
        </>
      )}

      {/* Character Selection Modal */}
      {showCharacterModal && selectedPosting && (
        <div className="fixed inset-0 bg-black bg-opacity-50 flex items-center justify-center z-50">
          <div className="bg-neutral-800 border border-neutral-600 rounded-lg p-6 max-w-md w-full mx-4">
            <div className="flex justify-between items-center mb-4">
              <h2 className="text-xl font-bold">Select Character</h2>
              <button
                onClick={() => setShowCharacterModal(false)}
                className="text-neutral-400 hover:text-white"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-6 h-6"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M6 18 18 6M6 6l12 12"
                  />
                </svg>
              </button>
            </div>
            <div className="text-sm text-neutral-400 mb-4">
              Select which character to apply as{" "}
              {getRoleLabel(
                (selectedRoleForRequest?.dbRole.role ||
                  eLFGClassRole.Any) as keyof typeof eLFGClassRole,
              )}
              :
            </div>
            <div className="space-y-2 max-h-96 overflow-y-auto">
              {playerInfo?.allCharactersInfo &&
              playerInfo.allCharactersInfo.length > 0 ? (
                playerInfo.allCharactersInfo.map((character) => (
                  <button
                    key={character.id}
                    onClick={() => {
                      if (
                        selectedPosting?.realm > 0 &&
                        character.realm !== selectedPosting?.realm
                      ) {
                        return;
                      }
                      handleRequestToJoin(
                        selectedPosting.postingId,
                        selectedRoleForRequest!,
                        character.id,
                      );
                    }}
                    className={`${selectedPosting?.realm > 0 && character.realm !== selectedPosting?.realm ? "opacity-20" : ""} w-full bg-neutral-900 hover:bg-neutral-700 border border-neutral-600 rounded p-3 flex justify-between items-center text-left`}
                  >
                    <div>
                      <div className="font-bold text-white">
                        {character.name}
                      </div>
                      <div className="text-xs text-neutral-400">
                        Level {character.level}{" "}
                        {eCharacterClass[character.classId]}
                      </div>
                    </div>
                  </button>
                ))
              ) : (
                <div className="text-center text-neutral-400 py-4">
                  No characters available
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* Transfer Ownership Modal */}
      {showTransferModal && (
        <div className="fixed inset-0 bg-black bg-opacity-50 flex items-center justify-center z-50">
          <div className="bg-neutral-800 border border-neutral-600 rounded-lg p-6 max-w-md w-full mx-4">
            <div className="flex justify-between items-center mb-4">
              <h2 className="text-xl font-bold">Transfer Ownership</h2>
              <button
                onClick={() => {
                  setShowTransferModal(false);
                  setTransferSearchQuery("");
                  setTransferSearchResults([]);
                }}
                className="text-neutral-400 hover:text-white"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-6 h-6"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M6 18 18 6M6 6l12 12"
                  />
                </svg>
              </button>
            </div>
            <div className="text-sm text-neutral-400 mb-4">
              Search for a player to transfer ownership of this posting to.
            </div>

            <div className="flex gap-2 mb-4">
              <input
                type="text"
                value={transferSearchQuery}
                onChange={(e) => setTransferSearchQuery(e.target.value)}
                onKeyDown={(e) => e.key === "Enter" && handleSearchTransfer()}
                placeholder="Character name..."
                className="flex-1 bg-neutral-900 border border-neutral-700 rounded px-3 py-2 text-white focus:outline-none focus:border-blue-500"
              />
              <button
                onClick={handleSearchTransfer}
                disabled={isSearchingTransfer || transferSearchQuery.length < 3}
                className="px-4 py-2 bg-blue-600 hover:bg-blue-700 rounded text-sm disabled:opacity-50"
              >
                {isSearchingTransfer ? "..." : "Search"}
              </button>
            </div>

            <div className="space-y-2 max-h-60 overflow-y-auto">
              {transferSearchResults.length > 0 ? (
                transferSearchResults.map((char) => (
                  <button
                    key={char.id}
                    onClick={() => handleTransferOwnership(char.id)}
                    disabled={isTransferring}
                    className="w-full bg-neutral-900 hover:bg-neutral-700 border border-neutral-600 rounded p-3 flex justify-between items-center text-left"
                  >
                    <div>
                      <div className="font-bold text-white">{char.name}</div>
                      <div className="text-xs text-neutral-400">
                        Lvl {char.level} {char.className}
                      </div>
                    </div>
                    {isTransferring && (
                      <span className="text-xs text-neutral-400">
                        Transferring...
                      </span>
                    )}
                  </button>
                ))
              ) : transferSearchQuery.length >= 3 && !isSearchingTransfer ? (
                <div className="text-center text-neutral-400 py-4">
                  No characters found
                </div>
              ) : null}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

export default LFGWindow;
