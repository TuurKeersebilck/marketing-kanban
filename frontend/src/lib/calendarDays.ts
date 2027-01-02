import type { LocationQuery, LocationQueryRaw } from "vue-router";
import type { Ticket, TicketPriority } from "@/services/tickets";
import { addDays } from "./dueDates";

/**
 * The days of the calendar (business-rules#Calendar, #256). Like due dates they are calendar dates (yyyy-MM-dd) without a
 * time, counted in UTC, so neither the browser's timezone nor daylight saving can shift one. Weeks start on Monday.
 */
export type CalendarMode = "month" | "week";

export interface CalendarPeriod {
  mode: CalendarMode;
  /** The days to show, a row of seven per week; a month comes with the days around it that fill its weeks. */
  weeks: string[][];
  /** The first and last of them. */
  from: string;
  to: string;
  /** Whether a day belongs to the period itself, not to the month before or after it. */
  includes: (day: string) => boolean;
}

const utc = (day: string) => new Date(`${day}T00:00:00Z`);

export function startOfWeek(day: string): string {
  return addDays(day, -((utc(day).getUTCDay() + 6) % 7)); // getUTCDay: 0 is Sunday
}

const startOfMonth = (day: string) => `${day.slice(0, 7)}-01`;

/** The period that has this day in it. */
export function periodOf(mode: CalendarMode, day: string): CalendarPeriod {
  const first = mode === "week" ? startOfWeek(day) : startOfMonth(day);
  const last = addDays(mode === "week" ? addDays(first, 7) : step("month", first, 1), -1);
  const weeks: string[][] = [];
  for (let monday = startOfWeek(first); monday <= last; monday = addDays(monday, 7))
    weeks.push(Array.from({ length: 7 }, (_, i) => addDays(monday, i)));
  return { mode, weeks, from: weeks[0]![0]!, to: weeks.at(-1)![6]!, includes: (d) => d >= first && d <= last };
}

/** A day in the next (1) or previous (-1) period: the first of that month, or the same weekday a week on. */
export function step(mode: CalendarMode, day: string, by: 1 | -1): string {
  if (mode === "week") return addDays(day, 7 * by);
  const [year, month] = day.split("-").map(Number);
  return new Date(Date.UTC(year!, month! - 1 + by, 1)).toISOString().slice(0, 10);
}

/**
 * The day to show after switching between month and week. From a month that has today in it to this week, otherwise to
 * its first week; from a week to the month most of it is in (its Thursday).
 */
export function dayIn(mode: CalendarMode, from: CalendarPeriod, today: string): string {
  if (from.includes(today)) return today;
  // Not `from.from`: the first row of a month can start in the month before.
  return mode === "month" && from.mode === "week" ? from.weeks[0]![3]! : from.weeks[0]!.find(from.includes)!;
}

const format = (options: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat(undefined, { ...options, timeZone: "UTC" });

/** "January 2027", or "4 – 10 January 2027". */
export function periodLabel(period: CalendarPeriod): string {
  if (period.mode === "month") return format({ month: "long", year: "numeric" }).format(utc(period.weeks[0]!.find(period.includes)!));
  return format({ day: "numeric", month: "long", year: "numeric" }).formatRange(utc(period.from), utc(period.to));
}

/** "Mon". */
export const weekdayLabel = (day: string) => format({ weekday: "short" }).format(utc(day));
/** "Friday 15 January", with the year when it is another one than today's. */
export const dayLabel = (day: string, today: string) =>
  format({ weekday: "long", day: "numeric", month: "long", ...(day.slice(0, 4) !== today.slice(0, 4) && { year: "numeric" }) }).format(utc(day));
/** "Fri 15 Jan", for a message. */
export const formatDay = (day: string) => format({ weekday: "short", day: "numeric", month: "short" }).format(utc(day));
/** "1 Feb" where a month begins (and for the first day shown), otherwise only "15". */
export const dayNumber = (day: string, first: boolean) =>
  first || day.endsWith("-01") ? format({ day: "numeric", month: "short" }).format(utc(day)) : String(Number(day.slice(8)));

/** What the address asks for; `day` is null for the period that has today in it. */
export interface ChosenPeriod {
  mode: CalendarMode;
  day: string | null;
}

/** `?view=week&date=2027-01-11`. Anything that isn't a day between 1900 and 2200 is today. */
export function parsePeriod(query: LocationQuery): ChosenPeriod {
  const date = typeof query.date === "string" && /^\d{4}-\d{2}-\d{2}$/.test(query.date) ? query.date : null;
  const real = date !== null && date >= "1900-01-01" && date <= "2199-12-31" && !Number.isNaN(utc(date).getTime()) && utc(date).toISOString().startsWith(date);
  return { mode: query.view === "week" ? "week" : "month", day: real ? date : null };
}

/** The query with this period in place of the old one. A month, and the period with today in it, need nothing: that link stays current. */
export function periodToQuery(chosen: ChosenPeriod, query: LocationQuery): LocationQueryRaw {
  const next: LocationQueryRaw = { ...query };
  delete next.view;
  delete next.date;
  if (chosen.mode === "week") next.view = "week";
  if (chosen.day) next.date = chosen.day;
  return next;
}

const PRIORITY_ORDER: Record<TicketPriority, number> = { Urgent: 0, High: 1, Medium: 2, Low: 3 };

/**
 * The tickets of each day. What still has to happen comes first, the most urgent on top, so that is what shows when a day has
 * more tickets than fit; then by key. Tickets without a due date are on no day.
 */
export function byDay(tickets: Ticket[], isDone: (ticket: Ticket) => boolean): Map<string, Ticket[]> {
  const days = new Map<string, Ticket[]>();
  for (const t of tickets) {
    if (!t.dueDate) continue;
    const day = days.get(t.dueDate);
    if (day) day.push(t);
    else days.set(t.dueDate, [t]);
  }
  const order = (t: Ticket) => (t.priority ? PRIORITY_ORDER[t.priority] : 4);
  const prefix = (t: Ticket) => t.key.slice(0, t.key.lastIndexOf("-"));
  for (const day of days.values())
    day.sort((a, b) => Number(isDone(a)) - Number(isDone(b)) || order(a) - order(b) || prefix(a).localeCompare(prefix(b)) || a.number - b.number);
  return days;
}
