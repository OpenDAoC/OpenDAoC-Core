import { httpPost } from "../../http/http";

/** The /questsview tracker's window name in the BTUI manifest. */
export const QUEST_TRACKER_WINDOW = "QuestLog";

/**
 * Tell the server the player opened or closed the quest tracker, so it is
 * reopened (or not) the next time this character logs in. Only for the
 * player's own open/close: the launcher hiding windows for character select or
 * a game exit must not reach here, or every logout would forget the tracker.
 */
export const setQuestTrackerOpen = async (open: boolean): Promise<void> => {
  try {
    await httpPost(`quest-tracker/open`, { open });
  } catch (error) {
    console.warn("[QuestTracker] failed to save open state", error);
  }
};
