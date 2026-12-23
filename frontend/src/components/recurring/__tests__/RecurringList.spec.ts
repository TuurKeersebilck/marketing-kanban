import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import RecurringList from "@/components/recurring/RecurringList.vue";
import { recurringService, type RecurringTask } from "@/services/recurring";

vi.mock("@/services/recurring", async (orig) => ({
  ...(await orig<typeof import("@/services/recurring")>()),
  recurringService: { list: vi.fn(), create: vi.fn(), update: vi.fn(), setPaused: vi.fn(), remove: vi.fn() },
}));
vi.mock("@/components/tickets/DescriptionEditor.vue", () => ({ __esModule: true, default: { template: "<div />" } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const task = (over: Partial<RecurringTask> = {}): RecurringTask => ({
  id: "r1", title: "Weekly report", description: null, columnId: "todo", priority: null, assignees: [], labelIds: [],
  frequency: "Weekly", interval: 1, weekdays: ["Monday"], monthDay: null, startDate: "2026-12-01", endDate: null,
  nextRunDate: "2026-12-14", isPaused: false, ...over,
});

async function mountList(canManage = true) {
  const wrapper = mount(RecurringList, {
    attachTo: document.body,
    props: {
      boardId: "b1", columns: [{ id: "todo", name: "To Do", category: "Unstarted", position: "a" }], labels: [], people: [],
      today: "2026-12-11", canManage,
    },
  });
  await flushPromises();
  return wrapper;
}

describe("RecurringList", () => {
  beforeEach(() => vi.resetAllMocks());
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("lists templates with their rhythm, column and next run", async () => {
    vi.mocked(recurringService.list).mockResolvedValue([
      task(),
      task({ id: "r2", title: "Daily standup", frequency: "Daily", weekdays: [], nextRunDate: "2026-12-11" }),
      task({ id: "r3", title: "Old", isPaused: true }),
      task({ id: "r4", title: "Done with", nextRunDate: null }),
    ]);
    const wrapper = await mountList();

    expect(wrapper.find("[data-testid=recurring-row-r1]").text()).toContain("Every week on Mon · To Do");
    expect(wrapper.find("[data-testid=recurring-row-r2] [data-testid=recurring-next]").text()).toBe("Next: today");
    expect(wrapper.find("[data-testid=recurring-row-r3] [data-testid=recurring-next]").text()).toBe("Paused");
    expect(wrapper.find("[data-testid=recurring-row-r4] [data-testid=recurring-next]").text()).toBe("Ended");
    wrapper.unmount();
  });

  it("reads the list again without a skeleton or an error, and an older answer never wins (#231)", async () => {
    vi.mocked(recurringService.list).mockResolvedValueOnce([task(), task({ id: "r2", title: "Daily standup" })]);
    const wrapper = await mountList();
    const rows = () => wrapper.findAll("[data-testid^=recurring-row-]").length;

    vi.mocked(recurringService.list).mockRejectedValueOnce(new Error("offline"));
    void wrapper.vm.refresh();
    await flushPromises();
    expect(rows()).toBe(2);

    let older!: (tasks: RecurringTask[]) => void;
    vi.mocked(recurringService.list).mockReturnValueOnce(new Promise((resolve) => (older = resolve))).mockResolvedValueOnce([]);
    void wrapper.vm.refresh();
    void wrapper.vm.refresh();
    await flushPromises();
    expect(rows()).toBe(0);
    older([task()]);
    await flushPromises();
    expect(rows()).toBe(0);

    vi.mocked(recurringService.list).mockReturnValueOnce(new Promise(() => {}));
    void wrapper.vm.refresh();
    await flushPromises();
    expect(wrapper.text()).toContain("No recurring tickets yet"); // no skeleton in its place
    wrapper.unmount();
  });

  it("pauses and reloads, and deletes after asking", async () => {
    vi.mocked(recurringService.list).mockResolvedValueOnce([task()]).mockResolvedValueOnce([task({ isPaused: true })]);
    vi.mocked(recurringService.setPaused).mockResolvedValue(task({ isPaused: true }));
    vi.mocked(recurringService.remove).mockResolvedValue();
    const wrapper = await mountList();

    await wrapper.find("[data-testid=recurring-pause]").trigger("click");
    await flushPromises();
    expect(recurringService.setPaused).toHaveBeenCalledWith("b1", "r1", true);
    expect(wrapper.find("[data-testid=recurring-next]").text()).toBe("Paused");

    await wrapper.find("[data-testid=recurring-delete]").trigger("click");
    await flushPromises();
    expect(recurringService.remove).not.toHaveBeenCalled();
    document.body.querySelector<HTMLElement>("[data-testid=confirm-delete-recurring]")!.click();
    await flushPromises();
    expect(recurringService.remove).toHaveBeenCalledWith("b1", "r1");
    expect(wrapper.find("[data-testid=recurring-row-r1]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("shows no buttons to people who can't manage them, and an empty state", async () => {
    vi.mocked(recurringService.list).mockResolvedValueOnce([task()]);
    const wrapper = await mountList(false);
    expect(wrapper.find("[data-testid=recurring-new]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=recurring-edit]").exists()).toBe(false);
    wrapper.unmount();

    vi.mocked(recurringService.list).mockResolvedValueOnce([]);
    const empty = await mountList();
    expect(empty.text()).toContain("No recurring tickets yet");
    empty.unmount();
  });
});
