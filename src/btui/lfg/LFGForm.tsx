import DAoCButton from "../components/DAoCButton";
import { sum } from "../../util";
import { PlayerInfo } from "../api/player";
import { eCharacterClass } from "../../utils/eCharacterClass";
import DatePicker from "react-datepicker";
import "react-datepicker/dist/react-datepicker.css";
import moment from "moment";

// Enums matching the C# backend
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
}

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

function LFGForm({
  formData,
  setFormData,
  error,
  setError,
  isSubmitting,
  onSubmit,
  onCancel,
  playerInfo,
}: LFGFormProps) {
  const toggleRole = (role: keyof typeof eLFGClassRole) => {
    const existingRole = formData.neededRoles.find((r) => r.role === role);
    if (existingRole) {
      setFormData({
        ...formData,
        neededRoles: formData.neededRoles.filter((r) => r.role !== role),
      });
    } else {
      setFormData({
        ...formData,
        neededRoles: [...formData.neededRoles, { role, countNeeded: 1 }],
      });
    }
  };

  const updateRoleCount = (role: keyof typeof eLFGClassRole, count: number) => {
    setFormData({
      ...formData,
      neededRoles: formData.neededRoles.map((r) =>
        r.role === role ? { ...r, countNeeded: count } : r,
      ),
    });
  };

  const groupSize = sum(formData.neededRoles.map((role) => role.countNeeded));

  return (
    <div className="p-4 overflow-y-auto flex-1">
      <div className="space-y-4">
        {/* Select Character to Lead */}
        <div>
          <label className="block text-sm font-bold mb-2">
            Select Character to Lead
          </label>
          <select
            value={formData.characterId || ""}
            onChange={(e) =>
              setFormData({
                ...formData,
                characterId: e.target.value,
              })
            }
            className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2"
          >
            <option value="">Select a character...</option>
            {playerInfo?.allCharactersInfo?.map((character) => (
              <option key={character.id} value={character.id}>
                Level {character.level} {character.name} (
                {eCharacterClass[character.classId]})
              </option>
            ))}
          </select>
        </div>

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
          <div className="grid grid-cols-2 gap-1 mb-3">
            {[
              { value: eLFGClassRole.Any },
              { value: eLFGClassRole.Heals },
              { value: eLFGClassRole.Tank },
              { value: eLFGClassRole.Melee },
              { value: eLFGClassRole.Caster },
              { value: eLFGClassRole.Stealth },
              { value: eLFGClassRole.Speed },
              { value: eLFGClassRole.Bomb },
              { value: eLFGClassRole.DPS },
            ].map((role) => (
              <button
                key={role.value}
                onClick={() =>
                  toggleRole(role.value as keyof typeof eLFGClassRole)
                }
                className={`px-3 py-2 rounded border flex items-center justify-center gap-2 ${
                  formData.neededRoles.some((r) => r.role === role.value)
                    ? "bg-blue-600 border-blue-500"
                    : "bg-neutral-800 border-neutral-600"
                }`}
                title={getRoleLabel(role.value as keyof typeof eLFGClassRole)}
              >
                <span className="text-sm">
                  {getRoleLabel(role.value as keyof typeof eLFGClassRole)}
                </span>
              </button>
            ))}
          </div>

          {/* Selected Roles with Count */}
          {formData.neededRoles.length > 0 && (
            <div className="space-y-2 bg-neutral-900 p-3 rounded">
              <div className="text-xs text-neutral-400 mb-2">
                How many of each role? Group Size: {groupSize}
              </div>
              {formData.neededRoles.map((neededRole) => {
                const roleLabel = getRoleLabel(neededRole.role);

                return (
                  <div
                    key={neededRole.role}
                    className="flex items-center gap-2"
                  >
                    <div className="flex items-center gap-2 flex-1">
                      <span className="text-sm">{roleLabel}:</span>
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
                      className="w-16 bg-neutral-800 border border-neutral-600 rounded px-2 py-1 text-sm"
                    />
                  </div>
                );
              })}
            </div>
          )}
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

        {/* Start Time */}
        <div>
          <label className="block text-sm font-bold mb-2">
            Start Time (Optional)
          </label>
          <DatePicker
            selected={
              formData.startTime ? moment(formData.startTime).toDate() : null
            }
            onChange={(date: Date | null) => {
              setFormData({
                ...formData,
                startTime: date
                  ? moment(date).format("YYYY-MM-DDTHH:mm")
                  : undefined,
              });
            }}
            showTimeSelect
            timeFormat="HH:mm"
            timeIntervals={15}
            dateFormat="MMMM d, yyyy h:mm aa"
            placeholderText="Select start time..."
            minDate={new Date()}
            className="w-full bg-neutral-800 border border-neutral-600 rounded px-3 py-2 text-white focus:outline-none focus:border-amber-500 focus:ring-1 focus:ring-amber-500"
            calendarClassName="medieval-datepicker"
            wrapperClassName="w-full"
            isClearable
          />
          <div className="text-xs text-neutral-500 mt-1">
            When will this group start? Leave empty for "starting now"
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
              onCancel();
              setError("");
            }}
            className="flex-1 px-4 py-2 bg-neutral-700 hover:bg-neutral-600 rounded"
            disabled={isSubmitting}
          >
            Cancel
          </button>
          <DAoCButton
            onClick={onSubmit}
            className="flex-1"
            disabled={isSubmitting}
          >
            {isSubmitting ? "Creating..." : "Create Posting"}
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}

export default LFGForm;
