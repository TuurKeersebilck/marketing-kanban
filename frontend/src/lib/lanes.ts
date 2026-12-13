import type { LaneChange, Ticket } from "@/services/tickets";

/**
 * Swimlanes (business-rules#Swimlanes). Grouped by status there is one lane, ALL; grouped by assignee
 * a lane per person with tickets on the board (by name), then Unassigned. The backlog is never laned.
 */
export const ALL = "all";
export const UNASSIGNED = "none";

export interface Lane {
  id: string;
  name: string;
  isDisabled: boolean;
  avatarUrl?: string | null;
}

/** `onBoard`: whether a column is on the board (not the backlog). */
export function buildLanes(tickets: Ticket[], onBoard: (columnId: string) => boolean): Lane[] {
  const people = new Map<string, Lane>();
  for (const t of tickets)
    if (onBoard(t.columnId)) for (const a of t.assignees) people.set(a.id, { id: a.id, name: a.displayName, isDisabled: a.isDisabled, avatarUrl: a.avatarUrl });
  const named = [...people.values()].sort((a, b) => a.name.localeCompare(b.name) || a.id.localeCompare(b.id));
  return [...named, { id: UNASSIGNED, name: "Unassigned", isDisabled: false }];
}

/** The lanes a ticket shows in: each assignee's (so a shared ticket shows more than once), else Unassigned. */
export function lanesOf(ticket: Ticket, byAssignee: boolean, onBoard: (columnId: string) => boolean): string[] {
  if (!byAssignee || !onBoard(ticket.columnId)) return [ALL];
  return ticket.assignees.length ? ticket.assignees.map((a) => a.id) : [UNASSIGNED];
}

/**
 * What a drop from one lane into another asks of the server. `null`: no lane change (same lane, or
 * not grouped). "refused": a ticket with several assignees can't change lane by drag.
 */
export function laneChange(ticket: Ticket, fromLane: string, toLane: string): LaneChange | null | "refused" {
  if (fromLane === toLane || fromLane === ALL || toLane === ALL) return null;
  if (ticket.assignees.length > 1) return "refused";
  return { from: fromLane === UNASSIGNED ? null : fromLane, to: toLane === UNASSIGNED ? null : toLane };
}
