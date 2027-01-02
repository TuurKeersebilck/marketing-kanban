import type { DeletedKind, Deletion, Restored } from "@/services/deletions";
import { daysUntil } from "@/lib/inviteTime";

/** Ends every "Delete ...?" question on a board (#231). */
export const RESTORABLE = "A Board Admin can restore it for 30 days, in Board settings, under Activity.";

export const DELETED_KINDS: Record<DeletedKind, string> = {
  Ticket: "Ticket",
  Comment: "Comment",
  Attachment: "File",
  Label: "Label",
  Field: "Field",
  RecurringTicket: "Recurring ticket",
  Template: "Description template",
};

/** What it is and where it was: "Ticket", "Comment by Ben on MKT-012", "File on MKT-012". */
export function describeDeletion(d: Deletion): string {
  const by = d.author ? ` by ${d.author.displayName}` : "";
  const on = d.kind !== "Ticket" && d.ticketKey ? ` on ${d.ticketKey}` : "";
  return DELETED_KINDS[d.kind] + by + on;
}

/** How the app refers to it in a sentence: the key of a ticket, the text of a comment, otherwise its name. */
export function deletionName(d: Deletion): string {
  if (d.kind === "Ticket" && d.ticketKey) return d.ticketKey;
  return d.kind === "Comment" ? "this comment" : d.name;
}

/** In calendar days: "30 days left" on the day it was deleted, "Last day" at the end. */
export function deletionTimeLeft(goneAt: string, now: Date = new Date()): string {
  const days = daysUntil(goneAt, now);
  if (days <= 0) return "Last day";
  return days === 1 ? "1 day left" : `${days} days left`;
}

/** For the message after a restore: also where to find it. */
export function describeRestored(d: Deletion, r: Restored): string {
  switch (d.kind) {
    case "Ticket":
      return `${r.ticketKey} restored to ${r.column ?? "the archive"}`;
    case "Comment":
      return `Comment restored on ${d.ticketKey}`;
    case "Attachment":
      return `${r.name} restored on ${d.ticketKey}`;
    case "RecurringTicket":
      return `${r.name} restored: its tickets go to ${r.column}`;
    default:
      return `${r.name} restored`;
  }
}

/** What goes along when it is deleted for good. */
export function lostForGood(kind: DeletedKind): string {
  switch (kind) {
    case "Ticket":
      return "Its comments, files and history go with it.";
    case "Label":
      return "The tickets that had it won't get it back.";
    case "Field":
      return "What tickets had in it goes with it.";
    case "RecurringTicket":
      return "Tickets it already created stay.";
    case "Template":
      return "Tickets that started from it keep their text.";
    default:
      return "";
  }
}

const NAME_TAKEN = new Set(["LABEL_NAME_TAKEN", "FIELD_NAME_TAKEN", "TEMPLATE_NAME_TAKEN"]);
/** The name was given out again meanwhile: the restore needs another one. */
export const isNameTaken = (code: string) => NAME_TAKEN.has(code);
