import { ReactNode, useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { toast } from "react-toastify";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { getRealmName } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { PlayerInfo } from "../api/player";
import {
  applyToGuild,
  getGuildFinderListings,
  GUILD_FOCUS_TAGS,
  guildFinderQueryKey,
  GuildListing,
  joinOpenGuild,
} from "../api/guildFinder";
import GuildEmblem from "../components/GuildEmblem";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  BTEmptyState,
  BTSearchField,
  BTTabsN,
  BTTextButton,
} from "../design-system";
import ActiveHours from "../guild/ActiveHours";
import {
  ACTIVE_DAYS,
  ActiveDay,
  formatActiveRanges,
  HOUR_PRESETS,
  localRangeToUtcHours,
  getTimezoneLabel,
  LOCAL_WINDOWS,
  LocalWindowKey,
  overlapScore,
  overlapsLocalWindow,
} from "../guild/timezone";
import { guildPanelClass, SectionTitle, Stat, ToggleChip } from "../guild/ui";

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

type FinderTab = "browse" | "applications";
type SizeFilter = "any" | "small" | "medium" | "large";

const SIZE_FILTERS: Array<{ key: SizeFilter; label: string }> = [
  { key: "any", label: "Any" },
  { key: "small", label: "Under 15" },
  { key: "medium", label: "15 to 40" },
  { key: "large", label: "40+" },
];

const sizeMatches = (size: SizeFilter, members: number) =>
  size === "any" ||
  (size === "small" && members < 15) ||
  (size === "medium" && members >= 15 && members <= 40) ||
  (size === "large" && members > 40);

const toggle = (list: string[], value: string) =>
  list.includes(value) ? list.filter((v) => v !== value) : [...list, value];

const getCurrentCharacter = (playerInfo?: PlayerInfo) => {
  const currentCharacter = playerInfo?.allCharactersInfo?.find(
    (character) =>
      character.name?.trim().toLowerCase() ===
      playerInfo.name?.trim().toLowerCase(),
  );
  return currentCharacter || playerInfo?.allCharactersInfo?.[0];
};

const realmLabel = (realm: number) => {
  const name = getRealmName(realm);
  return name === "Unknown" ? "All Realms" : name;
};

const errorText = (error: unknown, fallback: string) =>
  error instanceof Error ? error.message : fallback;

const minLevelOf = (guild: GuildListing) => guild.minLevel ?? 1;

function GuildFinderWindow({ playerInfo, authStatus }: Props) {
  const [tab, setTab] = useState<FinderTab>("browse");
  const [search, setSearch] = useState("");
  const [focus, setFocus] = useState<string[]>([]);
  const [windows, setWindows] = useState<LocalWindowKey[]>([]);
  const [myHours, setMyHours] = useState<number[]>(readMyHours);
  const [minOverlap, setMinOverlap] = useState(0);
  const [days, setDays] = useState<ActiveDay[]>([]);
  const [size, setSize] = useState<SizeFilter>("any");
  const [needsMyClass, setNeedsMyClass] = useState(false);
  const [meetsLevel, setMeetsLevel] = useState(false);
  const [selectedId, setSelectedId] = useState("");
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  // Realm loyalty: other realms' guilds stay out of sight until asked for.
  const [allRealms, setAllRealms] = useState(false);

  const currentCharacter = getCurrentCharacter(playerInfo);
  const myLevel = playerInfo?.level ?? currentCharacter?.level ?? 0;
  const myClass = playerInfo?.className || "";
  const myGuildId = playerInfo?.guildId || "";
  const myRealm = playerInfo?.realm ?? 0;
  const myRealmName = myRealm ? getRealmName(myRealm) : "Unknown";
  const knowsRealm = myRealmName !== "Unknown";
  const isOtherRealm = (guild: GuildListing) =>
    knowsRealm && Boolean(guild.realm) && guild.realm !== myRealm;

  const guildsQuery = useQuery({
    queryKey: guildFinderQueryKey,
    queryFn: getGuildFinderListings,
    retry: false,
    staleTime: 30000,
    enabled: authStatus === AuthStatus.Valid,
  });
  const guilds = useMemo(() => guildsQuery.data ?? [], [guildsQuery.data]);
  // The server sends an empty list for a guild that has not set these, so
  // "has data" means non-empty rather than present.
  const hasActiveHours = guilds.some(
    (guild) => (guild.activeHoursUtc?.length ?? 0) > 0,
  );
  const hasActiveDays = guilds.some(
    (guild) => (guild.activeDays?.length ?? 0) > 0,
  );
  const hasLookingFor = guilds.some((guild) => guild.lookingFor !== undefined);
  const hasMinLevel = guilds.some((guild) => guild.minLevel !== undefined);

  const rankByHours = hasActiveHours && myHours.length > 0;

  const matching = useMemo(() => {
    const query = search.trim().toLowerCase();
    return guilds
      .filter((guild) => !query || guild.name.toLowerCase().includes(query))
      .filter((guild) => focus.every((tag) => guild.tags.includes(tag)))
      .filter(
        (guild) =>
          !hasActiveHours ||
          windows.length === 0 ||
          windows.some((w) => overlapsLocalWindow(guild.activeHoursUtc, w)),
      )
      .filter(
        (guild) =>
          !hasActiveDays ||
          days.length === 0 ||
          days.some((d) => guild.activeDays?.includes(d)),
      )
      .filter(
        (guild) =>
          !hasActiveHours ||
          minOverlap === 0 ||
          myHours.length === 0 ||
          (overlapScore(guild.activeHoursUtc, myHours) ?? 0) >=
            minOverlap / 100,
      )
      .filter((guild) => sizeMatches(size, guild.memberCount))
      .filter(
        (guild) =>
          !hasLookingFor ||
          !needsMyClass ||
          guild.lookingFor?.includes(myClass) ||
          guild.lookingFor?.includes("Any class"),
      )
      .filter(
        (guild) => !hasMinLevel || !meetsLevel || minLevelOf(guild) <= myLevel,
      )
      .sort(
        (a, b) =>
          (rankByHours
            ? (overlapScore(b.activeHoursUtc, myHours) ?? -1) -
              (overlapScore(a.activeHoursUtc, myHours) ?? -1)
            : 0) ||
          (b.onlineCount ?? 0) - (a.onlineCount ?? 0) ||
          b.memberCount - a.memberCount,
      );
  }, [
    guilds,
    search,
    focus,
    windows,
    days,
    myHours,
    minOverlap,
    rankByHours,
    size,
    needsMyClass,
    meetsLevel,
    myClass,
    myLevel,
    hasActiveHours,
    hasActiveDays,
    hasLookingFor,
    hasMinLevel,
  ]);
  const filtered = useMemo(
    () =>
      allRealms ? matching : matching.filter((guild) => !isOtherRealm(guild)),
    // isOtherRealm depends only on the player's realm.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [matching, allRealms, myRealm, knowsRealm],
  );
  const hiddenOtherRealms = matching.length - filtered.length;

  const selected =
    guilds.find((guild) => guild.id === selectedId) || filtered[0] || guilds[0];
  const applications = guilds.filter((guild) => guild.hasApplied);
  const inGuild = Boolean(myGuildId);

  useEffect(() => {
    setNote("");
  }, [selected?.id]);

  useEffect(() => {
    try {
      localStorage.setItem(MY_HOURS_KEY, JSON.stringify(myHours));
    } catch {
      // storage can be blocked; the choice just will not be remembered
    }
  }, [myHours]);

  const clearFilters = () => {
    setSearch("");
    setFocus([]);
    setWindows([]);
    setDays([]);
    setMinOverlap(0);
    setSize("any");
    setNeedsMyClass(false);
    setMeetsLevel(false);
  };

  const join = async (guild: GuildListing) => {
    setBusy(true);
    try {
      if (guild.access === "Open") {
        await joinOpenGuild(guild.id, currentCharacter?.id);
        toast.success(`Joined ${guild.name}.`);
      } else {
        await applyToGuild(guild.id, currentCharacter?.id, note.trim());
        toast.success(`Application sent to ${guild.name}.`);
      }
      await guildsQuery.refetch();
    } catch (error) {
      toast.error(errorText(error, "Request failed."));
    } finally {
      setBusy(false);
    }
  };

  const applyState = (guild: GuildListing) => {
    if (isOtherRealm(guild)) {
      return {
        canApply: false,
        message: `This is a ${getRealmName(guild.realm)} guild. You can only join guilds of your own realm.`,
      };
    }
    if (inGuild) {
      return {
        canApply: false,
        message: "Leave your current guild before joining another.",
      };
    }
    if (guild.hasApplied) {
      return {
        canApply: false,
        message:
          "Request sent. You will get a guild invite in game if an officer accepts.",
      };
    }
    if (minLevelOf(guild) > myLevel) {
      return {
        canApply: false,
        message: `This guild recruits from level ${minLevelOf(guild)}.`,
      };
    }
    return { canApply: true, message: "" };
  };

  const selectedApply = selected ? applyState(selected) : undefined;
  const filterActive =
    focus.length > 0 ||
    (hasActiveHours && windows.length > 0) ||
    (hasActiveHours && minOverlap > 0 && myHours.length > 0) ||
    (hasActiveDays && days.length > 0) ||
    size !== "any" ||
    (hasLookingFor && needsMyClass) ||
    (hasMinLevel && meetsLevel) ||
    search.trim() !== "";

  return (
    <div className="flex h-full w-full flex-col gap-[10px] px-[10px] pb-[6px] pt-[10px] text-left">
      <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
        <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
          <div className="ysabeauBold outlineText text-lg text-white">
            Guild Finder
          </div>
        </div>
        <span className="relative z-10 text-sm text-neutral-400">
          {playerInfo?.name}
          {myLevel ? ` · Level ${myLevel} ${myClass}` : ""}
        </span>
      </div>

      <div className="flex shrink-0 items-center gap-3 px-3">
        <BTTabsN
          bare
          className="craft-top-tabs"
          value={tab}
          onValueChange={(value) => setTab(value as FinderTab)}
          tabs={[
            { value: "browse", label: "Browse Guilds" },
            {
              value: "applications",
              label: `My Applications (${applications.length})`,
              badgeActive: applications.length > 0,
            },
          ]}
        />
        {knowsRealm && (
          <div className="ml-auto flex" role="group" aria-label="Realms shown">
            {(
              [
                [false, `${myRealmName} guilds`],
                [true, "All realms"],
              ] as Array<[boolean, string]>
            ).map(([value, label]) => (
              <button
                key={label}
                type="button"
                aria-pressed={allRealms === value}
                onClick={() => setAllRealms(value)}
                className={`-ml-px h-[38px] shrink-0 whitespace-nowrap border px-[14px] text-sm first:ml-0 ${
                  allRealms === value
                    ? "relative border-[#d9b770]/60 bg-[#d9b770]/10 text-[#f1d08a]"
                    : "border-neutral-600/65 bg-black/35 text-neutral-400 hover:text-white"
                }`}
              >
                {label}
              </button>
            ))}
          </div>
        )}
        <BTSearchField
          containerClassName={`${knowsRealm ? "" : "ml-auto "}w-[260px]`}
          placeholder="Search guild names"
          aria-label="Search guild names"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
      </div>

      {guildsQuery.isError && (
        <BTEmptyState className="flex-1">
          {errorText(guildsQuery.error, "Unable to load guilds.")}
        </BTEmptyState>
      )}

      {!guildsQuery.isError && tab === "browse" && (
        <div className="flex min-h-0 flex-1 gap-3 px-3 text-left">
          <aside
            className={`${guildPanelClass} flex w-[200px] shrink-0 flex-col gap-4 overflow-y-auto p-[14px]`}
            aria-label="Filters"
          >
            <FilterGroup title="Focus">
              {GUILD_FOCUS_TAGS.map((tag) => (
                <ToggleChip
                  key={tag}
                  label={tag}
                  on={focus.includes(tag)}
                  onClick={() => setFocus(toggle(focus, tag))}
                />
              ))}
            </FilterGroup>
            {(hasActiveHours || hasActiveDays) && (
              <FilterGroup title={`Active (${getTimezoneLabel()})`}>
                {hasActiveHours &&
                  LOCAL_WINDOWS.map((window) => (
                    <ToggleChip
                      key={window.key}
                      label={window.label}
                      on={windows.includes(window.key)}
                      onClick={() =>
                        setWindows(
                          toggle(windows, window.key) as LocalWindowKey[],
                        )
                      }
                    />
                  ))}
                {hasActiveDays &&
                  ACTIVE_DAYS.map((day) => (
                    <ToggleChip
                      key={day}
                      label={day}
                      on={days.includes(day)}
                      onClick={() => setDays(toggle(days, day) as ActiveDay[])}
                    />
                  ))}
              </FilterGroup>
            )}
            {hasActiveHours && myHours.length > 0 && (
              <FilterGroup title="Hours overlap">
                {OVERLAP_OPTIONS.map((option) => (
                  <ToggleChip
                    key={option.value}
                    label={option.label}
                    on={minOverlap === option.value}
                    onClick={() => setMinOverlap(option.value)}
                  />
                ))}
              </FilterGroup>
            )}
            <FilterGroup title="Size">
              {SIZE_FILTERS.map((option) => (
                <ToggleChip
                  key={option.key}
                  label={option.label}
                  on={size === option.key}
                  onClick={() => setSize(option.key)}
                />
              ))}
            </FilterGroup>
            {hasLookingFor && (
              <DAoCCheckbox checked={needsMyClass} onToggled={setNeedsMyClass}>
                <div>Looking for my class</div>
              </DAoCCheckbox>
            )}
            {hasMinLevel && (
              <DAoCCheckbox checked={meetsLevel} onToggled={setMeetsLevel}>
                <div>I meet the level requirement</div>
              </DAoCCheckbox>
            )}
            <BTTextButton
              height={26}
              disabled={!filterActive}
              onClick={clearFilters}
            >
              Clear Filters
            </BTTextButton>
          </aside>

          <section className="flex min-w-0 flex-1 flex-col gap-2">
            <div className="flex h-5 items-center justify-between text-sm text-neutral-400">
              <span>
                {guildsQuery.isLoading
                  ? "Loading guilds..."
                  : `${filtered.length} ${filtered.length === 1 ? "guild" : "guilds"} recruiting${knowsRealm && !allRealms ? ` in ${myRealmName}` : ""}`}
                {hiddenOtherRealms > 0 && (
                  <>
                    {" · "}
                    <span className="text-[#cfc6ba]">
                      {hiddenOtherRealms} in other realms hidden
                    </span>{" "}
                    <button
                      type="button"
                      onClick={() => setAllRealms(true)}
                      className="text-[#d9b770] underline hover:text-[#f1d08a]"
                    >
                      Show
                    </button>
                  </>
                )}
              </span>
              <span className="text-[13px] text-neutral-500">
                {rankByHours ? "Best hours match first" : "Most active first"}
              </span>
            </div>
            <div className="bt-border flex flex-col gap-[6px] bg-black/30 px-3 py-2">
              <div className="flex items-center gap-2">
                <span className="ysabeauBold text-[15px] text-[#d9b770]">
                  When do you play?
                </span>
                <span className="text-[13px] text-neutral-400">
                  {formatActiveRanges(myHours) ||
                    `${getTimezoneLabel()}, click or drag the hours you are online`}
                </span>
                <div className="ml-auto flex gap-[6px]">
                  {HOUR_PRESETS.map((preset) => (
                    <ToggleChip
                      key={preset.label}
                      label={preset.label}
                      on={false}
                      onClick={() =>
                        setMyHours(
                          localRangeToUtcHours(preset.start, preset.end),
                        )
                      }
                    />
                  ))}
                  <ToggleChip
                    label="Clear"
                    on={false}
                    onClick={() => {
                      setMyHours([]);
                      setMinOverlap(0);
                    }}
                  />
                </div>
              </div>
              <ActiveHours value={myHours} onChange={setMyHours} />
              {!hasActiveHours && (
                <span className="text-[13px] text-neutral-500">
                  No guild has listed its hours yet. Set yours now and guilds
                  will be matched against them as they add theirs.
                </span>
              )}
            </div>
            <div className="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto">
              {filtered.map((guild) => (
                <button
                  key={guild.id}
                  type="button"
                  onClick={() => setSelectedId(guild.id)}
                  className={`bt-border flex w-full gap-3 p-3 text-left hover:bg-white/5 ${
                    guild.id === selected?.id
                      ? "bg-[#d9b770]/10 shadow-[inset_0_0_0_1px_rgba(217,183,112,0.6)]"
                      : "bg-black/30"
                  }`}
                >
                  <GuildEmblem
                    emblem={guild.emblem}
                    fallbackLabel={guild.name}
                    className="h-[48px] w-[32px] shrink-0"
                  />
                  <div className="flex min-w-0 flex-1 flex-col gap-[5px]">
                    <div className="flex items-baseline gap-[10px]">
                      <span className="ysabeauBold truncate text-base text-[#f2efe8]">
                        {guild.name}
                      </span>
                      <span
                        className={`whitespace-nowrap text-[13px] ${guild.access === "Open" ? "text-green-400" : "text-neutral-400"}`}
                      >
                        {guild.access === "Open" ? "Open" : "Application"}
                      </span>
                      {isOtherRealm(guild) && (
                        <span className="whitespace-nowrap text-[13px] text-[#93c5fd]">
                          {getRealmName(guild.realm)}
                        </span>
                      )}
                      <span className="ml-auto whitespace-nowrap text-[13px] text-neutral-400">
                        {guild.memberCount} members
                        {guild.onlineCount !== undefined && (
                          <span className="text-green-400">
                            {" "}
                            · {guild.onlineCount} online
                          </span>
                        )}
                      </span>
                    </div>
                    <span className="truncate text-sm text-[#b8b2aa]">
                      {guild.bio}
                    </span>
                    <div className="flex flex-wrap items-center gap-[6px]">
                      {guild.tags.map((tag) => (
                        <span
                          key={tag}
                          className="bt-border px-2 text-[13px] leading-[22px] text-[#b8b2aa]"
                        >
                          {tag}
                        </span>
                      ))}
                      {guild.activeHoursUtc &&
                        guild.activeHoursUtc.length > 0 && (
                          <span className="ml-1 text-[13px] text-neutral-400">
                            Active {formatActiveRanges(guild.activeHoursUtc)}
                          </span>
                        )}
                      {rankByHours && (
                        <OverlapBadge
                          score={overlapScore(guild.activeHoursUtc, myHours)}
                        />
                      )}
                      {guild.lookingFor && guild.lookingFor.length > 0 && (
                        <span className="ml-1 text-[13px] text-[#d9b770]">
                          Needs: {guild.lookingFor.join(", ")}
                        </span>
                      )}
                    </div>
                  </div>
                </button>
              ))}
              {!guildsQuery.isLoading && filtered.length === 0 && (
                <div className="bt-border flex flex-1 flex-col items-center justify-center gap-[10px] border-dashed p-10">
                  <span className="text-[15px] text-[#cfc6ba]">
                    {guilds.length === 0
                      ? "No guilds are recruiting yet."
                      : "No recruiting guilds match these filters."}
                  </span>
                  {filterActive && (
                    <BTTextButton height={26} onClick={clearFilters}>
                      Clear Filters
                    </BTTextButton>
                  )}
                </div>
              )}
            </div>
          </section>

          {selected && selectedApply && (
            <aside
              className={`${guildPanelClass} flex w-[310px] shrink-0 flex-col`}
            >
              <div className="bt-border-b flex items-center gap-3 px-4 pb-3 pt-[14px]">
                <GuildEmblem
                  emblem={selected.emblem}
                  fallbackLabel={selected.name}
                  className="h-[54px] w-[36px] shrink-0"
                />
                <div className="flex min-w-0 flex-col gap-[2px]">
                  <span className="ysabeauBold outlineText truncate text-[19px] text-white">
                    {selected.name}
                  </span>
                  <span className="truncate text-sm text-neutral-400">
                    Led by {selected.leaderName} · {selected.memberCount}{" "}
                    members
                  </span>
                </div>
              </div>
              <div className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto px-4 py-3">
                <p className="m-0 text-sm leading-[1.5] text-neutral-100">
                  {selected.bio}
                </p>
                <div className="grid grid-cols-2 gap-x-3 gap-y-[10px]">
                  <Stat label="Realm">{realmLabel(selected.realm)}</Stat>
                  <Stat label="Minimum Level">
                    {minLevelOf(selected) <= 1 ? "Any" : minLevelOf(selected)}
                  </Stat>
                  <Stat
                    label="Joining"
                    tone={
                      selected.access === "Open"
                        ? "text-green-400"
                        : "text-[#cfc6ba]"
                    }
                  >
                    {selected.access === "Open"
                      ? "Open, join instantly"
                      : "By application"}
                  </Stat>
                  <Stat label="Active Days">
                    {selected.activeDays?.join(", ") || "Not listed"}
                  </Stat>
                  {selected.onlineCount !== undefined && (
                    <Stat label="Online Now" tone="text-green-400">
                      {selected.onlineCount}
                    </Stat>
                  )}
                  {selected.keepClaim && (
                    <Stat label="Keep Claim">{selected.keepClaim}</Stat>
                  )}
                  {selected.lookingFor && selected.lookingFor.length > 0 && (
                    <Stat label="Looking For" tone="text-[#d9b770]">
                      {selected.lookingFor.join(", ")}
                    </Stat>
                  )}
                </div>
                {selected.activeHoursUtc &&
                  selected.activeHoursUtc.length > 0 && (
                    <div className="flex flex-col gap-[6px]">
                      <div className="flex items-baseline justify-between">
                        <span className="text-[13px] text-neutral-400">
                          Active hours (your time)
                        </span>
                        <span className="text-[13px] text-[#cfc6ba]">
                          {formatActiveRanges(selected.activeHoursUtc)}
                        </span>
                      </div>
                      <ActiveHours
                        value={selected.activeHoursUtc}
                        mine={myHours}
                      />
                      {rankByHours && (
                        <div className="flex items-center gap-2 text-[13px] text-neutral-400">
                          <span className="inline-block h-[3px] w-4 bg-[#7dd3fc]" />
                          Your hours
                          <OverlapBadge
                            score={overlapScore(
                              selected.activeHoursUtc,
                              myHours,
                            )}
                          />
                        </div>
                      )}
                    </div>
                  )}
                {selectedApply.canApply && selected.access !== "Open" && (
                  <div className="flex flex-col gap-[6px]">
                    <label
                      htmlFor="guild-apply-note"
                      className="ysabeauBold text-[15px] text-[#d9b770]"
                    >
                      Message to Officers
                    </label>
                    <textarea
                      id="guild-apply-note"
                      rows={4}
                      maxLength={300}
                      className="bt-border w-full resize-none bg-black/40 px-[10px] py-2 text-sm leading-[1.45] text-neutral-100 outline-none placeholder:text-neutral-500"
                      placeholder="Say hello, your play times, what you are looking for."
                      value={note}
                      onChange={(event) => setNote(event.target.value)}
                    />
                  </div>
                )}
                {selectedApply.message && (
                  <div className="bt-border bg-black/30 px-3 py-[10px] text-sm leading-[1.45] text-[#cfc6ba]">
                    {selectedApply.message}
                  </div>
                )}
              </div>
              <div className="bt-border-b border-b-0 border-t border-neutral-700/55 px-4 py-3">
                <BTTextButton
                  fullWidth
                  colorScheme="yellow"
                  disabled={!selectedApply.canApply || busy}
                  onClick={() => void join(selected)}
                >
                  {selected.hasApplied
                    ? "Request Sent"
                    : selected.access === "Open"
                      ? "Join Guild"
                      : "Request to Join"}
                </BTTextButton>
              </div>
            </aside>
          )}
        </div>
      )}

      {!guildsQuery.isError && tab === "applications" && (
        <div className="flex min-h-0 flex-1 flex-col gap-[10px] px-3 text-left">
          <span className="text-sm text-neutral-400">
            Officers review requests in their Recruitment tab. Accepted players
            receive a guild invite in game.
          </span>
          <div className="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto">
            {applications.map((guild) => (
              <div
                key={guild.id}
                className="bt-border flex items-center gap-[14px] bg-black/35 px-[14px] py-3"
              >
                <GuildEmblem
                  emblem={guild.emblem}
                  fallbackLabel={guild.name}
                  className="h-[42px] w-[28px] shrink-0"
                />
                <div className="flex flex-1 flex-col gap-[3px]">
                  <span className="ysabeauBold text-base text-[#f2efe8]">
                    {guild.name}
                  </span>
                  <span className="text-sm text-neutral-400">
                    {guild.memberCount} members · led by {guild.leaderName}
                  </span>
                </div>
                <span className="text-sm text-amber-400">Pending review</span>
              </div>
            ))}
            {applications.length === 0 && (
              <div className="bt-border flex flex-col items-center justify-center gap-[10px] border-dashed p-[60px]">
                <span className="text-[15px] text-[#cfc6ba]">
                  No open requests.
                </span>
                <BTTextButton height={26} onClick={() => setTab("browse")}>
                  Browse Guilds
                </BTTextButton>
              </div>
            )}
          </div>
        </div>
      )}

      <footer className="flex h-[36px] shrink-0 items-center gap-[10px] px-3">
        <span className="text-sm text-neutral-400">
          {inGuild ? `You are in ${playerInfo?.guildName}.` : ""}
        </span>
        <div className="flex-1" />
        {inGuild && (
          <BTTextButton
            onClick={() => void openWindow({ WindowName: "Guild" })}
          >
            Open My Guild
          </BTTextButton>
        )}
      </footer>
    </div>
  );
}

const MY_HOURS_KEY = "guildFinderMyHours";

const OVERLAP_OPTIONS = [
  { value: 0, label: "Any" },
  { value: 50, label: "50%+" },
  { value: 75, label: "75%+" },
];

const readMyHours = (): number[] => {
  try {
    const parsed = JSON.parse(localStorage.getItem(MY_HOURS_KEY) || "[]");
    return Array.isArray(parsed)
      ? parsed.filter((h) => Number.isInteger(h) && h >= 0 && h < 24)
      : [];
  } catch {
    return [];
  }
};

/** How much of a guild's active time is inside the player's own hours. */
function OverlapBadge({ score }: { score?: number }) {
  if (score === undefined) {
    return null;
  }
  const percent = Math.round(score * 100);
  const [tone, label] =
    percent >= 75
      ? ["text-green-400", "good fit"]
      : percent >= 50
        ? ["text-amber-400", "partial fit"]
        : ["text-[#d9a099]", "poor fit"];
  return (
    <span className={`text-[13px] ${tone}`}>
      {percent}% in your hours ({label})
    </span>
  );
}

function FilterGroup({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}) {
  return (
    <div className="flex flex-col gap-2">
      <SectionTitle>{title}</SectionTitle>
      <div className="flex flex-wrap gap-[6px]">{children}</div>
    </div>
  );
}

export default GuildFinderWindow;
