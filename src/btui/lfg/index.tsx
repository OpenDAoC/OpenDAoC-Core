import { useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import DAoCButton from "../components/DAoCButton";
import "react-toastify/dist/ReactToastify.css";
import { PlayerInfo } from "../api/player";
import { httpGet, httpPost } from "../../http/http";
import { useQuery } from "@tanstack/react-query";
import { eCharacterClass } from "../../utils/eCharacterClass";

// Enums matching the C# backend
enum eLFGActivityType {
  Any = 0,
  RvR = 1,
  PvELeveling = 2,
  DragonRaid = 3,
  DarknessFalls = 4,
  Thidranki = 5,
  KeepSiege = 6,
  RelicRaid = 7,
  Questing = 8,
  Other = 9,
}

enum eLFGGroupSize {
  Solo = 0,
  Small = 1,
  Medium = 2,
  Full = 3,
}

enum eLFGClassRole {
  Tank = 0,
  Support = 1,
  DPS = 2,
  Speed = 3,
  Stealth = 4,
  Any = 5,
  Bomb = 6,
}

interface CreateLFGPostingDto {
  activityType: eLFGActivityType;
  groupSize: eLFGGroupSize;
  objective?: string;
  neededRoles: eLFGClassRole[];
  minLevel?: number;
  maxLevel?: number;
  autosplitCoins: boolean;
  autosplitLoot: boolean;
  enrollInAutogroup: boolean;
}

interface GroupMember {
  name: string;
  level: number;
  className: string;
  realmLevel: number;
}

interface PendingRequest {
  requestorCharacterId: string;
  requestorName: string;
  role: string;
}

interface ActivePosting {
  postingId: string;
  creatorCharacterId: string;
  creatorName: string;
  activityType: string;
  groupSize: string;
  objective: string;
  neededRoles: string[];
  minLevel: number;
  maxLevel: number;
  autosplitCoins: boolean;
  autosplitLoot: boolean;
  createdAt: string;
  expiresAt: string;
  realm: number;
  currentSize: number;
  maxSize: number;
  isFull: boolean;
  isOnline: boolean;
  ageInMinutes: number;
  minutesUntilExpiration: number;
  formattedAge: string;
  ageColor: string;
  pendingRequestCount: number;
  groupMembers: GroupMember[];
  pendingRequests: PendingRequest[];
  isOwnPosting?: boolean;
}

interface ActivePostingsResponse {
  success: boolean;
  count: number;
  realm: number;
  postings: ActivePosting[];
  error?: string;
}

interface Props {
  playerInfo?: PlayerInfo;
}

function LFGWindow({ playerInfo }: Props) {
  const [showForm, setShowForm] = useState<boolean>(false);
  const [selectedPosting, setSelectedPosting] = useState<ActivePosting | null>(
    null,
  );
  const [formData, setFormData] = useState<CreateLFGPostingDto>({
    activityType: eLFGActivityType.RvR,
    groupSize: eLFGGroupSize.Full,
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
  const [requestingRole, setRequestingRole] = useState<string | null>(null);
  const [showCharacterModal, setShowCharacterModal] = useState<boolean>(false);
  const [selectedRoleForRequest, setSelectedRoleForRequest] =
    useState<string>("");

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
    enabled: !!playerInfo,
    refetchInterval: 30000, // Refetch every 30 seconds
    staleTime: 15000,
  });

  const handleSubmit = async () => {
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
          groupSize: eLFGGroupSize.Full,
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

  const toggleRole = (role: eLFGClassRole) => {
    if (formData.neededRoles.includes(role)) {
      setFormData({
        ...formData,
        neededRoles: formData.neededRoles.filter((r) => r !== role),
      });
    } else {
      setFormData({
        ...formData,
        neededRoles: [...formData.neededRoles, role],
      });
    }
  };

  const handleManageRequest = async (
    postingId: string,
    characterId: string,
    action: "accept" | "decline",
  ) => {
    setManagingRequest(characterId);
    try {
      const response: any = await httpPost(`lfg/manage-request`, {
        postingId,
        characterId,
        action,
      });

      if (response.success) {
        // Refetch postings to get updated data
        await refetchPostings();
        // Update the selected posting with fresh data
        if (selectedPosting) {
          const updatedPosting = activePostings?.postings.find(
            (p) => p.postingId === postingId,
          );
          if (updatedPosting) {
            setSelectedPosting(updatedPosting);
          }
        }
      } else {
        console.error("[LFG] Failed to manage request", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error managing request", err);
    } finally {
      setManagingRequest(null);
    }
  };

  const handleRequestToJoin = async (
    postingId: string,
    roleId: string,
    characterId: string,
  ) => {
    setRequestingRole(roleId);
    setShowCharacterModal(false);
    try {
      const response: any = await httpPost(`lfg/request-to-join-role`, {
        postingId,
        roleId,
        characterId,
      });

      if (response.success) {
        console.log("[LFG] Request sent successfully");
        // Refetch postings to get updated data
        await refetchPostings();
        // Update the selected posting with fresh data
        if (selectedPosting) {
          const updatedPosting = activePostings?.postings.find(
            (p) => p.postingId === postingId,
          );
          if (updatedPosting) {
            setSelectedPosting(updatedPosting);
          }
        }
      } else {
        console.error("[LFG] Failed to send request", response.error);
      }
    } catch (err) {
      console.error("[LFG] Error sending request", err);
    } finally {
      setRequestingRole(null);
    }
  };

  const openCharacterSelectionModal = (role: string) => {
    setSelectedRoleForRequest(role);
    setShowCharacterModal(true);
  };

  if (!playerInfo) return <div></div>;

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

  return (
    <div className="w-full h-full flex flex-col">
      <div
        data-tauri-drag-region
        className="flex justify-between items-center rounded-t-md p-2 sticky top-0"
      >
        <div className="flex items-center gap-2">
          {selectedPosting && (
            <button
              onClick={() => setSelectedPosting(null)}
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
                    {selectedPosting.activityType} • {selectedPosting.groupSize}
                  </div>
                </div>
                <div className="text-right">
                  <div className="text-lg font-bold">
                    {selectedPosting.currentSize}/{selectedPosting.maxSize}
                  </div>
                  <div
                    className={`text-xs ${getAgeColorClass(
                      selectedPosting.ageColor,
                    )}`}
                  >
                    {selectedPosting.formattedAge}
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
                  {selectedPosting.realm}
                </div>
                <div className="col-span-2">
                  <span className="text-neutral-400">Options:</span>{" "}
                  {selectedPosting.autosplitCoins && "Auto-split coins"}
                  {selectedPosting.autosplitCoins &&
                    selectedPosting.autosplitLoot &&
                    ", "}
                  {selectedPosting.autosplitLoot && "Auto-split loot"}
                </div>
              </div>

              <div className="mt-3">
                <div className="text-xs text-neutral-400 mb-1">
                  Needed Roles:
                </div>
                <div className="flex flex-wrap gap-1">
                  {selectedPosting.neededRoles.map((role, idx) => (
                    <span
                      key={idx}
                      className="text-xs bg-neutral-700 px-2 py-1 rounded"
                    >
                      {role}
                    </span>
                  ))}
                </div>
              </div>
            </div>

            {/* Request to Join - Only show if not the creator */}
            {!selectedPosting.isOwnPosting && (
              <div className="bg-neutral-800 border border-blue-600 rounded p-4">
                <div className="text-sm font-bold mb-3">Request to Join</div>
                <div className="text-xs text-neutral-400 mb-2">
                  Select a role to apply:
                </div>
                <div className="flex flex-wrap gap-2">
                  {selectedPosting.neededRoles.map((role, idx) => (
                    <button
                      key={idx}
                      onClick={() => openCharacterSelectionModal(role)}
                      disabled={requestingRole !== null}
                      className="px-4 py-2 bg-blue-600 hover:bg-blue-700 rounded text-sm disabled:opacity-50 disabled:cursor-not-allowed"
                    >
                      {requestingRole === role
                        ? "Requesting..."
                        : `Join as ${role}`}
                    </button>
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
                      className="bg-neutral-900 p-2 rounded flex justify-between items-center"
                    >
                      <div>
                        <div className="font-medium">{member.name}</div>
                        <div className="text-xs text-neutral-400">
                          {member.className}
                        </div>
                      </div>
                      <div className="text-sm text-neutral-300">
                        Lvl {member.level} RR {member.realmLevel}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {/* Pending Requests */}
            {selectedPosting.pendingRequests &&
              selectedPosting.pendingRequests.length > 0 && (
                <div className="bg-neutral-800 border border-yellow-600 rounded p-4">
                  <div className="text-sm font-bold mb-3 text-yellow-500">
                    Pending Applicants ({selectedPosting.pendingRequests.length}
                    )
                  </div>
                  <div className="space-y-2">
                    {selectedPosting.pendingRequests.map((request, idx) => (
                      <div
                        key={idx}
                        className="bg-neutral-900 p-3 rounded flex justify-between items-center"
                      >
                        <div>
                          <div className="font-medium">
                            {request.requestorName}
                          </div>
                          <div className="text-xs text-neutral-400">
                            {request.role}
                          </div>
                        </div>
                        <div className="flex gap-2">
                          <button
                            onClick={() =>
                              handleManageRequest(
                                selectedPosting.postingId,
                                request.requestorCharacterId,
                                "accept",
                              )
                            }
                            disabled={
                              managingRequest === request.requestorCharacterId
                            }
                            className="px-3 py-1 bg-green-600 hover:bg-green-700 rounded text-sm disabled:opacity-50"
                          >
                            {managingRequest === request.requestorCharacterId
                              ? "..."
                              : "Accept"}
                          </button>
                          <button
                            onClick={() =>
                              handleManageRequest(
                                selectedPosting.postingId,
                                request.requestorCharacterId,
                                "decline",
                              )
                            }
                            disabled={
                              managingRequest === request.requestorCharacterId
                            }
                            className="px-3 py-1 bg-red-600 hover:bg-red-700 rounded text-sm disabled:opacity-50"
                          >
                            {managingRequest === request.requestorCharacterId
                              ? "..."
                              : "Decline"}
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}

            {selectedPosting.pendingRequests &&
              selectedPosting.pendingRequests.length === 0 && (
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
              activePostings.postings.length > 0 ? (
              <div className="space-y-2">
                {activePostings.postings.map((posting) => (
                  <div
                    key={posting.postingId}
                    onClick={() => setSelectedPosting(posting)}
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
                          {posting.currentSize}/{posting.maxSize}
                        </div>
                        <div
                          className={`text-xs ${getAgeColorClass(
                            posting.ageColor,
                          )}`}
                        >
                          {posting.formattedAge}
                        </div>
                      </div>
                    </div>

                    {posting.objective && (
                      <div className="text-sm text-neutral-300 mb-2">
                        {posting.objective}
                      </div>
                    )}

                    <div className="flex flex-wrap gap-1 mb-2">
                      {posting.neededRoles.map((role, idx) => (
                        <span
                          key={idx}
                          className="text-xs bg-neutral-700 px-2 py-1 rounded"
                        >
                          {role}
                        </span>
                      ))}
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
                                {member.name} ({member.className})
                              </span>
                              <span>
                                Lvl {member.level} RR {member.realmLevel}
                              </span>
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
            <DAoCButton onClick={() => setShowForm(true)} className="w-full">
              Create Group
            </DAoCButton>
          </div>
        </>
      ) : (
        <div className="p-4 overflow-y-auto flex-1">
          <div className="space-y-4">
            {/* Activity Type */}
            <div>
              <label className="block text-sm font-bold mb-2">
                Activity Type
              </label>
              <select
                value={formData.activityType}
                onChange={(e) =>
                  setFormData({
                    ...formData,
                    activityType: parseInt(e.target.value) as eLFGActivityType,
                  })
                }
                className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
              >
                <option value={eLFGActivityType.RvR}>RvR</option>
                <option value={eLFGActivityType.PvELeveling}>Leveling</option>
                <option value={eLFGActivityType.DragonRaid}>Dragon Raid</option>
                <option value={eLFGActivityType.DarknessFalls}>
                  Darkness Falls
                </option>
                <option value={eLFGActivityType.Any}>Any</option>
              </select>
            </div>

            {/* Group Size */}
            <div>
              <label className="block text-sm font-bold mb-2">Group Size</label>
              <select
                value={formData.groupSize}
                onChange={(e) =>
                  setFormData({
                    ...formData,
                    groupSize: parseInt(e.target.value) as eLFGGroupSize,
                  })
                }
                className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
              >
                <option value={eLFGGroupSize.Solo}>Solo</option>
                <option value={eLFGGroupSize.Small}>Small (2-4)</option>
                <option value={eLFGGroupSize.Medium}>Medium (5-6)</option>
                <option value={eLFGGroupSize.Full}>Full (7-8)</option>
              </select>
            </div>

            {/* Objective */}
            <div>
              <label className="block text-sm font-bold mb-2">
                Description (Optional)
              </label>
              <input
                type="text"
                maxLength={100}
                value={formData.objective}
                onChange={(e) =>
                  setFormData({ ...formData, objective: e.target.value })
                }
                placeholder="e.g., Looking for DF raid"
                className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
              />
              <div className="text-xs text-neutral-500 mt-1">
                {formData.objective?.length || 0}/100
              </div>
            </div>

            {/* Needed Roles */}
            <div>
              <label className="block text-sm font-bold mb-2">
                Needed Roles
              </label>
              <div className="grid grid-cols-3 gap-1">
                {[
                  { value: eLFGClassRole.Bomb, label: "Bomb" },
                  { value: eLFGClassRole.Tank, label: "Tank" },
                  { value: eLFGClassRole.Speed, label: "Speed" },
                  { value: eLFGClassRole.Stealth, label: "Stealth" },
                  { value: eLFGClassRole.Support, label: "Cleric", realm: 1 },
                  { value: eLFGClassRole.Support, label: "Shaman", realm: 2 },
                  { value: eLFGClassRole.Support, label: "Healer", realm: 2 },
                  { value: eLFGClassRole.Support, label: "Druid", realm: 3 },
                  { value: eLFGClassRole.Support, label: "Warden", realm: 3 },
                  { value: eLFGClassRole.Any, label: "Any" },
                ]
                  .filter(
                    (role) => !role.realm || role.realm === playerInfo?.realm,
                  )
                  .map((role) => (
                    <button
                      key={role.value}
                      onClick={() => toggleRole(role.value)}
                      className={`px-3 py-2 rounded border ${
                        formData.neededRoles.includes(role.value)
                          ? "bg-blue-600 border-blue-500"
                          : "bg-neutral-800 border-neutral-600"
                      }`}
                    >
                      {role.label}
                    </button>
                  ))}
              </div>
            </div>

            {/* Level Range */}
            <div className="grid grid-cols-2 gap-4">
              <div>
                <label className="block text-sm font-bold mb-2">
                  Min Level
                </label>
                <input
                  type="number"
                  min={1}
                  max={50}
                  value={formData.minLevel}
                  onChange={(e) =>
                    setFormData({
                      ...formData,
                      minLevel: parseInt(e.target.value),
                    })
                  }
                  className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
                />
              </div>
              <div>
                <label className="block text-sm font-bold mb-2">
                  Max Level
                </label>
                <input
                  type="number"
                  min={1}
                  max={50}
                  value={formData.maxLevel}
                  onChange={(e) =>
                    setFormData({
                      ...formData,
                      maxLevel: parseInt(e.target.value),
                    })
                  }
                  className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
                />
              </div>
            </div>

            {/* Options */}
            <div className="space-y-2">
              <label className="flex items-center gap-2">
                <input
                  type="checkbox"
                  checked={formData.autosplitCoins}
                  onChange={(e) =>
                    setFormData({
                      ...formData,
                      autosplitCoins: e.target.checked,
                    })
                  }
                  className="w-4 h-4"
                />
                <span className="text-sm">Auto-split coins</span>
              </label>
              <label className="flex items-center gap-2">
                <input
                  type="checkbox"
                  checked={formData.autosplitLoot}
                  onChange={(e) =>
                    setFormData({
                      ...formData,
                      autosplitLoot: e.target.checked,
                    })
                  }
                  className="w-4 h-4"
                />
                <span className="text-sm">Auto-split loot</span>
              </label>
            </div>

            {/* Error Message */}
            {error && (
              <div className="bg-red-900 border border-red-700 rounded px-4 py-2 text-sm">
                {error}
              </div>
            )}

            {/* Buttons */}
            <div className="flex gap-2 pt-4">
              <button
                onClick={() => {
                  setShowForm(false);
                  setError("");
                }}
                className="flex-1 px-4 py-2 bg-neutral-700 hover:bg-neutral-600 rounded"
                disabled={isSubmitting}
              >
                Cancel
              </button>
              <DAoCButton
                onClick={handleSubmit}
                className="flex-1"
                disabled={isSubmitting}
              >
                {isSubmitting ? "Creating..." : "Create Posting"}
              </DAoCButton>
            </div>
          </div>
        </div>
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
              Select which character to apply as {selectedRoleForRequest}:
            </div>
            <div className="space-y-2 max-h-96 overflow-y-auto">
              {playerInfo?.allCharactersInfo &&
              playerInfo.allCharactersInfo.length > 0 ? (
                playerInfo.allCharactersInfo.map((character) => (
                  <button
                    key={character.id}
                    onClick={() => {
                      if (character.realm !== selectedPosting?.realm) {
                        return;
                      }
                      handleRequestToJoin(
                        selectedPosting.postingId,
                        selectedRoleForRequest,
                        character.id,
                      );
                    }}
                    className={`${character.realm !== selectedPosting?.realm ? "opacity-20" : ""} w-full bg-neutral-900 hover:bg-neutral-700 border border-neutral-600 rounded p-3 flex justify-between items-center text-left`}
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
    </div>
  );
}

export default LFGWindow;
