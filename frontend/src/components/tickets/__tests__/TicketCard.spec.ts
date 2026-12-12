import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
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
});
