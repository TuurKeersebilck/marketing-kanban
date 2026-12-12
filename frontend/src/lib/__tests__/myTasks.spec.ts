import { describe, expect, it } from "vitest";
import { groupTasks, taskGroupOf } from "@/lib/myTasks";
import type { Ticket } from "@/services/tickets";

const t = (id: string, dueDate: string | null) => ({ id, dueDate }) as Ticket;

describe("my tasks grouping", () => {
  // Wednesday 9 December 2026: this week runs through Sunday the 13th.
  const today = "2026-12-09";

  it("puts each due date in its group", () => {
    expect(taskGroupOf("2026-12-08", today)).toBe("overdue");
    expect(taskGroupOf("2026-12-09", today)).toBe("today");
    expect(taskGroupOf("2026-12-10", today)).toBe("week");
    expect(taskGroupOf("2026-12-13", today)).toBe("week");
    expect(taskGroupOf("2026-12-14", today)).toBe("later");
    expect(taskGroupOf(null, today)).toBe("none");
    expect(taskGroupOf("2026-12-14", "2026-12-13")).toBe("later"); // on a Sunday "this week" is only today
  });

  it("keeps the order, leaves empty groups out", () => {
    const groups = groupTasks([t("a", "2026-12-01"), t("b", "2026-12-20"), t("c", null), t("d", "2026-12-07"), t("e", "2027-01-05")], today);
    expect(groups.map((g) => [g.title, g.tickets.map((x) => x.id)])).toEqual([
      ["Overdue", ["a", "d"]],
      ["Later", ["b", "e"]],
      ["No due date", ["c"]],
    ]);
  });
});
