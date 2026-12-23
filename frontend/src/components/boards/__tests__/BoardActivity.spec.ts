import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import BoardActivity from "@/components/boards/BoardActivity.vue";
import { queryClient } from "@/lib/queryClient";
import { DELETIONS_PAGE, deletionService, type Deletion, type Restored } from "@/services/deletions";
import { useLiveBoard } from "@/composables/useLiveBoard";

// The real TanStack client on top of mocked requests; the query options of the module read the same mocked service.
vi.mock("@/services/deletions", async (orig) => {
  const real = await orig<typeof import("@/services/deletions")>();
  for (const name of Object.keys(real.deletionService) as (keyof typeof real.deletionService)[]) real.deletionService[name] = vi.fn() as never;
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
async function mountIt() {
  const wrapper = mount(BoardActivity, { props: { boardId: "b1" }, attachTo: document.body });
  await flushPromises();
  return wrapper;
}

describe("BoardActivity (#231)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(console, "error").mockImplementation(() => {});
    queryClient.clear();
    document.body.innerHTML = "";
    vi.mocked(deletionService.list).mockResolvedValue([ticket, comment, label]);
  });

  it("lists what was deleted, by whom, and how long it stays", async () => {
    await mountIt();
    const row = el("deletion-Ticket").textContent!;
    for (const text of ["SOC-012", "Launch", "deleted by Ann", "28 days left"]) expect(row).toContain(text);
    expect(el("deletion-Comment").textContent).toContain("Comment by Ben on SOC-012");
    expect(el("deletion-Comment").textContent).toContain("<b>Looks good</b>"); // as text
  });

  it("restores one, says where it is, and reads the list again", async () => {
    vi.mocked(deletionService.restore).mockResolvedValue(restored());
    const wrapper = await mountIt();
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
    await mountIt();
    await click(inRow("Ticket", "deletion-restore"));
    expect(inRow("Ticket", "deletion-restore").disabled).toBe(true);
    expect(inRow("Label", "deletion-restore").disabled).toBe(false);
    await click(inRow("Ticket", "deletion-restore"));
    done(restored());
    await flushPromises();
    expect(deletionService.restore).toHaveBeenCalledTimes(1);
    expect(inRow("Ticket", "deletion-restore").disabled).toBe(false);
  });

  it("keeps a comment waiting for its deleted ticket, and says so", async () => {
    await mountIt();
    expect(inRow("Comment", "deletion-restore").disabled).toBe(true);
    expect(el("deletion-ticket-first").textContent).toContain("SOC-012 is deleted too. Restore that first.");
    expect(inRow("Comment", "deletion-remove").disabled).toBe(false);
  });

  it("asks for another name when it is in use again, and again when that one is too", async () => {
    const taken = refused(409, "LABEL_NAME_TAKEN", "This board already has a label with that name.");
    vi.mocked(deletionService.restore).mockRejectedValueOnce(taken).mockRejectedValueOnce(taken).mockResolvedValue(restored({ kind: "Label", name: "Video 3" }));
    await mountIt();
    await click(inRow("Label", "deletion-restore"));
    expect(error).not.toHaveBeenCalled();
    expect(el("restore-name-dialog").textContent).toContain("This board has a new label called Video. Choose another name");
    const input = el<HTMLInputElement>("restore-name");
    expect(input.value).toBe("Video");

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
    await mountIt();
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
    await mountIt();
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    await click(inRow("Ticket", "deletion-restore"));
    expect(error).toHaveBeenCalledWith("This was restored or deleted for good already.");
    expect(el("deletion-Ticket")).toBeNull();
  });

  it("shows older ones a page at a time, after the last row shown", async () => {
    const page = Array.from({ length: DELETIONS_PAGE }, (_, i) => deletion({ id: `p${i}`, kind: "Label", name: `L${i}` }));
    vi.mocked(deletionService.list).mockImplementation(async (_, after) => (after ? [ticket] : page));
    await mountIt();
    expect(el("deletion-Ticket")).toBeNull();
    await click(el("deletions-more"));
    expect(deletionService.list).toHaveBeenLastCalledWith("b1", page.at(-1));
    expect(document.querySelectorAll("[data-testid^=deletion-Label], [data-testid=deletion-Ticket]")).toHaveLength(DELETIONS_PAGE + 1);
    expect(el("deletions-more")).toBeNull();
  });

  it("follows what others delete and restore", async () => {
    await mountIt();
    const live = vi.mocked(useLiveBoard).mock.calls.at(-1)![1];
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    live.ticketDeleted("t9", "ben");
    await flushPromises();
    expect(el("deletion-Ticket")).toBeNull();
  });

  it("offers to try again when it can't load", async () => {
    vi.mocked(deletionService.list).mockRejectedValue(refused(500, "UNEXPECTED", "Something went wrong."));
    const wrapper = await mountIt();
    expect(wrapper.text()).toContain("Something went wrong.");
    vi.mocked(deletionService.list).mockResolvedValue([label]);
    await click(wrapper.get("button").element as HTMLElement);
    expect(el("deletion-Label")).not.toBeNull();
  });
});
