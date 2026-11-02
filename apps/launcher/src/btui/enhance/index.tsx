import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactElement,
} from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import { httpGet, httpPost } from "../../http/http";
import {
  eCraftingSkill,
  getCraftSkillName,
  getItemImageUrl2,
} from "../../util";
import {
  BTEmptyState,
  BTItemSlot,
  BTText,
  BTTextButton,
} from "../design-system";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { useEquippedGear } from "../hooks/useEquippedGear";
import { useBTRealtimeMessage } from "../hooks/useBTRealtimeMessage";
import { MessageType } from "../../websockets/MessageType";
import { InventoryItem } from "../auctionhouse";
import { PlayerInfo } from "../api/player";
import AwakeningBadge from "./AwakeningBadge";
import HowItWorks from "./HowItWorks";
import ItemList from "./ItemList";
import RequestPrompt from "./RequestPrompt";
import SealPanel from "./SealPanel";
import SlotRow, { SLOT_COLORS } from "./SlotRow";
import {
  getEnhanceAllItems,
  getSlots,
  getItemSlotLabel,
  getOptionError,
  getRequestSecondsRemaining,
  getSealOption,
  isListedItem,
  isSelfGroup,
  sortItems,
  withRequestDeadlines,
  type EnhancementRequest,
  type SlotView,
  type ItemToEnhance,
  type ItemToEnhanceGroup,
} from "./model";

export * from "./model";

interface Props {
  active?: boolean;
  chosenCraftSkill: eCraftingSkill;
  inventoryItems: InventoryItem[];
  refetchInventory: () => void;
  playerInfo?: PlayerInfo;
  updatePlayerInfo: () => void;
  setChosenCraftSkill: (skill: eCraftingSkill) => void;
}

interface RequestsPayload {
  pendingRequests?: Omit<EnhancementRequest, "expiresAt">[];
  outgoingRequests?: Omit<EnhancementRequest, "expiresAt">[];
}

type Notice = {
  tone: "info" | "error";
  text: string;
  /** Set while the notice is about a request waiting on this item; cleared when that request ends. */
  waitingFor?: string;
};

/**
 * Enhance: pick an item, add your main craft's enhancement, and watch it awaken.
 * Your own items change at once; someone else's wait for them to accept.
 */
function Enhance({
  playerInfo,
  inventoryItems,
  refetchInventory,
  active = true,
}: Props) {
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const { gear } = useEquippedGear(active);
  const loadSequenceRef = useRef(0);

  const [groups, setGroups] = useState<ItemToEnhanceGroup[]>([]);
  const [primaryCraftSkill, setPrimaryCraftSkill] = useState<eCraftingSkill>();
  const [pendingRequests, setPendingRequests] = useState<EnhancementRequest[]>(
    [],
  );
  const [outgoingRequests, setOutgoingRequests] = useState<
    EnhancementRequest[]
  >([]);
  const [loadError, setLoadError] = useState("");
  const [loaded, setLoaded] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [selectedGroupName, setSelectedGroupName] = useState("");
  const [selectedItemId, setSelectedItemId] = useState("");
  const [busyKey, setBusyKey] = useState("");
  // Deciding on an incoming request has its own busy state, so a long "Enhance all" never greys out
  // Accept/Decline while the request's 30 seconds run down.
  const [decidingId, setDecidingId] = useState("");
  const [notice, setNotice] = useState<Notice>();
  const [showHowTo, setShowHowTo] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const outgoingIdsRef = useRef<string[]>([]);

  const applyRequests = useCallback(
    (payload: RequestsPayload, onResolved: () => void) => {
      const outgoing = withRequestDeadlines(payload.outgoingRequests);
      const outgoingIds = outgoing.map((request) => request.requestId);
      // An outgoing request that disappeared was accepted or declined, which can change the target's item.
      const resolved = outgoingIdsRef.current.some(
        (id) => !outgoingIds.includes(id),
      );
      outgoingIdsRef.current = outgoingIds;

      setPendingRequests(withRequestDeadlines(payload.pendingRequests));
      setOutgoingRequests(outgoing);
      if (resolved) onResolved();
    },
    [],
  );

  const load = useCallback(() => {
    const sequence = ++loadSequenceRef.current;
    return httpGet("enhance/get-players")
      .then((response) => {
        if (sequence !== loadSequenceRef.current) return;
        setLoaded(true);
        if (!response || response.error) {
          setLoadError(response?.error || "Could not load your gear.");
          return;
        }

        setLoadError("");
        setGroups(response.players || []);
        setPrimaryCraftSkill(response.primaryCraftSkill);
        applyRequests(response, () => undefined);
      })
      .catch(() => {
        if (sequence !== loadSequenceRef.current) return;
        setLoaded(true);
        setLoadError("Could not load your gear. Please try Refresh again.");
      });
  }, [applyRequests]);

  useEffect(() => {
    if (!active) return;
    // Inventory pushes can arrive in a burst (including equip/unequip moves).
    // Refresh eligibility and previews once the burst settles, and on tab entry.
    const timer = window.setTimeout(() => void load(), 150);
    return () => window.clearTimeout(timer);
  }, [active, inventoryItems, gear, playerInfo?.name, load]);

  useEffect(() => {
    if (!active) return;
    const onFocus = () => void load();
    window.addEventListener("focus", onFocus);
    return () => window.removeEventListener("focus", onFocus);
  }, [active, load]);

  useEffect(
    () => () => {
      ++loadSequenceRef.current;
    },
    [],
  );

  // The server pushes request changes, so the prompt appears without polling.
  useBTRealtimeMessage<RequestsPayload>(
    MessageType.EnhanceRequestUpdate,
    (message) => applyRequests(message.Data || {}, () => void load()),
  );

  const hasLiveRequests = [...pendingRequests, ...outgoingRequests].some(
    (request) => getRequestSecondsRemaining(request, now) > 0,
  );
  useEffect(() => {
    if (!hasLiveRequests) return;
    setNow(Date.now());
    const id = window.setInterval(() => setNow(Date.now()), 500);
    return () => window.clearInterval(id);
  }, [hasLiveRequests]);

  const livePending = pendingRequests.filter(
    (request) => getRequestSecondsRemaining(request, now) > 0,
  );
  const waitingIds = useMemo(
    () =>
      new Set(
        outgoingRequests
          .filter((request) => getRequestSecondsRemaining(request, now) > 0)
          .map((request) => request.itemId),
      ),
    [outgoingRequests, now],
  );

  // A "waiting for X to accept" notice goes once that request is accepted, declined or runs out.
  const waitingNoticeSeenRef = useRef(false);
  useEffect(() => {
    if (!notice?.waitingFor) {
      waitingNoticeSeenRef.current = false;
      return;
    }
    if (waitingIds.has(notice.waitingFor)) waitingNoticeSeenRef.current = true;
    else if (waitingNoticeSeenRef.current) setNotice(undefined);
  }, [notice, waitingIds]);

  const ownName = playerInfo?.name;
  const visibleGroups = useMemo(
    () =>
      groups
        .map((group) => ({
          ...group,
          items: sortItems(group.items.filter(isListedItem), waitingIds),
        }))
        .filter(
          (group) => group.items.length > 0 || isSelfGroup(group.name, ownName),
        )
        .sort(
          (a, b) =>
            Number(isSelfGroup(b.name, ownName)) -
            Number(isSelfGroup(a.name, ownName)),
        ),
    [groups, waitingIds, ownName],
  );

  const selectedGroup =
    visibleGroups.find((group) => group.name === selectedGroupName) ||
    visibleGroups[0];
  const selectedItem =
    selectedGroup?.items.find((item) => item.objectId === selectedItemId) ||
    selectedGroup?.items[0];
  const isOwnGroup = isSelfGroup(selectedGroup?.name, ownName);
  const groupLabel = (name: string) =>
    isSelfGroup(name, ownName) ? "My gear" : name;

  // Full delves are only available for items the player holds.
  const ownItemsByObjectId = useMemo(() => {
    const byObjectId = new Map<string, InventoryItem>();
    for (const item of [...inventoryItems, ...Object.values(gear)]) {
      if (item?.objectId) byObjectId.set(item.objectId, item);
    }
    return byObjectId;
  }, [inventoryItems, gear]);

  const withTooltip = (item: ItemToEnhance, icon: ReactElement) => {
    const delveItem = isOwnGroup
      ? ownItemsByObjectId.get(item.objectId)
      : undefined;
    if (!delveItem) return icon;
    return (
      <OverlayItemTooltip
        item={delveItem}
        playerLevel={playerInfo?.level || 0}
        placement="right"
      >
        {icon}
      </OverlayItemTooltip>
    );
  };

  const afterChange = () => {
    void load();
    refetchInventory();
  };

  const enhance = (
    item: ItemToEnhance,
    slot: SlotView["kind"] | "seal",
    skill?: eCraftingSkill,
  ) => {
    if (!selectedGroup || !skill || busyKey) return;

    // Keep this item in view while the list re-sorts, so the result shows here.
    setSelectedItemId(item.objectId);
    setNotice(undefined);
    setBusyKey(`${item.objectId}:${slot}`);
    httpPost("enhance/complete", {
      player: selectedGroup.name,
      itemId: item.objectId,
      craftSkillValue: skill,
    })
      .then((response) => {
        if (response?.error) {
          setNotice({ tone: "error", text: response.error });
          return;
        }
        if (response?.pendingApproval) {
          setNotice({
            tone: "info",
            text:
              response.message ||
              `Waiting for ${selectedGroup.name} to accept.`,
            waitingFor: item.objectId,
          });
        }
      })
      .finally(() => {
        setBusyKey("");
        afterChange();
      });
  };

  const readyItems = selectedGroup
    ? getEnhanceAllItems(selectedGroup.items).filter(
        (item) => !waitingIds.has(item.objectId),
      )
    : [];

  const enhanceAll = () => {
    if (!selectedGroup || !primaryCraftSkill || busyKey) return;

    if (selectedItem) setSelectedItemId(selectedItem.objectId);
    setNotice(undefined);
    setBusyKey("all");
    httpPost("enhance/complete-equipped", {
      player: selectedGroup.name,
      craftSkillValue: primaryCraftSkill,
    })
      .then((response) => {
        setNotice(
          response?.error
            ? { tone: "error", text: response.error }
            : {
                tone: "info",
                text:
                  response?.message ||
                  `Enhanced ${response?.successCount || 0} items.`,
              },
        );
      })
      .finally(() => {
        setBusyKey("");
        afterChange();
      });
  };

  const decide = (
    request: EnhancementRequest,
    decision: "accept" | "decline",
  ) => {
    if (decidingId) return;

    setDecidingId(request.requestId);
    httpPost(`enhance/request/${decision}`, { requestId: request.requestId })
      .then((response) => {
        if (response?.error) setNotice({ tone: "error", text: response.error });
        else if (decision === "accept")
          setNotice({
            tone: "info",
            text: `Accepted. ${request.enhancerName} is enhancing your ${request.itemName}.`,
          });
      })
      .finally(() => {
        setPendingRequests((current) =>
          current.filter((pending) => pending.requestId !== request.requestId),
        );
        setDecidingId("");
        afterChange();
      });
  };

  const SLOT_TITLES: Record<
    SlotView["kind"],
    { title: string; color: string }
  > = {
    base: { title: "Base craft", color: SLOT_COLORS.base },
    spellcraft: { title: "Spellcrafting", color: SLOT_COLORS.spellcraft },
    alchemy: { title: "Alchemy", color: SLOT_COLORS.alchemy },
  };

  const renderSlots = (item: ItemToEnhance) => {
    const waiting = waitingIds.has(item.objectId);

    return (
      <div className="craft-ingredients-table shrink-0 bt-border bg-black/15">
        {getSlots(item).map((slot) => {
          const look = SLOT_TITLES[slot.kind];
          const busy = busyKey === `${item.objectId}:${slot.kind}`;
          return (
            <SlotRow
              key={slot.kind}
              title={
                slot.kind === "base" && slot.skill
                  ? getCraftSkillName(slot.skill)
                  : look.title
              }
              color={look.color}
              slot={slot}
              isBusy={busy}
              busyLabel={isOwnGroup ? "Enhancing…" : "Sending request…"}
              isWaiting={waiting && slot.state === "ready"}
              actionLabel={
                slot.state === "ready"
                  ? isOwnGroup
                    ? "Enhance"
                    : `Ask ${selectedGroup?.name}`
                  : undefined
              }
              actionDisabled={slot.state !== "ready" || !!busyKey}
              onAction={() => enhance(item, slot.kind, slot.skill)}
              ownAction={isOwnGroup}
            />
          );
        })}
      </div>
    );
  };

  const renderCommandBar = (item?: ItemToEnhance) => {
    const seal = getSealOption(item);
    const sealError = getOptionError(seal);

    return (
      <div className="craft-command-bar flex shrink-0 items-center gap-[10px] px-[10px] py-[6px]">
        <div
          role={notice ? "status" : undefined}
          title={notice?.text}
          className={`min-w-0 flex-1 truncate text-[13px] ${
            notice?.tone === "error" ? "text-[#e88674]" : "text-[#9fd2aa]"
          }`}
        >
          {notice?.text}
        </div>
        {seal && item ? (
          <BTTextButton
            variant="primary"
            colorScheme="yellow"
            height={30}
            className="w-[170px] shrink-0"
            disabled={!!sealError || !!busyKey || waitingIds.has(item.objectId)}
            onClick={() => enhance(item, "seal", seal.skill)}
          >
            {busyKey === `${item.objectId}:seal`
              ? "Enhancing…"
              : isOwnGroup
                ? `Enhance (${seal.sealCostCount || 0} seals)`
                : `Ask ${selectedGroup?.name}`}
          </BTTextButton>
        ) : (
          <BTTextButton
            variant="primary"
            colorScheme={isOwnGroup ? "yellow" : "default"}
            height={30}
            className="w-[170px] shrink-0"
            disabled={readyItems.length === 0 || !!busyKey}
            onClick={enhanceAll}
          >
            {busyKey === "all"
              ? isOwnGroup
                ? "Enhancing…"
                : "Sending requests…"
              : readyItems.length === 0
                ? "Nothing to enhance"
                : isOwnGroup
                  ? `Enhance all (${readyItems.length})`
                  : `Ask for all (${readyItems.length})`}
          </BTTextButton>
        )}
      </div>
    );
  };

  const prompt = livePending[0];
  const sealOption = getSealOption(selectedItem);
  const hasEnhancement =
    !!selectedItem?.baseEnhancement ||
    !!selectedItem?.alchemyEnhancement ||
    !!selectedItem?.spellcraftEnhancement;

  return (
    <div className="flex h-full min-h-0 w-full flex-col pr-1 text-left text-white">
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div
        data-tauri-drag-region
        className="flex h-[42px] shrink-0 items-center justify-end gap-2 pl-[11px] pr-[18px]"
      >
        <BTTextButton
          height={28}
          className="mt-[4px]"
          onClick={() => setShowHowTo((value) => !value)}
        >
          {showHowTo ? "Back to gear" : "How it works"}
        </BTTextButton>
        <BTTextButton
          height={28}
          className="mt-[4px] min-w-[100px]"
          disabled={refreshing || !!busyKey}
          onClick={() => {
            setRefreshing(true);
            void load().finally(() => setRefreshing(false));
          }}
        >
          {refreshing ? "Refreshing…" : "Refresh"}
        </BTTextButton>
      </div>

      <section className="relative min-h-0 flex-1 overflow-hidden">
        {showHowTo ? (
          <HowItWorks />
        ) : loadError ? (
          <BTEmptyState className="h-full">{loadError}</BTEmptyState>
        ) : loaded && visibleGroups.length === 0 ? (
          <BTEmptyState className="h-full">
            Nothing nearby can be enhanced.
          </BTEmptyState>
        ) : (
          <div className="grid h-full grid-cols-[240px_minmax(0,1fr)] gap-[8px]">
            <ItemList
              groups={visibleGroups}
              selectedGroup={selectedGroup}
              onSelectGroup={(name) => {
                setSelectedGroupName(name);
                setSelectedItemId("");
                setNotice(undefined);
              }}
              getGroupLabel={groupLabel}
              selectedItemId={selectedItem?.objectId}
              onSelectItem={(item) => {
                setSelectedItemId(item.objectId);
                setNotice(undefined);
              }}
              waitingIds={waitingIds}
              iconVersion={iconVersion}
              withTooltip={withTooltip}
            />

            <main className="flex min-h-0 flex-col overflow-hidden bt-border bg-black/40">
              {selectedItem ? (
                <>
                  <div className="craft-recipe-hero flex shrink-0 items-center gap-[12px] bt-border-b px-[12px] py-[8px]">
                    {withTooltip(
                      selectedItem,
                      <BTItemSlot
                        background={getItemImageUrl2(
                          selectedItem.model,
                          44 / 32,
                          iconVersion,
                        )}
                        size={44}
                        surface="flat"
                        className="craft-recipe-main-slot shrink-0 bt-border bg-black"
                      />,
                    )}
                    <div className="min-w-0 flex-1">
                      <BTText
                        as="div"
                        bold
                        size="text-base"
                        tone="gold"
                        className="leading-none"
                        truncate
                      >
                        {selectedItem.name}
                      </BTText>
                      <div className="mt-[5px] truncate text-[12px] text-neutral-400">
                        {[
                          isOwnGroup ? undefined : selectedGroup?.name,
                          getItemSlotLabel(selectedItem.slot),
                          `Level ${selectedItem.level}`,
                          selectedItem.quality
                            ? `Quality ${selectedItem.quality}%`
                            : undefined,
                        ]
                          .filter(Boolean)
                          .join(" · ")}
                      </div>
                    </div>
                    <AwakeningBadge
                      awakening={selectedItem.awakening}
                      hasEnhancement={hasEnhancement}
                    />
                  </div>

                  <div className="flex min-h-0 flex-1 flex-col gap-[8px] overflow-y-auto px-[10px] py-[8px] [&>*]:shrink-0">
                    {sealOption ? (
                      <SealPanel option={sealOption} />
                    ) : (
                      renderSlots(selectedItem)
                    )}
                  </div>

                  {renderCommandBar(selectedItem)}
                </>
              ) : (
                <BTEmptyState className="h-full">
                  {!loaded
                    ? "Loading your gear…"
                    : selectedGroup?.items.length
                      ? "Pick an item to enhance."
                      : isOwnGroup
                        ? "None of your gear can be enhanced right now."
                        : "Nothing of theirs can be enhanced right now."}
                </BTEmptyState>
              )}
            </main>
          </div>
        )}

        {prompt && (
          <RequestPrompt
            request={prompt}
            secondsRemaining={getRequestSecondsRemaining(prompt, now)}
            queued={livePending.length - 1}
            busy={!!decidingId}
            onDecide={(decision) => decide(prompt, decision)}
          />
        )}
      </section>
    </div>
  );
}

export default Enhance;
