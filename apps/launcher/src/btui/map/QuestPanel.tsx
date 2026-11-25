import { useContext } from "react";
import { AtlasContext } from "./zoneAtlas";
import Tooltip from "rc-tooltip";
import { Fragment, useEffect, useState } from "react";
import { useLocalStorage } from "@uidotdev/usehooks";
import BoringCheckbox from "../components/BoringCheckbox";
import ConfirmDialog from "../components/ConfirmDialog";
import { getConLevel } from "../../util";
import ParticipationPanel from "../components/ParticipationPanel";
import QuestStepCount from "../components/QuestStepCount";
import { QuestCategory } from "../journal";
import { Quest, QuestStep } from "../../models/Quest";
import { isLoreQuest, isQuestReadyToFinish } from "../questState";
import { abandonQuestAndSync } from "../abandonedQuests";
import { isCompanionWindow } from "../../http/http";
import { BTSelect } from "../design-system";
import { canShareQuest, shareQuestsWithGroup } from "../questSharing";

// Tints the eye icon to match the red the heatmap draws with.
export const HEATMAP_ACTIVE_ICON_FILTER =
  "[filter:brightness(0)_saturate(100%)_invert(45%)_sepia(72%)_saturate(2476%)_hue-rotate(343deg)_brightness(97%)_contrast(96%)]";

const TAB_BASE =
  "relative flex min-w-0 flex-1 items-center justify-center overflow-hidden border-r border-neutral-800 px-2 text-[13px] leading-none transition-colors last:border-r-0";
// The gold text is a clipped gradient background, so it has to live on the
// label instead of the tab itself or it would eat the tab's own background.
const TAB_ACTIVE =
  "bg-neutral-950 after:absolute after:inset-x-0 after:bottom-0 after:h-[2px] after:bg-[#ac9f93]";
const TAB_INACTIVE =
  "bg-black text-neutral-400 hover:bg-neutral-900/60 hover:text-neutral-200";
const TAB_LABEL = "relative truncate";
const TAB_LABEL_ACTIVE = "ysabeauBold relative truncate text-btgold";

// Only quests the player is actually on can drive a heatmap, and they are the
// only ones spread across zones - every other category is already one zone.
const CURRENT_QUESTS_CATEGORY = "Current Quests";
// Storyline rows (Realm Chronicles, Realm Follies) get a thin gold edge; lore rows also a parchment-coloured name.
const LORE_ROW_ACCENT = "shadow-[inset_2px_0_0_#8a7444]";
const LORE_NAME_COLOR = "text-[#d9c8a0]";

const questZoneLabel = (quest?: Quest) => quest?.zone?.trim() || "Other Quests";

// The quest context menu is positioned by hand, so its size has to be known
// before it renders to keep it inside the window.
const MENU_WIDTH = 168;
const MENU_HEIGHT = 96;

const MENU_ITEM_CLASS =
  "flex h-[26px] w-full items-center whitespace-nowrap px-3 text-left text-[13px] text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white disabled:cursor-not-allowed disabled:text-neutral-600 disabled:hover:bg-transparent";

export type QuestPanelTab = "quests" | "exploration" | "bestiary";

interface QuestPanelProps {
  activeTab: QuestPanelTab;
  onSelectTab: (tab: QuestPanelTab) => void;
  questCategories: QuestCategory[];
  selectedQuestId: number;
  onSelectQuest: (quest: Quest) => void;
  onPreviewQuestHeatmap: (quest: Quest | undefined) => void;
  heatmapQuestIds: number[];
  onToggleQuestHeatmap: (quest: Quest) => void;
  onClearQuestHeatmaps: () => void;
  isFetching: boolean;
  isFetched: boolean;
  refetchQuests: () => void;
  playerInfo: any;
  zoneExploreProgress: {
    percent: string;
    current: number;
    max: number;
  };
  missingExploration: {
    items: { type: string; name: string; area: string }[];
    loading: boolean;
    zoneName?: string;
  };
  namedTomeProgress: {
    current: number;
    max: number;
    loading: boolean;
    highlighted: boolean;
    status?: "unavailable" | "incomplete" | "ready" | "redeemed";
    tomeName?: string;
    redeemer?: {
      objectId: string;
      name: string;
      zoneId: number;
      zoneName: string;
      x: number;
      y: number;
      z: number;
    } | null;
  };
  onToggleNamedTomeHighlight: () => void;
  onlyShowMyQuests: boolean;
  isGrouped: boolean;
}

const QuestPanel: React.FC<QuestPanelProps> = ({
  activeTab,
  onSelectTab,
  questCategories,
  selectedQuestId,
  onSelectQuest,
  onPreviewQuestHeatmap,
  heatmapQuestIds,
  onToggleQuestHeatmap,
  onClearQuestHeatmaps,
  isFetching,
  isFetched,
  refetchQuests,
  playerInfo,
  zoneExploreProgress,
  missingExploration,
  namedTomeProgress,
  onToggleNamedTomeHighlight,
  onlyShowMyQuests,
  isGrouped,
}) => {
  const [expandedCategories, setExpandedCategories] = useLocalStorage<
    Record<string, boolean>
  >("mapQuestPanelExpandedCategories", {});

  // A panel can be replaced by detail/NPC views while the pointer remains
  // stationary, so explicitly restore the ordinary heatmap on unmount.
  useEffect(
    () => () => onPreviewQuestHeatmap(undefined),
    [onPreviewQuestHeatmap],
  );

  const isCategoryExpanded = (categoryName: string) => {
    return expandedCategories?.[categoryName] ?? true;
  };

  const toggleCategory = (categoryName: string) => {
    const currentState = expandedCategories ?? {};
    setExpandedCategories({
      ...currentState,
      [categoryName]: !isCategoryExpanded(categoryName),
    });
  };

  const [questContextMenu, setQuestContextMenu] = useState<{
    quest: Quest;
    left: number;
    top: number;
  } | null>(null);

  useEffect(() => {
    if (!questContextMenu) {
      return;
    }

    const close = () => setQuestContextMenu(null);
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        close();
      }
    };

    window.addEventListener("click", close);
    window.addEventListener("resize", close);
    window.addEventListener("keydown", closeOnEscape);
    return () => {
      window.removeEventListener("click", close);
      window.removeEventListener("resize", close);
      window.removeEventListener("keydown", closeOnEscape);
    };
  }, [questContextMenu]);

  const openQuestContextMenu = (
    quest: Quest,
    event: React.MouseEvent<HTMLElement>,
  ) => {
    event.preventDefault();
    event.stopPropagation();
    setQuestContextMenu({
      quest,
      left: Math.min(event.clientX, window.innerWidth - MENU_WIDTH - 4),
      top: Math.min(event.clientY, window.innerHeight - MENU_HEIGHT - 4),
    });
  };

  const shareFromContextMenu = (
    target: { questId: number } | { shareAll: true },
  ) => {
    setQuestContextMenu(null);
    void shareQuestsWithGroup(target);
  };

  const [questPendingAbandon, setQuestPendingAbandon] = useState<Quest | null>(
    null,
  );
  const [isAbandoning, setIsAbandoning] = useState(false);

  const isActiveQuest = (quest: Quest) =>
    !!quest.playerHas && !quest.isFinished && !quest.isTimeTrial;

  const isHeatmapEnabled = (quest: Quest) => heatmapQuestIds.includes(quest.id);

  // A finished quest that still owes the player a reward choice can only be
  // handed in from the detail view, so the button advertises that instead.
  const isPendingRewardClaim = (quest: Quest) =>
    isQuestReadyToFinish(quest) &&
    (quest.optionalRewards?.length ?? 0) > 0 &&
    (quest.numOptionalRewardsChoice ?? 0) > 0;

  // Grey-con quests award no experience, so abandoning them needs no warning.
  // Without both levels the con is unknown, so treat the quest as rewarding.
  const awardsNoExperience = (quest: Quest) => {
    const playerLevel = playerInfo?.level;
    if (!quest.recommendedLevel || !playerLevel) {
      return false;
    }

    return getConLevel(quest.recommendedLevel, playerLevel) === "daoc-gray";
  };

  const abandonQuests = async (questsToAbandon: Quest[]) => {
    if (isAbandoning || questsToAbandon.length === 0) {
      return;
    }

    setIsAbandoning(true);
    try {
      // One quest the server refuses to drop shouldn't strand the rest.
      for (const quest of questsToAbandon) {
        try {
          await abandonQuestAndSync(quest.id, refetchQuests);
        } catch (error) {
          console.error("[QuestPanel] Failed to abandon quest", {
            questId: quest.id,
            name: quest.name,
            error,
          });
        }
      }
    } finally {
      setIsAbandoning(false);
    }
  };

  const onAbandonQuestClick = (quest: Quest) => {
    if (awardsNoExperience(quest)) {
      void abandonQuests([quest]);
      return;
    }

    setQuestPendingAbandon(quest);
  };

  const confirmAbandonQuest = () => {
    const quest = questPendingAbandon;
    setQuestPendingAbandon(null);
    if (quest) {
      void abandonQuests([quest]);
    }
  };
  // Camelot Hills is zone 0, so the id has to be checked for presence rather
  // than truthiness or the tab disappears there.
  const showNamedTomeProgress = Boolean(
    playerInfo?.zoneId != null && playerInfo?.zoneName,
  );
  const hasNamedTome = namedTomeProgress.max > 0;
  const tomeName =
    namedTomeProgress.tomeName ??
    `Tome of ${playerInfo?.zoneName || "This Zone"}`;
  const isNamedTomeReady = namedTomeProgress.status === "ready";
  const [drop, setDrop] = useState("");
  const atlas = useContext(AtlasContext);
  const isQuestsTab = activeTab === "quests";
  const namedTomeValue = namedTomeProgress.loading
    ? "..."
    : hasNamedTome
      ? `${namedTomeProgress.current}/${namedTomeProgress.max}`
      : "-";

  // The clear button belongs with the quests that can toggle heatmaps, but a
  // heatmap outlives its quest leaving that category, so anything can host it.
  const heatmapClearCategory =
    questCategories.find(
      (category) => category.name === CURRENT_QUESTS_CATEGORY,
    )?.name ?? questCategories[0]?.name;

  let tomeSubtext = "Kill all named in this zone";
  if (namedTomeProgress.loading) {
    tomeSubtext = "Checking named tome progress";
  } else if (!hasNamedTome || namedTomeProgress.status === "unavailable") {
    tomeSubtext = "No named tome in this zone";
  } else if (namedTomeProgress.status === "redeemed") {
    tomeSubtext = "Redeemed";
  } else if (isNamedTomeReady && namedTomeProgress.redeemer) {
    tomeSubtext = `Claim from ${namedTomeProgress.redeemer.name} in ${namedTomeProgress.redeemer.zoneName}`;
  } else if (namedTomeProgress.highlighted) {
    tomeSubtext = "Unkilled areas highlighted";
  }

  return (
    <div
      className={`w-full ${
        isCompanionWindow ? "" : "border border-[#4a4540]/45"
      } bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]`}
    >
      {questContextMenu && (
        <div
          className="fixed z-[99999] overflow-hidden"
          style={{
            left: questContextMenu.left,
            top: questContextMenu.top,
            width: MENU_WIDTH,
            background: "rgba(10,10,10,0.96)",
            border: "1px solid rgba(76,72,68,0.72)",
            boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
          }}
          onClick={(event) => event.stopPropagation()}
          onContextMenu={(event) => event.preventDefault()}
        >
          <button
            type="button"
            disabled={!isGrouped || !canShareQuest(questContextMenu.quest)}
            onClick={() =>
              shareFromContextMenu({ questId: questContextMenu.quest.id })
            }
            className={MENU_ITEM_CLASS}
          >
            Share this Quest
          </button>
          <button
            type="button"
            disabled={!isGrouped}
            onClick={() => shareFromContextMenu({ shareAll: true })}
            className={MENU_ITEM_CLASS}
          >
            Share all Quests
          </button>
          {!isGrouped && (
            <div className="border-t border-neutral-800 px-3 py-1 text-[11px] leading-tight text-neutral-500">
              Join a group to share quests.
            </div>
          )}
        </div>
      )}
      {questPendingAbandon && (
        <ConfirmDialog
          title="Abandon Quest"
          text={`Are you sure you want to abandon ${questPendingAbandon.name}?`}
          onCancel={() => setQuestPendingAbandon(null)}
          onConfirm={confirmAbandonQuest}
        />
      )}
      {/* Tabs: quests and exploration swap the panel body, hunt named toggles
          the map highlight without leaving the current body. */}
      <div className="flex h-[34px] w-full items-stretch border-b border-neutral-800 bg-black">
        <Tooltip
          overlayClassName="pop-in pointer-events-none"
          destroyTooltipOnHide={true}
          placement="top"
          trigger={["hover"]}
          getTooltipContainer={() => document.body}
          overlay={
            <div className="px-2 py-1 bg-black text-white">
              {isQuestsTab ? "Click to refresh quests" : "Show quests"}
            </div>
          }
        >
          <button
            type="button"
            onClick={() =>
              isQuestsTab ? refetchQuests() : onSelectTab("quests")
            }
            className={`${TAB_BASE} ${isQuestsTab ? TAB_ACTIVE : TAB_INACTIVE}`}
          >
            <span className={isQuestsTab ? TAB_LABEL_ACTIVE : TAB_LABEL}>
              {isFetching ? "Refreshing..." : "Quests"}
            </span>
          </button>
        </Tooltip>

        <Tooltip
          overlayClassName="pop-in pointer-events-none"
          destroyTooltipOnHide={true}
          placement="top"
          trigger={["hover"]}
          getTooltipContainer={() => document.body}
          overlay={
            <div className="px-2 py-1 bg-black text-white">
              Show missing exploration
            </div>
          }
        >
          <button
            type="button"
            onClick={() => onSelectTab("exploration")}
            className={`${TAB_BASE} ${activeTab === "exploration" ? TAB_ACTIVE : TAB_INACTIVE}`}
          >
            <span className={isQuestsTab ? TAB_LABEL : TAB_LABEL_ACTIVE}>
              Exploration {zoneExploreProgress.percent}
            </span>
          </button>
        </Tooltip>

        <button
          className={`${TAB_BASE} ${activeTab === "bestiary" ? TAB_ACTIVE : TAB_INACTIVE}`}
          onClick={() => onSelectTab("bestiary")}
        >
          Bestiary
        </button>
        {showNamedTomeProgress && (
          <Tooltip
            overlayClassName="pop-in pointer-events-none"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            getTooltipContainer={() => document.body}
            overlay={
              <div className="px-2 py-1 bg-black text-white">
                <div className="ysabeauBold text-btgold">{tomeName}</div>
                <div>{tomeSubtext}</div>
              </div>
            }
          >
            <button
              type="button"
              onClick={onToggleNamedTomeHighlight}
              className={`${TAB_BASE} ${
                namedTomeProgress.highlighted
                  ? "bg-[#2a0707] text-red-200 shadow-[inset_0_0_16px_rgba(185,28,28,0.55)] after:absolute after:inset-x-0 after:bottom-0 after:h-[2px] after:bg-red-400"
                  : isNamedTomeReady
                    ? "ysabeauBold bg-[#130c22] text-white shadow-[inset_0_0_18px_rgba(124,58,237,0.2)]"
                    : TAB_INACTIVE
              }`}
            >
              <span className="relative truncate">Named {namedTomeValue}</span>
            </button>
          </Tooltip>
        )}
      </div>

      {/* Exploration tab: progress on top, then everything still undiscovered */}
      {activeTab === "exploration" && (
        <div className="flex h-[578px] flex-col">
          <div className="relative h-[28px] shrink-0 overflow-hidden border-b border-neutral-800 bg-black">
            <div
              style={{
                width: zoneExploreProgress.percent,
                background:
                  zoneExploreProgress.percent === "100%"
                    ? "rgba(88,28,135,0.7)"
                    : "linear-gradient(to right, rgba(88,28,135,0.7) 0%, rgba(88,28,135,0.7) 65%, rgba(88,28,135,0.0) 100%)",
              }}
              className="absolute inset-y-0 left-0"
            />
            <div className="relative flex h-full items-center justify-between gap-2 pl-[9px] pr-2">
              <span className="min-w-0 truncate text-sm text-neutral-400">
                Explore{" "}
                {missingExploration.zoneName ?? playerInfo?.zoneName ?? ""}
              </span>
              <span className="shrink-0 text-sm leading-none text-neutral-400">
                {zoneExploreProgress.percent} ({zoneExploreProgress.current}/
                {zoneExploreProgress.max})
              </span>
            </div>
          </div>
          <div className="custom-scrollbar flex-1 overflow-y-auto bg-neutral-950/90">
            <div className="space-y-2 p-3 text-sm text-neutral-300">
              {atlas.loaded ? (
                <>
                  <div className="flex justify-between border-b border-neutral-800 pb-2">
                    <span>Undiscovered quests</span>
                    <strong className="text-btgold">{atlas.questCount}</strong>
                  </div>
                  <div className="flex justify-between">
                    <span>Undiscovered nameds</span>
                    <strong className="text-btgold">{atlas.namedCount}</strong>
                  </div>
                </>
              ) : (
                "Loading exploration…"
              )}
            </div>
            {missingExploration.items
              .filter((item) => item.type !== "Named")
              .map((item) => (
                <div
                  key={item.type + item.name + item.area}
                  className="border-t border-neutral-800 px-3 py-2 text-sm text-neutral-400"
                >
                  {item.name}
                </div>
              ))}
          </div>
        </div>
      )}

      {activeTab === "bestiary" && (
        <div className="custom-scrollbar h-[578px] overflow-y-auto bg-neutral-950 p-3 text-sm text-neutral-300">
          {!atlas.loaded ? (
            "Loading bestiary…"
          ) : !atlas.unlocked && !atlas.entries.length ? (
            "Dig up a monster's remains to add it to the bestiary, or unlock this zone's Tome to see every creature."
          ) : (
            <>
              {!atlas.unlocked && (
                <p className="mb-2 text-xs text-neutral-500">
                  Showing creatures you dug up. Unlock this zone's Tome to see
                  every creature.
                </p>
              )}
              <div>
                Creature
                <BTSelect
                  ariaLabel="Creature"
                  className="mt-1 w-full rounded border border-neutral-700 bg-black p-2"
                  value={atlas.mob?.name ?? ""}
                  placeholder="Select a creature"
                  options={atlas.entries.map((m) => ({
                    value: m.name,
                    label: m.name,
                  }))}
                  onChange={(name) => {
                    setDrop("");
                    atlas.select(name);
                  }}
                />
              </div>
              {atlas.mob && (
                <>
                  <p className="mt-2 text-xs text-neutral-500">
                    The glow on the map shows where {atlas.mob.name} lives;
                    brighter means more of them.{" "}
                    <button
                      className="text-neutral-400 underline hover:text-btgold"
                      onClick={() => {
                        setDrop("");
                        atlas.select("");
                      }}
                    >
                      Clear
                    </button>
                  </p>
                  <h3 className="mt-4 border-b border-neutral-800 pb-1 text-btgold">
                    Known drops
                  </h3>
                  {atlas.mob.drops.length ? (
                    atlas.mob.drops.map((d) => (
                      <button
                        key={d}
                        className="block py-1 text-left hover:text-btgold"
                        onClick={() => setDrop(d)}
                      >
                        {d}
                      </button>
                    ))
                  ) : (
                    <p>No recorded drops.</p>
                  )}
                </>
              )}
              {drop && atlas.mob?.drops.includes(drop) && (
                <div className="mt-3 border-t border-neutral-700 pt-2">
                  <h3 className="text-btgold">{drop} · Dropped by</h3>
                  {atlas.entries
                    .filter((m) => m.drops.includes(drop))
                    .map((m) => (
                      <button
                        key={m.name}
                        className="block py-1 hover:text-white"
                        onClick={() => {
                          atlas.select(m.name);
                          setDrop("");
                        }}
                      >
                        {m.name}
                      </button>
                    ))}
                </div>
              )}
            </>
          )}
        </div>
      )}
      {/* Quests tab */}
      {isQuestsTab && (
        <div className="custom-scrollbar h-[578px] overflow-y-auto bg-neutral-950/90">
          <ParticipationPanel playerInfo={playerInfo} />

          {/* Empty state */}
          {questCategories.length === 0 && !isFetching && isFetched && (
            <div className="flex h-[140px] items-center justify-center px-4 text-center text-sm text-neutral-400">
              {
                "There are no current quests or unlocked-area quests to show right now."
              }
            </div>
          )}

          {/* Quest categories */}
          {questCategories.map((category) => {
            const greyActiveQuests = category.quests.filter(
              (quest) => isActiveQuest(quest) && awardsNoExperience(quest),
            );
            const isCurrentQuests = category.name === CURRENT_QUESTS_CATEGORY;
            const isEpicQuests = category.name === "Epic";
            const allowHeatmaps = isCurrentQuests;
            const showZoneGroups = isCurrentQuests;

            return (
              <div
                key={category.name}
                className="border-b border-neutral-800 last:border-b-0"
              >
                <div
                  className={`relative flex w-full items-center overflow-hidden transition-colors ${
                    isEpicQuests
                      ? "h-[31px] border-y border-[#5a4665] bg-[linear-gradient(180deg,#35263e_0%,#241a2d_45%,#17121c_100%)] shadow-[inset_0_1px_0_rgba(213,190,225,0.12),inset_0_-1px_0_rgba(0,0,0,0.85)] hover:bg-[linear-gradient(180deg,#403049_0%,#2c2035_45%,#1b1520_100%)]"
                      : "h-[27px] bg-neutral-900/80 hover:bg-neutral-800/80"
                  }`}
                >
                  <button
                    onClick={() => toggleCategory(category.name)}
                    className="relative z-[1] flex h-full min-w-0 flex-1 items-center justify-between px-2"
                  >
                    <div className="flex items-center gap-2">
                      <span
                        className={`flex w-2 translate-y-[-2px] items-center justify-center text-xs ${
                          isEpicQuests ? "text-[#9e8ba8]" : "text-neutral-500"
                        }`}
                      >
                        {isCategoryExpanded(category.name) ? "-" : "+"}
                      </span>
                      {isCurrentQuests && onlyShowMyQuests ? (
                        <Tooltip
                          overlayClassName="pop-in pointer-events-none"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={["hover"]}
                          getTooltipContainer={() => document.body}
                          overlay={
                            <div className="px-2 py-1 bg-black text-white">
                              "Only Show My Quests" is on in the map settings,
                              so only quests you have already accepted are
                              listed. Turn it off to see every available quest.
                            </div>
                          }
                        >
                          <span className="ysabeauBold text-[13px] leading-none text-orange-400">
                            Only Showing Current Quests
                          </span>
                        </Tooltip>
                      ) : (
                        <span
                          className={`ysabeauBold text-[13px] leading-none ${
                            isEpicQuests
                              ? "oldStyle3 text-[15px] tracking-[0.035em] text-[#ddd0e4] [text-shadow:1px_1px_0_#000]"
                              : "text-btgold"
                          }`}
                        >
                          {category.name}
                        </span>
                      )}
                    </div>
                    <div className="flex items-center gap-2">
                      {isEpicQuests && (
                        <span className="oldStyle3 mr-1 border-l border-[#695672] pl-2 text-[12px] tracking-[0.03em] text-[#b8a7c0] [text-shadow:1px_1px_0_#000]">
                          {playerInfo?.className || "Epic"}
                        </span>
                      )}
                      {category.icon && (
                        <span className="text-sm leading-none">
                          {category.icon}
                        </span>
                      )}
                    </div>
                  </button>
                  {heatmapQuestIds.length > 0 &&
                    category.name === heatmapClearCategory && (
                      <button
                        type="button"
                        onClick={onClearQuestHeatmaps}
                        className="mr-2 shrink-0 border border-red-500/50 px-1.5 py-0.5 text-[12px] leading-none text-red-300 transition-colors hover:border-red-400 hover:text-red-200"
                      >
                        Clear {heatmapQuestIds.length} Heatmap
                        {heatmapQuestIds.length > 1 ? "s" : ""}
                      </button>
                    )}
                  {greyActiveQuests.length > 0 && (
                    <Tooltip
                      overlayClassName="pop-in pointer-events-none"
                      destroyTooltipOnHide={true}
                      placement="top"
                      trigger={["hover"]}
                      getTooltipContainer={() => document.body}
                      overlay={
                        <div className="px-2 py-1 bg-black text-white">
                          Abandon all quests that award no experience.
                        </div>
                      }
                    >
                      <button
                        type="button"
                        disabled={isAbandoning}
                        onClick={() => void abandonQuests(greyActiveQuests)}
                        className="mr-2 shrink-0 border border-neutral-700 px-1.5 py-0.5 text-[11px] leading-none text-red-400 transition-colors hover:border-red-500/60 hover:text-red-300 disabled:cursor-not-allowed disabled:opacity-40"
                      >
                        Abandon Grey Quests
                      </button>
                    </Tooltip>
                  )}
                </div>
                {isCategoryExpanded(category.name) && (
                  <div className="flex flex-col">
                    {category.quests.map((quest, index) => {
                      const zoneLabel = questZoneLabel(quest);
                      const startsZoneGroup =
                        showZoneGroups &&
                        (index === 0 ||
                          questZoneLabel(category.quests[index - 1]) !==
                            zoneLabel);

                      return (
                        <Fragment key={quest.id}>
                          {startsZoneGroup && (
                            <div className="flex h-[16px] items-center gap-2 bg-black/70 px-3">
                              <span className="shrink-0 text-[10px] uppercase leading-none tracking-[0.14em] text-neutral-400">
                                {zoneLabel}
                              </span>
                              <span className="h-px flex-1 bg-neutral-800" />
                            </div>
                          )}
                          <div
                            className={`flex w-full items-center gap-1.5 border-b border-neutral-900 bg-black/55 pr-2 transition-colors last:border-b-0 hover:bg-neutral-900 ${
                              isLoreQuest(quest) || quest.storyline
                                ? LORE_ROW_ACCENT
                                : ""
                            }`}
                            onContextMenu={(event) =>
                              openQuestContextMenu(quest, event)
                            }
                            onMouseEnter={() => onPreviewQuestHeatmap(quest)}
                            onMouseLeave={() =>
                              onPreviewQuestHeatmap(undefined)
                            }
                          >
                            <div
                              className={`flex min-h-[34px] min-w-0 flex-1 items-center gap-2 py-1 pl-3 pr-1 text-left text-sm ${
                                selectedQuestId === quest.id
                                  ? "text-yellow-300"
                                  : isLoreQuest(quest)
                                    ? LORE_NAME_COLOR
                                    : "text-neutral-300"
                              } ${
                                quest.isLocked || !quest.playerHas
                                  ? "opacity-60"
                                  : ""
                              }`}
                              title={quest.storyline}
                            >
                              <span className="relative flex h-5 w-5 shrink-0 items-center justify-center">
                                {isQuestReadyToFinish(quest) ? (
                                  <span className="handInAnim text-base leading-none text-yellow-200">
                                    !
                                  </span>
                                ) : (!quest.isLocked &&
                                    !isQuestReadyToFinish(quest)) ||
                                  quest.isFinished ? (
                                  <BoringCheckbox
                                    defaultValue={quest.isFinished}
                                    showHalfValue={quest.steps.some(
                                      (a: QuestStep) => a.current > 0,
                                    )}
                                    onToggled={() => {}}
                                  />
                                ) : quest.isLocked && !quest.isComplete ? (
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={1.5}
                                    stroke="rgb(85,85,85)"
                                    className="size-4"
                                  >
                                    <path
                                      strokeLinecap="round"
                                      strokeLinejoin="round"
                                      d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z"
                                    />
                                  </svg>
                                ) : null}
                              </span>
                              <span className="min-w-0 flex-1 truncate">
                                {quest.name}{" "}
                                {category.name !== "Introduction" &&
                                  !quest.storyline && (
                                    <span className={quest.nameColor}>
                                      (Lvl. {quest.recommendedLevel})
                                    </span>
                                  )}
                                <QuestStepCount quest={quest} />
                                {quest.storyline && (
                                  <span className="block truncate text-[11px] leading-tight text-[#c9a65a]/80">
                                    {quest.storyline}
                                    {category.name !== "Introduction" && (
                                      <span
                                        className={`ml-1.5 ${quest.nameColor ?? ""}`}
                                      >
                                        Lvl. {quest.recommendedLevel}
                                      </span>
                                    )}
                                  </span>
                                )}
                              </span>
                            </div>
                            {!allowHeatmaps && (
                              <span className="h-[22px] w-[22px] shrink-0" />
                            )}
                            {allowHeatmaps && (
                              <Tooltip
                                overlayClassName="pop-in pointer-events-none"
                                destroyTooltipOnHide={true}
                                placement="top"
                                trigger={["hover"]}
                                getTooltipContainer={() => document.body}
                                overlay={
                                  <div className="px-2 py-1 bg-black text-white">
                                    {isHeatmapEnabled(quest)
                                      ? "Hide this quest's heatmap."
                                      : "Show this quest's heatmap on the map. Several quests can be shown at once."}
                                  </div>
                                }
                              >
                                <button
                                  type="button"
                                  onClick={() => onToggleQuestHeatmap(quest)}
                                  className="flex h-[22px] w-[22px] shrink-0 items-center justify-center"
                                >
                                  <img
                                    src="/client/ui/eye.webp"
                                    alt="Toggle quest heatmap"
                                    draggable={false}
                                    className={`h-[22px] w-[22px] object-contain ${
                                      isHeatmapEnabled(quest)
                                        ? HEATMAP_ACTIVE_ICON_FILTER
                                        : "opacity-60 hover:opacity-100"
                                    }`}
                                  />
                                </button>
                              </Tooltip>
                            )}
                            <button
                              type="button"
                              onClick={() => onSelectQuest(quest)}
                              className={`shrink-0 border px-1.5 py-0.5 text-[12px] leading-none transition-colors ${
                                isPendingRewardClaim(quest)
                                  ? "border-yellow-400/80 bg-yellow-500/10 text-yellow-200 hover:border-yellow-300 hover:text-yellow-100"
                                  : selectedQuestId === quest.id
                                    ? "border-yellow-500/70 text-yellow-200 hover:border-yellow-400"
                                    : "border-neutral-700 text-neutral-400 hover:border-neutral-500 hover:text-white"
                              }`}
                            >
                              {isPendingRewardClaim(quest) ? "Claim" : "Info"}
                            </button>
                            {!isActiveQuest(quest) && (
                              <span className="h-[22px] w-[22px] shrink-0" />
                            )}
                            {isActiveQuest(quest) && (
                              <Tooltip
                                overlayClassName="pop-in pointer-events-none"
                                destroyTooltipOnHide={true}
                                placement="top"
                                trigger={["hover"]}
                                getTooltipContainer={() => document.body}
                                overlay={
                                  <div className="px-2 py-1 bg-black text-white">
                                    Abandon this quest.
                                  </div>
                                }
                              >
                                <button
                                  type="button"
                                  disabled={isAbandoning}
                                  onClick={() => onAbandonQuestClick(quest)}
                                  className="flex h-[22px] w-[22px] shrink-0 items-center justify-center opacity-70 transition-opacity hover:opacity-100 disabled:cursor-not-allowed disabled:opacity-30"
                                >
                                  <img
                                    src="/client/ui/destroy.webp"
                                    alt="Abandon quest"
                                    draggable={false}
                                    className="h-[18px] w-[18px] shrink-0 object-contain"
                                  />
                                </button>
                              </Tooltip>
                            )}
                          </div>
                        </Fragment>
                      );
                    })}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};

export default QuestPanel;
