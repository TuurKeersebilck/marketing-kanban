import { afterEach, describe, expect, it, vi } from "vitest";
import { byDay, dayIn, dayLabel, dayNumber, parsePeriod, periodLabel, periodOf, periodToQuery, startOfWeek, step } from "@/lib/calendarDays";
import type { Ticket } from "@/services/tickets";

describe("the days of the calendar (#256)", () => {
  const zone = process.env.TZ;
  afterEach(() => {
    process.env.TZ = zone;
    vi.restoreAllMocks();
  });

  it("a month fills its weeks from Monday to Sunday", () => {
    const january = periodOf("month", "2027-01-15");
    expect([january.from, january.to, january.weeks.length]).toEqual(["2026-12-28", "2027-01-31", 5]);
    expect(january.weeks.every((w) => w.length === 7 && startOfWeek(w[0]!) === w[0])).toBe(true);
    expect([january.includes("2026-12-31"), january.includes("2027-01-01"), january.includes("2027-01-31"), january.includes("2027-02-01")]).toEqual([false, true, true, false]);
  });

  it("shows four weeks for a February that fits them, and six where a month needs them", () => {
    expect(periodOf("month", "2027-02-10").weeks).toHaveLength(4); // Monday 1 to Sunday 28
    const may = periodOf("month", "2027-05-31"); // Saturday 1 to Monday 31
    expect([may.weeks.length, may.from, may.to]).toEqual([6, "2027-04-26", "2027-06-06"]);
    expect(periodOf("month", "2028-02-29").includes("2028-02-29")).toBe(true); // a leap year
  });

  it("a week is the one with that day, also on its Sunday and across a year", () => {
    expect(periodOf("week", "2027-01-03").weeks).toEqual([["2026-12-28", "2026-12-29", "2026-12-30", "2026-12-31", "2027-01-01", "2027-01-02", "2027-01-03"]]);
  });

  it.each(["America/Los_Angeles", "Pacific/Auckland", "Europe/Brussels"])("has every day once in %s, also when the clock changes", (tz) => {
    process.env.TZ = tz;
    for (const day of ["2027-03-15", "2027-10-15", "2027-11-07", "2027-04-04"]) {
      const days = periodOf("month", day).weeks.flat();
      expect(new Set(days).size).toBe(days.length);
      expect(days).toContain(day);
    }
    expect(dayLabel("2027-01-15", "2027-01-01")).toMatch(/15/);
    expect(dayNumber("2027-01-15", false)).toBe("15");
  });

  it("goes a month or a week on and back, also over a year and from the 31st", () => {
    expect([step("month", "2027-01-31", 1), step("month", "2027-01-31", -1)]).toEqual(["2027-02-01", "2026-12-01"]);
    expect([step("week", "2026-12-30", 1), step("week", "2027-01-01", -1)]).toEqual(["2027-01-06", "2026-12-25"]);
  });

  it("switching between month and week stays near what was shown", () => {
    const today = "2027-01-13";
    expect(dayIn("week", periodOf("month", "2027-01-01"), today)).toBe(today);
    expect(periodOf("week", dayIn("week", periodOf("month", "2027-03-01"), today)).from).toBe("2027-03-01"); // its first week
    expect(periodOf("month", dayIn("month", periodOf("week", "2027-03-29"), today)).includes("2027-04-01")).toBe(true); // most of that week is April
    const january = periodOf("month", "2027-01-15"); // its first row starts in December
    expect(january.includes(dayIn("month", january, "2027-06-01"))).toBe(true);
  });

  it("names the period", () => {
    expect(periodLabel(periodOf("month", "2027-01-15"))).toBe("January 2027"); // not December, whose days come first
    expect(periodLabel(periodOf("week", "2027-01-05"))).toMatch(/4.*10.*2027|January 4.*10, 2027/);
  });

  it("the address: only a real day counts, and the current month needs nothing", () => {
    expect(parsePeriod({})).toEqual({ mode: "month", day: null });
    expect(parsePeriod({ view: "week", date: "2027-02-10" })).toEqual({ mode: "week", day: "2027-02-10" });
    for (const date of ["2027-02-30", "2027-13-01", "9999-12-31", "0001-01-01", "today", "", null, ["2027-01-01", "2027-01-02"]])
      expect(parsePeriod({ view: "year", date } as never)).toEqual({ mode: "month", day: null });
    expect(periodToQuery({ mode: "month", day: null }, { view: "week", date: "2027-02-10", assignee: "me" })).toEqual({ assignee: "me" });
    expect(periodToQuery({ mode: "week", day: "2027-02-10" }, { assignee: "me" })).toEqual({ assignee: "me", view: "week", date: "2027-02-10" });
  });

  it("puts what still has to happen first, the most urgent on top", () => {
    const t = (key: string, priority: Ticket["priority"], over: Partial<Ticket> = {}) =>
      ({ id: key, key, number: Number(key.split("-")[1]), priority, columnId: "todo", dueDate: "2027-01-05", ...over }) as Ticket;
    const days = byDay(
      [t("SOC-010", null), t("SOC-009", null), t("SOC-001", "Urgent", { columnId: "done" }), t("SOC-004", "Low"), t("WEB-002", "Urgent"), t("SOC-1000", "Urgent"), t("SOC-999", "Urgent"),
        t("SOC-003", "High", { dueDate: "2027-01-06" }), t("SOC-005", "High", { dueDate: null })],
      (x) => x.columnId === "done",
    );
    expect(days.get("2027-01-05")!.map((x) => x.key)).toEqual(["SOC-999", "SOC-1000", "WEB-002", "SOC-004", "SOC-009", "SOC-010", "SOC-001"]);
    expect([...days.keys()]).toEqual(["2027-01-05", "2027-01-06"]);
  });
});
