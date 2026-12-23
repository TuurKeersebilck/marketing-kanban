import { beforeEach, describe, expect, it, vi } from "vitest";
import { queryClient } from "@/lib/queryClient";
import { focusManager } from "@tanstack/vue-query";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import MyTasksView from "@/views/MyTasksView.vue";
import { myTasksQuery, myTasksService } from "@/services/myTasks";
import { ticketService, type Ticket } from "@/services/tickets";
import { useAuthStore } from "@/stores/auth";

// The real TanStack client (#166) on top of the mocked request.
vi.mock("@/services/myTasks", () => {
  const service = { get: vi.fn() };
  return { myTasksService: service, myTasksQuery: { queryKey: ["me", "tasks"], queryFn: () => service.get() } };
});
vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: { move: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const columns = [
  { id: "todo", name: "To Do", category: "Unstarted", position: "a" },
  { id: "doing", name: "In Progress", category: "Started", position: "b" },
  { id: "done", name: "Done", category: "Done", position: "c" },
];
const ticket = (over: Partial<Ticket>): Ticket => ({
  id: "t1", boardId: "b1", columnId: "todo", number: 1, key: "SOC-001", title: "Launch", description: null, dueDate: null,
  priority: null, position: "a0", isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "u", displayName: "U" },
  createdAt: "", updatedAt: "", version: 1, assignees: [], labels: [], ...over,
}) as Ticket;

describe("MyTasksView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    queryClient.clear();
    setActivePinia(createPinia());
    // Friday 11 December 2026 in Brussels.
    vi.useFakeTimers({ now: new Date("2026-12-11T09:00:00Z"), toFake: ["Date"] });
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
  });

  const mountView = () => mount(MyTasksView, { global: { stubs: { RouterLink: { template: "<a><slot /></a>" } } } });

  it("groups by due date in the workspace timezone", async () => {
    vi.mocked(myTasksService.get).mockResolvedValue({
      boards: [{ id: "b1", name: "Social", prefix: "SOC", columns: columns as never, canEdit: true }],
      tickets: [
        ticket({ id: "1", key: "SOC-001", dueDate: "2026-12-10" }),
        ticket({ id: "2", key: "SOC-002", dueDate: "2026-12-11" }),
        ticket({ id: "3", key: "SOC-003", dueDate: "2026-12-13" }),
        ticket({ id: "4", key: "SOC-004", dueDate: "2026-12-30" }),
        ticket({ id: "5", key: "SOC-005" }),
      ],
    });
    const wrapper = mountView();
    await flushPromises();

    for (const [group, key] of [["overdue", "SOC-001"], ["today", "SOC-002"], ["week", "SOC-003"], ["later", "SOC-004"], ["none", "SOC-005"]])
      expect(wrapper.get(`[data-testid=tasks-${group}]`).find(`[data-testid=task-${key}]`).exists()).toBe(true);
    expect(wrapper.get("[data-testid=task-SOC-001]").text()).toContain("Social");
    vi.useRealTimers();
  });

  it("changes the status in place, and Done takes the ticket off the page", async () => {
    vi.mocked(myTasksService.get).mockResolvedValue({
      boards: [{ id: "b1", name: "Social", prefix: "SOC", columns: columns as never, canEdit: true }],
      tickets: [ticket({ id: "1", key: "SOC-001" }), ticket({ id: "2", key: "SOC-002", number: 2 })],
    });
    vi.mocked(ticketService.move)
      .mockResolvedValueOnce(ticket({ id: "1", key: "SOC-001", columnId: "doing" }))
      .mockResolvedValueOnce(ticket({ id: "2", key: "SOC-002", number: 2, columnId: "done" }));
    const wrapper = mountView();
    await flushPromises();
    const selects = wrapper.findAllComponents({ name: "Select" });

    selects[0]!.vm.$emit("update:modelValue", "doing");
    await flushPromises();
    expect(ticketService.move).toHaveBeenCalledWith("b1", "1", "doing", null, null);
    expect(wrapper.find("[data-testid=task-SOC-001]").exists()).toBe(true);

    selects[1]!.vm.$emit("update:modelValue", "done");
    await flushPromises();
    expect(wrapper.find("[data-testid=task-SOC-002]").exists()).toBe(false);
    expect(success).toHaveBeenCalledWith("SOC-002 is done");

    // Coming back shows that, not the copy from before the change, while a fresh one loads (#166).
    wrapper.unmount();
    vi.mocked(myTasksService.get).mockReturnValue(new Promise(() => {}));
    const again = mountView();
    await flushPromises();
    expect(again.find("[data-testid=task-SOC-001]").exists()).toBe(true);
    expect(again.find("[data-testid=task-SOC-002]").exists()).toBe(false);
    vi.useRealTimers();
  });

  it("refreshes when you come back to the tab, but not while a status is being saved (#166)", async () => {
    // The plugin mounts the client in the app; that is what listens for the tab coming back.
    queryClient.mount();
    vi.mocked(myTasksService.get).mockResolvedValue({
      boards: [{ id: "b1", name: "Social", prefix: "SOC", columns: columns as never, canEdit: true }],
      tickets: [ticket({ id: "1", key: "SOC-001" })],
    });
    let finishMove: (t: Ticket) => void = () => {};
    vi.mocked(ticketService.move).mockReturnValue(new Promise((resolve) => (finishMove = resolve)));
    const wrapper = mountView();
    await flushPromises();
    const backToTab = async () => {
      vi.setSystemTime(Date.now() + 6_000); // a while later: no longer fresh
      focusManager.setFocused(false);
      focusManager.setFocused(true);
      await flushPromises();
    };

    wrapper.findComponent({ name: "Select" }).vm.$emit("update:modelValue", "doing");
    await flushPromises();
    await backToTab();
    expect(myTasksService.get).toHaveBeenCalledOnce();

    finishMove(ticket({ id: "1", key: "SOC-001", columnId: "doing" }));
    await flushPromises();
    await backToTab();
    expect(myTasksService.get).toHaveBeenCalledTimes(2);
    wrapper.unmount();
    queryClient.unmount();
    focusManager.setFocused(undefined);
    vi.useRealTimers();
  });

  it("a refresh that started before a status change doesn't put the old status back (#166)", async () => {
    const before = { boards: [{ id: "b1", name: "Social", prefix: "SOC", columns: columns as never, canEdit: true }], tickets: [ticket({ id: "1", key: "SOC-001" })] };
    vi.mocked(myTasksService.get).mockResolvedValueOnce(before);
    const wrapper = mountView();
    await flushPromises();
    let oldAnswer: (v: typeof before) => void = () => {};
    vi.mocked(myTasksService.get).mockReturnValueOnce(new Promise((resolve) => (oldAnswer = resolve)));
    void queryClient.refetchQueries({ queryKey: ["me", "tasks"] });
    vi.mocked(ticketService.move).mockResolvedValueOnce(ticket({ id: "1", key: "SOC-001", columnId: "done" }));

    wrapper.findComponent({ name: "Select" }).vm.$emit("update:modelValue", "done");
    await flushPromises();
    oldAnswer(before);
    await flushPromises();
    expect(wrapper.find("[data-testid=task-SOC-001]").exists()).toBe(false);
    vi.useRealTimers();
  });

  it("uses what the router just loaded instead of asking again (#166)", async () => {
    vi.mocked(myTasksService.get).mockResolvedValue({ boards: [], tickets: [] });
    await queryClient.prefetchQuery(myTasksQuery);
    mountView();
    await flushPromises();
    expect(myTasksService.get).toHaveBeenCalledOnce();
    vi.useRealTimers();
  });

  it("a status change that fails loads a fresh copy, also when it wasn't a conflict (#166)", async () => {
    vi.mocked(myTasksService.get).mockResolvedValue({
      boards: [{ id: "b1", name: "Social", prefix: "SOC", columns: columns as never, canEdit: true }],
      tickets: [ticket({ id: "1", key: "SOC-001" })],
    });
    vi.mocked(ticketService.move).mockRejectedValueOnce(Object.assign(new Error("boom"), { response: { status: 500, data: {} } }));
    const wrapper = mountView();
    await flushPromises();

    wrapper.findComponent({ name: "Select" }).vm.$emit("update:modelValue", "doing");
    await flushPromises();
    expect(myTasksService.get).toHaveBeenCalledTimes(2);
    vi.useRealTimers();
  });

  it("says so when nothing is assigned", async () => {
    vi.mocked(myTasksService.get).mockResolvedValue({ boards: [], tickets: [] });
    const wrapper = mountView();
    await flushPromises();
    expect(wrapper.text()).toContain("Nothing assigned to you");
    vi.useRealTimers();
  });
});
