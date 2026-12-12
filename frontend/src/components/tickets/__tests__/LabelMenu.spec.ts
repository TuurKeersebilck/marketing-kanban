import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import LabelMenu from "@/components/tickets/LabelMenu.vue";
import { pickLabelColor, type Label } from "@/services/labels";

const video: Label = { id: "l1", name: "Video", color: "Blue" };
const photo: Label = { id: "l2", name: "Photo", color: "Green" };

async function openMenu(props: { selected?: Label[]; options?: Label[]; canCreate?: boolean } = {}) {
  const wrapper = mount(LabelMenu, {
    props: { selected: [], options: [video, photo], ...props },
    slots: { default: '<button data-testid="trigger">Labels</button>' },
    attachTo: document.body,
  });
  await wrapper.get("[data-testid=trigger]").trigger("keydown", { key: "Enter" });
  await flushPromises();
  return wrapper;
}
const inBody = <T extends HTMLElement = HTMLElement>(s: string) => document.querySelector<T>(s);
async function type(text: string) {
  const field = inBody<HTMLInputElement>("[data-testid=label-search]")!;
  field.value = text;
  field.dispatchEvent(new Event("input"));
  await flushPromises();
  return field;
}
const enter = (field: HTMLElement) => field.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));

describe("LabelMenu", () => {
  afterEach(() => (document.body.innerHTML = ""));

  it("narrows the list to what is typed and offers to create a name that doesn't exist", async () => {
    const wrapper = await openMenu({ canCreate: true });
    await type("vid");
    expect(inBody("[data-testid=label-option-Photo]")).toBeNull();
    expect(inBody("[data-testid=label-option-Video]")).not.toBeNull();
    expect(inBody("[data-testid=label-create]")!.textContent).toContain('Create label "vid"');

    inBody("[data-testid=label-create]")!.click();
    await flushPromises();
    expect(wrapper.emitted("create")).toEqual([["vid"]]);
    wrapper.unmount();
  });

  it("never offers to create a name that exists, ignoring case and spaces: Enter puts that label on", async () => {
    const wrapper = await openMenu({ canCreate: true });
    const field = await type("  VIDEO ");
    expect(inBody("[data-testid=label-create]")).toBeNull();

    enter(field);
    await flushPromises();
    expect(wrapper.emitted("create")).toBeUndefined();
    expect(wrapper.emitted("toggle")).toEqual([["l1", true]]);
    wrapper.unmount();
  });

  it("Enter on a label already on the ticket changes nothing but clears the field", async () => {
    const wrapper = await openMenu({ selected: [video], canCreate: true });
    const field = await type("video");
    enter(field);
    await flushPromises();
    expect(wrapper.emitted("toggle")).toBeUndefined();
    expect(field.value).toBe("");
    expect(inBody("[data-testid=label-option-Photo]")).not.toBeNull(); // the whole list again
    wrapper.unmount();
  });

  it("Enter on a new name creates it", async () => {
    const wrapper = await openMenu({ canCreate: true });
    enter(await type(" Launch "));
    await flushPromises();
    expect(wrapper.emitted("create")).toEqual([["Launch"]]);
    wrapper.unmount();
  });

  it("offers no create row without the permission", async () => {
    const wrapper = await openMenu({ canCreate: false });
    enter(await type("Launch"));
    await flushPromises();
    expect(inBody("[data-testid=label-create]")).toBeNull();
    expect(wrapper.emitted("create")).toBeUndefined();
    wrapper.unmount();
  });

  it("tells someone who can create how to start on an empty board, and nobody else to create", async () => {
    const wrapper = await openMenu({ options: [], canCreate: true });
    expect(inBody("[data-testid=label-menu-empty]")!.textContent).toContain("Type a name to create one.");
    wrapper.unmount();
    const readOnly = await openMenu({ options: [] });
    expect(inBody("[data-testid=label-menu-empty]")!.textContent!.trim()).toBe("This board has no labels yet.");
    readOnly.unmount();
  });
});

describe("pickLabelColor", () => {
  it("hands out colours the board uses least, Gray last", () => {
    expect(pickLabelColor([])).toBe("Blue");
    expect(pickLabelColor([{ color: "Blue" }])).toBe("Green");
    const allButGray = (["Blue", "Green", "Amber", "Purple", "Red", "Teal", "Pink", "Orange", "Indigo"] as const).map((color) => ({ color }));
    expect(pickLabelColor(allButGray)).toBe("Gray");
    expect(pickLabelColor([...allButGray, { color: "Gray" }])).toBe("Blue");
  });
});
