import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import BoardFieldsSection from "@/components/boards/BoardFieldsSection.vue";
import { boardService, type Board, type BoardField } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { arrangeFields: vi.fn() },
}));
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ error }) }));

const DEFAULT = ["assignees", "reporter", "labels", "dueDate", "priority"];
const list = (...keys: string[]): BoardField[] => keys.map((k) => ({ key: k.replace("-", ""), isHidden: k.startsWith("-") }));
const board = (fields = list(...DEFAULT)): Board => ({
  id: "b1", name: "MKT", prefix: "MKT", isArchived: false, prefixLocked: false, permissions: ["BoardManage"], columns: [], fields,
});
const sent = () => vi.mocked(boardService.arrangeFields).mock.lastCall![1].map((f) => (f.isHidden ? "-" : "") + f.key);

describe("BoardFieldsSection (#196)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(boardService.arrangeFields).mockImplementation(async (_, fields) => board(fields.length ? fields : undefined));
  });
  const mountIt = (b = board()) => mount(BoardFieldsSection, { props: { board: b }, attachTo: document.body });
  const rows = (w: ReturnType<typeof mountIt>) => w.findAll("li").map((li) => li.attributes("data-field"));

  it("moves a field with the buttons, says where it is now and keeps the focus on it", async () => {
    const wrapper = mountIt();
    await wrapper.get("[data-testid=field-row-reporter] [data-testid=field-up]").trigger("click");
    await flushPromises();

    expect(sent()).toEqual(["reporter", "assignees", "labels", "dueDate", "priority"]);
    expect(rows(wrapper)[0]).toBe("reporter");
    expect(wrapper.get("[role=status]").text()).toBe("Reporter moved to place 1 of 5");
    // At the top its up button is off: the focus goes to down, not away.
    expect(document.activeElement).toBe(wrapper.get("[data-testid=field-row-reporter] [data-testid=field-down]").element);
    expect(wrapper.emitted("changed")).toHaveLength(1);
    wrapper.unmount();
  });

  it("hides and shows a field", async () => {
    const wrapper = mountIt();
    const toggle = wrapper.get("[data-testid=field-row-labels] [data-testid=field-show]");
    expect(toggle.attributes("aria-label")).toBe("Show Labels");
    expect(toggle.attributes("aria-checked")).toBe("true");
    await toggle.trigger("click");
    await flushPromises();
    expect(sent()).toEqual(["assignees", "reporter", "-labels", "dueDate", "priority"]);
    expect(wrapper.get("[data-testid=field-row-labels]").text()).toContain("Hidden");
    wrapper.unmount();
  });

  it("sends changes one after the other, the last one with everything in it", async () => {
    let finish!: (b: Board) => void;
    vi.mocked(boardService.arrangeFields).mockImplementationOnce(() => new Promise((r) => (finish = r)));
    const wrapper = mountIt();
    await wrapper.get("[data-testid=field-row-labels] [data-testid=field-show]").trigger("click");
    await wrapper.get("[data-testid=field-row-priority] [data-testid=field-show]").trigger("click");
    await wrapper.get("[data-testid=field-row-priority] [data-testid=field-up]").trigger("click");
    expect(boardService.arrangeFields).toHaveBeenCalledTimes(1);

    finish(board(list("assignees", "reporter", "-labels", "dueDate", "priority")));
    await flushPromises();
    expect(boardService.arrangeFields).toHaveBeenCalledTimes(2);
    expect(sent()).toEqual(["assignees", "reporter", "-labels", "-priority", "dueDate"]);
    expect(rows(wrapper)).toEqual(["assignees", "reporter", "labels", "priority", "dueDate"]);
    wrapper.unmount();
  });

  it("puts the saved list back when saving fails", async () => {
    vi.mocked(boardService.arrangeFields).mockRejectedValue(new Error("offline"));
    const wrapper = mountIt();
    await wrapper.get("[data-testid=field-row-labels] [data-testid=field-up]").trigger("click");
    await flushPromises();
    expect(error).toHaveBeenCalledTimes(1);
    expect(rows(wrapper)).toEqual(DEFAULT);
    wrapper.unmount();
  });

  it("shows what the server has when a first change arrives and the next doesn't", async () => {
    let finish!: (b: Board) => void;
    vi.mocked(boardService.arrangeFields).mockImplementationOnce(() => new Promise((r) => (finish = r))).mockRejectedValueOnce(new Error("offline"));
    const wrapper = mountIt();
    await wrapper.get("[data-testid=field-row-labels] [data-testid=field-show]").trigger("click");
    await wrapper.get("[data-testid=field-row-priority] [data-testid=field-show]").trigger("click");
    const half = board(list("assignees", "reporter", "-labels", "dueDate", "priority"));
    finish(half);
    await flushPromises();

    expect(wrapper.emitted("changed")).toEqual([[half]]);
    const on = (key: string) => wrapper.get(`[data-testid=field-row-${key}] [data-testid=field-show]`).attributes("aria-checked");
    expect([on("labels"), on("priority")]).toEqual(["false", "true"]);
    expect((wrapper.get("[data-testid=fields-reset]").element as HTMLButtonElement).disabled).toBe(false);
    wrapper.unmount();
  });

  it("resets to the default order with everything shown", async () => {
    const wrapper = mountIt(board(list("priority", "-labels", "assignees", "-dueDate", "reporter")));
    const reset = wrapper.get("[data-testid=fields-reset]");
    await reset.trigger("click");
    await flushPromises();
    expect(boardService.arrangeFields).toHaveBeenCalledExactlyOnceWith("b1", []); // no layout, rather than today's default
    expect(rows(wrapper)).toEqual(DEFAULT);
    expect((reset.element as HTMLButtonElement).disabled).toBe(true);
    wrapper.unmount();
  });
});
