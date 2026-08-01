import { Quest } from "../../models/Quest";
import { getQuestStepProgress } from "../questState";

/** "(2/3)" for multi-step quests, nothing at all for single-step ones. */
const QuestStepCount = ({ quest }: { quest?: Quest }) => {
  const progress = getQuestStepProgress(quest);
  if (!progress) {
    return null;
  }

  return (
    <span className="text-neutral-400">
      {" "}
      ({progress.current}/{progress.total})
    </span>
  );
};

export default QuestStepCount;
