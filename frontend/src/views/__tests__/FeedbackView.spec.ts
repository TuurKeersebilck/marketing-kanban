import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import FeedbackView from "@/views/FeedbackView.vue";
import { queryClient } from "@/lib/queryClient";
import { copyText } from "@/lib/ticketLink";
import { feedbackService, type FeedbackReport } from "@/services/feedback";
import { useAuthStore } from "@/stores/auth";

// The real TanStack client on top of mocked requests; the query options of the module read the same mocked service.
vi.mock("@/services/feedback", async (orig) => {
  const real = await orig<typeof import("@/services/feedback")>();
  for (const name of Object.keys(real.feedbackService) as (keyof typeof real.feedbackService)[]) real.feedbackService[name] = vi.fn() as never;
  return real;
});
vi.mock("@/lib/ticketLink", async (orig) => ({ ...(await orig<typeof import("@/lib/ticketLink")>()), copyText: vi.fn() }));
const [success, error] = [vi.fn(), vi.fn()];
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const report: FeedbackReport = {
  id: "r1", type: "Problem", summary: "Filter stays empty", reporter: "Bea Peeters", createdAt: "2026-12-23T10:00:00Z", isDone: false, appVersion: "0.12.0",
  answers: [{ question: "Did", text: "<img src=x onerror=alert(1)>\nsecond line" }],
};
const wish: FeedbackReport = { ...report, id: "r2", type: "Change", summary: "Print a board", isDone: true };
const gone = { isAxiosError: true, response: { status: 404, data: { code: "FEEDBACK_NOT_FOUND", message: "This report doesn't exist anymore." } } };
const el = <T extends HTMLElement = HTMLElement>(id: string) => document.querySelector<T>(`[data-testid=${id}]`)!;
async function click(id: string) {
  el(id).click();
  await flushPromises();
}

async function mountView(path = "/settings/workspace/feedback") {
  const pinia = createPinia();
  setActivePinia(pinia);
  useAuthStore().user = { id: "ann", workspacePermissions: ["WorkspaceManageSettings"] } as never;
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:all(.*)*", component: FeedbackView }] });
  await router.push(path);
  const wrapper = mount(FeedbackView, { global: { plugins: [pinia, router] }, attachTo: document.body });
  await flushPromises();
  return { wrapper, router };
}

describe("FeedbackView (#198)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    queryClient.clear();
    vi.mocked(feedbackService.openCount).mockResolvedValue(1);
    vi.mocked(feedbackService.list).mockImplementation(async (done) => ({ open: 1, total: 1, reports: [done ? wish : report] }));
    vi.mocked(feedbackService.get).mockResolvedValue(report);
  });
  afterEach(() => (document.body.innerHTML = ""));

  it("lists the open ones and, on the other tab, the done ones; the menu has the number of open ones", async () => {
    const { wrapper, router } = await mountView();
    expect(wrapper.findAll("[data-testid=feedback-row]").map((r) => r.text())).toEqual([expect.stringContaining("Filter stays empty")]);
    expect(wrapper.get("[data-testid=feedback-row]").text()).toContain("Problem · Bea Peeters");
    expect(wrapper.get("[data-testid=feedback-count]").text()).toBe("1 open");
    await router.push("/settings/workspace/feedback?tab=done");
    await flushPromises();
    expect(wrapper.get("[data-testid=feedback-row]").text()).toContain("Print a board");
    expect(wrapper.get("[data-testid=feedback-tab-done]").attributes("aria-current")).toBe("page");
    wrapper.unmount();
  });

  it("shows a report as plain text, copies it, and marks it as done", async () => {
    vi.mocked(copyText).mockResolvedValue(true);
    const { wrapper } = await mountView();
    await click("feedback-row");
    const dialog = el("feedback-dialog");
    expect(dialog.textContent).toContain("<img src=x onerror=alert(1)>\nsecond line");
    expect(dialog.querySelector("img")).toBeNull();
    expect(dialog.textContent).toContain("version 0.12.0");

    await click("feedback-copy");
    expect(vi.mocked(copyText).mock.calls[0]![0]).toContain("What they did:\n<img");
    expect(vi.mocked(copyText).mock.calls[0]![0]).not.toContain("Bea");

    vi.mocked(feedbackService.list).mockResolvedValue({ open: 0, total: 0, reports: [] });
    vi.mocked(feedbackService.openCount).mockResolvedValue(0);
    await click("feedback-done");
    expect(feedbackService.setDone).toHaveBeenCalledWith("r1", true);
    expect(el("feedback-dialog")).toBeNull();
    expect(wrapper.text()).toContain("No open reports");
    expect(wrapper.find("[data-testid=feedback-count]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("opens a done one again, and deletes after a confirm", async () => {
    vi.mocked(feedbackService.get).mockResolvedValue(wish);
    const { wrapper } = await mountView("/settings/workspace/feedback?tab=done");
    await click("feedback-row");
    expect(el("feedback-done").textContent).toContain("Reopen");
    await click("feedback-done");
    expect(feedbackService.setDone).toHaveBeenCalledWith("r2", false);

    await click("feedback-row");
    await click("feedback-delete");
    expect(feedbackService.remove).not.toHaveBeenCalled();
    await click("feedback-delete-confirm");
    expect(feedbackService.remove).toHaveBeenCalledWith("r2");
    expect(success).toHaveBeenLastCalledWith("Report deleted");
    wrapper.unmount();
  });

  it("reads the list again when another admin deleted the report", async () => {
    vi.mocked(feedbackService.setDone).mockRejectedValue(gone);
    const { wrapper } = await mountView();
    await click("feedback-row");
    vi.mocked(feedbackService.list).mockResolvedValue({ open: 0, total: 0, reports: [] });
    await click("feedback-done");
    expect(error).toHaveBeenCalledWith("This report doesn't exist anymore.");
    expect(success).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("No open reports");
    wrapper.unmount();
  });

  it("keeps a report opened meanwhile apart from slow answers about the one before", async () => {
    const other = { ...report, id: "r3", summary: "Another one", answers: [{ question: "Did" as const, text: "Second report" }] };
    vi.mocked(feedbackService.list).mockResolvedValue({ open: 2, total: 2, reports: [report, other] });
    let failFirst!: (e: unknown) => void, finishDone!: () => void;
    vi.mocked(feedbackService.get).mockImplementation((id) => (id === "r1" ? new Promise((_, reject) => (failFirst = reject)) : Promise.resolve(other)));
    const { wrapper } = await mountView();
    const openRow = async (i: number) => {
      wrapper.findAll<HTMLElement>("[data-testid=feedback-row]")[i]!.element.click();
      await flushPromises();
    };
    await openRow(0);
    await openRow(1);
    failFirst(gone);
    await flushPromises();
    expect(el("feedback-dialog").textContent).toContain("Second report");
    expect(el("feedback-dialog").querySelector("[role=alert]")).toBeNull();

    vi.mocked(feedbackService.get).mockResolvedValue(report);
    vi.mocked(feedbackService.setDone).mockReturnValue(new Promise((resolve) => (finishDone = resolve)));
    await click("feedback-done"); // the second one
    await openRow(0);
    finishDone();
    await flushPromises();
    expect(el("feedback-dialog").textContent).toContain("Filter stays empty");
    wrapper.unmount();
  });

  it("keeps the report open when marking it fails, and can try again when a list doesn't load", async () => {
    vi.mocked(feedbackService.setDone).mockRejectedValue({ isAxiosError: true });
    vi.mocked(feedbackService.list).mockRejectedValueOnce({ isAxiosError: true });
    const { wrapper } = await mountView();
    await wrapper.get("[data-testid=error-state] button").trigger("click");
    await flushPromises();
    await click("feedback-row");
    await click("feedback-done");
    expect(error).toHaveBeenCalledTimes(1);
    expect(el("feedback-dialog")).not.toBeNull();
    wrapper.unmount();
  });
});
