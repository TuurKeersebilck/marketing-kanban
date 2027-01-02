import type { LocationQuery, LocationQueryRaw } from "vue-router";
import { TICKET_PRIORITIES, type Ticket, type TicketPriority } from "@/services/tickets";
import { addDays, todayIn } from "./dueDates";

/**
 * Board filters (business-rules#Filters): within one filter the choices widen (Ann or Bob), across
 * filters they narrow (Ann's tickets that are High). They live in the address, so a filtered board can be
 * shared: `?assignee=me,none&label=<id>&priority=High,none&due=overdue,week&q=launch`. The search text `q`
 * narrows like any other filter (#33).
 */
export const ME = "me";
export const NONE = "none";
export const DUE_FILTERS = ["overdue", "week", NONE] as const;
export type DueFilter = (typeof DUE_FILTERS)[number];

export interface Filters {
  /** User ids, `me` (whoever looks: a shared link shows each person their own) and `none` (unassigned). */
  assignee: string[];
  /** Board ids: only on the calendar of all boards (#256). */
  board: string[];
  label: string[];
  /** A priority or `none`. */
  priority: (TicketPriority | typeof NONE)[];
  due: DueFilter[];
  /** Search text: key, title, description or comment (trimmed; "" is none). */
  q: string;
}

export const NO_FILTERS: Filters = { assignee: [], board: [], label: [], priority: [], due: [], q: "" };
export const MAX_QUERY_LENGTH = 100;

const KEYS = ["assignee", "board", "label", "priority", "due"] as const;
export type Key = (typeof KEYS)[number];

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
    board: values(query.board),
    label: values(query.label),
    priority: values(query.priority).filter((p) => priorities.includes(p)) as Filters["priority"],
    due: values(query.due).filter((d) => dues.includes(d)) as DueFilter[],
    q: (typeof query.q === "string" ? query.q : "").trim().slice(0, MAX_QUERY_LENGTH),
  };
}

/** The query with these filters in place of the old ones; other query keys stay. Empty filters leave no key. */
export function filtersToQuery(filters: Filters, query: LocationQuery = {}): LocationQueryRaw {
  const next: LocationQueryRaw = { ...query };
  for (const key of KEYS) {
    if (filters[key].length) next[key] = filters[key].join(",");
    else delete next[key];
  }
  if (filters.q) next.q = filters.q;
  else delete next.q;
  return next;
}

/** A filter chip's classes: quiet text at rest, the highlighter when it is on. */
export const filterChip = (on: boolean) => [
  "h-8 rounded-lg px-2.5 font-medium",
  on
    ? "bg-highlight text-highlight-foreground hover:bg-highlight/85 hover:text-highlight-foreground dark:hover:bg-highlight/85"
    : "text-muted-foreground hover:bg-foreground/[0.05] hover:text-foreground dark:hover:bg-white/[0.06]",
];

/** For "3 filters": each chosen value counts. */
export function activeFilterCount(filters: Filters): number {
  return KEYS.reduce((n, key) => n + filters[key].length, filters.q ? 1 : 0);
}

export function toggleFilter(filters: Filters, key: Key, value: string, on: boolean): Filters {
  const current = filters[key] as string[];
  const next = on ? (current.includes(value) ? current : [...current, value]) : current.filter((v) => v !== value);
  return { ...filters, [key]: next };
}

/** Same choices, same order: for keeping one object while the address only changed elsewhere. */
export function sameFilters(a: Filters, b: Filters): boolean {
  return a.q === b.q && KEYS.every((key) => a[key].length === b[key].length && a[key].every((v, i) => v === b[key][i]));
}

/** Same choices, in any order: whether these are the filters someone saved (#261). */
export function sameChoices(a: Filters, b: Filters): boolean {
  return a.q === b.q && KEYS.every((key) => a[key].length === b[key].length && (a[key] as string[]).every((v) => (b[key] as string[]).includes(v)));
}

/** How a saved filter (#261) is kept: as in the address. Of one board, so without boards. */
export const filtersToText = (filters: Filters): string =>
  new URLSearchParams(filtersToQuery({ ...filters, board: [] }) as Record<string, string>).toString();
export const filtersFromText = (text: string): Filters => parseFilters(Object.fromEntries(new URLSearchParams(text)));

export interface Known {
  /** The boards to choose from; a page without that choice leaves it out, and a board in the address means nothing there. */
  boardIds?: Set<string> | null;
  /** The board's labels; null while not loaded (then nothing is dropped). */
  labelIds: Set<string> | null;
  /** People the assignee filter offers; null while not loaded. */
  personIds: Set<string> | null;
  userId: string | undefined;
}

/**
 * Leaves out what no longer exists on this board (a deleted label, someone who left), so a shared link
 * can't hide everything behind a choice the bar can't untick. The viewer's own id becomes `me`.
 */
export function pruneFilters(filters: Filters, known: Known): Filters {
  const assignee = [...new Set(filters.assignee.map((a) => (a === known.userId ? ME : a)))].filter(
    (a) => a === ME || a === NONE || !known.personIds || known.personIds.has(a),
  );
  const label = known.labelIds ? filters.label.filter((l) => known.labelIds!.has(l)) : filters.label;
  const board = known.boardIds === null ? filters.board : filters.board.filter((b) => known.boardIds?.has(b));
  return { ...filters, assignee, board, label };
}

export interface FilterContext {
  /** Who `me` is. */
  userId: string | undefined;
  /** The workspace's: due dates are calendar dates there. */
  timeZone: string | undefined;
  /** Tickets in a Done column are never overdue (like the card colours). */
  isDone: (columnId: string) => boolean;
  /** yyyy-MM-dd in the workspace timezone; worked out from `now` when not given. */
  today?: string;
  now?: Date;
  /** Tickets the server found for `q` (in descriptions and comments too); null while it hasn't answered. */
  searchIds?: Set<string> | null;
}

/** Like the server: 2 characters or more, or a bare number (a key); one letter searches nothing. */
export function isSearchable(q: string): boolean {
  const text = q.trim();
  return text.length >= 2 || /^\d$/.test(text);
}

/** Title or key, at once on the client: the server's answer adds matches in descriptions and comments. */
export function quickMatch(ticket: Ticket, q: string): boolean {
  const text = q.trim().toLowerCase();
  if (!isSearchable(text)) return true;
  if (ticket.title.toLowerCase().includes(text)) return true;
  const key = /^(?:([a-z]{2,6})-?)?0*(\d{1,9})$/.exec(text);
  if (!key) return false;
  const [prefix, number] = ticket.key.toLowerCase().split("-");
  return Number(number) === Number(key[2]) && (!key[1] || key[1] === prefix);
}

/** The last day of "this week": Sunday (weeks start on Monday), as yyyy-MM-dd. */
export function endOfWeek(today: string): string {
  const [y, m, d] = today.split("-").map(Number);
  const weekday = new Date(Date.UTC(y!, m! - 1, d!)).getUTCDay(); // 0 = Sunday
  return addDays(today, weekday === 0 ? 0 : 7 - weekday);
}

/** A filter for that ticket: true when every filter in use has at least one of its choices matching. */
export function ticketMatcher(filters: Filters, ctx: FilterContext): (ticket: Ticket) => boolean {
  const today = ctx.today ?? todayIn(ctx.timeZone, ctx.now);
  const weekEnd = endOfWeek(today);
  const assignees = new Set(filters.assignee.map((a) => (a === ME ? ctx.userId ?? "" : a)));

  return (t) => {
    if (isSearchable(filters.q) && !quickMatch(t, filters.q) && !ctx.searchIds?.has(t.id)) return false;
    if (assignees.size) {
      const ok = t.assignees.length ? t.assignees.some((a) => assignees.has(a.id)) : assignees.has(NONE);
      if (!ok) return false;
    }
    if (filters.board.length && !filters.board.includes(t.boardId)) return false;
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
