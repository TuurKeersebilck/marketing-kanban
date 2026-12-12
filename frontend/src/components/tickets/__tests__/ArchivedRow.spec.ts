import { describe, expect, it } from "vitest";
import { mount } from "@vue/test-utils";
import ArchivedRow from "@/components/tickets/ArchivedRow.vue";
import type { Ticket } from "@/services/tickets";

const ticket: Ticket = {
  id: "t1", boardId: "b1", columnId: "todo", number: 7, key: "SOC-007", title: "Old campaign", description: null, dueDate: null,
  priority: null, position: "a0", isArchived: true, archivedAt: "2026-12-05T10:00:00Z", completedAt: null, createdBy: { id: "ann", displayName: "Ann" },
  createdAt: "2026-12-01T10:00:00Z", updatedAt: "2026-12-05T10:00:00Z", version: 3, assignees: [], labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 },
};

const mountRow = (props: Partial<{ canRestore: boolean; canDelete: boolean; busy: boolean }> = {}) =>
  mount(ArchivedRow, { props: { ticket, columnName: "To Do", canRestore: true, canDelete: true, ...props } });

describe("ArchivedRow", () => {
  it("shows the key, title and the column it goes back to, and opens on click", async () => {
    const row = mountRow();

    expect(row.text()).toContain("SOC-007");
    expect(row.text()).toContain("Old campaign");
    expect(row.text()).toContain("To Do");
    await row.get("button").trigger("click");
    expect(row.emitted("open")).toHaveLength(1);
  });

  it("restores and asks to delete", async () => {
    const row = mountRow();

    await row.get("[data-testid=archived-restore]").trigger("click");
    await row.get("[data-testid=archived-delete]").trigger("click");
    expect(row.emitted("restore")).toHaveLength(1);
    expect(row.emitted("delete")).toHaveLength(1);
  });

  it("offers only what the permissions allow, and nothing twice while busy", () => {
    const viewer = mountRow({ canRestore: false, canDelete: false });
    expect(viewer.find("[data-testid=archived-restore]").exists()).toBe(false);
    expect(viewer.find("[data-testid=archived-delete]").exists()).toBe(false);

    const busy = mountRow({ busy: true });
    expect(busy.get("[data-testid=archived-restore]").attributes("disabled")).toBeDefined();
    expect(busy.get("[data-testid=archived-delete]").attributes("disabled")).toBeDefined();
  });
});
