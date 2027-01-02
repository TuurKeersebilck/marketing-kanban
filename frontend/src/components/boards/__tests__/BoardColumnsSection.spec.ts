import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import BoardColumnsSection from "@/components/boards/BoardColumnsSection.vue";
import { columnService, type Board, type Column } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  columnService: { add: vi.fn(), update: vi.fn(), move: vi.fn(), remove: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const col = (id: string, name: string, category: Column["category"], position: string): Column => ({ id, name, category, position });
const board: Board = {
  id: "b1", name: "Social", subtitle: null, prefix: "SOC", isArchived: false, prefixLocked: false, fields: [], permissions: ["BoardManage"],
  columns: [
    col("bl", "Backlog", "Backlog", "a0"),
    col("todo", "To Do", "Unstarted", "a1"),
    col("doing", "In Progress", "Started", "a2"),
    col("done", "Done", "Done", "a3"),
  ],
};

function mountSection(b: Board = board) {
  // Like the settings page: every answer becomes the new board.
  const wrapper: ReturnType<typeof mount<typeof BoardColumnsSection>> = mount(BoardColumnsSection, {
    props: { board: b, onChanged: (next: Board) => wrapper.setProps({ board: next }) },
    attachTo: document.body,
  });
  return wrapper;
}
const inBody = (selector: string) => document.querySelector<HTMLElement>(selector);

describe("BoardColumnsSection", () => {
  beforeEach(() => vi.clearAllMocks());

  it("shows the Backlog column as fixed and the others with their controls", () => {
    const wrapper = mountSection();
    expect(wrapper.get("[data-testid=column-row-backlog]").text()).toContain("Backlog");
    expect(wrapper.find("[data-testid=column-row-backlog] [data-testid=column-delete]").exists()).toBe(false);
    expect(wrapper.findAll("[data-testid=column-delete]")).toHaveLength(3);
    expect(wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-up]").attributes("disabled")).toBeDefined();
    wrapper.unmount();
  });

  it("moves up after the column two above, or first, and down after the next one", async () => {
    vi.mocked(columnService.move).mockResolvedValue(board);
    const wrapper = mountSection();

    await wrapper.get("[data-testid='column-row-Done'] [data-testid=column-up]").trigger("click");
    await wrapper.get("[data-testid='column-row-In Progress'] [data-testid=column-up]").trigger("click");
    await wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-down]").trigger("click");
    await flushPromises();

    expect(vi.mocked(columnService.move).mock.calls).toEqual([
      ["b1", "done", "todo"],
      ["b1", "doing", null],
      ["b1", "todo", "doing"],
    ]);
    wrapper.unmount();
  });

  it("works out each move from the order it has when the request goes", async () => {
    // A, B, C: "down" on A twice must end with A last.
    const abc: Board = { ...board, columns: [board.columns[0]!, col("a", "A", "Started", "a1"), col("b", "B", "Started", "a2"), col("c", "C", "Done", "a3")] };
    vi.mocked(columnService.move)
      .mockResolvedValueOnce({ ...abc, columns: [abc.columns[0]!, col("b", "B", "Started", "a2"), col("a", "A", "Started", "a2V"), col("c", "C", "Done", "a3")] })
      .mockResolvedValueOnce(abc);
    const wrapper = mountSection(abc);

    const down = wrapper.get("[data-testid=column-row-A] [data-testid=column-down]");
    await down.trigger("click");
    await down.trigger("click");
    await flushPromises();

    expect(vi.mocked(columnService.move).mock.calls).toEqual([["b1", "a", "b"], ["b1", "a", "c"]]);
    wrapper.unmount();
  });

  it("a queued rename sends the category chosen meanwhile, not the old one", async () => {
    let resolveCategory!: (b: Board) => void;
    vi.mocked(columnService.update)
      .mockReturnValueOnce(new Promise((r) => (resolveCategory = r)))
      .mockResolvedValueOnce(board);
    const wrapper = mountSection();
    const vm = wrapper.vm as unknown as { recategorise: (c: Column, v: unknown) => Promise<void> };
    void vm.recategorise(board.columns[1]!, "Started");
    const input = wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-name]");
    await input.setValue("Ready");
    await flushPromises();
    await input.trigger("blur");

    resolveCategory({ ...board, columns: board.columns.map((c) => (c.id === "todo" ? { ...c, category: "Started" } : c)) });
    await flushPromises();

    expect(columnService.update).toHaveBeenLastCalledWith("b1", "todo", "Ready", "Started");
    wrapper.unmount();
  });

  it("puts the saved name back when the field is left empty", async () => {
    const wrapper = mountSection();
    const input = wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-name]");
    await input.setValue("");
    await flushPromises();
    await input.trigger("blur");
    await flushPromises();

    expect((input.element as HTMLInputElement).value).toBe("To Do");
    expect(columnService.update).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("sends one request at a time, in order", async () => {
    let resolveFirst!: (b: Board) => void;
    vi.mocked(columnService.move)
      .mockReturnValueOnce(new Promise((r) => (resolveFirst = r)))
      .mockResolvedValueOnce(board);
    const wrapper = mountSection();

    await wrapper.get("[data-testid='column-row-Done'] [data-testid=column-up]").trigger("click");
    await wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-down]").trigger("click");
    await flushPromises();
    expect(columnService.move).toHaveBeenCalledTimes(1);

    resolveFirst(board);
    await flushPromises();
    expect(columnService.move).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it("deletes only after confirming, and shows the server's refusal", async () => {
    vi.mocked(columnService.remove).mockRejectedValue({
      isAxiosError: true,
      response: { status: 409, data: { code: "LAST_DONE_COLUMN", message: "A board needs at least one Done column." } },
    });
    const wrapper = mountSection();

    await wrapper.get("[data-testid='column-row-Done'] [data-testid=column-delete]").trigger("click");
    await flushPromises();
    expect(columnService.remove).not.toHaveBeenCalled();
    inBody("[data-testid=confirm-delete-column]")!.click();
    await flushPromises();

    expect(columnService.remove).toHaveBeenCalledWith("b1", "done");
    expect(error).toHaveBeenCalledWith("A board needs at least one Done column.");
    wrapper.unmount();
  });

  it("keeps a name typed while a rename is on its way", async () => {
    let resolve!: (b: Board) => void;
    vi.mocked(columnService.update).mockReturnValueOnce(new Promise((r) => (resolve = r)));
    const wrapper = mountSection();
    const input = wrapper.get("[data-testid='column-row-To Do'] [data-testid=column-name]");

    await input.setValue("Ready");
    await flushPromises();
    await input.trigger("blur");
    await input.setValue("Ready to start");
    await flushPromises();
    resolve({ ...board, columns: board.columns.map((c) => (c.id === "todo" ? { ...c, name: "Ready" } : c)) });
    await flushPromises();

    expect(columnService.update).toHaveBeenCalledWith("b1", "todo", "Ready", "Unstarted");
    expect((input.element as HTMLInputElement).value).toBe("Ready to start");
    wrapper.unmount();
  });

  it("adds a column and clears the field", async () => {
    vi.mocked(columnService.add).mockResolvedValue({ ...board, columns: [...board.columns, col("new", "Blocked", "Started", "a4")] });
    const wrapper = mountSection();

    await wrapper.get("[data-testid=new-column-name]").setValue("Blocked");
    await flushPromises();
    await wrapper.get("[data-testid=add-column-form]").trigger("submit");
    await flushPromises();

    expect(columnService.add).toHaveBeenCalledWith("b1", "Blocked", "Started");
    expect((wrapper.get("[data-testid=new-column-name]").element as HTMLInputElement).value).toBe("");
    expect(wrapper.find("[data-testid=column-row-Blocked]").exists()).toBe(true);
    wrapper.unmount();
  });
});
