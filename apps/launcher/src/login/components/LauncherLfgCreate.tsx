import React from "react";
import { httpPost } from "../../http/http";
import { eCharacterClass } from "../../utils/eCharacterClass";

// Group creation uses the same planner contract as blackthorn-website /groups
// (POST /lfg/planner, action "create"); core checks token and ownership.

interface PlannerCharacter {
  id: string;
  name: string;
  level: number;
  classId: number;
  realm: number;
}

interface PlannerReply {
  success: boolean;
  error?: string;
  message?: string;
  characters?: PlannerCharacter[];
}

const REALMS = ["", "Albion", "Midgard", "Hibernia"];
const ACTIVITIES = [
  { value: 2, label: "PvE" },
  { value: 1, label: "RvR" },
];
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
        <strong>{value}</strong>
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
}: {
  onClose: () => void;
  onCreated: () => void;
}) {
  const [characters, setCharacters] = React.useState<PlannerCharacter[]>([]);
  const [loading, setLoading] = React.useState(true);
  const [characterId, setCharacterId] = React.useState("");
  const [objective, setObjective] = React.useState("");
  const [activity, setActivity] = React.useState(2);
  const [start, setStart] = React.useState(defaultStart);
  const [minLevel, setMinLevel] = React.useState(1);
  const [maxLevel, setMaxLevel] = React.useState(50);
  const [places, setPlaces] = React.useState(7);
  const [busy, setBusy] = React.useState(false);
  const [error, setError] = React.useState("");

  React.useEffect(() => {
    let alive = true;
    (httpPost("/lfg/planner", { action: "list" }) as Promise<PlannerReply>)
      .then((reply) => {
        if (!alive) return;
        if (!reply.success) {
          setError(reply.error || "Unable to load your characters.");
          return;
        }
        const list = [...(reply.characters || [])].sort(
          (a, b) => b.level - a.level,
        );
        setCharacters(list);
        if (list[0]) {
          setCharacterId(list[0].id);
          setMinLevel(Math.max(1, list[0].level - 5));
          setMaxLevel(Math.min(50, list[0].level + 5));
        }
      })
      .catch(() => alive && setError("Unable to reach the LFG service."))
      .finally(() => alive && setLoading(false));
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

  const leader = characters.find((c) => c.id === characterId);
  const levelProblem =
    leader && (leader.level < minLevel || leader.level > maxLevel)
      ? `Level range must include ${leader.name} (${leader.level}).`
      : "";
  const timeProblem =
    start.getTime() < Date.now() - 5 * 60000
      ? "Pick a time in the future."
      : "";
  const canSubmit =
    !busy &&
    !!leader &&
    objective.trim().length > 0 &&
    !levelProblem &&
    !timeProblem;

  const chooseLeader = (id: string) => {
    setCharacterId(id);
    const next = characters.find((c) => c.id === id);
    if (next) {
      setMinLevel(Math.max(1, next.level - 5));
      setMaxLevel(Math.min(50, next.level + 5));
    }
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!canSubmit) return;
    setBusy(true);
    setError("");
    try {
      const reply = (await httpPost("/lfg/planner", {
        action: "create",
        characterId,
        objective: objective.trim(),
        activityType: activity,
        startTime: start.toISOString(),
        minLevel,
        maxLevel,
        roles: [{ role: 0, countNeeded: places }],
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
            <span className="li-home-eyebrow">New listing</span>
            <h2 id="lfg-create-title">Create a group</h2>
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
          {loading ? (
            <div className="li-lfg-detail-muted">Loading your characters…</div>
          ) : characters.length === 0 ? (
            <div className="li-lfg-detail-muted">
              {error || "Create a character first to lead a group."}
            </div>
          ) : (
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
                <label className="li-lfg-field">
                  <span>Leader</span>
                  <select
                    value={characterId}
                    onChange={(e) => chooseLeader(e.target.value)}
                  >
                    {characters.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name} · L{c.level} {eCharacterClass[c.classId] || ""}{" "}
                        · {REALMS[c.realm]}
                      </option>
                    ))}
                  </select>
                </label>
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
                  </div>
                </div>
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
                  <Stepper
                    label="Places"
                    value={places}
                    min={1}
                    max={7}
                    onChange={setPlaces}
                  />
                </div>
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
              </div>
            </div>
          )}
          {(error && characters.length > 0) || levelProblem || timeProblem ? (
            <div className="li-lfg-feedback li-lfg-feedback-error" role="alert">
              {error || levelProblem || timeProblem}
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
              {busy ? "Creating…" : "Create group"}
            </button>
          </div>
        </footer>
      </form>
    </div>
  );
}
