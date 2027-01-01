import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { useDueDateMoves } from "@/composables/useDueDateMoves";
import { queryClient } from "@/lib/queryClient";
import { boardOverviewQuery } from "@/services/boards";
import { myTasksQuery } from "@/services/myTasks";
import { ticketService, type Ticket } from "@/services/tickets";

vi.mock("@/services/tickets", async (orig) => ({ ...(await orig<typeof import("@/services/tickets")>()), ticketService: { moveDueDate: vi.fn() } }));
const toast = { success: vi.fn(), error: vi.fn(), successWithUndo: vi.fn(), dismiss: vi.fn() };
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => toast }));

const ticket = { id: "t1", boardId: "b1", key: "SOC-001", dueDate: "2027-01-05" } as Ticket;
const other = { id: "t2", boardId: "b1", key: "SOC-002", dueDate: null } as Ticket;
const days = (tickets: Ticket[]) => tickets.map((t) => t.dueDate);
const refusal = (status: number) => ({ isAxiosError: true, response: { status, data: { code: "DUE_DATE_CHANGED", message: "Someone changed it" } } });

describe("useDueDateMoves (#256)", () => {
  const page = { changed: vi.fn(), reload: vi.fn() };
  const save = vi.mocked(ticketService.moveDueDate);
  beforeEach(() => vi.resetAllMocks());

  it("shows the ticket on its new day at once, and then what the server has", async () => {
    let answer!: (t: Ticket) => void;
    save.mockReturnValue(new Promise((r) => (answer = r)));
    const moves = useDueDateMoves(page);
    void moves.move(ticket, "2027-01-05", "2027-01-15");
    expect(days(moves.withMoves([ticket, other]))).toEqual(["2027-01-15", null]);
    expect(page.changed).not.toHaveBeenCalled();

    void moves.move(ticket, "2027-01-05", "2027-01-20"); // while it is being saved
    expect(save.mock.calls).toEqual([["b1", "t1", "2027-01-05", "2027-01-15"]]);

    const saved = { ...ticket, dueDate: "2027-01-15" };
    answer(saved);
    await flushPromises();
    expect(page.changed).toHaveBeenCalledWith(saved);
    expect(days(moves.withMoves([ticket]))).toEqual(["2027-01-05"]); // from here on the page's own list counts
    expect(toast.successWithUndo.mock.calls[0]![0]).toMatch(/^SOC-001 moved to .*15/);
  });

  it("Undo asks for the way back, from the day it was dropped on", async () => {
    save.mockImplementation(async (_b, _t, _from, to) => ({ ...ticket, dueDate: to }));
    await useDueDateMoves(page).move(ticket, "2027-01-05", "2027-01-15");
    toast.successWithUndo.mock.calls[0]![1]();
    await flushPromises();
    expect(save.mock.calls[1]).toEqual(["b1", "t1", "2027-01-15", "2027-01-05"]);
    expect(page.changed).toHaveBeenLastCalledWith({ ...ticket, dueDate: "2027-01-05" });
    expect(toast.success.mock.calls[0]![0]).toMatch(/^SOC-001 is back on/);
    expect(toast.successWithUndo).toHaveBeenCalledTimes(1); // no Undo of the Undo
  });

  it("moving it again takes the Undo of the first move away: it would be refused", async () => {
    save.mockImplementation(async (_b, _t, _from, to) => ({ ...ticket, dueDate: to }));
    toast.successWithUndo.mockReturnValueOnce(7).mockReturnValueOnce(8);
    const moves = useDueDateMoves(page);
    await moves.move(ticket, "2027-01-05", "2027-01-15");
    expect(toast.dismiss).not.toHaveBeenCalled();
    await useDueDateMoves(page).move({ ...ticket, dueDate: "2027-01-15" }, "2027-01-15", "2027-01-20"); // also from the other calendar
    expect(toast.dismiss.mock.calls).toEqual([[7]]);
    await moves.move(other, "2027-01-05", "2027-01-15");
    expect(toast.dismiss).toHaveBeenCalledTimes(1); // another ticket keeps its own
  });

  it("says it when the filters hide the ticket on its new day", async () => {
    save.mockImplementation(async (_b, _t, _from, to) => ({ ...ticket, dueDate: to }));
    await useDueDateMoves({ ...page, hides: (t) => t.dueDate === "2027-01-15" }).move(ticket, "2027-01-05", "2027-01-15");
    expect(toast.successWithUndo.mock.lastCall![0]).toMatch(/^SOC-001 moved to .*15.*\. Your filters hide it\.$/);
    await useDueDateMoves({ ...page, hides: () => false }).move(ticket, "2027-01-05", "2027-01-15");
    expect(toast.successWithUndo.mock.lastCall![0]).not.toContain("filters");
  });

  it("other pages with due dates read again too: My tasks and Home", async () => {
    save.mockImplementation(async (_b, _t, _from, to) => ({ ...ticket, dueDate: to }));
    for (const q of [myTasksQuery, boardOverviewQuery]) queryClient.setQueryData(q.queryKey, {} as never);
    await useDueDateMoves(page).move(ticket, "2027-01-05", "2027-01-15");
    for (const q of [myTasksQuery, boardOverviewQuery]) expect(queryClient.getQueryState(q.queryKey)!.isInvalidated, q.queryKey.join()).toBe(true);
  });

  it.each([[409, true], [404, true], [403, true], [500, false]])("a refusal (%i) puts it back and says why", async (status, reloads) => {
    save.mockRejectedValue(refusal(status));
    const moves = useDueDateMoves(page);
    await moves.move(ticket, "2027-01-05", "2027-01-15");
    expect(days(moves.withMoves([ticket]))).toEqual(["2027-01-05"]);
    expect(moves.moving.value.size).toBe(0);
    expect(toast.error).toHaveBeenCalledTimes(1);
    expect(toast.successWithUndo).not.toHaveBeenCalled();
    expect(page.reload).toHaveBeenCalledTimes(reloads ? 1 : 0);
  });
});
