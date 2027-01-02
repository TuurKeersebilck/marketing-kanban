import { api } from "./api";
import type { MyTasksBoard } from "./myTasks";
import type { Ticket, UserRef } from "./tickets";

/** The calendar of all boards (#256). */
export interface CalendarTickets {
  /** The boards these tickets are on. */
  boards: MyTasksBoard[];
  /** Due in the period, on every board you can see; done and backlog ones too. */
  tickets: Ticket[];
  /** For the assignee filter: the same people whatever the period. */
  people: UserRef[];
}

/** All periods in the query cache share this start of their key. */
export const CALENDAR_KEY = "calendar";

export const calendarService = {
  /** `q`: only what a board's search box would find. */
  async get(from: string, to: string, q: string, signal?: AbortSignal): Promise<CalendarTickets> {
    return (await api.get<CalendarTickets>("/calendar", { params: { from, to, ...(q && { q }) }, signal })).data;
  },
};
