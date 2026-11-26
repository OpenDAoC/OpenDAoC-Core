import React from "react";
import { httpPost } from "../../http/http";
import LfgPlayerFields, {
  emptyLfgPlayer,
  lfgPlayerCommand,
  lfgPlayerProblem,
  type LfgPlayer,
} from "./LfgPlayerFields";

// Group creation uses the same planner contract as blackthorn-website /groups
// (POST /lfg/planner, action "create"); core checks token and ownership.

interface PlannerCharacter {
  id: string;
  name: string;
  level: number;
  classId: number;
  realm: number;
  guildName?: string | null;
  inAlliance?: boolean;
}

interface PlannerReply {
  success: boolean;
  error?: string;
  message?: string;
  characters?: PlannerCharacter[];
}

export interface LauncherLfgEditRole {
  id?: string;
  role: number;
  countNeeded: number;
}

export interface LauncherLfgEditPosting {
  postingId: string;
  leader: LfgPlayer;
  objective: string;
  activity: number;
  minLevel: number;
  maxLevel: number;
  roles: LauncherLfgEditRole[];
  startTime?: string;
  endTime?: string | null;
  notes?: string;
  discordName?: string;
  visibility?: number;
}

const ACTIVITIES = [
  { value: 2, label: "PvE" },
  { value: 1, label: "RvR" },
];
// Server LfgVisibility flags. None selected lists the group for everyone.
const VISIBILITY_FRIENDS = 1;
const VISIBILITY_GUILD = 2;
const VISIBILITY_ALLIANCE = 4;

const ROLE_OPTIONS = [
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

function visibilityHint(flags: number, guildName?: string | null): string {
  if (!flags) return "Anyone in your realm can see and join this group.";
  const who: string[] = [];
  if (flags & VISIBILITY_FRIENDS) who.push("your launcher friends");
  if (flags & VISIBILITY_ALLIANCE) who.push(`${guildName}'s alliance`);
  else if (flags & VISIBILITY_GUILD) who.push(`members of ${guildName}`);
  return `Only ${who.join(" and ")} can see and join this group.`;
}

const WEEKDAYS = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];
const MAX_DAYS_AHEAD = 21;
const MINUTE_STEP = 15;

const startOfDay = (date: Date) =>
  new Date(date.getFullYear(), date.getMonth(), date.getDate());
const sameDay = (a: Date, b: Date) =>
  a.getFullYear() === b.getFullYear() &&
  a.getMonth() === b.getMonth() &&
  a.getDate() === b.getDate();

function defaultStart(): Date {
  const date = new Date(Date.now() + 60 * 60000);
  const minutes = Math.ceil(date.getMinutes() / MINUTE_STEP) * MINUTE_STEP;
  date.setMinutes(minutes, 0, 0);
  return date;
}

function calendarDays(month: Date): Date[] {
  const first = new Date(month.getFullYear(), month.getMonth(), 1);
  const offset = (first.getDay() + 6) % 7; // Monday first
  return Array.from(
    { length: 42 },
    (_, i) => new Date(month.getFullYear(), month.getMonth(), 1 - offset + i),
  );
}

function DateTimePicker({
  value,
  onChange,
}: {
  value: Date;
  onChange: (value: Date) => void;
}) {
  const today = startOfDay(new Date());
  const lastDay = new Date(today.getTime() + MAX_DAYS_AHEAD * 86400000);
  const [month, setMonth] = React.useState(
    () => new Date(value.getFullYear(), value.getMonth(), 1),
  );
  const hourListRef = React.useRef<HTMLDivElement>(null);
  const minuteListRef = React.useRef<HTMLDivElement>(null);

  React.useEffect(() => {
    for (const list of [hourListRef.current, minuteListRef.current]) {
      const selected = list?.querySelector<HTMLElement>(".is-selected");
      if (list && selected)
        list.scrollTop = selected.offsetTop - list.clientHeight / 2 + 14;
    }
  }, [value]);

  const canPrev = month > new Date(today.getFullYear(), today.getMonth(), 1);
  const canNext =
    new Date(month.getFullYear(), month.getMonth() + 1, 1) <= lastDay;

  const pickDay = (day: Date) => {
    const next = new Date(day);
    next.setHours(value.getHours(), value.getMinutes(), 0, 0);
    onChange(next);
  };
  const pickTime = (hours: number, minutes: number) => {
    const next = new Date(value);
    next.setHours(hours, minutes, 0, 0);
    onChange(next);
  };

  return (
    <div className="li-dtp">
      <div className="li-dtp-calendar">
        <div className="li-dtp-month">
          <strong>
            {month.toLocaleDateString([], { month: "long", year: "numeric" })}
          </strong>
          <div>
            <button
              type="button"
              aria-label="Previous month"
              disabled={!canPrev}
              onClick={() =>
                setMonth(new Date(month.getFullYear(), month.getMonth() - 1, 1))
              }
            >
              ‹
            </button>
            <button
              type="button"
              aria-label="Next month"
              disabled={!canNext}
              onClick={() =>
                setMonth(new Date(month.getFullYear(), month.getMonth() + 1, 1))
              }
            >
              ›
            </button>
          </div>
        </div>
        <div className="li-dtp-grid" role="grid">
          {WEEKDAYS.map((day) => (
            <span key={day} className="li-dtp-weekday">
              {day}
            </span>
          ))}
          {calendarDays(month).map((day) => {
            const disabled = day < today || day > lastDay;
            const classes = [
              "li-dtp-day",
              day.getMonth() !== month.getMonth() ? "is-outside" : "",
              sameDay(day, today) ? "is-today" : "",
              sameDay(day, value) ? "is-selected" : "",
            ].join(" ");
            return (
              <button
                type="button"
                key={day.toISOString()}
                className={classes}
                disabled={disabled}
                aria-pressed={sameDay(day, value)}
                onClick={() => pickDay(day)}
              >
                {day.getDate()}
              </button>
            );
          })}
        </div>
      </div>
      <div className="li-dtp-time">
        <span className="li-dtp-time-label">Time</span>
        <div className="li-dtp-columns">
          <div className="li-dtp-column" ref={hourListRef}>
            {Array.from({ length: 24 }, (_, hour) => (
              <button
                type="button"
                key={hour}
                className={hour === value.getHours() ? "is-selected" : ""}
                onClick={() => pickTime(hour, value.getMinutes())}
              >
                {String(hour).padStart(2, "0")}
              </button>
            ))}
          </div>
          <div className="li-dtp-column" ref={minuteListRef}>
            {Array.from(
              { length: 60 / MINUTE_STEP },
              (_, i) => i * MINUTE_STEP,
            ).map((minute) => (
              <button
                type="button"
                key={minute}
                className={minute === value.getMinutes() ? "is-selected" : ""}
                onClick={() => pickTime(value.getHours(), minute)}
              >
                {String(minute).padStart(2, "0")}
              </button>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}

// Typed values apply on blur or Enter, clamped to the allowed range.
function StepperInput({
  label,
  value,
  min,
  max,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  onChange: (value: number) => void;
}) {
  const [draft, setDraft] = React.useState(String(value));
  React.useEffect(() => setDraft(String(value)), [value]);
  const commit = () => {
    const parsed = parseInt(draft, 10);
    const next = Number.isNaN(parsed)
      ? value
      : Math.min(max, Math.max(min, parsed));
    setDraft(String(next));
    if (next !== value) onChange(next);
  };
  return (
    <input
      className="li-lfg-stepper-input"
      inputMode="numeric"
      aria-label={label}
      value={draft}
      onChange={(e) => setDraft(e.target.value.replace(/\D/g, "").slice(0, 2))}
      onFocus={(e) => e.target.select()}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === "Enter") {
          e.preventDefault();
          commit();
        } else if (e.key === "ArrowUp") {
          e.preventDefault();
          onChange(Math.min(max, value + 1));
        } else if (e.key === "ArrowDown") {
          e.preventDefault();
          onChange(Math.max(min, value - 1));
        }
      }}
    />
  );
}

function Stepper({
  label,
  value,
  min,
  max,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  onChange: (value: number) => void;
}) {
  return (
    <div className="li-lfg-stepper">
      <span>{label}</span>
      <div>
        <button
          type="button"
          aria-label={`Decrease ${label}`}
          disabled={value <= min}
          onClick={() => onChange(Math.max(min, value - 1))}
        >
          −
        </button>
        <StepperInput
          label={label}
          value={value}
          min={min}
          max={max}
          onChange={onChange}
        />
        <button
          type="button"
          aria-label={`Increase ${label}`}
          disabled={value >= max}
          onClick={() => onChange(Math.min(max, value + 1))}
        >
          +
        </button>
      </div>
    </div>
  );
}

export default function LauncherLfgCreate({
  onClose,
  onCreated,
  editingPosting,
}: {
  onClose: () => void;
  onCreated: () => void;
  editingPosting?: LauncherLfgEditPosting;
}) {
  const isEditing = Boolean(editingPosting);
  const [characters, setCharacters] = React.useState<PlannerCharacter[]>([]);
  const [leader, setLeader] = React.useState<LfgPlayer>(
    () => editingPosting?.leader || emptyLfgPlayer,
  );
  const [objective, setObjective] = React.useState(
    () => editingPosting?.objective || "",
  );
  const [activity, setActivity] = React.useState(
    () => editingPosting?.activity || 2,
  );
  const [start, setStart] = React.useState(() => {
    const parsed = editingPosting?.startTime
      ? new Date(editingPosting.startTime)
      : null;
    return parsed && !Number.isNaN(parsed.getTime()) ? parsed : defaultStart();
  });
  const [minLevel, setMinLevel] = React.useState(
    () => editingPosting?.minLevel || 1,
  );
  const [maxLevel, setMaxLevel] = React.useState(
    () => editingPosting?.maxLevel || 50,
  );
  const [roles, setRoles] = React.useState<LauncherLfgEditRole[]>(() =>
    editingPosting?.roles?.length
      ? editingPosting.roles.map((role) => ({ ...role }))
      : [{ role: 0, countNeeded: 7 }],
  );
  const [duration, setDuration] = React.useState(() => {
    if (!editingPosting?.startTime || !editingPosting.endTime) return 0;
    const startTime = new Date(editingPosting.startTime).getTime();
    const endTime = new Date(editingPosting.endTime).getTime();
    const hours = (endTime - startTime) / 3600000;
    return hours > 0 ? Math.round(hours * 4) / 4 : 0;
  });
  const [notes, setNotes] = React.useState(() => editingPosting?.notes || "");
  const [discordName, setDiscordName] = React.useState(
    () => editingPosting?.discordName || "",
  );
  const [visibility, setVisibility] = React.useState(
    () => editingPosting?.visibility || 0,
  );
  const [busy, setBusy] = React.useState(false);
  const [error, setError] = React.useState("");

  React.useEffect(() => {
    let alive = true;
    (httpPost("/lfg/planner", { action: "list" }) as Promise<PlannerReply>)
      .then((reply) => {
        // Only used for name suggestions; typing any name works.
        if (!alive || !reply.success) return;
        setCharacters(
          [...(reply.characters || [])].sort((a, b) => b.level - a.level),
        );
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  React.useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") onClose();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  // Guild and alliance limits need the leader to be one of your characters in a guild.
  const leaderCharacter = characters.find(
    (c) => c.name.toLowerCase() === leader.name.trim().toLowerCase(),
  );
  const leaderGuild = leaderCharacter?.guildName || null;
  const leaderAlliance = !!leaderGuild && !!leaderCharacter?.inAlliance;
  const allowedVisibility =
    VISIBILITY_FRIENDS |
    (leaderGuild ? VISIBILITY_GUILD : 0) |
    (leaderAlliance ? VISIBILITY_ALLIANCE : 0);
  const effectiveVisibility = visibility & allowedVisibility;
  const places = roles.reduce((sum, role) => sum + role.countNeeded, 0);
  const roleEditorVisible = isEditing;
  const roleProblem =
    roles.length === 0
      ? "Add at least one role."
      : roles.some((role) => role.countNeeded < 1 || role.countNeeded > 7)
        ? "Each role needs between 1 and 7 places."
        : places > 7
          ? "A group holds eight players including its leader."
          : "";
  const setPlaces = (next: number) => {
    if (roles.length !== 1) return;
    setRoles([{ ...roles[0], countNeeded: Math.max(1, Math.min(7, next)) }]);
  };
  const updateRole = (index: number, update: Partial<LauncherLfgEditRole>) =>
    setRoles((current) =>
      current.map((role, roleIndex) =>
        roleIndex === index ? { ...role, ...update } : role,
      ),
    );
  const addRole = () => {
    const next = ROLE_OPTIONS.find(
      (option) => !roles.some((role) => role.role === option.value),
    );
    if (next) setRoles([...roles, { role: next.value, countNeeded: 1 }]);
  };
  const removeRole = (index: number) =>
    setRoles((current) =>
      current.filter((_, roleIndex) => roleIndex !== index),
    );
  const toggleVisibility = (flag: number) =>
    setVisibility((current) => {
      let next = (current & allowedVisibility) ^ flag;
      // Alliance already includes the guild, so keep the two exclusive.
      if (flag === VISIBILITY_ALLIANCE && next & VISIBILITY_ALLIANCE)
        next &= ~VISIBILITY_GUILD;
      if (flag === VISIBILITY_GUILD && next & VISIBILITY_GUILD)
        next &= ~VISIBILITY_ALLIANCE;
      return next;
    });
  const leaderProblem = lfgPlayerProblem(leader);
  const levelProblem =
    !leaderProblem && (leader.level < minLevel || leader.level > maxLevel)
      ? `Level range must include your level (${leader.level}).`
      : "";
  const timeProblem =
    start.getTime() < Date.now() - 5 * 60000
      ? "Pick a time in the future."
      : "";
  const discordProblem =
    discordName.trim() &&
    !/^@?[A-Za-z0-9_.]{2,32}(#\d{4})?$/.test(discordName.trim())
      ? "Discord usernames use letters, numbers, dots and underscores."
      : "";
  const end =
    duration > 0 ? new Date(start.getTime() + duration * 3600000) : null;
  const canSubmit =
    !busy &&
    !discordProblem &&
    !roleProblem &&
    !leaderProblem &&
    objective.trim().length > 0 &&
    !levelProblem &&
    !timeProblem;

  const changeLeader = (next: LfgPlayer) => {
    if (next.level !== leader.level && next.level >= 1) {
      setMinLevel(Math.max(1, next.level - 5));
      setMaxLevel(Math.min(50, next.level + 5));
    }
    setLeader(next);
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!canSubmit) return;
    setBusy(true);
    setError("");
    try {
      const end =
        duration > 0 ? new Date(start.getTime() + duration * 3600000) : null;
      const reply = (await httpPost("/lfg/planner", {
        action: isEditing ? "update" : "create",
        ...(isEditing
          ? { postingId: editingPosting?.postingId }
          : lfgPlayerCommand(leader)),
        objective: objective.trim(),
        activityType: activity,
        startTime: start.toISOString(),
        ...(end
          ? { endTime: end.toISOString(), clearEndTime: false }
          : isEditing
            ? { clearEndTime: true }
            : {}),
        notes: notes.trim(),
        discordName: discordName.trim().replace(/^@/, ""),
        minLevel,
        maxLevel,
        roles,
        visibility: effectiveVisibility,
      })) as PlannerReply;
      if (reply.success) {
        onCreated();
        onClose();
      } else {
        setError(reply.error || "Unable to create this group.");
      }
    } catch {
      setError("Unable to reach the LFG service. Try again in a moment.");
    } finally {
      setBusy(false);
    }
  };

  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  return (
    <div
      className="launcher-modal-overlay li-lfg-modal-overlay fixed inset-0 flex items-center justify-center p-5"
      onClick={onClose}
    >
      <form
        className="li-lfg-modal li-lfg-create"
        role="dialog"
        aria-modal="true"
        aria-labelledby="lfg-create-title"
        onClick={(event) => event.stopPropagation()}
        onSubmit={submit}
      >
        <header className="li-lfg-create-header">
          <div>
            <span className="li-home-eyebrow">
              {isEditing ? "Manage listing" : "New listing"}
            </span>
            <h2 id="lfg-create-title">
              {isEditing ? "Edit group" : "Create a group"}
            </h2>
          </div>
          <button
            type="button"
            className="li-lfg-modal-close"
            onClick={onClose}
            aria-label="Close"
          >
            ×
          </button>
        </header>

        <div className="li-lfg-create-body">
          {
            <div className="li-lfg-create-grid">
              <div className="li-lfg-create-fields">
                <label className="li-lfg-field">
                  <span>What's the plan?</span>
                  <input
                    autoFocus
                    maxLength={100}
                    placeholder="e.g. Friday evening dungeon run"
                    value={objective}
                    onChange={(e) => setObjective(e.target.value)}
                  />
                </label>
                <LfgPlayerFields
                  idPrefix="lfg-create"
                  value={leader}
                  onChange={changeLeader}
                  known={characters}
                  disabled={isEditing}
                />
                <div className="li-lfg-field">
                  <span>Activity</span>
                  <div className="li-lfg-segmented">
                    {ACTIVITIES.map((a) => (
                      <button
                        type="button"
                        key={a.value}
                        className={activity === a.value ? "is-active" : ""}
                        onClick={() => setActivity(a.value)}
                      >
                        {a.label}
                      </button>
                    ))}
                    {!ACTIVITIES.some((a) => a.value === activity) && (
                      <button type="button" className="is-active" disabled>
                        Existing activity
                      </button>
                    )}
                  </div>
                </div>
                <div className="li-lfg-field">
                  <span>Who can see this</span>
                  <div className="li-lfg-segmented">
                    <button
                      type="button"
                      className={effectiveVisibility === 0 ? "is-active" : ""}
                      aria-pressed={effectiveVisibility === 0}
                      onClick={() => setVisibility(0)}
                    >
                      Everyone
                    </button>
                    {[
                      { flag: VISIBILITY_FRIENDS, label: "Friends", why: "" },
                      {
                        flag: VISIBILITY_GUILD,
                        label: "Guild",
                        why: "Pick one of your characters in a guild as leader.",
                      },
                      {
                        flag: VISIBILITY_ALLIANCE,
                        label: "Alliance",
                        why: leaderGuild
                          ? `${leaderGuild} is not in an alliance.`
                          : "Pick one of your characters in a guild as leader.",
                      },
                    ].map((option) => {
                      const allowed = (allowedVisibility & option.flag) !== 0;
                      const active = (effectiveVisibility & option.flag) !== 0;
                      return (
                        <button
                          type="button"
                          key={option.flag}
                          className={active ? "is-active" : ""}
                          aria-pressed={active}
                          disabled={!allowed}
                          title={allowed ? undefined : option.why}
                          onClick={() => toggleVisibility(option.flag)}
                        >
                          {option.label}
                        </button>
                      );
                    })}
                  </div>
                  <em className="li-lfg-field-hint">
                    {visibilityHint(effectiveVisibility, leaderGuild)}
                  </em>
                </div>
                <label className="li-lfg-field">
                  <span>Details and setup (optional)</span>
                  <textarea
                    rows={4}
                    maxLength={1000}
                    placeholder="e.g. Looking for a tank, two healers and a bard. Bring speed."
                    value={notes}
                    onChange={(e) => setNotes(e.target.value)}
                  />
                </label>
                <label className="li-lfg-field">
                  <span>Your Discord username (optional)</span>
                  <input
                    maxLength={40}
                    placeholder="So players can message you"
                    value={discordName}
                    onChange={(e) => setDiscordName(e.target.value)}
                  />
                </label>
                <div className="li-lfg-steppers">
                  <Stepper
                    label="Min level"
                    value={minLevel}
                    min={1}
                    max={maxLevel}
                    onChange={setMinLevel}
                  />
                  <Stepper
                    label="Max level"
                    value={maxLevel}
                    min={minLevel}
                    max={50}
                    onChange={setMaxLevel}
                  />
                  {!roleEditorVisible && (
                    <Stepper
                      label="Places"
                      value={places}
                      min={1}
                      max={7}
                      onChange={setPlaces}
                    />
                  )}
                </div>
                {roleEditorVisible && (
                  <div className="li-lfg-field mt-3">
                    <span>Roles and places</span>
                    <div className="space-y-2">
                      {roles.map((role, index) => (
                        <div
                          className="flex items-center gap-2"
                          key={role.id || index}
                        >
                          <select
                            value={role.role}
                            onChange={(event) =>
                              updateRole(index, {
                                role: Number(event.target.value),
                              })
                            }
                          >
                            {ROLE_OPTIONS.map((option) => (
                              <option
                                key={option.value}
                                value={option.value}
                                disabled={roles.some(
                                  (other, otherIndex) =>
                                    otherIndex !== index &&
                                    other.role === option.value,
                                )}
                              >
                                {option.label}
                              </option>
                            ))}
                          </select>
                          <input
                            type="number"
                            min={1}
                            max={7}
                            value={role.countNeeded}
                            onChange={(event) =>
                              updateRole(index, {
                                countNeeded: Number(event.target.value) || 0,
                              })
                            }
                          />
                          {roles.length > 1 && (
                            <button
                              type="button"
                              className="li-lfg-secondary-btn"
                              onClick={() => removeRole(index)}
                            >
                              Remove
                            </button>
                          )}
                        </div>
                      ))}
                      <button
                        type="button"
                        className="li-lfg-secondary-btn"
                        onClick={addRole}
                        disabled={roles.length >= ROLE_OPTIONS.length}
                      >
                        Add role
                      </button>
                    </div>
                    <em className="li-lfg-field-hint">
                      {places}/7 places configured.
                    </em>
                  </div>
                )}
              </div>
              <div className="li-lfg-field">
                <span>
                  Starts{" "}
                  {start.toLocaleString([], {
                    weekday: "short",
                    day: "numeric",
                    month: "short",
                    hour: "2-digit",
                    minute: "2-digit",
                  })}
                  <em> · {timeZone}</em>
                </span>
                <DateTimePicker value={start} onChange={setStart} />
                <label className="li-lfg-field li-lfg-duration">
                  <span>
                    Ends
                    {end ? (
                      <em>
                        {" "}
                        ·{" "}
                        {end.toLocaleString([], {
                          weekday: "short",
                          hour: "2-digit",
                          minute: "2-digit",
                        })}
                      </em>
                    ) : null}
                  </span>
                  <select
                    value={duration}
                    onChange={(e) => setDuration(Number(e.target.value))}
                  >
                    <option value={0}>No set end</option>
                    {[
                      1,
                      1.5,
                      2,
                      3,
                      4,
                      6,
                      8,
                      ...(duration > 0 &&
                      ![1, 1.5, 2, 3, 4, 6, 8].includes(duration)
                        ? [duration]
                        : []),
                    ].map((hours) => (
                      <option key={hours} value={hours}>
                        After {hours} {hours === 1 ? "hour" : "hours"}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
            </div>
          }
          {error ||
          levelProblem ||
          timeProblem ||
          discordProblem ||
          roleProblem ? (
            <div className="li-lfg-feedback li-lfg-feedback-error" role="alert">
              {error ||
                levelProblem ||
                timeProblem ||
                discordProblem ||
                roleProblem}
            </div>
          ) : null}
        </div>

        <footer className="li-lfg-modal-footer">
          <div className="li-lfg-modal-actions">
            <button
              type="button"
              className="li-lfg-secondary-btn"
              onClick={onClose}
            >
              Cancel
            </button>
            <button
              type="submit"
              className="li-lfg-primary-btn"
              disabled={!canSubmit}
            >
              {busy ? "Saving…" : isEditing ? "Save changes" : "Create group"}
            </button>
          </div>
        </footer>
      </form>
    </div>
  );
}
