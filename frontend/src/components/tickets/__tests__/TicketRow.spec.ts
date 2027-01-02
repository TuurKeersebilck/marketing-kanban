import { describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import TicketRow from "@/components/tickets/TicketRow.vue";
import type { Ticket } from "@/services/tickets";

const ticket: Ticket = {
  id: "t1", boardId: "b1", columnId: "bl", number: 4, key: "SOC-004", title: "Idea", description: null, dueDate: null, priority: "High",
  position: "a0", isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "u1", displayName: "Ann" },
  createdAt: "2026-12-11T09:00:00Z", updatedAt: "2026-12-11T09:00:00Z", version: 1, assignees: [], labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 },
};

describe("TicketRow", () => {
  it("opens from the row and moves to the board from its own button", async () => {
    const wrapper = mount(TicketRow, { props: { ticket, canMove: true } });

    await wrapper.get("button:not([data-testid=move-to-board])").trigger("click");
    await wrapper.get("[data-testid=move-to-board]").trigger("click");

    expect(wrapper.emitted("open")).toHaveLength(1);
    expect(wrapper.emitted("moveToBoard")).toHaveLength(1);
    expect(wrapper.find(".backlog-handle").exists()).toBe(true);
    expect(wrapper.text()).toContain("High priority");
  });

  it("hides the drag handle and Move to board without TicketEdit", () => {
    const wrapper = mount(TicketRow, { props: { ticket, canMove: false } });

    expect(wrapper.find(".backlog-handle").exists()).toBe(false);
    expect(wrapper.find("[data-testid=move-to-board]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=card-actions]").exists()).toBe(false);
  });

  it("disables the button while the move runs", () => {
    const wrapper = mount(TicketRow, { props: { ticket, canMove: true, moving: true } });

    expect(wrapper.get("[data-testid=move-to-board]").attributes("disabled")).toBeDefined();
  });

  it("disables Move to board while an action from its menu runs (#145)", () => {
    const wrapper = mount(TicketRow, { props: { ticket, canMove: true, busy: true } });

    expect(wrapper.get("[data-testid=move-to-board]").attributes("disabled")).toBeDefined();
  });

  it("archives and duplicates from its ⋯ menu, which right-click opens too (#145)", async () => {
    const wrapper = mount(TicketRow, { props: { ticket, canMove: true, actions: ["duplicate", "archive"] }, attachTo: document.body });

    for (const action of ["archive", "duplicate"] as const) {
      wrapper.element.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true }));
      await flushPromises();
      expect(document.querySelector("[data-testid=action-backlog]")).toBeNull();
      expect(wrapper.emitted(action)).toBeUndefined();
      document.querySelector<HTMLElement>(`[data-testid=action-${action}]`)!.click();
      await flushPromises();
      expect(wrapper.emitted(action)).toHaveLength(1);
    }
    wrapper.unmount();
  });

  it("has a box to tick it, which doesn't open it (#257)", async () => {
    const wrapper = mount(TicketRow, { props: { ticket, canSelect: true, selected: false } });
    const box = wrapper.get("[role=checkbox]");
    expect(box.attributes()).toMatchObject({ "aria-label": "Select SOC-004", "aria-checked": "false" });
    await box.trigger("click");
    await box.trigger("click", { shiftKey: true });
    expect(wrapper.emitted("select")).toEqual([[false], [true]]);
    expect(wrapper.emitted("open")).toBeUndefined();
    await wrapper.setProps({ selected: true });
    expect(box.attributes("aria-checked")).toBe("true");
    await wrapper.setProps({ canSelect: false });
    expect(wrapper.find("[role=checkbox]").exists()).toBe(false);
  });

  it("is not overdue in a Done column (#257)", async () => {
    const wrapper = mount(TicketRow, { props: { ticket: { ...ticket, dueDate: "2020-01-01" } } });
    expect(wrapper.get("[data-testid=ticket-due-date]").attributes("data-due")).toBe("overdue");
    await wrapper.setProps({ done: true });
    expect(wrapper.get("[data-testid=ticket-due-date]").attributes("data-due")).toBe("later");
  });
});
