import { describe, expect, it } from "vitest";
import { deletionTimeLeft, describeDeletion, describeRestored, isNameTaken } from "@/lib/deletions";
import type { Deletion } from "@/services/deletions";

const deletion = (over: Partial<Deletion>): Deletion => ({
  id: "d1", kind: "Ticket", name: "Launch", author: null, ticketKey: null, ticketDeleted: false,
  deletedBy: { id: "ann", displayName: "Ann", avatarUrl: null } as never, deletedAt: "2026-12-23T10:00:00Z", goneAt: "2027-01-22T10:00:00Z", ...over,
});
const ben = { id: "ben", displayName: "Ben", avatarUrl: null } as never;

describe("deleted things (#231)", () => {
  it.each([
    [deletion({ ticketKey: "SOC-012" }), "Ticket"], // its key is next to its title already
    [deletion({ kind: "Comment", author: ben, ticketKey: "SOC-012" }), "Comment by Ben on SOC-012"],
    [deletion({ kind: "Attachment", ticketKey: "SOC-012" }), "File on SOC-012"],
    [deletion({ kind: "Label" }), "Label"],
    [deletion({ kind: "RecurringTicket" }), "Recurring ticket"],
  ])("says what it was and where", (d, text) => expect(describeDeletion(d)).toBe(text));

  it("counts the days left", () => {
    const at = (day: number, hour: number) => new Date(2026, 11, day, hour);
    const end = at(30, 15).toISOString();
    expect(deletionTimeLeft(end, at(1, 9))).toBe("29 days left");
    expect(deletionTimeLeft(end, at(29, 23))).toBe("1 day left");
    expect(deletionTimeLeft(end, at(30, 9))).toBe("Last day");
    expect(deletionTimeLeft(end, at(31, 9))).toBe("Last day"); // the cleanup runs once an hour
  });

  it.each([
    [deletion({ ticketKey: "SOC-012" }), { ticketKey: "SOC-012", column: "To Do" }, "SOC-012 restored to To Do"],
    [deletion({ ticketKey: "SOC-012" }), { ticketKey: "SOC-012", column: null }, "SOC-012 restored to the archive"],
    [deletion({ kind: "Comment", ticketKey: "SOC-012" }), {}, "Comment restored on SOC-012"],
    [deletion({ kind: "Attachment", name: "plan.pdf", ticketKey: "SOC-012" }), {}, "plan.pdf restored on SOC-012"],
    [deletion({ kind: "RecurringTicket", name: "Report" }), { column: "Backlog" }, "Report restored: its tickets go to Backlog"],
    [deletion({ kind: "Label", name: "Video" }), { name: "Video 2" }, "Video 2 restored"],
  ])("says where it is after a restore", (d, r, text) => {
    expect(describeRestored(d, { kind: d.kind, name: d.name, ticketKey: null, column: null, ...r })).toBe(text);
  });

  it("knows the answers that ask for another name", () => {
    expect(["LABEL_NAME_TAKEN", "FIELD_NAME_TAKEN", "TEMPLATE_NAME_TAKEN"].every(isNameTaken)).toBe(true);
    expect(isNameTaken("LABEL_LIMIT")).toBe(false);
  });
});
