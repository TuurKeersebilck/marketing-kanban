import type { UserRef } from "@/services/tickets";

/** Backend TicketActivityType. */
export type TicketActivityType =
  | "Created"
  | "TitleChanged"
  | "DueDateChanged"
  | "PriorityChanged"
  | "Archived"
  | "Restored"
  | "StatusChanged"
  | "AssigneeAdded"
  | "AssigneeRemoved"
  | "LabelAdded"
  | "LabelRemoved"
  | "DescriptionChanged"
  | "AttachmentAdded"
  | "AttachmentRemoved"
  | "CommentAdded"
  | "CommentDeleted"
  | "CreatedByRecurrence"
  | "ReporterChanged";

/** One change to a ticket. Values are text as of the change (a title, an ISO date, a column name); null is "none". */
export interface TicketActivity {
  id: string;
  type: TicketActivityType;
  /** Null: done by the app itself (a recurring ticket, auto-archive): shown as {@link AUTOMATION}. */
  actor: UserRef | null;
  oldValue: string | null;
  newValue: string | null;
  createdAt: string;
}

/** "2026-12-12" → "12 Dec 2026", read as a calendar date (no timezone shift). */
export function formatDay(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  if (!y || !m || !d) return iso;
  return new Date(y, m - 1, d).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" });
}

const quoted = (text: string | null) => `“${text ?? ""}”`;

/** Who the timeline names for changes the app made itself. */
export const AUTOMATION = "Automation";

/**
 * What happened, after the actor's name: "moved this from To Do to In Progress". Null for rows the
 * timeline doesn't show on their own (CommentAdded: the comment itself is in the timeline).
 */
export function describeActivity(a: TicketActivity): string | null {
  const { oldValue: from, newValue: to } = a;
  switch (a.type) {
    case "Created":
      return "created this ticket";
    case "CreatedByRecurrence":
      return `created this ticket from the recurring ticket ${quoted(to)}`;
    case "TitleChanged":
      return `renamed this from ${quoted(from)} to ${quoted(to)}`;
    case "DueDateChanged":
      if (!to) return "removed the due date";
      if (!from) return `set the due date to ${formatDay(to)}`;
      return `changed the due date from ${formatDay(from)} to ${formatDay(to)}`;
    case "PriorityChanged":
      if (!to) return "removed the priority";
      if (!from) return `set the priority to ${to}`;
      return `changed the priority from ${from} to ${to}`;
    case "Archived":
      return "archived this ticket";
    case "Restored":
      return "restored this ticket";
    case "StatusChanged":
      return `moved this from ${from} to ${to}`;
    case "AssigneeAdded":
      return `assigned ${to}`;
    case "AssigneeRemoved":
      return `unassigned ${from}`;
    case "ReporterChanged":
      return `changed the reporter from ${from} to ${to}`;
    case "LabelAdded":
      return `added the label ${to}`;
    case "LabelRemoved":
      return `removed the label ${from}`;
    case "DescriptionChanged":
      return "edited the description";
    case "AttachmentAdded":
      return `attached ${to}`;
    case "AttachmentRemoved":
      return `removed the file ${from}`;
    case "CommentAdded":
      return null;
    case "CommentDeleted":
      return from && from !== a.actor?.displayName ? `deleted a comment by ${from}` : "deleted a comment";
    default:
      // A type this app version doesn't know yet (an older tab after an update).
      return "changed this ticket";
  }
}
