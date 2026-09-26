import { useEffect, useState } from "react";
import type { ReactNode } from "react";
import { getItemImageUrl2 } from "../../util";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  BTContentWell,
  BTEmptyState,
  BTItemSlot,
  BTListRow,
  BTPanel,
  BTSelect,
  BTTextButton,
  BTTextField,
} from "../design-system";
import {
  KeepAppearanceKind,
  KeepAppearanceOptions,
  KeepReforgeOrder,
  KeepReforgeState,
  applyKeepReforgeAppearance,
  depositKeepReforgePattern,
  getKeepReforgeAppearanceOptions,
  setKeepReforgeAppearanceRequest,
} from "../api/keepReforge";

const PANEL_CLASSES =
  "flex h-full flex-col overflow-hidden border border-neutral-700/65 bg-neutral-950/30 px-[8px] py-[8px]";
const TEXT_CLASS = "ysabeauBold text-base text-btgold";
const WELL_CLASSES =
  "border border-neutral-700/60 bg-black/20 px-[10px] py-[6px]";
const ROW_CLASSES =
  "mb-[4px] grid h-[38px] grid-cols-[28px_minmax(0,1fr)_auto] items-center gap-[8px] border border-neutral-700/50 px-[6px]";
const DEFAULT_RESOURCE_COST = 5;

type RunAction = (
  action: () => Promise<any>,
  success: string,
  options?: { reload?: boolean },
) => Promise<void>;

function Heading({ children }: { children: ReactNode }) {
  return (
    <div
      className={`${TEXT_CLASS} mb-[4px] shrink-0 border-b border-neutral-700/55 px-[4px] pb-[2px]`}
    >
      {children}
    </div>
  );
}

function LookIcon({
  kind,
  model,
}: {
  kind: KeepAppearanceKind;
  model: number;
}) {
  return (
    <BTItemSlot
      background={
        kind === KeepAppearanceKind.Skin && model
          ? getItemImageUrl2(model, 26 / 32)
          : ""
      }
      size={26}
      surface="flat"
      className="shrink-0"
    >
      {kind === KeepAppearanceKind.Glow ? (
        <span className="text-[12px] text-btgold">✦</span>
      ) : null}
    </BTItemSlot>
  );
}

function describeApplied(name?: string, by?: string) {
  if (!name) return "None yet";
  return by ? `${name} (by ${by})` : name;
}

function describeRequest(order: KeepReforgeOrder) {
  const wanted = [
    order.wantsSkin ? "a new appearance" : "",
    order.wantsGlow ? "a new glow" : "",
  ].filter(Boolean);
  if (wanted.length === 0) return "The owner has not asked for a new look.";
  const applier = order.appearanceApplierName
    ? `, applied by ${order.appearanceApplierName}`
    : ", with nobody named to apply it";
  return `The owner asks for ${wanted.join(" and ")}${applier}.`;
}

export default function KeepReforgeAppearance({
  state,
  selectedOrder,
  busy,
  runAction,
}: {
  state: KeepReforgeState | null;
  selectedOrder: KeepReforgeOrder | null;
  busy: boolean;
  runAction: RunAction;
}) {
  const cost = state?.appearanceResourceCost ?? DEFAULT_RESOURCE_COST;
  const [wantsSkin, setWantsSkin] = useState(false);
  const [wantsGlow, setWantsGlow] = useState(false);
  const [applierName, setApplierName] = useState("");
  const [options, setOptions] = useState<KeepAppearanceOptions | null>(null);
  const [glowChoices, setGlowChoices] = useState<Record<number, number>>({});

  useEffect(() => {
    setWantsSkin(!!selectedOrder?.wantsSkin);
    setWantsGlow(!!selectedOrder?.wantsGlow);
    setApplierName(selectedOrder?.appearanceApplierName ?? "");
  }, [
    selectedOrder?.orderId,
    selectedOrder?.wantsSkin,
    selectedOrder?.wantsGlow,
    selectedOrder?.appearanceApplierName,
  ]);

  const mayApply =
    !!selectedOrder?.mayApplySkin || !!selectedOrder?.mayApplyGlow;

  // Options are worked out against the stored item and where the player stands,
  // so they are asked for again whenever the order is reloaded.
  useEffect(() => {
    let cancelled = false;
    setOptions(null);
    if (!selectedOrder || !mayApply) return;

    getKeepReforgeAppearanceOptions(selectedOrder.orderId)
      .then((response) => {
        if (!cancelled) setOptions(response);
      })
      .catch(() => {
        if (!cancelled) setOptions(null);
      });

    return () => {
      cancelled = true;
    };
  }, [selectedOrder, mayApply]);

  const saveRequest = () => {
    if (!selectedOrder) return;
    runAction(
      () =>
        setKeepReforgeAppearanceRequest(
          selectedOrder.orderId,
          wantsSkin,
          wantsGlow,
          applierName.trim(),
        ),
      "Your request for this reforge has been saved.",
    );
  };

  const applySkin = (depositId: number, name: string) => {
    if (!selectedOrder) return;
    runAction(
      () => applyKeepReforgeAppearance(selectedOrder.orderId, depositId),
      `${name} has been worked into ${selectedOrder.itemName}.`,
    );
  };

  const applyGlow = (depositId: number) => {
    if (!selectedOrder) return;
    const effect = glowChoices[depositId];
    if (!effect) return;
    runAction(
      () =>
        applyKeepReforgeAppearance(selectedOrder.orderId, depositId, effect),
      `The glow has been worked into ${selectedOrder.itemName}.`,
    );
  };

  const deposit = (objectId: string, name: string) =>
    runAction(
      () => depositKeepReforgePattern(objectId),
      `${name} is now held in ${state?.keep?.name ?? "the keep"}'s forge.`,
    );

  const repertoire = state?.repertoire ?? [];
  const depositable = state?.depositablePatterns ?? [];

  const requestSection = selectedOrder && (
    <BTContentWell surface="embedded" className={`${WELL_CLASSES} shrink-0`}>
      <div className="text-sm leading-[17px] text-neutral-300">
        {describeRequest(selectedOrder)}
      </div>
      {selectedOrder.canEditAppearanceRequest && (
        <div className="mt-[6px] grid grid-cols-[auto_auto_minmax(0,1fr)_72px] items-center gap-[8px]">
          <DAoCCheckbox
            checked={wantsSkin}
            disabled={busy}
            onToggled={setWantsSkin}
          >
            <span className="text-sm text-neutral-200">Appearance</span>
          </DAoCCheckbox>
          <DAoCCheckbox
            checked={wantsGlow}
            disabled={busy}
            onToggled={setWantsGlow}
          >
            <span className="text-sm text-neutral-200">Glow</span>
          </DAoCCheckbox>
          <BTTextField
            className="bt-field h-[28px] w-full px-[6px]"
            placeholder="Character to apply it"
            value={applierName}
            disabled={busy}
            onChange={(event) => setApplierName(event.target.value)}
          />
          <BTTextButton
            fullWidth
            disabled={busy}
            tooltip="Save what you want on this item and who may apply it. Any character on the named player's account may apply it. You can change this until the reforge completes."
            onClick={saveRequest}
          >
            Save
          </BTTextButton>
        </div>
      )}
    </BTContentWell>
  );

  const appliedSection = selectedOrder && (
    <BTContentWell
      surface="embedded"
      className={`${WELL_CLASSES} mt-[6px] shrink-0 text-sm leading-[18px]`}
    >
      <div className="flex justify-between gap-[8px]">
        <span className="text-neutral-400">Appearance</span>
        <span className="truncate text-neutral-200">
          {describeApplied(
            selectedOrder.appliedSkinName,
            selectedOrder.appliedSkinBy,
          )}
        </span>
      </div>
      <div className="flex justify-between gap-[8px]">
        <span className="text-neutral-400">Glow</span>
        <span className="truncate text-neutral-200">
          {describeApplied(
            selectedOrder.appliedGlowName,
            selectedOrder.appliedGlowBy,
          )}
        </span>
      </div>
    </BTContentWell>
  );

  const applySection = selectedOrder && mayApply && (
    <div className="mt-[6px] flex min-h-0 flex-1 flex-col">
      <Heading>Apply from your repertoire</Heading>
      <div className="mb-[4px] shrink-0 px-[4px] text-sm leading-[16px] text-neutral-400">
        Each look costs {cost} of each frontier resource and {cost} Veil Dust,
        and shows on the item when it is claimed.
      </div>
      <BTContentWell
        surface="embedded"
        className="custom-scrollbar min-h-0 flex-1 overflow-y-auto border border-neutral-700/60 bg-black/20 p-[6px]"
      >
        {!options && (
          <BTEmptyState className="h-full">Reading the forge...</BTEmptyState>
        )}
        {options && !options.success && (
          <BTEmptyState className="h-full">{options.error}</BTEmptyState>
        )}
        {options?.success &&
          selectedOrder.mayApplySkin &&
          options.skins.map((skin) => (
            <BTListRow
              key={`skin-${skin.depositId}`}
              surface="embedded"
              className={ROW_CLASSES}
            >
              <LookIcon kind={KeepAppearanceKind.Skin} model={skin.model} />
              <span className="truncate text-sm text-neutral-200">
                {skin.name}
              </span>
              <BTTextButton
                disabled={busy || !options.canApplySkin || !skin.canApply}
                tooltip={
                  !options.canApplySkin
                    ? options.skinFailureReason
                    : skin.canApply
                      ? "Work this appearance into the item."
                      : skin.failureReason
                }
                onClick={() => applySkin(skin.depositId, skin.name)}
              >
                Apply
              </BTTextButton>
            </BTListRow>
          ))}
        {options?.success &&
          selectedOrder.mayApplyGlow &&
          options.glows.map((glow) => {
            const choices = glow.glows.filter((choice) => choice.canApply);
            const chosen = glowChoices[glow.depositId] ?? 0;
            return (
              <BTListRow
                key={`glow-${glow.depositId}`}
                surface="embedded"
                className={`${ROW_CLASSES} grid-cols-[28px_minmax(0,1fr)_minmax(0,1.2fr)_auto]`}
              >
                <LookIcon kind={KeepAppearanceKind.Glow} model={0} />
                <span className="truncate text-sm text-neutral-200">
                  {glow.name}
                </span>
                <BTSelect
                  ariaLabel="Glow"
                  className="bt-field h-[28px] px-[6px]"
                  menuClassName="min-w-[220px]"
                  value={chosen}
                  placeholder={
                    choices.length > 0 ? "Choose a glow" : "None fit this item"
                  }
                  disabled={busy || choices.length === 0}
                  options={choices.map((choice) => ({
                    value: choice.effect,
                    label: choice.name,
                  }))}
                  onChange={(effect) =>
                    setGlowChoices({ ...glowChoices, [glow.depositId]: effect })
                  }
                />
                <BTTextButton
                  disabled={busy || !options.canApplyGlow || !chosen}
                  tooltip={
                    !options.canApplyGlow
                      ? options.glowFailureReason
                      : chosen
                        ? "Work this glow into the item."
                        : "Choose a glow first."
                  }
                  onClick={() => applyGlow(glow.depositId)}
                >
                  Apply
                </BTTextButton>
              </BTListRow>
            );
          })}
        {options?.success &&
          options.skins.length === 0 &&
          options.glows.length === 0 && (
            <BTEmptyState className="h-full">
              Your repertoire at {selectedOrder.keepName} is empty.
            </BTEmptyState>
          )}
      </BTContentWell>
    </div>
  );

  return (
    <div className="grid h-full grid-cols-[minmax(0,1fr)_300px] gap-[8px]">
      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        <Heading>
          {selectedOrder
            ? `Look for ${selectedOrder.itemName}`
            : "Look for the reforge"}
        </Heading>
        {!selectedOrder ? (
          <BTEmptyState className="h-full">
            Select an order in Items in Forge to ask for, or apply, a new look.
          </BTEmptyState>
        ) : (
          <>
            {requestSection}
            {appliedSection}
            {applySection}
          </>
        )}
      </BTPanel>

      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        <Heading>Your Repertoire</Heading>
        {!state?.keep ? (
          <BTEmptyState className="h-full">
            Stand near a keep lord of your realm to see what its forge holds for
            you.
          </BTEmptyState>
        ) : (
          <>
            {!state.extractionCrafter && repertoire.length > 0 && (
              <div className="mb-[4px] shrink-0 px-[4px] text-sm leading-[16px] text-[#d8a86a]">
                You no longer hold Extraction Crafter in this realm. These are
                kept for you, but closed until you do again.
              </div>
            )}
            <BTContentWell
              surface="embedded"
              className="custom-scrollbar min-h-0 flex-1 overflow-y-auto border border-neutral-700/60 bg-black/20 p-[6px]"
            >
              {repertoire.map((look) => (
                <BTListRow
                  key={look.depositId}
                  surface="embedded"
                  className={ROW_CLASSES}
                >
                  <LookIcon kind={look.kind} model={look.model} />
                  <span className="truncate text-sm text-neutral-200">
                    {look.name}
                  </span>
                  <span className="text-[12px] text-neutral-400">
                    {look.kind === KeepAppearanceKind.Skin ? "Skin" : "Glow"}
                  </span>
                </BTListRow>
              ))}
              {repertoire.length === 0 && (
                <BTEmptyState className="h-full">
                  {state.extractionCrafter
                    ? `${state.keep.name} holds nothing of yours yet. Deposit an extracted skin or a glow pattern below.`
                    : "Extraction Crafters can leave extracted skins and glow patterns with a keep lord to build a repertoire."}
                </BTEmptyState>
              )}
            </BTContentWell>
            {state.extractionCrafter && (
              <div className="mt-[6px] flex max-h-[45%] shrink-0 flex-col">
                <Heading>Patterns in your pack</Heading>
                <BTContentWell
                  surface="embedded"
                  className="custom-scrollbar min-h-[46px] overflow-y-auto border border-neutral-700/60 bg-black/20 p-[6px]"
                >
                  {depositable.map((pattern) => (
                    <BTListRow
                      key={pattern.objectId}
                      surface="embedded"
                      className={ROW_CLASSES}
                    >
                      <LookIcon kind={pattern.kind} model={pattern.model} />
                      <span className="truncate text-sm text-neutral-200">
                        {pattern.name}
                      </span>
                      <BTTextButton
                        disabled={busy}
                        tooltip={`Leave ${pattern.name} with ${state.keep?.name}. The pattern is used up, but the look stays in your repertoire here for good.`}
                        onClick={() => deposit(pattern.objectId, pattern.name)}
                      >
                        Deposit
                      </BTTextButton>
                    </BTListRow>
                  ))}
                  {depositable.length === 0 && (
                    <div className="text-center text-sm text-neutral-400">
                      No extracted skins or glow patterns in your pack.
                    </div>
                  )}
                </BTContentWell>
              </div>
            )}
          </>
        )}
      </BTPanel>
    </div>
  );
}
