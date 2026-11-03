import "./../shared.css";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import { useEffect, useMemo } from "react";
import BTUIWindow from "../components/BTUIWindow";
import { MessageType } from "../../websockets/MessageType";
import { Quest, QuestStep } from "../../models/Quest";
import { WindowType } from "../../util";
import { isTauri } from "../../http/http";
import { useGetQuests } from "../../hooks/useGetQuests";
import { useListen } from "../../hooks/useListen";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { groupQuestSteps, QuestStepGroup } from "../questState";

const SIZE = {
  Width: 275,
  Height: 310,
};

const MAX_VISIBLE_QUESTS = 4;
const MAX_VISIBLE_GROUPS = 1;
const TITLE_HEIGHT = 27;

const cleanQuestText = (text: string) =>
  text.replace("Introduction to ", "").replace("Quest Goal: ", "").trim();

const getStepProgress = (step: QuestStep) => {
  if (!step.max || step.max <= 0) {
    return null;
  }

  const current = Math.max(0, step.current ?? 0);
  const max = Math.max(1, step.max);
  const percent = Math.min(100, Math.round((current / max) * 100));

  return { current, max, percent };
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
  if (measurableGroups.length === 0) {
    return null;
  }

  const current = measurableGroups.reduce(
    (total, { group, step }) =>
      total +
      (group.isComplete ? step.max : Math.min(step.current ?? 0, step.max)),
    0,
  );
  const max = measurableGroups.reduce((total, { step }) => total + step.max, 0);

  if (max <= 0) {
    return null;
  }

  return Math.min(100, Math.round((current / max) * 100));
};

function QuestLog() {
  const { quests, refetchQuests, updateQuestProgress, isFetching, isFetched } =
    useGetQuests();
  const isCompanionWindow =
    new URLSearchParams(window.location.search).get("btuiHost") === "companion";

  useEffect(() => {
    // Companion windows are ordinary desktop surfaces. The title-region
    // click-through poll is only needed for the in-game overlay and would
    // fight BTUIWindow's native mouse policy every 50 ms here.
    if (isCompanionWindow) return;

    const updateClickThrough = () => {
      invoke("set_current_window_clickthrough_title_region", {
        titleHeight: TITLE_HEIGHT,
      }).catch(() => {});
    };

    updateClickThrough();
    const interval = window.setInterval(updateClickThrough, 50);

    return () => {
      window.clearInterval(interval);
      getCurrentWebviewWindow()
        .setIgnoreCursorEvents(false)
        .catch(() => {});
    };
  }, [isCompanionWindow]);

  const trackedQuests = useMemo(() => {
    return (quests ?? [])
      .filter(
        (quest) => quest.playerHas && !quest.isFinished && !quest.isLocked,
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
        if (!!a.isTimeTrial !== !!b.isTimeTrial) {
          return a.isTimeTrial ? -1 : 1;
        }
        if (a.isComplete !== b.isComplete) {
          return a.isComplete ? -1 : 1;
        }
        return (a.position ?? 0) - (b.position ?? 0);
      })
      .slice(0, MAX_VISIBLE_QUESTS);
  }, [quests]);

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

  const openMap = async () => {
    if (isTauri) {
      await openWindow({ WindowName: "Map" });
      return;
    }

    window.open("/btui/map", "btui-map");
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.QuestLog}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px] bg-transparent`}
      onWebsocketMessage={onWebsocketMessage}
    >
      <section className="quest-log-overlay h-full w-full select-none overflow-hidden px-[10px] py-[8px] text-left ysabeau">
        <div
          className="quest-log-header"
          style={{ height: TITLE_HEIGHT }}
          data-tauri-drag-region
        >
          <button
            className="quest-log-title"
            type="button"
            onMouseDown={(event) => event.stopPropagation()}
            onClick={openMap}
          >
            Objectives
          </button>
          <div className="quest-log-count">
            {isFetching ? "..." : trackedQuests.length}
          </div>
        </div>

        <div className="quest-log-list mt-[5px] h-[270px] overflow-hidden">
          {trackedQuests.length === 0 && isFetched && (
            <div className="quest-log-empty">No tracked quests</div>
          )}

          {trackedQuests.map((quest) => {
            const stepGroups = groupQuestSteps(quest.steps);
            const visibleGroups = stepGroups
              .filter((group) => !group.isComplete)
              .slice(0, MAX_VISIBLE_GROUPS);
            const groupsToRender =
              visibleGroups.length > 0
                ? visibleGroups
                : stepGroups.slice(0, MAX_VISIBLE_GROUPS);
            const questProgress = getQuestProgress(quest);

            return (
              <div
                key={quest.id}
                className={`quest-log-entry ${
                  quest.isComplete ? "is-complete" : ""
                }`}
              >
                <div className="quest-log-entry-title-row">
                  <div
                    className={`quest-log-entry-title ${quest.nameColor ?? ""}`}
                  >
                    {quest.name}
                  </div>
                  {quest.isComplete && <div className="quest-log-ready">!</div>}
                </div>

                {questProgress !== null && (
                  <div className="quest-log-progress">
                    <div style={{ width: `${questProgress}%` }} />
                  </div>
                )}

                <div className="quest-log-steps">
                  {groupsToRender.map((group) =>
                    group.steps.map((step, index) => {
                      const stepProgress = getStepProgress(step);

                      return (
                        <div key={step.id}>
                          {index > 0 && (
                            <div className="quest-log-step-or">or</div>
                          )}
                          <div
                            className={`quest-log-step ${
                              group.isComplete ? "is-complete" : ""
                            }`}
                          >
                            <span className="quest-log-bullet" />
                            <span className="quest-log-step-text">
                              {step.description}
                            </span>
                            {stepProgress && (
                              <span className="quest-log-step-count">
                                {stepProgress.current}/{stepProgress.max}
                              </span>
                            )}
                          </div>
                        </div>
                      );
                    }),
                  )}
                </div>
              </div>
            );
          })}
        </div>
      </section>
    </BTUIWindow>
  );
}

export default QuestLog;
