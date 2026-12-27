import { infiniteQueryOptions, keepPreviousData } from "@tanstack/vue-query";
import { activityParams, type ActivityFilters } from "./activity";
import { api } from "./api";
import type { UserRef } from "./tickets";

/** Backend DeletedKind. */
export type DeletedKind = "Ticket" | "Comment" | "Attachment" | "Label" | "Field" | "RecurringTicket" | "Template";

/** Something deleted on a board in the last 30 days (#231). */
export interface Deletion {
  id: string;
  kind: DeletedKind;
  /** What it was called; for a comment, the start of its text. */
  name: string;
  /** Who wrote the comment. */
  author: UserRef | null;
  /** The ticket itself, or the one a comment or file was on. */
  ticketKey: string | null;
  /** For a comment or file: its ticket is deleted too, and has to be restored first. */
  ticketDeleted: boolean;
  deletedBy: UserRef;
  deletedAt: string;
  /** When it is deleted for good. */
  goneAt: string;
}

export interface Restored {
  kind: DeletedKind;
  name: string;
  ticketKey: string | null;
  /** Where a ticket is now, or where a recurring ticket creates its tickets. Null for a ticket in the archive. */
  column: string | null;
}

export const DELETIONS_PAGE = 50;

/** For Board Admins only. */
export const deletionService = {
  /** Newest first; `after` is the last row shown. */
  async list(boardId: string, filters: ActivityFilters, after?: Deletion): Promise<Deletion[]> {
    const params = { ...activityParams(filters), ...(after && { before: after.deletedAt, beforeId: after.id }) };
    return (await api.get<Deletion[]>(`/boards/${boardId}/deletions`, { params })).data;
  },
  /** `name` only when its own is in use by now (409 LABEL_NAME_TAKEN, FIELD_NAME_TAKEN or TEMPLATE_NAME_TAKEN). */
  async restore(boardId: string, id: string, name?: string): Promise<Restored> {
    return (await api.post<Restored>(`/boards/${boardId}/deletions/${id}/restore`, { name })).data;
  },
  /** For good, now. */
  async remove(boardId: string, id: string): Promise<void> {
    await api.delete(`/boards/${boardId}/deletions/${id}`);
  },
};

export const deletionsKey = (boardId: string) => ["deletions", boardId] as const;
export const deletionsQuery = (boardId: string, filters: ActivityFilters) =>
  infiniteQueryOptions({
    queryKey: [...deletionsKey(boardId), filters] as const,
    queryFn: ({ pageParam }) => deletionService.list(boardId, filters, pageParam),
    initialPageParam: undefined as Deletion | undefined,
    getNextPageParam: (last) => (last.length === DELETIONS_PAGE ? last[last.length - 1] : undefined),
    placeholderData: keepPreviousData,
  });
