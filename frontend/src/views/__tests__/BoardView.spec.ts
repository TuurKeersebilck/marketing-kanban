import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { ref } from "vue";
import { createMemoryHistory, createRouter } from "vue-router";
import BoardView from "@/views/BoardView.vue";
import { boardService, columnService, type Board, type BoardPermission, type Column } from "@/services/boards";
import { recurringService } from "@/services/recurring";
import { ticketService, type Ticket } from "@/services/tickets";
import { activityService } from "@/services/activity";
import { queryClient } from "@/lib/queryClient";
import { keepBoard, keptBoard } from "@/lib/keptBoard";
import { useBoardSearch } from "@/composables/useBoardSearch";
import { useLiveBoard } from "@/composables/useLiveBoard";
import { useAuthStore } from "@/stores/auth";

// The board itself comes from useBoard; everything around it is mocked so only the view runs.
const current = ref<Board | null>(null);
const apply = vi.fn((b: Board) => (current.value = b));
vi.mock("@/composables/useBoard", () => ({
  useBoard: () => ({
    board: current,
    loading: ref(false),
    notFound: ref(false),
    error: ref(null),
    load: vi.fn(),
    apply,
    can: (p: BoardPermission) => current.value?.permissions.includes(p) ?? false,
    title: ref("Social"),
  }),
}));
vi.mock("@/composables/useLiveBoard", async (orig) => ({
  ...(await orig<typeof import("@/composables/useLiveBoard")>()),
  useLiveBoard: vi.fn(),
}));
vi.mock("@/composables/useBoardSearch", () => ({ useBoardSearch: vi.fn(() => ref(null)) }));
vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  columnService: { add: vi.fn(), update: vi.fn(), move: vi.fn(), remove: vi.fn() },
}));
vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: { list: vi.fn(), assignable: vi.fn(), move: vi.fn(), archive: vi.fn(), restore: vi.fn(), duplicate: vi.fn(), moveDueDate: vi.fn(), changeMany: vi.fn(), moveManyBack: vi.fn() },
}));
vi.mock("@/services/activity", async (orig) => {
  const real = await orig<typeof import("@/services/activity")>();
  real.activityService.list = vi.fn().mockResolvedValue([]);
  real.activityService.people = vi.fn().mockResolvedValue([]);
  return real;
});
vi.mock("@/services/recurring", async (orig) => ({
  ...(await orig<typeof import("@/services/recurring")>()),
  recurringService: { list: vi.fn().mockResolvedValue([]) },
}));
vi.mock("@/services/labels", async (orig) => ({
  ...(await orig<typeof import("@/services/labels")>()),
  labelService: { list: vi.fn().mockResolvedValue([]) },
}));
// They share one board ref: a page left mounted would keep reacting to the next test.
enableAutoUnmount(afterEach);
const success = vi.fn();
const error = vi.fn();
const successWithUndo = vi.fn();
const successWithOpen = vi.fn();
const info = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error, info, successWithUndo, successWithOpen, dismiss: vi.fn() }) }));

const col = (id: string, name: string, category: Column["category"], position: string): Column => ({ id, name, category, position });
const makeBoard = (permissions: BoardPermission[]): Board => ({
  id: "b1", name: "Social", subtitle: null, prefix: "SOC", isArchived: false, fields: [], prefixLocked: true, permissions,
  columns: [col("bl", "Backlog", "Backlog", "a0"), col("todo", "To Do", "Unstarted", "a1"), col("done", "Done", "Done", "a2")],
});
const ticket = { id: "t1", boardId: "b1", columnId: "todo", number: 1, key: "SOC-001", title: "Launch", position: "a0", assignees: [], labels: [] } as unknown as Ticket;

const member: BoardPermission[] = ["BoardView", "TicketCreate", "TicketEdit", "TicketDelete"];
const admin: BoardPermission[] = [...member, "BoardManage", "BoardManageMembers"];

async function mountView(permissions: BoardPermission[], isArchived = false) {
  current.value = { ...makeBoard(permissions), isArchived };
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: "/", component: { template: "<div />" } },
      { path: "/b/:prefix/:ticketKey(SOC-\\d+)?", name: "board", component: BoardView },
      { path: "/b/:prefix/backlog/:ticketKey?", name: "board-backlog", component: BoardView },
      { path: "/b/:prefix/calendar/:ticketKey?", name: "board-calendar", component: BoardView },
      { path: "/b/:prefix/archived/:ticketKey?", name: "board-archived", component: BoardView },
      { path: "/b/:prefix/recurring", name: "board-recurring", component: BoardView },
      { path: "/b/:prefix/activity/:ticketKey?", name: "board-activity", component: BoardView },
      { path: "/b/:prefix/settings", component: { template: "<div />" } },
    ],
  });
  await router.push("/b/SOC");
  const wrapper = mount(BoardView, {
    global: { plugins: [router], stubs: { TicketPanel: true, RecurringDialog: true, BoardFilterBar: true } },
    attachTo: document.body,
  });
  await flushPromises();
  return wrapper;
}
const inBody = (selector: string) => document.querySelector<HTMLElement>(selector);

describe("BoardView: the line under the title (#291)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.mocked(ticketService.list).mockResolvedValue([]);
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
  });

  it("shows the board's subtitle as text with its address as a link, and nothing without one", async () => {
    const wrapper = await mountView(member);
    expect(wrapper.find("[data-testid=board-subtitle]").exists()).toBe(false);
    current.value = { ...current.value!, subtitle: "The <b>plan</b>: https://example.com/plan." };
    await flushPromises();
    const line = wrapper.get("[data-testid=board-subtitle]");
    expect(line.text()).toBe("The <b>plan</b>: example.com/plan.");
    const link = line.get("a");
    expect([link.attributes("href"), link.attributes("target"), link.attributes("rel")]).toEqual(["https://example.com/plan", "_blank", "noopener noreferrer"]);
  });
});

/** Reka menus open on pointerdown in a real browser; happy-dom needs the keyboard path. */
async function openMenu(wrapper: Awaited<ReturnType<typeof mountView>>, column: string) {
  await wrapper.get(`[data-testid='column-${column}'] [data-testid=column-menu]`).trigger("keydown", { key: "Enter" });
  await flushPromises();
}

describe("BoardView: managing columns from the board (#91)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    localStorage.clear();
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.list).mockResolvedValue([ticket]);
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
  });

  it("asks its search again when a comment is added, edited or deleted (#259)", async () => {
    const card = (over: object = {}, comments = 0) => ({ ...ticket, version: 1, updatedAt: "2026-12-31T10:00:00Z", badges: { comments }, ...over }) as unknown as Ticket;
    vi.mocked(ticketService.list).mockResolvedValue([card()]);
    const wrapper = await mountView(member);
    Object.assign(wrapper.findComponent({ name: "TicketPanel" }).vm, { remoteChanged: vi.fn() }); // the stub doesn't have it
    const { ticketChanged } = vi.mocked(useLiveBoard).mock.calls.at(-1)![1];
    const live = vi.mocked(useLiveBoard).mock.calls.at(-1)![1];
    const revision = vi.mocked(useBoardSearch).mock.calls.at(-1)![2];
    ticketChanged(card()); // nobody searches: nothing to ask
    expect(revision.value).toBe("");
    await wrapper.vm.$router.push("/b/SOC?q=invoice");
    await flushPromises();

    const seen = [revision.value];
    for (const [what, change] of [["added", card({}, 1)], ["edited", card({}, 1)], ["deleted", card()], ["description", card({ version: 2 })]] as const) {
      ticketChanged(change);
      await flushPromises();
      expect(seen, what).not.toContain(revision.value);
      seen.push(revision.value);
    }
    ticketChanged(card({ updatedAt: "2026-12-31T09:00:00Z" })); // an old one that comes late
    await flushPromises();
    expect(revision.value).toBe(seen.at(-1));

    // What was missed: the list that comes looks the same after an edited comment.
    vi.mocked(ticketService.list).mockResolvedValue([card({ version: 2 })]);
    for (const [what, catchUp] of [["reconnected", () => live.reconnected()], ["back on the tab", () => document.dispatchEvent(new Event("visibilitychange"))]] as const) {
      catchUp();
      await flushPromises();
      expect(seen, what).not.toContain(revision.value);
      seen.push(revision.value);
    }
  });

  it("shows Activity to Board Admins only, without a tab but with a way back to Board settings (#231, #287)", async () => {
    const wrapper = await mountView(admin);
    expect(wrapper.find("[data-testid=tab-activity]").exists()).toBe(false);
    await wrapper.vm.$router.push("/b/SOC/activity");
    await flushPromises();
    expect(wrapper.get("[data-testid=activity]").text()).toContain("Nothing happened yet");
    expect(wrapper.find("[aria-label='Board views'] [aria-current]").exists()).toBe(false);
    expect(wrapper.get("[data-testid=activity-back]").attributes("href")).toBe("/b/SOC/settings");
    wrapper.unmount();

    const other = await mountView(member);
    vi.mocked(activityService.list).mockClear();
    await other.vm.$router.push("/b/SOC/activity");
    await flushPromises();
    expect(other.get("[data-testid=activity-not-allowed]").text()).toContain("Only for Board Admins");
    expect(activityService.list).not.toHaveBeenCalled();
    other.unmount();
  });

  it("opens a ticket over Activity, and closing it goes back there with the same filters (#232)", async () => {
    const wrapper = await mountView(admin);
    await wrapper.vm.$router.push("/b/SOC/activity/SOC-001?kind=Files");
    await flushPromises();
    expect(wrapper.find("[data-testid=activity]").exists()).toBe(true);
    const panel = wrapper.getComponent({ name: "TicketPanel" });
    expect(panel.props("number")).toBe(1);
    panel.vm.$emit("close");
    await flushPromises();
    expect(wrapper.vm.$route.fullPath).toBe("/b/SOC/activity?kind=Files");
    wrapper.unmount();
  });

  it.each(["recurring", "activity"])("stays on the %s tab when the board gets another prefix", async (tab) => {
    const get = vi.spyOn(boardService, "get").mockResolvedValue({ ...makeBoard(admin), prefix: "NEW" });
    const wrapper = await mountView(admin);
    await wrapper.vm.$router.push(`/b/SOC/${tab}`);
    await flushPromises();

    vi.mocked(useLiveBoard).mock.calls[0]![1].boardChanged();
    await flushPromises();
    expect(wrapper.vm.$route.path).toBe(`/b/NEW/${tab}`);
    get.mockRestore();
  });

  it("reads the recurring tickets again when the board changed elsewhere (#231)", async () => {
    const wrapper = await mountView(member);
    await wrapper.vm.$router.push("/b/SOC/recurring");
    await flushPromises();
    vi.mocked(recurringService.list).mockClear();

    vi.mocked(useLiveBoard).mock.calls.at(-1)![1].boardChanged();
    await flushPromises();
    expect(recurringService.list).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it("asks who can be assigned again when the board changed elsewhere, such as a new member (#219)", async () => {
    const wrapper = await mountView(member);
    expect(ticketService.assignable).toHaveBeenCalledTimes(1);

    vi.mocked(useLiveBoard).mock.calls.at(-1)![1].boardChanged();
    await flushPromises();
    expect(ticketService.assignable).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it("doesn't show empty columns while the tickets of a board opened for the first time load (#181)", async () => {
    let answer!: (t: Ticket[]) => void;
    vi.mocked(ticketService.list).mockReturnValue(new Promise((r) => (answer = r)));
    const wrapper = await mountView(member);

    expect(wrapper.text()).not.toContain("No tickets");
    expect(wrapper.find("[data-testid=loading-state]").exists()).toBe(true);
    answer([ticket]);
    await flushPromises();
    expect(wrapper.text()).toContain("Launch");
    expect(keptBoard("b1")?.tickets).toHaveLength(1);
  });

  it("shows a board opened before with its last tickets at once, then the fresh ones (#181)", async () => {
    keepBoard({ board: makeBoard(member), tickets: [ticket], labels: [], assignable: [] });
    let answer!: (t: Ticket[]) => void;
    vi.mocked(ticketService.list).mockReturnValue(new Promise((r) => (answer = r)));
    const wrapper = await mountView(member);

    expect(wrapper.find("[data-testid=loading-state]").exists()).toBe(false);
    expect(wrapper.text()).toContain("Launch");
    answer([{ ...ticket, title: "Relaunch" }]);
    await flushPromises();
    expect(wrapper.text()).toContain("Relaunch");
  });

  it("links to the settings of an archived board only for who may delete it there", async () => {
    // What the API gives for an archived board: a Workspace Admin, and everyone else on it.
    expect((await mountView(["BoardView", "BoardArchive", "BoardDelete"], true)).find("[data-testid=board-settings-link]").exists()).toBe(true);
    expect((await mountView(["BoardView"], true)).find("[data-testid=board-settings-link]").exists()).toBe(false);
  });

  it("shows no column menu and no add slot to a Board Member", async () => {
    const wrapper = await mountView(member);

    expect(wrapper.findAll("[data-testid=column-title]").map((t) => t.text())).toEqual(["To Do", "Done"]);
    expect(wrapper.find("[data-testid=column-menu]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=board-add-column]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("shows no column menu in the assignee grouping either", async () => {
    localStorage.setItem("mk.groupBy.ann.b1", "assignee");
    const wrapper = await mountView(member);

    expect(wrapper.find("[data-testid=board-lanes]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=column-menu]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("gives a Board Admin a menu on each column and the add slot", async () => {
    const wrapper = await mountView(admin);

    expect(wrapper.findAll("[data-testid=column-menu]")).toHaveLength(2);
    expect(wrapper.find("[data-testid=board-add-column]").exists()).toBe(true);
    wrapper.unmount();
  });

  it("adds a column from the slot at the end of the board and keeps the box open", async () => {
    vi.mocked(columnService.add).mockImplementation(async () => ({
      ...makeBoard(admin),
      columns: [...makeBoard(admin).columns, col("blocked", "Blocked", "Started", "a3")],
    }));
    const wrapper = await mountView(admin);

    await wrapper.get("[data-testid=board-add-column]").trigger("click");
    await wrapper.get("[data-testid=board-new-column-name]").setValue("Blocked");
    await wrapper.get("[data-testid=board-add-column-form]").trigger("submit");
    await flushPromises();

    expect(columnService.add).toHaveBeenCalledWith("b1", "Blocked", "Started");
    expect(wrapper.findAll("[data-testid=column-title]").map((t) => t.text())).toEqual(["To Do", "Done", "Blocked"]);
    expect((wrapper.get("[data-testid=board-new-column-name]").element as HTMLInputElement).value).toBe("");
    wrapper.unmount();
  });

  it("deletes only after the confirm, and shows the refusal for a column with tickets", async () => {
    vi.mocked(columnService.remove).mockRejectedValue({
      isAxiosError: true,
      response: { status: 409, data: { code: "COLUMN_HAS_TICKETS", message: "This column still has tickets, archived ones included. Move them first." } },
    });
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "To Do");
    inBody("[data-testid=column-menu-delete]")!.click();
    await flushPromises();
    expect(columnService.remove).not.toHaveBeenCalled();
    inBody("[data-testid=confirm-delete-column]")!.click();
    await flushPromises();

    expect(columnService.remove).toHaveBeenCalledWith("b1", "todo");
    expect(error).toHaveBeenCalledWith("This column still has tickets, archived ones included. Move them first.");
    expect(wrapper.findAll("[data-testid=column-title]").map((t) => t.text())).toEqual(["To Do", "Done"]);
    wrapper.unmount();
  });

  it("moves a column one place with the same call Board settings uses", async () => {
    vi.mocked(columnService.move).mockResolvedValue(makeBoard(admin));
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "Done");
    inBody("[data-testid=column-menu-left]")!.click();
    await flushPromises();

    expect(columnService.move).toHaveBeenCalledWith("b1", "done", null);
    wrapper.unmount();
  });

  it("renames in place from the menu", async () => {
    vi.mocked(columnService.update).mockResolvedValue({
      ...makeBoard(admin),
      columns: makeBoard(admin).columns.map((c) => (c.id === "todo" ? { ...c, name: "Ready" } : c)),
    });
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "To Do");
    inBody("[data-testid=column-menu-rename]")!.click();
    await flushPromises();
    const input = wrapper.get("[data-testid=column-rename-input]");
    await input.setValue("Ready");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();

    expect(columnService.update).toHaveBeenCalledWith("b1", "todo", "Ready", "Unstarted");
    expect(success).toHaveBeenCalledWith("Column renamed to Ready");
    expect(wrapper.findAll("[data-testid=column-title]").map((t) => t.text())).toEqual(["Ready", "Done"]);
    wrapper.unmount();
  });

  it("keeps the rename field open with a message for an empty name", async () => {
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "To Do");
    inBody("[data-testid=column-menu-rename]")!.click();
    await flushPromises();
    const input = wrapper.get("[data-testid=column-rename-input]");
    await input.setValue("  ");
    await input.trigger("keydown", { key: "Enter" });

    expect(wrapper.find("[data-testid=column-rename-error]").text()).toBe("Enter a name.");
    expect(columnService.update).not.toHaveBeenCalled();
    await input.trigger("blur"); // leaving it empty puts the saved name back
    expect(wrapper.findAll("[data-testid=column-title]").map((t) => t.text())).toEqual(["To Do", "Done"]);
    wrapper.unmount();
  });

  it("still asks the server about a column deleted meanwhile, and shows its answer instead of a success", async () => {
    const withoutTodo = { ...makeBoard(admin), columns: makeBoard(admin).columns.filter((c) => c.id !== "todo") };
    let releaseMove!: () => void;
    // The queued move's answer is the board after someone else deleted To Do.
    vi.mocked(columnService.move).mockReturnValueOnce(new Promise((r) => (releaseMove = () => r(withoutTodo))));
    vi.mocked(columnService.update).mockRejectedValue({
      isAxiosError: true,
      response: { status: 404, data: { code: "COLUMN_NOT_FOUND", message: "Column not found." } },
    });
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "Done");
    inBody("[data-testid=column-menu-left]")!.click(); // queued first
    await flushPromises();
    await openMenu(wrapper, "To Do");
    inBody("[data-testid=column-menu-category]")!.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }));
    await flushPromises();
    inBody("[data-testid=column-category-Done]")!.click();
    releaseMove();
    await flushPromises();

    expect(columnService.update).toHaveBeenCalledWith("b1", "todo", "To Do", "Done");
    expect(error).toHaveBeenCalledWith("Column not found.");
    expect(success).not.toHaveBeenCalledWith(expect.stringContaining("is now"));
    wrapper.unmount();
  });

  it("drops a queued column action when the board changed before it could run", async () => {
    let releaseMove!: () => void;
    vi.mocked(columnService.move).mockReturnValueOnce(new Promise((r) => (releaseMove = () => r(makeBoard(admin)))));
    const wrapper = await mountView(admin);

    await openMenu(wrapper, "Done");
    inBody("[data-testid=column-menu-left]")!.click();
    await flushPromises();
    await openMenu(wrapper, "To Do");
    inBody("[data-testid=column-menu-delete]")!.click();
    await flushPromises();
    inBody("[data-testid=confirm-delete-column]")!.click();
    current.value = { ...makeBoard(admin), id: "b2", prefix: "MKT" }; // another board now
    releaseMove();
    await flushPromises();

    expect(columnService.remove).not.toHaveBeenCalled();
    wrapper.unmount();
  });
});

describe("BoardView: quick actions on cards and backlog rows (#145)", () => {
  const second = { ...ticket, id: "t2", number: 2, key: "SOC-002", title: "Banner", position: "a1" } as Ticket;
  const idea = { ...ticket, id: "t3", number: 3, key: "SOC-003", title: "Idea", columnId: "bl" } as Ticket;
  const cardKeys = (wrapper: Awaited<ReturnType<typeof mountView>>) =>
    wrapper.findAll("[data-testid=column-tickets] [data-testid^=ticket-]").map((c) => c.attributes("data-testid"));

  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    localStorage.clear();
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.list).mockResolvedValue([ticket, second, idea]);
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
  });

  /** Reka menus open on pointerdown in a real browser; happy-dom needs the keyboard path. */
  async function pick(wrapper: Awaited<ReturnType<typeof mountView>>, scope: string, action: string) {
    await wrapper.get(`${scope} [data-testid=card-actions]`).trigger("keydown", { key: "Enter" });
    await flushPromises();
    inBody(`[data-testid=${action}]`)!.click();
    await flushPromises();
  }

  it("shows no menu to someone who can't edit tickets", async () => {
    const wrapper = await mountView(["BoardView"]);

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    expect(wrapper.find("[data-testid=card-actions]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("moves a card to the backlog, and Undo puts it back between its old neighbours", async () => {
    vi.mocked(ticketService.move)
      .mockResolvedValueOnce({ ...ticket, columnId: "bl", position: "b0" })
      .mockResolvedValueOnce(ticket);
    const wrapper = await mountView(member);

    await pick(wrapper, "li[data-ticket-id=t1]", "action-backlog");

    expect(ticketService.move).toHaveBeenCalledWith("b1", "t1", "bl", null, null);
    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-002"]);
    expect(successWithUndo).toHaveBeenCalledWith("SOC-001 moved to the backlog", expect.any(Function));

    successWithUndo.mock.calls[0]![1]();
    await flushPromises();
    expect(ticketService.move).toHaveBeenLastCalledWith("b1", "t1", "todo", null, "t2");
    expect(success).toHaveBeenCalledWith("SOC-001 moved back to To Do");
    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    wrapper.unmount();
  });

  it("archives a card, and Undo restores it in place", async () => {
    vi.mocked(ticketService.archive).mockResolvedValue({ ...second, isArchived: true });
    vi.mocked(ticketService.restore).mockResolvedValue(second);
    const wrapper = await mountView(member);

    await pick(wrapper, "li[data-ticket-id=t2]", "action-archive");

    expect(ticketService.archive).toHaveBeenCalledWith("b1", "t2");
    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001"]);
    successWithUndo.mock.calls[0]![1]();
    await flushPromises();
    expect(ticketService.restore).toHaveBeenCalledWith("b1", "t2", true);
    expect(success).toHaveBeenCalledWith("Archive undone: SOC-002 is back where it was");
    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    wrapper.unmount();
  });

  it("shows the refusal and reloads when the ticket changed meanwhile", async () => {
    vi.mocked(ticketService.archive).mockRejectedValue(
      Object.assign(new Error("x"), { isAxiosError: true, response: { status: 404, data: { code: "TICKET_NOT_FOUND", message: "Ticket not found." } } }),
    );
    const wrapper = await mountView(member);
    vi.mocked(ticketService.list).mockClear();

    await pick(wrapper, "li[data-ticket-id=t1]", "action-archive");

    expect(error).toHaveBeenCalledWith("Ticket not found.");
    expect(ticketService.list).toHaveBeenCalled();
    wrapper.unmount();
  });

  it("archives a backlog row from its menu, which has no Move to backlog", async () => {
    vi.mocked(ticketService.archive).mockResolvedValue({ ...idea, isArchived: true });
    const wrapper = await mountView(member);
    await wrapper.get("[data-testid=tab-backlog]").trigger("click");
    await flushPromises();

    await wrapper.get("[data-testid=backlog-SOC-003] [data-testid=card-actions]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    expect(inBody("[data-testid=action-backlog]")).toBeNull();
    inBody("[data-testid=action-archive]")!.click();
    await flushPromises();

    expect(ticketService.archive).toHaveBeenCalledWith("b1", "t3");
    expect(wrapper.find("[data-testid=backlog-SOC-003]").exists()).toBe(false);
    wrapper.unmount();
  });

  describe("Duplicate (#258)", () => {
    const copy = { ...ticket, id: "t9", number: 9, key: "SOC-009", title: "Launch (copy)", position: "a0V" } as Ticket;
    const said = () => successWithOpen.mock.calls.at(-1)?.[0];

    it("puts the copy right below the card, and Open in the message opens it", async () => {
      vi.mocked(ticketService.duplicate).mockResolvedValue(copy);
      const wrapper = await mountView(member);

      await pick(wrapper, "li[data-ticket-id=t1]", "action-duplicate");

      expect(ticketService.duplicate).toHaveBeenCalledExactlyOnceWith("b1", "t1");
      expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-009", "ticket-SOC-002"]);
      expect(said()).toBe("SOC-001 duplicated as SOC-009");
      expect(wrapper.vm.$route.fullPath).toBe("/b/SOC"); // stays where you were
      successWithOpen.mock.calls[0]![1]();
      await flushPromises();
      expect(wrapper.vm.$route.fullPath).toBe("/b/SOC/SOC-009");
    });

    it("still opens the copy from another page", async () => {
      vi.mocked(ticketService.duplicate).mockResolvedValue(copy);
      const wrapper = await mountView(member);
      await pick(wrapper, "li[data-ticket-id=t1]", "action-duplicate");
      const router = wrapper.vm.$router;
      await router.push("/");

      successWithOpen.mock.calls[0]![1]();
      await flushPromises();

      expect(router.currentRoute.value.fullPath).toBe("/b/SOC/SOC-009");
    });

    it("says where the copy of a done ticket went, and that a filter hides it", async () => {
      vi.mocked(ticketService.list).mockResolvedValue([{ ...ticket, columnId: "done", priority: "High" }]);
      vi.mocked(ticketService.duplicate).mockResolvedValueOnce({ ...copy, priority: "High" }).mockResolvedValueOnce({ ...copy, id: "t10", key: "SOC-010", priority: null });
      const wrapper = await mountView(member);
      await wrapper.vm.$router.push("/b/SOC?priority=High");
      await flushPromises();

      await pick(wrapper, "li[data-ticket-id=t1]", "action-duplicate");
      expect(said()).toBe("SOC-001 duplicated as SOC-009, in To Do");
      await pick(wrapper, "li[data-ticket-id=t1]", "action-duplicate");
      expect(said()).toBe("SOC-001 duplicated as SOC-010, in To Do. Your filters hide it.");
    });

    it("duplicates a backlog row", async () => {
      vi.mocked(ticketService.duplicate).mockResolvedValue({ ...copy, columnId: "bl" });
      const wrapper = await mountView(member);
      await wrapper.get("[data-testid=tab-backlog]").trigger("click");
      await flushPromises();

      await pick(wrapper, "[data-testid=backlog-SOC-003]", "action-duplicate");

      expect(ticketService.duplicate).toHaveBeenCalledWith("b1", "t3");
      expect(wrapper.findAll("[data-testid^=backlog-SOC]").map((r) => r.attributes("data-testid"))).toEqual(["backlog-SOC-003", "backlog-SOC-009"]);
      expect(said()).toBe("SOC-003 duplicated as SOC-009");
    });

    it("shows a copy made in the panel, also of an archived ticket, and none of a board left meanwhile", async () => {
      const wrapper = await mountView(member);
      const panel = wrapper.findComponent({ name: "TicketPanel" });

      panel.vm.$emit("duplicated", { ...ticket, isArchived: true }, copy);
      await flushPromises();
      expect(cardKeys(wrapper)).toContain("ticket-SOC-009");
      expect(said()).toBe("SOC-001 duplicated as SOC-009, in To Do");

      panel.vm.$emit("duplicated", ticket, { ...copy, id: "t10", key: "WEB-010", boardId: "b2" });
      await flushPromises();
      expect(cardKeys(wrapper)).not.toContain("ticket-WEB-010");
      expect(successWithOpen).toHaveBeenCalledTimes(1);
    });

    it("is offered with TicketCreate, whatever else someone may do", async () => {
      const create = await mountView(["BoardView", "TicketCreate"]);
      await create.get("li[data-ticket-id=t1] [data-testid=card-actions]").trigger("keydown", { key: "Enter" });
      await flushPromises();
      expect(inBody("[data-testid=action-duplicate]")).not.toBeNull();
      expect(inBody("[data-testid=action-archive]")).toBeNull();
      create.unmount();
      document.body.innerHTML = "";

      const edit = await mountView(["BoardView", "TicketEdit"]);
      await edit.get("li[data-ticket-id=t1] [data-testid=card-actions]").trigger("keydown", { key: "Enter" });
      await flushPromises();
      expect(inBody("[data-testid=action-duplicate]")).toBeNull();
      expect(inBody("[data-testid=action-archive]")).not.toBeNull();
    });
  });
});

describe("BoardView: a list request that was already running (#147)", () => {
  const at = (t: Ticket, updatedAt: string, more: Partial<Ticket> = {}) => ({ ...t, updatedAt, ...more }) as Ticket;
  const first = at(ticket, "2026-12-21T10:00:00Z");
  const second = at({ ...ticket, id: "t2", number: 2, key: "SOC-002", title: "Banner", position: "a1" } as Ticket, "2026-12-21T10:00:00Z");
  const cardKeys = (wrapper: Awaited<ReturnType<typeof mountView>>) =>
    wrapper.findAll("[data-testid=column-tickets] [data-testid^=ticket-]").map((c) => c.attributes("data-testid"));

  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    localStorage.clear();
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.list).mockResolvedValue([first, second]);
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
  });

  /** Coming back to the tab asks for the list again; the answer waits until it is released. */
  async function holdReload() {
    let release!: (list: Ticket[]) => void;
    vi.mocked(ticketService.list).mockReturnValueOnce(new Promise((r) => (release = r)));
    document.dispatchEvent(new Event("visibilitychange"));
    await flushPromises();
    return async (list: Ticket[]) => {
      release(list);
      await flushPromises();
    };
  }
  async function archiveSecond(wrapper: Awaited<ReturnType<typeof mountView>>) {
    vi.mocked(ticketService.archive).mockResolvedValue(at(second, "2026-12-21T10:01:00Z", { isArchived: true }));
    await wrapper.get("li[data-ticket-id=t2] [data-testid=card-actions]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    inBody("[data-testid=action-archive]")!.click();
    await flushPromises();
  }

  it("doesn't bring back a card archived meanwhile, and still shows what else the list has", async () => {
    const wrapper = await mountView(member);
    const release = await holdReload();
    await archiveSecond(wrapper);
    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001"]);

    const fresh = at({ ...ticket, id: "t4", number: 4, key: "SOC-004", position: "a4" } as Ticket, "2026-12-21T10:00:30Z");
    await release([first, second, fresh]);

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-004"]);
    wrapper.unmount();
  });

  it("keeps a card where it was moved meanwhile", async () => {
    vi.mocked(ticketService.move).mockResolvedValue(at(first, "2026-12-21T10:01:00Z", { columnId: "bl" }));
    const wrapper = await mountView(member);
    const release = await holdReload();
    await wrapper.get("li[data-ticket-id=t1] [data-testid=card-actions]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    inBody("[data-testid=action-backlog]")!.click();
    await flushPromises();

    await release([first, second]);

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-002"]);
    wrapper.unmount();
  });

  it("takes the list's ticket when someone changed it after the local change", async () => {
    const wrapper = await mountView(member);
    const release = await holdReload();
    await archiveSecond(wrapper);

    await release([first, at(second, "2026-12-21T10:02:00Z")]); // restored by someone else

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    wrapper.unmount();
  });

  it("trusts a list asked for after the change", async () => {
    const wrapper = await mountView(member);
    await archiveSecond(wrapper);

    const release = await holdReload();
    await release([first, second]);

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    wrapper.unmount();
  });

  it("doesn't bring back a ticket deleted meanwhile", async () => {
    const wrapper = await mountView(member);
    const release = await holdReload();
    vi.mocked(useLiveBoard).mock.calls.at(-1)![1].ticketDeleted("t2", "bob");
    await flushPromises();

    await release([first, second]);

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001"]);
    wrapper.unmount();
  });

  it("doesn't bring back a ticket changed here that someone else took off the board before the list answered", async () => {
    const wrapper = await mountView(member);
    const release = await holdReload();
    wrapper.findComponent({ name: "TicketPanel" }).vm.$emit("changed", at(second, "2026-12-21T10:01:00Z", { title: "Banner 2" }));
    await flushPromises();

    await release([first]); // archived by someone else, its live event missed

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001"]);
    wrapper.unmount();
  });

  it("keeps a ticket archived and put back while the list was on its way", async () => {
    vi.mocked(ticketService.restore).mockResolvedValue(at(second, "2026-12-21T10:01:30Z"));
    const wrapper = await mountView(member);
    const release = await holdReload();
    await archiveSecond(wrapper);
    successWithUndo.mock.calls[0]![1]();
    await flushPromises();

    await release([first]); // read between the two

    expect(cardKeys(wrapper)).toEqual(["ticket-SOC-001", "ticket-SOC-002"]);
    wrapper.unmount();
  });
});

describe("BoardView: the Calendar tab (#256)", () => {
  const due = (n: number, dueDate: string | null, over: object = {}) =>
    ({ ...ticket, id: `t${n}`, number: n, key: `SOC-00${n}`, dueDate, version: 1, updatedAt: "2027-01-01T08:00:00Z", badges: { comments: 0 }, ...over }) as unknown as Ticket;
  const shown = (w: Awaited<ReturnType<typeof mountView>>) => w.findAll("[data-testid=calendar] a").map((a) => a.attributes("data-testid")!.slice("calendar-".length));
  const on = (w: Awaited<ReturnType<typeof mountView>>, key: string) => w.find(`[data-testid=calendar-${key}]`).element.closest<HTMLElement>("[data-day]")?.dataset.day;

  beforeEach(() => {
    vi.clearAllMocks();
    queryClient.clear();
    setActivePinia(createPinia());
    vi.useFakeTimers({ now: new Date("2027-01-01T09:00:00Z"), toFake: ["Date"] });
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
    vi.mocked(ticketService.list).mockResolvedValue([
      due(1, "2027-01-05"), due(2, "2027-01-05", { columnId: "done" }), due(3, "2027-01-06", { columnId: "bl", priority: "High" }), due(4, null),
    ]);
  });
  afterEach(() => void vi.useRealTimers());

  async function openCalendar(permissions = member, address = "/b/SOC/calendar") {
    const wrapper = await mountView(permissions);
    await wrapper.vm.$router.push(address);
    await flushPromises();
    return wrapper;
  }

  it("shows the board's dated tickets, done and backlog included, with the board's filters", async () => {
    const wrapper = await openCalendar();
    expect(wrapper.get("[data-testid=tab-calendar]").attributes("aria-current") ?? wrapper.get("[data-testid=tab-calendar]").attributes("aria-selected")).toBeTruthy();
    expect(shown(wrapper)).toEqual(["SOC-001", "SOC-002", "SOC-003"]);
    expect(wrapper.findComponent({ name: "BoardFilterBar" }).exists()).toBe(true);

    await wrapper.vm.$router.push("/b/SOC/calendar?priority=High");
    await flushPromises();
    expect(shown(wrapper)).toEqual(["SOC-003"]);
    await wrapper.vm.$router.push("/b/SOC/calendar?priority=Low");
    await flushPromises();
    expect(wrapper.find("[data-testid=filters-hide-all]").exists()).toBe(true);
  });

  it("opens a ticket over the calendar, and closing it keeps the week and the filters", async () => {
    const wrapper = await openCalendar(member, "/b/SOC/calendar?view=week&date=2027-01-05&priority=High");
    await wrapper.get("[data-testid=calendar-SOC-003]").trigger("click");
    await flushPromises();
    expect(wrapper.vm.$route.fullPath).toBe("/b/SOC/calendar/SOC-003?view=week&date=2027-01-05&priority=High");
    wrapper.findComponent({ name: "TicketPanel" }).vm.$emit("close");
    await flushPromises();
    expect(wrapper.vm.$route.fullPath).toBe("/b/SOC/calendar?view=week&date=2027-01-05&priority=High");
  });

  it("the button of what is shown already changes nothing", async () => {
    const wrapper = await openCalendar();
    await wrapper.get("[data-testid=calendar-month]").trigger("click");
    await flushPromises();
    expect(wrapper.vm.$route.fullPath).toBe("/b/SOC/calendar"); // not December, where the first row starts
    expect(wrapper.get("[data-testid=calendar-title]").text()).toContain("January 2027");
  });

  it("says so when the filters hide everything in this month, whatever there is in another", async () => {
    vi.mocked(ticketService.list).mockResolvedValue([due(1, "2027-01-05"), due(2, "2027-03-05", { priority: "High" }), due(3, "2026-12-29", { priority: "High" })]);
    const wrapper = await openCalendar(member, "/b/SOC/calendar?priority=High");
    expect(wrapper.get("[data-testid=filters-hide-all]").text()).toContain("No tickets in this month match these filters");
    expect(wrapper.findComponent({ name: "TicketCalendar" }).props("filtered")).toBe(true);
    await wrapper.vm.$router.push("/b/SOC/calendar?priority=High&date=2027-03-01");
    await flushPromises();
    expect(wrapper.find("[data-testid=filters-hide-all]").exists()).toBe(false);
    await wrapper.vm.$router.push("/b/SOC/calendar?priority=High&date=2027-05-01"); // nothing there without filters either
    await flushPromises();
    expect(wrapper.find("[data-testid=filters-hide-all]").exists()).toBe(false);
  });

  it("saves a drop, and the board has the new date too", async () => {
    vi.mocked(ticketService.moveDueDate).mockResolvedValue(due(1, "2027-01-15", { version: 2, updatedAt: "2027-01-01T09:00:00Z" }));
    const wrapper = await openCalendar();
    wrapper.findComponent({ name: "TicketCalendar" }).vm.$emit("move", due(1, "2027-01-05"), "2027-01-05", "2027-01-15");
    await wrapper.vm.$nextTick();
    expect(on(wrapper, "SOC-001")).toBe("2027-01-15"); // before the server has answered
    await flushPromises();
    expect(ticketService.moveDueDate).toHaveBeenCalledWith("b1", "t1", "2027-01-05", "2027-01-15");
    expect(on(wrapper, "SOC-001")).toBe("2027-01-15");
  });

  it("says where a ticket went that the filters hide on its new day", async () => {
    vi.mocked(ticketService.moveDueDate).mockResolvedValue(due(1, "2027-02-15", { version: 2, updatedAt: "2027-01-01T09:00:00Z" }));
    const wrapper = await openCalendar(member, "/b/SOC/calendar?due=week");
    wrapper.findComponent({ name: "TicketCalendar" }).vm.$emit("move", due(1, "2027-01-05"), "2027-01-05", "2027-02-15");
    await flushPromises();
    expect(successWithUndo.mock.lastCall![0]).toContain("Your filters hide it.");
  });

  it("follows what someone else changes", async () => {
    const wrapper = await openCalendar();
    Object.assign(wrapper.findComponent({ name: "TicketPanel" }).vm, { remoteChanged: vi.fn() }); // the stub doesn't have it
    vi.mocked(useLiveBoard).mock.calls.at(-1)![1].ticketChanged(due(1, "2027-01-20", { version: 2, updatedAt: "2027-01-01T09:00:00Z" }));
    await flushPromises();
    expect(on(wrapper, "SOC-001")).toBe("2027-01-20");
  });

  it("lets only who can edit tickets drag them", async () => {
    for (const [permissions, allowed] of [[member, true], [["BoardView"] as BoardPermission[], false]] as const) {
      const wrapper = await openCalendar([...permissions]);
      expect(wrapper.findComponent({ name: "TicketCalendar" }).props("canMove")(due(1, "2027-01-05"))).toBe(allowed);
      wrapper.unmount();
    }
  });

  it("says that loading failed instead of that nothing is due", async () => {
    vi.mocked(ticketService.list).mockRejectedValueOnce({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Something broke" } } });
    const wrapper = await openCalendar();
    expect(wrapper.find("[data-testid=calendar-hint]").exists()).toBe(false);
    expect(wrapper.find("[data-day]").exists()).toBe(false);
    expect(wrapper.text().match(/Something broke/g)).toHaveLength(1);
    await wrapper.get("[data-testid=error-state] button").trigger("click");
    await flushPromises();
    expect(shown(wrapper)).toHaveLength(3);
  });

  it("says so when no ticket has a due date at all", async () => {
    vi.mocked(ticketService.list).mockResolvedValue([due(4, null)]);
    expect((await openCalendar()).get("[data-testid=calendar-hint]").text()).toContain("No ticket on this board has a due date yet");
  });
});

describe("BoardView: a column with many cards (#269)", () => {
  const many = (columnId: string, n: number, from = 1) =>
    Array.from({ length: n }, (_, i) => ({
      ...ticket, id: `${columnId}-${from + i}`, columnId, number: from + i, key: `SOC-${from + i}`, title: `Ticket ${from + i}`, position: `a${String(from + i).padStart(4, "0")}`,
    })) as unknown as Ticket[];
  const drawn = (wrapper: Awaited<ReturnType<typeof mountView>>, where: string) => wrapper.get(where).findAll("[data-ticket-id]").length;

  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
    vi.mocked(ticketService.list).mockResolvedValue([...many("bl", 90, 1000), ...many("todo", 50), ...many("done", 3, 500)]);
  });

  /** What SortableJS reports for a drop, after `v-model` has it. */
  function drop(wrapper: Awaited<ReturnType<typeof mountView>>, id: string, from: string, to: string, [oldIndex, newIndex]: [number, number]) {
    const list = (column: string) => wrapper.findAllComponents({ name: "TicketColumnList" }).find((l) => l.props("columnId") === column)!;
    const ol = (column: string) => wrapper.get<HTMLElement>(`[data-testid=column-tickets][data-column-id=${column}]`).element;
    const item = document.querySelector(`[data-ticket-id=${id}]`)!;
    return { ol: ol(to), end: () => list(from).vm.$emit("end", { from: ol(from), to: ol(to), item, oldIndex, newIndex }) };
  }

  it("draws the first ones, counts them all, and the button shows more", async () => {
    const wrapper = await mountView(member);
    expect(drawn(wrapper, "[data-testid='column-To Do']")).toBe(20);
    expect(wrapper.get("[data-testid='column-To Do']").text()).toContain("50");
    expect(wrapper.get("[data-testid=show-more]").text()).toBe("Show more (30 not shown)");
    const undrawn = () => wrapper.findAll("[data-testid=column-tickets][data-undrawn]").map((l) => l.attributes("data-column-id"));
    expect(undrawn()).toEqual(["todo"]); // for useColumnDropZones
    expect(wrapper.find("[data-testid=column-Done] [data-testid=show-more]").exists()).toBe(false);
    await wrapper.get("[data-testid=show-more]").trigger("click");
    expect(drawn(wrapper, "[data-testid='column-To Do']")).toBe(40);
    await wrapper.get("[data-testid=show-more]").trigger("click");
    expect(drawn(wrapper, "[data-testid='column-To Do']")).toBe(50);
    expect(wrapper.find("[data-testid=show-more]").exists()).toBe(false);
    expect(undrawn()).toEqual([]);
  });

  it("goes on with the first new card after the button, for who uses the keyboard", async () => {
    const wrapper = await mountView(member);
    const press = async (where: string) => {
      const button = wrapper.get<HTMLElement>(`${where} [data-testid=show-more]`);
      button.element.focus();
      await button.trigger("click");
      await flushPromises();
      return document.activeElement?.closest("[data-ticket-id]")?.getAttribute("data-ticket-id");
    };
    expect(await press("[data-testid='column-To Do']")).toBe("todo-21");
    expect(await press("[data-testid='column-To Do']")).toBe("todo-41"); // and the button is gone
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    expect(await press("[data-testid=backlog]")).toBe("bl-1040");
  });

  it("draws fewer per cell in the lanes of the assignee grouping", async () => {
    const wrapper = await mountView(member);
    await wrapper.get("[data-testid=group-by-assignee]").trigger("click");
    await flushPromises();
    expect(drawn(wrapper, "[data-testid=board-lanes]")).toBe(5 + 3);
  });

  it("draws the first lanes, and starts again with them after the other grouping", async () => {
    const people = Array.from({ length: 9 }, (_, i) => ({ id: `p${i}`, displayName: `Person ${i}`, isDisabled: false }));
    vi.mocked(ticketService.list).mockResolvedValue(many("todo", 9).map((t, i) => ({ ...t, assignees: [people[i]!] })) as unknown as Ticket[]);
    const wrapper = await mountView(member);
    const lanes = () => wrapper.findAll("[data-testid^='lane-Person']").length;
    await wrapper.get("[data-testid=group-by-assignee]").trigger("click");
    await flushPromises();
    expect(lanes()).toBe(4);
    const more = wrapper.get("[data-testid=board-lanes] [data-testid=show-more]");
    expect(more.text()).toBe("Show more lanes (6 not shown)"); // and Unassigned
    await more.trigger("click");
    expect(lanes()).toBe(8);
    await flushPromises();
    expect(document.activeElement?.getAttribute("data-testid")).toBe("ticket-SOC-5"); // the first card of the fifth lane
    await wrapper.get("[data-testid=group-by-status]").trigger("click");
    await wrapper.get("[data-testid=group-by-assignee]").trigger("click");
    await flushPromises();
    expect(lanes()).toBe(4);
  });

  it("does the same on the Backlog tab, and starts again when it is opened again", async () => {
    const wrapper = await mountView(member);
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    expect(drawn(wrapper, "[data-testid=backlog]")).toBe(40);
    await wrapper.get("[data-testid=show-more]").trigger("click");
    expect(drawn(wrapper, "[data-testid=backlog]")).toBe(80);
    await wrapper.vm.$router.push("/b/SOC");
    await flushPromises();
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    expect(drawn(wrapper, "[data-testid=backlog]")).toBe(40);
  });

  it("sends the neighbours of a card dropped as the last one drawn: the next isn't drawn", async () => {
    const wrapper = await mountView(member);
    const cards = many("todo", 50);
    vi.mocked(ticketService.move).mockResolvedValue({ ...cards[0]!, position: "a00205" });
    const draggable = wrapper.get("[data-testid=column-tickets][data-column-id=todo]");
    const { end } = drop(wrapper, "todo-1", "todo", "todo", [0, 19]);
    const component = wrapper.findAllComponents({ name: "VueDraggable" }).find((d) => d.element === draggable.element)!;
    component.vm.$emit("update:modelValue", [...cards.slice(1, 20), cards[0]!]);
    end();
    await flushPromises();
    expect(vi.mocked(ticketService.move).mock.calls).toEqual([["b1", "todo-1", "todo", "todo-20", "todo-21", undefined]]);
  });

  it("puts a card dropped on Add ticket below the ones that aren't drawn, also the last one drawn", async () => {
    const wrapper = await mountView(member);
    vi.mocked(ticketService.move).mockResolvedValue({ ...many("todo", 50)[19]!, position: "a0099" });
    const { ol, end } = drop(wrapper, "todo-20", "todo", "todo", [19, 19]);
    end(); // in its own place: nothing to save
    await flushPromises();
    expect(ticketService.move).not.toHaveBeenCalled();
    ol.toggleAttribute("data-drop-at-end", true); // the pointer was on Add ticket (useColumnDropZones)
    end();
    await flushPromises();
    expect(vi.mocked(ticketService.move).mock.calls).toEqual([["b1", "todo-20", "todo", "todo-50", null, undefined]]);
    expect(document.querySelector("[data-ticket-id=todo-20]")).toBeNull(); // not drawn there
    expect(ol.hasAttribute("data-drop-at-end")).toBe(false);
  });
});

describe("BoardView: the list, and several tickets at once (#257)", () => {
  type View = Awaited<ReturnType<typeof mountView>>;
  const make = (id: string, columnId: string, over: object = {}) =>
    ({ ...ticket, id, columnId, number: Number(id), key: `SOC-${id}`, title: `Ticket ${id}`, position: `a${id}`, priority: null, dueDate: null, badges: {}, updatedAt: "2026-12-31T10:00:00Z", ...over }) as unknown as Ticket;
  const rows = (w: View, where = "") => w.findAll(`${where} [data-testid^=list-SOC]`).map((r) => r.attributes("data-testid")!.slice(9));
  const box = (w: View, id: string) => w.get<HTMLElement>(`[aria-label="Select SOC-${id}"]`);
  const count = (w: View) => (w.find("[data-testid=selection-count]").exists() ? w.get("[data-testid=selection-count]").text() : "none");
  const asList = async (w: View) => w.get("[data-testid=view-as-list]").trigger("click");

  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    localStorage.clear();
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true } as never;
    vi.mocked(ticketService.assignable).mockResolvedValue([]);
    vi.mocked(ticketService.list).mockResolvedValue([make("1", "bl"), make("2", "bl"), make("3", "todo"), make("4", "todo"), make("5", "todo"), make("6", "done")]);
  });

  it("shows the same tickets under their column, without the backlog, and remembers the choice per person and board", async () => {
    const wrapper = await mountView(member);
    expect(wrapper.find("[data-testid=ticket-list]").exists()).toBe(false);
    await asList(wrapper);
    expect(rows(wrapper, "[data-testid='list-To Do']")).toEqual(["3", "4", "5"]);
    expect(rows(wrapper)).toEqual(["3", "4", "5", "6"]);
    expect(wrapper.find("[data-testid=board-columns]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=group-by-status]").exists()).toBe(false);
    wrapper.unmount();

    expect((await mountView(member)).find("[data-testid=ticket-list]").exists()).toBe(true);
    useAuthStore().user = { ...useAuthStore().user!, id: "bob" };
    expect((await mountView(member)).find("[data-testid=ticket-list]").exists()).toBe(false);
  });

  it("opens a ticket from the list and comes back to it", async () => {
    const wrapper = await mountView(member);
    await asList(wrapper);
    await wrapper.findAll("[data-testid=list-SOC-4] button").find((b) => b.text().includes("Ticket 4"))!.trigger("click");
    await flushPromises();
    expect(wrapper.vm.$route.params.ticketKey).toBe("SOC-4");
    expect(wrapper.find("[data-testid=ticket-list]").exists()).toBe(true);
  });

  it("has no boxes for who can't edit tickets, in the list and the backlog", async () => {
    const wrapper = await mountView(["BoardView"]);
    await asList(wrapper);
    expect(rows(wrapper)).toHaveLength(4);
    expect(wrapper.find("[role=checkbox]").exists()).toBe(false);
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    expect(wrapper.find("[role=checkbox]").exists()).toBe(false);
  });

  it("ticks one, a range and a column, and changes all of them with one request", async () => {
    const wrapper = await mountView(member);
    await asList(wrapper);
    await box(wrapper, "3").trigger("click");
    await box(wrapper, "5").trigger("click", { shiftKey: true });
    expect(count(wrapper)).toBe("3 selected");
    await wrapper.get("[data-testid=list-Done] [data-testid=select-all]").trigger("click");
    expect(count(wrapper)).toBe("4 selected");
    await box(wrapper, "4").trigger("click");

    vi.mocked(ticketService.changeMany).mockResolvedValue({ changed: [make("3", "todo", { isArchived: true }), make("5", "todo", { isArchived: true }), make("6", "done", { isArchived: true })], unchanged: 0, skipped: 0 });
    await wrapper.get("[data-testid=bulk-archive]").trigger("click");
    await flushPromises();
    expect(ticketService.changeMany).toHaveBeenCalledExactlyOnceWith("b1", ["3", "5", "6"], { action: "Archive" });
    expect(rows(wrapper)).toEqual(["4"]);
    expect(count(wrapper)).toBe("none");
    expect(successWithUndo.mock.calls[0]![0]).toBe("3 tickets archived");

    vi.mocked(ticketService.changeMany).mockResolvedValue({ changed: [make("3", "todo"), make("5", "todo"), make("6", "done")], unchanged: 0, skipped: 0 });
    successWithUndo.mock.calls[0]![1]();
    await flushPromises();
    expect(rows(wrapper)).toEqual(["3", "4", "5", "6"]);
    expect(count(wrapper)).toBe("none");
  });

  it("forgets a ticket that a filter hides, that someone else archives, and all on another tab or view", async () => {
    const wrapper = await mountView(member);
    Object.assign(wrapper.findComponent({ name: "TicketPanel" }).vm, { remoteChanged: vi.fn() });
    await asList(wrapper);
    await wrapper.get("[data-testid='list-To Do'] [data-testid=select-all]").trigger("click");
    await wrapper.vm.$router.push("/b/SOC?q=Ticket+4");
    await flushPromises();
    expect(count(wrapper)).toBe("1 selected");
    await wrapper.vm.$router.push("/b/SOC");
    await flushPromises();
    expect(count(wrapper)).toBe("1 selected");

    await box(wrapper, "5").trigger("click");
    vi.mocked(useLiveBoard).mock.calls.at(-1)![1].ticketChanged(make("4", "todo", { isArchived: true, updatedAt: "2026-12-31T11:00:00Z" }));
    await flushPromises();
    expect(count(wrapper)).toBe("1 selected");

    await wrapper.get("[data-testid=view-as-board]").trigger("click");
    expect(count(wrapper)).toBe("none");
    await asList(wrapper);
    expect(count(wrapper)).toBe("none");
    await box(wrapper, "5").trigger("click");
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    expect(count(wrapper)).toBe("none");
  });

  it("ends when the board becomes read-only meanwhile", async () => {
    const wrapper = await mountView(member);
    await asList(wrapper);
    await box(wrapper, "4").trigger("click");
    current.value = { ...current.value!, isArchived: true, permissions: ["BoardView"] };
    await flushPromises();
    expect(count(wrapper)).toBe("none");
  });

  it("works on the Backlog tab, and what moves to the board leaves it", async () => {
    const wrapper = await mountView(member);
    await wrapper.vm.$router.push("/b/SOC/backlog");
    await flushPromises();
    await wrapper.get("[data-testid=select-all]").trigger("click");
    expect(count(wrapper)).toBe("2 selected");
    await wrapper.get("[data-testid=bulk-move]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    vi.mocked(ticketService.changeMany).mockResolvedValue({ changed: [make("1", "todo", { position: "b1" }), make("2", "todo", { position: "b2" })], unchanged: 0, skipped: 0 });
    inBody("[data-testid='bulk-move-To Do']")!.click();
    await flushPromises();
    expect(ticketService.changeMany).toHaveBeenCalledWith("b1", ["1", "2"], { action: "Move", columnId: "todo" });
    expect(wrapper.findAll("[data-testid^=backlog-SOC]")).toHaveLength(0);
    expect(count(wrapper)).toBe("none");
  });

  it("gives the focus back to the last box after Clear", async () => {
    const wrapper = await mountView(member);
    await asList(wrapper);
    await box(wrapper, "4").trigger("click");
    const clear = wrapper.get<HTMLElement>("[data-testid=selection-clear]");
    clear.element.focus();
    await clear.trigger("click");
    await flushPromises();
    expect(document.activeElement).toBe(box(wrapper, "4").element);
  });

  it("draws the first 40, ticks a whole column with what isn't drawn, and says when 100 is reached", async () => {
    vi.mocked(ticketService.list).mockResolvedValue([...Array.from({ length: 130 }, (_, i) => make(String(1000 + i), "todo")), make("6", "done")]);
    const wrapper = await mountView(member);
    await asList(wrapper);
    expect(rows(wrapper)).toHaveLength(40);
    expect(wrapper.get("[data-testid='list-To Do']").text()).toContain("130");
    expect(wrapper.find("[data-testid=list-Done]").exists()).toBe(false); // it isn't there yet, right under 40 of 130
    const more = wrapper.get<HTMLElement>("[data-testid=show-more]");
    more.element.focus();
    await more.trigger("click");
    await flushPromises();
    expect(rows(wrapper)).toHaveLength(80);
    expect(document.activeElement?.getAttribute("aria-label")).toBe("Select SOC-1040"); // the first new one
    for (const _ of [1, 2]) await wrapper.get("[data-testid=show-more]").trigger("click");
    expect(rows(wrapper, "[data-testid=list-Done]")).toEqual(["6"]);
    expect(wrapper.find("[data-testid=show-more]").exists()).toBe(false);

    await wrapper.get("[data-testid='list-To Do'] [data-testid=select-all]").trigger("click");
    expect(count(wrapper)).toBe("100 selected");
    expect(info).toHaveBeenCalledExactlyOnceWith("100 tickets selected", "That is the most you can change at once.");
  });
});
