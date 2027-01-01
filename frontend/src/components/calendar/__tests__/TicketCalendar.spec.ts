import { afterEach, describe, expect, it, vi } from "vitest";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import { ref } from "vue";
import TicketCalendar from "@/components/calendar/TicketCalendar.vue";
import { periodOf } from "@/lib/calendarDays";
import type { Ticket } from "@/services/tickets";

// happy-dom has no layout: the width decides between the days next to each other and the list.
const width = ref(1000);
vi.mock("@vueuse/core", async (orig) => ({ ...(await orig<typeof import("@vueuse/core")>()), useElementSize: () => ({ width, height: ref(0) }) }));
enableAutoUnmount(afterEach);

const ticket = (n: number, dueDate: string | null, over: Partial<Ticket> = {}) =>
  ({ id: `t${n}`, boardId: "b1", columnId: "todo", number: n, key: `SOC-00${n}`, title: `Ticket ${n}`, dueDate, priority: null, assignees: [], labels: [], ...over }) as unknown as Ticket;

function mountCalendar(tickets: Ticket[], props: Record<string, unknown> = {}) {
  return mount(TicketCalendar, {
    props: {
      tickets, period: periodOf("month", "2027-01-13"), today: "2027-01-13", to: (t: Ticket) => `/b/SOC/calendar/${t.key}`,
      isDone: (t: Ticket) => t.columnId === "done", canMove: () => true, ...props,
    },
    global: { stubs: { RouterLink: { props: ["to"], template: "<a :href='to'><slot /></a>" } } },
    attachTo: document.body,
  });
}
type Wrapper = ReturnType<typeof mountCalendar>;
const keys = (w: Wrapper, day: string) => w.get(`[data-testid=day-${day}]`).findAll("a").map((a) => a.attributes("data-testid")!.slice("calendar-".length));

describe("TicketCalendar (#256)", () => {
  afterEach(async () => {
    width.value = 1000;
    await new Promise((r) => setTimeout(r)); // a drop swallows the click of its own task
  });

  it("shows each ticket on its day, red when overdue, and never when done", () => {
    const w = mountCalendar([ticket(1, "2027-01-12"), ticket(2, "2027-01-13"), ticket(3, "2027-01-12", { columnId: "done" }), ticket(4, null), ticket(5, "2026-12-29")]);
    expect([keys(w, "2027-01-12"), keys(w, "2027-01-13"), keys(w, "2026-12-29")]).toEqual([["SOC-001", "SOC-003"], ["SOC-002"], ["SOC-005"]]);
    expect(w.find("[data-testid=calendar-SOC-004]").exists()).toBe(false);
    const overdue = w.findAll("[data-overdue]").map((a) => a.attributes("data-testid"));
    expect(overdue).toEqual(["calendar-SOC-005", "calendar-SOC-001"]);
    expect(w.get("[data-testid=calendar-SOC-001]").attributes("href")).toBe("/b/SOC/calendar/SOC-001");
    expect(w.get("[data-testid=calendar-SOC-001]").text()).toContain("overdue"); // not with the colour alone
    expect(w.get("[data-testid=calendar-SOC-003]").text()).toContain("done");
  });

  it("four tickets fit in a day; of more the first three, and the rest in a window", async () => {
    const four = [1, 2, 3, 4].map((n) => ticket(n, "2027-01-20"));
    const w = mountCalendar(four);
    expect(keys(w, "2027-01-20")).toHaveLength(4);
    expect(w.find("[data-testid=more-2027-01-20]").exists()).toBe(false);

    await w.setProps({ tickets: [...four, ticket(5, "2027-01-20", { priority: "Urgent" })] });
    expect(keys(w, "2027-01-20")).toEqual(["SOC-005", "SOC-001", "SOC-002"]);
    const more = w.get("[data-testid=more-2027-01-20]");
    expect(more.text()).toBe("+2 more");
    await more.trigger("click");
    await flushPromises();
    const day = document.querySelector("[data-testid=calendar-day]")!;
    expect(day.querySelectorAll("a")).toHaveLength(5);
    expect(day.textContent).toContain("5 tickets due");
  });

  it("a week shows all of them", () => {
    const w = mountCalendar([1, 2, 3, 4, 5, 6].map((n) => ticket(n, "2027-01-14")), { period: periodOf("week", "2027-01-13") });
    expect(w.findAll("[data-day]")).toHaveLength(7);
    expect(keys(w, "2027-01-14")).toHaveLength(6);
  });

  it("without room for seven days: a list of the days that have tickets, in this month only", async () => {
    width.value = 360;
    const w = mountCalendar([ticket(1, "2027-01-20"), ticket(2, "2027-01-13"), ticket(3, "2026-12-29")]);
    expect(w.findAll("[data-testid^=calendar-list-]").map((d) => d.attributes("data-testid"))).toEqual(["calendar-list-2027-01-13", "calendar-list-2027-01-20"]);
    expect(w.get("[data-testid=calendar-list-2027-01-13]").text()).toContain("Today");
    expect(w.find("[data-day]").exists()).toBe(false); // no day to drop on

    await w.setProps({ tickets: [] });
    expect(w.text()).toContain("Nothing due in");
    await w.setProps({ pending: true });
    expect(w.text()).not.toContain("Nothing due in"); // not known yet
    // Another month, while the tickets are still those of the one before.
    await w.setProps({ pending: false, loading: true, tickets: [ticket(1, "2027-01-20")], period: periodOf("month", "2027-02-01") });
    expect(w.text()).not.toContain("Nothing due in");
    await w.setProps({ loading: false });
    expect(w.text()).toContain("Nothing due in February 2027");
    await w.setProps({ period: periodOf("week", "2027-02-10") });
    expect(w.text()).toMatch(/Nothing due in the week of .*8/); // not "this week"
    await w.setProps({ filtered: true }); // the page says that, with a button to clear them
    expect(w.text()).not.toContain("Nothing due");
  });

  it("shows the board where there are several", () => {
    const w = mountCalendar([ticket(1, "2027-01-20")], { boardOf: () => ({ name: "Social media", prefix: "SOC" }) });
    expect(w.get("[data-testid=calendar-SOC-001]").text()).toContain("on Social media");
  });

  it("reports a drag, but not of a ticket that can't be moved", async () => {
    const w = mountCalendar([ticket(1, "2027-01-20"), ticket(2, "2027-01-20")], { canMove: (t: Ticket) => t.id === "t1" });
    document.elementFromPoint = () => document.querySelector("[data-testid='day-2027-01-22']");
    for (const key of ["SOC-002", "SOC-001"]) {
      w.get(`[data-testid=calendar-${key}]`).element.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true, button: 0, pointerType: "mouse", clientX: 5, clientY: 5 }));
      window.dispatchEvent(new PointerEvent("pointermove", { clientX: 50, clientY: 50, buttons: 1 }));
      await flushPromises();
      expect(w.find("[data-over]").exists()).toBe(key === "SOC-001");
      window.dispatchEvent(new PointerEvent("pointerup"));
    }
    expect(w.emitted("move")).toEqual([[expect.objectContaining({ id: "t1" }), "2027-01-20", "2027-01-22"]]);
  });

  it("passes on what the buttons ask", async () => {
    const w = mountCalendar([]);
    for (const b of ["previous", "next", "today", "week"]) await w.get(`[data-testid=calendar-${b}]`).trigger("click");
    expect([w.emitted("go"), w.emitted("today")?.length, w.emitted("mode")]).toEqual([[[-1], [1]], 1, [["week"]]]);
    expect(w.get("[data-testid=calendar-month]").attributes("aria-pressed")).toBe("true");
    expect(w.get("[data-testid=calendar-next]").attributes("aria-label")).toBe("Next month");
  });
});
