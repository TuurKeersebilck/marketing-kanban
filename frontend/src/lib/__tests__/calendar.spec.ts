import { describe, expect, it } from "vitest";
import { googleCalendarUrl, icsFile, outlookCalendarUrl, type CalendarEvent } from "@/lib/calendar";

const event = (over: Partial<CalendarEvent> = {}): CalendarEvent => ({
  ticketId: "t1", title: "MKT-012 Autumn newsletter", url: "https://kanban.example.com/b/MKT/MKT-012", date: "2026-10-05", ...over,
});
const unfold = (ics: string) => ics.replaceAll("\r\n ", "");
const line = (ics: string, name: string) => unfold(ics).split("\r\n").find((l) => l.startsWith(name));

describe("calendar links (#155)", () => {
  it("fills in Google Calendar with an all-day event", () => {
    const url = new URL(googleCalendarUrl(event()));

    expect(url.origin + url.pathname).toBe("https://calendar.google.com/calendar/render");
    expect(Object.fromEntries(url.searchParams)).toEqual({
      action: "TEMPLATE", text: "MKT-012 Autumn newsletter", dates: "20261005/20261006", details: "https://kanban.example.com/b/MKT/MKT-012",
    });
  });

  it("fills in Outlook, with an address for work and one for personal accounts", () => {
    const url = new URL(outlookCalendarUrl(event(), "work"));

    expect(url.host).toBe("outlook.office.com");
    expect(Object.fromEntries(url.searchParams)).toMatchObject({
      rru: "addevent", subject: "MKT-012 Autumn newsletter", startdt: "2026-10-05", enddt: "2026-10-06", allday: "true",
      body: "https://kanban.example.com/b/MKT/MKT-012",
    });
    expect(new URL(outlookCalendarUrl(event(), "personal")).host).toBe("outlook.live.com");
  });

  it("encodes a title that would break the address, and spaces as %20", () => {
    const title = "MKT-1 Q&A #1 + 50% = 🎉";
    for (const [url, name] of [[googleCalendarUrl(event({ title })), "text"], [outlookCalendarUrl(event({ title }), "work"), "subject"]] as const) {
      expect(new URL(url).searchParams.get(name)).toBe(title);
      expect(new URL(url).hash).toBe("");
      expect(url).not.toContain("+");
    }
  });
});

describe("icsFile (#155)", () => {
  it("is a complete all-day event with CRLF line endings", () => {
    expect(icsFile(event(), new Date("2026-09-01T08:09:10.123Z"))).toBe([
      "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Marketing Kanban//Due dates//EN", "BEGIN:VEVENT",
      "UID:ticket-t1@kanban.example.com", "DTSTAMP:20260901T080910Z", "SEQUENCE:29804169",
      "DTSTART;VALUE=DATE:20261005", "DTEND;VALUE=DATE:20261006",
      "SUMMARY:MKT-012 Autumn newsletter", "DESCRIPTION:https://kanban.example.com/b/MKT/MKT-012",
      "URL:https://kanban.example.com/b/MKT/MKT-012", "TRANSP:TRANSPARENT", "END:VEVENT", "END:VCALENDAR", "",
    ].join("\r\n"));
  });

  it.each([["2026-12-31", "20270101"], ["2028-02-28", "20280229"], ["2026-02-28", "20260301"]])("ends %s on the next day, %s", (date, end) => {
    expect(line(icsFile(event({ date })), "DTEND")).toBe(`DTEND;VALUE=DATE:${end}`);
    expect(googleCalendarUrl(event({ date }))).toContain(end);
  });

  it("escapes what iCalendar gives a meaning", () => {
    expect(line(icsFile(event({ title: "a\\b; c, d\r\ne" })), "SUMMARY")).toBe("SUMMARY:a\\\\b\\; c\\, d\\ne");
  });

  it("folds long lines at 75 bytes without cutting a character", () => {
    const title = "Überraschung 🎉 ".repeat(14);
    const ics = icsFile(event({ title }));

    for (const l of ics.split("\r\n")) expect(new TextEncoder().encode(l).length).toBeLessThanOrEqual(75);
    expect(line(ics, "SUMMARY")).toBe(`SUMMARY:${title}`);
    expect(ics).not.toContain("\uFFFD");
  });

  it("counts a later download as the newer version of the event", () => {
    const sequence = (now: string) => Number(line(icsFile(event(), new Date(now)), "SEQUENCE")!.split(":")[1]);

    expect(sequence("2026-09-02T08:00:00Z")).toBeGreaterThan(sequence("2026-09-01T08:00:00Z"));
    expect(sequence("2050-01-01T00:00:00Z")).toBeLessThan(2 ** 31); // iCalendar integers are 32-bit
  });

  it("keeps its UID when the ticket's title and date change", () => {
    expect(line(icsFile(event({ title: "Other", date: "2027-01-01" })), "UID")).toBe(line(icsFile(event()), "UID"));
  });
});
