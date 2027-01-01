import { afterEach, describe, expect, it } from "vitest";
import { enableAutoUnmount, mount } from "@vue/test-utils";
import TicketList from "@/components/tickets/TicketList.vue";
import type { Column } from "@/services/boards";
import type { Ticket } from "@/services/tickets";

enableAutoUnmount(afterEach);
const columns = [
  { id: "todo", name: "To Do", category: "Unstarted" },
  { id: "review", name: "Review", category: "Started" },
  { id: "done", name: "Done", category: "Done" },
] as Column[];
const many = (columnId: string, n: number, over: Partial<Ticket> = {}) =>
  Array.from({ length: n }, (_, i) => ({ id: `${columnId}${i}`, key: `SOC-${columnId}${i}`, title: "x", columnId, assignees: [], labels: [], badges: {}, priority: null, dueDate: null, ...over })) as unknown as Ticket[];
const list = (tickets: Ticket[], props = {}) => mount(TicketList, { props: { columns, tickets, canSelect: true, selected: new Set<string>(), ...props } });
const shown = (w: ReturnType<typeof list>) => w.findAll("section").map((s) => s.get("h3").text());

describe("TicketList (#257)", () => {
  it("shows every column, also an empty one, which has nothing to tick", () => {
    const wrapper = list([...many("todo", 2), ...many("done", 1)]);
    expect(shown(wrapper)).toEqual(["To Do", "Review", "Done"]);
    expect(wrapper.get("[data-testid=list-Review]").text()).toContain("No tickets");
    expect(wrapper.find("[data-testid=list-Review] [role=checkbox]").exists()).toBe(false);
  });

  it("stops at the column where the drawing stopped, also an empty next one", async () => {
    const wrapper = list([...many("todo", 50), ...many("done", 1)]);
    expect(shown(wrapper)).toEqual(["To Do"]);
    await wrapper.get("[data-testid=show-more]").trigger("click");
    expect(shown(wrapper)).toEqual(["To Do", "Review", "Done"]);
  });

  it("leaves out a column of which nothing is drawn yet", () => {
    const wrapper = list([...many("todo", 40), ...many("done", 3)]);
    expect(shown(wrapper)).toEqual(["To Do", "Review"]); // not "Done, 3" without its tickets
  });

  it("says overdue, but not in a Done column", () => {
    const wrapper = list([...many("todo", 1, { dueDate: "2020-01-01" }), ...many("done", 1, { dueDate: "2020-01-01" })]);
    expect(wrapper.findAll("[data-testid=ticket-due-date]").map((d) => d.attributes("data-due"))).toEqual(["overdue", "later"]);
  });

  it("shows how much of a column is ticked", async () => {
    const wrapper = list(many("todo", 2), { selected: new Set(["todo0"]) });
    const box = wrapper.get("[data-testid=select-all]");
    expect(box.attributes("aria-checked")).toBe("mixed");
    await box.trigger("click");
    expect(wrapper.emitted("toggleAll")).toEqual([[["todo0", "todo1"]]]);
  });
});
