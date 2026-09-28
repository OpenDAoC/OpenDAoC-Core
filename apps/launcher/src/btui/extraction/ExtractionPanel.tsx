import { useCallback, useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { FaSyncAlt } from "react-icons/fa";
import "./../shared.css";
import { getItemImageUrl2 } from "../../util";
import {
  BTContentWell,
  BTEmptyState,
  BTListRowButton,
  BTPanel,
  BTIconTextButton,
  BTTabsN,
  BTTextButton,
} from "../design-system";
import {
  ExtractionItem,
  ExtractionKind,
  ExtractionState,
  extractPatternFromItem,
  getExtractionState,
  primeItemForExtraction,
} from "../api/extraction";
import {
  DEFAULT_FRONTIER_RESOURCE_CARRY_CAP,
  FRONTIER_RESOURCES,
  ResourceCountChip,
  cappedCarryTotals,
} from "../components/FrontierResources";
import { usePlayerRealm } from "../components/PlayerInfoProvider";
import {
  GOLD_BORDER_CLASS,
  REALM_BORDER_CLASS,
} from "../components/realmColors";

const PANEL_CLASSES =
  "flex h-full flex-col overflow-hidden border border-neutral-700/65 bg-neutral-950/30 px-[8px] py-[8px]";
const TEXT_CLASS = "ysabeauBold text-base text-btgold";

type ExtractionTab = "items" | "help";

const HELP_STEPS = [
  "You need Skin Extraction or Glow Extraction from realm standing, and 1000 in the tradeskill that makes the item.",
  "Stand at an Exposed keep held by your realm. Both priming and extraction happen there.",
  "Prime an item from the Your Items tab. Priming costs 1 of each frontier resource and 1 Veil Dust.",
  "Wear the primed item and kill things. It charges the way a quality assessment does.",
  "At 100%, return to a keep and extract either its appearance or its glow for 5 of each frontier resource and 5 Veil Dust",
  "The item is unprimed and keeps its appearance. Each further extraction from it takes proportionally longer to charge.",
  "An extracted skin can only be used by the realm and class the original item was restricted to. Patterns are otherwise freely tradeable.",
];

function itemIconStyle(model?: number, size = 36) {
  const background = model ? getItemImageUrl2(model, size / 32) : "";
  return background ? { background } : undefined;
}

function SectionHeader({
  children,
  right,
}: {
  children: ReactNode;
  right?: ReactNode;
}) {
  return (
    <div className="mb-[6px] flex h-[30px] shrink-0 items-center justify-between border-b border-neutral-700/55 px-[4px]">
      <span className={`${TEXT_CLASS} truncate`}>{children}</span>
      {right ? <span className="shrink-0">{right}</span> : null}
    </div>
  );
}

const UNPRIMED_BORDER_CLASS = "border-neutral-700/50";

/**
 * The list reads an item's state off its border alone: nothing for an unprimed
 * item, the player's realm colour while it charges, gold once it is ready.
 */
function itemBorderClass(item: ExtractionItem, realm: number) {
  if (!item.primed) return UNPRIMED_BORDER_CLASS;
  if (item.primingComplete) return GOLD_BORDER_CLASS;
  return REALM_BORDER_CLASS[realm] ?? UNPRIMED_BORDER_CLASS;
}

/** Progress is reported in points, so the bar needs the pair to mean anything. */
function primingPercent(item: ExtractionItem) {
  if (!item.primingPointsNeeded) return 0;
  return Math.min(
    100,
    Math.max(0, (item.primingProgress / item.primingPointsNeeded) * 100),
  );
}

export interface ExtractionPanelProps {
  /** False while another craft tab is showing, so the panel can drop its
      last result line rather than serve it up again on the way back. */
  active?: boolean;
}

export default function ExtractionPanel({
  active = true,
}: ExtractionPanelProps) {
  const playerRealm = usePlayerRealm();
  const [state, setState] = useState<ExtractionState | null>(null);
  const [selectedItemId, setSelectedItemId] = useState<string | null>(null);
  const [tab, setTab] = useState<ExtractionTab>("items");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  const load = useCallback(async () => {
    setBusy(true);
    try {
      const response = await getExtractionState();
      setState(response);
    } catch {
      setMessage("Could not read your extraction state.");
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    setMessage("");
  }, [active]);

  const items = state?.items ?? [];
  const carryCap =
    state?.frontierResourceCarryCap ?? DEFAULT_FRONTIER_RESOURCE_CARRY_CAP;
  const { carried: carriedResourceTotal, cap: carriedResourceTotalCap } =
    cappedCarryTotals(state?.resources, carryCap);

  const selectedItem = useMemo(
    () => items.find((entry) => entry.item.objectId === selectedItemId) ?? null,
    [items, selectedItemId],
  );

  useEffect(() => {
    if (!selectedItemId && items.length > 0) {
      setSelectedItemId(items[0].item.objectId);
    }
  }, [items, selectedItemId]);

  const runAction = async (
    action: () => Promise<{ success: boolean; error?: string }>,
    success: string,
  ) => {
    setBusy(true);
    try {
      const response = await action();
      setMessage(
        response?.success ? success : response?.error || "That failed.",
      );
    } catch {
      setMessage("That failed.");
    } finally {
      setBusy(false);
      await load();
    }
  };

  const prime = (item: ExtractionItem) =>
    runAction(
      () => primeItemForExtraction(item.item.objectId),
      `${item.item.name} is primed. Wear it in battle to charge it.`,
    );

  const extract = (item: ExtractionItem, kind: ExtractionKind) =>
    runAction(
      () => extractPatternFromItem(item.item.objectId, kind),
      kind === "glow"
        ? `You extract the glow of ${item.item.name}.`
        : `You extract the appearance of ${item.item.name}.`,
    );

  const headerCluster = (
    <div className="ml-auto flex min-w-0 shrink items-center gap-[8px]">
      <div className="min-w-0 max-w-[190px] text-right">
        <div className="ysabeauBold truncate text-[14px] leading-[16px] text-btgold">
          {state?.atKeep ? "At Keep" : "Not At A Keep"}
        </div>
        {!state?.atKeep && state?.keepFailureReason && (
          <div className="truncate text-[12px] leading-[13px] text-neutral-400">
            {state.keepFailureReason}
          </div>
        )}
      </div>
      <BTContentWell
        surface="embedded"
        className="flex h-[30px] shrink-0 items-center gap-[5px] border border-neutral-700/70 bg-black/30 px-[6px]"
      >
        {FRONTIER_RESOURCES.map((resource) => (
          <ResourceCountChip
            key={`pack-${resource.key}`}
            resource={resource}
            count={state?.resources?.[resource.key] ?? 0}
            cap={resource.capped ? carryCap : undefined}
            carriedTotal={carriedResourceTotal}
            carriedCap={carriedResourceTotalCap}
          />
        ))}
      </BTContentWell>
      <BTIconTextButton
        disabled={busy}
        height={30}
        tooltip="Reload your items and keep status."
        tooltipPlacement="bottom"
        className="w-[110px] shrink-0"
        icon={<FaSyncAlt className={busy ? "animate-spin" : ""} />}
        onClick={() => void load()}
      >
        Refresh
      </BTIconTextButton>
    </div>
  );

  const detail = selectedItem ? (
    <>
      <SectionHeader
        right={
          <span className={`${TEXT_CLASS} leading-none`}>
            {selectedItem.primed
              ? `${selectedItem.primingProgress.toFixed(1)} / ${selectedItem.primingPointsNeeded}`
              : "Unprimed"}
          </span>
        }
      >
        {selectedItem.item.name}
      </SectionHeader>

      <div className="h-[6px] w-full overflow-hidden border border-neutral-700/70 bg-black/40">
        <div
          className="h-full bg-[#7d8a5f]"
          style={{ width: `${primingPercent(selectedItem)}%` }}
        />
      </div>

      <div className="mt-[8px] flex flex-col gap-[4px] text-[14px] leading-[18px] text-neutral-300">
        <span>
          Charge to prime: {selectedItem.primingPointsNeeded}
          {selectedItem.extractionCount > 0 && (
            <span className="text-neutral-400">
              {" "}
              — {selectedItem.primingBasePoints} base, x
              {selectedItem.extractionCount + 1} for{" "}
              {selectedItem.extractionCount} earlier extraction
              {selectedItem.extractionCount === 1 ? "" : "s"}
            </span>
          )}
        </span>
        <span className="text-neutral-400">
          Charge is earned by wearing the item and killing things, like a
          quality assessment.
        </span>
        <span>
          {selectedItem.capturedGlow > 0
            ? "This item has a glow and an appearance to extract."
            : "This item has an appearance to extract, but no glow."}
        </span>
        {selectedItem.primed && selectedItem.primedBy && (
          <span className="text-neutral-400">
            Primed by {selectedItem.primedBy}
          </span>
        )}
      </div>

      <div className="mt-auto flex flex-col gap-[6px] pt-[8px]">
        <BTTextButton
          fullWidth
          disabled={busy || !selectedItem.canPrime}
          tooltip={
            selectedItem.canPrime
              ? `Prime this item for ${state?.primingResourceCost ?? 1} of each frontier resource.`
              : selectedItem.primeFailureReason
          }
          onClick={() => void prime(selectedItem)}
        >
          Prime
        </BTTextButton>
        <BTTextButton
          fullWidth
          disabled={busy || !selectedItem.canExtractSkin}
          tooltip={
            selectedItem.canExtractSkin
              ? `Extract this appearance for ${state?.extractionResourceCost ?? 5} of each frontier resource.`
              : selectedItem.skinFailureReason
          }
          onClick={() => void extract(selectedItem, "skin")}
        >
          Extract Skin
        </BTTextButton>
        <BTTextButton
          fullWidth
          disabled={busy || !selectedItem.canExtractGlow}
          tooltip={
            selectedItem.canExtractGlow
              ? `Extract this glow for ${state?.extractionResourceCost ?? 5} of each frontier resource.`
              : selectedItem.glowFailureReason
          }
          onClick={() => void extract(selectedItem, "glow")}
        >
          Extract Glow
        </BTTextButton>
      </div>
    </>
  ) : (
    <BTEmptyState className="flex h-full flex-col justify-center">
      Select an item to prime or extract from.
    </BTEmptyState>
  );

  const itemsTab = (
    <div className="grid h-full grid-cols-[429px_minmax(0,1fr)] gap-[8px]">
      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        <SectionHeader
          right={
            items.length > 0 ? (
              <span className={`${TEXT_CLASS} leading-none`}>
                {items.length}
              </span>
            ) : null
          }
        >
          Your Items
        </SectionHeader>
        <BTContentWell
          surface="embedded"
          className="custom-scrollbar min-h-0 flex-1 overflow-y-auto border border-neutral-700/60 bg-black/20 p-[8px]"
        >
          {items.map((entry) => (
            <BTListRowButton
              key={entry.item.objectId}
              surface="embedded"
              selected={selectedItemId === entry.item.objectId}
              className={`mb-[4px] h-[52px] gap-[10px] border p-[6px] ${itemBorderClass(entry, playerRealm)}`}
              onClick={() => {
                if (entry.item.objectId === selectedItemId) return;
                setSelectedItemId(entry.item.objectId);
                setMessage("");
              }}
            >
              <div className="relative flex h-[38px] w-[38px] shrink-0 items-center justify-center bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]">
                <div
                  className="h-[36px] w-[36px]"
                  style={itemIconStyle(entry.item.model, 36)}
                />
              </div>
              <span className="min-w-0 flex-1">
                <span className="ysabeauBold block truncate text-[14px] leading-[18px] text-neutral-100">
                  {entry.item.name}
                </span>
                <span className="block truncate text-[13px] leading-[16px] text-neutral-400">
                  {entry.primed
                    ? `Primed ${primingPercent(entry).toFixed(0)}%`
                    : "Unprimed"}
                  {entry.primingComplete ? " - ready" : ""}
                </span>
              </span>
            </BTListRowButton>
          ))}
          {items.length === 0 && (
            <BTEmptyState className="flex h-full flex-col justify-center gap-[10px]">
              <span>No items you can prime or extract from.</span>
            </BTEmptyState>
          )}
        </BTContentWell>
      </BTPanel>

      <BTPanel variant="embedded" className={PANEL_CLASSES}>
        {detail}
      </BTPanel>
    </div>
  );

  const helpTab = (
    <BTPanel variant="embedded" className={PANEL_CLASSES}>
      <SectionHeader>How Item Extraction Works</SectionHeader>
      <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto pr-[4px]">
        <div className="mx-auto flex max-w-[620px] flex-col gap-[3px]">
          {HELP_STEPS.map((step, index) => (
            <div
              key={step}
              className="grid h-auto grid-cols-[24px_1fr] items-center gap-[8px] px-[8px] py-[3px]"
            >
              <span className="flex h-[20px] w-[20px] items-center justify-center border border-neutral-700/70 bg-black/50 text-[13px] text-btgold">
                {index + 1}
              </span>
              <span className="text-left text-[14px] leading-[17px] text-neutral-300">
                {step}
              </span>
            </div>
          ))}
        </div>
      </div>
    </BTPanel>
  );

  return (
    <div className="ysabeau flex h-full w-full flex-col overflow-hidden px-[12px] pb-[6px] pt-[10px] text-neutral-300">
      <div className="mb-[8px] flex h-[34px] shrink-0 items-center gap-[10px]">
        <BTTabsN
          bare
          className="extraction-tabs ysabeauBold shrink-0"
          value={tab}
          onValueChange={(next) => {
            setTab(next as ExtractionTab);
            setMessage("");
          }}
          tabs={[
            { value: "items", label: "Your Items" },
            { value: "help", label: "Help" },
          ]}
        />
        {headerCluster}
      </div>
      <div className="min-h-0 flex-1">
        {tab === "items" && itemsTab}
        {tab === "help" && helpTab}
      </div>
      <div className="mt-[4px] h-[15px] shrink-0 truncate text-[13px] leading-[15px] text-neutral-200">
        {message}
      </div>
    </div>
  );
}
