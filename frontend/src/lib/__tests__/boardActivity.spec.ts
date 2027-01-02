import { describe, expect, it } from "vitest";
import { byDay, describeLine } from "@/lib/boardActivity";
import type { ActivityLine } from "@/services/activity";

const line = (over: Partial<ActivityLine>): ActivityLine => ({
  id: "l1", step: 0, createdAt: "2026-12-14T09:00:00Z", actor: { id: "ann", displayName: "Ann" }, oldValue: null, newValue: null, ticketChange: null,
  fieldName: null, ticket: null, subject: null, action: null, detail: null, name: null, deletion: null, ...over,
});
/** Subject, action, detail, name, old value, new value. */
type Row = [ActivityLine["subject"], ActivityLine["action"], ActivityLine["detail"], string, string | null, string | null];
const describeRow = ([subject, action, detail, name, oldValue, newValue]: Row, over: Partial<ActivityLine> = {}) => {
  const { text, was } = describeLine(line({ subject, action, detail, name, oldValue, newValue, ...over }));
  return was ? `${text} | ${was}` : text;
};
const rule = (over: object) => JSON.stringify({ frequency: "Weekly", interval: 1, weekdays: ["Monday"], monthDay: null, startDate: "2026-12-14", endDate: null, ...over });

describe("the Activity page in words (#232)", () => {
  const cases: [Row, string][] = [
    [["Board", "Added", null, "Social", null, null], "created this board"],
    [["Board", "Renamed", null, "Social media", "Social", "Social media"], "renamed the board from “Social” to “Social media”"],
    [["Board", "Changed", "Prefix", "Social", "SOC", "SM"], "changed the board's prefix from SOC to SM"],
    [["Board", "Changed", "Subtitle", "Social", null, "The plan"], "gave the board the subtitle “The plan”"],
    [["Board", "Changed", "Subtitle", "Social", "The plan", "Plan 2"], "changed the board's subtitle to “Plan 2” | “The plan”"],
    [["Board", "Changed", "Subtitle", "Social", "Plan 2", null], "removed the board's subtitle | “Plan 2”"],
    [["Board", "Changed", "AutoArchive", "Social", null, "1"], "turned on automatic archiving, after 1 day"],
    [["Board", "Changed", "AutoArchive", "Social", "14", "30"], "changed automatic archiving from 14 days to 30 days"],
    [["Board", "Changed", "AutoArchive", "Social", "14", null], "turned off automatic archiving | after 14 days"],
    [["Board", "Archived", null, "Social", null, null], "archived the board"],
    [["Board", "Unarchived", null, "Social", null, null], "took the board out of the archive"],
    [["Column", "Added", null, "Waiting", null, "Unstarted"], "added the column “Waiting” (To do)"],
    [["Column", "Renamed", null, "On hold", "Waiting", "On hold"], "renamed the column “Waiting” to “On hold”"],
    [["Column", "Changed", "Category", "On hold", "Unstarted", "Started"], "changed the category of the column “On hold” from To do to In progress"],
    [["Column", "Moved", null, "On hold", "Done", "To Do"], "moved the column “On hold” to after “To Do” | after “Done”"],
    [["Column", "Deleted", null, "On hold", null, null], "deleted the column “On hold”"],
    [["Label", "Added", null, "Video", null, "Blue"], "created the label “Video”"],
    [["Label", "Changed", "Color", "Video", "Blue", "Red"], "changed the colour of the label “Video” from Blue to Red"],
    [["Label", "Restored", null, "Film", "Video", null], "restored the deleted label “Film” | “Video”"],
    [["Label", "DeletedForGood", null, "Video", null, null], "deleted the label “Video” for good"],
    [["Field", "Added", null, "Budget", null, "Number"], "added the field “Budget” (number)"],
    [["Field", "Changed", "Option", "Channel", "Mail", "Email"], "renamed the option “Mail” of the field “Channel” to “Email”"],
    [["Field", "Changed", "Option", "Channel", null, "Radio"], "added the option “Radio” to the field “Channel”"],
    [["Field", "Changed", "Option", "Channel", "Print", null], "removed the option “Print” from the field “Channel”"],
    [["Field", "Moved", null, "", "Labels, Priority", "Priority, Labels"], "put the ticket fields in another order: Priority, Labels | Labels, Priority"],
    [["Field", "Hidden", null, "Reporter", null, null], "hid the field “Reporter” on tickets"],
    [["Field", "Shown", null, "Reporter", null, null], "showed the field “Reporter” on tickets again"],
    [["Template", "Changed", "Text", "Letter", null, null], "edited the text of the description template “Letter”"],
    [["RecurringTicket", "Changed", "Schedule", "Numbers", rule({}), rule({ interval: 2 })],
      "changed the schedule of the recurring ticket “Numbers” to: Every 2 weeks on Mon | Every week on Mon"],
    [["RecurringTicket", "Changed", "Schedule", "Numbers", "{", "null"], "changed the schedule of the recurring ticket “Numbers”"],
    [["RecurringTicket", "Changed", "Column", "Numbers", "To Do", "Review"], "changed the column of the recurring ticket “Numbers” from To Do to Review"],
    [["RecurringTicket", "Changed", "Priority", "Numbers", null, "High"], "set the priority of the recurring ticket “Numbers” to High"],
    [["RecurringTicket", "Changed", "Assignees", "Numbers", "Ann, Ben", null], "removed the assignees (Ann, Ben) of the recurring ticket “Numbers”"],
    [["RecurringTicket", "Changed", "Description", "Numbers", null, null], "edited the description of the recurring ticket “Numbers”"],
    [["RecurringTicket", "Paused", null, "Numbers", null, null], "paused the recurring ticket “Numbers”"],
    [["RecurringTicket", "Resumed", null, "Numbers", null, null], "resumed the recurring ticket “Numbers”"],
    [["Member", "Added", null, "Ben", null, "Admin"], "added Ben as Board Admin"],
    [["Member", "Changed", "Role", "Ben", "Member", "Admin"], "changed the role of Ben from Member to Board Admin"],
    [["Member", "Deleted", null, "Ben", "Member", null], "removed Ben from the board | Member"],
    [["Member", "Deleted", null, "Ann", "Member", null], "removed Ann from the board | Member"], // someone else with the same name
    [["Member", "Left", null, "Ann", "Admin", null], "left the board | Board Admin"],
    [["Member", "Joined", null, "Ann", "Ben", "Member"], "joined the board as Member, invited by Ben"],
    [["Ticket", "DeletedForGood", null, "", "Ben", null], "deleted this ticket for good (first deleted by Ben)"],
    [["Comment", "DeletedForGood", null, "", null, null], "deleted a comment for good"],
  ];
  it.each(cases)("%j", (row, expected) => expect(describeRow(row)).toBe(expected));

  it("names a day in full", () =>
    expect(describeRow(["RecurringTicket", "Changed", "StartDate", "Numbers", "2026-12-20", "2027-01-04"])).toMatch(/from .*2026 to .*2027$/));

  it("says it was the app that removed something after 30 days", () =>
    expect(describeRow(["Ticket", "DeletedForGood", null, "", "Ben", null], { actor: null })).toBe("deleted this ticket for good after 30 days (first deleted by Ben)"));

  it("stays readable with something from a newer version of the app", () => {
    expect(describeRow(["Column", "Painted" as never, null, "Done", null, null])).toBe("changed the column “Done”");
    expect(describeRow(["Column", "Changed", "Limit" as never, "Done", null, "3"])).toBe("changed the column “Done”");
    expect(describeRow(["Robot" as never, "Added", null, "R2", null, null])).toBe("added the board “R2”");
    expect(describeRow(["Column", "Added", null, "Done", null, "constructor"])).toBe("added the column “Done” (constructor)");
  });

  it("uses the words of a ticket's own history, and has some for a comment", () => {
    expect(describeLine(line({ ticketChange: "StatusChanged", oldValue: "To Do", newValue: "Done" })).text).toBe("moved this from To Do to Done");
    expect(describeLine(line({ ticketChange: "CommentAdded" })).text).toBe("commented on this ticket");
  });

  it("puts the lines under their day", () => {
    const at = (day: number, hour: number, year = 2026) => line({ createdAt: new Date(year, 11, day, hour).toISOString() });
    const days = byDay([at(14, 9), at(14, 0), at(13, 23), at(10, 12), at(10, 12, 2025)], new Date(2026, 11, 14, 10));
    expect(days.map((d) => d.lines.length)).toEqual([2, 1, 1, 1]);
    expect(days.slice(0, 2).map((d) => d.title)).toEqual(["Today", "Yesterday"]);
    expect(days[2]!.title).not.toContain("2026");
    expect(days[3]!.title).toContain("2025");
  });
});
