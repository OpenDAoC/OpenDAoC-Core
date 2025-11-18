import { useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import DAoCButton from "../components/DAoCButton";
import "react-toastify/dist/ReactToastify.css";
import { PlayerInfo } from "../api/player";
import { httpGet, httpPost } from "../../http/http";
import { CONFIG } from "../../config";
import { useClientStore } from "../../store/clientStore";
import { useQuery } from "@tanstack/react-query";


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
    Other = 9 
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
    Bomb = 6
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
    realm: string;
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
}

interface ActivePostingsResponse {
    success: boolean;
    count: number;
    realm: string;
    postings: ActivePosting[];
    error?: string;
}

interface Props {
    playerInfo?: PlayerInfo;
}

function LFGWindow({ playerInfo }: Props) {
    const [showForm, setShowForm] = useState<boolean>(false);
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

    const appConfig = useClientStore((state) => state.config);

    // Fetch active postings
    const fetchActivePostings = async (): Promise<ActivePostingsResponse> => {
        if (!playerInfo) {
            return {
                success: false,
                count: 0,
                realm: "",
                postings: [],
            };
        }

        try {
            const response: any = await httpGet(
                `http://${
                    appConfig?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
                }:5000/lfg/active-postings`,
                {},
            );

            console.log("[LFG] Active postings response", response);
            return response;
        } catch (err) {
            console.error("[LFG] Error fetching active postings", err);
            return {
                success: false,
                count: 0,
                realm: "",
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
            const response: any = await httpPost(
                `http://${
                    appConfig?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
                }:5000/lfg/create-posting`,
                formData,
            );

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
                <div className="text-lg font-bold ysabeauBold">Looking For Group</div>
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

            {!showForm ? (
                <>
                    <div className="flex-1 overflow-y-auto p-2">
                        {isLoading ? (
                            <div className="text-center text-neutral-400 py-8">
                                Loading postings...
                            </div>
                        ) : activePostings?.postings && activePostings.postings.length > 0 ? (
                            <div className="space-y-2">
                                {activePostings.postings.map((posting) => (
                                    <div
                                        key={posting.postingId}
                                        className="bg-neutral-800 border border-neutral-600 rounded p-3 hover:bg-neutral-750"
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
                                                                Lvl {member.level} RR{" "}
                                                                {member.realmLevel}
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
                            <label className="block text-sm font-bold mb-2">Activity Type</label>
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
                            <label className="block text-sm font-bold mb-2">Needed Roles</label>
                            <div className="grid grid-cols-3 gap-1">
                                {[
                                    { value: eLFGClassRole.Bomb, label: "Bomb" },
                                    { value: eLFGClassRole.Tank, label: "Tank" },
                                    { value: eLFGClassRole.Support, label: "Support" },
                                    { value: eLFGClassRole.DPS, label: "DPS" },
                                    { value: eLFGClassRole.Speed, label: "Speed" },
                                    { value: eLFGClassRole.Stealth, label: "Stealth" },
                                    { value: eLFGClassRole.Any, label: "Any" },
                                ].map((role) => (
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
                                <label className="block text-sm font-bold mb-2">Min Level</label>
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
                                <label className="block text-sm font-bold mb-2">Max Level</label>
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
        </div>
    );
}

export default LFGWindow;
