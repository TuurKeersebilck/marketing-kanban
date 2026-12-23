import { describe, expect, it } from "vitest";
import { NO_ACTIVITY_FILTERS, activityViewToQuery, parseActivityView, parseTicketNumber } from "@/lib/activityFilters";

const id = "6f0c1a34-0000-4000-8000-000000000001";

describe("activity filters (#232)", () => {
  it.each([["SOC-012", 12], ["soc-12", 12], [" 12 ", 12], ["012", 12], ["0", null], ["HR-012", null], ["launch", null], ["", null], ["12345678901", null]])(
    "reads %j as ticket %s", (text, number) => expect(parseTicketNumber(text, "SOC")).toBe(number));

  it("goes to the address and back, and leaves other keys alone", () => {
    const view = { person: id, ticket: 12, kind: "Labels", deleted: true } as const;
    const query = activityViewToQuery(view, { assignee: "me", person: "old" });
    expect(query).toEqual({ assignee: "me", person: id, ticket: "12", kind: "Labels", deleted: "1" });
    expect(parseActivityView(query as never, "SOC")).toEqual(view);
    expect(activityViewToQuery(NO_ACTIVITY_FILTERS, query as never)).toEqual({ assignee: "me" });
  });

  it("leaves out what can't mean anything", () => {
    expect(parseActivityView({ person: "ann", ticket: "x", kind: "toString", deleted: "yes" }, "SOC")).toEqual(NO_ACTIVITY_FILTERS);
    expect(parseActivityView({ person: ["automation", id], ticket: null }, "SOC")).toEqual(NO_ACTIVITY_FILTERS);
    expect(parseActivityView({ person: "automation" }, "SOC").person).toBe("automation");
  });
});
