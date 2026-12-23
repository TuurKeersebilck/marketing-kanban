import type { FeedbackQuestion, FeedbackReport, FeedbackType } from "@/services/feedback";

export const FEEDBACK_TYPES: Record<FeedbackType, string> = { Problem: "Problem", Change: "Change" };
export const FEEDBACK_QUESTIONS: Record<FeedbackQuestion, string> = {
  Did: "What they did",
  Expected: "What they expected",
  Happened: "What happened",
  Frequency: "How often",
  Impact: "How much it gets in the way",
  Goal: "What they want to achieve",
  CurrentWay: "How they do it now",
  Idea: "What would help",
  Importance: "How important it is",
};

/**
 * The report as plain text, for an issue or an AI assistant (#198). Without who sent it: an issue may be public. What
 * they wrote is theirs, so the page asks to read it through first.
 */
export function feedbackText(report: FeedbackReport): string {
  return [
    `${FEEDBACK_TYPES[report.type]}: ${report.summary}`,
    ...report.answers.map((a) => `${FEEDBACK_QUESTIONS[a.question]}:\n${a.text}`),
    `App version ${report.appVersion}, reported on ${new Date(report.createdAt).toLocaleDateString("sv-SE")}`, // yyyy-mm-dd: the day the page shows
  ].join("\n\n");
}
