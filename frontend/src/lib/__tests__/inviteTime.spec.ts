import { describe, expect, it } from "vitest";
import { inviteTimeLeft, isExpired } from "@/lib/inviteTime";

const at = (day: number, hour: number, minute = 0, second = 0) => new Date(2026, 11, day, hour, minute, second);

describe("inviteTimeLeft", () => {
  it.each([
    [at(23, 15), "7 days left"], // just sent
    [at(24, 0, 1), "6 days left"],
    [at(29, 23, 59), "1 day left"],
    [at(30, 0), "Expires today"],
    [at(30, 14, 59, 59), "Expires today"],
    [at(30, 15), "Expired"], // the moment the link stops working
    [at(31, 9), "Expired"],
  ])("at %s: %s", (now, text) => {
    const end = at(30, 15).toISOString();
    expect(inviteTimeLeft(end, now)).toBe(text);
    expect(isExpired(end, now)).toBe(text === "Expired");
  });
});
