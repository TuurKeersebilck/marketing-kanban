import type { LocationQuery, LocationQueryRaw } from "vue-router";
import { TICKET_PRIORITIES, type Ticket, type TicketPriority } from "@/services/tickets";
import { addDays, todayIn } from "./dueDates";

/**
 * Board filters (business-rules#Filters): within one filter the choices widen (Ann or Bob), across
 * filters they narrow (Ann's tickets that are High). They live in the address, so a filtered board can be
 * shared: `?assignee=me,none&label=<id>&priority=High,none&due=overdue,week`.
 */
export const ME = "me";
export const NONE = "none";
export const DUE_FILTERS = ["overdue", "week", NONE] as const;
export type DueFilter = (typeof DUE_FILTERS)[number];

export interface Filters {
  /** User ids, `me` (whoever looks: a shared link shows each person their own) and `none` (unassigned). */
  assignee: string[];
  label: string[];
  /** A priority or `none`. */
  priority: (TicketPriority | typeof NONE)[];
  due: DueFilter[];
}

export const NO_FILTERS: Filters = { assignee: [], label: [], priority: [], due: [] };

const KEYS = ["assignee", "label", "priority", "due"] as const;
type Key = (typeof KEYS)[number];

/** Each value once, in the order given; empty parts dropped. Repeated keys (?label=a&label=b) count too. */
function values(raw: LocationQuery[string] | undefined): string[] {
  const parts = (Array.isArray(raw) ? raw : [raw]).flatMap((v) => (typeof v === "string" ? v.split(",") : []));
  return [...new Set(parts.map((p) => p.trim()).filter(Boolean))];
}

/** What the address says; values that can't mean anything (an unknown priority) are left out. */
export function parseFilters(query: LocationQuery): Filters {
  const priorities: readonly string[] = [...TICKET_PRIORITIES, NONE];
  const dues: readonly string[] = DUE_FILTERS;
  return {
    assignee: values(query.assignee),
    label: values(query.label),
    priority: values(query.priority).filter((p) => priorities.includes(p)) as Filters["priority"],
    due: values(query.due).filter((d) => dues.includes(d)) as DueFilter[],
  };
}

/** The query with these filters in place of the old ones; other query keys stay. Empty filters leave no key. */
export function filtersToQuery(filters: Filters, query: LocationQuery = {}): LocationQueryRaw {
  const next: LocationQueryRaw = { ...query };
  for (const key of KEYS) {
    if (filters[key].length) next[key] = filters[key].join(",");
    else delete next[key];
  }
  return next;
}

/** For "3 filters": each chosen value counts. */
export function activeFilterCount(filters: Filters): number {
  return KEYS.reduce((n, key) => n + filters[key].length, 0);
}

export function toggleFilter(filters: Filters, key: Key, value: string, on: boolean): Filters {
  const current = filters[key] as string[];
  const next = on ? (current.includes(value) ? current : [...current, value]) : current.filter((v) => v !== value);
  return { ...filters, [key]: next };
}

export interface FilterContext {
  /** Who `me` is. */
  userId: string | undefined;
  /** The workspace's: due dates are calendar dates there. */
  timeZone: string | undefined;
  /** Tickets in a Done column are never overdue (like the card colours). */
  isDone: (columnId: string) => boolean;
  now?: Date;
}

/** The last day of "this week": Sunday (weeks start on Monday), as yyyy-MM-dd. */
export function endOfWeek(today: string): string {
  const [y, m, d] = today.split("-").map(Number);
  const weekday = new Date(Date.UTC(y!, m! - 1, d!)).getUTCDay(); // 0 = Sunday
  return addDays(today, weekday === 0 ? 0 : 7 - weekday);
}

/** A filter for that ticket: true when every filter in use has at least one of its choices matching. */
export function ticketMatcher(filters: Filters, ctx: FilterContext): (ticket: Ticket) => boolean {
  const today = todayIn(ctx.timeZone, ctx.now);
  const weekEnd = endOfWeek(today);
  const assignees = new Set(filters.assignee.map((a) => (a === ME ? ctx.userId ?? "" : a)));

  return (t) => {
    if (assignees.size) {
      const ok = t.assignees.length ? t.assignees.some((a) => assignees.has(a.id)) : assignees.has(NONE);
      if (!ok) return false;
    }
    if (filters.label.length && !t.labels.some((l) => filters.label.includes(l.id))) return false;
    if (filters.priority.length && !filters.priority.includes(t.priority ?? NONE)) return false;
    if (filters.due.length) {
      const ok = filters.due.some((d) => {
        if (d === NONE) return !t.dueDate;
        if (!t.dueDate) return false;
        if (d === "overdue") return t.dueDate < today && !ctx.isDone(t.columnId);
        return t.dueDate >= today && t.dueDate <= weekEnd; // week: today through Sunday
      });
      if (!ok) return false;
    }
    return true;
  };
}
