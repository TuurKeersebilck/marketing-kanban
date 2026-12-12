import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { defineComponent, h } from "vue";
import TicketTimeline from "@/components/tickets/TicketTimeline.vue";
import { commentService, type Comment } from "@/services/comments";
import { ticketService } from "@/services/tickets";
import type { TicketActivity } from "@/lib/activity";

vi.mock("@/services/comments", async (orig) => ({
  ...(await orig<typeof import("@/services/comments")>()),
  commentService: { list: vi.fn(), add: vi.fn(), edit: vi.fn(), remove: vi.fn() },
}));
vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: { activity: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

// Tiptap itself is tested by its authors: a textarea that speaks the editor's events.
const clear = vi.fn();
vi.mock("@/components/tickets/CommentEditor.vue", () => ({
  __esModule: true, // what defineAsyncComponent looks for to take `default`
  default: defineComponent({
    props: { content: { type: String, default: "" }, testid: { type: String, default: "comment-editor" } },
    emits: ["update:content", "submit", "cancel"],
    setup(props, { emit, slots, expose }) {
      expose({ clear, focus: vi.fn() });
      return () => h("div", [
        h("textarea", {
          "data-testid": props.testid,
          value: props.content,
          onInput: (e: Event) => emit("update:content", (e.target as HTMLTextAreaElement).value || null),
        }),
        slots.default?.(),
      ]);
    },
  }),
}));

const comment = (over: Partial<Comment> = {}): Comment => ({
  id: "c1", ticketId: "t1", author: { id: "u1", displayName: "Ann Smith", isDisabled: false }, body: "<p>Looks good</p>",
  createdAt: "2026-12-11T09:00:00Z", editedAt: null, canEdit: true, canDelete: true, ...over,
});

async function mountComments(canComment = true) {
  const wrapper = mount(TicketTimeline, { props: { boardId: "b1", ticketId: "t1", canComment, revision: "7" }, attachTo: document.body });
  await flushPromises();
  return wrapper;
}

async function type(wrapper: ReturnType<typeof mount>, testid: string, value: string) {
  await wrapper.find(`[data-testid=${testid}]`).setValue(value);
}

const change = (over: Partial<TicketActivity> = {}): TicketActivity => ({
  id: "a1", type: "StatusChanged", actor: { id: "u1", displayName: "Anna" }, oldValue: "To Do", newValue: "In Progress",
  createdAt: "2026-12-11T08:00:00Z", ...over,
});

describe("TicketTimeline", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(commentService.list).mockResolvedValue([]);
    vi.mocked(ticketService.activity).mockResolvedValue([]);
  });
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("names changes the app made itself Automation", async () => {
    vi.mocked(ticketService.activity).mockResolvedValue([change({ type: "CreatedByRecurrence", actor: null, oldValue: null, newValue: "Weekly report" })]);
    const wrapper = await mountComments();

    expect(wrapper.find("[data-testid=change-a1]").text()).toContain("Automation created this ticket from the recurring ticket “Weekly report”");
    wrapper.unmount();
  });

  it("lists the comments with author, server HTML and an edited marker", async () => {
    vi.mocked(commentService.list).mockResolvedValue([
      comment({ id: "c2", body: "<p><strong>Second</strong></p>", editedAt: "2026-12-11T10:00:00Z" }),
      comment({ id: "c1", author: { id: "u2", displayName: "Bob", isDisabled: true }, canEdit: false, canDelete: false }),
    ]);
    const wrapper = await mountComments();

    expect(commentService.list).toHaveBeenCalledWith("b1", "t1");
    const items = wrapper.findAll("li");
    expect(items).toHaveLength(2);
    expect(items[0]!.text()).toContain("Ann Smith");
    expect(items[0]!.find("[data-testid=comment-body]").html()).toContain("<strong>Second</strong>");
    expect(items[0]!.text()).toContain("(edited)");
    expect(items[1]!.text()).toContain("(disabled)");
    expect(items[1]!.text()).not.toContain("(edited)");
    wrapper.unmount();
  });

  it("offers edit and delete only where the server allows them", async () => {
    vi.mocked(commentService.list).mockResolvedValue([
      comment({ id: "mine" }),
      comment({ id: "theirs", canEdit: false, canDelete: true }),
      comment({ id: "locked", canEdit: false, canDelete: false }),
    ]);
    const wrapper = await mountComments();

    const actions = (id: string) => ({
      edit: wrapper.find(`[data-testid=comment-${id}] [data-testid=comment-edit]`).exists(),
      del: wrapper.find(`[data-testid=comment-${id}] [data-testid=comment-delete]`).exists(),
    });
    expect(actions("mine")).toEqual({ edit: true, del: true });
    expect(actions("theirs")).toEqual({ edit: false, del: true });
    expect(actions("locked")).toEqual({ edit: false, del: false });
    wrapper.unmount();
  });

  it("posts a comment, puts it on top and empties the box", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment()]);
    vi.mocked(commentService.add).mockResolvedValue(comment({ id: "c9", body: "<p>New</p>" }));
    const wrapper = await mountComments();
    const post = () => wrapper.find("[data-testid=comment-post]");
    expect(post().attributes("disabled")).toBeDefined(); // nothing typed

    await type(wrapper, "comment-editor", "<p>New</p>");
    await post().trigger("click");
    await flushPromises();

    expect(commentService.add).toHaveBeenCalledWith("b1", "t1", "<p>New</p>");
    expect(wrapper.findAll("li")[0]!.attributes("data-testid")).toBe("comment-c9");
    expect(clear).toHaveBeenCalled();
    expect(post().attributes("disabled")).toBeDefined();
    wrapper.unmount();
  });

  it("keeps the text when posting fails", async () => {
    vi.mocked(commentService.add).mockRejectedValue({
      isAxiosError: true, response: { status: 409, data: { code: "TICKET_ARCHIVED", message: "Archived tickets are read-only." } },
    });
    const wrapper = await mountComments();

    await type(wrapper, "comment-editor", "<p>Hello</p>");
    await wrapper.find("[data-testid=comment-post]").trigger("click");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("Archived tickets are read-only.");
    expect(clear).not.toHaveBeenCalled();
    expect(wrapper.find("[data-testid=comment-post]").attributes("disabled")).toBeUndefined();
    wrapper.unmount();
  });

  it("says why the server refused the text", async () => {
    vi.mocked(commentService.add).mockRejectedValue({
      isAxiosError: true,
      response: { status: 400, data: { code: "VALIDATION_FAILED", message: "Some fields are invalid.", errors: { body: ["This comment is too long."] } } },
    });
    const wrapper = await mountComments();

    await type(wrapper, "comment-editor", "<p>Long</p>");
    await wrapper.find("[data-testid=comment-post]").trigger("click");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("This comment is too long.");
    wrapper.unmount();
  });

  it("closes an open edit when the ticket is archived meanwhile", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment()]);
    const wrapper = await mountComments();
    await wrapper.find("[data-testid=comment-edit]").trigger("click");
    await flushPromises();
    expect(wrapper.find("[data-testid=comment-edit-editor]").exists()).toBe(true);

    vi.mocked(commentService.list).mockResolvedValue([comment({ canEdit: false, canDelete: false })]);
    await wrapper.setProps({ canComment: false });
    await flushPromises();

    expect(wrapper.find("[data-testid=comment-edit-editor]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("edits in place", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment()]);
    vi.mocked(commentService.edit).mockResolvedValue(comment({ body: "<p>Changed</p>", editedAt: "2026-12-11T10:00:00Z" }));
    const wrapper = await mountComments();

    await wrapper.find("[data-testid=comment-edit]").trigger("click");
    await flushPromises();
    await type(wrapper, "comment-edit-editor", "<p>Changed</p>");
    await wrapper.find("[data-testid=comment-save]").trigger("click");
    await flushPromises();

    expect(commentService.edit).toHaveBeenCalledWith("b1", "c1", "<p>Changed</p>");
    expect(wrapper.find("[data-testid=comment-edit-editor]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=comment-body]").html()).toContain("Changed");
    wrapper.unmount();
  });

  it("deletes after a confirm", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment()]);
    vi.mocked(commentService.remove).mockResolvedValue();
    const wrapper = await mountComments();

    await wrapper.find("[data-testid=comment-delete]").trigger("click");
    await flushPromises();
    expect(commentService.remove).not.toHaveBeenCalled();
    document.querySelector<HTMLElement>("[data-testid=comment-delete-confirm]")!.click();
    await flushPromises();

    expect(commentService.remove).toHaveBeenCalledWith("b1", "c1");
    expect(ticketService.activity).toHaveBeenCalledTimes(2); // "deleted a comment" is read back
    expect(wrapper.findAll("li")).toHaveLength(0);
    expect(wrapper.text()).toContain("Nothing yet.");
    wrapper.unmount();
  });

  it("has no box to write in without the right to comment", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment({ canEdit: false, canDelete: false })]);
    const wrapper = await mountComments(false);

    expect(wrapper.find("[data-testid=comment-editor]").exists()).toBe(false);
    expect(wrapper.findAll("li")).toHaveLength(1);
    wrapper.unmount();
  });

  it("mixes comments and changes newest first, without a row for the comment itself", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment({ createdAt: "2026-12-11T09:00:00Z" })]);
    vi.mocked(ticketService.activity).mockResolvedValue([
      change({ id: "added", type: "CommentAdded", oldValue: null, newValue: null, createdAt: "2026-12-11T09:00:00Z" }),
      change({ id: "moved", createdAt: "2026-12-11T08:30:00Z" }),
      change({ id: "created", type: "Created", oldValue: null, newValue: "Launch", createdAt: "2026-12-11T08:00:00Z" }),
    ]);
    const wrapper = await mountComments();

    expect(wrapper.findAll("li").map((li) => li.attributes("data-testid"))).toEqual(["comment-c1", "change-moved", "change-created"]);
    expect(wrapper.find("[data-testid=change-moved]").text()).toContain("Anna moved this from To Do to In Progress");
    wrapper.unmount();
  });

  it("folds a long run of changes and opens it", async () => {
    vi.mocked(ticketService.activity).mockResolvedValue(
      [5, 4, 3, 2, 1].map((n) => change({ id: `a${n}`, createdAt: `2026-12-11T08:0${n}:00Z` })),
    );
    const wrapper = await mountComments();

    expect(wrapper.findAll("[data-testid^=change-]")).toHaveLength(2);
    await wrapper.find("[data-testid=timeline-fold]").trigger("click");
    expect(wrapper.findAll("[data-testid^=change-]")).toHaveLength(5);
    expect(wrapper.find("[data-testid=timeline-fold]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("reads the changes again when the ticket changes", async () => {
    const wrapper = await mountComments();
    expect(ticketService.activity).toHaveBeenCalledTimes(1);

    vi.mocked(ticketService.activity).mockResolvedValue([change()]);
    await wrapper.setProps({ revision: "8" });
    await flushPromises();

    expect(ticketService.activity).toHaveBeenCalledTimes(2);
    expect(commentService.list).toHaveBeenCalledTimes(1); // comments didn't change
    expect(wrapper.find("[data-testid=change-a1]").exists()).toBe(true);
    wrapper.unmount();
  });

  it("still shows the comments when the changes can't be read", async () => {
    vi.mocked(commentService.list).mockResolvedValue([comment()]);
    vi.mocked(ticketService.activity).mockRejectedValue({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Boom" } } });
    const wrapper = await mountComments();

    expect(wrapper.find("[data-testid=comment-c1]").exists()).toBe(true);
    wrapper.unmount();
  });

  it("doesn't let the first load's changes overwrite newer ones", async () => {
    let finishFirst!: (v: TicketActivity[]) => void;
    vi.mocked(ticketService.activity)
      .mockImplementationOnce(() => new Promise((r) => (finishFirst = r)))
      .mockResolvedValueOnce([change({ id: "newer" })]);
    const wrapper = mount(TicketTimeline, { props: { boardId: "b1", ticketId: "t1", canComment: true, revision: "7" } });
    await wrapper.setProps({ revision: "8" });
    await flushPromises();
    finishFirst([change({ id: "older" })]);
    await flushPromises();

    expect(wrapper.find("[data-testid=change-newer]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=change-older]").exists()).toBe(false);
    wrapper.unmount();
  });
});
