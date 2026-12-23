import { api } from "./api";

export type FeedbackType = "Problem" | "Change";
export type FeedbackQuestion = "Did" | "Expected" | "Happened" | "Frequency" | "Impact" | "Goal" | "CurrentWay" | "Idea" | "Importance";

/** A problem with the app or a wish for it, sent through someone's AI assistant (#198). All of it is their text: plain, never HTML. */
export interface FeedbackRow {
  id: string;
  type: FeedbackType;
  summary: string;
  reporter: string;
  createdAt: string;
  isDone: boolean;
}

export interface FeedbackReport extends FeedbackRow {
  appVersion: string;
  /** In the order they are asked. */
  answers: { question: FeedbackQuestion; text: string }[];
}

export interface FeedbackList {
  /** Every open one. */
  open: number;
  /** Every one in this list; `reports` holds the newest 200. */
  total: number;
  reports: FeedbackRow[];
}

export const feedbackService = {
  async list(done: boolean): Promise<FeedbackList> {
    return (await api.get<FeedbackList>("/feedback", { params: { done } })).data;
  },
  async openCount(): Promise<number> {
    return (await api.get<number>("/feedback/open-count")).data;
  },
  async get(id: string): Promise<FeedbackReport> {
    return (await api.get<FeedbackReport>(`/feedback/${id}`)).data;
  },
  async setDone(id: string, done: boolean): Promise<void> {
    await api.put(`/feedback/${id}/done`, { done });
  },
  async remove(id: string): Promise<void> {
    await api.delete(`/feedback/${id}`);
  },
};

/** Everything about feedback in TanStack Query: invalidating it refreshes the lists and the count in the menu. */
export const FEEDBACK_KEY = ["feedback"] as const;
export const feedbackListQuery = (done: boolean) => ({ queryKey: [...FEEDBACK_KEY, done ? "done" : "open"], queryFn: () => feedbackService.list(done) });
export const feedbackCountQuery = { queryKey: [...FEEDBACK_KEY, "count"], queryFn: () => feedbackService.openCount() };
