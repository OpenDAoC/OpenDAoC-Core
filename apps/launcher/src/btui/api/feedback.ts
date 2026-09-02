import { httpPost } from "../../http/http";

export const FEEDBACK_CATEGORIES = [
  "Launcher",
  "Leveling",
  "Class Balance",
  "PvE",
  "RvR",
  "UI/UX",
  "Economy",
  "Other",
] as const;

export type FeedbackCategory = (typeof FEEDBACK_CATEGORIES)[number];

export interface NewFeedback {
  category: FeedbackCategory;
  message: string;
}

export const submitFeedback = async (
  feedback: NewFeedback,
): Promise<{ success: boolean; error?: string }> => {
  const data = await httpPost("feedback/report", feedback);
  return data;
};
