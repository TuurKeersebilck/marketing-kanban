/**
 * Due dates are calendar dates in the workspace timezone (business-rules#Tickets), so "today" is the
 * date there, not in the browser. Overdue: before today. Due soon: today or tomorrow (the reminder
 * rule's "1 day before"). Tickets in a Done column are never overdue or due soon.
 */
export type DueState = "overdue" | "soon" | null;

/** yyyy-MM-dd of `now` in `timeZone`; the browser's zone when that zone is unknown. */
export function todayIn(timeZone: string | undefined, now = new Date()): string {
  try {
    return new Intl.DateTimeFormat("en-CA", { timeZone, year: "numeric", month: "2-digit", day: "2-digit" }).format(now);
  } catch {
    return new Intl.DateTimeFormat("en-CA", { year: "numeric", month: "2-digit", day: "2-digit" }).format(now);
  }
}

/** yyyy-MM-dd plus whole days, by calendar (no timezone or daylight saving involved). */
export function addDays(date: string, days: number): string {
  const [y, m, d] = date.split("-").map(Number);
  return new Date(Date.UTC(y!, m! - 1, d! + days)).toISOString().slice(0, 10);
}

export function dueState(dueDate: string | null, done: boolean, timeZone: string | undefined, now = new Date()): DueState {
  if (!dueDate || done) return null;
  const today = todayIn(timeZone, now);
  // yyyy-MM-dd strings compare correctly as text.
  if (dueDate < today) return "overdue";
  if (dueDate <= addDays(today, 1)) return "soon";
  return null;
}

/** "15 Jan" for a yyyy-MM-dd calendar date, never shifted by the browser's timezone. */
export function formatDueDate(dueDate: string): string {
  const [y, m, d] = dueDate.split("-").map(Number);
  return new Date(Date.UTC(y!, m! - 1, d!)).toLocaleDateString(undefined, { day: "numeric", month: "short", timeZone: "UTC" });
}
