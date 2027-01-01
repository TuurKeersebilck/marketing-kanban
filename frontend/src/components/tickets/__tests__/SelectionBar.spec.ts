import { afterEach, describe, expect, it } from "vitest";
import { enableAutoUnmount, flushPromises, mount } from "@vue/test-utils";
import SelectionBar from "@/components/tickets/SelectionBar.vue";
import type { Column } from "@/services/boards";
import type { Label } from "@/services/labels";
import type { Ticket } from "@/services/tickets";

enableAutoUnmount(afterEach);
const columns = [{ id: "todo", name: "To Do", category: "Unstarted" }, { id: "done", name: "Done", category: "Done" }] as Column[];
const print: Label = { id: "l1", name: "Print", color: "Blue" } as Label;
const [ann, bob, gone] = ["Ann", "Bob", "Gone"].map((n) => ({ id: n.toLowerCase(), displayName: n, isDisabled: n === "Gone" }));
const ticket = (id: string, over: Partial<Ticket> = {}) => ({ id, key: `SOC-${id}`, columnId: "todo", assignees: [], labels: [], priority: null, dueDate: null, ...over }) as unknown as Ticket;
const bar = (tickets: Ticket[], props = {}) =>
  mount(SelectionBar, { props: { tickets, columns, assignable: [ann!, bob!], labels: [print], ...props }, attachTo: document.body });
const inBody = (selector: string) => document.querySelector<HTMLElement>(selector)!;
/** Reka menus open on pointerdown in a real browser; happy-dom needs the keyboard path. */
async function open(wrapper: ReturnType<typeof bar>, what: string) {
  await wrapper.get(`[data-testid=bulk-${what}]`).trigger("keydown", { key: "Enter" });
  await flushPromises();
}
async function choose(selector: string) {
  inBody(selector).click();
  await flushPromises();
}
const escape = (target: EventTarget = document.body) => target.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));

describe("SelectionBar (#257)", () => {
  it("moves, and not to the column they are all in", async () => {
    const wrapper = bar([ticket("1"), ticket("2")]);
    expect(wrapper.get("[data-testid=selection-count]").text()).toBe("2 selected");
    await open(wrapper, "move");
    expect(inBody("[data-testid='bulk-move-To Do']").hasAttribute("data-disabled")).toBe(true);
    await choose("[data-testid='bulk-move-Done']");
    expect(wrapper.emitted("change")).toEqual([[{ action: "Move", columnId: "done" }, "Done"]]);
  });

  it("shows who is on all, on some and on none, and closes after a choice", async () => {
    const wrapper = bar([ticket("1", { assignees: [ann!, bob!] }), ticket("2", { assignees: [bob!, gone!] })]);
    await open(wrapper, "assign");
    const state = (id: string) => inBody(`[data-testid=assignee-option-${id}]`).getAttribute("aria-checked");
    expect([state("ann"), state("bob"), state("gone")]).toEqual(["mixed", "true", "mixed"]);
    await choose("[data-testid=assignee-option-ann]"); // on some: on all now
    expect(inBody("[data-testid=assignee-menu]")).toBeNull();
    await open(wrapper, "assign");
    await choose("[data-testid=assignee-option-bob]");
    expect(wrapper.emitted("change")).toEqual([[{ action: "Assign", userId: "ann" }, "Ann"], [{ action: "Unassign", userId: "bob" }, "Bob"]]);
  });

  it("takes off someone who can't be assigned any more, also when only some have them", async () => {
    const wrapper = bar([ticket("1", { assignees: [gone!] }), ticket("2")]);
    await open(wrapper, "assign");
    await choose("[data-testid=assignee-option-gone]");
    expect(wrapper.emitted("change")).toEqual([[{ action: "Unassign", userId: "gone" }, "Gone"]]);
    // Who can be assigned isn't known (yet): then a dash means what it always means, and the server decides.
    await wrapper.setProps({ assignable: [] });
    await open(wrapper, "assign");
    await choose("[data-testid=assignee-option-gone]");
    expect(wrapper.emitted("change")![1]).toEqual([{ action: "Assign", userId: "gone" }, "Gone"]);
  });

  it("gives the focus back to the button after a slow action, unless it went somewhere else", async () => {
    const wrapper = bar([ticket("1")]);
    const button = wrapper.get<HTMLElement>("[data-testid=bulk-priority]").element;
    const finish = async (meanwhile: () => void) => {
      button.focus();
      meanwhile(); // before it is switched off: happy-dom doesn't blur it then
      await wrapper.setProps({ busy: true });
      await wrapper.setProps({ busy: false });
      await flushPromises();
    };
    await finish(() => button.blur()); // what a browser does when it is switched off
    expect(document.activeElement).toBe(button);
    const input = document.body.appendChild(document.createElement("input"));
    await finish(() => input.focus());
    expect(document.activeElement).toBe(input);
    input.remove();
  });

  it("labels the same way, without making new ones", async () => {
    const wrapper = bar([ticket("1", { labels: [print] }), ticket("2")]);
    await open(wrapper, "label");
    expect(inBody("[data-testid='label-option-Print']").getAttribute("aria-checked")).toBe("mixed");
    await choose("[data-testid='label-option-Print']");
    await wrapper.setProps({ tickets: [ticket("1", { labels: [print] })] });
    await open(wrapper, "label");
    await choose("[data-testid='label-option-Print']");
    expect(wrapper.emitted("change")).toEqual([[{ action: "AddLabel", labelId: "l1" }, "Print"], [{ action: "RemoveLabel", labelId: "l1" }, "Print"]]);
  });

  it("sets and removes the priority", async () => {
    const wrapper = bar([ticket("1", { priority: "High" }), ticket("2", { priority: "High" })]);
    await open(wrapper, "priority");
    expect(inBody("[data-testid=bulk-priority-High]").hasAttribute("data-disabled")).toBe(true);
    await choose("[data-testid=bulk-priority-Urgent]");
    await open(wrapper, "priority");
    await choose("[data-testid=bulk-priority-none]");
    expect(wrapper.emitted("change")).toEqual([[{ action: "SetPriority", priority: "Urgent" }, ""], [{ action: "SetPriority", priority: null }, ""]]);
  });

  it("sends a due date only when it is whole and Set is pressed", async () => {
    const wrapper = bar([ticket("1", { dueDate: "2027-02-01" }), ticket("2", { dueDate: "2027-02-01" })]);
    await wrapper.get("[data-testid=bulk-due]").trigger("click");
    await flushPromises();
    const day = inBody("[data-testid=bulk-due-day]") as HTMLInputElement;
    const type = async (value: string) => {
      day.value = value;
      day.dispatchEvent(new Event("input", { bubbles: true }));
      await flushPromises();
    };
    const set = () => inBody("[data-testid=bulk-due-set]") as HTMLButtonElement;
    expect(day.value).toBe("2027-02-01"); // the same on all
    for (const half of ["", "0002-03-20"]) {
      await type(half);
      expect(set().disabled, half).toBe(true);
      day.form!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true })); // Enter
    }
    await type("2027-03-20");
    expect(wrapper.emitted("change")).toBeUndefined();
    day.form!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    await flushPromises();
    await wrapper.get("[data-testid=bulk-due]").trigger("click");
    await flushPromises();
    await choose("[data-testid=bulk-due-none]");
    expect(wrapper.emitted("change")).toEqual([[{ action: "SetDueDate", dueDate: "2027-03-20" }, ""], [{ action: "SetDueDate", dueDate: null }, ""]]);
  });

  it("archives at once, and does nothing while busy", async () => {
    const wrapper = bar([ticket("1")]);
    await wrapper.get("[data-testid=bulk-archive]").trigger("click");
    expect(wrapper.emitted("change")).toEqual([[{ action: "Archive" }, ""]]);
    await wrapper.setProps({ busy: true });
    for (const what of ["move", "assign", "label", "priority", "due", "archive"]) expect(wrapper.get(`[data-testid=bulk-${what}]`).attributes("disabled"), what).toBeDefined();
  });

  it("ends with Clear and with Escape, not with an Escape meant for something else", async () => {
    const wrapper = bar([ticket("1")]);
    const input = document.body.appendChild(document.createElement("input"));
    escape(input);
    await open(wrapper, "move");
    escape();
    await flushPromises();
    expect(wrapper.emitted("clear")).toBeUndefined();
    await wrapper.get("[data-testid=selection-clear]").trigger("click");
    await new Promise((r) => setTimeout(r)); // the menu is gone
    escape();
    expect(wrapper.emitted("clear")).toHaveLength(2);
    input.remove();
  });
});
