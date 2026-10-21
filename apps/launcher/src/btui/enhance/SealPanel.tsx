import { BTText } from "../design-system";
import {
  getSealCostText,
  hasEnoughSeals,
  type EnhancePreviewResponse,
} from "./model";
import { SLOT_COLORS } from "./SlotRow";

interface SealPanelProps {
  option: EnhancePreviewResponse;
}

/**
 * Recovered Darkness Falls items take no crafted enhancements: they awaken with
 * seals and then grow in level as they are worn. Every requirement is listed
 * up front so the player knows why the button is off before pressing it.
 */
export default function SealPanel({ option }: SealPanelProps) {
  const enoughSeals = hasEnoughSeals(option);
  // Only "go to the station" errors belong on the station row; anything else (e.g. the wrong craft) is
  // its own requirement.
  const placeError =
    option.error && /station|must be (in|at)/i.test(option.error)
      ? option.error
      : undefined;
  const otherError = option.error && !placeError ? option.error : undefined;

  return (
    <>
      <BTText as="div" bold size="text-sm" tone="gold" className="uppercase">
        Seal enhancement
      </BTText>
      <div
        className="bt-border bg-[rgba(7,7,7,0.68)] px-[12px] py-[7px]"
        style={{ boxShadow: `inset 3px 0 0 ${SLOT_COLORS.seal}` }}
      >
        <div className="flex items-baseline gap-[8px]">
          <span
            className="ysabeauBold text-[15px]"
            style={{ color: SLOT_COLORS.seal }}
          >
            Enhance with seals
          </span>
          <span className="text-[13px] text-neutral-500">
            instead of crafted enhancements
          </span>
        </div>
        <div className="mt-[4px] text-[14px] text-[#eee8e2]">
          Grows in level through its stages
        </div>
        <div className="text-[14px] text-neutral-400">
          You earn crafting skill each time it gains a level.
        </div>
      </div>

      <BTText
        as="div"
        bold
        size="text-sm"
        tone="gold"
        className="mt-[4px] uppercase"
      >
        Requirements
      </BTText>
      <div className="craft-ingredients-table bt-border bg-black/15">
        <RequirementRow
          label={getSealCostText(option)
            .replace(/^\d+ /, "")
            .replace(/^./, (c) => c.toUpperCase())}
          value={`${option.sealCount || 0}/${option.sealCostCount || 0}`}
          ok={enoughSeals}
        />
        <RequirementRow
          label="At the matching station in Darkness Falls"
          value={placeError ? "Not here" : "Ready"}
          detail={placeError}
          ok={!placeError}
        />
        {otherError && (
          <RequirementRow label={otherError} value="Blocked" ok={false} />
        )}
      </div>
    </>
  );
}

function RequirementRow({
  label,
  value,
  detail,
  ok,
}: {
  label: string;
  value: string;
  detail?: string;
  ok: boolean;
}) {
  return (
    <div
      className="grid grid-cols-[minmax(0,1fr)_110px] items-center gap-[10px] bt-border-b px-[12px] py-[6px] last:border-b-0"
      style={{
        boxShadow: `inset 3px 0 0 ${ok ? SLOT_COLORS.ready : SLOT_COLORS.blocked}`,
      }}
    >
      <div className="min-w-0">
        <div className="truncate text-[14px] text-[#eee8e2]">{label}</div>
        {detail && (
          <div className="truncate text-[13px] text-neutral-400">{detail}</div>
        )}
      </div>
      <div
        className="text-center text-[14px]"
        style={{ color: ok ? SLOT_COLORS.ready : SLOT_COLORS.blocked }}
      >
        {value}
      </div>
    </div>
  );
}
