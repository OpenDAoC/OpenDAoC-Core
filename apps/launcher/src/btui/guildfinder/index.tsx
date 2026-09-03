import { useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { PlayerInfo } from "../api/player";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { getRealmName } from "../../util";
import { httpGet, httpPost } from "../../http/http";
import GuildEmblem from "../components/GuildEmblem";

type GuildAccess = "Open" | "Private";

interface GuildListing {
  id: string;
  name: string;
  leaderName: string;
  realm: number;
  memberCount: number;
  access: GuildAccess;
  emblem?: number;
  bio: string;
  tags: string[];
  isOwnGuild?: boolean;
  hasApplied?: boolean;
  pendingApplicants?: GuildApplicant[];
}

interface GuildApplicant {
  id: string;
  characterName: string;
  level: number;
  className: string;
  note?: string;
}

interface GuildFinderResponse {
  success: boolean;
  guilds: GuildListing[];
  realm?: number;
  error?: string;
}

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

const previewGuilds: GuildListing[] = [
  {
    id: "preview-iron-circle",
    name: "The Iron Circle",
    leaderName: "Aldric",
    realm: 1,
    memberCount: 42,
    access: "Open",
    emblem: 98411,
    bio: "Casual RvR and evening PvE. New players welcome, crafters cherished, voice optional.",
    tags: ["RvR", "PvE", "New Player"],
    isOwnGuild: true,
    pendingApplicants: [
      {
        id: "app-1",
        characterName: "Fiona",
        level: 43,
        className: "Cleric",
        note: "Looking for a home before pushing 50.",
      },
    ],
  },
  {
    id: "preview-raven-oath",
    name: "Raven Oath",
    leaderName: "Skardi",
    realm: 2,
    memberCount: 27,
    access: "Private",
    emblem: 52309,
    bio: "Small hammer squad with a soft spot for keep defense, relic calls, and late-night crafting.",
    tags: ["Keep Defense", "Crafting", "Small Guild"],
  },
  {
    id: "preview-verdant-watch",
    name: "Verdant Watch",
    leaderName: "Brialla",
    realm: 3,
    memberCount: 61,
    access: "Private",
    emblem: 119966,
    bio: "Friendly Hibernian guild running dragon raids, battlegroups, and mentor nights each week.",
    tags: ["Raids", "Mentoring", "Battlegroup"],
    hasApplied: true,
  },
  {
    id: "preview-sunspire",
    name: "Sunspire Company",
    leaderName: "Cassian",
    realm: 1,
    memberCount: 18,
    access: "Open",
    emblem: 21675,
    bio: "Fresh guild for returning players. Leveling groups, dungeon clears, and plenty of questions answered.",
    tags: ["Leveling", "Returning", "Dungeons"],
  },
];

const accessOptions: Array<"All" | GuildAccess> = ["All", "Open", "Private"];

const getRealmLabel = (realm: number) => {
  const realmName = getRealmName(realm);
  return realmName === "Unknown" ? "All Realms" : realmName;
};

const getCurrentCharacter = (playerInfo?: PlayerInfo) => {
  const currentCharacter = playerInfo?.allCharactersInfo?.find(
    (character) =>
      character.name?.trim().toLowerCase() ===
      playerInfo.name?.trim().toLowerCase(),
  );
  return currentCharacter || playerInfo?.allCharactersInfo?.[0];
};

function GuildFinderWindow({ playerInfo, authStatus }: Props) {
  const [selectedGuildId, setSelectedGuildId] = useState(previewGuilds[0].id);
  const [mode, setMode] = useState<"Browse" | "Register">("Browse");
  const [search, setSearch] = useState("");
  const [accessFilter, setAccessFilter] = useState<"All" | GuildAccess>("All");
  const [statusMessage, setStatusMessage] = useState("");
  const [form, setForm] = useState({
    access: "Open" as GuildAccess,
    bio: "",
    tags: "",
  });

  const currentCharacter = getCurrentCharacter(playerInfo);
  const currentGuildName = playerInfo?.guildName || "";
  const currentGuildId = playerInfo?.guildId || "";

  const guildsQuery = useQuery({
    queryKey: ["guild-finder-listings"],
    queryFn: async () => {
      const response: GuildFinderResponse = await httpGet(
        "guild-finder/listings",
      );
      if (!response?.success) {
        throw new Error(response?.error || "Unable to load guilds");
      }
      return response.guilds;
    },
    retry: false,
    staleTime: 30000,
  });

  const guilds = guildsQuery.data?.length ? guildsQuery.data : previewGuilds;
  const usingPreviewData = !guildsQuery.data?.length;
  const ownListing = currentGuildId
    ? guilds.find((guild) => guild.id === currentGuildId)
    : guilds.find((guild) => guild.isOwnGuild);
  const isEditingListing = Boolean(ownListing && !usingPreviewData);

  const selectedGuild =
    guilds.find((guild) => guild.id === selectedGuildId) || guilds[0];

  useEffect(() => {
    if (mode !== "Register" || !ownListing) {
      return;
    }

    setForm({
      access: ownListing.access,
      bio: ownListing.bio,
      tags: ownListing.tags.join(", "),
    });
  }, [mode, ownListing]);

  const filteredGuilds = useMemo(() => {
    const query = search.trim().toLowerCase();
    return guilds.filter((guild) => {
      const matchesAccess =
        accessFilter === "All" || guild.access === accessFilter;
      const matchesSearch =
        !query ||
        [guild.name, guild.leaderName, guild.bio, ...guild.tags]
          .join(" ")
          .toLowerCase()
          .includes(query);
      return matchesAccess && matchesSearch;
    });
  }, [accessFilter, guilds, search]);

  const handleJoin = async (guild: GuildListing) => {
    setStatusMessage("");
    try {
      const endpoint =
        guild.access === "Open" ? "guild-finder/join" : "guild-finder/apply";
      const response: any = await httpPost(endpoint, {
        guildId: guild.id,
        characterId: currentCharacter?.id,
      });
      if (!response?.success) {
        throw new Error(response?.error || "Request failed");
      }
      setStatusMessage(
        guild.access === "Open"
          ? `Joined ${guild.name}.`
          : `Application sent to ${guild.name}.`,
      );
      await guildsQuery.refetch();
    } catch (error) {
      setStatusMessage(
        guild.access === "Open"
          ? `Preview: ${guild.name} would be joined immediately.`
          : `Preview: application sent to ${guild.name}.`,
      );
    }
  };

  const handleApplicant = async (
    guild: GuildListing,
    applicant: GuildApplicant,
    accepted: boolean,
  ) => {
    setStatusMessage("");
    try {
      const response: any = await httpPost("guild-finder/manage-application", {
        guildId: guild.id,
        applicationId: applicant.id,
        accepted,
      });
      if (!response?.success) {
        throw new Error(response?.error || "Request failed");
      }
      setStatusMessage(
        `${applicant.characterName} ${accepted ? "accepted" : "declined"}.`,
      );
      await guildsQuery.refetch();
    } catch (error) {
      setStatusMessage(
        `Preview: ${applicant.characterName} would be ${
          accepted ? "accepted" : "declined"
        }.`,
      );
    }
  };

  const handleCreateGuild = async () => {
    setStatusMessage("");
    const guildName = currentGuildName.trim();
    if (!guildName) {
      setStatusMessage("Your current guild data could not be loaded.");
      return;
    }
    if (!form.bio.trim()) {
      setStatusMessage("Guild biography is required.");
      return;
    }

    try {
      const response: any = await httpPost("guild-finder/register", {
        ...form,
        name: guildName,
        characterId: currentCharacter?.id,
        tags: form.tags
          .split(",")
          .map((tag) => tag.trim())
          .filter(Boolean),
      });
      if (!response?.success) {
        throw new Error(response?.error || "Request failed");
      }
      setStatusMessage(
        `${guildName} ${isEditingListing ? "updated" : "added"} in the guild finder.`,
      );
      setMode("Browse");
      const updated = await guildsQuery.refetch();
      const updatedGuild = updated.data?.find(
        (guild) => guild.id === currentGuildId,
      );
      if (updatedGuild) {
        setSelectedGuildId(updatedGuild.id);
      }
    } catch (error) {
      setStatusMessage(
        `Preview: ${guildName} would be ${
          isEditingListing ? "updated" : "added"
        } in the finder.`,
      );
      setMode("Browse");
    }
  };

  const handleRemoveListing = async (listing = ownListing) => {
    setStatusMessage("");
    if (!listing) {
      setStatusMessage("No guild finder listing found for your current guild.");
      return;
    }

    try {
      const response: any = await httpPost("guild-finder/remove", {
        guildId: listing.id,
      });
      if (!response?.success) {
        throw new Error(response?.error || "Request failed");
      }
      setStatusMessage(`${listing.name} removed from the guild finder.`);
      setMode("Browse");
      const updated = await guildsQuery.refetch();
      setSelectedGuildId(updated.data?.[0]?.id || previewGuilds[0].id);
      setForm({
        access: "Open",
        bio: "",
        tags: "",
      });
    } catch (error) {
      setStatusMessage(
        `Preview: ${listing.name} would be removed from the finder.`,
      );
      setMode("Browse");
    }
  };

  return (
    <div className="w-full h-full flex flex-col lfg-window-shell">
      <div className="px-5 pt-4 pb-3 border-b border-amber-200/10 lfg-topbar">
        <div className="lfg-reference-header">
          <div className="lfg-reference-title-row">
            <div className="lfg-reference-compass" />
            <div className="text-left">
              <div className="text-xl ysabeauBold text-white">Guild Finder</div>
              <div className="lfg-mini-label mt-1">
                Browse guilds, join open rosters, or apply to private halls
              </div>
            </div>
          </div>
          <div className="flex items-center gap-2">
            {usingPreviewData && (
              <span className="lfg-reference-preview">Preview Data</span>
            )}
            <button
              type="button"
              onClick={() => setMode("Browse")}
              className={`lfg-toolbar-button ${mode === "Browse" ? "text-white" : ""}`}
            >
              Browse
            </button>
            <button
              type="button"
              onClick={() => setMode("Register")}
              className={`lfg-reference-primary ${mode === "Register" ? "text-white" : ""}`}
            >
              <span className="lfg-reference-plus">+</span>
              {isEditingListing ? "Edit Guild" : "Add Guild"}
            </button>
          </div>
        </div>
      </div>

      {mode === "Browse" ? (
        <div className="flex-1 min-h-0 p-5 grid grid-cols-[315px_minmax(0,1fr)] gap-4">
          <div className="lfg-panel min-h-0 flex flex-col overflow-hidden">
            <div className="p-4 border-b border-amber-200/10">
              <input
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                className="lfg-field"
                placeholder="Search guilds..."
              />
              <div className="mt-3 grid grid-cols-3 gap-2">
                {accessOptions.map((option) => (
                  <button
                    key={option}
                    type="button"
                    onClick={() => setAccessFilter(option)}
                    className={`lfg-schedule-preset ${
                      accessFilter === option ? "is-active" : ""
                    }`}
                  >
                    {option}
                  </button>
                ))}
              </div>
            </div>
            <div className="flex-1 min-h-0 overflow-y-auto p-3 space-y-2">
              {filteredGuilds.map((guild) => (
                <button
                  key={guild.id}
                  type="button"
                  onClick={() => setSelectedGuildId(guild.id)}
                  className={`w-full text-left lfg-panel lfg-reference-row-interactive p-3 ${
                    selectedGuild?.id === guild.id
                      ? "border-amber-200/40 bg-amber-800/15"
                      : ""
                  }`}
                >
                  <div className="flex gap-3">
                    <GuildEmblem
                      emblem={guild.emblem}
                      fallbackLabel={guild.name}
                      className="w-[38px] h-[57px]"
                    />
                    <div className="min-w-0 flex-1">
                      <div className="font-bold text-white truncate">
                        {guild.name}
                      </div>
                      <div className="text-xs text-amber-100/70">
                        {getRealmLabel(guild.realm)} • {guild.memberCount}{" "}
                        members
                      </div>
                      <div className="mt-2 flex flex-wrap gap-1">
                        <span className="lfg-chip lfg-chip-highlight">
                          {guild.access}
                        </span>
                        {guild.tags.slice(0, 2).map((tag) => (
                          <span key={tag} className="lfg-chip">
                            {tag}
                          </span>
                        ))}
                      </div>
                    </div>
                  </div>
                </button>
              ))}
              {filteredGuilds.length === 0 && (
                <div className="lfg-empty-state">
                  No guilds match your search.
                </div>
              )}
            </div>
            <div className="lfg-reference-results">
              Results: {filteredGuilds.length} guild
              {filteredGuilds.length === 1 ? "" : "s"}
            </div>
          </div>

          <div className="lfg-panel min-h-0 overflow-hidden">
            {selectedGuild ? (
              <div className="h-full min-h-0 flex flex-col">
                <div className="p-5 border-b border-amber-200/10 flex items-start justify-between gap-4">
                  <div className="flex gap-4 text-left min-w-0">
                    <GuildEmblem
                      emblem={selectedGuild.emblem}
                      fallbackLabel={selectedGuild.name}
                      className="w-[54px] h-[81px]"
                    />
                    <div className="min-w-0">
                      <div className="text-xl ysabeauBold text-white truncate">
                        {selectedGuild.name}
                      </div>
                      <div className="text-sm text-amber-100/75">
                        Led by {selectedGuild.leaderName} •{" "}
                        {getRealmLabel(selectedGuild.realm)}
                      </div>
                    </div>
                  </div>
                  <div className="text-right shrink-0">
                    <div className="lfg-chip lfg-chip-highlight">
                      {selectedGuild.access === "Open"
                        ? "Open to All"
                        : "Private"}
                    </div>
                    <div className="text-xs text-amber-100/65 mt-2">
                      {selectedGuild.memberCount} members
                    </div>
                  </div>
                </div>

                <div className="flex-1 min-h-0 overflow-y-auto p-5 space-y-4 text-left">
                  <div className="lfg-subpanel p-4">
                    <div className="lfg-mini-label">Biography</div>
                    <div className="text-sm text-neutral-100 leading-relaxed">
                      {selectedGuild.bio}
                    </div>
                  </div>

                  <div className="lfg-subpanel p-4">
                    <div className="lfg-mini-label">Focus</div>
                    <div className="mt-2 flex flex-wrap gap-2">
                      {selectedGuild.tags.map((tag) => (
                        <span key={tag} className="lfg-chip">
                          {tag}
                        </span>
                      ))}
                    </div>
                  </div>

                  {selectedGuild.isOwnGuild && (
                    <div className="lfg-subpanel p-4">
                      <div className="flex items-center justify-between gap-3">
                        <div>
                          <div className="text-lg ysabeauBold text-white">
                            Applications
                          </div>
                          <div className="lfg-mini-label mt-1">
                            Accept or decline private guild requests
                          </div>
                        </div>
                        <span className="lfg-chip">
                          {selectedGuild.pendingApplicants?.length || 0} pending
                        </span>
                      </div>
                      <div className="mt-3 space-y-2">
                        {selectedGuild.pendingApplicants?.length ? (
                          selectedGuild.pendingApplicants.map((applicant) => (
                            <div
                              key={applicant.id}
                              className="lfg-panel p-3 flex items-center justify-between gap-3"
                            >
                              <div className="min-w-0">
                                <div className="font-bold text-white">
                                  {applicant.characterName}
                                </div>
                                <div className="text-xs text-amber-100/70">
                                  Lvl {applicant.level} {applicant.className}
                                </div>
                                {applicant.note && (
                                  <div className="text-xs text-neutral-200 mt-1">
                                    {applicant.note}
                                  </div>
                                )}
                              </div>
                              <div className="flex gap-2 shrink-0">
                                <button
                                  type="button"
                                  onClick={() =>
                                    handleApplicant(
                                      selectedGuild,
                                      applicant,
                                      true,
                                    )
                                  }
                                  className="lfg-action-button px-3"
                                >
                                  Accept
                                </button>
                                <button
                                  type="button"
                                  onClick={() =>
                                    handleApplicant(
                                      selectedGuild,
                                      applicant,
                                      false,
                                    )
                                  }
                                  className="lfg-action-button px-3"
                                >
                                  Decline
                                </button>
                              </div>
                            </div>
                          ))
                        ) : (
                          <div className="lfg-empty-state">
                            No pending applications.
                          </div>
                        )}
                      </div>
                    </div>
                  )}
                </div>

                <div className="p-4 border-t border-amber-200/10 flex items-center justify-between gap-3">
                  <div className="min-w-0 flex-1 text-xs text-amber-100/70 text-left">
                    {statusMessage ||
                      (authStatus === AuthStatus.Valid
                        ? "Choose a guild action."
                        : "Log in to join or apply.")}
                  </div>
                  <button
                    type="button"
                    disabled={
                      selectedGuild.isOwnGuild || selectedGuild.hasApplied
                    }
                    onClick={() => handleJoin(selectedGuild)}
                    className="lfg-reference-action w-[150px] disabled:opacity-40"
                  >
                    {selectedGuild.isOwnGuild
                      ? "Your Listing"
                      : selectedGuild.hasApplied
                        ? "Applied"
                        : selectedGuild.access === "Open"
                          ? "Join Guild"
                          : "Apply"}
                  </button>
                  {selectedGuild.isOwnGuild && !usingPreviewData && (
                    <button
                      type="button"
                      onClick={() => handleRemoveListing(selectedGuild)}
                      className="lfg-action-button lfg-action-button-danger px-3 py-2"
                    >
                      Remove Listing
                    </button>
                  )}
                </div>
              </div>
            ) : (
              <div className="h-full flex items-center justify-center">
                <div className="lfg-empty-state lfg-empty-state-large">
                  Select a guild to inspect its biography and join options.
                </div>
              </div>
            )}
          </div>
        </div>
      ) : (
        <div className="flex-1 min-h-0 p-5">
          <div className="lfg-panel h-full min-h-0 grid grid-cols-[minmax(0,1fr)_260px] gap-4 p-5 overflow-hidden">
            <div className="space-y-4 text-left">
              <div className="lfg-subpanel p-4">
                <div className="lfg-mini-label">Guild name</div>
                <div className="lfg-field flex items-center text-white">
                  {currentGuildName || "No active guild data available"}
                </div>
              </div>

              <div className="lfg-subpanel p-4">
                <div className="lfg-mini-label">Recruitment type</div>
                <div className="grid grid-cols-2 gap-3">
                  {(["Open", "Private"] as GuildAccess[]).map((option) => (
                    <button
                      key={option}
                      type="button"
                      onClick={() =>
                        setForm((current) => ({ ...current, access: option }))
                      }
                      className={`lfg-schedule-preset ${
                        form.access === option ? "is-active" : ""
                      }`}
                    >
                      {option === "Open" ? "Open to All" : "Private"}
                    </button>
                  ))}
                </div>
              </div>

              <div className="lfg-subpanel p-4">
                <div className="lfg-mini-label">Biography</div>
                <textarea
                  value={form.bio}
                  onChange={(event) =>
                    setForm((current) => ({
                      ...current,
                      bio: event.target.value,
                    }))
                  }
                  className="lfg-field h-[132px] resize-none"
                  maxLength={255}
                  placeholder="Tell players what your guild is about..."
                />
              </div>

              <div className="lfg-subpanel p-4">
                <div className="lfg-mini-label">Focus tags</div>
                <input
                  value={form.tags}
                  onChange={(event) =>
                    setForm((current) => ({
                      ...current,
                      tags: event.target.value,
                    }))
                  }
                  className="lfg-field"
                  placeholder="RvR, Raids, Crafting..."
                />
              </div>
            </div>

            <div className="space-y-4 text-left">
              <div className="lfg-summary-card">
                <div className="lfg-summary-label">Posting as</div>
                <div className="lfg-summary-value">
                  {currentCharacter?.name || "Guild Leader"}
                </div>
              </div>
              <div className="lfg-summary-card">
                <div className="lfg-summary-label">Join flow</div>
                <div className="text-sm text-neutral-100">
                  {form.access === "Open"
                    ? "Players can join with one button."
                    : "Players apply first; leaders accept or decline."}
                </div>
              </div>
              <div className="lfg-subpanel p-4 min-h-[154px]">
                <div className="lfg-mini-label">Emblem preview</div>
                <div className="mt-3 flex items-center gap-3">
                  <GuildEmblem
                    emblem={ownListing?.emblem}
                    fallbackLabel={currentGuildName || "Guild"}
                    className="w-[46px] h-[69px]"
                  />
                  <div>
                    <div className="font-bold text-white">
                      {currentGuildName || "Guild Name"}
                    </div>
                    <div className="text-xs text-amber-100/70">
                      {form.access === "Open" ? "Open to All" : "Private"}
                    </div>
                  </div>
                </div>
              </div>
              <div className="text-xs text-amber-100/70 min-h-[34px]">
                {statusMessage}
              </div>
              <button
                type="button"
                onClick={handleCreateGuild}
                disabled={!currentGuildName}
                className="lfg-reference-action w-full disabled:opacity-40"
              >
                {isEditingListing ? "Save Changes" : "Add Guild"}
              </button>
              {isEditingListing && (
                <button
                  type="button"
                  onClick={() => handleRemoveListing()}
                  className="lfg-action-button lfg-action-button-danger w-full px-3 py-2"
                >
                  Remove Listing
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

export default GuildFinderWindow;
