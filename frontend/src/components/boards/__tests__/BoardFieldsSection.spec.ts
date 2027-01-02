import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import BoardFieldsSection from "@/components/boards/BoardFieldsSection.vue";
import { boardService, customFieldService, type Board, type BoardField } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { arrangeFields: vi.fn(), get: vi.fn() },
  customFieldService: { add: vi.fn(), change: vi.fn(), usage: vi.fn(), remove: vi.fn() },
}));
const error = vi.fn();
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ error, success }) }));

const DEFAULT = ["assignees", "reporter", "labels", "dueDate", "priority"];
const list = (...keys: string[]): BoardField[] => keys.map((k) => ({ key: k.replace("-", ""), isHidden: k.startsWith("-") }));
const board = (fields = list(...DEFAULT)): Board => ({
  id: "b1", name: "MKT", subtitle: null, prefix: "MKT", isArchived: false, prefixLocked: false, permissions: ["BoardManage"], columns: [], fields,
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

  const own = (key: string, name: string): BoardField => ({ key, isHidden: false, name, type: "Number", options: null });

  it("shows the board's own fields with their type, and resets them to the order they were added in", async () => {
    const [a, b] = [own("f1", "Budget"), own("f2", "Reach")];
    const wrapper = mountIt(board([b, ...list("priority", "assignees", "reporter", "labels", "dueDate"), a]));
    expect(wrapper.get("[data-testid=field-row-f1]").text()).toContain("BudgetNumber");
    expect(wrapper.findAll("[data-testid=field-edit]").map((e) => e.attributes("aria-label"))).toEqual(["Edit Reach", "Edit Budget"]);
    vi.mocked(boardService.arrangeFields).mockResolvedValue(board([...list(...DEFAULT), a, b])); // as they were added
    await wrapper.get("[data-testid=fields-reset]").trigger("click");
    await flushPromises();
    expect(boardService.arrangeFields).toHaveBeenCalledExactlyOnceWith("b1", []);
    expect(rows(wrapper)).toEqual([...DEFAULT, "f1", "f2"]);
    wrapper.unmount();
  });

  it("says how many tickets lose something before deleting one", async () => {
    let answer!: (u: { tickets: number; options: [] }) => void;
    vi.mocked(customFieldService.usage).mockReturnValue(new Promise((r) => (answer = r)));
    vi.mocked(customFieldService.remove).mockResolvedValue(board());
    const wrapper = mountIt(board([...list(...DEFAULT), own("f1", "Budget")]));
    await wrapper.get("[data-testid=field-edit]").trigger("click");
    await flushPromises();
    document.querySelector<HTMLElement>("[data-testid=field-delete]")!.click();
    await flushPromises();
    const confirm = () => document.querySelector<HTMLButtonElement>("[data-testid=field-delete-confirm]")!;
    expect(confirm().disabled).toBe(true); // not before it is known

    answer({ tickets: 12, options: [] });
    await flushPromises();
    expect(document.querySelector("[data-testid=field-delete-text]")!.textContent).toContain("12 tickets have something in it. That is deleted too. A Board Admin can restore it for 30 days");
    confirm().click();
    await flushPromises();
    expect(customFieldService.remove).toHaveBeenCalledWith("b1", "f1");
    expect(wrapper.emitted("changed")).toHaveLength(1);
    expect(success).toHaveBeenCalledWith("Field Budget deleted");
    wrapper.unmount();
  });

  it("reads the board again when someone else changed the fields meanwhile", async () => {
    const fresh = board([...list(...DEFAULT), own("f2", "Reach")]);
    vi.mocked(boardService.get).mockResolvedValue(fresh);
    vi.mocked(boardService.arrangeFields).mockRejectedValue({
      isAxiosError: true, response: { status: 400, data: { code: "FIELDS_CHANGED", message: "Someone else changed the fields." } },
    });
    const wrapper = mountIt(board([...list(...DEFAULT), own("f1", "Budget")]));
    await wrapper.get("[data-testid=field-row-labels] [data-testid=field-show]").trigger("click");
    await flushPromises();
    expect(error).toHaveBeenCalledWith("Someone else changed the fields.");
    expect(wrapper.emitted("changed")).toEqual([[fresh]]);
    wrapper.unmount();
  });

  it("stops at 20 of its own", () => {
    const wrapper = mountIt(board([...list(...DEFAULT), ...Array.from({ length: 20 }, (_, i) => own(`f${i}`, `F${i}`))]));
    expect((wrapper.get("[data-testid=field-add]").element as HTMLButtonElement).disabled).toBe(true);
    expect(wrapper.text()).toContain("A board can have 20 fields of its own.");
    wrapper.unmount();
  });
});
