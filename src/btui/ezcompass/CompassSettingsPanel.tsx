import { HIT_AREA_ATTRIBUTE } from "../hooks/useClickThroughHitAreas";
import {
  compassMarkerTypeLabels,
  compassMarkerTypes,
  MAX_COMPASS_FOV,
  MAX_COMPASS_RANGE,
  MAX_COMPASS_SCALE,
  MAX_COMPASS_WIDTH,
  MIN_COMPASS_FOV,
  MIN_COMPASS_RANGE,
  MIN_COMPASS_SCALE,
  MIN_COMPASS_WIDTH,
  type CompassSettings,
} from "./compassSettings";
import type { MapMarkerType } from "../components/MapMarker";

interface Props {
  settings: CompassSettings;
  onChange: (patch: Partial<CompassSettings>) => void;
  onMarkerVisibleChange: (type: MapMarkerType, visible: boolean) => void;
  onReset: () => void;
  onClose: () => void;
}

const Slider = ({
  label,
  value,
  min,
  max,
  step,
  suffix,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  step: number;
  suffix: string;
  onChange: (value: number) => void;
}) => (
  <label className="block">
    <span className="mb-1 flex items-center justify-between text-[11px] text-neutral-400">
      {label}
      <span className="text-btgold">
        {value}
        {suffix}
      </span>
    </span>
    <input
      aria-label={label}
      className="btui-roleplay-slider"
      type="range"
      min={min}
      max={max}
      step={step}
      value={value}
      onChange={(event) => onChange(Number(event.currentTarget.value))}
    />
  </label>
);

const Toggle = ({
  label,
  checked,
  onChange,
}: {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
}) => (
  <label className="flex cursor-pointer items-center gap-2 text-[12px] text-neutral-200">
    <input
      type="checkbox"
      checked={checked}
      onChange={(event) => onChange(event.currentTarget.checked)}
      className="h-[13px] w-[13px] accent-neutral-400"
    />
    <span className="truncate">{label}</span>
  </label>
);

/**
 * Opened with a right-click on the ribbon. The window grows to make room for
 * it, so it is laid out as a plain block rather than as a popup that would be
 * clipped by a window only as tall as the compass itself.
 */
export default function CompassSettingsPanel({
  settings,
  onChange,
  onMarkerVisibleChange,
  onReset,
  onClose,
}: Props) {
  return (
    <div
      {...{ [HIT_AREA_ATTRIBUTE]: "" }}
      className="ysabeau flex h-full w-full flex-col border border-[#4a4540]/60 bg-black/95 text-neutral-200"
      onContextMenu={(event) => event.preventDefault()}
    >
      <div className="flex h-[26px] shrink-0 items-center justify-between border-b border-[#4a4540]/45 px-2 text-[12px]">
        <span className="ysabeauBold text-btgold">Compass</span>
        <div className="flex items-center gap-2">
          <button
            className="text-neutral-400 transition-colors hover:text-white"
            onClick={onReset}
          >
            Reset
          </button>
          <button
            className="text-neutral-400 transition-colors hover:text-white"
            onClick={onClose}
          >
            Close
          </button>
        </div>
      </div>

      <div className="flex min-h-0 flex-1 gap-3 overflow-y-auto p-2">
        <div className="flex w-[160px] shrink-0 flex-col gap-2">
          <Slider
            label="Width"
            value={settings.width}
            min={MIN_COMPASS_WIDTH}
            max={MAX_COMPASS_WIDTH}
            step={10}
            suffix="px"
            onChange={(width) => onChange({ width })}
          />
          <Slider
            label="Arc"
            value={settings.fieldOfView}
            min={MIN_COMPASS_FOV}
            max={MAX_COMPASS_FOV}
            step={10}
            suffix="°"
            onChange={(fieldOfView) => onChange({ fieldOfView })}
          />
          <Slider
            label="Range"
            value={settings.range}
            min={MIN_COMPASS_RANGE}
            max={MAX_COMPASS_RANGE}
            step={500}
            suffix=""
            onChange={(range) => onChange({ range })}
          />
          <Slider
            label="Scale"
            value={Math.round(settings.scale * 100)}
            min={Math.round(MIN_COMPASS_SCALE * 100)}
            max={Math.round(MAX_COMPASS_SCALE * 100)}
            step={5}
            suffix="%"
            onChange={(percent) => onChange({ scale: percent / 100 })}
          />
          <div className="mt-1 flex flex-col gap-1">
            <Toggle
              label="Compass points"
              checked={settings.showCardinals}
              onChange={(showCardinals) => onChange({ showCardinals })}
            />
            <Toggle
              label="Distances"
              checked={settings.showDistances}
              onChange={(showDistances) => onChange({ showDistances })}
            />
            <Toggle
              label="Names"
              checked={settings.showNames}
              onChange={(showNames) => onChange({ showNames })}
            />
            <Toggle
              label="Pin what's behind"
              checked={settings.pinOffScreen}
              onChange={(pinOffScreen) => onChange({ pinOffScreen })}
            />
            <Toggle
              label="Backing plate"
              checked={settings.showBackground}
              onChange={(showBackground) => onChange({ showBackground })}
            />
          </div>
        </div>

        <div className="min-w-0 flex-1">
          <div className="mb-1 text-[11px] uppercase text-neutral-500">
            Markers
          </div>
          <div className="grid grid-cols-2 gap-x-3 gap-y-1">
            {compassMarkerTypes.map((type) => (
              <Toggle
                key={type}
                label={compassMarkerTypeLabels[type]}
                checked={settings.markerVisibility[type] === true}
                onChange={(visible) => onMarkerVisibleChange(type, visible)}
              />
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
