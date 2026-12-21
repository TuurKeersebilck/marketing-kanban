import { addDays } from "@/lib/dueDates";

/**
 * "Add to calendar" (#155): an all-day event on a ticket's due date, as a prefilled page of a web
 * calendar or an .ics file. A one-time copy, with no account or key on the server. Dates stay
 * yyyy-MM-dd text all the way, so no timezone can shift the day. The end of an all-day event is
 * exclusive everywhere here: the day after.
 */
export interface CalendarEvent {
  ticketId: string;
  /** "MKT-12 Autumn newsletter" */
  title: string;
  /** The ticket's address: the whole description. */
  url: string;
  /** yyyy-MM-dd */
  date: string;
}

const compact = (date: string) => date.replaceAll("-", "");
/** Spaces as %20: Outlook shows the "+" of URLSearchParams as a plus sign. */
const query = (params: Record<string, string>) =>
  Object.entries(params).map(([k, v]) => `${k}=${encodeURIComponent(v)}`).join("&");

export function googleCalendarUrl(event: CalendarEvent): string {
  return `https://calendar.google.com/calendar/render?${query({
    action: "TEMPLATE",
    text: event.title,
    dates: `${compact(event.date)}/${compact(addDays(event.date, 1))}`,
    details: event.url,
  })}`;
}

/** Work or school accounts and personal ones (outlook.com, hotmail) have their own address. */
const OUTLOOK_HOSTS = { work: "outlook.office.com", personal: "outlook.live.com" } as const;
export function outlookCalendarUrl(event: CalendarEvent, account: keyof typeof OUTLOOK_HOSTS): string {
  return `https://${OUTLOOK_HOSTS[account]}/calendar/deeplink/compose?${query({
    path: "/calendar/action/compose",
    rru: "addevent",
    subject: event.title,
    startdt: event.date,
    enddt: addDays(event.date, 1),
    allday: "true",
    body: event.url,
  })}`;
}

const escapeText = (text: string) => text.replace(/[\\;,]/g, "\\$&").replace(/\r\n|\r|\n/g, "\\n");

/** At most 75 bytes per line, never cutting a character in two; a continuation starts with a space. */
function fold(line: string): string {
  const encoder = new TextEncoder();
  let out = "";
  let bytes = 0;
  for (const char of line) {
    const size = encoder.encode(char).length;
    if (bytes + size > 75) {
      out += "\r\n ";
      bytes = 1;
    }
    out += char;
    bytes += size;
  }
  return out;
}

/** The .ics text (RFC 5545). The UID stays the same per ticket, so a second import can update the event. */
export function icsFile(event: CalendarEvent, now = new Date()): string {
  const stamp = now.toISOString().replace(/[-:]|\.\d+/g, "");
  return [
    "BEGIN:VCALENDAR",
    "VERSION:2.0",
    "PRODID:-//Marketing Kanban//Due dates//EN",
    "BEGIN:VEVENT",
    `UID:ticket-${event.ticketId}@${new URL(event.url).hostname}`,
    `DTSTAMP:${stamp}`,
    `SEQUENCE:${Math.floor(now.getTime() / 60_000)}`, // grows, so a later import counts as the newer one
    `DTSTART;VALUE=DATE:${compact(event.date)}`,
    `DTEND;VALUE=DATE:${compact(addDays(event.date, 1))}`,
    `SUMMARY:${escapeText(event.title)}`,
    `DESCRIPTION:${escapeText(event.url)}`,
    `URL:${event.url}`,
    "TRANSP:TRANSPARENT", // a deadline doesn't make the day busy
    "END:VEVENT",
    "END:VCALENDAR",
  ].map((line) => `${fold(line)}\r\n`).join("");
}
