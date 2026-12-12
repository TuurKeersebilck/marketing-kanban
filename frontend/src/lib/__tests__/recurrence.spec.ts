import { describe, expect, it } from "vitest";
import { dayOfMonth, describeRecurrence, presetOf, ruleOf, weekdayOf } from "@/lib/recurrence";
import type { RecurrenceRule } from "@/services/recurring";

const rule = (over: Partial<RecurrenceRule>): RecurrenceRule => ({
  frequency: "Daily", interval: 1, weekdays: [], monthDay: null, startDate: "2026-06-15", endDate: null, ...over,
});

describe("describeRecurrence", () => {
  it.each([
    [rule({}), "Every day"],
    [rule({ interval: 2 }), "Every 2 days"],
    [rule({ frequency: "Weekly", weekdays: ["Thursday", "Monday"] }), "Every week on Mon and Thu"],
    [rule({ frequency: "Weekly", interval: 2, weekdays: ["Monday", "Wednesday", "Friday"] }), "Every 2 weeks on Mon, Wed and Fri"],
    [rule({ frequency: "Monthly", monthDay: 1 }), "Every month on the 1st"],
    [rule({ frequency: "Monthly", interval: 3, monthDay: 22 }), "Every 3 months on the 22nd"],
    [rule({ frequency: "Monthly", monthDay: 31 }), "Every month on the 31st (the last day in shorter months)"],
    [rule({ frequency: "Monthly", monthDay: 13 }), "Every month on the 13th"],
  ])("%o → %s", (r, text) => {
    expect(describeRecurrence(r)).toBe(text);
  });

  it("names the day for yearly rules and the end date when there is one", () => {
    expect(describeRecurrence(rule({ frequency: "Yearly" }))).toMatch(/^Every year on (15 Jun|Jun 15)$/);
    expect(describeRecurrence(rule({ endDate: "2026-12-31" }))).toMatch(/^Every day, until .*2026$/);
  });
});

describe("presets", () => {
  it("map to a rule and back; anything else is custom", () => {
    expect(presetOf("Weekly", 2)).toBe("every2weeks");
    expect(presetOf("Daily", 1)).toBe("daily");
    expect(presetOf("Monthly", 3)).toBe("custom");
    expect(ruleOf("every2days", { frequency: "Monthly", interval: 5 })).toEqual({ frequency: "Daily", interval: 2 });
    expect(ruleOf("custom", { frequency: "Monthly", interval: 5 })).toEqual({ frequency: "Monthly", interval: 5 });
  });
});

describe("dates", () => {
  it("knows a date's weekday and day of month", () => {
    expect(weekdayOf("2026-12-11")).toBe("Friday");
    expect(weekdayOf("2026-12-13")).toBe("Sunday");
    expect(dayOfMonth("2026-01-31")).toBe(31);
  });
});
