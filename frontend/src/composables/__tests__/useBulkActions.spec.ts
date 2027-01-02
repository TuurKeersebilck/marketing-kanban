import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { ref } from "vue";
import { doneMessage, useBulkActions } from "@/composables/useBulkActions";
import { ticketService, type BulkResult, type Ticket } from "@/services/tickets";

vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: { changeMany: vi.fn(), moveManyBack: vi.fn() },
}));
const toast = { success: vi.fn(), successWithUndo: vi.fn(), info: vi.fn(), error: vi.fn() };
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => toast }));

const t = (id: string, columnId = "todo") => ({ id, key: `SOC-${id}`, columnId }) as Ticket;
const answer = (changed: Ticket[], unchanged = 0, skipped = 0): BulkResult => ({ changed, unchanged, skipped });
const refused = (status: number, code: string) => Object.assign(new Error("x"), { isAxiosError: true, response: { status, data: { code, message: `Said ${code}` } } });

function make(tickets: Ticket[]) {
  const boardId = ref<string | undefined>("b1");
  const changed = vi.fn();
  const reload = vi.fn();
  return { boardId, changed, reload, ...useBulkActions({ boardId, tickets: ref(tickets), changed, reload }) };
}

describe("useBulkActions (#257)", () => {
  beforeEach(() => vi.clearAllMocks());

  it("sends one request for all and shows the answer", async () => {
    const [a, b] = [t("1"), t("2")];
    vi.mocked(ticketService.changeMany).mockResolvedValue(answer([a, b]));
    const bulk = make([a, b]);
    await bulk.run({ action: "Assign", userId: "bob" }, "Bob", [a, b]);
    expect(ticketService.changeMany).toHaveBeenCalledExactlyOnceWith("b1", ["1", "2"], { action: "Assign", userId: "bob" });
    expect(bulk.changed).toHaveBeenCalledWith([a, b]);
    expect(toast.success).toHaveBeenCalledWith("Bob assigned to 2 tickets", undefined);
    expect(bulk.reload).not.toHaveBeenCalled();
  });

  it("one at a time", async () => {
    let finish!: (r: BulkResult) => void;
    vi.mocked(ticketService.changeMany).mockReturnValue(new Promise((r) => (finish = r)));
    const bulk = make([t("1")]);
    void bulk.run({ action: "Archive" }, "", [t("1")]);
    expect(bulk.busy.value).toBe(true);
    await bulk.run({ action: "Archive" }, "", [t("1")]);
    expect(ticketService.changeMany).toHaveBeenCalledOnce();
    finish(answer([t("1")]));
    await flushPromises();
    expect(bulk.busy.value).toBe(false);
  });

  it("undoes a move with the places they had, only of what moved", async () => {
    const [a, b, c, d, e] = [t("1"), t("2"), t("3"), t("4"), t("5", "doing")];
    vi.mocked(ticketService.changeMany).mockResolvedValue(answer([a, b, e], 0, 1));
    vi.mocked(ticketService.moveManyBack).mockResolvedValue(answer([a, b], 0, 1));
    const bulk = make([a, b, c, d, e]);
    await bulk.run({ action: "Move", columnId: "done" }, "Done", [a, b, d, e]);
    const [message, undo, skipped] = toast.successWithUndo.mock.calls[0]!;
    expect([message, skipped]).toEqual(["3 tickets moved to Done", "1 skipped: archived or deleted in the meantime."]);
    expect(bulk.reload).toHaveBeenCalledOnce();

    undo();
    await flushPromises();
    expect(ticketService.moveManyBack).toHaveBeenCalledWith("b1", "done", [
      { ticketId: "1", columnId: "todo", beforeId: null, afterId: "2" },
      { ticketId: "2", columnId: "todo", beforeId: "1", afterId: "3" },
      { ticketId: "5", columnId: "doing", beforeId: null, afterId: null },
    ]);
    expect(toast.success).toHaveBeenCalledWith("Move undone: 2 tickets are back", "1 not put back: moved, archived or deleted in the meantime.");
  });

  it("undoes archiving, and says so when somebody was first", async () => {
    vi.mocked(ticketService.changeMany).mockResolvedValueOnce(answer([t("1")])).mockResolvedValueOnce(answer([], 1));
    const bulk = make([t("1"), t("2")]);
    await bulk.run({ action: "Archive" }, "", [t("1"), t("2")]);
    expect(toast.successWithUndo.mock.calls[0]![0]).toBe("SOC-1 archived");
    toast.successWithUndo.mock.calls[0]![1]();
    await flushPromises();
    expect(ticketService.changeMany).toHaveBeenLastCalledWith("b1", ["1"], { action: "Restore" });
    expect(toast.info).toHaveBeenCalledWith("Nothing to undo", "They are back already.");
  });

  it("says when nothing changed", async () => {
    const bulk = make([t("1")]);
    vi.mocked(ticketService.changeMany).mockResolvedValueOnce(answer([], 1));
    await bulk.run({ action: "SetPriority", priority: "High" }, "", [t("1")]);
    expect(toast.info).toHaveBeenLastCalledWith("Nothing to change: they are like that already.", undefined);
    vi.mocked(ticketService.changeMany).mockResolvedValueOnce(answer([], 0, 1));
    await bulk.run({ action: "SetPriority", priority: "High" }, "", [t("1")]);
    expect(toast.info).toHaveBeenLastCalledWith("Nothing changed.", "1 skipped: archived or deleted in the meantime.");
    expect(bulk.reload).toHaveBeenCalledOnce();
    expect(bulk.changed).not.toHaveBeenCalled();
  });

  it("shows a refusal, reloads when this page was behind, and can go on", async () => {
    const bulk = make([t("1")]);
    vi.mocked(ticketService.changeMany).mockRejectedValueOnce(refused(400, "ASSIGNEE_NOT_ALLOWED"));
    await bulk.run({ action: "Assign", userId: "x" }, "X", [t("1")]);
    expect(toast.error).toHaveBeenCalledWith("Said ASSIGNEE_NOT_ALLOWED");
    expect(bulk.reload).not.toHaveBeenCalled();
    vi.mocked(ticketService.changeMany).mockRejectedValueOnce(refused(404, "COLUMN_NOT_FOUND"));
    await bulk.run({ action: "Move", columnId: "x" }, "X", [t("1")]);
    expect(bulk.reload).toHaveBeenCalledOnce();
    expect(bulk.busy.value).toBe(false);
  });

  it("an answer for a board that is no longer open changes nothing on this one", async () => {
    const bulk = make([t("1")]);
    vi.mocked(ticketService.changeMany).mockImplementation(async () => {
      bulk.boardId.value = "b2";
      return answer([t("1")], 0, 1);
    });
    await bulk.run({ action: "Archive" }, "", [t("1")]);
    expect(bulk.changed).not.toHaveBeenCalled();
    expect(bulk.reload).not.toHaveBeenCalled();
    expect(toast.successWithUndo).toHaveBeenCalledOnce(); // Undo still works: it knows its board
  });

  it("has a message for each", () => {
    const two = [t("1"), t("2")];
    expect(doneMessage({ action: "Unassign", userId: "b" }, two, "Bob")).toBe("Bob unassigned from 2 tickets");
    expect(doneMessage({ action: "AddLabel", labelId: "l" }, [t("1")], "Print")).toBe("Print added to SOC-1");
    expect(doneMessage({ action: "RemoveLabel", labelId: "l" }, two, "Print")).toBe("Print removed from 2 tickets");
    expect(doneMessage({ action: "SetPriority", priority: "High" }, two, "")).toBe("Priority of 2 tickets set to High");
    expect(doneMessage({ action: "SetPriority", priority: null }, two, "")).toBe("Priority removed from 2 tickets");
    expect(doneMessage({ action: "SetDueDate", dueDate: "2027-02-01" }, two, "")).toMatch(/^Due date of 2 tickets set to .*1/);
    expect(doneMessage({ action: "SetDueDate", dueDate: null }, two, "")).toBe("Due date removed from 2 tickets");
  });
});
