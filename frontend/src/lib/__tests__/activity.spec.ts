import { describe, expect, it } from "vitest";
import { describeActivity, formatDay, type TicketActivity, type TicketActivityType } from "@/lib/activity";

const row = (type: TicketActivityType | string, oldValue: string | null = null, newValue: string | null = null): TicketActivity => ({
  id: "a1", type: type as TicketActivityType, actor: { id: "u1", displayName: "Anna" }, oldValue, newValue, createdAt: "2026-12-11T09:00:00Z",
});

describe("describeActivity", () => {
  const day = (iso: string) => formatDay(iso);

  it.each<[string, TicketActivity, string | null]>([
    ["created", row("Created", null, "Launch"), "created this ticket"],
    ["created by recurrence", row("CreatedByRecurrence", null, "Weekly report"), "created this ticket from the recurring ticket “Weekly report”"],
    ["duplicated", row("CreatedAsCopy", null, "SOC-012"), "created this ticket as a copy of SOC-012"],
    ["renamed", row("TitleChanged", "Launch", "Launch video"), "renamed this from “Launch” to “Launch video”"],
    ["due date set", row("DueDateChanged", null, "2026-12-12"), `set the due date to ${day("2026-12-12")}`],
    ["due date changed", row("DueDateChanged", "2026-12-12", "2026-12-20"), `changed the due date from ${day("2026-12-12")} to ${day("2026-12-20")}`],
    ["due date removed", row("DueDateChanged", "2026-12-12", null), "removed the due date"],
    ["priority set", row("PriorityChanged", null, "High"), "set the priority to High"],
    ["priority changed", row("PriorityChanged", "Low", "Urgent"), "changed the priority from Low to Urgent"],
    ["priority removed", row("PriorityChanged", "High", null), "removed the priority"],
    ["archived", row("Archived"), "archived this ticket"],
    ["restored", row("Restored"), "restored this ticket"],
    ["moved", row("StatusChanged", "To Do", "In Progress"), "moved this from To Do to In Progress"],
    ["assigned", row("AssigneeAdded", null, "Bob"), "assigned Bob"],
    ["unassigned", row("AssigneeRemoved", "Bob", null), "unassigned Bob"],
    ["label added", row("LabelAdded", null, "Video"), "added the label Video"],
    ["label removed", row("LabelRemoved", "Video", null), "removed the label Video"],
    ["description", row("DescriptionChanged"), "edited the description"],
    ["file added", row("AttachmentAdded", null, "plan.pdf"), "attached plan.pdf"],
    ["file removed", row("AttachmentRemoved", "plan.pdf", null), "removed the file plan.pdf"],
    ["deleted", row("Deleted"), "deleted this ticket"],
    ["restored after a delete", row("RestoredFromDeleted", null, "To Do"), "restored this deleted ticket to To Do"],
    ["restored after a delete, to the archive", row("RestoredFromDeleted"), "restored this ticket after it was deleted"],
    ["own comment restored", row("CommentRestored", null, "Anna"), "restored a deleted comment"],
    ["comment restored", row("CommentRestored", null, "Bob"), "restored a deleted comment by Bob"],
    ["file restored", row("AttachmentRestored", null, "plan.pdf"), "restored the deleted file plan.pdf"],
    ["comment added: the comment itself shows", row("CommentAdded"), null],
    ["own comment deleted", row("CommentDeleted", "Anna", null), "deleted a comment"],
    ["someone else's comment deleted", row("CommentDeleted", "Bob", null), "deleted a comment by Bob"],
    ["own field filled in", { ...row("FieldChanged", null, "1250.5"), fieldName: "Budget" }, "set “Budget” to 1250.5"],
    ["own field changed", { ...row("FieldChanged", "2026-12-12", "2026-12-20"), fieldName: "Print day" }, `changed “Print day” from ${day("2026-12-12")} to ${day("2026-12-20")}`],
    ["own field, not a real day", { ...row("FieldChanged", "2026-02-30", "2026-13-45"), fieldName: "Version" }, "changed “Version” from 2026-02-30 to 2026-13-45"],
    ["own field emptied", { ...row("FieldChanged", "Mail", null), fieldName: "Channel" }, "cleared “Channel”"],
    ["a type from a newer server", row("Teleported"), "changed this ticket"],
  ])("%s", (_name, activity, expected) => {
    expect(describeActivity(activity)).toBe(expected);
  });
});

describe("formatDay", () => {
  it("reads the date as a calendar day, not a UTC instant", () => {
    expect(formatDay("2026-01-01")).toMatch(/1/);
    expect(formatDay("2026-01-01")).toMatch(/2026/); // never 31 Dec 2025 west of UTC
  });
});
