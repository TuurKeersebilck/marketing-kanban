import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import CalendarView from "@/views/CalendarView.vue";
import { useDueDateMoves } from "@/composables/useDueDateMoves";
import { queryClient } from "@/lib/queryClient";
import { calendarService, type CalendarTickets } from "@/services/calendar";
import { ticketService, type Ticket } from "@/services/tickets";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

// The real TanStack client on top of the mocked request.
vi.mock("@/services/calendar", async (orig) => ({ ...(await orig<typeof import("@/services/calendar")>()), calendarService: { get: vi.fn() } }));
vi.mock("@/services/tickets", async (orig) => ({ ...(await orig<typeof import("@/services/tickets")>()), ticketService: { moveDueDate: vi.fn() } }));
const toast = { success: vi.fn(), error: vi.fn(), successWithUndo: vi.fn(), dismiss: vi.fn() };
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => toast }));
enableAutoUnmount(afterEach);

const columns = [{ id: "todo", name: "To Do", category: "Unstarted", position: "a" }, { id: "done", name: "Done", category: "Done", position: "c" }];
const board = (id: string, name: string, prefix: string, canEdit = true) =>
  ({ id, name, prefix, canEdit, columns: columns.map((c) => ({ ...c, id: `${id}-${c.id}` })) }) as unknown as CalendarTickets["boards"][number];
const ticket = (id: string, key: string, dueDate: string, over: Partial<Ticket> = {}) =>
  ({ id, boardId: key.startsWith("SOC") ? "b1" : "b2", columnId: key.startsWith("SOC") ? "b1-todo" : "b2-todo", number: Number(key.slice(4)), key, title: key, dueDate, priority: null, assignees: [], labels: [], ...over }) as unknown as Ticket;
const ann = { id: "ann", displayName: "Ann", isDisabled: false };
const answer = (tickets: Ticket[]): CalendarTickets => ({ boards: [board("b1", "Social", "SOC"), board("b2", "Website", "WEB", false)], tickets, people: [ann] as never });

describe("CalendarView (#256)", () => {
  const get = vi.mocked(calendarService.get);
  beforeEach(() => {
    vi.resetAllMocks();
    queryClient.clear();
    setActivePinia(createPinia());
    vi.useFakeTimers({ now: new Date("2027-01-13T09:00:00Z"), toFake: ["Date"] });
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    const workspace = useWorkspaceStore();
    workspace.allBoards = [{ id: "b1", name: "Social", prefix: "SOC", isArchived: false }, { id: "b2", name: "Website", prefix: "WEB", isArchived: false }];
    workspace.boardsLoaded = true;
    get.mockResolvedValue(answer([ticket("1", "SOC-001", "2027-01-20", { assignees: [ann] as never }), ticket("2", "WEB-002", "2027-01-20"), ticket("3", "SOC-003", "2027-01-05", { columnId: "b1-done" })]));
  });
  afterEach(() => void vi.useRealTimers());

  async function mountAt(address = "/calendar") {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: "/calendar", component: CalendarView }, { path: "/b/:prefix/:ticketKey?", component: { template: "<div />" } }],
    });
    await router.push(address);
    const wrapper = mount(CalendarView, { global: { plugins: [router] }, attachTo: document.body });
    await flushPromises();
    return { wrapper, router };
  }
  type Wrapper = Awaited<ReturnType<typeof mountAt>>["wrapper"];
  const shown = (w: Wrapper) => w.findAll("[data-testid=calendar] a").map((a) => a.attributes("data-testid")!.slice("calendar-".length));
  const calendar = (w: Wrapper) => w.findComponent({ name: "TicketCalendar" });

  it("asks for the days it shows, and links each ticket to its own board", async () => {
    const { wrapper } = await mountAt();
    expect(get.mock.calls[0]!.slice(0, 3)).toEqual(["2026-12-28", "2027-01-31", ""]);
    expect(shown(wrapper)).toEqual(["SOC-003", "SOC-001", "WEB-002"]);
    expect(wrapper.get("[data-testid=calendar-WEB-002]").attributes("href")).toBe("/b/WEB/WEB-002");
    expect(wrapper.get("[data-testid=calendar-SOC-003]").attributes("data-done")).toBe("true");
    expect(wrapper.get("[data-testid=calendar-SOC-003]").attributes("data-overdue")).toBeUndefined();
  });

  it("keeps the month on screen while the next one loads", async () => {
    const { wrapper, router } = await mountAt();
    let arrive!: (v: CalendarTickets) => void;
    get.mockReturnValueOnce(new Promise((r) => (arrive = r)));
    await wrapper.get("[data-testid=calendar-next]").trigger("click");
    await flushPromises();
    expect(router.currentRoute.value.query).toEqual({ date: "2027-02-01" });
    expect(wrapper.find("[data-testid=calendar-loading]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=filters-hide-all]").exists()).toBe(false);
    arrive(answer([ticket("4", "SOC-004", "2027-02-10")]));
    await flushPromises();
    expect(shown(wrapper)).toEqual(["SOC-004"]);
    expect(wrapper.find("[data-testid=calendar-loading]").exists()).toBe(false);
    expect(get.mock.calls[1]!.slice(0, 2)).toEqual(["2027-02-01", "2027-02-28"]);
  });

  it("the days two months share don't flash while the other one loads", async () => {
    get.mockResolvedValueOnce(answer([ticket("5", "SOC-005", "2026-12-29")])); // shown in January too
    const { wrapper } = await mountAt();
    get.mockReturnValueOnce(new Promise(() => {}));
    await wrapper.get("[data-testid=calendar-previous]").trigger("click");
    await flushPromises();
    expect(wrapper.get("[data-testid=calendar-title]").text()).toContain("December 2026");
    expect(shown(wrapper)).toEqual(["SOC-005"]);
  });

  it("filters by person, board and priority here, and lets the server search", async () => {
    const { wrapper, router } = await mountAt("/calendar?assignee=me");
    expect(shown(wrapper)).toEqual(["SOC-001"]);
    await router.push("/calendar?board=b2");
    expect(shown(wrapper)).toEqual(["WEB-002"]);
    // What only means something on a board's own page is ignored, not a reason to show nothing.
    await router.push("/calendar?label=x&due=overdue");
    expect(shown(wrapper)).toHaveLength(3);
    expect(get).toHaveBeenCalledTimes(1);

    get.mockResolvedValue(answer([ticket("2", "WEB-002", "2027-01-20")])); // found in its description
    await router.push("/calendar?q=invoice");
    await flushPromises();
    expect(get.mock.lastCall![2]).toBe("invoice");
    expect(shown(wrapper)).toEqual(["WEB-002"]);
    await router.push("/calendar?priority=Low&q=invoice");
    await wrapper.get("[data-testid=filters-hide-all] button").trigger("click");
    await flushPromises();
    expect(router.currentRoute.value.fullPath).toBe("/calendar");
  });

  it("only lets you drag what you can edit", async () => {
    const { wrapper } = await mountAt();
    const canMove = calendar(wrapper).props("canMove");
    expect([canMove(ticket("1", "SOC-001", "2027-01-20")), canMove(ticket("2", "WEB-002", "2027-01-20"))]).toEqual([true, false]);
  });

  it("a drop shows at once, is saved, and then everything is read again", async () => {
    const { wrapper } = await mountAt();
    let saved!: (t: Ticket) => void;
    vi.mocked(ticketService.moveDueDate).mockReturnValue(new Promise((r) => (saved = r)));
    calendar(wrapper).vm.$emit("move", ticket("1", "SOC-001", "2027-01-20"), "2027-01-20", "2027-01-07");
    await flushPromises();
    const day = () => wrapper.get("[data-testid=calendar-SOC-001]").element.closest<HTMLElement>("[data-day]")!.dataset.day;
    expect(day()).toBe("2027-01-07");
    const moved = ticket("1", "SOC-001", "2027-01-07");
    let fresh!: (v: CalendarTickets) => void;
    get.mockReturnValue(new Promise((r) => (fresh = r)));
    saved(moved);
    await flushPromises();
    expect(day()).toBe("2027-01-07"); // not back for a moment while it is read again
    expect(get).toHaveBeenCalledTimes(2);
    fresh(answer([moved]));
    await flushPromises();
    expect(shown(wrapper)).toEqual(["SOC-001"]);
  });

  it("a month that was still loading when a ticket moved is asked again", async () => {
    get.mockResolvedValue(answer([ticket("1", "SOC-001", "2026-12-29")]));
    const { wrapper } = await mountAt();
    let old!: (v: CalendarTickets) => void;
    get.mockReturnValueOnce(new Promise((r) => (old = r))); // December, read before the move
    await wrapper.get("[data-testid=calendar-previous]").trigger("click");
    await flushPromises();
    const moved = ticket("1", "SOC-001", "2026-12-31");
    get.mockResolvedValue(answer([moved]));
    vi.mocked(ticketService.moveDueDate).mockResolvedValue(moved);
    calendar(wrapper).vm.$emit("move", ticket("1", "SOC-001", "2026-12-29"), "2026-12-29", "2026-12-31");
    await flushPromises();
    old(answer([ticket("1", "SOC-001", "2026-12-29")]));
    await flushPromises();
    expect(wrapper.get("[data-testid=calendar-SOC-001]").element.closest<HTMLElement>("[data-day]")!.dataset.day).toBe("2026-12-31");
  });

  it("follows an Undo of a move made on a board's own calendar", async () => {
    vi.mocked(ticketService.moveDueDate).mockImplementation(async (_b, _t, _from, to) => ticket("1", "SOC-001", to));
    await useDueDateMoves({ changed: vi.fn(), reload: vi.fn() }).move(ticket("1", "SOC-001", "2027-01-05"), "2027-01-05", "2027-01-20");
    const { wrapper } = await mountAt();
    get.mockResolvedValue(answer([ticket("1", "SOC-001", "2027-01-05")]));
    toast.successWithUndo.mock.lastCall![1]();
    await flushPromises();
    expect(wrapper.get("[data-testid=calendar-SOC-001]").element.closest<HTMLElement>("[data-day]")!.dataset.day).toBe("2027-01-05");
  });

  it("says that the filters hide everything in this month, also with a match in the days around it", async () => {
    get.mockResolvedValue(answer([ticket("1", "SOC-001", "2027-01-20"), ticket("6", "SOC-006", "2026-12-28", { priority: "High" })]));
    const { wrapper } = await mountAt("/calendar?priority=High"); // a phone's list leaves those days out
    expect(wrapper.get("[data-testid=filters-hide-all]").text()).toContain("No tickets in this month match these filters");
  });

  it("reads again when you come back from a ticket, however quickly", async () => {
    const { wrapper } = await mountAt();
    wrapper.unmount();
    get.mockResolvedValue(answer([ticket("1", "SOC-001", "2027-01-08")]));
    const { wrapper: back } = await mountAt();
    expect(back.get("[data-testid=calendar-SOC-001]").element.closest<HTMLElement>("[data-day]")!.dataset.day).toBe("2027-01-08");
  });

  it("says what went wrong, and tries again", async () => {
    get.mockRejectedValueOnce({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Something broke" } } });
    const { wrapper } = await mountAt();
    expect(wrapper.text()).toContain("Something broke");
    expect(wrapper.find("[data-day]").exists()).toBe(false); // empty days would say that nothing is due
    await wrapper.findAll("button").find((b) => /try again/i.test(b.text()))!.trigger("click");
    await flushPromises();
    expect(shown(wrapper)).toHaveLength(3);

    get.mockRejectedValueOnce({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Something broke" } } });
    await wrapper.get("[data-testid=calendar-next]").trigger("click");
    await flushPromises();
    expect(wrapper.find("[data-day]").exists()).toBe(false);
    await wrapper.get("[data-testid=calendar-previous]").trigger("click"); // another month is still one click away
    await flushPromises();
    expect(shown(wrapper)).toHaveLength(3);

    get.mockRejectedValueOnce({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Something broke" } } });
    await queryClient.invalidateQueries();
    await flushPromises();
    expect(shown(wrapper)).toHaveLength(3); // only refreshing failed: what was there stays
    expect(wrapper.get("[data-testid=calendar-error]").text()).toContain("Something broke");
  });
});
