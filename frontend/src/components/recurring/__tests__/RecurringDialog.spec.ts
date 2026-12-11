import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import RecurringDialog from "@/components/recurring/RecurringDialog.vue";
import { recurringService, type RecurringTask } from "@/services/recurring";
import type { Column } from "@/services/boards";

vi.mock("@/services/recurring", async (orig) => ({
  ...(await orig<typeof import("@/services/recurring")>()),
  recurringService: { list: vi.fn(), create: vi.fn(), update: vi.fn(), setPaused: vi.fn(), remove: vi.fn() },
}));
vi.mock("@/components/tickets/DescriptionEditor.vue", () => ({ __esModule: true, default: { template: "<div />" } }));
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error: vi.fn() }) }));

const columns: Column[] = [
  { id: "bl", name: "Backlog", category: "Backlog", position: "a" },
  { id: "todo", name: "To Do", category: "Unstarted", position: "b" },
];
const task = (over: Partial<RecurringTask> = {}): RecurringTask => ({
  id: "r1", title: "Report", description: null, columnId: "todo", priority: null, assignees: [], labelIds: [],
  frequency: "Monthly", interval: 1, weekdays: [], monthDay: 31, startDate: "2026-01-31", endDate: null,
  nextRunDate: "2026-12-31", isPaused: false, ...over,
});

async function mountDialog(props: Record<string, unknown> = {}) {
  const wrapper = mount(RecurringDialog, {
    attachTo: document.body,
    props: { open: false, boardId: "b1", columns, labels: [], people: [{ id: "u1", displayName: "Ann" }], today: "2026-12-11", task: null, ...props },
  });
  await wrapper.setProps({ open: true });
  await flushPromises();
  return wrapper;
}
const body = (selector: string) => document.body.querySelector<HTMLElement>(selector);
type Vm = { onPreset: (p: string) => void };

describe("RecurringDialog", () => {
  beforeEach(() => vi.resetAllMocks());
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("starts a new one weekly from today, on today's weekday, in the first To Do column", async () => {
    vi.mocked(recurringService.create).mockResolvedValue(task());
    const wrapper = await mountDialog();
    const title = body("[data-testid=recurring-title]") as HTMLInputElement;
    title.value = "Weekly report";
    title.dispatchEvent(new Event("input"));
    await flushPromises();

    expect(body("[data-testid=recurring-summary]")!.textContent).toBe("Every week on Fri");
    body("[data-testid=recurring-save]")!.click();
    await flushPromises();

    expect(recurringService.create).toHaveBeenCalledWith("b1", expect.objectContaining({
      title: "Weekly report", frequency: "Weekly", interval: 1, weekdays: ["Friday"], monthDay: null,
      startDate: "2026-12-11", endDate: null, columnId: "todo", priority: null, assigneeIds: [], labelIds: [],
    }));
    expect(wrapper.emitted("saved")).toHaveLength(1);
    expect(wrapper.emitted("update:open")?.at(-1)).toEqual([false]);
  });

  it("lets the weekday follow the start date until the user picks days", async () => {
    await mountDialog();
    const start = body("[data-testid=recurring-start]") as HTMLInputElement;
    start.value = "2026-12-14";
    start.dispatchEvent(new Event("input"));
    await flushPromises();
    expect(body("[data-testid=recurring-summary]")!.textContent).toBe("Every week on Mon");

    body("[data-testid=recurring-day-Wednesday]")!.click();
    start.value = "2026-12-18";
    start.dispatchEvent(new Event("input"));
    await flushPromises();
    expect(body("[data-testid=recurring-summary]")!.textContent).toBe("Every week on Mon and Wed");
  });

  it("refuses a weekly rule without days and an empty title without asking the server", async () => {
    await mountDialog();
    body("[data-testid=recurring-day-Friday]")!.click();
    await flushPromises();
    body("[data-testid=recurring-save]")!.click();
    await flushPromises();

    expect(document.body.textContent).toContain("Choose at least one day.");
    expect(document.body.textContent).toContain("Give it a title.");
    expect(recurringService.create).not.toHaveBeenCalled();
  });

  it("switches to monthly on the start's day with a preset", async () => {
    vi.mocked(recurringService.create).mockResolvedValue(task());
    const wrapper = await mountDialog({ prefill: { title: "Invoice", startDate: "2027-01-31" } });

    (wrapper.vm as unknown as Vm).onPreset("monthly");
    await flushPromises();
    expect(body("[data-testid=recurring-summary]")!.textContent).toBe("Every month on the 31st (the last day in shorter months)");
    body("[data-testid=recurring-save]")!.click();
    await flushPromises();

    expect(recurringService.create).toHaveBeenCalledWith("b1", expect.objectContaining({
      title: "Invoice", frequency: "Monthly", interval: 1, weekdays: [], monthDay: 31, startDate: "2027-01-31",
    }));
  });

  it("edits a template and shows the server's field errors", async () => {
    vi.mocked(recurringService.update).mockRejectedValue({
      isAxiosError: true,
      response: { status: 400, data: { code: "VALIDATION_FAILED", message: "Some fields are invalid.", errors: { endDate: ["The end date can't be before the start date."] } } },
    });
    await mountDialog({ task: task({ assignees: [{ id: "u1", displayName: "Ann" }] }) });

    expect((body("[data-testid=recurring-title]") as HTMLInputElement).value).toBe("Report");
    expect(body("[data-testid=recurring-assignees]")!.textContent).toContain("Ann");
    body("[data-testid=recurring-save]")!.click();
    await flushPromises();

    expect(recurringService.update).toHaveBeenCalledWith("b1", "r1", expect.objectContaining({ assigneeIds: ["u1"], monthDay: 31 }));
    expect(document.body.textContent).toContain("The end date can't be before the start date.");
  });
});
