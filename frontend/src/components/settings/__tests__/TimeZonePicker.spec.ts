import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import TimeZonePicker from "@/components/settings/TimeZonePicker.vue";

let wrapper: VueWrapper;
const box = () => document.querySelector<HTMLInputElement>("[data-testid=timezone-search]");
const shown = () => [...document.querySelectorAll("[role=option]")].map((o) => o.textContent?.trim());
async function open(zone = "Europe/Brussels") {
  wrapper = mount(TimeZonePicker, { props: { modelValue: zone }, attachTo: document.body });
  await wrapper.get("[data-testid=timezone-trigger]").trigger("click");
  await vi.waitFor(() => expect(box()).not.toBeNull());
  await flushPromises();
}
/** Like a keyboard: behind what is already in the box. */
async function type(text: string) {
  box()!.value += text;
  box()!.dispatchEvent(new Event("input", { bubbles: true }));
  await flushPromises();
}

describe("TimeZonePicker", () => {
  afterEach(() => wrapper.unmount());

  it("opens with an empty search box, the chosen timezone first and others under it", async () => {
    await open();
    expect(box()!.value).toBe("");
    expect(shown()[0]).toBe("Europe/Brussels");
    expect(shown().filter((z) => z === "Europe/Brussels")).toHaveLength(1);
    expect(shown()).toHaveLength(50);
  });

  it("finds a timezone by typing, and chooses it", async () => {
    await open();
    await type("new york");
    expect(shown()).toEqual(["America/New York"]);
    document.querySelector<HTMLElement>("[data-testid='timezone-America/New_York']")!.click();
    await flushPromises();
    expect(wrapper.emitted("update:modelValue")).toEqual([["America/New_York"]]);
  });

  it("says it when nothing is found, and leaves out the chosen one too", async () => {
    await open();
    await type("atlantis");
    expect(shown()).toEqual(["No timezone found."]);
  });
});
