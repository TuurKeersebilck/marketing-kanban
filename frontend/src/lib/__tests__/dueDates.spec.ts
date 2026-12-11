import { describe, expect, it } from "vitest";
import { addDays, dueState, todayIn } from "@/lib/dueDates";

// 23:30 UTC on 10 Dec: already 11 Dec in Brussels (UTC+1), still 10 Dec in New York.
const lateEvening = new Date("2026-12-10T23:30:00Z");

describe("due dates", () => {
  it("takes today from the workspace timezone, not the browser", () => {
    expect(todayIn("Europe/Brussels", lateEvening)).toBe("2026-12-11");
    expect(todayIn("America/New_York", lateEvening)).toBe("2026-12-10");
  });

  it("adds days across month and year ends", () => {
    expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
    expect(addDays("2027-03-01", -1)).toBe("2027-02-28");
  });

  it("is overdue before today, due soon today and tomorrow, otherwise nothing", () => {
    const tz = "Europe/Brussels"; // today: 2026-12-11
    expect(dueState("2026-12-10", false, tz, lateEvening)).toBe("overdue");
    expect(dueState("2026-12-11", false, tz, lateEvening)).toBe("soon");
    expect(dueState("2026-12-12", false, tz, lateEvening)).toBe("soon");
    expect(dueState("2026-12-13", false, tz, lateEvening)).toBeNull();
    expect(dueState(null, false, tz, lateEvening)).toBeNull();
  });

  it("follows the workspace zone at the day boundary", () => {
    expect(dueState("2026-12-10", false, "Europe/Brussels", lateEvening)).toBe("overdue");
    expect(dueState("2026-12-10", false, "America/New_York", lateEvening)).toBe("soon");
  });

  it("never marks a done ticket", () => {
    expect(dueState("2020-01-01", true, "Europe/Brussels", lateEvening)).toBeNull();
  });

  it("falls back to the browser zone for an unknown zone instead of throwing", () => {
    expect(todayIn("Not/AZone", lateEvening)).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });
});
