import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import TicketCard from "@/components/tickets/TicketCard.vue";
import type { Ticket } from "@/services/tickets";

const ticket = (over: Partial<Ticket> = {}): Ticket => ({
  id: "t1", boardId: "b1", columnId: "todo", number: 1, key: "SOC-001", title: "Launch", dueDate: null, priority: null,
  position: "a0", isArchived: false, completedAt: null, createdBy: { id: "u1", displayName: "Ann" },
  createdAt: "2026-12-11T09:00:00Z", updatedAt: "2026-12-11T09:00:00Z", version: 1, ...over,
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

  it("shows the priority as an icon with a readable label, and nothing without one", () => {
    const urgent = mount(TicketCard, { props: { ticket: ticket({ priority: "Urgent" }) } });
    expect(urgent.get("[data-testid=ticket-priority-icon]").text()).toContain("Urgent priority");
    expect(mount(TicketCard, { props: { ticket: ticket() } }).find("[data-testid=ticket-priority-icon]").exists()).toBe(false);
  });
});
