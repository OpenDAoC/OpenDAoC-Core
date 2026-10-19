import { useEffect, useState } from "react";
import type { PlannerCharacter, PlannerPosting } from "./GroupPlanner";
import {
  activityCategory,
  characterLabel,
  hasRoleQuotas,
} from "./GroupPlanner";

export interface PlannerAvailability {
  id: string;
  realm: number;
  activityCategory: string;
  startTime: string;
  endTime: string;
  isMine: boolean;
  anyCharacter: boolean;
  characters: PlannerCharacter[];
}
export interface PlannerInvitation {
  id: string;
  availabilityId: string;
  postingId: string;
  roleId: string;
  role: string;
  isRecipient: boolean;
}
interface Props {
  characters: PlannerCharacter[];
  postings: PlannerPosting[];
  availability: PlannerAvailability[];
  invitations: PlannerInvitation[];
  busy: boolean;
  act: (command: Record<string, unknown>) => void;
}
const realms = ["", "Albion", "Midgard", "Hibernia"];
const input =
  "mt-1 w-full min-w-0 rounded border border-neutral-600 bg-neutral-950 px-3 py-2 text-sm text-neutral-100";
const button =
  "rounded border border-neutral-600 bg-neutral-800 px-3 py-2 text-xs font-semibold hover:bg-neutral-700 disabled:opacity-40";
const localDate = (date: Date) =>
  new Date(date.getTime() - date.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 16);
const dateLabel = (value: string) =>
  new Date(value).toLocaleString([], {
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
const eligible = (c: PlannerCharacter, p: PlannerPosting) =>
  c.realm === p.realm && c.level >= p.minLevel && c.level <= (p.maxLevel || 50);
const matches = (a: PlannerAvailability, p: PlannerPosting) =>
  p.realm === a.realm &&
  new Date(p.startTime) >= new Date(a.startTime) &&
  new Date(p.startTime) < new Date(a.endTime) &&
  (a.activityCategory === "PvE / RvR" ||
    a.activityCategory === activityCategory(p)) &&
  a.characters.some((c) => eligible(c, p));
const name = (a: PlannerAvailability) =>
  a.anyCharacter
    ? `Any character in ${realms[a.realm]}`
    : a.characters[0]?.name || "Player";

export function AvailabilityBoard(props: Props) {
  const [creating, setCreating] = useState(false);
  const ownCount = props.availability.filter((a) => a.isMine).length;
  useEffect(() => {
    setCreating(false);
  }, [ownCount]);
  const [realm, setRealm] = useState(0);
  const [activity, setActivity] = useState("");
  const [level, setLevel] = useState("");
  const [time, setTime] = useState("");
  const rows = props.availability.filter(
    (a) =>
      (!realm || a.realm === realm) &&
      (!activity || a.activityCategory.includes(activity)) &&
      (!level || a.characters.some((c) => c.level === Number(level))) &&
      (!time ||
        (new Date(a.startTime) <= new Date(time) &&
          new Date(a.endTime) > new Date(time))),
  );
  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-neutral-400">
          Find players available for your planned group.
        </p>
        <button
          className={button}
          disabled={!props.characters.length}
          onClick={() => setCreating(!creating)}
        >
          {creating ? "Close form" : "+ Post my availability"}
        </button>
      </div>
      {creating && <AvailabilityForm {...props} />}
      <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <label className="text-xs text-neutral-400">
          Realm
          <select
            className={input}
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
          Activity
          <select
            className={input}
            value={activity}
            onChange={(e) => setActivity(e.target.value)}
          >
            <option value="">PvE & RvR</option>
            <option>PvE</option>
            <option>RvR</option>
          </select>
        </label>
        <label className="text-xs text-neutral-400">
          Character level
          <input
            className={input}
            type="number"
            min="1"
            max="50"
            placeholder="Any level"
            value={level}
            onChange={(e) => setLevel(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400">
          Available at (your time)
          <input
            className={input}
            type="datetime-local"
            value={time}
            onChange={(e) => setTime(e.target.value)}
          />
        </label>
      </div>
      {!rows.length && (
        <p className="rounded border border-dashed border-neutral-700 p-6 text-center text-neutral-400">
          No players match yet. Post your availability or adjust the filters.
        </p>
      )}
      <div className="space-y-3">
        {rows.map((a) => (
          <AvailabilityRow key={a.id} listing={a} {...props} />
        ))}
      </div>
    </div>
  );
}

function AvailabilityForm({ characters, busy, act }: Props) {
  const [choice, setChoice] = useState(characters[0]?.id || "");
  const [activity, setActivity] = useState(0);
  const [start, setStart] = useState(() =>
    localDate(new Date(Date.now() + 3600000)),
  );
  const [end, setEnd] = useState("");
  const availableRealms = [...new Set(characters.map((c) => c.realm))];
  return (
    <form
      className="mb-5 rounded-lg border border-neutral-600 bg-neutral-900 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        act({
          action: "set-availability",
          characterId: choice.startsWith("realm:") ? "" : choice,
          realm: choice.startsWith("realm:") ? Number(choice.slice(6)) : 0,
          activityType: activity,
          startTime: new Date(start).toISOString(),
          ...(end ? { endTime: new Date(end).toISOString() } : {}),
        });
      }}
    >
      <h2 className="mb-3 font-semibold">
        When will you be looking for a group?
      </h2>
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="text-xs text-neutral-400">
          Play as
          <select
            required
            className={input}
            value={choice}
            onChange={(e) => setChoice(e.target.value)}
          >
            {characters.map((c) => (
              <option key={c.id} value={c.id}>
                {characterLabel(c)} · {realms[c.realm]}
              </option>
            ))}
            {availableRealms.map((r) => (
              <option key={r} value={`realm:${r}`}>
                Any character in {realms[r]}
              </option>
            ))}
          </select>
        </label>
        <label className="text-xs text-neutral-400">
          Preferred activity
          <select
            className={input}
            value={activity}
            onChange={(e) => setActivity(Number(e.target.value))}
          >
            <option value="0">PvE or RvR</option>
            <option value="2">PvE</option>
            <option value="1">RvR</option>
          </select>
        </label>
        <label className="text-xs text-neutral-400">
          Available from (your time)
          <input
            required
            className={input}
            type="datetime-local"
            value={start}
            onChange={(e) => setStart(e.target.value)}
          />
        </label>
        <label className="text-xs text-neutral-400">
          Until (optional)
          <input
            className={input}
            type="datetime-local"
            min={start}
            value={end}
            onChange={(e) => setEnd(e.target.value)}
          />
        </label>
      </div>
      <p className="my-3 text-xs text-neutral-400">
        Leave the end blank for a six-hour window. Your selected character, or
        your characters in that realm, will be visible to other players.
        Invitations reserve a place only when you accept.
      </p>
      <button className={button} disabled={busy || !choice}>
        Post availability
      </button>
    </form>
  );
}

function AvailabilityRow({
  listing: a,
  postings,
  invitations,
  busy,
  act,
}: Props & { listing: PlannerAvailability }) {
  const [expanded, setExpanded] = useState(false);
  const [planId, setPlanId] = useState("");
  const [roleId, setRoleId] = useState("");
  const plans = postings.filter(
    (p) =>
      p.isOwner &&
      matches(a, p) &&
      p.roles.some((r) => r.accepted < r.capacity),
  );
  const plan = plans.find((p) => p.id === planId) || plans[0];
  const roles = plan?.roles.filter((r) => r.accepted < r.capacity) || [];
  const role = roles.find((r) => r.id === roleId) || roles[0];
  const invited = invitations.some(
    (i) =>
      !i.isRecipient && i.availabilityId === a.id && i.postingId === plan?.id,
  );
  return (
    <article
      data-testid={`availability-${a.id}`}
      className="rounded-lg border border-neutral-700 bg-neutral-900 p-4"
    >
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h3 className="font-semibold">
            {name(a)}
            {a.isMine ? " (you)" : ""}
          </h3>
          <p className="mt-1 text-xs text-neutral-400">
            {a.activityCategory} · {dateLabel(a.startTime)} –{" "}
            {dateLabel(a.endTime)} (your time)
          </p>
          <p className="mt-1 text-xs text-neutral-400">
            {a.characters.map(characterLabel).join(", ")}
          </p>
        </div>
        {a.isMine ? (
          <button
            className={button}
            disabled={busy}
            onClick={() =>
              act({ action: "cancel-availability", availabilityId: a.id })
            }
          >
            Remove availability
          </button>
        ) : (
          <button className={button} onClick={() => setExpanded(!expanded)}>
            {expanded ? "Close invitation" : "Invite to a plan"}
          </button>
        )}
      </div>
      {expanded &&
        (plans.length ? (
          <div className="mt-4 flex flex-wrap items-end gap-3">
            <label className="min-w-0 flex-1 text-xs text-neutral-400">
              Your matching plan
              <select
                className={input}
                value={plan?.id}
                onChange={(e) => {
                  setPlanId(e.target.value);
                  setRoleId("");
                }}
              >
                {plans.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.objective} · {dateLabel(p.startTime)}
                  </option>
                ))}
              </select>
            </label>
            {plan && hasRoleQuotas(plan) && (
              <label className="min-w-0 flex-1 text-xs text-neutral-400">
                Offer role
                <select
                  className={input}
                  value={role?.id}
                  onChange={(e) => setRoleId(e.target.value)}
                >
                  {roles.map((r) => (
                    <option key={r.id} value={r.id}>
                      {r.name} · {r.capacity - r.accepted} open
                    </option>
                  ))}
                </select>
              </label>
            )}
            <button
              className={button}
              disabled={busy || invited || !role}
              onClick={() =>
                act({
                  action: "offer",
                  availabilityId: a.id,
                  postingId: plan?.id,
                  roleId: role?.id,
                })
              }
            >
              {invited ? "Invitation sent" : "Send invitation"}
            </button>
          </div>
        ) : (
          <p className="mt-3 text-sm text-neutral-400">
            You need a group with an open place, a matching realm and activity,
            and a start time inside this window. Its level range must include
            one of these characters.
          </p>
        ))}
    </article>
  );
}

export function MyAvailability(
  props: Props & { onView: (id: string) => void },
) {
  const own = props.availability.filter((a) => a.isMine);
  return (
    <div className="mb-6 space-y-3">
      <h2 className="text-sm font-semibold">Invitations & availability</h2>
      {!props.invitations.length && !own.length && (
        <p className="text-xs text-neutral-400">
          No invitations or availability yet. Use Find players to post when you
          can play.
        </p>
      )}
      {props.invitations.map((i) => (
        <InvitationCard key={i.id} invitation={i} {...props} />
      ))}
      {own.map((a) => (
        <AvailabilityRow key={a.id} listing={a} {...props} />
      ))}
    </div>
  );
}

function InvitationCard({
  invitation: invitation,
  characters,
  availability,
  postings,
  busy,
  act,
  onView,
}: Props & { invitation: PlannerInvitation; onView: (id: string) => void }) {
  const [characterId, setCharacterId] = useState("");
  const posting = postings.find((p) => p.id === invitation.postingId);
  const listing = availability.find((a) => a.id === invitation.availabilityId);
  if (!posting || !listing) return null;
  const choices = characters.filter(
    (c) =>
      eligible(c, posting) && listing.characters.some((a) => a.id === c.id),
  );
  const chosen =
    choices.find((c) => c.id === characterId)?.id || choices[0]?.id || "";
  const role = posting.roles.find((r) => r.id === invitation.roleId);
  const full = !role || role.accepted >= role.capacity;
  return (
    <article className="rounded-lg border border-neutral-600 bg-neutral-900 p-4">
      <h3 className="font-semibold">
        {invitation.isRecipient
          ? `${posting.leader} invited you`
          : `Invitation to ${name(listing)}`}
      </h3>
      <button
        className="my-2 text-sm underline"
        onClick={() => onView(posting.id)}
      >
        {posting.objective}
      </button>
      <p className="mb-3 text-xs text-neutral-400">
        {hasRoleQuotas(posting) ? `${invitation.role} · ` : ""}
        {dateLabel(posting.startTime)} (your time) ·{" "}
        {full ? "No places left" : "No place reserved yet"}
      </p>
      <div className="flex flex-wrap items-end gap-2">
        {invitation.isRecipient && (
          <>
            <label className="min-w-0 flex-1 text-xs text-neutral-400">
              Accept with character
              <select
                className={input}
                value={chosen}
                onChange={(e) => setCharacterId(e.target.value)}
              >
                {choices.map((c) => (
                  <option key={c.id} value={c.id}>
                    {characterLabel(c)}
                  </option>
                ))}
              </select>
            </label>
            <button
              className={button}
              disabled={busy || !chosen || full}
              onClick={() =>
                act({
                  action: "accept-offer",
                  invitationId: invitation.id,
                  characterId: chosen,
                })
              }
            >
              Accept invitation
            </button>
          </>
        )}
        <button
          className={button}
          disabled={busy}
          onClick={() =>
            act({ action: "decline-offer", invitationId: invitation.id })
          }
        >
          {invitation.isRecipient
            ? "Decline invitation"
            : "Withdraw invitation"}
        </button>
      </div>
    </article>
  );
}
