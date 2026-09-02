import { useEffect, useMemo, useState } from "react";
import DatePicker from "react-datepicker";
import moment from "moment";
import DAoCButton from "../components/DAoCButton";
import { BTSelect } from "../design-system";
import { sum } from "../../util";
import { PlayerInfo } from "../api/player";
import { eCharacterClass } from "../../utils/eCharacterClass";
import {
  CreateLFGPostingDto,
  eLFGActivityType,
  eLFGClassRole,
  LFGGroupingMode,
} from "./LFGForm";

interface LFGCreateFlowProps {
  formData: CreateLFGPostingDto;
  setFormData: (data: CreateLFGPostingDto) => void;
  error: string;
  setError: (error: string) => void;
  isSubmitting: boolean;
  onSubmit: () => void;
  onCancel: () => void;
  playerInfo?: PlayerInfo;
}

const STEPS = [
  {
    label: "Leader",
    title: "Who is leading?",
  },
  {
    label: "Plan",
    title: "What are you doing?",
  },
  {
    label: "Grouping",
    title: "How should people join?",
  },
  {
    label: "Roles",
    title: "Who do you need?",
  },
  {
    label: "Review",
    title: "Ready to post?",
  },
];

const ROLE_OPTIONS = [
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
] as Array<keyof typeof eLFGClassRole>;

const SCHEDULE_PRESETS = [
  { label: "Now", minutes: 0 },
  { label: "30m", minutes: 30 },
  { label: "1h", minutes: 60 },
  { label: "2h", minutes: 120 },
  { label: "Tonight", minutes: -1 },
  { label: "Tomorrow", minutes: -2 },
];

const getRoleLabel = (role: keyof typeof eLFGClassRole) => eLFGClassRole[role];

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
    return "Starting now";
  }

  const startDate = new Date(startTime);
  if (Number.isNaN(startDate.getTime())) {
    return "Scheduled";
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

function LFGCreateFlow({
  formData,
  setFormData,
  error,
  setError,
  isSubmitting,
  onSubmit,
  onCancel,
  playerInfo,
}: LFGCreateFlowProps) {
  const [step, setStep] = useState(0);
  const canCreateServerEvents = isAdminPlayer(playerInfo);
  const selectedCharacter = playerInfo?.allCharactersInfo?.find(
    (character) => character.id === formData.characterId,
  );
  const selectedStartDate = useMemo(
    () => (formData.startTime ? moment(formData.startTime).toDate() : null),
    [formData.startTime],
  );
  const groupSize = sum(formData.neededRoles.map((role) => role.countNeeded));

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

  const setStartDate = (date?: Date) => {
    setFormData({
      ...formData,
      startTime: date ? date.toISOString() : undefined,
    });
  };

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

  const validateStep = () => {
    if (step === 0 && !formData.characterId) {
      setError("Please select a character");
      return false;
    }

    if (step === 2 && !formData.groupingMode) {
      setError("Please select a grouping mode");
      return false;
    }

    if (step === 3 && formData.groupingMode === "roles" && groupSize <= 0) {
      setError("Please select at least one role");
      return false;
    }

    if (
      step === 3 &&
      (formData.groupingMode === "open" ||
        formData.groupingMode === "open-approval") &&
      (!formData.maxGroupSize || formData.maxGroupSize <= 0)
    ) {
      setError("Please set a maximum group size");
      return false;
    }

    setError("");
    return true;
  };

  const goNext = () => {
    if (!validateStep()) {
      return;
    }

    setStep((value) => Math.min(value + 1, STEPS.length - 1));
  };

  const goBack = () => {
    setError("");
    setStep((value) => Math.max(value - 1, 0));
  };

  const stepMeta = STEPS[step];

  return (
    <div className="px-5 pt-5 pb-4 flex-1 min-h-0 h-full flex flex-col">
      <div className="lfg-create-flow h-full min-h-0 flex flex-col">
        <div className="lfg-step-track">
          {STEPS.map((item, index) => (
            <button
              key={item.label}
              type="button"
              onClick={() => {
                if (index <= step) {
                  setError("");
                  setStep(index);
                  return;
                }

                if (index === step + 1 && validateStep()) {
                  setStep(index);
                }
              }}
              className={`lfg-step-tab rounded-md ${index === step ? "is-active" : ""} ${
                index < step ? "is-complete" : ""
              }`}
            >
              <span>{index + 1}</span>
              {item.label}
            </button>
          ))}
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto pr-2 mt-4">
          <div className="lfg-step-panel">
            <div className="flex items-start justify-between gap-5">
              <div className="text-left">
                <div className="lfg-kicker">Step {step + 1} of 5</div>
                <div className="text-xl ysabeauBold text-white mt-1">
                  {stepMeta.title}
                </div>
              </div>
              <div className="lfg-summary-card flex justify-start items-center gap-1 w-[220px] shrink-0">
                <div className="lfg-summary-value">
                  {selectedCharacter?.name || "No leader"}
                </div>
                <div className="mt-3 flex flex-wrap gap-1">
                  <span className="lfg-chip lfg-chip-soft">
                    {formData.groupingMode === "open" ||
                    formData.groupingMode === "open-approval"
                      ? `Max ${formData.maxGroupSize || "—"} people`
                      : `${groupSize} slot${groupSize === 1 ? "" : "s"}`}
                  </span>
                  <span className="lfg-chip lfg-chip-soft">
                    Lvl {formData.minLevel || 1}-{formData.maxLevel || 50}
                  </span>
                </div>
              </div>
            </div>

            <div className="mt-5">
              {step === 0 && (
                <div className="grid grid-cols-[minmax(0,1fr)_240px] gap-4">
                  <div className="lfg-subpanel p-4">
                    <div className="lfg-mini-label">Character to lead</div>
                    <div className="grid grid-cols-2 gap-2">
                      {playerInfo?.allCharactersInfo?.map((character) => (
                        <button
                          key={character.id}
                          type="button"
                          onClick={() => {
                            const minLevel = Math.max(1, character.level - 5);
                            const maxLevel = Math.min(50, character.level + 5);

                            setFormData({
                              ...formData,
                              characterId: character.id,
                              minLevel,
                              maxLevel,
                            });
                          }}
                          className={`lfg-character-option ${
                            formData.characterId === character.id
                              ? "is-active"
                              : ""
                          }`}
                        >
                          <span className="font-bold text-white">
                            {character.name}
                          </span>
                          <span>
                            Level {character.level}{" "}
                            {eCharacterClass[character.classId]}
                          </span>
                        </button>
                      ))}
                    </div>
                    {!playerInfo?.allCharactersInfo?.length && (
                      <div className="lfg-empty-state">
                        No characters available.
                      </div>
                    )}
                  </div>

                  <div className="lfg-subpanel p-4 text-left">
                    <div className="lfg-mini-label">Owner controls</div>
                    <div className="text-sm text-neutral-300">
                      The selected character owns applicant controls.
                    </div>
                  </div>
                </div>
              )}

              {step === 1 && (
                <div className="grid grid-cols-[minmax(0,1fr)_260px] gap-4">
                  <div className="space-y-4">
                    <div className="lfg-subpanel p-4">
                      <div className="lfg-mini-label">Activity</div>
                      <BTSelect
                        ariaLabel="Activity"
                        className="lfg-field"
                        value={formData.activityType}
                        options={[
                          {
                            value: eLFGActivityType.PvELeveling,
                            label: "Leveling",
                          },
                          { value: eLFGActivityType.RvR, label: "RvR" },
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

                    <div className="lfg-subpanel p-4">
                      <div className="lfg-mini-label">Objective</div>
                      <input
                        type="text"
                        maxLength={100}
                        value={formData.objective}
                        onChange={(e) =>
                          setFormData({
                            ...formData,
                            objective: e.target.value,
                          })
                        }
                        placeholder="e.g., Darkness Falls run, need heals + tank"
                        className="lfg-field"
                      />
                      <div className="mt-1 text-left text-xs text-neutral-500">
                        {formData.objective?.length || 0}/100
                      </div>
                    </div>

                    <div className="lfg-subpanel p-4">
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
                  </div>

                  <div className="lfg-subpanel p-4">
                    <div className="lfg-mini-label">Start time</div>
                    <div className="grid grid-cols-2 gap-2 mb-3">
                      {SCHEDULE_PRESETS.map((preset) => {
                        const presetDate = getPresetDate(preset.minutes);
                        const isActive =
                          (!presetDate && !formData.startTime) ||
                          (presetDate &&
                            selectedStartDate &&
                            Math.abs(
                              presetDate.getTime() -
                                selectedStartDate.getTime(),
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
                      placeholderText="Pick exact time..."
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
                </div>
              )}

              {step === 2 && (
                <div className="space-y-4">
                  <div className="lfg-subpanel p-4">
                    <div className="lfg-mini-label mb-4">
                      Choose how people join
                    </div>

                    <div className="space-y-3">
                      <button
                        type="button"
                        onClick={() =>
                          setFormData({
                            ...formData,
                            groupingMode: "open",
                            neededRoles: [],
                            maxGroupSize: formData.maxGroupSize || 8,
                          })
                        }
                        className={`w-full rounded border p-4 text-left transition-all ${
                          formData.groupingMode === "open"
                            ? "border-slate-300/55 bg-slate-600/18 shadow-[inset_0_0_0_1px_rgba(226,232,240,0.05)]"
                            : "border-neutral-700/70 bg-black/20 hover:border-slate-400/30"
                        }`}
                      >
                        <div className="font-bold text-white">
                          A) Open to All (Instant Join)
                        </div>
                        <div className="mt-1 text-sm text-neutral-400">
                          Anyone can join without permission
                        </div>
                      </button>

                      <button
                        type="button"
                        onClick={() =>
                          setFormData({
                            ...formData,
                            groupingMode: "open-approval",
                            neededRoles: [],
                            maxGroupSize: formData.maxGroupSize || 8,
                          })
                        }
                        className={`w-full rounded border p-4 text-left transition-all ${
                          formData.groupingMode === "open-approval"
                            ? "border-slate-300/55 bg-slate-600/18 shadow-[inset_0_0_0_1px_rgba(226,232,240,0.05)]"
                            : "border-neutral-700/70 bg-black/20 hover:border-slate-400/30"
                        }`}
                      >
                        <div className="font-bold text-white">
                          B) Open to All (Approval Required)
                        </div>
                        <div className="mt-1 text-sm text-neutral-400">
                          Players can request but you must accept them
                        </div>
                      </button>

                      <button
                        type="button"
                        onClick={() =>
                          setFormData({
                            ...formData,
                            groupingMode: "roles",
                            maxGroupSize: undefined,
                          })
                        }
                        className={`w-full rounded border p-4 text-left transition-all ${
                          formData.groupingMode === "roles"
                            ? "border-slate-300/55 bg-slate-600/18 shadow-[inset_0_0_0_1px_rgba(226,232,240,0.05)]"
                            : "border-neutral-700/70 bg-black/20 hover:border-slate-400/30"
                        }`}
                      >
                        <div className="font-bold text-white">
                          C) Specific Roles Required
                        </div>
                        <div className="mt-1 text-sm text-neutral-400">
                          Only players with selected roles can apply
                        </div>
                      </button>
                    </div>

                    {formData.groupingMode && (
                      <div className="mt-4 rounded border border-slate-500/25 bg-slate-950/45 p-3 text-left text-sm text-neutral-300">
                        {formData.groupingMode === "open" &&
                          "Anyone can join your group instantly without any approval needed."}
                        {formData.groupingMode === "open-approval" &&
                          "Anyone can request to join, but you'll need to accept them first."}
                        {formData.groupingMode === "roles" &&
                          "Only players matching your selected roles can request to join."}
                      </div>
                    )}
                  </div>
                </div>
              )}

              {step === 3 && (
                <div className="grid grid-cols-[minmax(0,1fr)_260px] gap-4">
                  {formData.groupingMode === "roles" && (
                    <>
                      <div className="lfg-subpanel p-4">
                        <div className="lfg-mini-label">Needed roles</div>
                        <div className="grid grid-cols-5 gap-2">
                          {ROLE_OPTIONS.map((role) => {
                            const selected = formData.neededRoles.some(
                              (entry) => entry.role === role,
                            );
                            return (
                              <button
                                key={role}
                                type="button"
                                onClick={() => toggleRole(role)}
                                className={`lfg-role-option ${
                                  selected ? "is-active" : ""
                                }`}
                              >
                                {getRoleLabel(role)}
                              </button>
                            );
                          })}
                        </div>
                      </div>

                      <div className="lfg-subpanel p-4">
                        <div className="text-left">
                          <div className="lfg-mini-label">Open slots</div>
                          <div className="mt-1 text-lg ysabeauBold text-white">
                            {groupSize} needed
                          </div>
                        </div>
                        <div className="mt-3 space-y-2">
                          {formData.neededRoles.length > 0 ? (
                            formData.neededRoles.map((neededRole) => (
                              <div
                                key={neededRole.role}
                                className="flex items-center gap-2"
                              >
                                <div className="flex-1 text-left text-sm w-[50px]">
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
                            ))
                          ) : (
                            <div className="text-left text-sm text-neutral-400">
                              Select roles on the left to set counts.
                            </div>
                          )}
                        </div>
                      </div>
                    </>
                  )}

                  {(formData.groupingMode === "open" ||
                    formData.groupingMode === "open-approval") && (
                    <div className="lfg-subpanel p-4">
                      <div className="space-y-4">
                        <div>
                          <div className="lfg-mini-label">
                            Maximum group size
                          </div>
                          <input
                            type="number"
                            min={1}
                            max={24}
                            value={formData.maxGroupSize || 8}
                            onChange={(e) =>
                              setFormData({
                                ...formData,
                                maxGroupSize: parseInt(e.target.value) || 8,
                              })
                            }
                            className="lfg-field"
                          />
                          <div className="mt-1 text-left text-xs text-neutral-500">
                            Total people that can join (including you)
                          </div>
                        </div>

                        {formData.groupingMode === "open-approval" && (
                          <div className="rounded border border-slate-500/25 bg-slate-950/45 p-3 text-left text-sm text-neutral-300">
                            Players will request to join and you'll review each
                            one individually.
                          </div>
                        )}

                        {formData.groupingMode === "open" && (
                          <div className="rounded border border-slate-500/25 bg-slate-950/45 p-3 text-left text-sm text-neutral-300">
                            Players can join instantly until the group reaches
                            maximum capacity.
                          </div>
                        )}
                      </div>
                    </div>
                  )}
                </div>
              )}

              {step === 4 && (
                <div className="grid grid-cols-[minmax(0,1fr)_260px] gap-4">
                  <div className="lfg-subpanel p-4 text-left">
                    <div className="lfg-mini-label">Summary</div>
                    <div className="mt-2 text-lg ysabeauBold text-white">
                      {formData.objective?.trim() || "Group listing"}
                    </div>
                    <div className="mt-2 text-sm text-neutral-300">
                      {selectedCharacter
                        ? `${selectedCharacter.name} leads as a level ${selectedCharacter.level} ${eCharacterClass[selectedCharacter.classId]}.`
                        : "No leader selected."}
                    </div>
                    <div className="mt-4 flex flex-wrap gap-2">
                      {formData.groupingMode === "open" && (
                        <span className="lfg-chip lfg-chip-highlight">
                          Open to all • Max {formData.maxGroupSize} people
                        </span>
                      )}
                      {formData.groupingMode === "open-approval" && (
                        <span className="lfg-chip lfg-chip-highlight">
                          Open to all (approval) • Max {formData.maxGroupSize}{" "}
                          people
                        </span>
                      )}
                      {formData.groupingMode === "roles" && (
                        <span className="lfg-chip lfg-chip-highlight">
                          {groupSize} slot{groupSize === 1 ? "" : "s"} needed
                        </span>
                      )}
                      <span className="lfg-chip lfg-chip-soft">
                        Lvl {formData.minLevel || 1}-{formData.maxLevel || 50}
                      </span>
                      <span className="lfg-chip lfg-chip-soft">
                        {formatStartTime(formData.startTime)}
                      </span>
                    </div>
                    <div className="mt-4 flex flex-wrap gap-2">
                      {formData.groupingMode === "roles" ? (
                        formData.neededRoles.map((role) => (
                          <span key={role.role} className="lfg-chip">
                            {role.countNeeded}x {getRoleLabel(role.role)}
                          </span>
                        ))
                      ) : (
                        <span className="lfg-chip">
                          {formData.groupingMode === "open"
                            ? "Instant join"
                            : "Players request to join"}
                        </span>
                      )}
                    </div>
                  </div>

                  <div className="lfg-subpanel p-4 text-left">
                    <div className="lfg-mini-label">Loot rules</div>
                    <div className="mt-3 space-y-3">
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
                </div>
              )}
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
            {selectedCharacter
              ? `${selectedCharacter.name} selected`
              : "Choose a leader to start"}
          </div>

          <div className="flex gap-2 min-w-[310px]">
            <button
              type="button"
              onClick={step === 0 ? onCancel : goBack}
              className="lfg-action-button flex-1 px-4 py-2"
              disabled={isSubmitting}
            >
              {step === 0 ? "Cancel" : "Back"}
            </button>
            {step < STEPS.length - 1 ? (
              <DAoCButton onClick={goNext} className="flex-1">
                Continue
              </DAoCButton>
            ) : (
              <DAoCButton
                onClick={onSubmit}
                className="flex-1"
                disabled={isSubmitting}
              >
                {isSubmitting ? "Saving..." : "Create Posting"}
              </DAoCButton>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}

export default LFGCreateFlow;
