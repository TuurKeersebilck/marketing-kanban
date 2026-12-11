import { api } from "./api";
import type { TicketPriority, UserRef } from "./tickets";

export type Frequency = "Daily" | "Weekly" | "Monthly" | "Yearly";
export type Weekday = "Monday" | "Tuesday" | "Wednesday" | "Thursday" | "Friday" | "Saturday" | "Sunday";
export const WEEKDAYS: Weekday[] = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

/** The rhythm: every `interval` days, weeks (on `weekdays`), months (on `monthDay`) or years, from `startDate`. */
export interface RecurrenceRule {
  frequency: Frequency;
  interval: number;
  weekdays: Weekday[];
  monthDay: number | null;
  startDate: string;
  endDate: string | null;
}

export interface RecurringTask extends RecurrenceRule {
  id: string;
  title: string;
  description: string | null;
  columnId: string;
  priority: TicketPriority | null;
  assignees: UserRef[];
  labelIds: string[];
  /** Null once the rule has ended. */
  nextRunDate: string | null;
  isPaused: boolean;
}

export interface RecurringTaskInput extends RecurrenceRule {
  title: string;
  description: string | null;
  columnId: string;
  priority: TicketPriority | null;
  assigneeIds: string[];
  labelIds: string[];
}

export const recurringService = {
  async list(boardId: string): Promise<RecurringTask[]> {
    return (await api.get<RecurringTask[]>(`/boards/${boardId}/recurring`)).data;
  },
  async create(boardId: string, input: RecurringTaskInput): Promise<RecurringTask> {
    return (await api.post<RecurringTask>(`/boards/${boardId}/recurring`, input)).data;
  },
  async update(boardId: string, id: string, input: RecurringTaskInput): Promise<RecurringTask> {
    return (await api.put<RecurringTask>(`/boards/${boardId}/recurring/${id}`, input)).data;
  },
  async setPaused(boardId: string, id: string, paused: boolean): Promise<RecurringTask> {
    return (await api.post<RecurringTask>(`/boards/${boardId}/recurring/${id}/${paused ? "pause" : "resume"}`)).data;
  },
  async remove(boardId: string, id: string): Promise<void> {
    await api.delete(`/boards/${boardId}/recurring/${id}`);
  },
};
