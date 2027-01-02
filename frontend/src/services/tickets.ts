import { api } from "./api";
import type { Label } from "./labels";
import type { TicketActivity } from "@/lib/activity";

export type TicketPriority = "Low" | "Medium" | "High" | "Urgent";

export const TICKET_PRIORITIES: TicketPriority[] = ["Low", "Medium", "High", "Urgent"];

export interface UserRef {
  id: string;
  displayName: string;
  /** Profile picture (#139); null or missing: initials. */
  avatarUrl?: string | null;
}

export interface Ticket {
  id: string;
  boardId: string;
  columnId: string;
  number: number;
  /** MKT-001: what people use. */
  key: string;
  title: string;
  /** Rich text as the server sanitized it, or null. Always null in board and backlog lists: read the ticket. */
  description: string | null;
  /** yyyy-MM-dd in the workspace timezone, or null. */
  dueDate: string | null;
  priority: TicketPriority | null;
  position: string;
  isArchived: boolean;
  /** When it was archived; null while active. */
  archivedAt: string | null;
  completedAt: string | null;
  createdBy: UserRef;
  createdAt: string;
  updatedAt: string;
  /** Send back with an edit: a stale one is refused with 409 TICKET_CHANGED. */
  version: number;
  /** In the order they were assigned. */
  assignees: Assignee[];
  /** By name. */
  labels: Label[];
  /** What the card shows without opening the ticket. */
  badges: TicketBadges;
  /** Who gets its notifications, by name. Only when one ticket is read; null in board and backlog lists. */
  watchers?: Assignee[] | null;
  /** Who asked for it (#194). Only when one ticket is read, like the watchers. */
  reporter?: Assignee | null;
  /** What is filled in in the board's own fields (#197). Only when one ticket is read, like the watchers. */
  fields?: { fieldId: string; value: string }[] | null;
}

/** Counts for the card (#88). Attachments: files in the list, not images in the description. */
export interface TicketBadges {
  hasDescription: boolean;
  checklistDone: number;
  checklistTotal: number;
  comments: number;
  attachments: number;
}

/** A disabled assignee stays on the ticket, marked. */
export interface Assignee extends UserRef {
  isDisabled: boolean;
}

/** A lane change on the board grouped by assignee; null is the Unassigned lane. */
export interface LaneChange {
  from: string | null;
  to: string | null;
}

/** One change to several tickets at once (#257). Restore is the Undo of Archive: each back where it was. */
export type BulkChange =
  | { action: "Move"; columnId: string }
  | { action: "Assign" | "Unassign"; userId: string }
  | { action: "AddLabel" | "RemoveLabel"; labelId: string }
  | { action: "SetPriority"; priority: TicketPriority | null }
  | { action: "SetDueDate"; dueDate: string | null }
  | { action: "Archive" | "Restore" };

export interface BulkResult {
  changed: Ticket[];
  /** How many already were like that. */
  unchanged: number;
  /** How many were archived or deleted meanwhile. */
  skipped: number;
}

/** Where a ticket was before a move, between which two. */
export interface MovedFrom {
  ticketId: string;
  columnId: string;
  beforeId: string | null;
  afterId: string | null;
}

/** The fields an edit sends; the server replaces all of them. */
export interface TicketFields {
  title: string;
  /** Editor HTML (the server sanitizes it), or null for none. */
  description: string | null;
  dueDate: string | null;
  priority: TicketPriority | null;
}

export const TICKET_MAX_TITLE = 200;
/** Characters of HTML the server stores at most (after sanitizing, which only shortens it). */
export const TICKET_MAX_DESCRIPTION = 100_000;

/** MKT-012 → 12 when it belongs to this prefix, otherwise null. */
export function ticketNumberFromKey(key: string, prefix: string): number | null {
  const match = /^([A-Za-z]{2,6})-(\d{1,9})$/.exec(key);
  if (!match || match[1]!.toUpperCase() !== prefix.toUpperCase()) return null;
  const number = Number(match[2]);
  return number > 0 ? number : null;
}

/** Archived tickets come in pages (#37); a reload asks for what is shown, up to the server's maximum. */
export const ARCHIVED_PAGE = 100;
export const ARCHIVED_MAX_PAGE = 500;

export const ticketService = {
  /** Active tickets in board order. */
  async list(boardId: string): Promise<Ticket[]> {
    return (await api.get<Ticket[]>(`/boards/${boardId}/tickets`)).data;
  },
  /** Archived tickets, most recently archived first: `limit` of them after `after` (the last row shown). */
  async listArchived(boardId: string, options: { after?: Ticket; limit?: number } = {}): Promise<Ticket[]> {
    const { after, limit = ARCHIVED_PAGE } = options;
    const params: Record<string, string | number | boolean> = { archived: true, limit };
    if (after?.archivedAt) {
      params.beforeArchivedAt = after.archivedAt;
      params.beforeNumber = after.number;
    }
    return (await api.get<Ticket[]>(`/boards/${boardId}/tickets`, { params })).data;
  },
  /**
   * A reload of the Archived tab: the newest `count` (at least a page), in requests of at most the
   * server's maximum. `more`: the archive may go on after them.
   */
  async listArchivedUpTo(boardId: string, count: number): Promise<{ tickets: Ticket[]; more: boolean }> {
    const wanted = Math.max(ARCHIVED_PAGE, count);
    const tickets: Ticket[] = [];
    for (;;) {
      const limit = Math.min(ARCHIVED_MAX_PAGE, wanted - tickets.length);
      const page = await ticketService.listArchived(boardId, { after: tickets.at(-1), limit });
      tickets.push(...page);
      if (page.length < limit) return { tickets, more: false };
      if (tickets.length >= wanted) return { tickets, more: true };
    }
  },
  async get(boardId: string, ticketId: string): Promise<Ticket> {
    return (await api.get<Ticket>(`/boards/${boardId}/tickets/${ticketId}`)).data;
  },
  async getByNumber(boardId: string, number: number): Promise<Ticket> {
    return (await api.get<Ticket>(`/boards/${boardId}/tickets/number/${number}`)).data;
  },
  /** Newest first; rows of one edit in the order they were written. */
  async activity(boardId: string, ticketId: string): Promise<TicketActivity[]> {
    return (await api.get<TicketActivity[]>(`/boards/${boardId}/tickets/${ticketId}/activity`)).data;
  },
  /** At the bottom of the column. */
  async create(boardId: string, columnId: string, title: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets`, { columnId, title })).data;
  },
  /** A copy right below it; of a done or archived ticket at the bottom of the first To do column (without one: started, then backlog). */
  async duplicate(boardId: string, ticketId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/duplicate`)).data;
  },
  async update(boardId: string, ticketId: string, fields: TicketFields, version: number): Promise<Ticket> {
    // "" is "no description": the server requires the field, so an old client can't erase one by leaving it out.
    const body = { ...fields, description: fields.description ?? "", version };
    return (await api.put<Ticket>(`/boards/${boardId}/tickets/${ticketId}`, body)).data;
  },
  /** Only the due date, for a drag on the calendar (#256). 409 DUE_DATE_CHANGED when it isn't due on `from` any more. */
  async moveDueDate(boardId: string, ticketId: string, from: string, to: string): Promise<Ticket> {
    return (await api.put<Ticket>(`/boards/${boardId}/tickets/${ticketId}/due-date`, { from, to })).data;
  },
  /**
   * Into `columnId` between two neighbours: `beforeId` ends up directly above, `afterId` directly
   * below; both null for an empty column. The server computes the position.
   */
  async move(
    boardId: string, ticketId: string, columnId: string, beforeId: string | null, afterId: string | null, lane?: LaneChange,
  ): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/move`, { columnId, beforeId, afterId, lane })).data;
  },
  /** All or nothing, at most 100 (MAX_SELECTED). */
  async changeMany(boardId: string, ticketIds: string[], change: BulkChange): Promise<BulkResult> {
    return (await api.post<BulkResult>(`/boards/${boardId}/tickets/bulk`, { ticketIds, ...change })).data;
  },
  /** The Undo of a move: `tickets` in board order, `columnId` where the move put them. */
  async moveManyBack(boardId: string, columnId: string, tickets: MovedFrom[]): Promise<BulkResult> {
    return (await api.post<BulkResult>(`/boards/${boardId}/tickets/bulk/move-back`, { columnId, tickets })).data;
  },
  /** Board members and Workspace Admins, enabled ones, by name. */
  async assignable(boardId: string): Promise<UserRef[]> {
    return (await api.get<UserRef[]>(`/boards/${boardId}/assignable-users`)).data;
  },
  async assign(boardId: string, ticketId: string, userId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/assignees`, { userId })).data;
  },
  async setReporter(boardId: string, ticketId: string, userId: string): Promise<Ticket> {
    return (await api.put<Ticket>(`/boards/${boardId}/tickets/${ticketId}/reporter`, { userId })).data;
  },
  /** One of the board's own fields (#197); null empties it. */
  async setField(boardId: string, ticketId: string, fieldId: string, value: string | null): Promise<Ticket> {
    return (await api.put<Ticket>(`/boards/${boardId}/tickets/${ticketId}/fields/${fieldId}`, { value })).data;
  },
  async addLabel(boardId: string, ticketId: string, labelId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/labels`, { labelId })).data;
  },
  async removeLabel(boardId: string, ticketId: string, labelId: string): Promise<Ticket> {
    return (await api.delete<Ticket>(`/boards/${boardId}/tickets/${ticketId}/labels/${labelId}`)).data;
  },
  async addWatcher(boardId: string, ticketId: string, userId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/watchers`, { userId })).data;
  },
  async removeWatcher(boardId: string, ticketId: string, userId: string): Promise<Ticket> {
    return (await api.delete<Ticket>(`/boards/${boardId}/tickets/${ticketId}/watchers/${userId}`)).data;
  },
  async unassign(boardId: string, ticketId: string, userId: string): Promise<Ticket> {
    return (await api.delete<Ticket>(`/boards/${boardId}/tickets/${ticketId}/assignees/${userId}`)).data;
  },
  /** From the backlog to the bottom of the board's first Unstarted column (409 TICKET_NOT_IN_BACKLOG otherwise). */
  async moveToBoard(boardId: string, ticketId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/move-to-board`)).data;
  },
  async archive(boardId: string, ticketId: string): Promise<Ticket> {
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/archive`)).data;
  },
  /** Back at the bottom of its column; `inPlace` (Undo of an archive) puts it back where it was. */
  async restore(boardId: string, ticketId: string, inPlace = false): Promise<Ticket> {
    const params = inPlace ? { inPlace: true } : undefined;
    return (await api.post<Ticket>(`/boards/${boardId}/tickets/${ticketId}/restore`, null, { params })).data;
  },
  async remove(boardId: string, ticketId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/tickets/${ticketId}`);
  },
};
