import { describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import BoardFilterBar from "@/components/boards/BoardFilterBar.vue";
import { NO_FILTERS } from "@/lib/filters";

const mountBar = (filters = NO_FILTERS) =>
  mount(BoardFilterBar, {
    props: { filters, people: [{ id: "ann", displayName: "Ann" }, { id: "bob", displayName: "Bob" }], labels: [], userId: "ann" },
  });

describe("BoardFilterBar", () => {
  it("turns Assigned to me on and off", async () => {
    const off = mountBar();
    await off.get("[data-testid=filter-mine]").trigger("click");
    expect(off.emitted("change")![0]![0]).toEqual({ ...NO_FILTERS, assignee: ["me"] });

    const on = mountBar({ ...NO_FILTERS, assignee: ["me", "bob"] });
    expect(on.get("[data-testid=filter-mine]").attributes("aria-pressed")).toBe("true");
    await on.get("[data-testid=filter-mine]").trigger("click");
    expect(on.emitted("change")![0]![0]).toEqual({ ...NO_FILTERS, assignee: ["bob"] });
  });

  it("shows the count per menu and clears everything at once", async () => {
    const bar = mountBar({ ...NO_FILTERS, assignee: ["me", "bob"], due: ["week"] });

    expect(bar.get("[data-testid=filter-assignee]").text()).toContain("1"); // Bob; Me has its own button
    expect(bar.get("[data-testid=filter-clear]").text()).toContain("Clear 3 filters");
    await bar.get("[data-testid=filter-clear]").trigger("click");
    expect(bar.emitted("change")![0]![0]).toEqual(NO_FILTERS);
  });

  it("offers boards instead of labels and due dates on a page with several boards (#256)", async () => {
    const menus = (bar: ReturnType<typeof mountBar>) => ["assignee", "board", "label", "priority", "due"].filter((m) => bar.find(`[data-testid=filter-${m}]`).exists());
    const bar = mountBar();
    expect(menus(bar)).toEqual(["assignee", "label", "priority", "due"]);
    await bar.setProps({ boards: [{ id: "b1", name: "Social" }, { id: "b2", name: "Website" }] });
    expect(menus(bar)).toEqual(["assignee", "board", "priority"]);
    expect(bar.get("[data-testid=filter-search]").attributes("aria-label")).toBe("Search in these tickets");
    await bar.setProps({ boards: [{ id: "b1", name: "Social" }] }); // nothing to choose
    expect(menus(bar)).toEqual(["assignee", "priority"]);
  });

  it("has no clear button without filters", () => {
    expect(mountBar().find("[data-testid=filter-clear]").exists()).toBe(false);
  });

  it("sends the search text once typing stops, and Clear empties the box", async () => {
    vi.useFakeTimers();
    try {
      const bar = mountBar();
      await bar.get("[data-testid=filter-search]").setValue("  launch ");
      expect(bar.emitted("change")).toBeUndefined();
      vi.advanceTimersByTime(300);
      expect(bar.emitted("change")![0]![0]).toEqual({ ...NO_FILTERS, q: "launch" });

      await bar.setProps({ filters: { ...NO_FILTERS, q: "launch" } });
      await bar.get("[data-testid=filter-clear]").trigger("click");
      expect(bar.emitted("change")![1]![0]).toEqual(NO_FILTERS);
      await bar.setProps({ filters: NO_FILTERS });
      expect((bar.get("[data-testid=filter-search]").element as HTMLInputElement).value).toBe("");
    } finally {
      vi.useRealTimers();
    }
  });

  it("keeps what was typed while the address catches up", async () => {
    vi.useFakeTimers();
    try {
      const bar = mountBar();
      const box = bar.get("[data-testid=filter-search]");
      await box.setValue("launc");
      vi.advanceTimersByTime(300);
      await box.setValue("launch"); // typed before the address answered
      await bar.setProps({ filters: { ...NO_FILTERS, q: "launc" } }); // the echo of the first send
      expect((box.element as HTMLInputElement).value).toBe("launch");
      vi.advanceTimersByTime(300);
      expect(bar.emitted("change")!.at(-1)![0]).toEqual({ ...NO_FILTERS, q: "launch" });
    } finally {
      vi.useRealTimers();
    }
  });
});
