import { describe, expect, it } from "vitest";
import { relativeTime } from "@/lib/relativeTime";

describe("relativeTime", () => {
  const now = new Date(2026, 11, 11, 15, 0, 0); // local time, like the browser

  it.each([
    [new Date(2026, 11, 11, 14, 59, 30), "just now"],
    [new Date(2026, 11, 11, 14, 55, 0), "5 min ago"],
    [new Date(2026, 11, 11, 12, 0, 0), "3 h ago"],
    [new Date(2026, 11, 11, 0, 30, 0), "14 h ago"],
    [new Date(2026, 11, 10, 23, 0, 0), "yesterday"],
  ])("%s → %s", (then, expected) => {
    expect(relativeTime(then.toISOString(), now)).toBe(expected);
  });

  it("gives a date further back, with the year only when it isn't this year", () => {
    expect(relativeTime(new Date(2026, 11, 4, 9).toISOString(), now)).toMatch(/4/);
    expect(relativeTime(new Date(2026, 11, 4, 9).toISOString(), now)).not.toMatch(/2026/);
    expect(relativeTime(new Date(2025, 5, 1, 9).toISOString(), now)).toMatch(/2025/);
  });
});
