import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import TicketCard from "@/components/tickets/TicketCard.vue";
import type { Ticket } from "@/services/tickets";

const ticket = (over: Partial<Ticket> = {}): Ticket => ({
  id: "t1", boardId: "b1", columnId: "todo", number: 1, key: "SOC-001", title: "Launch", description: null, dueDate: null, priority: null,
  position: "a0", isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "u1", displayName: "Ann" },
  createdAt: "2026-12-11T09:00:00Z", updatedAt: "2026-12-11T09:00:00Z", version: 1, assignees: [], labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 }, ...over,
});

const due = (over: Partial<Ticket>, done = false) =>
  mount(TicketCard, { props: { ticket: ticket(over), done, timeZone: "Europe/Brussels" } })
    .find("[data-testid=ticket-due-date]").attributes("data-due");

describe("TicketCard", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-11T10:00:00Z")); // 11 Dec in Brussels
  });
  afterEach(() => vi.useRealTimers());

  it("marks overdue and due-soon dates, but never in a Done column", () => {
    expect(due({ dueDate: "2026-12-10" })).toBe("overdue");
    expect(due({ dueDate: "2026-12-12" })).toBe("soon");
    expect(due({ dueDate: "2026-12-20" })).toBe("later");
    expect(due({ dueDate: "2026-12-10" }, true)).toBe("later");
  });

  it("shows avatars, with the quick picker only for people who may assign, and marks a shared ticket", () => {
    const assignees = [{ id: "u1", displayName: "Ann Smith", isDisabled: false }, { id: "u2", displayName: "Bob", isDisabled: true }];
    const viewer = mount(TicketCard, { props: { ticket: ticket({ assignees }) } });
    const editor = mount(TicketCard, { props: { ticket: ticket({ assignees }), canAssign: true, assignable: [], inSeveralLanes: true } });

    expect(viewer.get("[data-testid=assignee-avatars]").text()).toContain("AS");
    expect(viewer.get("[data-testid=assignee-avatars]").attributes("title")).toBe("Ann Smith, Bob (disabled)");
    expect(viewer.find("[data-testid=card-assignees]").exists()).toBe(false);
    expect(editor.find("[data-testid=card-assignees]").exists()).toBe(true);
    expect(editor.find("[data-testid=multi-lane-marker]").exists()).toBe(true);
  });

  it("shows the priority as an icon and its word (#118), and nothing without one", () => {
    const urgent = mount(TicketCard, { props: { ticket: ticket({ priority: "Urgent" }) } });
    const priority = urgent.get("[data-testid=ticket-priority-icon]");
    expect(priority.text()).toContain("Urgent priority");
    // The word is visible, not in a hover hint or only for screen readers.
    expect(priority.attributes("title")).toBeUndefined();
    const visible = priority.element.cloneNode(true) as HTMLElement;
    visible.querySelectorAll(".sr-only").forEach((el) => el.remove());
    expect(visible.textContent?.trim()).toBe("Urgent");
    expect(mount(TicketCard, { props: { ticket: ticket() } }).find("[data-testid=ticket-priority-icon]").exists()).toBe(false);
  });

  it("offers the quick actions in a ⋯ menu that right-click opens too, but not a touch long-press (#145)", async () => {
    const plain = mount(TicketCard, { props: { ticket: ticket() } });
    expect(plain.find("[data-testid=card-actions]").exists()).toBe(false);
    const event = new MouseEvent("contextmenu", { bubbles: true, cancelable: true });
    plain.element.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(false); // no menu: the browser's own

    const wrapper = mount(TicketCard, { props: { ticket: ticket(), actions: ["backlog", "archive"] }, attachTo: document.body });
    const touch = Object.assign(new MouseEvent("contextmenu", { bubbles: true, cancelable: true }), { pointerType: "touch" });
    wrapper.element.dispatchEvent(touch);
    await flushPromises();
    expect(touch.defaultPrevented).toBe(false);
    expect(document.querySelector("[data-testid=action-archive]")).toBeNull();

    const right = new MouseEvent("contextmenu", { bubbles: true, cancelable: true });
    wrapper.element.dispatchEvent(right);
    await flushPromises();
    expect(right.defaultPrevented).toBe(true);
    document.querySelector<HTMLElement>("[data-testid=action-backlog]")!.click();
    await flushPromises();
    expect(wrapper.emitted("moveToBacklog")).toHaveLength(1);
    expect(wrapper.emitted("open")).toBeUndefined();
    wrapper.unmount();
  });

  it("opens the menu only on release when the right button is still down, so the release picks nothing (#145)", async () => {
    const wrapper = mount(TicketCard, { props: { ticket: ticket(), actions: ["archive"] }, attachTo: document.body });

    const down = new MouseEvent("contextmenu", { bubbles: true, cancelable: true, buttons: 2 });
    wrapper.element.dispatchEvent(down);
    await flushPromises();
    expect(down.defaultPrevented).toBe(true);
    expect(document.querySelector("[data-testid=action-archive]")).toBeNull();

    window.dispatchEvent(new Event("pointerup"));
    await flushPromises();
    expect(document.querySelector("[data-testid=action-archive]")).not.toBeNull();
    expect(wrapper.emitted("archive")).toBeUndefined();
    wrapper.unmount();
  });

  it("stops waiting for the release when the window loses focus, and ignores a pen (#145)", async () => {
    const wrapper = mount(TicketCard, { props: { ticket: ticket(), actions: ["archive"] }, attachTo: document.body });

    wrapper.element.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, buttons: 2 }));
    window.dispatchEvent(new Event("blur"));
    window.dispatchEvent(new Event("pointerup")); // a later click elsewhere
    await flushPromises();
    expect(document.querySelector("[data-testid=action-archive]")).toBeNull();

    const pen = Object.assign(new MouseEvent("contextmenu", { bubbles: true, cancelable: true }), { pointerType: "pen" });
    wrapper.element.dispatchEvent(pen);
    await flushPromises();
    expect(pen.defaultPrevented).toBe(false);
    expect(document.querySelector("[data-testid=action-archive]")).toBeNull();
    wrapper.unmount();
  });
});
