import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  AvailabilityBoard,
  MyAvailability,
  type PlannerAvailability,
  type PlannerInvitation,
} from "./GroupAvailability";

// Keep this transport-independent view aligned with blackthorn-website/components/groups/GroupPlanner.tsx.
export interface PlannerCharacter {
  id: string;
  name: string;
  level: number;
  realm: number;
  classId: number;
  className?: string;
  guildName?: string | null;
  inAlliance?: boolean;
}
export interface PlannerRole {
  id: string;
  name: string;
  capacity: number;
  accepted: number;
}
export interface PlannerApplication {
  id: string;
  characterName: string;
  className?: string;
  level?: number;
  role: string;
  accepted: boolean;
  isMine: boolean;
  online: boolean;
}
export interface PlannerPosting {
  id: string;
  objective: string;
  leader: string;
  realm: number;
  activity: string;
  activityCategory?: string;
  minLevel: number;
  maxLevel: number;
  startTime: string;
  endTime?: string | null;
  notes?: string;
  discordName?: string;
  isOwner: boolean;
  leaderOnline: boolean;
  /** "Friends", "Guild"...; absent for public groups. */
  visibility?: string | null;
  visibilityFlags?: number;
  roles: PlannerRole[];
  requests: PlannerApplication[];
}
export interface PlannerResponse {
  success: boolean;
  error?: string;
  message?: string;
  postingId?: string;
  characters?: PlannerCharacter[];
  postings?: PlannerPosting[];
  availability?: PlannerAvailability[];
  invitations?: PlannerInvitation[];
}
export type PlannerTransport = (
  command: Record<string, unknown>,
) => Promise<PlannerResponse>;
const realms = ["", "Albion", "Midgard", "Hibernia"];
const activityOptions = [
  { value: 1, label: "RvR" },
  { value: 2, label: "PvE leveling" },
  { value: 3, label: "Dragon raid" },
  { value: 4, label: "Darkness Falls" },
  { value: 5, label: "Thidranki" },
  { value: 6, label: "Keep siege" },
  { value: 7, label: "Relic raid" },
  { value: 8, label: "Questing" },
  { value: 9, label: "Other" },
];
const activityValues: Record<string, number> = {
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
const roleOptions = [
  { value: 0, label: "Any" },
  { value: 1, label: "Heals" },
  { value: 2, label: "Tank" },
  { value: 3, label: "Melee" },
  { value: 4, label: "Caster" },
  { value: 5, label: "Speed" },
  { value: 6, label: "Bomb" },
  { value: 7, label: "AoE" },
  { value: 8, label: "Stealth" },
  { value: 9, label: "DPS" },
];
export const activityCategory = (p: PlannerPosting) =>
  p.activityCategory ||
  (["RvR", "Thidranki", "KeepSiege", "RelicRaid"].includes(p.activity)
    ? "RvR"
    : ["Any", "Other", "ServerEvent"].includes(p.activity)
      ? "PvE / RvR"
      : "PvE");
const input =
  "w-full rounded-md border border-neutral-600 bg-neutral-950 px-3 py-2 text-sm text-neutral-100 focus:outline-none focus:ring-2 focus:ring-neutral-400";
const buttonBase =
  "rounded-md border border-neutral-600 px-3 py-2 text-xs font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-neutral-300 disabled:cursor-not-allowed disabled:opacity-40";
const button = `${buttonBase} bg-neutral-800 text-neutral-100 hover:bg-neutral-700`;
const primary = `${buttonBase} bg-neutral-200 text-neutral-950 hover:bg-white`;
const localDate = (date: Date) =>
  new Date(date.getTime() - date.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 16);
const dateLabel = (value: string) =>
  new Date(value).toLocaleString([], {
    weekday: "short",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });

export const hasRoleQuotas = (posting: PlannerPosting) =>
  posting.roles.some((r) => r.name !== "Any");
export const characterLabel = (c: PlannerCharacter) =>
  `${c.name} · L${c.level} ${c.className || "Unknown class"}`;

export default function GroupPlanner({
  request,
  compact = false,
  initialPlan = "",
  websiteUrl = "https://blackthorn-daoc.com/groups",
  cacheScope = "launcher",
  initialView = "browse",
}: {
  request: PlannerTransport;
  compact?: boolean;
  initialPlan?: string;
  websiteUrl?: string;
  cacheScope?: string;
  initialView?: "browse" | "mine" | "players";
}) {
  const cache = useQueryClient();
  const [view, setView] = useState<"browse" | "mine" | "players">(initialView);
  const [realm, setRealm] = useState(0);
  const [level, setLevel] = useState("");
  const [activity, setActivity] = useState("");
  const [from, setFrom] = useState("");
  const [until, setUntil] = useState("");
  const [selected, setSelected] = useState(initialPlan);
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState(false);
  const [characterId, setCharacterId] = useState("");
  const [roleId, setRoleId] = useState("");
  const [notice, setNotice] = useState("");
  const [cancelId, setCancelId] = useState("");
  useEffect(() => {
    if (initialPlan) setSelected(initialPlan);
  }, [initialPlan]);
  useEffect(() => {
    setView(initialView);
  }, [initialView]);
  const query = useQuery({
    queryKey: ["group-planner", cacheScope],
    queryFn: async () => {
      const result = await request({ action: "list" });
      if (!result.success)
        throw new Error(result.error || "Could not load the group planner.");
      return result;
    },
    refetchInterval: 30000,
    retry: false,
  });
  const mutation = useMutation({
    mutationFn: async (command: Record<string, unknown>) => {
      const result = await request(command);
      if (!result.success)
        throw new Error(
          result.error || "The planner could not complete this action.",
        );
      return result;
    },
    onSuccess: async (result) => {
      setNotice(result.message || "Updated.");
      setCreating(false);
      setEditing(false);
      setCancelId("");
      if (result.postingId) setSelected(result.postingId);
      await cache.invalidateQueries({ queryKey: ["group-planner"] });
    },
  });
  const act = (command: Record<string, unknown>) => {
    setNotice("");
    mutation.reset();
    mutation.mutate(command);
  };
  const characters = query.data?.characters || [];
  const postings = query.data?.postings || [];
  const filtered = postings.filter(
    (p) =>
      (!realm || realm === p.realm) &&
      (!level ||
        (Number(level) >= p.minLevel && Number(level) <= (p.maxLevel || 50))) &&
      (!activity || activityCategory(p).includes(activity)) &&
      (!from || new Date(p.startTime) >= new Date(from)) &&
      (!until || new Date(p.startTime) <= new Date(until)) &&
      (view === "browse" || p.isOwner || p.requests.some((r) => r.isMine)),
  );
  const posting = postings.find((p) => p.id === selected);
  const mine = posting?.requests.find((r) => r.isMine);
  const eligible = characters.filter(
    (c) =>
      c.realm === posting?.realm &&
      c.level >= posting.minLevel &&
      (!posting.maxLevel || c.level <= posting.maxLevel),
  );
  const selectedCharacter =
    eligible.find((c) => c.id === characterId)?.id || eligible[0]?.id || "";
  const availableRoles =
    posting?.roles.filter((r) => r.accepted < r.capacity) || [];
  const selectedRole =
    availableRoles.find((r) => r.id === roleId)?.id ||
    availableRoles[0]?.id ||
    "";
  const error = mutation.error || query.error;
  const pending = mutation.isPending;

  return (
    <section
      aria-label="Group planner"
      className={`flex min-h-0 flex-1 flex-col text-left text-neutral-100 ${compact ? "overflow-y-auto p-2 text-xs" : "text-sm"}`}
    >
      {!compact && (
        <header className="mb-5">
          <h1 className="text-2xl font-semibold tracking-tight">
            Group finder
          </h1>
          <p className="mt-1 text-sm text-neutral-400">
            Plan ahead. Meet in game with /grp or /btgrp.
          </p>
        </header>
      )}
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <div className="flex gap-1 rounded-md border border-neutral-700 bg-neutral-950 p-1">
          {(["browse", "players", "mine"] as const).map((tab) => (
            <button
              key={tab}
              className={`rounded px-3 py-1.5 text-xs ${view === tab ? "bg-neutral-700 text-white" : "text-neutral-400"}`}
              onClick={() => {
                setView(tab);
                setSelected("");
                setCreating(false);
                setEditing(false);
              }}
            >
              {tab === "browse"
                ? "Find a group"
                : tab === "players"
                  ? "Find players"
                  : "My plans"}
            </button>
          ))}
        </div>
        <div className="flex gap-2">
          <button
            className={button}
            disabled={query.isFetching}
            onClick={() => void query.refetch()}
          >
            Refresh
          </button>
          <button
            className={primary}
            disabled={!characters.length}
            onClick={() => {
              setCreating(true);
              setEditing(false);
              setSelected("");
              mutation.reset();
            }}
          >
            + Plan a group
          </button>
        </div>
      </div>
      {error && (
        <div
          role="alert"
          className="mb-3 rounded-md border border-red-900 bg-red-950/30 p-3 text-red-200"
        >
          {(error as Error).message}{" "}
          <button
            className="ml-2 underline"
            onClick={() => void query.refetch()}
          >
            Retry
          </button>
        </div>
      )}
      {notice && (
        <p
          role="status"
          className="mb-3 rounded-md border border-neutral-600 bg-neutral-800 p-3"
        >
          {notice}
        </p>
      )}
      {query.isPending ? (
        <p role="status" className="p-8 text-center text-neutral-400">
          Loading group plans…
        </p>
      ) : creating ? (
        <PlanForm
          characters={characters}
          busy={pending}
          posting={editing ? posting : undefined}
          editing={editing}
          onCancel={() => {
            setCreating(false);
            setEditing(false);
          }}
          onSubmit={act}
        />
      ) : posting ? (
        <div className="rounded-lg border border-neutral-700 bg-neutral-900 p-4">
          <div className="mb-3 flex items-center justify-between gap-3">
            <button
              className="text-xs text-neutral-400 hover:text-white"
              onClick={() => {
                setSelected("");
                setCancelId("");
                setEditing(false);
              }}
            >
              ← All plans
            </button>
            <span className="text-xs text-neutral-400">
              {realms[posting.realm]} · {activityCategory(posting)}
              {posting.visibility ? ` · ${posting.visibility} only` : ""}
            </span>
          </div>
          <h2 className="text-xl font-semibold tracking-tight">
            {posting.objective}
          </h2>
          <p className="mt-2 text-neutral-400">
            {dateLabel(posting.startTime)}{" "}
            <span className="text-xs">(your time)</span> · Levels{" "}
            {posting.minLevel}–{posting.maxLevel || 50}
          </p>
          <div className="my-4 flex flex-wrap items-center justify-between gap-2 border-y border-neutral-700 py-3">
            <p>
              Led by <strong>{posting.leader}</strong>{" "}
              <span className="ml-2 text-xs text-neutral-400">
                {posting.leaderOnline ? "In game" : "Offline"}
              </span>
            </p>
            <button
              className={button}
              onClick={() => {
                void navigator.clipboard
                  .writeText(
                    `${websiteUrl}?plan=${encodeURIComponent(posting.id)}`,
                  )
                  .then(() =>
                    setNotice(
                      "Plan link copied. Share it with your group or in Discord.",
                    ),
                  )
                  .catch(() =>
                    setNotice(
                      `Share this link: ${websiteUrl}?plan=${posting.id}`,
                    ),
                  );
              }}
            >
              Copy invite link
            </button>
          </div>
          {hasRoleQuotas(posting) ? (
            <div className="mb-4 flex flex-wrap gap-2">
              {posting.roles.map((role) => (
                <span
                  key={role.id}
                  className="rounded border border-neutral-600 bg-neutral-950 px-3 py-2 text-xs"
                >
                  {role.name}{" "}
                  <strong className="ml-2">
                    {role.accepted}/{role.capacity}
                  </strong>
                </span>
              ))}
            </div>
          ) : (
            <p className="mb-4 text-sm text-neutral-400">
              {posting.roles.reduce(
                (sum, r) => sum + Math.max(0, r.capacity - r.accepted),
                0,
              )}{" "}
              places left · All classes welcome
            </p>
          )}
          <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-neutral-400">
            Roster & applications
          </h3>
          <div className="mb-4 divide-y divide-neutral-800 rounded-md border border-neutral-700">
            <div className="flex justify-between px-3 py-2">
              <span>{posting.leader}</span>
              <span className="text-neutral-400">Leader</span>
            </div>
            {posting.requests.map((application) => (
              <div
                key={application.id}
                className="flex flex-wrap items-center justify-between gap-2 px-3 py-2"
              >
                <div>
                  <span>
                    {application.characterName}
                    {application.isMine ? " (you)" : ""}
                  </span>
                  <span className="ml-2 text-xs text-neutral-400">
                    {application.level ? `L${application.level} ` : ""}
                    {application.className || "Unknown class"} ·{" "}
                    {application.accepted ? "Reserved" : "Pending"}
                    {application.online ? " · In game" : ""}
                  </span>
                </div>
                {posting.isOwner && (
                  <div className="flex gap-1">
                    {!application.accepted && (
                      <button
                        disabled={pending}
                        className={button}
                        onClick={() =>
                          act({
                            action: "accept",
                            postingId: posting.id,
                            requestId: application.id,
                          })
                        }
                      >
                        Accept
                      </button>
                    )}
                    {application.accepted && (
                      <button
                        disabled={
                          pending ||
                          !application.online ||
                          !posting.leaderOnline
                        }
                        className={button}
                        onClick={() =>
                          act({
                            action: "invite",
                            postingId: posting.id,
                            requestId: application.id,
                          })
                        }
                      >
                        Invite in game
                      </button>
                    )}
                    <button
                      disabled={pending}
                      className={button}
                      onClick={() =>
                        act({
                          action: "reject",
                          postingId: posting.id,
                          requestId: application.id,
                        })
                      }
                    >
                      {application.accepted ? "Kick" : "Decline"}
                    </button>
                  </div>
                )}
              </div>
            ))}
          </div>
          {posting.isOwner ? (
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="text-xs text-neutral-400">
                Accept applicants to reserve their places, then invite them when
                you're both in game.
              </span>
              {cancelId === posting.id ? (
                <div className="flex gap-2">
                  <button
                    disabled={pending}
                    className={button}
                    onClick={() =>
                      act({ action: "cancel", postingId: posting.id })
                    }
                  >
                    Confirm cancellation
                  </button>
                  <button className={button} onClick={() => setCancelId("")}>
                    Keep plan
                  </button>
                </div>
              ) : (
                <div className="flex flex-wrap gap-2">
                  <button
                    className={button}
                    onClick={() => {
                      setEditing(true);
                      setCreating(true);
                    }}
                  >
                    Edit plan
                  </button>
                  <button
                    className={button}
                    onClick={() => setCancelId(posting.id)}
                  >
                    Cancel plan
                  </button>
                </div>
              )}
            </div>
          ) : mine ? (
            <div className="flex items-center justify-between gap-3">
              <p className="text-neutral-300">
                {mine.accepted
                  ? "Your place is reserved. Be ready at the planned time."
                  : "Application sent. Waiting for the leader's decision."}
              </p>
              <button
                disabled={pending}
                className={button}
                onClick={() =>
                  act({
                    action: "withdraw",
                    postingId: posting.id,
                    requestId: mine.id,
                  })
                }
              >
                Withdraw
              </button>
            </div>
          ) : (
            <div className="rounded-md border border-neutral-600 bg-neutral-950 p-3">
              <p className="mb-3 text-sm font-medium">Apply for a place</p>
              {eligible.length === 0 ? (
                <p className="text-neutral-400">
                  You need a character in {realms[posting.realm]}, levels{" "}
                  {posting.minLevel}–{posting.maxLevel || 50}.
                </p>
              ) : availableRoles.length === 0 ? (
                <p className="text-neutral-400">All places are reserved.</p>
              ) : (
                <div className="flex flex-wrap items-end gap-2">
                  <label className="min-w-0 flex-1 text-xs text-neutral-400">
                    Character
                    <select
                      className={`${input} mt-1`}
                      value={selectedCharacter}
                      onChange={(e) => setCharacterId(e.target.value)}
                    >
                      {eligible.map((c) => (
                        <option key={c.id} value={c.id}>
                          {characterLabel(c)}
                        </option>
                      ))}
                    </select>
                  </label>
                  {hasRoleQuotas(posting) && (
                    <label className="min-w-0 flex-1 text-xs text-neutral-400">
                      Requested role
                      <select
                        aria-label="Requested role"
                        className={`${input} mt-1`}
                        value={selectedRole}
                        onChange={(e) => setRoleId(e.target.value)}
                      >
                        {availableRoles.map((r) => (
                          <option key={r.id} value={r.id}>
                            {r.name} · {r.capacity - r.accepted} open
                          </option>
                        ))}
                      </select>
                    </label>
                  )}
                  <button
                    disabled={pending}
                    className={primary}
                    onClick={() =>
                      act({
                        action: "apply",
                        postingId: posting.id,
                        characterId: selectedCharacter,
                        roleId: selectedRole,
                      })
                    }
                  >
                    {pending ? "Sending…" : "Apply to group"}
                  </button>
                </div>
              )}
            </div>
          )}
        </div>
      ) : view === "players" ? (
        <AvailabilityBoard
          characters={characters}
          postings={postings}
          availability={query.data?.availability || []}
          invitations={query.data?.invitations || []}
          busy={pending}
          act={act}
        />
      ) : (
        <>
          {view === "mine" && (
            <MyAvailability
              characters={characters}
              postings={postings}
              availability={query.data?.availability || []}
              invitations={query.data?.invitations || []}
              busy={pending}
              act={act}
              onView={setSelected}
            />
          )}
          {selected && (
            <p role="status" className="mb-3 text-neutral-400">
              This plan is no longer available in your characters' realms.
            </p>
          )}
          <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-3">
            <label className="text-xs text-neutral-400">
              Realm
              <select
                aria-label="Filter by realm"
                className={`${input} mt-1`}
                value={realm}
                onChange={(e) => setRealm(Number(e.target.value))}
              >
                {[0, 1, 2, 3].map((r) => (
                  <option key={r} value={r}>
                    {r ? realms[r] : "All realms"}
                  </option>
                ))}
              </select>
            </label>
            <label className="text-xs text-neutral-400">
              Your level
              <input
                aria-label="Filter by level"
                className={`${input} mt-1`}
                type="number"
                min="1"
                max="50"
                placeholder="Any level"
                value={level}
                onChange={(e) => setLevel(e.target.value)}
              />
            </label>
            <label className="text-xs text-neutral-400">
              Activity
              <select
                aria-label="Filter by activity"
                className={`${input} mt-1`}
                value={activity}
                onChange={(e) => setActivity(e.target.value)}
              >
                <option value="">PvE & RvR</option>
                <option>PvE</option>
                <option>RvR</option>
              </select>
            </label>
          </div>
          <details className="mb-4 text-xs text-neutral-400">
            <summary className="cursor-pointer">
              Playtime{from || until ? " · filtered" : " · any time"}
            </summary>
            <div className="mt-3 grid gap-3 sm:grid-cols-2">
              <label>
                Starts after (your time)
                <input
                  type="datetime-local"
                  className={`${input} mt-1`}
                  value={from}
                  onChange={(e) => setFrom(e.target.value)}
                />
              </label>
              <label>
                Starts before (your time)
                <input
                  type="datetime-local"
                  className={`${input} mt-1`}
                  value={until}
                  onChange={(e) => setUntil(e.target.value)}
                />
              </label>
            </div>
          </details>
          <div className="mb-2 flex items-center justify-between text-xs text-neutral-400">
            <p>
              {filtered.length} {view === "mine" ? "of your plans" : "groups"} ·
              select a row for details
            </p>
            {realm || level || activity || from || until ? (
              <button
                className="underline"
                onClick={() => {
                  setRealm(0);
                  setLevel("");
                  setActivity("");
                  setFrom("");
                  setUntil("");
                }}
              >
                Clear filters
              </button>
            ) : null}
          </div>
          {!filtered.length ? (
            <div className="rounded-lg border border-dashed border-neutral-700 p-6 text-center text-neutral-400">
              {characters.length
                ? "No groups match. Adjust your filters or plan a group."
                : "Create a character in game to start planning."}
            </div>
          ) : (
            <div className="overflow-hidden rounded-lg border border-neutral-700">
              <div
                aria-hidden="true"
                className="grid grid-cols-[1fr_1fr_1fr_1rem] gap-2 bg-neutral-950 px-4 py-2 text-xs text-neutral-400"
              >
                <span>Level range</span>
                <span>Activity</span>
                <span>Spaces left</span>
                <span />
              </div>
              {filtered.map((p) => {
                const spaces = p.roles.reduce(
                  (sum, r) => sum + Math.max(0, r.capacity - r.accepted),
                  0,
                );
                return (
                  <button
                    key={p.id}
                    data-testid={`group-${p.id}`}
                    aria-label={`Levels ${p.minLevel}–${p.maxLevel || 50}, ${activityCategory(p)}, ${spaces} spaces left`}
                    className="grid w-full grid-cols-[1fr_1fr_1fr_1rem] items-center gap-2 border-t border-neutral-700 bg-neutral-900 px-4 py-4 text-left hover:bg-neutral-800 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-[-2px] focus-visible:outline-neutral-300"
                    onClick={() => {
                      setSelected(p.id);
                      setRoleId("");
                      setCharacterId("");
                      setNotice("");
                      mutation.reset();
                    }}
                  >
                    <span className="font-semibold">
                      {p.minLevel}–{p.maxLevel || 50}
                    </span>
                    <span
                      className={`w-fit rounded px-2 py-1 text-xs font-semibold ${activityCategory(p) === "RvR" ? "bg-rose-950 text-rose-200" : "bg-emerald-950 text-emerald-200"}`}
                    >
                      {activityCategory(p)}
                    </span>
                    <span
                      className={
                        spaces ? "text-neutral-100" : "text-neutral-500"
                      }
                    >
                      {spaces || "Full"}
                    </span>
                    <span aria-hidden="true" className="text-neutral-500">
                      ›
                    </span>
                  </button>
                );
              })}
            </div>
          )}
        </>
      )}
      <p className="mt-4 text-xs leading-relaxed text-neutral-500">
        Plans and applications sync every 30 seconds. A reservation saves your
        place; it does not join an in-game group automatically.
      </p>
    </section>
  );
}

// Server LfgVisibility flags: friends 1, guild 2, alliance 4.
const visibilityChoices = [
  { value: 0, label: "Everyone", needs: "" },
  { value: 1, label: "Friends only", needs: "" },
  { value: 2, label: "Guild only", needs: "guild" },
  { value: 3, label: "Friends and guild", needs: "guild" },
  { value: 4, label: "Alliance only", needs: "alliance" },
  { value: 5, label: "Friends and alliance", needs: "alliance" },
];

function PlanForm({
  characters,
  busy,
  posting,
  editing = false,
  onCancel,
  onSubmit,
}: {
  characters: PlannerCharacter[];
  busy: boolean;
  posting?: PlannerPosting;
  editing?: boolean;
  onCancel: () => void;
  onSubmit: (command: Record<string, unknown>) => void;
}) {
  const existingLeader = posting
    ? characters.find(
        (candidate) =>
          candidate.name.toLowerCase() === posting.leader.toLowerCase(),
      )
    : undefined;
  const [character, setCharacter] = useState(
    existingLeader?.id || characters[0]?.id || "",
  );
  const [objective, setObjective] = useState(posting?.objective || "");
  const [activity, setActivity] = useState(
    activityValues[posting?.activity || ""] || 2,
  );
  const [start, setStart] = useState(() =>
    posting?.startTime
      ? localDate(new Date(posting.startTime))
      : localDate(new Date(Date.now() + 3600000)),
  );
  const [end, setEnd] = useState(() =>
    posting?.endTime ? localDate(new Date(posting.endTime)) : "",
  );
  const [min, setMin] = useState(posting?.minLevel || 1);
  const [max, setMax] = useState(posting?.maxLevel || 50);
  const [roles, setRoles] = useState<
    Array<{ id?: string; role: number; countNeeded: number }>
  >(
    posting?.roles.length
      ? posting.roles.map((role) => ({
          id: role.id,
          role:
            roleOptions.find((option) => option.label === role.name)?.value ||
            0,
          countNeeded: role.capacity,
        }))
      : [{ role: 0, countNeeded: 7 }],
  );
  const [notes, setNotes] = useState(posting?.notes || "");
  const [discordName, setDiscordName] = useState(posting?.discordName || "");
  const initialVisibility =
    posting?.visibilityFlags ??
    (posting?.visibility || "").split(",").reduce((flags, value) => {
      const label = value.trim().toLowerCase();
      if (label === "friends") return flags | 1;
      if (label === "guild") return flags | 2;
      if (label === "alliance") return flags | 4;
      return flags;
    }, 0);
  const [visibility, setVisibility] = useState(initialVisibility);
  const leader = characters.find((c) => c.id === character);
  const choices = visibilityChoices.filter(
    (choice) =>
      !choice.needs ||
      (choice.needs === "guild" && !!leader?.guildName) ||
      (choice.needs === "alliance" &&
        !!leader?.guildName &&
        leader.inAlliance) ||
      (editing && !!(initialVisibility & choice.value)),
  );
  const allowedVisibility =
    (editing ? initialVisibility : 0) |
    (leader?.guildName ? 2 : 0) |
    (leader?.guildName && leader.inAlliance ? 4 : 0) |
    1;
  const shownVisibility = visibility & allowedVisibility;
  const places = roles.reduce((sum, role) => sum + role.countNeeded, 0);
  const roleProblem =
    roles.length === 0
      ? "Add at least one role."
      : roles.some(
            (role) =>
              role.countNeeded < 1 ||
              role.countNeeded > 7 ||
              roles.some((other) => other !== role && other.role === role.role),
          )
        ? "Choose unique roles with 1-7 places each."
        : places > 7
          ? "A group holds eight players including its leader."
          : "";
  const startDate = new Date(start);
  const endDate = end ? new Date(end) : null;
  const timeProblem =
    Number.isNaN(startDate.getTime()) ||
    startDate.getTime() < Date.now() - 5 * 60000
      ? "Choose a valid start time in the future."
      : endDate &&
          (Number.isNaN(endDate.getTime()) ||
            endDate.getTime() <= startDate.getTime() ||
            endDate.getTime() > startDate.getTime() + 24 * 60 * 60000)
        ? "Choose an end time after the start, at most 24 hours later."
        : "";
  const discordProblem =
    discordName.trim() &&
    !/^@?[A-Za-z0-9_.]{2,32}(#\d{4})?$/.test(discordName.trim())
      ? "Enter a valid Discord username."
      : "";
  const currentActivityOption = activityOptions.find(
    (option) => option.value === activity,
  );
  const activityChoices = currentActivityOption
    ? activityOptions
    : [
        ...activityOptions,
        { value: activity, label: posting?.activity || "Existing activity" },
      ];
  const addRole = () => {
    const next = roleOptions.find(
      (option) => !roles.some((role) => role.role === option.value),
    );
    if (next) setRoles([...roles, { role: next.value, countNeeded: 1 }]);
  };
  const removeRole = (index: number) =>
    setRoles((current) =>
      current.filter((_, roleIndex) => roleIndex !== index),
    );
  return (
    <form
      className="rounded-lg border border-neutral-700 bg-neutral-900 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        onSubmit({
          action: editing ? "update" : "create",
          ...(editing
            ? { postingId: posting?.id }
            : { characterId: character }),
          objective,
          activityType: activity,
          startTime: startDate.toISOString(),
          ...(endDate
            ? { endTime: endDate.toISOString(), clearEndTime: false }
            : editing
              ? { clearEndTime: true }
              : {}),
          minLevel: min,
          maxLevel: max,
          notes,
          discordName: discordName.trim().replace(/^@/, ""),
          roles,
          visibility: shownVisibility,
        });
      }}
    >
      <h2 className="mb-1 text-xl font-semibold">
        {editing ? "Edit your group plan" : "Plan your next group"}
      </h2>
      <p className="mb-5 text-xs text-neutral-400">
        {editing
          ? "Update the plan details; accepted players keep their reservations unless their role is removed."
          : "Pick a time, leave space for your party, and let players apply while you're offline."}
      </p>
      <div className="grid gap-4 sm:grid-cols-2">
        <label className="text-xs text-neutral-400">
          Group leader
          {editing ? (
            <div className={`${input} mt-1 text-neutral-300`}>
              {posting?.leader || leader?.name || "Current leader"}
            </div>
          ) : (
            <select
              required
              className={`${input} mt-1`}
              value={character}
              onChange={(e) => setCharacter(e.target.value)}
            >
              {characters.map((c) => (
                <option key={c.id} value={c.id}>
                  {characterLabel(c)} · {realms[c.realm]}
                </option>
              ))}
            </select>
          )}
        </label>
        <label className="text-xs text-neutral-400">
          Activity
          <select
            className={`${input} mt-1`}
            value={activity}
            onChange={(e) => setActivity(Number(e.target.value))}
          >
            {activityChoices.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>
        <label className="text-xs text-neutral-400 sm:col-span-2">
          Who can see this
          <select
            className={`${input} mt-1`}
            value={shownVisibility}
            onChange={(e) => setVisibility(Number(e.target.value))}
          >
            {choices.map((choice) => (
              <option key={choice.value} value={choice.value}>
                {choice.label}
                {choice.needs && leader?.guildName
                  ? ` (${leader.guildName})`
                  : ""}
              </option>
            ))}
          </select>
        </label>
        <label className="text-xs text-neutral-400 sm:col-span-2">
          What's the plan?
          <input
            required
            maxLength={100}
            placeholder="e.g. Friday evening dungeon run"
            className={`${input} mt-1`}
            value={objective}
            onChange={(e) => setObjective(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400 sm:col-span-2">
          Details and setup (optional)
          <textarea
            rows={3}
            maxLength={1000}
            className={`${input} mt-1`}
            placeholder="e.g. Looking for a tank and two healers. Bring speed."
            value={notes}
            onChange={(e) => setNotes(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400 sm:col-span-2">
          Discord username (optional)
          <input
            maxLength={40}
            className={`${input} mt-1`}
            placeholder="So players can message you"
            value={discordName}
            onChange={(e) => setDiscordName(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400">
          Start time · {Intl.DateTimeFormat().resolvedOptions().timeZone}
          <input
            required
            type="datetime-local"
            min={localDate(new Date())}
            max={localDate(new Date(Date.now() + 21 * 86400000))}
            className={`${input} mt-1`}
            value={start}
            onChange={(e) => setStart(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400">
          End time (optional)
          <input
            type="datetime-local"
            min={start}
            max={localDate(new Date(new Date(start).getTime() + 24 * 3600000))}
            className={`${input} mt-1`}
            value={end}
            onChange={(e) => setEnd(e.target.value)}
          />
        </label>
        <div className="grid grid-cols-2 gap-2">
          <label className="text-xs text-neutral-400">
            Minimum level
            <input
              required
              type="number"
              min={1}
              max={max}
              className={`${input} mt-1`}
              value={min}
              onChange={(e) => setMin(Number(e.target.value))}
            />
          </label>
          <label className="text-xs text-neutral-400">
            Maximum level
            <input
              required
              type="number"
              min={min}
              max={50}
              className={`${input} mt-1`}
              value={max}
              onChange={(e) => setMax(Number(e.target.value))}
            />
          </label>
        </div>
      </div>
      <div className="my-5 border-y border-neutral-700 py-4">
        {editing ? (
          <>
            <span className="text-sm font-semibold">Roles and places</span>
            <div className="mt-3 space-y-2">
              {roles.map((role, index) => (
                <div
                  className="flex flex-wrap items-center gap-2"
                  key={role.id || index}
                >
                  <select
                    className={`${input} !w-36`}
                    value={role.role}
                    onChange={(e) =>
                      setRoles((current) =>
                        current.map((item, roleIndex) =>
                          roleIndex === index
                            ? { ...item, role: Number(e.target.value) }
                            : item,
                        ),
                      )
                    }
                  >
                    {roleOptions.map((option) => (
                      <option
                        key={option.value}
                        value={option.value}
                        disabled={roles.some(
                          (other, otherIndex) =>
                            otherIndex !== index && other.role === option.value,
                        )}
                      >
                        {option.label}
                      </option>
                    ))}
                  </select>
                  <input
                    aria-label={`${roleOptions.find((option) => option.value === role.role)?.label || "Role"} places`}
                    type="number"
                    min={1}
                    max={7}
                    className={`${input} !w-20`}
                    value={role.countNeeded}
                    onChange={(e) =>
                      setRoles((current) =>
                        current.map((item, roleIndex) =>
                          roleIndex === index
                            ? {
                                ...item,
                                countNeeded: Number(e.target.value) || 0,
                              }
                            : item,
                        ),
                      )
                    }
                  />
                  {roles.length > 1 && (
                    <button
                      type="button"
                      className={button}
                      onClick={() => removeRole(index)}
                    >
                      Remove
                    </button>
                  )}
                </div>
              ))}
              <button
                type="button"
                className={button}
                disabled={roles.length >= roleOptions.length}
                onClick={addRole}
              >
                Add role
              </button>
            </div>
            <p className="mt-2 text-xs text-neutral-400">
              {places}/7 places configured. Accepted players must remain within
              their role's capacity.
            </p>
          </>
        ) : (
          <label className="flex items-center gap-3 text-sm font-semibold">
            Places to fill
            <input
              aria-label="Places to fill"
              required
              type="number"
              min={1}
              max={7}
              className={`${input} !w-24`}
              value={roles[0]?.countNeeded || 0}
              onChange={(e) =>
                setRoles([
                  { role: 0, countNeeded: Number(e.target.value) || 0 },
                ])
              }
            />
          </label>
        )}
        <p className="mt-2 text-xs text-neutral-400">
          Up to seven other players. Review each applicant's class and level
          before accepting.
        </p>
      </div>
      {(roleProblem || timeProblem || discordProblem) && (
        <p role="alert" className="mb-4 text-sm text-red-300">
          {roleProblem || timeProblem || discordProblem}
        </p>
      )}
      <div className="flex justify-end gap-2">
        <button type="button" className={button} onClick={onCancel}>
          Back
        </button>
        <button
          disabled={
            busy ||
            places < 1 ||
            places > 7 ||
            (!editing && !character) ||
            !!roleProblem ||
            !!timeProblem ||
            !!discordProblem ||
            !objective.trim()
          }
          className={primary}
        >
          {busy ? "Saving…" : editing ? "Save changes" : "Create group plan"}
        </button>
      </div>
    </form>
  );
}
