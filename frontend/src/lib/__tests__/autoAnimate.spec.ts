import { describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import { defineComponent, nextTick, ref } from "vue";

// The setup file replaces it with an empty directive for every other test; this one checks the real thing.
vi.unmock("@/lib/autoAnimate");
const { vAutoAnimate } = await import("@/lib/autoAnimate");

describe("vAutoAnimate (#174)", () => {
  it("is a directive that sets up on a list and cleans up with it", async () => {
    const items = ref(["a", "b"]);
    const List = defineComponent({
      directives: { autoAnimate: vAutoAnimate },
      setup: () => ({ items }),
      template: `<ul v-auto-animate><li v-for="i in items" :key="i">{{ i }}</li></ul>`,
    });
    // No change to the items: jsdom can't play an animation, and cancelling one on unmount throws there.
    const wrapper = mount(List, { attachTo: document.body });
    await nextTick();
    expect("__aa_ctl" in wrapper.element).toBe(true);
    expect(() => wrapper.unmount()).not.toThrow();
  });
});
