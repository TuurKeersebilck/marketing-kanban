import { AUTOMATION, describeActivity, formatDay, type TicketActivity } from "@/lib/activity";
import { describeRecurrence } from "@/lib/recurrence";
import { CUSTOM_FIELD_TYPES } from "@/lib/ticketFields";
import type { ActivityLine, BoardSubject } from "@/services/activity";
import { COLUMN_CATEGORY_LABELS } from "@/services/boards";
import type { RecurrenceRule } from "@/services/recurring";

/** The Activity page in words (#232). Every value is text as of the change; null is "none". */
export interface ActivityText {
  /** After the actor's name: "renamed the label “Videos” to “Video”". */
  text: string;
  /** For what doesn't fit in the sentence. */
  was?: string;
}

const quoted = (text: string | null) => `“${text ?? ""}”`;

const SUBJECTS: Record<BoardSubject, string> = {
  Board: "board",
  Column: "column",
  Label: "label",
  Field: "field",
  Template: "description template",
  RecurringTicket: "recurring ticket",
  Member: "member",
  Ticket: "ticket",
  Comment: "comment",
  Attachment: "file",
};

/** A lookup that shows what it doesn't know as it is, like a value from a newer version of the app. */
const label = (labels: Record<string, string>, value: string | null) => (value !== null && Object.hasOwn(labels, value) ? labels[value]! : (value ?? ""));
const role = (value: string | null) => label({ Admin: "Board Admin", Member: "Member" }, value);
const category = (value: string | null) => label(COLUMN_CATEGORY_LABELS, value);
const fieldType = (value: string | null) => label(Object.fromEntries(Object.entries(CUSTOM_FIELD_TYPES).map(([type, t]) => [type, t.label])), value);
const days = (value: string | null) => (value === "1" ? "1 day" : `${value} days`);

/** The rule is stored as the server's JSON. Null when it can't be read, for example one from a newer version. */
function schedule(json: string | null): string | null {
  try {
    return describeRecurrence(JSON.parse(json ?? "") as RecurrenceRule);
  } catch {
    return null;
  }
}

/** "set X to B", "changed X from A to B", "removed X", with "of ..." where it belongs. */
function change(what: string, from: string | null, to: string | null, of: string): string {
  if (!to) return `removed the ${what} (${from}) of ${of}`;
  if (!from) return `set the ${what} of ${of} to ${to}`;
  return `changed the ${what} of ${of} from ${from} to ${to}`;
}

function describeBoardChange(a: ActivityLine): ActivityText {
  const { oldValue: from, newValue: to } = a;
  const subject = a.subject ? (SUBJECTS[a.subject] ?? "board") : "board";
  const it = a.subject === "Board" ? "the board" : `the ${subject} ${quoted(a.name)}`;

  switch (a.action) {
    case "Added":
      if (a.subject === "Board") return { text: "created this board" };
      if (a.subject === "Member") return { text: `added ${a.name} as ${role(to)}` };
      if (a.subject === "Column" && to) return { text: `added ${it} (${category(to)})` };
      if (a.subject === "Field" && to) return { text: `added ${it} (${fieldType(to).toLowerCase()})` };
      // Not "added": that is what a ticket's line says when someone puts the label on it.
      return { text: `${a.subject === "Label" ? "created" : "added"} ${it}` };
    case "Imported":
      return { text: `made this board from Trello, with ${to === "1" ? "1 ticket" : `${to} tickets`}` };
    case "Renamed":
      return { text: a.subject === "Board" ? `renamed the board from ${quoted(from)} to ${quoted(to)}` : `renamed the ${subject} ${quoted(from)} to ${quoted(to)}` };
    case "Moved":
      if (a.subject === "Field") return { text: `put the ticket fields in another order: ${to}`, was: from ?? undefined };
      return { text: `moved ${it} to after ${quoted(to)}`, was: from ? `after ${quoted(from)}` : undefined };
    case "Archived":
      return { text: `archived ${it}` };
    case "Unarchived":
      return { text: `took ${it} out of the archive` };
    case "Paused":
      return { text: `paused ${it}` };
    case "Resumed":
      return { text: `resumed ${it}` };
    case "Hidden":
      return { text: `hid the field ${quoted(a.name)} on tickets` };
    case "Shown":
      return { text: `showed the field ${quoted(a.name)} on tickets again` };
    case "Joined":
      return { text: `joined the board as ${role(to)}${from ? `, invited by ${from}` : ""}` };
    case "Left":
      return { text: "left the board", was: role(from) };
    case "Deleted":
      if (a.subject === "Member") return { text: `removed ${a.name} from the board`, was: role(from) };
      return { text: `deleted ${it}` };
    case "Restored":
      return { text: `restored the deleted ${subject} ${quoted(a.name)}`, was: from ? quoted(from) : undefined };
    case "DeletedForGood": {
      const what = a.subject === "Ticket" ? "this ticket" : a.subject === "Comment" || a.subject === "Attachment" ? `a ${subject}` : it;
      const first = from ? ` (first deleted by ${from})` : "";
      return { text: `deleted ${what} for good${a.actor ? "" : " after 30 days"}${first}` };
    }
    case "Changed":
      switch (a.detail) {
        case "Prefix":
          return { text: `changed the board's prefix from ${from} to ${to}` };
        case "Subtitle":
          if (!to) return { text: "removed the board's subtitle", was: quoted(from) };
          return { text: `${from ? "changed the board's subtitle to" : "gave the board the subtitle"} ${quoted(to)}`, was: from ? quoted(from) : undefined };
        case "AutoArchive":
          if (!to) return { text: "turned off automatic archiving", was: `after ${days(from)}` };
          return { text: from ? `changed automatic archiving from ${days(from)} to ${days(to)}` : `turned on automatic archiving, after ${days(to)}` };
        case "Category":
          return { text: change("category", category(from), category(to), it) };
        case "Color":
          return { text: change("colour", from, to, it) };
        case "Option":
          if (!to) return { text: `removed the option ${quoted(from)} from ${it}` };
          return { text: from ? `renamed the option ${quoted(from)} of ${it} to ${quoted(to)}` : `added the option ${quoted(to)} to ${it}` };
        case "Text":
          return { text: `edited the text of ${it}` };
        case "Description":
          return { text: `edited the description of ${it}` };
        case "Role":
          return { text: `changed the role of ${a.name} from ${role(from)} to ${role(to)}` };
        case "Schedule": {
          const now = schedule(to);
          const was = schedule(from);
          return now ? { text: `changed the schedule of ${it} to: ${now}`, was: was ?? undefined } : { text: `changed the schedule of ${it}` };
        }
        case "StartDate":
          return { text: change("first date", from && formatDay(from), to && formatDay(to), it) };
        case "Column":
          return { text: change("column", from, to, it) };
        case "Priority":
          return { text: change("priority", from, to, it) };
        case "Assignees":
          return { text: change("assignees", from, to, it) };
        case "Labels":
          return { text: change("labels", from, to, it) };
      }
  }
  // Something this version of the app doesn't know yet (an older tab after an update).
  return { text: `changed ${it}` };
}

/** What a line says after the actor's name. */
export function describeLine(a: ActivityLine): ActivityText {
  if (!a.ticketChange) return describeBoardChange(a);
  // Null is a comment: in a ticket's own timeline the comment itself is there instead.
  return { text: describeActivity({ ...a, type: a.ticketChange } as TicketActivity) ?? "commented on this ticket" };
}

export const actorName = (a: ActivityLine) => a.actor?.displayName ?? AUTOMATION;

export interface ActivityDay {
  key: string;
  title: string;
  lines: ActivityLine[];
}

/** The lines under the day they happened, in the reader's timezone: "Today", "Yesterday", "Monday 21 December". */
export function byDay(lines: ActivityLine[], now: Date = new Date()): ActivityDay[] {
  const days: ActivityDay[] = [];
  const key = (d: Date) => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`;
  const [today, yesterday] = [key(now), key(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1))];
  for (const line of lines) {
    const at = new Date(line.createdAt);
    const day = key(at);
    if (days.at(-1)?.key !== day) {
      const title = day === today ? "Today" : day === yesterday ? "Yesterday" : at.toLocaleDateString(undefined, {
        weekday: "long", day: "numeric", month: "long", ...(at.getFullYear() !== now.getFullYear() && { year: "numeric" }),
      });
      days.push({ key: day, title, lines: [] });
    }
    days.at(-1)!.lines.push(line);
  }
  return days;
}

export const timeOfDay = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" });
