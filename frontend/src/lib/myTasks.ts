import type { Ticket } from "@/services/tickets";
import { endOfWeek } from "./filters";

export type TaskGroupId = "overdue" | "today" | "week" | "later" | "none";

export interface TaskGroup {
  id: TaskGroupId;
  title: string;
  tickets: Ticket[];
}

const TITLES: Record<TaskGroupId, string> = {
  overdue: "Overdue",
  today: "Today",
  week: "This week",
  later: "Later",
  none: "No due date",
};

/** Which group a due date falls in; `today` is yyyy-MM-dd in the workspace timezone, weeks end on Sunday. */
export function taskGroupOf(dueDate: string | null, today: string): TaskGroupId {
  if (!dueDate) return "none";
  if (dueDate < today) return "overdue";
  if (dueDate === today) return "today";
  if (dueDate <= endOfWeek(today)) return "week";
  return "later";
}

/**
 * My tasks (#34), grouped by due date: overdue, today, the rest of this week (tomorrow through Sunday),
 * later, no date. Empty groups are left out; within a group the server's order stays (soonest first).
 */
export function groupTasks(tickets: Ticket[], today: string): TaskGroup[] {
  const groups = new Map<TaskGroupId, Ticket[]>((Object.keys(TITLES) as TaskGroupId[]).map((id) => [id, []]));
  for (const t of tickets) groups.get(taskGroupOf(t.dueDate, today))!.push(t);
  return [...groups].filter(([, list]) => list.length).map(([id, list]) => ({ id, title: TITLES[id], tickets: list }));
}
