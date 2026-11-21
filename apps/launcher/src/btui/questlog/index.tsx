import { setQuestTrackerOpen } from "../api/questTracker";
import "./../shared.css";
import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { Quest, QuestStep } from "../../models/Quest";
import type { QuestLogWindowSettings } from "../../models/config";
import { WindowType } from "../../util";
import { isCefInGame, isTauri } from "../../http/http";
import { useGetQuests } from "../../hooks/useGetQuests";
import { useListen } from "../../hooks/useListen";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { groupQuestSteps, QuestStepGroup } from "../questState";
import {
  HIT_AREA_ATTRIBUTE,
  useClickThroughHitAreas,
} from "../hooks/useClickThroughHitAreas";
import { useEdgeHitMask } from "../hooks/useEdgeHitMask";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import { HIT_CLIP_ATTRIBUTE } from "../hooks/useClickThroughHitAreas";

/**
 * The /questsview objective tracker: a WoW-style list of tracked quests drawn
 * straight over the game.
 *
 * Only the header, the quest names and the settings panel take the mouse.
 * Everything else - objective text, progress bars, the empty space below - is
 * click-through, so the tracker can sit over the play area without eating
 * clicks meant for the world. A quest name opens that quest in BTMap.
 */

const SIZE = {
  Width: 300,
  Height: 520,
};
/** The window follows its content's height, within these bounds. */
const MIN_HEIGHT = 60;
/** The "Max height" slider's range; the list scrolls past the height set. */
const MAX_HEIGHT_MIN = 200;
const MAX_HEIGHT_MAX = 780;
/**
 * The tallest frame the in-game surface can hold, in device pixels. The CEF
 * host allocates it once, at the manifest height (520) times the largest
 * corner-drag scale (1.5), and it cannot grow. A taller layout is refused and
 * the page is left laid out for a size the surface never reaches, which cut
 * the bottom off a long list. So the window stays within it at the current
 * zoom, whatever the player set.
 */
const SURFACE_MAX_DEVICE_HEIGHT = 780;

const HEADER_HEIGHT = 24;

/** A quest belongs to a zone by its own zone or any of its map markers. */
function isQuestInZone(quest: Quest, zoneId: number) {
  return (
    quest.zoneId === zoneId ||
    (quest.markers ?? []).some((marker) => marker.zoneId === zoneId)
  );
}

type QuestLogColorKey = "questColor" | "objectiveColor" | "zoneColor";

const TEXT_COLORS = [
  "#ffffff",
  "#e5e5e5",
  "#a3a3a3",
  "#dad4cc",
  "#ffd200",
  "#fef08a",
  "#86efac",
  "#7dd3fc",
  "#c4b5fd",
  "#fca5a5",
  "#525252",
  "#262626",
  "#000000",
  "#78716c",
  "#b45309",
  "#a16207",
  "#15803d",
  "#1d4ed8",
  "#6d28d9",
  "#b91c1c",
];

const DEFAULT_SETTINGS: Required<QuestLogWindowSettings> = {
  maxQuests: 5,
  maxHeight: 500,
  showAllObjectives: true,
  showProgressBars: true,
  showCompleted: true,
  currentZoneOnly: false,
  questColor: "#e5e5e5",
  objectiveColor: "#a3a3a3",
  zoneColor: "#a3a3a3",
  backgroundOpacity: 35,
  fontSize: "normal",
  titleSize: "normal",
  boldTitles: false,
  locked: false,
};

const FONT_SCALE: Record<
  NonNullable<QuestLogWindowSettings["fontSize"]>,
  number
> = { small: 0.9, normal: 1, large: 1.18 };

const hitArea = { [HIT_AREA_ATTRIBUTE]: "" };

const cleanQuestText = (text: string) =>
  text.replace("Introduction to ", "").replace("Quest Goal: ", "").trim();

const getStepProgress = (step: QuestStep) => {
  if (!step.max || step.max <= 1) return null;
  const current = Math.min(Math.max(0, step.current ?? 0), step.max);
  return { current, max: step.max };
};

// An OR group is one objective, so it contributes its best alternative rather
// than every alternative - counting both would make the quest look twice as
// long as it is.
const getGroupProgressStep = (group: QuestStepGroup) =>
  group.steps.reduce((best, step) =>
    step.current / step.max > best.current / best.max ? step : best,
  );

const getQuestProgress = (quest: Quest) => {
  const measurableGroups = groupQuestSteps(quest.steps)
    .map((group) => ({ group, step: getGroupProgressStep(group) }))
    .filter(({ step }) => step.max > 0);
  if (measurableGroups.length === 0) return null;

  const current = measurableGroups.reduce(
    (total, { group, step }) =>
      total +
      (group.isComplete ? step.max : Math.min(step.current ?? 0, step.max)),
    0,
  );
  const max = measurableGroups.reduce((total, { step }) => total + step.max, 0);
  return max > 0 ? Math.min(100, Math.round((current / max) * 100)) : null;
};

/** In game this is the zoom the player set by dragging the corner. */
function useDevicePixelRatio() {
  const [ratio, setRatio] = useState(() => window.devicePixelRatio || 1);
  useEffect(() => {
    // A zoom change without a viewport change fires no resize, so watch for
    // the current ratio to stop matching instead.
    const query = window.matchMedia(`(resolution: ${ratio}dppx)`);
    const update = () => setRatio(window.devicePixelRatio || 1);
    query.addEventListener("change", update);
    window.addEventListener("resize", update);
    return () => {
      query.removeEventListener("change", update);
      window.removeEventListener("resize", update);
    };
  }, [ratio]);
  return ratio;
}

const openQuestInMap = async (questId?: number) => {
  const extraData = questId ? { sharedQuestId: questId } : undefined;
  // In-game CEF has no popups: window.open would navigate this very surface to
  // the map. Every hosted BTUI goes through the window manager instead.
  if (isTauri || isCefInGame) {
    await openWindow({ WindowName: "Map" }, extraData, { forceShow: true });
    return;
  }
  window.open(
    questId ? `/btui/map?sharedQuestId=${questId}` : "/btui/map",
    "btui-map",
  );
};

function QuestLog() {
  const { quests, refetchQuests, updateQuestProgress, isFetching, isFetched } =
    useGetQuests();
  const [settings, updateSettings] = useWindowSettings(
    "questLogSettings",
    DEFAULT_SETTINGS,
  );
  const [showSettings, setShowSettings] = useState(false);
  const [collapsed, setCollapsed] = useState(false);
  const [collapsedQuestIds, setCollapsedQuestIds] = useState<Set<number>>(
    () => new Set(),
  );
  const rootRef = useRef<HTMLElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  // Companion/Electron windows toggle click-through from hit rects; in game
  // the bridge reads the same hit areas as an edge mask painted into the frame.
  useClickThroughHitAreas(rootRef);
  useEdgeHitMask(rootRef);

  const activeQuests = useMemo(
    () =>
      (quests ?? []).filter(
        (quest) => quest.playerHas && !quest.isFinished && !quest.isLocked,
      ),
    [quests],
  );

  const { playerInfo } = usePlayerInfo();
  const currentZoneId = playerInfo?.zoneId;

  const trackedQuests = useMemo(() => {
    return activeQuests
      .filter((quest) => settings.showCompleted || !quest.isComplete)
      .filter(
        (quest) =>
          !settings.currentZoneOnly ||
          currentZoneId == null ||
          isQuestInZone(quest, currentZoneId),
      )
      .map((quest) => ({
        ...quest,
        name: cleanQuestText(quest.name),
        steps: quest.steps.map((step) => ({
          ...step,
          description: cleanQuestText(step.description),
        })),
      }))
      .sort((a, b) => {
        if (!!a.isTimeTrial !== !!b.isTimeTrial) return a.isTimeTrial ? -1 : 1;
        if (a.isComplete !== b.isComplete) return a.isComplete ? -1 : 1;
        return (a.position ?? 0) - (b.position ?? 0);
      })
      .slice(0, Math.max(1, settings.maxQuests));
  }, [
    activeQuests,
    settings.showCompleted,
    settings.currentZoneOnly,
    settings.maxQuests,
    currentZoneId,
  ]);

  // Nothing listed can also mean a fetch lost a race at login; this window has
  // no refresh button, so keep asking quietly until quests show up.
  const isEmpty = isFetched && activeQuests.length === 0;
  useEffect(() => {
    if (!isEmpty) return;
    const timer = window.setInterval(() => void refetchQuests(), 15000);
    return () => window.clearInterval(timer);
  }, [isEmpty, refetchQuests]);

  const onWebsocketMessage = (message: any) => {
    const payload = message?.payload ?? message;
    const type = payload?.Type;
    if (type === MessageType.RefetchQuests) {
      refetchQuests();
    } else if (type === MessageType.UpdateQuestProgress) {
      updateQuestProgress(payload.Data);
    }
  };

  useListen("btwebsocketmessage", onWebsocketMessage);

  const toggleQuestCollapsed = (questId: number) =>
    setCollapsedQuestIds((current) => {
      const next = new Set(current);
      if (next.has(questId)) next.delete(questId);
      else next.add(questId);
      return next;
    });

  // Grow and shrink the window with what it shows (quest count, objectives,
  // text size, the settings panel) instead of cutting the list off at a
  // fixed height: the rest of the frame is click-through anyway, and the
  // resize corner then stays at the panel's own bottom-right.
  // Past the height the player allows (and the surface can hold), the list
  // scrolls instead of growing.
  const devicePixelRatio = useDevicePixelRatio();
  const heightLimit = Math.max(
    MIN_HEIGHT,
    Math.min(
      settings.maxHeight,
      Math.floor(SURFACE_MAX_DEVICE_HEIGHT / devicePixelRatio),
    ),
  );
  const heightLimitRef = useRef(heightLimit);
  heightLimitRef.current = heightLimit;
  const measureRef = useRef<() => void>(() => {});
  const [height, setHeight] = useState(() =>
    Math.min(SIZE.Height, heightLimit),
  );
  useEffect(() => {
    const root = rootRef.current;
    if (!root) return;
    const measure = () => {
      const header = root.querySelector<HTMLElement>(".quest-log-header");
      const body = root.querySelector<HTMLElement>(
        "[data-ql-body], .quest-log-settings",
      );
      // The content's own height, not the box it is squeezed into: the
      // settings panel scrolls too, and its squeezed height would hold the
      // window at the old limit after the limit is raised.
      const next = Math.ceil(
        (header?.offsetHeight ?? 0) + (body ? body.scrollHeight + 6 : 0),
      );
      const clamped = Math.min(
        heightLimitRef.current,
        Math.max(MIN_HEIGHT, next),
      );
      setHeight((current) =>
        Math.abs(current - clamped) > 1 ? clamped : current,
      );
    };
    measureRef.current = measure;
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(root);
    const mutations = new MutationObserver(() => {
      root
        .querySelectorAll<HTMLElement>("[data-ql-body], .quest-log-settings")
        .forEach((element) => observer.observe(element));
      measure();
    });
    mutations.observe(root, { childList: true, subtree: true });
    root
      .querySelectorAll<HTMLElement>("[data-ql-body], .quest-log-settings")
      .forEach((element) => observer.observe(element));
    return () => {
      observer.disconnect();
      mutations.disconnect();
    };
  }, []);
  useEffect(() => measureRef.current(), [heightLimit]);

  // The list's only scrollbar is the mouse wheel: in game the tracker takes
  // the mouse just on its header and quest names (a grabbable scrollbar would
  // make every row of the list take clicks), so a wheel turned over either
  // scrolls the list. Handled here rather than left to the browser so a wheel
  // over the header scrolls too, and a quest name doesn't scroll twice.
  useEffect(() => {
    const root = rootRef.current;
    if (!root) return;
    const onWheel = (event: WheelEvent) => {
      const list = listRef.current;
      if (!list || list.scrollHeight <= list.clientHeight) return;
      if ((event.target as Element | null)?.closest(".quest-log-settings"))
        return;
      event.preventDefault();
      const lines = event.deltaMode === 1 ? 16 : 1;
      list.scrollTop += event.deltaY * lines;
    };
    root.addEventListener("wheel", onWheel, { passive: false });
    return () => root.removeEventListener("wheel", onWheel);
  }, []);

  const fontScale = FONT_SCALE[settings.fontSize] ?? 1;
  const titleScale = FONT_SCALE[settings.titleSize] ?? 1;
  const backing = Math.min(100, Math.max(0, settings.backgroundOpacity)) / 100;

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={height}
      // The height follows the quest list, so in game the page would measure
      // a taller list against the shorter surface it is growing out of (or a
      // surface the screen cuts short) and "fit" it down to half size: ten
      // quests made the text unreadable at any text size.
      sizedByLayout
      type={WindowType.QuestLog}
      showDragHandle={false}
      showDefaultCloseButton={false}
      showResizeHandle={true}
      containerClassName="bg-transparent"
      onWebsocketMessage={onWebsocketMessage}
    >
      <section
        ref={rootRef}
        className="quest-log-overlay relative select-none overflow-hidden text-left ysabeau"
        style={
          {
            width: SIZE.Width,
            height,
            "--ql-font": fontScale,
            "--ql-title-font": titleScale,
            "--ql-title-weight": settings.boldTitles ? 700 : 400,
            "--ql-backing": backing,
            "--ql-quest": settings.questColor,
            "--ql-objective": settings.objectiveColor,
            "--ql-zone": settings.zoneColor,
          } as CSSProperties
        }
      >
        <header
          className={`quest-log-header ${settings.locked ? "is-locked" : ""}`}
          style={{ height: HEADER_HEIGHT }}
          {...hitArea}
          {...(settings.locked ? {} : { "data-tauri-drag-region": true })}
        >
          <button
            className="quest-log-icon-button"
            type="button"
            title={collapsed ? "Expand" : "Collapse"}
            onMouseDown={(event) => event.stopPropagation()}
            onClick={() => setCollapsed((value) => !value)}
          >
            {collapsed ? "+" : "−"}
          </button>
          <button
            className="quest-log-title ysabeauBold text-btgold"
            type="button"
            title="Open the quest journal"
            onMouseDown={(event) => event.stopPropagation()}
            onClick={() => void openQuestInMap()}
          >
            Quests
          </button>
          <span className="quest-log-count">
            {isFetching && !isFetched
              ? "..."
              : `${trackedQuests.length}/${activeQuests.length}`}
          </span>
          <button
            className={`quest-log-icon-button ${showSettings ? "is-active" : ""}`}
            type="button"
            title="Settings"
            aria-label="Quest tracker settings"
            onMouseDown={(event) => event.stopPropagation()}
            onClick={() => setShowSettings((value) => !value)}
          >
            {"⚙"}
          </button>
          <button
            className="quest-log-icon-button"
            type="button"
            title="Close"
            aria-label="Close quest tracker"
            onMouseDown={(event) => event.stopPropagation()}
            onClick={() => {
              void hideCurrentBTUIWindow();
              void setQuestTrackerOpen(false);
            }}
          >
            {"×"}
          </button>
        </header>

        {showSettings && (
          <QuestLogSettingsPanel
            settings={settings}
            onChange={updateSettings}
            onClose={() => setShowSettings(false)}
          />
        )}

        {!collapsed && !showSettings && (
          <div
            ref={listRef}
            className="quest-log-list"
            {...{ [HIT_CLIP_ATTRIBUTE]: "" }}
          >
            <div data-ql-body="">
              {trackedQuests.length === 0 && isFetched && (
                <div className="quest-log-empty">No tracked quests</div>
              )}

              {trackedQuests.map((quest) => {
                const stepGroups = groupQuestSteps(quest.steps);
                const openGroups = stepGroups.filter(
                  (group) => !group.isComplete,
                );
                const groupsToRender = settings.showAllObjectives
                  ? openGroups
                  : openGroups.slice(0, 1);
                const questProgress = getQuestProgress(quest);
                const isQuestCollapsed = collapsedQuestIds.has(quest.id);

                return (
                  <div
                    key={quest.id}
                    className={`quest-log-entry ${quest.isComplete ? "is-complete" : ""}`}
                  >
                    {quest.zone && (
                      <div className="quest-log-zone">
                        <span>{quest.zone}</span>
                        <span className="quest-log-zone-rule" />
                      </div>
                    )}
                    <div className="quest-log-entry-title-row">
                      <button
                        type="button"
                        className="quest-log-entry-title"
                        title={`${quest.name} - open in BTMap (right-click to fold)`}
                        onClick={() => void openQuestInMap(quest.id)}
                        onContextMenu={(event) => {
                          event.preventDefault();
                          toggleQuestCollapsed(quest.id);
                        }}
                        {...hitArea}
                      >
                        {quest.name}
                        {quest.recommendedLevel ? (
                          <span
                            className={`quest-log-level ${quest.nameColor ?? ""}`}
                          >
                            {" "}
                            (Lvl. {quest.recommendedLevel})
                          </span>
                        ) : null}
                      </button>
                    </div>

                    {!isQuestCollapsed && (
                      <>
                        {quest.isComplete ? (
                          <div className="quest-log-step is-ready">
                            <span className="quest-log-bullet" />
                            <span className="quest-log-step-text">
                              Ready to turn in
                            </span>
                          </div>
                        ) : (
                          groupsToRender.map((group) =>
                            group.steps.map((step, index) => {
                              const stepProgress = getStepProgress(step);
                              return (
                                <div key={step.id}>
                                  {index > 0 && (
                                    <div className="quest-log-step-or">or</div>
                                  )}
                                  <div className="quest-log-step">
                                    <span className="quest-log-bullet" />
                                    <span className="quest-log-step-text">
                                      {stepProgress && (
                                        <span className="quest-log-step-count">
                                          {stepProgress.current}/
                                          {stepProgress.max}{" "}
                                        </span>
                                      )}
                                      {step.description}
                                    </span>
                                  </div>
                                </div>
                              );
                            }),
                          )
                        )}

                        {settings.showProgressBars &&
                          !quest.isComplete &&
                          questProgress !== null && (
                            <div className="quest-log-progress">
                              <div style={{ width: `${questProgress}%` }} />
                            </div>
                          )}
                      </>
                    )}
                  </div>
                );
              })}

              {activeQuests.length > trackedQuests.length && (
                <div className="quest-log-more">
                  +{activeQuests.length - trackedQuests.length} more in the
                  journal
                </div>
              )}
            </div>
          </div>
        )}
        {/* Marks BTUIWindow's bottom-right resize handle (which sits above
            this) as a hit area, and shows the usual corner icon. */}
        <img
          src="/client/ui/ScaleCorner50.webp"
          alt=""
          draggable={false}
          className="quest-log-resize-grip"
          {...hitArea}
        />
      </section>
    </BTUIWindow>
  );
}

function QuestLogSettingsPanel({
  settings,
  onChange,
  onClose,
}: {
  settings: Required<QuestLogWindowSettings>;
  onChange: (patch: Partial<QuestLogWindowSettings>) => void;
  onClose: () => void;
}) {
  // Swatches, not <input type="color">: the in-game CEF surface has no popup
  // widgets, so the native picker would never open.
  const colorRow = (key: QuestLogColorKey, label: string) => (
    <div className="quest-log-setting is-range">
      <span>{label}</span>
      <div className="quest-log-swatches">
        {TEXT_COLORS.map((color) => (
          <button
            key={color}
            type="button"
            title={color}
            aria-label={`${label}: ${color}`}
            className={`quest-log-swatch ${
              settings[key].toLowerCase() === color ? "is-active" : ""
            }`}
            style={{ background: color }}
            onClick={() => onChange({ [key]: color })}
          />
        ))}
      </div>
    </div>
  );

  const sizeRow = (key: "fontSize" | "titleSize", label: string) => (
    <div className="quest-log-setting is-range">
      <span>{label}</span>
      <div className="quest-log-segmented">
        {(["small", "normal", "large"] as const).map((size) => (
          <button
            key={size}
            type="button"
            className={settings[key] === size ? "is-active" : ""}
            onClick={() => onChange({ [key]: size })}
          >
            {size === "small"
              ? "Small"
              : size === "normal"
                ? "Normal"
                : "Large"}
          </button>
        ))}
      </div>
    </div>
  );

  const toggle = (key: keyof QuestLogWindowSettings, label: string) => (
    <label className="quest-log-setting">
      <input
        type="checkbox"
        checked={!!settings[key]}
        onChange={(event) => onChange({ [key]: event.target.checked })}
      />
      <span>{label}</span>
    </label>
  );

  return (
    <div className="quest-log-settings" {...hitArea}>
      <label className="quest-log-setting is-range">
        <span>Quests shown</span>
        <input
          type="range"
          min={1}
          max={10}
          value={settings.maxQuests}
          onChange={(event) =>
            onChange({ maxQuests: Number(event.target.value) })
          }
        />
        <span className="quest-log-setting-value">{settings.maxQuests}</span>
      </label>
      <label className="quest-log-setting is-range">
        <span>Max height</span>
        <input
          type="range"
          min={MAX_HEIGHT_MIN}
          max={MAX_HEIGHT_MAX}
          step={20}
          value={settings.maxHeight}
          onChange={(event) =>
            onChange({ maxHeight: Number(event.target.value) })
          }
        />
        <span className="quest-log-setting-value">{settings.maxHeight}</span>
      </label>
      <label className="quest-log-setting is-range">
        <span>Background</span>
        <input
          type="range"
          min={0}
          max={100}
          step={5}
          value={settings.backgroundOpacity}
          onChange={(event) =>
            onChange({ backgroundOpacity: Number(event.target.value) })
          }
        />
        <span className="quest-log-setting-value">
          {settings.backgroundOpacity === 0
            ? "None"
            : `${settings.backgroundOpacity}%`}
        </span>
      </label>
      {colorRow("questColor", "Quest names")}
      {colorRow("objectiveColor", "Objectives")}
      {colorRow("zoneColor", "Zone headings")}
      {/* Buttons, not <select>: the in-game CEF surface has no popup widgets,
          so a native dropdown never opens. */}
      {sizeRow("fontSize", "Text size")}
      {sizeRow("titleSize", "Quest name size")}
      {toggle("boldTitles", "Bold quest names")}
      {toggle("showAllObjectives", "Show every objective")}
      {toggle("showProgressBars", "Show progress bars")}
      {toggle("showCompleted", "Show quests ready to turn in")}
      {toggle("currentZoneOnly", "Only quests in my current zone")}
      {toggle("locked", "Lock position")}
      <div className="quest-log-settings-footer">
        <button type="button" onClick={() => onChange(DEFAULT_SETTINGS)}>
          Reset
        </button>
        <button type="button" onClick={onClose}>
          Done
        </button>
      </div>
    </div>
  );
}

export default QuestLog;
