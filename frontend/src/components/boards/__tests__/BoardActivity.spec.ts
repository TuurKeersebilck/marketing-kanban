import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createMemoryHistory, createRouter } from "vue-router";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import BoardActivity from "@/components/boards/BoardActivity.vue";
import { queryClient } from "@/lib/queryClient";
import { ACTIVITY_PAGE, activityService, type ActivityLine } from "@/services/activity";
import { DELETIONS_PAGE, deletionService, type Deletion, type Restored } from "@/services/deletions";
import { useLiveBoard } from "@/composables/useLiveBoard";

// The real TanStack client on top of mocked requests; the query options of the module read the same mocked service.
vi.mock("@/services/deletions", async (orig) => {
  const real = await orig<typeof import("@/services/deletions")>();
  for (const name of Object.keys(real.deletionService) as (keyof typeof real.deletionService)[]) real.deletionService[name] = vi.fn() as never;
  return real;
});
vi.mock("@/services/activity", async (orig) => {
  const real = await orig<typeof import("@/services/activity")>();
  for (const name of Object.keys(real.activityService) as (keyof typeof real.activityService)[]) real.activityService[name] = vi.fn() as never;
  return real;
});
vi.mock("@/composables/useLiveBoard", () => ({ useLiveBoard: vi.fn() }));
const [success, error] = [vi.fn(), vi.fn()];
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));
enableAutoUnmount(afterEach);

const hour = 3_600_000;
const day = 24 * hour;
const user = (displayName: string) => ({ id: displayName, displayName, avatarUrl: null }) as never;
const deletion = (over: Partial<Deletion>): Deletion => ({
  id: "d1", kind: "Ticket", name: "Launch", author: null, ticketKey: null, ticketDeleted: false, deletedBy: user("Ann"),
  deletedAt: new Date(Date.now() - 2 * hour).toISOString(), goneAt: new Date(Date.now() + 28 * day).toISOString(), ...over,
});
const ticket = deletion({ ticketKey: "SOC-012" });
const comment = deletion({ id: "d2", kind: "Comment", name: "<b>Looks good</b>", author: user("Ben"), ticketKey: "SOC-012", ticketDeleted: true });
const label = deletion({ id: "d3", kind: "Label", name: "Video" });
const refused = (status: number, code: string, message: string) => ({ isAxiosError: true, response: { status, data: { code, message } } });
const restored = (over: Partial<Restored> = {}): Restored => ({ kind: "Ticket", name: "Launch", ticketKey: "SOC-012", column: "To Do", ...over });

const el = <T extends HTMLElement = HTMLElement>(id: string) => document.querySelector<T>(`[data-testid=${id}]`)!;
const inRow = (kind: string, id: string) => document.querySelector<HTMLButtonElement>(`[data-testid=deletion-${kind}] [data-testid=${id}]`)!;
async function click(target: HTMLElement) {
  target.click();
  await flushPromises();
}
const page = { template: "<div />" };
async function mountIt(query = "") {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: "/b/:prefix/activity/:ticketKey?", name: "board-activity", component: page }, { path: "/b/:prefix/:ticketKey?", name: "board", component: page }],
  });
  await router.push(`/b/SOC/activity${query}`);
  const wrapper = mount(BoardActivity, { props: { boardId: "b1", prefix: "SOC" }, attachTo: document.body, global: { plugins: [router] } });
  await flushPromises();
  return wrapper;
}
const none = { person: null, ticket: null, kind: null };

describe("BoardActivity: only deletions (#231)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(console, "error").mockImplementation(() => {});
    queryClient.clear();
    document.body.innerHTML = "";
    vi.mocked(deletionService.list).mockResolvedValue([ticket, comment, label]);
    vi.mocked(activityService.people).mockResolvedValue([]);
  });

  it("lists what was deleted, by whom, and how long it stays", async () => {
    await mountIt("?deleted=1");
    const row = el("deletion-Ticket").textContent!;
    for (const text of ["SOC-012", "Launch", "deleted by Ann", "28 days left"]) expect(row).toContain(text);
    expect(el("deletion-Comment").textContent).toContain("Comment by Ben on SOC-012");
    expect(el("deletion-Comment").textContent).toContain("<b>Looks good</b>"); // as text
  });

  it("restores one, says where it is, and reads the list again", async () => {
    vi.mocked(deletionService.restore).mockResolvedValue(restored());
    const wrapper = await mountIt("?deleted=1");
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    await click(inRow("Ticket", "deletion-restore"));

    expect(deletionService.restore).toHaveBeenCalledExactlyOnceWith("b1", "d1", undefined);
    expect(success).toHaveBeenCalledWith("SOC-012 restored to To Do");
    expect(wrapper.emitted("restored")).toHaveLength(1);
    expect(el("deletion-Ticket")).toBeNull();
  });

  it("doesn't send a restore twice while it runs", async () => {
    let done!: (r: Restored) => void;
    vi.mocked(deletionService.restore).mockReturnValue(new Promise((resolve) => (done = resolve)));
    await mountIt("?deleted=1");
    await click(inRow("Ticket", "deletion-restore"));
    // Not `disabled`: the button would lose the keyboard's focus.
    expect(inRow("Ticket", "deletion-restore").getAttribute("aria-disabled")).toBe("true");
    expect(inRow("Label", "deletion-restore").getAttribute("aria-disabled")).toBe("false");
    await click(inRow("Ticket", "deletion-restore"));
    await click(inRow("Ticket", "deletion-remove"));
    expect(document.querySelector("[role=alertdialog]")).toBeNull();
    done(restored());
    await flushPromises();
    expect(deletionService.restore).toHaveBeenCalledTimes(1);
    expect(inRow("Ticket", "deletion-restore").getAttribute("aria-disabled")).toBe("false");
  });

  it("keeps the keyboard's place when a row goes: the next one, the last one, or the tab when there are none left", async () => {
    vi.mocked(deletionService.restore).mockResolvedValue(restored());
    await mountIt("?deleted=1");
    const restoreIt = async (kind: string, left: Deletion[]) => {
      vi.mocked(deletionService.list).mockResolvedValue(left);
      inRow(kind, "deletion-restore").focus();
      await click(inRow(kind, "deletion-restore"));
    };
    await restoreIt("Ticket", [{ ...comment, ticketDeleted: false }, label]);
    expect(document.activeElement).toBe(el("deletion-Comment"));
    await restoreIt("Label", [{ ...comment, ticketDeleted: false }]);
    expect(document.activeElement).toBe(el("deletion-Comment"));
    await restoreIt("Comment", []);
    expect(document.activeElement).toBe(el("activity"));
  });

  it("keeps the keyboard's place after the question before deleting for good", async () => {
    await mountIt("?deleted=1");
    vi.mocked(deletionService.list).mockResolvedValue([{ ...comment, ticketDeleted: false }, label]);
    inRow("Ticket", "deletion-remove").focus();
    await click(inRow("Ticket", "deletion-remove"));
    el("deletion-remove-confirm").focus();
    await click(el("deletion-remove-confirm"));
    await vi.waitFor(() => expect(document.activeElement).toBe(el("deletion-Comment")));
  });

  it("leaves the focus alone when it is somewhere else by then", async () => {
    vi.mocked(deletionService.restore).mockResolvedValue(restored());
    await mountIt("?deleted=1");
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    inRow("Ticket", "deletion-restore").click();
    el("activity-ticket").focus();
    await flushPromises();
    expect(el("deletion-Ticket")).toBeNull();
    expect(document.activeElement).toBe(el("activity-ticket"));
  });

  it("keeps a comment waiting for its deleted ticket, and says so", async () => {
    await mountIt("?deleted=1");
    expect(inRow("Comment", "deletion-restore").disabled).toBe(true);
    expect(el("deletion-ticket-first").textContent).toContain("SOC-012 is deleted too. Restore that first.");
    expect(inRow("Comment", "deletion-remove").disabled).toBe(false);
  });

  it("asks for another name when it is in use again, and again when that one is too", async () => {
    const taken = refused(409, "LABEL_NAME_TAKEN", "This board already has a label with that name.");
    vi.mocked(deletionService.restore).mockRejectedValueOnce(taken).mockRejectedValueOnce(taken).mockResolvedValue(restored({ kind: "Label", name: "Video 3" }));
    await mountIt("?deleted=1");
    await click(inRow("Label", "deletion-restore"));
    expect(error).not.toHaveBeenCalled();
    expect(el("restore-name-dialog").textContent).toContain("This board has a new label called Video. Choose another name");
    const input = el<HTMLInputElement>("restore-name");
    expect(input.value).toBe("Video");
    expect(input.maxLength).toBe(30); // a label's limit

    const submit = async (name: string) => {
      input.value = name;
      input.dispatchEvent(new Event("input"));
      await flushPromises();
      document.querySelector("form")!.dispatchEvent(new Event("submit", { cancelable: true }));
      await flushPromises();
    };
    await submit("  ");
    expect(document.querySelector("#restore-name-error")!.textContent).toContain("Give it a name.");
    expect(deletionService.restore).toHaveBeenCalledTimes(1);
    await submit("Video 2");
    expect(document.querySelector("#restore-name-error")!.textContent).toContain("already has a label");
    await submit("Video 3");
    expect(deletionService.restore).toHaveBeenLastCalledWith("b1", "d3", "Video 3");
    expect(success).toHaveBeenCalledWith("Video 3 restored");
    expect(el("restore-name-dialog")).toBeNull();
  });

  it("deletes for good only after asking", async () => {
    await mountIt("?deleted=1");
    await click(inRow("Ticket", "deletion-remove"));
    expect(deletionService.remove).not.toHaveBeenCalled();
    expect(document.querySelector("[role=alertdialog]")!.textContent).toContain("Delete SOC-012 for good?");
    vi.mocked(deletionService.list).mockResolvedValue([]);
    await click(el("deletion-remove-confirm"));
    expect(deletionService.remove).toHaveBeenCalledExactlyOnceWith("b1", "d1");
    expect(success).toHaveBeenCalledWith("Deleted for good");
    expect(el("activity").textContent).toContain("Nothing deleted");
  });

  it("says what went wrong, and reads the list again when someone else was first", async () => {
    vi.mocked(deletionService.restore).mockRejectedValue(refused(404, "DELETION_NOT_FOUND", "This was restored or deleted for good already."));
    await mountIt("?deleted=1");
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    await click(inRow("Ticket", "deletion-restore"));
    expect(error).toHaveBeenCalledWith("This was restored or deleted for good already.");
    expect(el("deletion-Ticket")).toBeNull();
  });

  it("shows older ones a page at a time, after the last row shown", async () => {
    const page = Array.from({ length: DELETIONS_PAGE }, (_, i) => deletion({ id: `p${i}`, kind: "Label", name: `L${i}` }));
    vi.mocked(deletionService.list).mockImplementation(async (_, __, after) => (after ? [ticket] : page));
    await mountIt("?deleted=1");
    expect(el("deletion-Ticket")).toBeNull();
    el("activity-more").focus();
    await click(el("activity-more"));
    expect(deletionService.list).toHaveBeenLastCalledWith("b1", none, page.at(-1));
    expect(document.querySelectorAll("[data-testid^=deletion-Label], [data-testid=deletion-Ticket]")).toHaveLength(DELETIONS_PAGE + 1);
    expect(el("activity-more")).toBeNull();
    expect(document.activeElement).toBe(el("deletion-Ticket")); // the button is gone: the first one it brought
  });

  it("follows what others delete and restore", async () => {
    await mountIt("?deleted=1");
    const live = vi.mocked(useLiveBoard).mock.calls.at(-1)![1];
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    live.ticketDeleted("t9", "ben");
    await vi.waitFor(() => expect(el("deletion-Ticket")).toBeNull());
  });

  it("offers to try again when it can't load", async () => {
    vi.mocked(deletionService.list).mockRejectedValue(refused(500, "UNEXPECTED", "Something went wrong."));
    const wrapper = await mountIt("?deleted=1");
    expect(wrapper.text()).toContain("Something went wrong.");
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    await click(wrapper.findAll("button").find((b) => b.text() === "Try again")!.element as HTMLElement);
    expect(el("deletion-Label")).not.toBeNull();
  });
});

const line = (over: Partial<ActivityLine>): ActivityLine => ({
  id: "l1", step: 0, createdAt: new Date().toISOString(), actor: user("Ann"), oldValue: null, newValue: null, ticketChange: null, fieldName: null,
  ticket: null, subject: null, action: null, detail: null, name: null, deletion: null, ...over,
});
const moved = line({ ticketChange: "StatusChanged", oldValue: "To Do", newValue: "Done", ticket: { key: "SOC-012", title: "Launch", isDeleted: false } });
const colour = line({ id: "l2", subject: "Label", action: "Changed", detail: "Color", name: "Video", oldValue: "Blue", newValue: "Red" });
const deleted = line({
  id: "l3", actor: null, ticketChange: "Deleted", ticket: { key: "SOC-013", title: "Old <i>one</i>", isDeleted: true }, deletion: deletion({ ticketKey: "SOC-013" }),
});
const lines = () => [...document.querySelectorAll("[data-testid=activity-line]")].map((l) => l.textContent!.replace(/\s+/g, " ").trim());

describe("BoardActivity: everything (#232)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(console, "error").mockImplementation(() => {});
    queryClient.clear();
    document.body.innerHTML = "";
    vi.mocked(activityService.list).mockResolvedValue([moved, colour, deleted]);
    vi.mocked(activityService.people).mockResolvedValue([user("6f0c1a34-0000-4000-8000-000000000001")]);
  });

  it("says who did what, with a link that opens a ticket that is still there over this tab", async () => {
    await mountIt("?kind=Tickets");
    const [first, second, third] = lines();
    expect(first).toMatch(/Ann moved this from To Do to Done.*SOC-012/);
    expect(second).toContain("Ann changed the colour of the label “Video” from Blue to Red");
    expect(third).toMatch(/Automation deleted this ticket.*SOC-013/);
    expect(third).toContain("Old <i>one</i>"); // as text
    const links = [...document.querySelectorAll<HTMLAnchorElement>("[data-testid=activity-ticket-link]")];
    expect(links.map((a) => a.getAttribute("href"))).toEqual(["/b/SOC/activity/SOC-012?kind=Tickets"]);
    expect(deletionService.list).not.toHaveBeenCalled(); // only when asked for
  });

  it("restores from the line that says it was deleted", async () => {
    vi.mocked(deletionService.restore).mockResolvedValue(restored({ ticketKey: "SOC-013" }));
    const wrapper = await mountIt();
    expect(document.querySelectorAll("[data-testid=activity-restore]")).toHaveLength(1);
    vi.mocked(activityService.list).mockResolvedValue([moved, { ...deleted, deletion: null }]);
    el("activity-restore").focus();
    await click(el("activity-restore"));
    expect(deletionService.restore).toHaveBeenCalledExactlyOnceWith("b1", "d1", undefined);
    expect(success).toHaveBeenCalledWith("SOC-013 restored to To Do");
    expect(wrapper.emitted("restored")).toHaveLength(1);
    expect(el("activity-restore")).toBeNull();
    expect(document.activeElement).toBe(document.querySelectorAll("[data-testid=activity-line]")[1]); // the line it was on
  });

  it("offers no restore while the ticket of a comment is deleted too", async () => {
    vi.mocked(activityService.list).mockResolvedValue([line({ ...deleted, ticketChange: "CommentDeleted", deletion: comment })]);
    await mountIt();
    expect(lines()).toHaveLength(1);
    expect(el("activity-restore")).toBeNull();
  });

  it("reads the filters from the address, and keeps them when showing only deletions", async () => {
    vi.mocked(deletionService.list).mockResolvedValue([]);
    const id = "6f0c1a34-0000-4000-8000-000000000001";
    const wrapper = await mountIt(`?person=${id}&ticket=soc-012&kind=Labels&assignee=me`);
    const filters = { person: id, ticket: 12, kind: "Labels" };
    expect(activityService.list).toHaveBeenLastCalledWith("b1", filters, undefined);
    expect(el<HTMLInputElement>("activity-ticket").value).toBe("SOC-012");
    expect(el("activity-kind").textContent).toContain("Labels");

    await click(el("activity-deleted"));
    expect(deletionService.list).toHaveBeenLastCalledWith("b1", filters, undefined);
    expect(wrapper.vm.$route.query).toEqual({ person: id, ticket: "12", kind: "Labels", assignee: "me", deleted: "1" });
    expect(el("empty-state").textContent).toContain("Nothing found");
    await click(el("activity-clear-empty"));
    expect(wrapper.vm.$route.query).toEqual({ assignee: "me", deleted: "1" });
    expect(el("empty-state").textContent).toContain("Nothing deleted");
    await click(el("activity-clear"));
    expect(wrapper.vm.$route.query).toEqual({ assignee: "me" });
    expect(lines()).toHaveLength(3);
  });

  it("finds a ticket by its key or number, and says when it is neither", async () => {
    const wrapper = await mountIt();
    const type = async (value: string) => {
      const input = el<HTMLInputElement>("activity-ticket");
      input.value = value;
      input.dispatchEvent(new Event("input"));
      await flushPromises();
      input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter" }));
      await flushPromises();
    };
    await type("7");
    expect(wrapper.vm.$route.query).toEqual({ ticket: "7" });
    expect(el<HTMLInputElement>("activity-ticket").value).toBe("7"); // not rewritten while typing
    await type("HR-003");
    expect(el("activity-ticket-hint").textContent).toContain("like SOC-012");
    expect(wrapper.vm.$route.query).toEqual({});
    await type("");
    expect(el("activity-ticket-hint")).toBeNull();
  });

  it("lists who did something in the filter, and the app itself", async () => {
    const wrapper = await mountIt();
    el("activity-person").dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
    await flushPromises();
    expect(document.querySelectorAll("[data-testid=activity-person-option]")).toHaveLength(1);
    await click(el("activity-automation"));
    expect(wrapper.vm.$route.query).toEqual({ person: "automation" });
    expect(activityService.list).toHaveBeenLastCalledWith("b1", { ...none, person: "automation" }, undefined);
    expect(el("activity-person").textContent).toContain("Automation");
  });

  it("shows older lines a page at a time, after the last one shown", async () => {
    const page = Array.from({ length: ACTIVITY_PAGE }, (_, i) => line({ ...colour, id: `p${i}` }));
    vi.mocked(activityService.list).mockImplementation(async (_, __, after) => (after ? [moved] : page));
    await mountIt();
    await click(el("activity-more"));
    expect(activityService.list).toHaveBeenLastCalledWith("b1", none, page.at(-1));
    expect(lines()).toHaveLength(ACTIVITY_PAGE + 1);
    expect(el("activity-more")).toBeNull();
  });

  it("doesn't say there is nothing while the next filter loads", async () => {
    vi.mocked(activityService.list).mockResolvedValue([]);
    await mountIt("?kind=Files");
    let answer!: (l: ActivityLine[]) => void;
    vi.mocked(activityService.list).mockReturnValue(new Promise((resolve) => (answer = resolve)));
    await click(el("activity-clear-empty"));
    expect(el("empty-state")).toBeNull();
    expect(document.querySelector("[aria-busy=true]")).not.toBeNull();
    answer([moved]);
    await flushPromises();
    expect(lines()).toHaveLength(1);
  });

  it("follows the board, and reads a burst of changes once", async () => {
    await mountIt();
    const live = vi.mocked(useLiveBoard).mock.calls.at(-1)![1];
    vi.mocked(activityService.list).mockClear().mockResolvedValue([moved, colour]);
    for (let i = 0; i < 20; i++) live.boardChanged();
    await vi.waitFor(() => expect(lines()).toHaveLength(2));
    expect(activityService.list).toHaveBeenCalledTimes(1);
  });

  it("says so on a board where nothing happened, and when it can't load", async () => {
    vi.mocked(activityService.list).mockResolvedValue([]);
    const wrapper = await mountIt();
    expect(el("empty-state").textContent).toContain("Nothing happened yet");
    wrapper.unmount();
    queryClient.clear();
    vi.mocked(activityService.list).mockRejectedValue(refused(500, "UNEXPECTED", "Something went wrong."));
    expect((await mountIt()).text()).toContain("Something went wrong.");
  });
});
