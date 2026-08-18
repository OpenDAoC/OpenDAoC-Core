import DAoCButton from "../components/DAoCButton";
import { BTSelect } from "../design-system";
import { sum } from "../../util";
import { PlayerInfo } from "../api/player";
import { eCharacterClass } from "../../utils/eCharacterClass";
import DatePicker from "react-datepicker";
import "react-datepicker/dist/react-datepicker.css";
import moment from "moment";
import { useEffect, useMemo, useState } from "react";

export enum eLFGActivityType {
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
  ServerEvent = 10,
}

export const eLFGClassRole = {
  Any: "Any",
  Heals: "Heals",
  Tank: "Tank",
  Melee: "Melee",
  Caster: "Caster",
  Speed: "Speed",
  Bomb: "Bomb",
  AoE: "AoE",
  Stealth: "Stealth",
  DPS: "DPS",
};

export interface NeededRole {
  role: keyof typeof eLFGClassRole;
  countNeeded: number;
  id?: string;
}

export type LFGGroupingMode = "open" | "open-approval" | "roles";

export interface CreateLFGPostingDto {
  activityType: eLFGActivityType;
  objective?: string;
  neededRoles: NeededRole[];
  minLevel?: number;
  maxLevel?: number;
  autosplitCoins: boolean;
  autosplitLoot: boolean;
  enrollInAutogroup: boolean;
  startTime?: string;
  characterId?: string;
  groupingMode?: LFGGroupingMode;
  maxGroupSize?: number;
}

interface LFGFormProps {
  formData: CreateLFGPostingDto;
  setFormData: (data: CreateLFGPostingDto) => void;
  error: string;
  setError: (error: string) => void;
  isSubmitting: boolean;
  onSubmit: () => void;
  onCancel: () => void;
  playerInfo?: PlayerInfo;
  submitLabel?: string;
}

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

const SCHEDULE_PRESETS = [
  { label: "Now", minutes: 0 },
  { label: "30m", minutes: 30 },
  { label: "1h", minutes: 60 },
  { label: "2h", minutes: 120 },
  { label: "Tonight", minutes: -1 },
  { label: "Tomorrow", minutes: -2 },
];

const roundToNextQuarterHour = (date: Date) => {
  const rounded = new Date(date);
  const minutes = rounded.getMinutes();
  const nextQuarter = Math.ceil(minutes / 15) * 15;
  rounded.setMinutes(nextQuarter, 0, 0);

  if (nextQuarter === 60) {
    rounded.setHours(rounded.getHours() + 1, 0, 0, 0);
  }

  return rounded;
};

const getPresetDate = (minutes: number) => {
  const date = new Date();

  if (minutes === 0) {
    return undefined;
  }

  if (minutes === -1) {
    date.setHours(20, 0, 0, 0);
    if (date.getTime() <= Date.now()) {
      date.setDate(date.getDate() + 1);
    }
    return date;
  }

  if (minutes === -2) {
    date.setDate(date.getDate() + 1);
    date.setHours(20, 0, 0, 0);
    return date;
  }

  date.setMinutes(date.getMinutes() + minutes);
  return roundToNextQuarterHour(date);
};

const formatStartTime = (startTime?: string) => {
  if (!startTime) {
    return "Starts as soon as people join.";
  }

  const startDate = new Date(startTime);
  if (Number.isNaN(startDate.getTime())) {
    return "Scheduled start selected.";
  }

  return startDate.toLocaleString(undefined, {
    weekday: "short",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
};

const isAdminPlayer = (playerInfo?: PlayerInfo) =>
  (playerInfo?.privLevel ?? 0) >= 10;

function LFGForm({
  formData,
  setFormData,
  error,
  setError,
  isSubmitting,
  onSubmit,
  onCancel,
  playerInfo,
  submitLabel = "Create Posting",
}: LFGFormProps) {
  const [showAdvanced, setShowAdvanced] = useState(
    Boolean(formData.startTime) ||
      formData.autosplitCoins !== true ||
      formData.autosplitLoot !== true,
  );
  const canCreateServerEvents = isAdminPlayer(playerInfo);

  useEffect(() => {
    if (
      !canCreateServerEvents &&
      formData.activityType === eLFGActivityType.ServerEvent
    ) {
      setFormData({
        ...formData,
        activityType: eLFGActivityType.PvELeveling,
      });
    }
  }, [canCreateServerEvents, formData, setFormData]);

  const toggleRole = (role: keyof typeof eLFGClassRole) => {
    const existingRole = formData.neededRoles.find(
      (entry) => entry.role === role,
    );
    if (existingRole) {
      setFormData({
        ...formData,
        neededRoles: formData.neededRoles.filter(
          (entry) => entry.role !== role,
        ),
      });
      return;
    }

    setFormData({
      ...formData,
      neededRoles: [...formData.neededRoles, { role, countNeeded: 1 }],
    });
  };

  const updateRoleCount = (role: keyof typeof eLFGClassRole, count: number) => {
    setFormData({
      ...formData,
      neededRoles: formData.neededRoles.map((entry) =>
        entry.role === role ? { ...entry, countNeeded: count } : entry,
      ),
    });
  };

  const groupSize = sum(formData.neededRoles.map((role) => role.countNeeded));
  const selectedCharacter = playerInfo?.allCharactersInfo?.find(
    (character) => character.id === formData.characterId,
  );
  const selectedRoleCount = formData.neededRoles.length;
  const selectedStartDate = useMemo(
    () => (formData.startTime ? moment(formData.startTime).toDate() : null),
    [formData.startTime],
  );

  const setStartDate = (date?: Date) => {
    setFormData({
      ...formData,
      startTime: date ? date.toISOString() : undefined,
    });
  };

  const roleOptions = [
    eLFGClassRole.Any,
    eLFGClassRole.Heals,
    eLFGClassRole.Tank,
    eLFGClassRole.Melee,
    eLFGClassRole.Caster,
    eLFGClassRole.Speed,
    eLFGClassRole.Bomb,
    eLFGClassRole.AoE,
    eLFGClassRole.Stealth,
    eLFGClassRole.DPS,
  ];

  return (
    <div className="px-5 pt-5 pb-4 flex-1 min-h-0 h-full flex flex-col">
      <div className="lfg-form-shell h-full min-h-0 flex flex-col">
        <div className="mt-4 flex-1 min-h-0 overflow-y-auto pr-2">
          <div className="lfg-editor-grid">
            <div className="space-y-4">
              <div className="lfg-subpanel p-3">
                <div className="lfg-mini-label">Character to lead</div>
                <BTSelect
                  ariaLabel="Character to lead"
                  className="lfg-field"
                  value={formData.characterId || ""}
                  options={[
                    { value: "", label: "Select a character..." },
                    ...(playerInfo?.allCharactersInfo ?? []).map(
                      (character) => ({
                        value: character.id,
                        label: `Level ${character.level} ${character.name} (${
                          eCharacterClass[character.classId]
                        })`,
                      }),
                    ),
                  ]}
                  onChange={(characterId) =>
                    setFormData({ ...formData, characterId })
                  }
                />
                {selectedCharacter && (
                  <div className="mt-2 text-left text-xs text-neutral-400">
                    Level {selectedCharacter.level}{" "}
                    {eCharacterClass[selectedCharacter.classId]}
                  </div>
                )}
              </div>

              <div className="lfg-subpanel p-3">
                <div className="lfg-mini-label">Objective</div>
                <input
                  type="text"
                  maxLength={100}
                  value={formData.objective}
                  onChange={(e) =>
                    setFormData({ ...formData, objective: e.target.value })
                  }
                  placeholder="e.g., Darkness Falls run, need heals + tank"
                  className="lfg-field"
                />
                <div className="mt-1 text-left text-xs text-neutral-500">
                  {formData.objective?.length || 0}/100
                </div>
              </div>

              <div className="lfg-subpanel p-3">
                <div className="lfg-mini-label">Needed roles</div>
                <div className="grid grid-cols-5 gap-2 mb-2">
                  {roleOptions.map((role) => {
                    const selected = formData.neededRoles.some(
                      (entry) => entry.role === role,
                    );
                    return (
                      <button
                        key={role}
                        type="button"
                        onClick={() =>
                          toggleRole(role as keyof typeof eLFGClassRole)
                        }
                        className={`flex items-center justify-center gap-1 rounded border px-2 py-1.5 transition-colors ${
                          selected
                            ? "border-slate-300/55 bg-slate-600/18 text-slate-100 shadow-[inset_0_0_0_1px_rgba(226,232,240,0.05)]"
                            : "border-neutral-700/70 bg-black/20 text-neutral-200 hover:border-slate-400/30"
                        }`}
                      >
                        <span className="text-[13px] leading-tight">
                          {getRoleLabel(role as keyof typeof eLFGClassRole)}
                        </span>
                      </button>
                    );
                  })}
                </div>

                {formData.neededRoles.length > 0 && (
                  <div className="space-y-2 rounded border border-neutral-700/70 bg-black/20 p-3">
                    <div className="lfg-mini-label">Role counts</div>
                    <div className="mb-2 text-left text-xs text-neutral-400">
                      {groupSize} open slot{groupSize === 1 ? "" : "s"}
                    </div>
                    {formData.neededRoles.map((neededRole) => (
                      <div
                        key={neededRole.role}
                        className="flex items-center gap-2"
                      >
                        <div className="flex-1 text-left text-sm">
                          {getRoleLabel(neededRole.role)}
                        </div>
                        <input
                          type="number"
                          min={0}
                          max={8}
                          value={neededRole.countNeeded}
                          onChange={(e) =>
                            updateRoleCount(
                              neededRole.role,
                              parseInt(e.target.value) || 0,
                            )
                          }
                          className="lfg-field w-16 px-2 py-1 text-sm"
                        />
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>

            <div className="space-y-4">
              <div className="lfg-subpanel p-3">
                <div className="lfg-mini-label">Activity</div>
                <BTSelect
                  ariaLabel="Activity"
                  className="lfg-field"
                  value={formData.activityType}
                  options={[
                    { value: eLFGActivityType.RvR, label: "RvR" },
                    { value: eLFGActivityType.PvELeveling, label: "Leveling" },
                    {
                      value: eLFGActivityType.DragonRaid,
                      label: "Dragon Raid",
                    },
                    {
                      value: eLFGActivityType.DarknessFalls,
                      label: "Darkness Falls",
                    },
                    ...(canCreateServerEvents
                      ? [
                          {
                            value: eLFGActivityType.ServerEvent,
                            label: "Server Event",
                          },
                        ]
                      : []),
                    { value: eLFGActivityType.Any, label: "Any" },
                  ]}
                  onChange={(activityType) =>
                    setFormData({ ...formData, activityType })
                  }
                />
              </div>

              <div className="lfg-subpanel p-3">
                <div className="grid grid-cols-2 gap-4">
                  <div>
                    <div className="lfg-mini-label">Min level</div>
                    <input
                      type="number"
                      min={1}
                      max={50}
                      value={formData.minLevel}
                      aria-label="Min Level"
                      onChange={(e) =>
                        setFormData({
                          ...formData,
                          minLevel: parseInt(e.target.value),
                        })
                      }
                      className="lfg-field"
                    />
                  </div>
                  <div>
                    <div className="lfg-mini-label">Max level</div>
                    <input
                      type="number"
                      min={1}
                      max={50}
                      value={formData.maxLevel}
                      aria-label="Max Level"
                      onChange={(e) =>
                        setFormData({
                          ...formData,
                          maxLevel: parseInt(e.target.value),
                        })
                      }
                      className="lfg-field"
                    />
                  </div>
                </div>
              </div>

              <div className="lfg-subpanel p-3">
                <div className="lfg-mini-label">Start time</div>
                <div className="grid grid-cols-3 gap-2 mb-3">
                  {SCHEDULE_PRESETS.map((preset) => {
                    const presetDate = getPresetDate(preset.minutes);
                    const isActive =
                      (!presetDate && !formData.startTime) ||
                      (presetDate &&
                        selectedStartDate &&
                        Math.abs(
                          presetDate.getTime() - selectedStartDate.getTime(),
                        ) < 60000);

                    return (
                      <button
                        key={preset.label}
                        type="button"
                        onClick={() => setStartDate(presetDate)}
                        className={`lfg-schedule-preset ${
                          isActive ? "is-active" : ""
                        }`}
                      >
                        {preset.label}
                      </button>
                    );
                  })}
                </div>

                <DatePicker
                  selected={selectedStartDate}
                  onChange={(date: Date | null) =>
                    setStartDate(date || undefined)
                  }
                  showTimeSelect
                  timeFormat="HH:mm"
                  timeIntervals={15}
                  dateFormat="MMMM d, yyyy h:mm aa"
                  placeholderText="Pick an exact date and time..."
                  minDate={new Date()}
                  className="lfg-field"
                  calendarClassName="medieval-datepicker"
                  wrapperClassName="w-full"
                  isClearable
                />
                <div className="lfg-schedule-summary mt-3">
                  <div className="lfg-kicker">
                    {formData.startTime ? "Scheduled" : "Immediate"}
                  </div>
                  <div className="text-sm text-white mt-1">
                    {formatStartTime(formData.startTime)}
                  </div>
                </div>
              </div>

              <div className="lfg-subpanel p-3">
                <button
                  type="button"
                  onClick={() => setShowAdvanced((value) => !value)}
                  className="w-full flex items-center justify-between text-left"
                >
                  <div>
                    <div className="text-sm font-bold text-left">
                      Advanced Options
                    </div>
                    <div className="mt-1 text-xs text-neutral-500">
                      Start time and loot rules
                    </div>
                  </div>
                  <span className="text-xs text-neutral-400">
                    {showAdvanced ? "Hide" : "Show"}
                  </span>
                </button>

                {showAdvanced && (
                  <div className="mt-3 space-y-3">
                    <div>
                      <DatePicker
                        selected={selectedStartDate}
                        onChange={(date: Date | null) =>
                          setStartDate(date || undefined)
                        }
                        showTimeSelect
                        timeFormat="HH:mm"
                        timeIntervals={15}
                        dateFormat="MMMM d, yyyy h:mm aa"
                        placeholderText="Select start time..."
                        minDate={new Date()}
                        className="lfg-field"
                        calendarClassName="medieval-datepicker"
                        wrapperClassName="w-full"
                        isClearable
                      />
                    </div>

                    <div className="space-y-2">
                      <div className="lfg-mini-label">Loot rules</div>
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
                  </div>
                )}
              </div>

              <div className="lfg-summary-card">
                <div className="lfg-summary-value">
                  {groupSize || 0} slot{groupSize === 1 ? "" : "s"} needed
                </div>
                <div className="mt-2 text-xs text-neutral-400">
                  {selectedCharacter
                    ? `${selectedCharacter.name} leads this listing as a level ${selectedCharacter.level} ${eCharacterClass[selectedCharacter.classId]}.`
                    : "Choose a character to anchor the listing and start recruiting."}
                </div>

                <div className="mt-4 flex flex-wrap gap-2">
                  <span className="lfg-chip lfg-chip-soft">
                    {selectedRoleCount} role
                    {selectedRoleCount === 1 ? "" : "s"} selected
                  </span>
                  <span className="lfg-chip lfg-chip-soft">
                    Lvl {formData.minLevel || 1}-{formData.maxLevel || 50}
                  </span>
                  <span className="lfg-chip lfg-chip-soft">
                    {formData.startTime ? "Scheduled" : "Starting now"}
                  </span>
                </div>
              </div>

              <div className="lfg-subpanel p-4 text-left">
                <div className="mt-3 space-y-2 text-sm text-neutral-300">
                  <div>
                    {selectedCharacter ? "Done" : "Missing"}: leader selected
                  </div>
                  <div>
                    {formData.objective?.trim() ? "Done" : "Recommended"}: short
                    objective for faster joins
                  </div>
                  <div>
                    {groupSize > 0 ? "Done" : "Missing"}: at least one open role
                  </div>
                  <div>
                    {formData.startTime ? "Scheduled" : "Immediate"}: start
                    timing
                  </div>
                </div>
              </div>
            </div>
          </div>

          {error && (
            <div className="bg-red-950/70 border border-red-700 rounded px-4 py-2 text-sm text-left mt-4">
              {error}
            </div>
          )}
        </div>

        <div className="lfg-sticky-footer sticky bottom-0 mt-3 flex shrink-0 items-center justify-between gap-3 border-t border-neutral-700/60 pt-3">
          <div className="text-left text-xs text-neutral-400">
            <div>
              {selectedCharacter
                ? `${selectedCharacter.name} is ready to lead.`
                : "Choose a leader to continue."}
            </div>
            <div className="mt-1">
              {groupSize > 0
                ? `${groupSize} open slot${groupSize === 1 ? "" : "s"} configured.`
                : "Select at least one needed role."}
            </div>
          </div>

          <div className="flex gap-2 min-w-[280px]">
            <button
              onClick={() => {
                onCancel();
                setError("");
              }}
              className="lfg-action-button flex-1 px-4 py-2"
              disabled={isSubmitting}
            >
              Cancel
            </button>
            <DAoCButton
              onClick={onSubmit}
              className="flex-1"
              disabled={isSubmitting}
            >
              {isSubmitting ? "Saving..." : submitLabel}
            </DAoCButton>
          </div>
        </div>
      </div>
    </div>
  );
}

export default LFGForm;
