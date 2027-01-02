import { infiniteQueryOptions, keepPreviousData, queryOptions } from "@tanstack/vue-query";
import type { TicketActivityType } from "@/lib/activity";
import { api } from "./api";
import type { Deletion } from "./deletions";
import type { UserRef } from "./tickets";

/** Backend ActivityKind: the kinds of change to look for. */
export const ACTIVITY_KINDS = [
  "Tickets", "Comments", "Files", "Columns", "Labels", "Fields", "Templates", "RecurringTickets", "Members", "Settings",
] as const;
export type ActivityKind = (typeof ACTIVITY_KINDS)[number];

/** Backend BoardSubject, BoardAction and BoardDetail: what a change to the board itself was about. */
export type BoardSubject =
  | "Board" | "Column" | "Label" | "Field" | "Template" | "RecurringTicket" | "Member" | "Ticket" | "Comment" | "Attachment";
export type BoardAction =
  | "Added" | "Renamed" | "Changed" | "Moved" | "Archived" | "Unarchived" | "Paused" | "Resumed" | "Hidden" | "Shown" | "Joined"
  | "Left" | "Deleted" | "Restored" | "DeletedForGood" | "Imported";
export type BoardDetail =
  | "Prefix" | "Subtitle" | "AutoArchive" | "Category" | "Color" | "Option" | "Text" | "Role" | "Schedule" | "StartDate" | "Column" | "Priority"
  | "Description" | "Assignees" | "Labels";

/** One line of the board's Activity page (#232): a change to a ticket (`ticketChange`) or to the board (`subject`, `action`). */
export interface ActivityLine {
  id: string;
  /** Order within one moment; for the next page. */
  step: number;
  createdAt: string;
  /** Null: the app itself. */
  actor: UserRef | null;
  oldValue: string | null;
  newValue: string | null;
  ticketChange: TicketActivityType | null;
  fieldName: string | null;
  /** `title` is null when it was deleted for good; deleted ones can't be opened. */
  ticket: { key: string; title: string | null; isDeleted: boolean } | null;
  subject: BoardSubject | null;
  action: BoardAction | null;
  detail: BoardDetail | null;
  name: string | null;
  /** On a line that says something was deleted, while it can still be restored. */
  deletion: Deletion | null;
}

/** Also for the list of what was deleted. */
export interface ActivityFilters {
  /** A user id, or {@link AUTOMATION_ID}. */
  person: string | null;
  /** The number in the ticket's key. */
  ticket: number | null;
  kind: ActivityKind | null;
}

/** In place of a person: what the app did itself. */
export const AUTOMATION_ID = "automation";
export const ACTIVITY_PAGE = 50;

/** The filters as the server reads them. */
export const activityParams = ({ person, ticket, kind }: ActivityFilters) => ({
  ...(person === AUTOMATION_ID ? { automation: true } : person && { personId: person }),
  ...(ticket && { ticket }),
  ...(kind && { kind }),
});

/** For Board Admins only. */
export const activityService = {
  /** Newest first; `after` is the last line shown. */
  async list(boardId: string, filters: ActivityFilters, after?: ActivityLine): Promise<ActivityLine[]> {
    const params = { ...activityParams(filters), ...(after && { before: after.createdAt, beforeStep: after.step, beforeId: after.id }) };
    return (await api.get<ActivityLine[]>(`/boards/${boardId}/activity`, { params })).data;
  },
  /** Everyone who did something on the board, also who left it. */
  async people(boardId: string): Promise<UserRef[]> {
    return (await api.get<UserRef[]>(`/boards/${boardId}/activity/people`)).data;
  },
};

export const activityKey = (boardId: string) => ["activity", boardId] as const;
export const activityQuery = (boardId: string, filters: ActivityFilters) =>
  infiniteQueryOptions({
    queryKey: [...activityKey(boardId), "lines", filters] as const,
    queryFn: ({ pageParam }) => activityService.list(boardId, filters, pageParam),
    initialPageParam: undefined as ActivityLine | undefined,
    getNextPageParam: (last) => (last.length === ACTIVITY_PAGE ? last[last.length - 1] : undefined),
    placeholderData: keepPreviousData, // another filter: the old lines stay until the new ones are there
  });
export const activityPeopleQuery = (boardId: string) =>
  queryOptions({ queryKey: [...activityKey(boardId), "people"] as const, queryFn: () => activityService.people(boardId) });
