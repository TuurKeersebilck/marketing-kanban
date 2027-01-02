import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Editor } from "@tiptap/core";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import TicketPanel from "@/components/tickets/TicketPanel.vue";
import { useAuthStore } from "@/stores/auth";
import type { Board, BoardPermission } from "@/services/boards";
import { ticketService, type Ticket } from "@/services/tickets";
import { descriptionTemplateService } from "@/services/descriptionTemplates";
import { labelService } from "@/services/labels";
import { attachmentService } from "@/services/attachments";
import { commentService } from "@/services/comments";

vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: {
    list: vi.fn(), get: vi.fn(), getByNumber: vi.fn(), create: vi.fn(), update: vi.fn(),
    activity: vi.fn().mockResolvedValue([]), addWatcher: vi.fn(), removeWatcher: vi.fn(), setReporter: vi.fn(), setField: vi.fn(), move: vi.fn(), addLabel: vi.fn(), removeLabel: vi.fn(), assign: vi.fn(), unassign: vi.fn(), assignable: vi.fn(), archive: vi.fn(), restore: vi.fn(), remove: vi.fn(), duplicate: vi.fn(),
  },
}));
vi.mock("@/services/labels", async (orig) => ({
  ...(await orig<typeof import("@/services/labels")>()),
  labelService: { create: vi.fn() },
}));
vi.mock("@/services/descriptionTemplates", () => ({ descriptionTemplateService: { list: vi.fn().mockResolvedValue([]) } }));
vi.mock("@/services/attachments", async (orig) => ({
  ...(await orig<typeof import("@/services/attachments")>()),
  attachmentService: { list: vi.fn().mockResolvedValue([]), upload: vi.fn(), remove: vi.fn() },
}));
vi.mock("@/services/comments", async (orig) => ({
  ...(await orig<typeof import("@/services/comments")>()),
  commentService: { list: vi.fn().mockResolvedValue([]), add: vi.fn(), edit: vi.fn(), remove: vi.fn() },
}));
const success = vi.fn();
const successWithUndo = vi.fn();
const error = vi.fn();
const info = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, successWithUndo, error, info, infoLong: info }) }));
const copyText = vi.fn();
vi.mock("@/lib/ticketLink", async (orig) => ({ ...(await orig<typeof import("@/lib/ticketLink")>()), copyText: (t: string) => copyText(t) }));

const board = (permissions: BoardPermission[] = ["BoardView", "TicketCreate", "TicketEdit", "TicketDelete"]): Board => ({
  id: "b1", name: "Social", subtitle: null, prefix: "SOC", isArchived: false, prefixLocked: true, permissions,
  fields: ["assignees", "reporter", "labels", "dueDate", "priority"].map((key) => ({ key, isHidden: false })),
  columns: [
    { id: "bl", name: "Backlog", category: "Backlog", position: "a0" },
    { id: "todo", name: "To Do", category: "Unstarted", position: "a1" },
  ],
});

const ticket = (over: Partial<Ticket> = {}): Ticket => ({
  id: "t1", boardId: "b1", columnId: "todo", number: 12, key: "SOC-012", title: "Launch post", description: null, dueDate: null,
  priority: null, position: "a0", isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "u1", displayName: "Ann" },
  createdAt: "2026-12-11T09:00:00Z", updatedAt: "2026-12-11T09:00:00Z", version: 7, assignees: [], labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 }, ...over,
});

const conflict = {
  isAxiosError: true,
  response: { status: 409, data: { code: "TICKET_CHANGED", message: "Someone else changed this ticket." } },
};

async function mountPanel(b = board()) {
  const wrapper = mount(TicketPanel, { props: { board: b, number: 12 }, attachTo: document.body });
  await flushPromises();
  return wrapper;
}
const inBody = <T extends HTMLElement = HTMLElement>(selector: string) => document.querySelector<T>(selector);

async function typeTitle(value: string) {
  const input = inBody<HTMLInputElement>("[data-testid=ticket-title]")!;
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await flushPromises();
  return input;
}

describe("ticket panel size (#191)", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.mocked(ticketService.getByNumber).mockReset().mockResolvedValue(ticket());
  });
  const size = () => inBody("[data-testid=ticket-panel]")!.dataset.size;

  it("opens at two thirds, and remembers full screen for the next ticket", async () => {
    let wrapper = await mountPanel();
    expect(size()).toBe("wide");
    const button = inBody("[data-testid=panel-size]")!;
    expect(button.getAttribute("aria-label")).toBe("Show the ticket full screen");
    expect(button.className).toContain("max-sm:hidden"); // a phone always has the full screen

    button.click();
    await flushPromises();
    expect(size()).toBe("full");
    expect(button.getAttribute("aria-label")).toBe("Make the ticket smaller");
    wrapper.unmount();

    wrapper = await mountPanel();
    expect(size()).toBe("full");
    inBody("[data-testid=panel-size]")!.click();
    await flushPromises();
    expect(size()).toBe("wide");
    wrapper.unmount();
  });

  it("falls back to two thirds for a stored value it doesn't know", async () => {
    localStorage.setItem("mk.ticketPanelSize", "huge");
    const wrapper = await mountPanel();
    expect(size()).toBe("wide");
    wrapper.unmount();
  });
});

describe("TicketPanel", () => {
  beforeEach(() => {
    // reset, not clear: queued mockImplementationOnce answers from a failed test must not leak into the next
    vi.resetAllMocks();
    setActivePinia(createPinia());
    useAuthStore().user = {
      id: "me", email: "me@example.test", displayName: "Me", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true,
    };
    vi.mocked(descriptionTemplateService.list).mockResolvedValue([]);
    vi.mocked(attachmentService.list).mockResolvedValue([]);
    vi.mocked(commentService.list).mockResolvedValue([]);
    vi.mocked(ticketService.activity).mockResolvedValue([]);
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket());
  });
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("loads the ticket by its number and shows key, title and status", async () => {
    const wrapper = await mountPanel();

    expect(ticketService.getByNumber).toHaveBeenCalledWith("b1", 12);
    expect(inBody("[data-testid=ticket-key]")!.textContent).toContain("SOC-012");
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch post");
    expect(inBody("[data-testid=ticket-status-select]")!.textContent).toContain("To Do");
    wrapper.unmount();
  });

  it("moves to the bottom of a new status column, keeping a half-typed title and taking the new version", async () => {
    vi.mocked(ticketService.move).mockResolvedValue(ticket({ columnId: "bl", version: 8 }));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ columnId: "bl", title: "Launch video", version: 9 }));
    const wrapper = await mountPanel();
    const vm = wrapper.vm as unknown as { onStatus: (v: string) => Promise<void> };

    await typeTitle("Launch vid");
    await vm.onStatus("bl");
    await flushPromises();

    expect(ticketService.move).toHaveBeenCalledWith("b1", "t1", "bl", null, null);
    expect(wrapper.emitted("changed")![0]![0]).toMatchObject({ columnId: "bl" });
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch vid");
    // The next save sends the version the move returned, not the one read at load.
    await typeTitle("Launch video");
    inBody("[data-testid=ticket-title]")!.dispatchEvent(new Event("blur"));
    await flushPromises();
    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Launch video", description: null, dueDate: null, priority: null }, 8);
    wrapper.unmount();
  });

  it("saves a title committed while a status move ran, once the move is done", async () => {
    let finishMove!: (t: Ticket) => void;
    vi.mocked(ticketService.move).mockImplementation(() => new Promise((r) => (finishMove = r)));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ columnId: "bl", title: "Renamed", version: 9 }));
    const wrapper = await mountPanel();
    const vm = wrapper.vm as unknown as { onStatus: (v: string) => Promise<void> };

    const moving = vm.onStatus("bl");
    await typeTitle("Renamed");
    inBody("[data-testid=ticket-title]")!.dispatchEvent(new Event("blur"));
    await flushPromises();
    expect(ticketService.update).not.toHaveBeenCalled(); // busy: skipped for now
    finishMove(ticket({ columnId: "bl", version: 8 }));
    await moving;
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Renamed", description: null, dueDate: null, priority: null }, 8);
    wrapper.unmount();
  });

  it("reloads the ticket when a status move hits an archived ticket", async () => {
    vi.mocked(ticketService.move).mockRejectedValue({
      isAxiosError: true, response: { status: 409, data: { code: "TICKET_ARCHIVED", message: "Archived tickets are read-only." } },
    });
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ isArchived: true, version: 8 }));
    const wrapper = await mountPanel();

    await (wrapper.vm as unknown as { onStatus: (v: string) => Promise<void> }).onStatus("bl");
    await flushPromises();

    expect(ticketService.get).toHaveBeenCalledWith("b1", "t1");
    expect(inBody("[data-testid=ticket-status-select]")).toBeNull(); // read-only now
    wrapper.unmount();
  });

  it("takes a field someone else changed just before a label change, instead of putting the old one back", async () => {
    vi.mocked(ticketService.addLabel).mockResolvedValue(ticket({ dueDate: "2026-12-31", version: 9 }));
    const wrapper = await mountPanel();
    await (wrapper.vm as unknown as { onToggleLabel: (id: string, on: boolean) => Promise<void> }).onToggleLabel("l1", true);
    await flushPromises();

    expect(inBody<HTMLInputElement>("[data-testid=ticket-due]")!.value).toBe("2026-12-31");
    expect(ticketService.update).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("assigns and unassigns without touching a half-typed title, taking the new version", async () => {
    const ann = { id: "u1", displayName: "Ann", isDisabled: false };
    vi.mocked(ticketService.assign).mockResolvedValue(ticket({ assignees: [ann], version: 8 }));
    vi.mocked(ticketService.unassign).mockResolvedValue(ticket({ assignees: [], labels: [], version: 9 }));
    const wrapper = await mountPanel();
    const vm = wrapper.vm as unknown as { onToggleAssignee: (id: string, on: boolean) => Promise<void> };

    await typeTitle("Launch p");
    await vm.onToggleAssignee("u1", true);
    expect(inBody("[data-testid=ticket-assignees]")!.textContent).toContain("Ann");
    await vm.onToggleAssignee("u1", false);

    expect(ticketService.assign).toHaveBeenCalledWith("b1", "t1", "u1");
    expect(ticketService.unassign).toHaveBeenCalledWith("b1", "t1", "u1");
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch p");
    expect(wrapper.emitted("changed")).toHaveLength(2);
    wrapper.unmount();
  });

  it("adds and removes labels, keeping a half-typed title, and reloads when the label is gone", async () => {
    const video = { id: "l1", name: "Video", color: "Red" as const };
    vi.mocked(ticketService.addLabel).mockResolvedValue(ticket({ labels: [video], version: 8 }));
    vi.mocked(ticketService.removeLabel).mockRejectedValue({
      isAxiosError: true, response: { status: 404, data: { code: "LABEL_NOT_FOUND", message: "Label not found." } },
    });
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ labels: [], version: 9 }));
    const wrapper = await mountPanel();
    const vm = wrapper.vm as unknown as { onToggleLabel: (id: string, on: boolean) => Promise<void> };

    await typeTitle("Launch p");
    await vm.onToggleLabel("l1", true);
    expect(inBody("[data-testid=ticket-labels]")!.textContent).toContain("Video");
    await vm.onToggleLabel("l1", false);

    expect(ticketService.addLabel).toHaveBeenCalledWith("b1", "t1", "l1");
    expect(error).toHaveBeenCalledWith("Label not found.");
    expect(wrapper.emitted("close")).toBeUndefined(); // a missing label isn't a missing ticket
    expect(wrapper.emitted("labelsStale")).toHaveLength(1);
    expect(inBody("[data-testid=ticket-labels]")!.textContent).not.toContain("Video"); // reloaded
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch p");
    wrapper.unmount();
  });

  it("shows the status as text without TicketEdit, and doesn't move", async () => {
    const wrapper = await mountPanel(board(["BoardView"]));
    const vm = wrapper.vm as unknown as { onStatus: (v: string) => Promise<void> };

    expect(inBody("[data-testid=ticket-status]")!.textContent).toContain("To Do");
    expect(inBody("[data-testid=ticket-status-select]")).toBeNull();
    await vm.onStatus("bl");
    expect(ticketService.move).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("saves an edited title on blur with the version it was read at", async () => {
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ title: "Launch video", version: 8 }));
    const wrapper = await mountPanel();

    const input = await typeTitle("  Launch video ");
    input.dispatchEvent(new Event("blur"));
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Launch video", description: null, dueDate: null, priority: null }, 7);
    expect(wrapper.emitted("changed")?.[0]?.[0]).toMatchObject({ title: "Launch video", version: 8 });
    wrapper.unmount();
  });

  it("puts an emptied title back instead of saving it", async () => {
    const wrapper = await mountPanel();

    const input = await typeTitle("   ");
    input.dispatchEvent(new Event("blur"));
    await flushPromises();

    expect(ticketService.update).not.toHaveBeenCalled();
    expect(input.value).toBe("Launch post");
    wrapper.unmount();
  });

  it("keeps typing done while a save runs and saves it next with the new version", async () => {
    let answer!: (t: Ticket) => void;
    vi.mocked(ticketService.update)
      .mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)))
      .mockResolvedValueOnce(ticket({ title: "Third", version: 9 }));
    const wrapper = await mountPanel();

    (await typeTitle("Second")).dispatchEvent(new Event("blur"));
    const input = await typeTitle("Third");
    input.dispatchEvent(new Event("blur"));
    answer(ticket({ title: "Second", version: 8 }));
    await flushPromises();

    expect(input.value).toBe("Third");
    expect(ticketService.update).toHaveBeenCalledTimes(2);
    expect(vi.mocked(ticketService.update).mock.calls[1]).toEqual(["b1", "t1", { title: "Third", description: null, dueDate: null, priority: null }, 8]);
    wrapper.unmount();
  });

  it("reloads the ticket when someone else saved first (409)", async () => {
    vi.mocked(ticketService.update).mockRejectedValue(conflict);
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ title: "Their title", version: 8 }));
    const wrapper = await mountPanel();

    (await typeTitle("My title")).dispatchEvent(new Event("blur"));
    await flushPromises();

    expect(error).toHaveBeenCalledWith(expect.stringContaining("Someone else changed this ticket"));
    expect(ticketService.get).toHaveBeenCalledWith("b1", "t1");
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Their title");
    expect(wrapper.emitted("changed")?.at(-1)?.[0]).toMatchObject({ version: 8 });
    wrapper.unmount();
  });

  type DescriptionVm = { onDescription: (html: string | null) => void; flush: () => void };

  it("autosaves the description a second after the last change", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    try {
      vi.mocked(ticketService.update).mockResolvedValue(ticket({ description: "<p>Hello</p>", version: 8 }));
      const wrapper = await mountPanel();
      const vm = wrapper.vm as unknown as DescriptionVm;

      vm.onDescription("<p>Hel</p>");
      vi.advanceTimersByTime(600);
      vm.onDescription("<p>Hello</p>");
      vi.advanceTimersByTime(600);
      await flushPromises();
      expect(ticketService.update).not.toHaveBeenCalled(); // still typing

      vi.advanceTimersByTime(400);
      await flushPromises();
      expect(ticketService.update).toHaveBeenCalledTimes(1);
      expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Launch post", description: "<p>Hello</p>", dueDate: null, priority: null }, 7);

      vm.flush(); // nothing new: no second save
      await flushPromises();
      expect(ticketService.update).toHaveBeenCalledTimes(1);
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it("keeps our change when someone else changed another field meanwhile", async () => {
    vi.mocked(ticketService.update)
      .mockRejectedValueOnce(conflict)
      .mockResolvedValueOnce(ticket({ title: "My title", priority: "High", version: 9 }));
    // A teammate set the priority (or dragged the card) after we opened it.
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ priority: "High", version: 8 }));
    const wrapper = await mountPanel();

    (await typeTitle("My title")).dispatchEvent(new Event("blur"));
    await flushPromises();

    expect(error).not.toHaveBeenCalled();
    expect(ticketService.update).toHaveBeenLastCalledWith("b1", "t1", { title: "My title", description: null, dueDate: null, priority: "High" }, 8);
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("My title");
    expect(wrapper.emitted("changed")?.at(-1)?.[0]).toMatchObject({ version: 9 });
    wrapper.unmount();
  });

  it("reloads instead of merging when both changed the description", async () => {
    vi.mocked(ticketService.update).mockRejectedValue(conflict);
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ description: "<p>Theirs</p>", version: 8 }));
    const wrapper = await mountPanel();
    const vm = wrapper.vm as unknown as DescriptionVm;

    vm.onDescription("<p>Mine</p>");
    vm.flush();
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledTimes(1);
    expect(error).toHaveBeenCalledWith(expect.stringContaining("Someone else changed this ticket"));
    wrapper.unmount();
  });

  it("saves a description not yet saved when the panel moves to another ticket", async () => {
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ version: 8 }));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ description: "<p>Draft</p>", version: 9 }));
    const wrapper = await mountPanel();
    (wrapper.vm as unknown as DescriptionVm).onDescription("<p>Draft</p>");
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ id: "t2", number: 13, key: "SOC-013", title: "Other" }));

    await wrapper.setProps({ number: 13 });
    await flushPromises();

    // For the ticket left behind, on its latest version; the new ticket is untouched.
    expect(ticketService.update).toHaveBeenCalledTimes(1);
    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Launch post", description: "<p>Draft</p>", dueDate: null, priority: null }, 8);
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Other");
    wrapper.unmount();
  });

  it("saves an address typed last as a link when it closes with the cursor still in the text, like with Back (#286)", async () => {
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ version: 8 }));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ version: 9 }));
    const wrapper = await mountPanel();
    await vi.waitFor(() => expect(inBody("[data-testid=description-editor]")).not.toBeNull());
    const { editor } = inBody<HTMLElement & { editor: Editor }>("[data-testid=description-editor]")!;
    editor.view.dispatch(editor.state.tr.insertText("https://example.com/a", 1));

    await wrapper.setProps({ number: null });
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledTimes(1);
    expect(vi.mocked(ticketService.update).mock.calls[0]![2].description).toContain('<a target="_blank" rel="noopener noreferrer" href="https://example.com/a">');
    wrapper.unmount();
  });

  it("says None for an empty description only when it can't be edited", async () => {
    const editable = await mountPanel();
    expect(inBody("[data-testid=description-none]")).toBeNull();
    editable.unmount();
    document.body.innerHTML = "";

    const readOnly = await mountPanel(board(["BoardView"]));
    expect(inBody("[data-testid=description-none]")).not.toBeNull();
    readOnly.unmount();
  });

  it("asks to replace the address when the linked ticket doesn't exist", async () => {
    vi.mocked(ticketService.getByNumber).mockRejectedValue({
      isAxiosError: true,
      response: { status: 404, data: { code: "TICKET_NOT_FOUND", message: "Ticket not found." } },
    });
    const wrapper = await mountPanel();

    expect(error).toHaveBeenCalledWith("Ticket not found.");
    expect(wrapper.emitted("close")).toEqual([[true]]);
    wrapper.unmount();
  });

  it("says that the linked ticket was deleted, and who can bring it back (#231)", async () => {
    vi.mocked(ticketService.getByNumber).mockRejectedValue({
      isAxiosError: true,
      response: { status: 404, data: { code: "TICKET_DELETED", message: "This ticket was deleted." } },
    });
    const wrapper = await mountPanel();

    expect(info).toHaveBeenCalledWith("SOC-012 was deleted.", expect.stringContaining("A Board Admin can restore it for 30 days"));
    expect(error).not.toHaveBeenCalled();
    expect(wrapper.emitted("close")).toEqual([[true]]);
    wrapper.unmount();
  });

  it("loads the other board's ticket when only the board changes (MKT-1 to HR-1)", async () => {
    const wrapper = await mountPanel();
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ id: "t2", boardId: "b2", key: "HR-012", title: "Payroll" }));

    await wrapper.setProps({ board: { ...board(), id: "b2", prefix: "HR" } });
    await flushPromises();

    expect(ticketService.getByNumber).toHaveBeenLastCalledWith("b2", 12);
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Payroll");
    wrapper.unmount();
  });

  it("doesn't save a half-typed title when the priority changes", async () => {
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ priority: "High", version: 8 }));
    const wrapper = await mountPanel();

    await typeTitle("Launch po");
    (wrapper.vm as unknown as { onPriority: (v: string) => void }).onPriority("High");
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Launch post", description: null, dueDate: null, priority: "High" }, 7);
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch po");
    wrapper.unmount();
  });

  describe("save status", () => {
    const status = () => inBody("[data-testid=save-status]")!;
    const offline = { isAxiosError: true, message: "Network Error" };
    const invalid = { isAxiosError: true, response: { status: 400, data: { code: "VALIDATION_FAILED", message: "Check the title." } } };

    it("goes Saving, then Saved", async () => {
      let finish!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockImplementation(() => new Promise((r) => (finish = r)));
      const wrapper = await mountPanel();
      expect(status().dataset.state).toBe("idle");

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();
      expect(status().dataset.state).toBe("saving");
      expect(status().textContent).toContain("Saving");

      finish(ticket({ title: "Renamed", version: 8 }));
      await flushPromises();
      expect(status().dataset.state).toBe("saved");
      expect(status().textContent).toContain("Saved");
      wrapper.unmount();
    });

    it("shows Saving while typed text waits for its second", async () => {
      vi.useFakeTimers();
      try {
        vi.mocked(ticketService.update).mockResolvedValue(ticket({ description: "<p>Hi</p>", version: 8 }));
        const wrapper = await mountPanel();
        (wrapper.vm as unknown as DescriptionVm).onDescription("<p>Hi</p>");
        await flushPromises();
        expect(status().dataset.state).toBe("saving");
        expect(ticketService.update).not.toHaveBeenCalled();

        await vi.advanceTimersByTimeAsync(1000);
        await flushPromises();
        expect(ticketService.update).toHaveBeenCalledTimes(1);
        expect(status().dataset.state).toBe("saved");
        wrapper.unmount();
      } finally {
        vi.useRealTimers();
      }
    });

    it("keeps the change after a failed connection, and Retry saves it", async () => {
      vi.mocked(ticketService.update)
        .mockRejectedValueOnce(offline)
        .mockResolvedValueOnce(ticket({ title: "Renamed", version: 8 }));
      const wrapper = await mountPanel();

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();
      expect(status().dataset.state).toBe("failed");
      expect(status().textContent).toContain("Not saved");
      expect(error).toHaveBeenCalled();
      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Renamed");

      inBody("[data-testid=save-retry]")!.click();
      await flushPromises();
      expect(ticketService.update).toHaveBeenCalledTimes(2);
      expect(ticketService.update).toHaveBeenLastCalledWith("b1", "t1", { title: "Renamed", description: null, dueDate: null, priority: null }, 7);
      expect(status().dataset.state).toBe("saved");
      wrapper.unmount();
    });

    it("offers no Retry for a refused value and shows what is saved", async () => {
      vi.mocked(ticketService.update).mockRejectedValueOnce(invalid);
      const wrapper = await mountPanel();

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();

      expect(status().dataset.state).toBe("failed");
      expect(inBody("[data-testid=save-retry]")).toBeNull();
      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch post");
      wrapper.unmount();
    });

    it("counts a label change, and its failure", async () => {
      let finish!: (t: Ticket) => void;
      vi.mocked(ticketService.addLabel)
        .mockImplementationOnce(() => new Promise((r) => (finish = r)))
        .mockRejectedValueOnce(offline);
      const wrapper = await mountPanel();
      const vm = wrapper.vm as unknown as { onToggleLabel: (id: string, add: boolean) => Promise<void> };

      const first = vm.onToggleLabel("l1", true);
      await flushPromises();
      expect(status().dataset.state).toBe("saving");
      finish(ticket({ version: 8 }));
      await first;
      await flushPromises();
      expect(status().dataset.state).toBe("saved");

      await vm.onToggleLabel("l1", true);
      await flushPromises();
      expect(status().dataset.state).toBe("failed");
      expect(inBody("[data-testid=save-retry]")).toBeNull();
      wrapper.unmount();
    });

    it("keeps Retry for an unsaved title through later label changes, and drops it when the title is put back", async () => {
      vi.mocked(ticketService.update).mockRejectedValueOnce(offline);
      vi.mocked(ticketService.addLabel)
        .mockResolvedValueOnce(ticket({ version: 8 }))
        .mockRejectedValueOnce(offline);
      const wrapper = await mountPanel();
      const vm = wrapper.vm as unknown as { onToggleLabel: (id: string, add: boolean) => Promise<void> };
      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();
      vi.mocked(ticketService.update).mockRejectedValue(offline); // the save after each label change fails too

      await vm.onToggleLabel("l1", true); // arrives
      await flushPromises();
      expect(status().dataset.state).toBe("failed");
      expect(inBody("[data-testid=save-retry]")).not.toBeNull();

      await vm.onToggleLabel("l2", true); // doesn't
      await flushPromises();
      expect(inBody("[data-testid=save-retry]")).not.toBeNull();

      (await typeTitle("Launch post")).dispatchEvent(new Event("blur"));
      await flushPromises();
      expect(inBody("[data-testid=save-retry]")).toBeNull();
      expect(status().dataset.state).toBe("idle");
      wrapper.unmount();
    });

    it("offers no Retry for an error that isn't about the connection", async () => {
      vi.mocked(ticketService.update).mockRejectedValueOnce(new TypeError("boom"));
      const wrapper = await mountPanel();

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();

      expect(status().dataset.state).toBe("failed");
      expect(inBody("[data-testid=save-retry]")).toBeNull();
      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch post");
      wrapper.unmount();
    });

    it("finishes a running save after the panel closed, and starts the next ticket clean", async () => {
      let finish!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockImplementation(() => new Promise((r) => (finish = r)));
      const wrapper = await mountPanel();
      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();

      await wrapper.setProps({ number: null });
      await flushPromises();
      finish(ticket({ title: "Renamed", version: 8 }));
      await flushPromises();
      expect(wrapper.emitted("changed")?.at(-1)?.[0]).toMatchObject({ title: "Renamed" });
      expect(ticketService.update).toHaveBeenCalledTimes(1);

      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ id: "t2", number: 13, key: "SOC-013", title: "Other" }));
      await wrapper.setProps({ number: 13 });
      await flushPromises();
      expect(status().dataset.state).toBe("idle");
      wrapper.unmount();
    });
  });

  it("archives after a running save instead of ignoring the click", async () => {
    let finishSave!: (t: Ticket) => void;
    vi.mocked(ticketService.update).mockImplementation(() => new Promise((r) => (finishSave = r)));
    vi.mocked(ticketService.archive).mockResolvedValue(ticket({ title: "Renamed", isArchived: true, version: 9 }));
    const wrapper = await mountPanel();

    (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
    await flushPromises();
    inBody<HTMLButtonElement>("[data-testid=ticket-archive]")!.click();
    await flushPromises();
    expect(ticketService.archive).not.toHaveBeenCalled(); // waits for the save

    finishSave(ticket({ title: "Renamed", version: 8 }));
    await flushPromises();
    expect(ticketService.archive).toHaveBeenCalledWith("b1", "t1");
    wrapper.unmount();
  });

  it("sends a change made before closing once, not again on the next ticket", async () => {
    vi.mocked(ticketService.get).mockResolvedValue(ticket({ version: 8 }));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ description: "<p>Draft</p>", version: 9 }));
    const wrapper = await mountPanel();
    (wrapper.vm as unknown as DescriptionVm).onDescription("<p>Draft</p>");

    await wrapper.setProps({ number: null });
    await flushPromises();
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ id: "t2", number: 13, key: "SOC-013", title: "Other" }));
    await wrapper.setProps({ number: 13 });
    await flushPromises();
    wrapper.unmount();
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledTimes(1);
  });

  it("doesn't send a description over the limit but still saves the other fields", async () => {
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ title: "Renamed", version: 8 }));
    const wrapper = await mountPanel();
    (wrapper.vm as unknown as DescriptionVm).onDescription("<p>" + "x".repeat(100_000) + "</p>");
    await flushPromises();
    expect(inBody("[data-testid=description-too-long]")).not.toBeNull();

    (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
    await flushPromises();

    expect(ticketService.update).toHaveBeenCalledTimes(1);
    expect(ticketService.update).toHaveBeenCalledWith("b1", "t1", { title: "Renamed", description: null, dueDate: null, priority: null }, 7);
    (wrapper.vm as unknown as DescriptionVm).flush();
    await flushPromises();
    expect(inBody("[data-testid=save-status]")!.dataset.state).toBe("failed"); // never "Saved" for text not sent
    wrapper.unmount();
  });

  describe("Duplicate (#258)", () => {
    const copy = ticket({ id: "t9", number: 13, key: "SOC-013", title: "Launch post (copy)" });
    const button = () => inBody<HTMLButtonElement>("[data-testid=ticket-duplicate]");

    it("hands the copy to the board and stays on the ticket, also an archived one", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ isArchived: true }));
      vi.mocked(ticketService.duplicate).mockReset().mockResolvedValue(copy);
      const wrapper = await mountPanel();

      button()!.click();
      await flushPromises();

      expect(ticketService.duplicate).toHaveBeenCalledExactlyOnceWith("b1", "t1");
      expect(wrapper.emitted("duplicated")).toEqual([[expect.objectContaining({ id: "t1", isArchived: true }), copy]]);
      expect(inBody("[data-testid=ticket-key]")!.textContent).toBe("SOC-012");
      expect(wrapper.emitted("close")).toBeUndefined();
      expect(button()!.disabled).toBe(false);
      wrapper.unmount();
    });

    it("waits for a change that is being saved, so the copy has it", async () => {
      const order: string[] = [];
      let saved!: () => void;
      vi.mocked(ticketService.update).mockImplementation(() => new Promise((resolve) => {
        saved = () => { order.push("saved"); resolve(ticket({ title: "Renamed", version: 8 })); };
      }));
      vi.mocked(ticketService.duplicate).mockReset().mockImplementation(async () => { order.push("duplicated"); return copy; });
      const wrapper = await mountPanel();
      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();

      button()!.click();
      button()!.click(); // a double click makes one copy
      await flushPromises();
      expect(order).toEqual([]);
      expect(button()!.disabled).toBe(true);
      saved();
      await flushPromises();

      expect(order).toEqual(["saved", "duplicated"]);
      expect(button()!.disabled).toBe(false);
      wrapper.unmount();
    });

    it("sends a change that didn't arrive first, and makes no copy without it", async () => {
      const offline = { isAxiosError: true, message: "Network Error" };
      vi.mocked(ticketService.update).mockReset().mockRejectedValueOnce(offline).mockRejectedValueOnce(offline).mockResolvedValue(ticket({ title: "Renamed", version: 8 }));
      vi.mocked(ticketService.duplicate).mockReset().mockResolvedValue(copy);
      const wrapper = await mountPanel();
      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();

      button()!.click();
      await flushPromises();
      expect(ticketService.update).toHaveBeenCalledTimes(2);
      expect(ticketService.duplicate).not.toHaveBeenCalled();

      button()!.click();
      await flushPromises();
      expect(ticketService.duplicate).toHaveBeenCalledTimes(1);
      wrapper.unmount();
    });

    it("saves what was changed while the copy was being made", async () => {
      let answer!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockReset().mockResolvedValue(ticket({ title: "Renamed", version: 8 }));
      vi.mocked(ticketService.duplicate).mockReset().mockImplementation(() => new Promise((resolve) => (answer = resolve)));
      const wrapper = await mountPanel();
      button()!.click();
      await flushPromises();

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();
      expect(ticketService.update).not.toHaveBeenCalled();
      answer(copy);
      await flushPromises();

      expect(ticketService.update).toHaveBeenCalledTimes(1);
      expect(wrapper.emitted("duplicated")).toHaveLength(1);
      wrapper.unmount();
    });

    it("makes no copy without a description that is too long to save", async () => {
      vi.mocked(ticketService.duplicate).mockReset().mockResolvedValue(copy);
      const wrapper = await mountPanel();
      (wrapper.vm as unknown as DescriptionVm).onDescription("<p>" + "x".repeat(100_000) + "</p>");
      await flushPromises();

      button()!.click();
      await flushPromises();

      expect(ticketService.duplicate).not.toHaveBeenCalled();
      expect(error).toHaveBeenCalledWith("The description is too long to save. Shorten it first, or the copy won't have your last changes.");
      wrapper.unmount();
    });

    it("says why it failed, and closes a ticket that was deleted meanwhile", async () => {
      vi.mocked(ticketService.duplicate).mockReset()
        .mockRejectedValueOnce({ isAxiosError: true, response: { status: 403, data: { code: "FORBIDDEN", message: "You can't do this." } } })
        .mockRejectedValueOnce({ isAxiosError: true, response: { status: 404, data: { code: "TICKET_NOT_FOUND", message: "Ticket not found." } } });
      const wrapper = await mountPanel();
      button()!.click();
      await flushPromises();
      expect(error).toHaveBeenLastCalledWith("You can't do this.");
      expect(wrapper.emitted("close")).toBeUndefined();

      button()!.click();
      await flushPromises();
      expect(error).toHaveBeenLastCalledWith("Ticket not found.");
      expect(wrapper.emitted("removed")).toEqual([["t1"]]);
      expect(wrapper.emitted("close")).toHaveLength(1);
      expect(wrapper.emitted("duplicated")).toBeUndefined();
      wrapper.unmount();
    });

    it("is only there with TicketCreate", async () => {
      const other = await mountPanel(board(["BoardView", "TicketEdit"]));
      expect(button()).toBeNull();
      other.unmount();
    });
  });

  it("deletes only after the confirm", async () => {
    vi.mocked(ticketService.remove).mockResolvedValue();
    const wrapper = await mountPanel();

    inBody("[data-testid=ticket-delete]")!.click();
    await flushPromises();
    expect(ticketService.remove).not.toHaveBeenCalled();
    inBody("[data-testid=confirm-delete-ticket]")!.click();
    await flushPromises();

    expect(ticketService.remove).toHaveBeenCalledWith("b1", "t1");
    expect(wrapper.emitted("removed")).toEqual([["t1"]]);
    expect(wrapper.emitted("close")).toBeTruthy();
    wrapper.unmount();
  });

  it("is read-only without TicketEdit, and for an archived ticket offers Restore", async () => {
    const readOnly = await mountPanel(board(["BoardView"]));
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.readOnly).toBe(true);
    expect(inBody("[data-testid=ticket-delete]")).toBeNull();
    expect(inBody("[data-testid=ticket-archive]")).toBeNull();
    readOnly.unmount();
    document.body.innerHTML = "";

    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ isArchived: true }));
    vi.mocked(ticketService.restore).mockResolvedValue(ticket({ isArchived: false, archivedAt: null, version: 8 }));
    const archived = await mountPanel();
    expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.readOnly).toBe(true);
    inBody("[data-testid=ticket-restore]")!.click();
    await flushPromises();

    expect(ticketService.restore).toHaveBeenCalledWith("b1", "t1", false); // the bottom of its column
    expect(archived.emitted("changed")?.[0]?.[0]).toMatchObject({ isArchived: false });
    archived.unmount();
  });

  it("offers Undo on the archive toast, which restores the ticket where it was", async () => {
    vi.mocked(ticketService.archive).mockResolvedValue(ticket({ isArchived: true, version: 8 }));
    vi.mocked(ticketService.restore).mockResolvedValue(ticket({ isArchived: false, version: 9 }));
    const wrapper = await mountPanel();

    inBody("[data-testid=ticket-archive]")!.click();
    await flushPromises();
    expect(successWithUndo).toHaveBeenCalledWith("SOC-012 archived", expect.any(Function));
    expect(inBody("[data-testid=ticket-restore]")).not.toBeNull();

    successWithUndo.mock.calls[0]![1]();
    await flushPromises();

    expect(ticketService.restore).toHaveBeenCalledWith("b1", "t1", true);
    expect(wrapper.emitted("changed")?.at(-1)?.[0]).toMatchObject({ isArchived: false, version: 9 });
    expect(success).toHaveBeenCalledWith("Archive undone: SOC-012 is back where it was");
    expect(successWithUndo).toHaveBeenCalledTimes(1); // no Undo of the Undo
    expect(inBody("[data-testid=ticket-archive]")).not.toBeNull();
    wrapper.unmount();
  });

  it("still undoes an archive after the panel closed, and reports a failure", async () => {
    vi.mocked(ticketService.archive).mockResolvedValue(ticket({ isArchived: true, version: 8 }));
    vi.mocked(ticketService.restore)
      .mockResolvedValueOnce(ticket({ isArchived: false, version: 9 }))
      .mockRejectedValueOnce({ isAxiosError: true, response: { status: 404, data: { code: "TICKET_NOT_FOUND", message: "Ticket not found." } } });
    const wrapper = await mountPanel();
    inBody("[data-testid=ticket-archive]")!.click();
    await flushPromises();
    await wrapper.setProps({ number: null });
    await flushPromises();

    const undo = successWithUndo.mock.calls[0]![1];
    undo();
    await flushPromises();
    expect(ticketService.restore).toHaveBeenCalledWith("b1", "t1", true);
    expect(wrapper.emitted("changed")?.at(-1)?.[0]).toMatchObject({ isArchived: false });

    undo(); // deleted by someone else meanwhile
    await flushPromises();
    expect(error).toHaveBeenCalledWith("Ticket not found.");
    wrapper.unmount();
  });

  it("doesn't hand another board's ticket to the board now shown", async () => {
    vi.mocked(ticketService.archive).mockResolvedValue(ticket({ isArchived: true, version: 8 }));
    vi.mocked(ticketService.restore).mockResolvedValue(ticket({ isArchived: false, version: 9 }));
    const wrapper = await mountPanel();
    inBody("[data-testid=ticket-archive]")!.click();
    await flushPromises();
    const changes = wrapper.emitted("changed")!.length;
    await wrapper.setProps({ number: null, board: { ...board(), id: "b2", prefix: "WEB" } });
    await flushPromises();

    successWithUndo.mock.calls[0]![1]();
    await flushPromises();

    expect(ticketService.restore).toHaveBeenCalledWith("b1", "t1", true);
    expect(wrapper.emitted("changed")).toHaveLength(changes);
    expect(success).toHaveBeenCalledWith("Archive undone: SOC-012 is back where it was");
    wrapper.unmount();
  });

  it("saves a typed due date once, after the typing", async () => {
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ dueDate: "2027-03-20" }));
    vi.mocked(ticketService.update).mockResolvedValue(ticket({ dueDate: "2027-01-15", version: 8 }));
    const wrapper = await mountPanel();
    const due = inBody<HTMLInputElement>("[data-testid=ticket-due]")!;
    due.focus();
    for (const day of ["2027-01-20", "2027-01-01", "2027-01-15", "0002-01-15", "0020-01-15", "0202-01-15", "2027-01-15"]) {
      due.dispatchEvent(new KeyboardEvent("keydown", { key: "1" }));
      due.value = day;
      due.dispatchEvent(new Event("input"));
      due.dispatchEvent(new Event("change"));
      await flushPromises();
    }
    expect(ticketService.update).not.toHaveBeenCalled();
    due.blur();
    await flushPromises();
    expect(ticketService.update).toHaveBeenCalledExactlyOnceWith("b1", "t1", expect.objectContaining({ dueDate: "2027-01-15" }), 7);
    expect(due.value).toBe("2027-01-15");
    wrapper.unmount();
  });

  describe("description templates (#192)", () => {
    const template = { id: "d1", name: "Newsletter", body: "<h2>Goal</h2>" };

    it("reads them for an empty description only, and fills one in as a change like any other", async () => {
      vi.mocked(descriptionTemplateService.list).mockResolvedValue([template]);
      vi.mocked(ticketService.update).mockResolvedValue(ticket({ description: "<h2>Goal</h2>", version: 8 }));
      const wrapper = await mountPanel();
      await vi.waitFor(() => expect(inBody("[data-testid=description-templates] button")).not.toBeNull());
      expect(descriptionTemplateService.list).toHaveBeenCalledExactlyOnceWith("b1");

      inBody("[data-testid=description-templates] button")!.click();
      // A second after the last keystroke, like typed text.
      await vi.waitFor(() => expect(ticketService.update).toHaveBeenCalled(), { timeout: 2500 });
      expect(ticketService.update).toHaveBeenCalledExactlyOnceWith("b1", "t1", expect.objectContaining({ description: expect.stringContaining("<h2>Goal</h2>") }), 7);
      wrapper.unmount();
    });

    it("doesn't ask for them with a description, or when the ticket can't be changed", async () => {
      for (const t of [ticket({ description: "<p>Text</p>" }), ticket({ isArchived: true })]) {
        vi.mocked(ticketService.getByNumber).mockResolvedValue(t);
        (await mountPanel()).unmount();
      }
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket());
      (await mountPanel(board(["BoardView"]))).unmount();
      expect(descriptionTemplateService.list).not.toHaveBeenCalled();
    });

    it("is just an empty description when they can't be read", async () => {
      vi.mocked(descriptionTemplateService.list).mockRejectedValue({ isAxiosError: true });
      const wrapper = await mountPanel();
      expect(inBody("[data-testid=description-templates]")).toBeNull();
      expect(error).not.toHaveBeenCalled();
      wrapper.unmount();
    });
  });

  describe("the board's fields (#196)", () => {
    const ann = { id: "u1", displayName: "Ann", isDisabled: false };
    const arranged = (...keys: string[]) => ({ ...board(), fields: keys.map((k) => ({ key: k.replace("-", ""), isHidden: k.startsWith("-") })) });
    const shown = () => [...document.querySelectorAll("[data-testid=ticket-properties] dt")].map((dt) => dt.textContent!.trim());
    const link = () => inBody("[data-testid=hidden-fields]");

    it("shows them in the board's order, empty ones too, and leaves hidden ones out", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ reporter: ann }));
      const wrapper = await mountPanel(arranged("priority", "-dueDate", "assignees", "-labels", "reporter"));
      expect(shown()).toEqual(["Priority", "Assignees", "Reporter"]);
      expect(link()).toBeNull(); // nothing filled in that you can't see
      wrapper.unmount();
    });

    it("tells about hidden fields that are filled in, and shows them on a click", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ dueDate: "2026-12-24", priority: "High", reporter: ann }));
      const wrapper = await mountPanel(arranged("assignees", "-reporter", "-labels", "-dueDate", "-priority"));
      // The reporter is who created it: "Created by" already says so.
      expect(link()!.textContent).toContain("2 hidden fields");

      link()!.click();
      await flushPromises();
      expect(shown()).toEqual(["Assignees", "Due date", "Priority"]);
      expect(inBody<HTMLInputElement>("[data-testid=ticket-due]")!.value).toBe("2026-12-24");
      expect(link()!.getAttribute("aria-expanded")).toBe("true");

      link()!.click();
      await flushPromises();
      expect(shown()).toEqual(["Assignees"]);
      wrapper.unmount();
    });

    it("keeps the link right while the board or the ticket changes under it", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ priority: "High", reporter: ann }));
      const wrapper = await mountPanel(arranged("assignees", "-dueDate", "-priority"));
      link()!.click();
      await flushPromises();
      expect(link()!.textContent).toContain("Show fewer fields");

      // A colleague sets the hidden due date.
      const theirs = ticket({ priority: "High", reporter: ann, dueDate: "2026-12-24", version: 8 });
      vi.mocked(ticketService.get).mockResolvedValue(theirs);
      await (wrapper.vm as unknown as { remoteChanged: (t: Ticket) => Promise<void> }).remoteChanged(theirs);
      await flushPromises();
      expect(link()!.textContent).toContain("1 hidden field");
      link()!.click();
      await flushPromises();
      expect(shown()).toEqual(["Assignees", "Due date", "Priority"]);

      // Board settings show them for everyone: nothing to fold away any more.
      await wrapper.setProps({ board: arranged("assignees", "dueDate", "priority") });
      expect(link()).toBeNull();
      wrapper.unmount();
    });

    it("gives the description the room when the board hides everything", async () => {
      const wrapper = await mountPanel(arranged("-assignees", "-labels", "-dueDate", "-priority"));
      expect(inBody("[data-testid=ticket-properties]")).toBeNull();
      expect(document.body.innerHTML).not.toContain("@5xl:grid-cols-[minmax(0,1fr)_20rem]");
      wrapper.unmount();
    });

    it("counts a hidden reporter who isn't the creator", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ reporter: { id: "u2", displayName: "Bram", isDisabled: false } }));
      const wrapper = await mountPanel(arranged("-reporter"));
      expect(link()!.textContent).toContain("1 hidden field");
      expect(shown()).toEqual([]);
      wrapper.unmount();
    });
  });

  describe("the board's own fields (#197)", () => {
    const withFields = (...hidden: string[]): Board => ({
      ...board(),
      fields: [
        { key: "dueDate", isHidden: false },
        { key: "f1", isHidden: hidden.includes("f1"), name: "Campaign", type: "Text" },
        { key: "f2", isHidden: hidden.includes("f2"), name: "Budget", type: "Number" },
      ],
    });
    const filled = (values: Record<string, string>, over: Partial<Ticket> = {}) =>
      ticket({ fields: Object.entries(values).map(([fieldId, value]) => ({ fieldId, value })), ...over });
    const campaign = () => inBody<HTMLTextAreaElement>("#field-f1")!;
    async function fill(value: string, leave = true) {
      campaign().focus();
      campaign().value = value;
      campaign().dispatchEvent(new Event("input"));
      if (leave) campaign().blur();
      await flushPromises();
    }
    const offline = { isAxiosError: true };
    const status = () => inBody("[data-testid=save-status]")?.textContent ?? "";

    it("saves one by itself, and shows what the server has", async () => {
      vi.mocked(ticketService.setField).mockResolvedValue(filled({ f1: "Winter sale", f2: "1000" }, { version: 8 }));
      const wrapper = await mountPanel(withFields());
      await fill("Winter sale");
      expect(ticketService.setField).toHaveBeenCalledExactlyOnceWith("b1", "t1", "f1", "Winter sale");
      expect(ticketService.update).not.toHaveBeenCalled();
      expect(inBody<HTMLInputElement>("#field-f2")!.value).toBe("1,000"); // a colleague's, came along
      expect(wrapper.emitted("changed")).toHaveLength(1);
      expect(status()).toContain("Saved");
      wrapper.unmount();
    });

    it("goes after a running save, and the next title save has the new version", async () => {
      let finish!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockImplementationOnce(() => new Promise((r) => (finish = r)));
      vi.mocked(ticketService.setField).mockResolvedValue(filled({ f1: "Winter" }, { title: "Renamed", version: 9 }));
      const wrapper = await mountPanel(withFields());
      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await fill("Winter");
      expect(ticketService.setField).not.toHaveBeenCalled();

      finish(ticket({ title: "Renamed", version: 8 }));
      await flushPromises();
      expect(ticketService.setField).toHaveBeenCalledExactlyOnceWith("b1", "t1", "f1", "Winter");
      vi.mocked(ticketService.update).mockResolvedValue(ticket({ title: "Again", version: 10 }));
      (await typeTitle("Again")).dispatchEvent(new Event("blur"));
      await flushPromises();
      expect(vi.mocked(ticketService.update).mock.lastCall![3]).toBe(9);
      wrapper.unmount();
    });

    it("keeps a value that didn't arrive, for Retry", async () => {
      vi.mocked(ticketService.setField).mockRejectedValueOnce(offline).mockResolvedValue(filled({ f1: "Winter" }, { version: 8 }));
      const wrapper = await mountPanel(withFields());
      await fill("Winter");
      expect(campaign().value).toBe("Winter");
      expect(status()).toContain("Not saved");
      inBody("[data-testid=save-retry]")!.click();
      await flushPromises();
      expect(ticketService.setField).toHaveBeenCalledTimes(2);
      expect(status()).toContain("Saved");
      wrapper.unmount();
    });

    it("puts the old value back when the server refuses it", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(filled({ f1: "Old" }));
      vi.mocked(ticketService.get).mockResolvedValue(filled({ f1: "Old" }));
      vi.mocked(ticketService.setField).mockRejectedValue({
        isAxiosError: true, response: { status: 404, data: { code: "FIELD_NOT_FOUND", message: "This field doesn't exist anymore." } },
      });
      const wrapper = await mountPanel(withFields());
      await fill("New");
      expect(error).toHaveBeenCalledWith("This field doesn't exist anymore.");
      expect(campaign().value).toBe("Old");
      expect(inBody("[data-testid=save-retry]")).toBeNull();
      wrapper.unmount();
    });

    it("still saves what was being typed when the panel closes, once", async () => {
      vi.mocked(ticketService.setField).mockResolvedValue(filled({ f1: "Winter" }, { version: 8 }));
      const wrapper = await mountPanel(withFields());
      await fill("Winter", false);
      await wrapper.setProps({ number: null });
      await flushPromises();
      expect(ticketService.setField).toHaveBeenCalledExactlyOnceWith("b1", "t1", "f1", "Winter");
      wrapper.unmount();
    });

    it("on the way to another ticket sends it to the one it was typed on", async () => {
      vi.mocked(ticketService.setField).mockRejectedValueOnce(offline).mockResolvedValue(filled({ f1: "Winter" }, { version: 8 }));
      const wrapper = await mountPanel(withFields());
      await fill("Winter"); // offline
      vi.mocked(ticketService.getByNumber).mockResolvedValue(filled({}, { id: "t2", number: 13, key: "SOC-013" }));
      await wrapper.setProps({ number: 13 });
      await flushPromises();
      expect(vi.mocked(ticketService.setField).mock.calls).toEqual([["b1", "t1", "f1", "Winter"], ["b1", "t1", "f1", "Winter"]]);
      expect(campaign().value).toBe("");
      wrapper.unmount();
    });

    it("keeps what is being typed when the board changes under the open ticket", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(filled({ f2: "5" }));
      const wrapper = await mountPanel(withFields("f2"));
      const vm = wrapper.vm as unknown as { draft: { description: string | null }; onDescription: (html: string | null) => void };
      inBody("[data-testid=hidden-fields]")!.click();
      vm.onDescription("<p>Not saved yet</p>");
      await fill("Win", false); // still in it

      // A colleague renames a field, and set the due date just before.
      vi.mocked(ticketService.get).mockResolvedValue(filled({ f2: "5" }, { dueDate: "2027-01-15", version: 8 }));
      const changed = withFields("f2");
      changed.fields![1]!.name = "Campaigns";
      await wrapper.setProps({ board: changed });
      await flushPromises();

      expect(document.activeElement).toBe(campaign());
      expect(campaign().value).toBe("Win");
      expect(ticketService.setField).not.toHaveBeenCalled(); // not sent half typed
      expect(inBody("#field-f2")).not.toBeNull(); // the hidden ones stay open
      expect(vm.draft.description).toBe("<p>Not saved yet</p>");
      expect(inBody<HTMLInputElement>("[data-testid=ticket-due]")!.value).toBe("2027-01-15");
      expect(ticketService.getByNumber).toHaveBeenCalledTimes(1);
      wrapper.unmount();
    });

    it("shows what the server has once the board lets you only read", async () => {
      vi.mocked(ticketService.setField).mockRejectedValue(offline);
      vi.mocked(ticketService.get).mockResolvedValue(filled({ f1: "Theirs" }, { version: 8 }));
      const wrapper = await mountPanel(withFields());
      await fill("Mine");
      await wrapper.setProps({ board: { ...withFields(), permissions: ["BoardView"] } });
      await flushPromises();
      expect(inBody("[data-custom-field=f1]")!.textContent).toContain("Theirs");
      expect(document.body.textContent).not.toContain("Mine");
      wrapper.unmount();
    });

    it("after a board change goes by the new rights when the panel closes", async () => {
      vi.mocked(ticketService.get).mockResolvedValue(filled({}));
      vi.mocked(ticketService.update).mockResolvedValue(filled({}, { version: 8 }));
      const wrapper = await mountPanel({ ...withFields(), permissions: ["BoardView"] });
      await wrapper.setProps({ board: withFields() }); // may edit now
      await flushPromises();
      (wrapper.vm as unknown as { onDescription: (html: string) => void }).onDescription("<p>Mine</p>");
      await wrapper.setProps({ number: null });
      await flushPromises();
      expect(ticketService.update).toHaveBeenCalledExactlyOnceWith("b1", "t1", expect.objectContaining({ description: "<p>Mine</p>" }), 7);
      wrapper.unmount();
    });

    it("ignores the ticket read for a board change when something was changed here meanwhile", async () => {
      let answer!: (t: Ticket) => void;
      vi.mocked(ticketService.get).mockImplementation(() => new Promise((resolve) => (answer = resolve)));
      vi.mocked(ticketService.update).mockResolvedValue(filled({}, { priority: "High", version: 8 }));
      const wrapper = await mountPanel(withFields());
      await wrapper.setProps({ board: withFields() });
      await flushPromises();
      const vm = wrapper.vm as unknown as { onPriority: (p: string) => void; draft: { priority: string | null } };
      vm.onPriority("High");
      await flushPromises();
      answer(filled({})); // from before
      await flushPromises();
      expect(vm.draft.priority).toBe("High");
      expect(wrapper.emitted("changed")!.map(([t]) => (t as Ticket).version)).toEqual([8]);
      wrapper.unmount();
    });

    it("closes when the ticket turns out to be deleted", async () => {
      vi.mocked(ticketService.get).mockRejectedValue({ isAxiosError: true, response: { status: 404, data: { code: "TICKET_NOT_FOUND", message: "Gone." } } });
      const wrapper = await mountPanel(withFields());
      await wrapper.setProps({ board: withFields() });
      await flushPromises();
      expect(wrapper.emitted("removed")).toEqual([["t1"]]);
      expect(wrapper.emitted("close")).toEqual([[true]]);
      wrapper.unmount();
    });

    it("shows a colleague's version, not the old one, when editing is over and both had changed it", async () => {
      vi.mocked(ticketService.get).mockResolvedValue(filled({}, { description: "<p>Theirs</p>", version: 8 }));
      const wrapper = await mountPanel(withFields());
      const vm = wrapper.vm as unknown as { onDescription: (html: string) => void; draft: { description: string | null } };
      vm.onDescription("<p>Mine</p>");
      await wrapper.setProps({ board: { ...withFields(), permissions: ["BoardView"] } });
      await flushPromises();
      expect(vm.draft.description).toBe("<p>Theirs</p>");
      wrapper.unmount();
    });

    it("on leaving sends every change, also after one that is refused", async () => {
      vi.mocked(ticketService.update).mockRejectedValue(offline);
      vi.mocked(ticketService.get).mockResolvedValue(ticket());
      vi.mocked(ticketService.setField).mockImplementation(async (_b, _t, id) => (id === "f1" ? Promise.reject(offline) : filled({ f2: "5" })));
      const wrapper = await mountPanel(withFields());
      const vm = wrapper.vm as unknown as { onDueDate: (v: string) => void; onField: (id: string, v: string | null) => void };
      vm.onDueDate("2026-12-24");
      vm.onField("f1", "Winter");
      vm.onField("f2", "5");
      await flushPromises(); // offline: all three wait for Retry
      vi.mocked(ticketService.setField).mockClear();
      await wrapper.setProps({ number: null });
      await flushPromises();
      expect(vi.mocked(ticketService.setField).mock.calls.map((c) => c[2])).toEqual(["f1", "f2"]);
      expect(error).toHaveBeenLastCalledWith("Your last 2 changes to SOC-012 weren't saved.");
      wrapper.unmount();
    });

    it("doesn't say Saved when one of the changes sent together was refused", async () => {
      vi.mocked(ticketService.get).mockResolvedValue(ticket());
      vi.mocked(ticketService.setField).mockImplementation(async (_b, _t, id) =>
        id === "f1"
          ? Promise.reject({ isAxiosError: true, response: { status: 400, data: { code: "FIELD_VALUE_INVALID", message: "This value doesn't fit the field." } } })
          : filled({ f2: "5" }));
      const wrapper = await mountPanel(withFields());
      const vm = wrapper.vm as unknown as { onField: (id: string, v: string | null) => void };
      vm.onField("f1", "x");
      vm.onField("f2", "5");
      await flushPromises();
      expect(ticketService.setField).toHaveBeenCalledTimes(2);
      expect(status()).toContain("Not saved");
      wrapper.unmount();
    });

    it("saves what didn't arrive before archiving, and doesn't archive while it can't", async () => {
      vi.mocked(ticketService.setField).mockRejectedValueOnce(offline).mockRejectedValueOnce(offline).mockResolvedValue(filled({ f1: "Winter" }, { version: 8 }));
      vi.mocked(ticketService.archive).mockResolvedValue(filled({ f1: "Winter" }, { isArchived: true, version: 9 }));
      const wrapper = await mountPanel(withFields());
      await fill("Winter");
      const archive = async () => {
        inBody("[data-testid=ticket-archive]")!.click();
        await flushPromises();
      };
      await archive();
      expect(ticketService.archive).not.toHaveBeenCalled();
      expect(status()).toContain("Not saved");
      await archive();
      expect(ticketService.archive).toHaveBeenCalledTimes(1);
      expect(inBody("[data-custom-field=f1]")!.textContent).toContain("Winter");
      wrapper.unmount();
    });

    it("counts a hidden one that is filled in", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(filled({ f2: "0" }));
      const wrapper = await mountPanel(withFields("f1", "f2"));
      expect(inBody("[data-testid=hidden-fields]")!.textContent).toContain("1 hidden field");
      wrapper.unmount();
    });

    it("lets both changes to the due date meet when a field save brings someone else's", async () => {
      // Ours is still on its way out when the field's answer already carries theirs: nobody's is dropped in silence.
      vi.mocked(ticketService.update).mockRejectedValueOnce(offline).mockRejectedValue(conflict);
      vi.mocked(ticketService.addLabel).mockResolvedValue(ticket({ dueDate: "2026-12-31", version: 9 }));
      vi.mocked(ticketService.get).mockResolvedValue(ticket({ dueDate: "2026-12-31", version: 9 }));
      const wrapper = await mountPanel(withFields());
      const vm = wrapper.vm as unknown as { onDueDate: (v: string) => void; onToggleLabel: (id: string, on: boolean) => Promise<void> };
      vm.onDueDate("2026-12-01");
      await flushPromises();
      await vm.onToggleLabel("l1", true);
      await flushPromises();
      expect(vi.mocked(ticketService.update).mock.lastCall![3]).toBe(7); // with the old version, so the server says no
      expect(error).toHaveBeenLastCalledWith(expect.stringContaining("Someone else changed this ticket"));
      expect(inBody<HTMLInputElement>("[data-testid=ticket-due]")!.value).toBe("2026-12-31");
      wrapper.unmount();
    });
  });

  describe("reporter (#194)", () => {
    const ann = { id: "u1", displayName: "Ann", isDisabled: false };
    const bram = { id: "u2", displayName: "Bram", isDisabled: false };
    const open = async () => {
      inBody("[data-testid=ticket-reporter-button]")!.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
      await flushPromises();
    };

    it("changes to the one person you pick, and leaves the fields alone", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ reporter: ann }));
      vi.mocked(ticketService.setReporter).mockResolvedValue(ticket({ reporter: bram, version: 8 }));
      const wrapper = mount(TicketPanel, { props: { board: board(), number: 12, assignable: [ann, bram] }, attachTo: document.body });
      await flushPromises();
      expect(inBody("[data-testid=ticket-reporter-button]")!.getAttribute("aria-label")).toBe("Reporter: Ann");

      await open();
      expect(inBody("[data-testid=reporter-option-u1]")!.getAttribute("aria-checked")).toBe("true");
      inBody("[data-testid=reporter-option-u2]")!.click();
      await flushPromises();

      expect(ticketService.setReporter).toHaveBeenCalledWith("b1", "t1", "u2");
      expect(inBody("[data-testid=ticket-reporter]")!.textContent).toContain("Bram");
      expect(wrapper.emitted("changed")).toHaveLength(1);
      wrapper.unmount();
    });

    it("keeps a reporter who left, and choosing them again sends nothing", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ reporter: { ...ann, isDisabled: true } }));
      vi.mocked(ticketService.setReporter).mockClear();
      const wrapper = mount(TicketPanel, { props: { board: board(), number: 12, assignable: [bram] }, attachTo: document.body });
      await flushPromises();
      expect(inBody("[data-testid=ticket-reporter]")!.textContent).toContain("Ann (disabled)");

      await open();
      expect(inBody("[data-testid=reporter-option-u1]")!.textContent).toContain("disabled");
      inBody("[data-testid=reporter-option-u1]")!.click();
      await flushPromises();
      expect(ticketService.setReporter).not.toHaveBeenCalled();
      wrapper.unmount();
    });

    it("is read only without TicketEdit", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ reporter: ann }));
      const wrapper = await mountPanel(board(["BoardView"]));
      expect(inBody("[data-testid=ticket-reporter-button]")).toBeNull();
      expect(inBody("[data-testid=ticket-reporter]")!.textContent).toContain("Ann");
      wrapper.unmount();
    });
  });

  describe("watchers", () => {
    const me = { id: "me", displayName: "Me", isDisabled: false };
    const ann = { id: "u1", displayName: "Ann", isDisabled: false };
    const withWatch = (): Board => board(["BoardView", "TicketCreate", "TicketEdit", "TicketDelete", "TicketWatch"]);

    it("watches and unwatches for yourself, taking only the watcher list from the answer", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ watchers: [ann] }));
      // An answer with an older version must not replace the panel's ticket: watching isn't an edit.
      vi.mocked(ticketService.addWatcher).mockResolvedValue(ticket({ watchers: [ann, me], version: 3, title: "Stale" }));
      vi.mocked(ticketService.removeWatcher).mockResolvedValue(ticket({ watchers: [ann], version: 3 }));
      const wrapper = await mountPanel(withWatch());
      const toggle = () => inBody<HTMLButtonElement>("[data-testid=ticket-watch-toggle]")!;
      const people = () => inBody("[data-testid=ticket-watchers-button]")!.getAttribute("aria-label");
      expect(toggle().getAttribute("aria-label")).toBe("Watch this ticket");
      expect(toggle().getAttribute("aria-pressed")).toBe("false");
      expect(people()).toBe("Watchers: Ann");

      toggle().click();
      await flushPromises();
      expect(ticketService.addWatcher).toHaveBeenCalledWith("b1", "t1", "me");
      expect(toggle().getAttribute("aria-pressed")).toBe("true");
      expect(people()).toBe("Watchers: Ann, Me");
      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Launch post");
      expect(wrapper.emitted("changed")).toBeUndefined();

      toggle().click();
      await flushPromises();
      expect(ticketService.removeWatcher).toHaveBeenCalledWith("b1", "t1", "me");
      expect(toggle().getAttribute("aria-pressed")).toBe("false");
      wrapper.unmount();
    });

    it("waits for a running save before watching, so the save's answer can't undo it", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ watchers: [] }));
      let finishSave!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockImplementation(() => new Promise((r) => (finishSave = r)));
      vi.mocked(ticketService.addWatcher).mockResolvedValue(ticket({ title: "Renamed", version: 8, watchers: [me] }));
      const wrapper = await mountPanel(withWatch());

      (await typeTitle("Renamed")).dispatchEvent(new Event("blur"));
      await flushPromises();
      inBody<HTMLButtonElement>("[data-testid=ticket-watch-toggle]")!.click();
      await flushPromises();
      expect(ticketService.addWatcher).not.toHaveBeenCalled();

      finishSave(ticket({ title: "Renamed", version: 8, watchers: [] })); // read before the watch
      await flushPromises();
      expect(ticketService.addWatcher).toHaveBeenCalledTimes(1);
      expect(inBody("[data-testid=ticket-watch-toggle]")!.getAttribute("aria-pressed")).toBe("true");
      wrapper.unmount();
    });

    it("shows the server's list again when a watch is refused", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ watchers: [] }));
      vi.mocked(ticketService.addWatcher).mockRejectedValue({
        isAxiosError: true, response: { status: 400, data: { code: "WATCHER_NOT_ALLOWED", message: "Only members can watch." } },
      });
      vi.mocked(ticketService.get).mockResolvedValue(ticket({ watchers: [ann] }));
      const wrapper = await mountPanel(withWatch());

      inBody<HTMLButtonElement>("[data-testid=ticket-watch-toggle]")!.click();
      await flushPromises();

      expect(error).toHaveBeenCalledWith("Only members can watch.");
      expect(inBody("[data-testid=ticket-watchers-button]")!.getAttribute("aria-label")).toBe("Watchers: Ann");
      wrapper.unmount();
    });

    it("lets you watch an archived ticket", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ isArchived: true, watchers: [] }));
      const wrapper = await mountPanel(withWatch());

      expect(inBody("[data-testid=ticket-watch-toggle]")).not.toBeNull();
      wrapper.unmount();
    });

    it("adds and removes someone else from the list behind the faces", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ watchers: [] }));
      vi.mocked(ticketService.addWatcher).mockResolvedValue(ticket({ watchers: [ann] }));
      vi.mocked(ticketService.removeWatcher).mockResolvedValue(ticket({ watchers: [] }));
      const wrapper = mount(TicketPanel, { props: { board: withWatch(), number: 12, assignable: [ann] }, attachTo: document.body });
      await flushPromises();
      const button = inBody("[data-testid=ticket-watchers-button]")!;
      expect(button.getAttribute("aria-label")).toBe("Add watchers");

      button.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
      await flushPromises();
      inBody("[data-testid=watcher-option-u1]")!.click();
      await flushPromises();
      expect(ticketService.addWatcher).toHaveBeenCalledWith("b1", "t1", "u1");

      inBody("[data-testid=watcher-option-u1]")!.click();
      await flushPromises();
      expect(ticketService.removeWatcher).toHaveBeenCalledWith("b1", "t1", "u1");
      wrapper.unmount();
    });

    it("only lists the watchers without TicketWatch", async () => {
      vi.mocked(ticketService.removeWatcher).mockClear();
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ watchers: [ann] }));
      const wrapper = await mountPanel(board(["BoardView"]));

      expect(inBody("[data-testid=ticket-watch-toggle]")).toBeNull();
      // The names open for everyone (a phone shows only a count), but nothing can be ticked.
      inBody("[data-testid=ticket-watchers-button]")!.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
      await flushPromises();
      const row = inBody("[data-testid=watcher-option-u1]")!;
      expect(row.textContent).toContain("Ann");
      expect(row.getAttribute("role")).toBe("menuitem");
      row.click();
      await flushPromises();
      expect(ticketService.removeWatcher).not.toHaveBeenCalled();
      wrapper.unmount();
    });
  });

  describe("live updates (#35)", () => {
    beforeEach(() => vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket()));

    it("shows someone else's change in fields you haven't touched", async () => {
      const wrapper = await mountPanel();
      vi.mocked(ticketService.get).mockResolvedValue(ticket({ title: "Their title", dueDate: "2026-12-20", version: 8 }));

      await (wrapper.vm as unknown as { remoteChanged(t: Ticket): Promise<void> }).remoteChanged(ticket({ version: 8 }));
      await flushPromises();

      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("Their title");
      expect(inBody<HTMLInputElement>("[data-testid=ticket-due]")!.value).toBe("2026-12-20");
      wrapper.unmount();
    });

    it("keeps what you are typing when they changed the same field", async () => {
      const wrapper = await mountPanel();
      await typeTitle("My draft");
      vi.mocked(ticketService.get).mockResolvedValue(ticket({ title: "Their title", version: 8 }));

      await (wrapper.vm as unknown as { remoteChanged(t: Ticket): Promise<void> }).remoteChanged(ticket({ version: 8 }));
      await flushPromises();

      expect(inBody<HTMLInputElement>("[data-testid=ticket-title]")!.value).toBe("My draft");
      wrapper.unmount();
    });

    it("ignores an update it already has, or for another ticket", async () => {
      const wrapper = await mountPanel();
      const vm = wrapper.vm as unknown as { remoteChanged(t: Ticket): Promise<void> };

      await vm.remoteChanged(ticket({ version: 7 }));
      await vm.remoteChanged(ticket({ id: "t2", version: 9 }));

      expect(ticketService.get).not.toHaveBeenCalled();
      wrapper.unmount();
    });
  });
});

describe("TicketPanel: copy link (#93)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket());
  });

  it("copies the ticket's full address and confirms", async () => {
    copyText.mockResolvedValue(true);
    const wrapper = await mountPanel();
    inBody("[data-testid=copy-link]")!.click();
    await flushPromises();

    expect(copyText).toHaveBeenCalledWith(`${window.location.origin}/b/SOC/SOC-012`);
    expect(success).toHaveBeenCalledWith("Link to SOC-012 copied");
    wrapper.unmount();
  });

  it("shows the address to copy by hand when the browser won't copy", async () => {
    copyText.mockResolvedValue(false);
    const wrapper = await mountPanel(board(["BoardView"])); // read-only people can share links too
    inBody("[data-testid=copy-link]")!.click();
    await flushPromises();

    expect(info).toHaveBeenCalledWith("Copy this link", `${window.location.origin}/b/SOC/SOC-012`);
    wrapper.unmount();
  });
});

describe("TicketPanel: create a label from the picker (#92)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    document.body.innerHTML = "";
    vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket());
  });

  it("creates it with an unused colour, then puts it on the ticket", async () => {
    const launch = { id: "l9", name: "Launch", color: "Green" as const };
    vi.mocked(labelService.create).mockResolvedValue(launch);
    vi.mocked(ticketService.addLabel).mockResolvedValue(ticket({ labels: [launch], version: 8 }));
    const wrapper = mount(TicketPanel, {
      props: { board: board([...board().permissions, "LabelCreate"]), number: 12, labels: [{ id: "l1", name: "Video", color: "Blue" }] },
      attachTo: document.body,
    });
    await flushPromises();
    const vm = wrapper.vm as unknown as { onCreateLabel: (name: string) => Promise<void> };

    await vm.onCreateLabel("Launch");
    await flushPromises();

    expect(labelService.create).toHaveBeenCalledWith("b1", "Launch", "Green");
    expect(ticketService.addLabel).toHaveBeenCalledWith("b1", "t1", "l9");
    expect(wrapper.emitted("labelsStale")).toHaveLength(1);
    expect(inBody("[data-testid=ticket-labels]")!.textContent).toContain("Launch");
    wrapper.unmount();
  });

  it("shows the refusal and reloads the board's labels when the name was taken meanwhile", async () => {
    vi.mocked(labelService.create).mockRejectedValue({
      isAxiosError: true, response: { status: 409, data: { code: "LABEL_NAME_TAKEN", message: "This board already has a label with that name." } },
    });
    const wrapper = await mountPanel(board([...board().permissions, "LabelCreate"]));
    const vm = wrapper.vm as unknown as { onCreateLabel: (name: string) => Promise<void> };

    await vm.onCreateLabel("Video");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("This board already has a label with that name.");
    expect(wrapper.emitted("labelsStale")).toHaveLength(1);
    expect(ticketService.addLabel).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("puts the new label on the ticket it was typed on, even when another ticket is opened meanwhile", async () => {
    let finishCreate!: (l: { id: string; name: string; color: "Blue" }) => void;
    vi.mocked(labelService.create).mockReturnValue(new Promise((r) => (finishCreate = r)));
    vi.mocked(ticketService.getByNumber).mockImplementation(async (_b, n) => (n === 13 ? ticket({ id: "t2", number: 13, key: "SOC-013" }) : ticket()));
    vi.mocked(ticketService.addLabel).mockResolvedValue(ticket({ labels: [{ id: "l9", name: "Launch", color: "Blue" }], version: 8 }));
    const wrapper = await mountPanel(board([...board().permissions, "LabelCreate"]));
    const vm = wrapper.vm as unknown as { onCreateLabel: (name: string) => Promise<void>; onToggleLabel: (id: string, on: boolean) => Promise<void> };

    const creating = vm.onCreateLabel("Launch");
    await flushPromises();
    await vm.onToggleLabel("l1", true); // the panel is busy: a second label action waits its turn, not interleaves
    expect(ticketService.addLabel).not.toHaveBeenCalled();
    await wrapper.setProps({ number: 13 });
    await flushPromises();
    finishCreate({ id: "l9", name: "Launch", color: "Blue" });
    await creating;

    expect(ticketService.addLabel).toHaveBeenCalledTimes(1);
    expect(ticketService.addLabel).toHaveBeenCalledWith("b1", "t1", "l9");
    expect(inBody("[data-testid=ticket-key]")!.textContent).toBe("SOC-013"); // the open ticket keeps its own labels
    wrapper.unmount();
  });

  it("says so when the label was created but couldn't be added", async () => {
    vi.mocked(labelService.create).mockResolvedValue({ id: "l9", name: "Launch", color: "Blue" });
    vi.mocked(ticketService.addLabel).mockRejectedValue({
      isAxiosError: true, response: { status: 404, data: { code: "LABEL_NOT_FOUND", message: "Label not found." } },
    });
    const wrapper = await mountPanel(board([...board().permissions, "LabelCreate"]));
    await (wrapper.vm as unknown as { onCreateLabel: (name: string) => Promise<void> }).onCreateLabel("Launch");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("Label Launch was created but not added: Label not found.");
    wrapper.unmount();
  });

  it("offers create in the picker only with LabelCreate", async () => {
    const without = await mountPanel();
    expect(without.findComponent({ name: "LabelMenu" }).props("canCreate")).toBe(false);
    without.unmount();
    const withIt = await mountPanel(board([...board().permissions, "LabelCreate"]));
    expect(withIt.findComponent({ name: "LabelMenu" }).props("canCreate")).toBe(true);
    withIt.unmount();
  });

  describe("Add to calendar (#155)", () => {
    const button = () => inBody<HTMLButtonElement>("[data-testid=add-to-calendar]");
    async function setDue(value: string) {
      const input = inBody<HTMLInputElement>("[data-testid=ticket-due]")!;
      input.value = value;
      input.dispatchEvent(new Event("change"));
      await flushPromises();
    }

    it("shows only with a due date, and goes when it is cleared", async () => {
      vi.mocked(ticketService.update)
        .mockResolvedValueOnce(ticket({ dueDate: "2026-12-31", version: 8 }))
        .mockResolvedValueOnce(ticket({ version: 9 }));
      const wrapper = await mountPanel();
      expect(button()).toBeNull();

      await setDue("2026-12-31");
      expect(button()!.disabled).toBe(false);

      inBody("[data-testid=ticket-due-clear]")!.click();
      await flushPromises();
      expect(button()).toBeNull();
      wrapper.unmount();
    });

    it("offers the saved ticket to each calendar, not a date still being saved", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ dueDate: "2026-12-31" }));
      let finish!: (t: Ticket) => void;
      vi.mocked(ticketService.update).mockImplementation(() => new Promise((r) => (finish = r)));
      const wrapper = await mountPanel();

      await setDue("2027-01-15");
      expect(button()!.disabled).toBe(true);
      finish(ticket({ dueDate: "2027-01-15", version: 8 }));
      await flushPromises();
      button()!.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
      await flushPromises();

      const google = inBody<HTMLAnchorElement>("[data-testid=calendar-google]")!;
      expect(new URL(google.href).searchParams.get("dates")).toBe("20270115/20270116");
      expect(new URL(google.href).searchParams.get("text")).toBe("SOC-012 Launch post");
      expect(new URL(google.href).searchParams.get("details")).toBe(`${window.location.origin}/b/SOC/SOC-012`);
      for (const id of ["google", "outlook-work", "outlook-personal"]) {
        const link = inBody<HTMLAnchorElement>(`[data-testid=calendar-${id}]`)!;
        expect([link.target, link.rel]).toEqual(["_blank", "noopener noreferrer"]);
      }
      wrapper.unmount();
    });

    it("is there on an archived ticket and for someone who can't edit", async () => {
      vi.mocked(ticketService.getByNumber).mockResolvedValue(ticket({ dueDate: "2026-12-31", isArchived: true }));
      const wrapper = await mountPanel(board(["BoardView"]));

      expect(button()!.disabled).toBe(false);
      expect(inBody("[data-testid=ticket-due-clear]")).toBeNull();
      wrapper.unmount();
    });
  });
});
